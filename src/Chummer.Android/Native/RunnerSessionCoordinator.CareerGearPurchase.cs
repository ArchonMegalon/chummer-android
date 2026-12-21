using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Root wires these optional dependencies. Missing wiring grants no purchase capability.
    private readonly ICharacterCareerGearPurchaseService? _careerGearPurchases;
    private readonly CareerGearPurchaseJournal? _careerGearPurchaseJournal;
    private readonly ConditionalWeakTable<CareerGearPurchaseScreen, object> _gearPurchaseScreens = new();
    private readonly ConditionalWeakTable<CareerGearPurchaseReview, object> _gearPurchaseReviews = new();
    private (CareerSocialEntry Entry, CareerGearPurchaseInput Input)? _gearPurchaseDraft;

    public bool CanEnterCareerGearPurchase
        => _careerGearPurchases is not null && _careerGearPurchaseJournal is not null && HasSavedCareerCommerceContext;

    internal bool IsCareerGearPurchaseIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner)
            && _shellPresenter.State.OwnerContext == entry.Owner
            && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);

    private bool GearPurchaseScreenCurrent(CareerGearPurchaseScreen screen)
        => _gearPurchaseScreens.TryGetValue(screen, out _) && IsCareerSocialEntryCurrent(screen.Entry);

    private bool GearPurchaseReviewCurrent(CareerGearPurchaseReview review)
        => !review.Canceled && GearPurchaseScreenCurrent(review.Screen)
            && review.SelectionVersion == review.Screen.SelectionVersion;

    private T WithGearPurchaseOwner<T>(CareerSocialEntry entry, bool exactRevision,
        Func<ICharacterCareerGearPurchaseService, T> action)
    {
        if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority)
            throw new InvalidOperationException("The gear purchase owner changed.");
        var purchases = _careerGearPurchases
            ?? throw new InvalidOperationException("Gear purchases are unavailable.");

        T Perform(ICharacterCareerGearPurchaseService current)
        {
            if (!IsCareerGearPurchaseIdentityCurrent(entry) || State.ConflictState is not null
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
                || exactRevision && !IsCareerSocialEntryCurrent(entry))
                throw new InvalidOperationException("The gear purchase selection changed.");
            return action(current);
        }

        if (purchases is WorkspaceCharacterCareerGearPurchaseService production)
            return production.RunWithOwnerLease(authority, entry.Owner, Perform);

        if (!authority.TryAcquire(entry.Owner, out var lease))
            throw new InvalidOperationException("The gear purchase owner changed.");
        using (lease)
        {
            if (lease.Stamp != entry.Owner)
                throw new InvalidOperationException("The gear purchase owner changed.");
            return Perform(purchases);
        }
    }

    internal Task<CareerGearPurchaseScreen?> LoadCareerGearPurchaseAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerGearPurchaseScreen?>(async () =>
    {
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry)
            || _careerGearPurchases is null || _careerGearPurchaseJournal is null) return null;
        var screen = await Task.Run(() => WithGearPurchaseOwner(entry, true, purchases =>
        {
            token.ThrowIfCancellationRequested();
            var pending = _careerGearPurchaseJournal.Read(entry.Owner, entry.Runner.WorkspaceId);
            // Recovery must not depend on the source catalog being available after restart.
            var queryResult = pending is not null ? null : purchases.QueryCatalog(entry.Owner.Owner,
                new(entry.Runner.WorkspaceId, entry.Runner.SavedRevision), token);
            return new CareerGearPurchaseScreen(entry, pending, queryResult);
        }), token);
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
        if (screen.CatalogResult?.Catalog is { } catalog
            && (catalog.Snapshot.OwnerId != entry.Owner.Owner.NormalizedValue
                || catalog.Snapshot.WorkspaceId != entry.Runner.WorkspaceId
                || catalog.Snapshot.WorkspaceRevision != entry.Runner.SavedRevision)) return null;
        _gearPurchaseScreens.Add(screen, new());
        if (screen.Pending is null && _gearPurchaseDraft is { } draft
            && draft.Entry.Owner == entry.Owner && draft.Entry.Runner.SameSelection(entry.Runner)
            && draft.Entry.Runner.ContentRevision == entry.Runner.ContentRevision
            && draft.Entry.Runner.SavedRevision == entry.Runner.SavedRevision
            && screen.CatalogResult is { Outcome: CharacterCareerGearPurchaseOutcome.Available, Blockers.Count: 0, Catalog: { } fresh })
        {
            var row = fresh.Rows.SingleOrDefault(row => row.SourceId == draft.Input.Row.SourceId);
            if (row is not null && CareerGearPurchaseScreen.CanSelect(row))
                screen.Change(draft.Input.Rebind(row));
        }
        return screen;
    }, token);

    internal bool SelectCareerGearPurchase(CareerGearPurchaseScreen screen, CharacterCareerGearPurchaseCatalogRow row)
    {
        if (!GearPurchaseScreenCurrent(screen) || screen.Pending is not null
            || screen.CatalogResult is not { Outcome: CharacterCareerGearPurchaseOutcome.Available, Blockers.Count: 0, Catalog: { } catalog }
            || !catalog.Rows.Any(candidate => ReferenceEquals(candidate, row))
            || !CareerGearPurchaseScreen.CanSelect(row)) return false;
        screen.Change(CareerGearPurchaseInput.From(row));
        _gearPurchaseDraft = (screen.Entry, screen.Input!);
        return true;
    }

    internal void ClearCareerGearPurchaseSelection(CareerGearPurchaseScreen screen)
    {
        if (!GearPurchaseScreenCurrent(screen) || screen.Pending is not null) return;
        screen.Change(null);
        _gearPurchaseDraft = null;
    }

    internal bool ConfigureCareerGearPurchase(CareerGearPurchaseScreen screen, int rating,
        string quantity, string markup, bool blackMarketDiscount,
        CharacterCareerGearPurchaseAmmunitionSelection? ammunition = null,
        CharacterCareerGearPurchaseAutosoftSelection? autosoft = null,
        CharacterCareerGearPurchaseAutosoftHost? autosoftHost = null)
    {
        if (!GearPurchaseScreenCurrent(screen) || screen.Pending is not null || screen.Input is not { } input) return false;
        screen.Change(input with { Rating = rating, Quantity = quantity, MarkupPercent = markup,
            BlackMarketDiscount = blackMarketDiscount, Ammunition = ammunition,
            Autosoft = autosoft, AutosoftHost = autosoftHost });
        _gearPurchaseDraft = (screen.Entry, screen.Input!);
        return true;
    }

    internal void CancelCareerGearPurchase(CareerGearPurchaseReview review)
    {
        review.Canceled = true;
        _gearPurchaseReviews.Remove(review);
    }

    internal Task<CareerGearPurchaseQuoteResult> PreviewCareerGearPurchaseAsync(CareerGearPurchaseScreen screen,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync(async () =>
    {
        if (!currentPage() || !GearPurchaseScreenCurrent(screen) || screen.Pending is not null
            || screen.Input is not { } input)
            return new CareerGearPurchaseQuoteResult(null, "gear_input_invalid");
        if (input.Row.AutosoftChoices is not null && (input.Autosoft is null || input.AutosoftHost is null))
            return new CareerGearPurchaseQuoteResult(null, "gear_autosoft_selection_required_or_stale");
        if (!input.TryValues(out var quantity, out var markup))
            return new CareerGearPurchaseQuoteResult(null, "gear_input_invalid");
        long version = screen.SelectionVersion;
        var entry = screen.Entry;
        var result = await Task.Run(() => WithGearPurchaseOwner(entry, true, purchases =>
        {
            token.ThrowIfCancellationRequested();
            if (!currentPage() || version != screen.SelectionVersion
                || _careerGearPurchaseJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is not null)
                return new CharacterCareerGearPurchasePreviewResult(CharacterCareerGearPurchaseOutcome.Conflict);
            var now = DateTime.Now;
            var date = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified);
            var request = new CharacterCareerGearPurchaseRequest(entry.Runner.WorkspaceId, Guid.NewGuid(),
                input.Row.SourceId, input.Rating, quantity, date, markup, input.BlackMarketDiscount,
                ParentGearId: input.AutosoftHost?.GearId) { Ammunition = input.Ammunition, Autosoft = input.Autosoft };
            // Pass the exact catalog selection object. Never fall back to unbound Preview.
            var quote = purchases.Preview(entry.Owner.Owner, request, input.Row.Selection!);
            if (quote.Preview is { } preview && (preview.Command.Request != request
                || preview.Command.Binding != input.Row.Selection!.Binding))
                return new CharacterCareerGearPurchasePreviewResult(CharacterCareerGearPurchaseOutcome.Conflict);
            return quote;
        }), token);
        if (!currentPage() || !GearPurchaseScreenCurrent(screen) || token.IsCancellationRequested
            || version != screen.SelectionVersion) return new CareerGearPurchaseQuoteResult(null, "gear_catalog_selection_stale");
        if (result.Outcome != CharacterCareerGearPurchaseOutcome.Available || result.Preview is not { } offered)
            return new CareerGearPurchaseQuoteResult(null, result.Error);
        if (offered.Command.ExplicitlyConfirmed || !CharacterCareerGearPurchaseTransaction.IsBoundCommand(offered.Command)
            || offered.Command.ExpectedPreviewDigest != offered.PreviewDigest
            || !CharacterCareerGearPurchaseTransaction.IsDigest(offered.PreviewDigest)
            || offered.Quote.Source.SourceId != input.Row.SourceId || offered.Quote.Host != input.AutosoftHost)
            return new CareerGearPurchaseQuoteResult(null, null);
        var review = new CareerGearPurchaseReview(screen, version, offered);
        _gearPurchaseReviews.Add(review, new());
        return new CareerGearPurchaseQuoteResult(review, null);
    }, token);

    internal Task<CareerGearPurchaseResolution?> ConfirmCareerGearPurchaseAsync(CareerGearPurchaseReview review,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerGearPurchaseResolution?>(async () =>
    {
        if (!currentPage() || !GearPurchaseReviewCurrent(review)
            || !_gearPurchaseReviews.TryGetValue(review, out _)) return null;
        token.ThrowIfCancellationRequested();
        _gearPurchaseReviews.Remove(review); // Consume before the first await, including repeated queued taps.
        var entry = review.Screen.Entry;
        var command = review.Preview.Command with { ExplicitlyConfirmed = true };
        var pending = new CareerGearPurchasePending(command,
            CharacterCareerGearPurchaseTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
        bool retained = await Task.Run(() => WithGearPurchaseOwner(entry, true, purchases =>
        {
            token.ThrowIfCancellationRequested();
            if (!currentPage() || !GearPurchaseReviewCurrent(review)) return false;
            _careerGearPurchaseJournal!.Create(pending);
            return true;
        }), token);
        if (!retained) return null;
        if (!currentPage() || !GearPurchaseReviewCurrent(review) || token.IsCancellationRequested)
            return new(CareerGearPurchaseStatus.Pending, entry, pending);
        try
        {
            await Task.Run(() => WithGearPurchaseOwner(entry, true, purchases =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage() || !GearPurchaseReviewCurrent(review)) return false;
                if (_careerGearPurchaseJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    throw new InvalidOperationException("Gear purchase recovery changed before dispatch.");
                purchases.Commit(entry.Owner.Owner, command, token);
                return true;
            }));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A thrown/canceled response may have committed. Only exact Lookup follows, never Commit again.
        }
        return await ResolveCareerGearPurchaseAsync(entry, pending, currentPage, token);
    }, token);

    internal Task<CareerGearPurchaseResolution?> RecoverCareerGearPurchaseAsync(CareerGearPurchaseScreen screen,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerGearPurchaseResolution?>(async () =>
    {
        if (!currentPage() || !GearPurchaseScreenCurrent(screen) || screen.Pending is not { } pending) return null;
        // A cold journal is data. A fresh live owner lease is required even for receipt lookup.
        return await ResolveCareerGearPurchaseAsync(screen.Entry, pending, currentPage, token);
    }, token);

    private async Task<CareerGearPurchaseResolution> ResolveCareerGearPurchaseAsync(CareerSocialEntry entry,
        CareerGearPurchasePending pending, Func<bool> currentPage, CancellationToken token)
    {
        var unresolved = new CareerGearPurchaseResolution(CareerGearPurchaseStatus.Pending, entry, pending);
        if (!currentPage() || !IsCareerGearPurchaseIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() => WithGearPurchaseOwner(entry, false, purchases =>
            {
                token.ThrowIfCancellationRequested();
                if (!pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    || _careerGearPurchaseJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    return new CharacterCareerGearPurchaseResult(CharacterCareerGearPurchaseOutcome.Conflict);
                return purchases.Lookup(entry.Owner.Owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest);
            }));
            if (!currentPage() || !IsCareerGearPurchaseIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            bool saved = result.Outcome is CharacterCareerGearPurchaseOutcome.Applied or CharacterCareerGearPurchaseOutcome.Replayed
                && receipt is not null && receipt.Command == pending.Command && receipt.CommandDigest == pending.CommandDigest
                && CharacterCareerGearPurchaseTransaction.IsCoherent(receipt);
            bool notApplied = result.Outcome == CharacterCareerGearPurchaseOutcome.NotFound && receipt is null;
            if ((!saved && !notApplied) || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            // This path owns the shell sync below. Use the bound display batch so
            // its overview and initial section share only immutable evaluation;
            // live owner/source checks and the later authority reads still run.
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!currentPage() || !IsCareerGearPurchaseIdentityCurrent(entry)
                || CaptureCareerSocialEntry() is not { } fresh
                || fresh.Owner != entry.Owner || !fresh.Runner.SameSelection(entry.Runner)
                || saved && fresh.Runner.SavedRevision < receipt!.CommittedWorkspaceRevision) return unresolved;
            // A stopped sync must leave the pending operation readable at the revision just loaded.
            unresolved = unresolved with { Entry = fresh };
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || !IsCareerGearPurchaseIdentityCurrent(entry)) return unresolved;
            var readback = await TryRefreshWorkspaceAuthorityAsync(entry.Runner.WorkspaceId,
                expectedPayloadSha256: null, cancellationToken: token, allowReadOnlyProductCapture: true, expectedOwner: entry.Owner);
            // Canonical Lookup has authenticated this exact confirmed command in the durable
            // local receipt history. Later saves preserve that history but may change payload;
            // only the purchase revision itself must still match the receipt's payload digest.
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || readback is null || !readback.Matches(State)
                || saved && (readback.SavedRevision < receipt!.CommittedWorkspaceRevision
                    || readback.SavedRevision == receipt.CommittedWorkspaceRevision
                        && readback.PayloadSha256 != receipt.CharacterPayloadDigestAfter)) return unresolved;
            await Task.Run(() => WithGearPurchaseOwner(fresh, true, purchases =>
            {
                token.ThrowIfCancellationRequested();
                _careerGearPurchaseJournal!.ClearResolved(pending);
                return true;
            }));
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)) return unresolved;
            // A definitive miss keeps the current UI intent, including an intentional
            // edit or clear. Load rebinds it only at the same revision; never revive a review.
            if (saved) _gearPurchaseDraft = null;
            NotifyChanged();
            return new(saved ? CareerGearPurchaseStatus.Saved : CareerGearPurchaseStatus.NotApplied,
                fresh, null, saved ? receipt : null);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }
}
