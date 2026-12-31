using System.Runtime.CompilerServices;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly Sr5DrugDoseJournal? _drugDoseJournal;
    private readonly IWorkspaceService? _drugDoseWorkspaces;
    private readonly ConditionalWeakTable<Sr5DrugDoseMutationReview, object> _drugDoseReviews = new();
    internal bool SupportsDrugDoseMutation =>
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
        _drugDoseJournal is not null && _drugDoseWorkspaces is not null && _runContactWorkspaces is not null
        && _damageJournalOwnerAccessor is IOwnerContextLeaseAccessor && _presenter is IOwnerBoundWorkspaceRefreshPresenter;
#else
        false;
#endif

    internal void CancelDrugDoseReview(Sr5DrugDoseMutationReview? review)
    { if (review is not null) _drugDoseReviews.Remove(review); }

    internal async Task ReloadDrugDoseRunnerAsync(CareerSocialEntry original, CancellationToken token)
    {
        await _workspaceActivationGate.WaitAsync(token);
        try
        {
            if (!IsDrugDoseCurrent(original, false) || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh)
                throw new InvalidOperationException("Reopen the original saved runner and account.");
            await refresh.LoadBeforeShellSyncAsync(original.Owner, original.Runner.WorkspaceId, token);
            if (!IsDrugDoseCurrent(original, false)) throw new InvalidOperationException("The selected runner changed.");
            await SyncShellAsync(token);
            NotifyChanged();
        }
        finally { _workspaceActivationGate.Release(); }
    }

