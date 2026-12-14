using Chummer.Android.Platform;
using Microsoft.Maui.ApplicationModel.DataTransfer;

namespace Chummer.Android.Native;

public sealed class AccountPrivacyPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 16
    };

    public AccountPrivacyPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = PhoneStrings.Get("AccountPrivacy", "Account & privacy");
        Content = new ScrollView { Content = _body };
    }

    private int _aiPreferenceGeneration;
    private long _accountViewAppearance;
    private int _accountViewGeneration;
    private AndroidAccountLinkSnapshot? _renderedAccount;
    private Button? _accountActionButton;
    private ActivityIndicator? _accountProgress;
    private Label? _accountProgressLabel;
    private AccountOperation _accountOperation;
    private long _accountOperationAppearance;

    private enum AccountOperation { None, Link, Unlink }

    protected override void OnPageActionAvailabilityChanged()
    {
        if (!IsCurrentAppearanceGeneration(_accountViewAppearance)) return;
        // A previous appearance's action may have completed while this page was
        // away. Read current state rather than restoring labels from that action.
        if (!IsPageActionRunning && !ReferenceEquals(_renderedAccount, Coordinator.Account))
            Refresh();
        else
            UpdateAccountActionControls();
    }

    private bool IsAccountViewCurrent(long appearance, int generation)
        => IsCurrentAppearanceGeneration(appearance) && generation == _accountViewGeneration;

    private void UpdateAccountActionControls()
    {
        if (!IsCurrentAppearanceGeneration(_accountViewAppearance)) return;
        bool localOperation = IsPageActionRunning
            && _accountOperationAppearance == _accountViewAppearance
            && _accountOperation != AccountOperation.None;
        bool busy = localOperation || Coordinator.Account.IsLoading;
        string progress = localOperation
            ? _accountOperation == AccountOperation.Unlink
                ? PhoneStrings.Get("AccountUnlinkingDevice", "Unlinking this device…")
                : PhoneStrings.Get("AccountLinking", "Linking your account…")
            : Coordinator.Account.Label;
        if (_accountActionButton is { } button)
            button.IsEnabled = !IsPageActionRunning && !Coordinator.Account.IsLoading;
        if (_accountProgress is { } spinner)
        {
            spinner.IsRunning = busy;
            spinner.IsVisible = busy;
            SemanticProperties.SetDescription(spinner, progress);
        }
        if (_accountProgressLabel is { } label)
        {
            label.Text = progress;
            label.IsVisible = busy;
            SemanticProperties.SetDescription(label, progress);
        }
    }

    private Task RunAccountActionAsync(long appearance, int generation, bool unlink)
    {
        if (!IsAccountViewCurrent(appearance, generation) || Coordinator.Account.IsLoading)
            return Task.CompletedTask;
        // Own the existing page gate before opening the prompt, so queued taps
        // cannot open another prompt or initiate another account operation.
        return RunAsync(async () =>
        {
            if (!IsAccountViewCurrent(appearance, generation)) return;
            AndroidAccountUnlinkRequest? unlinkRequest = null;
            if (unlink)
            {
                unlinkRequest = Coordinator.CaptureAccountUnlinkRequest();
                if (unlinkRequest is null)
                {
                    await ShowExpiredUnlinkAsync(appearance);
                    return;
                }
                bool confirmed = await DisplayAlertAsync(
                    PhoneStrings.Get("AccountUnlinkDeviceQuestion", "Unlink this device?"),
                    PhoneStrings.Get("AccountUnlinkImpact",
                        "Online runners and groups will no longer be available here."),
                    PhoneStrings.Get("AccountUnlink", "Unlink"),
                    PhoneStrings.Get("Cancel", "Cancel"));
                if (!confirmed || !IsCurrentAppearanceGeneration(appearance)) return;
                if (!IsAccountViewCurrent(appearance, generation))
                {
                    await ShowExpiredUnlinkAsync(appearance);
                    return;
                }
            }

            _accountOperation = unlink ? AccountOperation.Unlink : AccountOperation.Link;
            _accountOperationAppearance = appearance;
            UpdateAccountActionControls();
            // Feedback must precede the service's credential/owner gate wait.
            try
            {
                try { Microsoft.Maui.Accessibility.SemanticScreenReader.Default.Announce(_accountProgressLabel!.Text); }
                catch (NotImplementedException) { }
                catch (FeatureNotSupportedException) { }
                if (unlink)
                {
                    if (!await Coordinator.UnlinkAccountAsync(unlinkRequest!))
                        await ShowExpiredUnlinkAsync(appearance);
                }
                else await Coordinator.BeginAccountLinkAsync();
            }
            finally
            {
                _accountOperation = AccountOperation.None;
                _accountOperationAppearance = 0;
                // RunAsync renders only its current appearance; its availability
                // hook updates the current controls after releasing the same gate.
            }
        });
    }

    private async Task ShowExpiredUnlinkAsync(long appearance)
    {
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        // Replace the former owner's labels before showing the generic feedback.
        Refresh();
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        await DisplayAlertAsync(
            PhoneStrings.Get("AccountUnlinkDeviceQuestion", "Unlink this device?"),
            PhoneStrings.Get("AccountUnlinkContextChanged",
                "The account link changed. Review the current account and try again."),
            PhoneStrings.Get("OK", "OK"));
    }

    protected override void Refresh()
    {
        ++_aiPreferenceGeneration;
        long appearance = _accountViewAppearance = CaptureAppearanceGeneration();
        int generation = ++_accountViewGeneration;
        _renderedAccount = Coordinator.Account;
        _accountActionButton = null;
        _body.Clear();
        _body.Add(NativeTheme.Eyebrow(PhoneStrings.Get("Account", "Account")));
        _body.Add(NativeTheme.Title(PhoneStrings.Get("AccountPrivacy", "Account & privacy")));

        VerticalStackLayout device = new() { Spacing = 10 };
        device.Add(NativeTheme.Metric(
            PhoneStrings.Get("AccountStatus", "Status"),
            Coordinator.Account.Label));
        if (!string.IsNullOrWhiteSpace(Coordinator.Account.Detail))
        {
            Label detail = NativeTheme.Body(Coordinator.Account.Detail, NativeTheme.Muted);
            detail.AutomationId = "account-privacy-link-detail";
            device.Add(detail);
        }
        _accountProgress = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "account-privacy-link-progress",
            Color = NativeTheme.Ink
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        _accountProgressLabel = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _accountProgressLabel.AutomationId = "account-privacy-link-progress-text";
        device.Add(_accountProgress);
        device.Add(_accountProgressLabel);
        if (Coordinator.Account.IsLinked)
        {
            _accountActionButton = NativeTheme.SecondaryButton(
                PhoneStrings.Get("AccountUnlinkDevice", "Unlink this device"));
            _accountActionButton.AutomationId = "account-privacy-unlink";
            _accountActionButton.Clicked += async (_, _) =>
                await RunAccountActionAsync(appearance, generation, unlink: true);
        }
        else
        {
            device.Add(NativeTheme.Body(
                PhoneStrings.Get(
                    "AccountLinkDeviceDetail",
                    "Link this device to open online runners, groups, and account controls."),
                NativeTheme.Muted));
            _accountActionButton = NativeTheme.PrimaryButton(PhoneStrings.Get("LinkAccount", "Link account"));
            _accountActionButton.AutomationId = "account-privacy-link";
            _accountActionButton.Clicked += async (_, _) =>
                await RunAccountActionAsync(appearance, generation, unlink: false);
        }
        // A newly built card can be attached before its first appearance.
        // Set initial availability even when callbacks are still fenced off.
        _accountActionButton.IsEnabled = !IsPageActionRunning && !Coordinator.Account.IsLoading;
        device.Add(_accountActionButton);
        UpdateAccountActionControls();
        _body.Add(NativeTheme.Card(device));
        if (Coordinator.Account.IsLinked) AddAiPreference();

        _body.Add(NativeTheme.NavigationRow(
            PhoneStrings.Get("AccountHowDeletionWorks", "How deletion works"),
            PhoneStrings.Get(
                "AccountDeletionReceiptDetail",
                "What is removed and how long receipts remain"),
            async () => await Navigation.PushAsync(new AccountDeletionInfoPage())));
        _body.Add(NativeTheme.NavigationRow(
            PhoneStrings.Get("DeleteAccount", "Delete account"),
            Coordinator.Account.IsLinked
                ? PhoneStrings.Get("AccountStartVerifiedDeletion", "Start verified account deletion")
                : PhoneStrings.Get("AccountLinkBeforeDeletion", "Link this device before deletion"),
            async () => await Navigation.PushAsync(new AccountDeletionPage(Coordinator))));
    }
    private void AddAiPreference()
    {
        int generation = _aiPreferenceGeneration;
        long appearance = CaptureAppearanceGeneration();
        bool ViewCurrent() => generation == _aiPreferenceGeneration && IsCurrentAppearanceGeneration(appearance);
        var session = Coordinator.CreateAiPreferenceSession(ViewCurrent);
        if (session is null) return;
        var copy = AndroidSurfaceStrings.Resolve(System.Globalization.CultureInfo.CurrentUICulture.Name);
        var card = new VerticalStackLayout { Spacing = 10 };
        card.Add(NativeTheme.Title(copy["Origin.AiPreferenceTitle"]));
        card.Add(NativeTheme.Body(copy["Origin.AiPreferenceDetail"], NativeTheme.Muted));
        var status = NativeTheme.Body(copy["Origin.AiPreferenceUnread"], NativeTheme.Muted);
        status.AutomationId = "account-ai-preference-status";
        var read = NativeTheme.SecondaryButton(copy["Origin.AiPreferenceRead"]);
        read.AutomationId = "account-ai-preference-read";
        var enable = NativeTheme.SecondaryButton(copy["Origin.AiPreferenceEnable"]);
        enable.AutomationId = "account-ai-preference-enable";
        var disable = NativeTheme.SecondaryButton(copy["Origin.AiPreferenceDisable"]);
        disable.AutomationId = "account-ai-preference-disable";
        bool busy = false;
        void Buttons()
        {
            bool ready = !busy && ViewCurrent() && session.IsCurrent;
            read.IsEnabled = ready;
            enable.IsEnabled = ready && session.Preference is { Enabled: false };
            disable.IsEnabled = ready && session.Preference is { Enabled: true };
        }
        async Task Load(bool? enabled)
        {
            if (busy || !ViewCurrent() || !session.IsCurrent) return;
            busy = true; Buttons();
            try
            {
                var result = enabled is { } explicitValue ? await session.SetAsync(explicitValue) : await session.ReadAsync();
                if (!ViewCurrent() || !session.IsCurrent) return;
                string state = session.Preference is { } preference
                    ? copy[preference.Enabled ? "Origin.AiPreferenceEnabled" : "Origin.AiPreferenceDisabled"]
                    : copy["Origin.SuggestionsPermission"];
                status.Text = result.Status is "conflict" or "outcome-unknown"
                    ? copy["Origin.AiPreferenceReloaded"] + " " + state : state;
            }
            finally { busy = false; if (ViewCurrent()) Buttons(); }
        }
        read.Clicked += async (_, _) => await Load(null);
        enable.Clicked += async (_, _) => await Load(true);
        disable.Clicked += async (_, _) => await Load(false);
        card.Add(status); card.Add(read); card.Add(enable); card.Add(disable);
        Buttons();
        _body.Add(NativeTheme.Card(card));
    }
}

