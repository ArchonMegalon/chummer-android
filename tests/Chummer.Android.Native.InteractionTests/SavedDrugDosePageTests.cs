using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunSavedDrugDosePageAsync(string contentRoot)
    {
        const string emptyText = "No saved dose uses or custom-drug stock. Open Career to manage custom drugs.";
        const string usageGuidance = "For current dice pools and limits, open Local play.";
        DrugDosePlayDisplayTests.Run();
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var priorCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                var owners = new ControlledLinkedOwner();
                var stockService = DispatchProxy.Create<ICharacterCareerCustomDrugPurchaseService, SavedDoseStockCatalogProbe>();
                var stock = (SavedDoseStockCatalogProbe)(object)stockService;
                await using var runtime = new NativeRewardRuntime(contentRoot, durablePlay: true, runContacts: true,
                    linkedOwners: owners, dosePurchases: stockService);
                await runtime.Coordinator.InitializeAsync();
                // This runner has no purchase inventory. The synthetic Core response below
                // isolates Android routing; Core's own tests own persisted lifecycle validity.
                var runner = XElement.Parse(await CreateRunContactImportAsync(contentRoot, Guid.NewGuid(), Guid.NewGuid()));
                runner.Element("drugs")?.Remove();
                await runtime.LoadRunnerAsync(runner.ToString(SaveOptions.DisableFormatting));
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var entry = runtime.Coordinator.CaptureCareerSocialEntry()!;
                Require(entry is not null, "Saved SR5 runner did not activate.");
                await VerifyBusySavedDrugDoseEntryAsync(runtime, owners, ui);
                var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.Playtime);
                var navigation = new NavigationPage(parent);
                Task Appear(NativePageBase page) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                async Task Click(Button button)
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                Button Find(Page page, string id) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == id);
                string[] Labels(Page page) => IssuedElements(page).OfType<Label>().Select(x => x.Text ?? "").ToArray();
                await Appear(parent);
                var doseEntry = Find(parent, "sr5-local-play-drug-dose");
                var actionGate = (NativePageActionGate)typeof(NativePageBase)
                    .GetField("_actionGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(parent)!;
                Require(actionGate.TryClaim(), "The test must hold the real page action gate.");
                try
                {
                    await Click(doseEntry);
                    Require(navigation.CurrentPage == parent && doseEntry.IsEnabled,
                        "A busy page must keep Saved Doses available for a later tap.");
                }
                finally { actionGate.Release(); }
                await Click(doseEntry);
                Require(navigation.CurrentPage is Sr5DrugDoseReviewPage, "Normal Play entry must open Saved Doses.");
                IssuedPageLifecycle(parent, "OnDisappearing");
                var page = (Sr5DrugDoseReviewPage)navigation.CurrentPage;

                var clientField = typeof(RunnerSessionCoordinator).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var originalClient = (IChummerClient)clientField.GetValue(runtime.Coordinator)!;
                var proxy = DispatchProxy.Create<ISavedDoseProjectionClient, SavedDoseProjectionProbe>();
                var probe = (SavedDoseProjectionProbe)(object)proxy;
                probe.Inner = originalClient;
                probe.Owner = entry.Owner;
                probe.Workspace = runtime.Id;
                clientField.SetValue(runtime.Coordinator, proxy);
                try
                {
                    if (!Sr5DrugDoseReviewContract.SavedStatusAvailable)
                    {
                        await Appear(page);
                        await page.CompleteInitialNavigationAsync();
                        Require(probe.Reads == 0 && !Labels(page).Contains("SAVED DOSE USES"),
                            "An earlier review-only Core must not expose saved status support.");
                        Require(Labels(page).Contains("CUSTOM-DRUG STOCK") && !Labels(page).Contains(emptyText)
                            && !Labels(page).Contains("No saved dose uses.") && !Labels(page).Contains(usageGuidance)
                            && Find(page, "sr5-play-drug-dose-reload").IsEnabled,
                            "Legacy stock review must retain reload without claiming saved status is absent or available.");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        await navigation.PopAsync();
                        await VerifyEarlyEntryAsync("current");
                        return;
                    }
                    await page.CompleteInitialNavigationAsync();
                    Require(probe.Reads == 0, "Push completion before appearance must not start an unbound read.");
                    probe.Defer();
                    Task appearance = Appear(page);
                    Task attached = Task.CompletedTask;
                    try
                    {
                        await probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
                        attached = page.CompleteInitialNavigationAsync();
                        Require(IssuedElements(page).Any(x => x.AutomationId == "sr5-play-drug-dose-loading"),
                            "Actual sheet I/O must show loading.");
                        Require(probe.Reads == 1 && !attached.IsCompleted,
                            "Push completion must join the already-top appearance read without starting another.");
                    }
                    finally
                    {
                        probe.Complete();
                        await appearance;
                        await attached;
                        await ui.DrainDispatchedAsyncVoidAsync();
                    }
                    await page.CompleteInitialNavigationAsync();
                    Require(probe.Reads == 1 && runtime.Coordinator.State.ContentRevision == entry.Runner.ContentRevision
                        && runtime.Coordinator.State.SavedRevision == entry.Runner.SavedRevision,
                        "First entry after top attachment must read once without changing the saved runner.");
                    var labels = Labels(page);
                    Require(labels.Contains("Saved dose 1 · Scheduled") && labels.Contains("Night shift · Active")
                        && labels.Contains("Saved dose 3 · Expired") && labels.Contains("synthetic-active: +2"),
                        "Zero stock must not hide Core-projected saved phases, names or active contributions.");
                    Require(!labels.Any(x => x.Contains("inactive-must-not-show") || x.Contains(SavedDoseProjectionProbe.OperationId)),
                        "Inactive contributions and operation IDs must not become displayed effects or dose names.");
                    Require(labels.Contains("CUSTOM-DRUG STOCK") && labels.Contains("No custom-drug stock is saved.")
                        && !labels.Contains(emptyText), "Empty stock must remain separate from valid saved uses.");
                    foreach (string phase in new[] { "Scheduled", "Active", "Expired" })
                        Require(labels.Contains(Sr5DrugDosePlayDisplay.PhaseExplanation(phase)),
                            "Each saved phase must explain its current scope without claiming applied Play totals.");
                    Require(labels.Count(x => x == usageGuidance) == 1,
                        "Saved status must point to the separately authoritative Play sheet.");

                    stock.HasStock = true;
                    probe.Fail = true;
                    await Click(Find(page, "sr5-play-drug-dose-reload"));
                    labels = Labels(page);
                    Require(IssuedElements(page).Any(x => x.AutomationId == "sr5-play-drug-dose-status-retry")
                        && !labels.Contains("Night shift · Active"), "Failed I/O must clear old status and offer reload.");
                    Require(labels.Contains("CUSTOM-DRUG STOCK") && labels.Contains("Choose stock to inspect its recipe.")
                        && Find(page, $"sr5-play-drug-dose-select-{stock.Target:N}").IsEnabled
                        && Find(page, "sr5-play-drug-dose-reload").IsEnabled
                        && !labels.Contains(emptyText) && !labels.Contains("No saved dose uses.")
                        && !labels.Contains(usageGuidance) && !labels.Contains("No custom-drug stock is saved."),
                        "Failed status must keep good stock inspectable and reload available without absence claims or usage guidance.");

                    stock.HasStock = false;
                    await Click(Find(page, "sr5-play-drug-dose-reload"));
                    Require(IssuedElements(page).Any(x => x.AutomationId == "sr5-play-drug-dose-status-retry")
                        && !Labels(page).Contains(emptyText) && !Labels(page).Contains("No saved dose uses.")
                        && !Labels(page).Contains(usageGuidance),
                        "Empty stock must not turn failed status into a healthy empty state.");
                    probe.Fail = false;
                    // The optional projection is absent on old characters, not a read failure.
                    probe.Payload = new JsonObject();
                    await Click(Find(page, "sr5-play-drug-dose-reload"));
                    labels = Labels(page);
                    Require(labels.Count(x => x == emptyText) == 1
                        && !labels.Any(x => x is "SAVED DOSE USES" or "CUSTOM-DRUG STOCK" or "No saved dose uses."
                            or "No custom-drug stock is saved." or "Choose stock to inspect its recipe." || x == usageGuidance)
                        && !IssuedElements(page).Any(x => x.AutomationId == "sr5-play-drug-dose-status-retry")
                        && Find(page, "sr5-play-drug-dose-reload").IsEnabled,
                        "An old character without lifecycle state and readable empty stock needs one helpful empty state and reload.");

                    stock.HasStock = true;
                    await Click(Find(page, "sr5-play-drug-dose-reload"));
                    labels = Labels(page);
                    Require(labels.Contains("No saved dose uses.") && labels.Contains("Choose stock to inspect its recipe.")
                        && Find(page, $"sr5-play-drug-dose-select-{stock.Target:N}").IsEnabled
                        && !labels.Contains(emptyText) && !labels.Contains(usageGuidance),
                        "Good stock without saved uses needs recipe inspection without guidance for nonexistent uses.");

                    stock.Unavailable = true;
                    await Click(Find(page, "sr5-play-drug-dose-reload"));
                    labels = Labels(page);
                    Require(labels.Contains("The saved dose inventory could not be read. Restore its recipe and retained rules, then reopen the runner.")
                        && !labels.Contains(emptyText) && !labels.Contains("No custom-drug stock is saved.")
                        && !labels.Contains(usageGuidance) && Find(page, "sr5-play-drug-dose-reload").IsEnabled,
                        "Unreadable stock must keep its recovery explanation instead of claiming confirmed empty stock.");
                    stock.Unavailable = false;
                    stock.HasStock = false;

                    probe.Payload = SavedDoseProjectionProbe.SavedUses();
                    probe.Defer();
                    Task pending = ui.BeginAsyncVoid(() => ((IButtonController)Find(page, "sr5-play-drug-dose-reload")).SendClicked());
                    await probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await navigation.PopAsync();
                    // Deliberately complete despite cancellation, as a late I/O completion can.
                    probe.Complete();
                    await JoinIssuedPageAsync(pending);
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(!Labels(page).Contains("Night shift · Active"), "A late read must not repopulate a departed page.");

                    foreach (string interruption in new[] { "current", "leave", "modal", "covered", "revision", "owner" })
                        await VerifyEarlyEntryAsync(interruption);

                    async Task VerifyEarlyEntryAsync(string interruption)
                    {
                        var selected = runtime.Coordinator.CaptureCareerSocialEntry()!;
                        Require(selected is not null, "SETUP: early entry needs the current saved runner.");
                        var early = new Sr5DrugDoseReviewPage(runtime.Coordinator, selected);
                        var host = new NavigationPage(new ContentPage());
                        int before = probe.Reads;
                        bool savedStatus = Sr5DrugDoseReviewContract.SavedStatusAvailable;
                        Task read = Task.CompletedTask;
                        bool departed = false;
                        try
                        {
                            // Deliberately finish OnAppearing while this page is still unattached.
                            await Appear(early);
                            await early.CompleteInitialNavigationAsync();
                            Require(probe.Reads == before
                                && IssuedElements(early).Any(x => x.AutomationId == "sr5-play-drug-dose-loading")
                                && !Labels(early).Contains("Saved doses could not be loaded. Try again."),
                                "Early appearance must wait visibly for attachment without a read or a false failure.");
                            await host.PushAsync(early, false);
                            if (savedStatus) probe.Defer();
                            try
                            {
                                read = early.CompleteInitialNavigationAsync();
                                Task repeated = early.CompleteInitialNavigationAsync();
                                Require(ReferenceEquals(read, repeated), "Repeated push completion must share the initial read.");
                                if (savedStatus)
                                {
                                    await probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
                                    Require(probe.Reads == before + 1
                                        && IssuedElements(early).Any(x => x.AutomationId == "sr5-play-drug-dose-loading"),
                                        "The deferred initial read must start once and keep visible feedback.");
                                }
                                switch (interruption)
                                {
                                    case "leave":
                                        IssuedPageLifecycle(early, "OnDisappearing");
                                        departed = true;
                                        await host.PopAsync(false);
                                        break;
                                    case "modal":
                                        await host.Navigation.PushModalAsync(new ContentPage(), false);
                                        break;
                                    case "covered":
                                        await host.PushAsync(new ContentPage(), false);
                                        break;
                                    case "revision":
                                        Require((await runtime.Client.UpdateMetadataAsync(runtime.Id,
                                            selected.Runner.ContentRevision, PersistenceMetadata(), default)).Success,
                                            "SETUP: external revision change failed.");
                                        Require((await runtime.Client.SaveAsync(runtime.Id, default)).Success,
                                            "SETUP: external save failed.");
                                        await runtime.Presenter.LoadAsync(runtime.Id, default);
                                        break;
                                    case "owner":
                                        owners.Set(ContactsOwnerB);
                                        break;
                                }
                            }
                            finally
                            {
                                // The probe deliberately ignores cancellation. Join it before another UI callback.
                                if (savedStatus) probe.Complete();
                                await read.WaitAsync(TimeSpan.FromSeconds(30));
                                await ui.DrainDispatchedAsyncVoidAsync();
                            }
                            await early.CompleteInitialNavigationAsync();
                            Require(probe.Reads == before + (savedStatus ? 1 : 0),
                                "An initial-navigation rendezvous must never replay its read.");
                            if (interruption == "current")
                            {
                                Require(Labels(early).Contains("CUSTOM-DRUG STOCK")
                                    && Labels(early).Contains("SAVED DOSE USES") == savedStatus
                                    && (!savedStatus || Labels(early).Contains("Night shift · Active"))
                                    && !IssuedElements(early).Any(x => x.AutomationId == "sr5-play-drug-dose-loading")
                                    && runtime.Coordinator.State.ContentRevision == selected.Runner.ContentRevision
                                    && runtime.Coordinator.State.SavedRevision == selected.Runner.SavedRevision,
                                    "First entry before top attachment must render its one read without saving.");
                                foreach (bool modal in new[] { true, false })
                                {
                                    var reload = Find(early, "sr5-play-drug-dose-reload");
                                    if (modal) await host.Navigation.PushModalAsync(new ContentPage(), false);
                                    else await host.PushAsync(new ContentPage(), false);
                                    await Click(reload);
                                    Require(probe.Reads == before + (savedStatus ? 1 : 0),
                                        "A covered page's retained Reload action must not read.");
                                    if (modal) await host.Navigation.PopModalAsync(false);
                                    else await host.PopAsync(false);
                                }
                            }
                            else
                            {
                                Require(typeof(Sr5DrugDoseReviewPage).GetField("_frame",
                                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(early) is null
                                    && !Labels(early).Contains("Night shift · Active"),
                                    $"A delayed initial read must not publish after {interruption}.");
                                if (interruption is "revision" or "owner")
                                    Require(!IssuedElements(early).Any(x => x.AutomationId == "sr5-play-drug-dose-loading")
                                        && Labels(early).Contains(interruption == "revision"
                                            ? "This runner has a newer save. Reload its saved doses."
                                            : "Reopen the original saved SR5 runner and account to review its doses."),
                                        "A changed context must show its refusal instead of leaving loading feedback behind.");
                            }
                            if (departed)
                            {
                                await host.PushAsync(early, false);
                                await Appear(early);
                                departed = false;
                                int reopenedReads = probe.Reads;
                                await early.CompleteInitialNavigationAsync();
                                Require(reopenedReads == before + 2 && probe.Reads == reopenedReads
                                    && Labels(early).Contains("Night shift · Active"),
                                    "A new appearance must load once; an old push completion cannot replay it.");
                            }
                        }
                        finally
                        {
                            if (!departed) IssuedPageLifecycle(early, "OnDisappearing");
                            await ui.DrainDispatchedAsyncVoidAsync();
                        }
                    }
                }
                finally { clientField.SetValue(runtime.Coordinator, originalClient); }
            }
            finally { CultureInfo.CurrentUICulture = priorCulture; }
        });
    }

    private static async Task VerifyBusySavedDrugDoseEntryAsync(NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, IssuedPageUiContext ui)
    {
        // Managed native controls only. The dose opener and read-only panel action
        // are held locally; neither prepares nor submits an operation.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var body = new VerticalStackLayout();
        int opens = 0;
        CareerSocialEntry? openedEntry = null;
        TaskCompletionSource? release = null;
        Task? pending = null;
        var panel = new Sr5LocalPlayPanel(runtime.Coordinator, body, (_, _) => Task.FromResult(true),
            openDrugDoseReview: entry =>
            {
                opens++;
                openedEntry = entry;
                return release?.Task ?? Task.CompletedTask;
            });
        var working = DoseRetryField(typeof(Sr5LocalPlayPanel), "_working");
        var renderEntry = typeof(Sr5LocalPlayPanel).GetMethod("RenderDrugDoseEntry", flags)!;
        const string doseId = "sr5-local-play-drug-dose";
        Button Dose() => body.Children.OfType<Button>().SingleOrDefault(x => x.AutomationId == doseId)
            ?? throw new InvalidOperationException("The Play panel has no saved dose entry where one was expected.");
        void AssertProgressOnly(Button retired, string phase)
        {
            Require(!retired.IsEnabled && body.Children.OfType<Button>().All(x => x.AutomationId != doseId)
                && body.Children.OfType<ActivityIndicator>().Any(x => x.IsRunning)
                && body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-local-play-progress"),
                $"{phase}: a busy repaint must retire the original entry and show progress without a second dose control.");
        }
        void RenderEntry() { body.Clear(); renderEntry.Invoke(panel, null); }
        var culture = CultureInfo.CurrentUICulture;
        try
        {
            // The repaint and callback cases exercise the full Play panel. Establish
            // the same runner admission and recovery state as an actual appearance.
            Require(await panel.AppearAsync(CancellationToken.None, openAllActions: true),
                "SETUP: open the current runner before exercising Saved Doses.");
            Require(Dose().IsEnabled, "An admitted Play panel must expose the saved dose entry.");
            foreach (string locale in new[] { "en-US", "de-AT", "es-MX" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                working.SetValue(panel, true);
                int reads = owners.ReadCount;
                RenderEntry();
                var busy = Dose();
                Require(!busy.IsEnabled && busy.Text == Sr5CareerFlowStrings.Text("Saved doses")
                    && owners.ReadCount == reads,
                    $"{locale}: a busy dose entry must retain its disabled localized label without capturing an owner.");
                working.SetValue(panel, false);
                // Force event delivery after becoming idle, before any repaint.
                // A disabled busy control must have no retained entry or handler.
                busy.IsEnabled = true;
                ((IButtonController)busy).SendClicked();
                Require(opens == 0 && owners.ReadCount == reads,
                    "A control rendered while busy must have no dose opener or entry freshness reads.");
                RenderEntry();
                Require(Dose().IsEnabled && owners.ReadCount > reads,
                    "An idle repaint must capture the current entry and restore admission.");
            }
            CultureInfo.CurrentUICulture = culture;
            foreach (string interruption in new[] { "retained", "repaint", "reappear", "leave" })
            {
                RenderEntry();
                var original = Dose();
                var expected = runtime.Coordinator.CaptureCareerSocialEntry();
                int before = opens;
                release = new(TaskCreationOptions.RunContinuationsAsynchronously);
                pending = ui.BeginAsyncVoid(() => ((IButtonController)original).SendClicked());
                Require(opens == before + 1 && openedEntry == expected && !original.IsEnabled,
                    "The available dose control must open its current entry once and disable during the callback.");
                if (interruption == "repaint") panel.Render();
                if (interruption is "reappear" or "leave") panel.Disappear();
                if (interruption == "reappear")
                    Require(await panel.AppearAsync(CancellationToken.None, openAllActions: true),
                        "SETUP: the panel must reappear while its original dose callback is held.");
                if (interruption is "repaint" or "reappear")
                    AssertProgressOnly(original, interruption);
                else
                    Require(ReferenceEquals(Dose(), original) && !original.IsEnabled,
                        "Without a repaint the held callback must keep its original control disabled.");
                release.SetResult();
                await JoinIssuedPageAsync(pending);
                pending = null;
                if (interruption == "leave")
                    Require(ReferenceEquals(Dose(), original) && !original.IsEnabled,
                        "A callback completing off-screen must not repaint the departed panel.");
                else
                    Require(Dose().IsEnabled,
                        $"{interruption}: callback completion must restore a current dose control, including a new appearance.");
                if (!ReferenceEquals(Dose(), original) || interruption == "leave")
                {
                    original.IsEnabled = true;
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)original).SendClicked()));
                    Require(opens == before + 1, "A retired or hidden dose control must not open another review.");
                }
            }

            Require(await panel.AppearAsync(CancellationToken.None, openAllActions: true),
                "SETUP: the panel must be current for its read-only action.");
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var actionRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            release = actionRelease;
            var retiredDose = Dose();
            Require(retiredDose.IsEnabled, "The active runner must offer saved doses before the read.");
            Func<Task> action = () => { started.SetResult(); return actionRelease.Task; };
            pending = (Task)typeof(Sr5LocalPlayPanel).GetMethod("RunPanelActionAsync", flags)!
                .Invoke(panel, [action, true, false, null, null, CancellationToken.None, false])!;
            await JoinIssuedPageAsync(started.Task);
            AssertProgressOnly(retiredDose, "read-only action");
            actionRelease.SetResult();
            await JoinIssuedPageAsync(pending);
            pending = null;
            Require(Dose().IsEnabled, "The panel action's idle render must restore Saved Doses.");
        }
        finally
        {
            release?.TrySetResult();
            try { if (pending is not null) await JoinIssuedPageAsync(pending); }
            finally
            {
                panel.Disappear();
                CultureInfo.CurrentUICulture = culture;
            }
        }
    }

    private static async Task VerifyLastSavedDrugDoseAsync(string contentRoot, IssuedPageUiContext ui, bool lostReply,
        Func<Task>? failRefresh = null)
    {
        var culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            // The same production recipe authority used by Windows authors this
            // one-dose Standard/Tank stack. No lifecycle plan or receipt is seeded.
            string xml = await CreateRunContactImportAsync(contentRoot, Guid.NewGuid(), Guid.NewGuid());
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                runContacts: true, linkedOwners: owners);
            await runtime.Coordinator.InitializeAsync();
            var authority = runtime.Services.GetRequiredService<ICharacterCustomDrugAuthority>();
            var prepared = authority.Prepare(xml, 1, CharacterCustomDrugContext.Career);
            Require(prepared.Exact, "SETUP: real dose recipe sources unavailable: " + string.Join(";", prepared.Blockers));
            var target = Guid.NewGuid();
            var selection = new CharacterCustomDrugSelection("Windows Tank recipe",
                new(Guid.Parse("b00a075a-2c2c-4816-bb4a-0d0a33d06370")), 1, false, false, 0,
                [new(new(Guid.Parse("33ae6b1c-62f6-4824-967d-0e2b37c7d1b9")), 0)]);
            var quote = authority.Quote(prepared, selection);
            Require(quote.Exact, "SETUP: real dose recipe quote unavailable: " + quote.BlockReason);
            var acquired = authority.Commit(xml, 1, CharacterCustomDrugContext.Career,
                new(prepared.ContentRevision, prepared.CharacterDigest, prepared.CatalogDigest,
                    prepared.RulesDigest, quote.QuoteDigest, "native-last-dose-recipe", selection,
                    new(target), [Guid.NewGuid()]));
            Require(acquired.Committed, "SETUP: real dose recipe was not authored: " + acquired.BlockReason);
            await runtime.LoadRunnerAsync(acquired.CharacterXml);
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            await AdmitRunContactFixtureAsync(runtime);
            var coordinator = runtime.Coordinator;
            var entry = coordinator.CaptureCareerSocialEntry()!;
            Require(entry is not null, "SETUP: saved recipe runner is unavailable.");
            var journalDirectory = Path.Combine(runtime.StateDirectory, "last-dose");
            var mutationOwners = Sr5CareerMutationOwnerStore.CreateIsolated();
            var journal = new Sr5DrugDoseJournal(journalDirectory, mutationOwners);
            DoseRetryField(typeof(RunnerSessionCoordinator), "_drugDoseJournal").SetValue(coordinator, journal);
            DoseRetryField(typeof(RunnerSessionCoordinator), "_careerCustomDrugPurchases").SetValue(coordinator,
                runtime.Services.GetRequiredService<ICharacterCareerCustomDrugPurchaseService>());
            var mutationField = DoseRetryField(typeof(RunnerSessionCoordinator), "_runContactWorkspaces");
            var mutationProxy = DispatchProxy.Create<IWorkspaceWizardMutationCapability, SavedDoseCommitReplyProbe>();
            var reply = (SavedDoseCommitReplyProbe)(object)mutationProxy;
            using var release = new ManualResetEventSlim();
            reply.Inner = (IWorkspaceWizardMutationCapability)mutationField.GetValue(coordinator)!;
            reply.Release = release;
            reply.LostReply = lostReply;
            mutationField.SetValue(coordinator, mutationProxy);
            Require(coordinator.SupportsDrugDoseMutation, "SETUP: real dose mutations are unavailable.");

            WorkspaceStoredDocument ReadPersisted()
            {
                var store = FileWorkspaceStore.CreateWithRetainedRuleSources(runtime.StateDirectory,
                    runtime.Services.GetRequiredService<ICharacterFileQueries>(),
                    new FileWorkspaceStore.OriginTrustDomain(Path.Combine(runtime.StateDirectory,
                        "app-no-backup", "workspace-origin-custody")));
                return store.WithCurrentRuleEnvironment(owners, entry.Owner, runtime.Id, (saved, _) => saved);
            }
            XElement Drug(XElement root) => root.Element("drugs")!.Elements("drug")
                .Single(x => Guid.Parse(x.Element("guid")!.Value) == target);
            var original = ReadPersisted();
            var expectedXml = XElement.Parse(original.Document.Content);
            Require(Drug(expectedXml).Element("quantity")!.Value == "1"
                && WorkspaceDrugDoseLifecycle.Read(original, entry.Owner.Owner) is null,
                "SETUP: the real recipe must have exactly one unused dose.");
            Drug(expectedXml).SetElementValue("quantity", "0");
            void VerifySavedGraph()
            {
                var saved = ReadPersisted();
                var lifecycle = WorkspaceDrugDoseLifecycle.Read(saved, entry.Owner.Owner)!;
                Require(saved.ContentRevision == original.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                    && XNode.DeepEquals(expectedXml, XElement.Parse(saved.Document.Content))
                    && lifecycle.Instances.Count == 1 && lifecycle.ClockChanges.Count == 1
                    && lifecycle.Instances[0].ApplicationId == reply.Command!.Request.OperationId
                    && lifecycle.Instances[0].QuantityBefore == 1 && lifecycle.Instances[0].QuantityAfter == 0
                    && lifecycle.Instances[0].Plan.Aftermath == WorkspaceDrugDoseAftermath.PendingTableResolution
                    && saved.Document.AuxiliaryState.WorkspaceWizardReceipts!.Count
                        == (original.Document.AuxiliaryState.WorkspaceWizardReceipts?.Count ?? 0) + 1
                    && reply.Commits == 1 && reply.Lookups == (lostReply ? 1 : 0),
                    "Cold persisted graph must retain the Windows recipe, money and unrelated XML, one decrement, one use and one receipt.");
            }

            var parent = new Sr5TableWizardPage(coordinator, Sr5TableWizardLane.Playtime);
            var navigation = new NavigationPage(parent);
            var window = new Window(navigation);
            Task Appear(NativePageBase value) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(value, "OnAppearing")));
            async Task Click(Button value)
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)value).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            T FindControl<T>(Page value, string id) where T : Element
            {
                var matches = IssuedElements(value).OfType<T>().Where(x => x.AutomationId == id).ToArray();
                Require(matches.Length == 1,
                    $"Expected exactly one {typeof(T).Name}:{id}; found {matches.Length}.");
                return matches[0];
            }
            await Appear(parent);
            var doseEntry = FindControl<Button>(parent, "sr5-local-play-drug-dose");
            Require(doseEntry.IsEnabled, "SETUP: Saved doses must be clickable.");
            await Click(doseEntry);
            Require(navigation.CurrentPage is Sr5DrugDoseReviewPage, "Normal Play must open the real saved recipe.");
            IssuedPageLifecycle(parent, "OnDisappearing");
            var page = (Sr5DrugDoseReviewPage)navigation.CurrentPage;
            await Appear(page);
            await page.CompleteInitialNavigationAsync();
            T Find<T>(string id) where T : Element => FindControl<T>(page, id);
            bool Has(string id) => IssuedElements(page).Any(x => x.AutomationId == id);
            Sr5DrugDoseFrame Frame() => (Sr5DrugDoseFrame)DoseRetryField(page.GetType(), "_frame").GetValue(page)!;
            using var alerts = new IssuedPageAlerts(page, window, confirm: args => args.SetResult(true));
            var stackEntry = Find<Button>($"sr5-play-drug-dose-select-{target:N}");
            Require(stackEntry.IsEnabled, "SETUP: The real one-dose stack must be clickable.");
            await Click(stackEntry);
            var reviewed = (Sr5DrugDoseReview?)DoseRetryField(page.GetType(), "_review").GetValue(page);
            Require(reviewed is not null && Sr5DrugDoseReviewContract.Matches(reviewed),
                "The selected stack must have a matching Core review.");
            Require(reviewed!.Frame.ClockBlocker is null, "The saved recipe must have an authoritative clock.");
            Find<Entry>("sr5-play-drug-dose-clock").Text = "last-dose-campaign";
            Find<Entry>("sr5-play-drug-dose-seconds").Text = "100";
            Find<Entry>("sr5-play-drug-dose-duration").Text = "60";
            Find<Picker>("sr5-play-drug-dose-delivery").SelectedIndex = 0;
            Find<Entry>("sr5-play-drug-dose-ruling-reference").Text = "TEST GM duration, not a published rule";
            Find<CheckBox>("sr5-play-drug-dose-ruling-confirmed").IsChecked = true;
            Find<CheckBox>("sr5-play-drug-dose-aftermath-acknowledged").IsChecked = true;
            await Click(Find<Button>("sr5-play-drug-dose-preview"));
            var confirm = Find<Button>("sr5-play-drug-dose-confirm");
            var previewed = ReadPersisted();
            Require(Find<Label>("sr5-play-drug-dose-quantity-preview").Text.Contains("1 → 0")
                && previewed.ContentRevision == original.ContentRevision && previewed.SavedRevision == original.SavedRevision
                && previewed.Document.Content == original.Document.Content
                && previewed.Document.AuxiliaryStateDigest == original.Document.AuxiliaryStateDigest && reply.Commits == 0,
                "Real preview must show the last dose without changing the saved graph.");
            var oldFrame = Frame();
            var departedToken = ((CancellationTokenSource)DoseRetryField(page.GetType(), "_lifetime").GetValue(page)!).Token;
            var presenterField = DoseRetryField(typeof(RunnerSessionCoordinator), "_presenter");
            SavedDoseRefreshFailureProbe? refreshFailure = null;
            Task commit = ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
            try
            {
                var result = await reply.Persisted.Task.WaitAsync(TimeSpan.FromSeconds(30));
                Require(result.Outcome == WorkspaceWizardOutcome.Applied && result.Receipt is not null,
                    "SETUP: Core must persist the actual reviewed dose before its reply is interrupted.");
                if (failRefresh is not null)
                {
                    var presenter = DispatchProxy.Create<ISavedDoseRefreshPresenter, SavedDoseRefreshFailureProbe>();
                    refreshFailure = (SavedDoseRefreshFailureProbe)(object)presenter;
                    refreshFailure.Inner = runtime.Presenter;
                    refreshFailure.FailRefresh = failRefresh;
                    presenterField.SetValue(coordinator, presenter);
                }
                else
                {
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await navigation.PopAsync(false);
                }
            }
            finally
            {
                release.Set();
                try
                {
                    await JoinIssuedPageAsync(commit);
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                finally { presenterField.SetValue(coordinator, runtime.Presenter); }
            }
            if (failRefresh is not null)
            {
                const string savedNotice = "Dose change saved. Reopen the original runner and account to refresh.";
                bool ShowsSaved() => IssuedElements(page).OfType<Label>().Any(x => x.Text == savedNotice);
                void RefreshPage() => page.GetType().GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                Require(refreshFailure?.Refreshes == 1 && ReferenceEquals(navigation.CurrentPage, page)
                    && ShowsSaved() && journal.Inspect(entry.Owner, runtime.Id) is null
                    && !Has("sr5-play-drug-dose-retry") && !Has("sr5-play-drug-dose-recover")
                    && !Has("sr5-play-drug-dose-confirm") && reply.Commits == 1 && reply.Lookups == 0,
                    "A verified save with failed presenter refresh must show saved/reopen feedback on the current page, without retry.");
                await Click(confirm);
                Require(reply.Commits == 1 && reply.Lookups == 0 && ShowsSaved(),
                    "A retained confirmation must not resubmit a saved dose after refresh failure.");

                // A later display update can expose the new revision before this
                // page reloads. Keep saved feedback visible, but no stale actions.
                var actionGate = (NativePageActionGate)DoseRetryField(typeof(NativePageBase), "_actionGate").GetValue(page)!;
                Require(actionGate.TryClaim(), "SETUP: hold the page gate while delivering the refreshed display.");
                try { await runtime.Presenter.LoadAsync(runtime.Id, default); }
                finally { actionGate.Release(); }
                await ui.DrainDispatchedAsyncVoidAsync();
                RefreshPage();
                Require(coordinator.IsDrugDoseCurrent(entry, false) && !coordinator.IsDrugDoseCurrent(entry)
                    && !coordinator.IsDrugDoseCurrent((CareerSocialEntry)DoseRetryField(page.GetType(), "_entry").GetValue(page)!)
                    && ShowsSaved() && Has("sr5-play-drug-dose-reload")
                    && !Has("sr5-play-drug-dose-confirm") && !Has("sr5-play-drug-dose-retry"),
                    "The original page must retain saved feedback while its dose frame awaits the newer revision.");
                await Click(confirm);
                VerifySavedGraph();

                await runtime.LoadRunnerAsync(await CreateRunContactImportAsync(contentRoot, Guid.NewGuid(), Guid.NewGuid()));
                await ui.DrainDispatchedAsyncVoidAsync();
                RefreshPage();
                Require(coordinator.State.WorkspaceId != entry.Runner.WorkspaceId
                    && ReferenceEquals(navigation.CurrentPage, page) && !ShowsSaved()
                    && !Has("sr5-play-drug-dose-confirm") && !Has("sr5-play-drug-dose-retry"),
                    "Saved dose feedback and controls must never follow a replacement runner on the same page.");
                await Click(confirm);
                Require(reply.Commits == 1 && reply.Lookups == 0,
                    "A retained confirmation must not dispatch against the replacement runner.");
                IssuedPageLifecycle(page, "OnDisappearing");
                Console.WriteLine("PASS actual last-dose Play refresh failure: saved/reopen feedback, newer revision, replacement runner, stale confirmation; commits=1, lookups=0");
                return;
            }
            Require(DoseRetryField(page.GetType(), "_frame").GetValue(page) is null
                && !Has("sr5-play-drug-dose-confirm"), "A late commit reply must not repopulate the departed page.");
            // Recreate the journal and reopen a cold workspace reader. Recovery
            // must use durable custody and the saved receipt, not the reply object.
            journal = new Sr5DrugDoseJournal(journalDirectory, mutationOwners);
            DoseRetryField(typeof(RunnerSessionCoordinator), "_drugDoseJournal").SetValue(coordinator, journal);
            await navigation.PushAsync(page, false);
            await Appear(page);
            await page.CompleteInitialNavigationAsync();
            if (lostReply)
            {
                Require(Frame().Pending?.Command == reply.Command && Has("sr5-play-drug-dose-recover")
                    && !Has("sr5-play-drug-dose-retry") && !Has("sr5-play-drug-dose-confirm")
                    && !Has($"sr5-play-drug-dose-select-{target:N}") && !Has("sr5-play-drug-dose-time-preview-button"),
                    "A lost last-dose reply must retain only original-operation recovery, never a new change or unchecked retry.");
                await Click(confirm);
                Require(reply.Commits == 1 && reply.Lookups == 0 && Frame().Pending is not null,
                    "A retained confirmation control must not replay the uncertain last-dose command.");
                await Click(Find<Button>("sr5-play-drug-dose-recover"));
            }
            else await Click(Find<Button>("sr5-play-drug-dose-reload"));
            Require(Frame().Pending is null && Frame().SavedUses.Count == 1
                && Frame().SavedUses[0].Phase == "Scheduled"
                && !Find<Button>($"sr5-play-drug-dose-select-{target:N}").IsEnabled
                && journal.Inspect(entry.Owner, runtime.Id) is null && reply.Commits == 1
                && reply.Lookups == (lostReply ? 1 : 0),
                "Returning after the last dose must expose its saved use and empty stock without another commit. " +
                $"lostReply={lostReply}, pending={Frame().Pending is not null}, uses={Frame().SavedUses.Count}, " +
                $"scheduled={Frame().SavedUses.Count == 1 && Frame().SavedUses[0].Phase == "Scheduled"}, " +
                $"journal={journal.Inspect(entry.Owner, runtime.Id) is not null}, commits={reply.Commits}, lookups={reply.Lookups}, " +
                $"blocked={Frame().Blocker is not null}, historyBlocked={Frame().SavedUsesBlocker is not null}, " +
                $"button={Has($"sr5-play-drug-dose-select-{target:N}")}, " +
                $"enabled={Has($"sr5-play-drug-dose-select-{target:N}") && Find<Button>($"sr5-play-drug-dose-select-{target:N}").IsEnabled}.");

            var returnedFrame = Frame();
            var resolve = page.GetType().GetMethod("ResolveAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            try
            {
                await (Task)resolve.Invoke(page, [new Sr5DrugDoseResolution(false, false, false, "Late dose reply"),
                    departedToken, oldFrame])!;
            }
            catch (OperationCanceledException) when (departedToken.IsCancellationRequested) { }
            Require(ReferenceEquals(returnedFrame, Frame()),
                "A canceled dose-result continuation must not erase the reopened last-dose frame.");
            await Click(confirm);
            await Click(Find<Button>("sr5-play-drug-dose-reload"));
            VerifySavedGraph();
            IssuedPageLifecycle(page, "OnDisappearing");
            Console.WriteLine($"PASS actual last-dose Play controls: {(lostReply ? "lost" : "delayed")} reply, leave/return, cold graph, retained recipe, commits=1");
        }
        finally { CultureInfo.CurrentUICulture = culture; }
    }
}

