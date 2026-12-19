using Chummer.Application.Owners;
using Chummer.Contracts.Owners;

namespace Chummer.Android.Native;

internal sealed class LocalRunnerAdoptionPage : NativePageBase
{
    private readonly string _runnerRoute;
    private readonly VerticalStackLayout _body = new() { Padding = 20, Spacing = 14 };
    private IReadOnlyList<NativeLocalRunnerCandidate> _runners = [];
    private bool _busy;
    private bool _loaded;
    private string? _status;
    private OwnerContextStamp? _statusOwner;
    private CancellationTokenSource? _reviewLifetime;

    internal LocalRunnerAdoptionPage(RunnerSessionCoordinator coordinator, string runnerRoute) : base(coordinator)
    {
        _runnerRoute = runnerRoute;
        Title = PhoneStrings.Get("LocalRunnerAdoptionTitle", "Move an unlinked runner to my account");
        Content = new ScrollView { Content = _body };
    }

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken ct) => LoadAsync(ct);

    private async Task LoadAsync(CancellationToken ct)
    {
        long appearance = CaptureAppearanceGeneration();
        _loaded = false;
        _status = null;
        _statusOwner = null;
        _runners = [];
        _busy = true;
        Refresh();
        try
        {
            var runners = await Coordinator.ListLocalRunnerCandidatesAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            _runners = runners;
            _loaded = true;
        }
        finally { if (IsCurrentAppearanceGeneration(appearance)) _busy = false; }
    }

    protected override void OnDisappearing()
    {
        _reviewLifetime?.Cancel();
        _status = null;
        _statusOwner = null;
        _runners = [];
        _loaded = false;
        _busy = false;
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        if (_statusOwner is { } statusOwner && !Coordinator.IsLocalRunnerAdoptionOwnerCurrent(statusOwner))
        {
            _status = null;
            _statusOwner = null;
        }
        bool listOwnerChanged = _runners.Any(runner => !Coordinator.IsLocalRunnerAdoptionOwnerCurrent(runner.Owner));
        if (listOwnerChanged) { _runners = []; _loaded = false; }
        _body.Clear();
        _body.Add(NativeTheme.Title(PhoneStrings.Get("LocalRunnerAdoptionTitle", "Move an unlinked runner to my account")));
        if (_busy)
        {
            _body.Add(NativeTheme.WithColors(new ActivityIndicator { AutomationId = "local-runner-adoption-progress", IsRunning = true, Color = NativeTheme.Text }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty));
            _body.Add(NativeTheme.Body(PhoneStrings.Get("LocalRunnerAdoptionWorking", "Keeping your runner and book together…")));
            return;
        }
        if (Coordinator.HasPendingLocalRunnerAdoption)
        {
            _runners = [];
            if (!Coordinator.CanRetryLocalRunnerAdoption) return;
            if (Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.PendingTransfer)
                _body.Add(NativeTheme.Body(PhoneStrings.Get("LocalRunnerAdoptionPending",
                    "Your original runner is safe. Resume the move to your account.")));
            var retry = NativeTheme.SecondaryButton(RecoveryAction(Coordinator));
            retry.AutomationId = "local-runner-adoption-retry";
            retry.Clicked += async (_, _) => await RunAsync(async () =>
            {
                long appearance = CaptureAppearanceGeneration();
                var owner = Coordinator.State.DisplayOwnerContext;
                _busy = true;
                Refresh();
                try { await Coordinator.RetryLocalRunnerAdoptionsAsync(); }
                finally { if (IsCurrentAppearanceGeneration(appearance)) _busy = false; }
                if (!IsCurrentAppearanceGeneration(appearance) || Coordinator.State.DisplayOwnerContext != owner) return;
                await LoadAsync(default);
            });
            _body.Add(retry);
            return;
        }
        if (!Coordinator.CanAdoptLocalRunner)
        {
            _runners = [];
            _body.Add(NativeTheme.Body(PhoneStrings.Get("LocalRunnerAdoptionAccountChanged", "Open your account first, then return to this list.")));
            return;
        }
        _body.Add(NativeTheme.Body(PhoneStrings.Get("LocalRunnerAdoptionIntro",
            "Choose a runner to move with its book. You’ll review it first. This won’t upload it.")));
        if (_loaded && _runners.Count == 0)
            _body.Add(NativeTheme.Body(PhoneStrings.Get("LocalRunnerAdoptionEmpty", "No unlinked runners on this device.")));
        foreach (var runner in _runners)
        {
            var button = NativeTheme.SecondaryButton(runner.Name);
            button.AutomationId = "local-runner-adoption-review";
            button.Clicked += async (_, _) => await RunAsync(() => AdoptAsync(runner));
            _body.Add(button);
        }
        if (listOwnerChanged)
            _body.Add(NativeTheme.Body(PhoneStrings.Get("LocalRunnerAdoptionAccountChanged",
                "The account changed. Reopen this list before moving a runner.")));
        if (_status is not null)
        {
            var status = NativeTheme.Body(_status);
            status.AutomationId = "local-runner-adoption-status";
            _body.Add(status);
        }
        var reload = NativeTheme.SecondaryButton(PhoneStrings.Get("LocalRunnerAdoptionReload", "Reload list"));
        reload.AutomationId = "local-runner-adoption-reload";
        reload.Clicked += async (_, _) => await RunAsync(() => LoadAsync(default));
        _body.Add(reload);
    }

    private async Task AdoptAsync(NativeLocalRunnerCandidate runner)
    {
        long appearance = CaptureAppearanceGeneration();
        using var lifetime = new CancellationTokenSource();
        _reviewLifetime = lifetime;
        _busy = true;
        _status = null;
        _statusOwner = null;
        Refresh();
        try
        {
            var check = await Coordinator.CheckLocalRunnerAdoptionAsync(runner, lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            if (!IsCurrentAppearanceGeneration(appearance)
                || !Coordinator.IsLocalRunnerAdoptionOwnerCurrent(runner.Owner)
                || check.Availability == NativeLocalRunnerAdoptionAvailability.Suppressed) return;
            if (check.Availability == NativeLocalRunnerAdoptionAvailability.FrozenRulesUnsupported)
            {
                _status = PhoneStrings.Get("LocalRunnerAdoptionFrozenRulesUnsupported",
                    "This runner stays on this device because its saved rules belong to the local profile. Your runner and book are unchanged.\n\nTo play with these rules on your account, open a runner created with that account on Windows. Review and apply the original amendment there, then sync the runner to this phone.");
                _statusOwner = runner.Owner;
                return;
            }
            var review = check.Review;
            if (review is null)
            {
                _status = PhoneStrings.Get("LocalRunnerAdoptionReload", "Reload list");
                _statusOwner = runner.Owner;
                return;
            }
            bool approved = await DisplayAlertAsync(Title,
                PhoneStrings.Format("LocalRunnerAdoptionQuestion",
                    "Move “{0}” and its book to your currently linked account on this device? It will no longer appear in unlinked mode. Existing account runners are kept.", runner.Name),
                PhoneStrings.Get("LocalRunnerAdoptionConfirm", "Move to my account"),
                PhoneStrings.Get("Cancel", "Cancel"));
            if (!approved || lifetime.IsCancellationRequested || !IsCurrentAppearanceGeneration(appearance)
                || !Coordinator.IsLocalRunnerAdoptionOwnerCurrent(runner.Owner)) return;
            bool activated = await Coordinator.ConfirmLocalRunnerAdoptionAsync(review, true, lifetime.Token);
            if (lifetime.IsCancellationRequested || !IsCurrentAppearanceGeneration(appearance)
                || !Coordinator.IsLocalRunnerAdoptionOwnerCurrent(runner.Owner)) return;
            _statusOwner = runner.Owner;
            if (activated) await Shell.Current.GoToAsync(_runnerRoute);
            else _status = Coordinator.HasPendingLocalRunnerAdoption ? Coordinator.Notice
                : PhoneStrings.Get("LocalRunnerAdoptionReload", "Reload list");
        }
        finally
        {
            if (ReferenceEquals(_reviewLifetime, lifetime)) _reviewLifetime = null;
            if (IsCurrentAppearanceGeneration(appearance)) _busy = false;
        }
    }

    internal static string RecoveryAction(RunnerSessionCoordinator coordinator)
        => coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.PendingTransfer
            ? PhoneStrings.Get("LocalRunnerAdoptionRetry", "Resume moving runner")
            : PhoneStrings.Get("LocalRunnerAdoptionUnavailable", "Retry loading runners");
}
