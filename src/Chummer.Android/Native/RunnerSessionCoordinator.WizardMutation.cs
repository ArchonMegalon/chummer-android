using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Presentation;
namespace Chummer.Android.Native;
public sealed partial class RunnerSessionCoordinator
{
    private ICharacterOverviewWizardMutationPresenter? WizardPresenter => _presenter as ICharacterOverviewWizardMutationPresenter;
    public WorkspaceWizardResult? LastWizardMutationResult => WizardPresenter?.LastWizardMutationResult;
    public void ResetWizardMutationObservation() => WizardPresenter?.ResetWizardMutationObservation();
    public bool WizardMutationDispatched => WizardPresenter?.WizardMutationDispatched ?? true;

    internal event Action<WorkspaceWizardRequest, WorkspaceWizardResult>? CalendarMutationResultObserved
    {
        add { if (WizardPresenter is { } presenter) presenter.CalendarMutationResultObserved += value; }
        remove { if (WizardPresenter is { } presenter) presenter.CalendarMutationResultObserved -= value; }
    }

    // A durable typed receipt acknowledges this operation, not a refreshed Calendar projection.
    // The presenter may still show the reviewed revision while its authoritative reload runs.
    internal bool IsRecordedCalendarMutationCurrent(WorkspaceWizardRequest request,
        WorkspaceWizardResult? result, OwnerContextStamp? originalOwner, string? journalOwnerId)
    {
        var current = State;
        return !_disposed && result?.Applied == true && result.Receipt is { } receipt
            && request.Action is (WorkspaceCalendarAdd or WorkspaceCalendarEdit or WorkspaceCalendarDelete)
            && originalOwner is { IsValid: true } owner
            && journalOwnerId == owner.Owner.NormalizedValue
            && _client is IOwnerBoundWorkspaceMutationClient bound && bound.CaptureOwnerContext() == owner
            && current.DisplayOwnerContext == owner && current.Session.OwnerContext == owner
            && current.WorkspaceId == request.WorkspaceId
            && current.Profile?.Created == true
            && Sr5CareerWizardCatalog.IsSr5CareerRunner(true, current.Rules?.GameEdition)
            && !current.IsDirty && current.ConflictState is null
            && current.SavedRevision == current.ContentRevision
            && (current.ContentRevision == request.ExpectedContentRevision
                || current.ContentRevision == receipt.CommittedRevision)
            && request.ExpectedContentRevision < long.MaxValue
            && receipt.CommittedRevision == request.ExpectedContentRevision + 1
            && Sr5WizardReceiptRecovery.Matches(receipt, request, journalOwnerId,
                request.WorkspaceId, receipt.CommittedRevision);
    }

    internal async Task<Sr5DowntimeCalendarPhoneLoadResult?> TryObserveCommittedCalendarAsync(
        WorkspaceWizardRequest request, WorkspaceWizardResult? result, OwnerContextStamp? originalOwner,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var captured = State;
        if (result?.Applied != true || result.Receipt is not { } receipt
            || request.Action is not (WorkspaceCalendarAdd or WorkspaceCalendarEdit or WorkspaceCalendarDelete)
            || originalOwner is not { IsValid: true } owner
            || _client is not IOwnerBoundWorkspaceMutationClient bound
            || _client is not IOwnerBoundWorkspaceDisplayObservationClient { SupportsNestedDisplayObservations: true })
            return null;

        bool Current() => IsWizardRecoveryContextCurrent(captured)
            && captured.DisplayOwnerContext == owner && captured.Session.OwnerContext == owner
            && captured.WorkspaceId == request.WorkspaceId
            && captured.ContentRevision == receipt.CommittedRevision
            && captured.SavedRevision == receipt.CommittedRevision
            && captured.Profile?.Created == true
            && Sr5CareerWizardCatalog.IsSr5CareerRunner(true, captured.Rules?.GameEdition)
            && bound.CaptureOwnerContext() == owner
            && ReferenceEquals(result, LastWizardMutationResult);

        if (!Current() || !Sr5WizardReceiptRecovery.Matches(receipt, request,
                owner.Owner.NormalizedValue, request.WorkspaceId, captured.ContentRevision))
            return new(null, null, "The saved Calendar result no longer matches the original runner.");

        // Both reads still admit the live owner, exact saved document, continuation
        // and frozen archives. Project Calendar once from those admitted bytes;
        // do not run two nested double-reads plus another receipt lookup.
        var before = RequireWorkspaceSnapshot(
            await bound.GetWorkspaceAsync(owner, request.WorkspaceId, token).ConfigureAwait(false), request.WorkspaceId);
        token.ThrowIfCancellationRequested();
        if (!Current() || before.ContentRevision != receipt.CommittedRevision
            || before.SavedRevision != receipt.CommittedRevision
            || before.Document.Format != WorkspaceDocumentFormat.NativeXml || before.Document.RulesetId != "sr5"
            || WorkspaceWizardTransaction.Hash(before.Document.Content) != receipt.PayloadDigest
            || !WorkspaceWizardTransaction.ValidLedger(before.Id, before.ContentRevision,
                before.Document.AuxiliaryState.WorkspaceWizardReceipts)
            || before.Document.AuxiliaryState.WorkspaceWizardReceipts?.Any(
                saved => saved == receipt) != true)
            return new(null, null, "The saved Calendar receipt does not match the current document.");

        var editor = await Task.Run(() => CareerCalendarEditorState.ProjectSavedDocument(before), token).ConfigureAwait(false);
        var after = RequireWorkspaceSnapshot(
            await bound.GetWorkspaceAsync(owner, request.WorkspaceId, token).ConfigureAwait(false), request.WorkspaceId);
        token.ThrowIfCancellationRequested();
        string expectedSource = request.Action switch
        {
            WorkspaceCalendarAdd add => add.SourceAuthorityDigest,
            WorkspaceCalendarEdit edit => edit.SourceAuthorityDigest,
            WorkspaceCalendarDelete delete => delete.SourceAuthorityDigest,
            _ => string.Empty
        };
        if (!Current() || !AuthoritySnapshotsMatch(before, after)
            || before.CurrentDisplayRecordFingerprint != after.CurrentDisplayRecordFingerprint
            || editor.SourceAuthorityDigest != expectedSource)
            return new(null, null, "The runner changed while the typed Downtime Calendar was projected.");

        var binding = Sr5DowntimeCalendarPhoneProjection.CreateBinding(
            new Sr5DowntimeCalendarWorkspaceAuthority(after.Id.Value, after.ContentRevision, after.SavedRevision,
                Sha256Hex(after.Document.Content), ComputeDocumentAuthoritySha256(after.Document)), editor);
        _ = new Sr5DowntimeCalendarDesktopSession().Bind(binding, editor);
        return new(binding, editor, null) { CommittedResult = result };
    }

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
