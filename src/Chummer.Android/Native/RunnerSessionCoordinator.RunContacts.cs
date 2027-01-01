using System.Runtime.CompilerServices;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

internal sealed record Sr5RunContactsFrame(CareerSocialEntry Entry, CharacterRunContactsSnapshot? Snapshot,
    Sr5RunContactsPending? Pending = null)
{
    internal bool RequiresSavedRules { get; init; }
}
internal sealed record Sr5RunContactsReview(Sr5RunContactsFrame Frame, WorkspaceWizardCommand Command,
    CharacterRunContactsReview Selection);
internal sealed record Sr5RunContactsResolution(bool Resolved, bool Applied, bool CanRetry, string Message);

public sealed partial class RunnerSessionCoordinator
{
    private readonly IWorkspaceWizardMutationCapability? _runContactWorkspaces;
    private readonly Sr5RunContactsJournal? _runContactsJournal;
    private readonly ConditionalWeakTable<Sr5RunContactsReview, object> _runContactReviews = new();
    internal void CancelRunContactsReview(Sr5RunContactsReview? review)
    { if (review is not null) _runContactReviews.Remove(review); }
    internal bool SupportsRunContactSelection => _runContactWorkspaces is not null && _runContactsJournal is not null
        && _damageJournalOwnerAccessor is IOwnerContextLeaseAccessor && _presenter is IOwnerBoundWorkspaceRefreshPresenter;
    internal bool IsRunContactsCurrent(CareerSocialEntry entry, bool revision = true) =>
        SupportsRunContactSelection && State.Profile?.Created == true && IsBeforeRunEntryCurrent(entry, revision);

    internal bool CanRetryRunContacts(CareerSocialEntry entry, Sr5RunContactsPending pending) =>
        IsRunContactsCurrent(entry) && !pending.Resolved && pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
        && entry.Runner.ContentRevision == pending.Command.Request.ExpectedContentRevision;

    private T WithRunContactOwner<T>(CareerSocialEntry entry, bool revision, Func<IOwnerContextLease, T> action)
    {
        if (!IsRunContactsCurrent(entry, revision) || _damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor owners
            || !owners.TryAcquire(entry.Owner, out var lease)) throw new InvalidOperationException("Reopen the original saved runner and account.");
        using (lease)
        {
            if (lease.Stamp != entry.Owner || !IsRunContactsCurrent(entry, revision))
                throw new InvalidOperationException("Reopen the original saved runner and account.");
            return action(lease);
        }
    }
    private CharacterRunContactsReadResult ReadRunContacts(CareerSocialEntry entry, CancellationToken token) =>
        WithRunContactOwner(entry, true, lease => _runContactWorkspaces!.ReadWizardRunContacts(
            _damageJournalOwnerAccessor!, entry.Owner, lease, entry.Runner.WorkspaceId, entry.Runner.ContentRevision, token));

    internal async Task<Sr5RunContactsFrame> ReloadRunContactsAsync(CareerSocialEntry original, bool refreshSaved, CancellationToken token)
    {
        if (refreshSaved)
        {
            await _workspaceActivationGate.WaitAsync(token);
            try
            {
                if (!IsRunContactsCurrent(original, revision: false) || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh)
                    throw new InvalidOperationException("Reopen the original saved runner and account.");
                await refresh.LoadBeforeShellSyncAsync(original.Owner, original.Runner.WorkspaceId, token);
                if (!IsRunContactsCurrent(original, revision: false)) throw new InvalidOperationException("The selected runner changed.");
                await SyncShellAsync(token);
                NotifyChanged();
            }
            finally { _workspaceActivationGate.Release(); }
        }
        var current = CaptureBeforeRunEntry();
        if (current is null || current.Owner != original.Owner || !current.Runner.SameSelection(original.Runner))
            throw new InvalidOperationException("The selected runner changed.");
        return await LoadRunContactsAsync(current, token);
    }

    internal async Task<Sr5RunContactsFrame> LoadRunContactsAsync(CareerSocialEntry entry, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        if (!IsRunContactsCurrent(entry)) throw new InvalidOperationException("Reopen the original saved runner and account.");
        var result = await Task.Run(() =>
        {
            var pending = _runContactsJournal!.Inspect(entry.Owner, entry.Runner.WorkspaceId);
            // Recovery does not depend on current rules being available.
            if (pending is not null) return new Sr5RunContactsFrame(entry, null, pending);
            var read = ReadRunContacts(entry, token);
            if (read is not { Error: null, Snapshot: { } snapshot }
                || snapshot.WorkspaceId != entry.Runner.WorkspaceId || snapshot.ContentRevision != entry.Runner.ContentRevision)
                throw new InvalidOperationException("Contact selection could not be loaded. Reload the saved runner.");
            // An unbound runner can record a reward, but Core cannot write a contact
            // plan until the runner has retained rules. Never issue an editable snapshot.
            if (IsUnboundRunWithoutPlan(read.Outcome, snapshot))
                return new Sr5RunContactsFrame(entry, null) { RequiresSavedRules = true };
            if (read.Outcome != WorkspaceWizardOutcome.Available)
                throw new InvalidOperationException("Contact selection could not be loaded. Reload the saved runner.");
            return new Sr5RunContactsFrame(entry, snapshot);
        }, token);
        token.ThrowIfCancellationRequested();
        if (!IsRunContactsCurrent(entry)) throw new InvalidOperationException("Reopen the original saved runner and account.");
        return result;
    }

