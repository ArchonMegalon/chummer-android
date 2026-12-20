using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class CollectionItemEditorPage : NativePageBase
{
    private readonly WorkspaceCollectionItemTarget _target;
    private readonly CareerGearNuyenDisplay _nuyen;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private readonly Dictionary<WorkspaceCollectionTextField, InputView> _textInputs = [];
    private readonly Dictionary<WorkspaceCollectionToggleField, Switch> _toggleInputs = [];
    private readonly Dictionary<WorkspaceCollectionIntegerField, Entry> _integerInputs = [];
    private Entry? _ratingInput;
    private Entry? _quantityInput;
    private Entry? _contactConnectionInput;
    private Entry? _contactLoyaltyInput;
    private Picker? _vehiclePhysicalDamagePicker;
    private Picker? _matrixDamagePicker;
    private long _linkRenderGeneration;
    private bool _linkDeparted;
    private readonly Func<string, string, string, string, Task<bool>> _confirmLink;

    public CollectionItemEditorPage(
        RunnerSessionCoordinator coordinator,
        WorkspaceCollectionItemTarget target) : this(coordinator, target, null) { }

    internal CollectionItemEditorPage(RunnerSessionCoordinator coordinator, WorkspaceCollectionItemTarget target,
        Func<string, string, string, string, Task<bool>>? confirmLink) : base(coordinator)
    {
        _target = target;
        _nuyen = new(coordinator);
        _confirmLink = confirmLink ?? ((title, message, accept, cancel) => DisplayAlertAsync(title, message, accept, cancel));
        Title = RunnerSessionCoordinator.HumanizeId(target.NestedKind?.ToString() ?? target.Kind.ToString());
        AutomationId = $"collection-editor-{Token(target.Kind.ToString())}-{Token(target.NestedItemId ?? target.ItemId)}";
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        _linkRenderGeneration++;
        CharacterOverviewState expected = Coordinator.State;
        long generation = _linkRenderGeneration;
        WorkspaceCollectionItemEditorState? item = FindCurrentItem();
        _body.Clear();
        _textInputs.Clear();
        _toggleInputs.Clear();
        _integerInputs.Clear();
        _ratingInput = null;
        _quantityInput = null;
        _contactConnectionInput = null;
        _contactLoyaltyInput = null;
        _vehiclePhysicalDamagePicker = null;
        _matrixDamagePicker = null;

        _body.Add(NativeTheme.Eyebrow(_target.NestedKind?.ToString() ?? _target.Kind.ToString()));
        if (item is null)
        {
            _body.Add(NativeTheme.Title("Item unavailable"));
            _body.Add(NativeTheme.Body(
                "This item no longer has a unique stable identity. Reload the section before editing.",
                NativeTheme.Danger));
            return;
        }

        _body.Add(NativeTheme.Title(item.Label));
        if (_target.Kind == WorkspaceCollectionKind.Gear)
            _nuyen.AddTo(_body, Coordinator);
        foreach (WorkspaceCollectionTextValueState value in item.TextValues)
        {
            AddTextField(value);
        }

        if (item.Rating is { } rating)
        {
            _ratingInput = AddNumberField(
                "Rating",
                rating.Value.ToString(CultureInfo.InvariantCulture),
                $"collection-rating-{TargetToken()}");
        }

        if (item.Quantity is { } quantity)
        {
            _quantityInput = AddNumberField(
                "Quantity",
                quantity.Value.ToString(CultureInfo.InvariantCulture),
                $"collection-quantity-{TargetToken()}");
            _quantityInput.IsReadOnly = item.GearQuantityLifecycleRequired;
        }

        foreach (WorkspaceCollectionIntegerValueState value in item.IntegerValues)
        {
            AddIntegerField(value);
        }

        if (item.Contact is { } contact)
        {
            AddContactRatings(contact);
        }

        if (item.PhysicalConditionMonitor is { } vehicleCondition)
        {
            AddVehiclePhysicalConditionMonitor(vehicleCondition);
        }
        if (item.MatrixConditionMonitor is { } vehicleMatrixCondition)
        {
            AddMatrixConditionMonitor(vehicleMatrixCondition, item.Target.Kind);
        }

        foreach (WorkspaceCollectionToggleValueState value in item.ToggleValues)
        {
            if (_target.Kind == WorkspaceCollectionKind.Gear
                && value.Field is WorkspaceCollectionToggleField.Equipped
                    or WorkspaceCollectionToggleField.WirelessEnabled)
            {
                continue;
            }
            AddToggle(value);
        }

        Button save = NativeTheme.PrimaryButton("Save changes");
        save.AutomationId = $"collection-save-{TargetToken()}";
        save.Clicked += async (_, _) => await RunWithConditionalRefreshAsync(() => SaveAsync(item, expected, generation));
        _body.Add(save);

        AddLinkedCharacterActions(item);
        AddMoveAndDeleteActions(item, expected, generation);
        AddNestedActions(item, expected, generation);
        AddVehicleHomeNodeAction(item);
        AddVehicleActiveCommlinkAction(item);
        AddVehicleEquipmentInstalledAction(item);
        AddVehicleDataProcessingFirewallSwapAction(item);
        AddVehicleWeaponFiringModeAction(item);
        AddCyberwareMatrixSwapAction(item);
        AddCyberwareModularMountAction();
        AddWeaponMatrixSwapAction(item);
        AddCareerWeaponFireAction(item);
        AddArmorHomeNodeAction(item);
        AddWeaponHomeNodeAction(item);
        AddWeaponActiveCommlinkAction(item);
        AddArmorActiveCommlinkAction(item);
        AddGearActiveCommlinkAction(item);
        AddCyberwareActiveCommlinkAction(item);
        AddPrototypeTranshumanAction(item);
        AddArmorDamageAction(item);
        AddArmorEquipmentAction(item);
        AddArmorTreeFlagAction(item);
        AddGearStolenAction(item);
        AddWeaponStolenAction(item);
        AddGearEquipmentAction(item);
        AddGearWirelessAction(item);
        AddGearOverclockerAction(item);
        AddGearAttackSwapAction(item);
        AddGearSleazeSwapAction(item);
        AddGearDataProcessingFirewallSwapAction(item);
        AddLifestyleIncrementAction(item);
        AddCreationLifestyleDeleteAction(item);
        AddWeaponAccessoryIncludedAction(item);
        AddCritterPowerCountAction(item);
        AddSpiritFetteredAction(item);
        AddSpiritNameChoiceAction(item);
        AddGearQuantityLifecycleAction(item);
        AddQualityLevelAction(item);
        AddCyberwareCommerceAction(item);
        AddVehicleLocationActions(item);

        if (!string.IsNullOrWhiteSpace(Coordinator.State.Error))
        {
            _body.Add(NativeTheme.Body(Coordinator.State.Error!, NativeTheme.Danger));
        }
        else if (!string.IsNullOrWhiteSpace(Coordinator.Notice))
        {
            _body.Add(NativeTheme.Body(Coordinator.Notice!, NativeTheme.Muted));
        }
    }

    private WorkspaceCollectionItemEditorState? FindCurrentItem()
    {
        WorkspaceCollectionItemEditorState[] matches = Coordinator.State.ActiveCollectionEditor?.Items
            .Where(item => TargetsMatch(item.Target, _target)).ToArray() ?? [];
        return matches.Length == 1 ? matches[0] : null;
    }

    protected override void OnAppearing()
    {
        _linkDeparted = false;
        _linkRenderGeneration++;
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        _linkDeparted = true;
        _linkRenderGeneration++;
        base.OnDisappearing();
    }

    private void AddTextField(WorkspaceCollectionTextValueState value)
    {
        string label = (_target.Kind, value.Field) switch
        {
            (WorkspaceCollectionKind.Lifestyle, WorkspaceCollectionTextField.CustomName) => "Lifestyle Name",
            (WorkspaceCollectionKind.Lifestyle, WorkspaceCollectionTextField.NotesColor) => "Notes Color",
            _ => RunnerSessionCoordinator.HumanizeId(value.Field.ToString())
        };
        VerticalStackLayout field = new() { Spacing = 5 };
        field.Add(NativeTheme.FieldLabel(value.IsRequired ? $"{label} · required" : label));
        string automationId = $"collection-field-{TextFieldToken(_target.Kind, value.Field)}-{TargetToken()}";
        InputView input;
        if (value.Field == WorkspaceCollectionTextField.Notes)
        {
            Editor editor = NativeTheme.TextArea(automationId, value.Value);
            editor.MaxLength = value.MaximumLength;
            field.Add(NativeTheme.Card(editor, new Thickness(12, 6)));
            input = editor;
        }
        else
        {
            Entry entry = NativeTheme.TextField(automationId, value.Value);
            entry.MaxLength = value.MaximumLength;
            entry.IsEnabled = value.IsEnabled;
            if (_target.Kind == WorkspaceCollectionKind.Lifestyle
                && value.Field == WorkspaceCollectionTextField.NotesColor)
            {
                entry.Placeholder = "#RRGGBB, #AARRGGBB, or a known HTML color";
            }
            field.Add(entry);
            input = entry;
        }

        input.IsEnabled = value.IsEnabled;

        _textInputs.Add(value.Field, input);
        _body.Add(field);
    }

    private Entry AddNumberField(string label, string value, string automationId)
    {
        VerticalStackLayout field = new() { Spacing = 5 };
        field.Add(NativeTheme.FieldLabel(label));
        Entry input = NativeTheme.TextField(automationId, value);
        input.Keyboard = Keyboard.Numeric;
        field.Add(input);
        _body.Add(field);
        return input;
    }

    private void AddIntegerField(WorkspaceCollectionIntegerValueState value)
    {
        string label = value.Label ?? value.Field switch
        {
            WorkspaceCollectionIntegerField.Services => "Services / tasks owed",
            WorkspaceCollectionIntegerField.Force => "Force / Rating",
            _ => RunnerSessionCoordinator.HumanizeId(value.Field.ToString())
        };
        Entry input = AddNumberField(
            label,
            value.Value.ToString(CultureInfo.InvariantCulture),
            $"collection-integer-{Token(value.Field.ToString())}-{TargetToken()}");
        input.IsEnabled = value.IsEnabled;
        _integerInputs.Add(value.Field, input);
    }

    private void AddContactRatings(WorkspaceContactEditorState contact)
    {
        _body.Add(NativeTheme.Eyebrow("Contact ratings"));
        if (!contact.Exact)
        {
            _body.Add(NativeTheme.Body(
                "Connection and Loyalty are read-only because this runner's exact contact rules could not be resolved.",
                NativeTheme.Muted));
            return;
        }

        _contactConnectionInput = AddNumberField(
            $"Connection · 1–{contact.ConnectionMaximum}",
            contact.Connection.ToString(CultureInfo.InvariantCulture),
            $"collection-contact-connection-{TargetToken()}");
        _contactConnectionInput.IsEnabled = contact.ConnectionEditable;
        _contactLoyaltyInput = AddNumberField(
            $"Loyalty · 1–{contact.LoyaltyMaximum}",
            contact.Loyalty.ToString(CultureInfo.InvariantCulture),
            $"collection-contact-loyalty-{TargetToken()}");
        _contactLoyaltyInput.IsEnabled = contact.LoyaltyEditable;
    }

    private void AddToggle(WorkspaceCollectionToggleValueState value)
    {
        Switch toggle = NativeTheme.WithColors(new Switch()
        {
            IsToggled = value.Value,
            IsEnabled = value.IsEnabled,
            AutomationId = $"collection-toggle-{Token(value.Field.ToString())}-{TargetToken()}",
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
        row.Add(NativeTheme.FieldLabel(PhoneStrings.CollectionToggleLabel(
            value.Label, RunnerSessionCoordinator.HumanizeId(value.Field.ToString()))), 0, 0);
        row.Add(toggle, 1, 0);
        _toggleInputs.Add(value.Field, toggle);
        _body.Add(NativeTheme.Card(row));
    }

    private void AddVehiclePhysicalConditionMonitor(WorkspaceItemConditionMonitorState condition)
    {
        _body.Add(NativeTheme.Eyebrow("Condition monitor"));
        VerticalStackLayout summary = new() { Spacing = 8 };
        summary.Add(NativeTheme.Metric(
            condition.Label,
            condition.MaximumExact
                ? $"{condition.Filled} / {condition.Maximum}"
                : $"{condition.Filled} / unavailable"));
        _body.Add(NativeTheme.Card(summary));

        if (!condition.MaximumExact)
        {
            _body.Add(NativeTheme.Body(
                "Damage is read-only because this saved runner does not contain enough vehicle-mod data to derive the exact track maximum.",
                NativeTheme.Muted));
            return;
        }
        if (!condition.Editable)
        {
            _body.Add(NativeTheme.Body(
                "Vehicle damage becomes editable after the runner enters career mode.",
                NativeTheme.Muted));
            return;
        }

        _body.Add(NativeTheme.FieldLabel("Filled physical boxes"));
        _vehiclePhysicalDamagePicker = NativeTheme.WithColors(new Picker
        {
            AutomationId = $"collection-vehicle-physical-damage-{TargetToken()}",
            ItemsSource = Enumerable.Range(0, condition.Maximum + 1)
                .Select(value => value.ToString(CultureInfo.InvariantCulture))
                .ToArray(),
            SelectedIndex = Math.Clamp(condition.Filled, 0, condition.Maximum),
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _body.Add(_vehiclePhysicalDamagePicker);
    }

    private void AddMatrixConditionMonitor(
        WorkspaceItemConditionMonitorState condition,
        WorkspaceCollectionKind kind)
    {
        _body.Add(NativeTheme.Eyebrow("Matrix condition"));
        VerticalStackLayout summary = new() { Spacing = 8 };
        summary.Add(NativeTheme.Metric(
            condition.Label,
            condition.MaximumExact
                ? $"{condition.Filled} / {condition.Maximum}"
                : $"{condition.Filled} / unavailable"));
        _body.Add(NativeTheme.Card(summary));

        if (!condition.MaximumExact)
        {
            _body.Add(NativeTheme.Body(
                "Matrix damage is read-only because this saved runner does not contain enough device, mod, or child-gear data to derive the exact track maximum.",
                NativeTheme.Muted));
            return;
        }
        if (!condition.Editable)
        {
            _body.Add(NativeTheme.Body(
                $"{RunnerSessionCoordinator.HumanizeId(kind.ToString())} Matrix damage becomes editable after the runner enters career mode.",
                NativeTheme.Muted));
            return;
        }

        _body.Add(NativeTheme.FieldLabel("Filled Matrix boxes"));
        _matrixDamagePicker = NativeTheme.WithColors(new Picker
        {
            AutomationId = kind switch
            {
                WorkspaceCollectionKind.Vehicle => $"collection-vehicle-matrix-damage-{TargetToken()}",
                WorkspaceCollectionKind.Gear => $"collection-gear-matrix-damage-{TargetToken()}",
                WorkspaceCollectionKind.Armor => $"collection-armor-matrix-damage-{TargetToken()}",
                WorkspaceCollectionKind.Weapon => $"collection-weapon-matrix-damage-{TargetToken()}",
                WorkspaceCollectionKind.Cyberware => $"collection-cyberware-matrix-damage-{TargetToken()}",
                _ => throw new InvalidOperationException($"Unsupported Matrix condition-monitor kind '{kind}'.")
            },
            ItemsSource = Enumerable.Range(0, condition.Maximum + 1)
                .Select(value => value.ToString(CultureInfo.InvariantCulture))
                .ToArray(),
            SelectedIndex = Math.Clamp(condition.Filled, 0, condition.Maximum),
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _body.Add(_matrixDamagePicker);
    }

    private bool IsCollectionRenderCurrent(CharacterOverviewState expected, long generation)
        => !_linkDeparted && generation == _linkRenderGeneration
           && ReferenceEquals(Coordinator.State.ActiveCollectionEditor, expected.ActiveCollectionEditor);

    private async Task<bool> SaveAsync(WorkspaceCollectionItemEditorState item,
        CharacterOverviewState expected, long generation)
    {
        if (!IsCollectionRenderCurrent(expected, generation)) return false;
        Dictionary<WorkspaceCollectionTextField, string?> textChanges = [];
        foreach (WorkspaceCollectionTextValueState original in item.TextValues)
        {
            if (!original.IsEnabled)
            {
                continue;
            }

            string value = _textInputs[original.Field].Text ?? string.Empty;
            if (original.IsRequired && string.IsNullOrWhiteSpace(value))
            {
                await DisplayAlertAsync("Name required", "Enter a name before saving.", "OK");
                return false;
            }

            if (!string.Equals(value, original.Value, StringComparison.Ordinal))
            {
                textChanges[original.Field] = value;
            }
        }

        int? ratingChange = null;
        if (item.Rating is { } rating)
        {
            if (!int.TryParse(_ratingInput?.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                || value < rating.Minimum
                || value > rating.Maximum)
            {
                await DisplayAlertAsync(
                    "Invalid rating",
                    $"Enter a whole number from {rating.Minimum} to {rating.Maximum}.",
                    "OK");
                return false;
            }

            ratingChange = value != rating.Value ? value : null;
        }

        decimal? quantityChange = null;
        if (item.Quantity is { } quantity)
        {
            if (!decimal.TryParse(_quantityInput?.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value)
                || value <= quantity.MinimumExclusive
                || value > quantity.Maximum)
            {
                await DisplayAlertAsync(
                    "Invalid quantity",
                    $"Enter a value greater than {quantity.MinimumExclusive} and no greater than {quantity.Maximum}.",
                    "OK");
                return false;
            }

            quantityChange = value != quantity.Value ? value : null;
        }

        Dictionary<WorkspaceCollectionIntegerField, int> integerChanges = [];
        foreach (WorkspaceCollectionIntegerValueState original in item.IntegerValues)
        {
            if (!original.IsEnabled)
            {
                continue;
            }

            if (!int.TryParse(
                    _integerInputs[original.Field].Text,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int value)
                || value < original.Minimum
                || value > original.Maximum)
            {
                await DisplayAlertAsync(
                    "Invalid value",
                    $"Enter a whole number from {original.Minimum} to {original.Maximum}.",
                    "OK");
                return false;
            }

            if (value != original.Value)
            {
                integerChanges[original.Field] = value;
            }
        }

        int? contactConnectionChange = null;
        int? contactLoyaltyChange = null;
        if (item.Contact is { Exact: true } contact)
        {
            if (!int.TryParse(
                    _contactConnectionInput?.Text,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int connection)
                || connection < 1
                || connection > contact.ConnectionMaximum)
            {
                await DisplayAlertAsync(
                    "Invalid Connection",
                    $"Enter a whole number from 1 to {contact.ConnectionMaximum}.",
                    "OK");
                return false;
            }
            if (!int.TryParse(
                    _contactLoyaltyInput?.Text,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int loyalty)
                || loyalty < 1
                || loyalty > contact.LoyaltyMaximum)
            {
                await DisplayAlertAsync(
                    "Invalid Loyalty",
                    $"Enter a whole number from 1 to {contact.LoyaltyMaximum}.",
                    "OK");
                return false;
            }

            contactConnectionChange = contact.ConnectionEditable && connection != contact.Connection
                ? connection
                : null;
            contactLoyaltyChange = contact.LoyaltyEditable && loyalty != contact.Loyalty
                ? loyalty
                : null;
        }

        Dictionary<WorkspaceCollectionToggleField, bool> toggleChanges = [];
        foreach (WorkspaceCollectionToggleValueState original in item.ToggleValues)
        {
            if (!_toggleInputs.TryGetValue(original.Field, out Switch? input))
            {
                continue;
            }
            bool value = input.IsToggled;
            if (original.IsEnabled && value != original.Value)
            {
                toggleChanges[original.Field] = value;
            }
        }

        int? vehiclePhysicalDamageChange = null;
        if (item.PhysicalConditionMonitor is { Editable: true, MaximumExact: true } vehicleCondition)
        {
            int value = _vehiclePhysicalDamagePicker?.SelectedIndex ?? -1;
            if (value < 0 || value > vehicleCondition.Maximum)
            {
                await DisplayAlertAsync(
                    "Invalid damage",
                    $"Choose a value from 0 to {vehicleCondition.Maximum}.",
                    "OK");
                return false;
            }
            vehiclePhysicalDamageChange = value != vehicleCondition.Filled ? value : null;
        }

        int? vehicleMatrixDamageChange = null;
        int? gearMatrixDamageChange = null;
        int? armorMatrixDamageChange = null;
        int? weaponMatrixDamageChange = null;
        int? cyberwareMatrixDamageChange = null;
        if (item.MatrixConditionMonitor is { Editable: true, MaximumExact: true } vehicleMatrixCondition)
        {
            int value = _matrixDamagePicker?.SelectedIndex ?? -1;
            if (value < 0 || value > vehicleMatrixCondition.Maximum)
            {
                await DisplayAlertAsync(
                    "Invalid Matrix damage",
                    $"Choose a value from 0 to {vehicleMatrixCondition.Maximum}.",
                    "OK");
                return false;
            }
            if (value != vehicleMatrixCondition.Filled)
            {
                switch (_target.Kind)
                {
                    case WorkspaceCollectionKind.Vehicle:
                        vehicleMatrixDamageChange = value;
                        break;
                    case WorkspaceCollectionKind.Gear:
                        gearMatrixDamageChange = value;
                        break;
                    case WorkspaceCollectionKind.Armor:
                        armorMatrixDamageChange = value;
                        break;
                    case WorkspaceCollectionKind.Weapon:
                        weaponMatrixDamageChange = value;
                        break;
                    case WorkspaceCollectionKind.Cyberware:
                        cyberwareMatrixDamageChange = value;
                        break;
                    default:
                        await DisplayAlertAsync(
                            "Unsupported Matrix item",
                            "Reload the section before editing Matrix damage.",
                            "OK");
                        return false;
                }
            }
        }

        if (textChanges.Count == 0
            && ratingChange is null
            && quantityChange is null
            && integerChanges.Count == 0
            && contactConnectionChange is null
            && contactLoyaltyChange is null
            && toggleChanges.Count == 0
            && vehiclePhysicalDamageChange is null
            && vehicleMatrixDamageChange is null
            && gearMatrixDamageChange is null
            && armorMatrixDamageChange is null
            && weaponMatrixDamageChange is null
            && cyberwareMatrixDamageChange is null)
        {
            await DisplayAlertAsync("No changes", "Nothing has changed on this item.", "OK");
            return false;
        }

        return await Coordinator.TryApplyBoundCollectionMutationAsync(new WorkspacePatchCollectionItemRequest(
            _target,
            TextValues: textChanges,
            Rating: ratingChange,
            Quantity: quantityChange,
            ToggleValues: toggleChanges,
            VehiclePhysicalDamage: vehiclePhysicalDamageChange,
            VehicleMatrixDamage: vehicleMatrixDamageChange,
            GearMatrixDamage: gearMatrixDamageChange,
            ArmorMatrixDamage: armorMatrixDamageChange,
            WeaponMatrixDamage: weaponMatrixDamageChange,
            CyberwareMatrixDamage: cyberwareMatrixDamageChange,
            ContactConnection: contactConnectionChange,
            ContactLoyalty: contactLoyaltyChange,
            IntegerValues: integerChanges), expected, () => IsCollectionRenderCurrent(expected, generation));
    }

    private void AddMoveAndDeleteActions(WorkspaceCollectionItemEditorState item,
        CharacterOverviewState expected, long generation)
    {
        if (!item.CanMove && !item.CanDelete)
        {
            return;
        }

        _body.Add(NativeTheme.Eyebrow("Order and removal"));
        HorizontalStackLayout order = new() { Spacing = 10 };
        Button up = NativeTheme.SecondaryButton("Move up");
        up.AutomationId = $"collection-move-up-{TargetToken()}";
        up.IsEnabled = item.CanMove && item.Index > 0;
        up.Clicked += async (_, _) => await RunWithConditionalRefreshAsync(() => Coordinator.TryApplyBoundCollectionMutationAsync(
            new WorkspaceMoveCollectionItemRequest(_target, item.Index - 1), expected,
            () => IsCollectionRenderCurrent(expected, generation)));
        order.Add(up);

        Button down = NativeTheme.SecondaryButton("Move down");
        down.AutomationId = $"collection-move-down-{TargetToken()}";
        int itemCount = expected.ActiveCollectionEditor?.Items.Count ?? 0;
        down.IsEnabled = item.CanMove && item.Index + 1 < itemCount;
        down.Clicked += async (_, _) => await RunWithConditionalRefreshAsync(() => Coordinator.TryApplyBoundCollectionMutationAsync(
            new WorkspaceMoveCollectionItemRequest(_target, item.Index + 1), expected,
            () => IsCollectionRenderCurrent(expected, generation)));
        order.Add(down);
        _body.Add(order);

        Button delete = NativeTheme.SecondaryButton("Delete item");
        delete.AutomationId = $"collection-delete-{TargetToken()}";
        NativeTheme.BindColor(delete, global::Microsoft.Maui.Controls.Button.TextColorProperty, NativeTheme.Danger);
        delete.IsEnabled = item.CanDelete;
        delete.Clicked += async (_, _) => await RunWithConditionalRefreshAsync(
            () => DeleteItemAsync(item, expected, generation));
        _body.Add(delete);
    }

    private async Task<bool> DeleteItemAsync(WorkspaceCollectionItemEditorState item,
        CharacterOverviewState expected, long generation)
    {
        if (!IsCollectionRenderCurrent(expected, generation) || !item.CanDelete) return false;
        bool confirmed = await _confirmLink("Delete item?",
            $"Delete {item.Label}? This change is saved to the open runner immediately.", "Delete", "Cancel");
        if (!confirmed) return false;
        bool applied = await Coordinator.TryApplyBoundCollectionMutationAsync(
            new WorkspaceDeleteCollectionItemRequest(_target), expected,
            () => IsCollectionRenderCurrent(expected, generation));
        if (applied && !_linkDeparted && generation == _linkRenderGeneration)
            await Navigation.PopAsync();
        return applied;
    }

    private void AddLinkedCharacterActions(WorkspaceCollectionItemEditorState item)
    {
        if (item.LinkedCharacter is not { } linked)
        {
            return;
        }
        CharacterOverviewState expected = Coordinator.State;
        long generation = _linkRenderGeneration;
        string authority = RunnerSessionCoordinator.LinkedEditorAuthority(expected, item);
        bool IsCurrent() => !_linkDeparted && generation == _linkRenderGeneration
            && FindCurrentItem() is { } current
            && RunnerSessionCoordinator.LinkedEditorAuthority(Coordinator.State, current) == authority;

        _body.Add(NativeTheme.Eyebrow("Linked runner"));
        Label status = NativeTheme.Body(
            linked.IsLinked
                ? linked.IdentityResolved
                    ? $"Linked to {item.Label} via {linked.DisplayName}."
                    : $"Linked file {linked.DisplayName} is unavailable. Replace it or remove the link."
                : "No Chummer5 runner is linked to this item.",
            linked.IdentityResolved || !linked.IsLinked ? NativeTheme.Muted : NativeTheme.Danger);
        status.AutomationId = $"collection-linked-status-{TargetToken()}";
        _body.Add(NativeTheme.Card(status));

        Button attach = NativeTheme.SecondaryButton(linked.IsLinked ? "Replace linked runner" : "Attach linked runner");
        attach.AutomationId = $"collection-linked-attach-{TargetToken()}";
        attach.IsEnabled = linked.CanAttach;
        attach.Clicked += async (_, _) =>
        {
            if (!attach.IsEnabled || !ReferenceEquals(attach.Parent, _body) || !IsCurrent()) return;
            await RunWithConditionalRefreshAsync(() => Coordinator.TryAttachBoundLinkedCharacterAsync(_target, expected, IsCurrent));
        };
        _body.Add(attach);

        Button remove = NativeTheme.SecondaryButton("Remove linked runner");
        remove.AutomationId = $"collection-linked-remove-{TargetToken()}";
        remove.IsEnabled = linked.CanRemove;
        NativeTheme.BindColor(remove, global::Microsoft.Maui.Controls.Button.TextColorProperty, NativeTheme.Danger);
        remove.Clicked += async (_, _) =>
        {
            if (!remove.IsEnabled || !ReferenceEquals(remove.Parent, _body) || !IsCurrent()) return;
            await RunWithConditionalRefreshAsync(async () =>
            {
                if (!IsCurrent()) return false;
                if (!await _confirmLink("Remove linked runner?",
                    "The original saved contact or pet identity will be shown again.", "Remove link", "Cancel")) return false;
                return await Coordinator.TryRemoveBoundLinkedCharacterAsync(_target, expected, IsCurrent);
            });
        };
        _body.Add(remove);
    }

    private void AddNestedActions(WorkspaceCollectionItemEditorState item,
        CharacterOverviewState expected, long generation)
    {
        if (item.AddableNestedKinds.Count == 0)
        {
            return;
        }

        _body.Add(NativeTheme.Eyebrow("Add child"));
        foreach (WorkspaceNestedCollectionKind nestedKind in item.AddableNestedKinds)
        {
            _body.Add(NativeTheme.NavigationRow(
                $"Add {RunnerSessionCoordinator.HumanizeId(nestedKind.ToString())}",
                "Create a child item under this entry",
                () => IsCollectionRenderCurrent(expected, generation)
                    ? Navigation.PushAsync(new NestedCollectionAddPage(Coordinator, _target, nestedKind, expected))
                    : Task.CompletedTask,
                automationId: $"collection-add-{Token(nestedKind.ToString())}-{TargetToken()}"));
        }
    }

    private void AddVehicleLocationActions(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Vehicle
            || _target.NestedKind is not null
            || item.VehicleLocations is null
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid vehicleId)
            || vehicleId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.Eyebrow("Vehicle locations"));
        if (item.VehicleLocations.Count == 0)
        {
            _body.Add(NativeTheme.Body("No locations are defined inside this vehicle.", NativeTheme.Muted));
        }
        else
        {
            VerticalStackLayout locations = new() { Spacing = 10 };
            foreach (WorkspaceLocationItemState location in item.VehicleLocations)
            {
                locations.Add(NativeTheme.Metric(
                    string.IsNullOrEmpty(location.Name) ? "Unnamed location" : location.Name,
                    string.IsNullOrEmpty(location.Notes) ? "No notes" : location.Notes));
            }
            _body.Add(NativeTheme.Card(locations));
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.NavigationRow(
            "Add location to vehicle",
            $"Create a location inside {item.Label}",
            () => Navigation.PushAsync(new VehicleLocationAddPage(
                Coordinator,
                workspaceId,
                contentRevision,
                vehicleId,
                item.Label)),
            automationId: $"vehicle-location-open-add-{vehicleId:N}"));
    }

    private void AddVehicleHomeNodeAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Vehicle
            || _target.NestedKind is not null
            || item.VehicleHomeNode is not { } homeNode
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid vehicleId)
            || vehicleId == Guid.Empty)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Matrix identity"));
        _body.Add(NativeTheme.NavigationRow(
            "Vehicle Home Node",
            homeNode ? "This vehicle is the runner's Home Node" : "This vehicle is not the runner's Home Node",
            () => Navigation.PushAsync(new VehicleHomeNodePage(
                Coordinator,
                workspaceId,
                contentRevision,
                vehicleId,
                item.Label,
                homeNode)),
            automationId: $"vehicle-home-node-open-{vehicleId:N}"));
    }

    private void AddVehicleEquipmentInstalledAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Vehicle
            || _target.NestedKind is not null
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid vehicleId)
            || vehicleId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.NavigationRow(
            "Installed equipment",
            "Edit exact Weapon Mount, Vehicle Mod, Weapon, or Weapon Accessory Installed state",
            async () =>
            {
                VehicleEquipmentInstalledEditorState? editor = await Coordinator
                    .PrepareVehicleEquipmentInstalledEditAsync(vehicleId);
                if (editor is not null && editor.Nodes.Count > 0)
                {
                    await Navigation.PushAsync(new VehicleEquipmentInstalledPage(Coordinator, editor));
                }
            },
            automationId: $"vehicle-equipment-installed-open-{vehicleId:N}"));
    }

    private void AddVehicleDataProcessingFirewallSwapAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Vehicle || _target.NestedKind is not null
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid vehicleId) || vehicleId == Guid.Empty) return;
        _body.Add(NativeTheme.NavigationRow(
            "Swap Vehicle Matrix values",
            "Swap raw Attack, Sleaze, Data Processing, or Firewall on an eligible Vehicle root; descendants remain fail-closed",
            async () =>
            {
                VehicleDataProcessingFirewallSwapEditorState? editor = await Coordinator
                    .PrepareVehicleDataProcessingFirewallSwapEditAsync(vehicleId);
                if (editor is not null)
                    await Navigation.PushAsync(new VehicleDataProcessingFirewallSwapPage(Coordinator, editor));
            },
            automationId: $"vehicle-dp-firewall-swap-open-{vehicleId:N}"));
    }

    private void AddCyberwareModularMountAction()
    {
        if (_target.Kind != WorkspaceCollectionKind.Cyberware || Coordinator.State.Profile?.Created != true
            || !Guid.TryParse(_target.NestedItemId ?? _target.ItemId, out Guid moduleId) || moduleId == Guid.Empty) return;
        CharacterOverviewState origin = Coordinator.State;
        long appearance = CaptureAppearanceGeneration();
        bool Current() => IsCurrentAppearanceGeneration(appearance) && !_linkDeparted
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && Coordinator.State.WorkspaceId == origin.WorkspaceId
            && Coordinator.State.ContentRevision == origin.ContentRevision
            && origin.DisplayOwnerContext is { } owner && Coordinator.IsCareerNavigationOwnerCurrent(owner)
            && Coordinator.State.DisplayOwnerContext == owner && FindCurrentItem() is not null;

        Label status = NativeTheme.Body(Sr5CareerFlowStrings.Text("Loading connector options…"), NativeTheme.Muted);
        status.AutomationId = $"cyberware-modular-mount-status-{moduleId:N}";
        status.IsVisible = false;
        _body.Add(NativeTheme.NavigationRow(Sr5CareerFlowStrings.Text("Modular cyberlimb mount"),
            Sr5CareerFlowStrings.Text("Review attaching, detaching or replacing this owned module."),
            () => RunWithConditionalRefreshAsync(async () =>
            {
                if (!Current()) return false;
                status.Text = Sr5CareerFlowStrings.Text("Loading connector options…");
                status.IsVisible = true;
                var editor = await Coordinator.PrepareCyberwareModularMountAsync(moduleId);
                if (!Current()) return false;
                if (editor is null)
                {
                    status.IsVisible = false;
                    await DisplayAlertAsync(Sr5CareerFlowStrings.Text("Modular cyberlimb mount"),
                        Sr5CareerFlowStrings.Text("Connector options are unavailable. Check that you selected a modular limb, then try again."),
                        Sr5CareerFlowStrings.Text("OK"));
                    return false;
                }
                if (editor.WorkspaceId != origin.WorkspaceId || editor.ContentRevision != origin.ContentRevision
                    || editor.OriginalOwner != origin.DisplayOwnerContext) return false;
                await Navigation.PushAsync(new CyberwareModularMountPage(Coordinator, editor));
                return false;
            }), automationId: $"cyberware-modular-mount-open-{moduleId:N}"));
        _body.Add(status);
    }

    private void AddCyberwareMatrixSwapAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Cyberware || _target.NestedKind is not null
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid cyberwareId)
            || cyberwareId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.NavigationRow(
            "Swap Cyberware Matrix values",
            "Swap raw Attack, Sleaze, Data Processing, or Firewall on an eligible Cyberware root; descendants remain fail-closed",
            async () =>
            {
                CyberwareMatrixSwapEditorState? editor = await Coordinator
                    .PrepareCyberwareMatrixSwapEditAsync(cyberwareId);
                if (editor is not null)
                    await Navigation.PushAsync(new CyberwareMatrixSwapPage(Coordinator, editor));
            },
            automationId: $"cyberware-matrix-swap-open-{cyberwareId:N}"));
    }

    private void AddWeaponMatrixSwapAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Weapon
            || _target.NestedKind is not null
            || Coordinator.State.Profile?.Created != true
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid weaponId)
            || weaponId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.NavigationRow(
            "Swap Weapon Matrix values",
            "Swap raw Attack, Sleaze, Data Processing, or Firewall on an eligible direct Career Weapon; descendants remain fail-closed",
            async () =>
            {
                WeaponMatrixSwapEditorState? editor = await Coordinator
                    .PrepareWeaponMatrixSwapEditAsync(weaponId);
                if (editor is not null)
                {
                    await Navigation.PushAsync(new WeaponMatrixSwapPage(Coordinator, editor));
                }
            },
            automationId: $"weapon-matrix-swap-open-{weaponId:N}"));
    }

    private void AddCareerWeaponFireAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Weapon
            || _target.NestedKind is not null
            || Coordinator.State.Profile?.Created != true
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid weaponId)
            || weaponId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.NavigationRow(
            "Fire weapon",
            $"Spend ammunition from {item.Label}'s active saved clip using its exact Chummer5 Career firing modes",
            async () =>
            {
                CareerWeaponFireEditorState? editor = await Coordinator
                    .PrepareCareerWeaponFireAsync(weaponId);
                if (editor is not null)
                {
                    await Navigation.PushAsync(new CareerWeaponFirePage(Coordinator, editor));
                }
            },
            automationId: $"career-weapon-fire-open-{weaponId:N}"));
    }

    private void AddVehicleWeaponFiringModeAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Vehicle || _target.NestedKind is not null
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid vehicleId)
            || vehicleId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.NavigationRow(
            "Vehicle Weapon firing modes",
            "Choose the control mode for a vehicle weapon or a mounted weapon",
            async () =>
            {
                VehicleWeaponFiringModeEditorState? editor = await Coordinator
                    .PrepareVehicleWeaponFiringModeEditAsync(vehicleId);
                if (editor is null)
                    return;
                if (editor.Weapons.Count == 0)
                {
                    await DisplayAlertAsync(
                        "No eligible weapons",
                        "This vehicle has no ranged or ammo-using melee weapon with a saved control mode.",
                        "OK");
                    return;
                }
                await Navigation.PushAsync(new VehicleWeaponFiringModeListPage(Coordinator, editor));
            },
            automationId: $"vehicle-weapon-firing-mode-list-open-{vehicleId:N}"));
    }

    private void AddArmorHomeNodeAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Armor
            || _target.NestedKind is not null
            || item.ArmorHomeNode is not { } homeNode
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid armorId)
            || armorId == Guid.Empty)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Matrix identity"));
        _body.Add(NativeTheme.NavigationRow(
            "Armor Home Node",
            homeNode ? "This armor is the runner's Home Node" : "This armor is not the runner's Home Node",
            () => Navigation.PushAsync(new ArmorHomeNodePage(
                Coordinator,
                workspaceId,
                contentRevision,
                armorId,
                item.Label,
                homeNode)),
            automationId: $"armor-home-node-open-{armorId:N}"));
    }

    private void AddWeaponHomeNodeAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Weapon
            || _target.NestedKind is not null
            || item.WeaponHomeNode is not { Visible: true } semantics
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid weaponId)
            || weaponId == Guid.Empty
            || semantics.WeaponId != weaponId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Matrix identity"));
        _body.Add(NativeTheme.NavigationRow(
            "Weapon Home Node",
            semantics.HomeNode
                ? "This weapon is the runner's Home Node"
                : semantics.Enabled
                    ? "Eligible AI Matrix owner; this weapon is not the Home Node"
                    : "Visible for this AI, but Chummer5 currently disables the control",
            () => Navigation.PushAsync(new WeaponHomeNodePage(
                Coordinator,
                workspaceId,
                contentRevision,
                weaponId,
                item.Label,
                semantics)),
            automationId: $"weapon-home-node-open-{weaponId:N}"));
    }

    private void AddArmorActiveCommlinkAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Armor
            || _target.NestedKind is not null
            || item.ArmorActiveCommlink is not { } activeCommlink
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid armorId)
            || armorId == Guid.Empty)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Matrix identity"));
        _body.Add(NativeTheme.NavigationRow(
            "Armor Active Commlink",
            activeCommlink
                ? "This armor is the runner's active commlink"
                : "This armor is not the runner's active commlink",
            () => Navigation.PushAsync(new ArmorActiveCommlinkPage(
                Coordinator,
                workspaceId,
                contentRevision,
                armorId,
                item.Label,
                activeCommlink)),
            automationId: $"armor-active-commlink-open-{armorId:N}"));
    }

    private void AddWeaponActiveCommlinkAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Weapon
            || _target.NestedKind is not null
            || item.WeaponActiveCommlink is not { IsCommlink: true } semantics
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid weaponId)
            || weaponId == Guid.Empty
            || semantics.WeaponId != weaponId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Matrix identity"));
        _body.Add(NativeTheme.NavigationRow(
            "Weapon Active Commlink",
            semantics.ActiveCommlink
                ? "This weapon is the runner's active commlink"
                : "This weapon is not the runner's active commlink",
            () => Navigation.PushAsync(new WeaponActiveCommlinkPage(
                Coordinator,
                workspaceId,
                contentRevision,
                weaponId,
                item.Label,
                semantics)),
            automationId: $"weapon-active-commlink-open-{weaponId:N}"));
    }

    private void AddGearActiveCommlinkAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Gear
            || _target.NestedKind is not null
            || item.GearActiveCommlink is not { IsCommlink: true } semantics
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid gearId)
            || gearId == Guid.Empty
            || semantics.GearId != gearId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Matrix identity"));
        _body.Add(NativeTheme.NavigationRow(
            "Gear Active Commlink",
            semantics.ActiveCommlink
                ? "This gear is the runner's active commlink"
                : "This gear is not the runner's active commlink",
            () => Navigation.PushAsync(new GearActiveCommlinkPage(
                Coordinator,
                workspaceId,
                contentRevision,
                gearId,
                item.Label,
                semantics)),
            automationId: $"gear-active-commlink-open-{gearId:N}"));
    }

    private void AddCyberwareActiveCommlinkAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Cyberware
            || _target.NestedKind is not null
            || item.CyberwareActiveCommlink is not { IsCommlink: true } semantics
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid cyberwareId)
            || cyberwareId == Guid.Empty
            || semantics.CyberwareId != cyberwareId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Matrix identity"));
        _body.Add(NativeTheme.NavigationRow(
            "Cyberware Active Commlink",
            semantics.ActiveCommlink
                ? "This cyberware is the runner's active commlink"
                : "This cyberware is not the runner's active commlink",
            () => Navigation.PushAsync(new CyberwareActiveCommlinkPage(
                Coordinator,
                workspaceId,
                contentRevision,
                cyberwareId,
                item.Label,
                semantics)),
            automationId: $"cyberware-active-commlink-open-{cyberwareId:N}"));
    }

    private void AddVehicleActiveCommlinkAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Vehicle
            || _target.NestedKind is not null
            || item.VehicleActiveCommlink is not
                { IsCommlink: true, Visible: true, Enabled: true,
                  Economics: { NuyenDelta: 0m, KarmaDelta: 0 } } semantics
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid vehicleId)
            || vehicleId == Guid.Empty
            || semantics.VehicleId != vehicleId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Matrix identity"));
        _body.Add(NativeTheme.NavigationRow(
            "Vehicle Active Commlink",
            semantics.ActiveCommlink
                ? "This Vehicle is the runner's active commlink"
                : "This Vehicle is not the runner's active commlink",
            () => Navigation.PushAsync(new VehicleActiveCommlinkPage(
                Coordinator,
                workspaceId,
                contentRevision,
                vehicleId,
                item.Label,
                semantics)),
            automationId: $"vehicle-active-commlink-open-{vehicleId:N}"));
    }

    private void AddPrototypeTranshumanAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Cyberware
            || _target.NestedKind is not null
            || item.PrototypeTranshuman is not { } semantics
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid cyberwareId)
            || cyberwareId == Guid.Empty
            || semantics.CyberwareId != cyberwareId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Creation Essence"));
        _body.Add(NativeTheme.NavigationRow(
            "Prototype Transhuman",
            semantics.PrototypeTranshuman
                ? "This Bioware hierarchy uses the Prototype Transhuman allowance"
                : "This Bioware hierarchy consumes normal Essence",
            () => Navigation.PushAsync(new PrototypeTranshumanPage(
                Coordinator,
                workspaceId,
                contentRevision,
                cyberwareId,
                item.Label,
                semantics)),
            automationId: $"prototype-transhuman-open-{cyberwareId:N}"));
    }

    private void AddArmorDamageAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Armor
            || _target.NestedKind is not null
            || item.ArmorDamageAdjustment is not { } armorDamage
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid armorId)
            || armorId == Guid.Empty
            || armorId != armorDamage.ArmorId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Armor degradation"));
        _body.Add(NativeTheme.NavigationRow(
            "Armor Condition",
            $"Damage {armorDamage.Damage.ToString(CultureInfo.InvariantCulture)} / {armorDamage.Maximum.ToString(CultureInfo.InvariantCulture)}",
            () => Navigation.PushAsync(new ArmorDamagePage(
                Coordinator,
                workspaceId,
                contentRevision,
                item.Label,
                armorDamage)),
            automationId: $"armor-damage-open-{armorId:N}"));
    }

    private void AddArmorEquipmentAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Armor
            || _target.NestedKind is not null
            || item.ArmorEquipment is not { } equipment
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid armorId)
            || armorId == Guid.Empty
            || armorId != equipment.ArmorId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Armor loadout"));
        _body.Add(NativeTheme.NavigationRow(
            "Armor Equipment",
            equipment.Equipped ? "This armor is equipped" : "This armor is unequipped",
            () => Navigation.PushAsync(new ArmorEquipmentPage(
                Coordinator,
                workspaceId,
                contentRevision,
                item.Label,
                equipment)),
            automationId: $"armor-equipment-open-{armorId:N}"));
    }

    private void AddArmorTreeFlagAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Armor
            || _target.NestedKind is not null
            || Coordinator.State.Profile?.Created != false
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid armorId)
            || armorId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.Eyebrow("Creation armor tree"));
        _body.Add(NativeTheme.NavigationRow(
            "Stolen & Black Market",
            "Edit the exact selected Armor, ArmorMod, or recursively nested Gear node",
            async () =>
            {
                ArmorTreeFlagEditorState? editor = await Coordinator
                    .PrepareArmorTreeFlagEditAsync(armorId);
                if (editor is not null)
                {
                    await Navigation.PushAsync(new ArmorTreeFlagPage(Coordinator, editor));
                }
            },
            automationId: $"armor-tree-flags-open-{armorId:N}"));
    }

    private void AddGearStolenAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Gear
            || _target.NestedKind is not null
            || Coordinator.State.Profile?.Created != false
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid gearId)
            || gearId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.Eyebrow("Creation Gear tree"));
        _body.Add(NativeTheme.NavigationRow(
            "Stolen",
            "Edit the exact selected Gear or recursively nested child when the saved Nuyen/Stolen rule applies",
            async () =>
            {
                GearStolenEditorState? editor = await Coordinator
                    .PrepareGearStolenEditAsync(gearId);
                if (editor is not null)
                {
                    await Navigation.PushAsync(new GearStolenPage(Coordinator, editor));
                }
            },
            automationId: $"gear-stolen-open-{gearId:N}"));
    }

    private void AddGearEquipmentAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Gear
            || _target.NestedKind is not null
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid gearId)
            || gearId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.Eyebrow("Gear loadout"));
        _body.Add(NativeTheme.NavigationRow(
            "Equipped",
            "Edit the exact selected Gear or recursively nested child with zero Create/Career cost",
            async () =>
            {
                GearEquipmentEditorState? editor = await Coordinator
                    .PrepareGearEquipmentEditAsync(gearId);
                if (editor is not null)
                {
                    await Navigation.PushAsync(new GearEquipmentPage(Coordinator, editor));
                }
            },
            automationId: $"gear-equipment-open-{gearId:N}"));
    }

    private void AddGearWirelessAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Gear
            || _target.NestedKind is not null
            || Coordinator.State.Profile?.Created != true
            || Coordinator.State.WorkspaceId is null
            || !item.ToggleValues.Any(value =>
                value.Field == WorkspaceCollectionToggleField.WirelessEnabled
                && value.IsEnabled)
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid gearId)
            || gearId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.NavigationRow(
            "Wireless",
            "Edit the exact selected Career Gear or recursively nested child with zero cost",
            async () =>
            {
                GearWirelessEditorState? editor = await Coordinator
                    .PrepareGearWirelessEditAsync(gearId);
                if (editor is not null)
                {
                    await Navigation.PushAsync(new GearWirelessPage(Coordinator, editor));
                }
            },
            automationId: $"gear-wireless-open-{gearId:N}"));
    }

    private void AddGearOverclockerAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Gear
            || _target.NestedKind is not null
            || Coordinator.State.Profile?.Created != true
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid gearId)
            || gearId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.Eyebrow("Career Cyberdeck Gear"));
        _body.Add(NativeTheme.NavigationRow(
            "Overclocker",
            "Choose the boosted Matrix attribute for an eligible Cyberdeck in this saved Gear tree",
            async () =>
            {
                GearOverclockerEditorState? editor = await Coordinator
                    .PrepareGearOverclockerEditAsync(gearId);
                if (editor is not null)
                {
                    await Navigation.PushAsync(new GearOverclockerPage(Coordinator, editor));
                }
            },
            automationId: $"gear-overclocker-open-{gearId:N}"));
    }

    private void AddGearAttackSwapAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Gear
            || _target.NestedKind is not null
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid gearId)
            || gearId == Guid.Empty)
            return;

        _body.Add(NativeTheme.Eyebrow("Matrix Gear"));
        _body.Add(NativeTheme.NavigationRow(
            "Swap Attack",
            "Swap the saved raw Attack value with Sleaze, Data Processing, or Firewall on eligible Gear",
            async () =>
            {
                GearAttackSwapEditorState? editor = await Coordinator.PrepareGearAttackSwapEditAsync(gearId);
                if (editor is not null)
                    await Navigation.PushAsync(new GearAttackSwapPage(Coordinator, editor));
            },
            automationId: $"gear-attack-swap-open-{gearId:N}"));
    }

    private void AddGearSleazeSwapAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Gear || _target.NestedKind is not null
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid gearId) || gearId == Guid.Empty) return;
        _body.Add(NativeTheme.NavigationRow("Swap Sleaze",
            "Swap the saved raw Sleaze value with Attack, Data Processing, or Firewall on eligible Gear",
            async () =>
            {
                GearSleazeSwapEditorState? editor = await Coordinator.PrepareGearSleazeSwapEditAsync(gearId);
                if (editor is not null) await Navigation.PushAsync(new GearSleazeSwapPage(Coordinator, editor));
            }, automationId: $"gear-sleaze-swap-open-{gearId:N}"));
    }

    private void AddGearDataProcessingFirewallSwapAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Gear || _target.NestedKind is not null
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid gearId) || gearId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.NavigationRow(
            "Swap Data Processing / Firewall",
            "Swap either saved raw value with another base Matrix attribute on eligible Gear",
            async () =>
            {
                GearDataProcessingFirewallSwapEditorState? editor = await Coordinator
                    .PrepareGearDataProcessingFirewallSwapEditAsync(gearId);
                if (editor is not null)
                {
                    await Navigation.PushAsync(
                        new GearDataProcessingFirewallSwapPage(Coordinator, editor));
                }
            },
            automationId: $"gear-dp-firewall-swap-open-{gearId:N}"));
    }

    private void AddWeaponStolenAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Weapon
            || _target.NestedKind is not null
            || Coordinator.State.Profile?.Created != false
            || Coordinator.State.WorkspaceId is null
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid weaponId)
            || weaponId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.Eyebrow("Creation Weapon tree"));
        _body.Add(NativeTheme.NavigationRow(
            "Stolen",
            "Edit the exact selected Weapon, accessory, or nested accessory Gear when the Nuyen/Stolen rule applies",
            async () =>
            {
                WeaponStolenEditorState? editor = await Coordinator
                    .PrepareWeaponStolenEditAsync(weaponId);
                if (editor is not null)
                {
                    await Navigation.PushAsync(new WeaponStolenPage(Coordinator, editor));
                }
            },
            automationId: $"weapon-stolen-open-{weaponId:N}"));
    }

    private void AddWeaponAccessoryIncludedAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Weapon
            || _target.NestedKind != WorkspaceNestedCollectionKind.WeaponAccessory
            || item.WeaponAccessoryIncludedInWeapon is not { } includedInWeapon
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid weaponId)
            || weaponId == Guid.Empty
            || !Guid.TryParseExact(_target.NestedItemId, "D", out Guid accessoryId)
            || accessoryId == Guid.Empty)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Weapon configuration"));
        _body.Add(NativeTheme.NavigationRow(
            "Included in Weapon",
            includedInWeapon
                ? "This accessory is part of the base weapon configuration"
                : "This accessory has separate cost and weight",
            () => Navigation.PushAsync(new WeaponAccessoryIncludedPage(
                Coordinator,
                workspaceId,
                contentRevision,
                weaponId,
                accessoryId,
                item.Label,
                includedInWeapon)),
            automationId: $"weapon-accessory-included-open-{accessoryId:N}"));
    }

    private void AddGearQuantityLifecycleAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Gear
            || _target.NestedKind is not null
            || item.GearQuantityLifecycle is not { } lifecycle
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || lifecycle.GearId == Guid.Empty)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Career inventory"));
        _body.Add(NativeTheme.NavigationRow(
            "Gear Quantity",
            "Increase, reduce, split, or merge this exact saved stack",
            () => Navigation.PushAsync(new GearQuantityPage(
                Coordinator,
                workspaceId,
                contentRevision,
                item.Label,
                lifecycle)),
            automationId: $"gear-quantity-open-{lifecycle.GearId:N}"));
    }

    private void AddLifestyleIncrementAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Lifestyle
            || _target.NestedKind is not null
            || item.LifestyleIncrement is not { } increment
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid lifestyleId)
            || lifestyleId == Guid.Empty
            || lifestyleId != increment.LifestyleId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        string unit = increment.Unit switch
        {
            CharacterLifestyleIncrementUnit.Day => "day",
            CharacterLifestyleIncrementUnit.Week => "week",
            _ => "month"
        };
        _body.Add(NativeTheme.Eyebrow(increment.CareerMode ? "Career Lifestyle" : "Creation Lifestyle"));
        _body.Add(NativeTheme.NavigationRow(
            "Lifestyle Intervals",
            $"{increment.Increments.ToString(CultureInfo.InvariantCulture)} {unit} interval(s)",
            () => Navigation.PushAsync(new LifestyleIncrementPage(
                Coordinator,
                workspaceId,
                contentRevision,
                item.Label,
                increment)),
            automationId: $"lifestyle-increments-open-{lifestyleId:N}"));
    }

    private void AddCreationLifestyleDeleteAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Lifestyle
            || _target.NestedKind is not null
            || Coordinator.State.Profile?.Created != false
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid lifestyleId)
            || lifestyleId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.Eyebrow("Creation Lifestyle removal"));
        Button delete = NativeTheme.SecondaryButton("Delete Lifestyle");
        delete.AutomationId = $"creation-lifestyle-delete-{lifestyleId:N}";
        NativeTheme.BindColor(delete, global::Microsoft.Maui.Controls.Button.TextColorProperty, NativeTheme.Danger);
        delete.Clicked += async (_, _) => await RunAsync(async () =>
        {
            CreationLifestyleDeleteEditorState? editor =
                await Coordinator.PrepareCreationLifestyleDeleteAsync();
            if (editor is null)
            {
                return;
            }

            CharacterCreationLifestyleDeleteState[] matches = editor.Lifestyles
                .Where(candidate => candidate.Identity.LifestyleId == lifestyleId)
                .Take(2)
                .ToArray();
            if (matches.Length != 1 || !matches[0].CanDelete)
            {
                await DisplayAlertAsync(
                    "Lifestyle unavailable",
                    "The selected Lifestyle no longer has one exact removable Creation identity. Reopen it before deleting.",
                    "OK");
                return;
            }

            CharacterCreationLifestyleDeleteState selected = matches[0];
            bool confirmed = !Coordinator.ApplicationSettings.ConfirmDelete
                || await DisplayAlertAsync(
                    "Delete Lifestyle?",
                    $"Delete {selected.DisplayName}? Its Lifestyle Qualities and exact source-bound Improvements will also be removed. Nuyen is not refunded.",
                    "Delete",
                    "Cancel");
            if (!confirmed)
            {
                return;
            }

            await Coordinator.ApplyCreationLifestyleDeleteAsync(
                new CreationLifestyleDeleteRequest(
                    editor.WorkspaceId,
                    editor.ContentRevision,
                    selected.Identity,
                    selected.Revision,
                    Confirmed: true));
            if (Coordinator.State.Error is null)
            {
                await Navigation.PopAsync();
            }
        });
        _body.Add(delete);
    }

    private void AddQualityLevelAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Quality
            || _target.NestedKind is not null
            || item.QualityLevel is not { } qualityLevel
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid qualityId)
            || qualityId == Guid.Empty
            || qualityId != qualityLevel.QualityId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow(qualityLevel.CareerMode ? "Career quality" : "Creation quality"));
        _body.Add(NativeTheme.NavigationRow(
            "Quality Level",
            $"Level {qualityLevel.Level.ToString(CultureInfo.InvariantCulture)} of {qualityLevel.MaximumLevel.ToString(CultureInfo.InvariantCulture)}",
            () => Navigation.PushAsync(new QualityLevelPage(
                Coordinator,
                workspaceId,
                contentRevision,
                item.Label,
                qualityLevel)),
            automationId: $"quality-level-open-{qualityId:N}"));
    }

    private void AddCritterPowerCountAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.CritterPower
            || _target.NestedKind is not null
            || item.CritterPowerCount is not { } countState
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid critterPowerId)
            || critterPowerId == Guid.Empty
            || critterPowerId != countState.CritterPowerId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Critter Power limit"));
        _body.Add(NativeTheme.NavigationRow(
            "Counts towards limit",
            countState.CountsTowardsLimit
                ? "This power counts towards the Critter Power limit"
                : "This power is excluded from the Critter Power limit",
            () => Navigation.PushAsync(new CritterPowerCountPage(
                Coordinator,
                workspaceId,
                contentRevision,
                item.Label,
                countState)),
            automationId: $"critter-power-count-open-{critterPowerId:N}"));
    }

    private void AddSpiritFetteredAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Spirit
            || _target.NestedKind is not null
            || item.SpiritFettering is not { } fettering
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid spiritId)
            || spiritId == Guid.Empty
            || spiritId != fettering.SpiritId)
        {
            return;
        }

        if (fettering.Created)
        {
            var entry = Coordinator.CaptureCareerSocialEntry();
            if (entry is null) return;
            _body.Add(NativeTheme.NavigationRow(
                Sr5CareerFlowStrings.Text("Career · Spirits and sprites"),
                Sr5CareerFlowStrings.Text("Review Fetter, Sprite Pet, or Unfetter for an owned entity."),
                () => Coordinator.IsCareerSocialEntryCurrent(entry)
                    ? Navigation.PushAsync(new CareerSpiritFetteringPage(Coordinator, entry, spiritId)) : Task.CompletedTask,
                automationId: $"spirit-fettered-open-{spiritId:N}"));
            return;
        }
        long contentRevision = Coordinator.State.ContentRevision;
        var binding = Coordinator.CaptureSpiritFetteredEditorBinding();
        string label = fettering.EntityType == "Sprite" ? "Sprite Pet" : "Fettered Spirit";
        string status = fettering.Fettered
            ? $"This {fettering.EntityType.ToLowerInvariant()} is {label.ToLowerInvariant()}"
            : $"This {fettering.EntityType.ToLowerInvariant()} is not {label.ToLowerInvariant()}";
        _body.Add(NativeTheme.Eyebrow("Spirit services"));
        _body.Add(NativeTheme.NavigationRow(
            label,
            status,
            () => Coordinator.IsSpiritFetteredEditorCurrent(binding) ? Navigation.PushAsync(new SpiritFetteredPage(
                Coordinator,
                workspaceId,
                contentRevision,
                item.Label,
                fettering, binding)) : Task.CompletedTask,
            automationId: $"spirit-fettered-open-{spiritId:N}"));
    }

    private void AddSpiritNameChoiceAction(WorkspaceCollectionItemEditorState item)
    {
        if (_target.Kind != WorkspaceCollectionKind.Spirit
            || _target.NestedKind is not null
            || item.SpiritNameChoice is not { } nameChoice
            || Coordinator.State.WorkspaceId is not { } workspaceId
            || !Guid.TryParseExact(_target.ItemId, "D", out Guid spiritId)
            || spiritId == Guid.Empty
            || spiritId != nameChoice.SpiritId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        _body.Add(NativeTheme.Eyebrow("Spirit tradition"));
        _body.Add(NativeTheme.NavigationRow(
            $"{nameChoice.EntityType} metatype",
            nameChoice.CurrentName,
            () => Navigation.PushAsync(new SpiritNameChoicePage(
                Coordinator,
                workspaceId,
                contentRevision,
                item.Label,
                nameChoice)),
            automationId: $"spirit-name-choice-open-{spiritId:N}"));
    }

    private void AddCyberwareCommerceAction(WorkspaceCollectionItemEditorState item)
    {
        string selectedId = item.Target.NestedItemId ?? item.Target.ItemId;
        if (_target.Kind != WorkspaceCollectionKind.Cyberware
            || !item.CyberwareCommerceRequired
            || !Guid.TryParseExact(selectedId, "D", out Guid cyberwareId)
            || cyberwareId == Guid.Empty)
        {
            return;
        }

        _body.Add(NativeTheme.Eyebrow("Career commerce"));
        _body.Add(NativeTheme.NavigationRow(
            "Upgrade or Sell",
            "Quote this exact saved Cyberware by stable identity",
            async () =>
            {
                CyberwareCommerceEditorState? state = await Coordinator
                    .PrepareCyberwareCommerceEditAsync(cyberwareId);
                if (state is null)
                {
                    await DisplayAlertAsync(
                        "Cyberware Commerce",
                        Coordinator.State.Error ?? "Exact Cyberware commerce is unavailable.",
                        "OK");
                    return;
                }
                await Navigation.PushAsync(new CyberwareCommercePage(Coordinator, state));
            },
            automationId: $"cyberware-commerce-open-{cyberwareId:N}"));
    }

    private string TargetToken() => Token(_target.NestedItemId ?? _target.ItemId);

    private static string TextFieldToken(
        WorkspaceCollectionKind kind,
        WorkspaceCollectionTextField field)
        => (kind, field) switch
        {
            (_, WorkspaceCollectionTextField.GearName) => "gearname",
            (WorkspaceCollectionKind.Lifestyle, WorkspaceCollectionTextField.CustomName) => "lifestylename",
            (WorkspaceCollectionKind.Lifestyle, WorkspaceCollectionTextField.Notes) => "notes",
            (WorkspaceCollectionKind.Lifestyle, WorkspaceCollectionTextField.NotesColor) => "notescolor",
            _ => Token(field.ToString())
        };

    internal static bool TargetsMatch(WorkspaceCollectionItemTarget left, WorkspaceCollectionItemTarget right)
        => left.Kind == right.Kind
            && left.NestedKind == right.NestedKind
            && string.Equals(left.ItemId, right.ItemId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(left.NestedItemId, right.NestedItemId, StringComparison.OrdinalIgnoreCase);

    internal static string Token(string value)
        => new(value.Trim().ToLowerInvariant().Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray());
}

internal sealed class NestedCollectionAddPage : NativePageBase
{
    private readonly WorkspaceCollectionItemTarget _parent;
    private readonly WorkspaceNestedCollectionKind _nestedKind;
    private readonly CharacterOverviewState _expected;
    private long _renderGeneration;
    private bool _departed;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private Entry _name = null!;
    private Entry _category = null!;
    private Entry _source = null!;
    private Editor _notes = null!;
    private Entry _customName = null!;
    private Entry _rating = null!;
    private Entry? _quantity;
    private Switch _equipped = null!;
    private Switch _wireless = null!;

    public NestedCollectionAddPage(
        RunnerSessionCoordinator coordinator,
        WorkspaceCollectionItemTarget parent,
        WorkspaceNestedCollectionKind nestedKind,
        CharacterOverviewState? expected = null) : base(coordinator)
    {
        _parent = parent with { NestedKind = null, NestedItemId = null };
        _nestedKind = nestedKind;
        _expected = expected ?? coordinator.State;
        Title = $"Add {RunnerSessionCoordinator.HumanizeId(nestedKind.ToString())}";
        AutomationId = $"nested-add-{CollectionItemEditorPage.Token(nestedKind.ToString())}";
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        long generation = ++_renderGeneration;
        _body.Clear();
        _body.Add(NativeTheme.Eyebrow("Child item"));
        _body.Add(NativeTheme.Title(Title));
        _name = AddTextField("Name · required", "nested-name");
        _category = AddTextField("Category", "nested-category");
        _source = AddTextField("Source", "nested-source");
        _notes = NativeTheme.TextArea("nested-notes", string.Empty);
        _body.Add(NativeTheme.FieldLabel("Notes"));
        _body.Add(NativeTheme.Card(_notes, new Thickness(12, 6)));
        _customName = AddTextField("Custom name", "nested-custom-name");
        _rating = AddTextField("Rating", "nested-rating", "0", Keyboard.Numeric);
        _quantity = _nestedKind == WorkspaceNestedCollectionKind.Gear
            ? AddTextField("Quantity", "nested-quantity", "1", Keyboard.Numeric)
            : null;
        _equipped = AddToggle("Equipped", "nested-equipped", true);
        _wireless = AddToggle("Wireless enabled", "nested-wireless", false);

        Button save = NativeTheme.PrimaryButton("Add item");
        save.AutomationId = "nested-save";
        save.Clicked += async (_, _) => await RunWithConditionalRefreshAsync(() => SaveAsync(generation));
        _body.Add(save);
    }

    protected override void OnAppearing()
    {
        _departed = false;
        _renderGeneration++;
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        _departed = true;
        _renderGeneration++;
        base.OnDisappearing();
    }

    private bool IsRenderCurrent(long generation)
        => !_departed && generation == _renderGeneration
           && ReferenceEquals(Coordinator.State.ActiveCollectionEditor, _expected.ActiveCollectionEditor);

    private Entry AddTextField(string label, string automationId, string value = "", Keyboard? keyboard = null)
    {
        _body.Add(NativeTheme.FieldLabel(label));
        Entry entry = NativeTheme.TextField(automationId, value);
        if (keyboard is not null)
        {
            entry.Keyboard = keyboard;
        }

        _body.Add(entry);
        return entry;
    }

    private Switch AddToggle(string label, string automationId, bool value)
    {
        Switch toggle = NativeTheme.WithColors(new Switch() { AutomationId = automationId, IsToggled = value, OnColor = NativeTheme.Signal }, global::Microsoft.Maui.Controls.Switch.OnColorProperty);
        Grid row = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        row.Add(NativeTheme.FieldLabel(label), 0, 0);
        row.Add(toggle, 1, 0);
        _body.Add(NativeTheme.Card(row));
        return toggle;
    }

    private async Task<bool> SaveAsync(long generation)
    {
        if (!IsRenderCurrent(generation)) return false;
        if (string.IsNullOrWhiteSpace(_name.Text))
        {
            await DisplayAlertAsync("Name required", "Enter a name before adding this item.", "OK");
            return false;
        }

        if (!int.TryParse(_rating.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rating)
            || rating is < 0 or > 1000)
        {
            await DisplayAlertAsync("Invalid rating", "Enter a whole number from 0 to 1000.", "OK");
            return false;
        }

        decimal quantity = 1m;
        if (_quantity is not null
            && (!decimal.TryParse(_quantity.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out quantity)
                || quantity <= 0m
                || quantity > 1_000_000m))
        {
            await DisplayAlertAsync("Invalid quantity", "Enter a value greater than 0 and no greater than 1000000.", "OK");
            return false;
        }

        bool applied = await Coordinator.TryApplyBoundCollectionMutationAsync(new WorkspaceAddNestedCollectionItemRequest(
            _parent,
            _nestedKind,
            new WorkspaceNestedItemDraft(
                Name: _name.Text.Trim(),
                Category: EmptyToNull(_category.Text),
                Source: EmptyToNull(_source.Text),
                Notes: EmptyToNull(_notes.Text),
                CustomName: EmptyToNull(_customName.Text),
                Rating: rating,
                Quantity: quantity,
                Equipped: _equipped.IsToggled,
                WirelessEnabled: _wireless.IsToggled)), _expected, () => IsRenderCurrent(generation));
        if (applied && !_departed && generation == _renderGeneration)
        {
            await Navigation.PopAsync();
        }
        return applied;
    }

    private static string? EmptyToNull(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
