using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly ICharacterCareerFocusBondingService? _careerFocusBonding;
    private readonly CareerFocusBondingJournal? _careerFocusBondingJournal;
    private readonly ConditionalWeakTable<CareerFocusBondingScreen, string> _focusBondingScreens = new();
    private readonly ConditionalWeakTable<CareerFocusBondingReview, string> _focusBondingReviews = new();
    internal bool IsCareerFocusBondingIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner) && _shellPresenter.State.OwnerContext == entry.Owner
        && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);
    private bool FocusBondingScreenCurrent(CareerFocusBondingScreen screen)
        => _focusBondingScreens.TryGetValue(screen, out var identity) && IsCareerSocialEntryCurrent(screen.Entry)
        && identity == CareerFocusBondingModel.Identity(screen);
    internal Task<CareerFocusBondingScreen?> LoadCareerFocusBondingAsync(CareerSocialEntry entry, Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerFocusBondingScreen?>(async () =>
        {
            if (!currentPage() || !IsCareerSocialEntryCurrent(entry)) return null;
            var screen = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (_careerFocusBonding is null || _careerFocusBondingJournal is null)
                    return new CareerFocusBondingScreen(entry, null, Blocker: "focus_bonding_unavailable");
                var pending = _careerFocusBondingJournal.Read(entry.Owner, entry.Runner.WorkspaceId);
                if (pending is not null) return new CareerFocusBondingScreen(entry, pending);
                var list = _careerFocusBonding.List(entry.Owner, entry.Runner.WorkspaceId, entry.Runner.SavedRevision);
                return list.Outcome == CharacterCareerFocusBondingOutcome.Available && list.CurrentWorkspaceRevision == entry.Runner.SavedRevision
                    ? new CareerFocusBondingScreen(entry, null, list.Entries)
                    : new CareerFocusBondingScreen(entry, null, Blocker: list.Error ?? "focus_bonding_unavailable");
            }, token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
            _focusBondingScreens.Add(screen, CareerFocusBondingModel.Identity(screen)); return screen;
        }, token);
    internal Task<CareerFocusBondingPreviewState?> PreviewCareerFocusBondingAsync(CareerFocusBondingScreen screen,
        CharacterCareerFocusBondingEntry selection, Func<bool> currentPage, CancellationToken token)
        => PreviewCareerFocusBondingAsync(screen, selection, currentPage, token, null);
    internal Task<CareerFocusBondingPreviewState?> PreviewCareerFocusBondingAsync(CareerFocusBondingScreen screen,
        CharacterCareerFocusBondingEntry selection, Func<bool> currentPage, CancellationToken token, string? spiritType, Guid? weaponId = null, Guid? powerId = null)
        => WithWorkspaceActivationGateAsync<CareerFocusBondingPreviewState?>(async () =>
        {
            if (!currentPage() || !FocusBondingScreenCurrent(screen) || screen.Pending is not null
                || screen.Foci?.Any(x => ReferenceEquals(x, selection)) != true) return null;
            if (CharacterSpiritFocusRules10937.RequiresSpiritType(selection.Name))
            {
                spiritType ??= selection.SpiritType;
                if (!CharacterSpiritFocusRules10937.IsSpiritType(spiritType)
                    || selection.SpiritType is { Length: > 0 } retained && spiritType != retained)
                    return new(CharacterCareerFocusBondingOutcome.Unavailable, Blocker: "focus_bonding_spirit_type_required");
            }
            else if (spiritType is not null) return new(CharacterCareerFocusBondingOutcome.Unavailable);
            if (selection.Name == "Weapon Focus")
            {
                weaponId ??= selection.WeaponId;
                if (weaponId is null || selection.Weapons?.Any(x => x.WeaponId == weaponId) != true)
                    return new(CharacterCareerFocusBondingOutcome.Unavailable, Blocker: "focus_bonding_weapon_required");
            }
            else if (weaponId is not null) return new(CharacterCareerFocusBondingOutcome.Unavailable);
            if (selection.Name == "Qi Focus")
            {
                if (selection.Bonded) powerId ??= selection.PowerId;
                if (powerId is null || selection.Powers?.Any(x => x.PowerId == powerId) != true)
                    return new(CharacterCareerFocusBondingOutcome.Unavailable, Blocker: "focus_bonding_power_required");
            }
            else if (powerId is not null) return new(CharacterCareerFocusBondingOutcome.Unavailable);
            var entry = screen.Entry;
            var request = new CharacterCareerFocusBondingRequest(entry.Runner.WorkspaceId, Guid.NewGuid(), selection.GearId,
                !selection.Bonded, DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified)) { SpiritType = spiritType, WeaponId = weaponId, PowerId = powerId };
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!currentPage() || !IsCareerSocialEntryCurrent(entry)
                    || _careerFocusBondingJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is not null)
                    return new CharacterCareerFocusBondingPreviewResult(CharacterCareerFocusBondingOutcome.Conflict);
                return _careerFocusBonding!.Preview(entry.Owner, request);
            }, token);
            if (!currentPage() || !FocusBondingScreenCurrent(screen) || token.IsCancellationRequested) return null;
            if (result.Outcome != CharacterCareerFocusBondingOutcome.Available || result.Preview is not { } preview)
                return new(result.Outcome, Blocker: result.Error);
            if (!CareerFocusBondingModel.Matches(preview, request, entry)) return new(CharacterCareerFocusBondingOutcome.Conflict);
            var review = new CareerFocusBondingReview(screen, preview);
            _focusBondingReviews.Add(review, CareerFocusBondingModel.Identity(preview));
            return new(CharacterCareerFocusBondingOutcome.Available, review);
        }, token);
    internal void CancelCareerFocusBonding(CareerFocusBondingReview review) => _focusBondingReviews.Remove(review);
    internal Task<CareerFocusBondingResolution?> ConfirmCareerFocusBondingAsync(CareerFocusBondingReview review,
        Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerFocusBondingResolution?>(async () =>
        {
            if (!currentPage() || !FocusBondingScreenCurrent(review.Screen)
                || !_focusBondingReviews.TryGetValue(review, out var identity)
                || identity != CareerFocusBondingModel.Identity(review.Preview)) return null;
            token.ThrowIfCancellationRequested(); _focusBondingReviews.Remove(review);
            var entry = review.Screen.Entry;
            var command = review.Preview.Command with { ExplicitlyConfirmed = true };
            var pending = new CareerFocusBondingPending(command, CharacterCareerFocusBondingTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
            // Core owns its owner lease. Never nest a native owner lease around these calls.
            try
            {
                bool dispatched = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    if (!currentPage() || !IsCareerSocialEntryCurrent(entry)) throw new OperationCanceledException();
                    try { _careerFocusBondingJournal!.Create(pending); }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    {
                        // Creation can fail after publishing the journal. Only a verified
                        // absence here, before Commit, rules out a pending operation.
                        if (_careerFocusBondingJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is null)
                            return false;
                        throw;
                    }
                    // Cancellation or navigation after persistence still retires this exact operation below.
                    token.ThrowIfCancellationRequested();
                    if (!currentPage() || !IsCareerSocialEntryCurrent(entry)) throw new OperationCanceledException();
                    if (_careerFocusBondingJournal.Read(entry.Owner, entry.Runner.WorkspaceId) != pending) throw new InvalidDataException();
                    _ = _careerFocusBonding!.Commit(entry.Owner, command, token);
                    return true;
                });
                if (!dispatched)
                    return currentPage() && IsCareerSocialEntryCurrent(entry) && !token.IsCancellationRequested
                        ? new CareerFocusBondingResolution(CareerFocusBondingStatus.NotStarted, entry, null)
                        : null;
            }
            catch (Exception error) when (error is not OutOfMemoryException) { }
            // Retirement changes only operation history, and is safe even if the page has departed.
            if (IsCareerFocusBondingIdentityCurrent(entry))
            {
                try { await Task.Run(() =>
                {
                    if (_careerFocusBondingJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) == pending)
                        _ = _careerFocusBonding!.FinalizeDispatch(entry.Owner, command, CancellationToken.None);
                }); } catch (Exception error) when (error is not OutOfMemoryException) { }
            }
            return await ResolveFocusBondingAsync(entry, pending, currentPage, token);
        }, token);
    internal Task<CareerFocusBondingResolution?> RecoverCareerFocusBondingAsync(CareerFocusBondingScreen screen,
        Func<bool> currentPage, CancellationToken token)
        => WithWorkspaceActivationGateAsync<CareerFocusBondingResolution?>(async () =>
        {
            if (!currentPage() || !FocusBondingScreenCurrent(screen) || screen.Pending is not { } pending) return null;
            if (_careerFocusBondingJournal!.Read(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId) != pending) return null;
            return await ResolveFocusBondingAsync(screen.Entry, pending, currentPage, token);
        }, token);
    private async Task<CareerFocusBondingResolution> ResolveFocusBondingAsync(CareerSocialEntry entry,
        CareerFocusBondingPending pending, Func<bool> currentPage, CancellationToken token)
    {
        var unresolved = new CareerFocusBondingResolution(CareerFocusBondingStatus.Pending, entry, pending);
        if (!currentPage() || !IsCareerFocusBondingIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    || _careerFocusBondingJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    return new CharacterCareerFocusBondingResult(CharacterCareerFocusBondingOutcome.Conflict);
                var observed = _careerFocusBonding!.Lookup(entry.Owner, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest);
                if (observed.Outcome == CharacterCareerFocusBondingOutcome.NotFound)
                {
                    _ = _careerFocusBonding.FinalizeDispatch(entry.Owner, pending.Command, token);
                    // Finalization's reply never substitutes for lookup of the original command.
                    observed = _careerFocusBonding.Lookup(entry.Owner, pending.Command.Request.WorkspaceId,
                        pending.Command.Request.OperationId, pending.CommandDigest);
                }
                return observed;
            });
            if (!currentPage() || !IsCareerFocusBondingIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            bool terminal = result.Outcome is CharacterCareerFocusBondingOutcome.Replayed or CharacterCareerFocusBondingOutcome.Applied
                or CharacterCareerFocusBondingOutcome.NeverApplied;
            if (!terminal || receipt is null || receipt.Command != pending.Command || receipt.CommandDigest != pending.CommandDigest
                || !CharacterCareerFocusBondingTransaction.IsCoherent(receipt)
                || receipt.NeverApplied != (result.Outcome == CharacterCareerFocusBondingOutcome.NeverApplied)
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!currentPage() || !IsCareerFocusBondingIdentityCurrent(entry) || CaptureCareerSocialEntry() is not { } fresh
                || fresh.Owner != entry.Owner || !fresh.Runner.SameSelection(entry.Runner)
                || fresh.Runner.SavedRevision < receipt.CommittedWorkspaceRevision) return unresolved;
            // Shell sync can stop after Load has advanced the revision. Keep the
            // admitted entry for an explicit check, without resolving the journal.
            unresolved = unresolved with { Entry = fresh };
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || token.IsCancellationRequested) return unresolved;
            // Recheck after reload, then clear only this exact durable journal entry.
            var checkedResult = await Task.Run(() => _careerFocusBonding!.Lookup(fresh.Owner, pending.Command.Request.WorkspaceId,
                pending.Command.Request.OperationId, pending.CommandDigest));
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh) || token.IsCancellationRequested
                || checkedResult.Receipt != receipt || checkedResult.Outcome != result.Outcome) return unresolved;
            _careerFocusBondingJournal!.ClearResolved(pending);
            NotifyChanged();
            return new(receipt.NeverApplied ? CareerFocusBondingStatus.NotApplied : CareerFocusBondingStatus.Saved, fresh, null, receipt);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }
}