    private static bool IsUnboundRunWithoutPlan(WorkspaceWizardOutcome outcome, CharacterRunContactsSnapshot snapshot) =>
        outcome == WorkspaceWizardOutcome.Legacy && snapshot.Plan is null && !snapshot.Completed;

    internal async Task<Guid?> ReadPreparedRunRewardIdAsync(CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        // Hosts that omit the contact feature retain ordinary After Run behavior.
        if (_runContactWorkspaces is null && _runContactsJournal is null) return null;
        var entry = CaptureBeforeRunEntry();
        if (entry is null || !IsRunContactsCurrent(entry))
            throw new InvalidOperationException("Reopen the original saved runner and account.");
        var read = await Task.Run(() => ReadRunContacts(entry, token), token);
        token.ThrowIfCancellationRequested();
        if (!IsRunContactsCurrent(entry)) throw new InvalidOperationException("The selected runner changed.");
        if (read is not { Error: null, Snapshot: { } snapshot }
            || snapshot.WorkspaceId != entry.Runner.WorkspaceId || snapshot.ContentRevision != entry.Runner.ContentRevision)
            throw new InvalidOperationException("Run preparation could not be loaded. Reload the saved runner.");
        if (IsUnboundRunWithoutPlan(read.Outcome, snapshot))
            return null;
        if (read.Outcome != WorkspaceWizardOutcome.Available)
            throw new InvalidOperationException("Run preparation could not be loaded. Reload the saved runner.");
        if (snapshot.Completed || snapshot.Plan is null) return null;
        if (snapshot.Plan.RewardId == Guid.Empty)
            throw new InvalidOperationException("The prepared run identity is unavailable. Reload the saved runner.");
        return snapshot.Plan.RewardId;
    }

    internal async Task<Sr5RunContactsReview> ReviewRunContactsAsync(Sr5RunContactsFrame frame,
        Guid rewardId, IReadOnlyList<Guid> contacts, CancellationToken token)
    {
        if (!IsRunContactsCurrent(frame.Entry) || frame is not { Snapshot: { } snapshot, Pending: null })
            throw new InvalidOperationException("Reload the saved selection before reviewing.");
        var action = new WorkspaceRunContacts(rewardId, snapshot.Plan?.RewardId,
            snapshot.Plan?.ContactIds.ToArray() ?? [], contacts.ToArray());
        var request = new WorkspaceWizardRequest(snapshot.WorkspaceId, snapshot.ContentRevision, Guid.NewGuid(), action);
        var preview = await Task.Run(() =>
        {
            if (_runContactsJournal!.Inspect(frame.Entry.Owner, snapshot.WorkspaceId) is not null)
                throw new InvalidOperationException("Check the original change before reviewing another selection.");
            return WithRunContactOwner(frame.Entry, true, lease => _runContactWorkspaces!.PreviewWizardMutation(
                _damageJournalOwnerAccessor!, frame.Entry.Owner, lease, request, token));
        }, token);
        token.ThrowIfCancellationRequested();
        if (!IsRunContactsCurrent(frame.Entry) || preview is not { Outcome: WorkspaceWizardOutcome.Available,
                Command: { } command, RunContacts: { } review }
            || WorkspaceWizardTransaction.RequestDigest(command.Request) != WorkspaceWizardTransaction.RequestDigest(request)
            || review.Before.WorkspaceId != snapshot.WorkspaceId || review.Before.ContentRevision != snapshot.ContentRevision
            || review.After.RewardId != rewardId || !review.After.ContactIds.SequenceEqual(action.ContactIds)
            || !review.Selected.Select(contact => contact.ContactId).SequenceEqual(action.ContactIds))
            throw new InvalidOperationException("The selection could not be reviewed. Reload and choose current contacts.");
        var issued = new Sr5RunContactsReview(frame, command, review);
        _runContactReviews.Add(issued, new());
        return issued;
    }

