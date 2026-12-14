using Chummer.Presentation.Overview;
using System.Globalization;
using System.Runtime.CompilerServices;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
using Chummer.Android.Proof;
#endif

[assembly: InternalsVisibleTo("Chummer.Android.Native.InteractionTests")]

namespace Chummer.Android.Native;

public sealed class NativeDialogPage : ContentPage
{
    private const string CreateCharacterActionId = "create_character";
    private const string CompleteNewCharacterWorkflowActionId = "complete_new_character_workflow";
    private readonly RunnerSessionCoordinator _coordinator;
    private readonly NativeDialogInteractionGate _interactionGate = new();
    private readonly List<PendingTextField> _pendingTextFields = [];
    private readonly List<InteractiveElement> _interactiveElements = [];
    private readonly ToolbarItem _closeToolbarItem;
    private DesktopDialogState? _renderedDialog;
    private ActivityIndicator? _busyIndicator;
    private Label? _busyLabel;
    private Grid? _busyContainer;
    private Label? _newRunnerInstruction;
    private bool _interactionBusy;
    private bool _creatingRunner;
    private long _renderGeneration;

    private string InteractionBusyMessage => _creatingRunner
        ? PhoneStrings.Get("NewRunnerCreating", "Creating your runner…")
        : PhoneStrings.Get("DialogApplyingChoice", "Applying your choice… This may take a moment.");

    private sealed record PendingTextField(
        NativeDialogFieldBinding Binding,
        Func<string?> ReadValue);

    private sealed record InteractiveElement(
        VisualElement Element,
        bool EnabledWhenIdle);

    public NativeDialogPage(RunnerSessionCoordinator coordinator, DesktopDialogState dialog)
    {
        _coordinator = coordinator;
        NativeTheme.BindColor(this, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, NativeTheme.Paper);
        _closeToolbarItem = new ToolbarItem
        {
            Text = PhoneStrings.Get("Close", "Close"),
            Command = new Command(async () => await CloseAsync(updatePresenter: true))
        };
        ToolbarItems.Add(_closeToolbarItem);
        Render(dialog);
    }

    public event EventHandler? Closed;

    protected override bool OnBackButtonPressed()
    {
        _ = CloseAsync(updatePresenter: true);
        return true;
    }

    private void Render(DesktopDialogState dialog)
    {
        _renderGeneration = _interactionGate.BeginRender();
        _renderedDialog = dialog;
        _newRunnerInstruction = null;
        bool newRunner = string.Equals(dialog.Id, "dialog.new_character", StringComparison.Ordinal);
        string dialogTitle = newRunner
            ? PhoneStrings.Get("NewRunnerTitle", "New runner")
            : AndroidDialogSettingsScope.Title(dialog);
        Title = dialogTitle;
        _pendingTextFields.Clear();
        _interactiveElements.Clear();
        VerticalStackLayout body = new()
        {
            AutomationId = "dialog-surface",
            Padding = new Thickness(20, 18, 20, 32),
            Spacing = 16
        };
        body.Add(NativeTheme.Eyebrow(PhoneStrings.Get("RunnerSetup", "Runner setup")));
        body.Add(NativeTheme.Title(dialogTitle, 24));
        if (!string.IsNullOrWhiteSpace(_coordinator.State.Error))
        {
            Label errorLabel = NativeTheme.Body(_coordinator.State.Error!, NativeTheme.Danger);
            errorLabel.AutomationId = "dialog-error";
            body.Add(errorLabel);
        }
        else if (!string.IsNullOrWhiteSpace(_coordinator.State.Notice))
        {
            Label noticeLabel = NativeTheme.Body(ProjectNotice(
                dialog.Id, _coordinator.State.Notice!, _coordinator.State.Session.ActiveWorkspace?.Id.Value));
            noticeLabel.AutomationId = "dialog-notice";
            body.Add(noticeLabel);
        }
        DesktopDialogField? methodField = newRunner
            ? dialog.Fields.SingleOrDefault(field => field.Id == "newCharacterBuildMethod")
            : null;
        DesktopDialogFieldOption? selectedMethodOption = methodField?.Options?.FirstOrDefault(option =>
            string.Equals(option.Value, methodField.Value, StringComparison.Ordinal));
        string? selectedMethod = selectedMethodOption is null ? null
            : NewRunnerDialogStrings.MethodLabel(selectedMethodOption);
        string dialogMessage = newRunner && selectedMethod is not null
            ? PhoneStrings.Format("NewRunnerSelectedBuildMethod",
                "Build method: {0}. Tap Create runner to continue.", selectedMethod)
            : AndroidDialogSettingsScope.Message(dialog);
        if (!string.IsNullOrWhiteSpace(dialogMessage))
        {
            Label dialogMessageLabel = NativeTheme.Body(
                dialogMessage,
                AndroidDialogSettingsScope.IsCharacterSettings(dialog)
                    ? NativeTheme.Danger
                    : NativeTheme.Muted);
            if (newRunner)
            {
                dialogMessageLabel.AutomationId = "dialog-selected-build-method";
                dialogMessageLabel.IsVisible = !_creatingRunner;
                _newRunnerInstruction = dialogMessageLabel;
            }
            if (AndroidDialogSettingsScope.IsCharacterSettings(dialog))
            {
                dialogMessageLabel.AutomationId = "dialog-settings-experimental";
            }
            body.Add(dialogMessageLabel);
        }

        string? settingsScopeDetail = AndroidDialogSettingsScope.Detail(dialog);
        if (!string.IsNullOrWhiteSpace(settingsScopeDetail))
        {
            Label scopeLabel = NativeTheme.Body(settingsScopeDetail, NativeTheme.Muted);
            scopeLabel.AutomationId = "dialog-settings-scope";
            body.Add(NativeTheme.Card(scopeLabel));
        }

        int newRunnerActionsIndex = body.Count;
        foreach (DesktopDialogField field in dialog.Fields)
        {
            if (string.Equals(field.LayoutSlot, DesktopDialogFieldLayoutSlots.Hidden, StringComparison.Ordinal))
            {
                continue;
            }

            NativeDialogScopedField scopedField = AndroidDialogSettingsScope.Project(dialog, field);
            scopedField = NewRunnerDialogStrings.Project(dialog, field, scopedField);
            if (scopedField.IsVisible)
            {
                body.Add(CreateField(dialog.Id, _renderGeneration, field, scopedField));
            }
        }

        Grid actions = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 10,
            RowSpacing = 10
        };
        int index = 0;
        foreach (DesktopDialogAction action in dialog.Actions)
        {
            // Android uses the native New runner flow, not the desktop Origin wizard.
            if (newRunner && action.Id == "start_from_origin") continue;
            string actionLabel = newRunner && action.Id == CreateCharacterActionId
                ? PhoneStrings.Get("NewRunnerCreate", "Create runner")
                : newRunner && action.Id == "cancel" && action.Label == "Cancel"
                ? PhoneStrings.Get("Cancel", "Cancel")
                : AndroidDialogSettingsScope.ActionLabel(dialog, action);
            NativeDialogActionBinding binding = new(
                _renderGeneration,
                dialog.Id,
                action.Id,
                action.Label,
                action.IsPrimary);
            Button button = action.IsPrimary
                ? NativeTheme.PrimaryButton(actionLabel)
                : NativeTheme.SecondaryButton(actionLabel);
            button.HeightRequest = -1;
            button.MinimumHeightRequest = 50;
            button.LineBreakMode = LineBreakMode.WordWrap;
            button.AutomationId = $"dialog-action-{Token(action.Id)}";
            TrackInteractive(button, enabledWhenIdle: true);
            button.Clicked += async (_, _) => await ExecuteAsync(binding);
            actions.Add(button, index % 2, index / 2);
            index++;
        }
        int actionsInsertIndex = newRunner ? newRunnerActionsIndex : body.Count;
        if (dialog.Actions.Count > 0)
        {
            body.Insert(actionsInsertIndex, actions);
        }