public sealed class AccountDeletionInfoPage : ContentPage
{
    public AccountDeletionInfoPage()
    {
        Title = "How deletion works";
        NativeTheme.BindColor(this, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, NativeTheme.Paper);

        VerticalStackLayout removed = new() { Spacing = 10 };
        removed.Add(NativeTheme.Eyebrow("Removed"));
        removed.Add(NativeTheme.Body(
            "Online runners, memberships, groups you own, campaign data, support messages, and linked devices."));

        VerticalStackLayout process = new() { Spacing = 10 };
        process.Add(NativeTheme.Eyebrow("Process"));
        process.Add(NativeTheme.Body(
            "Chummer finishes the online deletion first. After the server returns a deletion receipt, this app clears its linked grant and, if selected, attempts to remove this account's local runners. Other accounts' runners are kept."));
        process.Add(NativeTheme.Body(
            "Hosted Build backup retention, deletion replay, and whole-account erasure limits are still under review. Check the public deletion page for the current policy before you continue.",
            NativeTheme.Muted));

        Uri publicDeletion = ChummerWebRoutes.Resolve(ChummerWebRoutes.AccountDeletion);
        Button copyAddress = NativeTheme.SecondaryButton("Copy public deletion address");
        copyAddress.Clicked += async (_, _) =>
        {
            await Clipboard.Default.SetTextAsync(publicDeletion.ToString());
            copyAddress.Text = "Address copied";
        };

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(20, 18, 20, 40),
                Spacing = 16,
                Children =
                {
                    NativeTheme.Eyebrow("Privacy"),
                    NativeTheme.Title("How deletion works"),
                    NativeTheme.Card(removed),
                    NativeTheme.Card(process),
                    NativeTheme.Body(publicDeletion.ToString(), NativeTheme.Muted),
                    copyAddress
                }
            }
        };
    }
}

