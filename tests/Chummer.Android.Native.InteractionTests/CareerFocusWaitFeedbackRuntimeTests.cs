using System.Globalization;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerFocusWaitFeedbackAsync(string contentRoot)
    {
        var priorCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                foreach (bool cancel in new[] { false, true })
                {
                    using var release = new ManualResetEventSlim();
                    using var listRelease = new ManualResetEventSlim();
                    var service = new WaitingFocusService(release) { ListRelease = listRelease };
                    await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true, focusBonding: service);
                    await runtime.Coordinator.InitializeAsync();
                    await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    await runtime.LoadRunnerAsync("""
                        <character><name>Focus feedback fixture</name><gameedition>SR5</gameedition>
                        <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                        <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                        <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                        <created>True</created><karma>100</karma><nuyen>1000</nuyen>
                        <attributes><attribute><name>EDG</name><base>4</base><karma>0</karma><totalvalue>4</totalvalue></attribute></attributes>
                        <newskills><skills/></newskills><contacts/><expenses/><improvements/>
                        <notes>Retain unrelated data</notes></character>
                        """);
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                    var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                        ?? throw new InvalidOperationException("SETUP: saved Career runner was not admitted.");
                    var page = new CareerFocusBondingPage(runtime.Coordinator, entry);
                    var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                    void RequireLoading()
                    {
                        Require(body.Children.Count == 2
                            && body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-focus-bonding-loading"
                                && x.IsVisible && x.Text == Sr5CareerFlowStrings.Text("Loading…"))
                            && body.Children.OfType<ActivityIndicator>().SingleOrDefault() is { IsVisible: true, IsRunning: true }
                            && !body.Children.Any(x => x is Button or Picker),
                            "Focus catalog loading must show localized feedback and activity without old content or actions.");
                    }
                    RequireLoading();
                    var root = new ContentPage();
                    var navigation = new NavigationPage(root);
                    await navigation.PushAsync(page, false);
                    var window = new Window(navigation);
                    Task? waiting = null;
                    Task? loading = null;
                    const string stopId = "sr5-career-focus-bonding-stop";
                    Button? FindStop() => body.Children.OfType<Button>().SingleOrDefault(x => x.AutomationId == stopId);
                    try
                    {
                        loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                        await service.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Require(!loading.IsCompleted, "The initial focus catalog read was not held.");
                        RequireLoading();
                        listRelease.Set();
                        await JoinIssuedPageAsync(loading);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(!body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-focus-bonding-loading")
                            && !body.Children.OfType<ActivityIndicator>().Any(x => x.IsVisible && x.IsRunning),
                            "Focus loading feedback remained after the initial catalog read.");
                        var oldPickers = body.Children.OfType<Picker>().ToArray();
                        foreach (var picker in oldPickers.Where(x => x.IsEnabled)) picker.SelectedIndex = 0;
                        var oldAction = body.Children.OfType<Button>()
                            .Single(x => x.AutomationId == "focus-bonding-review-" + service.Focus.ToString("N"));
                        IssuedPageLifecycle(page, "OnDisappearing");
                        listRelease.Reset();
                        service.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                        RequireLoading();
                        await service.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        ((IButtonController)oldAction).SendClicked();
                        Require(service.PreviewCalls == 0 && oldPickers.All(x => !body.Children.Contains(x)),
                            "Focus re-entry retained old choices or admitted an old review callback.");
                        RequireLoading();
                        if (cancel)
                        {
                            IssuedPageLifecycle(page, "OnDisappearing");
                            var departedBody = body.Children.ToArray();
                            listRelease.Set();
                            await JoinIssuedPageAsync(loading);
                            await ui.DrainDispatchedAsyncVoidAsync();
                            Require(body.Children.SequenceEqual(departedBody), "A departed focus catalog read rendered its stale return.");
                            listRelease.Reset();
                            service.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                            loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                            await service.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                            RequireLoading();
                        }
                        listRelease.Set();
                        await JoinIssuedPageAsync(loading);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(!body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-focus-bonding-loading")
                            && !body.Children.OfType<ActivityIndicator>().Any(x => x.IsVisible && x.IsRunning),
                            "Focus re-entry did not replace loading feedback with the current catalog.");
                        var pickers = body.Children.OfType<Picker>().ToArray();
                        var editable = pickers.Where(x => x.IsEnabled).ToArray();
                        Require(editable.Length == 4 && pickers.Length == 6, "Expected independent weapon, spirit and power choices plus fixed weapon and power.");
                        Require(editable.All(x => x.SelectedIndex == -1), "Page re-entry restored choices from a departed screen.");
                        var fixedPickers = pickers.Where(x => !x.IsEnabled).ToArray();
                        foreach (var picker in editable) picker.SelectedIndex = 0;
                        FocusPicker(body, "power", service.OtherFocus).SelectedItem = service.OtherPower;
                        string spiritType = (string)FocusPicker(body, "spirit", service.SpiritFocus).SelectedItem!;
                        var actions = body.Children.OfType<Button>()
                            .Where(x => x.AutomationId?.StartsWith("focus-bonding-review-", StringComparison.Ordinal) == true).ToArray();
                        var button = actions.Single(x => x.AutomationId == "focus-bonding-review-" + service.Focus.ToString("N"));
                        var close = body.Children.OfType<Button>().Single(x => x.AutomationId == "sr5-career-focus-bonding-close");
                        var label = button.Text;
                        Require(FindStop() is not { IsVisible: true }, "Idle focus page offered Stop waiting.");
                        waiting = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                        var request = await service.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Require(request.GearId == service.Focus && request.PowerId == service.Power.PowerId, "The selected Qi power did not reach preview.");
                        var stop = FindStop() ?? throw new InvalidOperationException("No stop action during preview.");
                        Require(stop.IsVisible && stop.IsEnabled && body.Children.IndexOf(stop) == body.Children.IndexOf(button) + 1
                            && button.Text == Sr5CareerFlowStrings.Text("Checking eligibility and Karma cost…"),
                            "Progress or Stop waiting moved away from the reviewed focus.");
                        Require(close.IsEnabled && actions.All(x => !x.IsEnabled) && pickers.All(x => !x.IsEnabled),
                            "A focus choice could change during review or Close became inaccessible.");
                        ((IButtonController)button).SendClicked();
                        if (cancel) ((IButtonController)stop).SendClicked();
                        // Fresh objects, reordered choices and changed labels must still match only by ID.
                        service.Rows = service.Rows.Reverse().Select(row => row with
                        {
                            Weapons = row.Weapons?.Reverse().Select(x => new CharacterCareerFocusBondingWeapon(x.WeaponId, "Renamed weapon")).ToArray(),
                            Powers = row.Powers?.Reverse().Select(x => new CharacterCareerFocusBondingPower(x.PowerId, "Renamed power", "")).ToArray()
                        }).ToArray();
                        release.Set();
                        await JoinIssuedPageAsync(waiting);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(service.PreviewCalls == 1 && service.OtherCalls == 0, "Review admitted a duplicate request or a write.");
                        Require(!stop.IsVisible && button.Text == label && actions.All(x => x.IsEnabled)
                            && editable.All(x => x.IsEnabled) && fixedPickers.All(x => !x.IsEnabled),
                            "The original enabled states or label were lost after waiting.");
                        Require(FindStop() is not { IsVisible: true } && body.Children.OfType<Picker>().Count(x => x.IsEnabled) == 4,
                            "The refreshed page did not return to idle.");
                        bool refused = body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-focus-bonding-notice");
                        Require(refused == !cancel, "A canceled preview must not be reported as a refusal.");
                        RequireFocusChoices(body, service, spiritType);
                        Require(!body.Children.OfType<Label>().Any(x => x.Text == page.Title),
                            "Focus page repeated the navigation title in its body.");

                        // Detached controls cannot overwrite the live choices or submit another preview.
                        foreach (var picker in editable) picker.SelectedIndex = 1;
                        ((IButtonController)button).SendClicked();
                        IssuedPageLifecycle(page, "Refresh");
                        RequireFocusChoices(body, service, spiritType);
                        Require(service.PreviewCalls == 1 && service.OtherCalls == 0,
                            "Stale focus controls dispatched or replaced a current choice.");
                        if (!cancel) await CareerFocusCancelReviewChoicesAsync(runtime, page, body, service, entry, ui, spiritType);
                        await CareerFocusInvalidChoicesAsync(body, service, ui, spiritType);

                        // Returning to the same owner must not resurrect drafts from an invalidated screen.
                        FocusPicker(body, "power", service.Focus).SelectedIndex = 0;
                        var ownerPicker = FocusPicker(body, "power", service.Focus);
                        var ownerAction = FocusAction(body, service.Focus);
                        runtime.Settings.Set("sr5.career.owner.v1", Guid.NewGuid().ToString("D"));
                        IssuedPageLifecycle(page, "Refresh");
                        ownerPicker.SelectedIndex = 1;
                        ((IButtonController)ownerAction).SendClicked();
                        Require(!body.Children.OfType<Picker>().Any(), "An owner mismatch retained editable focus choices.");
                        runtime.Settings.Set("sr5.career.owner.v1", entry.Runner.OwnerId.ToString("D"));
                        IssuedPageLifecycle(page, "Refresh");
                        Require(body.Children.OfType<Picker>().Where(x => x.IsEnabled).All(x => x.SelectedIndex == -1),
                            "Returning to an owner resurrected choices from the invalidated screen.");

                        // A saved revision change invalidates both the retained choice and its old callback.
                        var revisionPicker = FocusPicker(body, "power", service.Focus);
                        revisionPicker.SelectedIndex = 0;
                        var revisionAction = FocusAction(body, service.Focus);
                        int beforeRevision = service.PreviewCalls;
                        Require((await runtime.Client.UpdateMetadataAsync(runtime.Id, runtime.Coordinator.State.ContentRevision,
                            PersistenceMetadata(), default)).Success, "SETUP: focus revision update failed.");
                        Require((await runtime.Client.SaveAsync(runtime.Id, default)).Success, "SETUP: focus revision save failed.");
                        await runtime.Presenter.LoadAsync(runtime.Id, default);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        IssuedPageLifecycle(page, "Refresh");
                        revisionPicker.SelectedIndex = 1;
                        ((IButtonController)revisionAction).SendClicked();
                        Require(!body.Children.OfType<Picker>().Any() && service.PreviewCalls == beforeRevision && service.OtherCalls == 0,
                            "A stale runner revision retained controls or submitted a preview.");
                    }
                    finally
                    {
                        listRelease.Set();
                        release.Set();
                        if (loading is not null) await JoinIssuedPageAsync(loading);
                        if (waiting is not null) await JoinIssuedPageAsync(waiting);
                        IssuedPageLifecycle(page, "OnDisappearing");
                        window.Page = null;
                    }
                }
                await CareerFocusFullJournalDoesNotStartAsync(contentRoot);
                await CareerFocusRecoveryReadFailureAsync(contentRoot, ui);
                foreach (bool cancel in new[] { false, true })
                    await CareerFocusInterruptedReloadAsync(contentRoot, ui, cancel);
                await CareerFocusInterruptedReloadAsync(contentRoot, ui, cancel: false, depart: true);
            });
            Console.WriteLine("PASS Focus bonding loading, scoped choices, cancel/refusal, review cancellation, stale controls and fixed pickers.");
        }
        finally { CultureInfo.CurrentUICulture = priorCulture; }
    }

    private static Picker FocusPicker(VerticalStackLayout body, string kind, Guid focusId)
        => body.Children.OfType<Picker>().Single(x => x.AutomationId == $"focus-bonding-{kind}-picker-{focusId:N}");

    private static Button FocusAction(VerticalStackLayout body, Guid focusId)
        => body.Children.OfType<Button>().Single(x => x.AutomationId == $"focus-bonding-review-{focusId:N}");

    private static void RequireFocusChoices(VerticalStackLayout body, WaitingFocusService service, string spiritType)
    {
        var weapon = FocusPicker(body, "weapon", service.WeaponFocus);
        var power = FocusPicker(body, "power", service.Focus);
        var otherPower = FocusPicker(body, "power", service.OtherFocus);
        var fixedWeapon = FocusPicker(body, "weapon", service.FixedWeaponFocus);
        var fixedPower = FocusPicker(body, "power", service.FixedPowerFocus);
        Require(weapon.SelectedItem is CharacterCareerFocusBondingWeapon w && w.WeaponId == service.Weapon.WeaponId
            && ReferenceEquals(w, weapon.ItemsSource.Cast<CharacterCareerFocusBondingWeapon>().Single(x => x.WeaponId == w.WeaponId))
            && power.SelectedItem is CharacterCareerFocusBondingPower p && p.PowerId == service.Power.PowerId
            && ReferenceEquals(p, power.ItemsSource.Cast<CharacterCareerFocusBondingPower>().Single(x => x.PowerId == p.PowerId))
            && otherPower.SelectedItem is CharacterCareerFocusBondingPower other && other.PowerId == service.OtherPower.PowerId
            && (string?)FocusPicker(body, "spirit", service.SpiritFocus).SelectedItem == spiritType,
            "Cancel/refusal must restore each focus's own canonical choice from the current options, independent of order or label.");
        Require(!fixedWeapon.IsEnabled && fixedWeapon.SelectedItem is CharacterCareerFocusBondingWeapon fw && fw.WeaponId == service.OtherWeapon.WeaponId
            && !fixedPower.IsEnabled && fixedPower.SelectedItem is CharacterCareerFocusBondingPower fp && fp.PowerId == service.OtherPower.PowerId,
            "Draft choices replaced or enabled a bonded weapon or power selection.");
    }

    private static async Task CareerFocusCancelReviewChoicesAsync(NativeRewardRuntime runtime, CareerFocusBondingPage page,
        VerticalStackLayout body, WaitingFocusService service, CareerSocialEntry entry, IssuedPageUiContext ui, string spiritType)
    {
        var original = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
        var binding = new CharacterCareerFocusBondingBinding(entry.Owner.Owner.NormalizedValue, entry.Owner.Owner.IsLocalSingleUser,
            entry.Owner.AuthorityInstanceId, entry.Owner.TransitionRevision, runtime.Id, original.SavedRevision,
            original.LocalHistory!.IncarnationId, CharacterCareerFocusBondingTransaction.SourceDigest(original.Document),
            original.Document.AuxiliaryStateDigest, CharacterCareerFocusBondingTransaction.Hash("choice-rules"),
            CharacterCareerFocusBondingTransaction.Hash("choice-runtime"));
        var operations = new List<Guid>();
        service.PreviewResult = request =>
        {
            operations.Add(request.OperationId);
            var state = new CharacterCareerFocusBondingState(service.SpiritFocus, Guid.NewGuid(), null,
                "Summoning Focus", "Summoning Focus", 1, false, false, 0, 0, 6, null, false) { Extra = request.SpiritType! };
            var quote = new CharacterCareerFocusBondingQuote(state, "karmasummoningfocus", 2, 2m, 0m, 2, 2, 100, 98, true,
                CharacterCareerFocusBondingTransaction.Hash("choice-source"), CharacterCareerFocusBondingTransaction.Hash("choice-effects"));
            var preview = CharacterCareerFocusBondingTransaction.CreatePreview(new(request, binding), quote);
            Require(CharacterCareerFocusBondingTransaction.IsValidQuote(request, quote), "SETUP: invalid spirit focus preview.");
            return new(CharacterCareerFocusBondingOutcome.Available, preview, binding.WorkspaceRevision);
        };
        for (int attempt = 0; attempt < 2; attempt++)
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)FocusAction(body, service.SpiritFocus)).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
            var confirm = body.Children.OfType<Button>().Single(x => x.AutomationId == "sr5-career-focus-bonding-confirm");
            var cancel = body.Children.OfType<Button>().Single(x => x.AutomationId == "sr5-career-focus-bonding-cancel");
            var review = (CareerFocusBondingReview)typeof(CareerFocusBondingPage)
                .GetField("_review", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page)!;
            ((IButtonController)cancel).SendClicked();
            RequireFocusChoices(body, service, spiritType);
            ((IButtonController)confirm).SendClicked();
            Require(await runtime.Coordinator.ConfirmCareerFocusBondingAsync(review, () => true, CancellationToken.None) is null
                && service.OtherCalls == 0 && !body.Children.OfType<Button>().Any(x => x.AutomationId == confirm.AutomationId),
                "Canceling review retained confirmation authority or dispatched automatically.");
        }
        Require(operations.Count == 2 && operations[0] != operations[1], "A new review reused the canceled preview's operation.");
        service.PreviewResult = null;

        // A different issued screen is a new choice scope, even for this same entry.
        var replacement = await runtime.Coordinator.LoadCareerFocusBondingAsync(entry, () => true, CancellationToken.None);
        Require(replacement?.Foci is not null, "SETUP: replacement focus screen was unavailable.");
        typeof(CareerFocusBondingPage).GetField("_screen", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(page, replacement);
        IssuedPageLifecycle(page, "Refresh");
        Require(body.Children.OfType<Picker>().Where(x => x.IsEnabled).All(x => x.SelectedIndex == -1),
            "A replacement screen inherited choices without the original preview's reload.");
        FocusPicker(body, "weapon", service.WeaponFocus).SelectedItem = FocusPicker(body, "weapon", service.WeaponFocus).ItemsSource
            .Cast<CharacterCareerFocusBondingWeapon>().Single(x => x.WeaponId == service.Weapon.WeaponId);
        FocusPicker(body, "power", service.Focus).SelectedItem = FocusPicker(body, "power", service.Focus).ItemsSource
            .Cast<CharacterCareerFocusBondingPower>().Single(x => x.PowerId == service.Power.PowerId);
        FocusPicker(body, "power", service.OtherFocus).SelectedItem = FocusPicker(body, "power", service.OtherFocus).ItemsSource
            .Cast<CharacterCareerFocusBondingPower>().Single(x => x.PowerId == service.OtherPower.PowerId);
        FocusPicker(body, "spirit", service.SpiritFocus).SelectedItem = spiritType;
    }

    private static async Task CareerFocusInvalidChoicesAsync(VerticalStackLayout body,
        WaitingFocusService service, IssuedPageUiContext ui, string spiritType)
    {
        async Task RefuseAsync(Guid focus)
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)FocusAction(body, focus)).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        var originalRows = service.Rows;
        string retained = CharacterSpiritFocusRules10937.SpiritTypes.First(x => x != spiritType);
        service.Rows = originalRows.Select(row => row.GearId == service.WeaponFocus
            ? row with { Weapons = row.Weapons!.Select(_ => new CharacterCareerFocusBondingWeapon(Guid.NewGuid(), "Renamed weapon")).ToArray() }
            : row.GearId == service.Focus ? row with { Powers = row.Powers!.Where(x => x.PowerId != service.Power.PowerId).ToArray() }
            : row.GearId == service.OtherFocus ? row with { Bonded = true, PowerId = service.Power.PowerId }
            : row.GearId == service.SpiritFocus ? row with { SpiritType = retained } : row).ToArray();
        await RefuseAsync(service.Focus);
        Require(FocusPicker(body, "weapon", service.WeaponFocus).SelectedIndex == -1
            && FocusPicker(body, "power", service.Focus).SelectedIndex == -1,
            "Removed choices were restored by old position or a replacement's identical name.");
        var bonded = FocusPicker(body, "power", service.OtherFocus);
        Require(!bonded.IsEnabled && bonded.SelectedItem is CharacterCareerFocusBondingPower power && power.PowerId == service.Power.PowerId
            && !body.Children.OfType<Picker>().Any(x => x.AutomationId == $"focus-bonding-spirit-picker-{service.SpiritFocus:N}")
            && body.Children.OfType<Label>().Any(x => x.AutomationId == $"focus-bonding-spirit-{service.SpiritFocus:N}" && x.Text.EndsWith(retained, StringComparison.Ordinal)),
            "A draft replaced a newly bonded power or retained spirit type.");

        service.Rows = originalRows;
        await RefuseAsync(service.SpiritFocus);
        Require(body.Children.OfType<Picker>().Where(x => x.IsEnabled).All(x => x.SelectedIndex == -1),
            "Previously removed or bonded choices reappeared when their options returned.");
        foreach (var picker in body.Children.OfType<Picker>().Where(x => x.IsEnabled)) picker.SelectedIndex = 0;
        var selectedPower = (CharacterCareerFocusBondingPower)FocusPicker(body, "power", service.Focus).SelectedItem!;
        service.Rows = originalRows.Where(row => row.GearId != service.OtherFocus).Select(row => row.GearId == service.Focus
            ? row with { Powers = [selectedPower, new(selectedPower.PowerId, "Ambiguous ID", "")] }
            : row.GearId == service.WeaponFocus ? row with { UnsupportedReason = "Unavailable focus" } : row).ToArray();
        await RefuseAsync(service.Focus);
        Require(FocusPicker(body, "power", service.Focus).SelectedIndex == -1
            && !body.Children.OfType<Picker>().Any(x => x.AutomationId == $"focus-bonding-power-picker-{service.OtherFocus:N}"
                || x.AutomationId == $"focus-bonding-weapon-picker-{service.WeaponFocus:N}"),
            "An ambiguous option, removed focus or unsupported focus retained a draft.");
        service.Rows = originalRows;
        await RefuseAsync(service.SpiritFocus);
        Require(FocusPicker(body, "power", service.Focus).SelectedIndex == -1
            && FocusPicker(body, "power", service.OtherFocus).SelectedIndex == -1
            && FocusPicker(body, "weapon", service.WeaponFocus).SelectedIndex == -1,
            "Invalidated focus choices resurrected after catalog restoration.");

        foreach (var picker in body.Children.OfType<Picker>().Where(x => x.IsEnabled)) picker.SelectedIndex = 0;
        service.PreviewResult = _ => throw new IOException("Uncertain preview result.");
        await RefuseAsync(service.Focus);
        service.PreviewResult = null;
        Require(body.Children.OfType<Picker>().Where(x => x.IsEnabled).All(x => x.SelectedIndex == -1) && service.OtherCalls == 0,
            "An uncertain result retained drafts or dispatched a focus change.");
    }

    private static async Task CareerFocusFullJournalDoesNotStartAsync(string contentRoot)
    {
        var service = new FullJournalFocusService();
        await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true, focusBonding: service);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.LoadRunnerAsync();
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
        var entry = runtime.Coordinator.CaptureCareerSocialEntry()
            ?? throw new InvalidOperationException("SETUP: saved Career runner was not admitted.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        service.Binding = new(entry.Owner.Owner.NormalizedValue, entry.Owner.Owner.IsLocalSingleUser,
            entry.Owner.AuthorityInstanceId, entry.Owner.TransitionRevision, runtime.Id, original.SavedRevision,
            original.LocalHistory!.IncarnationId, CharacterCareerFocusBondingTransaction.SourceDigest(original.Document),
            original.Document.AuxiliaryStateDigest, CharacterCareerFocusBondingTransaction.Hash("full-journal-rules"),
            CharacterCareerFocusBondingTransaction.Hash("full-journal-runtime"));
        var screen = await runtime.Coordinator.LoadCareerFocusBondingAsync(entry, () => true, CancellationToken.None)
            ?? throw new InvalidOperationException("SETUP: focus screen was not issued.");
        var preview = await runtime.Coordinator.PreviewCareerFocusBondingAsync(screen, screen.Foci!.Single(),
            () => true, CancellationToken.None);
        Require(preview?.Outcome == CharacterCareerFocusBondingOutcome.Available && service.PreviewCalls == 1,
            "SETUP: a valid focus preview was not admitted.");
        var review = preview?.Review ?? throw new InvalidOperationException("SETUP: focus review was not issued.");

        // Fill the real journal only after the coordinator has issued the review.
        string directory = Path.Combine(runtime.StateDirectory, "career-focus-bonding");
        Directory.CreateDirectory(directory);
        var unrelated = Enumerable.Range(0, 128).ToDictionary(
            index => Path.Combine(directory, $"unrelated-{index:D3}.tmp"), index => $"Retain unrelated entry {index}.");
        foreach (var file in unrelated) await File.WriteAllTextAsync(file.Key, file.Value);
        Require(Directory.EnumerateFileSystemEntries(directory).Count() == 128,
            "SETUP: the real focus journal did not reach its entry limit.");

        var result = await runtime.Coordinator.ConfirmCareerFocusBondingAsync(review, () => true, CancellationToken.None);
        Require(result is { Status: CareerFocusBondingStatus.NotStarted, Pending: null, Receipt: null },
            "A verified journal-create failure before dispatch must report not started without pending or a receipt.");
        var reloaded = await runtime.Coordinator.LoadCareerFocusBondingAsync(entry, () => true, CancellationToken.None);
        Require(reloaded is { Pending: null, Blocker: null } && reloaded.Foci?.Single().GearId == service.Focus.GearId,
            "Reload invented a pending operation after bonding could not start.");
        Require(new CareerFocusBondingJournal(directory).Read(entry.Owner, runtime.Id) is null,
            "A failed journal create left a pending focus record.");
        Require(service.CommitCalls == 0 && service.LookupCalls == 0 && service.FinalizeDispatchCalls == 0,
            "A focus change that never started dispatched or attempted receipt recovery.");
        Require(Directory.EnumerateFileSystemEntries(directory).Count() == unrelated.Count
            && unrelated.All(file => File.ReadAllText(file.Key) == file.Value),
            "A full-journal failure changed unrelated recovery entries.");
        var saved = store.Get(runtime.Id).Value!;
        Require(saved.ContentRevision == original.ContentRevision && saved.SavedRevision == original.SavedRevision
            && saved.Document.Content == original.Document.Content
            && saved.Document.AuxiliaryStateDigest == original.Document.AuxiliaryStateDigest,
            "A focus change that never started changed the saved runner or its receipts.");
        Console.WriteLine("PASS Focus bonding storage full: no dispatch, pending operation or data changes.");

        // A different operation appearing between preview and confirmation must remain recoverable.
        var next = await runtime.Coordinator.PreviewCareerFocusBondingAsync(reloaded!, reloaded!.Foci!.Single(),
            () => true, CancellationToken.None);
        var nextReview = next?.Review ?? throw new InvalidOperationException("SETUP: second focus review missing.");
        var command = review.Preview.Command with { ExplicitlyConfirmed = true };
        var retained = new CareerFocusBondingPending(command, CharacterCareerFocusBondingTransaction.CommandDigest(command),
            entry.Owner.Owner.IsLocalSingleUser);
        File.Delete(unrelated.Keys.First());
        var journal = new CareerFocusBondingJournal(directory);
        journal.Create(retained);
        var conflict = await runtime.Coordinator.ConfirmCareerFocusBondingAsync(nextReview, () => true, CancellationToken.None);
        Require(conflict is { Status: CareerFocusBondingStatus.Pending, Receipt: null }
            && journal.Read(entry.Owner, runtime.Id) == retained && service.CommitCalls == 0
            && service.LookupCalls == 0 && service.FinalizeDispatchCalls == 0,
            "An existing pending change must stay intact without sending the new focus change.");
        Console.WriteLine("PASS Focus bonding retains a different pending operation on storage failure.");
    }

    private static async Task CareerFocusRecoveryReadFailureAsync(string contentRoot, IssuedPageUiContext ui)
    {
        var service = new InterruptedReloadFocusService();
        await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true, focusBonding: service);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.LoadRunnerAsync();
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
        var entry = runtime.Coordinator.CaptureCareerSocialEntry()
            ?? throw new InvalidOperationException("SETUP: focus recovery runner was not admitted.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        var binding = new CharacterCareerFocusBondingBinding(entry.Owner.Owner.NormalizedValue, entry.Owner.Owner.IsLocalSingleUser,
            entry.Owner.AuthorityInstanceId, entry.Owner.TransitionRevision, runtime.Id, original.SavedRevision,
            original.LocalHistory!.IncarnationId, CharacterCareerFocusBondingTransaction.SourceDigest(original.Document),
            original.Document.AuxiliaryStateDigest, CharacterCareerFocusBondingTransaction.Hash("read-failure-rules"),
            CharacterCareerFocusBondingTransaction.Hash("read-failure-runtime"));
        var command = new CharacterCareerFocusBondingCommand(new(runtime.Id, Guid.NewGuid(), Guid.NewGuid(), true,
            new DateTime(2026, 12, 20)), binding, true, CharacterCareerFocusBondingTransaction.Hash("read-failure-preview"));
        var pending = new CareerFocusBondingPending(command, CharacterCareerFocusBondingTransaction.CommandDigest(command),
            entry.Owner.Owner.IsLocalSingleUser);
        string directory = Path.Combine(runtime.StateDirectory, "career-focus-bonding");
        var journal = new CareerFocusBondingJournal(directory);
        journal.Create(pending);
        string journalPath = Directory.EnumerateFiles(directory, "*.json").Single();
        byte[] journalBytes = await File.ReadAllBytesAsync(journalPath);
        // Model a terminal lookup whose saved revision is newer than the live page.
        // The service double must never dispatch or retire an operation on this path.
        Require((await runtime.Client.UpdateMetadataAsync(runtime.Id, original.ContentRevision,
            PersistenceMetadata(), default)).Success, "SETUP: focus recovery revision update failed.");
        Require((await runtime.Client.SaveAsync(runtime.Id, default)).Success, "SETUP: focus recovery revision save failed.");
        var saved = store.Get(runtime.Id).Value!;
        Require(saved.SavedRevision == entry.Runner.SavedRevision + 1
            && runtime.Coordinator.IsCareerSocialEntryCurrent(entry), "SETUP: the page did not retain the pre-reload revision.");
        var receipt = new CharacterCareerFocusBondingReceipt(command, null, pending.CommandDigest, null, saved.SavedRevision,
            CharacterCareerFocusBondingTransaction.Hash(saved.Document.Content), CharacterCareerFocusBondingTransaction.Hash("read-failure-ledger-root"), "")
            { NeverApplied = true };
        service.Receipt = receipt with { ReceiptDigest = CharacterCareerFocusBondingTransaction.ReceiptDigest(receipt) };
        Require(CharacterCareerFocusBondingTransaction.IsCoherent(service.Receipt), "SETUP: incoherent focus recovery receipt.");

        var page = new CareerFocusBondingPage(runtime.Coordinator, entry);
        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, false);
        var window = new Window(navigation);
        FileStream? blockedJournal = null;
        Button Check() => body.Children.OfType<Button>().Single(x => x.AutomationId == "sr5-career-focus-bonding-recover");
        CareerFocusBondingScreen? Screen() => (CareerFocusBondingScreen?)typeof(CareerFocusBondingPage).GetField("_screen",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page);
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
            var issuedScreen = Screen();
            var oldCheck = Check();
            service.LookupResult = () =>
            {
                // Keep the durable bytes intact while both the response and the following journal read fail.
                blockedJournal = new FileStream(journalPath, FileMode.Open, FileAccess.Read, FileShare.None);
                throw new IOException("Controlled focus lookup response failure with journal temporarily unreadable.");
            };
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)oldCheck).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(blockedJournal is not null && ReferenceEquals(issuedScreen, Screen())
                && issuedScreen is { Pending: not null } && issuedScreen.Pending == pending && issuedScreen.Entry == entry
                && runtime.Coordinator.IsCareerSocialEntryCurrent(entry) && ReferenceEquals(navigation.CurrentPage, page)
                && Check().IsEnabled && service.LookupCalls == 1 && service.OtherCalls == 0
                && !body.Children.OfType<Picker>().Any()
                && !body.Children.OfType<Button>().Any(x => x.AutomationId == "sr5-career-focus-bonding-confirm"),
                "A failed response and journal reload stranded the original pending check or restored editable focus controls.");
            blockedJournal!.Dispose();
            blockedJournal = null;
            Require(journal.Read(entry.Owner, runtime.Id) == pending
                && Enumerable.SequenceEqual(journalBytes, await File.ReadAllBytesAsync(journalPath)),
                "A failed focus check replaced or cleared the retained operation.");
            ((IButtonController)oldCheck).SendClicked();
            Require(service.LookupCalls == 1, "A detached focus recovery callback submitted another lookup.");

            // A delayed receipt keeps the same original operation available for another explicit check.
            service.LookupResult = () => new(CharacterCareerFocusBondingOutcome.Unavailable);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Check()).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(Check().IsEnabled && service.LookupCalls == 2 && service.OtherCalls == 0
                && journal.Read(entry.Owner, runtime.Id) == pending
                && Enumerable.SequenceEqual(journalBytes, await File.ReadAllBytesAsync(journalPath)),
                "A delayed focus receipt lost its explicit retry, changed the journal or dispatched work.");

            service.LookupResult = null;
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Check()).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(ReferenceEquals(navigation.CurrentPage, page)
                && journal.Read(entry.Owner, runtime.Id) is null && service.LookupCalls == 4 && service.OtherCalls == 0
                && !body.Children.OfType<Button>().Any(x => x.AutomationId == "sr5-career-focus-bonding-recover")
                && body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-focus-bonding-notice"
                    && x.Text == Sr5CareerFlowStrings.Text("The original operation was not applied. A new review is required.")),
                "Focus recovery did not verify the original receipt on the same runner without replay.");
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        }
        finally
        {
            blockedJournal?.Dispose();
            service.LookupResult = null;
            IssuedPageLifecycle(page, "OnDisappearing");
            window.Page = null;
        }
        Console.WriteLine("PASS Focus recovery after response/read failures and a delayed receipt: same runner, retained journal, no replay.");
    }

    private static async Task CareerFocusInterruptedReloadAsync(string contentRoot, IssuedPageUiContext ui, bool cancel, bool depart = false)
    {
        var service = new InterruptedReloadFocusService();
        var preferences = new InterruptedFocusPreferences();
        await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true, focusBonding: service,
            preferenceStore: preferences);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.LoadRunnerAsync();
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
        var entry = runtime.Coordinator.CaptureCareerSocialEntry()
            ?? throw new InvalidOperationException("SETUP: focus recovery runner was not admitted.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        var binding = new CharacterCareerFocusBondingBinding(entry.Owner.Owner.NormalizedValue, entry.Owner.Owner.IsLocalSingleUser,
            entry.Owner.AuthorityInstanceId, entry.Owner.TransitionRevision, runtime.Id, original.SavedRevision,
            original.LocalHistory!.IncarnationId, CharacterCareerFocusBondingTransaction.SourceDigest(original.Document),
            original.Document.AuxiliaryStateDigest, CharacterCareerFocusBondingTransaction.Hash("recovery-rules"),
            CharacterCareerFocusBondingTransaction.Hash("recovery-runtime"));
        var command = new CharacterCareerFocusBondingCommand(new(runtime.Id, Guid.NewGuid(), Guid.NewGuid(), true,
            new DateTime(2026, 12, 20)), binding, true, CharacterCareerFocusBondingTransaction.Hash("recovery-preview"));
        var pending = new CareerFocusBondingPending(command, CharacterCareerFocusBondingTransaction.CommandDigest(command),
            entry.Owner.Owner.IsLocalSingleUser);
        string directory = Path.Combine(runtime.StateDirectory, "career-focus-bonding");
        var journal = new CareerFocusBondingJournal(directory);
        journal.Create(pending);
        string journalPath = Directory.EnumerateFiles(directory, "*.json").Single();
        byte[] journalBytes = await File.ReadAllBytesAsync(journalPath);

        // Model a terminal lookup whose saved revision is newer than the live page.
        // The service double must never dispatch or retire an operation on this path.
        Require((await runtime.Client.UpdateMetadataAsync(runtime.Id, original.ContentRevision,
            PersistenceMetadata(), default)).Success, "SETUP: focus recovery revision update failed.");
        Require((await runtime.Client.SaveAsync(runtime.Id, default)).Success, "SETUP: focus recovery revision save failed.");
        var saved = store.Get(runtime.Id).Value!;
        Require(saved.SavedRevision == entry.Runner.SavedRevision + 1
            && runtime.Coordinator.IsCareerSocialEntryCurrent(entry), "SETUP: the page did not retain the pre-reload revision.");
        var receipt = new CharacterCareerFocusBondingReceipt(command, null, pending.CommandDigest, null, saved.SavedRevision,
            CharacterCareerFocusBondingTransaction.Hash(saved.Document.Content), CharacterCareerFocusBondingTransaction.Hash("recovery-ledger-root"), "")
            { NeverApplied = true };
        service.Receipt = receipt with { ReceiptDigest = CharacterCareerFocusBondingTransaction.ReceiptDigest(receipt) };
        Require(CharacterCareerFocusBondingTransaction.IsCoherent(service.Receipt), "SETUP: incoherent focus recovery receipt.");

        var page = new CareerFocusBondingPage(runtime.Coordinator, entry);
        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, false);
        var window = new Window(navigation);
        int interruptions = 0;
        bool stopped = false;
        Task? waiting = null;
        Task? departure = null;
        Button? departedStop = null;
        Button Check() => body.Children.OfType<Button>().Single(x => x.AutomationId == "sr5-career-focus-bonding-recover");
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
            var oldCheck = Check();
            // This preference is written by SyncShellAsync after Load returns.
            // Interrupt there, not at an earlier presenter StateChanged event.
            preferences.BeforeSelectedWorkspaceWrite = () =>
            {
                preferences.BeforeSelectedWorkspaceWrite = null;
                Require(service.LookupCalls == 1 && !runtime.Coordinator.IsCareerSocialEntryCurrent(entry)
                    && runtime.Coordinator.CaptureCareerSocialEntry() is { } fresh
                    && fresh.Runner.SavedRevision == saved.SavedRevision,
                    "The interrupted focus check did not reach the stale-entry path after Load.");
                interruptions++;
                if (depart)
                {
                    departedStop = body.Children.OfType<Button>().Single(x => x.AutomationId == "sr5-career-focus-bonding-stop");
                    departure = navigation.PopAsync(false);
                    IssuedPageLifecycle(page, "OnDisappearing");
                    return;
                }
                if (!cancel) throw new IOException("Controlled focus shell sync failure after Load.");
                var stop = body.Children.OfType<Button>().Single(x => x.AutomationId == "sr5-career-focus-bonding-stop");
                Require(stop.IsVisible && stop.IsEnabled, "Stop waiting was unavailable during focus shell sync.");
                ((IButtonController)stop).SendClicked();
                stopped = typeof(CareerFocusBondingPage).GetField("_operation",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page)
                    is CancellationTokenSource { IsCancellationRequested: true };
            };
            waiting = ui.BeginAsyncVoid(() => ((IButtonController)oldCheck).SendClicked());
            await JoinIssuedPageAsync(waiting);
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(interruptions == 1 && (!cancel || stopped), "The focus check did not reach the requested shell interruption.");
            if (depart)
            {
                await departure!;
                Require(!ReferenceEquals(navigation.CurrentPage, page)
                    && typeof(CareerFocusBondingPage).GetField("_entry",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page)
                        is CareerSocialEntry departedEntry && departedEntry == entry
                    && typeof(CareerFocusBondingPage).GetField("_screen",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page) is null
                    && !runtime.Coordinator.IsCareerSocialEntryCurrent(entry)
                    && journal.Read(entry.Owner, runtime.Id) == pending && service.LookupCalls == 1 && service.OtherCalls == 0,
                    "Departure lost the original pending operation or admitted the departed result.");
                ((IButtonController)oldCheck).SendClicked();
                Require(service.LookupCalls == 1, "A departed focus callback retained recovery authority.");
                await navigation.PushAsync(page, false);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();
                ((IButtonController)departedStop!).SendClicked();
            }
            var screen = (CareerFocusBondingScreen?)typeof(CareerFocusBondingPage).GetField("_screen",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page);
            Require(ReferenceEquals(navigation.CurrentPage, page) && Check().IsEnabled
                && screen is { Pending: not null } && screen.Pending == pending && screen.Entry.Owner == entry.Owner
                && screen.Entry.Runner.SameSelection(entry.Runner) && screen.Entry.Runner.SavedRevision == saved.SavedRevision
                && runtime.Coordinator.IsCareerSocialEntryCurrent(screen.Entry)
                && !body.Children.OfType<Picker>().Any()
                && !body.Children.OfType<Button>().Any(x => x.AutomationId == "sr5-career-focus-bonding-confirm"),
                "Interrupted focus reload did not expose only an admitted same-page original-operation check.");
            var afterInterruption = await File.ReadAllBytesAsync(journalPath);
            Require(journal.Read(entry.Owner, runtime.Id) == pending
                && journalBytes.SequenceEqual(afterInterruption) && service.LookupCalls == 1 && service.OtherCalls == 0
                && screen!.Pending!.Command.Request.OperationId == command.Request.OperationId
                && screen.Pending.CommandDigest == pending.CommandDigest,
                "Interrupted focus reload cleared/replaced the journal or automatically checked again.");
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
            ((IButtonController)oldCheck).SendClicked();
            Require(service.LookupCalls == 1, "A late focus callback retained recovery authority.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Check()).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(ReferenceEquals(navigation.CurrentPage, page) && journal.Read(entry.Owner, runtime.Id) is null
                && service.LookupCalls == 3 && service.OtherCalls == 0
                && !body.Children.OfType<Button>().Any(x => x.AutomationId == "sr5-career-focus-bonding-recover")
                && body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-focus-bonding-notice"
                    && x.Text == Sr5CareerFlowStrings.Text("The original operation was not applied. A new review is required.")),
                "Same-page focus recovery did not verify the original result without dispatch.");
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        }
        finally
        {
            preferences.BeforeSelectedWorkspaceWrite = null;
            if (waiting is not null) await JoinIssuedPageAsync(waiting);
            IssuedPageLifecycle(page, "OnDisappearing");
            window.Page = null;
        }
        Console.WriteLine($"PASS Focus same-page recovery after post-load {(depart ? "departure/return" : cancel ? "Stop waiting" : "IO failure")}: original lookup, no dispatch or data changes.");
    }

    private sealed class InterruptedFocusPreferences : Microsoft.Maui.Storage.IPreferences
    {
        private readonly RuntimePreferences _inner = new();
        internal Action? BeforeSelectedWorkspaceWrite;
        public bool ContainsKey(string key, string? sharedName = null) => _inner.ContainsKey(key, sharedName);
        public void Remove(string key, string? sharedName = null) => _inner.Remove(key, sharedName);
        public void Clear(string? sharedName = null) => _inner.Clear(sharedName);
        public T Get<T>(string key, T defaultValue, string? sharedName = null) => _inner.Get(key, defaultValue, sharedName);
        public void Set<T>(string key, T value, string? sharedName = null)
        {
            if (key == "chummer.android.selected-workspace.v1") BeforeSelectedWorkspaceWrite?.Invoke();
            _inner.Set(key, value, sharedName);
        }
    }

    private sealed class InterruptedReloadFocusService : ICharacterCareerFocusBondingService
    {
        internal CharacterCareerFocusBondingReceipt Receipt = null!;
        internal Func<CharacterCareerFocusBondingResult>? LookupResult;
        internal int LookupCalls;
        internal int OtherCalls;
        public CharacterCareerFocusBondingListResult List(OwnerContextStamp owner, CharacterWorkspaceId workspaceId, long expectedRevision)
            => new(CharacterCareerFocusBondingOutcome.Available, [], expectedRevision);
        public CharacterCareerFocusBondingResult Lookup(OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            Guid originalOperationId, string originalCommandDigest)
        {
            Interlocked.Increment(ref LookupCalls);
            Require(CharacterCareerFocusBondingTransaction.OwnerMatches(owner, Receipt.Command)
                && workspaceId == Receipt.Command.Request.WorkspaceId && originalOperationId == Receipt.Command.Request.OperationId
                && originalCommandDigest == Receipt.CommandDigest, "Focus recovery replaced the original operation identity.");
            return LookupResult?.Invoke() ?? new(CharacterCareerFocusBondingOutcome.NeverApplied, Receipt, Receipt.CommittedWorkspaceRevision);
        }
        private Exception Unexpected()
        {
            Interlocked.Increment(ref OtherCalls);
            return new InvalidOperationException("Focus recovery must not preview, commit or retire a terminal operation.");
        }
        public CharacterCareerFocusBondingPreviewResult Preview(OwnerContextStamp owner, CharacterCareerFocusBondingRequest request)
            => throw Unexpected();
        public CharacterCareerFocusBondingResult Commit(OwnerContextStamp owner, CharacterCareerFocusBondingCommand command,
            CancellationToken cancellationToken = default) => throw Unexpected();
        public CharacterCareerFocusBondingResult FinalizeDispatch(OwnerContextStamp owner, CharacterCareerFocusBondingCommand originalCommand,
            CancellationToken cancellationToken = default) => throw Unexpected();
    }

    private sealed class FullJournalFocusService : ICharacterCareerFocusBondingService
    {
        internal readonly CharacterCareerFocusBondingEntry Focus = new(Guid.NewGuid(), "Power Focus", 1, false);
        internal CharacterCareerFocusBondingBinding Binding = null!;
        internal int PreviewCalls;
        internal int CommitCalls;
        internal int LookupCalls;
        internal int FinalizeDispatchCalls;

        public CharacterCareerFocusBondingListResult List(OwnerContextStamp owner, CharacterWorkspaceId workspaceId, long expectedRevision)
            => new(CharacterCareerFocusBondingOutcome.Available, [Focus], expectedRevision);

        public CharacterCareerFocusBondingPreviewResult Preview(OwnerContextStamp owner, CharacterCareerFocusBondingRequest request)
        {
            Interlocked.Increment(ref PreviewCalls);
            var state = new CharacterCareerFocusBondingState(Focus.GearId, Guid.NewGuid(), null,
                Focus.Name, Focus.Name, Focus.Force, false, false, 0, 0, 6, null, false);
            var quote = new CharacterCareerFocusBondingQuote(state, "karmapowerfocus", 6, 6m, 0m, 6, 6, 30, 24, true,
                CharacterCareerFocusBondingTransaction.Hash("full-journal-source"),
                CharacterCareerFocusBondingTransaction.Hash("full-journal-effects"));
            var preview = CharacterCareerFocusBondingTransaction.CreatePreview(new(request, Binding), quote);
            Require(CharacterCareerFocusBondingTransaction.IsValidQuote(request, quote)
                && CharacterCareerFocusBondingTransaction.OwnerMatches(owner, preview.Command with { ExplicitlyConfirmed = true }),
                "SETUP: the service double did not create a valid bound focus preview.");
            return new(CharacterCareerFocusBondingOutcome.Available, preview, Binding.WorkspaceRevision);
        }

        public CharacterCareerFocusBondingResult Commit(OwnerContextStamp owner, CharacterCareerFocusBondingCommand command,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref CommitCalls);
            throw new InvalidOperationException("A full focus journal must prevent Commit.");
        }

        public CharacterCareerFocusBondingResult Lookup(OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            Guid originalOperationId, string originalCommandDigest)
        {
            Interlocked.Increment(ref LookupCalls);
            throw new InvalidOperationException("An unstarted focus change must not look up a receipt.");
        }

        public CharacterCareerFocusBondingResult FinalizeDispatch(OwnerContextStamp owner, CharacterCareerFocusBondingCommand originalCommand,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref FinalizeDispatchCalls);
            throw new InvalidOperationException("An unstarted focus change must not finalize dispatch.");
        }
    }

    private sealed class WaitingFocusService : ICharacterCareerFocusBondingService
    {
        private readonly ManualResetEventSlim _release;
        internal TaskCompletionSource ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal ManualResetEventSlim ListRelease = null!;
        internal readonly TaskCompletionSource<CharacterCareerFocusBondingRequest> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly Guid Focus = Guid.NewGuid();
        internal readonly Guid OtherFocus = Guid.NewGuid();
        internal readonly Guid WeaponFocus = Guid.NewGuid();
        internal readonly Guid SpiritFocus = Guid.NewGuid();
        internal readonly Guid FixedWeaponFocus = Guid.NewGuid();
        internal readonly Guid FixedPowerFocus = Guid.NewGuid();
        internal readonly CharacterCareerFocusBondingWeapon Weapon = new(Guid.NewGuid(), "Sword");
        internal readonly CharacterCareerFocusBondingWeapon OtherWeapon = new(Guid.NewGuid(), "Sword");
        internal readonly CharacterCareerFocusBondingPower Power = new(Guid.NewGuid(), "Improved Reflexes", "");
        internal readonly CharacterCareerFocusBondingPower OtherPower = new(Guid.NewGuid(), "Improved Reflexes", "");
        internal CharacterCareerFocusBondingEntry[] Rows;
        internal Func<CharacterCareerFocusBondingRequest, CharacterCareerFocusBondingPreviewResult>? PreviewResult;
        internal int PreviewCalls;
        internal int OtherCalls;

        internal WaitingFocusService(ManualResetEventSlim release)
        {
            _release = release;
            Rows = [
                new(FixedWeaponFocus, "Weapon Focus", 1, true) { Weapons = [Weapon, OtherWeapon], WeaponId = OtherWeapon.WeaponId },
                new(WeaponFocus, "Weapon Focus", 1, false) { Weapons = [Weapon, OtherWeapon] },
                new(SpiritFocus, "Summoning Focus", 1, false),
                new(Focus, "Qi Focus", 1, false) { Powers = [Power, OtherPower] },
                new(OtherFocus, "Qi Focus", 1, false) { Powers = [Power, OtherPower] },
                new(FixedPowerFocus, "Qi Focus", 1, true) { Powers = [Power, OtherPower], PowerId = OtherPower.PowerId }
            ];
        }

        public CharacterCareerFocusBondingListResult List(OwnerContextStamp owner, CharacterWorkspaceId workspaceId, long expectedRevision)
        {
            ListEntered.TrySetResult();
            if (!ListRelease.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Focus catalog read was not released.");
            return new(CharacterCareerFocusBondingOutcome.Available, Rows, expectedRevision);
        }

        public CharacterCareerFocusBondingPreviewResult Preview(OwnerContextStamp owner, CharacterCareerFocusBondingRequest request)
        {
            Interlocked.Increment(ref PreviewCalls);
            Entered.TrySetResult(request);
            if (!_release.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Focus preview was not released.");
            return PreviewResult?.Invoke(request) ?? new(CharacterCareerFocusBondingOutcome.Unavailable);
        }

        private CharacterCareerFocusBondingResult Unexpected()
        {
            Interlocked.Increment(ref OtherCalls);
            throw new InvalidOperationException("Preview must not dispatch or recover a change.");
        }

        public CharacterCareerFocusBondingResult Commit(OwnerContextStamp owner, CharacterCareerFocusBondingCommand command,
            CancellationToken cancellationToken = default) => Unexpected();
        public CharacterCareerFocusBondingResult Lookup(OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            Guid originalOperationId, string originalCommandDigest) => Unexpected();
        public CharacterCareerFocusBondingResult FinalizeDispatch(OwnerContextStamp owner, CharacterCareerFocusBondingCommand originalCommand,
            CancellationToken cancellationToken = default) => Unexpected();
    }
}
