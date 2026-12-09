using Chummer.Application.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed class CyberwareModularMountPage : NativePageBase
{
    private readonly CyberwareModularMountEditorState _editor;
    private readonly Picker _target;
    private readonly Button _save;
    private bool _departed;
    private bool _working;

    public CyberwareModularMountPage(RunnerSessionCoordinator coordinator, CyberwareModularMountEditorState editor)
        : base(coordinator)
    {
        _editor = editor;
        Title = Text("Modular cyberlimb");
        AutomationId = "cyberware-modular-mount-page";
        var body = new VerticalStackLayout { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
        body.Add(NativeTheme.Title(editor.Review.Name));
        body.Add(NativeTheme.Body(Text("Choose a connector or detach the limb to inventory. Replacing an installed limb returns it and its fitted accessories to inventory.")));
        var targets = editor.Review.Targets.ToArray();
        _target = new Picker
        {
            Title = Text("Mount destination"),
            ItemsSource = targets.Select(TargetLabel).ToArray(),
            SelectedIndex = Array.FindIndex(targets, t => !t.ReplacedModuleId.HasValue),
            AutomationId = "cyberware-modular-mount-target"
        };
        body.Add(_target);
        if (targets.Length == 0) body.Add(NativeTheme.Body(Text("No compatible mount change is available.")));
        _save = NativeTheme.PrimaryButton(Text("Review mount change"));
        _save.AutomationId = "cyberware-modular-mount-review";
        _save.Clicked += async (_, _) => await RunAsync(SaveAsync);
        _target.SelectedIndexChanged += (_, _) => Refresh();
        body.Add(_save);
        Content = new ScrollView { Content = body };
        Refresh();
    }

    private bool Current() => !_departed && Coordinator.State.WorkspaceId == _editor.WorkspaceId
        && Coordinator.State.ContentRevision == _editor.ContentRevision
        && Coordinator.State.DisplayOwnerContext == _editor.OriginalOwner;

    protected override void Refresh()
    {
        _target.IsEnabled = Current() && !_working;
        _save.IsEnabled = Current() && !_working && _target.SelectedIndex >= 0;
    }

    protected override void OnDisappearing() { _departed = true; base.OnDisappearing(); }

    private static string TargetLabel(CharacterModularCyberwareTarget target)
    {
        if (target.MountId is not Guid mount) return Text("Detach to owned inventory");
        if (string.IsNullOrEmpty(target.ConnectorName)) return target.Label;

        string id = mount.ToString("N")[..8];
        string side = target.ConnectorSide switch
        {
            "Left" => Text("Left side"),
            "Right" => Text("Right side"),
            _ => string.Empty
        };
        string connector = side.Length == 0
            ? $"{target.ConnectorName} · {id}"
            : $"{target.ConnectorName} · {side} · {id}";
        return target.ReplacedModuleId.HasValue
            ? Format("{0} · replace {1}", connector, target.ReplacedModuleName)
            : connector;
    }

    private async Task SaveAsync()
    {
        if (!Current() || _working || _target.SelectedIndex < 0
            || _target.SelectedIndex >= _editor.Review.Targets.Count) return;
        var target = _editor.Review.Targets[_target.SelectedIndex];
        _working = true;
        Refresh();
        try
        {
            var lines = new List<string> { _editor.Review.Name, TargetLabel(target) };
            if (_editor.Review.FittedAccessoryCount > 0)
                lines.Add(Format("Fitted accessories moving with the limb: {0}.", _editor.Review.FittedAccessoryCount));
            if (target.ReplacedModuleId.HasValue)
            {
                lines.Add(Format("Return to inventory: {0}.", target.ReplacedModuleName));
                if (target.ReplacedAccessoryCount > 0)
                    lines.Add(Format("Fitted accessories returned with it: {0}.", target.ReplacedAccessoryCount));
            }
            if (target.PhysicalMonitorBoxChange != 0)
                lines.Add(Format("Physical Condition Monitor (boxes): {0:+0;-0}.", target.PhysicalMonitorBoxChange));
            else if (target.ReplacedModuleId.HasValue)
                lines.Add(Text("Physical Condition Monitor: unchanged."));
            lines.Add(Text("No purchase charge."));
            if (!await DisplayAlertAsync(Text("Review modular cyberlimb"), string.Join("\n", lines),
                    Text("Confirm and save"), Text("Cancel"))
                || !Current() || Navigation.ModalStack.Count != 0
                || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
            bool saved = await Coordinator.ApplyCyberwareModularMountAsync(new(_editor.WorkspaceId,
                _editor.ContentRevision, _editor.Review.ModuleId, target.MountId, _editor.Review.Revision)
                { OriginalOwner = _editor.OriginalOwner, ReplacedModuleId = target.ReplacedModuleId });
            if (saved && !_departed) await Navigation.PopAsync();
        }
        finally { _working = false; if (!_departed) Refresh(); }
    }
}