        // A horizontal stack measures text at unlimited width and clips long
        // localized progress messages. Give the label the remaining phone width.
        Grid busy = new()
        {
            AutomationId = "dialog-busy",
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
            ColumnSpacing = 10,
            IsVisible = _interactionBusy,
            VerticalOptions = LayoutOptions.Center
        };
        _busyIndicator = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "dialog-busy-indicator",
            Color = NativeTheme.Signal,
            IsRunning = _interactionBusy,
            IsVisible = _interactionBusy,
            VerticalOptions = LayoutOptions.Center
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        _busyLabel = NativeTheme.Body(
            InteractionBusyMessage,
            NativeTheme.Muted);
        _busyLabel.AutomationId = "dialog-busy-label";
        _busyLabel.IsVisible = _interactionBusy;
        SemanticProperties.SetDescription(_busyLabel, _busyLabel.Text);
        busy.Add(_busyIndicator, 0);
        busy.Add(_busyLabel, 1);
        _busyContainer = busy;
        body.Insert(actionsInsertIndex, busy);

        Content = new ScrollView { Content = body };
        _closeToolbarItem.IsEnabled = !_interactionBusy;
    }

    // Translate only known transition notices for the exact active workspace.
    // Keep presenter diagnostics and arbitrary user-authored text unchanged.
    internal static string ProjectNotice(string dialogId, string notice, string? workspaceId)
    {
        if (dialogId != "dialog.new_character")
            return notice;
        if (string.IsNullOrEmpty(workspaceId))
            return PhoneStrings.RunnerNotice(notice)!;

        if (notice == $"Save or discard local changes for '{workspaceId}' before you create another dossier.")
            return PhoneStrings.Get("NewRunnerUnsavedChanges",
                "Save or discard changes to your current runner before creating another. Cancel to return to it.");
        if (notice == $"Resolve the revision conflict for '{workspaceId}' before you create another dossier.")
            return PhoneStrings.Get("NewRunnerRevisionConflict",
                "Resolve the save conflict for your current runner before creating another. Cancel to return to it.");

        return PhoneStrings.RunnerNotice(notice)!;
    }

    private View CreateField(
        string dialogId,
        long renderGeneration,
        DesktopDialogField field,
        NativeDialogScopedField scopedField)
    {
        if (NewRunnerDialogStrings.FixedSettingsDescription(dialogId, field, _renderedDialog) is { } settingsDescription)
        {
            // The profile is resolved by the build method, not selectable here.
            Label description = NativeTheme.Body(settingsDescription, NativeTheme.Muted);
            description.AutomationId = "dialog-new-runner-fixed-settings";
            return description;
        }

        VerticalStackLayout fieldLayout = new() { Spacing = 7 };
        Label label = NativeTheme.Body(scopedField.Label);
        label.FontAttributes = FontAttributes.Bold;
        fieldLayout.Add(label);
        NativeDialogFieldBinding binding = CreateFieldBinding(dialogId, renderGeneration, field);

        if (string.Equals(dialogId, "dialog.new_character.origin_wizard", StringComparison.Ordinal)
            && string.Equals(field.Id, "newCharacterOriginSummary", StringComparison.Ordinal)
            && field.IsReadOnly
            && field.IsMultiline
            && string.Equals(field.VisualKind, DesktopDialogFieldVisualKinds.Narrative, StringComparison.Ordinal))
        {
            Label help = NativeTheme.Body(
                "A suggestion from your current choices. This is not a generated or accepted Origin book.");
            fieldLayout.Add(help);
            Label summary = NativeTheme.Body(field.Value ?? string.Empty);
            summary.AutomationId = $"dialog-field-{Token(field.Id)}";
            summary.LineBreakMode = LineBreakMode.WordWrap;
            NativeDialogAccessibility.BindFieldLabel(label, summary, $"{scopedField.Label}. {summary.Text}");
            fieldLayout.Add(summary);
            return NativeTheme.Card(fieldLayout, new Thickness(14));
        }

        if (string.Equals(field.InputType, "select", StringComparison.OrdinalIgnoreCase))
        {
            IReadOnlyList<DesktopDialogFieldOption> options = scopedField.Options ?? [];
            int selectedIndex = options.ToList().FindIndex(option =>
                string.Equals(option.Value, field.Value, StringComparison.Ordinal));
            Picker picker = NativeTheme.WithColors(new Picker()
            {
                AutomationId = $"dialog-field-{Token(field.Id)}",
                Title = NewRunnerDialogStrings.PickerTitle(dialogId, field, scopedField.Label),
                ItemsSource = options.Select(static option => option.Label).ToArray(),
                SelectedIndex = selectedIndex,
                IsEnabled = !field.IsReadOnly && !_interactionBusy,
                BackgroundColor = NativeTheme.Surface,
                TextColor = NativeTheme.Text,
                HeightRequest = 52
            }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
            NativeDialogAccessibility.BindFieldLabel(label, picker, scopedField.Label);
            TrackInteractive(picker, enabledWhenIdle: !field.IsReadOnly);
            if (!field.IsReadOnly)
            {
                picker.SelectedIndexChanged += async (_, _) =>
                {
                    if (picker.SelectedIndex >= 0 && picker.SelectedIndex < options.Count)
                    {
                        await UpdateFieldAsync(binding, options[picker.SelectedIndex].Value,
                            deferUntilNativeCallbackReturns: true);
                    }
                };
            }
            fieldLayout.Add(picker);
            return NativeTheme.Card(fieldLayout, new Thickness(14));
        }

        if (string.Equals(field.InputType, "checkbox", StringComparison.OrdinalIgnoreCase))
        {
            Switch toggle = NativeTheme.ReadableSwitch();
            toggle.AutomationId = $"dialog-field-{Token(field.Id)}";
            toggle.IsToggled = bool.TryParse(field.Value, out bool enabled) && enabled;
            toggle.IsEnabled = !field.IsReadOnly && !_interactionBusy;
            NativeDialogAccessibility.BindFieldLabel(label, toggle, scopedField.Label);
            TrackInteractive(toggle, enabledWhenIdle: !field.IsReadOnly);
            if (!field.IsReadOnly)
            {
                toggle.Toggled += async (_, args) =>
                    await UpdateFieldAsync(binding, args.Value ? "true" : "false");
            }
            fieldLayout.Add(toggle);
            return NativeTheme.Card(fieldLayout, new Thickness(14));
        }

        if (field.IsMultiline)
        {
            Editor editor = NativeTheme.WithColors(new Editor()
            {
                AutomationId = $"dialog-field-{Token(field.Id)}",
                Text = field.Value,
                Placeholder = field.Placeholder,
                IsReadOnly = field.IsReadOnly,
                AutoSize = EditorAutoSizeOption.TextChanges,
                MinimumHeightRequest = 110,
                BackgroundColor = NativeTheme.Surface,
                TextColor = NativeTheme.Text
            }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Editor.TextColorProperty);
            NativeDialogAccessibility.BindFieldLabel(label, editor, scopedField.Label);
            TrackInteractive(editor, enabledWhenIdle: !field.IsReadOnly);
            if (!field.IsReadOnly)
            {
                PendingTextField pending = new(binding, () => editor.Text);
                _pendingTextFields.Add(pending);
                editor.Unfocused += async (_, _) => await UpdateFieldAsync(binding, editor.Text);
            }
            fieldLayout.Add(editor);
        }
        else
        {
            Entry entry = NativeTheme.WithColors(new Entry()
            {
                AutomationId = $"dialog-field-{Token(field.Id)}",
                Text = field.Value,
                Placeholder = field.Placeholder,
                IsReadOnly = field.IsReadOnly,
                BackgroundColor = NativeTheme.Surface,
                TextColor = NativeTheme.Text,
                Keyboard = string.Equals(field.InputType, "number", StringComparison.OrdinalIgnoreCase)
                    ? Keyboard.Numeric
                    : Keyboard.Default
            }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
            NativeDialogAccessibility.BindFieldLabel(label, entry, scopedField.Label);
            TrackInteractive(entry, enabledWhenIdle: !field.IsReadOnly);
            if (!field.IsReadOnly)
            {
                PendingTextField pending = new(binding, () => entry.Text);
                _pendingTextFields.Add(pending);
                entry.Unfocused += async (_, _) => await UpdateFieldAsync(binding, entry.Text);
            }
            fieldLayout.Add(entry);
        }

        return NativeTheme.Card(fieldLayout, new Thickness(14));
    }

    private void TrackInteractive(VisualElement element, bool enabledWhenIdle)
    {
        element.IsEnabled = enabledWhenIdle && !_interactionBusy;
        _interactiveElements.Add(new InteractiveElement(element, enabledWhenIdle));
    }

    private void SetInteractionBusy(bool busy, bool creatingRunner = false)
    {
        bool announceCreation = busy && creatingRunner && !_creatingRunner;
        _interactionBusy = busy;
        _creatingRunner = busy && creatingRunner;
        if (_newRunnerInstruction is not null)
        {
            _newRunnerInstruction.IsVisible = !_creatingRunner;
        }
        if (_busyContainer is not null)
        {
            _busyContainer.IsVisible = busy;
        }
        _closeToolbarItem.IsEnabled = !busy;
        foreach (InteractiveElement interactive in _interactiveElements)
        {
            interactive.Element.IsEnabled = interactive.EnabledWhenIdle && !busy;
        }

        if (_busyIndicator is not null)
        {
            _busyIndicator.IsVisible = busy;
            _busyIndicator.IsRunning = busy;
        }
        if (_busyLabel is not null)
        {
            _busyLabel.Text = InteractionBusyMessage;
            SemanticProperties.SetDescription(_busyLabel, _busyLabel.Text);
            _busyLabel.IsVisible = busy;
        }
        if (announceCreation)
        {
            // The visual feedback and runner creation also work without a screen reader.
            try { Microsoft.Maui.Accessibility.SemanticScreenReader.Default.Announce(InteractionBusyMessage); }
            catch (NotImplementedException) { }
            catch (FeatureNotSupportedException) { }
        }
    }

    private static async Task YieldBusyFrameAsync()
    {
        await Task.Yield();
    }

    private static string Token(string value)
        => new(value.Trim().ToLowerInvariant().Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray());

    private static NativeDialogFieldBinding CreateFieldBinding(
        string dialogId,
        long renderGeneration,
        DesktopDialogField field)
        => new(
            renderGeneration,
            dialogId,
            field.Id,
            field.Label,
            field.Placeholder,
            field.InputType,
            field.IsMultiline,
            field.IsReadOnly,
            field.LayoutSlot,
            field.VisualKind,
            OptionsSignature(field.Options));

    private static string OptionsSignature(IReadOnlyList<DesktopDialogFieldOption>? options)
        => string.Concat((options ?? []).Select(static option =>
            $"{option.Value.Length}:{option.Value}{option.Label.Length}:{option.Label};"));

    private Task UpdateFieldAsync(
        NativeDialogFieldBinding binding,
        string? value,
        bool deferUntilNativeCallbackReturns = false)
        => _interactionGate.RunFieldUpdateAsync(binding.RenderGeneration, async () =>
        {
            // Android's Picker dismisses its native popup after raising the selection
            // callback. Replacing Content inside that callback disconnects the Picker
            // before dismissal and can leave its input channel swallowing every tap.
            // Enqueue first to retain selection-before-submit ordering, then let the
            // native callback unwind before updating or replacing any controls.
            if (deferUntilNativeCallbackReturns)
            {
                await Task.Yield();
            }
            try
            {
                DesktopDialogState? previous = _coordinator.State.ActiveDialog;
                if (!TryResolveActiveField(binding, out DesktopDialogField field)
                    || string.Equals(field.Value, value, StringComparison.Ordinal))
                {
                    return;
                }

                if (deferUntilNativeCallbackReturns && previous?.Id == "dialog.new_character")
                {
                    // A Picker rebuild must not lose text that has not delivered
                    // Unfocused yet. Keep identity edits before changing method.
                    await CommitPendingTextFieldsCoreAsync();
                    if (!TryResolveActiveField(binding, out _))
                    {
                        return;
                    }
                    previous = _coordinator.State.ActiveDialog;
                }

                await _coordinator.UpdateDialogFieldAsync(binding.FieldId, value);
                DesktopDialogState? next = _coordinator.State.ActiveDialog;
                if (next is not null && RequiresStructuralRerender(previous, next, binding.FieldId))
                {
                    Render(next);
                }
            }
            catch (Exception ex)
            {
                await HandleInteractionFailureAsync(ex);
            }
        });

    private async Task CommitPendingTextFieldsCoreAsync()
    {
        PendingTextField[] pending = _pendingTextFields.ToArray();
        foreach (PendingTextField pendingField in pending)
        {
            NativeDialogFieldBinding binding = pendingField.Binding;
            if (!TryResolveActiveField(binding, out DesktopDialogField field))
            {
                throw new InvalidOperationException(
                    $"Dialog field '{binding.FieldId}' changed before it could be committed.");
            }

            string? value = pendingField.ReadValue();
            if (!string.Equals(field.Value, value, StringComparison.Ordinal))
            {
                await _coordinator.UpdateDialogFieldAsync(binding.FieldId, value);
                if (!TryResolveActiveField(binding, out _))
                {
                    throw new InvalidOperationException(
                        $"Dialog field '{binding.FieldId}' changed shape while it was committed.");
                }
            }
        }
    }

    private bool TryResolveActiveField(
        NativeDialogFieldBinding binding,
        out DesktopDialogField field)
    {
        field = null!;
        DesktopDialogState? active = _coordinator.State.ActiveDialog;
        if (active is null || !_interactionGate.IsCurrentRender(binding.RenderGeneration))
        {
            return false;
        }

        DesktopDialogField[] matches = active.Fields
            .Where(candidate => string.Equals(candidate.Id, binding.FieldId, StringComparison.Ordinal))
            .Take(2)
            .ToArray();
        if (matches.Length != 1)
        {
            return false;
        }

        DesktopDialogField candidate = matches[0];
        if (!binding.Matches(
                _interactionGate.CurrentRenderGeneration,
                active.Id,
                candidate.Id,
                candidate.Label,
                candidate.Placeholder,
                candidate.InputType,
                candidate.IsMultiline,
                candidate.IsReadOnly,
                candidate.LayoutSlot,
                candidate.VisualKind,
                OptionsSignature(candidate.Options)))
        {
            return false;
        }

        field = candidate;
        return true;
    }

    private static bool RequiresStructuralRerender(
        DesktopDialogState? previous,
        DesktopDialogState next,
        string changedFieldId)
    {
        if (previous is null
            || !string.Equals(previous.Id, next.Id, StringComparison.Ordinal)
            || !string.Equals(previous.Title, next.Title, StringComparison.Ordinal)
            || !string.Equals(previous.Message, next.Message, StringComparison.Ordinal)
            || previous.Fields.Count != next.Fields.Count
            || previous.Actions.Count != next.Actions.Count)
        {
            return true;
        }

        Dictionary<string, DesktopDialogField> previousFields = previous.Fields
            .ToDictionary(static field => field.Id, StringComparer.Ordinal);
        foreach (DesktopDialogField nextField in next.Fields)
        {
            if (!previousFields.TryGetValue(nextField.Id, out DesktopDialogField? previousField)
                || !FieldShapeMatches(previousField, nextField)
                || (!string.Equals(nextField.Id, changedFieldId, StringComparison.Ordinal)
                    && !string.Equals(previousField.Value, nextField.Value, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return !previous.Actions.SequenceEqual(next.Actions);
    }

    private static bool FieldShapeMatches(DesktopDialogField previous, DesktopDialogField next)
        => string.Equals(previous.Label, next.Label, StringComparison.Ordinal)
            && string.Equals(previous.Placeholder, next.Placeholder, StringComparison.Ordinal)
            && previous.IsMultiline == next.IsMultiline
            && previous.IsReadOnly == next.IsReadOnly
            && string.Equals(previous.InputType, next.InputType, StringComparison.Ordinal)
            && string.Equals(previous.VisualKind, next.VisualKind, StringComparison.Ordinal)
            && string.Equals(previous.LayoutSlot, next.LayoutSlot, StringComparison.Ordinal)
            && OptionsMatch(previous.Options, next.Options);

    private static bool OptionsMatch(
        IReadOnlyList<DesktopDialogFieldOption>? previous,
        IReadOnlyList<DesktopDialogFieldOption>? next)
    {
        IReadOnlyList<DesktopDialogFieldOption> previousOptions = previous ?? [];
        IReadOnlyList<DesktopDialogFieldOption> nextOptions = next ?? [];
        return previousOptions.SequenceEqual(nextOptions);
    }

    private static bool DialogShapeMatches(DesktopDialogState rendered, DesktopDialogState active)
    {
        if (!string.Equals(rendered.Id, active.Id, StringComparison.Ordinal)
            || !string.Equals(rendered.Title, active.Title, StringComparison.Ordinal)
            || !string.Equals(rendered.Message, active.Message, StringComparison.Ordinal)
            || rendered.Fields.Count != active.Fields.Count
            || rendered.Actions.Count != active.Actions.Count
            || !rendered.Actions.SequenceEqual(active.Actions))
        {
            return false;
        }

        for (int index = 0; index < rendered.Fields.Count; index++)
        {
            DesktopDialogField renderedField = rendered.Fields[index];
            DesktopDialogField activeField = active.Fields[index];
            if (!string.Equals(renderedField.Id, activeField.Id, StringComparison.Ordinal)
                || !FieldShapeMatches(renderedField, activeField))
            {
                return false;
            }
        }

        return true;
    }

    private bool TryResolveActiveAction(
        NativeDialogActionBinding binding,
        out DesktopDialogAction action)
    {
        action = null!;
        DesktopDialogState? active = _coordinator.State.ActiveDialog;
        if (active is null
            || _renderedDialog is null
            || (active.Id == "dialog.new_character" && binding.ActionId == "start_from_origin")
            || !_interactionGate.IsCurrentRender(binding.RenderGeneration)
            || !DialogShapeMatches(_renderedDialog, active))
        {
            return false;
        }

        DesktopDialogAction[] matches = active.Actions
            .Where(candidate => string.Equals(candidate.Id, binding.ActionId, StringComparison.Ordinal))
            .Take(2)
            .ToArray();
        if (matches.Length != 1)
        {
            return false;
        }

        DesktopDialogAction candidate = matches[0];
        if (!binding.Matches(
                _interactionGate.CurrentRenderGeneration,
                active.Id,
                candidate.Id,
                candidate.Label,
                candidate.IsPrimary))
        {
            return false;
        }

        action = candidate;
        return true;
    }

    private async Task ExecuteAsync(NativeDialogActionBinding binding)
    {
        using var creationStage = NativeCreationStageTiming.Begin(
            binding.DialogId == "dialog.new_character" && binding.ActionId == CreateCharacterActionId,
            NativeCreationStage.UiClick);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        Api36ProofStatePublisher.TraceCreationDialogStage(binding.ActionId, "click", binding.RenderGeneration);
#endif
        if (!_interactionGate.TryClaimAction())
        {
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Api36ProofStatePublisher.TraceCreationDialogStage(binding.ActionId, "claim-rejected", binding.RenderGeneration);
#endif
            return;
        }

#if CHUMMER_API36_PROOF_INSTRUMENTATION
        Api36ProofStatePublisher.TraceCreationDialogStage(binding.ActionId, "claimed", binding.RenderGeneration);
#endif
        bool creatingRunner = string.Equals(binding.DialogId, "dialog.new_character", StringComparison.Ordinal)
            && string.Equals(binding.ActionId, CreateCharacterActionId, StringComparison.Ordinal)
            && TryResolveActiveAction(binding, out _);
        SetInteractionBusy(true, creatingRunner);
        await YieldBusyFrameAsync();
        creationStage?.Mark(NativeCreationStage.BusyFrameReturned);
        try
        {
            await _interactionGate.RunClaimedActionAsync(
                async () =>
                {
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                    Api36ProofStatePublisher.TraceCreationDialogStage(binding.ActionId, "field-flush-start", binding.RenderGeneration);
#endif
                    await CommitPendingTextFieldsCoreAsync();
                    creationStage?.Mark(NativeCreationStage.FieldsCommitted);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                    Api36ProofStatePublisher.TraceCreationDialogStage(binding.ActionId, "field-flush-complete", binding.RenderGeneration);
#endif
                    if (!TryResolveActiveAction(binding, out DesktopDialogAction action))
                    {
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                        Api36ProofStatePublisher.TraceCreationDialogStage(binding.ActionId, "binding-rejected", binding.RenderGeneration);
#endif
                        throw new InvalidOperationException(
                            $"Dialog action '{binding.ActionId}' changed before it could be executed.");
                    }

                    await _coordinator.ExecuteDialogActionAsync(action.Id);
                    creationStage?.Mark(NativeCreationStage.CoordinatorReturned);
                    DesktopDialogState? next = _coordinator.State.ActiveDialog;
                    if (next is null)
                    {
                        bool routeToCreationWizard = (string.Equals(
                                                           action.Id,
                                                           CreateCharacterActionId,
                                                           StringComparison.Ordinal)
                                                       || string.Equals(
                                                           action.Id,
                                                           CompleteNewCharacterWorkflowActionId,
                                                           StringComparison.Ordinal))
                            && _coordinator.State.WorkspaceId is not null
                            && _coordinator.State.Profile?.Created == false;
                        await CloseCoreAsync(updatePresenter: false);
                        creationStage?.Mark(NativeCreationStage.DialogClosed);
                        if (routeToCreationWizard
                            && Shell.Current is Chummer.Android.MainShell { UsesTabletComposition: false } shell)
                        {
                            await shell.GoToAsync(PhoneShellRoutes.RunnerAbsolute);
                            creationStage?.Mark(NativeCreationStage.NavigationReturned);
                        }
                    }
                    else
                    {
                        Render(next);
                    }
                },
                async exception =>
                {
                    creationStage?.Mark(NativeCreationStage.UiFailed);
                    await HandleInteractionFailureAsync(exception);
                });
        }
        finally
        {
            SetInteractionBusy(false);
        }
    }

    private async Task HandleInteractionFailureAsync(Exception ex)
    {
        RerenderActiveDialogIfOpen();
        await DisplayAlertAsync("Chummer", ex.Message, "OK");
    }

    private void RerenderActiveDialogIfOpen()
    {
        DesktopDialogState? active = _coordinator.State.ActiveDialog;
        if (_interactionGate.IsClosed || active is null)
        {
            return;
        }

        Render(active);
    }

    private Task CloseAsync(bool updatePresenter)
        => _interactionGate.RunCloseAsync(() => CloseCoreAsync(updatePresenter));

    private async Task CloseCoreAsync(bool updatePresenter)
    {
        if (_interactionGate.IsClosed)
        {
            return;
        }

        if (updatePresenter)
        {
            await _coordinator.CloseDialogAsync();
        }
        if (Navigation.ModalStack.Count > 0)
        {
            await Navigation.PopModalAsync();
        }
        _interactionGate.MarkClosed();
        Closed?.Invoke(this, EventArgs.Empty);
    }
}

internal sealed class NativeDialogInteractionGate
{
    private readonly object _sync = new();
    private Task _tail = Task.CompletedTask;
    private bool _actionClaimed;
    private bool _closeRequested;
    private bool _closed;
    private long _renderGeneration;

    public long CurrentRenderGeneration
    {
        get
        {
            lock (_sync)
            {
                return _renderGeneration;
            }
        }
    }

    public bool IsClosed
    {
        get
        {
            lock (_sync)
            {
                return _closed;
            }
        }
    }

    public long BeginRender()
    {
        lock (_sync)
        {
            if (_closed)
            {
                throw new InvalidOperationException("A closed dialog cannot be rendered again.");
            }

            return ++_renderGeneration;
        }
    }

    public bool IsCurrentRender(long renderGeneration)
    {
        lock (_sync)
        {
            return !_closed && renderGeneration == _renderGeneration;
        }
    }

    public bool TryClaimAction()
    {
        lock (_sync)
        {
            if (_closed || _closeRequested || _actionClaimed)
            {
                return false;
            }

            _actionClaimed = true;
            return true;
        }
    }

    public async Task RunClaimedActionAsync(
        Func<Task> operation,
        Func<Exception, Task> onFailure)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(onFailure);
        lock (_sync)
        {
            if (!_actionClaimed)
            {
                throw new InvalidOperationException("The dialog action was not claimed.");
            }
        }

        try
        {
            await EnqueueAsync(async () =>
            {
                try
                {
                    await operation();
                }
                catch (Exception ex)
                {
                    await onFailure(ex);
                }
            });
        }
        finally
        {
            lock (_sync)
            {
                _actionClaimed = false;
            }
        }
    }

    public Task RunFieldUpdateAsync(long renderGeneration, Func<Task> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return EnqueueAsync(async () =>
        {
            if (!IsCurrentRender(renderGeneration))
            {
                return;
            }

            await operation();
        });
    }

    public Task RunCloseAsync(Func<Task> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        lock (_sync)
        {
            if (_closed || _closeRequested)
            {
                return Task.CompletedTask;
            }

            _closeRequested = true;
        }

        return RunClaimedCloseAsync(operation);
    }

    public void MarkClosed()
    {
        lock (_sync)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            _closeRequested = true;
            _renderGeneration++;
        }
    }

    private async Task RunClaimedCloseAsync(Func<Task> operation)
    {
        try
        {
            await EnqueueAsync(async () =>
            {
                if (IsClosed)
                {
                    return;
                }

                await operation();
                MarkClosed();
            });
        }
        finally
        {
            lock (_sync)
            {
                if (!_closed)
                {
                    _closeRequested = false;
                }
            }
        }
    }

    private Task EnqueueAsync(Func<Task> operation)
    {
        Task predecessor;
        TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            predecessor = _tail;
            _tail = completion.Task;
        }

        return RunAfterAsync(predecessor, operation, completion);
    }

    private static async Task RunAfterAsync(
        Task predecessor,
        Func<Task> operation,
        TaskCompletionSource completion)
    {
        try
        {
            await predecessor;
            await operation();
        }
        finally
        {
            completion.TrySetResult();
        }
    }
}

internal static class NativeDialogAccessibility
{
    internal static void BindFieldLabel(
        Label decorativeLabel,
        VisualElement input,
        string accessibleLabel)
    {
        ArgumentNullException.ThrowIfNull(decorativeLabel);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessibleLabel);

        SemanticProperties.SetDescription(input, accessibleLabel);
        AutomationProperties.SetLabeledBy(input, decorativeLabel);
        AutomationProperties.SetIsInAccessibleTree(decorativeLabel, false);
    }
}

internal sealed record NativeDialogScopedField(
    bool IsVisible,
    string Label,
    IReadOnlyList<DesktopDialogFieldOption>? Options);

/// <summary>
/// Applies Android-owned capability semantics to the desktop-compatible dialog projection without
/// changing dialog, field, option, or persisted settings identities. Character-settings sections
/// are an explicit Android allowlist: unknown or Android-unsupported sections and fields are hidden
/// until the phone has deliberately classified them. Every other dialog passes through unchanged
/// so creation and career wizard behavior remains presentation-owned.
/// </summary>
internal static class AndroidDialogSettingsScope
{
    internal const string CharacterSettingsDialogId = "dialog.character_settings";
    internal const string ProfileFieldId = "characterSettingsProfile";
    internal const string ProfileNameFieldId = "characterSettingsProfileName";
    internal const string SectionFieldId = "characterSettingsSection";
    internal const string LoadedProfileFieldId = "characterSettingsLoadedProfile";
    internal const string DraftXmlFieldId = "characterSettingsDraftXml";
    internal const string ControlFieldPrefix = "characterSettingsControl-";
    internal const string CustomDataSectionId = "custom-data";
    internal const string CustomDataFieldId = "characterSettingsControl-treCustomDataDirectories";

    private static readonly IReadOnlyDictionary<string, (string ResourceKey, string EnglishLabel)> SectionLabels =
        new Dictionary<string, (string ResourceKey, string EnglishLabel)>(StringComparer.Ordinal)
    {
        ["ware"] = ("CharacterSettingsSectionWare", "Ware and cyberlimbs"),
        ["rules"] = ("CharacterSettingsSectionRules", "Career rules"),
        ["karma"] = ("CharacterSettingsSectionKarma", "Career Karma costs"),
        ["limits"] = ("CharacterSettingsSectionLimits", "Career rating limits"),
        ["build"] = ("CharacterSettingsSectionBuild", "Creation")
    };

    private static readonly IReadOnlyDictionary<string, (string ResourceKey, string EnglishLabel)> ActionLabels =
        new Dictionary<string, (string ResourceKey, string EnglishLabel)>(StringComparer.Ordinal)
    {
        ["save"] = ("CharacterSettingsActionSave", "Save"),
        ["save_and_close"] = ("CharacterSettingsActionSaveAndClose", "Save & Close"),
        ["save_as"] = ("CharacterSettingsActionSaveAs", "Save As"),
        ["rename"] = ("CharacterSettingsActionRename", "Rename"),
        ["delete"] = ("CharacterSettingsActionDelete", "Delete"),
        ["restore_defaults"] = ("CharacterSettingsActionRestoreDefaults", "Restore Defaults"),
        ["cancel"] = ("CharacterSettingsActionCancel", "Cancel")
    };

    private static readonly HashSet<string> VisibleStructuralFieldIds = new(StringComparer.Ordinal)
    {
        ProfileFieldId,
        ProfileNameFieldId,
        SectionFieldId
    };

    internal static NativeDialogScopedField Project(
        DesktopDialogState dialog,
        DesktopDialogField field,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(field);

        if (!IsCharacterSettings(dialog))
        {
            return new NativeDialogScopedField(true, field.Label, field.Options);
        }

        if (string.Equals(field.Id, SectionFieldId, StringComparison.Ordinal))
        {
            if (!IsExpectedSectionField(field))
            {
                return new NativeDialogScopedField(false, field.Label, field.Options);
            }

            DesktopDialogFieldOption[] options = (field.Options ?? [])
                .Where(option => AndroidCharacterSettingsPhoneCapabilities.SupportedSectionIds.Contains(option.Value))
                .Select(option => new DesktopDialogFieldOption(
                    option.Value,
                    LocalizeSectionLabel(option.Value, option.Label, culture)))
                .ToArray();
            return new NativeDialogScopedField(
                true,
                PhoneStrings.Get("CharacterSettingsSection", "Settings section", culture),
                options);
        }

        if (string.Equals(field.Id, ProfileFieldId, StringComparison.Ordinal)
            && IsExpectedProfileField(field))
        {
            return new NativeDialogScopedField(
                true,
                PhoneStrings.Get("CharacterSettingsProfile", "Settings profile", culture),
                field.Options);
        }

        if (string.Equals(field.Id, ProfileNameFieldId, StringComparison.Ordinal)
            && IsExpectedProfileNameField(field))
        {
            return new NativeDialogScopedField(
                true,
                PhoneStrings.Get("CharacterSettingsProfileName", "Profile name", culture),
                field.Options);
        }

        string? sectionId = SelectedSectionId(dialog);
        if (sectionId is not null
            && AndroidCharacterSettingsPhoneCapabilities.TryGet(
                field.Id,
                out AndroidCharacterSettingCapability capability)
            && IsExpectedCapabilityField(sectionId, field, capability))
        {
            return new NativeDialogScopedField(
                true,
                AndroidCharacterSettingsPhoneCapabilities.LocalizeLabel(capability, culture),
                field.Options);
        }

        return new NativeDialogScopedField(false, field.Label, field.Options);
    }

    internal static string Message(DesktopDialogState dialog, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        return IsCharacterSettings(dialog)
            ? CurrentPhoneWizardScope.MarkExperimental(
                PhoneStrings.Get(
                    "CharacterSettingsPhoneMessage",
                    "Edit only settings used by the current Android phone wizards. Hidden desktop values remain unchanged in the profile.",
                    culture),
                culture)
            : dialog.Message ?? string.Empty;
    }

    internal static string Title(DesktopDialogState dialog, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        return IsCharacterSettings(dialog)
            ? PhoneStrings.Get("CharacterSettingsTitle", "Character Settings", culture)
            : dialog.Title;
    }

    internal static string ActionLabel(
        DesktopDialogState dialog,
        DesktopDialogAction action,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(action);
        return IsCharacterSettings(dialog)
               && ActionLabels.TryGetValue(action.Id, out var label)
            ? PhoneStrings.Get(label.ResourceKey, label.EnglishLabel, culture)
            : action.Label;
    }

    internal static string? Detail(DesktopDialogState dialog, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        if (!IsCharacterSettings(dialog))
        {
            return null;
        }

        string? sectionId = SelectedSectionId(dialog);
        if (string.Equals(sectionId, CustomDataSectionId, StringComparison.Ordinal))
        {
            return PhoneStrings.Get(
                "CharacterSettingsCustomDataScope",
                "Custom data directories are desktop-only and hidden on Android. Their saved values remain unchanged in the settings profile.",
                culture);
        }

        if (sectionId is not null
            && AndroidCharacterSettingsPhoneCapabilities.SupportedSectionIds.Contains(sectionId))
        {
            return PhoneStrings.Get(
                "CharacterSettingsRulesScope",
                "Every setting shown here is read by a current Android phone wizard.",
                culture);
        }

        return PhoneStrings.Get(
            "CharacterSettingsUnsupportedScope",
            "This settings section is not available on Android. Its saved values remain in the profile.",
            culture);
    }

    internal static bool IsCharacterSettings(DesktopDialogState dialog)
        => string.Equals(dialog.Id, CharacterSettingsDialogId, StringComparison.Ordinal);

    private static string? SelectedSectionId(DesktopDialogState dialog)
    {
        DesktopDialogField[] matches = dialog.Fields
            .Where(field => string.Equals(field.Id, SectionFieldId, StringComparison.Ordinal))
            .Take(2)
            .ToArray();
        return matches.Length == 1 && IsExpectedSectionField(matches[0])
            ? matches[0].Value
            : null;
    }

    private static bool IsExpectedSectionField(DesktopDialogField field)
        => string.Equals(field.InputType, "select", StringComparison.OrdinalIgnoreCase)
            && !field.IsReadOnly
            && !field.IsMultiline
            && field.Options is not null;

    private static bool IsExpectedProfileField(DesktopDialogField field)
        => VisibleStructuralFieldIds.Contains(field.Id)
            && string.Equals(field.InputType, "select", StringComparison.OrdinalIgnoreCase)
            && !field.IsReadOnly
            && !field.IsMultiline
            && field.Options is not null;

    private static bool IsExpectedProfileNameField(DesktopDialogField field)
        => VisibleStructuralFieldIds.Contains(field.Id)
            && string.Equals(field.InputType, "text", StringComparison.OrdinalIgnoreCase)
            && !field.IsReadOnly
            && !field.IsMultiline;

    private static bool IsExpectedCapabilityField(
        string selectedSectionId,
        DesktopDialogField field,
        AndroidCharacterSettingCapability capability)
        => string.Equals(selectedSectionId, capability.SectionId, StringComparison.Ordinal)
            && string.Equals(field.Id, capability.FieldId, StringComparison.Ordinal)
            && string.Equals(field.InputType, capability.InputType, StringComparison.OrdinalIgnoreCase)
            && field.IsMultiline == capability.IsMultiline
            && !field.IsReadOnly
            && (!string.Equals(capability.InputType, "select", StringComparison.OrdinalIgnoreCase)
                || field.Options is not null);

    private static string LocalizeSectionLabel(
        string sectionId,
        string fallback,
        CultureInfo? culture)
        => SectionLabels.TryGetValue(sectionId, out var label)
            ? PhoneStrings.Get(label.ResourceKey, label.EnglishLabel, culture)
            : fallback;
}

internal sealed record NativeDialogFieldBinding(
    long RenderGeneration,
    string DialogId,
    string FieldId,
    string Label,
    string Placeholder,
    string InputType,
    bool IsMultiline,
    bool IsReadOnly,
    string LayoutSlot,
    string VisualKind,
    string OptionsSignature)
{
    public bool Matches(
        long currentRenderGeneration,
        string dialogId,
        string fieldId,
        string label,
        string placeholder,
        string inputType,
        bool isMultiline,
        bool isReadOnly,
        string layoutSlot,
        string visualKind,
        string optionsSignature)
        => RenderGeneration == currentRenderGeneration
            && string.Equals(DialogId, dialogId, StringComparison.Ordinal)
            && string.Equals(FieldId, fieldId, StringComparison.Ordinal)
            && string.Equals(Label, label, StringComparison.Ordinal)
            && string.Equals(Placeholder, placeholder, StringComparison.Ordinal)
            && string.Equals(InputType, inputType, StringComparison.Ordinal)
            && IsMultiline == isMultiline
            && IsReadOnly == isReadOnly
            && !isReadOnly
            && string.Equals(LayoutSlot, layoutSlot, StringComparison.Ordinal)
            && string.Equals(VisualKind, visualKind, StringComparison.Ordinal)
            && string.Equals(OptionsSignature, optionsSignature, StringComparison.Ordinal);
}

internal sealed record NativeDialogActionBinding(
    long RenderGeneration,
    string DialogId,
    string ActionId,
    string Label,
    bool IsPrimary)
{
    public bool Matches(
        long currentRenderGeneration,
        string dialogId,
        string actionId,
        string label,
        bool isPrimary)
        => RenderGeneration == currentRenderGeneration
            && string.Equals(DialogId, dialogId, StringComparison.Ordinal)
            && string.Equals(ActionId, actionId, StringComparison.Ordinal)
            && string.Equals(Label, label, StringComparison.Ordinal)
            && IsPrimary == isPrimary;
}