#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
    // The full observation remains private. Core validates the saved clock and
    // creates its time request; Android never reconstructs lifecycle state.
    private Task<WorkspaceStoredDocument> ReadDrugDoseSavedAsync(CareerSocialEntry entry, CancellationToken token)
    {
        WorkspaceStoredDocument Read()
        {
            token.ThrowIfCancellationRequested();
            if (!IsDrugDoseCurrent(entry) || _damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor owners
                || owners.Capture() != entry.Owner || _drugDoseWorkspaces is null)
                throw new InvalidOperationException("Reopen the original saved runner and account.");
            // Retained rules require a current display read under the original
            // owner's lease. Never retry a refused observation through a weaker
            // reader. Core revalidates the actual record for preview and commit.
            var saved = WithDrugDoseOwner<WorkspaceStoredDocument?>(entry, true, lease =>
            {
                if (_drugDoseWorkspaces is IWorkspaceCurrentRuleEnvironmentReadCapability current)
                {
                    var result = current.GetCurrentDisplayWorkspace(owners, entry.Owner, lease,
                        entry.Runner.WorkspaceId, token);
                    if (!result.Success || result.Value is not { } snapshot) return null;
                    return new WorkspaceStoredDocument(snapshot.Id, snapshot.Document,
                        snapshot.ContentRevision, snapshot.SavedRevision, snapshot.LastUpdatedUtc);
                }
                var read = _drugDoseWorkspaces.GetWorkspaceObservation(entry.Owner.Owner, entry.Runner.WorkspaceId);
                return read.Success ? read.Value : null;
            });
            token.ThrowIfCancellationRequested();
            if (saved is null || owners.Capture() != entry.Owner
                || !IsDrugDoseCurrent(entry) || saved.Id != entry.Runner.WorkspaceId
                || saved.ContentRevision != entry.Runner.ContentRevision || saved.SavedRevision != saved.ContentRevision
                || !new NativeWorkspaceAuthoritySnapshot(saved.Id.Value, saved.ContentRevision, saved.SavedRevision,
                    Sha256Hex(saved.Document.Content), ComputeDocumentAuthoritySha256(saved.Document)).Matches(State))
                throw new InvalidOperationException("The saved dose clock could not be verified. Reload the runner.");
            return saved;
        }
        return _damageJournalOwnerAccessor is AndroidAccountOwnerContextAccessor android
            ? android.RunReadAsync(entry.Owner, Read, token) : Task.Run(Read, token);
    }

    internal async Task<Sr5DrugDoseMutationReview> PreviewDrugDoseApplyAsync(Sr5DrugDoseFrame frame,
        Chummer.Contracts.Characters.CharacterCareerCustomDrugPurchaseCatalogRow stack,
        WorkspaceDrugDoseTime time, WorkspaceDrugDoseTableRuling ruling, CancellationToken token)
    {
        if (!SupportsDrugDoseMutation) throw new InvalidOperationException(Sr5DrugDoseReviewContract.Unavailable);
        var dose = await ReviewDrugDoseAsync(frame, stack, token, time, ruling);
        if (!Sr5DrugDoseReviewContract.MatchesApply(dose))
            throw new InvalidOperationException(Sr5DrugDoseReviewContract.Refusal(dose));
        return await PreviewDrugDoseMutationAsync(frame, dose.Result.DrugDose!.ApplyRequest!, dose, token);
    }

    internal async Task<Sr5DrugDoseMutationReview> PreviewDrugDoseTimeAsync(Sr5DrugDoseFrame frame,
        long seconds, CancellationToken token)
    {
        if (!SupportsDrugDoseMutation || frame.Pending is not null || frame.Clock is null)
            throw new InvalidOperationException("Reload the saved game clock before reviewing time.");
        var saved = await ReadDrugDoseSavedAsync(frame.Entry, token);
        var request = WorkspaceDrugDoseLifecycle.CreateTimeRequest(saved, frame.Entry.Owner.Owner,
            new(frame.Clock.ClockId, seconds));
        return await PreviewDrugDoseMutationAsync(frame, request, null, token);
    }

    private async Task<Sr5DrugDoseMutationReview> PreviewDrugDoseMutationAsync(Sr5DrugDoseFrame frame,
        WorkspaceWizardRequest request, Sr5DrugDoseReview? dose, CancellationToken token)
    {
        if (!IsDrugDoseCurrent(frame.Entry) || frame.Pending is not null)
            throw new InvalidOperationException("Reload the original saved runner before reviewing.");
        var result = await Task.Run(() =>
        {
            if (_drugDoseJournal!.Inspect(frame.Entry.Owner, frame.Entry.Runner.WorkspaceId) is not null)
                throw new InvalidOperationException("Check the original dose change before reviewing another.");
            return WithDrugDoseOwner(frame.Entry, true, lease => _runContactWorkspaces!.PreviewWizardMutation(
                _damageJournalOwnerAccessor!, frame.Entry.Owner, lease, request, token));
        }, token);
        token.ThrowIfCancellationRequested();
        if (!IsDrugDoseCurrent(frame.Entry) || result is not { Outcome: WorkspaceWizardOutcome.Available, Command: { } command }
            || !Sr5DrugDoseReviewContract.IsMutation(command.Request.Action)
            || WorkspaceWizardTransaction.RequestDigest(command.Request) != WorkspaceWizardTransaction.RequestDigest(request))
            throw new InvalidOperationException(result.Error ?? "Core could not prepare this change. Reload and review again.");
        var issued = new Sr5DrugDoseMutationReview(frame, command, dose);
        _drugDoseReviews.Add(issued, new());
        return issued;
    }
