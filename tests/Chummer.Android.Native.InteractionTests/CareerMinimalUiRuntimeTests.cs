using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Maui;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerEntryFailureAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var priorApp = Application.Current;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            using var account = new ActualAccountFixture();
            await account.Account.InitializeAsync();
            ObservedCareerQualityWorkspace? quality = null;
            await using var runtime = new NativeRewardRuntime(contentRoot,
                linkedOwners: account.Owner, accountService: account.Account,
                careerQualityWorkspaceFactory: client => quality = new(
                    new AndroidCareerQualityAtomicWorkspace(client)));
            BuildPage? page = null;
            try
            {
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync();
                var before = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                page = new BuildPage(runtime.Coordinator);
                var shell = new Shell();
                shell.Items.Add(new ShellContent { Content = page });
                var scroll = (ScrollView)page.Content!;
                scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                window.Page = shell;
                await ui.DrainDispatchedAsyncVoidAsync();
                using var alerts = new IssuedPageAlerts(page, window);
                IssuedPageLifecycle(page, "OnDisappearing");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(alerts.Titles.Count == 0, "SETUP: Career appearance failed before the tested click.");
                Require(ReferenceEquals(Shell.Current?.CurrentPage, page), "SETUP: Career page is not current.");

                // Use the registered Android adapter and exact local client, not
                // a fabricated null snapshot. This intentionally incomplete
                // fixture has no exact metatype GUID and must remain denied.
                for (int click = 1; click <= 2; click++)
                {
                    var button = MinimalVisible(page).OfType<Button>().Single(x =>
                        x.AutomationId == "build-career-quality");
                    await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(quality!.Reads == click && quality.Writes == 0,
                        "Failed Career entry replayed a read or attempted a mutation.");
                    Require(alerts.Titles.Count == click && alerts.Messages.Count == click
                        && alerts.Messages[^1] == "Exact SR5 quality authority is unavailable for this dossier.",
                        "Unavailable quality authority must remain visible without escaping the button handler.");
                    Require(ReferenceEquals(Shell.Current?.CurrentPage, page)
                        && page.Navigation.NavigationStack.Count == 1,
                        "Unavailable authority opened an editor or left the Career page.");
                    RequireSameRewardDocument(before,
                        new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                }
                ui.AssertHealthy();
                Console.WriteLine("PASS Career entry: actual quality button, local capability denial contained, explicit retry available, no automatic replay/mutation, cold saved runner unchanged");
            }
            finally
            {
                if (page is not null) IssuedPageLifecycle(page, "OnDisappearing");
                quality?.Dispose();
                app.CloseWindow(window);
                Application.Current = priorApp!;
            }
        });
        await RunCareerFamilyEntryLifetimeAsync(contentRoot);
    }

    private static async Task RunCareerFamilyEntryLifetimeAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync();
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var before = store.Get(runtime.Id).Value!;
            var loaded = await new RunnerSessionSr5CareerWizardPhoneAuthority(runtime.Coordinator).LoadAsync();
            Require(loaded.IsReady, "SETUP: real Career family authority unavailable.");
            var session = new Sr5CareerWizardDesktopSession();
            session.Bind(loaded.Snapshot!);
            string? originalSelection = session.State.SelectedActionId;
            var checkpoints = new Sr5CareerWizardPhoneCheckpointStore(
                new PreferencesSr5CareerWizardPhoneCheckpointBackend());
            checkpoints.Clear();
            var family = new Sr5CareerActionFamilyPage(runtime.Coordinator, session, checkpoints,
                Sr5CareerWizardFamilyIds.Calendar, runtime.Coordinator.State.DisplayOwnerContext);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(family, animated: false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(family, window);
            await alerts.PreflightAsync();
            try
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(family, "OnAppearing")));
                Button CalendarButton() => MinimalVisible(family).OfType<Button>()
                    .Single(x => x.AutomationId == "sr5-career-action-calendar");
                async Task Click(Button button)
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                void Unchanged(string scenario)
                {
                    Require(checkpoints.Read().Status == Sr5CareerWizardPhoneCheckpointReadStatus.Empty
                        && session.State.SelectedActionId == originalSelection && alerts.Titles.Count == 0,
                        scenario + ": stale entry wrote a checkpoint/selection or displayed an alert.");
                    RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                }
                var retained = CalendarButton();
                long appearance = IssuedPageField<long>(family, "_appearanceGeneration");
                foreach (bool modal in new[] { false, true })
                {
                    var cover = new ContentPage();
                    if (modal) await navigation.Navigation.PushModalAsync(cover, animated: false);
                    else await navigation.PushAsync(cover, animated: false);
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(IssuedPageField<long>(family, "_appearanceGeneration") == appearance
                        && IssuedPageField<int>(family, "_subscribed") != 0,
                        "SETUP: isolate navigation/modal admission from lifecycle notifications.");
                    await Click(retained);
                    Require(navigation.Navigation.NavigationStack.Count == (modal ? 2 : 3)
                        && ReferenceEquals(navigation.CurrentPage, modal ? family : cover)
                        && navigation.Navigation.ModalStack.Count == (modal ? 1 : 0)
                        && (!modal || ReferenceEquals(navigation.Navigation.ModalStack.Last(), cover)),
                        "Covered Career row opened another destination.");
                    Unchanged(modal ? "modal" : "navigation");
                    if (modal) await navigation.Navigation.PopModalAsync(animated: false);
                    else await navigation.PopAsync(animated: false);
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                IssuedPageLifecycle(family, "OnDisappearing");
                await Click(retained);
                Require(navigation.Navigation.NavigationStack.Count == 2, "Departed row opened an editor.");
                Unchanged("departed");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(family, "OnAppearing")));
                await Click(retained);
                Require(navigation.Navigation.NavigationStack.Count == 2, "Old appearance row opened an editor.");
                Unchanged("old appearance");

                await Click(CalendarButton());
                Require(navigation.CurrentPage is Sr5DowntimeCalendarWizardPage
                    && navigation.Navigation.NavigationStack.Count == 3
                    && checkpoints.Read().Status == Sr5CareerWizardPhoneCheckpointReadStatus.Ready
                    && session.State.SelectedActionId == Sr5CareerWizardActionIds.ManageCalendarEntry
                    && alerts.Titles.Count == 0,
                    "Current Career row must still persist its selection and open the real Calendar page once.");
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                ui.AssertHealthy();
                Console.WriteLine("PASS Career family entry: covered/departed/old-appearance callbacks leave selection, checkpoint and runner unchanged; fresh Calendar entry remains usable.");
            }
            finally
            {
                IssuedPageLifecycle(family, "OnDisappearing");
                checkpoints.Clear();
            }
        });
    }

    private sealed class ObservedCareerQualityWorkspace(AndroidCareerQualityAtomicWorkspace inner)
        : ICareerQualityAtomicWorkspace, IOwnerBoundCareerQualityAtomicWorkspace, IDisposable
    {
        internal int Reads { get; private set; }
        internal int Writes { get; private set; }
        public ICareerQualityAtomicWorkspace ForOwner(OwnerContextStamp expectedOwner)
            => new Bound(this, inner.ForOwner(expectedOwner));
        private sealed class Bound(ObservedCareerQualityWorkspace parent, ICareerQualityAtomicWorkspace workspace)
            : ICareerQualityAtomicWorkspace
        {
            public Task<CareerQualityAuthoritySnapshot?> ReadAsync(CharacterWorkspaceId id, CancellationToken ct)
            {
                parent.Reads++;
                return workspace.ReadAsync(id, ct);
            }
            public Task<CareerQualityAtomicCommitResult?> CommitAsync(CharacterCareerQualityPlan plan, CancellationToken ct)
                => parent.CommitAsync(plan, ct);
            public Task<CareerQualityAtomicCorrectionResult?> CorrectAsync(CharacterCareerQualityCorrectionPlan plan, CancellationToken ct)
                => parent.CorrectAsync(plan, ct);
        }
        public Task<CareerQualityAuthoritySnapshot?> ReadAsync(CharacterWorkspaceId id, CancellationToken ct)
        {
            Reads++;
            return inner.ReadAsync(id, ct);
        }
        public Task<CareerQualityAtomicCommitResult?> CommitAsync(CharacterCareerQualityPlan plan, CancellationToken ct)
        {
            Writes++;
            throw new InvalidOperationException("Read-only entry must never commit a quality.");
        }
        public Task<CareerQualityAtomicCorrectionResult?> CorrectAsync(CharacterCareerQualityCorrectionPlan plan, CancellationToken ct)
        {
            Writes++;
            throw new InvalidOperationException("Read-only entry must never correct a quality.");
        }
        public void Dispose() => inner.Dispose();
    }

    private static void VerifyLifestyleGuidance(RunnerSessionCoordinator coordinator,
        CareerLifestylesScreen screen, string locale)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var (field, renew, payment) = locale switch
        {
            "de-AT" => ("Mitbewohner", "Verlängern", "Zahlung"),
            "es-MX" => ("compañeros de piso", "renovar", "pago"),
            _ => ("roommates", "renew", "payment")
        };
        Require(coordinator.CareerLifestylesEntryDetail.Contains(payment, StringComparison.OrdinalIgnoreCase),
            "Career list has no localized payment guidance in " + locale);
        var editor = new CareerLifestyleMaintenancePage(coordinator, screen.Entry);
        string Failure(string reason)
        {
            var failed = new CareerLifestyleMaintenanceScreen(screen.Entry, null, null, reason);
            typeof(CareerLifestyleMaintenancePage).GetField("_screen", flags)!.SetValue(editor, failed);
            MinimalRender(editor);
            string text = MinimalVisibleText(editor);
            Require(!text.Contains(reason) && !text.Contains("private-detail")
                && !Regex.IsMatch(text, @"\b(Core|authority|journal|admission)\b"),
                "Lifestyle guidance exposed a diagnostic in " + locale);
            return text;
        }

        string form = Failure("creation-lifestyles-private-detail");
        Require(form.Contains(field), "Missing localized lifestyle form guidance in " + locale);
        Require(Failure("lifestyle_maintenance_interval_count_read_only").Contains(renew),
            "An interval change must lead to renewal in " + locale);
        Require(Failure("private-detail") != form, "An unknown error was treated as a form validation error.");
        Require(Failure("lifestyle_maintenance_journal_unavailable") != form,
            "Missing payment history must not suggest changing form fields.");

        var list = new CareerLifestylesPage(coordinator, screen.Entry);
        typeof(CareerLifestylesPage).GetField("_screen", flags)!.SetValue(list, screen);
        MinimalRender(list);
        var notice = MinimalVisible(list).OfType<Label>().Single(x =>
            x.AutomationId == "sr5-career-lifestyles-payment-unavailable");
        Require(notice.Text.Contains(payment, StringComparison.OrdinalIgnoreCase)
            && !Regex.IsMatch(notice.Text, @"\b(Core|authority|journal|admission)\b"),
            "Missing localized payment guidance in " + locale);
    }

    private static async Task VerifyLifestyleNumberEditsAsync(IssuedPageUiContext ui,
        RunnerSessionCoordinator coordinator, CareerSocialEntry entry)
    {
        const string prefix = "sr5-career-lifestyle-";
        var editor = new CareerLifestyleMaintenancePage(coordinator, entry);
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(editor, animated: false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(editor, window);
        await alerts.PreflightAsync();
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(editor, "OnAppearing")));
            // Only the displayed options are synthetic. Invalid input must stay in
            // the editor without asking for a quote or touching the saved runner.
            var option = new CharacterCreationLifestyleCatalogOption("basic", Guid.NewGuid(), "Basic",
                100, 1, 1m, 1, 0m, 0m, 0m, 1, 3, 1, 3, 1, 3, true, "month", "Test", "1",
                [], true, true, [], [], "option");
            var state = new CharacterCareerLifestyleMaintenanceState([option], [], 0)
            {
                Authority = new("test", "sr5", "test", [option], [], 0, false, [], [], true,
                    "source", "profile", "policy", "runtime", "authority")
            };
            var screen = new CareerLifestyleMaintenanceScreen(entry, null, state, null);
            typeof(CareerLifestyleMaintenancePage).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(editor, screen);
            MinimalRender(editor);
            T Field<T>(string id) where T : View =>
                MinimalVisible(editor).OfType<T>().Single(x => x.AutomationId == prefix + id);
            async Task Click(string id)
            {
                var button = Field<Button>("maintenance-" + id);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            await Click("add");
            var prior = Field<Entry>("maintenance-percentage");
            prior.Text = "92.50";
            Field<Entry>("maintenance-roommates").Text = "";
            Field<Picker>("maintenance-tier").SelectedIndex = 0;
            prior.Text = "10";
            Require(Field<Entry>("maintenance-percentage").Text == "92.50" &&
                Field<Entry>("maintenance-roommates").Text == "", "Tier selection replaced a number or admitted a retired field.");
            Field<Entry>("maintenance-roommates").Text = "2";
            Field<Entry>("area").Text = "";
            await Click("review");
            Require(Field<Entry>("area").Text == "" && Field<Entry>("maintenance-roommates").Text == "2"
                && MinimalVisibleText(editor).Contains(Sr5CareerFlowStrings.Text(
                    "Enter whole numbers for area, comforts, security and bonus lifestyle points.")),
                "An unfinished source field reached review or became a synthetic number.");
            Field<Entry>("area").Text = "1";
            MinimalRender(editor);
            var draft = (CareerLifestyleMaintenanceDraft)typeof(CareerLifestyleMaintenancePage)
                .GetField("_draft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!;
            Require(draft.Configuration?.Area == 1 && draft.Percentage == 92.5m && draft.Roommates == 2,
                "The typed draft lost the corrected inputs.");
            await Click("draft-cancel");
            await Click("add");
            Require(Field<Entry>("maintenance-percentage").Text == "100" &&
                Field<Entry>("maintenance-roommates").Text == "0", "A new lifestyle inherited cancelled edits.");
            ui.AssertHealthy();
        }
        finally { IssuedPageLifecycle(editor, "OnDisappearing"); }
    }

    internal static async Task RunCareerMinimalUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var runtime = new NativeRewardRuntime(contentRoot);
            await runtime.LoadRunnerAsync();
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var before = store.Get(runtime.Id).Value!;
            var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                ?? throw new InvalidOperationException("Missing saved Career entry.");
            var lifestyles = await runtime.Coordinator.LoadCareerLifestylesAsync(entry, CancellationToken.None)
                ?? throw new InvalidOperationException("Saved lifestyle section unavailable.");
            await VerifyLifestyleNumberEditsAsync(ui, runtime.Coordinator, entry);
            CultureInfo prior = CultureInfo.CurrentUICulture;
            try
            {
                foreach (var (locale, heading, open, quality) in new[]
                {
                    ("en-GB", "Career", "Open Career", "Change a quality"),
                    ("de-AT", "Karriere", "Karriere öffnen", "Vor- oder Nachteil ändern"),
                    ("es-MX", "Carrera", "Abrir Carrera", "Cambiar una cualidad")
                })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                    VerifyLifestyleGuidance(runtime.Coordinator, lifestyles, locale);
                    var dashboard = new BuildPage(runtime.Coordinator);
                    MinimalRender(dashboard);
                    var name = MinimalVisible(dashboard).OfType<Label>().Single(x =>
                        x.AutomationId == "build-career-runner-name");
                    Require(name.Text.Contains("Native reward runner"), "Career sheet lost the runner's name.");
                    string dashboardText = MinimalVisibleText(dashboard);
                    Require(dashboardText.Contains(heading) && dashboardText.Contains(open)
                        && dashboardText.Contains(quality), "Career landing copy is not localized: " + locale);
                    Require(!Regex.IsMatch(dashboardText,
                        "InternalId|SourceId|Core|atomic|four-revision|Direct deep link|Source-bound|Exact chassis"),
                        "Career landing still exposes implementation jargon: " + locale);
                    foreach (string id in new[] { "build-sr5-career-wizard", "build-career-quality",
                        "build-career-skill-group", "build-career-specialization", "build-career-commerce",
                        "build-career-vehicle-workshop" })
                        Require(MinimalVisible(dashboard).OfType<Button>().Single(x => x.AutomationId == id).IsEnabled,
                            "Copy polish removed or disabled a Career destination: " + id);
                    MinimalRequireNoMachineValues(dashboard);

                    var page = new Sr5CareerWizardPage(runtime.Coordinator);
                    await MinimalPrepareAsync(page);
                    var selection = typeof(Sr5CareerWizardPage).GetField("_navigation",
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page) as CareerSocialEntry
                        ?? throw new InvalidOperationException("Career has no active runner selection.");
                    Require(selection.Runner.WorkspaceId == runtime.Id
                        && runtime.Coordinator.IsSr5CareerWizardNavigationCurrent(selection),
                        "Career opened for a different runner.");
                    Require(MinimalVisibleText(page).Contains(runtime.Coordinator.CareerLifestylesEntryDetail),
                        "Missing Lifestyle entry guidance in " + locale);
                    foreach (var render in new[] { "initial", "refresh" })
                    {
                        if (render == "refresh") MinimalRender(page);
                        Require(!MinimalVisible(page).Any(x => x.AutomationId is
                            "sr5-career-wizard-binding" or "sr5-career-wizard-details-toggle"),
                            "Career exposed runner diagnostics on " + render);
                        MinimalRequireNoMachineValues(page);
                        var routes = MinimalVisible(page).OfType<Button>().ToList();
                        var table = routes.Single(button => button.AutomationId == "sr5-career/table");
                        var rewards = routes.Single(button => button.AutomationId == "sr5-career-action-after-run");
                        Require(table.IsEnabled && rewards.IsEnabled && routes[0] == table && routes[1] == rewards,
                            $"Career should open with Table and After Run on {render} in {locale}.");
                        foreach (var family in Sr5CareerWizardPhoneCatalog.Families)
                            Require(routes.Count(button => button.AutomationId == family.RouteId) == 1,
                                $"Missing or duplicate Career family {family.FamilyId} on {render} in {locale}.");
                        Require(routes.Single(button => button.AutomationId == "sr5-career-action-after-run-governed").IsEnabled,
                            "Career removed the recorded result action.");
                    }
                }
            }
            finally { CultureInfo.CurrentUICulture = prior; }
            RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
        });
        Console.WriteLine("PASS Career minimal UI: EN/DE/ES player copy, lifestyle guidance, six destinations, exact runner selection, hidden diagnostics, unchanged saved runner");
    }
}
