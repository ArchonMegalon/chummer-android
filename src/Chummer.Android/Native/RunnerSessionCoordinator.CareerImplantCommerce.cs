using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Root owns constructor and DI integration. Missing dependencies grant no capability.
    private readonly ICharacterCareerImplantCommerceService? _careerImplantCommerce;
    private readonly CareerImplantCommerceJournal? _careerImplantCommerceJournal;
    private readonly ConditionalWeakTable<CareerImplantCommerceScreen, string> _implantCommerceScreens = new();
    private readonly ConditionalWeakTable<CareerImplantCommerceReview, string> _implantCommerceReviews = new();
    private readonly ConditionalWeakTable<CareerImplantCommerceResolution, CareerImplantCommercePending> _implantCommerceAcknowledgements = new();
    private readonly ConcurrentDictionary<string, CareerImplantCommercePending> _implantCommercePending = new();
    private CareerImplantCommerceReview? _activeImplantCommerceReview;

    internal bool IsCareerImplantCommerceIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner)
            && _shellPresenter.State.OwnerContext == entry.Owner
            && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);

    private bool ImplantCommerceScreenCurrent(CareerImplantCommerceScreen screen)
        => _implantCommerceScreens.TryGetValue(screen, out var identity)
            && IsCareerSocialEntryCurrent(screen.Entry) && screen.AdmittedOwner == screen.Entry.Owner
            && identity == CareerImplantCommerceModel.CatalogIdentity(screen.Catalog);

    // Called on the worker thread AFTER activation-queue admission, immediately before each call.
    // Core owns its non-reentrant lease. Never wrap a service call in an Android owner lease.
    private OwnerContextStamp CaptureImplantCommerceOwner(CareerSocialEntry entry, bool exactRevision,
        Func<bool> currentPage, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority)
            throw new InvalidOperationException("Implant commerce owner authority is unavailable.");
        var admitted = authority.Capture();
        if (admitted != entry.Owner || !admitted.IsValid || !currentPage()
            || !IsCareerImplantCommerceIdentityCurrent(entry) || State.ConflictState is not null
            || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
            || exactRevision && !IsCareerSocialEntryCurrent(entry))
            throw new InvalidOperationException("Implant commerce owner or runner changed.");
        return admitted;
    }

    private CareerImplantCommercePending? ReadImplantCommercePending(OwnerContextStamp owner, CareerSocialEntry entry)
    {
        string key = CareerImplantCommerceJournal.Identity(owner, entry.Runner.WorkspaceId);
        var stored = _careerImplantCommerceJournal!.Read(owner, entry.Runner.WorkspaceId);
        if (_implantCommercePending.TryGetValue(key, out var retained) && stored != retained)
            throw new InvalidDataException("Original implant commerce checkpoint is missing or changed.");
        if (stored is not null) _implantCommercePending.TryAdd(key, stored);
        return stored;
    }

    internal Task<CareerImplantCommerceScreen?> LoadCareerImplantCommerceAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerImplantCommerceScreen?>(async () =>
    {
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry)
            || _careerImplantCommerce is null || _careerImplantCommerceJournal is null) return null;
        Interlocked.Exchange(ref _activeImplantCommerceReview, null);
        var screen = await Task.Run(() =>
        {
            var owner = CaptureImplantCommerceOwner(entry, true, currentPage, token);
            var pending = ReadImplantCommercePending(owner, entry);
            // Cold recovery does not require the old catalog, rules or in-process stamp.
            if (pending is not null) return new CareerImplantCommerceScreen(entry, owner, pending);
            owner = CaptureImplantCommerceOwner(entry, true, currentPage, token);
            var result = _careerImplantCommerce.QueryCatalog(owner, new(entry.Runner.WorkspaceId, entry.Runner.SavedRevision));
            if (result.Outcome != CharacterCareerImplantCommerceOutcome.Available || result.Catalog is not { } catalog)
                return new CareerImplantCommerceScreen(entry, owner, null, Blocker: result.Error);
            return CareerImplantCommerceModel.Matches(catalog, entry, owner)
                ? new CareerImplantCommerceScreen(entry, owner, null, catalog) : null;
        }, token);
        if (screen is null || !currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
        _implantCommerceScreens.Add(screen, CareerImplantCommerceModel.CatalogIdentity(screen.Catalog));
        return screen;
    }, token);

    internal Task<CareerImplantCommercePreviewState?> PreviewCareerImplantCommerceAsync(CareerImplantCommerceScreen screen,
        CharacterCareerImplantCommerceRow row, CharacterCareerImplantCommerceAction action, decimal refundPercentage,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerImplantCommercePreviewState?>(async () =>
    {
        if (!currentPage() || !ImplantCommerceScreenCurrent(screen) || screen.Pending is not null
            || screen.Catalog is not { } catalog) return null;
        // Every selection invalidates prior review, including blocked choices and A -> B -> A.
        Interlocked.Exchange(ref _activeImplantCommerceReview, null);
        if (!catalog.Rows.Any(x => ReferenceEquals(x, row)) || !row.Actions.Any(x => ReferenceEquals(x, action))
            || !CareerImplantCommerceModel.CanReview(row, action)) return null;
        CharacterCareerImplantCommerceRequest? request = null;
        var result = await Task.Run(() =>
        {
            var owner = CaptureImplantCommerceOwner(screen.Entry, true, currentPage, token);
            if (ReadImplantCommercePending(owner, screen.Entry) is not null) return null;
            // UTC second precision is a transport requirement of the frozen Core request.
            var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            request = new(screen.Entry.Runner.WorkspaceId, Guid.NewGuid(), row.InstanceId!.Value,
                action.Id, refundPercentage, Guid.NewGuid(), now);
            owner = CaptureImplantCommerceOwner(screen.Entry, true, currentPage, token);
            return _careerImplantCommerce!.Preview(owner, request, catalog.Binding);
        }, token);
        if (!currentPage() || !ImplantCommerceScreenCurrent(screen) || token.IsCancellationRequested || result is null) return null;
        if (result.Outcome != CharacterCareerImplantCommerceOutcome.Available || result.Preview is not { } preview)
            return new(result.Outcome, Blocker: result.Error);
        if (request is null || !CareerImplantCommerceModel.Matches(preview, request, screen))
            return new(CharacterCareerImplantCommerceOutcome.Conflict,
                Blocker: Sr5CareerFlowStrings.Text("The reviewed quote does not match this selection."));
        var review = new CareerImplantCommerceReview(screen, preview);
        _implantCommerceReviews.Add(review, CareerImplantCommerceModel.PreviewIdentity(preview));
        Interlocked.Exchange(ref _activeImplantCommerceReview, review);
        return new(CharacterCareerImplantCommerceOutcome.Available, review);
    }, token);

    internal void CancelCareerImplantCommerce(CareerImplantCommerceReview review)
    {
        _implantCommerceReviews.Remove(review);
        Interlocked.CompareExchange(ref _activeImplantCommerceReview, null, review);
    }

    internal Task<CareerImplantCommerceResolution?> ConfirmCareerImplantCommerceAsync(CareerImplantCommerceReview review,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerImplantCommerceResolution?>(async () =>
    {
        if (!currentPage() || !ImplantCommerceScreenCurrent(review.Screen)
            || !ReferenceEquals(Volatile.Read(ref _activeImplantCommerceReview), review)
            || !_implantCommerceReviews.TryGetValue(review, out var identity)
            || identity != CareerImplantCommerceModel.PreviewIdentity(review.Preview)) return null;
        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(Interlocked.CompareExchange(ref _activeImplantCommerceReview, null, review), review)) return null;
        _implantCommerceReviews.Remove(review); // Consume before any await; double tap cannot issue a second command.
        var entry = review.Screen.Entry;
        var pending = await Task.Run(() =>
        {
            var owner = CaptureImplantCommerceOwner(entry, true, currentPage, token);
            if (ReadImplantCommercePending(owner, entry) is not null)
                throw new InvalidOperationException("Original implant commerce work is unresolved.");
            var command = _careerImplantCommerce!.Confirm(review.Preview);
            if (command != (review.Preview.Command with { ExplicitlyConfirmed = true })
                || !CharacterCareerImplantCommerceTransaction.IsCommand(command))
                throw new InvalidDataException("Implant commerce confirmation changed the quote.");
            var checkpoint = new CareerImplantCommercePending(command,
                CharacterCareerImplantCommerceTransaction.CommandDigest(command));
            owner = CaptureImplantCommerceOwner(entry, true, currentPage, token);
            // This lease protects ONLY the local durable write; it ends before Core is called.
            var authority = (IOwnerContextLeaseAccessor)_damageJournalOwnerAccessor!;
            if (!authority.TryAcquire(owner, out var lease)) throw new OperationCanceledException();
            using (lease)
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage() || !IsCareerSocialEntryCurrent(entry)) throw new OperationCanceledException();
                _careerImplantCommerceJournal!.Create(checkpoint);
                _implantCommercePending[CareerImplantCommerceJournal.Identity(owner, entry.Runner.WorkspaceId)] = checkpoint;
            }
            return checkpoint;
        }, token);
        try
        {
            await Task.Run(() =>
            {
                var owner = CaptureImplantCommerceOwner(entry, true, currentPage, token);
                if (ReadImplantCommercePending(owner, entry) != pending)
                    throw new InvalidDataException("Original implant commerce checkpoint changed before dispatch.");
                owner = CaptureImplantCommerceOwner(entry, true, currentPage, token);
                return _careerImplantCommerce!.Commit(owner, pending.Command, token);
            });
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Even cancellation, a missing file or a lost reply leaves the ORIGINAL checkpoint.
        }
        return await ResolveImplantCommerceAsync(entry, pending, currentPage, token);
    }, token);

    internal Task<CareerImplantCommerceResolution?> RecoverCareerImplantCommerceAsync(CareerImplantCommerceScreen screen,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerImplantCommerceResolution?>(async () =>
    {
        if (!currentPage() || !ImplantCommerceScreenCurrent(screen) || screen.Pending is not { } pending) return null;
        return await ResolveImplantCommerceAsync(screen.Entry, pending, currentPage, token, finalizeDispatch: true);
    }, token);

    private async Task<CareerImplantCommerceResolution> ResolveImplantCommerceAsync(CareerSocialEntry entry,
        CareerImplantCommercePending pending, Func<bool> currentPage, CancellationToken token, bool finalizeDispatch = false)
    {
        var unresolved = new CareerImplantCommerceResolution(CareerImplantCommerceStatus.Pending, entry, pending);
        if (!currentPage() || !IsCareerImplantCommerceIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() =>
            {
                var owner = CaptureImplantCommerceOwner(entry, false, currentPage, token);
                if (!pending.Matches(owner, entry.Runner.WorkspaceId) || ReadImplantCommercePending(owner, entry) != pending)
                    throw new InvalidDataException("Original implant commerce checkpoint is unavailable.");
                owner = CaptureImplantCommerceOwner(entry, false, currentPage, token);
                var observed = _careerImplantCommerce!.Lookup(owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest);
                if (observed.Receipt is not null || !finalizeDispatch) return observed;
                // Missing/canceled/conflicting replies are not evidence of absence. Core must serialize
                // with any actual dispatch, then observe its receipt or durably fence this exact command.
                owner = CaptureImplantCommerceOwner(entry, false, currentPage, token);
                if (ReadImplantCommercePending(owner, entry) != pending)
                    throw new InvalidDataException("Original implant commerce checkpoint changed before finalization.");
                _ = _careerImplantCommerce.FinalizeDispatch(owner, pending.Command, token);
                owner = CaptureImplantCommerceOwner(entry, false, currentPage, token);
                return _careerImplantCommerce.Lookup(owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest);
            });
            if (!currentPage() || !IsCareerImplantCommerceIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            // No Missing/Unavailable/Conflict result is proof of non-application.
            if (result.Outcome is not (CharacterCareerImplantCommerceOutcome.Applied or CharacterCareerImplantCommerceOutcome.Replayed
                    or CharacterCareerImplantCommerceOutcome.NeverApplied)
                || receipt is null || receipt.Command != pending.Command || receipt.CommandDigest != pending.CommandDigest
                || receipt.NeverApplied != (result.Outcome == CharacterCareerImplantCommerceOutcome.NeverApplied)
                || !CharacterCareerImplantCommerceTransaction.IsCoherent(receipt)
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!currentPage() || !IsCareerImplantCommerceIdentityCurrent(entry)
                || CaptureCareerSocialEntry() is not { } fresh
                || fresh.Owner != entry.Owner || !fresh.Runner.SameSelection(entry.Runner)
                || fresh.Runner.SavedRevision < receipt.CommittedRevision) return unresolved;
            // A stopped sync must leave the pending operation readable at the revision just loaded.
            unresolved = unresolved with { Entry = fresh };
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || !IsCareerImplantCommerceIdentityCurrent(entry)) return unresolved;
            // Keep the checkpoint through departure and restart until the saved receipt has been seen.
            if (!receipt.NeverApplied)
            {
                var saved = new CareerImplantCommerceResolution(CareerImplantCommerceStatus.Saved, fresh, pending, receipt);
                _implantCommerceAcknowledgements.Add(saved, pending);
                NotifyChanged();
                return saved;
            }

            // A verified no-op has no economic result to acknowledge.
            await RetireImplantCommerceAsync(fresh, pending, currentPage, token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)) return unresolved;
            NotifyChanged();
            return new(CareerImplantCommerceStatus.NotApplied, fresh, null);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }

    internal Task<bool> AcknowledgeCareerImplantCommerceAsync(CareerImplantCommerceResolution resolution,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<bool>(async () =>
    {
        if (!currentPage() || token.IsCancellationRequested || !IsCareerSocialEntryCurrent(resolution.Entry)
            || !_implantCommerceAcknowledgements.TryGetValue(resolution, out var pending)
            || resolution.Status != CareerImplantCommerceStatus.Saved || resolution.Pending != pending
            || resolution.Receipt is not { NeverApplied: false } receipt
            || receipt.Command != pending.Command || receipt.CommandDigest != pending.CommandDigest)
            return false;
        await RetireImplantCommerceAsync(resolution.Entry, pending, currentPage, token);
        _implantCommerceAcknowledgements.Remove(resolution);
        return true;
    }, token);

    private Task RetireImplantCommerceAsync(CareerSocialEntry entry, CareerImplantCommercePending pending,
        Func<bool> currentPage, CancellationToken token) => Task.Run(() =>
    {
        var owner = CaptureImplantCommerceOwner(entry, true, currentPage, token);
        var authority = (IOwnerContextLeaseAccessor)_damageJournalOwnerAccessor!;
        if (!authority.TryAcquire(owner, out var lease)) throw new OperationCanceledException();
        using (lease)
        {
            token.ThrowIfCancellationRequested();
            if (!currentPage() || !pending.Matches(owner, entry.Runner.WorkspaceId)
                || ReadImplantCommercePending(owner, entry) != pending)
                throw new InvalidOperationException("Original implant action is no longer current.");
            _careerImplantCommerceJournal!.ClearResolved(pending);
            _implantCommercePending.TryRemove(CareerImplantCommerceJournal.Identity(owner, entry.Runner.WorkspaceId), out _);
        }
    }, token);
}
