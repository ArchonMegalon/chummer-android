namespace Chummer.Android.Native;

/// <summary>Coalesces allocation gestures; persistence still uses the issued Core preview and confirm.</summary>
public abstract class CreationAutosavePage : NativePageBase
{
    protected readonly record struct SaveResult(bool Saved, string? Error = null, bool RequiresReopen = false);
    private CancellationTokenSource? _delay;
    private Task<bool>? _saving;
    private bool _dirty;
    private bool _requiresReopen;
    private bool _dragging;
    private Func<bool>? _gestureCurrent;
    private bool _gestureRefreshPending;
    private bool _navigating;
    private bool _navigationRefreshPending;
    private View? _editor;
    private Label? _status;
    private Button? _next;
    private Button? _openRunnerList;
    private readonly Func<bool> _sameRunnerOwner;
    private Func<bool>? _recoveryContextCurrent;
    private bool _openingRunnerList;
    private string _statusMessage = string.Empty;
    private bool _statusError;
    private bool _statusBusy;
    private string? _allocationFeedback;
    protected bool IsSaving => _saving is { IsCompleted: false };
    protected bool CanEditAllocation => !IsSaving && !_requiresReopen && !_navigating;
    // Re-entry may refresh a saved page, never discard a pending edit or turn
    // an uncertain write into a fresh editing session.
    protected bool CanReloadSavedAllocation => !_dirty && CanEditAllocation;

    protected void RequireReopenForContinuation(string message)
    {
        _requiresReopen = true;
        CaptureRecoveryContext();
        if (_editor is not null) _editor.IsEnabled = false;
        if (_next is not null) _next.IsEnabled = false;
        ShowStatus(message, true);
    }

