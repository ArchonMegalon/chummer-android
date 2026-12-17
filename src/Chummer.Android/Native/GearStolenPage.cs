using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class GearStolenPage : NativePageBase
{
    private sealed record NodeOption(CharacterGearStolenState State, string Label);

    private readonly GearStolenEditorState _editor;
    private readonly NodeOption[] _options;
    private readonly Picker _target;
    private readonly Switch _stolen;
    private readonly Button _save;

    public GearStolenPage(
        RunnerSessionCoordinator coordinator,
        GearStolenEditorState editor) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        if (editor.RootGearId == Guid.Empty
            || editor.Nodes.Count == 0
            || editor.Nodes.Any(node =>
                !CharacterGearStolenRules.IsValidIdentity(node.Identity)
                || node.Identity.GearPath[0] != editor.RootGearId))
        {
            throw new ArgumentException(
                "Gear Stolen editing requires exact nodes under one stable root Gear.",
                nameof(editor));
        }

        string rootToken = editor.RootGearId.ToString("N");
        Title = PhoneStrings.Get("EditorUXGearStolenTitle", "Stolen gear");
        AutomationId = $"gear-stolen-page-{rootToken}";
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(PhoneStrings.Get("EditorUXSelectedGear", "Selected gear")));
        body.Add(NativeTheme.Title(PhoneStrings.Get("EditorUXStolen", "Stolen")));
        body.Add(NativeTheme.Body(
            PhoneStrings.Get("EditorUXGearStolenHelp", "Choose the gear whose stolen status you want to change."),
            NativeTheme.Muted));

        var ambiguousPaths = editor.Nodes.GroupBy(node => node.DisplayPath)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet();
        _options = editor.Nodes.Select(node => new NodeOption(
            node,
            string.IsNullOrWhiteSpace(node.DisplayPath) || ambiguousPaths.Contains(node.DisplayPath)
                ? $"{node.DisplayPath} · {node.Identity.GearPath[^1].ToString("N")[..8]}"
                : node.DisplayPath))
            .ToArray();
        _target = NativeTheme.WithColors(new Picker
        {
            Title = PhoneStrings.Get("EditorUXGearItem", "Gear item"),
            ItemsSource = _options,
            ItemDisplayBinding = new Binding(nameof(NodeOption.Label)),
            SelectedIndex = 0,
            AutomationId = $"gear-stolen-target-{rootToken}",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _target.SelectedIndexChanged += (_, _) => LoadSelectedState();
        body.Add(NativeTheme.FieldLabel("Selected Gear"));
        body.Add(_target);

        _stolen = NativeTheme.WithColors(new Switch
        {
            AutomationId = $"gear-stolen-toggle-{rootToken}",
            OnColor = NativeTheme.Signal
        }, global::Microsoft.Maui.Controls.Switch.OnColorProperty);
        SemanticProperties.SetDescription(_stolen, PhoneStrings.Get("EditorUXStolen", "Stolen"));
        Grid row = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        row.Add(NativeTheme.FieldLabel(PhoneStrings.Get("EditorUXStolen", "Stolen")), 0, 0);
        row.Add(_stolen, 1, 0);
        body.Add(NativeTheme.Card(row));

        _save = NativeTheme.PrimaryButton(PhoneStrings.Get("EditorUXSaveItemDetails", "Save changes"));
        _save.AutomationId = $"gear-stolen-save-{rootToken}";
        _save.Clicked += async (_, _) => await RunAsync(SaveAsync);
        body.Add(_save);
        Content = new ScrollView { Content = body };
        LoadSelectedState();
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();

    private void LoadSelectedState()
    {
        if (_target.SelectedIndex >= 0 && _target.SelectedIndex < _options.Length)
        {
            _stolen.IsToggled = _options[_target.SelectedIndex].State.Stolen;
        }
    }

    private void RefreshEnabledState()
    {
        bool canEdit = Coordinator.State.WorkspaceId == _editor.WorkspaceId
            && Coordinator.State.ContentRevision == _editor.ContentRevision;
        _target.IsEnabled = canEdit;
        _stolen.IsEnabled = canEdit;
        _save.IsEnabled = canEdit;
    }

    private async Task SaveAsync()
    {
        if (_target.SelectedIndex < 0 || _target.SelectedIndex >= _options.Length)
        {
            await DisplayAlertAsync(
                "Gear required",
                PhoneStrings.Get("EditorUXChooseGearItem", "Choose a gear item before saving."),
                PhoneStrings.Get("EditorUXOK", "OK"));
            return;
        }

        CharacterGearStolenState selected = _options[_target.SelectedIndex].State;
        if (_stolen.IsToggled == selected.Stolen)
        {
            await Navigation.PopAsync();
            return;
        }

        await Coordinator.ApplyGearStolenEditAsync(new GearStolenEditRequest(
            _editor.WorkspaceId,
            _editor.ContentRevision,
            selected.Identity,
            selected.Revision,
            _stolen.IsToggled));
        if (Coordinator.State.Error is null)
        {
            await Navigation.PopAsync();
        }
    }
}
