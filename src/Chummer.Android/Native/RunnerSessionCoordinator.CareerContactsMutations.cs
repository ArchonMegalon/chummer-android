using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

// Journal-only recovery admission. It carries no contact projection or edit authority.
internal sealed record CareerContactsRecovery(CareerSocialEntry Entry, CareerContactsPending Pending);

public sealed partial class RunnerSessionCoordinator
{
    // Root adds optional constructor injection. Missing services never admit mutations.
    private readonly ICharacterCareerContactsService? _careerContacts;
    private readonly CareerContactsJournal? _careerContactsJournal;
    private readonly ConditionalWeakTable<CareerContactsActions, object> _contactsActions = new();
    private readonly ConditionalWeakTable<CareerContactsReview, object> _contactsReviews = new();
    private readonly ConditionalWeakTable<CareerContactsRecovery, object> _contactsRecoveries = new();

    internal bool IsCareerContactsIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner)
            && _shellPresenter.State.OwnerContext == entry.Owner
            && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);

    private bool ContactsActionsCurrent(CareerContactsActions actions)
        => _contactsActions.TryGetValue(actions, out _) && IsCareerContactsScreenCurrent(actions.Screen);

    private T WithContactsOwner<T>(CareerSocialEntry entry, bool exactRevision, Func<T> action)
    {
        // Journal-only custody. Core service calls acquire their own exact original
        // stamp after this synchronous lease is disposed; Android forbids nesting.
        if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority
            || !authority.TryAcquire(entry.Owner, out var lease))
            throw new InvalidOperationException("The contact owner changed.");
        using (lease)
        {
            if (lease.Stamp != entry.Owner || !IsCareerContactsIdentityCurrent(entry)
                || State.ConflictState is not null
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
                || exactRevision && !IsCareerSocialEntryCurrent(entry))
                throw new InvalidOperationException("The contact selection changed.");
            return action();
        }
    }

    internal Task<CareerContactsActions?> LoadCareerContactsActionsAsync(CareerContactsScreen screen,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerContactsActions?>(async () =>
    {
        if (!currentPage() || !IsCareerContactsScreenCurrent(screen)
            || _careerContacts is null || _careerContactsJournal is null) return null;
        var pending = await Task.Run(() => WithContactsOwner(screen.Entry, true,
            () => _careerContactsJournal.Read(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId)), token);
        if (!currentPage() || !IsCareerContactsScreenCurrent(screen) || token.IsCancellationRequested) return null;
        var actions = new CareerContactsActions(screen, pending);
        _contactsActions.Add(actions, new());
        return actions;
    }, token);

    internal Task<CareerContactsRecovery?> LoadCareerContactsRecoveryAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerContactsRecovery?>(async () =>
    {
        if (!Current() || _careerContacts is null || _careerContactsJournal is null) return null;
        var pending = await Task.Run(() => WithContactsOwner(entry, true, () =>
        {
            token.ThrowIfCancellationRequested();
            return _careerContactsJournal.Read(entry.Owner, entry.Runner.WorkspaceId);
        }), token);
        if (!Current() || pending is null) return null;
        var recovery = new CareerContactsRecovery(entry, pending);
        _contactsRecoveries.Add(recovery, new());
        return recovery;

        bool Current() => !token.IsCancellationRequested && currentPage()
            && IsCareerContactsIdentityCurrent(entry) && IsCareerSocialEntryCurrent(entry);
    }, token);

    internal Task<CareerContactsReview?> PreviewCareerContactsAsync(CareerContactsActions actions,
        CharacterCareerContactChange change, Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerContactsReview?>(async () =>
    {
        if (!currentPage() || !ContactsActionsCurrent(actions) || actions.Pending is not null) return null;
        var entry = actions.Screen.Entry;
        var preview = await Task.Run(() =>
        {
            bool clear = WithContactsOwner(entry, true, () =>
            {
                token.ThrowIfCancellationRequested();
                return _careerContactsJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is null;
            });
            if (!clear) return null;
            token.ThrowIfCancellationRequested();
            var request = new CharacterCareerContactsRequest(entry.Runner.WorkspaceId, Guid.NewGuid(), change);
            var result = _careerContacts!.Preview(entry.Owner, request);
            return result.Outcome == CharacterCareerContactsOutcome.Available
                && result.Preview?.Command.Request == request ? result.Preview : null;
        }, token);
        if (!currentPage() || !ContactsActionsCurrent(actions) || token.IsCancellationRequested
            || preview is null || preview.Command.ExplicitlyConfirmed
            || !CharacterCareerContactsTransaction.IsBoundCommand(preview.Command)
            || preview.Command.ExpectedPreviewDigest != preview.PreviewDigest
            || !CharacterCareerContactsTransaction.IsDigest(preview.PreviewDigest)
            || preview.Command.Binding.OwnerId != entry.Owner.Owner.NormalizedValue
            || preview.Command.Binding.WorkspaceRevision != entry.Runner.SavedRevision) return null;
        var pending = new CareerContactsPending(preview.Command,
            CharacterCareerContactsTransaction.CommandDigest(preview.Command), entry.Owner.Owner.IsLocalSingleUser);
        // The actual contract requires the unconfirmed command on disk before showing confirmation.
        await Task.Run(() => WithContactsOwner(entry, true, () =>
        {
            token.ThrowIfCancellationRequested();
            _careerContactsJournal!.CreateReview(pending);
            return true;
        }), token);
        if (!currentPage() || !ContactsActionsCurrent(actions) || token.IsCancellationRequested) return null;
        var review = new CareerContactsReview(actions, preview, pending);
        _contactsReviews.Add(review, new());
        return review;
    }, token);

    internal Task<bool> CancelCareerContactsReviewAsync(CareerContactsReview review,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync(async () =>
    {
        if (!currentPage() || !IsCareerContactsIdentityCurrent(review.Actions.Screen.Entry)
            || !_contactsReviews.TryGetValue(review, out _)) return false;
        _contactsReviews.Remove(review);
        return await DiscardContactsReviewAsync(review.Actions.Screen.Entry, review.Pending, token);
    }, token);

    private Task<bool> DiscardContactsReviewAsync(CareerSocialEntry entry, CareerContactsPending pending,
        CancellationToken token) => Task.Run(() => WithContactsOwner(entry, false, () =>
    {
        token.ThrowIfCancellationRequested();
        if (pending.Command.ExplicitlyConfirmed) return false;
        _careerContactsJournal!.ClearResolved(pending);
        return true;
    }), token);

    internal Task<CareerContactsResolution?> ConfirmCareerContactsAsync(CareerContactsReview review,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerContactsResolution?>(async () =>
    {
        if (!currentPage() || !ContactsActionsCurrent(review.Actions)
            || !_contactsReviews.TryGetValue(review, out _)) return null;
        token.ThrowIfCancellationRequested();
        _contactsReviews.Remove(review); // A retained button can never submit this review twice.
        var entry = review.Actions.Screen.Entry;
        var command = review.Preview.Command with { ExplicitlyConfirmed = true };
        var pending = new CareerContactsPending(command,
            CharacterCareerContactsTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
        await Task.Run(() => WithContactsOwner(entry, true, () =>
        {
            token.ThrowIfCancellationRequested();
            _careerContactsJournal!.Confirm(review.Pending, pending);
            return true;
        }), token);
        if (!currentPage() || !ContactsActionsCurrent(review.Actions) || token.IsCancellationRequested)
            return new(CareerContactsStatus.Pending, entry, pending);
        try
        {
            await Task.Run(() =>
            {
                WithContactsOwner(entry, true, () =>
                {
                    token.ThrowIfCancellationRequested();
                    if (_careerContactsJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                        throw new InvalidOperationException("Contact recovery changed before dispatch.");
                    return true;
                });
                token.ThrowIfCancellationRequested();
                return _careerContacts!.Commit(entry.Owner, command, token);
            });
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Thrown/canceled/unknown responses may have committed. The only next call is exact Lookup.
        }
        return await ResolveCareerContactsAsync(entry, pending, currentPage, token);
    }, token);

    internal Task<CareerContactsResolution?> RecoverCareerContactsAsync(CareerContactsActions actions,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerContactsResolution?>(async () =>
    {
        if (!currentPage() || !ContactsActionsCurrent(actions) || actions.Pending is not { } pending) return null;
        _contactsActions.Remove(actions);
        return await RecoverContactsPendingAsync(actions.Screen.Entry, pending, currentPage, token);
    }, token);

    internal Task<CareerContactsResolution?> RecoverCareerContactsAsync(CareerContactsRecovery recovery,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerContactsResolution?>(async () =>
    {
        if (token.IsCancellationRequested || !currentPage()
            || !_contactsRecoveries.TryGetValue(recovery, out _)
            || !IsCareerContactsIdentityCurrent(recovery.Entry)
            || !IsCareerSocialEntryCurrent(recovery.Entry)) return null;
        _contactsRecoveries.Remove(recovery);
        return await RecoverContactsPendingAsync(recovery.Entry, recovery.Pending, currentPage, token);
    }, token);

    private async Task<CareerContactsResolution> RecoverContactsPendingAsync(CareerSocialEntry entry,
        CareerContactsPending pending, Func<bool> currentPage, CancellationToken token)
    {
        if (!pending.Command.ExplicitlyConfirmed)
        {
            // Cold unconfirmed reviews are discard-only. No automatic preview, confirmation or commit.
            await DiscardContactsReviewAsync(entry, pending, token);
            return new(CareerContactsStatus.NotApplied, entry, null);
        }
        return await ResolveCareerContactsAsync(entry, pending, currentPage, token);
    }

    private async Task<CareerContactsResolution> ResolveCareerContactsAsync(CareerSocialEntry entry,
        CareerContactsPending pending, Func<bool> currentPage, CancellationToken token)
    {
        var unresolved = new CareerContactsResolution(CareerContactsStatus.Pending, entry, pending);
        if (!currentPage() || !IsCareerContactsIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() =>
            {
                bool matches = WithContactsOwner(entry, false, () =>
                    pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    && _careerContactsJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) == pending);
                if (!matches) return new CharacterCareerContactsResult(CharacterCareerContactsOutcome.Conflict);
                return _careerContacts!.Lookup(entry.Owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest);
            });
            if (!currentPage() || !IsCareerContactsIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            bool saved = result.Outcome is CharacterCareerContactsOutcome.Applied or CharacterCareerContactsOutcome.Replayed
                && receipt is not null && receipt.Command == pending.Command && receipt.CommandDigest == pending.CommandDigest
                && CharacterCareerContactsTransaction.IsCoherent(receipt);
            bool notApplied = result.Outcome == CharacterCareerContactsOutcome.NotFound && receipt is null;
            if ((!saved && !notApplied)
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            // Commit already saved atomically. The actual presenter reloads a complete
            // admitted Career overview; no receipt revision is publication authority.
            if (_presenter is IOwnerBoundCareerContactsRefreshPresenter contactsRefresh)
                await contactsRefresh.LoadCareerContactsAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            else if (_presenter is IOwnerBoundWorkspaceRefreshPresenter refresh)
                await refresh.LoadAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            else return unresolved;
            if (!currentPage() || !IsCareerContactsIdentityCurrent(entry)
                || CaptureCareerSocialEntry() is not { } fresh
                || fresh.Owner != entry.Owner || !fresh.Runner.SameSelection(entry.Runner)
                || saved && fresh.Runner.SavedRevision < receipt!.CommittedWorkspaceRevision) return unresolved;
            // The refresh may advance the saved revision before the roster sync fails.
            // Keep the original operation pending and readable on that same selection.
            unresolved = unresolved with { Entry = fresh };
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || !IsCareerContactsIdentityCurrent(entry)) return unresolved;
            // Verify the saved Contacts projection before retiring the only pending evidence.
            var readback = await LoadCareerContactsAsync(fresh, currentPage, token);
            if (readback is null || !currentPage() || !IsCareerSocialEntryCurrent(fresh)) return unresolved;
            if (saved && readback.Authority.SavedRevision == receipt!.CommittedWorkspaceRevision
                && readback.Authority.PayloadSha256 != receipt.CharacterPayloadDigestAfter) return unresolved;
            await Task.Run(() => WithContactsOwner(fresh, true, () =>
            {
                token.ThrowIfCancellationRequested();
                _careerContactsJournal!.ClearResolved(pending);
                return true;
            }));
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)) return unresolved;
            NotifyChanged();
            return new(saved ? CareerContactsStatus.Saved : CareerContactsStatus.NotApplied,
                fresh, null, saved ? receipt : null);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }
}