    protected CreationAutosavePage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        var original = coordinator.State;
        _sameRunnerOwner = () => original.WorkspaceId is not null
            && original.Session.OwnerContext is { IsValid: true } owner
            && Coordinator.IsCareerNavigationOwnerCurrent(owner)
            && Coordinator.State.WorkspaceId == original.WorkspaceId;
    }
    protected abstract Task<SaveResult> SaveDraftAsync();
    protected abstract Task OpenNextStepAsync(long appearance);
    protected abstract bool HasSavedDraft { get; }

    protected void SetAutosaveContent(View editor, string prefix)
    {
        _editor = editor;
        _status = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _status.AutomationId = prefix + "-save-status";
        ShowStatus(PhoneStrings.Get("CreationAutosaveHelp", "Changes save automatically."));
        _next = NativeTheme.PrimaryButton(PhoneStrings.Get("CreationAutosaveContinue", "Continue"));
        _next.AutomationId = prefix + "-continue";
        async Task ContinueAsync()
        {
            if (_navigating) return;
            long appearance = CaptureAppearanceGeneration();
            _navigating = true;
            _next.IsEnabled = false;
            try
            {
                if (await FlushAutosaveAsync(ensureSaved: true) && IsCurrentAppearanceGeneration(appearance))
                {
                    _next.Text = CreationFlowStrings.Get("Qualities.Review.OpeningNext", "Opening the next step…");
                    _next.IsEnabled = false;
                    if (_editor is not null) _editor.IsEnabled = false;
                    await OpenNextStepAsync(appearance);
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (IsCurrentAppearanceGeneration(appearance))
                    ShowStatus(PhoneStrings.Get("CreationAutosaveNextFailed", "Saved. Could not open the next step. Try Continue again."), true);
            }
            finally { FinishNavigation(appearance); }
        }
        _next.Clicked += async (_, _) => await ContinueAsync();
        var footer = new VerticalStackLayout { Padding = new Thickness(20, 6, 20, 12), Spacing = 4 };
        footer.Add(_status);
        footer.Add(_next);
        var openRunnerList = NativeTheme.SecondaryButton(
            PhoneStrings.Get("CreationAutosaveOpenRunnerList", "Open runner list"));
        _openRunnerList = openRunnerList;
        openRunnerList.AutomationId = prefix + "-open-runner-list";
        openRunnerList.Clicked += async (_, _) => await OpenRunnerListAsync(openRunnerList);
        footer.Add(openRunnerList);
        UpdateRecoveryAction();
        var layout = new Grid { RowDefinitions = new() { new(GridLength.Star), new(GridLength.Auto) } };
        layout.Add(editor);
        layout.Add(footer, 0, 1);
        Content = WithReviewNavigation(layout, () => !_navigating);
        SetReviewNavigationNext(_next, ContinueAsync);
    }

    protected void DraftChanged()
    {
        if (!CanEditAllocation) return;
        _allocationFeedback = null;
        _dirty = true;
        ShowStatus(PhoneStrings.Get("CreationAutosavePending", "Not saved yet…"));
        ScheduleSave();
    }

    protected void BeginAllocationGesture()
    {
        if (!CanEditAllocation) return;
        var original = Coordinator.State;
        var appearance = CaptureAppearanceGeneration();
        _gestureCurrent = () => IsCurrentAppearanceGeneration(appearance) && _sameRunnerOwner()
            && Coordinator.State.DisplayOwnerContext == original.DisplayOwnerContext
            && ReferenceEquals(Coordinator.State.Session, original.Session)
            && Coordinator.State.ContentRevision == original.ContentRevision;
        _dragging = true;
        _delay?.Cancel();
    }

    protected void EndAllocationGesture()
    {
        if (!_dragging) return;
        bool refresh = _gestureRefreshPending;
        ClearGesture();
        if (_dirty) ScheduleSave();
        if (refresh && CanEditAllocation) Refresh();
    }

    private void ClearGesture()
    {
        _dragging = false;
        _gestureCurrent = null;
        _gestureRefreshPending = false;
    }

    private void ScheduleSave() => _ = ScheduleSaveAsync();

    private async Task ScheduleSaveAsync()
    {
        _delay?.Cancel();
        if (_dragging || !_dirty || _requiresReopen) return;
        using var delay = new CancellationTokenSource();
        _delay = delay;
        try
        {
            await Task.Delay(800, delay.Token);
            if (!delay.IsCancellationRequested) await FlushAutosaveAsync();
        }
        catch (OperationCanceledException) when (delay.IsCancellationRequested) { }
        finally { if (ReferenceEquals(_delay, delay)) _delay = null; }
    }

    internal Task<bool> FlushAutosaveAsync(bool ensureSaved = false)
    {
        _delay?.Cancel();
        if (IsSaving) return _saving!;
        if (_requiresReopen) return Task.FromResult(false);
        if (!_dirty && (!ensureSaved || HasSavedDraft)) return Task.FromResult(true);
        // Publish the single-flight task before entering any synchronous callback.
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _saving = completion.Task;
        _ = SaveAsync(completion);
        return completion.Task;
    }

    private async Task SaveAsync(TaskCompletionSource<bool> completion)
    {
        long appearance = CaptureAppearanceGeneration();
        if (_editor is not null) _editor.IsEnabled = false;
        if (_next is not null) _next.IsEnabled = false;
        ShowStatus(PhoneStrings.Get("CreationAutosaveSaving", "Saving…"), busy: true);
        SaveResult result;
        try { result = await SaveDraftAsync(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // An unexpected failure might follow a durable write. Never replay it.
            result = new(false, RequiresReopen: true);
        }
        _requiresReopen = result.RequiresReopen;
        if (_requiresReopen) CaptureRecoveryContext();
        _dirty = !result.Saved;
        ShowStatus(result.RequiresReopen
            ? PhoneStrings.Get("CreationAutosaveReopen", "Save could not be verified. Reopen this runner before editing again.")
            : result.Saved ? PhoneStrings.Get("CreationAutosaveSaved", "Saved")
            : !string.IsNullOrWhiteSpace(result.Error) ? result.Error
            : PhoneStrings.Get("CreationAutosaveFailed", "Not saved. Check your choices and try again."), !result.Saved);
        // Complete persistence before refreshing. A retired appearance never opens a page.
        _saving = null;
        UpdateRecoveryAction();
        if (_editor is not null) _editor.IsEnabled = !_requiresReopen;
        if (_next is not null) _next.IsEnabled = !_requiresReopen;
        try
        {
            if (result.Saved && IsCurrentAppearanceGeneration(appearance)) Refresh();
        }
        finally { completion.TrySetResult(result.Saved); }
    }

    // A refused gesture leaves the last accepted draft intact. Explain it in
    // the fixed footer, never below the slider's scrolling viewport. Saving
    // and failed/uncertain writes take precedence over this local feedback.
    protected void ShowAllocationFeedback(string? message)
    {
        _allocationFeedback = string.IsNullOrWhiteSpace(message) ? null : message;
        RenderStatus();
    }

    private void ShowStatus(string message, bool error = false, bool busy = false)
    {
        _statusMessage = message;
        _statusError = error;
        _statusBusy = busy;
        RenderStatus();
    }

    private void RenderStatus()
    {
        UpdateRecoveryAction();
        if (_status is null) return;
        bool refusal = !_statusError && !_statusBusy && _allocationFeedback is not null;
        _status.Text = refusal ? _allocationFeedback : _statusMessage;
        NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, _statusError || refusal ? NativeTheme.Danger : NativeTheme.Muted);
    }

    private void CaptureRecoveryContext()
    {
        var original = Coordinator.State;
        _recoveryContextCurrent = () => _sameRunnerOwner()
            && ReferenceEquals(Coordinator.State.Session, original.Session)
            && Coordinator.State.ContentRevision == original.ContentRevision
            && Coordinator.State.SavedRevision == original.SavedRevision;
    }

    private void UpdateRecoveryAction()
    {
        if (_openRunnerList is null) return;
        _openRunnerList.IsVisible = _requiresReopen;
        _openRunnerList.IsEnabled = _requiresReopen && !IsSaving && !_navigating
            && _recoveryContextCurrent?.Invoke() == true;
        _openRunnerList.Text = _openingRunnerList
            ? PhoneStrings.Get("CreationAutosaveOpeningRunnerList", "Opening runner list…")
            : PhoneStrings.Get("CreationAutosaveOpenRunnerList", "Open runner list");
    }

    private async Task OpenRunnerListAsync(Button button)
    {
        long appearance = CaptureAppearanceGeneration();
        bool Current() => IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(button, _openRunnerList)
            && _requiresReopen && _recoveryContextCurrent?.Invoke() == true;
        if (_navigating || IsSaving || !Current())
        {
            UpdateRecoveryAction();
            return;
        }
        var shell = Shell.Current;
        if (shell is null || !ReferenceEquals(shell.CurrentPage, this)
            || Navigation.ModalStack.Count != 0) return;
        _navigating = _openingRunnerList = true;
        ShowStatus(PhoneStrings.Get("CreationAutosaveOpeningRunnerList", "Opening runner list…"), busy: true);
        try
        {
            // Let the busy state render, then recheck the exact view/owner/revision.
            // Runners owns its normal named rows and guarded open operation. This
            // page must never re-confirm, select a runner, or discard a draft.
            await Task.Yield();
            if (!Current() || !ReferenceEquals(shell.CurrentPage, this)) return;
            await shell.GoToAsync(PhoneShellRoutes.RunnersAbsolute, animate: false);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Keep the uncertain allocation locked; the list action alone can retry.
        }
        finally
        {
            _openingRunnerList = false;
            if (IsCurrentAppearanceGeneration(appearance) && ReferenceEquals(shell.CurrentPage, this))
                ShowStatus(PhoneStrings.Get("CreationAutosaveRunnerListFailed",
                    "The runner list could not be opened. Try Open runner list again."), true);
            FinishNavigation(appearance);
        }
    }

    protected override bool TryDeferCoordinatorRefresh()
    {
        UpdateRecoveryAction();
        // Replacing a slider mid-drag can detach its completion callback. Keep
        // it alive only for the same appearance, owner, session and revision.
        if (_dragging)
        {
            if (CanEditAllocation && _gestureCurrent?.Invoke() == true)
            {
                _gestureRefreshPending = true;
                return true;
            }
            ClearGesture();
        }
        // A next-step recovery can commit a new revision before navigation.
        // Do not render the old editor as invalid in that short interval.
        // If navigation stays here (cancel/error/owner change), refresh once
        // after the operation; admission checks still run on every action.
        if (_navigating) _navigationRefreshPending = true;
        return IsSaving || _navigating;
    }

    private void FinishNavigation(long appearance)
    {
        _navigating = false;
        bool refresh = _navigationRefreshPending;
        _navigationRefreshPending = false;
        if (_editor is not null) _editor.IsEnabled = !_requiresReopen;
        if (_next is not null)
        {
            _next.Text = PhoneStrings.Get("CreationAutosaveContinue", "Continue");
            _next.IsEnabled = !_requiresReopen;
        }
        UpdateRecoveryAction();
        if (refresh && IsCurrentAppearanceGeneration(appearance)) Refresh();
    }

    protected override void OnDisappearing()
    {
        ClearGesture();
        // Flush the original, owner-bound edit on departure too; never cancel an admitted write.
        if (!_requiresReopen) _ = FlushAutosaveAsync();
        ShowAllocationFeedback(null);
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed()
    {
        if (_navigating) return true;
        if (_requiresReopen || (!_dirty && !IsSaving)) return base.OnBackButtonPressed();
        _ = LeaveAfterSaveAsync();
        return true;
    }

    private async Task LeaveAfterSaveAsync()
    {
        if (_navigating) return;
        _navigating = true;
        long appearance = CaptureAppearanceGeneration();
        try
        {
            if (await FlushAutosaveAsync() && IsCurrentAppearanceGeneration(appearance)
                && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PopAsync();
        }
        finally { FinishNavigation(appearance); }
    }
}
