using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

internal sealed record Sr6CareerAttributeScreen(CharacterOverviewState Display,
    IReadOnlyList<Sr6CareerAttributeResult> Options, Sr6CareerAttributeCommand? Pending, bool Unavailable = false);
internal sealed record Sr6CareerAttributeReview(Sr6CareerAttributeScreen Screen, Sr6CareerAttributeCommand Command);
internal sealed record Sr6CareerAttributeResolution(Sr6CareerAttributeReceipt? Receipt, bool Refreshed = false, bool Rejected = false);

public sealed partial class RunnerSessionCoordinator
{
    private readonly ISr6CareerAttributeAdvancementService? _sr6CareerAttributes;
    private readonly Sr6CareerAttributePendingStore? _sr6CareerAttributePending;
    private readonly ConditionalWeakTable<Sr6CareerAttributeReview, Sr6AttributeIssuedReview> _sr6AttributeReviews = new();
    private Sr6CareerAttributeScreen? _sr6AttributeScreen;
    private sealed class Sr6AttributeIssuedReview(string digest) { internal readonly string Digest = digest; internal bool Started; }

    internal static bool IsSr6Career(CharacterOverviewState display) => display.Profile?.Created == true
        && string.Equals(display.Rules?.GameEdition, "SR6", StringComparison.OrdinalIgnoreCase);
    internal bool CanOpenSr6CareerAttributes(CharacterOverviewState display)
        => IsSr6Career(display) && !State.IsDirty && State.ContentRevision == State.SavedRevision
            && IsNativeEditDisplayCurrent(display);
    internal bool IsSr6CareerAttributeOwnerVisible(Sr6CareerAttributeScreen screen)
        => IsSr6Career(State) && IsPrerequisiteOriginalOwnerVisible(screen.Display);
    internal bool IsSr6CareerAttributeScreenCurrent(Sr6CareerAttributeScreen screen)
        => ReferenceEquals(screen, _sr6AttributeScreen) && CanOpenSr6CareerAttributes(screen.Display);

    internal Task<Sr6CareerAttributeScreen?> LoadSr6CareerAttributesAsync(CharacterOverviewState display,
        Func<bool> currentPage, CancellationToken ct = default) => WithWorkspaceActivationGateAsync(async () =>
    {
        if (!currentPage() || !CanOpenSr6CareerAttributes(display) || display.DisplayOwnerContext is not { IsValid: true } owner
            || display.WorkspaceId is not { } workspace) return null;
        _sr6AttributeScreen = null;
        if (_sr6CareerAttributes is null || _sr6CareerAttributePending is null) return Accept([], null, true);
        try
        {
            var pending = await Task.Run(() => _sr6CareerAttributePending.Read(owner, workspace), ct);
            if (!currentPage() || !CanOpenSr6CareerAttributes(display)) return null;
            if (pending is not null) return Accept([], pending);
            // These are Core identifiers, not an Android eligibility or cost table.
            string[] attributeIds = ["Body", "Agility", "Reaction", "Strength", "Willpower", "Logic", "Intuition", "Charisma"];
            var options = await Task.Run(() => attributeIds
                .Select(id => _sr6CareerAttributes.Quote(owner, workspace, id)).ToArray(), ct);
            if (!currentPage() || !CanOpenSr6CareerAttributes(display)) return null;
            foreach (var option in options)
                if (option.Quote is { } q && (q.OwnerId != owner.Owner.NormalizedValue || q.WorkspaceId != workspace
                    || q.WorkspaceRevision != display.SavedRevision || q.Schema != Sr6CareerAttributeSchemas.QuoteV1
                    || Sr6CareerAttributeIntegrity.BindingDigest(q) != q.BindingDigest)) return Accept([], null, true);
            return Accept(options, null);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        { return currentPage() && CanOpenSr6CareerAttributes(display) ? Accept([], null, true) : null; }

        Sr6CareerAttributeScreen Accept(IReadOnlyList<Sr6CareerAttributeResult> options, Sr6CareerAttributeCommand? pending,
            bool unavailable = false) => _sr6AttributeScreen = new(display, options, pending, unavailable);
    }, ct);

    internal Sr6CareerAttributeReview? ReviewSr6CareerAttribute(Sr6CareerAttributeScreen screen, Sr6CareerAttributeQuote quote)
    {
        if (!IsSr6CareerAttributeScreenCurrent(screen) || screen.Pending is not null || screen.Unavailable || !quote.CanAdvance
            || !screen.Options.Any(row => row.Outcome == Sr6CareerAttributeOutcome.Available && ReferenceEquals(row.Quote, quote))) return null;
        var command = new Sr6CareerAttributeCommand(quote, Guid.NewGuid(), DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified), true);
        if (!Sr6CareerAttributeIntegrity.TryFreezeCommand(command, out command)) return null;
        var review = new Sr6CareerAttributeReview(screen, command);
        _sr6AttributeReviews.Add(review, new(Sr6CareerAttributeIntegrity.Digest(command)));
        return review;
    }

    internal void CancelSr6CareerAttribute(Sr6CareerAttributeReview review) => _sr6AttributeReviews.Remove(review);
    internal bool IsSr6CareerAttributeReviewCurrent(Sr6CareerAttributeReview review)
        => IsSr6CareerAttributeScreenCurrent(review.Screen) && _sr6AttributeReviews.TryGetValue(review, out var issued)
            && !issued.Started && issued.Digest == Sr6CareerAttributeIntegrity.Digest(review.Command);

