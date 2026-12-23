using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly ICharacterCareerMartialAcquisitionService? _careerMartialAcquisition;
    private readonly CareerMartialAcquisitionJournal? _careerMartialAcquisitionJournal;
    private readonly ConditionalWeakTable<CareerMartialAcquisitionScreen, string> _martialAcquisitionScreens = new();
    private readonly ConditionalWeakTable<CareerMartialAcquisitionReview, string> _martialAcquisitionReviews = new();
    internal bool IsCareerMartialAcquisitionIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner) && _shellPresenter.State.OwnerContext == entry.Owner
        && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);
    private bool MartialAcquisitionScreenCurrent(CareerMartialAcquisitionScreen screen)
        => _martialAcquisitionScreens.TryGetValue(screen, out var identity) && IsCareerSocialEntryCurrent(screen.Entry)
        && identity == CareerMartialAcquisitionModel.Identity(screen);
    internal Task<CareerMartialAcquisitionScreen?> LoadCareerMartialAcquisitionAsync(CareerSocialEntry entry, Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerMartialAcquisitionScreen?>(async () =>
        {
            if (!currentPage() || !IsCareerSocialEntryCurrent(entry)) return null;
            var screen = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (_careerMartialAcquisition is null || _careerMartialAcquisitionJournal is null)
                    return new CareerMartialAcquisitionScreen(entry, null, Blocker: "martial_acquisition_unavailable");
                var pending = _careerMartialAcquisitionJournal.Read(entry.Owner, entry.Runner.WorkspaceId);
                if (pending is not null) return new CareerMartialAcquisitionScreen(entry, pending);
                var list = _careerMartialAcquisition.List(entry.Owner, entry.Runner.WorkspaceId, entry.Runner.SavedRevision);
                return list.Outcome == CharacterCareerMartialAcquisitionOutcome.Available && list.CurrentWorkspaceRevision == entry.Runner.SavedRevision
                    ? new CareerMartialAcquisitionScreen(entry, null, list.Entries)
                    : new CareerMartialAcquisitionScreen(entry, null, Blocker: list.Error ?? "martial_acquisition_unavailable");
            }, token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
            _martialAcquisitionScreens.Add(screen, CareerMartialAcquisitionModel.Identity(screen)); return screen;
        }, token);
    internal Task<CareerMartialAcquisitionPreviewState?> PreviewCareerMartialAcquisitionAsync(CareerMartialAcquisitionScreen screen,
        CharacterCareerMartialAcquisitionEntry selection, Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerMartialAcquisitionPreviewState?>(async () =>
        {
            if (!currentPage() || !MartialAcquisitionScreenCurrent(screen) || screen.Pending is not null
                || screen.Catalog?.Any(x => ReferenceEquals(x, selection) && x.IsAvailable) != true) return null;
            var entry = screen.Entry;
            var request = new CharacterCareerMartialAcquisitionRequest(entry.Runner.WorkspaceId, Guid.NewGuid(), selection.SourceId,
                selection.Kind, selection.ParentArtId, DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified),
                selection.CatalogBinding);
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage() || !IsCareerSocialEntryCurrent(entry)
                    || _careerMartialAcquisitionJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is not null)
                    return new CharacterCareerMartialAcquisitionPreviewResult(CharacterCareerMartialAcquisitionOutcome.Conflict);
                return _careerMartialAcquisition!.Preview(entry.Owner, request);
            }, token);
            if (!currentPage() || !MartialAcquisitionScreenCurrent(screen) || token.IsCancellationRequested) return null;
            if (result.Outcome != CharacterCareerMartialAcquisitionOutcome.Available || result.Preview is not { } preview)
                return new(result.Outcome, Blocker: result.Error);
            if (!CareerMartialAcquisitionModel.Matches(preview, request, entry)) return new(CharacterCareerMartialAcquisitionOutcome.Conflict);
            var review = new CareerMartialAcquisitionReview(screen, preview);
            _martialAcquisitionReviews.Add(review, CareerMartialAcquisitionModel.Identity(preview));
            return new(CharacterCareerMartialAcquisitionOutcome.Available, review);
        }, token);
    internal void CancelCareerMartialAcquisition(CareerMartialAcquisitionReview review) => _martialAcquisitionReviews.Remove(review);
    internal Task<CareerMartialAcquisitionResolution?> ConfirmCareerMartialAcquisitionAsync(CareerMartialAcquisitionReview review,
        Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerMartialAcquisitionResolution?>(async () =>
        {
            if (!currentPage() || !MartialAcquisitionScreenCurrent(review.Screen)
                || !_martialAcquisitionReviews.TryGetValue(review, out var identity)
                || identity != CareerMartialAcquisitionModel.Identity(review.Preview)) return null;
            token.ThrowIfCancellationRequested(); _martialAcquisitionReviews.Remove(review);
            var entry = review.Screen.Entry;
            var command = review.Preview.Command with { ExplicitlyConfirmed = true };
            var pending = new CareerMartialAcquisitionPending(command, CharacterCareerMartialAcquisitionTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
            // Core owns its owner lease. Never nest a native owner lease around these calls.
            try
            {
                await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    if (!currentPage() || !IsCareerSocialEntryCurrent(entry)) throw new OperationCanceledException();
                    _careerMartialAcquisitionJournal!.Create(pending);
                    // Cancellation or navigation after persistence still retires this exact operation below.
                    token.ThrowIfCancellationRequested();
                    if (!currentPage() || !IsCareerSocialEntryCurrent(entry)) throw new OperationCanceledException();
                    if (_careerMartialAcquisitionJournal.Read(entry.Owner, entry.Runner.WorkspaceId) != pending) throw new InvalidDataException();
                    _ = _careerMartialAcquisition!.Commit(entry.Owner, command, token);
                });
            }
            catch (Exception error) when (error is not OutOfMemoryException) { }
            // Retirement changes only operation history, and is safe even if the page has departed.
            if (IsCareerMartialAcquisitionIdentityCurrent(entry))
            {
                try { await Task.Run(() =>
                {
                    if (_careerMartialAcquisitionJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) == pending)
                        _ = _careerMartialAcquisition!.FinalizeDispatch(entry.Owner, command, CancellationToken.None);
                }); } catch (Exception error) when (error is not OutOfMemoryException) { }
            }
            return await ResolveMartialAcquisitionAsync(entry, pending, currentPage, token);
        }, token);
    internal Task<CareerMartialAcquisitionResolution?> RecoverCareerMartialAcquisitionAsync(CareerMartialAcquisitionScreen screen,
        Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerMartialAcquisitionResolution?>(async () =>
        {
            if (!currentPage() || !MartialAcquisitionScreenCurrent(screen) || screen.Pending is not { } pending) return null;
            if (_careerMartialAcquisitionJournal!.Read(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId) != pending) return null;
            return await ResolveMartialAcquisitionAsync(screen.Entry, pending, currentPage, token);
        }, token);
    private async Task<CareerMartialAcquisitionResolution> ResolveMartialAcquisitionAsync(CareerSocialEntry entry,
        CareerMartialAcquisitionPending pending, Func<bool> currentPage, CancellationToken token)
    {
        var unresolved = new CareerMartialAcquisitionResolution(CareerMartialAcquisitionStatus.Pending, entry, pending);
        if (!currentPage() || !IsCareerMartialAcquisitionIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    || _careerMartialAcquisitionJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    return new CharacterCareerMartialAcquisitionResult(CharacterCareerMartialAcquisitionOutcome.Conflict);
                var observed = _careerMartialAcquisition!.Lookup(entry.Owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest);
                if (observed.Outcome == CharacterCareerMartialAcquisitionOutcome.NotFound)
                {
                    _ = _careerMartialAcquisition.FinalizeDispatch(entry.Owner, pending.Command, token);
                    // Finalization's reply never substitutes for lookup of the original command.
                    observed = _careerMartialAcquisition.Lookup(entry.Owner, pending.Command.Request.WorkspaceId,
                        pending.Command.Request.OperationId, pending.CommandDigest);
                }
                return observed;
            });
            if (!currentPage() || !IsCareerMartialAcquisitionIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            bool terminal = result.Outcome is CharacterCareerMartialAcquisitionOutcome.Replayed or CharacterCareerMartialAcquisitionOutcome.Applied
                or CharacterCareerMartialAcquisitionOutcome.NeverApplied;
            if (!terminal || receipt is null || receipt.Command != pending.Command || receipt.CommandDigest != pending.CommandDigest
                || !CharacterCareerMartialAcquisitionTransaction.IsCoherent(receipt)
                || receipt.NeverApplied != (result.Outcome == CharacterCareerMartialAcquisitionOutcome.NeverApplied)
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!currentPage() || !IsCareerMartialAcquisitionIdentityCurrent(entry) || CaptureCareerSocialEntry() is not { } fresh
                || fresh.Runner.SavedRevision < receipt.CommittedWorkspaceRevision) return unresolved;
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || token.IsCancellationRequested) return unresolved;
            // Recheck after reload, then clear only this exact durable journal entry.
            var checkedResult = await Task.Run(() => _careerMartialAcquisition!.Lookup(fresh.Owner, pending.Command.Request.WorkspaceId,
                pending.Command.Request.OperationId, pending.CommandDigest));
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || token.IsCancellationRequested
                || checkedResult.Receipt is null || CareerMartialAcquisitionModel.Identity(checkedResult.Receipt) != CareerMartialAcquisitionModel.Identity(receipt) || checkedResult.Outcome != result.Outcome) return unresolved;
            _careerMartialAcquisitionJournal!.ClearResolved(pending);
            NotifyChanged();
            return new(receipt.NeverApplied ? CareerMartialAcquisitionStatus.NotApplied : CareerMartialAcquisitionStatus.Saved, fresh, null, receipt);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }
}