public interface ISavedDoseProjectionClient : IChummerClient, IOwnerBoundWorkspaceMutationClient,
    IOwnerBoundWorkspaceProjectionClient, IOwnerBoundShellStateClient, IOwnerBoundWorkspaceDisplayObservationClient { }

public class SavedDoseStockCatalogProbe : DispatchProxy
{
    public readonly Guid Target = Guid.NewGuid();
    public bool HasStock;
    public bool Unavailable;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method?.Name == nameof(ICharacterCareerCustomDrugPurchaseService.QueryCatalog)
            && args is [OwnerScope owner, CharacterCareerCustomDrugPurchaseCatalogQuery query])
        {
            // Catalog-only fixture for page rendering; it grants no dose-use or purchase authority.
            if (Unavailable)
                return new CharacterCareerCustomDrugPurchaseCatalogResult(CharacterCareerCustomDrugPurchaseOutcome.Unavailable,
                    null, query.ExpectedWorkspaceRevision, ["custom_drug_catalog_unresolved"]);
            string digest = new('a', 64);
            var binding = new CharacterCareerCustomDrugPurchaseBinding(owner.NormalizedValue, query.WorkspaceId,
                query.ExpectedWorkspaceRevision, digest, digest, digest, digest, digest, "profile", digest, digest);
            var row = new CharacterCareerCustomDrugPurchaseCatalogRow(Target, "Saved recipe", "Standard", 2m, true,
                new(CharacterCareerCustomDrugPurchaseQuantityUnit.Dose, 2, 0.01m, 8m, 0.01m, 1m, 10m), [], new(Target, binding));
            return new CharacterCareerCustomDrugPurchaseCatalogResult(CharacterCareerCustomDrugPurchaseOutcome.Available,
                new(binding, HasStock ? [row] : []), query.ExpectedWorkspaceRevision, []);
        }
        throw new InvalidOperationException("Saved-dose page rendering must not purchase or mutate stock.");
    }
}

