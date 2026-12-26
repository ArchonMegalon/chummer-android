using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;

namespace Chummer.Android.Native;

public abstract class NativePageBase : ContentPage
{
    private int _subscribed;
    private bool _openingDialog;
    private int _appearanceRefreshActive;
    private long _appearanceGeneration;
    private CancellationTokenSource? _appearanceLifetime;
    private CancellationTokenSource? _linkedDataRefresh;
    private readonly NativeRefreshCoalescer _coordinatorRefresh = new();
    // Both admission and departure happen on the dispatcher. Cancellation can
    // leave an earlier appearance's continuation queued until the next turn.
    private Task _pageWork = Task.CompletedTask;
    protected void TrackPageWork(Task work)
    {
        if (work.IsCompletedSuccessfully) return;
        _pageWork = _pageWork.IsCompletedSuccessfully ? work : Task.WhenAll(_pageWork, work);
    }

    internal async Task JoinPageWorkAsync()
    {
        while (!_pageWork.IsCompletedSuccessfully)
        {
            Task snapshot = _pageWork;
            try
            {
                await snapshot;
            }
            catch when (!ReferenceEquals(snapshot, _pageWork))
            {
                // The new aggregate retains the failed task as well. Observe
                // its result only after joining the later dispatcher work.
                continue;
            }
            finally
            {
                if (ReferenceEquals(snapshot, _pageWork))
                    _pageWork = Task.CompletedTask;
            }
        }
    }
    private readonly NativePageActionGate _actionGate = new();
    private readonly NativeProblemLog? _diagnostics;
    private NativeProblemArea DiagnosticArea => NativeProblemLog.AreaFor(GetType());

    protected NativePageBase(RunnerSessionCoordinator coordinator)
    {
        Coordinator = coordinator;
        _diagnostics = IPlatformApplication.Current?.Services.GetService<NativeProblemLog>();
        NativeTheme.BindColor(this, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, NativeTheme.Paper);
    }

    protected RunnerSessionCoordinator Coordinator { get; }

    // Pages can reflect admission in their controls without introducing another gate.
    protected bool IsPageActionRunning => _actionGate.IsClaimed;
    protected virtual void OnPageActionAvailabilityChanged() { }

    private View? _reviewContent;
    private Button? _reviewNext;
    private Button? _reviewPrevious;
    private Func<Task>? _reviewNextAction;
    private Func<Task>? _reviewPreviousAction;
    private Func<bool>? _reviewPreviousAllowed;
    private Command? _reviewNextCommand;
    private Command? _reviewPreviousCommand;
    private ToolbarItem? _reviewNextMenu;
    private ToolbarItem? _reviewPreviousMenu;
    private bool _reviewUsesExplicitPrevious;
    private bool _reviewNavigating;
    private readonly HashSet<Element> _reviewObserved = [];
    private readonly Dictionary<Label, (SwipeGestureRecognizer Left, SwipeGestureRecognizer Right)> _reviewSwipes = [];

    // Explicit page opt-in only. Recognizers belong to ordinary display text,
    // never an ancestor of inputs, interactive cards, or horizontal scrollers.
    // Vertical ScrollViews retain their own native touch/interception behavior.
    protected View WithReviewNavigation(View content, Func<bool>? canGoPrevious = null,
        bool explicitPrevious = false)
    {
        _reviewContent = content;
        _reviewPreviousAllowed = canGoPrevious;
        _reviewUsesExplicitPrevious = explicitPrevious;
        _reviewPreviousCommand = new Command(async () => await NavigateReviewAsync(false), CanReviewPrevious);
        _reviewNextCommand = new Command(async () => await NavigateReviewAsync(true),
            () => IsLiveReviewButton(_reviewNext) && _reviewNextAction is not null);
        _reviewPreviousMenu = new ToolbarItem
        {
            Text = CreationFlowStrings.Get("Qualities.Previous", "Previous"),
            AutomationId = "creation-review-previous-action",
            Order = ToolbarItemOrder.Secondary,
            Command = _reviewPreviousCommand
        };
        _reviewNextMenu = new ToolbarItem
        {
            Text = CreationFlowStrings.Get("Qualities.Next", "Next"),
            AutomationId = "creation-review-next-action",
            Order = ToolbarItemOrder.Secondary,
            Command = _reviewNextCommand
        };
        ToolbarItems.Add(_reviewPreviousMenu);
        ToolbarItems.Add(_reviewNextMenu);
        ObserveReviewContent(content);
        return content;
    }