    internal Task<Sr6CareerAttributeResolution?> ConfirmSr6CareerAttributeAsync(Sr6CareerAttributeReview review,
        Func<bool> currentPage, CancellationToken ct = default) => WithWorkspaceActivationGateAsync(async () =>
    {
        if (!currentPage() || !IsSr6CareerAttributeReviewCurrent(review) || _sr6CareerAttributes is null
            || _sr6CareerAttributePending is null || !_sr6AttributeReviews.TryGetValue(review, out var issued)) return null;
        ct.ThrowIfCancellationRequested();
        issued.Started = true;
        var display = review.Screen.Display;
        var owner = display.DisplayOwnerContext!.Value;
        try
        {
            // Retire the review before any await. The exact intent must be durable before Core is called.
            await Task.Run(() => _sr6CareerAttributePending.Create(review.Command));
            if (!currentPage() || !CanOpenSr6CareerAttributes(display) || ct.IsCancellationRequested)
            {
                // This invocation provably has not entered Core. Retire only its exact intent.
                await Task.Run(() => _sr6CareerAttributePending.ClearResolved(review.Command));
                return null;
            }
            Sr6CareerAttributeResult? result = null;
            try { result = await Task.Run(() => _sr6CareerAttributes.Advance(owner, review.Command)); }
            catch (Exception error) when (error is not OutOfMemoryException) { /* Lookup only after a lost response. */ }
            if (!currentPage() || !IsSr6CareerAttributeOwnerVisible(review.Screen)) return null;
            var resolved = await ResolveSr6CareerAttributeAsync(review.Screen, review.Command, currentPage);
            // An explicit rejection plus a fresh exact absence is different from an uncertain write.
            if (resolved.Receipt is null && result?.Outcome is (Sr6CareerAttributeOutcome.Conflict or Sr6CareerAttributeOutcome.Blocked)
                && currentPage() && CanOpenSr6CareerAttributes(display))
            {
                var lookup = await Task.Run(() => _sr6CareerAttributes.Lookup(owner, review.Command));
                if (lookup.Outcome == Sr6CareerAttributeOutcome.NotFound && currentPage() && CanOpenSr6CareerAttributes(display))
                {
                    await Task.Run(() => _sr6CareerAttributePending.ClearResolved(review.Command));
                    return new Sr6CareerAttributeResolution(null, Rejected: true);
                }
            }
            return currentPage() && IsSr6CareerAttributeOwnerVisible(review.Screen) ? resolved : null;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        { return currentPage() && IsSr6CareerAttributeOwnerVisible(review.Screen) ? new(null) : null; }
    }, ct);

    internal Task<Sr6CareerAttributeResolution?> RecoverSr6CareerAttributeAsync(Sr6CareerAttributeScreen screen,
        Func<bool> currentPage, CancellationToken ct = default) => WithWorkspaceActivationGateAsync(async () =>
    {
        if (!currentPage() || !IsSr6CareerAttributeScreenCurrent(screen) || screen.Pending is not { } pending
            || _sr6CareerAttributes is null || _sr6CareerAttributePending is null) return null;
        try
        {
            var retained = await Task.Run(() => _sr6CareerAttributePending.Read(screen.Display.DisplayOwnerContext!.Value,
                screen.Display.WorkspaceId!.Value), ct);
            if (!currentPage() || !IsSr6CareerAttributeOwnerVisible(screen)
                || Sr6CareerAttributeIntegrity.Digest(retained) != Sr6CareerAttributeIntegrity.Digest(pending)) return null;
            // A new owner stamp may read its saved result, never replay the old command.
            return await ResolveSr6CareerAttributeAsync(screen, pending, currentPage);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        { return currentPage() && IsSr6CareerAttributeOwnerVisible(screen) ? new(null) : null; }
    }, ct);

    private async Task<Sr6CareerAttributeResolution> ResolveSr6CareerAttributeAsync(Sr6CareerAttributeScreen screen,
        Sr6CareerAttributeCommand command, Func<bool> currentPage)
    {
        var owner = screen.Display.DisplayOwnerContext!.Value;
        var found = await Task.Run(() => _sr6CareerAttributes!.Lookup(owner, command));
        if (!currentPage() || !IsSr6CareerAttributeOwnerVisible(screen)) return new(null);
        if (found.Outcome is not (Sr6CareerAttributeOutcome.Applied or Sr6CareerAttributeOutcome.Replayed)
            || found.Receipt is not { } receipt || Sr6CareerAttributeIntegrity.Digest(receipt.Command) != Sr6CareerAttributeIntegrity.Digest(command)
            || receipt.ReceiptDigest != Sr6CareerAttributeIntegrity.ReceiptDigest(receipt)
            || receipt.CommittedRevision != command.Quote.WorkspaceRevision + 1) return new(null);
        try
        {
            if (_presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh) return new(receipt);
            await refresh.LoadAsync(owner, command.Quote.WorkspaceId, CancellationToken.None);
            if (!currentPage() || !IsSr6CareerAttributeOwnerVisible(screen)) return new(null);
            await SyncShellAsync(CancellationToken.None);
            if (!currentPage() || !IsSr6CareerAttributeOwnerVisible(screen)) return new(null);
            if (!CanOpenSr6CareerAttributes(State) || State.SavedRevision < receipt.CommittedRevision) return new(receipt);
            await Task.Run(() => _sr6CareerAttributePending!.ClearResolved(command));
            return currentPage() && IsSr6CareerAttributeOwnerVisible(screen) ? new(receipt, true) : new(null);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        { return currentPage() && IsSr6CareerAttributeOwnerVisible(screen) ? new(receipt) : new(null); }
    }
}