public class SavedDoseProjectionProbe : DispatchProxy
{
    public const string OperationId = "a82bd466-bfe7-48cf-bb58-439b429ae7b1";
    public IChummerClient Inner = null!;
    public OwnerContextStamp Owner;
    public CharacterWorkspaceId Workspace;
    public int Reads;
    public bool Fail;
    public JsonNode Payload = SavedUses();
    public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource? _pending;
    public void Defer()
    {
        Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    public void Complete()
    {
        var pending = _pending!;
        _pending = null;
        pending.SetResult();
    }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(IOwnerBoundWorkspaceDisplayObservationClient.ObserveWorkspaceDisplayAsync))
        {
            // Delay delivery after the real observation releases its gates. Context changes
            // in the test must not compete with an observation still holding those gates.
            var pending = _pending;
            int before = Reads;
            var result = method.Invoke(Inner, args);
            return pending is not null && result is Task<JsonNode?> observation
                ? DelayObservationAsync(observation, pending.Task, before) : result;
        }
        if (method!.Name == "GetSectionAsync" && args is { Length: 4 } && args[2] is "sheetderived")
        {
            if (!Equals(args[0], Owner) || !Equals(args[1], Workspace))
                throw new InvalidOperationException("Sheet read escaped its selected owner/runner.");
            Reads++;
            if (Fail) return Task.FromException<JsonNode>(new IOException("Synthetic sheet I/O failure."));
            return Task.FromResult(Payload.DeepClone());
        }
        return method.Invoke(Inner, args);
    }

    private async Task<JsonNode?> DelayObservationAsync(Task<JsonNode?> observation, Task release, int before)
    {
        var payload = await observation;
        if (Reads == before) return payload;
        Started.TrySetResult();
        await release;
        return payload;
    }
    public static JsonNode SavedUses() => JsonNode.Parse("""
        {"drugDoseReview":[
          {"applicationId":"125d82f9-3ac2-44bc-9d79-75f364a50703","phase":0,"contributions":[{"target":"inactive-must-not-show","delta":9}]},
          {"applicationId":"7a940a43-7b09-4c66-8b78-996682f601bd","name":"Night shift","phase":1,"contributions":[{"target":"synthetic-active","delta":2}]},
          {"applicationId":"a82bd466-bfe7-48cf-bb58-439b429ae7b1","name":"a82bd466-bfe7-48cf-bb58-439b429ae7b1","phase":2,"contributions":[{"target":"inactive-must-not-show","delta":9}]}
        ]}
        """)!;
}
