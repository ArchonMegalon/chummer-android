using Chummer.Presentation.Overview;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Contracts.Trackers;
using Chummer.Android.Platform;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Owned Playtime renderer, embedded in the existing Table page. Back remains available during dispatch.</summary>
internal sealed partial class Sr5LocalPlayPanel(RunnerSessionCoordinator coordinator, VerticalStackLayout body,
    Func<string, string, Task<bool>> confirm, Func<Task>? reviewSavedCondition = null,
    Func<CareerSocialEntry, Task>? openDrugDoseReview = null, Func<Sr5BeforeRunGearFrame, Task>? openSavedGearReview = null,
    Func<string, string, Task>? showQuickActionExplanation = null,
    Action? renderSavedDamage = null, Func<CancellationToken, Task>? waitForSavedDamageRead = null,
    Func<Task<bool>>? readOpeningSavedDamage = null, Action? invalidateSavedDamage = null)
{
    private Chummer.Application.Characters.CharacterArmorResistanceDisplay? _armorResistanceDisplay;
    private Sr5LocalPlayContext? _armorResistanceContext;
    private Sr5LocalPlayContext? _armorResistanceLoadingContext;
    private Label? _armorResistanceLabel;
    private CancellationTokenSource? _armorResistanceLifetime;
    private CancellationTokenSource? _appearanceLifetime;
    private AndroidAccountLinkSnapshot? _openingAccount;
    private long _appearance;
    private long _renderGeneration;
    private string? _notice;
    private long _noticeAppearance;
    private string? _recoveryBlock;
    private bool _visible;
    private bool _working;
    private bool _openingPlay;
    private Sr5LocalPlayContext? _openingSavedDamageContext;
    private CancellationTokenSource? _nextActionsLifetime;
    private SessionOverlaySnapshot? _acceptedAction;
    private Sr5LocalPlayContext? _acceptedActionContext;
    private Sr5LocalPlayContext? _admission;
    private Sr5LocalPlayPresenter? _presenter;
    private string _note = "";
    private string _annotation = "";
    private CharacterInitiativeMode? _initiativeMode;
    private string? _ammoChoiceId;
    private string _ammoQuantity = "1";
    private bool _showAllPlayActions;
    private Sr5LocalPlayFrame? _threadingFrame;
    private Sr5ComplexFormThreadingInput _threadingInput = new();

    // Expanding the initial Edge view admits a new Play projection without
    // changing the page lifetime or the saved character revision.
    internal long AdmissionGeneration => _appearance;

    internal bool CanRefreshSavedDamage => _visible && !_openingPlay && !_working && !_initialEdgeOpening
        && _nextActionsLifetime is null && _presenter is not { IsBusy: true };

    // Display only: never capture a live owner while the full projection owns
    // its lease. The observation itself uses the ordinary live/source fences.
    internal bool CanDisplayOpeningSavedDamage => _openingPlay && !_working && !_initialEdgeOpening
        && _openingSavedDamageContext is { } observed && IsOpeningViewCurrent()
        && _admission is { } admitted && observed.Owner == admitted.Owner
        && observed.CharacterId == admitted.CharacterId && observed.Revision == admitted.Revision
        && observed.SelectionGeneration == admitted.SelectionGeneration
        && observed.Appearance == _appearance && _recoveryBlock is null && _acceptedAction is null;

    internal bool CanReviewSavedDamage => CanRefreshSavedDamage
        && _recoveryBlock is null && _acceptedAction is null
        && (_presenter is null || _presenter.Screen.Pending is null
            && _presenter.Screen.CommittedActionSnapshot is null
            && _presenter.Screen.Frame?.Snapshot.Play?.History.Count is not > 0);

    private Sr5LocalPlayContext? Capture()
    {
        if (!_visible || _admission is not { } admitted) return null;
        var now = coordinator.CaptureLocalPlayContext(_appearance);
        return now is not null && now.Owner == admitted.Owner && now.CharacterId == admitted.CharacterId
            && now.SelectionGeneration == admitted.SelectionGeneration ? now : null;
    }

    // A view-only timer fence, never command admission. Do not call Capture()
    // here: live owner capture can wait behind the in-flight Core rules read.
    internal bool IsOpeningViewCurrent()
        => _visible && _appearanceLifetime is { IsCancellationRequested: false }
            && _admission is { } admitted && _openingAccount is { } account
            && coordinator.IsLocalPlayOpeningViewCurrent(admitted, account);
    public async Task<bool> AppearAsync(CancellationToken ct, Action<Sr5LocalPlayLoadStage>? stageChanged = null, bool openAllActions = false, bool reviewInitialEdge = false, bool offerEarlyEdgeReview = true)
    {
        CancelNextActionsRead();
        _showAllPlayActions = openAllActions;
        _acceptedAction = null; _acceptedActionContext = null;
        CancelAppearance();
        _openingSavedDamageContext = null;
        invalidateSavedDamage?.Invoke();
        ClearEarlyEdgeReview();
        CancelArmorResistanceRead();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            // Setup can fail synchronously (for example while capturing the account).
            // Publish only inside the owning operation's cleanup guard.
            _appearanceLifetime = lifetime;
            _openingPlay = true;
            _openingAccount = coordinator.Account;
            ct = lifetime.Token;
            _armorResistanceDisplay = null; _armorResistanceContext = null;
            _armorResistanceLoadingContext = null; _armorResistanceLabel = null;
            _meleeWeapon = null; _meleeReview = null;
            ClearDroneAttack();
            var previous = _admission;
            _appearance = checked(_appearance + 1);
            _quickWeapons = null; _quickWeaponsContext = null; _quickNotice = null;
            _quickFreshSource = null; _quickFreshForFrame = null;
            _castingResultForm = null;
            _conditionReceiptForm5412 = null;
            _visible = true;
            _admission = coordinator.CaptureLocalPlayContext(_appearance);
            if (previous?.Owner != _admission?.Owner || previous?.CharacterId != _admission?.CharacterId)
            {
                ClearElementalForm5369();
                _note = _annotation = "";
                _ammoChoiceId = null; _ammoQuantity = "1"; _initiativeMode = null;
                _sustainingChoice = null; _sustainingForce = _sustainingHits = "";
                _castingChoice = null; _castingForce = "";
            }
            _initialEdgeReview = null;
            _initialEdgeContext = null;
            // The previous appearance's canceled injury observation may still
            // own the credential lease. Keep auxiliary refresh suspended while
            // it drains; await only that read, never retry a command or relax
            // owner admission. The current appearance still owns cancellation.
            var admission = _admission;
            if (waitForSavedDamageRead is not null)
                await waitForSavedDamageRead(ct);
            ct.ThrowIfCancellationRequested();
            if (Capture() != admission) return false;
            if (!openAllActions && _recoveryBlock is null
                && _admission is { CleanSaved: true } initialContext
                && _quickFavorites.CanOpenWithInitialEdge(initialContext))
            {
                _presenter = null;
                // Keep the page's elapsed-time feedback alive during the read
                // and any fallback to full Play admission.
                if (stageChanged is not null)
                    stageChanged(Sr5LocalPlayLoadStage.RuntimeRefresh);
                else
                {
                    body.Clear();
                    body.Add(NativeTheme.Title(Text("Local play")));
                    RenderDrugDoseEntry();
                    body.Add(new ActivityIndicator { IsRunning = true });
                    body.Add(NativeTheme.Body(Text("Loading saved runner…"), NativeTheme.Muted));
                }
                var initialEdge = await coordinator.ReadInitialPlayEdgeAsync(initialContext, ct);
                ct.ThrowIfCancellationRequested();
                if (Capture() != initialContext) return false;
                if (initialEdge is not null)
                {
                    _presenter = null;
                    _initialEdgeReview = initialEdge;
                    _initialEdgeContext = initialContext;
                    _openingPlay = false;
                    Render();
                    return true;
                }
            }

            var presenter = _presenter = coordinator.CreateLocalPlayPresenter(Capture);
            long appearance = _appearance;
            long renderGeneration = _renderGeneration;
            void ReportStage(Sr5LocalPlayLoadStage stage)
            {
                if (stageChanged is null) return;
                body.Dispatcher.Dispatch(() =>
                {
                    // Recheck inside the dispatcher: queued work may outlive this
                    // runner, account, appearance or the opening visual tree.
                    if (!ct.IsCancellationRequested && _visible && _appearance == appearance
                        && _renderGeneration == renderGeneration
                        && ReferenceEquals(_appearanceLifetime, lifetime)
                        && ReferenceEquals(_presenter, presenter) && IsOpeningViewCurrent())
                    {
                        stageChanged(stage);
                    }
                });
            }
            async Task OfferEarlyEdgeReview(Sr5LocalPlayContext context)
            {
                var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                if (!body.Dispatcher.Dispatch(async () =>
                {
                    try
                    {
                        if (!ct.IsCancellationRequested && _visible && _appearance == appearance
                            && _renderGeneration == renderGeneration && ReferenceEquals(_appearanceLifetime, lifetime)
                            && ReferenceEquals(_presenter, presenter) && Capture() == context)
                        {
                            ShowEarlyEdgeReview(presenter!, context, reviewInitialEdge);
                            // This awaited pre-projection slot already permits a
                            // live owner capture. Keep all three reads serial here,
                            // after runtime refresh, never alongside projection
                            // or ahead of the compact quick-Edge route.
                            if (!openAllActions && !_initialEdgeOpening && !_working && _recoveryBlock is null
                                && readOpeningSavedDamage is not null && context.CleanSaved
                                && presenter!.Screen.Pending is null && HasPinnedOpeningFavorites(context))
                            {
                                // Inspect same-owner history without creating an
                                // origin or using an initial-Edge quote as authority.
                                bool OpeningCurrent() => !ct.IsCancellationRequested && _visible
                                    && _appearance == appearance && _renderGeneration == renderGeneration
                                    && ReferenceEquals(_appearanceLifetime, lifetime)
                                    && ReferenceEquals(_presenter, presenter) && Capture() == context;
                                Task<bool> ReadOpeningAsync(CancellationToken token)
                                {
                                    // An observation may invoke its callback off the UI
                                    // thread. Carry its invocation-local execution context
                                    // back to the dispatcher: posting without it would
                                    // detach the nested condition read from the observation.
                                    if (!body.Dispatcher.IsDispatchRequired) return ReadAsync();
                                    var observationContext = ExecutionContext.Capture();
                                    if (observationContext is null) return Task.FromResult(false);
                                    var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                                    if (!body.Dispatcher.Dispatch(() =>
                                    {
                                        try { ExecutionContext.Run(observationContext, state => { _ = CompleteAsync(); }, null); }
                                        catch (Exception error) { completed.TrySetException(error); }
                                    })) completed.TrySetCanceled();
                                    // Join the actual callback, even after cancellation.
                                    // The coordinator's drain must cover all nested reads.
                                    return completed.Task;

                                    async Task CompleteAsync()
                                    {
                                        try { completed.TrySetResult(await ReadAsync()); }
                                        catch (OperationCanceledException error) { completed.TrySetCanceled(error.CancellationToken); }
                                        catch (Exception error) { completed.TrySetException(error); }
                                    }

                                    async Task<bool> ReadAsync()
                                    {
                                        token.ThrowIfCancellationRequested();
                                        if (!OpeningCurrent()) return false;
                                        var safeOpening = await coordinator.ReadOpeningSavedDamageEligibilityAsync(context, token);
                                        token.ThrowIfCancellationRequested();
                                        if (!OpeningCurrent() || safeOpening is null) return false;
                                        _openingSavedDamageContext = context;
                                        bool observed = await readOpeningSavedDamage();
                                        token.ThrowIfCancellationRequested();
                                        // Keep the original source and journal fences
                                        // across the one ordinary saved-condition read.
                                        var after = observed && OpeningCurrent()
                                            ? await coordinator.ReadOpeningSavedDamageEligibilityAsync(context, token) : null;
                                        token.ThrowIfCancellationRequested();
                                        return observed && after == safeOpening && OpeningCurrent();
                                    }
                                }
                                bool acceptedOpening = false;
                                try
                                {
                                    bool observedOpening = await coordinator.ObserveOpeningSavedDamageAsync(context, ReadOpeningAsync, ct);
                                    ct.ThrowIfCancellationRequested();
                                    acceptedOpening = observedOpening && OpeningCurrent();
                                }
                                catch (Exception error) when (error is IOException or InvalidOperationException
                                    or UnauthorizedAccessException or System.Text.Json.JsonException)
                                {
                                    // An optional preview failure keeps the ordinary
                                    // full admission/recovery path, without retrying.
                                    acceptedOpening = false;
                                }
                                finally
                                {
                                    // The callback can publish tracks before an outer
                                    // observation declines, fails or returns late.
                                    // Only this appearance may retire those values.
                                    if (!acceptedOpening && ReferenceEquals(_appearanceLifetime, lifetime)
                                        && ReferenceEquals(_presenter, presenter))
                                    {
                                        _openingSavedDamageContext = null;
                                        invalidateSavedDamage?.Invoke();
                                    }
                                }
                            }
                        }
                        shown.TrySetResult();
                    }
                    catch (Exception error) { shown.TrySetException(error); }
                })) shown.TrySetCanceled();
                await shown.Task.WaitAsync(ct);
            }
            if (presenter is not null) await presenter.LoadAsync(ct, ReportStage, offerEarlyEdgeReview ? OfferEarlyEdgeReview : null);
            ct.ThrowIfCancellationRequested();
            if (presenter is not null) await LoadQuickActionWeaponsAsync(presenter, ct);
            ct.ThrowIfCancellationRequested();
            await RefreshRecoveryBlockAsync(ct);
            ct.ThrowIfCancellationRequested();
            // Authority and recovery custody precede controls. Armor is an explicit
            // optional read: another full Core admission here competes with the
            // first playable action even when its controls are already visible.
            if (!CanRetainOpeningSavedDamage()) invalidateSavedDamage?.Invoke();
            _openingSavedDamageContext = null;
            _openingPlay = false;
            Render();
            await ResolveEarlyEdgeReviewAsync();
            return ReferenceEquals(_appearanceLifetime, lifetime) && ReferenceEquals(_presenter, presenter);
        }
        finally
        {
            if (ReferenceEquals(_appearanceLifetime, lifetime))
            {
                bool unfinished = _openingPlay;
                // Detach before view cleanup, which can itself raise a UI error.
                _appearanceLifetime = null;
                _openingPlay = false;
                _openingAccount = null;
                _openingSavedDamageContext = null;
                if (unfinished || ct.IsCancellationRequested) invalidateSavedDamage?.Invoke();
                ClearEarlyEdgeReview();
            }
        }
    }

    private bool HasPinnedOpeningFavorites(Sr5LocalPlayContext context)
    {
        try { return _quickFavorites.Read(context) is { PerceptionPinned: true } or { PrimaryPinned: true }; }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException
            or UnauthorizedAccessException or System.Text.Json.JsonException) { return false; }
    }

    private bool CanRetainOpeningSavedDamage()
        => _openingSavedDamageContext is { } observed && Capture() == observed
            && _recoveryBlock is null && _presenter is { } presenter
            && presenter.Screen.Frame is { } frame && presenter.IsCurrent(frame)
            && presenter.Screen.Pending is null && presenter.Screen.CommittedActionSnapshot is null
            && frame.Snapshot.Play?.History.Count is not > 0;

    internal void ReconcileOpeningSavedDamage()
    {
        if (_openingSavedDamageContext is null || CanDisplayOpeningSavedDamage) return;
        _openingSavedDamageContext = null;
        invalidateSavedDamage?.Invoke();
    }

    private void CancelAppearance()
    {
        CancelQuickReads();
        var pending = _appearanceLifetime;
        _appearanceLifetime = null;
        _openingAccount = null;
        pending?.Cancel(); // AppearAsync owns disposal, including overlapping appearances.
    }

    private void CancelNextActionsRead()
    {
        var pending = _nextActionsLifetime;
        _nextActionsLifetime = null;
        pending?.Cancel(); // The action handler owns disposal after its read completes.
    }

    public void Disappear()
    {
        _openingSavedDamageContext = null;
        invalidateSavedDamage?.Invoke();
        _openingAccount = null;
        CancelNextActionsRead();
        _acceptedAction = null; _acceptedActionContext = null;
        CancelAppearance();
        ClearEarlyEdgeReview();
        CancelArmorResistanceRead();
        _castingResultForm = null;
        _conditionReceiptForm5412 = null;
        _armorResistanceDisplay = null; _armorResistanceContext = null;
        _armorResistanceLoadingContext = null; _armorResistanceLabel = null;
        _meleeWeapon = null; _meleeReview = null;
        ClearDroneAttack();
        ClearElementalForm5369();
        _presenter?.ClearHistoricalCastingResult();
        _visible = false;
        _quickWeapons = null; _quickWeaponsContext = null; _quickNotice = null;
        _quickFreshSource = null; _quickFreshForFrame = null;
        _appearance = checked(_appearance + 1);
    }
    public void Render()
    {
        ReconcileOpeningSavedDamage();
        ReconcileEarlyEdgeReview();
        if (_openingPlay)
        {
            // Repaint only published opening state. Capture, Screen and saved
            // dose rendering can acquire the live lease held by full projection.
            body.Clear();
            body.Add(NativeTheme.Title(Text("Local play")));
            if (CanDisplayOpeningSavedDamage) renderSavedDamage?.Invoke();
            body.Add(new ActivityIndicator { IsRunning = true });
            var progress = NativeTheme.Body(Text("Loading current local play…"), NativeTheme.Muted);
            progress.AutomationId = "sr5-local-play-progress";
            body.Add(progress);
            if (_earlyEdgeReviewView is { } review) body.Add(review);
            return;
        }
        ReconcileConditionReceiptForm5412();
        _renderGeneration = checked(_renderGeneration + 1);
        _armorResistanceLabel = null;
        body.Clear();
        body.Add(NativeTheme.Title(Text("Local play")));
        RenderDrugDoseEntry();
        if (Capture() is null)
        {
            invalidateSavedDamage?.Invoke();
            body.Add(NativeTheme.Body(Text(RunnerSessionCoordinator.LocalPlayContextUnavailableBlock), NativeTheme.Danger));
            return;
        }
        // Opening can render an already completed observation, but cannot
        // start another read while the primary projection owns the lease.
        if (CanRefreshSavedDamage || CanDisplayOpeningSavedDamage)
            renderSavedDamage?.Invoke();
        if (RenderInitialEdge()) return;
        if (_presenter is not { } presenter)
        {
            body.Add(NativeTheme.Body(Text("Durable local play is unavailable in this build."), NativeTheme.Muted));
            return;
        }
        var accepted = _acceptedActionContext == Capture() ? _acceptedAction : null;
        if (_nextActionsLifetime is { IsCancellationRequested: false } && accepted is not null)
        {
            RenderAcceptedAction(accepted);
            var progress = NativeTheme.Body(Text("Preparing runner actions…"));
            progress.AutomationId = "sr5-local-play-progress";
            body.Add(new ActivityIndicator { IsRunning = true });
            body.Add(progress);
            return;
        }
        if (_working || presenter.IsBusy)
        {
            var progress = NativeTheme.Body(Text("Loading, reviewing or applying local play… Saved requests remain available for recovery."));
            progress.AutomationId = "sr5-local-play-progress";
            body.Add(new ActivityIndicator { IsRunning = true });
            body.Add(progress);
            if (_earlyEdgeReviewView is { } review) body.Add(review);
            return;
        }
        if (_notice is not null && _noticeAppearance == _appearance)
            body.Add(NativeTheme.Body(Text(_notice), NativeTheme.Muted));
        var screen = presenter.Screen;
        IReadOnlyList<Sr5LocalPlayAction> workingActions = [];
        // A retained acknowledgement is a receipt, never the source of the next
        // controls. The fresh frame restores compact Play after a write or recovery.
        bool currentOverview = false;
        if (_recoveryBlock is null && screen.Pending is null
            && screen.CommittedActionSnapshot is null
            && screen.AmmunitionUpgradeReview11209 is null && screen.AmmunitionReview5706 is null
            && screen.Frame is { } overview && presenter.IsCurrent(overview) && Capture() == overview.Context)
        {
            currentOverview = true;
            RenderPlayOverview(presenter, overview);
            workingActions = WorkingPlayActions(overview);
            foreach (var action in workingActions) RenderLocalPlayAction(presenter, overview, action);
        }
        RenderQuickActions(presenter);
        if (_recoveryBlock is { } recoveryBlock)
        {
            var label = NativeTheme.Body(Text(recoveryBlock), NativeTheme.Muted);
            label.AutomationId = "sr5-local-play-recovery-custody";
            body.Add(label);
        }
        var message = NativeTheme.Body(
            Sr5LocalPlayRecoveryText.ForMessage(screen.Message) ?? Text(screen.Message), NativeTheme.Muted);
        if (screen.ProjectionFailure is { } failure) message.AutomationId = failure.AutomationId;
        body.Add(NativeTheme.Card(message));
        if (screen.Pending is null && (screen.CommittedActionSnapshot ?? accepted) is { } committed)
        {
            // Once Core returns the new counters, only label the receipt. Stale
            // values alongside the current counters would give two answers.
            if (currentOverview) body.Add(NativeTheme.Eyebrow(Text("Table action saved")));
            else RenderAcceptedAction(committed);
        }
        if (screen.HistoricalCastingResult is { } originalCast)
        {
            body.Add(NativeTheme.Eyebrow(Text("Verified original cast and drain · historical result")));
            var original = NativeTheme.Body(CastingSummary5296(originalCast));
            original.AutomationId = "sr5-local-play-casting-original-result";
            body.Add(original);
            body.Add(NativeTheme.Body(Text("Read-only saved result. These were the conditions at that cast; they do not authorize current actions."), NativeTheme.Muted));
        }
        if (screen.HistoricalThreadingResult is { } originalThread)
        {
            var label = NativeTheme.Body(Sr5LocalPlayPresenter.ThreadingSummary(originalThread));
            label.AutomationId = "sr5-local-play-threading-original-result";
            body.Add(NativeTheme.Eyebrow(Text("Verified original threading and Fading · historical result")));
            body.Add(label);
        }
        if (screen.HistoricalElementalResult is { } originalEffect)
            RenderElementalOutcome5369(originalEffect, "sr5-local-play-elemental-original-result");
        if (reviewSavedCondition is not null)
            ButtonAction("Review or recover saved Play changes", "sr5-local-play-save-condition", reviewSavedCondition, readOnly: true);
        ButtonAction("Reload current local play", "sr5-local-play-reload", () => presenter.LoadAsync(CancellationToken.None), readOnly: true);
        if (RenderRccRecoveryEntry()) return;
        if (screen.Pending is not null)
        {
            if (screen.InitiativeReview is { } review)
                body.Add(NativeTheme.Body(Sr5LocalPlayDisplayText.InitiativeReview(review.Mode, review.Base, review.Dice, review.Score, review.PreviousScore)
                    + Text("Confirm replaces initiative with this saved result. No Edge, ammunition or karma is spent.")));
            else if (SavedInitiativeText(screen.Pending.Request().Events.Single()) is { } saved)
                body.Add(NativeTheme.Body(saved));
            ButtonAction("Recover original local result", "sr5-local-play-recover", () => presenter.RecoverAsync(CancellationToken.None), readOnly: true);
            if (screen.MayResumeOriginal)
                ButtonAction("Send saved original request", "sr5-local-play-resume", async () =>
                {
                    var consequence = screen.Pending.Request().Events.Any(e => e.EventType == "ammunition-capabilities-adopt/v1")
                        ? Text(AmmunitionUpgradeReason11209) + " "
                        : screen.Pending.Request().Events.Any(e => e.EventType == SessionPlayEventTypes.InitiativeEnd)
                        ? Text(Sr5LocalPlayActions.InitiativeEndConsequence) + " "
                        : screen.Pending.Request().Events.Any(e => e.EventType == SessionPlayEventTypes.InitiativeCapabilitiesAdopt)
                        ? Text(Sr5LocalPlayActions.InitiativeUpgradeConsequence) + " "
                        : screen.Pending.Request().Events.Any(e => (e.EventType is SessionPlayEventTypes.MagicCapabilitiesAdopt or SessionPlayEventTypes.IndirectCastingAdopt))
                            ? Text(Sr5LocalPlayActions.MagicUpgradeConsequence) + " " : "";
                    if (await confirm(Text("Send original request"), consequence + Text("Send the exact saved request with its original operation ID?")))
                        await presenter.ResumeOriginalAsync(CancellationToken.None);
                });
            body.Add(NativeTheme.Body(Text("Other actions remain locked until the original request is resolved. No automatic retry or remote acknowledgement is implied."), NativeTheme.Muted));
            return;
        }
        if (screen.Frame is not { } frame || !presenter.IsCurrent(frame)) return;
        if (screen.AmmunitionUpgradeReview11209 is { } ammunitionUpgradeReview)
        {
            RenderAmmunitionUpgradeReview11209(presenter, frame, ammunitionUpgradeReview);
            return;
        }
        if (screen.AmmunitionReview5706 is { } ammunitionReview)
        {
            RenderAmmunitionReview5706(presenter, frame, ammunitionReview);
            return;
        }
        if (currentOverview)
        {
            var allActions = QuickButton(PlayText(_showAllPlayActions ? "Show compact Play" : "Show all Play actions"),
                "sr5-local-play-all-actions");
            long actionGeneration = _renderGeneration;
            allActions.Clicked += (_, _) =>
            {
                if (!_visible || _working || presenter.IsBusy || _quickRoll.IsBusy || _quickExplanationBusy
                    || actionGeneration != _renderGeneration || !ReferenceEquals(_presenter, presenter)
                    || !presenter.IsCurrent(frame) || Capture() != frame.Context) return;
                _showAllPlayActions = !_showAllPlayActions;
                Render();
            };
            body.Add(allActions);
            if (!_showAllPlayActions) return;
        }
        body.Add(NativeTheme.Eyebrow(Text("Current run overlay")));
        foreach (var tracker in frame.Snapshot.Trackers)
            body.Add(NativeTheme.Body(TrackerText(tracker, frame.Snapshot.Play?.Condition5412?.Current)));
        if (frame.Snapshot.Play is { } play)
        {
            var d = play.Derived;
            RenderDrugDosePlaySupport(play);
            body.Add(NativeTheme.Body(Sr5LocalPlayDisplayText.Initiative(play.InitiativeMode ?? CharacterInitiativeMode.Physical, play.InitiativeScore, d.DefensePool)));
            var resistance = NativeTheme.Body(ArmorResistanceText(frame.Context));
            _armorResistanceLabel = resistance;
            resistance.AutomationId = "sr5-local-play-armor-resistance";
            body.Add(resistance);
            RenderArmorResistanceRead(presenter, frame);
            RenderAiCondition10904(presenter, frame);
            RenderCondition5412(presenter, frame);
            bool canAct5412 = play.Condition5412 is null || play.Condition5412.Current.Health == SessionPlayCrashHealth.Conscious;
            bool canEditDamage5412 = play.Condition5412 is null || (play.Condition5412.Current.Overflow == 0
                && play.Condition5412.Current.Health != SessionPlayCrashHealth.Dead);
            if (canAct5412) RenderInitiative(presenter, frame);
            foreach (var skill in d.Skills)
            {
                body.Add(NativeTheme.Body(Sr5LocalPlayDisplayText.SkillPool(skill, d.UnavailableReason)));
                if (skill.UnavailableReason is { } reason)
                    body.Add(NativeTheme.Body(Text(reason), NativeTheme.Muted));
                if (d.UnavailableReason is null && skill.DicePool is not null && skill.UnavailableReason is null)
                    foreach (var specialization in skill.Specializations)
                        body.Add(NativeTheme.Body($"{skill.Name} · {specialization.Name}: {specialization.DicePool} ({Text("when specialization applies")})"));
            }
            if (d.SpiritFocusTests is { Count: > 0 } spiritFoci)
            {
                var heading = NativeTheme.Eyebrow(Text("Spirit focus tests"));
                heading.AutomationId = "sr5-local-play-spirit-focus";
                body.Add(heading);
                foreach (var focus in spiritFoci)
                {
                    string summary = focus is { UnpenalizedDicePool: not null, DicePool: int pool, UnavailableReason: null }
                        ? Format("{0} · {1}: {2} dice (Force {3} focus)", focus.Skill, focus.SpiritType, pool, focus.Force)
                        : Format("{0} · {1}: pool unavailable (Force {2} focus)", focus.Skill, focus.SpiritType, focus.Force);
                    var label = NativeTheme.Body(summary);
                    label.AutomationId = $"sr5-local-play-spirit-focus-{focus.GearId:N}";
                    body.Add(label);
                }
            }
            foreach (var weapon in play.Weapons)
                body.Add(NativeTheme.Body(Sr5LocalPlayDisplayText.Loaded(weapon.DisplayName, weapon.AmmoRemaining)));
            foreach (var weapon in play.Ammunition?.Weapons ?? [])
                if (weapon.Configuration is not null)
                    body.Add(NativeTheme.Body($"{weapon.DisplayName} · {AmmunitionConfigurationText(weapon)} · "
                        + string.Join(" / ", weapon.Feeds.Select(feed => Sr5LocalPlayDisplayText.Feed(feed.Id, feed.Capacity))), NativeTheme.Muted));
            foreach (var action in frame.Actions.Where(a => a.EventType != SessionPlayEventTypes.InitiativeRoll
                && !workingActions.Any(shown => shown.Id == a.Id)
                && (canAct5412 || a.EventType is SessionEventTypes.ResourceSpend or SessionEventTypes.ResourceRestore or SessionPlayEventTypes.InitiativeEnd
                    || (canEditDamage5412 && a.EventType is SessionEventTypes.TrackerIncrement or SessionEventTypes.TrackerDecrement))))
                RenderLocalPlayAction(presenter, frame, action);
            if (canAct5412)
            {
                RenderMelee(presenter, frame);
                RenderAmmunition(presenter, frame);
                RenderSustaining5262(presenter, frame);
                RenderCasting5296(presenter, frame);
            if (play.Threading is { } threading)
            {
                if (!ReferenceEquals(_threadingFrame, frame)) { _threadingFrame = frame; _threadingInput = new(); }
                int physical = frame.Snapshot.Trackers.Single(t => t.Definition.TrackerId == "physical").CurrentValue;
                int stun = frame.Snapshot.Trackers.Single(t => t.Definition.TrackerId == "stun").CurrentValue;
                var condition = d.Condition is { } rules
                    ? new SessionPlayThreadingCondition(physical, stun, rules.WithDamage(physical, stun)) : null;
                bool ordinary = condition is not null && physical < condition.Rules.PhysicalMaximum
                    && stun < condition.Rules.StunMaximum && play.MechanicalEffects?.Instances.Any(e => e.Active) != true;
                long generation = _renderGeneration;
                bool Current() => generation == _renderGeneration && Capture() == frame.Context && presenter.IsCurrent(frame);
                body.Add(new Sr5ComplexFormThreadingControls(ordinary ? threading : threading with {
                    Choices = [], Blockers = ["Current condition or sustained effects do not support threading."] }, _threadingInput, Current,
                    async (choice, values, declared) => {
                        if (!Current()) return null;
                        await presenter.PreviewThreadingAsync(frame, choice, values[0], values[1], values[2], values[3], values[4], declared, CancellationToken.None);
                        return Current() ? presenter.Screen.ThreadingReview : null;
                    }, async review => {
                        if (!Current()) return;
                        var blocker = await coordinator.RunLocalPlayMutationAsync(frame.Context, Current,
                            () => presenter.ConfirmThreadingAsync(frame, review, true, CancellationToken.None), CancellationToken.None);
                        if (blocker is not null) { _notice = blocker; _noticeAppearance = _appearance; }
                        if (_visible) Render();
                    }, () => presenter.CancelThreadingReview(frame), () => presenter.Screen.Message, condition, coordinator.QuickDiceSession));
            }
            else if (d.ComplexForms is { Count: > 0 })
                body.Add(NativeTheme.Body(Text("Threading is unavailable in this saved Play history or its current source authority. Review any offered Play capabilities, or reload the saved runner. No threading result is recorded."), NativeTheme.Muted));
            RenderDroneAttackLoadout(presenter, frame);
            }
            RenderElemental5369(presenter, frame);
            body.Add(NativeTheme.Eyebrow(Text("Private notes and annotations")));
            body.Add(NativeTheme.Body(Text("Effect labels are annotations only. They do not change pools, rules or source authority."), NativeTheme.Muted));
            var inputGeneration = _renderGeneration;
            var note = new Entry { Text = _note, Placeholder = Text("Private note"), MaxLength = 2048, AutomationId = "sr5-local-play-note" };
            note.TextChanged += (_, e) => { if (inputGeneration == _renderGeneration && presenter.IsCurrent(frame)) _note = e.NewTextValue ?? ""; };
            body.Add(note);
            ButtonAction("Append private note", "sr5-local-play-note-save", () => presenter.AddTextAsync(frame, _note, false, CancellationToken.None));
            var annotation = new Entry { Text = _annotation, Placeholder = Text("Annotation label"), MaxLength = 256, AutomationId = "sr5-local-play-annotation" };
            annotation.TextChanged += (_, e) => { if (inputGeneration == _renderGeneration && presenter.IsCurrent(frame)) _annotation = e.NewTextValue ?? ""; };
            body.Add(annotation);
            ButtonAction("Add annotation only", "sr5-local-play-annotation-save", () => presenter.AddTextAsync(frame, _annotation, true, CancellationToken.None));
            foreach (var effect in frame.Snapshot.ActiveEffects.Where(e => e.IsActive)) body.Add(NativeTheme.Body("Annotation: " + effect.Label));
            foreach (var text in frame.Snapshot.Notes) body.Add(NativeTheme.Body(text));
            body.Add(NativeTheme.Eyebrow(Text("Local history")));
            foreach (var item in play.History.Reverse().Take(40))
                body.Add(NativeTheme.Body($"{item.Sequence} · {(play.Threading?.History.SingleOrDefault(t => t.EventId == item.EventId) is { } thread ? Sr5LocalPlayPresenter.ThreadingSummary(thread) : CastingHistory5296(item, play.Casting) ?? MechanicalHistory5262(item, play.MechanicalEffects) ?? HistoryLabel(item, play.History))} · {item.CreatedAtUtc:g}"));
            body.Add(NativeTheme.Body(Text("Play records changes on this device. Use After Run to review and save ammunition and wounds to the character before returning it to Windows."), NativeTheme.Muted));
            if (play.Diagnostics.Count > 0) body.Add(NativeTheme.Body(Text("Some capabilities lack source authority and are unavailable for this runner."), NativeTheme.Muted));
        }
    }
    private void RenderLocalPlayAction(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame, Sr5LocalPlayAction action)
    {
        var actionLabel = LocalActionText(action, frame);
        ButtonAction(action.EventType == SessionPlayEventTypes.WeaponFire ? Format("Review {0}", actionLabel) : actionLabel,
            "sr5-local-play-" + action.Id, async () =>
        {
            if (!presenter.IsCurrent(frame)) return;
            if (action.EventType == SessionPlayEventTypes.WeaponFire)
            {
                await presenter.PreviewAmmunitionFire5706Async(frame, action, CancellationToken.None);
                return;
            }
            await ConfirmLocalActionAsync(presenter, frame, action);
        });
    }

    private void RenderInitiative(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame)
    {
        if (frame.InitiativeUpgrade is { } offer)
        {
            body.Add(NativeTheme.Body(Text("This history still uses its original physical-only initiative capabilities. Available for future rolls: ")
                + string.Join(", ", offer.Modes.Where(m => m.IsAvailable).Select(m => Sr5LocalPlayDisplayText.Mode(m.Mode)))));
            body.Add(NativeTheme.Body(Text(Sr5LocalPlayActions.InitiativeUpgradeConsequence), NativeTheme.Muted));
            ButtonAction("Review new initiative modes", "sr5-local-play-initiative-upgrade", async () =>
            {
                if (!presenter.IsCurrent(frame)) return;
                var displayedModes = string.Join(", ", offer.Modes.Where(m => m.IsAvailable).Select(m => Sr5LocalPlayDisplayText.Mode(m.Mode)));
                if (await confirm(Text("Enable initiative modes"), displayedModes + ". " + Text(Sr5LocalPlayActions.InitiativeUpgradeConsequence))
                    && presenter.IsCurrent(frame))
                    await presenter.AdoptInitiativeModesAsync(frame, true, CancellationToken.None);
            });
        }
        var modes = CharacterInitiativeModes.From(frame.Snapshot.Play!.Derived);
        var choices = frame.Actions.Where(a => a.EventType == SessionPlayEventTypes.InitiativeRoll).ToArray();
        body.Add(NativeTheme.Eyebrow(Text("Initiative mode")));
        foreach (var mode in modes.Where(m => !m.IsAvailable))
            body.Add(NativeTheme.Body(Sr5LocalPlayDisplayText.Mode(mode.Mode) + ": "
                + string.Join(" ", mode.Prerequisites.Where(p => !p.Satisfied).Select(p => p.Description))
                + (mode.Prerequisites.All(p => p.Satisfied) ? Text("Source initiative values are unavailable.") : ""), NativeTheme.Muted));
        if (choices.Length == 0) return;
        var picker = new Picker { Title = Text("Applicable initiative mode"), AutomationId = "sr5-local-play-initiative-mode" };
        foreach (var choice in choices) picker.Items.Add(LocalActionText(choice, frame));
        _initiativeMode ??= frame.Snapshot.Play.InitiativeMode ?? CharacterInitiativeMode.Physical;
        picker.SelectedIndex = Array.FindIndex(choices, c => c.Payload["mode"].StringValue == _initiativeMode.ToString());
        var detail = NativeTheme.Body("");
        void Describe()
        {
            if (picker.SelectedIndex < 0)
            { detail.Text = Text("The previously chosen mode is unavailable. Choose an applicable mode explicitly."); return; }
            var option = modes.Single(m => m.Mode.ToString() == choices[picker.SelectedIndex].Payload["mode"].StringValue);
            detail.Text = Sr5LocalPlayDisplayText.InitiativeOption(option.Mode, option.Value, option.Dice)
                + string.Join(" ", option.Prerequisites.Select(p => p.Description)) + " "
                + Text("Use this roll when already acting in that mode. It does not enter VR or astrally project.");
        }
        var generation = _renderGeneration;
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (generation != _renderGeneration || !presenter.IsCurrent(frame) || picker.SelectedIndex < 0) return;
            if (!CharacterInitiativeModes.TryParse(choices[picker.SelectedIndex].Payload["mode"].StringValue, out var mode)) return;
            _initiativeMode = mode; Describe();
        };
        Describe(); body.Add(picker); body.Add(detail);
        ButtonAction("Roll once and review saved initiative", "sr5-local-play-initiative-roll", async () =>
        {
            if (!presenter.IsCurrent(frame) || picker.SelectedIndex < 0) return;
            await presenter.ApplyAsync(frame, choices[picker.SelectedIndex], true, CancellationToken.None);
        });
    }

    private void RenderAmmunition(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame)
    {
        body.Add(NativeTheme.Eyebrow(Text("Ammunition custody")));
        if (frame.AmmunitionUpgrade11207 is not null)
        {
            body.Add(NativeTheme.Body(Text(AmmunitionUpgradeReason11209), NativeTheme.Muted));
            ButtonAction("Review ammunition adoption", "sr5-local-play-ammo-adoption-review", () =>
            {
                presenter.ReviewAmmunitionUpgrade11209(frame);
                return Task.CompletedTask;
            });
            return;
        }
        if (frame.Snapshot.Play?.Ammunition is { } ammo)
            foreach (var item in ammo.Inventory)
                body.Add(NativeTheme.Body(Sr5LocalPlayDisplayText.Inventory($"{item.DisplayName} [{item.GearId.ToString("N")[..8]}]", item.AvailableRounds, item.TotalRounds)));
        var choices = Sr5LocalPlayAmmoChoice.Project(frame.Snapshot);
        if (choices.Count == 0)
            body.Add(NativeTheme.Body(Text("No legal transfer is available. Reload needs compatible equipped inventory and free capacity; unload needs loaded rounds."), NativeTheme.Muted));
        else
        {
            var picker = new Picker { Title = Text("Weapon, ammunition and transfer"), AutomationId = "sr5-local-play-ammo-choice" };
            foreach (var choice in choices) picker.Items.Add(AmmunitionChoiceText(choice, frame));
            int initial = choices.ToList().FindIndex(c => c.Id == _ammoChoiceId);
            picker.SelectedIndex = initial >= 0 ? initial : 0;
            _ammoChoiceId = choices[picker.SelectedIndex].Id;
            var quantity = new Entry { Text = _ammoQuantity, Keyboard = Keyboard.Numeric, MaxLength = 10,
                Placeholder = Text("Rounds"), AutomationId = "sr5-local-play-ammo-rounds" };
            var limit = NativeTheme.Body(Format("Choose 1–{0} rounds.", choices[picker.SelectedIndex].MaximumRounds));
            var generation = _renderGeneration;
            picker.SelectedIndexChanged += (_, _) =>
            {
                if (generation != _renderGeneration || !presenter.IsCurrent(frame) || picker.SelectedIndex < 0) return;
                _ammoChoiceId = choices[picker.SelectedIndex].Id;
                limit.Text = Format("Choose 1–{0} rounds.", choices[picker.SelectedIndex].MaximumRounds);
            };
            quantity.TextChanged += (_, e) => { if (generation == _renderGeneration && presenter.IsCurrent(frame)) _ammoQuantity = e.NewTextValue ?? ""; };
            body.Add(picker); body.Add(quantity); body.Add(limit);
            ButtonAction("Review ammunition transfer", "sr5-local-play-ammo-review", async () =>
            {
                if (!presenter.IsCurrent(frame) || picker.SelectedIndex < 0) return;
                var choice = choices[picker.SelectedIndex];
                if (!int.TryParse(quantity.Text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int rounds)
                    || rounds < 1 || rounds > choice.MaximumRounds)
                { _notice = Format("Enter a whole number from 1 to {0}.", choice.MaximumRounds); return; }
                await presenter.PreviewAmmunitionTransfer5706Async(frame, choice, rounds, CancellationToken.None);
            });
        }
        foreach (var diagnostic in frame.Snapshot.Play?.Diagnostics.Where(d => d.Capability == "ammo-reload") ?? [])
            body.Add(NativeTheme.Body(Text(diagnostic.Code == "ammunition-local-custody"
                ? "Ammunition actions change this run's loaded and reserve quantities. Confirm After Run settlement to save those exact quantities to the character before export or return sync. Attack tests do not spend ammunition; record each shot once using its separate ammunition action. No damage or ammunition effects are applied."
                : diagnostic.Message), NativeTheme.Muted));
    }

    private string ArmorResistanceText(Sr5LocalPlayContext context)
        => _armorResistanceContext == context && _armorResistanceDisplay is { } armor
            ? Sr5LocalPlayDisplayText.Armor(armor.ArmorRating, armor.DamageResistancePoolBeforeAP)
            : _armorResistanceLoadingContext == context
                ? Text("Loading armor and damage resistance…")
                : _armorResistanceContext == context
                    ? Text("Armor and damage resistance unavailable")
                    : Text("Armor and damage resistance have not been loaded.");

    private void CancelArmorResistanceRead()
    {
        var pending = _armorResistanceLifetime;
        _armorResistanceLifetime = null;
        _armorResistanceLoadingContext = null;
        pending?.Cancel(); // The owning handler disposes its source after the read finishes.
    }

    private void RenderArmorResistanceRead(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame)
    {
        var button = NativeTheme.SecondaryButton(Text("Show armor and damage resistance"));
        button.AutomationId = "sr5-local-play-armor-load";
        button.IsEnabled = _armorResistanceLoadingContext != frame.Context;
        var appearance = _appearance;
        var generation = _renderGeneration;
        button.Clicked += async (_, _) =>
        {
            if (_working || presenter.IsBusy || !_visible || _appearance != appearance
                || _renderGeneration != generation || !ReferenceEquals(_presenter, presenter)
                || !presenter.IsCurrent(frame) || _armorResistanceLifetime is not null) return;
            using var lifetime = new CancellationTokenSource();
            _armorResistanceLifetime = lifetime;
            bool Current() => !lifetime.IsCancellationRequested && _visible && _appearance == appearance
                && ReferenceEquals(_armorResistanceLifetime, lifetime)
                && ReferenceEquals(_presenter, presenter) && presenter.IsCurrent(frame);
            try
            {
                _armorResistanceLoadingContext = frame.Context;
                _armorResistanceContext = null;
                _armorResistanceDisplay = null;
                button.IsEnabled = false;
                if (_armorResistanceLabel is { } label) label.Text = ArmorResistanceText(frame.Context);
                var display = await coordinator.ReadLocalPlayArmorResistanceDisplayAsync(frame.Context, lifetime.Token);
                if (Current())
                {
                    _armorResistanceDisplay = display;
                    _armorResistanceContext = frame.Context;
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                if (Current()) _armorResistanceContext = frame.Context;
            }
            finally
            {
                bool current = Current();
                if (ReferenceEquals(_armorResistanceLifetime, lifetime))
                {
                    _armorResistanceLifetime = null;
                    _armorResistanceLoadingContext = null;
                }
                if (current)
                {
                    _armorResistanceLoadingContext = null;
                    if (_armorResistanceLabel is { } currentLabel) currentLabel.Text = ArmorResistanceText(frame.Context);
                    // A later render owns its own button; never reactivate a retired one.
                    if (_renderGeneration == generation) button.IsEnabled = true;
                }
            }
        };
        body.Add(button);
    }

    private void ButtonAction(string label, string id, Func<Task> action, bool readOnly = false,
        Func<bool>? validateInputs = null)
    {
        var button = NativeTheme.SecondaryButton(PlayText(label));
        button.AutomationId = id;
        button.IsEnabled = readOnly || _recoveryBlock is null;
        var appearance = _appearance;
        var generation = _renderGeneration;
        var owner = _admission;
        button.Clicked += async (_, _) =>
        {
            if (_working || generation != _renderGeneration || !_visible || _appearance != appearance || _admission != owner || Capture() is null) return;
            if (validateInputs is not null && !validateInputs()) return;
            await RunPanelActionAsync(action, readOnly);
        };
        body.Add(button);
    }

    private async Task RunPanelActionAsync(Func<Task> action, bool readOnly = false)
    {
        if (_working || !_visible || Capture() is null) return;
        var appearance = _appearance;
        var owner = _admission;
        var contextBefore = Capture();
        var presenter = _presenter;
        var previousAck = presenter?.Screen.CommittedActionSnapshot;
        CancelArmorResistanceRead();
        _working = true;
        invalidateSavedDamage?.Invoke();
        // Disable retired retained controls as well as showing progress on the live panel.
        foreach (var item in body.Children.OfType<Button>()) item.IsEnabled = false;
        Render();
        try
        {
            _noticeAppearance = appearance;
            _notice = null;
            // Invalidating the view does not release an in-flight injury read's
            // credential lease. Drain it before creating an intent, including
            // the first write after recovery. Never retry a dispatched request.
            var token = _appearanceLifetime?.Token ?? CancellationToken.None;
            if (waitForSavedDamageRead is not null)
                await waitForSavedDamageRead(token);
            bool Current() => !token.IsCancellationRequested && _visible && _appearance == appearance
                && _admission == owner && ReferenceEquals(_presenter, presenter)
                && contextBefore is not null && Capture() == contextBefore;
            if (contextBefore is null || !Current()) return;
            if (readOnly)
                await action();
            else
            {
                var blocker = await coordinator.RunLocalPlayMutationAsync(contextBefore, Current,
                    action, CancellationToken.None);
                if (blocker is not null) _notice = blocker;
            }
            // Acknowledgement intentionally retires command authority. Keep its
            // verified values visible, then use the ordinary read-only Core load
            // once. Pending/uncertain writes and paths that already loaded a new
            // frame never enter here. _working coalesces retained/manual clicks.
            if (_visible && _appearance == appearance && _admission == owner
                && ReferenceEquals(_presenter, presenter) && Capture() == contextBefore
                && presenter?.Screen is { Frame: null, Pending: null, CommittedActionSnapshot: { } acknowledged }
                && !ReferenceEquals(previousAck, acknowledged))
            {
                _acceptedAction = acknowledged;
                _acceptedActionContext = contextBefore;
                using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
                    _appearanceLifetime?.Token ?? CancellationToken.None);
                _nextActionsLifetime = lifetime;
                try
                {
                    Render();
                    await presenter.LoadAsync(lifetime.Token);
                }
                finally
                {
                    if (ReferenceEquals(_nextActionsLifetime, lifetime)) _nextActionsLifetime = null;
                }
            }
            if (_visible && _appearance == appearance) await RefreshRecoveryBlockAsync(CancellationToken.None);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or OperationCanceledException)
        { _notice = RunnerSessionCoordinator.LocalPlayRecoveryUnknownBlock; }
        finally
        {
            _working = false;
            if (_visible) Render();
        }
    }

    internal static string TrackerText(TrackerSnapshot tracker, SessionPlayConditionState5412? condition)
    {
        var definition = tracker.Definition;
        // Core tracks ordinary Physical damage separately from overflow. Only use
        // the split when the condition and tracker agree in this same snapshot.
        if (definition.TrackerId == "physical"
            && condition is { PhysicalMaximum: > 0, OverflowLimit: > 0, Physical: >= 0, Overflow: >= 0 }
            && tracker.CurrentValue == condition.Physical && definition.MaximumValue == condition.PhysicalMaximum
            && condition.Physical <= condition.PhysicalMaximum && condition.Overflow <= condition.OverflowLimit)
            return Format("{0}: {1}/{2} · Overflow {3}/{4}", Text("Physical damage"),
                condition.Physical, condition.PhysicalMaximum, condition.Overflow, condition.OverflowLimit);

        return Sr5LocalPlayDisplayText.Tracker(definition.TrackerId, definition.Label,
            tracker.CurrentValue, definition.MaximumValue);
    }

    private void RenderAcceptedAction(SessionOverlaySnapshot committed)
    {
        body.Add(NativeTheme.Eyebrow(Text("Table action saved")));
        foreach (var tracker in committed.Trackers)
        {
            var accepted = NativeTheme.Body(TrackerText(tracker, committed.Play?.Condition5412?.Current));
            accepted.AutomationId = "sr5-local-play-accepted-" + tracker.Definition.TrackerId;
            body.Add(accepted);
        }
    }

    private async Task RefreshRecoveryBlockAsync(CancellationToken token)
    {
        var context = Capture();
        if (context is null) { _recoveryBlock = null; return; }
        string? blocker;
        try { blocker = await coordinator.ReadLocalPlayRecoveryBlockAsync(context, token); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        { blocker = RunnerSessionCoordinator.LocalPlayRecoveryUnknownBlock; }
        if (Capture() == context) _recoveryBlock = blocker;
    }
    private static string HistoryLabel(SessionEventEnvelope item, IReadOnlyList<SessionEventEnvelope> history)
    {
        if (item.EventType is not (SessionPlayEventTypes.InitiativeRoll or SessionPlayEventTypes.InitiativePass))
            return HistoryLabel(item.EventType);
        var roll = item.EventType == SessionPlayEventTypes.InitiativeRoll ? item
            : history.LastOrDefault(e => e.Sequence <= item.Sequence && e.EventType == SessionPlayEventTypes.InitiativeRoll);
        string? name = null;
        if (roll is not null && roll.Payload.TryGetValue("mode", out var saved)) name = saved.StringValue;
        string mode = name is null ? Sr5LocalPlayDisplayText.Mode(CharacterInitiativeMode.Physical)
            : CharacterInitiativeModes.TryParse(name, out var parsed) ? Sr5LocalPlayDisplayText.Mode(parsed) : Text("Unavailable mode");
        return Format(item.EventType == SessionPlayEventTypes.InitiativeRoll ? "{0} initiative rolled" : "{0} initiative pass", mode);
    }

    private static string HistoryLabel(string type) => Text(type switch
    {
        SessionPlayEventTypes.InitiativeCapabilitiesAdopt => "Initiative modes enabled for future rolls",
        SessionPlayEventTypes.InitiativeEnd => "Turn tracking ended after GM confirmation",
        "resource.spend" => "Edge spent", "resource.restore" => "Edge restored",
        "tracker.increment" => "Damage added", "tracker.decrement" => "Damage removed",
        "initiative.roll" => "Physical initiative rolled", "initiative.pass" => "Initiative pass",
        "weapon.fire" => "Weapon fired", "weapon.reload" => "Ammunition loaded/replaced", "weapon.unload" => "Ammunition returned to inventory", "effect.applied" => "Annotation added",
        "effect.removed" => "Annotation removed", "note.added" => "Private note added", _ => "Local event"
    });
}
