using Chummer.Android.Platform;

namespace Chummer.Android.Native;

public class MorePage : NativePageBase, IPlayReviewSafeSurface
{
    private readonly bool _showUnrestrictedActions;
    private readonly string? _runnerRouteAfterOpen;
    private string? _updateStatus;
    private Window? _accountWindow;
    private VerticalStackLayout? _accountCard;
    private AndroidAccountLinkSnapshot? _displayedAccount;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 16
    };

    public MorePage(RunnerSessionCoordinator coordinator)
        : this(coordinator, showUnrestrictedActions: true, runnerRouteAfterOpen: null)
    {
    }

    protected MorePage(
        RunnerSessionCoordinator coordinator,
        bool showUnrestrictedActions,
        string? runnerRouteAfterOpen) : base(coordinator)
    {
        _showUnrestrictedActions = showUnrestrictedActions;
        _runnerRouteAfterOpen = runnerRouteAfterOpen;
        Title = PhoneStrings.Get("ShellMore", "More");
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        _body.Clear();
        AddFiles();
        AddAccount();
        AddApp();
    }

    private void AddFiles()
    {
        VerticalStackLayout files = new() { Spacing = 10 };
        files.Add(NativeTheme.Eyebrow(PhoneStrings.Get("MoreRunnerFile", "Runner file")));
        Button open = NativeTheme.PrimaryButton(PhoneStrings.Get("OpenFile", "Open file"));
        open.AutomationId = "more-open-file";
        open.Clicked += async (_, _) => await RunAsync(async () =>
        {
            NativeWorkspaceActivationReceipt? activation = await Coordinator.OpenLocalAsync();
            if (_runnerRouteAfterOpen is not null
                && activation?.Matches(
                    Coordinator.State,
                    NativeWorkspaceActivationKind.LocalFile) == true)
            {
                await Shell.Current.GoToAsync(_runnerRouteAfterOpen);
            }
        });
        Button save = NativeTheme.SecondaryButton(PhoneStrings.Get("Save", "Save"));
        save.AutomationId = "more-save-runner";
        save.IsEnabled = Coordinator.State.Profile is not null;
        save.Clicked += async (_, _) => await RunAsync(() => Coordinator.SaveAsync());
        Button export = NativeTheme.SecondaryButton(PhoneStrings.Get("Export", "Export"));
        export.IsEnabled = Coordinator.State.Profile is not null;
        export.Clicked += async (_, _) => await RunAsync(() => Coordinator.ExportAsync());
        Button original = NativeTheme.SecondaryButton(PhoneStrings.Get("DownloadOriginalCharacter", "Download original file"));
        original.AutomationId = "more-download-original-character";
        original.IsEnabled = Coordinator.State.Profile is not null;
        original.Clicked += async (_, _) => await RunAsync(() => Coordinator.DownloadOriginalCharacterAsync());
        Button print = NativeTheme.SecondaryButton(PhoneStrings.Get("Print", "Print"));
        print.IsEnabled = Coordinator.State.Profile is not null;
        print.Clicked += async (_, _) => await RunAsync(() => Coordinator.PrintAsync());
        files.Add(open);
        files.Add(save);
        files.Add(export);
        files.Add(original);
        files.Add(NativeTheme.Body(PhoneStrings.Get("CharacterJsonPhoneRoundTripHelp",
            RunnerSessionCoordinator.CharacterJsonPhoneRoundTripGuidance), NativeTheme.Muted));
        files.Add(print);
        // Local linked-file history is not account recovery or another online
        // runner loader. Keep diagnostics available without a selected runner,
        // including on the phone where unrestricted editor actions are hidden.
        files.Add(NativeTheme.Body(PhoneStrings.Get("LinkedRecoveryEntryDetail",
            "Trouble attaching a character file? Inspect local linking history here. To load runners from your account, use the Runners tab."),
            NativeTheme.Muted));
        Button linkedRecovery = NativeTheme.ReadingButton(
            PhoneStrings.Get("LinkedRecoveryTitle", "Linked file diagnostics"));
        linkedRecovery.AutomationId = "more-linked-runner-recovery";
        linkedRecovery.Clicked += async (_, _) =>
            await Navigation.PushAsync(new LinkedCharacterRecoveryPage(Coordinator));
        files.Add(linkedRecovery);
        if (_showUnrestrictedActions)
        {
            Button allActions = NativeTheme.SecondaryButton(PhoneStrings.Get("AllActions", "All actions"));
            allActions.AutomationId = "more-all-actions";
            allActions.Clicked += async (_, _) => await Navigation.PushAsync(new NativeCommandPage(Coordinator));
            files.Add(allActions);
        }
        _body.Add(NativeTheme.Card(files));
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        StopObservingAccount();
        _accountWindow = Window;
        if (_accountWindow is not null)
        {
            _accountWindow.Activated += OnAccountForegrounded;
            _accountWindow.Resumed += OnAccountForegrounded;
        }
        Coordinator.Changed += OnAccountStateChanged;
        RefreshAccountCard();
    }

    protected override void OnDisappearing()
    {
        StopObservingAccount();
        base.OnDisappearing();
    }

    private void StopObservingAccount()
    {
        Coordinator.Changed -= OnAccountStateChanged;
        if (_accountWindow is null) return;
        _accountWindow.Activated -= OnAccountForegrounded;
        _accountWindow.Resumed -= OnAccountForegrounded;
        _accountWindow = null;
    }

    // Returning from the browser can reactivate the same Shell tab without
    // appearing again. Read the local snapshot only. MainActivity owns the poll.
    private void OnAccountForegrounded(object? sender, EventArgs args)
    {
        if (ReferenceEquals(sender, _accountWindow)) RefreshAccountCard();
    }

    private void OnAccountStateChanged(object? sender, EventArgs args)
    {
        // The browser action may still own the full-page refresh gate. Show
        // progress and a late result without waiting for that action to finish.
        if (ReferenceEquals(Volatile.Read(ref _displayedAccount), Coordinator.Account)) return;
        long appearance = CaptureAppearanceGeneration();
        void ApplyCurrentAccount()
        {
            if (IsCurrentAppearanceGeneration(appearance)) RefreshAccountCard();
        }

        if (!Dispatcher.IsDispatchRequired) ApplyCurrentAccount();
        else if (!Dispatcher.Dispatch(ApplyCurrentAccount))
            MainThread.BeginInvokeOnMainThread(ApplyCurrentAccount);
    }

    private void AddAccount()
    {
        _accountCard = new VerticalStackLayout { Spacing = 10 };
        _displayedAccount = null;
        RefreshAccountCard();
        _body.Add(NativeTheme.Card(_accountCard));
    }

    private void RefreshAccountCard()
    {
        if (_accountCard is not { } account) return;
        AndroidAccountLinkSnapshot snapshot = Coordinator.Account;
        if (ReferenceEquals(snapshot, _displayedAccount)) return;
        account.Clear();
        account.Add(NativeTheme.Eyebrow(PhoneStrings.Get("Account", "Account")));
        account.Add(NativeTheme.Title(snapshot.Label, 21));
        if (!snapshot.IsLinked && !string.IsNullOrWhiteSpace(snapshot.Detail))
        {
            account.Add(NativeTheme.Body(snapshot.Detail, NativeTheme.Muted));
        }
        if (snapshot.IsLoading)
        {
            account.Add(NativeTheme.WithColors(new ActivityIndicator
            {
                AutomationId = "account-link-progress",
                IsRunning = true,
                Color = NativeTheme.Ink
            }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty));
        }
        else if (snapshot.IsLinked)
        {
            Button refresh = NativeTheme.SecondaryButton(
                PhoneStrings.Get("RefreshAccount", "Refresh account data"));
            refresh.AutomationId = "more-refresh-account";
            refresh.Clicked += async (_, _) => await RunLinkedDataRefreshAsync(refresh);
            account.Add(refresh);
        }
        else
        {
            Button link = NativeTheme.PrimaryButton(snapshot.IsPending
                ? PhoneStrings.Get("AccountFinishLinking", "Finish linking")
                : PhoneStrings.Get("LinkAccount", "Link account"));
            link.AutomationId = "more-link-account";
            link.Clicked += async (_, _) =>
            {
                if (!ReferenceEquals(snapshot, Coordinator.Account) || !ReferenceEquals(account, _accountCard))
                {
                    RefreshAccountCard();
                    return;
                }
                await RunAsync(() => Coordinator.BeginAccountLinkAsync());
            };
            account.Add(link);
        }

        account.Add(NativeTheme.NavigationRow(
            PhoneStrings.Get("AccountPrivacy", "Account & privacy"),
            snapshot.IsLinked
                ? PhoneStrings.Get("LinkedDeviceDeletion", "Linked device and deletion")
                : PhoneStrings.Get("LinkingDeletion", "Linking and deletion"),
            async () => await Navigation.PushAsync(new AccountPrivacyPage(Coordinator))));
        Volatile.Write(ref _displayedAccount, snapshot);
    }

    private void AddApp()
    {
        VerticalStackLayout app = new() { Spacing = 10 };
        app.Add(NativeTheme.Eyebrow(PhoneStrings.Get("App", "App")));
        app.Add(NativeTheme.NavigationRow(
            PhoneStrings.Get("ApplicationSettings", "Settings"),
            PhoneStrings.Get("SettingsSummary", "Language, safety and diagnostics"),
            () => Navigation.PushAsync(new ApplicationSettingsPage(Coordinator)),
            automationId: "more-application-settings"));
        Button updates = NativeTheme.SecondaryButton(
            _updateStatus ?? PhoneStrings.Get("CheckUpdates", "Check for updates"));
        updates.AutomationId = "more-check-play-updates";
        updates.Clicked += async (_, _) => await CheckUpdatesAsync(updates);
        app.Add(updates);
        Label updateAuthority = NativeTheme.Body(
            PhoneStrings.Get(
                "SettingsUpdatesPlayManaged",
                "Updates and preview access are managed by Google Play, not inside Chummer."),
            NativeTheme.Muted);
        updateAuthority.AutomationId = "more-updates-play-managed";
        app.Add(updateAuthority);
        app.Add(NativeTheme.Metric(
            PhoneStrings.Get("Version", "Version"),
            AppInfo.Current.VersionString));
        _body.Add(NativeTheme.Card(app));
    }

    private async Task CheckUpdatesAsync(Button button)
    {
        button.IsEnabled = false;
        button.Text = PhoneStrings.Get("Checking", "Checking");
        try
        {
            AndroidUpdateCheckResult result = await Coordinator.CheckForUpdatesAsync();
            _updateStatus = result switch
            {
                AndroidUpdateCheckResult.Current => PhoneStrings.Get("UpToDate", "Up to date"),
                AndroidUpdateCheckResult.Started => PhoneStrings.Get("UpdateStarted", "Update started"),
                AndroidUpdateCheckResult.ReadyToInstall => PhoneStrings.Get("ReadyInstall", "Ready to install"),
                AndroidUpdateCheckResult.PlayManagedRequired => PhoneStrings.Get(
                    "PlayUpdates",
                    "Updates come through Google Play"),
                AndroidUpdateCheckResult.Checking => PhoneStrings.Get("Checking", "Checking"),
                _ => PhoneStrings.Get("UpdateUnavailable", "Update check unavailable")
            };
            button.Text = _updateStatus;
        }
        catch (Exception ex)
        {
            _updateStatus = PhoneStrings.Get("UpdateUnavailable", "Update check unavailable");
            button.Text = _updateStatus;
            await DisplayAlertAsync("Chummer", ex.Message, PhoneStrings.Get("Ok", "OK"));
        }
        finally
        {
            button.IsEnabled = true;
        }
    }
}