    internal async Task<Sr5RunContactsResolution> ConfirmRunContactsAsync(Sr5RunContactsReview review,
        Func<bool> pageCurrent, CancellationToken token, Action? onSelectionSaved = null)
    {
        if (!_runContactReviews.Remove(review)) throw new InvalidOperationException("Review the selection again before confirming.");
        await _workspaceActivationGate.WaitAsync(token);
        try
        {
            bool Current() => !token.IsCancellationRequested && pageCurrent() && IsRunContactsCurrent(review.Frame.Entry);
            if (!Current()) throw new InvalidOperationException("The selection changed. Reload and review again.");
            var pending = await Task.Run(() => _runContactsJournal!.Begin(review.Frame.Entry.Owner, review.Command, Current), token);
            // From custody onward cancellation never creates a replacement operation.
            var result = await DispatchRunContactsAsync(review.Frame.Entry, pending, Current);
            return await FinishRunContactsAsync(review.Frame.Entry, pending, result, terminalRejection: true, token, onSelectionSaved);
        }
        finally { _workspaceActivationGate.Release(); }
    }

    private async Task<WorkspaceWizardResult> DispatchRunContactsAsync(CareerSocialEntry entry,
        Sr5RunContactsPending pending, Func<bool> current)
    {
        try
        {
            return await Task.Run(() => _runContactsJournal!.ExecuteAsync(pending, () =>
            {
                if (!current()) return new(WorkspaceWizardOutcome.Unknown);
                return WithRunContactOwner(entry, true, lease => _runContactWorkspaces!.CommitWizardMutation(
                    _damageJournalOwnerAccessor!, entry.Owner, lease, pending.Command, CancellationToken.None));
            }, CancellationToken.None));
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return new(WorkspaceWizardOutcome.Unknown); }
    }

    internal async Task<Sr5RunContactsResolution> RecoverRunContactsAsync(Sr5RunContactsFrame frame,
        bool retryOriginal, Func<bool> pageCurrent, CancellationToken token, Action? onSelectionSaved = null)
    {
        await _workspaceActivationGate.WaitAsync(token);
        try
        {
            bool Current() => !token.IsCancellationRequested && pageCurrent() && IsRunContactsCurrent(frame.Entry);
            var pending = frame.Pending ?? throw new InvalidOperationException("Reload the original change.");
            if (!Current() || !pending.Matches(frame.Entry.Owner, frame.Entry.Runner.WorkspaceId))
                throw new InvalidOperationException("Reopen the original saved runner and account.");
            var result = await Task.Run(() => _runContactsJournal!.ExecuteAsync(pending, () =>
                WithRunContactOwner(frame.Entry, true, lease => _runContactWorkspaces!.LookupWizardMutation(
                    _damageJournalOwnerAccessor!, frame.Entry.Owner, lease, pending.Command.Request, token)), token), token);
            token.ThrowIfCancellationRequested();
            if (!Current()) throw new InvalidOperationException("Reopen the original saved runner and account.");
            if (retryOriginal && result.Outcome == WorkspaceWizardOutcome.NotFound
                && CanRetryRunContacts(frame.Entry, pending))
            {
                result = await DispatchRunContactsAsync(frame.Entry, pending, Current);
                return await FinishRunContactsAsync(frame.Entry, pending, result, terminalRejection: true, token, onSelectionSaved);
            }
            return await FinishRunContactsAsync(frame.Entry, pending, result, terminalRejection: false, token, onSelectionSaved);
        }
        finally { _workspaceActivationGate.Release(); }
    }

    private async Task<Sr5RunContactsResolution> FinishRunContactsAsync(CareerSocialEntry entry,
        Sr5RunContactsPending pending, WorkspaceWizardResult result, bool terminalRejection, CancellationToken token,
        Action? onSelectionSaved)
    {
        bool applied = result.Applied && Sr5WizardReceiptRecovery.Matches(result.Receipt, pending.Command.Request,
            pending.Owner, entry.Runner.WorkspaceId, Math.Max(State.ContentRevision, result.Receipt?.CommittedRevision ?? 0));
        if (!applied && !(terminalRejection && result.Outcome == WorkspaceWizardOutcome.Rejected))
        {
            bool missing = result.Outcome == WorkspaceWizardOutcome.NotFound;
            bool revisionChanged = entry.Runner.ContentRevision != pending.Command.Request.ExpectedContentRevision;
            return new(false, false, missing && CanRetryRunContacts(entry, pending),
                missing && revisionChanged ? "This runner has changed since you confirmed the selection. No receipt was found. You can check again."
                    : "Check the original change before reviewing another selection.");
        }
        _runContactsJournal!.Complete(pending);
        if (applied && IsRunContactsCurrent(entry, revision: false))
        {
            onSelectionSaved?.Invoke();
            if (_presenter is IOwnerBoundWorkspaceRefreshPresenter refresh)
            {
                await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
                if (IsRunContactsCurrent(entry, revision: false)) { await SyncShellAsync(token); NotifyChanged(); }
            }
        }
        return new(true, applied, false, applied ? "Contact plan saved. No favors or charges were applied."
            : "The change was rejected. Reload and review the current selection.");
    }
}
