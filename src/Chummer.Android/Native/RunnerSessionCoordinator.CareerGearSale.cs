using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Optional real Core service + private journal; missing dependencies grant no capability.
    private readonly ICharacterCareerGearSaleService? _careerGearSale;
    private readonly CareerGearSaleJournal? _careerGearSaleJournal;
    private readonly ConditionalWeakTable<CareerGearSaleScreen, string> _gearSaleScreens = new();
    private readonly ConditionalWeakTable<CareerGearSaleReview, string> _gearSaleReviews = new();
    private readonly ConcurrentDictionary<string, CareerGearSalePending> _gearSalePending = new();
    private CareerGearSaleReview? _activeGearSaleReview;

    internal bool IsCareerGearSaleIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner)
            && _shellPresenter.State.OwnerContext == entry.Owner
            && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);

    private bool GearSaleScreenCurrent(CareerGearSaleScreen screen)
        => _gearSaleScreens.TryGetValue(screen, out var identity)
            && IsCareerSocialEntryCurrent(screen.Entry) && screen.AdmittedOwner == screen.Entry.Owner
            && identity == CareerGearSaleModel.ScreenIdentity(screen);

    // Called on the worker thread AFTER activation-queue admission, immediately before each call.
    // Core owns its non-reentrant lease. Never wrap a service call in an Android owner lease.
    private OwnerContextStamp CaptureGearSaleOwner(CareerSocialEntry entry, bool exactRevision,
        Func<bool> currentPage, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority)
            throw new InvalidOperationException("Gear sale owner authority is unavailable.");
        var admitted = authority.Capture();
        if (admitted != entry.Owner || !admitted.IsValid || !currentPage()
            || !IsCareerGearSaleIdentityCurrent(entry) || State.ConflictState is not null
            || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
            || exactRevision && !IsCareerSocialEntryCurrent(entry))
            throw new InvalidOperationException("Gear sale owner or runner changed.");
        return admitted;
    }

    private CareerGearSalePending? ReadGearSalePending(OwnerContextStamp owner, CareerSocialEntry entry)
    {
        string key = CareerGearSaleJournal.Identity(owner, entry.Runner.WorkspaceId);
        var stored = _careerGearSaleJournal!.Read(owner, entry.Runner.WorkspaceId);
        if (_gearSalePending.TryGetValue(key, out var retained) && !CareerGearSaleJournal.Same(stored, retained))
            throw new InvalidDataException("Original gear sale checkpoint is missing or changed.");
        if (stored is not null) _gearSalePending.TryAdd(key, stored);
        return stored;
    }

    internal Task<CareerGearSaleScreen?> LoadCareerGearSaleAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token,
        CharacterCareerGearOperationKind kind = CharacterCareerGearOperationKind.Sale) => WithWorkspaceActivationGateAsync<CareerGearSaleScreen?>(async () =>
    {
        if (!CareerGearSaleModel.IsSupported(kind) || !currentPage() || !IsCareerSocialEntryCurrent(entry)
            || _careerGearSale is null || _careerGearSaleJournal is null) return null;
        Interlocked.Exchange(ref _activeGearSaleReview, null);
        var screen = await Task.Run(() =>
        {
            var owner = CaptureGearSaleOwner(entry, true, currentPage, token);
            var pending = ReadGearSalePending(owner, entry);
            // Cold recovery does not require the old catalog, rules or in-process stamp.
            if (pending is not null) return new CareerGearSaleScreen(entry, owner, pending,
                OperationKind: pending.Command.Request.OperationKind);
            owner = CaptureGearSaleOwner(entry, true, currentPage, token);
            var result = _careerGearSale.Read(owner, entry.Runner.WorkspaceId);
            if (result.Outcome != CharacterCareerGearSaleOutcome.Available || result.Catalog is not { } catalog)
                return new CareerGearSaleScreen(entry, owner, null, Blocker: result.Error, OperationKind: kind);
            return CareerGearSaleModel.Matches(catalog, entry, owner)
                ? new CareerGearSaleScreen(entry, owner, null, catalog, Draft: _careerGearSaleJournal.ReadDraft(catalog.Binding, kind), OperationKind: kind) : null;
        }, token);
        if (screen is null || !currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
        _gearSaleScreens.Add(screen, CareerGearSaleModel.ScreenIdentity(screen));
        return screen;
    }, token);

    internal Task<CareerGearSalePreviewState?> PreviewCareerGearRemovalAsync(CareerGearSaleScreen screen,
        CharacterCareerGearSaleNode row, Func<bool> currentPage, CancellationToken token)
        => screen.OperationKind == CharacterCareerGearOperationKind.Remove
            ? PreviewCareerGearOperationAsync(screen, row, 0m, currentPage, token)
            : Task.FromResult<CareerGearSalePreviewState?>(null);

    internal Task<CareerGearSalePreviewState?> PreviewCareerGearSaleAsync(CareerGearSaleScreen screen,
        CharacterCareerGearSaleNode row, decimal resalePercent, Func<bool> currentPage, CancellationToken token)
        => screen.OperationKind == CharacterCareerGearOperationKind.Sale
            ? PreviewCareerGearOperationAsync(screen, row, resalePercent, currentPage, token)
            : Task.FromResult<CareerGearSalePreviewState?>(null);

    private Task<CareerGearSalePreviewState?> PreviewCareerGearOperationAsync(CareerGearSaleScreen screen,
        CharacterCareerGearSaleNode row, decimal resalePercent,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerGearSalePreviewState?>(async () =>
    {
        if (!currentPage() || !GearSaleScreenCurrent(screen) || screen.Pending is not null
            || screen.Catalog is not { } catalog) return null;
        // Every selection invalidates prior review, including blocked choices and A -> B -> A.
        Interlocked.Exchange(ref _activeGearSaleReview, null);
        if (!catalog.Nodes.Any(x => ReferenceEquals(x, row))
            || !CareerGearSaleModel.CanReview(row, screen.OperationKind)) return null;
        CharacterCareerGearSaleRequest? request = null;
        var result = await Task.Run(() =>
        {
            var owner = CaptureGearSaleOwner(screen.Entry, true, currentPage, token);
            if (ReadGearSalePending(owner, screen.Entry) is not null) return null;
            // UTC second precision is a transport requirement of the frozen Core request.
            var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            request = screen.OperationKind == CharacterCareerGearOperationKind.Remove
                ? CharacterCareerGearSaleRequest.ForRemoval(screen.Entry.Runner.WorkspaceId, Guid.NewGuid(),
                    row.InstanceId!.Value, row.NodeRevision)
                : new(screen.Entry.Runner.WorkspaceId, Guid.NewGuid(), row.InstanceId!.Value, row.NodeRevision,
                    resalePercent, Guid.NewGuid(), now);
            owner = CaptureGearSaleOwner(screen.Entry, true, currentPage, token);
            return _careerGearSale!.Preview(owner, catalog.Binding, request);
        }, token);
        if (!currentPage() || !GearSaleScreenCurrent(screen) || token.IsCancellationRequested || result is null) return null;
        if (result.Outcome != CharacterCareerGearSaleOutcome.Available || result.Command is not { } preview)
            return new(result.Outcome, Blocker: result.Error);
        if (request is null || !CareerGearSaleModel.Matches(preview, request, screen))
            return new(CharacterCareerGearSaleOutcome.Conflict,
                Blocker: Sr5CareerFlowStrings.Text("The reviewed quote does not match this selection."));
        var review = new CareerGearSaleReview(screen, preview);
        _gearSaleReviews.Add(review, CareerGearSaleModel.PreviewIdentity(preview));
        Interlocked.Exchange(ref _activeGearSaleReview, review);
        return new(CharacterCareerGearSaleOutcome.Available, review);
    }, token);

    internal void CancelCareerGearSale(CareerGearSaleReview review)
    {
        _gearSaleReviews.Remove(review);
        Interlocked.CompareExchange(ref _activeGearSaleReview, null, review);
    }

    internal Task<CareerGearSaleResolution?> ConfirmCareerGearSaleAsync(CareerGearSaleReview review,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerGearSaleResolution?>(async () =>
    {
        if (!currentPage() || !GearSaleScreenCurrent(review.Screen)
            || !ReferenceEquals(Volatile.Read(ref _activeGearSaleReview), review)
            || !_gearSaleReviews.TryGetValue(review, out var identity)
            || identity != CareerGearSaleModel.PreviewIdentity(review.Preview)) return null;
        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(Interlocked.CompareExchange(ref _activeGearSaleReview, null, review), review)) return null;
        _gearSaleReviews.Remove(review); // Consume before any await; double tap cannot issue a second command.
        var entry = review.Screen.Entry;
        var pending = await Task.Run(() =>
        {
            var owner = CaptureGearSaleOwner(entry, true, currentPage, token);
            if (ReadGearSalePending(owner, entry) is not null)
                throw new InvalidOperationException("Original gear sale work is unresolved.");
            var command = _careerGearSale!.Confirm(review.Preview);
            if (!CharacterCareerGearSaleTransaction.Same(command, review.Preview with { ExplicitlyConfirmed = true })
                || !CharacterCareerGearSaleTransaction.IsConfirmedCommand(command))
                throw new InvalidDataException("Gear sale confirmation changed the quote.");
            var checkpoint = new CareerGearSalePending(command,
                CharacterCareerGearSaleTransaction.CommandDigest(command));
            owner = CaptureGearSaleOwner(entry, true, currentPage, token);
            // This lease protects ONLY the local durable write; it ends before Core is called.
            var authority = (IOwnerContextLeaseAccessor)_damageJournalOwnerAccessor!;
            if (!authority.TryAcquire(owner, out var lease)) throw new OperationCanceledException();
            using (lease)
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage() || !IsCareerSocialEntryCurrent(entry)) throw new OperationCanceledException();
                _careerGearSaleJournal!.Create(checkpoint);
                _gearSalePending[CareerGearSaleJournal.Identity(owner, entry.Runner.WorkspaceId)] = checkpoint;
            }
            return checkpoint;
        }, token);
        try
        {
            await Task.Run(() =>
            {
                var owner = CaptureGearSaleOwner(entry, true, currentPage, token);
                if (!CareerGearSaleJournal.Same(ReadGearSalePending(owner, entry), pending))
                    throw new InvalidDataException("Original gear sale checkpoint changed before dispatch.");
                owner = CaptureGearSaleOwner(entry, true, currentPage, token);
                return _careerGearSale!.Commit(owner, pending.Command, token);
            });
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Even cancellation, a missing file or a lost reply leaves the ORIGINAL checkpoint.
        }
        return await ResolveGearSaleAsync(entry, pending, currentPage, token);
    }, token);

    internal Task<CareerGearSaleResolution?> RecoverCareerGearSaleAsync(CareerGearSaleScreen screen,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerGearSaleResolution?>(async () =>
    {
        if (!currentPage() || !GearSaleScreenCurrent(screen) || screen.Pending is not { } pending) return null;
        return await ResolveGearSaleAsync(screen.Entry, pending, currentPage, token, cancelUnadmitted: true);
    }, token);

    private async Task<CareerGearSaleResolution> ResolveGearSaleAsync(CareerSocialEntry entry,
        CareerGearSalePending pending, Func<bool> currentPage, CancellationToken token, bool cancelUnadmitted = false)
    {
        var unresolved = new CareerGearSaleResolution(CareerGearSaleStatus.Pending, entry, pending,
            OperationKind: pending.Command.Request.OperationKind);
        if (!currentPage() || !IsCareerGearSaleIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() =>
            {
                var owner = CaptureGearSaleOwner(entry, false, currentPage, token);
                if (!pending.Matches(owner, entry.Runner.WorkspaceId) || !CareerGearSaleJournal.Same(ReadGearSalePending(owner, entry), pending))
                    throw new InvalidDataException("Original gear sale checkpoint is unavailable.");
                owner = CaptureGearSaleOwner(entry, false, currentPage, token);
                var observed = LookupOriginalGearSale(owner, pending);
                if (observed.Receipt is not null || observed.Original is not null || !cancelUnadmitted
                    || observed.Outcome != CharacterCareerGearSaleOutcome.NotFound) return observed;
                // Only Core may prove exclusion of this exact original identity. This is never Commit.
                owner = CaptureGearSaleOwner(entry, false, currentPage, token);
                if (!CareerGearSaleJournal.Same(ReadGearSalePending(owner, entry), pending))
                    throw new InvalidDataException("Original Gear sale checkpoint changed before cancellation.");
                _ = _careerGearSale!.CancelUnadmittedOriginal(owner, pending.Command, token);
                owner = CaptureGearSaleOwner(entry, false, currentPage, token);
                return LookupOriginalGearSale(owner, pending);
            });
            if (!currentPage() || !IsCareerGearSaleIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            bool saved = result.Outcome is CharacterCareerGearSaleOutcome.Applied or CharacterCareerGearSaleOutcome.Recorded;
            bool rejected = result.Outcome == CharacterCareerGearSaleOutcome.Rejected;
            bool neverApplied = result.Outcome == CharacterCareerGearSaleOutcome.NeverApplied;
            bool exactReceipt = receipt is not null && CharacterCareerGearSaleTransaction.IsCoherent(receipt)
                && CharacterCareerGearSaleTransaction.Same(receipt.Command, pending.Command)
                && receipt.CommandDigest == pending.CommandDigest
                && receipt.Outcome == (saved ? CharacterCareerGearSaleOutcome.Applied : CharacterCareerGearSaleOutcome.Rejected);
            bool exactOriginal = CharacterCareerGearSaleTransaction.MatchesOriginal(pending.Command, result.Original)
                && result.Original!.Outcome == (saved ? CharacterCareerGearSaleOutcome.Applied
                    : rejected ? CharacterCareerGearSaleOutcome.Rejected : CharacterCareerGearSaleOutcome.NeverApplied);
            // No absent, conflicting or uncertain reply is evidence of non-application.
            if (!(saved || rejected || neverApplied)
                || (neverApplied ? receipt is not null || !exactOriginal : !exactReceipt && !exactOriginal)
                || receipt is not null && !exactReceipt
                || result.Original is not null && !exactOriginal
                || exactReceipt && result.Original is not null
                    && !CharacterCareerGearSaleTransaction.Same(CharacterCareerGearSaleTransaction.Original(receipt!), result.Original)
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!currentPage() || !IsCareerGearSaleIdentityCurrent(entry)
                || CaptureCareerSocialEntry() is not { } fresh
                || fresh.Owner != entry.Owner || !fresh.Runner.SameSelection(entry.Runner)
                || saved && result.OriginalLocation == CharacterCareerGearSaleOriginalLocation.LiveOriginal
                    && fresh.Runner.SavedRevision < (receipt?.CommittedRevision ?? result.Original?.CommittedRevision)) return unresolved;
            // A stopped sync must leave the pending operation readable at the revision just loaded.
            unresolved = unresolved with { Entry = fresh };
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || !IsCareerGearSaleIdentityCurrent(entry)) return unresolved;
            await Task.Run(() =>
            {
                var owner = CaptureGearSaleOwner(fresh, true, currentPage, token);
                var authority = (IOwnerContextLeaseAccessor)_damageJournalOwnerAccessor!;
                if (!authority.TryAcquire(owner, out var lease)) throw new OperationCanceledException();
                using (lease)
                {
                    token.ThrowIfCancellationRequested();
                    if (!currentPage()) throw new OperationCanceledException();
                    _careerGearSaleJournal!.ClearResolved(pending);
                    _gearSalePending.TryRemove(CareerGearSaleJournal.Identity(owner, entry.Runner.WorkspaceId), out _);
                }
            });
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)) return unresolved;
            NotifyChanged();
            // A sealed no-op resolves pending state but must never display an economic success/quote.
            return new(saved ? (result.OriginalLocation == CharacterCareerGearSaleOriginalLocation.LiveOriginal
                ? CareerGearSaleStatus.Saved : CareerGearSaleStatus.HistoricalSaved) : CareerGearSaleStatus.NotApplied,
                fresh, null, saved ? receipt : null, pending.Command.Request.OperationKind);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }
    private CharacterCareerGearSaleResult LookupOriginalGearSale(OwnerContextStamp owner, CareerGearSalePending pending)
    {
        var b = pending.Command.Binding;
        return _careerGearSale!.Lookup(owner, b.OwnerId, b.TrustedLocalOwner, b.WorkspaceId,
            pending.Command.Request.OperationId, pending.CommandDigest, b.IncarnationId, b.SlotGeneration);
    }

    internal bool CanEnterCareerGearSale => _careerGearSale is not null && _careerGearSaleJournal is not null;

    // Small app-private draft write under the live owner lease. It grants no mutation authority.
    internal bool SaveCareerGearSaleDraft(CareerGearSaleScreen screen, Guid? instance, string percent, Func<bool> currentPage)
    {
        if (!currentPage() || !GearSaleScreenCurrent(screen) || screen.Catalog is not { } catalog
            || screen.Pending is not null || percent.Length > 64
            || screen.OperationKind == CharacterCareerGearOperationKind.Remove && percent.Length != 0
            || instance is { } id && !catalog.Nodes.Any(n => n.InstanceId == id)) return false;
        var owner = CaptureGearSaleOwner(screen.Entry, true, currentPage, default);
        var authority = (IOwnerContextLeaseAccessor)_damageJournalOwnerAccessor!;
        if (!authority.TryAcquire(owner, out var lease)) return false;
        using (lease)
        {
            if (!currentPage() || !GearSaleScreenCurrent(screen)) return false;
            if (ReadGearSalePending(owner, screen.Entry) is not null) return false;
            var b = catalog.Binding;
            _careerGearSaleJournal!.SaveDraft(b, new(b.OwnerId, b.TrustedLocalOwner, b.WorkspaceId,
                b.IncarnationId, b.SlotGeneration, instance, percent) { OperationKind = screen.OperationKind });
            return true;
        }
    }

}
