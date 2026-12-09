using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class ArmorEquipmentPage : NativePageBase
{
    private readonly CharacterWorkspaceId _workspaceId;
    private readonly long _contentRevision;
    private readonly CharacterArmorEquipmentState _state;
    private readonly Switch _equipped;
    private readonly Button _save;
    private readonly Button _equipAll;
    private readonly Button _unequipAll;
    private readonly CareerSocialEntry? _entry;
    private readonly Chummer.Application.Owners.OwnerContextStamp? _owner;
    private readonly bool _career;
    private readonly Label _status;
    private readonly Label _armorTitle;
    private readonly Label _fullState;
    private readonly Border _equipmentCard;
    private readonly VerticalStackLayout _preview = new() { Spacing = 8 };
    private readonly Button _confirm;
    private readonly Button _cancel;
    private readonly Button _check;
    private readonly ActivityIndicator _activity = new();
    private readonly Label _activityText = NativeTheme.Body("");
    private Sr5BeforeRunGearFrame? _frame;
    private Sr5BeforeRunLoadoutReview? _review;
    private CancellationTokenSource? _pageLifetime;
    private bool _attempted;
    private string? _message;
    private CancellationTokenSource? _previewLifetime;
    private long _operationGeneration;
    private long? _messageRevision;
    private Activity _activityStage;

    private enum Activity { Idle, Preparing, Applying, Checking }

    private static string Text(string name, string fallback) => PhoneStrings.Get("ArmorEquipment" + name, fallback);

    public ArmorEquipmentPage(
        RunnerSessionCoordinator coordinator,
        CharacterWorkspaceId workspaceId,
        long contentRevision,
        string armorName,
        CharacterArmorEquipmentState state) : base(coordinator)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.ArmorId == Guid.Empty)
        {
            throw new ArgumentException("Armor equipment editing requires a stable armor identity.", nameof(state));
        }

        _workspaceId = workspaceId;
        _contentRevision = contentRevision;
        _state = state;
        _owner = coordinator.State.DisplayOwnerContext;
        _career = coordinator.State.Profile?.Created != false
            && string.Equals(coordinator.State.Rules?.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase);
        var entry = coordinator.CaptureBeforeRunEntry();
        _entry = entry is not null && entry.Owner == _owner
            && entry.Runner.WorkspaceId == workspaceId && entry.Runner.ContentRevision == contentRevision
            ? entry : null;
        string token = state.ArmorId.ToString("N");
        Title = Text("Title", "Armor equipment");
        AutomationId = $"armor-equipment-page-{token}";

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("Selected", "Selected armor")));
        _armorTitle = NativeTheme.Title(string.IsNullOrWhiteSpace(armorName) ? Text("Armor", "Armor") : armorName);
        body.Add(_armorTitle);
        _fullState = NativeTheme.Body(
            PhoneStrings.Format("ArmorEquipmentFullState", "Saved armor: {0} of {1} equipped. Mods and attached gear keep their equipped state.",
                state.EquippedCount, state.ArmorCount),
            NativeTheme.Muted);
        _fullState.AutomationId = $"armor-equipment-full-state-{token}";
        body.Add(_fullState);

        _equipped = NativeTheme.WithColors(new Switch
        {
            IsToggled = state.Equipped,
            AutomationId = $"armor-equipment-toggle-{token}",
            OnColor = NativeTheme.Signal
        }, global::Microsoft.Maui.Controls.Switch.OnColorProperty);
        Grid row = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        row.Add(NativeTheme.FieldLabel(Text("Equipped", "Equipped")), 0, 0);
        SemanticProperties.SetDescription(_equipped, Text("Equipped", "Equipped"));
        row.Add(_equipped, 1, 0);
        _equipmentCard = NativeTheme.Card(row);
        body.Add(_equipmentCard);

        _save = NativeTheme.PrimaryButton(Text("Save", "Save equipped state"));
        _save.AutomationId = $"armor-equipment-save-{token}";
        _save.Clicked += async (_, _) => await RunAsync(SaveSelectedAsync);
        body.Add(_save);

        _equipAll = NativeTheme.SecondaryButton(Text("EquipAll", "Equip all armor"));
        _equipAll.AutomationId = $"armor-equipment-equip-all-{token}";
        _equipAll.Clicked += async (_, _) => await RunAsync(
            () => ApplyAsync(CharacterArmorEquipmentAction.EquipAll));
        body.Add(_equipAll);

        _unequipAll = NativeTheme.SecondaryButton(Text("UnequipAll", "Unequip all armor"));
        _unequipAll.AutomationId = $"armor-equipment-unequip-all-{token}";
        _unequipAll.Clicked += async (_, _) => await RunAsync(
            () => ApplyAsync(CharacterArmorEquipmentAction.UnequipAll));
        body.Add(_unequipAll);

        _activity.AutomationId = $"armor-equipment-activity-{token}";
        _activityText.AutomationId = $"armor-equipment-activity-text-{token}";
        body.Add(_activity);
        body.Add(_activityText);
        _status = NativeTheme.Body("");
        _status.AutomationId = $"armor-equipment-status-{token}";
        body.Add(_status);
        body.Add(_preview);
        _confirm = NativeTheme.PrimaryButton(Text("Confirm", "Confirm and save equipment"));
        _confirm.AutomationId = $"armor-equipment-confirm-{token}";
        _confirm.Clicked += async (_, _) => await RunAsync(ConfirmAsync);
        body.Add(_confirm);
        _cancel = NativeTheme.SecondaryButton(Text("Cancel", "Cancel review"));
        _cancel.AutomationId = $"armor-equipment-cancel-{token}";
        // Read-only preparation can be canceled while the page action gate is held.
        // Confirmed writes remain protected by the original-command journal.
        _cancel.Clicked += (_, _) => CancelReview();
        body.Add(_cancel);
        _check = NativeTheme.SecondaryButton(Text("Check", "Check previous save"));
        _check.AutomationId = $"armor-equipment-check-{token}";
        _check.Clicked += async (_, _) => await RunAsync(CheckAsync);
        body.Add(_check);

        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();
    protected override void OnPageActionAvailabilityChanged() => RefreshEnabledState();
    protected override string GetOperationFailureText(Exception error) =>
        Text("Failure", "Equipment could not be updated. Reopen armor equipment and try again.");

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        EndPreview();
        _pageLifetime?.Cancel();
        _pageLifetime?.Dispose();
        _pageLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _message = null;
        _messageRevision = null;
        return Task.CompletedTask;
    }

    protected override void OnDisappearing()
    {
        EndPreview();
        _pageLifetime?.Cancel();
        _pageLifetime?.Dispose();
        _pageLifetime = null;
        base.OnDisappearing();
    }

    private void EndPreview()
    {
        ++_operationGeneration;
        _previewLifetime?.Cancel();
        _activityStage = Activity.Idle;
        _review = null;
        _preview.Clear();
    }

    private bool Current() => _pageLifetime is { IsCancellationRequested: false }
        && Navigation.ModalStack.Count == 0
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    private CancellationToken PageToken => _pageLifetime?.Token ?? new CancellationToken(true);
    private bool SameRunner() => Coordinator.State.WorkspaceId == _workspaceId
        && Coordinator.State.DisplayOwnerContext == _owner
        && (!_career || _entry is not null && Coordinator.IsBeforeRunEntryCurrent(_entry, requireRevision: false));
    private bool RevisionCurrent() => SameRunner() && Coordinator.State.ContentRevision == _contentRevision
        && (!_career || _entry is not null && Coordinator.IsBeforeRunEntryCurrent(_entry));
    private bool CanPublish(long generation, CancellationToken token, bool requireRevision = true) =>
        generation == _operationGeneration && !token.IsCancellationRequested && Current()
        && (requireRevision ? RevisionCurrent() : SameRunner());

    private long BeginActivity(Activity activity)
    {
        _message = null;
        _messageRevision = null;
        _activityStage = activity;
        long generation = ++_operationGeneration;
        RefreshEnabledState();
        return generation;
    }

    private void FinishActivity(long generation)
    {
        if (generation != _operationGeneration) return;
        _activityStage = Activity.Idle;
        RefreshEnabledState();
    }

    private void CancelReview()
    {
        if (!Current() || !RevisionCurrent() || _attempted
            || (_activityStage != Activity.Preparing && (IsPageActionRunning || _review is null))) return;
        EndPreview();
        _frame = null;
        _message = Text("Canceled", "Review canceled. Equipment is unchanged. You can edit again.");
        RefreshEnabledState();
    }

    private void RefreshEnabledState()
    {
        bool sameRunner = SameRunner();
        bool current = RevisionCurrent();
        _armorTitle.IsVisible = _fullState.IsVisible = _equipmentCard.IsVisible = sameRunner;
        if (!sameRunner || !current && _activityStage != Activity.Applying)
        {
            _review = null;
            _preview.Clear();
        }
        if (!sameRunner)
        {
            // Never carry an old account's result or error into the new view.
            _message = null;
            _messageRevision = null;
        }
        bool editable = current && !IsPageActionRunning && _activityStage == Activity.Idle
            && !_attempted && _review is null && _frame?.Retained is null;
        _equipped.IsEnabled = editable;
        _save.IsEnabled = editable;
        _equipAll.IsEnabled = editable && _state.CanEquipAll;
        _unequipAll.IsEnabled = editable && _state.CanUnequipAll;
        _confirm.IsVisible = _review?.Command is not null;
        _confirm.IsEnabled = current && !IsPageActionRunning && !_attempted;
        _cancel.IsVisible = _review is not null || _activityStage is Activity.Preparing or Activity.Applying;
        _cancel.IsEnabled = current && !_attempted
            && (_activityStage == Activity.Preparing || !IsPageActionRunning && _review is not null);
        _check.IsVisible = _career;
        _check.IsEnabled = sameRunner && !IsPageActionRunning && _activityStage == Activity.Idle;

        string stage = _activityStage switch
        {
            Activity.Preparing => Text("Preparing", "Preparing equipment review…"),
            Activity.Applying => Text("Applying", "Saving confirmed equipment change…"),
            Activity.Checking => Text("Checking", "Checking previous equipment save…"),
            _ => ""
        };
        bool busy = sameRunner && (current || _activityStage is Activity.Applying or Activity.Checking)
            && _activityStage != Activity.Idle;
        _activity.IsVisible = _activity.IsRunning = busy;
        _activityText.IsVisible = busy;
        _activityText.Text = busy ? stage : "";
        SemanticProperties.SetDescription(_activity, busy ? stage : "");
        SemanticProperties.SetDescription(_activityText, busy ? stage : "");
        _status.Text = !sameRunner || !current && _messageRevision != Coordinator.State.ContentRevision
            ? Text("Changed", "The runner or account changed. Reopen armor equipment. Check any previous save before trying again.")
            : _activityStage switch
            {
                Activity.Preparing => Text("PreparingHint", "This may take a moment. Cancel and retry if needed. Nothing has been saved."),
                Activity.Applying => Text("ApplyingHint", "Please wait. If the result is unclear, check the previous save before making another change."),
                Activity.Checking => Text("CheckingHint", "Looking up the original change without saving again. If this fails, retry Check previous save."),
                _ => _message ?? (_attempted
                    ? Text("Uncertain", "The save result is unclear. Check previous save before making another change.")
                    : Text("Instructions", "Choose your equipment, then review and confirm the change."))
            };
        SemanticProperties.SetDescription(_status, _status.Text);
    }

    private Task SaveSelectedAsync()
    {
        if (!Current() || !RevisionCurrent() || _attempted || _review is not null) return Task.CompletedTask;
        if (_equipped.IsToggled == _state.Equipped)
        {
            if (!_career) return Navigation.PopAsync();
            _message = Text("NoChange", "Equipment is unchanged. Choose a different equipped state to review.");
            return Task.CompletedTask;
        }
        return ApplyAsync(_equipped.IsToggled
            ? CharacterArmorEquipmentAction.EquipSelected : CharacterArmorEquipmentAction.UnequipSelected);
    }

    private async Task ApplyAsync(CharacterArmorEquipmentAction action)
    {
        if (!Current() || !RevisionCurrent() || _attempted || _review is not null || _frame?.Retained is not null) return;
        if (!_career)
        {
            long legacyGeneration = BeginActivity(Activity.Applying);
            try
            {
                await Task.Yield();
                if (!CanPublish(legacyGeneration, PageToken)) return;
                await Coordinator.ApplyArmorEquipmentEditAsync(new ArmorEquipmentEditRequest(
                    _workspaceId, _contentRevision, _state.ArmorId, _state.Equipped,
                    _state.ArmorCount, _state.EquippedCount, action));
                if (!CanPublish(legacyGeneration, PageToken, requireRevision: false)) return;
                if (Coordinator.State.Error is null) await Navigation.PopAsync();
                else _message = Text("Failure", "Equipment could not be updated. Reopen armor equipment and try again.");
            }
            finally { FinishActivity(legacyGeneration); }
            return;
        }
        if (_entry is null) return;
        using var preparation = CancellationTokenSource.CreateLinkedTokenSource(PageToken);
        _previewLifetime = preparation;
        CancellationToken token = preparation.Token;
        long generation = BeginActivity(Activity.Preparing);
        try
        {
            // Publish progress before starting work, even when a cached read completes synchronously.
            await Task.Yield();
            if (!CanPublish(generation, token)) return;
            var frame = await Coordinator.PrepareBeforeRunGearAsync(_entry, token).WaitAsync(token);
            if (!CanPublish(generation, token)) return;
            _frame = frame;
            if (frame.Retained is not null || frame.Blocker is not null)
            {
                _message = frame.Retained is not null
                    ? Text("PreviousPending", "A previous equipment save needs checking. Check its result before making another change.")
                    : Text("PrepareFailed", "The review could not be prepared. Nothing was saved. Retry, or reopen armor equipment if this continues.");
                return;
            }
            var selection = new CharacterCareerLoadoutSelection(CharacterCareerLoadoutAction.ArmorEquipment, Guid.Empty)
            { Armor = new(_state.ArmorId, _state.Equipped, _state.ArmorCount, _state.EquippedCount, action) };
            var review = await Coordinator.ReviewBeforeRunLoadoutAsync(frame, selection, token).WaitAsync(token);
            if (!CanPublish(generation, token) || !Coordinator.IsBeforeRunGearCurrent(frame)) return;
            _review = review;
            _preview.Clear();
            foreach (var change in review.Review.Plan?.Changes ?? [])
            {
                _preview.Add(NativeTheme.FieldLabel(change.Before.DisplayPath));
                _preview.Add(NativeTheme.Body(PhoneStrings.Format("ArmorEquipmentBeforeAfter", "Before: {0} → After: {1}",
                    EquippedText(change.Before.Item.Equipped == true), EquippedText(change.Equipped))));
            }
            _message = review.Review.Blockers.Count > 0
                ? Text("ReviewBlocked", "This change is unavailable. Reopen armor equipment to review the current state.")
                : review.Command is null
                    ? Text("NoChange", "Equipment is unchanged. Choose a different equipped state to review.")
                    : Text("ReviewReady", "Review ready. Confirm to save all listed changes together, or cancel to keep editing. Mods and attached gear keep their equipped state.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (CanPublish(generation, token))
            {
                _frame = null;
                _review = null;
                _preview.Clear();
                _message = Text("PrepareFailed", "The review could not be prepared. Nothing was saved. Retry, or reopen armor equipment if this continues.");
            }
        }
        finally
        {
            if (ReferenceEquals(_previewLifetime, preparation)) _previewLifetime = null;
            FinishActivity(generation);
        }
    }

    private static string EquippedText(bool equipped) => equipped
        ? Text("Equipped", "Equipped") : Text("Unequipped", "Unequipped");

    private async Task ConfirmAsync()
    {
        if (!Current() || !RevisionCurrent() || _attempted || _frame is not { } frame
            || _review?.Command is not { } command || !Coordinator.IsBeforeRunGearCurrent(frame)) return;
        _attempted = true;
        CancellationToken token = PageToken;
        long generation = BeginActivity(Activity.Applying);
        try
        {
            await Task.Yield();
            if (!CanPublish(generation, token)) return;
            var result = await Coordinator.CommitBeforeRunGearAsync(frame, command, token,
                () => CanPublish(generation, token));
            if (CanPublish(generation, token, requireRevision: false)) ShowResolution(result);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (CanPublish(generation, token, requireRevision: false))
            {
                _messageRevision = Coordinator.State.ContentRevision;
                _message = Text("Uncertain", "The save result is unclear. Check previous save before making another change.");
            }
        }
        finally { FinishActivity(generation); }
    }

    private void ShowResolution(Sr5BeforeRunGearResolution result)
    {
        _messageRevision = Coordinator.State.ContentRevision;
        _message = !result.Resolved
            ? Text("Uncertain", "The save result is unclear. Check previous save before making another change.")
            : result.Applied
                ? Text("Saved", "The confirmed equipment change was saved. Reopen the runner to see the current equipped state.")
                : Text("NotSaved", "The change was not saved. Reopen armor equipment to review the current state.");
    }

    private async Task CheckAsync()
    {
        if (!Current() || !SameRunner() || _entry is null || Coordinator.CaptureBeforeRunEntry() is not { } current
            || current.Owner != _entry.Owner || !current.Runner.SameSelection(_entry.Runner)) return;
        // A fresh revision authorizes lookup only, never replacement of the editor's original intent.
        CancellationToken token = PageToken;
        long generation = BeginActivity(Activity.Checking);
        _review = null;
        _preview.Clear();
        try
        {
            await Task.Yield();
            if (!CanPublish(generation, token, requireRevision: false)) return;
            var frame = await Coordinator.PrepareBeforeRunGearAsync(current, token);
            if (!CanPublish(generation, token, requireRevision: false) || !Coordinator.IsBeforeRunGearCurrent(frame)) return;
            _frame = frame;
            if (frame.Retained is not null)
            {
                _attempted = true;
                var result = await Coordinator.ResolveBeforeRunGearAsync(frame, token);
                if (CanPublish(generation, token, requireRevision: false)) ShowResolution(result);
            }
            else
            {
                _messageRevision = Coordinator.State.ContentRevision;
                _message = frame.Blocker is not null
                    ? Text("CheckFailed", "The previous save could not be checked. Retry Check previous save; do not save the change again.")
                    : Text("NoPrevious", "No pending equipment save was found. Reopen armor equipment to see the current state.");
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (CanPublish(generation, token, requireRevision: false))
            {
                _messageRevision = Coordinator.State.ContentRevision;
                _message = Text("CheckFailed", "The previous save could not be checked. Retry Check previous save; do not save the change again.");
            }
        }
        finally { FinishActivity(generation); }
    }
}
