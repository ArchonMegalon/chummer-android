using System.Globalization;
using Microsoft.Maui.Dispatching;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed class Sr5NaturalRecoveryPage : NativePageBase
{
    public const string Route = "sr5-career/downtime/natural-recovery";
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20), Spacing = 14 };
    private CancellationTokenSource? _lifetime;
    private long _generation;
    private long _render;
    private bool _busy;
    private NativeRecoveryScreen? _screen;
    private Sr5RecoveryActivity? _savedOutcome;
    private sealed record RecoveryAttempt(CareerSocialEntry Entry, Sr5RecoveryAction? Action, NativeRecoveryResolution? Resolution = null);
    private RecoveryAttempt? _recoveryAttempt;
    private sealed record TransferAttempt(CareerSocialEntry Entry, long Generation);
    private TransferAttempt? _transferAttempt;
    private sealed record UnverifiedTransferCheck(CareerSocialEntry Entry, Sr5ConditionTransferPending Pending,
        long Generation, NativeTransferCheckStep? IncompleteCheck);
    private UnverifiedTransferCheck? _unverifiedTransferCheck;
    private enum TransferStage { Saving, Checking, Refreshing, NotDispatched, Unresolved, Saved }
    private sealed record TransferStatus(CareerSocialEntry Entry, SessionConditionTransferReview Original, TransferStage Stage);
    private Sr5ConditionTransferPending? _inspectionCandidate;
    private bool _inspectionRefused;
    private TransferStatus? _transferStatus;
    private Label? _transferStatusLabel;
    private NativeRecoveryReview? _review;
    private NativeConditionTransferReview? _transferReview;
    private CareerSocialEntry? _context;
    private string? _notice;
    private string? _recoveryStatus;
    private enum PreviewStage { Rest, Play }
    private PreviewStage? _previewStatus;
    private Label? _recoveryStatusLabel;
    private readonly TimeProvider _clock;
    private readonly Func<IDispatcherTimer>? _timerFactory;
    private NativePlayOpeningProgress? _progress;
    private long? _elapsedSeconds;
    private Sr5NaturalRecoveryPending? _checkedReservation;
    private bool _reservationResultUnavailable;
    private sealed record CompletionCheck(CareerSocialEntry Entry, Sr5NaturalRecoveryPending Pending, long Generation);
    private CompletionCheck? _completionCheck;
    private readonly bool _openedFromPlay;
    private readonly Sr5NaturalRecoveryCampaignTime _campaignTime = new();
    private readonly Sr5CareerMutationOwnerStore _mutations = Sr5CareerMutationOwnerStore.CreateDefault();
    public Sr5NaturalRecoveryPage(RunnerSessionCoordinator coordinator)
        : this(coordinator, TimeProvider.System, null) { }

    internal Sr5NaturalRecoveryPage(RunnerSessionCoordinator coordinator, bool openedFromPlay)
        : this(coordinator, TimeProvider.System, null, openedFromPlay) { }

    internal Sr5NaturalRecoveryPage(RunnerSessionCoordinator coordinator, TimeProvider clock,
        Func<IDispatcherTimer>? timerFactory) : this(coordinator, clock, timerFactory, false) { }

    private Sr5NaturalRecoveryPage(RunnerSessionCoordinator coordinator, TimeProvider clock,
        Func<IDispatcherTimer>? timerFactory, bool openedFromPlay) : base(coordinator)
    {
        _clock = clock;
        _timerFactory = timerFactory;
        _openedFromPlay = openedFromPlay;
        Title = Text("Play changes and recovery"); AutomationId = Route; Content = new ScrollView { Content = _body };
    }
    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _unverifiedTransferCheck = null;
        _transferAttempt = null;
        _transferStatus = null;
        _completionCheck = null;
        StopRecoveryProgress();
        _lifetime?.Cancel(); _lifetime?.Dispose();
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // NativePageBase renders after preparation; keep the intermediate
        // loading/receipt views without rendering the completed screen twice.
        long generation = ++_generation;
        var token = _lifetime.Token;
        var admission = Coordinator.CaptureNaturalRecoveryOpeningAsync(token);
        bool waiting = !admission.IsCompleted;
        try
        {
            if (waiting)
            {
                // A normal Refresh checks the previous campaign selection.
                // Keep this view independent of the owner until admission.
                _busy = true;
                long render = ++_render;
                _body.Clear();
                _body.Add(NativeTheme.Title(Text("After Run · Play changes and recovery")));
                AddWorking();
                AddBack(render);
                StartRecoveryProgress(generation, token);
            }
            var entry = await admission;
            if (generation != _generation || token.IsCancellationRequested) return;
            await ReloadAsync(generation, token, refreshWhenComplete: false, openingPage: true, openingEntry: entry);
        }
        finally
        {
            if (waiting && generation == _generation)
            {
                StopRecoveryProgress();
                _busy = false;
            }
        }
    }
    protected override void OnDisappearing()
    {
        _unverifiedTransferCheck = null;
        _transferAttempt = null;
        _transferStatus = null;
        StopRecoveryProgress();
        ++_render;
        ++_generation; _lifetime?.Cancel(); _lifetime?.Dispose(); _lifetime = null;
        if (_review is not null) Coordinator.DiscardNaturalRecoveryReview(_review);
        if (_transferReview is not null) Coordinator.DiscardConditionTransferReview(_transferReview);
        _review = null; _transferReview = null; _screen = null; _savedOutcome = null; _context = null; _notice = null; _busy = false; base.OnDisappearing();
        _recoveryStatus = null; _recoveryStatusLabel = null;
        _checkedReservation = null;
        _inspectionCandidate = null; _inspectionRefused = false;
        _completionCheck = null;
        _recoveryAttempt = null;
        _body.Clear();
    }
    private bool Current(long generation) => generation == _generation && _lifetime is { IsCancellationRequested: false }
        && (_context is null || Coordinator.IsNaturalRecoverySelectionCurrent(_context))
        && (_recoveryAttempt is null || Coordinator.IsNaturalRecoverySelectionCurrent(_recoveryAttempt.Entry))
        && (_transferAttempt is not { } transfer || transfer.Generation == generation
            && Coordinator.IsNaturalRecoverySelectionCurrent(transfer.Entry));

    // The coordinator's completed readback is the proof. A prior receipt or an
    // operation attached to a still-pending result is not proof of this action.
    private NativeRecoveryResolution? CurrentRecoveryResolution()
        => _recoveryAttempt is { Resolution: { Pending: false } result } attempt
            && Coordinator.IsNaturalRecoverySelectionCurrent(attempt.Entry)
            && Coordinator.IsNaturalRecoveryEntryCurrent(result.Entry) ? result : null;

    private Sr5RecoveryActivity? ConfirmedRecoveryOutcome()
        => CurrentRecoveryResolution() is { Result: { Outcome: Sr5RecoveryOutcome.Applied or Sr5RecoveryOutcome.Recovered, Operation: { } operation } }
            ? operation.Activity : null;

    private string RecoveryAttemptNotice(bool unavailable)
    {
        if (ConfirmedRecoveryOutcome() is { } saved)
            return unavailable ? Text("Recovery options could not be loaded. Choose Reload saved recovery to continue.") : RecoveryPhase(saved);
        if (CurrentRecoveryResolution()?.Result.Outcome == Sr5RecoveryOutcome.NotFound)
            return Text("The original action was not applied.") + (unavailable
                ? " " + Text("Recovery options could not be loaded. Choose Reload saved recovery to continue.") : "");
        return (_recoveryAttempt is { Action: Sr5RecoveryAction.Reserve,
            Resolution: { Pending: true, OriginalResultUnavailable: true } }
            ? UnavailableReservationNotice() : PendingRecoveryNotice(_recoveryAttempt?.Action)) + (unavailable
            ? " " + Text("Choose Reload saved recovery to check the original result. Do not repeat the action.") : "");
    }

    private void RecoveryReloadUnavailable()
    {
        _notice = _recoveryAttempt is not null ? RecoveryAttemptNotice(unavailable: true)
            : Text("Recovery could not be loaded. Reload to check your saved progress.");
    }
    private bool BindCampaignTime(CareerSocialEntry? next)
    {
        if (next is not null) return _campaignTime.Bind(next);
        // A busy/dirty runner may temporarily fail entry admission while its identity is unchanged.
        // Only an actual owner/runner change invalidates the retained draft.
        return _campaignTime.Selection is { } previous && !Coordinator.IsNaturalRecoverySelectionCurrent(previous)
            && _campaignTime.Bind(null);
    }
    private async Task ReloadAsync(long generation, CancellationToken token, bool refreshWhenComplete = true,
        NativeRecoveryScreen? preparedScreen = null, Sr5RecoveryCommand? attemptedCommand = null, bool openingPage = false,
        CareerSocialEntry? openingEntry = null)
    {
        _checkedReservation = null;
        _inspectionCandidate = null; _inspectionRefused = false;
        _completionCheck = null;
        if (_transferAttempt is null && _screen is { TransferPending: { } pendingTransfer } pendingScreen)
            _transferStatus = new(pendingScreen.Entry, pendingTransfer.Review, TransferStage.Unresolved);
        if (_recoveryAttempt is { Resolution: { PlanFailure: not null } previous } attempt)
            _recoveryAttempt = attempt with { Resolution = previous with { PlanFailure = null } };
        if (_review is not null) Coordinator.DiscardNaturalRecoveryReview(_review);
        if (_transferReview is not null) Coordinator.DiscardConditionTransferReview(_transferReview);
        var next = openingPage ? openingEntry : Coordinator.CaptureNaturalRecoveryEntry();
        // This binding survives disappearance; _context belongs only to the current load.
        // A manual reload replaces the previous phase with fresh history.
        // Leave unresolved action prompts and read failures in place.
        if (BindCampaignTime(next) || (_recoveryAttempt is null && _savedOutcome is { } previousOutcome
            && _notice == RecoveryPhase(previousOutcome))) _notice = null;
        _review = null; _transferReview = null; _context = next ?? _recoveryAttempt?.Entry;
        _busy = true; _screen = null; _savedOutcome = ConfirmedRecoveryOutcome(); Refresh();
        // Opening and manual refresh can wait for the calendar. A save that
        // reloads its result already owns the timer for the entire action.
        bool ownsProgress = _progress is null;
        try
        {
            if (ownsProgress) StartRecoveryProgress(generation, token);
            var entry = next;
            // Check an interrupted recovery or pending Play save before optional details. Do not start
            // optional reads that could hide that choice or hold the gate behind it.
            // Keep the just-verified readback handoff on its existing route.
            var retainedCheck = entry is not null && preparedScreen is null
                ? await Coordinator.LoadRetainedNaturalRecoveryCheckAsync(entry, () => Current(generation), token,
                    attemptedCommand, openingPage) : null;
            if (!Current(generation) || token.IsCancellationRequested) return;
            // An in-flight action can only show its own verified result. An older
            // history entry cannot settle it, even when the latest result is unknown.
            if (entry is not null && retainedCheck is null && _recoveryAttempt is null)
            {
                Sr5RecoveryActivity? savedOutcome = null;
                try { savedOutcome = await Coordinator.LoadSavedNaturalRecoveryOutcomeAsync(entry, () => Current(generation), token); }
                catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException) { }
                if (!Current(generation)) return;
                _savedOutcome = _recoveryAttempt is null ? savedOutcome : ConfirmedRecoveryOutcome();
                // Show saved history while the current plan loads on a fresh page.
                if (_savedOutcome is not null) Refresh();
            }
            // Only the just-completed resolution may hand off its prepared screen.
            // Later reloads and every subsequent action still admit fresh reads.
            bool preparedCurrent = preparedScreen is { Pending: null, TransferPending: null }
                && preparedScreen.Entry == entry && Current(generation) && !token.IsCancellationRequested
                && ReferenceEquals(CurrentRecoveryResolution()?.PreparedScreen, preparedScreen);
            var screen = retainedCheck ?? (preparedCurrent ? preparedScreen : entry is null ? null
                : await Coordinator.LoadNaturalRecoveryAsync(entry, () => Current(generation), token));
            if (Current(generation))
            {
                _screen = screen; _context = screen?.Entry ?? entry;
                // A fresh retained original always wins over local feedback. Only
                // proven non-dispatch may be cleared by an authoritative empty read;
                // losing an issued operation's journal cannot authorize another save.
                if (screen is { TransferPending: { } transfer })
                {
                    // A directory sync can fail after deletion. If the journal returns,
                    // its original request supersedes feedback from the earlier dismissal.
                    _notice = null;
                    _transferStatus = new(screen.Entry, transfer.Review, TransferStage.Unresolved);
                }
                else if (screen is { Pending: null, TransferPending: null }
                    && _transferStatus is { Stage: TransferStage.NotDispatched })
                    _transferStatus = null;
                BindCampaignTime(_context);
                _campaignTime.Seed(screen?.State.Calendar.FirstOrDefault()?.Start);
                if (retainedCheck is not null)
                {
                    // A previous page result cannot confirm this retained original.
                    _savedOutcome = null; _notice = null; _recoveryAttempt = null;
                }
                else if (_recoveryAttempt is not null)
                {
                    _savedOutcome = ConfirmedRecoveryOutcome();
                    _notice = RecoveryAttemptNotice(unavailable: screen is null);
                    if (screen is not null) _recoveryAttempt = null;
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { if (Current(generation)) RecoveryReloadUnavailable(); }
        finally
        {
            if (ownsProgress && generation == _generation) StopRecoveryProgress();
            if (Current(generation))
            {
                // Planning may have yielded while the accepted result changed.
                if (_recoveryAttempt is not null) _savedOutcome = ConfirmedRecoveryOutcome();
                _busy = false; if (refreshWhenComplete) Refresh();
            }
        }
    }
    private static string AiSummary10984(string label, CharacterSheetAiConditionValues? ai)
        => ai is null ? Format("{0}: unavailable", label) : Format("{0}: Core {1}/{2}\n", label, ai.Core.Filled, ai.Core.Maximum)
            + (ai.HomeMatrix is { } home ? Format("Home Matrix {0}/{1} · {2}",
                home.Condition.Filled, home.Condition.Maximum, home.Name) : Text("Home damage is unavailable."));

    protected override void Refresh()
    {
        BindCampaignTime(null);
        if (_recoveryAttempt is { } attempt && !Coordinator.IsNaturalRecoverySelectionCurrent(attempt.Entry)
            || _transferAttempt is { } transfer && !Coordinator.IsNaturalRecoverySelectionCurrent(transfer.Entry)
            || _context is { } context && (!Coordinator.IsNaturalRecoverySelectionCurrent(context)
                || _savedOutcome is not null && !Coordinator.IsNaturalRecoveryEntryCurrent(context))
            || _screen is { } issued && !_busy && !Coordinator.IsNaturalRecoveryEntryCurrent(issued.Entry))
        {
            if (_review is not null) Coordinator.DiscardNaturalRecoveryReview(_review);
            if (_transferReview is not null) Coordinator.DiscardConditionTransferReview(_transferReview);
            _review = null; _transferReview = null; _screen = null; _savedOutcome = null; _context = null;
            StopRecoveryProgress();
            ++_generation; _busy = false;
            _recoveryStatus = null;
            _checkedReservation = null;
            _completionCheck = null;
            _recoveryAttempt = null;
            _transferAttempt = null;
            _transferStatus = null;
            _notice = Text("The selected runner or account changed. Reopen recovery for the current runner.");
        }
        if (_transferStatus is { } status && (!Coordinator.IsNaturalRecoverySelectionCurrent(status.Entry)
            || status.Stage == TransferStage.Saved && !Coordinator.IsNaturalRecoveryEntryCurrent(status.Entry)))
            _transferStatus = null;
        if (_unverifiedTransferCheck is { } checkedTransfer && (!Current(checkedTransfer.Generation)
            || !Coordinator.IsNaturalRecoveryEntryCurrent(checkedTransfer.Entry)
            || _screen is { } checkedScreen && (checkedScreen.Entry != checkedTransfer.Entry
                || !checkedTransfer.Pending.SameOriginal(checkedScreen.TransferPending))))
            _unverifiedTransferCheck = null;
        // Reopening reconstructs the unresolved status from the retained original,
        // never from live wounds or a previous page's success message.
        var transferStatus = _transferStatus;
        if (_transferAttempt is null && _screen is { TransferPending: { } pendingTransfer } pendingScreen)
            transferStatus = new(pendingScreen.Entry, pendingTransfer.Review, TransferStage.Unresolved);
        if (_completionCheck is { } check && (!Current(check.Generation)
            || _screen is not { TransferPending: null } currentScreen || currentScreen.Entry != check.Entry
            || !check.Pending.SameOriginal(currentScreen.Pending)))
            _completionCheck = null;
        long render = ++_render;
        _recoveryStatusLabel = null;
        _transferStatusLabel = null;
        _body.Clear();
        _body.Add(NativeTheme.Title(Text("After Run · Play changes and recovery")));
        bool aiCondition = _screen?.Session?.LiveAi is not null || _transferReview?.Review.AiCondition is not null
            || transferStatus?.Original.AiCondition is not null;
        bool showAttemptNotice = _screen is null && _recoveryAttempt is not null && _notice is not null;
        bool waitingForPlay = _busy && (_previewStatus == PreviewStage.Play
            || transferStatus is { Stage: TransferStage.Saving or TransferStage.Checking or TransferStage.Refreshing });
        if (!waitingForPlay && !showAttemptNotice && _screen is not { Pending: not null, TransferPending: null })
            _body.Add(NativeTheme.Body(aiCondition
                ? Text("Review and save Core and Home damage. Recovery is unavailable for this runner.")
                : Text("Rest to recover Stun or Physical damage. Choose the time in your campaign. Recovery is independent of your phone’s clock.")));
        string? displayedNotice = null;
        if (transferStatus is not null)
        {
            var transferStatusLabel = NativeTheme.Body(TransferStatusText(transferStatus));
            // Retain the existing pending-save marker for issued-page clients.
            transferStatusLabel.AutomationId = transferStatus.Stage == TransferStage.Unresolved && _screen?.TransferPending is not null
                ? "sr5-healing-ammunition-status" : "sr5-healing-condition-status";
            SemanticProperties.SetDescription(transferStatusLabel, transferStatusLabel.Text);
            if (transferStatus.Stage is TransferStage.Saving or TransferStage.Checking or TransferStage.Refreshing)
                _transferStatusLabel = transferStatusLabel;
            _body.Add(transferStatusLabel);
            // Saved is issued after matching the original review and both the
            // live and canonical quantities. A pending review cannot issue it.
            if (transferStatus is { Stage: TransferStage.Saved, Original: { AiCondition: null, Ammunition: { } savedAmmunition } }
                && Sr5AmmunitionSettlementSummary5712.SavedChanges(savedAmmunition) is { } changes)
            {
                var receipt = NativeTheme.Body(changes);
                receipt.AutomationId = "sr5-healing-saved-ammunition";
                SemanticProperties.SetDescription(receipt, changes);
                _body.Add(receipt);
            }
        }
        if (waitingForPlay)
        {
            // Keep the exit next to progress even on a long ammunition review.
            // Leave the issued review and journal with the original operation.
            AddWorking(transferStatus);
            AddBack(render);
            if (transferStatus is not null) AddInterruptionHint();
            return;
        }
        if (transferStatus is null && (!_busy || _recoveryStatus is null) && _notice is not null && _notice != (_screen?.Pending is { } awaiting
            ? PendingRecoveryNotice(awaiting.Command.Request.Action) : null))
        {
            var notice = NativeTheme.Body(_notice);
            if (_screen is null && _savedOutcome is not null && _recoveryAttempt?.Resolution?.PlanFailure is { } failure)
            {
                // Fixed UI automation markers, without account, character or exception data.
                notice.AutomationId = failure switch
                {
                    NativeRecoveryPlanFailure.Stale => "sr5-healing-options-stale",
                    NativeRecoveryPlanFailure.ReadFailed => "sr5-healing-options-read-failed",
                    NativeRecoveryPlanFailure.Interrupted => "sr5-healing-options-interrupted",
                    _ => "sr5-healing-options-unavailable"
                };
            }
            _body.Add(notice);
            displayedNotice = _notice;
        }

        void AddActivityPhase(Sr5RecoveryActivity activity)
        {
            string phase = RecoveryPhase(activity);
            // The just-confirmed result can also be the active interval.
            // Keep distinct history even when two rests have the same wording.
            if (phase == displayedNotice && _savedOutcome is { } saved
                && saved.Reservation.Plan.ActivityId == activity.Reservation.Plan.ActivityId
                && saved.Phase == activity.Phase) return;
            _body.Add(NativeTheme.Body(phase));
        }

        if (_savedOutcome is { } savedOutcome && (_busy || _screen is null))
        {
            var saved = NativeTheme.Body(Text("Last saved recovery result") + "\n" + RecoveryPhase(savedOutcome)
                + "\n" + RecoveryActivitySummary(savedOutcome));
            saved.AutomationId = "sr5-healing-saved-outcome";
            _body.Add(saved);
        }
        if (_busy) AddWorking(transferStatus);
        if (_transferReview is { } transferReview)
        {
            if (transferReview.Review.AiCondition is { } ai)
            {
                _body.Add(NativeTheme.Body(Text("Review and save Core and Home damage. Recovery is unavailable for this runner.")));
                _body.Add(NativeTheme.Body(AiSummary10984(Text("Saved condition"), transferReview.Review.Canonical.Authority.AiCondition10904?.Initial)));
                _body.Add(NativeTheme.Body(AiSummary10984(Text("Condition to save"), ai.Current)));
            }
            else
            {
                _body.Add(NativeTheme.Body(Text("Compare saved wounds and ammunition with Play before saving them together.")));
                _body.Add(NativeTheme.Body(ConditionSummary(Text("Saved condition"), transferReview.Screen.Session?.Canonical)));
                _body.Add(NativeTheme.Body(ConditionSummary(Text("Live condition to save"), transferReview.Review.Condition!.Current)));
            }
            if (transferReview.Review.Ammunition is { } ammo)
                foreach (var line in Sr5AmmunitionSettlementSummary5712.Lines(ammo)) _body.Add(NativeTheme.Body(line));
            else if (transferReview.Review.AiCondition is null)
                _body.Add(NativeTheme.Body(Text("No recorded ammunition changes are included in this save.")));
            AddButton(Text("Confirm and save Play changes"), "sr5-healing-condition-confirm", () => ExecuteTransferAsync(false));
            AddButton(Text("Cancel · keep saved character"), "sr5-healing-condition-cancel", () =>
            {
                Coordinator.DiscardConditionTransferReview(transferReview); _transferReview = null;
                _notice = Text("Play review cancelled. The saved character is unchanged."); Refresh(); return Task.CompletedTask;
            });
        }
        else if (_review is { } review)
        {
            _body.Add(NativeTheme.Body(RecoveryReview(review.Review)));
            AddButton(Text("Confirm this recovery action"), "sr5-healing-confirm", ConfirmAsync);
            AddButton(Text("Back to recovery"), "sr5-healing-review-back", () =>
            {
                Coordinator.DiscardNaturalRecoveryReview(review); _review = null; Refresh(); return Task.CompletedTask;
            });
        }
        else if (_screen is { } screen)
        {
            // Keep the unresolved result and both explicit choices above the condition details.
            if (screen.TransferPending is null && screen.Pending is { } pending)
                AddPendingRecovery(screen, pending);
            if (ShowAmmunitionStatus(screen))
            {
                var ammunitionStatus = NativeTheme.Body(Sr5AmmunitionSettlementSummary5712.Status(screen.Session, false));
                ammunitionStatus.AutomationId = "sr5-healing-ammunition-status";
                _body.Add(ammunitionStatus);
            }
            if (screen.Session is { HasJournal: true } session)
            {
                if (session.LiveAi is not null)
                {
                    _body.Add(NativeTheme.Body(AiSummary10984(Text("Current Play condition"), session.LiveAi)));
                    _body.Add(NativeTheme.Body(AiSummary10984(Text("Saved condition"), session.CanonicalAi)));
                }
                else if (screen.Pending is null && screen.TransferPending is null
                    && session is { Blocker: null, NeedsTransfer: false, CanonicalAi: null,
                        Live: { Health: SessionPlayCrashHealth.Conscious, Overflow: 0, Stabilized: null, ExcessStunRemainder: 0 } live }
                    && session.CanonicalRevision == screen.Entry.Runner.SavedRevision && live == session.Canonical)
                {
                    _body.Add(NativeTheme.Body(Format("Play and saved wounds match. Physical {0}/{1} · Stun {2}/{3} · Overflow 0/{4}",
                        live.Physical, live.PhysicalMaximum, live.Stun, live.StunMaximum, live.OverflowLimit)));
                }
                else
                {
                    _body.Add(NativeTheme.Body(ConditionSummary(Text("Current live wounds"), session.Live)));
                    _body.Add(NativeTheme.Body(ConditionSummary(Text("Saved wounds"), session.Canonical)));
                }
                if (session.Blocker is { } blocker) _body.Add(NativeTheme.Body(PlayRecoveryBlocker(blocker)));
                if (session.Live is { Overflow: > 0 } or { Health: SessionPlayCrashHealth.Dead })
                    _body.Add(NativeTheme.Body(Text("Natural recovery for overflow or death is unavailable. This page does not perform medical treatment.")));
            }
            // A pending operation may still be inspected when the current character snapshot is unavailable.
            // Show history only from the loaded runner and revision, independently of action availability.
            bool historyCurrent = screen.State.WorkspaceId == screen.Entry.Runner.WorkspaceId
                && screen.State.WorkspaceRevision == screen.Entry.Runner.SavedRevision;
            var completed = historyCurrent
                ? screen.State.Activities.LastOrDefault(a => a.Phase == Sr5RecoveryPhase.Completed) : null;
            if (completed is not null) AddCompletedRest(completed);
            if (screen.TransferPending is not null || transferStatus is { Stage: TransferStage.Unresolved or TransferStage.NotDispatched })
            {
                // A missing screen original cannot authorize a second save of an
                // issued, unresolved transfer. Reload remains available below.
                if (screen.TransferPending is not null)
                    AddButton(Text("Check original Play save result"), "sr5-healing-condition-recover", () => ExecuteTransferAsync(true));
                if (screen is { Session: null, TransferPending: { IsValid: true } original })
                {
                    // These are the retained review's contents, never a live projection
                    // or proof that the save succeeded. Keep ammunition visible too.
                    const string reviewedCondition = "Reviewed condition in the unconfirmed save";
                    if (original.Review.AiCondition is { } reviewedAi)
                        _body.Add(NativeTheme.Body(AiSummary10984(Text(reviewedCondition), reviewedAi.Current)));
                    else if (original.Review.Condition is { } reviewed)
                        _body.Add(NativeTheme.Body(ConditionSummary(Text(reviewedCondition), reviewed.Current)));
                    if (original.Review.Ammunition is { } ammunition)
                        foreach (var line in Sr5AmmunitionSettlementSummary5712.Lines(ammunition))
                            _body.Add(NativeTheme.Body(line));
                }
                if (screen.TransferPending is { } retained && _inspectionCandidate?.SameOriginal(retained) == true)
                {
                    _body.Add(NativeTheme.Body(_inspectionRefused
                        ? Text("Chummer could not verify that this review can be dismissed. Check the original save result.")
                        : Text("Chummer can dismiss this review only if it verifies the save never reached storage. Live Play changes stay on this device.")));
                    AddButton(Text("Check and dismiss unsaved review"), "sr5-healing-dismiss-transfer", DismissTransferAsync);
                }
            }
            else if (historyCurrent && screen.Pending is null && screen.Session?.Blocker is not null)
            {
                foreach (var activity in screen.State.Activities.Where(a => a.Phase == Sr5RecoveryPhase.Rolled))
                {
                    AddActivityPhase(activity);
                    _body.Add(NativeTheme.Body(RecoveryActivitySummary(activity)));
                }
            }
            else if (screen.Pending is null && screen.Session is { NeedsTransfer: true, Blocker: null })
            {
                var active = screen.State.Activities.SingleOrDefault(a => !CharacterSr5NaturalRecoveryTransaction.Terminal(a));
                if (active is null)
                {
                    _body.Add(NativeTheme.Body(screen.Session.LiveAi is null ? Text("Play has changes to save. Review ammunition and wounds before continuing.") : Text("Review and save Core and Home damage. Recovery is unavailable for this runner.")));
                    AddButton(screen.Session.LiveAi is null ? Text("Review ammunition and wounds") : Text("Review Core and Home damage"), "sr5-healing-condition-review", PreviewTransferAsync);
                }
                else
                {
                    _body.Add(NativeTheme.Body(Text("Live wounds changed during recovery. Review cancellation of the original activity before saving live condition. Cancellation does not heal or remove the new damage.")));
                    AddActivityPhase(active);
                    if (active.Phase is Sr5RecoveryPhase.Reserved or Sr5RecoveryPhase.Started or Sr5RecoveryPhase.Rolled)
                    {
                        if (active.Phase is Sr5RecoveryPhase.Started or Sr5RecoveryPhase.Rolled)
                            AddRecoveryTime(render, Text("Interrupt at · campaign date and time"));
                        AddButton(active.Phase == Sr5RecoveryPhase.Reserved ? Text("Cancel reservation") : Text("Interrupt recovery"),
                            "sr5-healing-cancel", () => PreviewAsync(Sr5RecoveryAction.Cancel, active.Quote.Track, active));
                    }
                }
            }
            else if (screen.Pending is null && screen.Session?.Blocker is null)
            {
                var active = screen.State.Activities.SingleOrDefault(a => !CharacterSr5NaturalRecoveryTransaction.Terminal(a));
                bool available = screen.State.UnavailableReason is null
                    && screen.Session?.Live is not ({ Overflow: > 0 } or { Health: SessionPlayCrashHealth.Dead });
                // Without a Play journal the saved tracks are the only wound totals on this page.
                if (active is null || !available || screen.Session is not { HasJournal: true })
                {
                    foreach (var track in screen.State.Tracks)
                        _body.Add(NativeTheme.Body(RecoveryTrack(track)));
                }
                if ((active is null || !available) && screen.State.Calendar.Count > 0)
                    _body.Add(NativeTheme.Body(Format("Saved weeks: {0}. Choose a time within those weeks that doesn’t overlap another rest.", screen.State.Calendar.Count)));
                foreach (var a in screen.State.Activities.Where(a => a != completed).TakeLast(completed is null ? 4 : 3))
                    AddActivityPhase(a);
                bool needsWeek = active is null && screen.State.Calendar.Count == 0;
                if (needsWeek) AddPrerequisites(screen);
                if (available)
                {
                    if (active is null)
                    {
                        AddRecoveryTime(render, Text("Recovery starts · campaign date and time"));
                        foreach (var track in screen.State.Tracks)
                        {
                            var selected = track;
                            if (track.Quote.CanPlan) AddButton(Format("Plan {0} recovery", RecoveryTrackLabel(track.Track)), "sr5-healing-plan-" + track.Track,
                                () => PreviewAsync(Sr5RecoveryAction.Reserve, selected.Track, null));
                            else _body.Add(NativeTheme.Body(Format("{0}: {1}", RecoveryTrackLabel(track.Track), RecoveryBlocker(track.Quote.Blocker))));
                        }
                    }
                    else
                    {
                        _body.Add(NativeTheme.Body(RecoveryActivitySummary(active)));
                        if (active.Phase == Sr5RecoveryPhase.Reserved) AddButton(Text("Start reserved recovery"), "sr5-healing-start", () => PreviewAsync(Sr5RecoveryAction.Start, active.Quote.Track, active));
                        if (active.Phase == Sr5RecoveryPhase.Started) AddButton(Text("Interval finished · record one roll"), "sr5-healing-roll", () => PreviewAsync(Sr5RecoveryAction.Roll, active.Quote.Track, active));
                        if (active.Phase == Sr5RecoveryPhase.Rolled && active.Completion?.CanComplete == true)
                            AddButton(Text("Review healing from saved roll"), "sr5-healing-complete", () => PreviewAsync(Sr5RecoveryAction.Complete, active.Quote.Track, active));
                        // Only interruption needs a new campaign time. Roll and completion use the saved interval.
                        if (active.Phase is Sr5RecoveryPhase.Started or Sr5RecoveryPhase.Rolled)
                            AddRecoveryTime(render, Text("Interrupt at · campaign date and time"));
                        if (active.Phase is Sr5RecoveryPhase.Reserved or Sr5RecoveryPhase.Started or Sr5RecoveryPhase.Rolled)
                            AddButton(active.Phase == Sr5RecoveryPhase.Reserved ? Text("Cancel reservation") : Text("Interrupt recovery"), "sr5-healing-cancel",
                                () => PreviewAsync(Sr5RecoveryAction.Cancel, active.Quote.Track, active));
                    }
                }
                // During an active rest these destinations are locked. Preserve prerequisite
                // guidance if the runner cannot currently continue.
                if (!needsWeek && (active is null || !available)) AddPrerequisites(screen);
            }
        }
        else if (!_busy && _savedOutcome is null && !showAttemptNotice)
        {
            _body.Add(NativeTheme.Body(_context is null
                ? Text("Save and reopen an SR5 Career runner to use recovery.")
                : Text("Reload saved recovery to check which actions are available.")));
        }
        AddButton(Text("Reload saved recovery"), "sr5-healing-reload", () => ReloadAsync(_generation, _lifetime?.Token ?? new CancellationToken(true)));
        AddBack(render);
    }

    private void AddWorking(TransferStatus? transferStatus = null)
    {
        _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "sr5-healing-working" });
        // Active transfers already show elapsed progress on their own status. A
        // verified save keeps that authoritative message while its reload waits.
        if (transferStatus is { Stage: not TransferStage.Saved }) return;
        var status = NativeTheme.Body(RecoveryProgressText());
        status.AutomationId = transferStatus is null ? "sr5-healing-status" : "sr5-healing-reload-status";
        _body.Add(status);
        _recoveryStatusLabel = status;
        if (_recoveryStatus is not null) AddInterruptionHint();
    }

    private void AddInterruptionHint()
        => _body.Add(NativeTheme.Body(Text("If interrupted, reopen this runner’s Play changes and recovery with the same account and check the original result. Do not repeat the action.")));

    private void AddBack(long render)
    {
        if (_openedFromPlay)
        {
            var hint = NativeTheme.Body(PhoneStrings.Get("Sr5RecoveryPlayReturnHint",
                "Play will reload the saved condition when you return."));
            hint.AutomationId = "sr5-healing-play-return-hint";
            _body.Add(hint);
        }
        var back = new Button { Text = _openedFromPlay
            ? PhoneStrings.Get("Sr5RecoveryBackToPlay", "Back to Play") : Text("Back"), AutomationId = "sr5-healing-back" };
        back.Clicked += async (_, _) =>
        {
            if (CanHandleTap(back, render)) await Navigation.PopAsync();
        };
        _body.Add(back);
    }
    private void AddCompletedRest(Sr5RecoveryActivity completed)
    {
        var outcome = NativeTheme.Body(Text("Last completed rest") + "\n" + Format("{0} · {1} to {2} campaign time (UTC). ",
            RecoveryTrackLabel(completed.Quote.Track), CampaignTimeLabel(completed.Reservation.Plan.StartsAtUtc),
            CampaignTimeLabel(completed.Reservation.Plan.CompletesAtUtc)) + RecoveryPhase(completed)
            + (completed.Roll is { } roll ? "\n" + SavedRollSummary(roll.Hits) : ""));
        outcome.AutomationId = "sr5-healing-completed-outcome";
        _body.Add(outcome);
    }

    private static bool ShowAmmunitionStatus(NativeRecoveryScreen screen)
    {
        if (screen.TransferPending is not null) return false;
        // The original-result check deliberately skips reading the Play session.
        // Only a session read can tell us whether its records are unavailable.
        if (screen is { Pending.SessionReview: not null, Session: null }) return false;
        return screen.Session is not { AmmunitionCheckpointPending: false, LiveAmmunition: null, CanonicalAmmunition: null };
    }

    private static bool CanCheckReservationAbsence(Sr5NaturalRecoveryPending? pending)
        => pending is { IsValid: true, SessionReview: not null }
            && pending.Command.Request.Action == Sr5RecoveryAction.Reserve;

    private void AddPendingRecovery(NativeRecoveryScreen screen, Sr5NaturalRecoveryPending pending)
    {
        bool canDismiss = CanCheckReservationAbsence(pending);
        bool checkedReservation = canDismiss && _checkedReservation?.SameOriginal(pending) == true;
        _body.Add(NativeTheme.Body(checkedReservation
            ? (_reservationResultUnavailable ? UnavailableReservationNotice()
                : Text("Reservation checked. The result is still unconfirmed."))
            : _completionCheck is not null
                ? PhoneStrings.Get("Sr5RecoveryCompletionCheckUnconfirmed",
                    "Check finished. The original recovery completion is still unconfirmed.")
            : PendingRecoveryNotice(pending.Command.Request.Action)));
        if (canDismiss)
            _body.Add(NativeTheme.Body(Text("Chummer will dismiss this request only if it can confirm that no time was reserved.")));
        AddButton(PendingRecoveryCheckLabel(pending.Command.Request.Action), "sr5-healing-recover", RecoverAsync);
        if (canDismiss)
            AddButton(Text("Check and dismiss unapplied reservation"), "sr5-healing-dismiss-reservation", DismissReservationAsync);

        var savedActivity = screen.State.Activities.FirstOrDefault(a =>
            a.Reservation.Plan.ActivityId == pending.Command.Request.ActivityId);
        if ((savedActivity ?? pending.OriginalReview?.Activity) is { } originalActivity)
            _body.Add(NativeTheme.Body(RecoveryActivitySummary(originalActivity)));
        if (!canDismiss)
            _body.Add(NativeTheme.Body(pending.Command.Request.Action == Sr5RecoveryAction.Roll
                && savedActivity is { Phase: Sr5RecoveryPhase.RollUnresolved }
                ? RecoveryPhase(savedActivity)
                : Text("This check sends no new action. If the result is still unconfirmed, check again later before continuing.")));
    }
    private void AddRecoveryTime(long render, string label)
    {
        _body.Add(NativeTheme.FieldLabel(label));
        _body.Add(NativeTheme.Body(Text("Campaign date and time (UTC). The device clock does not advance recovery.")));
        _body.Add(NativeTheme.FieldLabel(Text("Campaign date")));
        var date = NativeTheme.WithColors(new DatePicker
        {
            AutomationId = "sr5-healing-date",
            // ISO weeks may extend into the adjacent year. Core checks the saved calendar.
            MinimumDate = new DateTime(CharacterCareerCalendarRules.MinimumYear - 1, 1, 1),
            MaximumDate = new DateTime(CharacterCareerCalendarRules.MaximumYear + 1, 12, 31),
            Date = _campaignTime.Date,
            Format = CultureInfo.CurrentUICulture.DateTimeFormat.ShortDatePattern,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text, IsEnabled = !_busy
        }, VisualElement.BackgroundColorProperty, DatePicker.TextColorProperty);
        _body.Add(date);
        _body.Add(NativeTheme.FieldLabel(Text("Campaign time")));
        var time = NativeTheme.WithColors(new TimePicker
        {
            AutomationId = "sr5-healing-time", Time = _campaignTime.Time,
            Format = CultureInfo.CurrentUICulture.DateTimeFormat.ShortTimePattern,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text, IsEnabled = !_busy
        }, VisualElement.BackgroundColorProperty, TimePicker.TextColorProperty);
        _body.Add(time);
        // Subscribe after assigning the draft, so rendering never reads a device default.
        date.DateSelected += (_, _) =>
        {
            if (render == _render && !_busy && _lifetime is not null && Current(_generation))
                _campaignTime.EditDate(date.Date);
        };
        time.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(TimePicker.Time) && render == _render && !_busy
                && _lifetime is not null && Current(_generation))
                _campaignTime.EditTime(time.Time);
        };
        if (!_campaignTime.HasValue)
        {
            _body.Add(NativeTheme.Body(Text("Choose both campaign fields, then use the selected date and time.")));
            AddButton(Text("Use campaign date and time"), "sr5-healing-time-use", () =>
            {
                if (!Current(_generation)) { Refresh(); return Task.CompletedTask; }
                _campaignTime.Select(date.Date, time.Time);
                _notice = _campaignTime.HasValue ? null : Text("Choose a campaign date and time before reviewing recovery.");
                Refresh(); return Task.CompletedTask;
            });
        }
    }

    // Navigation can cover this page before OnDisappearing invalidates its render.
    // Guard the tap only. A save already in flight still needs its original receipt.
    private bool CanHandleTap(Button button, long render) =>
        render == _render && _lifetime is { IsCancellationRequested: false }
        && button.IsEnabled && button.IsVisible && _body.Children.Contains(button)
        && Navigation.ModalStack.Count == 0
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private void AddButton(string text, string id, Func<Task> action, bool enabled = true)
    {
        long render = _render;
        var button = new Button { Text = text, AutomationId = id, IsEnabled = !_busy && enabled };
        button.Clicked += async (_, _) =>
        {
            if (!_busy && CanHandleTap(button, render)) await action();
        };
        _body.Add(button);
    }
    private async Task PreviewAsync(Sr5RecoveryAction action, CharacterSr5HealingTrack track, Sr5RecoveryActivity? activity)
    {
        if (_busy || _screen is not { Pending: null } screen || _lifetime is null) return;
        var starts = activity?.Reservation.Plan.StartsAtUtc ?? default;
        DateTimeOffset gameTime;
        switch (action)
        {
            case Sr5RecoveryAction.Start when activity is { Phase: Sr5RecoveryPhase.Reserved }:
                gameTime = starts;
                break;
            case Sr5RecoveryAction.Roll when activity is { Phase: Sr5RecoveryPhase.Started }:
                gameTime = activity.Reservation.Plan.CompletesAtUtc;
                break;
            case Sr5RecoveryAction.Complete when activity is { Phase: Sr5RecoveryPhase.Rolled, Roll: { } roll }:
                gameTime = roll.CompletedAtUtc;
                break;
            case Sr5RecoveryAction.Cancel when activity is { Phase: Sr5RecoveryPhase.Reserved }:
                gameTime = activity.Reservation.ReservedAtUtc;
                break;
            case Sr5RecoveryAction.Reserve when activity is null:
            case Sr5RecoveryAction.Cancel when activity is { Phase: Sr5RecoveryPhase.Started or Sr5RecoveryPhase.Rolled }:
                if (!_campaignTime.TryGetValue(out gameTime))
                { _notice = Text("Choose a campaign date and time before reviewing recovery."); Refresh(); return; }
                if (action == Sr5RecoveryAction.Reserve) starts = gameTime;
                break;
            default:
                _notice = Text("This action is unavailable or changed. Reload the saved runner and review again.");
                Refresh(); return;
        }
        var request = new Sr5RecoveryRequest(screen.Entry.Runner.WorkspaceId, Guid.NewGuid(), activity?.Quote.ActivityId ?? Guid.NewGuid(), action, track, starts, gameTime);
        long generation = _generation; var token = _lifetime.Token; _busy = true; _notice = null;
        _transferStatus = null;
        // A preview only reads. Keep its feedback separate from save/recovery
        // guidance, and update the issued status without rebuilding the draft.
        _previewStatus = PreviewStage.Rest;
        Refresh();
        try
        {
            StartRecoveryProgress(generation, token);
            var review = await Coordinator.PreviewNaturalRecoveryAsync(screen, request, () => Current(generation), token);
            if (Current(generation) && Coordinator.IsNaturalRecoveryEntryCurrent(screen.Entry)) { _review = review; _notice = review is null ? Text("This action is unavailable or changed. Reload the saved runner and review again.") : null; }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { if (Current(generation)) _notice = Text("This action is unavailable or changed. Reload the saved runner and review again."); }
        finally
        {
            // Selection admission may have expired while the read was pending.
            // Retire this timer even then, without touching a reopened page.
            if (generation == _generation) StopRecoveryProgress();
            if (Current(generation)) { _busy = false; Refresh(); }
        }
    }
    private bool CanOpenPrerequisite(NativeRecoveryScreen screen)
        => PrerequisiteContextCurrent(screen)
            && _mutations.TryInspectCurrent(owner => (owner is null, string.Empty), out _);

    private bool PrerequisiteContextCurrent(NativeRecoveryScreen screen)
        => !_busy && _lifetime is not null && ReferenceEquals(_screen, screen)
            && Current(_generation) && Coordinator.IsNaturalRecoveryEntryCurrent(screen.Entry)
            && screen.Entry.Runner.ContentRevision < long.MaxValue
            && screen.Pending is null && screen.TransferPending is null
            && !screen.State.Activities.Any(a => !CharacterSr5NaturalRecoveryTransaction.Terminal(a));

    private bool InspectPrerequisite(NativeRecoveryScreen screen, out Sr5DowntimeCalendarJournal? applying)
    {
        applying = null;
        return PrerequisiteContextCurrent(screen)
            && Sr5DowntimeCalendarJournalStore.CreateDefault().TryInspectPrerequisite(
                screen.Entry.Runner.WorkspaceId.Value, screen.Entry.Owner.Owner.NormalizedValue, out applying);
    }

    private string? ConditionTab()
    {
        var tabs = Coordinator.State.NavigationTabs.Where(tab => tab.SectionId == "conditionmonitor"
            && string.Equals(tab.RulesetId, "sr5", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return tabs.Length == 1 ? tabs[0].Id : null;
    }

    private void AddPrerequisites(NativeRecoveryScreen screen)
    {
        var prerequisites = screen.State.Prerequisites;
        // One synchronous render needs one observation of the same journal.
        // Do not retain it: each navigation handler checks admission again.
        bool canOpen = InspectPrerequisite(screen, out var applying);
        if (prerequisites?.Condition == Sr5RecoveryPrerequisiteState.Missing)
            _body.Add(NativeTheme.Body(Text("Save this runner's Physical and Stun damage before recovering.")));
        else if (prerequisites?.Condition == Sr5RecoveryPrerequisiteState.Unavailable)
            _body.Add(NativeTheme.Body(prerequisites.Calendar == Sr5RecoveryPrerequisiteState.Missing
                ? Text("Save a campaign week, then reload recovery to check the saved wounds.")
                : RecoveryUnavailableNotice()));
        if (prerequisites?.Condition == Sr5RecoveryPrerequisiteState.Missing)
            _body.Add(NativeTheme.Body(Text("Review the actual table wounds in Live / playtime. Missing saved values must be confirmed from play before recovery; opening Play does not save a healthy condition.")));
        bool weekFirst = prerequisites?.Condition == Sr5RecoveryPrerequisiteState.Available
            && screen.State.Calendar.Count == 0 && prerequisites.Calendar != Sr5RecoveryPrerequisiteState.Unavailable;
        if (weekFirst) AddCalendarShortcut(screen, canOpen, applying);
        if (prerequisites?.Condition is Sr5RecoveryPrerequisiteState.Available or Sr5RecoveryPrerequisiteState.Missing)
        {
            _body.Add(NativeTheme.Body(Text("Review and save any new Play damage before planning a rest.")));
            AddButton(Text("Record damage in live Play"), "sr5-healing-open-live-play",
                () => OpenLivePlayAsync(screen), canOpen);
        }
        if (prerequisites is { Condition: Sr5RecoveryPrerequisiteState.Available, HasLegacyConditionLimits: true })
        {
            bool canOpenCondition = canOpen && ConditionTab() is not null;
            _body.Add(NativeTheme.Body(Text("Record actual table damage in Playtime. Review and confirm each correction; opening the editor changes nothing. For live Play changes, use the saved Play review above.")));
            foreach (var track in new[] { WorkspaceConditionMonitorTrack.Physical, WorkspaceConditionMonitorTrack.Stun })
            {
                var selected = track;
                AddButton(Format("Review {0} condition in Playtime", Sr5PlaytimeDamageWizardPage.TrackLabel(track)),
                    "sr5-healing-record-" + Sr5PlaytimeDamageWizardPage.Token(track), () => OpenConditionAsync(screen, selected),
                    canOpenCondition);
            }
        }
        if (screen.State.UnavailableReason is not null && prerequisites is null)
            _body.Add(NativeTheme.Body(RecoveryUnavailableNotice()));
        else if (screen.State.UnavailableReason is not null
            && prerequisites is { Condition: Sr5RecoveryPrerequisiteState.Available, Calendar: Sr5RecoveryPrerequisiteState.Available })
            _body.Add(NativeTheme.Body(RecoveryUnavailableNotice()));
        if (!weekFirst) AddCalendarShortcut(screen, canOpen, applying);
    }

    private void AddCalendarShortcut(NativeRecoveryScreen screen, bool canOpen, Sr5DowntimeCalendarJournal? applying)
    {
        if (applying is not null && screen.State.Prerequisites?.Calendar != Sr5RecoveryPrerequisiteState.Unavailable)
        {
            string digest = applying.JournalDigest;
            AddButton(Text("Check the original calendar save"), "sr5-healing-check-calendar", async () =>
            {
                if (InspectPrerequisite(screen, out var pending) || pending?.JournalDigest != digest) return;
                var entry = screen.Entry;
                await Navigation.PushAsync(new Sr5DowntimeCalendarWizardPage(Coordinator,
                    new RunnerSessionSr5DowntimeCalendarAuthority(Coordinator),
                    Sr5DowntimeCalendarJournalStore.CreateDefault(),
                    () => Coordinator.IsNaturalRecoverySelectionCurrent(entry),
                    calendarWeekFirst: true, checkJournalDigest: digest));
            });
            return;
        }
        if (screen.State.Prerequisites?.Calendar == Sr5RecoveryPrerequisiteState.Unavailable)
            _body.Add(NativeTheme.Body(Text("The saved campaign calendar is invalid. Review the original calendar in Windows, then sync or import the runner and reload recovery.")));
        else
        {
            if (screen.State.Calendar.Count == 0)
                _body.Add(NativeTheme.Body(Text("Save a campaign week before planning your rest.")));
            AddButton(screen.State.Calendar.Count == 0 ? Text("Add and save a campaign week") : Text("Review saved campaign weeks"),
                "sr5-healing-calendar", OpenCalendarAsync, canOpen);
        }
        if (screen.Entry.Runner.ContentRevision == long.MaxValue)
            _body.Add(NativeTheme.Body(Text("Condition and calendar changes are unavailable for this runner. Review the runner in Windows.")));
        else if (!canOpen)
            _body.Add(NativeTheme.Body(Text("Finish or resolve the current action before opening condition or calendar changes. Reopen recovery if the runner or account changed.")));
    }

    private async Task OpenLivePlayAsync(NativeRecoveryScreen screen)
    {
        if (!CanOpenPrerequisite(screen)
            || screen.State.Prerequisites?.Condition is not (Sr5RecoveryPrerequisiteState.Available or Sr5RecoveryPrerequisiteState.Missing)) return;
        // Navigation is not admission. Existing owner-bound Play commands check
        // current sources, origin/cursor, costs and caps. Saving is a separate
        // condition-transfer review against the original runner and session.
        await Navigation.PushAsync(new Sr5TableWizardPage(Coordinator, Sr5TableWizardLane.Playtime));
    }

    private async Task OpenConditionAsync(NativeRecoveryScreen screen, WorkspaceConditionMonitorTrack track)
    {
        if (!CanOpenPrerequisite(screen)
            || screen.State.Prerequisites is not { Condition: Sr5RecoveryPrerequisiteState.Available, HasLegacyConditionLimits: true }
            || ConditionTab() is not { } tab) return;
        await Coordinator.SelectTabAsync(tab);
        if (!CanOpenPrerequisite(screen)) return;
        if (Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(Coordinator, screen.Entry.Owner,
                screen.Entry.Runner.WorkspaceId, track) is null)
        {
            _notice = Text("This saved condition shortcut is unavailable. Use Record damage in live Play, then review and save the session's wounds before recovering.");
            Refresh();
            return;
        }
        await Navigation.PushAsync(new Sr5PlaytimeDamageWizardPage(Coordinator, track,
            screen.Entry.Runner.WorkspaceId, preserveDraftOnContextChange: true));
    }

    private async Task OpenCalendarAsync()
    {
        if (_screen is not { } screen || !CanOpenPrerequisite(screen)
            || screen.State.Prerequisites?.Calendar == Sr5RecoveryPrerequisiteState.Unavailable) return;
        var entry = screen.Entry;
        await Navigation.PushAsync(new Sr5DowntimeCalendarWizardPage(Coordinator,
            () => Coordinator.IsNaturalRecoverySelectionCurrent(entry)));
    }

    private async Task DismissReservationAsync()
    {
        if (_busy || _screen is null || _lifetime is null) return;
        long generation = _generation; var token = _lifetime.Token; var screen = _screen;
        _busy = true; _notice = Text("Checking the saved reservation…"); Refresh();
        try
        {
            bool dismissed = await Coordinator.DismissUncommittedRecoveryReservationAsync(screen, () => Current(generation), token);
            if (!Current(generation)) return;
            _notice = dismissed ? Text("The unapplied reservation was dismissed. Review a new reservation when ready.")
                : Text("The reservation could not be proven unapplied. It remains retained; check its original result.");
            await ReloadAsync(generation, token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { if (Current(generation)) _notice = Text("The reservation could not be proven unapplied. It remains retained; check its original result."); }
        finally { if (Current(generation)) { _busy = false; Refresh(); } }
    }

    // Both execution paths render their own busy/result views. A transfer may
    // defer only for its live generation and original owner/selection, even
    // when ReloadAsync replaces or clears the transient load context.
    // Account or runner changes must still retire the old view immediately.
    protected override bool TryDeferCoordinatorRefresh()
        => _busy && (_transferAttempt is { } transfer ? Current(transfer.Generation)
            : _recoveryAttempt is { } attempt && Coordinator.IsNaturalRecoverySelectionCurrent(attempt.Entry));

    private Task ConfirmAsync() => ExecuteAsync(recover: false);
    private Task RecoverAsync() => ExecuteAsync(recover: true);
    private async Task ExecuteAsync(bool recover)
    {
        if (_busy || _screen is null || _lifetime is null || !recover && _review is null) return;
        var pending = _screen.Pending;
        _checkedReservation = null;
        _inspectionCandidate = null; _inspectionRefused = false;
        _completionCheck = null;
        var action = recover ? _screen.Pending?.Command.Request.Action : _review?.Review.Command.Request.Action;
        Sr5RecoveryCommand? attemptedCommand = null;
        if (action is Sr5RecoveryAction.Reserve or Sr5RecoveryAction.Roll)
        {
            if (!recover && _review?.SessionReview is not null)
                attemptedCommand = _review.Review.Command with { ExplicitlyConfirmed = true };
            else if (recover && _screen.Session is null && pending?.SessionReview is not null)
                // Keep the original check available on a journal-only screen.
                // A full screen still refreshes current wounds and ammunition.
                attemptedCommand = pending.Command;
        }
        var attempt = new RecoveryAttempt(_screen.Entry, action);
        _recoveryAttempt = attempt;
        long generation = _generation; var token = _lifetime.Token; _busy = true;
        _savedOutcome = null; _notice = null;
        _recoveryStatus = recover ? Text("Checking original recovery result…") : RecoveryActionStatus(action);
        Refresh();
        void StageChanged(NativeRecoveryStage stage) => ReportRecoveryStage(generation, token, stage);
        void ReadbackAccepted(NativeRecoveryResolution result)
        {
            if (token.IsCancellationRequested || !Current(generation) || !_busy
                || !ReferenceEquals(_recoveryAttempt, attempt) || result.Pending
                || !Coordinator.IsNaturalRecoveryEntryCurrent(result.Entry)) return;
            _recoveryAttempt = attempt with { Resolution = result };
            _review = null; _screen = null; _context = result.Entry;
            _savedOutcome = ConfirmedRecoveryOutcome(); _notice = null; _recoveryStatus = null;
            // Only display the verified result here. Fresh planning still owns the
            // activation gate; keep the page busy and do not start a nested reload.
            Refresh();
        }
        try
        {
            StartRecoveryProgress(generation, token);
            var result = recover
                ? await Coordinator.RecoverNaturalRecoveryAsync(_screen, () => Current(generation), token, StageChanged, ReadbackAccepted)
                : await Coordinator.ConfirmNaturalRecoveryAsync(_review!, () => Current(generation), token, StageChanged, ReadbackAccepted);
            if (!Current(generation)) return;
            _review = null; _screen = null;
            _recoveryAttempt = attempt with { Resolution = result };
            if (result is { Pending: false, PlanFailure: not null } && ConfirmedRecoveryOutcome() is { } saved)
            {
                // The coordinator already tried to plan from this readback. Keep the
                // receipt visible and let Reload request the next fresh read.
                _savedOutcome = saved;
                _notice = RecoveryAttemptNotice(unavailable: true);
                return;
            }
            _notice = RecoveryAttemptNotice(unavailable: false);
            // The outer finally renders after the original request has been
            // reconciled. Keep progress and the verified receipt visible until then.
            await ReloadAsync(generation, token, refreshWhenComplete: false, preparedScreen: result?.PreparedScreen,
                attemptedCommand: result is { Pending: false } ? null : attemptedCommand);
            // Feedback only: keep the original completion gate and bind this finished
            // lookup to its exact retained command, owner and page appearance.
            if (recover && pending is { IsValid: true, Command.Request.Action: Sr5RecoveryAction.Complete }
                && Current(generation) && result is { Pending: true }
                && _screen is { TransferPending: null } currentScreen
                && currentScreen.Entry.Owner == attempt.Entry.Owner && currentScreen.Entry.Owner == result.Entry.Owner
                && pending.SameOriginal(currentScreen.Pending))
                _completionCheck = new(currentScreen.Entry, pending, generation);
            // A completed or interrupted lookup is feedback, never proof of absence.
            // Bind it only to the same retained request on the current, reloaded screen.
            var checkedPending = recover ? pending
                : result is { OriginalResultUnavailable: true } ? _screen?.Pending : null;
            if (Current(generation) && result is { Pending: true }
                && CanCheckReservationAbsence(checkedPending) && _screen is { TransferPending: null }
                && _screen.Entry.Owner == result.Entry.Owner
                && checkedPending!.SameOriginal(_screen.Pending)
                && (recover || attemptedCommand == checkedPending.Command))
            {
                _checkedReservation = checkedPending;
                _reservationResultUnavailable = result.OriginalResultUnavailable;
                _notice = null;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { if (Current(generation)) { _review = null; _screen = null; RecoveryReloadUnavailable(); } }
        finally
        {
            if (generation == _generation) StopRecoveryProgress();
            if (Current(generation)) { _busy = false; _recoveryStatus = null; _recoveryStatusLabel = null; Refresh(); }
        }
    }

    private string RecoveryProgressText()
    {
        string stage = _previewStatus switch
        {
            PreviewStage.Play => Text("Checking live and saved condition…"),
            PreviewStage.Rest => Text("Checking saved rules, wounds and calendar…"),
            _ => _recoveryStatus ?? (_screen is null
                ? Text("Loading saved play condition and recovery… You can go back while this is checked.")
                : Text("Checking your saved progress…"))
        };
        return _elapsedSeconds is { } seconds
            ? $"{stage}\n{Format("Still working. {0} s elapsed.", seconds)}" : stage;
    }

    private void StartRecoveryProgress(long generation, CancellationToken token)
    {
        // Only update the issued label. A rules read can hold the owner lease
        // for the whole wait, so a tick must never query the runner or owner.
        if (generation != _generation || token.IsCancellationRequested || !_busy) return;
        try
        {
            _progress = new NativePlayOpeningProgress(_clock, _timerFactory?.Invoke() ?? _body.Dispatcher.CreateTimer(),
                () => generation == _generation && !token.IsCancellationRequested && _busy && _progress is not null,
                seconds =>
                {
                    _elapsedSeconds = seconds;
                    if (_recoveryStatusLabel is { } label) label.Text = RecoveryProgressText();
                    UpdateTransferFeedback();
                });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { StopRecoveryProgress(); }
    }

    private void StopRecoveryProgress()
    {
        var progress = _progress;
        _progress = null;
        _elapsedSeconds = null;
        _transferStatusLabel = null;
        _previewStatus = null;
        try { progress?.Dispose(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    private void ReportRecoveryStage(long generation, CancellationToken token, NativeRecoveryStage stage)
    {
        if (token.IsCancellationRequested || !Current(generation) || !_busy || _recoveryStatus is null) return;
        _recoveryStatus = Text(stage == NativeRecoveryStage.RefreshingRunner
            ? "Refreshing runner…" : "Checking original recovery result…");
        // Keep the issued controls and busy page intact; progress requires no recovery reads or render.
        if (_recoveryStatusLabel is { } label) label.Text = RecoveryProgressText();
    }
    private static string RecoveryActionStatus(Sr5RecoveryAction? action) => Text(action switch
    {
        Sr5RecoveryAction.Reserve => "Reserving recovery time…",
        Sr5RecoveryAction.Start => "Starting rest…",
        Sr5RecoveryAction.Roll => "Recording recovery roll…",
        Sr5RecoveryAction.Complete => "Applying recovery…",
        Sr5RecoveryAction.Cancel => "Cancelling recovery…",
        _ => "Saving recovery action…"
    });
    private static string PendingRecoveryNotice(Sr5RecoveryAction? action) => Text(action switch
    {
        Sr5RecoveryAction.Reserve => "You asked to reserve a healing interval. The result is unconfirmed. Check whether the interval was saved.",
        Sr5RecoveryAction.Start => "You asked to start resting. The result is unconfirmed. Check whether rest was started.",
        Sr5RecoveryAction.Roll => "You requested a recovery roll. The result is unconfirmed. Check for the saved roll. Do not roll again.",
        Sr5RecoveryAction.Complete => "You asked to complete recovery. The result is unconfirmed. Check whether healing was saved.",
        Sr5RecoveryAction.Cancel => "You asked to cancel recovery. The result is unconfirmed. Check whether recovery was cancelled.",
        _ => "A recovery action was requested. The result is unconfirmed. Check for the original saved result."
    });
    private static string UnavailableReservationNotice()
        => Text("The original reservation result could not be confirmed.") + " "
            + Text("The original reservation remains retained. Check its result.");
    private static string PendingRecoveryCheckLabel(Sr5RecoveryAction action) => Text(action switch
    {
        Sr5RecoveryAction.Reserve => "Check reservation",
        Sr5RecoveryAction.Start => "Check rest start",
        Sr5RecoveryAction.Roll => "Check roll result",
        Sr5RecoveryAction.Complete => "Check recovery completion",
        Sr5RecoveryAction.Cancel => "Check cancellation",
        _ => "Check recovery result"
    });
    private static string CampaignTimeLabel(DateTimeOffset value) => value.UtcDateTime.ToString("g", CultureInfo.CurrentUICulture);

    private static string RecoveryTrackLabel(CharacterSr5HealingTrack track) => Text(track switch
    {
        CharacterSr5HealingTrack.Stun => "Stun",
        CharacterSr5HealingTrack.Physical => "Physical",
        _ => "Unknown"
    });

    private static string RecoveryBlocker(CharacterSr5HealingBlocker blocker) => blocker switch
    {
        CharacterSr5HealingBlocker.NotCareerCharacter or CharacterSr5HealingBlocker.UnsupportedRuleset
            => Text("Save and reopen an SR5 Career runner to use recovery."),
        CharacterSr5HealingBlocker.NoDamage => Text("No damage to heal."),
        CharacterSr5HealingBlocker.NoDicePool
            => Text("No recovery dice are available. Review attributes and recovery modifiers in Windows, then reload recovery."),
        CharacterSr5HealingBlocker.GlitchRequiresResolution
            => Text("Review the saved glitch with your GM. Healing from this roll is unavailable here."),
        _ => Text("Reload saved recovery to check which actions are available.")
    };

    private static string RecoveryUnavailableNotice()
        => Text("Review the runner's wounds, campaign weeks and SR5 rules in Windows, then sync or import it and reload recovery.");

    private static string PendingPlaySaveNotice()
        => Text("Your Play save is unconfirmed. Check the original result. Do not save these changes again.");

    private void UpdateTransferFeedback()
    {
        if (_transferStatusLabel is not { } label || _transferStatus is not { } status
            || status.Stage is not (TransferStage.Saving or TransferStage.Checking or TransferStage.Refreshing))
            return;
        string text = TransferStatusText(status);
        if (label.Text == text) return;
        SemanticProperties.SetDescription(label, text);
        label.Text = text;
    }

    private static string IncompleteTransferText(NativeTransferCheckStep? step) => step switch
    {
        NativeTransferCheckStep.OriginalResult => Text("Chummer couldn't retrieve the original Play save result. Your review is still here. Do not save these changes again."),
        NativeTransferCheckStep.MatchReview => Text("Chummer couldn't match the Play save result to this review. Keep this review and do not save these changes again."),
        NativeTransferCheckStep.RefreshRunner => Text("Chummer found the original Play save result but couldn't refresh the runner. Do not save these changes again."),
        NativeTransferCheckStep.VerifyRunner => Text("Chummer found the original Play save result but couldn't finish checking the saved runner. Do not save these changes again."),
        _ => Text("The check couldn't confirm your Play save. Your review is still here. Do not save these changes again.")
    };

    private string TransferStatusText(TransferStatus status)
    {
        string message = status.Stage switch
        {
            TransferStage.Saving => Text("Saving the reviewed live condition…"),
            TransferStage.Checking => Text("Checking the original condition save…"),
            TransferStage.Refreshing => Text("Refreshing runner…"),
            TransferStage.NotDispatched => Text("Condition review is unavailable or changed. Reload saved recovery and review again."),
            TransferStage.Saved => status.Original.AiCondition is not null
                ? Text("Core and Home damage saved. Recovery is unavailable for this runner.")
                : Text("Play condition saved. Review natural recovery below."),
            _ when _busy => Text("Refreshing runner…"),
            TransferStage.Unresolved when _notice is null && _unverifiedTransferCheck is { } check
                && _screen is { TransferPending: { } pending } screen && screen.Entry == check.Entry
                && check.Pending.SameOriginal(pending)
                => IncompleteTransferText(check.IncompleteCheck)
                    + " " + Text(RunnerSessionCoordinator.PendingPlayReadOnlyNotice),
            _ => PendingPlaySaveNotice() + " " + (_screen?.TransferPending is not null
                ? Text(RunnerSessionCoordinator.PendingPlayReadOnlyNotice)
                : Text("Reload to check the original saved result."))
        };
        if (status.Stage is (TransferStage.Saving or TransferStage.Checking or TransferStage.Refreshing)
            && _elapsedSeconds is { } seconds)
            message += "\n" + Format("Still working. {0} s elapsed.", seconds);
        return _notice is null ? message : message + "\n" + _notice;
    }

    private static string PlayRecoveryBlocker(string blocker)
    {
        // The bridge also includes optional legacy counters in this explanation.
        // They are not saved wounds and cannot authorize a second damage entry.
        if (blocker.Contains("This Play journal began without retained saved-condition authority.", StringComparison.Ordinal))
            return Text("Keep this Play session. Check the original runner's actual wounds, then import a separate corrected runner for future Play and recovery. Do not record the same damage again.");
        if (blocker is "Saved condition authority is unavailable. Reopen the saved runner."
            or "Saved condition authority is unavailable.")
            return Text("This action is unavailable or changed. Reload the saved runner and review again.");
        return Text("Check any unconfirmed Play result, then reopen Play and reload recovery. Do not repeat the action.");
    }

    private static string RecoveryActivitySummary(Sr5RecoveryActivity activity) =>
        Format("{0}: {1} damage · {2} dice · {3}–{4} campaign time (UTC)",
            RecoveryTrackLabel(activity.Quote.Track), activity.Quote.DamageBoxesBefore, activity.Quote.DicePool,
            CampaignTimeLabel(activity.Reservation.Plan.StartsAtUtc), CampaignTimeLabel(activity.Reservation.Plan.CompletesAtUtc));

    private static string RecoveryTrack(Sr5RecoveryTrack track) => Format(
        track.Quote.Interval == TimeSpan.FromHours(1)
            ? Text("{0}: {1}/{2} saved damage · {3} dice (Body {4}, Willpower {5}) · {6:g} in-game hour · ¥{7}")
            : Text("{0}: {1}/{2} saved damage · {3} dice (Body {4}, Willpower {5}) · {6:g} in-game hours · ¥{7}"),
        RecoveryTrackLabel(track.Track), track.SavedDamage, track.Capacity, track.Quote.DicePool,
        track.Quote.Body, track.Quote.Willpower, track.Quote.Interval.TotalHours, track.Quote.NuyenCost);

    private static string SavedRollSummary(int hits)
        => Format(hits == 1 ? "Saved roll: {0} hit." : "Saved roll: {0} hits.", hits);

    private static string RecoveryPhase(Sr5RecoveryActivity activity) => activity.Phase switch
    {
        Sr5RecoveryPhase.Reserved => Text("Time reserved. Start recovery after confirming the prerequisites."),
        Sr5RecoveryPhase.Started => Text("Recovery started. Finish the in-game interval, then record one roll. Time alone does not heal."),
        Sr5RecoveryPhase.RollUnresolved => Text("Check the original roll result. Do not roll again or apply healing while it is unconfirmed."),
        Sr5RecoveryPhase.Rolled when activity.Roll is { Glitch: true } glitch => SavedRollSummary(glitch.Hits) + " "
            + RecoveryBlocker(CharacterSr5HealingBlocker.GlitchRequiresResolution),
        Sr5RecoveryPhase.Rolled => SavedRollSummary(activity.Roll!.Hits) + " "
            + Format(activity.Completion!.BoxesHealed == 1
                ? "Review {0} box of healing before applying." : "Review {0} boxes of healing before applying.", activity.Completion.BoxesHealed),
        Sr5RecoveryPhase.Completed => Format("Recovery saved: {0} → {1} damage. Currency unchanged.", activity.Completed!.DamageBoxesBefore, activity.Completed.DamageBoxesAfter),
        Sr5RecoveryPhase.Cancelled => Text("Recovery cancelled or interrupted. No damage healed and no currency refunded."),
        _ => Text("Reload saved recovery to check which actions are available.")
    };

    private static string RecoveryReview(Sr5RecoveryReview review)
    {
        var a = review.Activity;
        string interval = Format("{0} · {1} to {2} campaign time (UTC). ", RecoveryTrackLabel(a.Quote.Track),
            CampaignTimeLabel(a.Reservation.Plan.StartsAtUtc), CampaignTimeLabel(a.Reservation.Plan.CompletesAtUtc));
        return interval + (review.Command.Request.Action switch
        {
            Sr5RecoveryAction.Reserve when a.Quote.Interval == TimeSpan.FromHours(1) =>
                Format("Reserve {0:g} hour. {1} saved damage, {2} dice. No currency cost.", a.Quote.Interval.TotalHours, a.Quote.DamageBoxesBefore, a.Quote.DicePool),
            Sr5RecoveryAction.Reserve => Format("Reserve {0:g} hours. {1} saved damage, {2} dice. No currency cost.", a.Quote.Interval.TotalHours, a.Quote.DamageBoxesBefore, a.Quote.DicePool),
            Sr5RecoveryAction.Start => Text("Confirm the saved runner is ready to rest for this interval. Starting does not heal damage."),
            Sr5RecoveryAction.Roll => Format("Confirm this in-game interval is finished. Roll {0} dice once and retain the result, including zero hits or a glitch.", a.Quote.DicePool),
            Sr5RecoveryAction.Complete => Format("Apply the saved roll: {0} → {1} damage. Calendar time is consumed; currency stays unchanged.", review.Completion!.DamageBoxesBefore, review.Completion.DamageBoxesAfter),
            Sr5RecoveryAction.Cancel => Format("Cancel or interrupt at {0} campaign time (UTC). Retain {1:g} elapsed hours. No healing or refund.", CampaignTimeLabel(review.Command.Request.GameTimeUtc), review.Cancellation!.Elapsed.TotalHours),
            _ => Text("Reload saved recovery to check which actions are available.")
        });
    }

    private static string ConditionSummary(string title, SessionPlayConditionState5412? state)
    {
        if (state is null) return Format("{0}: {1}", title, Text("Reload saved recovery to check which actions are available."));
        string stable = state.Stabilized is null ? Text("Unknown") : state.Stabilized.Value ? Text("stable") : Text("not stable");
        return Format("{0}: Physical {1}/{2}; Stun {3}/{4}; overflow {5}/{6}; stabilization {7}; health {8}; excess Stun carry {9}.",
            title, state.Physical, state.PhysicalMaximum, state.Stun, state.StunMaximum,
            state.Overflow, state.OverflowLimit, stable, HealthLabel(state.Health), state.ExcessStunRemainder);
    }

    private static string HealthLabel(SessionPlayCrashHealth? health) => Text(health switch
    {
        SessionPlayCrashHealth.Conscious => "Conscious",
        SessionPlayCrashHealth.Unconscious => "Unconscious",
        SessionPlayCrashHealth.Dying => "Dying",
        SessionPlayCrashHealth.Dead => "Dead",
        _ => "Unknown"
    });

    private async Task PreviewTransferAsync()
    {
        if (_busy || _screen is not { } screen || _lifetime is null) return;
        long generation = _generation; var token = _lifetime.Token;
        _transferStatus = null;
        _busy = true; _notice = null;
        _previewStatus = PreviewStage.Play;
        try
        {
            StartRecoveryProgress(generation, token);
            Refresh();
            var review = await Coordinator.PreviewRecoveryConditionTransferAsync(screen, () => Current(generation), token);
            if (!Current(generation) || !Coordinator.IsNaturalRecoveryEntryCurrent(screen.Entry)) return;
            _transferReview = review;
            _notice = review is null ? Text("Condition review is unavailable or changed. Reload saved recovery and review again.") : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { if (Current(generation)) _notice = Text("Condition review is unavailable or changed. Reload saved recovery and review again."); }
        finally
        {
            if (generation == _generation) StopRecoveryProgress();
            if (Current(generation)) { _busy = false; Refresh(); }
        }
    }

    private async Task DismissTransferAsync()
    {
        if (_busy || _lifetime is null || _screen is not { TransferPending: { } pending } screen
            || _inspectionCandidate?.SameOriginal(pending) != true) return;
        long generation = _generation;
        var token = _lifetime.Token;
        var attempt = new TransferAttempt(screen.Entry, generation);
        _unverifiedTransferCheck = null;
        _transferAttempt = attempt;
        _transferStatus = new(screen.Entry, pending.Review, TransferStage.Checking);
        _busy = true;
        try
        {
            StartRecoveryProgress(generation, token);
            Refresh();
            var result = await Coordinator.DismissUnpublishedConditionTransferAsync(screen,
                () => Current(generation) && ReferenceEquals(_transferAttempt, attempt), token);
            if (!Current(generation) || !ReferenceEquals(_transferAttempt, attempt)) return;
            if (result == NativeTransferDismissal.Refused)
            {
                _inspectionRefused = true;
                return;
            }

            // Reload renders its busy state before reading the journal. Keep the
            // original request attached until that read can replace its status.
            _screen = null;
            _transferStatus = new(screen.Entry, pending.Review, TransferStage.Refreshing);
            _inspectionCandidate = null;
            _notice = null;
            await ReloadAsync(generation, token, refreshWhenComplete: false);
            if (!Current(generation) || !ReferenceEquals(_transferAttempt, attempt)
                || !Coordinator.IsNaturalRecoveryEntryCurrent(screen.Entry)) return;
            if (result == NativeTransferDismissal.CleanupUnconfirmed)
                _notice = Text("Chummer could not confirm dismissal. Check the current review before continuing.");
            else if (_screen is { Pending: null, TransferPending: null, Session: { NeedsTransfer: true, Blocker: null } })
                _notice = Text("Unsaved review dismissed. Your live Play changes are ready to review again.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (Current(generation)) _inspectionRefused = true;
        }
        finally
        {
            if (ReferenceEquals(_transferAttempt, attempt) && generation == _generation)
            {
                StopRecoveryProgress();
                _transferAttempt = null;
                if (_inspectionRefused)
                    _transferStatus = new(screen.Entry, pending.Review, TransferStage.Unresolved);
                else if (_transferStatus?.Stage == TransferStage.Refreshing)
                    _transferStatus = null;
                _busy = false;
                if (Current(generation)) Refresh();
            }
        }
    }

    private async Task ExecuteTransferAsync(bool recover)
    {
        if (_busy || _screen is not { } screen || _lifetime is null || !recover && _transferReview is null) return;
        var original = recover ? screen.TransferPending?.Review : _transferReview?.Review;
        if (original is null) return;
        long generation = _generation; var token = _lifetime.Token;
        var attempt = new TransferAttempt(screen.Entry, generation);
        _unverifiedTransferCheck = null;
        _inspectionCandidate = null; _inspectionRefused = false;
        _transferAttempt = attempt;
        _transferStatus = new(screen.Entry, original, recover ? TransferStage.Checking : TransferStage.Saving);
        bool refreshed = false;
        try
        {
            _busy = true; _notice = null;
            bool AttemptCurrent() => Current(generation) && ReferenceEquals(_transferAttempt, attempt);
            bool RefreshVerifiedTransfer(NativeConditionTransferRefresh display)
            {
                // Called only by this original's resolver, while it still owns
                // the activation gate. Never retain a reusable live snapshot.
                if (!AttemptCurrent() || token.IsCancellationRequested || _recoveryAttempt is not null
                    || !Coordinator.IsNaturalRecoveryEntryCurrent(display.Entry)
                    || _transferStatus?.Original != original) return false;
                if (!display.Complete)
                {
                    _checkedReservation = null; _completionCheck = null;
                    if (_review is not null) Coordinator.DiscardNaturalRecoveryReview(_review);
                    _review = null; _transferReview = null; _screen = null;
                    _context = display.Entry; _savedOutcome = null; _notice = null;
                    BindCampaignTime(display.Entry);
                    _transferStatus = new(display.Entry, original, TransferStage.Saved);
                    Refresh();
                    return AttemptCurrent() && Coordinator.IsNaturalRecoveryEntryCurrent(display.Entry);
                }
                if (display.Screen is not { Pending: null, TransferPending: null } prepared
                    || prepared.Entry != display.Entry || _context != display.Entry) return false;
                _screen = prepared; _savedOutcome = display.SavedOutcome;
                _campaignTime.Seed(prepared.State.Calendar.FirstOrDefault()?.Start);
                refreshed = true;
                return true;
            }
            void StageChanged(NativeRecoveryStage stage)
            {
                if (!ReferenceEquals(_transferAttempt, attempt) || !Current(generation) || !_busy) return;
                _transferStatus = new(screen.Entry, original, stage == NativeRecoveryStage.RefreshingRunner
                    ? TransferStage.Refreshing : TransferStage.Checking);
                UpdateTransferFeedback();
            }

            StartRecoveryProgress(generation, token);
            Refresh();
            var result = recover
                ? await Coordinator.RecoverRecoveryConditionTransferAsync(screen, AttemptCurrent, token, StageChanged, RefreshVerifiedTransfer)
                : await Coordinator.ConfirmRecoveryConditionTransferAsync(_transferReview!, AttemptCurrent, token, StageChanged, RefreshVerifiedTransfer);
            if (!Current(generation) || !ReferenceEquals(_transferAttempt, attempt)) return;
            _transferReview = null;
            if (!refreshed) _screen = null;
            if (result is { NotDispatched: true })
            {
                _transferStatus = new(screen.Entry, original, TransferStage.NotDispatched);
                return;
            }
            if (result is { Pending: true })
            {
                // The explicit result belongs only to this confirmed/checked original. Optional
                // history/session reads cannot settle it or gate the next explicit check.
                var checkEntry = result.Entry;
                if (checkEntry.Owner != screen.Entry.Owner || !checkEntry.Runner.SameSelection(screen.Entry.Runner)) return;
                var retainedScreen = await Coordinator.LoadRetainedNaturalRecoveryCheckAsync(checkEntry,
                    () => Current(generation) && ReferenceEquals(_transferAttempt, attempt), token,
                    checkedTransfer: screen.TransferPending, checkedTransferReview: recover ? null : original);
                if (!Current(generation) || !ReferenceEquals(_transferAttempt, attempt)) return;
                _transferStatus = new(checkEntry, original, TransferStage.Unresolved);
                _savedOutcome = null; _notice = null; _recoveryAttempt = null;
                _checkedReservation = null; _completionCheck = null;
                if (!Coordinator.IsNaturalRecoveryEntryCurrent(checkEntry)) return;
                _screen = retainedScreen; _context = checkEntry;
                // Confirm also looks up the receipt. The retained load above matched the
                // journal to this exact review. Only show a step the lookup actually reached.
                if (!result.MayInspectUnpublished
                    && retainedScreen is { TransferPending: { } checkedPending } && retainedScreen.Entry == checkEntry
                    && (recover
                        ? screen.TransferPending?.SameOriginal(checkedPending) == true
                        : screen.TransferPending is null && result.IncompleteCheck is not null))
                    _unverifiedTransferCheck = new(checkEntry, checkedPending, generation, result.IncompleteCheck);
                if (recover && result.MayInspectUnpublished && retainedScreen?.TransferPending is { } retained)
                    _inspectionCandidate = retained;
                return;
            }
            // Only the coordinator's exact original lookup and authoritative
            // readback can promote this issued operation to Saved.
            if (result is { Pending: false })
            {
                bool current = Coordinator.IsNaturalRecoveryEntryCurrent(result.Entry);
                _transferStatus = current ? new(result.Entry, original, TransferStage.Saved) : null;
                _notice = current ? null : Text("The saved runner changed. Reload to view current condition.");
            }
            else _transferStatus = new(screen.Entry, original, TransferStage.Unresolved);
            if (!refreshed) await ReloadAsync(generation, token, refreshWhenComplete: false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (Current(generation))
            {
                _transferReview = null; _screen = null; _notice = null;
                _transferStatus = new(screen.Entry, original, TransferStage.Unresolved);
            }
        }
        finally
        {
            if (ReferenceEquals(_transferAttempt, attempt) && generation == _generation) StopRecoveryProgress();
            // A retired completion must neither clear a reopened page's attempt
            // nor publish into it. Keep a stale selection for the queued
            // Refresh to retire even when reload admitted no entry.
            if (ReferenceEquals(_transferAttempt, attempt) && Current(generation))
            {
                // A busy or unsaved runner can prevent reload from issuing a screen.
                // Keep the notice tied to its selection until the next refresh.
                _context ??= attempt.Entry;
                _transferAttempt = null;
                _busy = false;
                Refresh();
            }
        }
    }

}

// A page-local draft, never mutation authority. Core validates calendar fit and recovery rules.
// Keep its selection separate from the ephemeral load context, including while the page is hidden.
internal sealed class Sr5NaturalRecoveryCampaignTime
{
    private CareerSocialEntry? _selection;
    private bool _initialized;
    public CareerSocialEntry? Selection => _selection;
    public DateTime? Date { get; private set; }
    public TimeSpan? Time { get; private set; }
    public bool HasValue { get; private set; }

    public bool Bind(CareerSocialEntry? selection)
    {
        bool changed = _selection is not { } previous || selection is null
            || selection.Owner != previous.Owner || !selection.Runner.SameSelection(previous.Runner);
        if (changed)
        {
            Date = null; Time = null; HasValue = false; _initialized = false;
        }
        _selection = selection;
        return changed;
    }

    public void Seed(DateTimeOffset? campaignStart)
    {
        if (_selection is null || _initialized || campaignStart is not { } start) return;
        // UTC components are campaign fields, never a conversion through device-local time.
        Select(start.UtcDateTime.Date, start.UtcDateTime.TimeOfDay);
    }

    public void EditDate(DateTime? date)
    {
        _initialized = true;
        Date = date?.Date;
        if (Date is null) HasValue = false;
    }

    public void EditTime(TimeSpan? time)
    {
        _initialized = true;
        Time = time is { } value && value >= TimeSpan.Zero && value < TimeSpan.FromDays(1)
            ? new TimeSpan(value.Hours, value.Minutes, 0) : null;
        if (Time is null) HasValue = false;
    }

    public void Select(DateTime? date, TimeSpan? time)
    {
        EditDate(date); EditTime(time);
        HasValue = _selection is not null && Date is not null && Time is not null;
    }

    public bool TryGetValue(out DateTimeOffset value)
    {
        value = default;
        if (!HasValue || _selection is null || Date is not { } date || Time is not { } time) return false;
        // Construct exact minute UTC. Do not infer an offset from Date.Kind or the device zone.
        value = new DateTimeOffset(date.Year, date.Month, date.Day, time.Hours, time.Minutes, 0, TimeSpan.Zero);
        return true;
    }
}
