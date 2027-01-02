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
    Func<Task<bool>>? readOpeningSavedDamage = null, Action? invalidateSavedDamage = null,
    Action? renderOpeningBack = null)
{
    private Chummer.Application.Characters.CharacterArmorResistanceDisplay? _armorResistanceDisplay;
    private Sr5LocalPlayContext? _armorResistanceContext;
    private Sr5LocalPlayContext? _armorResistanceLoadingContext;
    private Label? _armorResistanceLabel;
    private CancellationTokenSource? _armorResistanceLifetime;
    private CancellationTokenSource? _appearanceLifetime;
    private TaskCompletionSource? _appearanceFinished;
    private TaskCompletionSource? _armorReadFinished;
    private CancellationTokenSource? _panelReadLifetime;
    private bool _renderAfterRead;
    private AndroidAccountLinkSnapshot? _openingAccount;
    private RunnerSessionCoordinator.LocalPlayOpeningView? _waitingView;
    private long _appearance;
    private long _renderGeneration;
    private string? _notice;
    private long _noticeAppearance;
    private string? _recoveryBlock;
    private bool _recoveryReady;
    private bool _visible;
    private bool _working;
    private bool _openingPlay;
    private Label? _openingStatusLabel;
    private ActivityIndicator? _openingProgressIndicator;
    private long _openingProgressVersion;
    private Task _openingEarlyEdgeReview = Task.CompletedTask;
    private Task _equipmentRead = Task.CompletedTask;
    private CancellationTokenSource? _equipmentLifetime;
    private CancellationTokenSource? _ammunitionPreviewLifetime;
    private string? _actionProgress;
    private TaskCompletionSource? _panelActionFinished;
    private Sr5LocalPlayContext? _openingSavedDamageContext;
    private CancellationTokenSource? _nextActionsLifetime;
    private SessionOverlaySnapshot? _acceptedAction;
    private Sr5LocalPlayContext? _acceptedActionContext;
    private AndroidAccountLinkSnapshot? _acceptedActionAccount;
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

    internal bool IsOpening(long admission) => _openingPlay && _visible && _appearance == admission
        && _appearanceLifetime is { IsCancellationRequested: false };

    private bool HasAuxiliaryRead => _armorReadFinished is not null || _quickReadFinished is not null;

    internal bool CanRefreshSavedDamage => _visible && !_openingPlay && !_working && !_initialEdgeOpening && !HasAuxiliaryRead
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
            && _openingAccount is { } account
            // Before the drain joins, this is only progress ownership. A fresh
            // exact owner capture is still required before admitting any work.
            && (_admission is { } admitted
                ? coordinator.IsLocalPlayOpeningViewCurrent(admitted, account)
                : _waitingView is { } waiting && coordinator.CaptureLocalPlayOpeningView(account) == waiting);
    public async Task<bool> AppearAsync(CancellationToken ct, Action<Sr5LocalPlayLoadStage>? stageChanged = null, bool openAllActions = false, bool reviewInitialEdge = false, bool offerEarlyEdgeReview = true)
    {
        CancelNextActionsRead();
        _showAllPlayActions = openAllActions;
        _acceptedAction = null; _acceptedActionContext = null; _acceptedActionAccount = null;
        CancelAppearance();
        _openingSavedDamageContext = null;
        invalidateSavedDamage?.Invoke();
        ClearEarlyEdgeReview();
        CancelArmorResistanceRead();
        ClearOpeningEquipment();
        Chummer.Presentation.IPlayEquipmentDisplay? openingEquipment = null;
        var previousOpening = _appearanceFinished?.Task ?? Task.CompletedTask;
        var finished = _appearanceFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            // Setup can fail synchronously (for example while capturing the account).
            // Publish only inside the owning operation's cleanup guard.
            _appearanceLifetime = lifetime;
            _openingPlay = true;
            _openingAccount = coordinator.Account;
            // Bind the initiating selection before awaiting an older reader. Even
            // under the same account a later selection needs its own opening.
            _waitingView = coordinator.CaptureLocalPlayOpeningView(_openingAccount);
            ct = lifetime.Token;
            _armorResistanceDisplay = null; _armorResistanceContext = null;
            _armorResistanceLoadingContext = null; _armorResistanceLabel = null;
            _meleeWeapon = null; _meleeReview = null;
            ClearDroneAttack();
            var previous = _admission;
            _appearance = checked(_appearance + 1);
            ClearQuickObservation();
            _quickNotice = null;
            _manageQuickFavorites = false;
            _castingResultForm = null;
            _conditionReceiptForm5412 = null;
            _visible = true;
            _admission = null;
            _renderAfterRead = false;
            _presenter = null;
            _recoveryReady = false;
            _renderGeneration = checked(_renderGeneration + 1);
            // Retain the page's elapsed-feedback objects, when supplied. A direct
            // panel appearance still replaces retired controls before any await.
            _openingStatusLabel = body.Children.OfType<Label>()
                .FirstOrDefault(x => x.AutomationId == "sr5-table-opening-status")
                ?? NativeTheme.Body(Text("Checking saved actions…"), NativeTheme.Muted);
            _openingStatusLabel.AutomationId ??= "sr5-local-play-progress";
            _openingProgressIndicator = body.Children.OfType<ActivityIndicator>()
                .FirstOrDefault(x => x.AutomationId == "sr5-table-opening-progress")
                ?? new ActivityIndicator { IsRunning = true };
            _initialEdgeReview = null;
            _initialEdgeContext = null;
            Sr5LocalPlayPresenter? presenter = null;
            long appearance = _appearance;
            long renderGeneration = _renderGeneration;
            bool OwnsOpening() => !ct.IsCancellationRequested && _visible && _openingPlay
                && _appearance == appearance && _renderGeneration == renderGeneration
                && ReferenceEquals(_appearanceLifetime, lifetime)
                && ReferenceEquals(_presenter, presenter) && IsOpeningViewCurrent();
            void ReportStage(Sr5LocalPlayLoadStage stage)
            {
                long version = Interlocked.Increment(ref _openingProgressVersion);
                void Publish()
                {
                    // View-only: never Capture or Screen while Core owns its lease.
                    if (version != Volatile.Read(ref _openingProgressVersion) || !OwnsOpening()) return;
                    if (_openingStatusLabel is { } status) status.Text = Text(stage switch
                    {
                        Sr5LocalPlayLoadStage.PendingRequests => "Checking saved actions…",
                        Sr5LocalPlayLoadStage.RuntimeRefresh => "Loading saved runner…",
                        Sr5LocalPlayLoadStage.Projection => "Reading runner rules…",
                        Sr5LocalPlayLoadStage.RuntimeValidation => "Checking runner readiness…",
                        _ => "Preparing runner actions…"
                    });
                    stageChanged?.Invoke(stage);
                }
                if (body.Dispatcher.IsDispatchRequired) body.Dispatcher.Dispatch(Publish);
                else Publish();
            }
            Render();
            ReportStage(Sr5LocalPlayLoadStage.PendingRequests);
            // The dispatched opening callback can still own recovery or a nested
            // saved-damage read after cancellation. Join it before reentry drains
            // those reads or returns for a changed owner.
            try { await _openingEarlyEdgeReview; }
            catch (OperationCanceledException) { }
            if (_panelActionFinished is { } previousAction) await previousAction.Task;
            ct.ThrowIfCancellationRequested();
            if (!OwnsOpening()) return false;
            // Cancellation is not a join. An older appearance's optional read
            // must release its lease before this presenter can load or mutate.
            try { await _equipmentRead; }
            catch (OperationCanceledException) { }
            if (_armorReadFinished is { } armorRead) await armorRead.Task;
            if (_quickReadFinished is { } quickRead) await quickRead.Task;
            ct.ThrowIfCancellationRequested();
            if (!OwnsOpening()) return false;
            // The previous appearance's canceled injury observation may still
            // own the credential lease. Keep auxiliary refresh suspended while
            // it drains; await only that read, never retry a command or relax
            // owner admission. The current appearance still owns cancellation.
            if (waitForSavedDamageRead is not null)
                await waitForSavedDamageRead(ct);
            // A canceled opening may still be inside a noncooperative projection.
            // Joining its callback alone does not join that producer.
            await previousOpening;
            ct.ThrowIfCancellationRequested();
            if (!OwnsOpening()) return false;
            // Even the first live capture can wait on an owner writer. Publish
            // progress first and keep that wait off the UI thread.
            var admission = await Task.Run(() => coordinator.CaptureLocalPlayContext(appearance), ct);
            ct.ThrowIfCancellationRequested();
            if (!OwnsOpening() || admission is null) return false;
            if (_waitingView != new RunnerSessionCoordinator.LocalPlayOpeningView(
                admission.Owner, admission.CharacterId, admission.Revision, admission.SelectionGeneration)) return false;
            _admission = admission;
            _waitingView = null;
            if (!OwnsOpening()) return false;
            if (previous?.Owner != admission.Owner || previous?.CharacterId != admission.CharacterId)
            {
                ClearElementalForm5369();
                _note = _annotation = "";
                _ammoChoiceId = null; _ammoQuantity = "1"; _initiativeMode = null;
                _sustainingChoice = null; _sustainingForce = _sustainingHits = "";
                _castingChoice = null; _castingForce = "";
            }
            if (!openAllActions && _recoveryBlock is null
                && _admission is { CleanSaved: true } initialContext
                && _quickFavorites.CanOpenWithInitialEdge(initialContext))
            {
                _presenter = null;
                // Keep the page's elapsed-time feedback alive during the read
                // and any fallback to full Play admission.
                ReportStage(Sr5LocalPlayLoadStage.RuntimeRefresh);
                var initialEdge = await coordinator.ReadInitialPlayEdgeAsync(initialContext, ct);
                ct.ThrowIfCancellationRequested();
                if (Capture() != initialContext) return false;
                if (initialEdge is not null)
                {
                    ReportStage(Sr5LocalPlayLoadStage.RuntimeValidation);
                    if (!await RefreshRecoveryBlockAsync(ct)) return false;
                    ct.ThrowIfCancellationRequested();
                    if (!OwnsOpening() || Capture() != initialContext) return false;
                }
                if (initialEdge is not null && _recoveryBlock is null)
                {
                    _presenter = null;
                    _initialEdgeReview = initialEdge;
                    _initialEdgeContext = initialContext;
                    _openingPlay = false;
                    Render();
                    return true;
                }
            }

            presenter = _presenter = coordinator.CreateLocalPlayPresenter(Capture);
            async Task OfferEarlyEdgeReview(Sr5LocalPlayContext context)
            {
                var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _openingEarlyEdgeReview = shown.Task;
                try
                {
                    if (!body.Dispatcher.Dispatch(async () =>
                    {
                        try
                        {
                            if (!ct.IsCancellationRequested && _visible && _appearance == appearance
                                && _renderGeneration == renderGeneration && ReferenceEquals(_appearanceLifetime, lifetime)
                                && ReferenceEquals(_presenter, presenter) && Capture() == context)
                            {
                                ReportStage(Sr5LocalPlayLoadStage.RuntimeValidation);
                                if (!await RefreshRecoveryBlockAsync(ct) || !OwnsOpening() || Capture() != context)
                                {
                                    shown.TrySetResult();
                                    return;
                                }
                                if (_recoveryBlock is null && presenter!.Screen.Pending is null)
                                    ShowEarlyEdgeReview(presenter, context, reviewInitialEdge);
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
                            if (OwnsOpening() && Capture() == context)
                                ReportStage(Sr5LocalPlayLoadStage.Projection);
                            shown.TrySetResult();
                        }
                        catch (Exception error) { shown.TrySetException(error); }
                    })) shown.TrySetCanceled();
                    // Cancellation requests departure; it does not finish the
                    // dispatched callback or release any read that it owns.
                    await shown.Task;
                }
                finally
                {
                    if (ReferenceEquals(_openingEarlyEdgeReview, shown.Task))
                        _openingEarlyEdgeReview = Task.CompletedTask;
                }
            }
            long openingEquipmentEpoch = coordinator.EquipmentWorkspaceEpoch;
            if (presenter is not null)
                openingEquipment = await coordinator.ObservePlayOpeningAsync(admission,
                    () => presenter.LoadAsync(ct, ReportStage, offerEarlyEdgeReview ? OfferEarlyEdgeReview : null), ct);
            ct.ThrowIfCancellationRequested();
            if (!OwnsOpening()) return false;
            ReportStage(Sr5LocalPlayLoadStage.RuntimeValidation);
            if (!await RefreshRecoveryBlockAsync(ct)) return false;
            ct.ThrowIfCancellationRequested();
            if (!OwnsOpening()) return false;
            if (presenter is not null && _recoveryBlock is null
                && presenter.Screen is { Pending: null, CommittedActionSnapshot: null, Frame: { } openingFrame }
                && presenter.IsCurrent(openingFrame) && Capture() == openingFrame.Context)
            {
                ReportStage(Sr5LocalPlayLoadStage.Actions);
                // Keep only this live frame's one-use display. No equipment query
                // or additional dashboard load is started during appearance.
                if (openingEquipment is not null && OwnsOpening() && !ct.IsCancellationRequested
                    && openingEquipmentEpoch == coordinator.EquipmentWorkspaceEpoch
                    && ReferenceEquals(presenter.Screen.Frame, openingFrame))
                {
                    _openingEquipment = new(openingFrame, openingEquipmentEpoch, openingEquipment);
                    openingEquipment = null;
                }
                // Projection, pending requests and recovery are validated. Make
                // their controls usable now; equipment requires an explicit tap.
            }
            ct.ThrowIfCancellationRequested();
            if (!OwnsOpening()) return false;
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
            try
            {
                openingEquipment?.Dispose();
                if (ReferenceEquals(_appearanceLifetime, lifetime))
                {
                    bool unfinished = _openingPlay;
                    if (unfinished || lifetime.IsCancellationRequested) ClearOpeningEquipment();
                    // Detach before view cleanup, which can itself raise a UI error.
                    _appearanceLifetime = null;
                    _openingPlay = false;
                    _openingAccount = null;
                    _waitingView = null;
                    _openingSavedDamageContext = null;
                    _openingStatusLabel = null;
                    _openingProgressIndicator = null;
                    if (unfinished || ct.IsCancellationRequested) invalidateSavedDamage?.Invoke();
                    ClearEarlyEdgeReview();
                }
            }
            finally
            {
                // Keep the chain even if this waiter was canceled before it
                // reached the join above. A third appearance must still wait
                // for the original producer, not just its canceled successor.
                await previousOpening;
                if (ReferenceEquals(_appearanceFinished, finished)) _appearanceFinished = null;
                finished.TrySetResult();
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
        _waitingView = null;
        _recoveryReady = false;
        _equipmentLifetime?.Cancel();
        _ammunitionPreviewLifetime?.Cancel();
        _panelReadLifetime?.Cancel();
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
        _acceptedAction = null; _acceptedActionContext = null; _acceptedActionAccount = null;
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
        // The canceled appearance clears its historical view after the read
        // joins. Disappear must not write that presenter during opening work.
        if (_appearanceFinished is null && !_working && !HasAuxiliaryRead && _presenter is not { IsBusy: true }
            && _openingEarlyEdgeReview.IsCompleted && _equipmentRead.IsCompleted)
            _presenter?.ClearHistoricalCastingResult();
        _visible = false;
        ClearOpeningEquipment();
        _renderAfterRead = false;
        ClearQuickObservation();
        _quickNotice = null;
        _appearance = checked(_appearance + 1);
    }
    public void Render()
    {
        if (!_visible) return;
        if (_openingEquipment is { } pending && pending.Epoch != coordinator.EquipmentWorkspaceEpoch)
            ClearOpeningEquipment();
        if (_quickObservationEpoch is { } epoch && epoch != coordinator.EquipmentWorkspaceEpoch)
            ClearQuickObservation();
        ReconcileOpeningSavedDamage();
        ReconcileEarlyEdgeReview();
        if (_openingPlay)
        {
            // Repaint only published opening state. Capture, Screen and saved
            // dose rendering can acquire the live lease held by full projection.
            body.Clear();
            body.Add(NativeTheme.Title(Text("Local play")));
            renderOpeningBack?.Invoke();
            if (CanDisplayOpeningSavedDamage) renderSavedDamage?.Invoke();
            body.Add(_openingProgressIndicator ?? new ActivityIndicator { IsRunning = true });
            body.Add(_openingStatusLabel ?? NativeTheme.Body(Text("Loading current local play…"), NativeTheme.Muted));
            if (_earlyEdgeReviewView is { } review) body.Add(review);
            return;
        }
        // Delayed notifications can arrive while a producer owns the owner
        // lease. Render only published progress until it joins: Capture,
        // presenter.Screen and the form reconcilers may all enter that lease.
        if (_working || _presenter is { IsBusy: true } || HasAuxiliaryRead)
        {
            _renderGeneration = checked(_renderGeneration + 1);
            if (HasAuxiliaryRead && !_working) _renderAfterRead = true;
            body.Clear();
            body.Add(NativeTheme.Title(Text("Local play")));
            if (_nextActionsLifetime is { IsCancellationRequested: false }
                && _acceptedAction is { } receipt && _acceptedActionContext is { } receiptContext
                && _acceptedActionAccount is { } receiptAccount
                && receiptContext.Appearance == _appearance
                && coordinator.IsLocalPlayOpeningViewCurrent(receiptContext, receiptAccount))
                RenderAcceptedAction(receipt);
            var progress = NativeTheme.Body(_nextActionsLifetime is { IsCancellationRequested: false }
                ? Text("Preparing runner actions…")
                : _actionProgress ?? Text("Loading, reviewing or applying local play… Saved requests remain available for recovery."));
            progress.AutomationId = "sr5-local-play-progress";
            body.Add(new ActivityIndicator { IsRunning = true });
            body.Add(progress);
            if (_working && _ammunitionPreviewLifetime is { IsCancellationRequested: false } preview)
                RenderAmmunitionPreviewCancel(preview, progress);
            if (_earlyEdgeReviewView is { } review) body.Add(review);
            return;
        }
        ReconcileConditionReceiptForm5412();
        _renderGeneration = checked(_renderGeneration + 1);
        _armorResistanceLabel = null;
        body.Clear();
        body.Add(NativeTheme.Title(Text("Local play")));
        if (Capture() is null)
        {
            ClearOpeningEquipment();
            ClearQuickObservation();
            invalidateSavedDamage?.Invoke();
            body.Add(NativeTheme.Body(Text(RunnerSessionCoordinator.LocalPlayContextUnavailableBlock), NativeTheme.Danger));
            return;
        }
        if (!_recoveryReady)
        {
            ClearOpeningEquipment();
            ClearQuickObservation();
            body.Add(NativeTheme.Body(Text(RunnerSessionCoordinator.LocalPlayRecoveryUnknownBlock), NativeTheme.Muted));
            return;
        }
        RenderDrugDoseEntry();
        // The injury panel grows when its read finishes. Reserve the position of
        // Review before that panel so its controls cannot push the save action away.
        int reviewIndex = body.Count;
        // The ammunition decision only needs the reviewed quantities. Starting a
        // fresh injuries read here makes both Confirm and Cancel wait on its lease.
        // Restore the ordinary read on return to Play. Initial Edge has its own view.
        if (CanRefreshSavedDamage && (_initialEdgeReview is not null || _recoveryBlock is not null
            || _presenter?.Screen.AmmunitionReview5706 is null))
            renderSavedDamage?.Invoke();
        if (RenderInitialEdge()) return;
        if (_presenter is not { } presenter)
        {
            ClearOpeningEquipment();
            ClearQuickObservation();
            body.Add(NativeTheme.Body(Text("Durable local play is unavailable in this build."), NativeTheme.Muted));
            return;
        }
        var accepted = _acceptedActionContext == Capture() ? _acceptedAction : null;
        if (_notice is not null && _noticeAppearance == _appearance)
            body.Add(NativeTheme.Body(Text(_notice), NativeTheme.Muted));
        var screen = presenter.Screen;
        // A refresh can replace a frame without changing the runner or revision.
        // Never consult live presenter state during a busy repaint.
        var equipmentFrame = _recoveryBlock is null && screen.Pending is null
            && screen.CommittedActionSnapshot is null ? screen.Frame : null;
        if (_openingEquipment is { } held && !ReferenceEquals(held.Frame, equipmentFrame)) ClearOpeningEquipment();
        if (_quickObservationFrame is { } observed && !ReferenceEquals(observed, equipmentFrame)) ClearQuickObservation();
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
            ButtonAction("Review or recover saved Play changes", "sr5-local-play-save-condition",
                reviewSavedCondition, readOnly: true, insertAt: reviewIndex);
        ButtonAction("Reload current local play", "sr5-local-play-reload",
            () => presenter.LoadAsync(_panelReadLifetime!.Token), readOnly: true, reloadPlay: true);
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
        if (_recoveryBlock is not null || screen.Frame is not { } frame || !presenter.IsCurrent(frame)) return;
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
        if (action.EventType == SessionPlayEventTypes.WeaponFire
            && (!HasEquipmentObservation(frame) || _quickWeapons is null
                || !action.Payload.TryGetValue("weaponId", out var weapon) || !Guid.TryParse(weapon.StringValue, out var weaponId)
                || !new Sr5QuickActionsSource(frame, _quickWeapons).EquippedAmmunition(null)
                    .Any(w => w.Identity.WeaponId == weaponId))) return;
        var actionLabel = LocalActionText(action, frame);
        var id = "sr5-local-play-" + action.Id;
        if (action.EventType == SessionPlayEventTypes.WeaponFire)
        {
            AmmunitionPreviewButton(Format("Review {0}", actionLabel), id, async token =>
            {
                if (!presenter.IsCurrent(frame) || !HasEquipmentObservation(frame) || _quickWeapons is null) return;
                using var preview = Volatile.Read(ref _equipmentPreview)?.BeginRead();
                await presenter.PreviewAmmunitionFire5706Async(frame, action, token, preview);
            });
            return;
        }
        ButtonAction(actionLabel, id, () => presenter.IsCurrent(frame)
            ? ConfirmLocalActionAsync(presenter, frame, action) : Task.CompletedTask);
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
            AmmunitionPreviewButton("Review ammunition transfer", "sr5-local-play-ammo-review", async token =>
            {
                if (!presenter.IsCurrent(frame) || picker.SelectedIndex < 0) return;
                var choice = choices[picker.SelectedIndex];
                if (!int.TryParse(quantity.Text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int rounds)
                    || rounds < 1 || rounds > choice.MaximumRounds)
                { _notice = Format("Enter a whole number from 1 to {0}.", choice.MaximumRounds); return; }
                using var preview = HasEquipmentObservation(frame) && _quickWeapons is not null
                    ? Volatile.Read(ref _equipmentPreview)?.BeginRead() : null;
                await presenter.PreviewAmmunitionTransfer5706Async(frame, choice, rounds, token, preview);
            });
        }
        foreach (var diagnostic in frame.Snapshot.Play?.Diagnostics.Where(d => d.Capability == "ammo-reload") ?? [])
            body.Add(NativeTheme.Body(Text(diagnostic.Code == "ammunition-local-custody"
                ? "Ammunition actions change this run's loaded and reserve quantities. Confirm After Run settlement to save those exact quantities to the character before export or return sync. Attack tests do not spend ammunition; record each shot once using its separate ammunition action. No damage or ammunition effects are applied."
                : diagnostic.Message), NativeTheme.Muted));
    }

    private void AmmunitionPreviewButton(string label, string id, Func<CancellationToken, Task> preview)
        => PanelButton(label, id, () => RunAmmunitionPreviewAsync(token =>
            RunPanelActionAsync(() => preview(token), progressText: Text("Checking ammunition… Nothing has been applied."),
                observationToken: token)), allowBlocked: false);

    private void RenderAmmunitionPreviewCancel(CancellationTokenSource preview, Label progress)
    {
        var generation = _renderGeneration;
        var appearance = _appearance;
        var cancel = NativeTheme.SecondaryButton(Text("Cancel review"));
        cancel.AutomationId = "sr5-local-play-ammo-cancel-preview";
        cancel.Clicked += (_, _) =>
        {
            // Only signal this read. The live callback still owns its leases
            // and rebuilds the panel after the read has actually finished.
            if (!_visible || !_working || _appearance != appearance || _renderGeneration != generation
                || !ReferenceEquals(_ammunitionPreviewLifetime, preview) || preview.IsCancellationRequested) return;
            cancel.IsEnabled = false;
            progress.Text = _actionProgress = Text("Cancelling the review…");
            preview.Cancel();
        };
        body.Add(cancel);
    }

    private async Task RunAmmunitionPreviewAsync(Func<CancellationToken, Task> preview)
    {
        // Own the read from the initial drain through workspace admission,
        // projection and recovery refresh. Back cancels it, then joins it.
        if (!_visible || _openingPlay || _working || _ammunitionPreviewLifetime is not null) return;
        using var lifetime = new CancellationTokenSource();
        _ammunitionPreviewLifetime = lifetime;
        try { await preview(lifetime.Token); }
        finally
        {
            if (ReferenceEquals(_ammunitionPreviewLifetime, lifetime)) _ammunitionPreviewLifetime = null;
        }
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

    private void RenderAfterAuxiliaryRead(long appearance)
    {
        if (!_renderAfterRead || !_visible || _appearance != appearance || _openingPlay || _working || HasAuxiliaryRead) return;
        _renderAfterRead = false;
        Render();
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
            if (_working || presenter.IsBusy || HasAuxiliaryRead || !_visible || _appearance != appearance
                || _renderGeneration != generation || !ReferenceEquals(_presenter, presenter)
                || _armorResistanceLifetime is not null) return;
            using var lifetime = new CancellationTokenSource();
            _armorResistanceLifetime = lifetime;
            var finished = _armorReadFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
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
                if (waitForSavedDamageRead is not null) await waitForSavedDamageRead(lifetime.Token);
                if (!Current()) return;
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
                try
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
                finally
                {
                    if (ReferenceEquals(_armorReadFinished, finished)) _armorReadFinished = null;
                    finished.TrySetResult();
                    RenderAfterAuxiliaryRead(appearance);
                }
            }
        };
        body.Add(button);
    }

    private void ButtonAction(string label, string id, Func<Task> action, bool readOnly = false,
        Func<bool>? validateInputs = null, bool reloadPlay = false, int? insertAt = null)
        => PanelButton(label, id, () => RunPanelActionAsync(action, readOnly, reloadPlay: reloadPlay),
            readOnly, validateInputs, insertAt);

    private void PanelButton(string label, string id, Func<Task> run, bool allowBlocked,
        Func<bool>? validateInputs = null, int? insertAt = null)
    {
        var button = NativeTheme.SecondaryButton(PlayText(label));
        button.AutomationId = id;
        button.IsEnabled = allowBlocked || _recoveryBlock is null;
        var appearance = _appearance;
        var generation = _renderGeneration;
        var owner = _admission;
        button.Clicked += async (_, _) =>
        {
            if (_working || HasAuxiliaryRead || _presenter is { IsBusy: true }
                || generation != _renderGeneration || !_visible || _appearance != appearance || _admission != owner) return;
            if (validateInputs is not null && !validateInputs()) return;
            await run();
        };
        if (insertAt is int index) body.Insert(index, button);
        else body.Add(button);
    }

    private async Task RunPanelActionAsync(Func<Task> action, bool readOnly = false,
        bool exactRender = false, string? progressText = null, Action? publishObservation = null,
        CancellationToken observationToken = default, bool reloadPlay = false)
    {
        if (_working || _openingPlay || HasAuxiliaryRead || _presenter is { IsBusy: true }
            || !_recoveryReady || !_visible || _admission is null) return;
        using var readLifetime = readOnly && reloadPlay
            ? CancellationTokenSource.CreateLinkedTokenSource(observationToken) : null;
        if (readLifetime is not null)
        {
            _panelReadLifetime = readLifetime;
            observationToken = readLifetime.Token;
        }
        var appearance = _appearance;
        var owner = _admission;
        Sr5LocalPlayContext? contextBefore = null;
        var presenter = _presenter;
        bool ammunitionPreview = _ammunitionPreviewLifetime is { } preview && observationToken == preview.Token;
        Sr5LocalPlayFrame? ammunitionFrame = null;
        long? actionGeneration = null;
        bool OwnsAppearance() => _visible && _appearance == appearance && _admission == owner
            && ReferenceEquals(_presenter, presenter);
        bool OwnsAction() => OwnsAppearance()
            && (!exactRender || actionGeneration is null || _renderGeneration == actionGeneration);
        Chummer.Presentation.IPlayEquipmentDisplay? reloadedDisplay = null;
        Sr5LocalPlayFrame? reloadedFrame = null;
        long reloadEpoch = 0;
        async Task ReloadAsync(Sr5LocalPlayContext context, Sr5LocalPlayPresenter source,
            Func<Task> load, CancellationToken ct)
        {
            ClearOpeningEquipment();
            ClearQuickObservation();
            reloadEpoch = coordinator.EquipmentWorkspaceEpoch;
            reloadedDisplay = await coordinator.ObservePlayOpeningAsync(context, load, ct);
            if (reloadedDisplay is not null && !ct.IsCancellationRequested && OwnsAction())
                reloadedFrame = source.Screen.Frame;
        }

        CancelArmorResistanceRead();
        _working = true;
        _actionProgress = progressText;
        var finished = _panelActionFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            invalidateSavedDamage?.Invoke();
            // Disable retired retained controls as well as showing progress on the live panel.
            foreach (var item in body.Children.OfType<Button>()) item.IsEnabled = false;
            Render();
            actionGeneration = _renderGeneration;
            _noticeAppearance = appearance;
            _notice = null;
            // Invalidating the view does not release an in-flight injury read's
            // credential lease. Drain it before creating an intent, including
            // the first write after recovery. Never retry a dispatched request.
            // Ammunition previews still require the same workspace and recovery
            // checks as confirmation. Only observations supply a cancellable
            // token. Writes keep CancellationToken.None once admitted.
            var token = readOnly || observationToken.CanBeCanceled
                ? observationToken : _appearanceLifetime?.Token ?? CancellationToken.None;
            await _equipmentRead;
            if (!OwnsAction() || token.IsCancellationRequested) return;
            if (waitForSavedDamageRead is not null)
                await waitForSavedDamageRead(token);
            if (!OwnsAction() || token.IsCancellationRequested) return;
            contextBefore = await Task.Run(Capture, token);
            bool Current() => !token.IsCancellationRequested && OwnsAction()
                && contextBefore is not null && Capture() == contextBefore;
            if (contextBefore is null || !Current()) return;
            var previousScreen = presenter?.Screen;
            var previousAck = previousScreen?.CommittedActionSnapshot;
            if (ammunitionPreview && previousScreen is { Pending: null, AmmunitionReview5706: null })
                ammunitionFrame = previousScreen.Frame;
            if (readOnly && reloadPlay && presenter is not null)
                await ReloadAsync(contextBefore, presenter, action, token);
            else if (readOnly)
                await action();
            else
            {
                var blocker = await coordinator.RunLocalPlayMutationAsync(contextBefore, Current,
                    action, observationToken);
                if (blocker is not null && OwnsAction() && Capture() == contextBefore) _notice = blocker;
            }
            // Acknowledgement intentionally retires command authority. Keep its
            // verified values visible, then use the ordinary read-only Core load
            // once. Pending/uncertain writes and paths that already loaded a new
            // frame never enter here. _working coalesces retained/manual clicks.
            if (!token.IsCancellationRequested && _visible && _appearance == appearance && _admission == owner
                && ReferenceEquals(_presenter, presenter) && Capture() == contextBefore
                && presenter?.Screen is { Frame: null, Pending: null, CommittedActionSnapshot: { } acknowledged }
                && !ReferenceEquals(previousAck, acknowledged))
            {
                _acceptedAction = acknowledged;
                _acceptedActionContext = contextBefore;
                _acceptedActionAccount = coordinator.Account;
                using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
                    _appearanceLifetime?.Token ?? CancellationToken.None);
                _nextActionsLifetime = lifetime;
                try
                {
                    Render();
                    await ReloadAsync(contextBefore, presenter, () => presenter.LoadAsync(lifetime.Token), lifetime.Token);
                }
                finally
                {
                    if (ReferenceEquals(_nextActionsLifetime, lifetime)) _nextActionsLifetime = null;
                }
            }
            // Optional observations retain Back cancellation through recovery; commands keep their existing custody.
            if (!observationToken.IsCancellationRequested && OwnsAction()
                && await RefreshRecoveryBlockAsync(observationToken))
            {
                // A reload cannot authorize another read until recovery joins and
                // the captured result still belongs to this exact visible frame.
                if (reloadedDisplay is not null && reloadedFrame is not null && !token.IsCancellationRequested
                    && OwnsAction() && _recoveryReady && _recoveryBlock is null
                    && reloadEpoch == coordinator.EquipmentWorkspaceEpoch
                    && presenter?.Screen is { Frame: { } fresh, Pending: null, CommittedActionSnapshot: null }
                    && ReferenceEquals(fresh, reloadedFrame) && presenter.IsCurrent(fresh)
                    && fresh.Context == contextBefore && Capture() == contextBefore)
                {
                    _openingEquipment = new(fresh, reloadEpoch, reloadedDisplay);
                    reloadedDisplay = null;
                }
                publishObservation?.Invoke();
            }
        }
        catch (OperationCanceledException) when (ammunitionPreview && observationToken.IsCancellationRequested)
        {
            // A cancelled read never issued a write requiring recovery.
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or OperationCanceledException)
        { if (OwnsAction() && contextBefore is not null && Capture() == contextBefore) _notice = RunnerSessionCoordinator.LocalPlayRecoveryUnknownBlock; }
        finally
        {
            reloadedDisplay?.Dispose();
            if (ReferenceEquals(_panelReadLifetime, readLifetime)) _panelReadLifetime = null;
            _working = false;
            _actionProgress = null;
            // A busy repaint retires the observation, but still shows this
            // action's progress. Rebuild the current view without publishing
            // the retired result or touching a successor appearance.
            try
            {
                if (OwnsAppearance() && ReferenceEquals(_panelActionFinished, finished))
                {
                    // Cancellation can race with publication while the recovery
                    // read finishes. Discard only this frame's new preview.
                    if (ammunitionFrame is not null && observationToken.IsCancellationRequested
                        && presenter is not null && presenter.Screen is
                            { Frame: { } frame, Pending: null, AmmunitionReview5706: not null }
                        && ReferenceEquals(frame, ammunitionFrame))
                        presenter.CancelAmmunitionReview5706(frame);
                    Render();
                }
            }
            finally
            {
                if (ReferenceEquals(_panelActionFinished, finished)) _panelActionFinished = null;
                finished.TrySetResult();
            }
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

    private async Task<bool> RefreshRecoveryBlockAsync(CancellationToken token)
    {
        var appearance = _appearance;
        var presenter = _presenter;
        var context = Capture();
        if (context is null) return false;
        string? blocker;
        try { blocker = await coordinator.ReadLocalPlayRecoveryBlockAsync(context, token); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        { blocker = RunnerSessionCoordinator.LocalPlayRecoveryUnknownBlock; }
        if (token.IsCancellationRequested || !_visible || _appearance != appearance
            || !ReferenceEquals(_presenter, presenter) || Capture() != context) return false;
        _recoveryBlock = blocker;
        _recoveryReady = true;
        return true;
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
