using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Root owns constructor/DI wiring. Missing dependencies fail closed, including recovery.
    private readonly ICharacterCareerComplexFormLearningService? _careerComplexFormLearning;
    private readonly CareerComplexFormLearningJournal? _careerComplexFormLearningJournal;
    private readonly ConditionalWeakTable<CareerComplexFormLearningScreen, string> _complexFormLearningScreens = new();
    private readonly ConditionalWeakTable<CareerComplexFormLearningReview, string> _complexFormLearningReviews = new();

    private CareerComplexFormLearningReview? _activeComplexFormLearningReview;

    internal bool IsCareerComplexFormLearningIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner)
            && _shellPresenter.State.OwnerContext == entry.Owner
            && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);

    private bool ComplexFormLearningScreenCurrent(CareerComplexFormLearningScreen screen)
        => _complexFormLearningScreens.TryGetValue(screen, out var identity) && IsCareerSocialEntryCurrent(screen.Entry)
            && identity == CareerComplexFormLearningModel.CatalogIdentity(screen.Catalog);

    private T WithComplexFormLearningOwner<T>(CareerSocialEntry entry, bool exactRevision, Func<T> action, bool serviceOwnsLease5703 = false)
    {
        if (serviceOwnsLease5703 && _careerComplexFormLearning is IOwnerBoundCharacterCareerComplexFormLearningService5703)
        {
            if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor boundOwners || boundOwners.Capture() != entry.Owner || !IsCareerComplexFormLearningIdentityCurrent(entry)
                || State.ConflictState is not null
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
                || exactRevision && !IsCareerSocialEntryCurrent(entry))
                throw new InvalidOperationException("The complex form learning selection changed.");
            return action();
        }
        if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority
            || !authority.TryAcquire(entry.Owner, out var lease))
            throw new InvalidOperationException("The complex form learning owner changed.");
        using (lease)
        {
            if (lease.Stamp != entry.Owner || !IsCareerComplexFormLearningIdentityCurrent(entry)
                || State.ConflictState is not null
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
                || exactRevision && !IsCareerSocialEntryCurrent(entry))
                throw new InvalidOperationException("The complex form learning selection changed.");
            return action();
        }
    }

    internal Task<CareerComplexFormLearningScreen?> LoadCareerComplexFormLearningAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerComplexFormLearningScreen?>(async () =>
    {
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry)
            || _careerComplexFormLearning is null || _careerComplexFormLearningJournal is null) return null;
        Interlocked.Exchange(ref _activeComplexFormLearningReview, null);
        var screen = await Task.Run(() => WithComplexFormLearningOwner(entry, true, () =>
        {
            token.ThrowIfCancellationRequested();
            var pending = _careerComplexFormLearningJournal.Read(entry.Owner, entry.Runner.WorkspaceId);
            // Pending recovery never requires the old source/profile/catalog to remain available.
            if (pending is not null) return new CareerComplexFormLearningScreen(entry, pending);
            if (!currentPage()) return null;
            var result = _careerComplexFormLearning is IOwnerBoundCharacterCareerComplexFormLearningService5703 bound
                    ? bound.Catalog(entry.Owner,
                new(entry.Runner.WorkspaceId, entry.Runner.SavedRevision))
                    : _careerComplexFormLearning!.Catalog(entry.Owner.Owner,
                new(entry.Runner.WorkspaceId, entry.Runner.SavedRevision));
            if (result.Outcome != CharacterCareerComplexFormLearningOutcome.Available || result.Catalog is not { } catalog)
                return new CareerComplexFormLearningScreen(entry, null, Blocker: result.Error);
            return CareerComplexFormLearningModel.Matches(catalog, entry) ? new CareerComplexFormLearningScreen(entry, null, catalog) : null;
        }, serviceOwnsLease5703: true), token);
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
        if (screen is null) return null;
        _complexFormLearningScreens.Add(screen, CareerComplexFormLearningModel.CatalogIdentity(screen.Catalog));
        return screen;
    }, token);

    // Only an actual row from this issued canonical catalog can request a preview.
    internal Task<CareerComplexFormLearningPreviewState?> PreviewCareerComplexFormLearningAsync(CareerComplexFormLearningScreen screen,
        CharacterCareerComplexFormLearningCatalogEntry selection, DateTime expenseDateLocal,
        Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerComplexFormLearningPreviewState?>(async () =>
    {
        if (!currentPage() || !ComplexFormLearningScreenCurrent(screen) || screen.Pending is not null
            || screen.Catalog is not { } catalog) return null;
        // Every new selection attempt invalidates previous reviews, including blocked rows and A -> B -> A.
        Interlocked.Exchange(ref _activeComplexFormLearningReview, null);
        if (!catalog.Entries.Any(x => ReferenceEquals(x, selection))
            || !CareerComplexFormLearningModel.CanReview(selection)) return null;
        var entry = screen.Entry;
        CharacterCareerComplexFormLearningRequest? request = null;
        var result = await Task.Run(() => WithComplexFormLearningOwner(entry, true, () =>
        {
            token.ThrowIfCancellationRequested();
            if (!currentPage() || _careerComplexFormLearningJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is not null)
                return null;
            request = new(entry.Runner.WorkspaceId, Guid.NewGuid(), selection.SourceId,
                expenseDateLocal, CatalogBinding: catalog.Binding);
            return _careerComplexFormLearning is IOwnerBoundCharacterCareerComplexFormLearningService5703 bound
                    ? bound.Preview(entry.Owner, request)
                    : _careerComplexFormLearning!.Preview(entry.Owner.Owner, request);
        }, serviceOwnsLease5703: true), token);
        if (!currentPage() || !ComplexFormLearningScreenCurrent(screen) || token.IsCancellationRequested || result is null)
            return null;
        if (result.Outcome != CharacterCareerComplexFormLearningOutcome.Available || result.Preview is not { } preview)
            return new(result.Outcome, Blocker: result.Error);
        if (request is null || !CareerComplexFormLearningModel.Matches(preview, request, screen, selection))
            return new(CharacterCareerComplexFormLearningOutcome.Conflict);
        var review = new CareerComplexFormLearningReview(screen, preview);
        _complexFormLearningReviews.Add(review, CareerComplexFormLearningModel.PreviewIdentity(preview));
        Interlocked.Exchange(ref _activeComplexFormLearningReview, review);
        return new(CharacterCareerComplexFormLearningOutcome.Available, review);
    }, token);

    internal void CancelCareerComplexFormLearning(CareerComplexFormLearningReview review)
    {
        _complexFormLearningReviews.Remove(review);
        Interlocked.CompareExchange(ref _activeComplexFormLearningReview, null, review);
        // Never clears durable, unresolved intent.
    }

    internal Task<CareerComplexFormLearningResolution?> ConfirmCareerComplexFormLearningAsync(CareerComplexFormLearningReview review,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerComplexFormLearningResolution?>(async () =>
    {
        if (!currentPage() || !ComplexFormLearningScreenCurrent(review.Screen)
            || !ReferenceEquals(Volatile.Read(ref _activeComplexFormLearningReview), review)
            || !_complexFormLearningReviews.TryGetValue(review, out var identity)
            || identity != CareerComplexFormLearningModel.PreviewIdentity(review.Preview)) return null;
        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(Interlocked.CompareExchange(ref _activeComplexFormLearningReview, null, review), review)) return null;
        _complexFormLearningReviews.Remove(review); // A second tap can never dispatch this review.
        var entry = review.Screen.Entry;
        var command = review.Preview.Command with { ExplicitlyConfirmed = true };
        var pending = new CareerComplexFormLearningPending(command,
            CharacterCareerComplexFormLearningTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
        await Task.Run(() => WithComplexFormLearningOwner(entry, true, () =>
        {
            token.ThrowIfCancellationRequested();
            if (!currentPage()) throw new OperationCanceledException();
            _careerComplexFormLearningJournal!.Create(pending);
            return true;
        }), token);
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested)
            return new(CareerComplexFormLearningStatus.Pending, entry, pending);
        try
        {
            await Task.Run(() => WithComplexFormLearningOwner(entry, true, () =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage() || _careerComplexFormLearningJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    throw new InvalidOperationException("Complex form learning recovery changed before dispatch.");
                return _careerComplexFormLearning is IOwnerBoundCharacterCareerComplexFormLearningService5703 bound
                    ? bound.Commit(entry.Owner, command, token)
                    : _careerComplexFormLearning!.Commit(entry.Owner.Owner, command, token);
            }, serviceOwnsLease5703: true));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Cancellation/response loss is ambiguous. Recovery only looks up this exact operation.
        }
        return await ResolveComplexFormLearningAsync(entry, pending, currentPage, token);
    }, token);

    internal Task<CareerComplexFormLearningResolution?> RecoverCareerComplexFormLearningAsync(CareerComplexFormLearningScreen screen,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerComplexFormLearningResolution?>(async () =>
    {
        if (!currentPage() || !ComplexFormLearningScreenCurrent(screen) || screen.Pending is not { } pending) return null;
        var retained = await Task.Run(() => WithComplexFormLearningOwner(screen.Entry, true,
            () => _careerComplexFormLearningJournal!.Read(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId)), token);
        if (retained != pending || !currentPage() || !ComplexFormLearningScreenCurrent(screen)) return null;
        return await ResolveComplexFormLearningAsync(screen.Entry, pending, currentPage, token);
    }, token);

    private async Task<CareerComplexFormLearningResolution> ResolveComplexFormLearningAsync(CareerSocialEntry entry,
        CareerComplexFormLearningPending pending, Func<bool> currentPage, CancellationToken token)
    {
        var unresolved = new CareerComplexFormLearningResolution(CareerComplexFormLearningStatus.Pending, entry, pending);
        if (!currentPage() || !IsCareerComplexFormLearningIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() => WithComplexFormLearningOwner(entry, false, () =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage() || !pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    || _careerComplexFormLearningJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    return new CharacterCareerComplexFormLearningResult(CharacterCareerComplexFormLearningOutcome.Conflict);
                return _careerComplexFormLearning is IOwnerBoundCharacterCareerComplexFormLearningService5703 bound
                    ? bound.Lookup(entry.Owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest)
                    : _careerComplexFormLearning!.Lookup(entry.Owner.Owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest);
            }, serviceOwnsLease5703: true));
            if (!currentPage() || !IsCareerComplexFormLearningIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            // Exact canonical history proof remains authoritative after unrelated later saves.
            // Never compare the current whole payload with this older receipt payload digest.
            bool saved = result.Outcome is CharacterCareerComplexFormLearningOutcome.Applied or CharacterCareerComplexFormLearningOutcome.Replayed
                && receipt is not null && receipt.Command == pending.Command && receipt.CommandDigest == pending.CommandDigest
                && CharacterCareerComplexFormLearningTransaction.IsCoherent(receipt);
            bool notApplied = result.Outcome == CharacterCareerComplexFormLearningOutcome.NotFound && receipt is null
                && result.CurrentWorkspaceRevision is { } observedRevision
                && observedRevision >= pending.Command.Binding.WorkspaceRevision;
            if ((!saved && !notApplied) || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!currentPage() || !IsCareerComplexFormLearningIdentityCurrent(entry)
                || CaptureCareerSocialEntry() is not { } fresh
                || fresh.Owner != entry.Owner || !fresh.Runner.SameSelection(entry.Runner)
                || fresh.Runner.SavedRevision < (saved ? receipt!.CommittedWorkspaceRevision
                    : result.CurrentWorkspaceRevision!.Value)) return unresolved;
            // Stop waiting can interrupt shell sync. The next journal read needs the
            // revision we just loaded, even while the original operation is pending.
            unresolved = unresolved with { Entry = fresh };
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)
                || !IsCareerComplexFormLearningIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            await Task.Run(() => WithComplexFormLearningOwner(fresh, true, () =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage()) throw new OperationCanceledException();
                _careerComplexFormLearningJournal!.ClearResolved(pending);
                return true;
            }));
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)) return unresolved;
            NotifyChanged();
            return new(saved ? CareerComplexFormLearningStatus.Saved : CareerComplexFormLearningStatus.NotApplied,
                fresh, null, saved ? receipt : null);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }
}
