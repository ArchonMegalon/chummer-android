using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Root wires these optional dependencies. Missing wiring grants no purchase capability.
    private readonly ICharacterCareerCustomDrugPurchaseService? _careerCustomDrugPurchases;
    private readonly CareerCustomDrugPurchaseJournal? _careerCustomDrugPurchaseJournal;
    private readonly ConditionalWeakTable<CareerCustomDrugPurchaseScreen, object> _customDrugPurchaseScreens = new();
    private readonly ConditionalWeakTable<CareerCustomDrugPurchaseReview, object> _customDrugPurchaseReviews = new();

    public bool CanEnterCareerCustomDrugPurchase
        => _careerCustomDrugPurchases is not null && _careerCustomDrugPurchaseJournal is not null
            && CaptureCareerSocialEntry() is not null;

    internal bool IsCareerCustomDrugPurchaseIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner)
            && _shellPresenter.State.OwnerContext == entry.Owner
            && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);

    private bool CustomDrugPurchaseScreenCurrent(CareerCustomDrugPurchaseScreen screen)
        => !screen.Invalidated && _customDrugPurchaseScreens.TryGetValue(screen, out _) && IsCareerSocialEntryCurrent(screen.Entry);

    private bool CustomDrugPurchaseReviewCurrent(CareerCustomDrugPurchaseReview review)
        => !review.Canceled && CustomDrugPurchaseScreenCurrent(review.Screen)
            && review.SelectionVersion == review.Screen.SelectionVersion;

    private T WithCustomDrugPurchaseOwner<T>(CareerSocialEntry entry, bool exactRevision,
        Func<ICharacterCareerCustomDrugPurchaseService, T> action)
    {
        if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority)
            throw new InvalidOperationException("The custom-drug purchase owner changed.");
        bool Current() => IsCareerCustomDrugPurchaseIdentityCurrent(entry)
            && State.ConflictState is null
            && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
            && (!exactRevision || IsCareerSocialEntryCurrent(entry));
        if (_careerCustomDrugPurchases is Chummer.Infrastructure.Workspaces.WorkspaceCharacterCareerCustomDrugPurchaseService current)
            return current.RunWithOwnerLease(authority, entry.Owner, service =>
            {
                if (!Current()) throw new InvalidOperationException("The custom-drug purchase selection changed.");
                return action(service);
            });
        if (!authority.TryAcquire(entry.Owner, out var lease) || lease is null)
            throw new InvalidOperationException("The custom-drug purchase owner changed.");
        using (lease)
        {
            if (lease.Stamp != entry.Owner || !Current())
                throw new InvalidOperationException("The custom-drug purchase selection changed.");
            return action(_careerCustomDrugPurchases
                ?? throw new InvalidOperationException("The custom-drug purchase service is unavailable."));
        }
    }

    internal Task<CareerCustomDrugPurchaseScreen?> LoadCareerCustomDrugPurchaseAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerCustomDrugPurchaseScreen?>(async () =>
    {
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry)
            || _careerCustomDrugPurchases is null || _careerCustomDrugPurchaseJournal is null) return null;
        var screen = await Task.Run(() => WithCustomDrugPurchaseOwner(entry, true, service =>
        {
            token.ThrowIfCancellationRequested();
            var pending = _careerCustomDrugPurchaseJournal.Read(entry.Owner, entry.Runner.WorkspaceId);
            // Recovery must not depend on the source catalog being available after restart.
            var queryResult = pending is not null ? null : service.QueryCatalog(entry.Owner.Owner,
                new(entry.Runner.WorkspaceId, entry.Runner.SavedRevision));
            return new CareerCustomDrugPurchaseScreen(entry, pending, queryResult);
        }), token);
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
        if (screen.CatalogResult?.Catalog is { } catalog
            && (catalog.Snapshot.OwnerId != entry.Owner.Owner.NormalizedValue
                || catalog.Snapshot.WorkspaceId != entry.Runner.WorkspaceId
                || catalog.Snapshot.WorkspaceRevision != entry.Runner.SavedRevision)) return null;
        _customDrugPurchaseScreens.Add(screen, new());
        return screen;
    }, token);

    internal bool SelectCareerCustomDrugPurchase(CareerCustomDrugPurchaseScreen screen, CharacterCareerCustomDrugPurchaseCatalogRow row)
    {
        if (!CustomDrugPurchaseScreenCurrent(screen) || screen.Pending is not null
            || screen.CatalogResult is not { Outcome: CharacterCareerCustomDrugPurchaseOutcome.Available, Blockers.Count: 0, Catalog: { } catalog }
            || !catalog.Rows.Any(candidate => ReferenceEquals(candidate, row))
            || !CareerCustomDrugPurchaseScreen.CanSelect(row)) return false;
        screen.Change(CareerCustomDrugPurchaseInput.From(row));
        return true;
    }

    internal bool ConfigureCareerCustomDrugPurchase(CareerCustomDrugPurchaseScreen screen, string quantity)
    {
        if (!CustomDrugPurchaseScreenCurrent(screen) || screen.Pending is not null || screen.Input is not { } input) return false;
        screen.Change(input with { Quantity = quantity });
        return true;
    }

    internal void CancelCareerCustomDrugPurchase(CareerCustomDrugPurchaseReview review)
    {
        review.Canceled = true;
        _customDrugPurchaseReviews.Remove(review);
    }

    internal Task<CareerCustomDrugPurchaseQuoteResult> PreviewCareerCustomDrugPurchaseAsync(CareerCustomDrugPurchaseScreen screen,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync(async () =>
    {
        if (!currentPage() || !CustomDrugPurchaseScreenCurrent(screen) || screen.Pending is not null
            || screen.Input is not { } input || !input.TryQuantity(out var quantity))
            return new CareerCustomDrugPurchaseQuoteResult(null, "custom_drug_input_invalid");
        long version = screen.SelectionVersion;
        var entry = screen.Entry;
        var result = await Task.Run(() => WithCustomDrugPurchaseOwner(entry, true, service =>
        {
            token.ThrowIfCancellationRequested();
            if (!currentPage() || version != screen.SelectionVersion
                || _careerCustomDrugPurchaseJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is not null)
                return new CharacterCareerCustomDrugPurchasePreviewResult(CharacterCareerCustomDrugPurchaseOutcome.Conflict);
            var now = DateTime.Now;
            var date = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified);
            var request = new CharacterCareerCustomDrugPurchaseRequest(entry.Runner.WorkspaceId, Guid.NewGuid(),
                input.Row.TargetDrugId, quantity, date);
            // Pass the exact catalog selection object. Never fall back to unbound Preview.
            var quote = service.Preview(entry.Owner.Owner, request, input.Row.Selection!);
            if (quote.Preview is { } preview && (preview.Command.Request != request
                || preview.Command.Binding != input.Row.Selection!.Binding))
                return new CharacterCareerCustomDrugPurchasePreviewResult(CharacterCareerCustomDrugPurchaseOutcome.Conflict);
            return quote;
        }), token);
        if (!currentPage() || !CustomDrugPurchaseScreenCurrent(screen) || token.IsCancellationRequested
            || version != screen.SelectionVersion) return new CareerCustomDrugPurchaseQuoteResult(null, "custom_drug_catalog_selection_stale");
        if (result.Outcome != CharacterCareerCustomDrugPurchaseOutcome.Available || result.Preview is not { } offered)
            return new CareerCustomDrugPurchaseQuoteResult(null, result.Error);
        if (offered.Command.ExplicitlyConfirmed || !CharacterCareerCustomDrugPurchaseTransaction.IsBoundCommand(offered.Command)
            || offered.Command.ExpectedPreviewDigest != offered.PreviewDigest
            || !CharacterCareerCustomDrugPurchaseTransaction.IsDigest(offered.PreviewDigest)
            || !offered.Quote.Price.Exact
            || offered.Command.Request.TargetDrugId != input.Row.TargetDrugId)
            return new CareerCustomDrugPurchaseQuoteResult(null, null);
        var review = new CareerCustomDrugPurchaseReview(screen, version, offered);
        _customDrugPurchaseReviews.Add(review, new());
        return new CareerCustomDrugPurchaseQuoteResult(review, null);
    }, token);

    internal Task<CareerCustomDrugPurchaseResolution?> ConfirmCareerCustomDrugPurchaseAsync(CareerCustomDrugPurchaseReview review,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerCustomDrugPurchaseResolution?>(async () =>
    {
        if (!currentPage() || !CustomDrugPurchaseReviewCurrent(review)
            || !_customDrugPurchaseReviews.TryGetValue(review, out _)) return null;
        token.ThrowIfCancellationRequested();
        _customDrugPurchaseReviews.Remove(review); // Consume before the first await, including repeated queued taps.
        var entry = review.Screen.Entry;
        var command = review.Preview.Command with { ExplicitlyConfirmed = true };
        var pending = new CareerCustomDrugPurchasePending(command,
            CharacterCareerCustomDrugPurchaseTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
        bool retained = await Task.Run(() => WithCustomDrugPurchaseOwner(entry, true, service =>
        {
            token.ThrowIfCancellationRequested();
            if (!currentPage() || !CustomDrugPurchaseReviewCurrent(review)) return false;
            _careerCustomDrugPurchaseJournal!.Create(pending);
            return true;
        }), token);
        if (!retained) return null;
        if (!currentPage() || !CustomDrugPurchaseReviewCurrent(review) || token.IsCancellationRequested)
            return new(CareerCustomDrugPurchaseStatus.Pending, entry, pending);
        try
        {
            await Task.Run(() => WithCustomDrugPurchaseOwner(entry, true, service =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage() || !CustomDrugPurchaseReviewCurrent(review)) return false;
                if (_careerCustomDrugPurchaseJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    throw new InvalidOperationException("Custom-drug purchase recovery changed before dispatch.");
                service.Commit(entry.Owner.Owner, command, token);
                return true;
            }));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A thrown/canceled response may have committed. Only exact Lookup follows, never Commit again.
        }
        return await ResolveCareerCustomDrugPurchaseAsync(entry, pending, currentPage, token);
    }, token);

    internal Task<CareerCustomDrugPurchaseResolution?> RecoverCareerCustomDrugPurchaseAsync(CareerCustomDrugPurchaseScreen screen,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerCustomDrugPurchaseResolution?>(async () =>
    {
        if (!currentPage() || screen.Invalidated || !_customDrugPurchaseScreens.TryGetValue(screen, out _)
            || !IsCareerCustomDrugPurchaseIdentityCurrent(screen.Entry) || screen.Pending is not { } pending) return null;
        // A cold journal is data. A fresh live owner lease is required even for receipt lookup.
        return await ResolveCareerCustomDrugPurchaseAsync(screen.Entry, pending, currentPage, token);
    }, token);

    private async Task<CareerCustomDrugPurchaseResolution> ResolveCareerCustomDrugPurchaseAsync(CareerSocialEntry entry,
        CareerCustomDrugPurchasePending pending, Func<bool> currentPage, CancellationToken token)
    {
        var unresolved = new CareerCustomDrugPurchaseResolution(CareerCustomDrugPurchaseStatus.Pending, entry, pending);
        if (!currentPage() || !IsCareerCustomDrugPurchaseIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() => WithCustomDrugPurchaseOwner(entry, false, service =>
            {
                token.ThrowIfCancellationRequested();
                if (!pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    || _careerCustomDrugPurchaseJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    return new CharacterCareerCustomDrugPurchaseResult(CharacterCareerCustomDrugPurchaseOutcome.Conflict);
                return service.Lookup(entry.Owner.Owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest);
            }));
            if (!currentPage() || !IsCareerCustomDrugPurchaseIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            bool saved = result.Outcome is CharacterCareerCustomDrugPurchaseOutcome.Applied or CharacterCareerCustomDrugPurchaseOutcome.Replayed
                && receipt is not null && receipt.Command == pending.Command && receipt.CommandDigest == pending.CommandDigest
                && CharacterCareerCustomDrugPurchaseTransaction.IsCoherent(receipt);
            bool notApplied = result.Outcome == CharacterCareerCustomDrugPurchaseOutcome.NotFound && receipt is null;
            if ((!saved && !notApplied) || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!currentPage() || !IsCareerCustomDrugPurchaseIdentityCurrent(entry)
                || CaptureCareerSocialEntry() is not { } fresh
                || saved && fresh.Runner.SavedRevision < receipt!.CommittedWorkspaceRevision) return unresolved;
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || !IsCareerCustomDrugPurchaseIdentityCurrent(entry)) return unresolved;
            var readback = await TryRefreshWorkspaceAuthorityAsync(entry.Runner.WorkspaceId,
                expectedPayloadSha256: null, cancellationToken: token, allowReadOnlyProductCapture: true, expectedOwner: entry.Owner);
            // Canonical Lookup has authenticated this exact confirmed command in the durable
            // local receipt history. Later saves preserve that history but may change payload;
            // only the purchase revision itself must still match the receipt's payload digest.
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || readback is null || !readback.Matches(State)
                || saved && (readback.SavedRevision < receipt!.CommittedWorkspaceRevision
                    || readback.SavedRevision == receipt.CommittedWorkspaceRevision
                        && readback.PayloadSha256 != receipt.CharacterPayloadDigestAfter)) return unresolved;
            await Task.Run(() => WithCustomDrugPurchaseOwner(fresh, true, service =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage()) throw new OperationCanceledException();
                _careerCustomDrugPurchaseJournal!.ClearResolved(pending);
                return true;
            }));
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)) return unresolved;
            NotifyChanged();
            return new(saved ? CareerCustomDrugPurchaseStatus.Saved : CareerCustomDrugPurchaseStatus.NotApplied,
                fresh, null, saved ? receipt : null);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }
}
