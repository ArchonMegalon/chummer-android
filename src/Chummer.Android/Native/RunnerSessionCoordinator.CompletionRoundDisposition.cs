using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private CompletionRoundSettlement? _completionRecoveredSettlement;

    // Only an explicit user gesture calls this. Automatic page/input retirement
    // continues to use DiscardCreationCompletion and cannot free a paid fence.
    internal Task<bool> DiscardCreationCompletionExplicitAsync(CompletionAssistantProposal proposal,
        Func<bool> isCurrentPage, CancellationToken ct = default)
    {
        if (!_completionProposals.TryGetValue(proposal, out var issued))
            return Task.FromResult(false);
        return Task.Run(() => WithWorkspaceActivationGateAsync(() =>
        {
            ct.ThrowIfCancellationRequested();
            lock (issued)
            {
                bool Current() => isCurrentPage() && !ct.IsCancellationRequested
                    && issued.Mode == CompletionOperationMode.None
                    && State.Profile?.Created == false
                    && CanReturnFromCreationCompletion(issued.Display);
                if (!Current()) return Task.FromResult(false);
                if (issued.Settlement is { } settled
                    && !RetireSettledCompletionRound(settled, CompletionRoundDisposition.Discarded, Current))
                    return Task.FromResult(false);
                return Task.FromResult(DiscardCreationCompletion(proposal));
            }
        }, ct), ct);
    }

    internal bool CanDiscardRecoveredCreationCompletionAi()
    {
        var settled = Volatile.Read(ref _completionRecoveredSettlement);
        return settled is not null && IsRecoveredCompletionSettlementCurrent(settled);
    }

    internal Task<bool> DiscardRecoveredCreationCompletionAiAsync(
        Func<bool> isCurrentPage, CancellationToken ct = default)
    {
        var settled = Volatile.Read(ref _completionRecoveredSettlement);
        if (settled is null) return Task.FromResult(false);
        return Task.Run(() => WithWorkspaceActivationGateAsync(() =>
        {
            ct.ThrowIfCancellationRequested();
            bool Current() => isCurrentPage() && !ct.IsCancellationRequested
                && ReferenceEquals(Volatile.Read(ref _completionRecoveredSettlement), settled)
                && IsRecoveredCompletionSettlementCurrent(settled);
            bool retired = Current() && RetireSettledCompletionRound(settled,
                CompletionRoundDisposition.Discarded, Current);
            if (retired) Interlocked.CompareExchange(ref _completionRecoveredSettlement, null, settled);
            return Task.FromResult(retired);
        }, ct), ct);
    }

    private bool IsRecoveredCompletionSettlementCurrent(CompletionRoundSettlement settled)
    {
        if (_disposed || State.Profile?.Created != false || State.WorkspaceId?.Value != settled.Custody.Workspace
            || State.DisplayOwnerContext != settled.Owner || State.Session.OwnerContext != settled.Owner
            || !IsNativePersistenceOwnerCurrent(settled.Owner)) return false;
        try
        {
            // A settled paid request does not settle a possibly committed Core
            // save. Recover that exact receipt/navigation first; discard must not
            // overwrite its eventual AppliedDraft/AppliedCareer disposition.
            return _completionCustody is not null && !_completionCustody.Read().Any(row => row.SameOwner(settled.Owner)
                && row.Workspace == settled.Custody.Workspace);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return false; }
    }

    // This runs only after the real durable draft receipt matched and the saved
    // revision was freshly reopened. Unknown save outcomes never enter this path.
    private Task<bool> RetireCompletionRoundAfterDraftAsync(CompletionDraftReviewDisplay issued,
        CharacterCreationCompletionDraftReceipt receipt, CancellationToken ct)
    {
        if (issued.Proposal.Settlement is not { } settled) return Task.FromResult(true);
        return Task.Run(() =>
        {
            bool Current() => !ct.IsCancellationRequested
                && issued.Proposal.Mode == CompletionOperationMode.Draft
                && CompletionDraftReceiptMatches(issued, receipt)
                && DraftRevisionCurrent(issued, receipt);
            return Current() && RetireSettledCompletionRound(settled,
                CompletionRoundDisposition.AppliedDraft, Current);
        }, ct);
    }

    private Task<bool> RetireCompletionRoundAfterCareerAsync(CompletionReviewDisplay issued,
        CharacterCreationFinalizationReceipt receipt, CancellationToken ct)
    {
        if (issued.Proposal.Settlement is not { } settled) return Task.FromResult(true);
        return Task.Run(() =>
        {
            bool Current() => !ct.IsCancellationRequested && issued.Proposal.Mode == CompletionOperationMode.Career
                && CompletionReceiptMatches(issued, receipt) && IsCreationFinalizationReceiptCurrent(receipt);
            return Current() && RetireSettledCompletionRound(settled, CompletionRoundDisposition.AppliedCareer, Current);
        }, ct);
    }

    private bool RetireSettledCompletionRound(CompletionRoundSettlement settled,
        CompletionRoundDisposition disposition, Func<bool> current)
    {
        try
        {
            if (_completionCustody is null || !current()
                || State.WorkspaceId is not { } workspace || workspace.Value != settled.Custody.Workspace
                || !TryAcquireDamageJournalOwner(settled.Owner, workspace, out var lease))
                return false;
            // The existing synchronous journal owner gate also checks the live
            // native client and Shell. It confers no character mutation authority.
            using (lease)
            {
                return current() && _completionCustody.RetireRound(settled, settled.Owner, disposition);
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return false; }
    }
}
