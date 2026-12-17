using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class VehicleWeaponFiringModeListPage : NativePageBase
{
    private readonly VehicleWeaponFiringModeEditorState _editor;
    private readonly List<Border> _rows = [];

    public VehicleWeaponFiringModeListPage(
        RunnerSessionCoordinator coordinator,
        VehicleWeaponFiringModeEditorState editor) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        if (editor.VehicleId == Guid.Empty || editor.ContentRevision <= 0 || editor.Weapons.Count == 0
            || editor.Weapons.Any(weapon =>
                !CharacterVehicleWeaponFiringModeRules.IsValidIdentity(weapon.Identity)
                || weapon.Identity.VehicleId != editor.VehicleId
                || weapon.Economics is not { NuyenDelta: 0m, KarmaDelta: 0 }))
        {
            throw new ArgumentException(
                "Vehicle Weapon firing-mode navigation requires eligible vehicle weapons.", nameof(editor));
        }

        string vehicleToken = editor.VehicleId.ToString("N");
        Title = PhoneStrings.Get("EditorUXVehicleWeapons", "Vehicle weapons");
        AutomationId = $"vehicle-weapon-firing-mode-list-{vehicleToken}";
        var body = new VerticalStackLayout { Padding = new Thickness(20, 18, 20, 40), Spacing = 12 };
        body.Add(NativeTheme.Eyebrow(PhoneStrings.Get("EditorUXVehicleControlHeading", "Weapon control")));
        body.Add(NativeTheme.Title(editor.VehicleDisplayName));
        body.Add(NativeTheme.Body(
            PhoneStrings.Get("EditorUXVehicleControlHelp", "Choose a vehicle weapon to change its control mode."),
            NativeTheme.Muted));
        foreach (CharacterVehicleWeaponFiringModeState weapon in editor.Weapons)
        {
            string token = Token(weapon.Identity);
            Border row = NativeTheme.NavigationRow(
                weapon.DisplayName,
                weapon.Identity.MountId.HasValue
                    ? PhoneStrings.Format("EditorUXMountedControl", "Mounted · {0}", LabelFor(weapon.FiringMode))
                    : LabelFor(weapon.FiringMode),
                () => Navigation.PushAsync(new VehicleWeaponFiringModePage(Coordinator, editor, weapon)),
                automationId: $"vehicle-weapon-firing-mode-open-{token}");
            _rows.Add(row);
            body.Add(row);
        }
        Content = new ScrollView { Content = body };
        Refresh();
    }

    protected override void Refresh()
    {
        bool current = Coordinator.State.WorkspaceId == _editor.WorkspaceId
            && Coordinator.State.ContentRevision == _editor.ContentRevision;
        foreach (Border row in _rows)
        {
            row.IsEnabled = current;
            row.Opacity = current ? 1 : 0.55;
        }
    }

    internal static string Token(CharacterVehicleWeaponFiringModeIdentity identity)
        => $"{identity.VehicleId:N}-{identity.WeaponId:N}";

    internal static string LabelFor(CharacterVehicleWeaponFiringMode mode) => mode switch
    {
        CharacterVehicleWeaponFiringMode.DogBrain => PhoneStrings.Get("EditorUXControlDogBrain", "Dog Brain"),
        CharacterVehicleWeaponFiringMode.GunneryCommandDevice => PhoneStrings.Get("EditorUXControlGunneryDevice", "Gunnery Command Device"),
        CharacterVehicleWeaponFiringMode.RemoteOperated => PhoneStrings.Get("EditorUXControlRemote", "Remote control"),
        CharacterVehicleWeaponFiringMode.ManualOperation => PhoneStrings.Get("EditorUXControlManual", "Manual control"),
        CharacterVehicleWeaponFiringMode.Skill => PhoneStrings.Get("EditorUXControlSkill", "Skill"),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}

public sealed class VehicleWeaponFiringModePage : NativePageBase
{
    private sealed record ModeOption(CharacterVehicleWeaponFiringMode Value, string Label);

    private readonly ModeOption[] Options =
    [
        new(CharacterVehicleWeaponFiringMode.DogBrain, VehicleWeaponFiringModeListPage.LabelFor(CharacterVehicleWeaponFiringMode.DogBrain)),
        new(CharacterVehicleWeaponFiringMode.GunneryCommandDevice, VehicleWeaponFiringModeListPage.LabelFor(CharacterVehicleWeaponFiringMode.GunneryCommandDevice)),
        new(CharacterVehicleWeaponFiringMode.RemoteOperated, VehicleWeaponFiringModeListPage.LabelFor(CharacterVehicleWeaponFiringMode.RemoteOperated)),
        new(CharacterVehicleWeaponFiringMode.ManualOperation, VehicleWeaponFiringModeListPage.LabelFor(CharacterVehicleWeaponFiringMode.ManualOperation)),
        new(CharacterVehicleWeaponFiringMode.Skill, VehicleWeaponFiringModeListPage.LabelFor(CharacterVehicleWeaponFiringMode.Skill))
    ];

