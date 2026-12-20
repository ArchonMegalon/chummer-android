using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Core projects and mutates the editor; the file store issues every save receipt.
    // The decorator changes only reply timing or submits a revision Core must reject.
    internal static async Task RunSpiritFetteredSaveFeedbackAsync(string contentRoot, string? caseFilter = null)
    {
        string[] scenarios = ["saved", "apply-rejected", "save-rejected", "lost-reply",
            "owner", "owner-aba", "covered", "departed"];
        if (caseFilter is not null && caseFilter != "career" && !scenarios.Contains(caseFilter))
            throw new ArgumentException("Unknown spirit feedback case.", nameof(caseFilter));
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            int cases = 0;
            foreach (bool sprite in new[] { false, true })
            foreach (string scenario in scenarios)
            foreach (bool delaySave in new[] { false, true })
            {
                if (caseFilter is not null && scenario != caseFilter) continue;
                var owners = new ControlledLinkedOwner();
                owners.Set(ContactsOwnerA);
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                var xml = XElement.Parse(MagicCoreRunner(contentRoot));
                xml.SetElementValue("created", "False");
                xml.SetElementValue("magician", sprite ? "False" : "True");
                xml.SetElementValue("adept", "False");
                xml.SetElementValue("resenabled", sprite ? "True" : "False");
                xml.SetElementValue("technomancer", sprite ? "True" : "False");
                Guid spiritId = Guid.Parse("94152f07-a615-480f-bf10-c83c0c1077fd");
                string entity = sprite ? "Sprite" : "Spirit";
                xml.Add(XElement.Parse($"""
                    <spirits><spirit><guid>{spiritId:D}</guid><name>{(sprite ? "Machine Sprite" : "Air")}</name>
                    <type>{entity}</type><force>3</force><services>2</services><bound>True</bound>
                    <fettered>False</fettered></spirit></spirits>
                    """));
                if (sprite) xml.Element("improvements")!.Add(XElement.Parse("""
                    <improvement><improvementttype>AllowSpriteFettering</improvementttype><enabled>True</enabled></improvement>
                    """));
                runtime.Id = (await runtime.Client.ImportAsync(new(xml.ToString(SaveOptions.DisableFormatting), "sr5"), default)).Id;
                Require((await runtime.Client.SaveAsync(runtime.Id, default)).Success, "SETUP: fixture save failed.");
                var store = (FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>();
                var before = store.Get(ContactsOwnerA, runtime.Id).Value!;
                var otherId = new CharacterWorkspaceId(Guid.NewGuid().ToString("N"));
                Require(store.CreateWorkspaceDocument(ContactsOwnerB, runtime.Id, before.Document).Success
                    && store.SaveCheckpoint(ContactsOwnerB, runtime.Id, 1).Success
                    && store.CreateWorkspaceDocument(ContactsOwnerA, otherId, before.Document).Success
                    && store.SaveCheckpoint(ContactsOwnerA, otherId, 1).Success, "SETUP: alternate owner/runner failed.");
                await runtime.Shell.InitializeAsync(default);
                await runtime.Presenter.InitializeAsync(default);
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                // Both entity types are persisted in Core's spirits collection.
                // The retained presenter's separate sprites section has no editor;
                // these cases exercise the shared collection row and Pet control.
                const string tab = "tab-magician";
                await runtime.Coordinator.SelectTabAsync(tab);
                await runtime.Coordinator.ExecuteWorkspaceActionAsync(runtime.Coordinator.Surface.WorkspaceActions
                    .Single(action => action.Id == tab + ".spirits"));
                var original = runtime.Presenter.State;
                var item = original.ActiveCollectionEditor?.Items.Single();
                var spirit = item?.SpiritFettering;
                Require(spirit is { CanFetter: true, Fettered: false, Created: false }
                    && original.Error is null && original.DisplayOwnerContext == owners.Capture(),
                    "SETUP: Core did not project an editable " + entity + ": " + original.Error + " "
                    + System.Text.Json.JsonSerializer.Serialize(new { original.ActiveTabId, original.ActiveSectionId, item, spirit }));
                var presenter = DispatchProxy.Create<ISpiritFetteredFeedbackPresenter, SpiritFetteredFeedbackProbe>();
                var probe = (SpiritFetteredFeedbackProbe)(object)presenter;
                probe.Inner = runtime.Presenter;
                probe.DelaySave = delaySave;
                probe.Scenario = scenario;
                typeof(RunnerSessionCoordinator).GetField("_presenter", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(runtime.Coordinator, presenter);
                var root = new CollectionItemEditorPage(runtime.Coordinator, item!.Target);
                var navigation = new NavigationPage(root);
                var window = new Window(navigation);
                using (var entryAlerts = new IssuedPageAlerts(root, window))
                {
                    await entryAlerts.PreflightAsync();
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")));
                }
                var open = IssuedElements(root).OfType<Button>().Single(button => button.AutomationId == $"spirit-fettered-open-{spiritId:N}");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)open).SendClicked()));
                Require(navigation.CurrentPage is SpiritFetteredPage, "Collection entry did not open the fettering editor.");
                var page = (SpiritFetteredPage)navigation.CurrentPage;
                IssuedPageLifecycle(root, "OnDisappearing");
                using var alerts = new IssuedPageAlerts(page, window);
                await alerts.PreflightAsync();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SpiritFeedbackLifecycle(page, "OnAppearing")));
                Require(alerts.Titles.Count == 0, "SETUP: appearance failed.");
                var toggle = IssuedElements(page).OfType<Switch>().Single();
                var save = IssuedElements(page).OfType<Button>().Single();
                Require(!save.IsEnabled, "Unchanged value enabled Save.");
                toggle.IsToggled = true;
                Require(save.IsEnabled, "SETUP: toggled edit cannot save.");
                Task action = ui.BeginAsyncVoid(() => ((IButtonController)save).SendClicked());
                try
                {
                    await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(!save.IsEnabled && !toggle.IsEnabled && !action.IsCompleted, "In-flight edit stayed tappable.");
                    var activity = IssuedElements(page).OfType<ActivityIndicator>().Single();
                    var status = IssuedElements(page).OfType<Label>().Single(label => label.AutomationId == $"spirit-fettered-status-{spiritId:N}");
                    Require(activity.IsVisible && activity.IsRunning && !string.IsNullOrEmpty(status.Text)
                        && !string.IsNullOrEmpty(SemanticProperties.GetDescription(activity))
                        && !string.IsNullOrEmpty(SemanticProperties.GetDescription(toggle)), "Save feedback is invisible or unnamed.");
                    ((IButtonController)save).SendClicked();
                    Require(probe.Applies == 1 && probe.Saves == (delaySave && scenario != "apply-rejected" ? 1 : 0), "Double tap dispatched again.");
                    if (scenario.StartsWith("owner", StringComparison.Ordinal))
                    {
                        owners.Set(ContactsOwnerB);
                        if (scenario == "owner-aba") owners.Set(ContactsOwnerA);
                    }
                    bool switched = scenario is "owner" or "owner-aba";
                    if (switched)
                    {
                        typeof(RunnerSessionCoordinator).GetMethod("NotifyChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .Invoke(runtime.Coordinator, null);
                        await Task.Yield();
                        Require(!IssuedElements(page).OfType<Switch>().Any() && !IssuedElements(page).OfType<Button>().Any()
                            && !IssuedElements(page).OfType<Label>().Any(label => label.Text == item.Label)
                            && !activity.IsRunning && !action.IsCompleted, $"{entity}/{scenario}/{delaySave}: old runner data remained while the reply was pending (switches={IssuedElements(page).OfType<Switch>().Count()}, buttons={IssuedElements(page).OfType<Button>().Count()}, running={activity.IsRunning}).");
                        ((IButtonController)open).SendClicked();
                        await Task.Yield();
                        Require(ReferenceEquals(navigation.CurrentPage, page), "Stale collection opener navigated into another context.");
                    }
                    ContentPage? covering = null;
                    if (scenario == "covered")
                    {
                        covering = new ContentPage();
                        await navigation.PushAsync(covering, false);
                    }
                    if (scenario == "departed")
                    {
                        SpiritFeedbackLifecycle(page, "OnDisappearing");
                        await navigation.PopAsync(false);
                    }
                    probe.Release.TrySetResult();
                    await JoinIssuedPageAsync(action);
                    Require(probe.Applies == 1 && probe.Saves <= 1, "Completion repeated mutation or save.");
                    Require(!activity.IsRunning && status.Text != PhoneStrings.Get("SpiritFetteredSaving", "Saving Fettered/Pet state…"),
                        "Completion left a stale saving announcement.");
                    Require(ReferenceEquals(navigation.CurrentPage, scenario is "saved" or "departed" ? root : covering ?? (Page)page),
                        "Unverified/stale completion navigated, or verified save did not return.");
                    if (scenario is "apply-rejected" or "save-rejected" or "lost-reply")
                    {
                        Require(status.IsVisible && status.Text == PhoneStrings.Get("SpiritFetteredUnverified",
                            "The save result could not be verified. Reopen the original runner and check its Fettered/Pet state before trying again.")
                            && !save.IsEnabled && alerts.Titles.Count == 0, "Failure was silent or allowed redispatch.");
                        ((IButtonController)save).SendClicked();
                        Require(probe.Applies == 1, "Uncertain result allowed a second mutation.");
                    }
                    var after = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
                    bool applied = scenario != "apply-rejected";
                    Require(after.ContentRevision == before.ContentRevision + (applied ? 1 : 0), "Core mutation revision differs.");
                    Require(after.SavedRevision == before.SavedRevision + (probe.SaveSucceeded ? 1 : 0), "Durability differs from the real save result.");
                    Require(XElement.Parse(after.Document.Content).Element("spirits")!.Element("spirit")!.Element("fettered")!.Value
                        .Equals(applied ? "True" : "False", StringComparison.OrdinalIgnoreCase), "Stored fettering state differs.");
                    Require(store.Get(ContactsOwnerB, runtime.Id).Value!.ContentRevision == 1
                        && store.Get(ContactsOwnerA, otherId).Value!.ContentRevision == 1, "Replacement runner was mutated.");
                    if (switched || scenario is "covered" or "departed")
                        Require(runtime.Coordinator.Notice != PhoneStrings.Get("SpiritFetteredSaved", "Fettered/Pet state saved."),
                            "Old save published a success notice into another context.");
                    Console.WriteLine($"PASS SpiritFettered {entity}/{scenario}/{(delaySave ? "save" : "apply")}");
                    cases++;
                }
                finally
                {
                    probe.Release.TrySetResult();
                    await JoinIssuedPageAsync(action);
                    SpiritFeedbackLifecycle(page, "OnDisappearing");
                }
            }
            Require(cases == (caseFilter is null ? 32 : caseFilter == "career" ? 0 : 4), "Not all requested spirit cases executed.");
            if (cases > 0) Console.WriteLine($"PASS SpiritFettered {cases} real Core/store page cases");
            if (caseFilter is null or "career") await RunCareerSpiritFeedbackAsync(contentRoot, ui);
        });
    }

    private static async Task RunCareerSpiritFeedbackAsync(string contentRoot, IssuedPageUiContext ui)
    {
        foreach (bool sprite in new[] { false, true })
        foreach (string scenario in new[] { "saved", "lost-reply", "owner-aba", "stop", "stop-preview", "preview-error", "stop-recovery", "journal-full" })
        {
            var owners = new ControlledLinkedOwner();
            owners.Set(ContactsOwnerA);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            var xml = XElement.Parse(sprite ? MagicCoreTechnomancerRunner(contentRoot) : MagicCoreRunner(contentRoot));
            xml.SetElementValue("magician", sprite ? "False" : "True");
            xml.SetElementValue("adept", "False");
            string entity = sprite ? "Sprite" : "Spirit";
            xml.Add(XElement.Parse($"""
                <spirits><spirit><guid>94152f07-a615-480f-bf10-c83c0c1077fd</guid><name>{(sprite ? "Machine Sprite" : "Air")}</name>
                <type>{entity}</type><force>3</force><services>2</services><bound>True</bound>
                <fettered>False</fettered></spirit></spirits>
                """));
            if (sprite) xml.Element("improvements")!.Add(XElement.Parse("""
                <improvement><improvementttype>AllowSpriteFettering</improvementttype><enabled>True</enabled></improvement>
                """));
            await runtime.LoadRunnerAsync(xml.ToString(SaveOptions.DisableFormatting));
            var service = DispatchProxy.Create<ICharacterCareerSpiritFetteringService, SpiritCareerFeedbackProbe>();
            var probe = (SpiritCareerFeedbackProbe)(object)service;
            probe.Inner = new CharacterCareerSpiritFetteringService(
                runtime.Services.GetRequiredService<IWorkspaceStore>(), runtime.SourceResolver, owners);
            probe.Scenario = scenario;
            var journal = new CareerSpiritFetteringJournal(Path.Combine(runtime.StateDirectory, "spirit-feedback"));
            SetMagicDependency(runtime.Coordinator, "_careerSpiritFettering", service);
            SetMagicDependency(runtime.Coordinator, "_careerSpiritFetteringJournal", journal);
            var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                ?? throw new InvalidOperationException("SETUP: Career entry unavailable.");
            var page = new CareerSpiritFetteringPage(runtime.Coordinator, entry);
            var root = new ContentPage();
            var nav = new NavigationPage(root);
            await nav.PushAsync(page, false);
            using var alerts = new IssuedPageAlerts(page, new Window(nav));
            await alerts.PreflightAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SpiritFeedbackLifecycle(page, "OnAppearing")));
            Button Button(string id) => IssuedElements(page).OfType<Button>().Single(button => button.AutomationId == id);
            Task Tap(Button button) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
            const string reviewId = "spirit-fettering-review-94152f07a615480fbf10c83c0c1077fd";
            const string stopId = "sr5-career-spirit-fettering-stop";
            Require(!Button(stopId).IsVisible, "Stop waiting should be hidden before a request.");
            var review = IssuedElements(page).OfType<Button>().SingleOrDefault(button => button.AutomationId == reviewId);
            Require(review is not null, "SETUP: real Career reader unavailable: "
                + string.Join(" | ", IssuedElements(page).OfType<Label>().Select(label => label.Text)));
            void RequireClearedProgress()
            {
                var activity = IssuedElements(page).OfType<ActivityIndicator>().Single();
                var status = IssuedElements(page).OfType<Label>().Single(label => label.AutomationId == "sr5-career-spirit-fettering-saving-status");
                Require(!activity.IsRunning && !activity.IsVisible && string.IsNullOrEmpty(status.Text)
                    && string.IsNullOrEmpty(SemanticProperties.GetDescription(activity))
                    && string.IsNullOrEmpty(SemanticProperties.GetDescription(status)), "Career cancellation retained progress.");
            }
            if (scenario is "stop-preview" or "preview-error")
            {
                probe.PendingRead = "Preview";
                int lists = probe.Lists;
                Task preview = ui.BeginAsyncVoid(() => ((IButtonController)review!).SendClicked());
                try
                {
                    await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    var activity = IssuedElements(page).OfType<ActivityIndicator>().Single();
                    Require(activity.IsRunning && activity.IsVisible && !review!.IsEnabled && Button(stopId).IsVisible, "Career preview feedback was unavailable.");
                    if (scenario == "stop-preview") ((IButtonController)Button("sr5-career-spirit-fettering-stop")).SendClicked();
                    probe.Release.Set();
                    await JoinIssuedPageAsync(preview);
                    RequireClearedProgress();
                    Require(probe.Lists == lists && probe.Commits == 0
                        && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null
                        && runtime.Coordinator.State.ContentRevision == 1, "A stopped or failed preview reloaded or wrote state.");
                    string? notice = IssuedElements(page).OfType<Label>().SingleOrDefault(label => label.AutomationId == "sr5-career-spirit-fettering-notice")?.Text;
                    Require(notice == (scenario == "stop-preview" ? null : Sr5CareerFlowStrings.Text(
                        "The saved entity, selected settings, or effect authority could not be verified. No change was submitted.")),
                        "A read-only preview reported save recovery.");
                    Require(Button(reviewId).IsEnabled && alerts.Titles.Count == 0, "Preview cancellation left the screen unusable.");
                    probe.PendingRead = null;
                    await Tap(Button(reviewId));
                    Require(!Button(stopId).IsVisible && !IssuedElements(page).OfType<Label>().Any(label =>
                        label.AutomationId == "sr5-career-spirit-fettering-notice"), "Successful review retained a previous error or idle stop control.");
                    Require(Button("sr5-career-spirit-fettering-confirm").IsEnabled && probe.Commits == 0,
                        "A new preview skipped confirmation or remained blocked after cancellation.");
                    ((IButtonController)Button("sr5-career-spirit-fettering-cancel")).SendClicked();
                    Console.WriteLine($"PASS SpiritFettered Career/{entity}/{scenario}");
                }
                finally
                {
                    probe.Release.Set();
                    await JoinIssuedPageAsync(preview);
                    SpiritFeedbackLifecycle(page, "OnDisappearing");
                    RequireClearedProgress();
                    probe.Release.Dispose();
                }
                continue;
            }
            await Tap(review!);
            ((IButtonController)Button("sr5-career-spirit-fettering-cancel")).SendClicked();
            Require(probe.Commits == 0 && runtime.Coordinator.State.ContentRevision == 1, "Cancel submitted a Career mutation.");
            await Tap(Button(reviewId));
            var confirm = Button("sr5-career-spirit-fettering-confirm");
            if (scenario == "journal-full")
            {
                Require(confirm.IsEnabled, "SETUP: valid Career preview did not enable Confirm.");
                string directory = Path.Combine(runtime.StateDirectory, "spirit-feedback");
                Directory.CreateDirectory(directory);
                var files = Enumerable.Range(0, 128).ToDictionary(
                    i => Path.Combine(directory, $"unrelated-{i:D3}.json"),
                    i => System.Text.Encoding.UTF8.GetBytes($"Synthetic unrelated entry {i}"));
                foreach (var file in files) File.WriteAllBytes(file.Key, file.Value);
                var before = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
                try
                {
                    await Tap(confirm);
                    RequireClearedProgress();
                    Require(IssuedElements(page).OfType<Label>().Single(label => label.AutomationId == "sr5-career-spirit-fettering-notice").Text
                        == Sr5CareerFlowStrings.Text("Couldn't start this change. Check free space and unfinished spirit or sprite changes."),
                        "Journal capacity failure lacked the exact localized not-started notice.");
                    Require(!IssuedElements(page).Any(element => element.AutomationId is "sr5-career-spirit-fettering-pending"
                        or "sr5-career-spirit-fettering-recover" or "sr5-career-spirit-fettering-confirm"
                        or "sr5-career-spirit-fettering-cancel") && Button(reviewId).IsEnabled && !Button(stopId).IsVisible,
                        "Journal capacity failure retained confirmation, pending recovery or blocked a new review.");
                    // A consumed button must not start another async handler.
                    int starts = ui.AsyncVoidStarts;
                    ((IButtonController)confirm).SendClicked();
                    Require(ui.AsyncVoidStarts == starts && probe.Commits == 0,
                        "Consumed confirmation started another operation after journal capacity failure.");
                    await Tap(Button(reviewId));
                    Require(Button("sr5-career-spirit-fettering-confirm").IsEnabled
                        && !IssuedElements(page).OfType<Label>().Any(label => label.AutomationId == "sr5-career-spirit-fettering-notice"),
                        "Journal capacity failure prevented a fresh review or retained its error.");
                    ((IButtonController)Button("sr5-career-spirit-fettering-cancel")).SendClicked();
                    RequireClearedProgress();
                    Require(probe.Commits == 0 && probe.Lookups == 0 && probe.Finalizes == 0 && !probe.Entered.Task.IsCompleted
                        && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null && alerts.Titles.Count == 0
                        && ReferenceEquals(nav.CurrentPage, page), "Journal capacity failure dispatched a service call or left a pending receipt.");
                    Require(Directory.GetFileSystemEntries(directory).Length == 128
                        && files.All(file => File.Exists(file.Key) && File.ReadAllBytes(file.Key).SequenceEqual(file.Value)),
                        "Journal capacity failure altered unrelated files or left a new entry.");
                    var after = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
                    Require(after.Document.Content == before.Document.Content && after.ContentRevision == before.ContentRevision
                        && after.SavedRevision == before.SavedRevision && runtime.Coordinator.State.ContentRevision == before.ContentRevision
                        && runtime.Coordinator.State.SavedRevision == before.SavedRevision, "Journal capacity failure altered the runner.");
                    Console.WriteLine($"PASS SpiritFettered Career/{entity}/{scenario}");
                }
                finally
                {
                    SpiritFeedbackLifecycle(page, "OnDisappearing");
                    probe.Release.Dispose();
                }
                continue;
            }
            Task action = ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
            try
            {
                await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var activity = IssuedElements(page).OfType<ActivityIndicator>().Single();
                Require(activity.IsRunning && activity.IsVisible && !confirm.IsEnabled
                    && !string.IsNullOrEmpty(SemanticProperties.GetDescription(activity)), "Career save feedback was unavailable.");
                ((IButtonController)confirm).SendClicked();
                Require(probe.Commits == 1, "Career double tap dispatched again.");
                if (scenario == "owner-aba")
                {
                    owners.Set(ContactsOwnerB); owners.Set(ContactsOwnerA);
                    typeof(RunnerSessionCoordinator).GetMethod("NotifyChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(runtime.Coordinator, null);
                    await Task.Yield();
                    Require(!IssuedElements(page).OfType<Button>().Any() && !activity.IsRunning,
                        "Career owner switch retained controls or progress.");
                }
                if (scenario == "stop") ((IButtonController)Button("sr5-career-spirit-fettering-stop")).SendClicked();
                probe.Release.Set();
                await JoinIssuedPageAsync(action);
                Require(probe.Commits == 1 && ReferenceEquals(nav.CurrentPage, page) && alerts.Titles.Count == 0,
                    "Career completion repeated dispatch, navigated or failed silently.");
                if (scenario == "owner-aba")
                    Require(!IssuedElements(page).OfType<Label>().Any(label => label.Text?.StartsWith("Saved.", StringComparison.Ordinal) == true),
                        "Old Career receipt published after owner switch.");
                else
                {
                    if (scenario is "lost-reply" or "stop" or "stop-recovery")
                    {
                        var pending = journal.Read(entry.Owner, entry.Runner.WorkspaceId);
                        Require(pending is not null, "Uncertain Career operation lost recovery identity.");
                        RequireClearedProgress();
                        Require(!IssuedElements(page).OfType<Button>().Any(button => button.AutomationId == reviewId
                            || button.AutomationId == "sr5-career-spirit-fettering-confirm"), "An uncertain save exposed a new review or confirmation.");
                        if (scenario == "stop-recovery")
                        {
                            probe.PendingRead = "Lookup";
                            probe.Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                            probe.Release.Reset();
                            Task recovery = ui.BeginAsyncVoid(() => ((IButtonController)Button("sr5-career-spirit-fettering-recover")).SendClicked());
                            try
                            {
                                await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                                ((IButtonController)Button("sr5-career-spirit-fettering-stop")).SendClicked();
                                probe.Release.Set();
                                await JoinIssuedPageAsync(recovery);
                                RequireClearedProgress();
                                Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) == pending && probe.Commits == 1
                                    && Button("sr5-career-spirit-fettering-recover").IsEnabled,
                                    "Stopped recovery lost or replayed the original operation, or disabled its next check.");
                                Require(!IssuedElements(page).OfType<Label>().Any(label => label.Text?.StartsWith("Saved.", StringComparison.Ordinal) == true),
                                    "Stopped recovery published unverified success.");
                            }
                            finally
                            {
                                probe.Release.Set();
                                await JoinIssuedPageAsync(recovery);
                                probe.PendingRead = null;
                            }
                        }
                        await Tap(Button("sr5-career-spirit-fettering-recover"));
                    }
                    Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null
                        && runtime.Coordinator.State.ContentRevision == 2 && runtime.Coordinator.State.SavedRevision == 2
                        && probe.Commits == 1, "Career recovery did not reconcile the real saved receipt once.");
                    Require(IssuedElements(page).OfType<Label>().Any(label => label.Text?.StartsWith("Saved.", StringComparison.Ordinal) == true),
                        "Verified Career save lacked visible completion feedback.");
                }
                Console.WriteLine($"PASS SpiritFettered Career/{entity}/{scenario}");
            }
            finally
            {
                probe.Release.Set();
                await JoinIssuedPageAsync(action);
                SpiritFeedbackLifecycle(page, "OnDisappearing");
                probe.Release.Dispose();
            }
        }
        Console.WriteLine("PASS SpiritFettered 14 real Core Career page cases");
        Console.WriteLine("PASS SpiritFettered 2 full-journal Career page cases");
    }

    public class SpiritCareerFeedbackProbe : DispatchProxy
    {
        public ICharacterCareerSpiritFetteringService Inner = null!;
        public string Scenario = "";
        public string? PendingRead;
        public int Commits, Lookups, Lists, Finalizes;
        public TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release = new();
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == "List") Lists++;
            if (method.Name == nameof(ICharacterCareerSpiritFetteringService.FinalizeDispatch)) Finalizes++;
            if (Scenario == "journal-full" && method.Name is "Commit" or "Lookup" or nameof(ICharacterCareerSpiritFetteringService.FinalizeDispatch))
            {
                if (method.Name == "Commit") Commits++;
                if (method.Name == "Lookup") Lookups++;
                throw new InvalidOperationException("Full journal must not dispatch a service commit, lookup or finalize.");
            }
            if (method.Name == PendingRead)
            {
                Entered.TrySetResult();
                Require(Release.Wait(TimeSpan.FromSeconds(15)), "Career read was not released.");
                if (Scenario == "preview-error") throw new IOException("Simulated missing Career preview reply.");
            }
            if (method.Name == "Commit")
            {
                Commits++;
                var result = method.Invoke(Inner, args);
                Entered.TrySetResult();
                Require(Release.Wait(TimeSpan.FromSeconds(15)), "Career reply was not released.");
                if (Scenario == "lost-reply") throw new IOException("Simulated missing Career commit reply.");
                return result;
            }
            if (method.Name == "Lookup" && ++Lookups == 1 && Scenario is "lost-reply" or "stop-recovery")
                throw new IOException("Simulated first receipt lookup failure.");
            return method.Invoke(Inner, args);
        }
    }

    private static void SpiritFeedbackLifecycle(NativePageBase page, string method)
        => page.GetType().GetMethod(method,
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
            binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);

    public class SpiritFetteredFeedbackProbe : DispatchProxy
    {
        public ICharacterOverviewPresenter Inner = null!;
        public bool DelaySave, SaveSucceeded;
        public string Scenario = "";
        public int Applies, Saves;
        public TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            string name = method!.Name;
            if (name == "ApplySpiritFetteredEditAsync") return ApplyAsync((SpiritFetteredEditRequest)args![0]!);
            if (name == "SaveAsync" && args is [OwnerContextStamp owner, CharacterWorkspaceId id, long revision, CancellationToken token])
                return SaveAsync(owner, id, revision, token);
            return method.Invoke(Inner, args);
        }
        private async Task ApplyAsync(SpiritFetteredEditRequest request)
        {
            Applies++;
            await Inner.ApplySpiritFetteredEditAsync(Scenario == "apply-rejected"
                ? request with { ExpectedContentRevision = request.ExpectedContentRevision + 1 } : request, default);
            if (!DelaySave || Scenario == "apply-rejected") await HoldAsync();
        }
        private async Task<CommandResult<WorkspaceSaveReceipt>> SaveAsync(OwnerContextStamp owner,
            CharacterWorkspaceId id, long revision, CancellationToken token)
        {
            Saves++;
            var result = await ((IOwnerBoundWorkspacePersistencePresenter)Inner).SaveAsync(owner, id,
                Scenario == "save-rejected" ? revision + 1 : revision, token);
            SaveSucceeded = result.Success;
            if (DelaySave) await HoldAsync();
            if (Scenario == "lost-reply") throw new IOException("Simulated missing reply after actual persistence.");
            return result;
        }
        private async Task HoldAsync()
        {
            Entered.TrySetResult();
            await Release.Task;
        }
    }
}

public interface ISpiritFetteredFeedbackPresenter : ICharacterOverviewPresenter, IOwnerBoundWorkspacePersistencePresenter { }
