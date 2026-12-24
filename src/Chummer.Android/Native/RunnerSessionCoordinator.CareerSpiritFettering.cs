using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly ICharacterCareerSpiritFetteringService? _careerSpiritFettering;
    private readonly CareerSpiritFetteringJournal? _careerSpiritFetteringJournal;
    private readonly ConditionalWeakTable<CareerSpiritFetteringScreen, string> _spiritFetteringScreens = new();
    private readonly ConditionalWeakTable<CareerSpiritFetteringReview, string> _spiritFetteringReviews = new();
    internal bool IsCareerSpiritFetteringIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner) && _shellPresenter.State.OwnerContext == entry.Owner
        && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);
    private bool SpiritFetteringScreenCurrent(CareerSpiritFetteringScreen screen)
        => _spiritFetteringScreens.TryGetValue(screen, out var identity) && IsCareerSocialEntryCurrent(screen.Entry)
        && identity == CareerSpiritFetteringModel.Identity(screen);
    internal Task<CareerSpiritFetteringScreen?> LoadCareerSpiritFetteringAsync(CareerSocialEntry entry, Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerSpiritFetteringScreen?>(async () =>
        {
            if (!currentPage() || !entry.Runner.IsCleanSavedSr5() || !IsCareerSpiritFetteringIdentityCurrent(entry)
                || CaptureCareerSocialEntry() is not { } fresh || fresh.Owner != entry.Owner
                || !fresh.Runner.SameSelection(entry.Runner)) return null;
            bool stale = !IsCareerSocialEntryCurrent(entry);
            var screen = await Task.Run<CareerSpiritFetteringScreen?>(() =>
            {
                token.ThrowIfCancellationRequested();
                if (_careerSpiritFettering is null || _careerSpiritFetteringJournal is null)
                    return stale ? null : new CareerSpiritFetteringScreen(entry, null, Blocker: "spirit_fettering_unavailable");
                var pending = _careerSpiritFetteringJournal.Read(entry.Owner, entry.Runner.WorkspaceId);
                if (pending is not null)
                {
                    if (!pending.Matches(entry.Owner, entry.Runner.WorkspaceId)) return null;
                    // A reload may have advanced the revision before departure. Only
                    // this validated recovery may rebind the same owner/activation.
                    if (stale) entry = fresh;
                    return new CareerSpiritFetteringScreen(entry, pending);
                }
                if (stale) return null;
                var list = _careerSpiritFettering.List(entry.Owner, entry.Runner.WorkspaceId, entry.Runner.SavedRevision);
                return list.Outcome == CharacterCareerSpiritFetteringOutcome.Available && list.CurrentWorkspaceRevision == entry.Runner.SavedRevision
                    ? new CareerSpiritFetteringScreen(entry, null, list.Entries)
                    : new CareerSpiritFetteringScreen(entry, null, Blocker: list.Error ?? "spirit_fettering_unavailable");
            }, token);
            if (screen is null || !currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
            _spiritFetteringScreens.Add(screen, CareerSpiritFetteringModel.Identity(screen)); return screen;
        }, token);
    internal Task<CareerSpiritFetteringPreviewState?> PreviewCareerSpiritFetteringAsync(CareerSpiritFetteringScreen screen,
        CharacterCareerSpiritFetteringEntry selection, Func<bool> currentPage, CancellationToken token)
        => PreviewCareerSpiritOperation5724Async(screen, selection, null, currentPage, token);

    internal Task<CareerSpiritFetteringPreviewState?> PreviewCareerSpiritName5724Async(CareerSpiritFetteringScreen screen,
        CharacterCareerSpiritFetteringEntry selection, string requestedName, Func<bool> currentPage, CancellationToken token)
        => PreviewCareerSpiritOperation5724Async(screen, selection, requestedName, currentPage, token);

    private Task<CareerSpiritFetteringPreviewState?> PreviewCareerSpiritOperation5724Async(CareerSpiritFetteringScreen screen,
        CharacterCareerSpiritFetteringEntry selection, string? requestedName, Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerSpiritFetteringPreviewState?>(async () =>
        {
            if (!currentPage() || !SpiritFetteringScreenCurrent(screen) || screen.Pending is not null
                || screen.Spirits?.Any(x => ReferenceEquals(x, selection)) != true) return null;
            var entry = screen.Entry;
            var request = new CharacterCareerSpiritFetteringRequest(entry.Runner.WorkspaceId, Guid.NewGuid(), selection.SpiritId,
                requestedName is null ? !selection.Fettered : selection.Fettered,
                DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified)) { RequestedName = requestedName };
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage() || !IsCareerSocialEntryCurrent(entry)
                    || _careerSpiritFetteringJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is not null)
                    return new CharacterCareerSpiritFetteringPreviewResult(CharacterCareerSpiritFetteringOutcome.Conflict);
                return _careerSpiritFettering!.Preview(entry.Owner, request);
            }, token);
            if (!currentPage() || !SpiritFetteringScreenCurrent(screen) || token.IsCancellationRequested) return null;
            if (result.Outcome != CharacterCareerSpiritFetteringOutcome.Available || result.Preview is not { } preview)
                return new(result.Outcome, Blocker: result.Error);
            if (!CareerSpiritFetteringModel.Matches(preview, request, entry)) return new(CharacterCareerSpiritFetteringOutcome.Conflict);
            var review = new CareerSpiritFetteringReview(screen, preview);
            _spiritFetteringReviews.Add(review, CareerSpiritFetteringModel.Identity(preview));
            return new(CharacterCareerSpiritFetteringOutcome.Available, review);
        }, token);
    internal void CancelCareerSpiritFettering(CareerSpiritFetteringReview review) => _spiritFetteringReviews.Remove(review);
    internal Task<CareerSpiritFetteringResolution?> ConfirmCareerSpiritFetteringAsync(CareerSpiritFetteringReview review,
        Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerSpiritFetteringResolution?>(async () =>
        {
            if (!currentPage() || !SpiritFetteringScreenCurrent(review.Screen)
                || !_spiritFetteringReviews.TryGetValue(review, out var identity)
                || identity != CareerSpiritFetteringModel.Identity(review.Preview)) return null;
            token.ThrowIfCancellationRequested(); _spiritFetteringReviews.Remove(review);
            var entry = review.Screen.Entry;
            var command = review.Preview.Command with { ExplicitlyConfirmed = true };
            var pending = new CareerSpiritFetteringPending(command, CharacterCareerSpiritFetteringTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
            // Core owns its owner lease. Never nest a native owner lease around these calls.
            CharacterCareerSpiritFetteringResult? dispatch = null;
            bool dispatchStarted = false;
            bool journalAbsent = false;
            try
            {
                await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    if (!currentPage() || !IsCareerSocialEntryCurrent(entry)) throw new OperationCanceledException();
                    try { _careerSpiritFetteringJournal!.Create(pending); }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    {
                        // A write can throw after publishing. Only a successful read showing
                        // no record before Commit rules out an outstanding operation.
                        journalAbsent = _careerSpiritFetteringJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is null;
                        if (!journalAbsent) throw;
                        return;
                    }
                    // Cancellation or navigation after persistence still retires this exact operation below.
                    token.ThrowIfCancellationRequested();
                    if (!currentPage() || !IsCareerSocialEntryCurrent(entry)) throw new OperationCanceledException();
                    if (_careerSpiritFetteringJournal.Read(entry.Owner, entry.Runner.WorkspaceId) != pending) throw new InvalidDataException();
                    dispatchStarted = true;
                    dispatch = _careerSpiritFettering!.Commit(entry.Owner, command, token);
                });
            }
            catch (Exception error) when (error is not OutOfMemoryException) { }
            if (journalAbsent)
                return currentPage() && IsCareerSocialEntryCurrent(entry) && !token.IsCancellationRequested
                    ? new CareerSpiritFetteringResolution(CareerSpiritFetteringStatus.NotStarted, entry, null)
                    : null;
            // Only a known non-dispatch/non-application may be retired here. A missing
            // response is reconciled by read-only lookup of the original operation.
            if ((!dispatchStarted || dispatch?.Outcome is CharacterCareerSpiritFetteringOutcome.Conflict
                or CharacterCareerSpiritFetteringOutcome.Canceled or CharacterCareerSpiritFetteringOutcome.Unavailable)
                && IsCareerSpiritFetteringIdentityCurrent(entry))
            {
                try { await Task.Run(() =>
                {
                    if (_careerSpiritFetteringJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) == pending)
                        _ = _careerSpiritFettering!.FinalizeDispatch(entry.Owner, command, CancellationToken.None);
                }); } catch (Exception error) when (error is not OutOfMemoryException) { }
            }
            return await ResolveSpiritFetteringAsync(entry, pending, currentPage, token);
        }, token);
    internal Task<CareerSpiritFetteringResolution?> RecoverCareerSpiritFetteringAsync(CareerSpiritFetteringScreen screen,
        Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerSpiritFetteringResolution?>(async () =>
        {
            if (!currentPage() || !SpiritFetteringScreenCurrent(screen) || screen.Pending is not { } pending) return null;
            if (_careerSpiritFetteringJournal!.Read(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId) != pending) return null;
            return await ResolveSpiritFetteringAsync(screen.Entry, pending, currentPage, token);
        }, token);
    private async Task<CareerSpiritFetteringResolution> ResolveSpiritFetteringAsync(CareerSocialEntry entry,
        CareerSpiritFetteringPending pending, Func<bool> currentPage, CancellationToken token)
    {
        var unresolved = new CareerSpiritFetteringResolution(CareerSpiritFetteringStatus.Pending, entry, pending);
        if (!currentPage() || !IsCareerSpiritFetteringIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    || _careerSpiritFetteringJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    return new CharacterCareerSpiritFetteringResult(CharacterCareerSpiritFetteringOutcome.Conflict);
                var observed = _careerSpiritFettering!.Lookup(entry.Owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest);
                // NotFound is not proof that an uncertain dispatch was never applied.
                // Cold recovery never commits, retires, or replaces the operation ID.
                return observed;
            });
            if (!currentPage() || !IsCareerSpiritFetteringIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            bool terminal = result.Outcome is CharacterCareerSpiritFetteringOutcome.Replayed or CharacterCareerSpiritFetteringOutcome.Applied
                or CharacterCareerSpiritFetteringOutcome.NeverApplied;
            if (!terminal || receipt is null || receipt.Command != pending.Command || receipt.CommandDigest != pending.CommandDigest
                || !CharacterCareerSpiritFetteringTransaction.IsCoherent(receipt)
                || receipt.NeverApplied != (result.Outcome == CharacterCareerSpiritFetteringOutcome.NeverApplied)
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!currentPage() || !IsCareerSpiritFetteringIdentityCurrent(entry) || CaptureCareerSocialEntry() is not { } fresh
                || fresh.Owner != entry.Owner || !fresh.Runner.SameSelection(entry.Runner)
                || fresh.Runner.SavedRevision < receipt.CommittedWorkspaceRevision) return unresolved;
            // Shell sync can stop after Load has advanced the revision. Keep the
            // admitted entry for an explicit check, without resolving the journal.
            unresolved = unresolved with { Entry = fresh };
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || token.IsCancellationRequested) return unresolved;
            // Recheck after reload, then clear only this exact durable journal entry.
            var checkedResult = await Task.Run(() => _careerSpiritFettering!.Lookup(fresh.Owner, pending.Command.Request.WorkspaceId,
                pending.Command.Request.OperationId, pending.CommandDigest));
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || token.IsCancellationRequested
                || checkedResult.Receipt != receipt || checkedResult.Outcome != result.Outcome) return unresolved;
            _careerSpiritFetteringJournal!.ClearResolved(pending);
            NotifyChanged();
            return new(receipt.NeverApplied ? CareerSpiritFetteringStatus.NotApplied : CareerSpiritFetteringStatus.Saved, fresh, null, receipt);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }
}
