using System.Globalization;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunSr6FoundationAsync(string contentRoot, bool finalizationOnly = false)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    var state = await FinalizableDraft(runtime, method);
                    foreach (var item in state.DraftSummary!.Equipment)
                    {
                        string copy = Sr6CreationCopy.Equipment(item);
                        Require(!copy.Contains("WeaponAccessory.") && !copy.Contains("EquipmentTrait.") && !copy.Contains("WeaponAttack."),
                            "Untranslated weapon statistics in " + language);
                        if (item.Weapon is { } weapon)
                        {
                            Require(copy.Contains(Sr6CreationCopy.Text("WeaponHelp")) && copy.Contains("—"), "Weapon scope or unavailable ranges missing.");
                            foreach (var attack in weapon.Attacks) Require(copy.Contains(Sr6CreationCopy.Text("WeaponAttack." + attack.Id)), "Missing separate weapon attack.");
                        }
                    }
                    var id = state.Binding.WorkspaceId;
                    var review = (await runtime.Coordinator.ReviewSr6FinalizationAsync(state, () => true)).Value!;
                    Require(review is { CanFinalize: true } && review.Losses.Count > 0, "Complete draft cannot be finalized.");
                    var page = new Sr6CreationFinalizationPage(runtime.Coordinator, review!);
                    var navigation = new NavigationPage(page);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>().Single(item => item.AutomationId == key);
                    var confirm = Element<Button>("sr6-finalization-confirm");
                    Require(page.Title == Sr6CreationCopy.Text("FinishReview") && !confirm.IsEnabled
                        && !Element<CheckBox>("sr6-finalization-accept-loss").IsChecked, "Loss acceptance was implicit.");
                    Require(SemanticProperties.GetDescription(Element<CheckBox>("sr6-finalization-accept-loss"))
                        == Sr6CreationCopy.Text("FinishAcceptLoss"), "Loss consent has no accessible label.");
                    confirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
                    Require(probe!.FinalConfirms == 0, "Synthetic click bypassed loss consent.");
                    Element<CheckBox>("sr6-finalization-accept-loss").IsChecked = true;
                    confirm = Element<Button>("sr6-finalization-confirm");
                    bool lostReturn = method == "Priority" && language == "en";
                    bool departedReturn = method == "Priority" && language == "de";
                    using var releaseCommit = new ManualResetEventSlim();
                    var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    if (lostReturn) probe.AfterFinalConfirm = () => throw new IOException("Lost committed finalization result");
                    if (departedReturn) probe.AfterFinalConfirm = () =>
                    {
                        committed.TrySetResult();
                        Require(releaseCommit.Wait(TimeSpan.FromSeconds(10)), "Departed-page test did not release its response.");
                    };
                    var finishing = ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
                    if (departedReturn)
                    {
                        await committed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        IssuedPageLifecycle(page, "OnDisappearing");
                        releaseCommit.Set();
                    }
                    await finishing;
                    if (departedReturn)
                    {
                        Require(!runtime.Coordinator.State.Profile!.Created, "Departed page refreshed the runner.");
                        await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                        Require(((VerticalStackLayout)((ScrollView)page.Content!).Content).IsEnabled
                            && !IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "sr6-finalization-done"),
                            "Returned page stayed disabled or offered navigation before Career refresh.");
                    }
                    if (lostReturn || departedReturn)
                    {
                        Require(!IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "sr6-finalization-confirm")
                            && (!lostReturn || !IssuedElements(page).OfType<Label>().Any(item => item.AutomationId == "sr6-finalization-saved")),
                            "Unknown finalization offered a replay or claimed success.");
                        var check = Element<Button>("sr6-finalization-check-saved");
                        Require(check.Text == Sr6CreationCopy.Text("FinishCheckSaved"), "Read-only recovery action is untranslated.");
                        await ui.BeginAsyncVoid(() => ((IButtonController)check).SendClicked());
                        Require(probe.FinalLoads == 1 && probe.FinalConfirms == 1, "Recovery did not use only archive readback.");
                    }
                    Require(IssuedElements(page).OfType<Label>().Any(item => item.AutomationId == "sr6-finalization-saved"
                        && item.Text == Sr6CreationCopy.Text("FinishSaved")), "Saved result was not shown: "
                        + string.Join(" | ", IssuedElements(page).OfType<Label>().Select(item => item.Text)));
                    var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var receipt = stored.Document.AuxiliaryState.Sr6CreationFinalizationArchive!.Receipt;
                    Require(System.Xml.Linq.XDocument.Parse(stored.Document.Content).Descendants("sr6equipmentprofile").Count() == 4,
                        "Supported gear statistics were not saved with finalization.");
                    Require(probe.FinalConfirms == 1 && stored.ContentRevision == state.Binding.ContentRevision + 1
                        && stored.ContentRevision == stored.SavedRevision && runtime.Coordinator.State.Profile!.Created,
                        "Finalization failed to save or refresh the runner.");
                    confirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await runtime.Presenter.LoadAsync(id, default);
                    Require(runtime.Coordinator.State.Profile!.Created && !runtime.Coordinator.CanOpenSr6Foundation()
                        && new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!.Document.AuxiliaryState.Sr6CreationFinalizationArchive!.Receipt == receipt
                        && probe.FinalConfirms == 1, "Reopening replayed finalization or returned to Creation.");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 finalization phone " + method + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (string scenario in new[] { "owner-aba-review", "departed-review", "owner-aba-confirm", "departed-confirm",
                         "forged-review", "cancel-after-commit", "lost-return", "owner-aba-after-commit", "blocked-gear" })
            {
                var owners = new ControlledLinkedOwner();
                Sr6Probe? probe = null;
                await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                    productionCreationOverview: true, linkedOwners: owners, sr6Decorator: actual => probe = new(actual, ui));
                var state = await FinalizableDraft(runtime, "Priority", scenario == "blocked-gear");
                void Aba() { owners.Set(ContactsOwnerB); owners.Set(OwnerScope.LocalSingleUser); }
                bool currentPage = true;
                if (scenario == "owner-aba-review") probe!.AfterFinalReview = Aba;
                if (scenario == "departed-review") probe!.AfterFinalReview = () => currentPage = false;
                var result = await runtime.Coordinator.ReviewSr6FinalizationAsync(state, () => currentPage);
                if (scenario is "owner-aba-review" or "departed-review")
                {
                    Require(result.Value is null && probe!.FinalConfirms == 0, "Stale review was admitted.");
                    Console.WriteLine("PASS SR6 finalization " + scenario); continue;
                }
                var review = result.Value!;
                Require(review is not null, "Final review missing.");
                if (scenario == "blocked-gear") Require(!review!.CanFinalize && review.Blockers.Contains("equipment-runtime-stats"), "Unimplemented equipment was finalized.");
                if (scenario == "owner-aba-confirm") Aba();
                if (scenario == "departed-confirm") currentPage = false;
                if (scenario == "forged-review") review = review! with { };
                using var cancellation = new CancellationTokenSource();
                if (scenario == "cancel-after-commit") probe!.AfterFinalConfirm = cancellation.Cancel;
                if (scenario == "lost-return") probe!.AfterFinalConfirm = () => throw new IOException("Lost committed finalization result");
                if (scenario == "owner-aba-after-commit") probe!.AfterFinalConfirm = Aba;
                var savedResult = await runtime.Coordinator.ConfirmSr6FinalizationAsync(review!, true, true, () => currentPage, cancellation.Token);
                var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(state.Binding.WorkspaceId).Value!;
                bool committed = scenario is "cancel-after-commit" or "lost-return" or "owner-aba-after-commit";
                Require(probe!.FinalConfirms == (committed ? 1 : 0)
                    && stored.ContentRevision == state.Binding.ContentRevision + (committed ? 1 : 0), "Finalization guard wrote unexpected state.");
                if (committed)
                {
                    Require(stored.Document.AuxiliaryState.Sr6CreationFinalizationArchive is not null, "Committed finalization lost its archive.");
                    if (scenario == "lost-return") Require(savedResult.Receipt is null && savedResult.Blockers.Contains(RunnerSessionCoordinator.Sr6OutcomeUnknown), "Unknown outcome was called a success.");
                    else Require(savedResult.Receipt is not null && savedResult.Blockers.Contains(RunnerSessionCoordinator.Sr6SaveNeedsRefresh), "Post-commit interruption lost the save receipt.");
                    if (scenario == "owner-aba-after-commit") Require(!runtime.Coordinator.CanDisplaySr6FinalizationReceipt(savedResult.Receipt!), "Foreign owner saw finalization receipt.");
                    await runtime.Coordinator.ConfirmSr6FinalizationAsync(review!, true, true, () => true);
                    Require(probe.FinalConfirms == 1, "Unknown/interrupted completion was replayed.");
                    if (scenario == "lost-return")
                    {
                        probe.FinalReceiptOverride = value =>
                        {
                            var forged = value with { Command = value.Command with { OperationId = Guid.NewGuid() } };
                            return forged with { ReceiptDigest = Sr6CreationFinalizationIntegrity.ReceiptDigest(forged) };
                        };
                        var foreign = await runtime.Coordinator.CheckSr6FinalizationAsync(review!, () => true);
                        Require(foreign.Receipt is null && foreign.Blockers.Contains(RunnerSessionCoordinator.Sr6OutcomeUnknown)
                            && !runtime.Coordinator.State.Profile!.Created && probe.FinalConfirms == 1,
                            "A self-consistent receipt for another operation opened Career.");
                        probe.FinalReceiptOverride = null;
                        probe.AfterFinalLoad = () => currentPage = false;
                        var departed = await runtime.Coordinator.CheckSr6FinalizationAsync(review!, () => currentPage);
                        Require(departed.Receipt is null && !runtime.Coordinator.State.Profile!.Created,
                            "Readback navigated or refreshed after its page departed.");
                        probe.AfterFinalLoad = null;
                        currentPage = true;
                    }
                    var recovered = await runtime.Coordinator.CheckSr6FinalizationAsync(review!, () => true);
                    if (scenario == "owner-aba-after-commit")
                        Require(recovered.Receipt is null && probe.FinalLoads == 0, "Owner ABA read another owner's archive.");
                    else
                        Require(recovered is { Receipt: not null, Blockers.Count: 0 } && probe.FinalLoads == (scenario == "lost-return" ? 3 : 1)
                            && runtime.Coordinator.IsSr6FinalizationCareerCurrent(recovered.Receipt)
                            && recovered.Receipt == stored.Document.AuxiliaryState.Sr6CreationFinalizationArchive!.Receipt
                            && probe.FinalConfirms == 1, "Interrupted completion did not resolve by exact archive readback.");
                }
                ui.AssertHealthy();
                Console.WriteLine("PASS SR6 finalization " + scenario);
            }

            // Start at the ordinary Runner page, finish via its draft summary, then restart
            // all presenters/services and open the saved Career runner from Runners.
            string directory = Directory.CreateTempSubdirectory("chummer-sr6-handoff-").FullName;
            var previousApplication = Application.Current;
            using var handoffAccount = new ActualAccountFixture();
            await handoffAccount.Owner.InitializeAsync();
            try
            {
                CharacterWorkspaceId id;
                Sr6CreationFinalizationReceipt receipt;
                string document;
                await using (var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                    productionCreationOverview: true, retainedStateDirectory: directory, sr6Decorator: actual => new Sr6Probe(actual, ui),
                    linkedOwners: handoffAccount.Owner, accountService: handoffAccount.Account))
                {
                    var state = await FinalizableDraft(runtime, "Priority");
                    id = state.Binding.WorkspaceId;
                    var root = new BuildPage(runtime.Coordinator);
                    var rootScroll = (IScrollViewController)(ScrollView)root.Content!;
                    rootScroll.ScrollToRequested += (_, _) => rootScroll.SendScrollFinished();
                    var navigation = new NavigationPage(root);
                    var window = new Window(navigation);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(30));
                    async Task Click(Page page, string key)
                    {
                        var button = IssuedElements(page).OfType<Button>().Single(item => item.AutomationId == key);
                        Require(button.IsEnabled, "Normal SR6 route unavailable: " + key);
                        await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()).WaitAsync(TimeSpan.FromSeconds(30));
                    }
                    await Click(root, "sr6-foundation-open");
                    IssuedPageLifecycle(root, "OnDisappearing");
                    var foundation = (Sr6CreationFoundationPage)navigation.Navigation.NavigationStack.Last();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(foundation, "OnAppearing"));
                    await Click(foundation, "sr6-foundation-draft-summary");
                    IssuedPageLifecycle(foundation, "OnDisappearing");
                    var summary = (Sr6CreationFoundationPage)navigation.Navigation.NavigationStack.Last();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(summary, "OnAppearing"));
                    await Click(summary, "sr6-draft-review-finalization");
                    IssuedPageLifecycle(summary, "OnDisappearing");
                    var finish = (Sr6CreationFinalizationPage)navigation.Navigation.NavigationStack.Last();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(finish, "OnAppearing"));
                    IssuedElements(finish).OfType<CheckBox>().Single(item => item.AutomationId == "sr6-finalization-accept-loss").IsChecked = true;
                    await Click(finish, "sr6-finalization-confirm");
                    await Click(finish, "sr6-finalization-done");
                    IssuedPageLifecycle(finish, "OnDisappearing");
                    Require(navigation.Navigation.NavigationStack.Count == 1, "Finish did not return to the ordinary Runner page.");
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing"));
                    Require(root.Title == PhoneStrings.Get("RunnerSheet", "Sheet") && !runtime.Coordinator.CanOpenSr6Foundation()
                        && !IssuedElements(root).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-open"),
                        "Finished runner returned to the Creation route.");
                    var stored = new FileWorkspaceStore(directory).Get(id).Value!;
                    receipt = stored.Document.AuxiliaryState.Sr6CreationFinalizationArchive!.Receipt;
                    document = stored.Document.Content;
                    IssuedPageLifecycle(root, "OnDisappearing");
                }
                Sr6Probe? coldProbe = null;
                using var restarted = handoffAccount.Restart();
                await using (var cold = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                    productionCreationOverview: true, retainedStateDirectory: directory, sr6Decorator: actual => coldProbe = new(actual, ui),
                    linkedOwners: restarted.Owner, accountService: restarted.Account))
                {
                    var app = new ReviewRouteApplication();
                    Application.Current = app;
                    var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
                    var home = new RunnersPage(cold.Coordinator, "//sr6-handoff-runner");
                    var runner = new BuildPage(cold.Coordinator);
                    var runnerScroll = (IScrollViewController)(ScrollView)runner.Content!;
                    runnerScroll.ScrollToRequested += (_, _) => runnerScroll.SendScrollFinished();
                    var shell = new Shell();
                    shell.Items.Add(new ShellContent { Route = "sr6-handoff-home", Content = home });
                    shell.Items.Add(new ShellContent { Route = "sr6-handoff-runner", Content = runner });
                    window.Page = shell;
                    await ui.DrainDispatchedAsyncVoidAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(home, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(30));
                    await AccountStartupTask(cold.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    var open = IssuedElements(home).OfType<Button>().Single(item => item.AutomationId == "home-open-current-runner");
                    await ui.BeginAsyncVoid(() => ((IButtonController)open).SendClicked());
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(runner, "OnAppearing"));
                    var display = cold.Coordinator.State;
                    var stored = new FileWorkspaceStore(directory).Get(id).Value!;
                    Require(ReferenceEquals(shell.CurrentPage, runner) && display.WorkspaceId == id && display.Profile is { Created: true, BuildMethod: "Priority" }
                        && display.Rules?.GameEdition == "SR6" && display.DisplayOwnerContext == display.Session.OwnerContext
                        && display.DisplayOwnerContext!.Value.Owner == OwnerScope.LocalSingleUser
                        && display.ContentRevision == receipt.ContentRevision && display.SavedRevision == receipt.SavedRevision
                        && !cold.Coordinator.CanOpenSr6Foundation() && coldProbe!.FinalConfirms == 0
                        && stored.Document.Content == document && stored.Document.AuxiliaryState.Sr6CreationFinalizationArchive!.Receipt == receipt,
                        "Ordinary cold reopening changed the finalized runner, edition, owner, choices or receipt.");
                    IssuedPageLifecycle(runner, "OnDisappearing");
                }
                ui.AssertHealthy();
                Console.WriteLine("PASS SR6 Priority ordinary finalization and cold Runners reopening");
            }
            finally { Application.Current = previousApplication; Directory.Delete(directory, recursive: true); }

            if (finalizationOnly) return;

            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                    var languageId = Guid.NewGuid();
                    var selection = new Sr6CreationFoundationSelection("human", "mundane",
                        method == "PointBuy" ? [] : [new("heritage", "D"), new("talent", "E"),
                            new("attributes", "A"), new("skills", "B"), new("resources", "C")])
                    {
                        PointBuy = method == "PointBuy" ? new(0, 0, 0, 0) : null,
                        Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute => new Sr6CreationAttributeSpend(attribute, attribute == "Body" ? 1 : 0, 0)).ToArray()),
                        Skills = new([new("Athletics", 1, ["Climbing"])]),
                        Knowledge = new("English", [], [new(languageId, "German", "basic")]),
                        Karma = new([new("Body", 1)], [new("Athletics", 1), new("ExoticWeapons", 1, "Whip")], 5)
                        {
                            Specializations = [new("ExoticWeapons", "Laser")],
                            Knowledge = new([], [new(languageId, "German", "expert")])
                        },
                        Gear = new([new(Guid.NewGuid(), "lined-coat", 2)])
                    };
                    var seed = (await runtime.Coordinator.PreviewSr6FoundationAsync(initial, selection)).Value!;
                    await runtime.Coordinator.ConfirmSr6FoundationAsync(seed, true);
                    string prior = Sr6CreationFoundationIntegrity.Digest(new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!
                        .Document.AuxiliaryState.Sr6CreationFoundationDecisions![0]);
                    var page = new Sr6CreationFoundationPage(runtime.Coordinator, lifestyleMode: true);
                    var navigation = new NavigationPage(page);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>().Single(item => item.AutomationId == key);
                    Task Click(string key) => ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                    Require(page.Title == Sr6CreationCopy.Text("LifestyleTitle") && page.AutomationId == "sr6-lifestyle-page",
                        "Lifestyle page localization missing.");
                    Require(Element<Picker>("sr6-lifestyle-choice").SelectedIndex == -1, "Lifestyle silently defaulted to a choice.");
                    await Click("sr6-foundation-preview");
                    Require(Element<Label>("sr6-foundation-status").Text == Sr6CreationCopy.Text("LifestyleInvalid"), "Missing lifestyle was accepted.");
                    Element<Picker>("sr6-lifestyle-choice").SelectedIndex = 2;
                    await Click("sr6-foundation-preview");
                    var oldConfirm = Element<Button>("sr6-foundation-confirm");
                    Element<Entry>("sr6-lifestyle-months").Text = "2";
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe!.Confirms == 1, "Lifestyle months reused an old confirmation.");
                    foreach (string invalid in new[] { "0", "-1", "1.5", "9999999999999999", "" })
                    {
                        Element<Entry>("sr6-lifestyle-months").Text = invalid;
                        await Click("sr6-foundation-preview");
                        Require(!IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm")
                            && Element<Label>("sr6-foundation-status").Text == Sr6CreationCopy.Text("LifestyleInvalid"),
                            "Invalid months lost domain error: " + invalid);
                    }
                    Element<Entry>("sr6-lifestyle-months").Text = "10000";
                    await Click("sr6-foundation-preview");
                    Require(Element<Label>("sr6-foundation-status").Text == Sr6CreationCopy.Text("LifestyleBudgetExceeded")
                        && probe.Confirms == 1, "Lifestyle overbudget was accepted.");
                    Element<Entry>("sr6-lifestyle-months").Text = "2";
                    await Click("sr6-foundation-preview");
                    await Click("sr6-foundation-confirm");
                    var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var quote = stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(stored.SavedRevision == 3 && quote.Lifestyle!.LifestyleSpentNuyen == 4000m
                        && quote.Lifestyle.GearSpentNuyen == 1800m
                        && quote.Lifestyle.RemainingNuyen == seed.Karma!.ResourcesNuyen - 5800m
                        && probe.Confirms == 2, "Lifestyle lost shared cash or saved twice.");
                    Require(Sr6CreationFoundationIntegrity.Digest(stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions![0]) == prior,
                        "Lifestyle rewrote earlier decision bytes.");
                    Require(IssuedElements(page).OfType<Label>().Any(item => item.Text == Sr6CreationCopy.LifestyleBudget(quote.Lifestyle!)),
                        "Saved lifestyle and starting cash projection missing.");
                    await Click("sr6-foundation-preview");
                    oldConfirm = Element<Button>("sr6-foundation-confirm");
                    Element<Picker>("sr6-lifestyle-choice").SelectedIndex = 1;
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe.Confirms == 2, "Changed lifestyle reused old review.");
                    var departedMonths = Element<Entry>("sr6-lifestyle-months");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    departedMonths.Text = "20";
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator, lifestyleMode: true);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Entry>().Single(item => item.AutomationId == "sr6-lifestyle-months").Text == "2"
                        && IssuedElements(reopened).OfType<Picker>().Single(item => item.AutomationId == "sr6-lifestyle-choice").SelectedIndex == 2,
                        "Lifestyle reopening accepted unconfirmed/departed edits.");
                    Require(!IssuedElements(reopened).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm")
                        && probe.Confirms == 2, "Lifestyle reopened with a historical confirmation.");
                    IssuedPageLifecycle(reopened, "OnDisappearing");
                    var gearPage = new Sr6CreationFoundationPage(runtime.Coordinator, gearMode: true);
                    await navigation.PushAsync(gearPage, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(gearPage, "OnAppearing"));
                    Require(IssuedElements(gearPage).OfType<Label>().Any(item => item.Text == Sr6CreationCopy.LifestyleBudget(quote.Lifestyle!))
                        && !IssuedElements(gearPage).OfType<Label>().Any(item => item.Text == Sr6CreationCopy.GearBudget(quote.Gear!)),
                        "Equipment page showed cash that was already prepaid for lifestyle.");
                    IssuedPageLifecycle(gearPage, "OnDisappearing");
                    var foundationPage = new Sr6CreationFoundationPage(runtime.Coordinator);
                    await navigation.PushAsync(foundationPage, false);
                    using var foundationAlerts = new IssuedPageAlerts(foundationPage, window);
                    await foundationAlerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(foundationPage, "OnAppearing"));
                    var summaryButton = IssuedElements(foundationPage).OfType<Button>().Single(item => item.AutomationId == "sr6-foundation-draft-summary");
                    Require(summaryButton.IsEnabled, "Saved draft did not offer its summary.");
                    await ui.BeginAsyncVoid(() => ((IButtonController)summaryButton).SendClicked());
                    IssuedPageLifecycle(foundationPage, "OnDisappearing");
                    var summaryPage = (Sr6CreationFoundationPage)navigation.Navigation.NavigationStack.Last();
                    Require(summaryPage.AutomationId == "sr6-draft-summary-page" && summaryPage.Title == Sr6CreationCopy.Text("DraftTitle"),
                        "Summary navigation or localization missing.");
                    using var summaryAlerts = new IssuedPageAlerts(summaryPage, window);
                    await summaryAlerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(summaryPage, "OnAppearing"));
                    T Summary<T>(string key) where T : Element => IssuedElements(summaryPage).OfType<T>().Single(item => item.AutomationId == key);
                    var storedSummary = Chummer.Rulesets.Sr6.Sr6CreationFoundationRules.Load(stored).Value!.DraftSummary!;
                    Require(Summary<Label>("sr6-draft-balances").Text == Sr6CreationCopy.DraftBalances(storedSummary.Balances!)
                        && Summary<Label>("sr6-draft-status-qualities").Text == Sr6CreationCopy.Text("DraftStatus.none-selected")
                        && Summary<Label>("sr6-draft-status-attributes").Text == Sr6CreationCopy.Text("DraftStatus.unspent")
                        && Summary<Label>("sr6-draft-status-lifestyle").Text == Sr6CreationCopy.Text("DraftStatus.saved"),
                        "Summary confused missing, saved or unspent state.");
                    Require(Summary<Label>("sr6-draft-finalization-help").Text == Sr6CreationCopy.Text("FinishHelp")
                        && !IssuedElements(summaryPage).OfType<Button>().Any(item => item.AutomationId is "sr6-foundation-confirm" or "sr6-foundation-preview"),
                        "Summary offered a write or claimed finalization.");
                    var naturalToggle = Summary<Button>("sr6-draft-natural-toggle");
                    var naturalDetails = Summary<VerticalStackLayout>("sr6-draft-natural-values");
                    Require(!naturalDetails.IsVisible, "Natural values overwhelmed the collapsed overview.");
                    ((IButtonController)naturalToggle).SendClicked();
                    var natural = storedSummary.NaturalValues!;
                    Require(naturalDetails.IsVisible && naturalToggle.Text == Sr6CreationCopy.Text("NaturalHide"),
                        "Combined character values did not expand in the selected locale.");
                    Require(natural.Attributes!.Single(row => row.AttributeId == "Body").Rating == 3
                        && Summary<Label>("sr6-draft-natural-attribute-Body").Text == Sr6CreationCopy.NaturalAttribute(natural.Attributes!.Single(row => row.AttributeId == "Body")),
                        "Combined Body lost pool or Karma increase.");
                    Require(natural.Skills!.Single(row => row.SkillId == "Athletics").Rating == 2
                        && Summary<Label>("sr6-draft-natural-skill-Athletics").Text == Sr6CreationCopy.NaturalSkill(natural.Skills!.Single(row => row.SkillId == "Athletics"))
                        && Summary<Label>("sr6-draft-natural-skill-ExoticWeapons").Text == Sr6CreationCopy.NaturalSkill(natural.Skills!.Single(row => row.SkillId == "ExoticWeapons")),
                        "Combined skill ratings or weapon permissions were lost.");
                    Require(natural.Knowledge!.Languages.Count == 1 && natural.Knowledge.Languages[0].Level == "expert"
                        && Summary<Label>("sr6-draft-natural-language-" + languageId.ToString("N")).Text == Sr6CreationCopy.NaturalLanguage(natural.Knowledge.Languages[0]),
                        "Language upgrade was duplicated or lost.");
                    Require(!IssuedElements(summaryPage).OfType<Label>().Any(item => item.AutomationId == "sr6-draft-natural-skill-Sorcery"),
                        "Mundane runner displayed unavailable magic as a usable skill.");
                    ((IButtonController)naturalToggle).SendClicked();
                    Require(!naturalDetails.IsVisible && naturalToggle.Text == Sr6CreationCopy.Text("NaturalTitle"), "Natural values did not collapse.");
                    var passiveToggle = Summary<Button>("sr6-draft-passive-toggle");
                    var passiveDetails = Summary<VerticalStackLayout>("sr6-draft-passive-values");
                    Require(!passiveDetails.IsVisible, "Passive review must start collapsed.");
                    ((IButtonController)passiveToggle).SendClicked();
                    var passive = storedSummary.PassiveValues!;
                    Require(passiveDetails.IsVisible && passiveToggle.Text == Sr6CreationCopy.Text("PassiveHide"), "Passive values did not expand.");
                    Require(passive.Derived.Single(row => row.Id == "physical-monitor").Value == 10
                        && passive.Derived.Single(row => row.Id == "unarmored-defense-rating").Value == 3,
                        "Passive values lost saved Karma or automatically equipped the gear basket.");
                    foreach (var stat in passive.Derived)
                        Require(Summary<Label>("sr6-draft-passive-stat-" + stat.Id).Text == Sr6CreationCopy.PassiveDerived(stat),
                            "Passive calculation was not rendered in the selected locale.");
                    ((IButtonController)passiveToggle).SendClicked();
                    Require(!passiveDetails.IsVisible, "Passive values did not collapse.");
                    var equipmentToggle = Summary<Button>("sr6-draft-equipment-toggle");
                    var equipmentDetails = Summary<VerticalStackLayout>("sr6-draft-equipment-values");
                    Require(!equipmentDetails.IsVisible, "Equipment details must start collapsed.");
                    ((IButtonController)equipmentToggle).SendClicked();
                    Require(equipmentDetails.IsVisible && equipmentToggle.Text == Sr6CreationCopy.Text("EquipmentHide"), "Equipment did not expand.");
                    foreach (var item in storedSummary.Equipment)
                        Require(Summary<Label>("sr6-draft-equipment-" + item.ItemId.ToString("N")).Text == Sr6CreationCopy.Equipment(item),
                            "Saved equipment values were not displayed in the selected locale.");
                    ((IButtonController)equipmentToggle).SendClicked();
                    var openLifestyle = Summary<Button>("sr6-draft-open-lifestyle");
                    await ui.BeginAsyncVoid(() => ((IButtonController)openLifestyle).SendClicked());
                    Require(navigation.Navigation.NavigationStack.Last().AutomationId == "sr6-lifestyle-page", "Summary did not reopen the exact typed wizard.");
                    IssuedPageLifecycle(summaryPage, "OnDisappearing");
                    int depth = navigation.Navigation.NavigationStack.Count;
                    openLifestyle.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)openLifestyle).SendClicked());
                    ((IButtonController)naturalToggle).SendClicked();
                    Require(!naturalDetails.IsVisible, "Departed summary expanded stale character values.");
                    ((IButtonController)passiveToggle).SendClicked();
                    Require(!passiveDetails.IsVisible, "Departed summary expanded stale passive values.");
                    ((IButtonController)equipmentToggle).SendClicked();
                    Require(!equipmentDetails.IsVisible, "Departed summary expanded stale equipment values.");
                    Require(navigation.Navigation.NavigationStack.Count == depth && probe.Confirms == 2,
                        "Departed summary navigation was replayed or saved.");
                    Require(Sr6CreationFoundationIntegrity.Digest(stored) == Sr6CreationFoundationIntegrity.Digest(
                        new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!), "Viewing the summary altered saved state.");
                    Require(foundationAlerts.Titles.Count == 0 && summaryAlerts.Titles.Count == 0,
                        "Draft summary navigation raised a product error dialog.");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 lifestyle phone " + method + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                    var selection = new Sr6CreationFoundationSelection("troll", "mundane",
                        method == "PointBuy" ? [] : [new("heritage", "D"), new("talent", "E"),
                            new("attributes", "A"), new("skills", "B"), new("resources", "C")])
                    {
                        PointBuy = method == "PointBuy" ? new(0, 0, 0, 0) : null,
                        Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute => new Sr6CreationAttributeSpend(attribute, 0, 0)).ToArray()),
                        Skills = new([]), Karma = new([], [], 5)
                    };
                    var seedResult = await runtime.Coordinator.PreviewSr6FoundationAsync(initial, selection);
                    Require(seedResult.Value is not null, "Gear seed rejected: " + string.Join(",", seedResult.Blockers));
                    var seed = seedResult.Value!;
                    await runtime.Coordinator.ConfirmSr6FoundationAsync(seed, true);
                    var page = new Sr6CreationFoundationPage(runtime.Coordinator, gearMode: true);
                    var navigation = new NavigationPage(page);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>().Single(item => item.AutomationId == key);
                    Task Click(string key) => ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                    void Choose(string catalogId)
                    {
                        Element<Entry>("sr6-gear-search").Text = catalogId;
                        Require(Element<Picker>("sr6-gear-catalog").Items.Count == 1, "Gear filter lost exact identity.");
                        Element<Picker>("sr6-gear-catalog").SelectedIndex = 0;
                    }
                    void Add(string catalogId, string quantity)
                    {
                        Choose(catalogId);
                        Element<Entry>("sr6-gear-new-quantity").Text = quantity;
                        ((IButtonController)Element<Button>("sr6-gear-add")).SendClicked();
                    }
                    Require(page.Title == Sr6CreationCopy.Text("GearTitle") && page.AutomationId == "sr6-gear-page", "Gear page localization missing.");
                    Choose("ares-red-dog");
                    Require(!Element<Button>("sr6-gear-add").IsEnabled
                        && Element<Label>("sr6-gear-details").Text.Contains(Sr6CreationCopy.Text("GearAvailabilityExceeded"), StringComparison.Ordinal),
                        "Unavailable gear lost its Core blocker.");
                    Add("lined-coat", "2");
                    await Click("sr6-foundation-preview");
                    var oldConfirm = Element<Button>("sr6-foundation-confirm");
                    Add("credstick-standard", "2");
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe!.Confirms == 1, "Basket add reused an obsolete quote.");
                    await Click("sr6-foundation-preview");
                    await Click("sr6-foundation-confirm");
                    var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var quote = stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(stored.ContentRevision == 3 && stored.SavedRevision == 3 && quote.Gear!.SpentNuyen == 1991m && probe.Confirms == 2,
                        "Native basket lost exact Core decimal price or duplicated save.");
                    Require(quote.Karma!.KarmaSpent == seed.Karma!.KarmaSpent && quote.PointBuy?.PointsSpent == seed.PointBuy?.PointsSpent,
                        "Basket changed Karma or character-point pools.");
                    Require(IssuedElements(page).OfType<Label>().Any(item => item.Text == Sr6CreationCopy.GearBudget(quote.Gear!)), "Saved purchase budget missing.");
                    string coat = quote.Gear!.Items.Single(item => item.Choice.CatalogId == "lined-coat").Choice.Id.ToString("N");
                    string stick = quote.Gear.Items.Single(item => item.Choice.CatalogId == "credstick-standard").Choice.Id.ToString("N");
                    foreach (string invalid in new[] { "0", "1000", "9999999999999999", "1.5", "-1", "" })
                    {
                        Element<Entry>("sr6-gear-quantity-" + coat).Text = invalid;
                        await Click("sr6-foundation-preview");
                        Require(!IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm")
                            && Element<Label>("sr6-foundation-status").Text == Sr6CreationCopy.Text("GearInvalid") && probe.Confirms == 2,
                            "Malformed quantity was not rejected with its gear-specific error: " + invalid + " / " + Element<Label>("sr6-foundation-status").Text);
                    }
                    Element<Entry>("sr6-gear-quantity-" + coat).Text = "2";
                    await Click("sr6-foundation-preview");
                    oldConfirm = Element<Button>("sr6-foundation-confirm");
                    Element<Entry>("sr6-gear-quantity-" + coat).Text = "3";
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe.Confirms == 2, "Quantity edit reused old confirmation.");
                    ((IButtonController)Element<Button>("sr6-gear-remove-" + stick)).SendClicked();
                    await Click("sr6-foundation-preview");
                    await Click("sr6-foundation-confirm");
                    stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    quote = stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(stored.SavedRevision == 4 && quote.Gear!.Items.Single().Choice.Id.ToString("N") == coat
                        && quote.Gear.Items.Single().Choice.Quantity == 3 && quote.Gear.SpentNuyen == 2970m, "Basket edit/remove lost identity or quantity.");
                    var departedQuantity = Element<Entry>("sr6-gear-quantity-" + coat);
                    var departedRemove = Element<Button>("sr6-gear-remove-" + coat);
                    IssuedPageLifecycle(page, "OnDisappearing");
                    departedQuantity.Text = "20"; departedRemove.IsEnabled = true; ((IButtonController)departedRemove).SendClicked();
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator, gearMode: true);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Entry>().Single(item => item.AutomationId == "sr6-gear-quantity-" + coat).Text == "3",
                        "Saved basket did not reopen unchanged.");
                    Require(!IssuedElements(reopened).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm") && probe.Confirms == 3,
                        "Reopened basket exposed historical confirmation.");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 gear phone " + method + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (string scenario in new[] { "commit", "owner-aba-load", "owner-aba-preview", "owner-aba-confirm",
                         "departed-preview", "cancel-after-commit", "lost-return", "forged-review" })
            {
                var owners = new ControlledLinkedOwner();
                Sr6Probe? probe = null;
                await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                    productionCreationOverview: true, linkedOwners: owners, sr6Decorator: actual => probe = new(actual, ui));
                await Bootstrap(runtime, "Priority");
                var id = runtime.Coordinator.State.WorkspaceId!.Value;
                void Aba() { owners.Set(ContactsOwnerB); owners.Set(OwnerScope.LocalSingleUser); }
                if (scenario == "owner-aba-load") probe!.AfterLoad = Aba;
                var loaded = await runtime.Coordinator.LoadSr6FoundationAsync();
                if (scenario == "owner-aba-load")
                {
                    Require(loaded.Value is null && probe!.Confirms == 0, "An expired load issued an SR6 editor.");
                    Console.WriteLine("PASS SR6 " + scenario); continue;
                }
                Require(loaded.Value is not null, "SR6 foundation did not load: " + string.Join(",", loaded.Blockers));
                var state = loaded.Value!;
                bool currentPage = true;
                if (scenario == "owner-aba-preview") probe!.AfterPreview = Aba;
                if (scenario == "departed-preview") probe!.AfterPreview = () => currentPage = false;
                var selection = new Sr6CreationFoundationSelection("human", "mundane", [
                    new("heritage", "D"), new("talent", "E"), new("attributes", "A"), new("skills", "B"), new("resources", "C")]);
                var preview = await runtime.Coordinator.PreviewSr6FoundationAsync(state, selection, isCurrentPage: () => currentPage);
                if (scenario is "owner-aba-preview" or "departed-preview")
                {
                    Require(preview.Value is null && probe!.Confirms == 0, "Departed/foreign preview was admitted.");
                    Console.WriteLine("PASS SR6 " + scenario); continue;
                }
                Require(preview.Value is not null, "SR6 valid preview missing.");
                var quote = preview.Value!;
                if (scenario == "owner-aba-confirm") Aba();
                if (scenario == "forged-review") quote = quote with { };
                using var cancellation = new CancellationTokenSource();
                if (scenario == "cancel-after-commit") probe!.AfterConfirm = cancellation.Cancel;
                if (scenario == "lost-return") probe!.AfterConfirm = () => throw new IOException("Lost committed result");
                var result = await runtime.Coordinator.ConfirmSr6FoundationAsync(quote, true, cancellation.Token);
                var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                if (scenario is "owner-aba-confirm" or "forged-review")
                    Require(result.Commit is null && probe!.Confirms == 0 && stored.ContentRevision == 1, "Obsolete/unissued quote wrote SR6 state.");
                else
                {
                    Require(probe!.Confirms == 1 && stored.ContentRevision == 2 && stored.SavedRevision == 2
                        && stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions?.Count == 1, "SR6 save was lost or repeated.");
                    if (scenario == "commit") Require(result.Commit is not null && result.State is not null, "Saved SR6 state was not refreshed.");
                    if (scenario == "cancel-after-commit") Require(result.Commit is not null && result.State is null, "Post-commit cancellation lost the acknowledged save.");
                    if (scenario == "lost-return") Require(result.Commit is null && result.Blockers.Contains(RunnerSessionCoordinator.Sr6OutcomeUnknown), "Unknown return was represented as success.");
                    await runtime.Coordinator.ConfirmSr6FoundationAsync(preview.Value!, true);
                    Require(probe.Confirms == 1, "A repeated tap redispatched the mutation.");
                }
                ui.AssertHealthy();
                Console.WriteLine("PASS SR6 " + scenario);
            }

            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    var page = new Sr6CreationFoundationPage(runtime.Coordinator);
                    var navigation = new NavigationPage(new ContentPage());
                    await navigation.PushAsync(page, false);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    Require(page.Title == Sr6CreationCopy.Text("Title") && page.Title != "Title", "Localized SR6 title missing.");
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>().Single(item => item.AutomationId == "sr6-foundation-" + key);
                    void Pick(string key, int index) => Element<Picker>(key).SelectedIndex = index;
                    Task Click(string key) => ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                    if (method == "PointBuy")
                    {
                        Require(!IssuedElements(page).OfType<Picker>().Any(item => item.AutomationId?.StartsWith("sr6-foundation-rank-", StringComparison.Ordinal) == true),
                            "Point Buy was routed into priority inputs.");
                        await Click("preview");
                        Require(!IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm")
                            && Element<Label>("status").Text == Sr6CreationCopy.Text("PointBuyInvalid"),
                            "Incomplete Point Buy choices requested nonexistent priority ranks.");
                        Pick("point-buy-attributes", 20); Pick("point-buy-skills", 20);
                        Pick("point-buy-adjustment", 12); Pick("point-buy-resources", 30);
                        Pick("metatype", 0); Pick("talent", 0);
                        await Click("preview");
                        Require(!IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm")
                            && Element<Label>("status").Text == Sr6CreationCopy.Text("PointBuyOverspend"), "Point Buy CP overspend admitted.");
                        Pick("point-buy-skills", 16); Pick("point-buy-adjustment", 6); Pick("point-buy-resources", 12);
                        Pick("point-buy-attributes", 16); // Editing first field last must retain all other pools.
                    }
                    else
                    {
                        Pick("rank-heritage", 3); Pick("rank-talent", 4); Pick("rank-attributes", method == "Priority" ? 0 : 1);
                        Pick("rank-skills", 1); Pick("rank-resources", method == "Priority" ? 2 : 1);
                    }
                    Pick("metatype", 0); Pick("talent", 0);
                    await Click("preview");
                    var staleConfirm = Element<Button>("confirm");
                    var oldPicker = Element<Picker>("metatype");
                    Pick("metatype", 1);
                    staleConfirm.IsEnabled = true; // Simulate an already queued stale native callback.
                    await ui.BeginAsyncVoid(() => ((IButtonController)staleConfirm).SendClicked());
                    Require(probe!.Confirms == 0, "Changed SR6 selection retained an old Confirm callback.");
                    await Click("preview");
                    await Click("confirm");
                    Require(probe.Confirms == 1, "Native SR6 page did not save once.");
                    var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    Require(saved.ContentRevision == 2 && saved.SavedRevision == 2
                        && saved.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Single().Command.Selection.MetatypeId == "elf",
                        "Native SR6 page saved the wrong choice.");
                    if (method == "PointBuy")
                    {
                        var purchased = saved.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Single().Preview;
                        Require(purchased.PointBuy is { PointsSpent: 100, PointsRemaining: 0 }
                            && purchased.Budget == new Sr6CreationPriorityBudget(20, 28, 180000, 7, null),
                            "Point Buy lost independently selected pools or invented a priority rank.");
                    }
                    IssuedPageLifecycle(page, "OnDisappearing");
                    oldPicker.SelectedIndex = 4;
                    await ui.BeginAsyncVoid(() => ((IButtonController)staleConfirm).SendClicked());
                    Require(probe.Confirms == 1, "Departed controls dispatched an SR6 mutation.");
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Picker>().Single(item => item.AutomationId == "sr6-foundation-metatype").SelectedIndex == 1,
                        "Reopened native SR6 page lost its saved metatype.");
                    Require(!IssuedElements(reopened).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm"),
                        "Historical saved preview became current confirmation authority.");
                    Require(!IssuedElements(reopened).OfType<Button>().Single(item => item.AutomationId == "sr6-foundation-knowledge").IsEnabled,
                        "Knowledge allocation opened before attributes established its pool.");
                    Require(!IssuedElements(reopened).OfType<Button>().Single(item => item.AutomationId == "sr6-foundation-talent-budget").IsEnabled,
                        "Talent allocation opened before attributes established its limits.");
                    IssuedPageLifecycle(reopened, "OnDisappearing");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 phone " + method + " " + language);

                    var attributesPage = new Sr6CreationFoundationPage(runtime.Coordinator, attributesMode: true);
                    await navigation.PushAsync(attributesPage, false);
                    using var attributeAlerts = new IssuedPageAlerts(attributesPage, window);
                    await attributeAlerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(attributesPage, "OnAppearing"));
                    T AttributeElement<T>(string key) where T : Element => IssuedElements(attributesPage).OfType<T>()
                        .Single(item => item.AutomationId == "sr6-foundation-" + key);
                    Task AttributeClick(string key) => ui.BeginAsyncVoid(() => ((IButtonController)AttributeElement<Button>(key)).SendClicked());
                    Require(attributesPage.Title == Sr6CreationCopy.Text("AttributeTitle"), "Attribute title localization missing.");
                    Require(!IssuedElements(attributesPage).OfType<Picker>().Any(item => item.AutomationId == "sr6-foundation-normal-Edge"
                        || item.AutomationId == "sr6-foundation-adjustment-Body"), "Unavailable point kind appeared.");
                    AttributeElement<Picker>("normal-Body").SelectedIndex = 2;
                    AttributeElement<Picker>("normal-Logic").SelectedIndex = 2;
                    AttributeElement<Picker>("adjustment-Charisma").SelectedIndex = 1;
                    AttributeElement<Picker>("adjustment-Edge").SelectedIndex = 3;
                    await AttributeClick("preview");
                    var staleAttributeConfirm = AttributeElement<Button>("confirm");
                    AttributeElement<Picker>("normal-Body").SelectedIndex = 3;
                    staleAttributeConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)staleAttributeConfirm).SendClicked());
                    Require(probe.Confirms == 1, "Changed attribute input admitted its stale review.");
                    await AttributeClick("preview");
                    await AttributeClick("confirm");
                    Require(probe.Confirms == 2, "Attribute allocation did not save exactly once.");
                    var allocated = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    Require(allocated.ContentRevision == 3 && allocated.SavedRevision == 3
                        && allocated.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview.Attributes!.Values
                            .Single(item => item.AttributeId == "Body").Value == 4, "Wrong persisted attribute allocation.");
                    IssuedPageLifecycle(attributesPage, "OnDisappearing");
                    await runtime.Presenter.LoadAsync(id, default);
                    var attributeReopen = new Sr6CreationFoundationPage(runtime.Coordinator, attributesMode: true);
                    await navigation.PushAsync(attributeReopen, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(attributeReopen, "OnAppearing"));
                    Require(IssuedElements(attributeReopen).OfType<Picker>().Single(item => item.AutomationId == "sr6-foundation-normal-Body").SelectedIndex == 3,
                        "Saved attribute selection was not restored.");
                    Require(!IssuedElements(attributeReopen).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm"),
                        "Saved attribute preview became current confirmation authority.");
                    IssuedPageLifecycle(attributeReopen, "OnDisappearing");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 attribute phone " + method + " " + language);

                    var skillsPage = new Sr6CreationFoundationPage(runtime.Coordinator, skillsMode: true);
                    await navigation.PushAsync(skillsPage, false);
                    using var skillAlerts = new IssuedPageAlerts(skillsPage, window);
                    await skillAlerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(skillsPage, "OnAppearing"));
                    T SkillElement<T>(string key) where T : Element => IssuedElements(skillsPage).OfType<T>()
                        .Single(item => item.AutomationId == "sr6-foundation-" + key);
                    Task SkillClick(string key) => ui.BeginAsyncVoid(() => ((IButtonController)SkillElement<Button>(key)).SendClicked());
                    Require(skillsPage.Title == Sr6CreationCopy.Text("SkillTitle") && skillsPage.Title != "SkillTitle", "Skill title localization missing.");
                    Require(!IssuedElements(skillsPage).OfType<Picker>().Any(item => item.AutomationId is
                        "sr6-foundation-skill-Sorcery" or "sr6-foundation-skill-Tasking" or "sr6-foundation-skill-Astral"),
                        "Mundane draft exposed unavailable skill controls.");
                    SkillElement<Picker>("skill-Firearms").SelectedIndex = 4;
                    SkillElement<Entry>("specialization-Firearms").Text = "Pistols";
                    SkillElement<Picker>("skill-ExoticWeapons").SelectedIndex = 2;
                    SkillElement<Entry>("specialization-ExoticWeapons").Text = "Whip; Net";
                    await SkillClick("preview");
                    var staleSkillConfirm = SkillElement<Button>("confirm");
                    SkillElement<Picker>("skill-Firearms").SelectedIndex = 5;
                    staleSkillConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)staleSkillConfirm).SendClicked());
                    Require(probe.Confirms == 2, "Changed skill selection admitted stale confirmation.");
                    await SkillClick("preview");
                    await SkillClick("confirm");
                    Require(probe.Confirms == 3, "Skills did not save exactly once.");
                    var skilled = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var last = skilled.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(skilled.ContentRevision == 4 && skilled.SavedRevision == 4 && last.Skills!.PointsSpent == 9,
                        "Wrong persisted skill allocation or specialization costs.");
                    Require(last.Attributes!.Values.Single(row => row.AttributeId == "Body").Value == 4, "Skill save lost attributes.");
                    IssuedPageLifecycle(skillsPage, "OnDisappearing");
                    SkillElement<Entry>("specialization-Firearms").Text = "Stale";
                    await runtime.Presenter.LoadAsync(id, default);
                    var skillReopen = new Sr6CreationFoundationPage(runtime.Coordinator, skillsMode: true);
                    await navigation.PushAsync(skillReopen, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(skillReopen, "OnAppearing"));
                    Require(IssuedElements(skillReopen).OfType<Picker>().Single(item => item.AutomationId == "sr6-foundation-skill-Firearms").SelectedIndex == 5,
                        "Reopened skill page lost rating.");
                    Require(IssuedElements(skillReopen).OfType<Entry>().Single(item => item.AutomationId == "sr6-foundation-specialization-Firearms").Text == "Pistols",
                        "Departed skill callback changed saved specialization.");
                    Require(!IssuedElements(skillReopen).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm"),
                        "Reopened skill page reused an old confirmation.");
                    IssuedPageLifecycle(skillReopen, "OnDisappearing");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 skill phone " + method + " " + language);

                    var knowledgePage = new Sr6CreationFoundationPage(runtime.Coordinator, knowledgeMode: true);
                    await navigation.PushAsync(knowledgePage, false);
                    using var knowledgeAlerts = new IssuedPageAlerts(knowledgePage, window);
                    await knowledgeAlerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(knowledgePage, "OnAppearing"));
                    T KnowledgeElement<T>(string key) where T : Element => IssuedElements(knowledgePage).OfType<T>()
                        .Single(item => item.AutomationId == "sr6-foundation-" + key);
                    T KnowledgeRow<T>(string prefix) where T : Element => IssuedElements(knowledgePage).OfType<T>()
                        .Single(item => item.AutomationId?.StartsWith("sr6-foundation-knowledge-" + prefix, StringComparison.Ordinal) == true);
                    Task KnowledgeClick(string key)
                    {
                        if (key is "preview" or "confirm")
                            return ui.BeginAsyncVoid(() => ((IButtonController)KnowledgeElement<Button>(key)).SendClicked());
                        ((IButtonController)KnowledgeElement<Button>(key)).SendClicked(); // Local row edit is synchronous, no Core call.
                        return Task.CompletedTask;
                    }
                    Require(knowledgePage.Title == Sr6CreationCopy.Text("KnowledgeTitle") && knowledgePage.Title != "KnowledgeTitle",
                        "Knowledge title localization missing.");
                    KnowledgeElement<Entry>("knowledge-native").Text = "German";
                    await KnowledgeClick("knowledge-add-topic");
                    var discardedEntry = KnowledgeRow<Entry>("topic-");
                    string discardedId = discardedEntry.AutomationId!["sr6-foundation-knowledge-topic-".Length..];
                    await KnowledgeClick("preview");
                    Require(!IssuedElements(knowledgePage).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm"),
                        "Blank topic was admitted for confirmation.");
                    await KnowledgeClick("knowledge-remove-topic-" + discardedId);
                    discardedEntry.Text = "Old row";
                    await KnowledgeClick("knowledge-add-topic");
                    var topicEntry = KnowledgeRow<Entry>("topic-");
                    string topicId = topicEntry.AutomationId!["sr6-foundation-knowledge-topic-".Length..];
                    topicEntry.Text = "Seattle gangs";
                    await KnowledgeClick("knowledge-add-language");
                    var languageEntry = KnowledgeRow<Entry>("language-");
                    string languageId = languageEntry.AutomationId!["sr6-foundation-knowledge-language-".Length..];
                    languageEntry.Text = "Sperethiel";
                    Require(KnowledgeRow<Picker>("level-").Items.Count == 3, "Additional native language level was exposed.");
                    await KnowledgeClick("preview");
                    var staleKnowledgeConfirm = KnowledgeElement<Button>("confirm");
                    KnowledgeElement<Entry>("knowledge-native").Text = "Deutsch";
                    staleKnowledgeConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)staleKnowledgeConfirm).SendClicked());
                    Require(probe.Confirms == 3, "Changed knowledge selection admitted stale confirmation.");
                    KnowledgeRow<Picker>("level-").SelectedIndex = 2; // Expert plus topic costs four, Logic is three.
                    await KnowledgeClick("preview");
                    Require(!IssuedElements(knowledgePage).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm")
                        && KnowledgeElement<Label>("status").Text == Sr6CreationCopy.Text("KnowledgeOverspend"),
                        "Knowledge overspend was not blocked with localized explanation.");
                    Require(new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!.ContentRevision == 4,
                        "An invalid knowledge draft wrote the workspace.");
                    KnowledgeRow<Picker>("level-").SelectedIndex = 1;
                    await KnowledgeClick("preview");
                    await KnowledgeClick("confirm");
                    Require(probe.Confirms == 4, "Knowledge allocation did not save exactly once.");
                    var knowledgeable = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var knowledgePreview = knowledgeable.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(knowledgeable.ContentRevision == 5 && knowledgeable.SavedRevision == 5
                        && knowledgePreview.Knowledge is { Logic: 3, PointsSpent: 3, PointsRemaining: 0, NativeLanguage: "Deutsch" },
                        "Knowledge allocation or its free native language was not persisted.");
                    Require(knowledgePreview.Skills!.PointsSpent == 9
                        && knowledgePreview.Attributes!.Values.Single(row => row.AttributeId == "Body").Value == 4,
                        "Knowledge allocation changed independent skill or attribute allocations.");
                    Require(knowledgePreview.Knowledge!.KnowledgeSkills.Single().Id.ToString("N") == topicId
                        && knowledgePreview.Knowledge.Languages.Single().Id.ToString("N") == languageId,
                        "Knowledge entry identities changed on save.");
                    var departedNative = KnowledgeElement<Entry>("knowledge-native");
                    IssuedPageLifecycle(knowledgePage, "OnDisappearing");
                    departedNative.Text = "Stale";
                    staleKnowledgeConfirm.IsEnabled = true; // Simulate queued callback after later edits disabled the detached control again.
                    await ui.BeginAsyncVoid(() => ((IButtonController)staleKnowledgeConfirm).SendClicked());
                    Require(probe.Confirms == 4, "Departed knowledge controls dispatched a write.");
                    await runtime.Presenter.LoadAsync(id, default);
                    var knowledgeReopen = new Sr6CreationFoundationPage(runtime.Coordinator, knowledgeMode: true);
                    await navigation.PushAsync(knowledgeReopen, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(knowledgeReopen, "OnAppearing"));
                    Require(IssuedElements(knowledgeReopen).OfType<Entry>().Single(item => item.AutomationId == "sr6-foundation-knowledge-native").Text == "Deutsch"
                        && IssuedElements(knowledgeReopen).OfType<Entry>().Single(item => item.AutomationId == "sr6-foundation-knowledge-topic-" + topicId).Text == "Seattle gangs"
                        && IssuedElements(knowledgeReopen).OfType<Picker>().Single(item => item.AutomationId == "sr6-foundation-knowledge-level-" + languageId).SelectedIndex == 1,
                        "Reopened knowledge page lost names, levels or stable IDs.");
                    Require(!IssuedElements(knowledgeReopen).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm"),
                        "Reopened knowledge page reused an old confirmation.");
                    IssuedPageLifecycle(knowledgeReopen, "OnDisappearing");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 knowledge phone " + method + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (string method in new[] { "Priority", "PointBuy" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    var loaded = await runtime.Coordinator.LoadSr6FoundationAsync();
                    var selection = new Sr6CreationFoundationSelection("human", "mystic-adept", method == "PointBuy" ? [] : [
                        new("heritage", "C"), new("talent", "A"), new("attributes", "B"), new("skills", "D"), new("resources", "E")])
                    {
                        PointBuy = method == "PointBuy" ? new(0, 0, 2, 0) : null,
                        Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute =>
                            new Sr6CreationAttributeSpend(attribute, 0, attribute == "Magic" ? 2 : 0)).ToArray())
                    };
                    var seed = await runtime.Coordinator.PreviewSr6FoundationAsync(loaded.Value!, selection);
                    Require(seed.Value is not null, "Talent seed preview missing: " + string.Join(",", seed.Blockers));
                    Require((await runtime.Coordinator.ConfirmSr6FoundationAsync(seed.Value!, true)).Commit is not null,
                        "Talent seed did not persist.");
                    var page = new Sr6CreationFoundationPage(runtime.Coordinator, talentMode: true);
                    var navigation = new NavigationPage(new ContentPage());
                    await navigation.PushAsync(page, false);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>()
                        .Single(item => item.AutomationId == "sr6-foundation-" + key);
                    Task Click(string key) => ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                    Require(page.Title == Sr6CreationCopy.Text("TalentTitle") && page.Title != "TalentTitle", "Talent localization missing.");
                    Require(IssuedElements(page).OfType<Label>().Any(item => item.Text == Sr6CreationCopy.Text("TalentHelp")),
                        "Talent budget page omitted the unimplemented catalog boundary.");
                    Element<Picker>("talent-power-points").SelectedIndex = 1;
                    await Click("preview");
                    var staleConfirm = Element<Button>("confirm");
                    Element<Picker>("talent-power-points").SelectedIndex = 2;
                    staleConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)staleConfirm).SendClicked());
                    Require(probe!.Confirms == 1, "A changed talent selection admitted its old confirmation.");
                    await Click("preview");
                    await Click("confirm");
                    var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var quote = saved.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(probe.Confirms == 2 && saved.ContentRevision == 3 && saved.SavedRevision == 3,
                        "Talent save was lost or repeated.");
                    Require(quote.TalentAllocation is { PowerPointBudget: 2 }
                        && quote.Attributes!.Values.Single(row => row.AttributeId == "Magic").AdjustmentPoints == 2,
                        "Talent save lost its split or independent attribute allocation.");
                    if (method == "PointBuy")
                        Require(quote.PointBuy is { PointsSpent: 34, PointsRemaining: 66, PowerPointCost: 16 }
                            && quote.TalentAllocation is { SpellOrRitualLimit: 2, FreeSpellOrRitualSlots: 0 },
                            "Point Buy talent costs or limits were incorrect.");
                    else Require(quote.TalentAllocation is { Magic: 6, FreeSpellOrRitualSlots: 4, PowerPointCharacterPointCost: 0 },
                        "Priority split spent adjusted Magic twice.");
                    Require(IssuedElements(page).OfType<Label>().Any(item => item.Text == Sr6CreationCopy.TalentBudget(quote.TalentAllocation!)),
                        "Saved talent budget was not rendered from the Core preview.");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    Element<Picker>("talent-power-points").SelectedIndex = 0;
                    staleConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)staleConfirm).SendClicked());
                    Require(probe.Confirms == 2, "Departed talent controls dispatched a write.");
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator, talentMode: true);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Picker>().Single(item => item.AutomationId == "sr6-foundation-talent-power-points").SelectedIndex == 2,
                        "Talent allocation was not restored.");
                    Require(!IssuedElements(reopened).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm"),
                        "Saved talent history became current confirmation authority.");
                    IssuedPageLifecycle(reopened, "OnDisappearing");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 talent phone " + method + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                    Require((await runtime.Coordinator.PreviewSr6FoundationAsync(initial, null!)).Value is null,
                        "Null selection must remain a rejected preview, not a crash.");
                    var seedSelection = new Sr6CreationFoundationSelection("human", "technomancer", method == "PointBuy" ? [] : [
                        new("heritage", "C"), new("talent", "A"), new("attributes", "B"), new("skills", "D"), new("resources", "E")])
                    {
                        PointBuy = method == "PointBuy" ? new(0, 0, 2, 0) : null,
                        Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute =>
                            new Sr6CreationAttributeSpend(attribute, 0, attribute == "Resonance" ? 2 : 0)).ToArray()),
                        TalentAllocation = new(0)
                    };
                    var seed = (await runtime.Coordinator.PreviewSr6FoundationAsync(initial, seedSelection)).Value!;
                    var committed = await runtime.Coordinator.ConfirmSr6FoundationAsync(seed, true);
                    Require(committed.Commit is not null, "Complex form seed not saved.");
                    var catalog = committed.State!.ComplexFormOptions!.ToArray();
                    var page = new Sr6CreationFoundationPage(runtime.Coordinator, formsMode: true);
                    var navigation = new NavigationPage(new ContentPage());
                    await navigation.PushAsync(page, false);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>()
                        .Single(item => item.AutomationId == "sr6-foundation-" + key);
                    Task Click(string key)
                    {
                        if (!key.StartsWith("form-", StringComparison.Ordinal))
                            return ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                        ((IButtonController)Element<Button>(key)).SendClicked();
                        return Task.CompletedTask;
                    }
                    async Task Add(string catalogId)
                    {
                        Element<Picker>("form-catalog").SelectedIndex = Array.FindIndex(catalog, item => item.Id == catalogId);
                        await Click("form-add");
                    }
                    Require(page.Title == Sr6CreationCopy.Text("FormsTitle") && page.Title != "FormsTitle", "Forms title missing.");
                    Require(Element<Picker>("form-catalog").Items.SequenceEqual(catalog.Select(row => row.SourceName)),
                        "Native page invented a non-Core form catalog.");
                    await Add("editor");
                    await Click("preview");
                    Require(!IssuedElements(page).OfType<Label>().Any(item => item.Text == Sr6CreationCopy.Text("TalentHelp")),
                        "Complex-form review must not claim this is the budget-only page.");
                    var oldConfirm = Element<Button>("confirm");
                    await Add("cleaner");
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe!.Confirms == 1, "Old form review admitted a changed selection.");
                    await Add("editor");
                    await Click("preview");
                    Require(!IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm"),
                        "Duplicate form gained confirmation.");
                    Require(Element<Label>("status").Text == Sr6CreationCopy.Text("FormsInvalid"), "Invalid form feedback not localized.");
                    await Click("form-remove-2");
                    await Add("diffusion-firewall");
                    await Add("emulate-autosoft-targeting");
                    await Click("preview");
                    Require(!IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm"),
                        "Missing weapon identity gained confirmation.");
                    Element<Entry>("form-subject-3").Text = " Ares Alpha ";
                    await Click("preview");
                    Require(IssuedElements(page).OfType<Label>().Any(item => item.Text == Sr6CreationCopy.Text("FormsSubjectReview")),
                        "Free-text weapon model lost its GM review boundary.");
                    await Click("confirm");
                    var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var quote = saved.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(saved.ContentRevision == 3 && saved.SavedRevision == 3 && probe.Confirms == 2,
                        "Complex form save was duplicated or lost.");
                    Require(quote.ComplexForms is { Forms.Count: 4 } forms
                        && forms.CharacterPointCost == (method == "PointBuy" ? 8 : 0)
                        && forms.FreeSlotsUsed == (method == "PointBuy" ? 0 : 4), "Complex form budget mismatch.");
                    if (method == "PointBuy") Require(quote.PointBuy is { PointsSpent: 26, PointsRemaining: 74, ComplexFormCost: 8 },
                        "Form CP costs did not join the purchased pool budget.");
                    var oldAdd = Element<Button>("form-add");
                    var oldPicker = Element<Picker>("form-catalog");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    oldPicker.SelectedIndex = 0;
                    oldAdd.IsEnabled = true;
                    ((IButtonController)oldAdd).SendClicked();
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator, formsMode: true);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Entry>().Single().Text == "Ares Alpha", "Form subject did not restore.");
                    Require(IssuedElements(reopened).OfType<Button>().Count(item => item.AutomationId?.StartsWith("sr6-foundation-form-remove-", StringComparison.Ordinal) == true) == 4,
                        "Exact form selections did not restore.");
                    Require(!IssuedElements(reopened).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm")
                        && probe.Confirms == 2, "Restored/departed form controls replayed confirmation.");
                    IssuedPageLifecycle(reopened, "OnDisappearing");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 complex forms phone " + method + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (var (method, aspect) in new (string, string?)[]
                { ("Priority", null), ("SumtoTen", null), ("PointBuy", null), ("PointBuy", "Enchanting") })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                    var seedSelection = new Sr6CreationFoundationSelection("human", aspect is null ? "magician" : "aspected-magician",
                        method == "PointBuy" ? [] : [new("heritage", "C"), new("talent", "A"),
                            new("attributes", "B"), new("skills", "D"), new("resources", "E")])
                    {
                        PointBuy = method == "PointBuy" ? new(0, 0, 2, 0) : null,
                        Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute =>
                            new Sr6CreationAttributeSpend(attribute, 0, attribute == "Magic" ? 2 : 0)).ToArray()),
                        Skills = aspect is null ? null : new([], aspect), TalentAllocation = new(0)
                    };
                    var seed = (await runtime.Coordinator.PreviewSr6FoundationAsync(initial, seedSelection)).Value!;
                    var committed = await runtime.Coordinator.ConfirmSr6FoundationAsync(seed, true);
                    Require(committed.Commit is not null, "Spell seed not saved.");
                    var catalog = committed.State!.SpellOptions!.ToArray();
                    Require(catalog.Length == (aspect is null ? 81 : 73)
                        && (aspect is null || catalog.All(row => row.Kind == "spell")), "Wrong aspect catalog.");
                    var parent = new Sr6CreationFoundationPage(runtime.Coordinator);
                    var navigation = new NavigationPage(parent);
                    var window = new Window(navigation);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(parent, "OnAppearing"));
                    var open = IssuedElements(parent).OfType<Button>().Single(item => item.AutomationId == "sr6-foundation-spells");
                    Require(open.IsEnabled, "Saved caster did not gain its spell route.");
                    await ui.BeginAsyncVoid(() => ((IButtonController)open).SendClicked());
                    IssuedPageLifecycle(parent, "OnDisappearing");
                    var page = (Sr6CreationFoundationPage)navigation.Navigation.NavigationStack.Last();
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>()
                        .Single(item => item.AutomationId == "sr6-foundation-" + key);
                    Task Click(string key)
                    {
                        if (!key.StartsWith("spell-", StringComparison.Ordinal))
                            return ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                        ((IButtonController)Element<Button>(key)).SendClicked();
                        return Task.CompletedTask;
                    }
                    async Task Add(string catalogId)
                    {
                        Element<Picker>("spell-catalog").SelectedIndex = Array.FindIndex(catalog, item => item.Id == catalogId);
                        await Click("spell-add");
                    }
                    Require(page.Title == Sr6CreationCopy.Text("SpellsTitle") && page.Title != "SpellsTitle", "Unlocalized spell title.");
                    Require(Element<Picker>("spell-catalog").Items.SequenceEqual(catalog.Select(Sr6CreationCopy.SpellName)),
                        "Native spell catalog differs from Core.");
                    await Add("spell-heal");
                    await Click("preview");
                    var oldConfirm = Element<Button>("confirm");
                    await Add(aspect is null ? "ritual-ward" : "spell-increase-attribute");
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe!.Confirms == 1, "Changed spell selection reused old confirmation.");
                    await Add("spell-heal");
                    await Click("preview");
                    Require(!IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm")
                        && Element<Label>("status").Text == Sr6CreationCopy.Text("SpellsInvalid"), "Duplicate spell not blocked/localized.");
                    await Click("spell-remove-2");
                    await Click("preview");
                    Require(IssuedElements(page).OfType<Label>().Any(item => item.Text == Sr6CreationCopy.Text(
                        "SpellsUse." + (aspect is null ? "sorcery-and-enchanting" : "enchanting"))), "Spell use boundary missing.");
                    Require(!IssuedElements(page).OfType<Label>().Any(item => item.Text == Sr6CreationCopy.Text("TalentHelp")),
                        "Spell selection claimed to be the budget-only page.");
                    await Click("confirm");
                    var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var quote = stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(stored.ContentRevision == 3 && stored.SavedRevision == 3 && probe.Confirms == 2,
                        "Spell save duplicated or lost.");
                    Require(quote.Spells is { Spells.Count: 2 } selected && selected.CharacterPointCost == (method == "PointBuy" ? 4 : 0)
                        && selected.FreeSlotsUsed == (method == "PointBuy" ? 0 : 2), "Spell cost/grant mismatch.");
                    if (method == "PointBuy") Require(quote.PointBuy is { PointsSpent: 22, PointsRemaining: 78, SpellCost: 4 }, "Spell CP absent from total.");
                    var oldAdd = Element<Button>("spell-add");
                    var oldPicker = Element<Picker>("spell-catalog");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    oldPicker.SelectedIndex = 0;
                    oldAdd.IsEnabled = true;
                    ((IButtonController)oldAdd).SendClicked();
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator, spellsMode: true);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Button>().Count(item => item.AutomationId?.StartsWith("sr6-foundation-spell-remove-", StringComparison.Ordinal) == true) == 2,
                        "Saved spell choices did not restore.");
                    Require(!IssuedElements(reopened).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm")
                        && probe.Confirms == 2, "Restored/departed spell controls replayed writes.");
                    IssuedPageLifecycle(reopened, "OnDisappearing");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 spells phone " + method + " " + (aspect ?? "full") + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string talent in new[] { "adept", "mystic-adept" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                    var seedSelection = new Sr6CreationFoundationSelection("human", talent,
                        method == "PointBuy" ? [] : [new("heritage", "C"), new("talent", "A"),
                            new("attributes", "B"), new("skills", "D"), new("resources", "E")])
                    {
                        PointBuy = method == "PointBuy" ? new(0, 0, 2, 0) : null,
                        Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute =>
                            new Sr6CreationAttributeSpend(attribute, 0, attribute == "Magic" ? 2 : 0)).ToArray()),
                        Skills = new([new("Athletics", 3, [])]),
                        TalentAllocation = new(method == "PointBuy" || talent == "mystic-adept" ? 3 : 0)
                    };
                    var seed = (await runtime.Coordinator.PreviewSr6FoundationAsync(initial, seedSelection)).Value!;
                    var committed = await runtime.Coordinator.ConfirmSr6FoundationAsync(seed, true);
                    Require(committed.Commit is not null, "Power seed not saved.");
                    var catalog = committed.State!.AdeptPowerOptions!.ToArray();
                    Require(catalog.Length == 51, "Wrong Core adept-power catalog.");
                    var parent = new Sr6CreationFoundationPage(runtime.Coordinator);
                    var navigation = new NavigationPage(parent);
                    var window = new Window(navigation);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(parent, "OnAppearing"));
                    var open = IssuedElements(parent).OfType<Button>().Single(item => item.AutomationId == "sr6-foundation-powers");
                    Require(open.IsEnabled, "Saved adept budget did not enable power page.");
                    await ui.BeginAsyncVoid(() => ((IButtonController)open).SendClicked());
                    IssuedPageLifecycle(parent, "OnDisappearing");
                    var page = (Sr6CreationFoundationPage)navigation.Navigation.NavigationStack.Last();
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>()
                        .Single(item => item.AutomationId == "sr6-foundation-" + key);
                    Task Click(string key)
                    {
                        if (!key.StartsWith("power-", StringComparison.Ordinal))
                            return ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                        ((IButtonController)Element<Button>(key)).SendClicked();
                        return Task.CompletedTask;
                    }
                    async Task Add(string catalogId, int level = 1)
                    {
                        Element<Picker>("power-catalog").SelectedIndex = Array.FindIndex(catalog, item => item.Id == catalogId);
                        Element<Picker>("power-rating").SelectedIndex = level - 1;
                        Require(Element<Button>("power-add").IsEnabled, "Valid power level could not be added.");
                        await Click("power-add");
                    }
                    Require(page.Title == Sr6CreationCopy.Text("PowersTitle") && page.Title != "PowersTitle", "Power title not localized.");
                    Require(Element<Picker>("power-catalog").Items.SequenceEqual(catalog.Select(Sr6CreationCopy.PowerName)), "Native catalog differs from Core.");
                    Element<Picker>("power-catalog").SelectedIndex = Array.FindIndex(catalog, item => item.Id == "improved-ability-firearms-all");
                    Require(!Element<Button>("power-add").IsEnabled && Element<Picker>("power-rating").Items.Count == 0,
                        "Untrained improved skill was selectable.");
                    await Add("astral-perception");
                    await Click("preview");
                    var oldConfirm = Element<Button>("confirm");
                    await Add("mystic-armor");
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe!.Confirms == 1, "Power change reused old confirmation.");
                    await Add("mystic-armor");
                    await Click("preview");
                    Require(!IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm")
                        && Element<Label>("status").Text == Sr6CreationCopy.Text("PowersInvalid"), "Duplicate power not rejected/localized.");
                    await Click("power-remove-2");
                    await Add("improved-ability-athletics-noncombat", 2);
                    await Click("preview");
                    Require(IssuedElements(page).OfType<Label>().Any(item => item.Text?.Contains(Sr6CreationCopy.Text("PowersUse.noncombat"), StringComparison.Ordinal) == true),
                        "Noncombat scope missing from review.");
                    await Click("confirm");
                    var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var quote = stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(stored.ContentRevision == 3 && stored.SavedRevision == 3 && probe.Confirms == 2, "Power save duplicated or lost.");
                    Require(quote.AdeptPowers is { Powers.Count: 3, QuarterPointsSpent: 9 }, "Power fractional cost wrong.");
                    Require(quote.PointBuy?.PointsSpent == seed.PointBuy?.PointsSpent, "Power allocation charged CP a second time.");
                    var oldAdd = Element<Button>("power-add");
                    var oldPicker = Element<Picker>("power-catalog");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    oldPicker.SelectedIndex = 0;
                    oldAdd.IsEnabled = true;
                    ((IButtonController)oldAdd).SendClicked();
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator, powersMode: true);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Button>().Count(item => item.AutomationId?.StartsWith("sr6-foundation-power-remove-", StringComparison.Ordinal) == true) == 3,
                        "Saved powers did not restore.");
                    Require(!IssuedElements(reopened).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm")
                        && probe.Confirms == 2, "Restored/departed power controls replayed writes.");
                    IssuedPageLifecycle(reopened, "OnDisappearing");
                    var restored = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                    Require(restored.SkillOptions!.Single(row => row.SkillId == "Astral").Available, "Saved Astral Perception did not unlock skill.");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 adept powers phone " + method + " " + talent + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                    var selection = new Sr6CreationFoundationSelection("human", "mundane",
                        method == "PointBuy" ? [] : [new("heritage", "D"), new("talent", "E"),
                            new("attributes", "A"), new("skills", "B"), new("resources", "C")])
                    {
                        PointBuy = method == "PointBuy" ? new(0, 0, 0, 0) : null,
                        Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute => new Sr6CreationAttributeSpend(attribute, 0, 0)).ToArray()),
                        Skills = new([new("Athletics", 1, [])])
                    };
                    var seed = (await runtime.Coordinator.PreviewSr6FoundationAsync(initial, selection)).Value!;
                    var committed = await runtime.Coordinator.ConfirmSr6FoundationAsync(seed, true);
                    Require(committed.Commit is not null && committed.State!.KarmaOptions is not null, "Karma seed not saved.");
                    var options = committed.State!.KarmaOptions!;
                    var catalog = options.Attributes.Concat(options.Skills).ToArray();
                    var parent = new Sr6CreationFoundationPage(runtime.Coordinator);
                    var navigation = new NavigationPage(parent);
                    var window = new Window(navigation);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(parent, "OnAppearing"));
                    var open = IssuedElements(parent).OfType<Button>().Single(item => item.AutomationId == "sr6-foundation-karma");
                    Require(open.IsEnabled, "Saved allocations did not enable Karma.");
                    await ui.BeginAsyncVoid(() => ((IButtonController)open).SendClicked());
                    IssuedPageLifecycle(parent, "OnDisappearing");
                    var page = (Sr6CreationFoundationPage)navigation.Navigation.NavigationStack.Last();
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>()
                        .Single(item => item.AutomationId == "sr6-foundation-" + key);
                    Task Click(string key)
                    {
                        if (!key.StartsWith("karma-", StringComparison.Ordinal))
                            return ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                        ((IButtonController)Element<Button>(key)).SendClicked(); return Task.CompletedTask;
                    }
                    async Task Add(string target, int levels, string? subject = null)
                    {
                        Element<Picker>("karma-catalog").SelectedIndex = Array.FindIndex(catalog, row => row.Id == target);
                        Element<Picker>("karma-increase").SelectedIndex = levels - 1;
                        if (subject is not null) Element<Entry>("karma-exotic").Text = subject;
                        Require(Element<Button>("karma-add").IsEnabled, "Valid Karma increase not selectable.");
                        await Click("karma-add");
                    }
                    Require(page.Title == Sr6CreationCopy.Text("KarmaTitle") && page.Title != "KarmaTitle", "Karma title not localized.");
                    Element<Picker>("karma-catalog").SelectedIndex = Array.FindIndex(catalog, row => row.Id == "Magic");
                    Require(!Element<Button>("karma-add").IsEnabled && Element<Picker>("karma-increase").Items.Count == 0,
                        "Karma could awaken a mundane character.");
                    await Add("Body", 2);
                    await Click("preview");
                    var oldConfirm = Element<Button>("confirm");
                    Element<Picker>("karma-nuyen").SelectedIndex = 1;
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe!.Confirms == 1, "Cash change reused stale Karma confirmation.");
                    await Add("Body", 1);
                    await Click("preview");
                    Require(Element<Label>("status").Text == Sr6CreationCopy.Text("KarmaInvalid"), "Duplicate Karma target was admitted.");
                    await Click("karma-remove-attribute-1");
                    await Add("Athletics", 1);
                    await Add("ExoticWeapons", 1, "Whip");
                    Element<Picker>("karma-nuyen").SelectedIndex = 11;
                    await Click("preview");
                    Require(!IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm")
                        && Element<Label>("status").Text == Sr6CreationCopy.Text("KarmaOverspend"), "Karma overspend was admitted/unlocalized.");
                    Element<Picker>("karma-nuyen").SelectedIndex = 10;
                    await Click("preview");
                    Require(IssuedElements(page).OfType<Label>().Any(item => item.Text?.Contains("10 + 15", StringComparison.Ordinal) == true),
                        "Cumulative Karma cost trace absent.");
                    await Click("confirm");
                    var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var quote = stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(stored.ContentRevision == 3 && stored.SavedRevision == 3 && probe.Confirms == 2, "Karma save lost or duplicated.");
                    Require(quote.Karma is { KarmaSpent: 50, KarmaRemaining: 0, AdditionalNuyen: 20000 }
                        && quote.Karma.Attributes.Single().Rating == 3 && quote.Karma.Skills.Single(row => row.Id == "Athletics").Rating == 2,
                        "Saved Karma cost or final rating wrong.");
                    Require(quote.Skills!.PointsSpent == 1 && quote.PointBuy?.PointsSpent == seed.PointBuy?.PointsSpent,
                        "Karma altered pool or CP costs.");
                    var oldAdd = Element<Button>("karma-add");
                    var oldCash = Element<Picker>("karma-nuyen");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    oldCash.SelectedIndex = 0; oldAdd.IsEnabled = true;
                    ((IButtonController)oldAdd).SendClicked();
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator, karmaMode: true);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Button>().Count(item => item.AutomationId?.StartsWith("sr6-foundation-karma-remove-", StringComparison.Ordinal) == true) == 3,
                        "Karma purchases did not restore.");
                    Require(IssuedElements(reopened).OfType<Picker>().Single(item => item.AutomationId == "sr6-foundation-karma-nuyen").SelectedIndex == 10
                        && !IssuedElements(reopened).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm") && probe.Confirms == 2,
                        "Departed or restored Karma controls changed saved state.");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 Karma phone " + method + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                    var selection = new Sr6CreationFoundationSelection("human", "mundane",
                        method == "PointBuy" ? [] : [new("heritage", "D"), new("talent", "E"),
                            new("attributes", "A"), new("skills", "B"), new("resources", "C")])
                    {
                        PointBuy = method == "PointBuy" ? new(0, 0, 0, 0) : null,
                        Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute => new Sr6CreationAttributeSpend(attribute, 0, 0)).ToArray()),
                        Skills = new([new("Athletics", 1, []), new("Firearms", 1, ["Pistols"]), new("ExoticWeapons", 1, ["Whip"])])
                    };
                    var seed = (await runtime.Coordinator.PreviewSr6FoundationAsync(initial, selection)).Value!;
                    var committed = await runtime.Coordinator.ConfirmSr6FoundationAsync(seed, true);
                    var options = committed.State!.KarmaSpecializationOptions!;
                    Require(!options.ExpertiseAvailable && options.KarmaCost == 5, "Creation specialty options wrong.");
                    var page = new Sr6CreationFoundationPage(runtime.Coordinator, karmaMode: true);
                    var navigation = new NavigationPage(page);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>()
                        .Single(item => item.AutomationId == "sr6-foundation-" + key);
                    Task Click(string key)
                    {
                        if (!key.StartsWith("karma-", StringComparison.Ordinal))
                            return ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                        ((IButtonController)Element<Button>(key)).SendClicked(); return Task.CompletedTask;
                    }
                    async Task Add(string skill, string subject)
                    {
                        Element<Picker>("karma-specialization-skill").SelectedIndex = options.Skills.ToList().FindIndex(row => row.SkillId == skill);
                        Element<Entry>("karma-specialization-subject").Text = subject;
                        Require(Element<Button>("karma-specialization-add").IsEnabled, "Specialty add not enabled.");
                        await Click("karma-specialization-add");
                    }
                    Element<Picker>("karma-specialization-skill").SelectedIndex = options.Skills.ToList().FindIndex(row => row.SkillId == "Firearms");
                    Element<Entry>("karma-specialization-subject").Text = "Rifles";
                    Require(!Element<Button>("karma-specialization-add").IsEnabled
                        && Element<Label>("karma-specialization-details").Text!.Contains(Sr6CreationCopy.Text("KarmaSpecializationLimit"), StringComparison.Ordinal),
                        "Pool specialty was not counted against creation cap.");
                    await Add("Athletics", "Climbing");
                    await Click("preview");
                    var oldConfirm = Element<Button>("confirm");
                    await Add("ExoticWeapons", "Laser");
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe!.Confirms == 1, "Adding a specialty reused stale confirmation.");
                    foreach (var invalid in new[] { ("Athletics", "Swimming", "KarmaSpecializationLimit"),
                        ("ExoticWeapons", "WHIP", "KarmaSpecializationLimit"), ("Perception", "Searching", "KarmaSpecializationRatingRequired") })
                    {
                        await Add(invalid.Item1, invalid.Item2);
                        await Click("preview");
                        Require(Element<Label>("status").Text == Sr6CreationCopy.Text(invalid.Item3), "Specialty restriction not enforced/localized.");
                        await Click("karma-specialization-remove-2");
                    }
                    Element<Picker>("karma-nuyen").SelectedIndex = 41;
                    await Click("preview");
                    Require(Element<Label>("status").Text == Sr6CreationCopy.Text("KarmaOverspend"), "Specialty costs missed shared budget.");
                    Element<Picker>("karma-nuyen").SelectedIndex = 40;
                    await Click("preview");
                    Require(IssuedElements(page).OfType<Label>().Any(row => row.Text == Sr6CreationCopy.KarmaSpecializationValue(new("ExoticWeapons", "Laser", 5, 0, true))),
                        "Exotic specialty review invented a bonus or lost cost.");
                    Require(IssuedElements(page).OfType<Label>().Any(row => row.Text == Sr6CreationCopy.Text("SkillGmReview")), "Free text missing GM-review warning.");
                    await Click("confirm");
                    var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var quote = stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(stored.ContentRevision == 3 && stored.SavedRevision == 3 && probe.Confirms == 2
                        && quote.Karma!.KarmaSpent == 50 && quote.Karma.Specializations!.Count == 2, "Specialty save lost or duplicated.");
                    Require(quote.Skills!.PointsSpent == seed.Skills!.PointsSpent && quote.PointBuy?.PointsSpent == seed.PointBuy?.PointsSpent,
                        "Specialties changed base pool costs.");
                    var oldAdd = Element<Button>("karma-specialization-add");
                    var oldSubject = Element<Entry>("karma-specialization-subject");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    oldSubject.Text = "stale"; oldAdd.IsEnabled = true; ((IButtonController)oldAdd).SendClicked();
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator, karmaMode: true);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Button>().Count(row => row.AutomationId?.StartsWith("sr6-foundation-karma-specialization-remove-", StringComparison.Ordinal) == true) == 2,
                        "Specialties did not reopen.");
                    Require(!IssuedElements(reopened).OfType<Button>().Any(row => row.AutomationId == "sr6-foundation-confirm") && probe.Confirms == 2,
                        "Reopened specialties exposed historical confirmation.");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 Karma specialties phone " + method + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    Guid spanish = Guid.NewGuid();
                    var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                    var selection = new Sr6CreationFoundationSelection("human", "mundane",
                        method == "PointBuy" ? [] : [new("heritage", "D"), new("talent", "E"),
                            new("attributes", "A"), new("skills", "B"), new("resources", "C")])
                    {
                        PointBuy = method == "PointBuy" ? new(0, 0, 0, 0) : null,
                        Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute => new Sr6CreationAttributeSpend(attribute, 0, 0)).ToArray()),
                        Skills = new([]), Knowledge = new("English", [], [new(spanish, "Spanish", "basic")])
                    };
                    var seed = (await runtime.Coordinator.PreviewSr6FoundationAsync(initial, selection)).Value!;
                    await runtime.Coordinator.ConfirmSr6FoundationAsync(seed, true);
                    var page = new Sr6CreationFoundationPage(runtime.Coordinator, karmaMode: true);
                    var navigation = new NavigationPage(page);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>()
                        .Single(item => item.AutomationId == "sr6-foundation-" + key);
                    Task Click(string key)
                    {
                        if (!key.StartsWith("karma-", StringComparison.Ordinal))
                            return ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                        ((IButtonController)Element<Button>(key)).SendClicked(); return Task.CompletedTask;
                    }
                    Require(Element<Picker>("karma-knowledge-level").Items.Count == 3, "Native language was exposed as a Karma purchase.");
                    Element<Entry>("karma-knowledge-topic").Text = "Seattle gangs";
                    await Click("karma-knowledge-add-topic");
                    await Click("preview");
                    var oldConfirm = Element<Button>("confirm");
                    async Task AddLanguage(int index, string name, int level)
                    {
                        Element<Picker>("karma-knowledge-language").SelectedIndex = index;
                        Element<Entry>("karma-knowledge-name").Text = name;
                        Element<Picker>("karma-knowledge-level").SelectedIndex = level;
                        Require(Element<Button>("karma-knowledge-add-language").IsEnabled, "Language purchase not enabled.");
                        await Click("karma-knowledge-add-language");
                    }
                    await AddLanguage(1, "Ignored rename", 2);
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe!.Confirms == 1, "Language edit reused an old confirmation.");
                    await AddLanguage(0, "German", 2);
                    await AddLanguage(0, "ENGLISH", 0);
                    await Click("preview");
                    Require(Element<Label>("status").Text == Sr6CreationCopy.Text("KarmaKnowledgeConflict"), "Native-language duplicate not rejected/localized.");
                    var removeDuplicate = IssuedElements(page).OfType<Button>().Last(row =>
                        row.AutomationId?.StartsWith("sr6-foundation-karma-knowledge-remove-language-", StringComparison.Ordinal) == true);
                    ((IButtonController)removeDuplicate).SendClicked();
                    Element<Picker>("karma-nuyen").SelectedIndex = 33;
                    await Click("preview");
                    Require(Element<Label>("status").Text == Sr6CreationCopy.Text("KarmaOverspend"), "Knowledge/language costs omitted from shared budget.");
                    Element<Picker>("karma-nuyen").SelectedIndex = 32;
                    await Click("preview");
                    Require(IssuedElements(page).OfType<Label>().Any(row => row.Text ==
                        Sr6CreationCopy.KarmaLanguageValue(new(spanish, "Spanish", "basic", "expert", 2, 6, 3))),
                        "Existing language was renamed, charged twice or lost its exact rank delta.");
                    Require(IssuedElements(page).OfType<Label>().Any(row => row.Text == Sr6CreationCopy.Text("KnowledgeGmReview")), "Knowledge lacked GM review.");
                    await Click("confirm");
                    var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var quote = stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(stored.ContentRevision == 3 && stored.SavedRevision == 3 && probe.Confirms == 2
                        && quote.Karma!.KarmaSpent == 50 && quote.Karma.Knowledge!.KarmaCost == 18,
                        "Karma knowledge save lost or duplicated.");
                    Require(quote.Knowledge!.PointsSpent == 1 && quote.Knowledge.Languages.Single().Level == "basic"
                        && quote.PointBuy?.PointsSpent == seed.PointBuy?.PointsSpent, "Karma purchase changed the free pool or CP.");
                    Guid topicId = quote.Karma!.Knowledge!.KnowledgeSkills.Single().Id;
                    var oldAdd = Element<Button>("karma-knowledge-add-topic");
                    var oldTopic = Element<Entry>("karma-knowledge-topic");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    oldTopic.Text = "stale"; oldAdd.IsEnabled = true; ((IButtonController)oldAdd).SendClicked();
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator, karmaMode: true);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Button>().Any(row =>
                        row.AutomationId == "sr6-foundation-karma-knowledge-remove-topic-" + topicId.ToString("N")), "Knowledge identity did not survive reopen.");
                    Require(IssuedElements(reopened).OfType<Button>().Count(row => row.AutomationId?.StartsWith(
                        "sr6-foundation-karma-knowledge-remove-language-", StringComparison.Ordinal) == true) == 2,
                        "Language purchases did not reopen.");
                    Require(!IssuedElements(reopened).OfType<Button>().Any(row => row.AutomationId == "sr6-foundation-confirm") && probe.Confirms == 2,
                        "Reopened Karma knowledge exposed historical confirmation.");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 Karma knowledge phone " + method + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                    var selection = new Sr6CreationFoundationSelection("human", "mundane",
                        method == "PointBuy" ? [] : [new("heritage", "D"), new("talent", "E"),
                            new("attributes", "A"), new("skills", "B"), new("resources", "C")])
                    {
                        PointBuy = method == "PointBuy" ? new(0, 0, 0, 0) : null,
                        Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute => new Sr6CreationAttributeSpend(attribute, 0, 0)).ToArray()),
                        Skills = new([]), Karma = new([new("Charisma", 2)], [], 0)
                    };
                    var seed = (await runtime.Coordinator.PreviewSr6FoundationAsync(initial, selection)).Value!;
                    await runtime.Coordinator.ConfirmSr6FoundationAsync(seed, true);
                    var page = new Sr6CreationFoundationPage(runtime.Coordinator, contactsMode: true);
                    var navigation = new NavigationPage(page);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>()
                        .Single(item => item.AutomationId == key);
                    Task Click(string key) => ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                    Require(page.Title == Sr6CreationCopy.Text("ContactsTitle") && page.AutomationId == "sr6-contacts-page",
                        "Contact page identity/localization missing.");
                    Require(Element<Picker>("sr6-contact-new-connection").Items.SequenceEqual(new[] { "1", "2", "3" }),
                        "Contact ratings do not use final Core Charisma.");
                    void Add(string name, int rating)
                    {
                        Element<Entry>("sr6-contact-new-name").Text = name;
                        Element<Entry>("sr6-contact-new-role").Text = "Fixer";
                        Element<Picker>("sr6-contact-new-connection").SelectedIndex = rating - 1;
                        Element<Picker>("sr6-contact-new-loyalty").SelectedIndex = rating - 1;
                        ((IButtonController)Element<Button>("sr6-contact-add")).SendClicked();
                    }
                    Add("Café", 3);
                    await Click("sr6-foundation-preview");
                    var oldConfirm = Element<Button>("sr6-foundation-confirm");
                    Add("Friend", 2);
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe!.Confirms == 1, "Adding a contact reused stale confirmation.");
                    await Click("sr6-foundation-preview");
                    await Click("sr6-foundation-confirm");
                    var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var quote = stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(stored.ContentRevision == 3 && stored.SavedRevision == 3 && probe.Confirms == 2
                        && quote.Contacts!.PointsSpent == 10 && quote.Contacts.PointsRemaining == 8,
                        "Contact save lost Core costs or duplicated mutation.");
                    Require(quote.Karma!.KarmaSpent == seed.Karma!.KarmaSpent && quote.PointBuy?.PointsSpent == seed.PointBuy?.PointsSpent,
                        "Contacts changed Karma or character points.");
                    Require(IssuedElements(page).OfType<Label>().Any(row => row.Text == Sr6CreationCopy.ContactBudget(quote.Contacts!)),
                        "Saved contact budget missing.");
                    string first = quote.Contacts!.Contacts.Single(row => row.Contact.Name == "Café").Contact.Id.ToString("N");
                    string second = quote.Contacts.Contacts.Single(row => row.Contact.Name == "Friend").Contact.Id.ToString("N");
                    await Click("sr6-foundation-preview");
                    oldConfirm = Element<Button>("sr6-foundation-confirm");
                    Element<Entry>("sr6-contact-name-" + first).Text = "Renamed";
                    Element<Picker>("sr6-contact-loyalty-" + first).SelectedIndex = 0;
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe.Confirms == 2, "Edited contact reused old confirmation.");
                    ((IButtonController)Element<Button>("sr6-contact-remove-" + second)).SendClicked();
                    await Click("sr6-foundation-preview");
                    await Click("sr6-foundation-confirm");
                    stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    quote = stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(stored.SavedRevision == 4 && quote.Contacts!.Contacts.Single().Contact.Id.ToString("N") == first
                        && quote.Contacts.Contacts.Single().Contact.Name == "Renamed" && quote.Contacts.PointsSpent == 4,
                        "Contact edit/remove lost stable identity or current text.");
                    var oldName = Element<Entry>("sr6-contact-name-" + first);
                    var oldRemove = Element<Button>("sr6-contact-remove-" + first);
                    IssuedPageLifecycle(page, "OnDisappearing");
                    oldName.Text = "Departed"; oldRemove.IsEnabled = true; ((IButtonController)oldRemove).SendClicked();
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator, contactsMode: true);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Entry>().Single(row => row.AutomationId == "sr6-contact-name-" + first).Text == "Renamed",
                        "Confirmed contact did not reopen.");
                    Require(!IssuedElements(reopened).OfType<Button>().Any(row => row.AutomationId == "sr6-foundation-confirm") && probe.Confirms == 3,
                        "Reopened contacts exposed historical confirmation.");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 contacts phone " + method + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                    var selection = new Sr6CreationFoundationSelection("human", "mundane",
                        method == "PointBuy" ? [] : [new("heritage", "D"), new("talent", "E"),
                            new("attributes", "A"), new("skills", "B"), new("resources", "C")])
                    {
                        PointBuy = method == "PointBuy" ? new(0, 0, 0, 0) : null,
                        Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute => new Sr6CreationAttributeSpend(attribute, 0, 0)).ToArray()),
                        Skills = new([]), Karma = new([], [], 50)
                    };
                    var seed = (await runtime.Coordinator.PreviewSr6FoundationAsync(initial, selection)).Value!;
                    await runtime.Coordinator.ConfirmSr6FoundationAsync(seed, true);
                    var catalog = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!.QualityOptions!;
                    var page = new Sr6CreationFoundationPage(runtime.Coordinator, qualitiesMode: true);
                    var navigation = new NavigationPage(page);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>()
                        .Single(item => item.AutomationId == "sr6-foundation-" + key);
                    Task Click(string key) => ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                    void Add(string key)
                    {
                        var option = catalog.Single(row => row.Id == key);
                        Element<Picker>("quality-catalog").SelectedIndex = Element<Picker>("quality-catalog").Items.IndexOf(Sr6CreationCopy.QualityName(option));
                        Require(Element<Button>("quality-add").IsEnabled, "Eligible quality not selectable.");
                        ((IButtonController)Element<Button>("quality-add")).SendClicked();
                    }
                    Require(page.Title == Sr6CreationCopy.Text("QualitiesTitle") && page.AutomationId == "sr6-qualities-page",
                        "Quality page identity/localization missing.");
                    var unavailable = catalog.Single(row => row.Id == "human-looking");
                    Element<Picker>("quality-catalog").SelectedIndex = Element<Picker>("quality-catalog").Items.IndexOf(Sr6CreationCopy.QualityName(unavailable));
                    Require(!Element<Button>("quality-add").IsEnabled && Element<Label>("quality-details").Text.Contains(Sr6CreationCopy.Text("QualitiesUnavailable"), StringComparison.Ordinal),
                        "Metatype restriction not exposed.");
                    Add("ar-vertigo");
                    await Click("preview");
                    var oldConfirm = Element<Button>("confirm");
                    Add("analytical-mind");
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe!.Confirms == 1, "Edited quality selection reused old confirmation.");
                    await Click("preview");
                    await Click("confirm");
                    var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var quote = stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    Require(stored.ContentRevision == 3 && stored.SavedRevision == 3 && probe.Confirms == 2
                        && quote.Qualities!.Values.Count == 2 && quote.Karma!.KarmaBudget == 57 && quote.Karma.KarmaSpent == 50,
                        "Quality save lost the exact budget or duplicated mutation.");
                    Require(quote.Skills!.PointsSpent == seed.Skills!.PointsSpent && quote.PointBuy?.PointsSpent == seed.PointBuy?.PointsSpent,
                        "Quality editor cleared allocations or changed CP.");
                    Require(IssuedElements(page).OfType<Label>().Any(row => row.Text == Sr6CreationCopy.QualityBudget(quote.Qualities!)),
                        "Saved Core quality costs not rendered.");
                    ((IButtonController)Element<Button>("quality-remove-ar-vertigo")).SendClicked();
                    await Click("preview");
                    Require(Element<Label>("status").Text == Sr6CreationCopy.Text("KarmaOverspend"), "Removing bonus silently discarded cash purchases.");
                    Require(new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!.ContentRevision == 3,
                        "Rejected quality change mutated workspace.");
                    var oldAdd = Element<Button>("quality-add");
                    var oldPicker = Element<Picker>("quality-catalog");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    oldPicker.SelectedIndex = 0; oldAdd.IsEnabled = true; ((IButtonController)oldAdd).SendClicked();
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator, qualitiesMode: true);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Button>().Count(row => row.AutomationId?.StartsWith("sr6-foundation-quality-remove-", StringComparison.Ordinal) == true) == 2,
                        "Confirmed qualities did not reopen.");
                    Require(!IssuedElements(reopened).OfType<Button>().Any(row => row.AutomationId == "sr6-foundation-confirm") && probe.Confirms == 2,
                        "Reopened qualities exposed historical confirmation.");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 qualities phone " + method + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            foreach (string method in new[] { "Priority", "SumtoTen", "PointBuy" })
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                try
                {
                    Sr6Probe? probe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, sr6Decorator: actual => probe = new(actual, ui));
                    await Bootstrap(runtime, method);
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
                    var selection = new Sr6CreationFoundationSelection("troll", "mundane",
                        method == "PointBuy" ? [] : [new("heritage", "D"), new("talent", "E"),
                            new("attributes", "A"), new("skills", "B"), new("resources", "C")])
                    {
                        PointBuy = method == "PointBuy" ? new(0, 0, 0, 0) : null,
                        Attributes = new(Sr6CreationAttributeIds.Ordered.Select(attribute => new Sr6CreationAttributeSpend(attribute, 0, 0)).ToArray()),
                        Skills = new([]), Karma = new([], [], 0)
                    };
                    var seed = (await runtime.Coordinator.PreviewSr6FoundationAsync(initial, selection)).Value!;
                    await runtime.Coordinator.ConfirmSr6FoundationAsync(seed, true);
                    var catalog = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!.QualityOptions!;
                    Require(!catalog.Any(row => row.Id is "built-tough-1" or "built-tough-2"), "Innate levels were offered for purchase.");
                    var page = new Sr6CreationFoundationPage(runtime.Coordinator, qualitiesMode: true);
                    var navigation = new NavigationPage(page);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    T Element<T>(string key) where T : Element => IssuedElements(page).OfType<T>()
                        .Single(item => item.AutomationId == "sr6-foundation-" + key);
                    Task Click(string key) => ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(key)).SendClicked());
                    void Add(string key, bool replaces = false)
                    {
                        var option = catalog.Single(row => row.Id == key);
                        Element<Picker>("quality-catalog").SelectedIndex = Element<Picker>("quality-catalog").Items.IndexOf(Sr6CreationCopy.QualityName(option));
                        Require(Element<Button>("quality-add").IsEnabled && Element<Button>("quality-add").Text
                            == Sr6CreationCopy.Text(replaces ? "QualitiesReplace" : "QualitiesAdd"), "Replacement not explicit or eligible.");
                        Require(Element<Label>("quality-details").Text == Sr6CreationCopy.QualityValue(option), "Core rating/cost breakdown missing.");
                        ((IButtonController)Element<Button>("quality-add")).SendClicked();
                    }
                    Add("built-tough-3");
                    await Click("preview");
                    var oldConfirm = Element<Button>("confirm");
                    Add("built-tough-4", replaces: true);
                    oldConfirm.IsEnabled = true;
                    await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                    Require(probe!.Confirms == 1, "Tier replacement retained stale confirmation.");
                    foreach (string quality in new[] { "analytical-mind", "ambidextrous", "hardening", "insomnia", "shaky-hands" }) Add(quality);
                    Require(IssuedElements(page).OfType<Button>().Count(row => row.AutomationId?.StartsWith("sr6-foundation-quality-remove-", StringComparison.Ordinal) == true) == 6,
                        "Tier replacement duplicated a choice.");
                    var fullPicker = Element<Picker>("quality-catalog");
                    Require(!fullPicker.Items.Contains(Sr6CreationCopy.QualityName(catalog.Single(row => row.Id == "dependents-1"))),
                        "Full selection still admits an unrelated seventh family.");
                    Add("built-tough-3", replaces: true);
                    await Click("preview");
                    await Click("confirm");
                    var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var quote = stored.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Preview;
                    var upgrade = quote.Qualities!.Values.Single(row => row.FamilyId == "built-tough");
                    Require(stored.ContentRevision == 3 && stored.SavedRevision == 3 && probe.Confirms == 2
                        && quote.Qualities.Values.Count == 6 && quote.Karma!.KarmaBudget == 37
                        && upgrade.Id == "built-tough-3" && upgrade.KarmaCost == 4
                        && upgrade.Rating == new Sr6CreationQualityRating(3, 2, 1, 4), "Innate upgrade/count/budget did not save exactly once.");
                    var oldAdd = Element<Button>("quality-add");
                    var oldPicker = Element<Picker>("quality-catalog");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    oldPicker.SelectedIndex = 0; oldAdd.IsEnabled = true; ((IButtonController)oldAdd).SendClicked();
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = new Sr6CreationFoundationPage(runtime.Coordinator, qualitiesMode: true);
                    await navigation.PushAsync(reopened, false);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                    Require(IssuedElements(reopened).OfType<Button>().Count(row => row.AutomationId?.StartsWith("sr6-foundation-quality-remove-", StringComparison.Ordinal) == true) == 6
                        && IssuedElements(reopened).OfType<Label>().Any(row => row.Text == Sr6CreationCopy.QualityValue(upgrade)), "Rated upgrade did not reopen.");
                    Require(!IssuedElements(reopened).OfType<Button>().Any(row => row.AutomationId == "sr6-foundation-confirm") && probe.Confirms == 2,
                        "Reopened upgrade exposed historical confirmation.");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS SR6 rated qualities phone " + method + " " + language);
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }

            // Reuse the actual parent page, rather than constructing a replacement
            // after each child save. Unsaved input must not be rebased onto new state.
            {
                var owners = new ControlledLinkedOwner();
                Sr6Probe? probe = null;
                await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                    productionCreationOverview: true, linkedOwners: owners, sr6Decorator: actual => probe = new(actual, ui));
                await Bootstrap(runtime, "PointBuy");
                var id = runtime.Coordinator.State.WorkspaceId!.Value;
                var parent = new Sr6CreationFoundationPage(runtime.Coordinator);
                var navigation = new NavigationPage(new ContentPage());
                await navigation.PushAsync(parent, false);
                var window = new Window(navigation);
                using var parentAlerts = new IssuedPageAlerts(parent, window);
                await parentAlerts.PreflightAsync();
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(parent, "OnAppearing"));
                T Element<T>(ContentPage page, string key) where T : Element => IssuedElements(page).OfType<T>()
                    .Single(item => item.AutomationId == "sr6-foundation-" + key);
                Task Click(ContentPage page, string key) => ui.BeginAsyncVoid(() => ((IButtonController)Element<Button>(page, key)).SendClicked());
                Element<Picker>(parent, "point-buy-adjustment").SelectedIndex = 2;
                Element<Picker>(parent, "metatype").SelectedIndex = 0;
                Element<Picker>(parent, "talent").SelectedIndex = 4;
                await Click(parent, "preview");
                var oldConfirm = Element<Button>(parent, "confirm");
                await Click(parent, "confirm");
                var oldPicker = Element<Picker>(parent, "metatype");
                var oldAttributeOpen = Element<Button>(parent, "attributes");
                await Click(parent, "attributes");
                var attributes = (Sr6CreationFoundationPage)navigation.Navigation.NavigationStack.Last();
                Require(!ReferenceEquals(parent, attributes), "Attribute navigation did not push a child.");
                IssuedPageLifecycle(parent, "OnDisappearing");
                using var attributeAlerts = new IssuedPageAlerts(attributes, window);
                await attributeAlerts.PreflightAsync();
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(attributes, "OnAppearing"));
                Element<Picker>(attributes, "adjustment-Magic").SelectedIndex = 2;
                await Click(attributes, "preview");
                await Click(attributes, "confirm");
                IssuedPageLifecycle(attributes, "OnDisappearing");
                await navigation.PopAsync(false);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(parent, "OnAppearing"));
                Require(Element<Button>(parent, "talent-budget").IsEnabled
                    && Element<Button>(parent, "knowledge").IsEnabled
                    && Element<Label>(parent, "status").Text == string.Empty,
                    "Returning from a saved child halted the clean parent.");
                int pageCount = navigation.Navigation.NavigationStack.Count;
                oldPicker.SelectedIndex = 1;
                oldAttributeOpen.IsEnabled = true;
                await ui.BeginAsyncVoid(() => ((IButtonController)oldAttributeOpen).SendClicked());
                oldConfirm.IsEnabled = true;
                await ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked());
                Require(probe!.Confirms == 2 && navigation.Navigation.NavigationStack.Count == pageCount
                    && Element<Picker>(parent, "metatype").SelectedIndex == 0,
                    "Returning made old parent controls current again.");
                await Click(parent, "talent-budget");
                var talent = (Sr6CreationFoundationPage)navigation.Navigation.NavigationStack.Last();
                IssuedPageLifecycle(parent, "OnDisappearing");
                using var talentAlerts = new IssuedPageAlerts(talent, window);
                await talentAlerts.PreflightAsync();
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(talent, "OnAppearing"));
                Element<Picker>(talent, "talent-power-points").SelectedIndex = 2;
                await Click(talent, "preview");
                await Click(talent, "confirm");
                IssuedPageLifecycle(talent, "OnDisappearing");
                await navigation.PopAsync(false);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(parent, "OnAppearing"));
                await Click(parent, "preview");
                Require(IssuedElements(parent).OfType<Label>().Any(item => item.Text?.Contains("Power-point budget 2", StringComparison.Ordinal) == true),
                    "Parent kept the old selection and lost its child's saved talent allocation.");
                Require(probe.Confirms == 3, "Parent refresh replayed a child write.");
                Console.WriteLine("PASS SR6 clean parent child-save return");

                Element<Picker>(parent, "metatype").SelectedIndex = 1;
                await Click(parent, "preview");
                var dirtyConfirm = Element<Button>(parent, "confirm");
                IssuedPageLifecycle(parent, "OnDisappearing");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(parent, "OnAppearing"));
                Require(Element<Picker>(parent, "metatype").SelectedIndex == 1
                    && !IssuedElements(parent).OfType<Button>().Any(item => item.AutomationId == "sr6-foundation-confirm"),
                    "Same-revision return discarded edits or retained old confirmation authority.");
                Console.WriteLine("PASS SR6 unsaved same-revision return");

                IssuedPageLifecycle(parent, "OnDisappearing");
                var loaded = await runtime.Coordinator.LoadSr6FoundationAsync();
                var changed = await runtime.Coordinator.PreviewSr6FoundationAsync(loaded.Value!,
                    loaded.Value!.Selection!.Selection with { Skills = new([]) });
                Require(changed.Value is not null
                    && (await runtime.Coordinator.ConfirmSr6FoundationAsync(changed.Value, true)).Commit is not null,
                    "External revision fixture did not save.");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(parent, "OnAppearing"));
                Require(Element<Label>(parent, "status").Text == Sr6CreationCopy.Text("Stale")
                    && !IssuedElements(parent).OfType<Picker>().Any(), "Unsaved parent was silently rebased onto a newer revision.");
                dirtyConfirm.IsEnabled = true;
                await ui.BeginAsyncVoid(() => ((IButtonController)dirtyConfirm).SendClicked());
                var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                Require(probe.Confirms == 4 && saved.ContentRevision == 5 && saved.SavedRevision == 5
                    && saved.Document.AuxiliaryState.Sr6CreationFoundationDecisions!.Last().Command.Selection.MetatypeId == "human",
                    "Conflicting dirty parent changed the durable runner.");
                IssuedPageLifecycle(parent, "OnDisappearing");
                Console.WriteLine("PASS SR6 dirty parent revision conflict");

                var failedLoad = new Sr6CreationFoundationPage(runtime.Coordinator);
                await navigation.PushAsync(failedLoad, false);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(failedLoad, "OnAppearing"));
                Element<Picker>(failedLoad, "metatype").SelectedIndex = 1;
                IssuedPageLifecycle(failedLoad, "OnDisappearing");
                probe.FailNextLoad = true;
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(failedLoad, "OnAppearing"));
                Require(!probe.FailNextLoad && !IssuedElements(failedLoad).OfType<Picker>().Any(),
                    "A failed reload left dirty controls editable.");
                IssuedPageLifecycle(failedLoad, "OnDisappearing");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(failedLoad, "OnAppearing"));
                Require(!IssuedElements(failedLoad).OfType<Picker>().Any() && probe.Confirms == 4,
                    "Dirty inputs recovered after losing their editing baseline.");
                IssuedPageLifecycle(failedLoad, "OnDisappearing");
                Console.WriteLine("PASS SR6 dirty parent failed-load fencing");

                var clean = new Sr6CreationFoundationPage(runtime.Coordinator);
                await navigation.PushAsync(clean, false);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(clean, "OnAppearing"));
                IssuedPageLifecycle(clean, "OnDisappearing");
                owners.Set(ContactsOwnerB); owners.Set(OwnerScope.LocalSingleUser);
                await runtime.Presenter.LoadAsync(id, default);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(clean, "OnAppearing"));
                Require(!IssuedElements(clean).OfType<Picker>().Any()
                    && probe.Confirms == 4, "A clean parent adopted an A-to-B-to-A owner transition.");
                IssuedPageLifecycle(clean, "OnDisappearing");
                ui.AssertHealthy();
                Console.WriteLine("PASS SR6 clean parent owner-ABA return");
            }
        });

        static async Task<Sr6CreationFoundationState> FinalizableDraft(NativeRewardRuntime runtime, string method, bool gear = false)
        {
            await Bootstrap(runtime, method);
            var initial = (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
            var selection = new Sr6CreationFoundationSelection("human", "mundane", method == "PointBuy" ? [] :
                [new("heritage", "D"), new("talent", "E"), new("attributes", "A"), new("skills", "B"), new("resources", "C")])
            {
                PointBuy = method == "PointBuy" ? new(0, 0, 0, 0) : null,
                Attributes = new(Sr6CreationAttributeIds.Ordered.Select(id => new Sr6CreationAttributeSpend(id, 0, 0)).ToArray()),
                Skills = new([new("Athletics", 1, [])]), Karma = new([], [], 3),
                Knowledge = new("German", [new(Guid.NewGuid(), "Seattle")], []), Contacts = new([]),
                Gear = new(gear ? [new(Guid.NewGuid(), "first-aid-kit", 1)]
                    : [new(Guid.NewGuid(), "lined-coat", 1), new(Guid.NewGuid(), "meta-link", 1),
                        new(Guid.NewGuid(), "combat-knife", 1), new(Guid.NewGuid(), "yamaha-raiden", 1)]), Lifestyle = new("street", 1)
            };
            var preview = await runtime.Coordinator.PreviewSr6FoundationAsync(initial, selection);
            Require(preview.Value is not null, "Finalization seed invalid: " + string.Join(",", preview.Blockers));
            Require((await runtime.Coordinator.ConfirmSr6FoundationAsync(preview.Value!, true)).Commit is not null, "Finalization seed was not saved.");
            return (await runtime.Coordinator.LoadSr6FoundationAsync()).Value!;
        }

        static async Task Bootstrap(NativeRewardRuntime runtime, string method)
        {
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.Coordinator.CreateRunnerAsync();
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterRulesetId", "sr6", default);
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "SR6 phone", default);
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", method, default);
            await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
            Require(runtime.Coordinator.CanOpenSr6Foundation(), "SR6 native bootstrap/route unavailable: "
                + runtime.Coordinator.State.Error + " / " + runtime.Coordinator.State.Profile?.BuildMethod + " / " + runtime.Coordinator.State.Rules?.GameEdition);
        }
    }

    private sealed class Sr6Probe(ISr6CreationFoundationService actual, SynchronizationContext ui) : ISr6CreationFoundationService
    {
        internal int ProfileConfirms;
        internal bool LoseProfileResponse;
        internal Func<Sr6LifePathProfileCommit, Sr6LifePathProfileCommit>? AlterProfileResponse;
        internal Action? BeforeProfileConfirm, AfterProfileConfirm;
        internal Sr6LifePathProfileConfirmRequest? ProfileCommand;
        internal CharacterCreationFoundationResult<Sr6LifePathProfileCommit>? ProfileResult;
        public CharacterCreationFoundationResult<Sr6LifePathProfileCommit> ConfirmLifePathProfile(OwnerContextStamp owner,
            Sr6LifePathProfileConfirmRequest request)
        {
            Background(); ProfileConfirms++; ProfileCommand = request;
            BeforeProfileConfirm?.Invoke();
            var result = actual.ConfirmLifePathProfile(owner, request);
            ProfileResult = result;
            AfterProfileConfirm?.Invoke();
            if (LoseProfileResponse) throw new IOException("Simulated lost durable profile response");
            return result.Value is { } value && AlterProfileResponse is { } alter
                ? new(result.Outcome, alter(value), result.Blockers) : result;
        }

        internal int ChapterConfirms;
        internal bool LoseChapterResponse;
        internal IReadOnlyList<string> ChapterLoadBlockers = [];
        public CharacterCreationFoundationResult<Sr6LifePathState> LoadLifePath(OwnerContextStamp owner, CharacterWorkspaceId id)
        { Background(); var result = actual.LoadLifePath(owner, id); ChapterLoadBlockers = result.Blockers; return result; }
        public CharacterCreationFoundationResult<Sr6LifePathPreview> PreviewLifePath(OwnerContextStamp owner,
            Sr6CreationFoundationBinding binding, Sr6LifePathSelection selection)
        { Background(); return actual.PreviewLifePath(owner, binding, selection); }
        public CharacterCreationFoundationResult<Sr6LifePathCommit> ConfirmLifePath(OwnerContextStamp owner, Sr6LifePathConfirmRequest request)
        { Background(); return actual.ConfirmLifePath(owner, request); }
        public CharacterCreationFoundationResult<Sr6LifePathStoryProjection> ProjectLifePathStory(OwnerContextStamp owner, Sr6CreationFoundationBinding binding)
        { Background(); return actual.ProjectLifePathStory(owner, binding); }
        public CharacterCreationFoundationResult<Sr6LifePathPlayerStoryPreview> PreviewLifePathPlayerStory(OwnerContextStamp owner,
            Sr6CreationFoundationBinding binding, Sr6LifePathPlayerChapter chapter)
        { Background(); return actual.PreviewLifePathPlayerStory(owner, binding, chapter); }
        public CharacterCreationFoundationResult<Sr6LifePathPlayerStoryCommit> ConfirmLifePathPlayerStory(OwnerContextStamp owner, Sr6LifePathPlayerStoryConfirmRequest request)
        {
            Background(); ChapterConfirms++;
            var result = actual.ConfirmLifePathPlayerStory(owner, request);
            if (LoseChapterResponse) throw new IOException("Simulated lost durable chapter response");
            return result;
        }
        internal int Confirms, FinalConfirms, FinalLoads;
        internal bool FailNextLoad;
        internal Action? AfterLoad, AfterPreview, AfterConfirm;
        internal Action? AfterFinalReview, AfterFinalConfirm;
        internal Action? AfterFinalLoad;
        internal Func<Sr6CreationFinalizationReceipt, Sr6CreationFinalizationReceipt>? FinalReceiptOverride;
        private void Background() => Require(!ReferenceEquals(SynchronizationContext.Current, ui), "SR6 Core call blocked the UI context.");
        public CharacterCreationFoundationResult<Sr6CreationFoundationState> Load(OwnerContextStamp owner, CharacterWorkspaceId id)
        {
            Background();
            if (FailNextLoad)
            {
                FailNextLoad = false;
                return new(CharacterCreationFoundationOutcomes.Blocked, null, [Sr6CreationFoundationBlockers.StaleBinding]);
            }
            var result = actual.Load(owner, id); AfterLoad?.Invoke(); return result;
        }
        public CharacterCreationFoundationResult<Sr6CreationFoundationPreview> Preview(OwnerContextStamp owner,
            Sr6CreationFoundationBinding binding, Sr6CreationFoundationSelection selection)
        { Background(); var result = actual.Preview(owner, binding, selection); AfterPreview?.Invoke(); return result; }
        public CharacterCreationFoundationResult<Sr6CreationCharacterProjection> ProjectCharacter(OwnerContextStamp owner,
            Sr6CreationFoundationBinding binding)
        { Background(); return actual.ProjectCharacter(owner, binding); }
        public CharacterCreationFoundationResult<Sr6CreationFinalizationReview> ReviewFinalization(OwnerContextStamp owner,
            Sr6CreationFoundationBinding binding)
        { Background(); var result = actual.ReviewFinalization(owner, binding); AfterFinalReview?.Invoke(); return result; }
        public CharacterCreationFoundationResult<Sr6CreationFinalizationCommit> ConfirmFinalization(OwnerContextStamp owner,
            Sr6CreationFinalizationRequest request)
        { Background(); FinalConfirms++; var result = actual.ConfirmFinalization(owner, request); AfterFinalConfirm?.Invoke(); return result; }
        public CharacterCreationFoundationResult<Sr6CreationFinalizationReceipt> LoadFinalization(OwnerContextStamp owner, CharacterWorkspaceId id)
        {
            Background(); FinalLoads++;
            var result = actual.LoadFinalization(owner, id);
            if (result.Value is { } receipt && FinalReceiptOverride is { } transform) result = result with { Value = transform(receipt) };
            AfterFinalLoad?.Invoke();
            return result;
        }
        public CharacterCreationFoundationResult<Sr6CreationFoundationCommit> Confirm(OwnerContextStamp owner, Sr6CreationFoundationConfirmRequest request)
        { Background(); Confirms++; var result = actual.Confirm(owner, request); AfterConfirm?.Invoke(); return result; }
    }
}
