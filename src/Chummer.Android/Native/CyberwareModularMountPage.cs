using Chummer.Application.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed class CyberwareModularMountPage : NativePageBase
{
    private readonly CyberwareModularMountEditorState _editor;
    private readonly Picker _target;
    private readonly Button _review;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private CharacterModularCyberwareTarget? _reviewedTarget;
    private bool _visible;
    private ModularMountOutcome? _outcome;
    private bool _saving;

    public CyberwareModularMountPage(RunnerSessionCoordinator coordinator, CyberwareModularMountEditorState editor)
        : base(coordinator)
    {
        _editor = editor;
        Title = Text("Modular cyberlimb");
        AutomationId = "cyberware-modular-mount-page";
        var targets = editor.Review.Targets.ToArray();
        _target = new Picker
        {
            Title = Text("Mount destination"),
            ItemsSource = targets.Select(TargetLabel).ToArray(),
            SelectedIndex = Array.FindIndex(targets, t => !t.ReplacedModuleId.HasValue),
            AutomationId = "cyberware-modular-mount-target"
        };
        _review = NativeTheme.PrimaryButton(Text("Review mount change"));
        _review.AutomationId = "cyberware-modular-mount-review";
        _review.Clicked += (_, _) =>
        {
            if (!_visible || _outcome is not null || !Current() || _target.SelectedIndex < 0 ||
                _target.SelectedIndex >= targets.Length) return;
            _reviewedTarget = targets[_target.SelectedIndex];
            Refresh();
        };
        _target.SelectedIndexChanged += (_, _) => _review.IsEnabled =
            _outcome is null && Current() && _target.SelectedIndex >= 0;
        Content = new ScrollView { Content = _body };
    }

    private bool Current() => Coordinator.IsCurrentModularMountRunner(_editor) &&
        Coordinator.State.ContentRevision == _editor.ContentRevision;

    protected override void OnAppearing()
    {
        _visible = true;
        Coordinator.Changed -= OnViewChanged;
        Coordinator.Changed += OnViewChanged;
        Refresh();
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        _visible = false;
        Coordinator.Changed -= OnViewChanged;
        _reviewedTarget = null;
        _body.Clear();
        base.OnDisappearing();
    }

    private void OnViewChanged(object? sender, EventArgs args)
    {
        void ClearIfStale()
        {
            if (_visible && !Current()) Refresh();
        }
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(ClearIfStale);
        else ClearIfStale();
    }

    protected override void Refresh()
    {
        if (!_visible) return;
        _body.Clear();
        if (!Coordinator.IsCurrentModularMountRunner(_editor))
        {
            _reviewedTarget = null;
            _body.Add(NativeTheme.Body(Text("The runner or account changed. Reopen modular cyberlimbs.")));
            return;
        }
        if (_saving)
        {
            string status = Text("Saving the mount change…");
            _body.Add(NativeTheme.LoadingIndicator("cyberware-modular-mount-progress", status));
            _body.Add(NativeTheme.Body(status));
            return;
        }
        if (_outcome is { } outcome)
        {
            _body.Add(NativeTheme.Body(outcome switch
            {
                ModularMountOutcome.Rejected => Text("The mount change was rejected. Reopen the runner and review the mount again."),
                ModularMountOutcome.Saved => Text("Modular cyberlimb saved."),
                _ => Text("We couldn't confirm the change. Check the mount in your equipment before making another change.")
            }));
            var back = NativeTheme.SecondaryButton(Text("Back to cyberware"));
            back.AutomationId = "cyberware-modular-mount-back";
            back.Clicked += async (_, _) =>
            {
                if (_visible && !_saving && Navigation.ModalStack.Count == 0 &&
                    ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                    await Navigation.PopAsync();
            };
            _body.Add(back);
            return;
        }
        if (!Current())
        {
            _reviewedTarget = null;
            _body.Add(NativeTheme.Body(Text("The runner or account changed. Reopen modular cyberlimbs.")));
            return;
        }
        _body.Add(NativeTheme.Title(_editor.Review.Name));
        if (_reviewedTarget is { } reviewed)
        {
            _body.Add(NativeTheme.Body(ReviewDetails(reviewed)));
            var confirm = NativeTheme.PrimaryButton(Text("Confirm and save"));
            confirm.AutomationId = "cyberware-modular-mount-confirm";
            confirm.Clicked += async (_, _) => await RunAsync(() => SaveAsync(reviewed));
            var cancel = NativeTheme.SecondaryButton(Text("Cancel"));
            cancel.AutomationId = "cyberware-modular-mount-cancel";
            cancel.Clicked += (_, _) => { _reviewedTarget = null; Refresh(); };
            _body.Add(confirm);
            _body.Add(cancel);
            return;
        }
        _body.Add(NativeTheme.Body(Text("Choose a connector or detach the limb to inventory. Replacing an installed limb returns it and its fitted accessories to inventory.")));
        _body.Add(_target);
        _review.IsEnabled = _target.SelectedIndex >= 0;
        if (_editor.Review.Targets.Count == 0) _body.Add(NativeTheme.Body(Text("No compatible mount change is available.")));
        _body.Add(_review);
    }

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

    private string ReviewDetails(CharacterModularCyberwareTarget target)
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
        return string.Join("\n", lines);
    }

    private async Task SaveAsync(CharacterModularCyberwareTarget target)
    {
        if (!_visible || _outcome is not null || !Current() || !ReferenceEquals(_reviewedTarget, target) ||
            Navigation.ModalStack.Count != 0 || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
        _outcome = ModularMountOutcome.Unconfirmed;
        _saving = true;
        _reviewedTarget = null;
        Refresh();
        try
        {
            _outcome = await Coordinator.SaveModularMountAsync(new(_editor.WorkspaceId,
                _editor.ContentRevision, _editor.Review.ModuleId, target.MountId, _editor.Review.Revision)
                { OriginalOwner = _editor.OriginalOwner, ReplacedModuleId = target.ReplacedModuleId });
            if (_outcome == ModularMountOutcome.Saved && _visible && Coordinator.IsCurrentModularMountRunner(_editor) &&
                ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PopAsync();
        }
        finally { _saving = false; if (_visible) Refresh(); }
    }
}
