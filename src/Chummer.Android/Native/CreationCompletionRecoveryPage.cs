namespace Chummer.Android.Native;

// Cold recovery has no proposal, Apply command or discard path.
internal sealed class CreationCompletionRecoveryPage : ContentPage
{
    private readonly RunnerSessionCoordinator _coordinator;
    private readonly VerticalStackLayout _body = new() { Padding = 20, Spacing = 16 };
    private ColdCompletionReadback? _observed;
    private bool _visible, _busy, _navigationFailed;
    private CancellationTokenSource? _operationLifetime;
    private ActivityIndicator? _spinner;
    private Label? _loadingStatus;
    private Func<bool>? _operationContextCurrent;
    private long _appearance, _observedSelection;

    internal CreationCompletionRecoveryPage(RunnerSessionCoordinator coordinator)
    {
        _coordinator = coordinator;
        Title = CreationCompletionPage.Copy("SaveStatus.Title", "Save status");
        NativeTheme.BindColor(this, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, NativeTheme.Paper);
        Content = new ScrollView { Content = _body };
    }
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_visible) return;
        _visible = true;
        _appearance++;
        _coordinator.Changed += Changed;
        if (_busy) Render();
        await CheckAsync();
    }
    protected override void OnDisappearing()
    {
        _visible = false;
        _appearance++;
        _operationLifetime?.Cancel();
        StopLoadingFeedback();
        _coordinator.Changed -= Changed;
        base.OnDisappearing();
    }
    private void Changed(object? sender, EventArgs args)
    {
        long appearance = _appearance;
        Dispatcher.Dispatch(() =>
        {
            if (!_visible || appearance != _appearance) return;
            if (_operationContextCurrent?.Invoke() == false)
            {
                _operationLifetime?.Cancel();
                StopLoadingFeedback();
            }
            if (_observed is { } read && !CanDisplayObserved(read))
            {
                _observed = null;
                _operationLifetime?.Cancel();
                StopLoadingFeedback();
            }
            Render();
        });
    }
    private async Task CheckAsync()
    {
        if (!_visible || _busy) return;
        long appearance = _appearance;
        using var lifetime = new CancellationTokenSource();
        _operationLifetime = lifetime;
        var display = _coordinator.State;
        long selection = _coordinator.SaveFeedbackContext.Selection;
        bool ContextCurrent()
        {
            var current = _coordinator.State;
            return _coordinator.SaveFeedbackContext.Selection == selection
                && current.Session.OwnerContext == display.Session.OwnerContext
                && current.DisplayOwnerContext == display.DisplayOwnerContext
                && current.WorkspaceId == display.WorkspaceId
                && current.Session.ActiveWorkspaceId == display.WorkspaceId;
        }
        _operationContextCurrent = ContextCurrent;
        _busy = true;
        _navigationFailed = false;
        _observed = null;
        Render();
        ColdCompletionReadback? observed = null;
        try
        {
            // Let the spinner paint before any synchronous read/projection work.
            await Task.Delay(50, lifetime.Token);
            // A delayed check belongs to the original selection, including A -> B -> A.
            // Do not let a queued Changed notification retarget it to another runner.
            if (ContextCurrent())
                observed = await _coordinator.RecoverColdCompletionAsync(lifetime.Token);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { }
        finally
        {
            StopLoadingFeedback();
            _operationLifetime = null;
            _operationContextCurrent = null;
            _busy = false;
        }
        if (!_visible) return;
        if (appearance != _appearance)
        {
            // Reappearance joined the busy read. Give the current visible generation
            // its own check after that read completes; never render its stale result.
            await CheckAsync();
            return;
        }
        _observed = !lifetime.IsCancellationRequested && ContextCurrent() ? observed : null;
        _observedSelection = selection;
        Render();
    }

    private bool CanDisplayObserved(ColdCompletionReadback observed)
        => _coordinator.SaveFeedbackContext.Selection == _observedSelection
            && _coordinator.State.Session.ActiveWorkspaceId?.Value == observed.Custody.Workspace
            && _coordinator.CanDisplayColdCompletion(observed);
    private void StopLoadingFeedback()
    {
        if (_spinner is not null) _spinner.IsRunning = _spinner.IsVisible = false;
        if (_loadingStatus is not null) _loadingStatus.IsVisible = false;
        _spinner = null;
        _loadingStatus = null;
    }

    private void Render()
    {
        StopLoadingFeedback();
        _body.Clear();
        var observed = _observed;
        bool confirmed = observed is not null && CanDisplayObserved(observed);
        _body.Add(NativeTheme.Body(confirmed
            ? observed!.Custody.Draft
                ? CreationCompletionPage.Copy("Draft.Saved", "Your suggestions are saved in Creation. Continue editing your saved draft; you can finish again later.")
                : CreationCompletionPage.Copy("Saved", "Your changes are saved. Continue to your saved Career runner.")
            : CreationCompletionPage.Copy("Unknown", "We haven’t confirmed whether your last changes were saved. Check save status to find out.")));
        if (_busy && _operationLifetime?.IsCancellationRequested == false)
        {
            string status = confirmed
                ? observed!.Custody.Draft
                    ? WizardStrings.Get("Creation.Completion.Draft.Opening", "Opening your saved draft…")
                    : WizardStrings.Get("Creation.Completion.Opening", "Opening your saved runner…")
                : WizardStrings.Get("Creation.Completion.Checking", "Checking your last save…");
            _spinner = NativeTheme.LoadingIndicator("creation-completion-cold-loading", status);
            _body.Add(_spinner);
            _loadingStatus = NativeTheme.Body(status, NativeTheme.Muted);
            _loadingStatus.AutomationId = "creation-completion-cold-loading-status";
            SemanticProperties.SetDescription(_loadingStatus, status);
            _body.Add(_loadingStatus);
        }
        if (_navigationFailed && confirmed)
            _body.Add(NativeTheme.Body(WizardStrings.Get("Creation.Completion.OpenFailed",
                "Your changes are saved, but opening did not finish. Try Continue again or check save status."), NativeTheme.Danger));
        var action = NativeTheme.PrimaryButton(confirmed
            ? observed!.Custody.Draft
                ? CreationCompletionPage.Copy("Draft.Continue", "Continue editing saved draft")
                : CreationCompletionPage.Copy("Continue", "Continue to saved runner")
            : CreationCompletionPage.Copy("CheckResult", "Check save status"));
        action.HeightRequest = -1;
        action.MinimumHeightRequest = 50;
        action.LineBreakMode = LineBreakMode.WordWrap;
        action.AutomationId = "creation-completion-cold-continue";
        action.IsEnabled = _visible && !_busy;
        long appearance = _appearance;
        action.Clicked += async (_, _) =>
        {
            if (!_visible || _busy || appearance != _appearance) return;
            if (!confirmed) { await CheckAsync(); return; }
            using var lifetime = new CancellationTokenSource();
            _operationLifetime = lifetime;
            _operationContextCurrent = () => CanDisplayObserved(observed!);
            _busy = true;
            _navigationFailed = false;
            Render();
            try
            {
                await Task.Delay(50, lifetime.Token);
                if (!_visible || appearance != _appearance || !CanDisplayObserved(observed!)) return;
                bool opened = await _coordinator.NavigateColdCompletionAsync(observed!, async () =>
                {
                    if (!_visible || appearance != _appearance || lifetime.IsCancellationRequested
                        || !CanDisplayObserved(observed!))
                        throw new OperationCanceledException();
                    await Navigation.PopToRootAsync();
                }, pageLifetime: lifetime.Token); // Navigation may retire this page before original custody acknowledgement.
                // Do not cancel that acknowledgement with the page's loading lifetime.
                if (_visible && appearance == _appearance) _navigationFailed = !opened;
            }
            catch (OperationCanceledException)
            {
                if (_visible && appearance == _appearance && CanDisplayObserved(observed!))
                    _navigationFailed = true;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (_visible && appearance == _appearance) _navigationFailed = true;
            }
            finally
            {
                StopLoadingFeedback();
                _operationLifetime = null;
                _operationContextCurrent = null;
                _busy = false;
                if (_visible) Render();
            }
        };
        _body.Add(action);
    }
}
