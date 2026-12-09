using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

// Entry to the existing per-runner persistence/roaming and online rule-review routes.
// This page grants no Finish authority and never releases completion custody.
public sealed class CreationCompletionSourceRecoveryPage : NativePageBase
{
    private readonly CharacterOverviewState _original;
    private readonly VerticalStackLayout _body = new() { Padding = 20, Spacing = 12 };
    private bool _retired, _running;
    private long _render;

    internal CreationCompletionSourceRecoveryPage(RunnerSessionCoordinator coordinator, CharacterOverviewState original)
        : base(coordinator)
    {
        _original = original;
        Title = Copy("Title", "Synchronize runner and rules");
        AutomationId = "completion-source-recovery-page";
        Content = new ScrollView { Content = _body };
    }

    private bool Current()
    {
        var current = Coordinator.State;
        if (_original.DisplayOwnerContext is not { IsValid: true } owner || owner.Owner.IsLocalSingleUser
            || current.DisplayOwnerContext != owner || current.Session.OwnerContext != owner
            || _original.WorkspaceId is null || current.WorkspaceId != _original.WorkspaceId
            || !Coordinator.IsCreationCompletionRecoveryOwnerCurrent(_original)) _retired = true;
        return !_retired;
    }

    protected override void OnDisappearing()
    {
        _retired = true;
        _render++;
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        long render = ++_render, appearance = CaptureAppearanceGeneration();
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        if (!Current())
            _body.Add(NativeTheme.Body(Copy("Stale", "The runner or account changed. Return to Finish and open recovery again."), NativeTheme.Danger));
        else
        {
            _body.Add(NativeTheme.Body(PhoneStrings.RunnerName(_original.Profile?.Name, _original.Profile?.Alias)));
            _body.Add(NativeTheme.Body(Copy("Explain", "Save and synchronize this runner's complete rules bundle, including enabled books, settings and amends. If the correct copy is on another device, synchronize it there, then use Online runners here to review this runner and its rules. Keep both copies when there is a conflict.")));
            _body.Add(NativeTheme.Body(Copy("FreshReview", "Return to Finish after synchronization to load fresh choices. Earlier approvals and proposals are not reused. Check or cancel any unresolved original AI request before starting a new request; synchronization never starts AI."), NativeTheme.Muted));
            if (Coordinator.ToolbarSaveMessage is { } saved) _body.Add(NativeTheme.Body(saved));
            if (Coordinator.Notice is { } notice && notice != Coordinator.ToolbarSaveMessage)
                _body.Add(NativeTheme.Body(notice));
            Add(Copy("Save", "Save and synchronize this runner"), "completion-source-save",
                () => Coordinator.SaveAsync(), Coordinator.CanSaveToolbarRunner && !Coordinator.HasToolbarSaveIssue);
            if (Coordinator.CanCheckToolbarSave)
                Add(Copy("CheckSave", "Check local save"), "completion-source-check-save",
                    () => Coordinator.CheckToolbarSaveAsync());
            Add(Copy("CheckUpload", "Check whether the last upload was saved"), "completion-source-check-upload",
                () => Coordinator.CheckPendingSyncAsync());
            Add(Copy("Online", "Online runners and rule recovery"), "completion-source-online",
                // Keep the original Finish page beneath recovery. An absolute runner
                // route would discard the player's unsubmitted selections.
                () => Navigation.PushAsync(new RunnersPage(Coordinator, "..")));
        }
        var back = NativeTheme.SecondaryButton(Copy("Return", "Return to Finish for a fresh review"));
        back.AutomationId = "completion-source-return";
        back.IsEnabled = !_running;
        back.Clicked += async (_, _) =>
        {
            if (!_running && render == _render && IsCurrentAppearanceGeneration(appearance))
                await Navigation.PopAsync();
        };
        _body.Add(back);

        void Add(string text, string id, Func<Task> action, bool enabled = true)
        {
            var displayed = Coordinator.State;
            var button = NativeTheme.SecondaryButton(text);
            button.AutomationId = id;
            button.IsEnabled = enabled && !_running && Coordinator.Account.IsLinked && !Coordinator.IsBusy;
            button.Clicked += async (_, _) =>
            {
                bool CanRun() => !_running && button.IsEnabled && render == _render
                    && IsCurrentAppearanceGeneration(appearance) && Current()
                    && ReferenceEquals(Coordinator.State, displayed);
                if (!CanRun()) return;
                await RunAsync(async () =>
                {
                    if (!CanRun()) return;
                    _running = true;
                    try { await action(); }
                    finally { _running = false; }
                });
            };
            _body.Add(button);
        }
    }

    private static string Copy(string key, string fallback)
        => CreationFlowStrings.Get("Completion.SourceRecovery." + key, fallback);
}