public sealed class AccountDeletionPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 16
    };

    public AccountDeletionPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = "Delete account";
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        _body.Clear();
        _body.Add(NativeTheme.Eyebrow("Permanent"));
        _body.Add(NativeTheme.Title("Delete account"));
        _body.Add(NativeTheme.Body(
            "This starts Chummer's verified deletion transaction for online runners, memberships, groups you own, campaign data, support messages, and linked devices."));

        if (!Coordinator.Account.IsLinked)
        {
            _body.Add(NativeTheme.Card(new VerticalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    NativeTheme.Body(
                        "This device is not linked to a Chummer account. Link it first so Chummer can authenticate the deletion."),
                    CreateLinkButton()
                }
            }));
            return;
        }

        Switch removeLocal = new() { IsToggled = true };
        NativeAccountErasureRequest originalRequest = Coordinator.CaptureAccountErasureRequest();
        Grid localRow = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 12
        };
        localRow.Add(NativeTheme.Body("Remove this account's runners saved on this device"));
        localRow.Add(removeLocal, 1);
        _body.Add(NativeTheme.Card(localRow));

        VerticalStackLayout confirm = new() { Spacing = 10 };
        confirm.Add(NativeTheme.Body($"Type {Platform.AndroidAccountErasureConfirmation.RequiredPhrase} to continue."));
        Entry phrase = new()
        {
            Placeholder = Platform.AndroidAccountErasureConfirmation.RequiredPhrase,
            ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
            ReturnType = ReturnType.Done
        };
        Button erase = NativeTheme.PrimaryButton("Delete account");
        NativeTheme.BindColor(erase, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, NativeTheme.Danger);
        erase.IsEnabled = false;
        phrase.TextChanged += (_, args) => erase.IsEnabled = string.Equals(
            args.NewTextValue,
            Platform.AndroidAccountErasureConfirmation.RequiredPhrase,
            StringComparison.Ordinal);
        erase.Clicked += async (_, _) =>
        {
            bool removeOriginalLocalRunners = removeLocal.IsToggled;
            bool final = await DisplayAlertAsync(
                "Delete your account?",
                "Chummer deletes this account only after every server-owned data plane returns a completed receipt. Other accounts' local runners are kept. This cannot be undone.",
                "Delete",
                "Cancel");
            if (!final)
            {
                return;
            }

            erase.IsEnabled = false;
            phrase.IsEnabled = false;
            removeLocal.IsEnabled = false;
            try
            {
                NativeAccountErasureResult result = await Coordinator.EraseAccountAsync(originalRequest, removeOriginalLocalRunners);
                if (!Coordinator.IsAccountErasureResultCurrent(result)) return;
                string receiptLabel = result.Receipt.ReceiptSha256[..12].ToLowerInvariant();
                string message = !result.LocalRunnersRequested
                    ? $"Active account data is deleted. Local runners were kept. Receipt {receiptLabel}…"
                    : result.LocalRunnersRemoved
                    ? $"Active account data and its local runners are deleted. Other accounts' runners were kept. Receipt {receiptLabel}…"
                    : $"Active account data is deleted, but some runners remain on this device. Receipt {receiptLabel}…";
                bool copyReceipt = await DisplayAlertAsync(
                    "Deletion completed",
                    message,
                    "Copy receipt",
                    "Done");
                if (!Coordinator.IsAccountErasureResultCurrent(result)) return;
                if (copyReceipt)
                {
                    await Clipboard.Default.SetTextAsync(result.Receipt.ReceiptSha256);
                }
                await Navigation.PopToRootAsync();
            }
            catch (Exception ex)
            {
                await DisplayAlertAsync("Could not delete account", ex.Message, "OK");
                // A consumed/stale confirmation must not be re-enabled. The
                // current account needs a fresh phrase and confirmation.
                Refresh();
            }
        };
        confirm.Add(phrase);
        confirm.Add(erase);
        _body.Add(NativeTheme.Card(confirm));
    }

    private Button CreateLinkButton()
    {
        Button link = NativeTheme.PrimaryButton("Link account");
        link.IsEnabled = !Coordinator.Account.IsLoading;
        link.Clicked += async (_, _) => await RunAsync(() => Coordinator.BeginAccountLinkAsync());
        return link;
    }
}
