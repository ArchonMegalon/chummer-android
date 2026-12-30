using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly ICharacterCareerFreeSpriteConversionService? _careerFreeSpriteConversion;
    private readonly CareerFreeSpriteConversionJournal? _careerFreeSpriteConversionJournal;
    private readonly ConditionalWeakTable<CareerFreeSpriteConversionScreen, string> _freeSpriteConversionScreens = new();
    private readonly ConditionalWeakTable<CareerFreeSpriteConversionReview, string> _freeSpriteConversionReviews = new();
    internal bool IsCareerFreeSpriteConversionIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner) && _shellPresenter.State.OwnerContext == entry.Owner
        && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);
    private bool FreeSpriteConversionScreenCurrent(CareerFreeSpriteConversionScreen screen)
        => _freeSpriteConversionScreens.TryGetValue(screen, out var identity) && IsCareerSocialEntryCurrent(screen.Entry)
        && identity == CareerFreeSpriteConversionModel.Identity(screen);
    internal Task<CareerFreeSpriteConversionScreen?> LoadCareerFreeSpriteConversionAsync(CareerSocialEntry entry, Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerFreeSpriteConversionScreen?>(async () =>
        {
            if (!currentPage() || !entry.Runner.IsCleanSavedSr5() || !IsCareerFreeSpriteConversionIdentityCurrent(entry)
                || CaptureCareerSocialEntry() is not { } fresh || fresh.Owner != entry.Owner
                || !fresh.Runner.SameSelection(entry.Runner)) return null;
            bool stale = !IsCareerSocialEntryCurrent(entry);
            var screen = await Task.Run<CareerFreeSpriteConversionScreen?>(() =>
            {
                token.ThrowIfCancellationRequested();
                if (_careerFreeSpriteConversion is null || _careerFreeSpriteConversionJournal is null)
                    return stale ? null : new CareerFreeSpriteConversionScreen(entry, null, Blocker: "free_sprite_conversion_unavailable");
                var pending = _careerFreeSpriteConversionJournal.Read(entry.Owner, entry.Runner.WorkspaceId);
                if (pending is not null)
                {
                    if (!pending.Matches(entry.Owner, entry.Runner.WorkspaceId)) return null;
                    // A departed recovery may have loaded a newer saved revision. Rebind
                    // only its validated pending operation on the same owner/activation.
                    if (stale) entry = fresh;
                    return new CareerFreeSpriteConversionScreen(entry, pending);
                }
                return stale ? null : new CareerFreeSpriteConversionScreen(entry, null);
            }, token);
            if (screen is null || !currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
            _freeSpriteConversionScreens.Add(screen, CareerFreeSpriteConversionModel.Identity(screen)); return screen;
        }, token);
    internal Task<CareerFreeSpriteConversionPreviewState?> PreviewCareerFreeSpriteConversionAsync(CareerFreeSpriteConversionScreen screen,
        Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerFreeSpriteConversionPreviewState?>(async () =>
        {
            if (!currentPage() || !FreeSpriteConversionScreenCurrent(screen) || screen.Pending is not null) return null;
            var entry = screen.Entry;
            var request = new CharacterCareerFreeSpriteConversionRequest(entry.Runner.WorkspaceId, Guid.NewGuid(),
                Guid.NewGuid(), entry.Runner.SavedRevision);
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage() || !IsCareerSocialEntryCurrent(entry)
                    || _careerFreeSpriteConversionJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is not null)
                    return new CharacterCareerFreeSpriteConversionPreviewResult(CharacterCareerFreeSpriteConversionOutcome.Conflict);
                return _careerFreeSpriteConversion!.Preview(entry.Owner, request);
            }, token);
            if (!currentPage() || !FreeSpriteConversionScreenCurrent(screen) || token.IsCancellationRequested) return null;
            if (result.Outcome != CharacterCareerFreeSpriteConversionOutcome.Available || result.Preview is not { } preview)
                return new(result.Outcome, Blocker: result.Error);
            if (!CareerFreeSpriteConversionModel.Matches(preview, request, entry)) return new(CharacterCareerFreeSpriteConversionOutcome.Conflict);
            var review = new CareerFreeSpriteConversionReview(screen, preview);
            _freeSpriteConversionReviews.Add(review, CareerFreeSpriteConversionModel.Identity(preview));
            return new(CharacterCareerFreeSpriteConversionOutcome.Available, review);
        }, token);
    internal void CancelCareerFreeSpriteConversion(CareerFreeSpriteConversionReview review) => _freeSpriteConversionReviews.Remove(review);
    internal Task<CareerFreeSpriteConversionResolution?> ConfirmCareerFreeSpriteConversionAsync(CareerFreeSpriteConversionReview review,
        Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerFreeSpriteConversionResolution?>(async () =>
        {
            if (!currentPage() || !FreeSpriteConversionScreenCurrent(review.Screen)
                || !_freeSpriteConversionReviews.TryGetValue(review, out var identity)
                || identity != CareerFreeSpriteConversionModel.Identity(review.Preview)) return null;
            token.ThrowIfCancellationRequested(); _freeSpriteConversionReviews.Remove(review);
            var entry = review.Screen.Entry;
            var command = review.Preview.Command with { ExplicitlyConfirmed = true };
            var pending = new CareerFreeSpriteConversionPending(command, CharacterCareerFreeSpriteConversionTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
            // Core owns its owner lease. Never nest a native owner lease around these calls.
            try
            {
                await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    if (!currentPage() || !IsCareerSocialEntryCurrent(entry)) throw new OperationCanceledException();
                    _careerFreeSpriteConversionJournal!.Create(pending);
                    // Once persisted, cancellation or a missing response keeps this original operation pending.
                    token.ThrowIfCancellationRequested();
                    if (!currentPage() || !IsCareerSocialEntryCurrent(entry)) throw new OperationCanceledException();
                    if (_careerFreeSpriteConversionJournal.Read(entry.Owner, entry.Runner.WorkspaceId) != pending) throw new InvalidDataException();
                    _ = _careerFreeSpriteConversion!.Commit(entry.Owner, command, token);
                });
            }
            catch (Exception error) when (error is not OutOfMemoryException) { }
            // Recovery is always read-only. NotFound never authorizes a second dispatch or retirement.
            return await ResolveFreeSpriteConversionAsync(entry, pending, currentPage, token);
        }, token);
    internal Task<CareerFreeSpriteConversionResolution?> RecoverCareerFreeSpriteConversionAsync(CareerFreeSpriteConversionScreen screen,
        Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerFreeSpriteConversionResolution?>(async () =>
        {
            if (!currentPage() || !FreeSpriteConversionScreenCurrent(screen) || screen.Pending is not { } pending) return null;
            if (_careerFreeSpriteConversionJournal!.Read(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId) != pending) return null;
            return await ResolveFreeSpriteConversionAsync(screen.Entry, pending, currentPage, token);
        }, token);
    private async Task<CareerFreeSpriteConversionResolution> ResolveFreeSpriteConversionAsync(CareerSocialEntry entry,
        CareerFreeSpriteConversionPending pending, Func<bool> currentPage, CancellationToken token)
    {
        var unresolved = new CareerFreeSpriteConversionResolution(CareerFreeSpriteConversionStatus.Pending, entry, pending);
        if (!currentPage() || !IsCareerFreeSpriteConversionIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    || _careerFreeSpriteConversionJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    return new CharacterCareerFreeSpriteConversionResult(CharacterCareerFreeSpriteConversionOutcome.Conflict);
                var observed = _careerFreeSpriteConversion!.Lookup(entry.Owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest);
                // NotFound is not proof that an uncertain dispatch was never applied.
                // Cold recovery never commits, retires, or replaces the operation ID.
                return observed;
            });
            if (!currentPage() || !IsCareerFreeSpriteConversionIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            bool terminal = result.Outcome is CharacterCareerFreeSpriteConversionOutcome.Replayed or CharacterCareerFreeSpriteConversionOutcome.Applied
;
            if (!terminal || receipt is null || receipt.Command != pending.Command || receipt.CommandDigest != pending.CommandDigest
                || !CharacterCareerFreeSpriteConversionTransaction.IsCoherent(receipt)
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!currentPage() || !IsCareerFreeSpriteConversionIdentityCurrent(entry) || CaptureCareerSocialEntry() is not { } fresh
                || fresh.Owner != entry.Owner || !fresh.Runner.SameSelection(entry.Runner)
                || fresh.Runner.SavedRevision < receipt.CommittedWorkspaceRevision) return unresolved;
            // The refresh may advance the saved revision before the roster sync fails.
            // Keep the original operation pending and readable on that same selection.
            unresolved = unresolved with { Entry = fresh };
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || token.IsCancellationRequested) return unresolved;
            // Recheck after reload, then clear only this exact durable journal entry.
            var checkedResult = await Task.Run(() => _careerFreeSpriteConversion!.Lookup(fresh.Owner, pending.Command.Request.WorkspaceId,
                pending.Command.Request.OperationId, pending.CommandDigest));
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || token.IsCancellationRequested
                || checkedResult.Receipt?.ReceiptDigest != receipt.ReceiptDigest
                || !CharacterCareerFreeSpriteConversionTransaction.IsCoherent(checkedResult.Receipt)
                || checkedResult.Outcome != result.Outcome) return unresolved;
            _careerFreeSpriteConversionJournal!.ClearResolved(pending);
            NotifyChanged();
            return new(CareerFreeSpriteConversionStatus.Saved, fresh, null, receipt);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }
}
