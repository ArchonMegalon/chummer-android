using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerMartialWaitFeedbackAsync(string contentRoot)
    {
        string sources = Directory.CreateTempSubdirectory("chummer-martial-feedback-").FullName;
        var priorCulture = CultureInfo.CurrentUICulture;
        try
        {
            // Use the owned corpus and a fixture profile enabling the martial arts source.
            string data = Directory.Exists(Path.Combine(contentRoot, "data"))
                ? Path.Combine(contentRoot, "data") : Path.Combine(contentRoot, "Chummer", "data");
            string target = Directory.CreateDirectory(Path.Combine(sources, "data")).FullName;
            foreach (string file in Directory.EnumerateFiles(data))
                if (Path.GetFileName(file) != "settings.xml")
                    File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            var settings = XDocument.Load(Path.Combine(data, "settings.xml"));
            var books = settings.Root!.Element("settings")!.Elements("setting")
                .Single(x => x.Element("id")!.Value == "223a11ff-80e0-428b-89a9-6ef1c243b8b6").Element("books")!;
            if (!books.Elements("book").Any(x => x.Value == "RG")) books.Add(new XElement("book", "RG"));
            settings.Save(Path.Combine(target, "settings.xml"));
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                foreach (string scenario in new[] { "confirm", "recover", "switched", "dirty", "departed", "reopened" })
                {
                    bool cancel = scenario == "recover";
                    var service = DispatchProxy.Create<ICharacterCareerMartialAcquisitionService, CareerMartialFeedbackProxy>();
                    var gate = (CareerMartialFeedbackProxy)service;
                    using var release = new ManualResetEventSlim();
                    using var listRelease = new ManualResetEventSlim();
                    using var lookupRelease = new ManualResetEventSlim();
                    gate.Release = release;
                    gate.ListRelease = listRelease;
                    gate.LookupRelease = lookupRelease;
                    await using var runtime = new NativeRewardRuntime(sources, retainedRuleSources: true,
                        martialAcquisitionDecorator: inner => { gate.Inner = inner; return service; });
                    await runtime.Coordinator.InitializeAsync();
                    await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    await runtime.LoadRunnerAsync("""
                        <character><name>Martial feedback fixture</name><gameedition>SR5</gameedition>
                        <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                        <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                        <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                        <created>True</created><karma>100</karma><nuyen>1000</nuyen>
                        <attributes><attribute><name>EDG</name><base>4</base><karma>0</karma><totalvalue>4</totalvalue></attribute></attributes>
                        <newskills><skills/></newskills><martialarts/><contacts/><expenses/><improvements/>
                        <notes>Retain unrelated data</notes></character>
                        """);
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                    var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                        ?? throw new InvalidOperationException("SETUP: saved Career runner was not admitted.");
                    var page = new CareerMartialAcquisitionPage(runtime.Coordinator, entry);
                    var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                    void RequireLoading()
                    {
                        Require(body.Children.Count == 3
                            && body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-martial-loading"
                                && x.IsVisible && x.Text == Sr5CareerFlowStrings.Text("Loading…"))
                            && body.Children.OfType<ActivityIndicator>().SingleOrDefault() is { IsVisible: true, IsRunning: true }
                            && !body.Children.Any(x => x is Button or Picker),
                            "Martial catalog loading must show localized feedback and activity without old content or actions.");
                    }
                    RequireLoading();
                    var root = new ContentPage();
                    var navigation = new NavigationPage(root);
                    await navigation.PushAsync(page, false);
                    var window = new Window(navigation);
                    Task? waiting = null;
                    Task? loading = null;
                    Button Find(string id) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == id);
                    async Task Click(Button button)
                    {
                        await ui.DrainDispatchedAsyncVoidAsync();
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                        await ui.DrainDispatchedAsyncVoidAsync();
                    }
                    try
                    {
                        loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                        await gate.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Require(!loading.IsCompleted, "The initial martial catalog read was not held.");
                        RequireLoading();
                        listRelease.Set();
                        await JoinIssuedPageAsync(loading);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(!body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-martial-loading")
                            && !body.Children.OfType<ActivityIndicator>().Any(x => x.IsVisible && x.IsRunning),
                            "Martial loading feedback remained after the initial catalog read.");
                        Require(!Find("sr5-career-martial-stop").IsVisible, "Stop waiting was visible while idle.");
                        await Click(Find("sr5-career-martial-art"));
                        var reviews = body.Children.OfType<Button>()
                            .Where(x => x.AutomationId?.StartsWith("sr5-career-martial-review-", StringComparison.Ordinal) == true).ToArray();
                        Require(reviews.Length >= 20, "SETUP: fixture needs a long, available martial arts catalog.");
                        var button = reviews[^1];
                        var oldChoice = Find("sr5-career-martial-art");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        listRelease.Reset();
                        gate.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                        RequireLoading();
                        await gate.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        ((IButtonController)button).SendClicked();
                        ((IButtonController)oldChoice).SendClicked();
                        Require(gate.PreviewCalls == 0 && reviews.All(x => !body.Children.Contains(x)),
                            "Martial re-entry retained the old catalog or admitted an old review callback.");
                        RequireLoading();
                        if (cancel)
                        {
                            IssuedPageLifecycle(page, "OnDisappearing");
                            var departedCatalogBody = body.Children.ToArray();
                            listRelease.Set();
                            await JoinIssuedPageAsync(loading);
                            await ui.DrainDispatchedAsyncVoidAsync();
                            Require(body.Children.SequenceEqual(departedCatalogBody), "A departed martial catalog read rendered its stale return.");
                            listRelease.Reset();
                            gate.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                            loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                            await gate.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                            RequireLoading();
                        }
                        listRelease.Set();
                        await JoinIssuedPageAsync(loading);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(!body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-martial-loading")
                            && !body.Children.OfType<ActivityIndicator>().Any(x => x.IsVisible && x.IsRunning),
                            "Martial re-entry did not replace loading feedback with the current catalog.");
                        reviews = body.Children.OfType<Button>()
                            .Where(x => x.AutomationId?.StartsWith("sr5-career-martial-review-", StringComparison.Ordinal) == true).ToArray();
                        Require(reviews.Length >= 20, "Martial re-entry did not restore the selected art catalog.");
                        button = reviews[^1];
                        var normalLabel = button.Text;
                        var stop = Find("sr5-career-martial-stop");
                        var close = Find("sr5-career-martial-close");
                        waiting = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Require(ReferenceEquals(body, ((ScrollView)page.Content!).Content)
                            && body.Children.Contains(button) && button.Text == Sr5CareerFlowStrings.Text("Checking learning…"),
                            "The tapped catalog action did not show localized progress in place.");
                        Require(stop.IsVisible && stop.IsEnabled && body.Children.IndexOf(stop) == body.Children.IndexOf(button) + 1,
                            "Stop waiting must sit immediately below the waiting catalog action.");
                        Require(close.IsVisible && close.IsEnabled && reviews.All(x => !x.IsEnabled),
                            "Waiting must keep Close available and disable catalog actions.");
                        // The original callback owns the pump's async-void admission until it settles.
                        ((IButtonController)button).SendClicked();
                        Require(gate.PreviewCalls == 1, "A repeated tap admitted another preview.");
                        int beforeCancel = gate.ListCalls;
                        if (cancel) ((IButtonController)stop).SendClicked();
                        release.Set();
                        await JoinIssuedPageAsync(waiting);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(button.Text == normalLabel && !stop.IsVisible,
                            "The original action label or idle cancellation visibility was not restored.");
                        Require(!Find("sr5-career-martial-stop").IsVisible,
                            "Stop waiting remained visible after the action settled.");
                        bool hasReview = IssuedElements(page).Any(x => x.AutomationId == "sr5-career-martial-confirm");
                        Require(hasReview == !cancel, "Completion/cancellation did not preserve the preview outcome.");
                        if (cancel)
                            Require(Find(button.AutomationId!).IsEnabled && gate.CommitCalls == 0 && gate.ListCalls == beforeCancel
                                && !body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-martial-notice"),
                                "Stopping a martial preview must restore the available choice without an unavailable/error notice or a commit.");
                        if (!cancel) await Click(Find("sr5-career-martial-cancel"));
                        Require(Find(button.AutomationId!).Text == normalLabel,
                            "The idle catalog retained the waiting label.");

                        // Confirm a real Core acquisition, holding the receipt check after refresh.
                        // Recovery starts with an earlier canceled lookup so its refresh advances the page too.
                        await Click(Find(button.AutomationId!));
                        var confirm = Find("sr5-career-martial-confirm");
                        Require(body.Children.Contains(confirm) && confirm is { IsVisible: true, IsEnabled: true },
                            "SETUP: capture Confirm while it is an attached, enabled page control.");
                        // Retain the real page handler for an event already dispatched before
                        // disabling or detaching its control; normal input still uses SendClicked.
                        var dispatchedConfirm = typeof(Button).GetField(nameof(Button.Clicked), BindingFlags.Instance | BindingFlags.NonPublic)
                            ?.GetValue(confirm) as EventHandler
                            ?? throw new InvalidOperationException("SETUP: the real MAUI Confirm Clicked handler was not attached.");
                        var store = runtime.Services.GetRequiredService<IWorkspaceStore>();
                        var before = store.Get(entry.Runner.WorkspaceId).Value!;
                        var journal = new CareerMartialAcquisitionJournal(Path.Combine(runtime.StateDirectory, "career-martial-acquisition"));
                        gate.HoldLookup(cancel ? 1 : 2);
                        waiting = ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
                        await gate.LookupEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        var pending = journal.Read(entry.Owner, entry.Runner.WorkspaceId)
                            ?? throw new InvalidOperationException("Confirm did not retain the exact martial operation.");
                        Require(gate.CommitCalls == 1 && pending.Command == gate.Command,
                            "Confirm must dispatch and journal exactly one reviewed command.");
                        ((IButtonController)confirm).SendClicked();

                        void RequireRecovery()
                        {
                            Require(Find("sr5-career-martial-recover") is { IsVisible: true, IsEnabled: true }
                                && body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-martial-pending" && x.IsVisible)
                                && !body.Children.OfType<Element>().Any(x => x.AutomationId is "sr5-career-martial-unavailable"
                                    or "sr5-career-martial-confirm" or "sr5-career-martial-art")
                                && !Find("sr5-career-martial-stop").IsVisible
                                && journal.Read(entry.Owner, entry.Runner.WorkspaceId) == pending
                                && gate.CommitCalls == 1,
                                "Martial arts must offer the original pending recovery without another command.");
                        }

                        if (cancel)
                        {
                            Require(runtime.Presenter.State.SavedRevision == before.SavedRevision,
                                "SETUP: the first lookup must precede the saved-document refresh.");
                            ((IButtonController)Find("sr5-career-martial-stop")).SendClicked();
                            lookupRelease.Set();
                            await JoinIssuedPageAsync(waiting);
                            await ui.DrainDispatchedAsyncVoidAsync();
                            RequireRecovery();
                            gate.HoldLookup(gate.LookupCalls + 2);
                            waiting = ui.BeginAsyncVoid(() => ((IButtonController)Find("sr5-career-martial-recover")).SendClicked());
                            await gate.LookupEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        }

                        var saved = store.Get(entry.Runner.WorkspaceId).Value!;
                        var quote = gate.LastLookup?.Receipt?.Quote
                            ?? throw new InvalidOperationException("SETUP: Core did not return an applied martial receipt.");
                        Require(!waiting.IsCompleted && saved.SavedRevision == before.SavedRevision + 1
                            && runtime.Presenter.State.SavedRevision == saved.SavedRevision
                            && !runtime.Coordinator.IsCareerSocialEntryCurrent(entry)
                            && runtime.Coordinator.CaptureCareerSocialEntry() is { } refreshed
                            && refreshed.Owner == entry.Owner && refreshed.Runner.SameSelection(entry.Runner)
                            && quote.KarmaCost > 0 && quote.KarmaBefore == 100
                            && quote.KarmaAfter == quote.KarmaBefore - quote.KarmaCost
                            && decimal.Parse(XElement.Parse(saved.Document.Content).Element("karma")!.Value, CultureInfo.InvariantCulture) == quote.KarmaAfter,
                            "SETUP: the held second receipt lookup must follow adoption of the revised, once-charged saved runner.");
                        string savedNotice = string.Format(CultureInfo.CurrentCulture,
                            Sr5CareerFlowStrings.Text("Saved {0}. Karma: {1}."), quote.Name, quote.KarmaAfter);
                        if (scenario is not ("departed" or "reopened")) ((IButtonController)Find("sr5-career-martial-stop")).SendClicked();
                        if (scenario == "switched") await runtime.LoadRunnerAsync();
                        if (scenario == "dirty")
                        {
                            var state = runtime.Presenter.State;
                            var dirty = state with { Session = state.Session with
                            {
                                OpenWorkspaces = state.Session.OpenWorkspaces.Select(w => w.Id == state.WorkspaceId
                                    ? w with { ContentRevision = state.ContentRevision + 1 } : w).ToArray()
                            } };
                            runtime.Presenter.GetType().GetProperty("State")!.SetValue(runtime.Presenter, dirty);
                            Require(runtime.Coordinator.State.IsDirty, "SETUP: the retained draft must be dirty.");
                        }
                        if (scenario is "departed" or "reopened")
                        {
                            ((IButtonController)Find("sr5-career-martial-close")).SendClicked();
                            IssuedPageLifecycle(page, "OnDisappearing");
                        }
                        var departedBody = body.Children.ToArray();
                        int heldLookups = gate.LookupCalls, heldPreviews = gate.PreviewCalls;
                        if (scenario == "reopened")
                        {
                            Require(ReferenceEquals(navigation.Navigation.NavigationStack.Last(), root)
                                && !waiting.IsCompleted && !lookupRelease.IsSet,
                                "SETUP: Close must leave the page while the original Confirm receipt lookup is still held.");
                            await navigation.PushAsync(page, false).WaitAsync(TimeSpan.FromSeconds(10));
                            int appearances = ui.AsyncVoidStarts;
                            // The original callback still owns admission. Its task joins this actual
                            // appearance too, once both async-void callbacks have settled on the pump.
                            IssuedPageLifecycle(page, "OnAppearing");
                            RequireLoading();
                            Require(ui.AsyncVoidStarts > appearances && !waiting.IsCompleted && !lookupRelease.IsSet
                                && ReferenceEquals(navigation.Navigation.NavigationStack.Last(), page)
                                && journal.Read(entry.Owner, entry.Runner.WorkspaceId) == pending,
                                "The same page must start re-entry before the original Confirm is released, retaining its exact pending command.");
                            ((IButtonController)button).SendClicked();
                            ((IButtonController)confirm).SendClicked();
                            dispatchedConfirm(confirm, EventArgs.Empty);
                            Require(gate.PreviewCalls == heldPreviews && gate.CommitCalls == 1 && gate.LookupCalls == heldLookups,
                                "Re-entry admitted a stale preview, second submission or receipt check while the original Confirm was held.");
                            RequireLoading();
                        }
                        lookupRelease.Set();
                        await JoinIssuedPageAsync(waiting);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) == pending
                            && !body.Children.OfType<Label>().Any(x => x.Text == savedNotice),
                            "Cancellation must keep the original journal and must not announce a completed recovery.");
                        if (scenario is "switched" or "dirty" or "departed")
                        {
                            Require(!body.Children.OfType<Element>().Any(x => x.AutomationId == "sr5-career-martial-recover"),
                                "Cleanup rebound recovery into a switched, dirty or departed context.");
                            if (scenario == "departed") Require(body.Children.SequenceEqual(departedBody), "Departed cleanup rendered stale content.");
                            if (scenario == "dirty") Require(runtime.Coordinator.State.IsDirty, "Cleanup discarded the unsaved draft.");
                            if (scenario == "switched") Require(runtime.Coordinator.State.WorkspaceId == runtime.Id
                                && runtime.Id != entry.Runner.WorkspaceId, "Cleanup adopted the original runner after a switch.");
                            int lookups = gate.LookupCalls;
                            await Click(confirm);
                            Require(gate.CommitCalls == 1 && gate.LookupCalls == lookups,
                                "A stale Confirm callback admitted another command or receipt check.");
                            if (scenario == "departed")
                            {
                                Require(ReferenceEquals(navigation.Navigation.NavigationStack.Last(), root),
                                    "Close did not leave the page during the held receipt lookup.");
                                await navigation.PushAsync(page, false);
                                loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                                RequireLoading();
                                await JoinIssuedPageAsync(loading);
                                await ui.DrainDispatchedAsyncVoidAsync();
                                Require(ReferenceEquals(navigation.Navigation.NavigationStack.Last(), page)
                                    && !runtime.Coordinator.IsCareerSocialEntryCurrent(entry)
                                    && runtime.Coordinator.CaptureCareerSocialEntry() is { } returned
                                    && returned.Owner == entry.Owner && returned.Runner.SameSelection(entry.Runner)
                                    && returned.Runner.SavedRevision == saved.SavedRevision,
                                    "The same page must return against the current saved revision while its original entry stays stale.");
                                int previews = gate.PreviewCalls;
                                await Click(button);
                                await Click(confirm);
                                Require(gate.PreviewCalls == previews && gate.CommitCalls == 1 && gate.LookupCalls == lookups,
                                    "A callback from before departure admitted a preview, command or receipt check after return.");
                            }
                        }
                        if (scenario == "reopened")
                        {
                            Require(ReferenceEquals(navigation.Navigation.NavigationStack.Last(), page)
                                && !runtime.Coordinator.IsCareerSocialEntryCurrent(entry)
                                && runtime.Coordinator.CaptureCareerSocialEntry() is { } returned
                                && returned.Owner == entry.Owner && returned.Runner.SameSelection(entry.Runner)
                                && returned.Runner.SavedRevision == saved.SavedRevision && !runtime.Coordinator.State.IsDirty,
                                "Re-entry must retain the current saved runner after the departed Confirm finishes.");
                            RequireRecovery();
                            Require(body.Children.OfType<Button>().Count() == 3
                                && body.Children.OfType<Button>().All(x => x.AutomationId is "sr5-career-martial-recover"
                                    or "sr5-career-martial-stop" or "sr5-career-martial-close")
                                && Find("sr5-career-martial-close") is { IsVisible: true, IsEnabled: true }
                                && !body.Children.OfType<ActivityIndicator>().Any(x => x.IsVisible || x.IsRunning)
                                && !body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-martial-progress" && x.IsVisible)
                                && !body.Children.OfType<Label>().Any(x => x.AutomationId is "sr5-career-martial-notice"
                                    or "sr5-career-martial-loading"),
                                "The completed departed Confirm must leave enabled recovery without stale results, busy feedback or new learning controls.");
                            await Click(button);
                            Require(!confirm.IsEnabled && confirm.Parent is null && !body.Children.Contains(confirm),
                                "The old Confirm must remain disabled and detached after re-entry replaces the action controls.");
                            int callbacks = ui.AsyncVoidStarts;
                            ((IButtonController)confirm).SendClicked();
                            Require(ui.AsyncVoidStarts == callbacks,
                                "Normal input on the disabled old Confirm dispatched a page callback.");
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => dispatchedConfirm(confirm, EventArgs.Empty)));
                            await ui.DrainDispatchedAsyncVoidAsync();
                            Require(gate.PreviewCalls == heldPreviews && gate.CommitCalls == 1 && gate.LookupCalls == heldLookups,
                                "A callback from before departure admitted work after the original Confirm finished on the reopened page.");
                            RequireRecovery();
                            RequireSameRewardDocument(saved, store.Get(entry.Runner.WorkspaceId).Value!);
                        }

                        if (scenario is not ("switched" or "dirty"))
                        {
                            RequireRecovery();
                            int lookups = gate.LookupCalls;
                            var recover = Find("sr5-career-martial-recover");
                            if (scenario == "confirm")
                            {
                                int lists = gate.ListCalls;
                                listRelease.Reset();
                                gate.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                                waiting = ui.BeginAsyncVoid(() => ((IButtonController)recover).SendClicked());
                                await gate.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
                                void RequireSettled()
                                {
                                    Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null
                                        && gate.CommitCalls == 1 && gate.LookupCalls == lookups + 2
                                        && body.Children.OfType<Label>().Count(x => x.IsVisible && x.Text == savedNotice
                                            && x.AutomationId == "sr5-career-martial-notice") == 1
                                        && !body.Children.OfType<Element>().Any(x => x.AutomationId is "sr5-career-martial-confirm"
                                            or "sr5-career-martial-recover" or "sr5-career-martial-art" or "sr5-career-martial-pending"),
                                        "A catalog read must preserve the settled receipt without obsolete work or a second dispatch.");
                                }

                                RequireSettled();
                                Require(!waiting.IsCompleted && !recover.IsEnabled && recover.Parent is null
                                    && Find("sr5-career-martial-close").IsEnabled
                                    && body.Children.OfType<Label>().Any(x => x.IsVisible && x.AutomationId == "sr5-career-martial-progress"
                                        && x.Text == Sr5CareerFlowStrings.Text("Loading…")),
                                    "The receipt must precede catalog completion and replace the old recovery controls.");
                                ((IButtonController)Find("sr5-career-martial-stop")).SendClicked();
                                await waiting.WaitAsync(TimeSpan.FromSeconds(5));
                                RequireSettled();
                                Require(!listRelease.IsSet && Find("sr5-career-martial-reload") is { IsVisible: true, IsEnabled: true }
                                    && body.Children.OfType<Label>().Any(x => x.IsVisible && x.AutomationId == "sr5-career-martial-catalog-status"
                                        && x.Text == Sr5CareerFlowStrings.Text("Loading canceled. Retry when you are ready."))
                                    && !Find("sr5-career-martial-stop").IsVisible,
                                    "Stop must release the page before Core returns and allow a catalog-only retry.");
                                listRelease.Set();
                                int staleStarts = ui.AsyncVoidStarts;
                                ((IButtonController)recover).SendClicked();
                                Require(ui.AsyncVoidStarts == staleStarts && !recover.IsEnabled,
                                    "The retired recovery control must remain disabled.");
                                await ui.DrainDispatchedAsyncVoidAsync();
                                RequireSettled();
                                gate.FailNextList = true;
                                await Click(Find("sr5-career-martial-reload"));
                                RequireSettled();
                                Require(gate.ListCalls == lists + 2 && !gate.FailNextList
                                    && body.Children.OfType<Label>().Any(x => x.IsVisible && x.AutomationId == "sr5-career-martial-catalog-status"
                                        && x.Text == Sr5CareerFlowStrings.Text("Choices could not be loaded.")),
                                    "A delayed return replaced the stopped catalog or the retry missed its read.");
                                await Click(Find("sr5-career-martial-reload"));
                                Require(gate.ListCalls == lists + 3 && Find("sr5-career-martial-art").IsEnabled
                                    && !body.Children.OfType<Element>().Any(x => x.AutomationId == "sr5-career-martial-reload"),
                                    "Only a fresh catalog may restore learning choices.");
                                Console.WriteLine("PASS Martial arts receipt precedes catalog, Stop detaches the read and retry never resubmits.");
                            }
                            else await Click(recover);
                            Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null && gate.LookupCalls == lookups + 2
                                && body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-martial-notice"
                                    && x.IsVisible && x.Text == savedNotice)
                                && !body.Children.OfType<Element>().Any(x => x.AutomationId is "sr5-career-martial-recover"
                                    or "sr5-career-martial-pending" or "sr5-career-martial-unavailable"),
                                "Explicit recovery must resolve the original receipt and show its saved name and Karma.");
                        }
                        Require(gate.CommitCalls == 1 && gate.Lookups.All(x => x.Owner == entry.Owner
                            && x.Workspace == entry.Runner.WorkspaceId && x.Operation == pending.Command.Request.OperationId
                            && x.Digest == pending.CommandDigest), "Recovery changed the saved operation or committed it again.");
                        RequireSameRewardDocument(saved, store.Get(entry.Runner.WorkspaceId).Value!);
                        if (scenario == "departed")
                            Console.WriteLine("PASS Martial arts same-page return after late receipt lookup adopts the current revision and recovers only the original command.");
                        if (scenario == "reopened")
                            Console.WriteLine("PASS Martial arts same-page re-entry during a held Confirm survives its completion and recovers only the original saved command.");
                        if (scenario is "switched" or "dirty") continue;
                        await Click(Find("sr5-career-martial-close"));
                        Require(ReferenceEquals(navigation.Navigation.NavigationStack.Last(), root), "Ordinary Close did not leave the page.");
                    }
                    finally
                    {
                        listRelease.Set();
                        release.Set();
                        lookupRelease.Set();
                        if (loading is not null) await JoinIssuedPageAsync(loading);
                        if (waiting is not null) await JoinIssuedPageAsync(waiting);
                        IssuedPageLifecycle(page, "OnDisappearing");
                        window.Page = null;
                    }
                }
            });
            Console.WriteLine("PASS Martial arts loading, stale returns, preview, stopped Confirm/Recover receipts, exact recovery and Close.");
        }
        finally
        {
            CultureInfo.CurrentUICulture = priorCulture;
            Directory.Delete(sources, true);
        }
    }
}