    private void ObserveReviewContent(Element element)
    {
        if (element is not View || element is InputView or SearchBar or Picker or Slider or Stepper or Button or ImageButton
            or Switch or CheckBox or RadioButton or WebView or DatePicker or TimePicker
            or CollectionView or CarouselView or SwipeView
            || element is ScrollView { Orientation: not ScrollOrientation.Vertical }
            || element is View { GestureRecognizers.Count: > 0 })
            return;
        if (!_reviewObserved.Add(element)) return;
        element.ChildAdded += OnReviewChildAdded;
        element.ChildRemoved += OnReviewChildRemoved;
        if (element is Label { InputTransparent: false } label)
        {
            var left = new SwipeGestureRecognizer
            {
                Direction = SwipeDirection.Left, Threshold = 72,
                AutomationId = "creation-review-swipe-left"
            };
            var right = new SwipeGestureRecognizer
            {
                Direction = SwipeDirection.Right, Threshold = 72,
                AutomationId = "creation-review-swipe-right"
            };
            left.Swiped += async (_, _) => await NavigateReviewAsync(true);
            right.Swiped += async (_, _) => await NavigateReviewAsync(false);
            _reviewSwipes.Add(label, (left, right));
            label.GestureRecognizers.Add(left);
            label.GestureRecognizers.Add(right);
        }
        if (element is Microsoft.Maui.IVisualTreeElement tree)
            foreach (var child in tree.GetVisualChildren().OfType<Element>()) ObserveReviewContent(child);
    }

    private void OnReviewChildAdded(object? sender, ElementEventArgs args)
    {
        ObserveReviewContent(args.Element);
        if (IsWithin(_reviewNext, args.Element) || IsWithin(_reviewPrevious, args.Element)) UpdateReviewCommands();
    }

    private void OnReviewChildRemoved(object? sender, ElementEventArgs args)
    {
        ForgetReviewContent(args.Element);
        if (IsWithin(_reviewNext, args.Element) || IsWithin(_reviewPrevious, args.Element)) UpdateReviewCommands();
    }

    private void ForgetReviewContent(Element element)
    {
        if (!_reviewObserved.Remove(element)) return;
        element.ChildAdded -= OnReviewChildAdded;
        element.ChildRemoved -= OnReviewChildRemoved;
        if (element is Label label && _reviewSwipes.Remove(label, out var swipes))
        {
            label.GestureRecognizers.Remove(swipes.Left);
            label.GestureRecognizers.Remove(swipes.Right);
        }
        if (element is Microsoft.Maui.IVisualTreeElement tree)
            foreach (var child in tree.GetVisualChildren().OfType<Element>()) ForgetReviewContent(child);
    }

    protected void SetReviewNavigationNext(Button? next, Func<Task>? action)
    {
        if (_reviewNext is not null) _reviewNext.PropertyChanged -= OnReviewButtonChanged;
        _reviewNext = next;
        _reviewNextAction = action;
        if (next is not null)
        {
            next.IsVisible = false;
            next.PropertyChanged += OnReviewButtonChanged;
            if (_reviewNextMenu is not null) _reviewNextMenu.Text = next.Text;
        }
        UpdateReviewCommands();
    }

    protected void SetReviewNavigationNext(Button next)
        => SetReviewNavigationNext(next, () =>
        {
            ((IButtonController)next).SendClicked();
            return Task.CompletedTask;
        });

    protected void SetReviewNavigationPrevious(Button? previous, Func<Task>? action)
    {
        if (_reviewPrevious is not null) _reviewPrevious.PropertyChanged -= OnReviewButtonChanged;
        _reviewPrevious = previous;
        _reviewPreviousAction = action;
        if (previous is not null)
        {
            previous.IsVisible = false;
            previous.PropertyChanged += OnReviewButtonChanged;
            if (_reviewPreviousMenu is not null) _reviewPreviousMenu.Text = previous.Text;
        }
        UpdateReviewCommands();
    }

    protected void SetReviewNavigationPrevious(Button previous)
        => SetReviewNavigationPrevious(previous, () =>
        {
            ((IButtonController)previous).SendClicked();
            return Task.CompletedTask;
        });