    private readonly VehicleWeaponFiringModeEditorState _editor;
    private readonly CharacterVehicleWeaponFiringModeState _weapon;
    private readonly Picker _mode;
    private readonly Button _save;

    public VehicleWeaponFiringModePage(
        RunnerSessionCoordinator coordinator,
        VehicleWeaponFiringModeEditorState editor,
        CharacterVehicleWeaponFiringModeState weapon) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _weapon = weapon ?? throw new ArgumentNullException(nameof(weapon));
        if (!CharacterVehicleWeaponFiringModeRules.IsValidIdentity(weapon.Identity)
            || weapon.Identity.VehicleId != editor.VehicleId
            || weapon.Economics is not { NuyenDelta: 0m, KarmaDelta: 0 }
            || !editor.Weapons.Any(candidate => candidate.Identity == weapon.Identity
                && string.Equals(candidate.Revision, weapon.Revision, StringComparison.Ordinal)))
        {
            throw new ArgumentException(
                "Vehicle Weapon firing-mode editing requires an eligible vehicle weapon.", nameof(weapon));
        }

        string token = VehicleWeaponFiringModeListPage.Token(weapon.Identity);
        Title = PhoneStrings.Get("EditorUXVehicleControlTitle", "Control method");
        AutomationId = $"vehicle-weapon-firing-mode-page-{token}";
        var body = new VerticalStackLayout { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
        body.Add(NativeTheme.Eyebrow(PhoneStrings.Get("EditorUXVehicleWeaponHeading", "Vehicle weapon")));
        body.Add(NativeTheme.Title(weapon.DisplayName));
        body.Add(NativeTheme.Body(
            PhoneStrings.Get("EditorUXWeaponControlHelp", "Choose how this weapon is controlled."),
            NativeTheme.Muted));
        body.Add(NativeTheme.FieldLabel(PhoneStrings.Get("EditorUXVehicleControlTitle", "Control method")));
        _mode = NativeTheme.WithColors(new Picker
        {
            Title = PhoneStrings.Get("EditorUXVehicleControlTitle", "Control method"),
            ItemsSource = Options,
            ItemDisplayBinding = new Binding(nameof(ModeOption.Label)),
            SelectedIndex = Array.FindIndex(Options, option => option.Value == weapon.FiringMode),
            AutomationId = $"vehicle-weapon-firing-mode-picker-{token}",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _mode.SelectedIndexChanged += (_, _) => RefreshEnabled();
        body.Add(_mode);
        _save = NativeTheme.PrimaryButton(PhoneStrings.Get("EditorUXSaveVehicleControl", "Save control method"));
        _save.AutomationId = $"vehicle-weapon-firing-mode-save-{token}";
        _save.Clicked += async (_, _) => await RunAsync(SaveAsync);
        body.Add(_save);
        Content = new ScrollView { Content = body };
        RefreshEnabled();
    }

    protected override void Refresh() => RefreshEnabled();

    private void RefreshEnabled()
    {
        bool current = Coordinator.State.WorkspaceId == _editor.WorkspaceId
            && Coordinator.State.ContentRevision == _editor.ContentRevision;
        _mode.IsEnabled = current;
        _save.IsEnabled = current
            && _mode.SelectedIndex >= 0
            && _mode.SelectedIndex < Options.Length
            && Options[_mode.SelectedIndex].Value != _weapon.FiringMode;
    }

    private async Task SaveAsync()
    {
        if (_mode.SelectedIndex < 0 || _mode.SelectedIndex >= Options.Length)
            return;
        CharacterVehicleWeaponFiringMode requested = Options[_mode.SelectedIndex].Value;
        if (!CharacterVehicleWeaponFiringModeRules.TryValidateMutation(
                _weapon, _weapon.Revision, requested))
        {
            await DisplayAlertAsync(
                PhoneStrings.Get("EditorUXControlChoiceRequired", "Choose another control method"),
                PhoneStrings.Get("EditorUXControlChoiceHelp", "Choose a different control method from the list."),
                PhoneStrings.Get("EditorUXOK", "OK"));
            return;
        }

        await Coordinator.ApplyVehicleWeaponFiringModeEditAsync(new(
            _editor.WorkspaceId,
            _editor.ContentRevision,
            _weapon.Identity,
            _weapon.Revision,
            requested));
        if (Coordinator.State.Error is null)
            await Navigation.PopAsync();
    }
}
