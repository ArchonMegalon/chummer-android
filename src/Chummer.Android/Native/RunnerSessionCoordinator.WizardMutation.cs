using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
namespace Chummer.Android.Native;
public sealed partial class RunnerSessionCoordinator
{
    private ICharacterOverviewWizardMutationPresenter? WizardPresenter => _presenter as ICharacterOverviewWizardMutationPresenter;
    public WorkspaceWizardResult? LastWizardMutationResult => WizardPresenter?.LastWizardMutationResult;
    public void ResetWizardMutationObservation() => WizardPresenter?.ResetWizardMutationObservation();
    public bool WizardMutationDispatched => WizardPresenter?.WizardMutationDispatched ?? true;
    internal bool IsWizardRecoveryContextCurrent(CharacterOverviewState captured)
    {
        var current = State;
        return !_disposed && captured.WorkspaceId is not null
            && captured.WorkspaceId == current.WorkspaceId
            && captured.DisplayOwnerContext == current.DisplayOwnerContext
            && captured.Session.OwnerContext == current.Session.OwnerContext
            && captured.ContentRevision == current.ContentRevision
            && captured.SavedRevision == current.SavedRevision
            && !current.IsDirty && !current.IsBusy && current.Error is null
            && current.ConflictState is null;
    }
    // A verified receipt can outlive its write revision, never its owner or
    // selection. Callers still bind each read/fence to a fresh exact context.
    internal bool IsWizardReceiptSelectionCurrent(CharacterOverviewState captured, long activation)
    {
        var current = State;
        return captured.DisplayOwnerContext is { IsValid: true } owner
            && captured.Session.OwnerContext == owner
            && current.DisplayOwnerContext == owner && current.Session.OwnerContext == owner
            && captured.WorkspaceId is not null && captured.WorkspaceId == current.WorkspaceId
            && CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == activation
            && IsNativePersistenceOwnerCurrent(owner) && IsWizardRecoveryContextCurrent(current);
    }

    // A later matching skill and expense cannot prove that the local operation
    // committed. Ask the original typed store for its exact, owner-bound receipt.
    internal async Task<Func<bool>?> VerifySavedActiveSkillAsync(
        CharacterWorkspaceId workspace, long originalRevision, long displayedRevision,
        WorkspaceActiveSkillAdvance action, CancellationToken token)
    {
        var captured = State;
        if (captured.DisplayOwnerContext is not { IsValid: true } owner
            || captured.WorkspaceId != workspace || captured.ContentRevision != displayedRevision
            || originalRevision <= 0 || originalRevision >= long.MaxValue
            || displayedRevision <= originalRevision + 1 || !action.Confirmed) return null;
        long activation = CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
        bool Current() => activation > 0 && IsWizardReceiptSelectionCurrent(captured, activation)
            && IsWizardRecoveryContextCurrent(captured) && State.ContentRevision == displayedRevision
            && State.SavedRevision == displayedRevision && State.DisplayOwnerContext == owner;
        if (!Current()) return null;

        var operation = Chummer.Application.Workspaces.WorkspaceWizardTransaction.OperationIdentity(
            workspace, originalRevision, action);
        var request = new WorkspaceWizardRequest(workspace, originalRevision, operation, action);
        var found = await LookupWizardMutationAsync(request, token, owner.Owner.NormalizedValue)
            .ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (found.Outcome != WorkspaceWizardOutcome.Replayed || !Current()
            || !Sr5WizardReceiptRecovery.Matches(found.Receipt, request, owner.Owner.NormalizedValue,
                workspace, displayedRevision)) return null;
        return Current;
    }

    public async Task<WorkspaceWizardResult> LookupWizardMutationAsync(WorkspaceWizardRequest request, CancellationToken token, string? expectedOwnerId = null)
    {
        token.ThrowIfCancellationRequested();
        var captured = State;
        if (WizardPresenter is not { } presenter || !IsWizardRecoveryContextCurrent(captured)
            || captured.WorkspaceId != request.WorkspaceId
            || expectedOwnerId is not null && expectedOwnerId != captured.DisplayOwnerContext?.Owner.NormalizedValue)
            return new(WorkspaceWizardOutcome.Rejected, Error: "The current runner cannot recover this operation.");
        var result = await presenter.LookupWizardMutationAsync(request, token, expectedOwnerId);
        token.ThrowIfCancellationRequested();
        if (!IsWizardRecoveryContextCurrent(captured)
            || result.Applied && !Sr5WizardReceiptRecovery.Matches(result.Receipt, request,
                expectedOwnerId ?? captured.DisplayOwnerContext?.Owner.NormalizedValue, request.WorkspaceId, captured.ContentRevision))
            return new(WorkspaceWizardOutcome.Rejected, Error: "The saved operation could not be verified for the current owner and runner.");
        return result;
    }
}

// A Core receipt proves a historical commit, not the postcondition of today's
// snapshot. Reuse Core's receipt validation and bind it to the retained request.
internal static class Sr5WizardReceiptRecovery
{
    internal static bool Matches(WorkspaceWizardReceipt? receipt, WorkspaceWizardRequest? request,
        string? ownerId, CharacterWorkspaceId workspaceId, long currentRevision)
        => receipt is not null && request is not null && !string.IsNullOrWhiteSpace(ownerId)
            && Chummer.Application.Workspaces.WorkspaceWizardTransaction.Valid(request)
            && request.WorkspaceId == workspaceId && receipt.WorkspaceId == workspaceId
            && receipt.OwnerId == ownerId && receipt.OperationId == request.OperationId
            && receipt.PreviousRevision == request.ExpectedContentRevision
            && receipt.CommandDigest == Chummer.Application.Workspaces.WorkspaceWizardTransaction.RequestDigest(request)
            && Chummer.Application.Workspaces.WorkspaceWizardTransaction.ValidLedger(workspaceId, currentRevision, [receipt]);
}
