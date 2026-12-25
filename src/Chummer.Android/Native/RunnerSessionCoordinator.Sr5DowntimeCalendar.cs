using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal async Task ReloadUnknownSr5DowntimeCalendarAsync(Sr5DowntimeCalendarJournal applying,
        CharacterOverviewState origin, long activation, CancellationToken token)
    {
        // A typed Unknown publishes an error at the reviewed revision. Reload only
        // that original failure; ordinary receipt reads must still reject errors.
        if (applying is not { Phase: Sr5DowntimeCalendarJournalPhase.Applying, CoreRequest: { } request,
                CommittedReceipt: null }
            || !applying.IsExact()
            || request.Action is not (WorkspaceCalendarAdd or WorkspaceCalendarEdit or WorkspaceCalendarDelete)
            || _presenter is not CharacterOverviewPresenter presenter
            || LastWizardMutationResult is not { Outcome: WorkspaceWizardOutcome.Unknown, Receipt: null } result
            || origin.DisplayOwnerContext is not { IsValid: true } owner
            || origin.Session.OwnerContext != owner || applying.CoreOwnerId != owner.Owner.NormalizedValue
            || origin.WorkspaceId != request.WorkspaceId || origin.ContentRevision != request.ExpectedContentRevision
            || origin.SavedRevision != origin.ContentRevision || origin.IsDirty || origin.IsBusy
            || origin.Error is not null || origin.ConflictState is not null || activation <= 0) return;

        bool SameOperationAndSelection()
        {
            var current = State;
            return !_disposed && WizardMutationDispatched && ReferenceEquals(result, LastWizardMutationResult)
                && presenter.LastWizardMutationRequest == request
                && current.WorkspaceId == request.WorkspaceId && current.DisplayOwnerContext == owner
                && current.Session.OwnerContext == owner && IsNativePersistenceOwnerCurrent(owner)
                && CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == activation
                && current.Profile?.Created == true
                && Sr5CareerWizardCatalog.IsSr5CareerRunner(true, current.Rules?.GameEdition);
        }

        bool CanReload()
        {
            var current = State;
            return SameOperationAndSelection() && !current.IsDirty && !current.IsBusy
                && current.ConflictState is null && current.ContentRevision == request.ExpectedContentRevision
                && current.SavedRevision == current.ContentRevision
                && current.Error == (result.Error ?? "Recover the exact wizard operation before retrying.");
        }

        if (!CanReload()) return;
        await _workspaceActivationGate.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested();
            if (!CanReload()) return;
            CharacterOverviewState? refreshed = null;
            void RequireRefreshed()
            {
                token.ThrowIfCancellationRequested();
                if (refreshed is null || !SameOperationAndSelection()
                    || !IsWizardReceiptSelectionCurrent(origin, activation)
                    || !IsWizardRecoveryContextCurrent(refreshed))
                    throw new InvalidOperationException("The original Calendar runner changed during recovery.");
            }

            async Task<bool> RefreshAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!CanReload())
                    throw new InvalidOperationException("The original Calendar failure changed before recovery.");
                await RefreshAfterRunSavedWorkspaceAsync(owner, request.WorkspaceId, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                refreshed = State;
                RequireRefreshed();
                await SyncShellAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                RequireRefreshed();
                return true;
            }

            if (_client is IOwnerBoundWorkspaceRefreshObservationClient observations)
                await observations.ObserveWorkspaceRefreshAsync(owner, request.WorkspaceId, RefreshAsync, token);
            else
                await RefreshAsync(token);
            RequireRefreshed();
            NotifyChanged();
        }
        finally { _workspaceActivationGate.Release(); }
    }

    // Called only inside the authority's invocation-local display observation.
    // Read the saved bytes twice, with the shared Calendar projection between
    // them, instead of two double-read proofs around another presenter read.
    internal async Task<Sr5DowntimeCalendarPhoneLoadResult?> TryObserveSavedCalendarAsync(
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_client is not IOwnerBoundWorkspaceMutationClient bound
            || _client is not IOwnerBoundWorkspaceDisplayObservationClient { SupportsNestedDisplayObservations: true })
            return null; // Alternate clients retain the established presenter path.

        var captured = State;
        if (captured.DisplayOwnerContext is not { IsValid: true } owner
            || captured.WorkspaceId is not { } workspace)
            return Unavailable();
        long activation = CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
        bool Current() => IsWizardRecoveryContextCurrent(captured)
            && IsWizardReceiptSelectionCurrent(captured, activation)
            && captured.Session.OwnerContext == owner
            && bound.CaptureOwnerContext() == owner
            && captured.Profile?.Created == true
            && Sr5CareerWizardCatalog.IsSr5CareerRunner(true, captured.Rules?.GameEdition)
            && captured.ContentRevision > 0 && captured.SavedRevision == captured.ContentRevision;

        if (!Current()) return Unavailable();
        var before = RequireWorkspaceSnapshot(
            await bound.GetWorkspaceAsync(owner, workspace, token).ConfigureAwait(false), workspace);
        token.ThrowIfCancellationRequested();
        if (!Current() || before.ContentRevision != captured.ContentRevision
            || before.SavedRevision != captured.SavedRevision
            || before.Document.Format != WorkspaceDocumentFormat.NativeXml || before.Document.RulesetId != "sr5")
            return Unavailable();

        var editor = await Task.Run(() => CareerCalendarEditorState.ProjectSavedDocument(before), token)
            .ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!Current()) return Unavailable();
        var after = RequireWorkspaceSnapshot(
            await bound.GetWorkspaceAsync(owner, workspace, token).ConfigureAwait(false), workspace);
        token.ThrowIfCancellationRequested();
        if (!Current() || !AuthoritySnapshotsMatch(before, after)
            || before.CurrentDisplayRecordFingerprint != after.CurrentDisplayRecordFingerprint)
            return new(null, null, "The runner changed while the typed Downtime Calendar was projected.");

        var binding = Sr5DowntimeCalendarPhoneProjection.CreateBinding(
            new Sr5DowntimeCalendarWorkspaceAuthority(after.Id.Value, after.ContentRevision, after.SavedRevision,
                Sha256Hex(after.Document.Content), ComputeDocumentAuthoritySha256(after.Document)), editor);
        _ = new Sr5DowntimeCalendarDesktopSession().Bind(binding, editor);
        return new(binding, editor, null);

        static Sr5DowntimeCalendarPhoneLoadResult Unavailable()
            => new(null, null, "Downtime requires one clean, saved SR5 Career runner revision.");
    }

    internal Task<bool> ApplySr5DowntimeCalendarAsync(CareerCalendarAddRequest request,
        CancellationToken token = default)
        => ApplySr5DowntimeCalendarMutationAsync(request.WorkspaceId, request.ExpectedContentRevision,
            cancellation => _presenter.ApplyCareerCalendarAddAsync(request, cancellation), "Calendar week added.", token);

    internal Task<bool> ApplySr5DowntimeCalendarAsync(CareerCalendarEditRequest request,
        CancellationToken token = default)
        => ApplySr5DowntimeCalendarMutationAsync(request.WorkspaceId, request.ExpectedContentRevision,
            cancellation => _presenter.ApplyCareerCalendarEditAsync(request, cancellation), "Calendar week saved.", token);

    internal Task<bool> ApplySr5DowntimeCalendarAsync(CareerCalendarDeleteRequest request,
        CancellationToken token = default)
        => ApplySr5DowntimeCalendarMutationAsync(request.WorkspaceId, request.ExpectedContentRevision,
            cancellation => _presenter.ApplyCareerCalendarDeleteAsync(request, cancellation), "Calendar week deleted.", token);

    private async Task<bool> ApplySr5DowntimeCalendarMutationAsync(CharacterWorkspaceId workspace,
        long expectedRevision, Func<CancellationToken, Task> apply, string successNotice, CancellationToken token)
    {
        var original = State;
        long activation = CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
        if (original.WorkspaceId != workspace || original.ContentRevision != expectedRevision
            || !IsWizardRecoveryContextCurrent(original)
            || !IsWizardReceiptSelectionCurrent(original, activation))
            throw new InvalidOperationException("This runner changed while the calendar was open. Reopen it before saving.");

        // Keep the presenter's fresh commit admission, typed/legacy dispatch,
        // persistence and authoritative reload. No display observation spans a write.
        await apply(token).ConfigureAwait(false);
        bool SameSelection() => State.WorkspaceId == workspace
            && State.DisplayOwnerContext == original.DisplayOwnerContext
            && State.Session.OwnerContext == original.Session.OwnerContext
            && CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == activation
            && IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext);
        bool exactMutationApplied = SameSelection() && State.Error is null
            && expectedRevision < long.MaxValue && State.ContentRevision == expectedRevision + 1
            && (State.IsDirty || State.SavedRevision == State.ContentRevision);
        long appliedRevision = exactMutationApplied ? State.ContentRevision : 0;
        if (exactMutationApplied && State.IsDirty)
            await _presenter.SaveAsync(token).ConfigureAwait(false);

        bool durable = exactMutationApplied && SameSelection() && State.Error is null
            && State.ContentRevision == appliedRevision && State.SavedRevision == appliedRevision && !State.IsDirty;
        var saved = State;
        var authority = durable
            ? await TryRefreshWorkspaceAuthorityAsync(workspace, null, token).ConfigureAwait(false) : null;
        bool persisted = durable && SameSelection()
            && saved.ContentRevision == appliedRevision && saved.SavedRevision == appliedRevision
            && IsWizardRecoveryContextCurrent(saved)
            && IsWizardReceiptSelectionCurrent(saved, activation)
            && (!AndroidE2EAuthority.Enabled || authority is not null && authority.Matches(State));
        _notice = persisted ? successNotice : null;

        // Calendar does not change roster identity, commands or workflows. The
        // existing guarded path reuses only an exact, complete owner-bound shell;
        // missing/changed context still performs the normal full synchronization.
        if (persisted)
            await RefreshShellAfterCareerNonstructuralSaveAsync(original, token).ConfigureAwait(false);
        else
            await SyncShellAsync(token).ConfigureAwait(false);
        NotifyChanged();
        return persisted;
    }
}
