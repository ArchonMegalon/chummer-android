using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

internal sealed record ColdCompletionReadback(CompletionCustody Custody, OwnerContextStamp ReadOwner,
    CharacterCreationCompletionDraftReceipt? DraftReceipt, CharacterCreationFinalizationReceipt? CareerReceipt);

public sealed partial class RunnerSessionCoordinator
{
    private readonly CreationCompletionCustodyJournal? _completionCustody;
    private readonly Dictionary<Guid, ColdCompletionReadback> _coldCompletionReadbacks = new();

    private static string ExpectedCompletionReceipt(params object[] values) => CharacterCreationFinalizationDigest.Compute(values);
    private static CompletionCustody CaptureCompletionCustody(OwnerContextStamp owner,
        CharacterCreationFinalizationBinding binding, bool draft, string key, string command, string review,
        string plan, string expected) => new(Guid.NewGuid(), owner.Owner.Value, owner.Owner.IsLocalSingleUser,
            owner.AuthorityInstanceId, owner.TransitionRevision, CharacterCreationFinalizationDigest.Compute(owner),
            binding.WorkspaceId.Value, binding.ContentRevision, binding.SavedRevision, draft, key, command, review, plan, expected);

    private static CompletionCustody CaptureCompletionCustody(OwnerContextStamp owner, CharacterCreationCompletionDraftApplyRequest command)
    {
        var r = command.Review;
        var b = r.Binding;
        return CaptureCompletionCustody(owner, b, true, command.IdempotencyKey,
            CharacterCreationCompletionDraftRules.CommandDigest(command), r.DraftReviewDigest, r.SelectedWitnessDigest,
            ExpectedCompletionReceipt(b.RawCharacterXmlDigest, b.RawCharacterXmlDigest, b.AuxiliaryStateDigest, r.DraftReviewDigest));
    }

    private static CompletionCustody CaptureCompletionCustody(OwnerContextStamp owner,
        CharacterCreationCompletionApplyRequest command, CharacterCreationCompletionApplyReview review)
    {
        var b = command.Binding;
        var p = review.Projection;
        return CaptureCompletionCustody(owner, b, false, command.IdempotencyKey,
            CharacterCreationCompletionTransaction.CommandDigest(command), command.CompletionReviewDigest, command.ProjectionDigest,
            ExpectedCompletionReceipt(b.RawCharacterXmlDigest, b.AuxiliaryStateDigest,
                p.ExpectedResultRawCharacterXmlDigest, b.AuthorityDigest, b.BuildMethod,
                command.StartingCash, p.StartingCash.AuthorityDigest, p.CarryoverPolicy));
    }

    private bool RetainDurableCompletionOperation(CharacterOverviewState display, CompletionOperationMode mode,
        object review, string key, CompletionCustody custody)
    {
        lock (_completionPendingSync)
        {
            if (_completionCustody is null || !RetainCompletionOperation(display, mode, review, key)) return false;
            var pending = _completionPending[^1];
            try
            {
                // Include unresolved in-process rows (including old seams) once, not twice.
                int other = _completionPending.Count(x => x.Custody is null) - 1;
                if (!_completionCustody.Add(custody, other)) return false;
                _completionPending[^1] = pending with { Custody = custody };
                return true;
            }
            catch (Exception error) when (error is not OutOfMemoryException) { return false; }
            finally
            {
                // A failed write never dispatches. Possible disk evidence is retained by the journal.
                if (_completionPending.Contains(pending)) _completionPending.Remove(pending);
            }
        }
    }

    // Availability is owner-scoped; corruption is a content-free admission blocker.
    internal bool HasColdCompletionCustody()
    {
        try { return FindColdCompletionCustody() is not null; }
        catch (Exception error) when (error is not OutOfMemoryException) { return true; }
    }

    internal enum CompletionColdCustodyState { Unavailable, Empty, Retained }