#endif

    internal async Task<Sr5DrugDoseResolution> ConfirmDrugDoseAsync(Sr5DrugDoseMutationReview review,
        Func<bool> pageCurrent, CancellationToken token)
    {
        if (!SupportsDrugDoseMutation || !_drugDoseReviews.Remove(review))
            throw new InvalidOperationException("Review the dose change again before confirming.");
        await _workspaceActivationGate.WaitAsync(token);
        try
        {
            bool Current() => !token.IsCancellationRequested && pageCurrent() && IsDrugDoseCurrent(review.Frame.Entry);
            if (!Current()) throw new InvalidOperationException("The runner changed. Reload and review again.");
            var pending = await Task.Run(() => _drugDoseJournal!.Begin(review.Frame.Entry.Owner, review.Command, Current), token);
            // Durable intent precedes dispatch. Cancellation cannot mint another command.
            var result = await DispatchDrugDoseAsync(review.Frame.Entry, pending, Current);
            return await FinishDrugDoseAsync(review.Frame.Entry, pending, result, true, token);
        }
        finally { _workspaceActivationGate.Release(); }
    }

    private async Task<WorkspaceWizardResult> DispatchDrugDoseAsync(CareerSocialEntry entry,
        Sr5DrugDosePending pending, Func<bool> current)
    {
        try
        {
            return await Task.Run(() => _drugDoseJournal!.ExecuteAsync(pending, () =>
            {
                if (!current()) return new(WorkspaceWizardOutcome.Unknown);
                return WithDrugDoseOwner(entry, true, lease => _runContactWorkspaces!.CommitWizardMutation(
                    _damageJournalOwnerAccessor!, entry.Owner, lease, pending.Command, CancellationToken.None));
            }, CancellationToken.None));
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return new(WorkspaceWizardOutcome.Unknown); }
    }

    internal async Task<Sr5DrugDoseResolution> RecoverDrugDoseAsync(Sr5DrugDoseFrame frame,
        bool retryOriginal, Func<bool> pageCurrent, CancellationToken token)
    {
        await _workspaceActivationGate.WaitAsync(token);
        try
        {
            bool Current() => !token.IsCancellationRequested && pageCurrent() && IsDrugDoseCurrent(frame.Entry);
            var pending = frame.Pending ?? throw new InvalidOperationException("Reload the original dose change.");
            if (!SupportsDrugDoseMutation || !Current() || !pending.Matches(frame.Entry.Owner, frame.Entry.Runner.WorkspaceId))
                throw new InvalidOperationException("Reopen the original saved runner and account.");
            var result = await Task.Run(() => _drugDoseJournal!.ExecuteAsync(pending, () =>
                WithDrugDoseOwner(frame.Entry, true, lease => _runContactWorkspaces!.LookupWizardMutation(
                    _damageJournalOwnerAccessor!, frame.Entry.Owner, lease, pending.Command.Request, token)), token), token);
            token.ThrowIfCancellationRequested();
            if (!Current()) throw new InvalidOperationException("The selected runner changed.");
            if (retryOriginal && result.Outcome == WorkspaceWizardOutcome.NotFound
                && frame.Entry.Runner.ContentRevision == pending.Command.Request.ExpectedContentRevision)
            {
                result = await DispatchDrugDoseAsync(frame.Entry, pending, Current);
                return await FinishDrugDoseAsync(frame.Entry, pending, result, true, token);
            }
            return await FinishDrugDoseAsync(frame.Entry, pending, result, false, token);
        }
        finally { _workspaceActivationGate.Release(); }
    }

    private async Task<Sr5DrugDoseResolution> FinishDrugDoseAsync(CareerSocialEntry entry,
        Sr5DrugDosePending pending, WorkspaceWizardResult result, bool terminalRejection, CancellationToken token)
    {
        bool applied = result.Applied && Sr5WizardReceiptRecovery.Matches(result.Receipt, pending.Command.Request,
            pending.Owner, entry.Runner.WorkspaceId, Math.Max(State.ContentRevision, result.Receipt?.CommittedRevision ?? 0));
        if (!applied && !(terminalRejection && result.Outcome == WorkspaceWizardOutcome.Rejected))
            return new(false, false, !terminalRejection && result.Outcome == WorkspaceWizardOutcome.NotFound
                && entry.Runner.ContentRevision == pending.Command.Request.ExpectedContentRevision,
                "Check the original dose change before reviewing another.");
        _drugDoseJournal!.Complete(pending);
        bool refreshed = false;
        if (applied && IsDrugDoseCurrent(entry, false) && _presenter is IOwnerBoundWorkspaceRefreshPresenter refresh)
        {
            try
            {
                await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
                if (IsDrugDoseCurrent(entry, false) && State.ContentRevision >= result.Receipt!.CommittedRevision)
                { await SyncShellAsync(token); NotifyChanged(); refreshed = true; }
            }
            catch (Exception error) when (error is not OutOfMemoryException and not OperationCanceledException
                && !token.IsCancellationRequested)
            {
                // The receipt and durable completion are already verified. Only
                // the optional display refresh failed; retain saved/reopen feedback.
            }
        }
        return new(true, applied, false, applied
            ? refreshed ? "Dose change saved. Reopen Local play for current pools and limits."
                : "Dose change saved. Reopen the original runner and account to refresh."
            : result.Error ?? "The change was rejected. Reload and review the current runner.");
    }
}
