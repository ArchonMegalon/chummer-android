using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

internal sealed record Sr5AfterRunGuidedSelection(OwnerContextStamp Owner,
    CharacterWorkspaceId WorkspaceId, long Revision, long Activation);
internal sealed record Sr5AfterRunGuidedRead(Sr5AfterRunWorkspaceSnapshot? Snapshot, string Blocker);

public sealed partial class RunnerSessionCoordinator
{
    internal Sr5AfterRunGuidedSelection? CaptureGuidedAfterRunSelection(
        CharacterWorkspaceId workspaceId, long revision)
    {
        var state = State;
        if (!CanEnterManualAfterRunProposal(workspaceId, revision)
            || state.DisplayOwnerContext is not { IsValid: true } owner
            || state.Session.OwnerContext != owner || !IsNativePersistenceOwnerCurrent(owner)) return null;
        return new(owner, workspaceId, revision,
            CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration);
    }

    internal bool IsGuidedAfterRunSelectionCurrent(Sr5AfterRunGuidedSelection? selection)
        => selection is not null && CaptureGuidedAfterRunSelection(selection.WorkspaceId, selection.Revision) == selection;

    // A child reward may advance the saved revision, but cannot replace the
    // original account stamp or selection activation (including A -> B -> A).
    internal bool IsGuidedAfterRunSelectionActive(Sr5AfterRunGuidedSelection? selection)
    {
        var state = State;
        return selection is not null && !_disposed && !state.IsBusy
            && state.WorkspaceId == selection.WorkspaceId
            && state.DisplayOwnerContext == selection.Owner
            && state.Session.OwnerContext == selection.Owner
            && IsNativePersistenceOwnerCurrent(selection.Owner)
            && CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == selection.Activation;
    }

    internal async Task<Sr5AfterRunGuidedRead> ReadGuidedAfterRunRewardReturnAsync(
        Sr5AfterRunGuidedSelection original, Sr5AfterRunRewardConsequencesHandoff saved, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var next = CaptureGuidedAfterRunSelection(original.WorkspaceId, saved.Runner.ContentRevision);
        if (next is null || !OwnsReturn()) return Refused();
        // Reuse the authoritative owner-bound saved read, never balance deltas,
        // a synthetic receipt, a presenter rebase, or reward recovery/Commit.
        var read = await ReadGuidedAfterRunAsync(next, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (!OwnsReturn()) return Refused();
        if (read.Snapshot is not { } snapshot) return read;
        if (snapshot.GuidedFacts is not { } facts || !facts.IsExact(snapshot)
            || !facts.Rewards.Any(r => r.RewardId == saved.Recorded.Command.RewardId
                && r.OperationId == saved.Recorded.Command.OperationId
                && r.Command == saved.Recorded.Command
                && r.ReceiptDigest == saved.Recorded.Receipt!.ReceiptDigest)) return Refused();
        return read;

        bool OwnsReturn() => IsGuidedAfterRunSelectionActive(original)
            && next!.Owner == original.Owner && next.Activation == original.Activation
            && IsGuidedAfterRunSelectionCurrent(next)
            && saved.Runner.WorkspaceId == original.WorkspaceId
            && saved.Runner.ActivationGeneration == original.Activation
            && saved.Runner == CaptureAfterRunRewardBinding(saved.Runner.OwnerId)
            && saved.Recorded.IsExact() && saved.Recorded.Phase == Sr5AfterRunRewardCheckpointPhase.Applied;
        static Sr5AfterRunGuidedRead Refused() => new(null,
            "The original saved reward or runner changed. Your inputs are kept; check the original reward before continuing.");
    }

    internal async Task<Sr5AfterRunGuidedRead> ReadGuidedAfterRunAsync(
        Sr5AfterRunGuidedSelection selection, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Sr5AfterRunGuidedRead Read()
        {
            ct.ThrowIfCancellationRequested();
            if (!IsGuidedAfterRunSelectionCurrent(selection)
                || _afterRunProposalCatalog is not ISr5AfterRunGuidedIntakeSource source)
                return new Sr5AfterRunGuidedRead(null, "Reopen the clean saved runner to read its recorded rewards.");
            // The saved-record adapter acquires the actual owner's non-reentrant
            // lease. Do not hold a second journal lease around this read.
            if (!source.TryReadIntake(selection.WorkspaceId, out var snapshot, out var blocker))
                return new Sr5AfterRunGuidedRead(null, blocker);
            return snapshot.ContentRevision == selection.Revision && snapshot.GuidedFacts?.Owner == selection.Owner
                ? new Sr5AfterRunGuidedRead(snapshot, string.Empty)
                : new Sr5AfterRunGuidedRead(null, "The saved runner changed. Your draft has been kept.");
        }
        // Account hydration may briefly own the same gate as the snapshot read.
        // Wait off the UI thread under the original owner/cancellation admission;
        // the adapter still acquires its own lease and checks the exact saved facts.
        var result = await (_damageJournalOwnerAccessor is AndroidAccountOwnerContextAccessor androidOwner
            ? androidOwner.RunReadAsync(selection.Owner, Read, ct)
            : Task.Run(Read, ct)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (!IsGuidedAfterRunSelectionCurrent(selection))
            return new(null, "The runner or account changed. Reopen After Run; your draft has been kept.");
        return result;
    }

    internal async Task<Sr5AfterRunManualProposalPublishResult> PublishGuidedAfterRunAsync(
        Sr5AfterRunGuidedSelection selection, Sr5AfterRunManualProposalSubmission submission,
        bool observeOnly, CancellationToken ct)
    {
        int dispatched = 0;
        Sr5AfterRunManualProposalPublishResult result;
        if (ct.IsCancellationRequested) return CanceledBeforeDispatch();
        try
        {
            result = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                if (!IsGuidedAfterRunSelectionCurrent(selection)
                    || submission.ExpectedOwner != selection.Owner
                    || submission.WorkspaceId != selection.WorkspaceId
                    || submission.ExpectedWorkspaceRevision != selection.Revision
                    || _afterRunProposalCatalog is not ISr5AfterRunGuidedIntakeSource source
                    || _afterRunProposalCatalog is not ISr5AfterRunManualProposalAuthority authority)
                    return new Sr5AfterRunManualProposalPublishResult(false, false, null,
                        "The saved runner or account changed. No new proposal was dispatched.") { OutcomeUnknown = observeOnly };
                ct.ThrowIfCancellationRequested();
                Interlocked.Exchange(ref dispatched, 1);
                // Publish independently re-reads under the adapter's owner lease
                // and binds the inert proposal to that exact owner/record context.
                // A later owner switch can leave an old-context proposal, never a
                // character write or permission for the new owner's settlement.
                return observeOnly ? source.ObservePublished(submission) : authority.Publish(submission);
            }, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (Volatile.Read(ref dispatched) == 0)
        { return CanceledBeforeDispatch(); }
        // Do not turn cancellation or owner changes after a write into rollback.
        ct.ThrowIfCancellationRequested();
        if (!IsGuidedAfterRunSelectionCurrent(selection))
            throw new InvalidOperationException("The original proposal may be saved. Reopen After Run for the original runner; nothing was retried.");
        return result;

        Sr5AfterRunManualProposalPublishResult CanceledBeforeDispatch()
            => new(false, false, null, "Canceled before checking or registering a proposal. Your draft is unchanged.")
                { OutcomeUnknown = observeOnly };
    }
}