    private bool IsLiveReviewButton(Button? button)
    {
        if (button is not { IsEnabled: true } || _reviewContent is null) return false;
        // The adapter hides the step button, but its current rendered membership
        // remains required. Detached callbacks are not navigation authority.
        return IsWithin(button, _reviewContent);
    }

    private static bool IsWithin(Element? element, Element ancestor)
    {
        for (Element? parent = element; parent is not null; parent = parent.Parent)
            if (ReferenceEquals(parent, ancestor)) return true;
        return false;
    }

    private bool CanReviewPrevious() => _reviewPreviousAllowed?.Invoke() != false
        && (!_reviewUsesExplicitPrevious || IsLiveReviewButton(_reviewPrevious) && _reviewPreviousAction is not null);

    private void OnReviewButtonChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Button.Text))
        {
            if (_reviewNextMenu is not null && _reviewNext is not null) _reviewNextMenu.Text = _reviewNext.Text;
            if (_reviewPreviousMenu is not null && _reviewPrevious is not null) _reviewPreviousMenu.Text = _reviewPrevious.Text;
        }
        UpdateReviewCommands();
    }

    private void UpdateReviewCommands()
    {
        _reviewNextCommand?.ChangeCanExecute();
        _reviewPreviousCommand?.ChangeCanExecute();
    }

    private async Task NavigateReviewAsync(bool forward)
    {
        long appearance = CaptureAppearanceGeneration();
        if (_reviewNavigating || _actionGate.IsClaimed || Volatile.Read(ref _appearanceRefreshActive) > 0
            || !IsCurrentAppearanceGeneration(appearance) || Navigation.ModalStack.Count != 0
            || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
        if (forward ? !IsLiveReviewButton(_reviewNext) || _reviewNextAction is null
            : !CanReviewPrevious() || Navigation.NavigationStack.Count < 2) return;
        _reviewNavigating = true;
        try
        {
            if (forward) await _reviewNextAction!();
            else if (_reviewUsesExplicitPrevious) await _reviewPreviousAction!();
            // The override owns its async-save guard. Never nest it under RunAsync.
            else if (!OnBackButtonPressed())
                await RunAsync(async () =>
                {
                    if (IsCurrentAppearanceGeneration(appearance)
                        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                        await Navigation.PopAsync();
                });
        }
        finally { _reviewNavigating = false; }
    }

    internal bool UsesCoordinator(RunnerSessionCoordinator coordinator)
        => ReferenceEquals(Coordinator, coordinator);

    // Display-only mapping of one known refusal; the presenter keeps the exact
    // workspace identity and admission. Unknown notices must remain visible.
    protected bool HasUnsavedWorkspaceSwitchNotice
        => Coordinator.State.WorkspaceId is { } id
           && Coordinator.State.Session.ActiveWorkspace?.IsDirty == true
           && Coordinator.Notice == $"Save or discard local changes for '{id.Value}' before you switch dossiers.";

    protected string? ReadableNotice => HasUnsavedWorkspaceSwitchNotice
        ? PhoneStrings.Get("HomeUnsavedSwitch", "Save your current runner before switching.")
        : PhoneStrings.RunnerNotice(Coordinator.Notice);

    protected virtual string GetOperationFailureText(Exception error) => error.Message;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        using var diagnostic = _diagnostics?.Begin(DiagnosticArea, NativeProblemOperation.Appearance);
        long appearanceGeneration = Interlocked.Increment(ref _appearanceGeneration);
        _coordinatorRefresh.AbandonThrough(appearanceGeneration - 1);
        Interlocked.Exchange(ref _appearanceRefreshActive, 1);
        CancellationTokenSource appearanceLifetime = new();
        CancellationTokenSource? previousAppearance =
            Interlocked.Exchange(ref _appearanceLifetime, appearanceLifetime);
        previousAppearance?.Cancel();
        CancellationToken appearanceToken = appearanceLifetime.Token;
        bool initializationCompleted = false;
        if (Interlocked.CompareExchange(ref _subscribed, 1, 0) == 0)
        {
            Coordinator.Changed += OnCoordinatorChanged;
        }

        try
        {
            await InitializeForAppearanceAsync(appearanceToken);
            initializationCompleted = true;
            ThrowIfAppearanceIsStale(appearanceGeneration, appearanceToken);
            await PrepareForAppearanceRefreshAsync(appearanceToken);
            ThrowIfAppearanceIsStale(appearanceGeneration, appearanceToken);
            _coordinatorRefresh.DiscardPendingThrough(appearanceGeneration);
            Refresh();
            ClearAppearanceRefreshIfCurrent(appearanceGeneration);
            ThrowIfAppearanceIsStale(appearanceGeneration, appearanceToken);
            await ShowActiveDialogAsync();
            diagnostic?.Finish();
            await Task.Delay(TimeSpan.FromMilliseconds(750), appearanceToken);
            ThrowIfAppearanceIsStale(appearanceGeneration, appearanceToken);
            await NotifyPlayReviewSafeMomentAsync(
                signalMeaningfulSuccess: false,
                cancellationToken: appearanceToken);
        }
        catch (OperationCanceledException) when (
            appearanceToken.IsCancellationRequested
            || !IsCurrentAppearance(appearanceGeneration, appearanceLifetime))
        {
            // The page left before the deliberately deferred idle checkpoint.
            diagnostic?.Finish(NativeProblemOutcome.Canceled);
        }
        catch (Exception ex)
        {
            diagnostic?.Fail(ex);
            if (!IsCurrentAppearance(appearanceGeneration, appearanceLifetime))
            {
                return;
            }

            _coordinatorRefresh.DiscardPendingThrough(appearanceGeneration);
            bool inlineFailure = !initializationCompleted && TryShowInitializationFailure();
            if (!inlineFailure) Refresh();
            ClearAppearanceRefreshIfCurrent(appearanceGeneration);
            if (!inlineFailure) await DisplayAlertAsync("Chummer", GetOperationFailureText(ex), "OK");
        }
        finally
        {
            ClearAppearanceRefreshIfCurrent(appearanceGeneration);
            Interlocked.CompareExchange(
                ref _appearanceLifetime,
                null,
                appearanceLifetime);
            appearanceLifetime.Dispose();
        }
    }

    protected override void OnDisappearing()
    {
        _diagnostics?.Record(DiagnosticArea, NativeProblemOperation.Appearance, NativeProblemOutcome.Departed);
        long departedGeneration = Interlocked.Increment(ref _appearanceGeneration) - 1;
        if (Interlocked.Exchange(ref _subscribed, 0) != 0)
        {
            Coordinator.Changed -= OnCoordinatorChanged;
        }
        CancellationTokenSource? appearanceLifetime =
            Interlocked.Exchange(ref _appearanceLifetime, null);
        appearanceLifetime?.Cancel();
        _linkedDataRefresh?.Cancel();
        Volatile.Write(ref _appearanceRefreshActive, 0);
        _coordinatorRefresh.AbandonThrough(departedGeneration);

        base.OnDisappearing();
    }

    protected abstract void Refresh();

    // A startup page can retain an explicit retry instead of displaying normal
    // runner controls after initialization failed. Other pages keep their existing
    // failure behavior; an already initialized page error is not a startup failure.
    protected virtual bool TryShowInitializationFailure() => false;

    // Home may show an admitted restoration-progress view during this task.
    // Normal Refresh, dialog handling and gesture readiness still wait for full
    // initialization, with the existing appearance-generation guards intact.
    protected virtual Task InitializeForAppearanceAsync(CancellationToken cancellationToken)
        => Coordinator.InitializeAsync();

    protected virtual Task PrepareForAppearanceRefreshAsync(
        CancellationToken cancellationToken)
        => Task.CompletedTask;

    /// <summary>
    /// Allows a page to coalesce a destructive coordinator render while a native
    /// gesture owns controls from the current visual tree.
    /// </summary>
    protected virtual bool TryDeferCoordinatorRefresh()
        => false;

    private bool IsCurrentAppearance(
        long appearanceGeneration,
        CancellationTokenSource appearanceLifetime)
        => Volatile.Read(ref _subscribed) != 0
            && Volatile.Read(ref _appearanceGeneration) == appearanceGeneration
            && ReferenceEquals(
                Interlocked.CompareExchange(
                    ref _appearanceLifetime,
                    null,
                    null),
                appearanceLifetime);

    private void ThrowIfAppearanceIsStale(
        long appearanceGeneration,
        CancellationToken appearanceToken)
    {
        appearanceToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _subscribed) == 0
            || Volatile.Read(ref _appearanceGeneration) != appearanceGeneration)
        {
            throw new OperationCanceledException(appearanceToken);
        }
    }

    private void ClearAppearanceRefreshIfCurrent(long appearanceGeneration)
    {
        if (Volatile.Read(ref _appearanceGeneration) == appearanceGeneration)
        {
            Volatile.Write(ref _appearanceRefreshActive, 0);
            TryScheduleCoordinatorRefresh(appearanceGeneration);
        }
    }

    protected Task RunLinkedDataRefreshAsync(Button button, ToolbarItem? toolbar = null, bool runnersOnly = false)
    {
        // Cancellation must remain reachable while RunAsync owns the action
        // gate. A second tap cancels this read; it never dispatches another one.
        if (_linkedDataRefresh is { } pending)
        {
            pending.Cancel();
            return Task.CompletedTask;
        }
        return RunAsync(async () =>
        {
            using var cancellation = new CancellationTokenSource();
            _linkedDataRefresh = cancellation;
            string label = button.Text;
            string? toolbarLabel = toolbar?.Text;
            button.Text = PhoneStrings.Get("CancelLoadingAccountData", "Loading… Cancel");
            if (toolbar is not null) toolbar.Text = button.Text;
            try
            {
                if (runnersOnly) await Coordinator.RefreshOnlineRunnersAsync(cancellation.Token);
                else await Coordinator.RefreshLinkedDataAsync(cancellation.Token);
            }
            finally
            {
                _linkedDataRefresh = null;
                button.Text = label;
                if (toolbar is not null) toolbar.Text = toolbarLabel;
            }
        });
    }

    protected async Task RunAsync(Func<Task> action)
    {
        if (!_actionGate.TryClaim())
        {
            _diagnostics?.Record(DiagnosticArea, NativeProblemOperation.Action, NativeProblemOutcome.Busy);
            return;
        }

        using var diagnostic = _diagnostics?.Begin(DiagnosticArea, NativeProblemOperation.Action);
        long actionGeneration = Volatile.Read(ref _appearanceGeneration);
        PlayReviewMeaningfulState before = default;
        PlayReviewInteractionGuard.EnterAction();
        bool succeeded = false;
        try
        {
            OnPageActionAvailabilityChanged();
            before = CapturePlayReviewMeaningfulState();
            await action();
            if (IsCurrentAppearanceGeneration(actionGeneration))
            {
                _coordinatorRefresh.DiscardPendingThrough(actionGeneration);
                Refresh();
            }
            // The admitted action may finish after navigation (including away
            // and back). Its result must not present UI from the old appearance.
            // Recheck after Refresh, which can itself cause a page transition.
            if (IsCurrentAppearanceGeneration(actionGeneration))
            {
                await ShowActiveDialogAsync();
            }
            diagnostic?.Finish();
            succeeded = true;
        }
        catch (OperationCanceledException)
        {
            diagnostic?.Finish(NativeProblemOutcome.Canceled);
            // Android pickers and page transitions use cancellation for a normal back action.
        }
        catch (Exception ex)
        {
            diagnostic?.Fail(ex);
            if (IsCurrentAppearanceGeneration(actionGeneration))
            {
                await DisplayAlertAsync("Chummer", GetOperationFailureText(ex), "OK");
            }
        }
        finally
        {
            PlayReviewInteractionGuard.ExitAction();
            _actionGate.Release();
            OnPageActionAvailabilityChanged();
            TryScheduleCoordinatorRefresh(Volatile.Read(ref _appearanceGeneration));
        }

        if (succeeded && IsCurrentAppearanceGeneration(actionGeneration))
        {
            await NotifyPlayReviewSafeMomentAsync(
                signalMeaningfulSuccess: before != CapturePlayReviewMeaningfulState());
        }
    }

    /// <summary>
    /// Requests a render for read results already admitted to this appearance.
    /// Unlike a user action, that render must not be dropped while a picker or
    /// another action owns the gate. Its release drains the coalesced request,
    /// including after cancellation; departure retires it without replaying I/O.
    /// </summary>
    protected Task RefreshAfterBackgroundReadAsync(long appearanceGeneration)
    {
        if (!IsCurrentAppearanceGeneration(appearanceGeneration)) return Task.CompletedTask;
        _coordinatorRefresh.MarkPending(appearanceGeneration);
        if (_actionGate.IsClaimed || Volatile.Read(ref _appearanceRefreshActive) > 0)
            return Task.CompletedTask;
        return RunWithConditionalRefreshAsync(
            () => Task.FromResult(IsCurrentAppearanceGeneration(appearanceGeneration)));
    }

    protected async Task RunWithConditionalRefreshAsync(Func<Task<bool>> action)
    {
        if (!_actionGate.TryClaim())
        {
            _diagnostics?.Record(DiagnosticArea, NativeProblemOperation.Action, NativeProblemOutcome.Busy);
            return;
        }

        using var diagnostic = _diagnostics?.Begin(DiagnosticArea, NativeProblemOperation.Action);
        long actionGeneration = Volatile.Read(ref _appearanceGeneration);
        PlayReviewMeaningfulState before = default;
        PlayReviewInteractionGuard.EnterAction();
        bool succeeded = false;
        try
        {
            OnPageActionAvailabilityChanged();
            before = CapturePlayReviewMeaningfulState();
            if (await action() && IsCurrentAppearanceGeneration(actionGeneration))
            {
                _coordinatorRefresh.DiscardPendingThrough(actionGeneration);
                Refresh();
            }
            if (IsCurrentAppearanceGeneration(actionGeneration))
            {
                await ShowActiveDialogAsync();
            }
            diagnostic?.Finish();
            succeeded = true;
        }
        catch (OperationCanceledException)
        {
            diagnostic?.Finish(NativeProblemOutcome.Canceled);
            // Android pickers and page transitions use cancellation for a normal back action.
        }
        catch (Exception ex)
        {
            diagnostic?.Fail(ex);
            if (IsCurrentAppearanceGeneration(actionGeneration))
            {
                await DisplayAlertAsync("Chummer", GetOperationFailureText(ex), "OK");
            }
        }
        finally
        {
            PlayReviewInteractionGuard.ExitAction();
            _actionGate.Release();
            OnPageActionAvailabilityChanged();
            TryScheduleCoordinatorRefresh(Volatile.Read(ref _appearanceGeneration));
        }

        if (succeeded && IsCurrentAppearanceGeneration(actionGeneration))
        {
            await NotifyPlayReviewSafeMomentAsync(
                signalMeaningfulSuccess: before != CapturePlayReviewMeaningfulState());
        }
    }

    protected async Task ShowActiveDialogAsync()
    {
        DesktopDialogState? dialog = Coordinator.State.ActiveDialog;
        if (_openingDialog || dialog is null || Navigation.ModalStack.Count > 0)
        {
            return;
        }

        // Guard reentrant pushes. Once navigation completes the modal stack
        // owns visibility, including dismissals that bypass the page callback.
        _openingDialog = true;
        try
        {
            await Navigation.PushModalAsync(new NavigationPage(new NativeDialogPage(Coordinator, dialog)));
        }
        finally { _openingDialog = false; }
    }

    private void OnCoordinatorChanged(object? sender, EventArgs args)
    {
        if (Volatile.Read(ref _subscribed) == 0)
        {
            return;
        }

        long appearanceGeneration = Volatile.Read(ref _appearanceGeneration);
        if (appearanceGeneration <= 0)
        {
            return;
        }

        // Record the change before observing either suppression owner. An explicit render
        // discards changes that preceded its state read; a change racing that read remains
        // pending and receives one trailing dispatcher pass after the owner releases.
        _coordinatorRefresh.MarkPending(appearanceGeneration);
        TryScheduleCoordinatorRefresh(appearanceGeneration);
    }

    protected long CaptureAppearanceGeneration()
        => Volatile.Read(ref _appearanceGeneration);

    protected bool IsCurrentAppearanceGeneration(long appearanceGeneration)
        => appearanceGeneration > 0
           && Volatile.Read(ref _subscribed) != 0
           && Volatile.Read(ref _appearanceGeneration) == appearanceGeneration;

    private void TryScheduleCoordinatorRefresh(long appearanceGeneration)
    {
        if (!IsCurrentAppearanceGeneration(appearanceGeneration)
            || _actionGate.IsClaimed
            || Volatile.Read(ref _appearanceRefreshActive) > 0)
        {
            return;
        }

        // Guard-release endpoints call this helper even when no Changed event occurred.
        // Never dirty a page-specific gesture lease unless there is actual pending work.
        if (!_coordinatorRefresh.TryGetPendingRequest(
                appearanceGeneration,
                out long pendingRequestId))
        {
            return;
        }

        if (TryDeferCoordinatorRefresh())
        {
            _coordinatorRefresh.DiscardPending(
                appearanceGeneration,
                pendingRequestId);
            return;
        }

        if (_coordinatorRefresh.TrySchedulePending(appearanceGeneration))
        {
            DispatchCoordinatorRefresh(appearanceGeneration);
        }
    }

    private void DispatchCoordinatorRefresh(long appearanceGeneration)
    {
        try
        {
            if (!TryDispatchCoordinatorRefresh(
                    () => TrackPageWork(DrainCoordinatorRefreshAsync(appearanceGeneration))))
            {
                // The page may have left its dispatcher between the Changed event and this
                // post. Release scheduling ownership so a later appearance cannot inherit a
                // permanently scheduled refresh that will never execute.
                _coordinatorRefresh.ReleaseSchedule(appearanceGeneration);
                _diagnostics?.Record(DiagnosticArea, NativeProblemOperation.Refresh, NativeProblemOutcome.DispatchRejected);
            }
        }
        catch
        {
            _coordinatorRefresh.ReleaseSchedule(appearanceGeneration);
            throw;
        }
    }

    protected virtual bool TryDispatchCoordinatorRefresh(Action action)
        => Dispatcher.Dispatch(action);

    private async Task DrainCoordinatorRefreshAsync(long appearanceGeneration)
    {
        using var diagnostic = _diagnostics?.Begin(DiagnosticArea, NativeProblemOperation.Refresh);
        try
        {
            if (!IsCurrentAppearanceGeneration(appearanceGeneration)
                || _actionGate.IsClaimed
                || Volatile.Read(ref _appearanceRefreshActive) > 0)
            {
                return;
            }

            if (!_coordinatorRefresh.TryGetPendingRequest(
                    appearanceGeneration,
                    out long pendingRequestId))
            {
                return;
            }

            if (TryDeferCoordinatorRefresh())
            {
                _coordinatorRefresh.DiscardPending(
                    appearanceGeneration,
                    pendingRequestId);
                return;
            }
            if (!_coordinatorRefresh.TryTakePending(appearanceGeneration))
            {
                return;
            }

            Refresh();
            if (IsCurrentAppearanceGeneration(appearanceGeneration))
            {
                await ShowActiveDialogAsync();
            }
            diagnostic?.Finish();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            diagnostic?.Fail(ex);
            if (IsCurrentAppearanceGeneration(appearanceGeneration))
            {
                await DisplayAlertAsync("Chummer", GetOperationFailureText(ex), "OK");
            }
        }
        finally
        {
            // Release this exact generation before checking guards again. If an action or
            // appearance endpoint raced the rejected drain while it still owned scheduling,
            // this post-release check observes the retained dirty state and schedules it.
            _coordinatorRefresh.ReleaseSchedule(appearanceGeneration);
            TryScheduleCoordinatorRefresh(Volatile.Read(ref _appearanceGeneration));
        }
    }

    private async Task NotifyPlayReviewSafeMomentAsync(
        bool signalMeaningfulSuccess,
        CancellationToken cancellationToken = default)
    {
        IPlayReviewService? review = IPlatformApplication.Current?.Services
            .GetService<IPlayReviewService>();
        if (review is null)
        {
            return;
        }

        if (signalMeaningfulSuccess)
        {
            // Evidence comes from an actual workspace/revision transition, never from
            // page appearance or a merely non-throwing picker/navigation callback.
            review.SignalMeaningfulSuccess();
        }

        PlayReviewSafetyContext safety = PlayReviewSafety.Capture(Coordinator);
        if (!safety.IsSafe)
        {
            return;
        }

        await review.TryRequestAtSafeMomentAsync(safety, cancellationToken);
    }

    private PlayReviewMeaningfulState CapturePlayReviewMeaningfulState()
        => new(
            Coordinator.State.WorkspaceId?.Value,
            Coordinator.State.ContentRevision,
            Coordinator.State.SavedRevision);

    private readonly record struct PlayReviewMeaningfulState(
        string? WorkspaceId,
        long ContentRevision,
        long SavedRevision);
}
