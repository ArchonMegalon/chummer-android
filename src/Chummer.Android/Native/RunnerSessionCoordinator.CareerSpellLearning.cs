using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Root owns constructor/DI wiring. Missing dependencies fail closed, including recovery.
    private readonly ICharacterCareerSpellLearningService? _careerSpellLearning;
    private readonly CareerSpellLearningJournal? _careerSpellLearningJournal;
    private readonly ConditionalWeakTable<CareerSpellLearningScreen, string> _spellLearningScreens = new();
    private readonly ConditionalWeakTable<CareerSpellLearningReview, string> _spellLearningReviews = new();

    internal bool IsCareerSpellLearningIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner)
            && _shellPresenter.State.OwnerContext == entry.Owner
            && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);

    private bool SpellLearningScreenCurrent(CareerSpellLearningScreen screen)
        => _spellLearningScreens.TryGetValue(screen, out var identity) && IsCareerSocialEntryCurrent(screen.Entry)
            && identity == CareerSpellLearningModel.CatalogIdentity(screen.Catalog);

    private T WithSpellLearningOwner<T>(CareerSocialEntry entry, bool exactRevision, Func<T> action, bool serviceOwnsLease5703 = false)
    {
        if (serviceOwnsLease5703 && _careerSpellLearning is IOwnerBoundCharacterCareerSpellLearningService5703)
        {
            if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor boundOwners || boundOwners.Capture() != entry.Owner || !IsCareerSpellLearningIdentityCurrent(entry)
                || State.ConflictState is not null
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
                || exactRevision && !IsCareerSocialEntryCurrent(entry))
                throw new InvalidOperationException("The spell learning selection changed.");
            return action();
        }
        if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority
            || !authority.TryAcquire(entry.Owner, out var lease))
            throw new InvalidOperationException("The spell learning owner changed.");
        using (lease)
        {
            if (lease.Stamp != entry.Owner || !IsCareerSpellLearningIdentityCurrent(entry)
                || State.ConflictState is not null
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
                || exactRevision && !IsCareerSocialEntryCurrent(entry))
                throw new InvalidOperationException("The spell learning selection changed.");
            return action();
        }
    }

    internal Task<CareerSpellLearningScreen?> LoadCareerSpellLearningAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerSpellLearningScreen?>(async () =>
    {
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry)
            || _careerSpellLearning is null || _careerSpellLearningJournal is null) return null;
        var screen = await Task.Run(() => WithSpellLearningOwner(entry, true, () =>
        {
            token.ThrowIfCancellationRequested();
            var pending = _careerSpellLearningJournal.Read(entry.Owner, entry.Runner.WorkspaceId);
            // Pending recovery never requires the old source/profile/catalog to remain available.
            if (pending is not null) return new CareerSpellLearningScreen(entry, pending);
            if (!currentPage()) return null;
            var result = _careerSpellLearning is IOwnerBoundCharacterCareerSpellLearningService5703 bound
                    ? bound.Catalog(entry.Owner,
                new(entry.Runner.WorkspaceId, entry.Runner.SavedRevision))
                    : _careerSpellLearning!.Catalog(entry.Owner.Owner,
                new(entry.Runner.WorkspaceId, entry.Runner.SavedRevision));
            if (result.Outcome != CharacterCareerSpellLearningOutcome.Available || result.Catalog is not { } catalog)
                return new CareerSpellLearningScreen(entry, null, Blocker: result.Error);
            return CareerSpellLearningModel.Matches(catalog, entry) ? new CareerSpellLearningScreen(entry, null, catalog) : null;
        }, serviceOwnsLease5703: true), token);
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
        if (screen is null) return null;
        _spellLearningScreens.Add(screen, CareerSpellLearningModel.CatalogIdentity(screen.Catalog));
        return screen;
    }, token);

    // Only an actual row from this issued canonical catalog can request a preview.
    internal Task<CareerSpellLearningPreviewState?> PreviewCareerSpellLearningAsync(CareerSpellLearningScreen screen,
        CharacterCareerSpellLearningCatalogEntry selection, DateTime expenseDateLocal,
        Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerSpellLearningPreviewState?>(async () =>
    {
        if (!currentPage() || !SpellLearningScreenCurrent(screen) || screen.Pending is not null
            || screen.Catalog is not { } catalog || !catalog.Entries.Any(x => ReferenceEquals(x, selection))
            || !CareerSpellLearningModel.CanReview(selection)) return null;
        var entry = screen.Entry;
        CharacterCareerSpellLearningRequest? request = null;
        var result = await Task.Run(() => WithSpellLearningOwner(entry, true, () =>
        {
            token.ThrowIfCancellationRequested();
            if (!currentPage() || _careerSpellLearningJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is not null)
                return null;
            request = new(entry.Runner.WorkspaceId, Guid.NewGuid(), selection.SourceId, selection.Kind!.Value,
                expenseDateLocal, CatalogBinding: catalog.Binding);
            return _careerSpellLearning is IOwnerBoundCharacterCareerSpellLearningService5703 bound
                    ? bound.Preview(entry.Owner, request)
                    : _careerSpellLearning!.Preview(entry.Owner.Owner, request);
        }, serviceOwnsLease5703: true), token);
        if (!currentPage() || !SpellLearningScreenCurrent(screen) || token.IsCancellationRequested || result is null)
            return null;
        if (result.Outcome != CharacterCareerSpellLearningOutcome.Available || result.Preview is not { } preview)
            return new(result.Outcome, Blocker: result.Error);
        if (request is null || !CareerSpellLearningModel.Matches(preview, request, screen, selection))
            return new(CharacterCareerSpellLearningOutcome.Conflict);
        var review = new CareerSpellLearningReview(screen, preview);
        _spellLearningReviews.Add(review, CareerSpellLearningModel.PreviewIdentity(preview));
        return new(CharacterCareerSpellLearningOutcome.Available, review);
    }, token);

    internal void CancelCareerSpellLearning(CareerSpellLearningReview review)
        => _spellLearningReviews.Remove(review); // Never clears a durable, unresolved intent.

    internal Task<CareerSpellLearningResolution?> ConfirmCareerSpellLearningAsync(CareerSpellLearningReview review,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerSpellLearningResolution?>(async () =>
    {
        if (!currentPage() || !SpellLearningScreenCurrent(review.Screen)
            || !_spellLearningReviews.TryGetValue(review, out var identity)
            || identity != CareerSpellLearningModel.PreviewIdentity(review.Preview)) return null;
        token.ThrowIfCancellationRequested();
        _spellLearningReviews.Remove(review); // A second tap can never dispatch this review.
        var entry = review.Screen.Entry;
        var command = review.Preview.Command with { ExplicitlyConfirmed = true };
        var pending = new CareerSpellLearningPending(command,
            CharacterCareerSpellLearningTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
        await Task.Run(() => WithSpellLearningOwner(entry, true, () =>
        {
            token.ThrowIfCancellationRequested();
            if (!currentPage()) throw new OperationCanceledException();
            _careerSpellLearningJournal!.Create(pending);
            return true;
        }), token);
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested)
            return new(CareerSpellLearningStatus.Pending, entry, pending);
        try
        {
            await Task.Run(() => WithSpellLearningOwner(entry, true, () =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage() || _careerSpellLearningJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    throw new InvalidOperationException("Spell learning recovery changed before dispatch.");
                return _careerSpellLearning is IOwnerBoundCharacterCareerSpellLearningService5703 bound
                    ? bound.Commit(entry.Owner, command, token)
                    : _careerSpellLearning!.Commit(entry.Owner.Owner, command, token);
            }, serviceOwnsLease5703: true));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Cancellation/response loss is ambiguous. Recovery only looks up this exact operation.
        }
        return await ResolveSpellLearningAsync(entry, pending, currentPage, token);
    }, token);

    internal Task<CareerSpellLearningResolution?> RecoverCareerSpellLearningAsync(CareerSpellLearningScreen screen,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerSpellLearningResolution?>(async () =>
    {
        if (!currentPage() || !SpellLearningScreenCurrent(screen) || screen.Pending is not { } pending) return null;
        var retained = await Task.Run(() => WithSpellLearningOwner(screen.Entry, true,
            () => _careerSpellLearningJournal!.Read(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId)), token);
        if (retained != pending || !currentPage() || !SpellLearningScreenCurrent(screen)) return null;
        return await ResolveSpellLearningAsync(screen.Entry, pending, currentPage, token);
    }, token);

    private async Task<CareerSpellLearningResolution> ResolveSpellLearningAsync(CareerSocialEntry entry,
        CareerSpellLearningPending pending, Func<bool> currentPage, CancellationToken token)
    {
        var unresolved = new CareerSpellLearningResolution(CareerSpellLearningStatus.Pending, entry, pending);
        if (!currentPage() || !IsCareerSpellLearningIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() => WithSpellLearningOwner(entry, false, () =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage() || !pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    || _careerSpellLearningJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    return new CharacterCareerSpellLearningResult(CharacterCareerSpellLearningOutcome.Conflict);
                return _careerSpellLearning is IOwnerBoundCharacterCareerSpellLearningService5703 bound
                    ? bound.Lookup(entry.Owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest)
                    : _careerSpellLearning!.Lookup(entry.Owner.Owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest);
            }, serviceOwnsLease5703: true));
            if (!currentPage() || !IsCareerSpellLearningIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            bool saved = result.Outcome is CharacterCareerSpellLearningOutcome.Applied or CharacterCareerSpellLearningOutcome.Replayed
                && receipt is not null && receipt.Command == pending.Command && receipt.CommandDigest == pending.CommandDigest
                && CharacterCareerSpellLearningTransaction.IsCoherent(receipt);
            bool notApplied = result.Outcome == CharacterCareerSpellLearningOutcome.NotFound && receipt is null
                && result.CurrentWorkspaceRevision is { } observedRevision
                && observedRevision >= pending.Command.Binding.WorkspaceRevision;
            if ((!saved && !notApplied) || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!currentPage() || !IsCareerSpellLearningIdentityCurrent(entry)
                || CaptureCareerSocialEntry() is not { } fresh
                || fresh.Owner != entry.Owner || !fresh.Runner.SameSelection(entry.Runner)
                || fresh.Runner.SavedRevision < (saved ? receipt!.CommittedWorkspaceRevision
                    : result.CurrentWorkspaceRevision!.Value)) return unresolved;
            // Stop waiting can interrupt shell sync. The next journal read needs the
            // revision we just loaded, even while the original operation is pending.
            unresolved = unresolved with { Entry = fresh };
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)
                || !IsCareerSpellLearningIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            await Task.Run(() => WithSpellLearningOwner(fresh, true, () =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage()) throw new OperationCanceledException();
                _careerSpellLearningJournal!.ClearResolved(pending);
                return true;
            }));
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)) return unresolved;
            NotifyChanged();
            return new(saved ? CareerSpellLearningStatus.Saved : CareerSpellLearningStatus.NotApplied,
                fresh, null, saved ? receipt : null);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }
}