// Delay real Core catalog, preview and receipt responses; the shipping service supplies all results.
public class CareerMartialFeedbackProxy : DispatchProxy
{
    public ICharacterCareerMartialAcquisitionService Inner = null!;
    public ManualResetEventSlim Release = null!;
    public ManualResetEventSlim ListRelease = null!;
    public TaskCompletionSource ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int PreviewCalls;
    public int ListCalls;
    public bool FailNextList;
    public ManualResetEventSlim LookupRelease = null!;
    public TaskCompletionSource LookupEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int LookupCalls;
    public int CommitCalls;
    public CharacterCareerMartialAcquisitionCommand? Command;
    public CharacterCareerMartialAcquisitionResult? LastLookup;
    public readonly List<(OwnerContextStamp Owner, CharacterWorkspaceId Workspace, Guid Operation, string Digest)> Lookups = [];
    private int _heldLookup;

    public void HoldLookup(int call)
    {
        LookupRelease.Reset();
        LookupEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _heldLookup = call;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod!.Name == nameof(ICharacterCareerMartialAcquisitionService.List))
        {
            bool fail = FailNextList;
            FailNextList = false;
            Interlocked.Increment(ref ListCalls);
            ListEntered.TrySetResult();
            if (!ListRelease.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Martial catalog read was not released.");
            if (fail) throw new IOException("Controlled martial catalog read failure.");
        }
        if (targetMethod!.Name == nameof(ICharacterCareerMartialAcquisitionService.Preview))
        {
            Interlocked.Increment(ref PreviewCalls);
            Entered.TrySetResult();
            if (!Release.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Martial preview gate was not released.");
        }
        if (targetMethod.Name == nameof(ICharacterCareerMartialAcquisitionService.Commit))
        {
            Interlocked.Increment(ref CommitCalls);
            Command = (CharacterCareerMartialAcquisitionCommand)args![1]!;
        }
        if (targetMethod.Name == nameof(ICharacterCareerMartialAcquisitionService.Lookup))
        {
            Lookups.Add(((OwnerContextStamp)args![0]!, (CharacterWorkspaceId)args[1]!, (Guid)args[2]!, (string)args[3]!));
            if (Interlocked.Increment(ref LookupCalls) == _heldLookup)
            {
                LookupEntered.TrySetResult();
                if (!LookupRelease.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Martial receipt lookup was not released.");
            }
        }
        try
        {
            var result = targetMethod.Invoke(Inner, args);
            if (targetMethod.Name == nameof(ICharacterCareerMartialAcquisitionService.Lookup))
                LastLookup = (CharacterCareerMartialAcquisitionResult?)result;
            return result;
        }
        catch (TargetInvocationException error) when (error.InnerException is { } inner)
        { ExceptionDispatchInfo.Capture(inner).Throw(); throw; }
    }
}
