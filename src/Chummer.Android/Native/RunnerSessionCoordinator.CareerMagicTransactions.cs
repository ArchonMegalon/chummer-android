using Chummer.Contracts.Characters;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal Task<CareerMagicResolution?> ConfirmCareerMagicAsync(CareerMagicReview review,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync(async () =>
    {
        RequireMagicSelection(review.Screen);
        if (!currentPage() || !_careerMagicReviews.TryGetValue(review, out var issued)
            || issued.Digest != CharacterCareerInitiationRules.Digest(new { review.Power, review.Initiation })
            || !await _careerMagicGate.WaitAsync(0, token)) return null;
        try
        {
            RequireMagicSelection(review.Screen);
            var owner = review.Screen.Display.DisplayOwnerContext!.Value;
            var pending = new CareerMagicPending(owner, review.Power, review.Initiation);
            // No cancelable await between durable intent and dispatch can lose the original key.
            _careerMagicReviews.Remove(review);
            await Task.Run(() => _careerMagicPendingStore!.Create(pending));
            if (!currentPage() || !IsCareerMagicScreenCurrent(review.Screen) || token.IsCancellationRequested)
                return new CareerMagicResolution(pending, CareerMagicStatus.Unknown);
            try
            {
                // Core owns its synchronous lease and atomic mutation on the worker thread.
                // The native method does not carry an owner lease across this await.
                await Task.Run(() =>
                {
                    if (pending.Power is { } power) _careerMagicTransactions!.CommitPower(owner, power);
                    else _careerMagicTransactions!.CommitInitiation(owner, pending.Initiation!);
                });
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // Even a thrown/cancelled response may have committed. Only Lookup resolves it.
            }
            return await LookupMagicAsync(review.Screen.Display, pending);
        }
        finally { _careerMagicGate.Release(); }
    }, token);

    internal Task<CareerMagicResolution?> RecoverCareerMagicAsync(CareerMagicScreen screen,
        CareerMagicPending pending, Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync(async () =>
    {
        if (!IsCareerMagicScreenCurrent(screen) || !currentPage()
            || !await _careerMagicGate.WaitAsync(0, token)) return null;
        try
        {
            var retained = await Task.Run(() => _careerMagicPendingStore!.Read(screen.Display.DisplayOwnerContext!.Value,
                screen.Display.WorkspaceId!.Value));
            if (!currentPage() || !MagicOwnerCurrent(screen.Display) || !CharacterCareerInitiationRules.Same(retained, pending)) return null;
            // Explicit recovery may use a newly captured current stamp after reopen. It NEVER
            // submits an old plan with that stamp, including an owner A-B-A transition.
            return await LookupMagicAsync(screen.Display, pending);
        }
        finally { _careerMagicGate.Release(); }
    }, token);

    private async Task<CareerMagicResolution> LookupMagicAsync(CharacterOverviewState display, CareerMagicPending pending)
    {
        if (!MagicOwnerCurrent(display)) return new(pending, CareerMagicStatus.Stale);
        try
        {
            var status = await Task.Run(() =>
            {
                var owner = display.DisplayOwnerContext!.Value;
                if (pending.Power is { } power)
                {
                    var result = _careerMagicTransactions!.LookupPower(owner, power);
                    if (result.Outcome is CharacterCareerPowerOutcome.Applied or CharacterCareerPowerOutcome.Replayed
                        && result.Entry is { } entry && CharacterCareerInitiationRules.Same(entry.Plan, power)) return CareerMagicStatus.Saved;
                    return result.Outcome == CharacterCareerPowerOutcome.NotFound ? CareerMagicStatus.NotApplied : CareerMagicStatus.Unknown;
                }
                var initiation = _careerMagicTransactions!.LookupInitiation(owner, pending.Initiation!);
                if (initiation.Outcome is CharacterCareerInitiationOutcome.Applied or CharacterCareerInitiationOutcome.Replayed
                    && initiation.Entry is { } receipt && CharacterCareerInitiationRules.Same(receipt.Plan, pending.Initiation)) return CareerMagicStatus.Saved;
                return initiation.Outcome == CharacterCareerInitiationOutcome.NotFound ? CareerMagicStatus.NotApplied : CareerMagicStatus.Unknown;
            });
            return new(pending, MagicOwnerCurrent(display) ? status : CareerMagicStatus.Stale);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return new(pending, CareerMagicStatus.Unknown); }
    }

    internal Task<bool> FinishCareerMagicAsync(CareerMagicScreen screen, CareerMagicResolution resolution,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync(async () =>
    {
        var display = State;
        if (!_careerMagicScreens.TryGetValue(screen, out _) || !currentPage() || !MagicOwnerCurrent(screen.Display)
            || !MagicRevisionCurrent(display, allowError: true) || token.IsCancellationRequested
            || !await _careerMagicGate.WaitAsync(0, token)) return false;
        try
        {
            var pending = await Task.Run(() => _careerMagicPendingStore!.Read(screen.Display.DisplayOwnerContext!.Value,
                screen.Display.WorkspaceId!.Value));
            if (!currentPage() || token.IsCancellationRequested || !MagicOwnerCurrent(screen.Display)
                || !MagicRevisionCurrent(display, allowError: true)) return false;
            if (pending is not null && !CharacterCareerInitiationRules.Same(pending, resolution.Pending)) return false;
            var verified = await LookupMagicAsync(screen.Display, resolution.Pending);
            if (verified.Status != resolution.Status || verified.Status is not (CareerMagicStatus.Saved or CareerMagicStatus.NotApplied)) return false;
            // Retry must not reload over edits made before or during receipt lookup.
            if (!currentPage() || token.IsCancellationRequested || !MagicOwnerCurrent(screen.Display)
                || !MagicRevisionCurrent(display, allowError: true)) return false;
            if (_presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh) return false;
            await refresh.LoadBeforeShellSyncAsync(screen.Display.DisplayOwnerContext!.Value, screen.Display.WorkspaceId!.Value, token);
            var refreshed = State;
            if (!currentPage() || token.IsCancellationRequested || !MagicOwnerCurrent(screen.Display) || !MagicRevisionCurrent(refreshed)
                || verified.Status == CareerMagicStatus.Saved && State.ContentRevision < resolution.Pending.TargetRevision) return false;
            await SyncShellAsync(token);
            if (!currentPage() || token.IsCancellationRequested || !MagicOwnerCurrent(screen.Display) || !MagicRevisionCurrent(refreshed)) return false;
            if (pending is not null) await Task.Run(() => _careerMagicPendingStore!.ClearResolved(resolution.Pending));
            if (!currentPage() || !MagicOwnerCurrent(screen.Display)) return false;
            NotifyChanged();
            return true;
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return false; }
        finally { _careerMagicGate.Release(); }
    }, token);
}