    // Presentation needs positive evidence before offering cold save recovery.
    // Missing storage is unavailable too; HasColdCompletionCustody stays fail-closed.
    internal CompletionColdCustodyState ReadColdCompletionCustodyState()
    {
        try
        {
            return FindColdCompletionCustody() is null
                ? CompletionColdCustodyState.Empty : CompletionColdCustodyState.Retained;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        { return CompletionColdCustodyState.Unavailable; }
    }

    private CompletionCustody? FindColdCompletionCustody()
    {
        if (_completionCustody is null) throw new IOException("Completion custody unavailable.");
        if (State.DisplayOwnerContext is not { } owner || !IsNativePersistenceOwnerCurrent(owner)
            || State.Session.OwnerContext != owner || State.WorkspaceId is not { } workspace) return null;
        lock (_completionPendingSync)
            return _completionCustody.Read().SingleOrDefault(row => row.SameOwner(owner) && row.Workspace == workspace.Value
                && !_completionPending.Any(live => live.Custody == row));
    }

    internal Task<ColdCompletionReadback?> RecoverColdCompletionAsync(CancellationToken ct = default)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            try
            {
                var row = await Task.Run(FindColdCompletionCustody, ct);
                if (row is null || State.DisplayOwnerContext is not { } owner || !row.CanRead(owner)
                    || !ColdCompletionOwnerCurrent(row, owner)) return null;
                // Fresh owner admission is only for a read. Original mutation stamp/key/plan remain immutable.
                ColdCompletionReadback? observed = await ReadCompletionCustodyReceiptAsync(row, owner, ct);
                if (observed is null || !ColdCompletionOwnerCurrent(row, owner)) return null;
                lock (_completionPendingSync) _coldCompletionReadbacks[observed.Custody.Id] = observed;
                return observed;
            }
            catch (Exception error) when (error is not OutOfMemoryException) { return null; }
        }, ct);

    private Task<ColdCompletionReadback?> ReadCompletionCustodyReceiptAsync(
        CompletionCustody row, OwnerContextStamp owner, CancellationToken ct)
        => Task.Run<ColdCompletionReadback?>(() =>
        {
            if (!row.CanRead(owner) || !ColdCompletionOwnerCurrent(row, owner)) return null;
        if (row.Draft && _creationCompletionService is { } draftService)
        {
            var result = draftService.LookupDraft(owner, new(CharacterCreationCompletionDraftReceiptLookup.SchemaV1,
                new(row.Workspace), row.Key, row.CommandDigest), ct);
            return result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } receipt }
                && ColdDraftMatches(row, receipt) ? new ColdCompletionReadback(row, owner, receipt, null) : null;
        }
        if (!row.Draft && _ownerBoundFinalizationService is { } careerService)
        {
            var result = careerService.LookupReceipt(owner, new(new(row.Workspace), row.Key));
            return result is { Outcome: CharacterCreationFinalizationOutcomes.Replayed, Value: { } receipt }
                && ColdCareerMatches(row, receipt) ? new ColdCompletionReadback(row, owner, null, receipt) : null;
        }
        return null;
        }, ct);

    // Called while the workspace gate is held, before any new live admission.
    // Includes in-process uncertain commands. Exact readback never clears custody.
    private async Task<bool> ReadNativePendingCompletionAsync(OwnerContextStamp owner, CancellationToken ct)
    {
        if (_completionCustody is null) return true;
        var rows = _completionCustody.Read().Where(row => row.SameOwner(owner)
            && row.Workspace == State.WorkspaceId?.Value).ToArray();
        foreach (var row in rows)
        {
            var observed = await ReadCompletionCustodyReceiptAsync(row, owner, ct).ConfigureAwait(false);
            if (observed is not null && ColdCompletionOwnerCurrent(row, owner))
                lock (_completionPendingSync) _coldCompletionReadbacks[row.Id] = observed;
        }
        return rows.Length != 0;
    }

    private static bool ColdDraftMatches(CompletionCustody row, CharacterCreationCompletionDraftReceipt r)
        => r.Schema == CharacterCreationCompletionDraftReceipt.SchemaV1
            && CharacterCreationFinalizationDigest.IsCanonical(r.ReceiptId) && CharacterCreationFinalizationDigest.IsCanonical(r.BaselineDigest)
            && ColdReceiptIdentity(row, r.WorkspaceId, r.PreviousContentRevision, r.ContentRevision,
                r.PreviousSavedRevision, r.SavedRevision, r.IdempotencyKeyDigest, r.CommandDigest)
            && r.DraftReviewDigest == row.ReviewDigest
            && ExpectedCompletionReceipt(r.PreviousRawCharacterXmlDigest, r.RawCharacterXmlDigest,
                r.PreviousAuxiliaryStateDigest, r.DraftReviewDigest) == row.ExpectedReceiptDigest
            && r.ReceiptDigest == CharacterCreationCompletionDraftRules.ReceiptDigest(r);

    private static bool ColdCareerMatches(CompletionCustody row, CharacterCreationFinalizationReceipt r)
        => r.Schema == CharacterCreationFinalizationSchemas.ReceiptV1 && r.CharacterCreated && r.RequiresFreshCareerReopen
            && ColdReceiptIdentity(row, r.WorkspaceId, r.PreviousContentRevision, r.ContentRevision,
                r.PreviousSavedRevision, r.SavedRevision, r.IdempotencyKeyDigest, r.CommandDigest)
            && r.PreviewDigest == row.ReviewDigest && r.PlanDigest == row.PlanDigest
            && CharacterCreationFinalizationDigest.IsCanonical(r.CompletionAuthorityDigest)
            && ExpectedCompletionReceipt(r.PreviousRawCharacterXmlDigest, r.PreviousAuxiliaryStateDigest,
                r.RawCharacterXmlDigest, r.AuthorityDigest, r.BuildMethod, r.StartingCash,
                r.StartingCashAuthorityDigest, r.CarryoverPolicy) == row.ExpectedReceiptDigest
            && r.ReceiptDigest == CharacterCreationFinalizationDigest.ComputeReceiptDigest(r);

    private static bool ColdReceiptIdentity(CompletionCustody row, CharacterWorkspaceId workspace,
        long previousContent, long content, long previousSaved, long saved, string keyDigest, string commandDigest)
        => workspace.Value == row.Workspace && previousContent == row.ContentRevision && content == previousContent + 1
            && previousSaved == row.SavedRevision && saved == content && commandDigest == row.CommandDigest
            && keyDigest == CharacterCreationFinalizationDigest.ComputeIdempotencyKeyDigest(row.Key);

    private bool ColdCompletionOwnerCurrent(CompletionCustody row, OwnerContextStamp owner)
        => !_disposed && row.CanRead(owner) && IsNativePersistenceOwnerCurrent(owner) && State.DisplayOwnerContext == owner
            && State.Session.OwnerContext == owner && State.WorkspaceId?.Value == row.Workspace;

    internal bool CanDisplayColdCompletion(ColdCompletionReadback observed)
    {
        lock (_completionPendingSync)
            return _coldCompletionReadbacks.TryGetValue(observed.Custody.Id, out var current) && ReferenceEquals(current, observed) && ColdCompletionOwnerCurrent(observed.Custody, observed.ReadOwner);
    }

    internal Task<bool> ReopenColdCompletionAsync(ColdCompletionReadback observed, CancellationToken ct = default)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                if (!CanDisplayColdCompletion(observed) || _presenter is not IOwnerBoundWorkspaceRefreshPresenter bound) return false;
                var row = observed.Custody;
                await bound.LoadAsync(observed.ReadOwner, new(row.Workspace), ct);
                ct.ThrowIfCancellationRequested();
                if (!ColdCompletionRevisionCurrent(observed)) return false;
                if (row.Draft)
                {
                    if (_creationCompletionReader is not { } reader) return false;
                    var reopened = State;
                    // Match the execution inputs used by the normal saved-Finish page.
                    var inputs = await Task.Run(() => ReadCreationAuthority(reopened,
                        () => LoadNativeCompletionResultInputs(reader, observed.ReadOwner, new(row.Workspace), ct), ct), ct);
                    if (inputs is not { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } value }
                        || value.Skills.Binding.WorkspaceId.Value != row.Workspace
                        || value.Skills.Binding.ContentRevision != row.ContentRevision + 1
                        || value.Skills.Binding.SavedRevision != row.ContentRevision + 1) return false;
                }
                ct.ThrowIfCancellationRequested();
                await SyncShellAsync(ct);
                return !ct.IsCancellationRequested && ColdCompletionRevisionCurrent(observed);
            }
            catch (Exception error) when (error is not OutOfMemoryException) { return false; }
        }, ct);

    private bool ColdCompletionRevisionCurrent(ColdCompletionReadback observed)
        => CanDisplayColdCompletion(observed) && State.Error is null && !State.IsBusy && State.ConflictState is null
            && State.ContentRevision == observed.Custody.ContentRevision + 1 && State.SavedRevision == State.ContentRevision
            && State.Profile?.Created == !observed.Custody.Draft;

    // The navigation callback must complete successfully, followed by an original read-owner check.
    internal async Task<bool> NavigateColdCompletionAsync(ColdCompletionReadback observed, Func<Task> navigate,
        CancellationToken ct = default, CancellationToken pageLifetime = default)
    {
        try
        {
            // Departure cancels pending reopen/navigation. A successful pop also ends the
            // page lifetime, so acknowledgement below retains only the caller's token.
            using (var navigationLifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, pageLifetime))
            {
                if (!await ReopenColdCompletionAsync(observed, navigationLifetime.Token)) return false;
                if (!ColdCompletionRevisionCurrent(observed)) return false;
                navigationLifetime.Token.ThrowIfCancellationRequested();
                await navigate();
            }
            if (!ColdCompletionRevisionCurrent(observed)) return false;
            await Task.Run(() =>
            {
                lock (_completionPendingSync)
                {
                    // No owner change may interleave the retirement acknowledgement.
                    if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority
                        || !authority.TryAcquire(observed.ReadOwner, out var lease))
                        throw new IOException("Completion owner changed.");
                    using (lease)
                    {
                        if (ct.IsCancellationRequested || lease is null || lease.Stamp != observed.ReadOwner
                            || !ColdCompletionRevisionCurrent(observed))
                            throw new IOException("Completion view changed.");
                        if (observed.Custody.Draft)
                        {
                            if (observed.DraftReceipt is not { } receipt || !ColdDraftMatches(observed.Custody, receipt))
                                throw new IOException("Completion Draft receipt differs.");
                            _completionCustody!.RetireDraftAfterNavigation(observed.Custody);
                        }
                        else
                        {
                            if (observed.CareerReceipt is not { } receipt || !ColdCareerMatches(observed.Custody, receipt))
                                throw new IOException("Completion Career receipt differs.");
                            _completionCustody!.RetireCareerAfterNavigation(observed.Custody);
                        }
                    }
                    _coldCompletionReadbacks.Remove(observed.Custody.Id);
                }
            }, ct);
            return true;
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return false; }
    }
}
