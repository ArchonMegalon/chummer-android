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
            Guid first = new("00000000-0000-0000-0000-000000000001");
            Guid second = new("00000000-0000-0000-0000-000000000002");
            CharacterCareerLifestyleMaintenanceEntry Home(Guid id) =>
                new(id, "Home", new(id, option.OptionId, "Home", "Standard", "month", 1, 100m, 0,
                    false, false, 1, 1, 1, 0, "Seattle", "", "", []), 100m, null);
            var state = new CharacterCareerLifestyleMaintenanceState([option], [Home(second), Home(first)], 0)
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
            string ActionText(string action, Guid id) => Field<Button>($"maintenance-{action}-{id:D}").Text;
            Require(ActionText("edit", first) == "Edit #1 · Home" && ActionText("edit", second) == "Edit #2 · Home"
                && ActionText("delete", first) != ActionText("delete", second)
                && ActionText("delete", second).EndsWith("#2 · Home", StringComparison.Ordinal),
                "Identical saved lifestyle names must have distinct, instance-bound actions.");
            await Click($"edit-{second:D}");
            var edited = (CareerLifestyleMaintenanceDraft)typeof(CareerLifestyleMaintenancePage)
                .GetField("_draft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!;
            Require(edited.LifestyleId == second && Field<Entry>("maintenance-name").Text == "Home"
                && MinimalVisible(editor).OfType<Label>().Any(label => label.Text == "#2 · Home"),
                "Editing the second Home changed its saved name or lost its identity.");
            await Click("draft-cancel");
            await VerifyDuplicateLifestyleReviewsAsync(coordinator, screen, first, second);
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

    private static async Task VerifyDuplicateLifestyleReviewsAsync(RunnerSessionCoordinator coordinator,
        CareerLifestyleMaintenanceScreen screen, Guid first, Guid second)
    {
        // Render local projections only. No synthetic command is dispatched.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var entry = screen.Entry;
        var workspace = entry.Runner.WorkspaceId;
        var editor = new CareerLifestyleMaintenancePage(coordinator, entry);
        var deletion = new CharacterCareerLifestyleMaintenancePreview(
            new(new(workspace, Guid.NewGuid(), second, CharacterCareerLifestyleMaintenanceKind.Delete, "basic", "Home"),
                new("owner", workspace, entry.Runner.SavedRevision, "", "", "", "", "")),
            new(Guid.NewGuid(), "Basic", "Test", "1", "Home", 100, 100, 1, null, false), "");
        typeof(CareerLifestyleMaintenancePage).GetField("_screen", flags)!.SetValue(editor, screen);
        typeof(CareerLifestyleMaintenancePage).GetField("_review", flags)!.SetValue(editor,
            new CareerLifestyleMaintenanceReview(screen, deletion));
        MinimalRender(editor);
        Require(MinimalVisible(editor).OfType<Label>().Any(label => label.Text == "#2 · Home")
            && MinimalVisible(editor).OfType<Button>().Any(b => b.AutomationId == "sr5-career-lifestyle-maintenance-confirm"),
            "The deletion review lost the original lifestyle number.");

        CharacterLifestyleSummary Summary(Guid id, string name = "Home") => new(name, "Basic", "Test", 100, 1)
        {
            IncrementState = new(id, 1, CharacterLifestyleIncrementUnit.Month, true, 500, true, 100, true, "Basic")
        };
        var list = new CareerLifestylesPage(coordinator, entry);
        var payment = new CareerLifestylePaymentScreen(entry, null);
        var chosen = Summary(second);
        var single = Summary(Guid.NewGuid(), "Flat");
        var saved = new CareerLifestylesScreen(entry, new(3, [Summary(first), chosen, single]));
        typeof(CareerLifestylesPage).GetField("_screen", flags)!.SetValue(list, saved);
        typeof(CareerLifestylesPage).GetField("_payment", flags)!.SetValue(list, payment);
        MinimalRender(list);
        string Review(Guid id) => MinimalVisible(list).OfType<Button>().Single(b =>
            b.AutomationId == $"sr5-career-lifestyle-payment-review-{id:D}").Text;
        Require(Review(first).EndsWith("#1 · Home", StringComparison.Ordinal)
            && Review(second).EndsWith("#2 · Home", StringComparison.Ordinal)
            && Review(single.IncrementState!.LifestyleId) == Sr5CareerFlowStrings.Text("Review one interval payment"),
            "Reordering changed the payment labels or numbered a unique lifestyle.");
        var preview = new CharacterCareerLifestylePaymentPreview(
            new(new(workspace, Guid.NewGuid(), second, new DateTime(2080, 1, 1)),
                new("owner", workspace, entry.Runner.SavedRevision, "", "", "", "")),
            new(chosen.IncrementState!, new(CharacterLifestyleIncrementAction.IncreaseCareer, 2, -100, true),
                400, Guid.NewGuid()), "");
        typeof(CareerLifestylesPage).GetField("_review", flags)!.SetValue(list,
            new CareerLifestylePaymentReview(payment, preview));
        MinimalRender(list);
        Require(MinimalVisible(list).OfType<Label>().Any(label => label.Text == "#2 · Home")
            && MinimalVisible(list).OfType<Button>().Any(b => b.AutomationId == "sr5-career-lifestyle-payment-confirm"),
            "The payment review identified only the shared base lifestyle.");

        // Hold the real follow-up read. Only the displayed resolution is synthetic.
        var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
            .GetField("_workspaceActivationGate", flags)!.GetValue(coordinator)!;
        var receipt = new CharacterCareerLifestylePaymentReceipt(preview.Command, preview.Quote,
            "command", entry.Runner.SavedRevision, "after", "previous", "receipt");
        Require(gate.Wait(0), "The lifestyle read gate must be idle before the check.");
        try
        {
            foreach (var (result, expected) in new (CareerLifestylePaymentResolution, string?)[]
            {
                (new(CareerLifestylePaymentStatus.Saved, entry, null, receipt), "saved"),
                (new(CareerLifestylePaymentStatus.Saved, entry, null), null),
                (new(CareerLifestylePaymentStatus.NotApplied, entry, null), "not-applied")
            })
            {
                using var read = new CancellationTokenSource();
                var pending = (Task)typeof(CareerLifestylesPage).GetMethod("CompleteAsync", flags)!
                    .Invoke(list, [result, (Func<bool>)(() => true), read.Token])!;
                try
                {
                    var visible = MinimalVisible(list).ToArray();
                    var outcomes = visible.OfType<Label>().Where(label => label.AutomationId is
                        "sr5-career-lifestyle-payment-saved" or "sr5-career-lifestyle-payment-not-applied").ToArray();
                    Require(!pending.IsCompleted && visible.OfType<ActivityIndicator>().Any(x => x.IsRunning)
                        && !visible.OfType<Button>().Any(b => b.AutomationId == "sr5-career-lifestyle-payment-confirm")
                        && !visible.OfType<Label>().Any(l => l.Text == "#2 · Home")
                        && (expected is null ? outcomes.Length == 0 : outcomes.Length == 1
                            && outcomes[0].AutomationId == "sr5-career-lifestyle-payment-" + expected),
                        "A pending reload kept a payable quote or lost the verified lifestyle result.");
                }
                finally
                {
                    read.Cancel();
                    await pending.WaitAsync(TimeSpan.FromSeconds(10));
                }
            }
        }
        finally { gate.Release(); }
        IssuedPageLifecycle(list, "OnDisappearing");
        Require(!MinimalVisible(list).OfType<Label>().Any(l => l.AutomationId == "sr5-career-lifestyle-payment-not-applied"),
            "A departed page kept the last lifestyle result.");
    }

    private static void RequireCareerSkillGroupChoiceDisplay(NativeRewardRuntime runtime)
    {
        // Generate coherent blocked states through Core, including its -1 sentinel;
        // never manufacture a negative price or an impossible negative rating.
        var input = new CharacterCareerSkillGroupAdvanceInput(
            new(Guid.NewGuid()), Created: true,
            RulesetId: CharacterCareerSkillGroupAdvanceRules.RulesetId,
            TargetOwnedByCharacter: true, MemberProjectionIsExact: true,
            Name: "Close Combat", BasePoints: 2, KarmaPoints: 1,
            RatingMaximum: 6, AvailableKarma: 40, Disabled: false, Broken: false,
            Settings: new(5, 5),
            Members:
            [
                new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), 3, true, "Physical Active"),
                new(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"), 3, true, "Physical Active")
            ],
            Modifiers: [], RawSourceState: "<skills />", RawRuleState: "<settings />");
        var quotes = new List<CharacterCareerSkillGroupAdvanceQuote>();
        Add(input, CharacterCareerSkillGroupAdvanceBlocker.None, 20);
        Add(input with { AvailableKarma = 0 }, CharacterCareerSkillGroupAdvanceBlocker.InsufficientKarma, 20);
        Add(input with { RatingMaximum = 3 }, CharacterCareerSkillGroupAdvanceBlocker.AtMaximum, -1);
        Add(input with { BasePoints = 1, KarmaPoints = 0, RatingMaximum = 3 },
            CharacterCareerSkillGroupAdvanceBlocker.AtMaximum, -1);
        Add(input with { Disabled = true }, CharacterCareerSkillGroupAdvanceBlocker.Disabled, -1);
        Add(input with { Broken = true }, CharacterCareerSkillGroupAdvanceBlocker.Broken, 20);
        Add(input with { MemberProjectionIsExact = false },
            CharacterCareerSkillGroupAdvanceBlocker.InvalidMemberProjection, 20);
        Add(input with { Created = false }, CharacterCareerSkillGroupAdvanceBlocker.NotCareerCharacter, 20);
        Add(input with { RulesetId = "sr6" }, CharacterCareerSkillGroupAdvanceBlocker.UnsupportedRuleset, 20);
        Add(input with { TargetOwnedByCharacter = false }, CharacterCareerSkillGroupAdvanceBlocker.ForeignTarget, 20);
        Add(input, CharacterCareerSkillGroupAdvanceBlocker.None, 20);
        Add(input with { Settings = new(0, 0), AvailableKarma = 0 },
            CharacterCareerSkillGroupAdvanceBlocker.None, 0);
        var choices = new CareerSkillGroupAdvanceEditorState(runtime.Id,
            runtime.Coordinator.State.ContentRevision, quotes, 0);

        var englishBlockers = new HashSet<string>(StringComparer.Ordinal);
        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        string Number(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            foreach (string locale in new[] { "en", "de", "es" })
            {
                System.Globalization.CultureInfo.CurrentUICulture = new(locale);
                var choose = new Sr5CareerSkillGroupWizardPage(runtime.Coordinator, choices);
                // Isolate rendering and selection recovery from checkpoint IO.
                // No review/apply handler or durable recovery is simulated here.
                typeof(Sr5CareerSkillGroupWizardPage).GetField("_checkpointLoaded",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(choose, true);
                var picker = (Picker)typeof(Sr5CareerSkillGroupWizardPage).GetField("_groups",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(choose)!;
                picker.SelectedIndex = -1;
                for (int step = 0; step <= quotes.Count; step++)
                {
                    int index = step % quotes.Count;
                    picker.SelectedIndex = index;
                    var quote = quotes[index];
                    var labels = MinimalVisible(choose).OfType<Label>().ToArray();
                    var cost = labels.Single(x => x.AutomationId == "sr5-career-skill-group-cost").Text;
                    var rating = labels.Single(x => x.AutomationId == "sr5-career-skill-group-rating").Text;
                    var blocker = labels.Single(x => x.AutomationId == "sr5-career-skill-group-blocker").Text;
                    var review = MinimalVisible(choose).OfType<Button>()
                        .Single(x => x.AutomationId == "sr5-career-skill-group-review");
                    string choice = (string)picker.ItemsSource[index]!;
                    Require(review.IsEnabled == quote.CanAdvance,
                        "Skill-group selection did not restore or block review according to Core.");
                    Require(Sr5CareerSkillGroupDraft.TryCreate(choices, quote, Guid.NewGuid(), Guid.NewGuid(),
                        new DateTime(2026, 12, 19, 12, 0, 0), out var draft, out _) == quote.CanAdvance,
                        "Skill-group review admission disagreed with the rendered Core choice.");
                    if (quote.CanAdvance)
                    {
                        Require(draft.IsExact() && draft.Quote.KarmaCost == quote.KarmaCost,
                            "A valid free/paid review changed the authoritative cost or exact bindings.");
                        Require(cost == Sr5CareerFlowStrings.Format("Cost {0} Karma · available {1} · after {2}",
                            Number(quote.KarmaCost), Number(quote.AvailableKarma),
                            Number(quote.AvailableKarma - quote.KarmaCost))
                            && string.IsNullOrEmpty(blocker),
                            "A valid free/paid choice lost its exact cost, balance or review eligibility.");
                        Require(choice == Sr5CareerFlowStrings.Format("{0} · {1} → {2} · {3} Karma",
                            quote.Name, Number(quote.GroupRating), Number(quote.TargetGroupRating), Number(quote.KarmaCost))
                            && rating.Contains("→", StringComparison.Ordinal),
                            "A valid choice lost its target rating or purchase label after a blocked selection.");
                    }
                    else
                    {
                        string expectedCost = quote.KarmaCost < 0
                            ? Sr5CareerFlowStrings.Text("Karma cost unavailable")
                            : Sr5CareerFlowStrings.Format("Cost {0} Karma · available {1}",
                                Number(quote.KarmaCost), Number(quote.AvailableKarma));
                        if (locale == "en") englishBlockers.Add(blocker);
                        Require(cost == expectedCost
                            && !string.IsNullOrWhiteSpace(blocker)
                            && (locale == "en" || !englishBlockers.Contains(blocker)),
                            "A blocked choice exposed a sentinel price/projected balance or hid its localized reason.");
                        Require(choice == Sr5CareerFlowStrings.Format("blocked · {0}", quote.Name)
                            && !rating.Contains("→", StringComparison.Ordinal)
                            && rating == Sr5CareerFlowStrings.Format("Group {0} · cost rating {1} · maximum {2}",
                                Number(quote.GroupRating), Number(quote.CostRating), Number(quote.RatingMaximum)),
                            "A blocked choice advertised an unavailable target as purchasable.");
                    }
                }
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = culture;
        }

        void Add(CharacterCareerSkillGroupAdvanceInput value,
            CharacterCareerSkillGroupAdvanceBlocker expectedBlocker, int expectedCost)
        {
            value = value with { Identity = new(Guid.NewGuid()) };
            Require(CharacterCareerSkillGroupAdvanceRules.TryCreateQuote(value, out var quote)
                && CharacterCareerSkillGroupAdvanceRules.IsCoherent(quote)
                && quote.Blocker == expectedBlocker && quote.KarmaCost == expectedCost
                && quote.TargetGroupRating >= 0 && quote.TargetCostRating >= 0,
                "SETUP: skill-group display cases must be reachable coherent Core quotes.");
            quotes.Add(quote);
        }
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
            RequireCareerSkillGroupChoiceDisplay(runtime);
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
