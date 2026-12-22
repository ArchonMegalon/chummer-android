using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCreationAutosaveAsync(string contentRoot)
    {
        await VerifyMundaneEdgeAutosave496Async(contentRoot);
        await VerifyAttributeWriterContentionAsync(contentRoot, changeOwner: false);
        await VerifyAttributeWriterContentionAsync(contentRoot, changeOwner: true);
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            int scaleUiThread = Environment.CurrentManagedThreadId;
            object version = new();
            bool allowed = false;
            int checks = 0;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var release = new ManualResetEventSlim();
            var scale = new CreationIntegerSlider("autosave-background-scale", "Rating", () => 1,
                () => (1, 6, true), _ => Task.CompletedTask, selectionVersion: () => version,
                prepareSelection: rating =>
                {
                    Require(Environment.CurrentManagedThreadId == scaleUiThread, "Draft capture left the UI thread.");
                    bool captured = allowed;
                    return () =>
                    {
                        Require(Environment.CurrentManagedThreadId != scaleUiThread, "Scale rules blocked the UI thread.");
                        Interlocked.Increment(ref checks);
                        if (!captured)
                        {
                            entered.TrySetResult();
                            Require(release.Wait(TimeSpan.FromSeconds(10)), "Scale worker was not released.");
                        }
                        return captured;
                    };
                });
            Task oldScale = scale.ScalePreparation;
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Require(!oldScale.IsCompleted, "Scale work was not blocked independently of the UI.");
                allowed = true;
                version = new();
                scale.UpdateProjection();
                release.Set();
                await oldScale.WaitAsync(TimeSpan.FromSeconds(5));
                await scale.ScalePreparation.WaitAsync(TimeSpan.FromSeconds(5));
                Require(checks == 7, "Retired scale continued evaluating its remaining ratings.");
                Require(scale.RatingScale.Children.OfType<Label>().All(x => x.TextDecorations == TextDecorations.None),
                    "A retired scale result overwrote current affordances.");
                int completedChecks = checks;
                scale.UpdateProjection();
                Require(checks == completedChecks, "An unchanged allocation repeated scale evaluation.");
            }
            finally { release.Set(); }
            Console.WriteLine("PASS background scale: responsive UI, immutable capture, stale rejection, cached result");
            await VerifyAttributeReadContentionAsync(contentRoot);
            foreach (string scenario in new[] { "saved", "departure", "unknown", "owner-aba", "dependent-skills",
                         "stale-preview", "stale-confirm" })
            {
                var owners = new ControlledLinkedOwner();
                AttributesCommitProbe? probe = null;
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                    creationFinalization: true, creationAttributes: true, creationSkills: true,
                    productionCreationOverview: true, attributesDecorator: actual => probe = new(actual));
                var before = PrepareActualFinalizationReadyContext(runtime,
                    stopBeforeAttributes: scenario != "dependent-skills", stopBeforeQualities: scenario == "dependent-skills");
                await HydrateFinalizationOwnerAsync(runtime, owners, before);
                var state = runtime.Coordinator.LoadCreationAttributes().Value!;
                var page = new CreationAttributesPage(runtime.Coordinator, state);
                var navigation = new NavigationPage(page);
                var window = new Window(navigation);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                int uiThread = Environment.CurrentManagedThreadId;
                probe!.BeforeRead = () => Require(Environment.CurrentManagedThreadId != uiThread,
                    "Autosave performed a Core source/store read on the UI thread.");
                Require(!MinimalVisible(page).OfType<Button>().Any(button =>
                    button.AutomationId == "creation-attributes-prepare-preview"), "Attributes still requires review.");
                var slider = MinimalVisible(page).OfType<Slider>().Single(x => x.AutomationId == "creation-attributes-slider-bod");
                var attributeControls = MinimalVisible(page).ToList();
                var lockNotice = attributeControls.SingleOrDefault(x =>
                    x.AutomationId == "creation-attributes-foundation-lock-notice");
                Require(state.PendingDraft is null
                        ? lockNotice is Label { Text.Length: > 0 }
                          && attributeControls.IndexOf(lockNotice) < attributeControls.IndexOf(slider)
                        : lockNotice is null,
                    "The foundation lock must be disclosed before the first editable attribute, without treating saved drafts as new.");
                Require(probe.ConfirmCalls == 0, "Showing the foundation warning must not save an allocation.");
                ((ISliderController)slider).SendDragStarted();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => slider.Value = 2));
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => slider.Value = 3));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(probe!.ConfirmCalls == 0, "A live drag wrote intermediate values.");
                if (scenario == "stale-preview") probe.RefusePreview = true;
                if (scenario == "stale-confirm") probe.RefuseConfirmation = true;
                ((ISliderController)slider).SendDragCompleted();
                if (scenario == "unknown") probe.AfterConfirm = () => throw new IOException("synthetic-lost-result");
                if (scenario == "owner-aba") { var owner = owners.Current; owners.Set(ContactsOwnerB); owners.Set(owner); }
                if (scenario == "departure") IssuedPageLifecycle(page, "OnDisappearing");
                if (scenario == "saved")
                {
                    // No explicit flush: prove the actual idle timer initiates persistence.
                    var status = MinimalVisible(page).OfType<Label>().Single(x => x.AutomationId == "creation-attributes-save-status");
                    for (int wait = 0; wait < 400 && status.Text != PhoneStrings.Get("CreationAutosaveSaved", "Saved"); wait++)
                        await Task.Delay(50);
                    Require(status.Text == PhoneStrings.Get("CreationAutosaveSaved", "Saved") && probe.ConfirmCalls == 1,
                        "The automatic idle save never completed.");
                }
                bool saved = await page.FlushAutosaveAsync();
                Require(saved == (scenario is "saved" or "departure" or "dependent-skills"), "Autosave misreported " + scenario);
                int confirms = probe.ConfirmCalls;
                Require(confirms == (scenario is "owner-aba" or "stale-preview" ? 0 : 1), "Autosave commit count is wrong.");
                int previews = probe.PreviewCalls;
                if (scenario is "stale-preview" or "stale-confirm")
                {
                    var reopen = MinimalVisible(page).OfType<Button>().SingleOrDefault(x =>
                        x.AutomationId == "creation-attributes-open-runner-list");
                    Require(reopen is { IsEnabled: true }, "Stale Attributes must offer a visible way to reopen.");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    Require(!await page.FlushAutosaveAsync() && probe.PreviewCalls == previews && probe.ConfirmCalls == confirms,
                        "Leaving the stale page retried the refused edit.");
                }
                Require(await page.FlushAutosaveAsync() == saved && probe.ConfirmCalls == confirms,
                    "Autosave replayed a completed or uncertain write.");
                var cold = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                if (scenario is "owner-aba" or "stale-preview" or "stale-confirm") RequireSameRewardDocument(before, cold);
                else Require(cold.Document.AuxiliaryState.CharacterCreationAttributesDraft!.Attributes
                    .Single(x => x.AttributeId == "BOD").Current == 3, "Autosave lost the final attribute value on cold read.");
                if (scenario is "saved" or "dependent-skills")
                {
                    var next = page.ToolbarItems.Single(item => item.AutomationId == "creation-review-next-action");
                    var command = next.Command ?? throw new InvalidOperationException("Missing Attributes Continue command.");
                    Require(command.CanExecute(next.CommandParameter), "Continue is unavailable after a successful autosave.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() =>
                    {
                        command.Execute(next.CommandParameter);
                        command.Execute(next.CommandParameter);
                    }));
                    bool expectedPage = scenario == "dependent-skills"
                        ? navigation.Navigation.NavigationStack.Last() is CreationSkillsReReviewPage
                        : navigation.Navigation.NavigationStack.Last() is CreationSkillsPage;
                    Require(expectedPage && navigation.Navigation.NavigationStack.Count == 2 && probe.ConfirmCalls == 1,
                        "Continue did not advance directly, or saved twice.");
                    if (scenario == "dependent-skills")
                        Require(JsonSerializer.Serialize(before.Document.AuxiliaryState.CharacterCreationSkillsDraft)
                            == JsonSerializer.Serialize(cold.Document.AuxiliaryState.CharacterCreationSkillsDraft)
                            && new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!.ContentRevision
                                == cold.ContentRevision,
                            "Opening the Skills repair discarded or silently rewrote historical choices.");
                }
                if (scenario is not ("stale-preview" or "stale-confirm"))
                    IssuedPageLifecycle(page, "OnDisappearing");
                Console.WriteLine("PASS attribute autosave: " + scenario);
            }

            var skillOwners = new ControlledLinkedOwner();
            SkillsRatingProbe? skillsProbe = null;
            await using var skillsRuntime = new NativeRewardRuntime(contentRoot, linkedOwners: skillOwners,
                creationFinalization: true, creationAttributes: true, creationSkills: true,
                productionCreationOverview: true, skillsDecorator: actual => skillsProbe = new(actual));
            var skillsBefore = PrepareActualFinalizationReadyContext(skillsRuntime, stopBeforeQualities: true);
            await HydrateFinalizationOwnerAsync(skillsRuntime, skillOwners, skillsBefore);
            var authority = skillsRuntime.Coordinator.LoadCreationSkills().Value!;
            var skillsPage = new CreationSkillsPage(skillsRuntime.Coordinator, authority);
            var skillsWindow = new Window(new NavigationPage(skillsPage));
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(skillsPage, "OnAppearing")));
            int skillsUiThread = Environment.CurrentManagedThreadId;
            skillsProbe!.BeforeLoad = skillsProbe.BeforePreview = () => Require(
                Environment.CurrentManagedThreadId != skillsUiThread,
                "Skill autosave performed a Core source/store read on the UI thread.");
            Require(!MinimalVisible(skillsPage).OfType<Button>().Any(x => x.AutomationId is
                "creation-skills-review" or "creation-skills-review-top"), "Skills still requires review.");
            var detailsToggle = MinimalVisible(skillsPage).OfType<Button>().Single(x =>
                x.AutomationId == "creation-skills-details-toggle");
            Require(!MinimalVisible(skillsPage).Any(x => x.AutomationId == "creation-skills-binding")
                && MinimalVisible(skillsPage).Any(x => x.AutomationId == "creation-skills-budgets")
                && MinimalVisible(skillsPage).Any(x => x.AutomationId == "creation-skills-native-language")
                && MinimalVisible(skillsPage).Any(x => x.AutomationId == "creation-skills-save-status"),
                "Only bookkeeping belongs in collapsed details; budgets, native language and save status must stay visible.");
            ((IButtonController)detailsToggle).SendClicked();
            Require(MinimalVisible(skillsPage).OfType<Label>().Any(x => x.AutomationId == "creation-skills-binding")
                && skillsProbe.ConfirmCalls == 0,
                "Expanding Skills details must expose its exact binding without saving.");
            ((IButtonController)detailsToggle).SendClicked();
            Require(!MinimalVisible(skillsPage).Any(x => x.AutomationId == "creation-skills-binding"),
                "Skills details did not collapse.");
            var source = CreationSkillsPhoneAuthority.AvailableActiveSkills(authority).Skip(20)
                .First(x => x.Specializations.Count > 6);
            string token = new(source.SourceSkillId.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
            int browsingReads = skillsProbe.LoadCalls + skillsProbe.PreviewCalls;
            await VerifySkillsSearchPagerLifetimeAsync(ui, skillsPage, source.Name);
            Require(skillsProbe.LoadCalls + skillsProbe.PreviewCalls == browsingReads && skillsProbe.ConfirmCalls == 0,
                "Search and pager lifetime checks reread or saved the runner.");
            var search = MinimalVisible(skillsPage).OfType<SearchBar>().Single();
            var initialSlider = MinimalVisible(skillsPage).OfType<Slider>().First();
            // Real keyboard input delivers successive prefixes, not one full
            // query assignment. None may synchronously rebuild native controls.
            for (int length = 1; length <= source.Name.Length; length++)
            {
                search.Text = source.Name[..length];
                Require(ReferenceEquals(initialSlider, MinimalVisible(skillsPage).OfType<Slider>().First()),
                    "Typing a search prefix synchronously rebuilt the native catalog.");
            }
            await skillsPage.SearchRefresh.WaitAsync(TimeSpan.FromSeconds(5));
            Require(ReferenceEquals(search, MinimalVisible(skillsPage).OfType<SearchBar>().Single()),
                "Filtering replaced the focused search control.");
            ((IButtonController)detailsToggle).SendClicked();
            Require(!MinimalVisible(skillsPage).Any(x => x.AutomationId == "creation-skills-binding"),
                "A refreshed Skills page must start collapsed and ignore its retired disclosure toggle.");
            Slider SkillSlider() => MinimalVisible(skillsPage).OfType<Slider>().Single(x =>
                x.AutomationId == "creation-skills-slider-active-" + token);
            var skillSlider = SkillSlider();
            ((ISliderController)skillSlider).SendDragStarted();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => skillSlider.Value = 2));
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((ISliderController)skillSlider).SendDragCompleted()));
            await ui.DrainDispatchedAsyncVoidAsync();
            var picker = MinimalVisible(skillsPage).OfType<Picker>().Single(x =>
                x.AutomationId == "creation-skill-specialization-" + token);
            Require(picker.ItemsSource.Count == source.Specializations.Count + 1,
                "The specialization picker truncated admitted options.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => picker.SelectedIndex = source.Specializations.Count));
            Require(!MinimalVisible(skillsPage).OfType<Button>().Any(x =>
                x.AutomationId == "creation-skill-specialization-preview-" + token), "A dead Preview action remains.");
            var pendingDraft = typeof(CreationSkillsPage).GetField("_draft", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(skillsPage);
            Task settledSearch = skillsPage.SearchRefresh;
            search.Text = source.Name + " ";
            Require(ReferenceEquals(settledSearch, skillsPage.SearchRefresh)
                && ReferenceEquals(pendingDraft, typeof(CreationSkillsPage)
                    .GetField("_draft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(skillsPage)),
                "An equivalent query replaced pending Skills work.");
            Require(await skillsPage.FlushAutosaveAsync(), "Skill/specialization autosave failed.");
            Require(skillsProbe!.ConfirmCalls == 1, "Skill gesture and specialization were not coalesced.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => picker.SelectedIndex = 1));
            Require(await skillsPage.FlushAutosaveAsync() && skillsProbe.ConfirmCalls == 1,
                "A retired specialization picker dispatched another save.");
            var releaseSearchGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task gateOwner = (Task)typeof(NativePageBase).GetMethod("RunWithConditionalRefreshAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(skillsPage,
                    [new Func<Task<bool>>(() => releaseSearchGate.Task)])!;
            try
            {
                search.Text = "no-such-skill-12345";
                await skillsPage.SearchRefresh.WaitAsync(TimeSpan.FromSeconds(5));
                Require(SkillSlider().Value == 2, "Search rebuilt the catalog while another action owned the gate.");
            }
            finally { releaseSearchGate.TrySetResult(false); }
            await gateOwner.WaitAsync(TimeSpan.FromSeconds(5));
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(!MinimalVisible(skillsPage).OfType<Slider>().Any(), "Search does not filter the whole catalog.");
            search.Text = source.Name;
            await skillsPage.SearchRefresh.WaitAsync(TimeSpan.FromSeconds(5));
            Require(SkillSlider().Value == 2, "Search erased a saved rating.");
            var coldSkills = new FileWorkspaceStore(skillsRuntime.StateDirectory).Get(skillsRuntime.Id).Value!
                .Document.AuxiliaryState.CharacterCreationSkillsDraft!;
            Require(coldSkills.Skills.Single(x => x.SourceSkillId == source.SourceSkillId).SpecializationOptionId
                == source.Specializations.Last().OptionId, "Cold reopen lost the full-catalog specialization selection.");
            var retainedSlider = SkillSlider();
            search.Text = "departed-search-must-not-render";
            IssuedPageLifecycle(skillsPage, "OnDisappearing");
            await skillsPage.SearchRefresh.WaitAsync(TimeSpan.FromSeconds(5));
            Require(ReferenceEquals(retainedSlider, SkillSlider()), "A departed search rebuilt the old page.");
            Console.WriteLine("PASS coalesced searchable skill catalog, departure cancellation, immediate specialization, autosave and cold read");

            foreach (string outcome in new[] { "saved", "failed", "unknown" })
            {
                var footerPage = new AllocationFeedbackProbe(skillsRuntime.Coordinator, outcome);
                var status = AllocationFooter(footerPage, "feedback-probe-save-status");
                footerPage.Edit();
                footerPage.Refuse("Budget exceeded");
                Require(status.Text == "Budget exceeded", "Pending edits hid the refused gesture.");
                Task<bool> save = footerPage.FlushAutosaveAsync();
                footerPage.Refuse("Budget exceeded");
                Require(status.Text == PhoneStrings.Get("CreationAutosaveSaving", "Saving…"),
                    "Allocation feedback hid an active save.");
                footerPage.CompleteSave();
                bool saved = await save;
                Require(saved == (outcome == "saved"), "Footer changed the save result.");
                string expected = outcome == "saved" ? "Budget exceeded"
                    : outcome == "failed" ? "Focused save failure"
                    : PhoneStrings.Get("CreationAutosaveReopen", "Save could not be verified. Reopen this runner before editing again.");
                Require(status.Text == expected, "Save result hid the refusal or lost the critical failure.");
                footerPage.Refuse(null);
                Require(status.Text == (saved ? PhoneStrings.Get("CreationAutosaveSaved", "Saved") : expected),
                    "Clearing local feedback altered the last save status.");
            }
            Console.WriteLine("PASS fixed allocation footer: refusal, saving precedence, saved draft, failure and uncertain write");

            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(skillsPage, "OnAppearing")));
            search.Text = "";
            await skillsPage.SearchRefresh.WaitAsync(TimeSpan.FromSeconds(5));
            var ownerPager = MinimalVisible(skillsPage).OfType<Button>().Single(x =>
                x.AutomationId == "creation-skills-active-catalog-next");
            var skillsOwner = skillOwners.Current;
            skillOwners.Set(ContactsOwnerB);
            skillOwners.Set(skillsOwner);
            var renderField = typeof(CreationSkillsPage).GetField("_renderGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!;
            object? ownerRender = renderField.GetValue(skillsPage);
            int ownerReads = skillsProbe.LoadCalls + skillsProbe.PreviewCalls;
            Task ownerSearch = skillsPage.SearchRefresh;
            ((IButtonController)ownerPager).SendClicked();
            search.Text = "stale-owner-query";
            Require(Equals(ownerRender, renderField.GetValue(skillsPage))
                && ReferenceEquals(ownerSearch, skillsPage.SearchRefresh)
                && skillsProbe.LoadCalls + skillsProbe.PreviewCalls == ownerReads && skillsProbe.ConfirmCalls == 1,
                "An owner ABA admitted a retained Skills search or pager callback.");
            await ui.DrainDispatchedAsyncVoidAsync();
            IssuedPageLifecycle(skillsPage, "OnDisappearing");
            Console.WriteLine("PASS Skills retained search and pager reject an obsolete owner");
        });
    }

    private static async Task VerifySkillsSearchPagerLifetimeAsync(
        IssuedPageUiContext ui, CreationSkillsPage page, string query)
    {
        T Control<T>(string id) where T : Element
            => MinimalVisible(page).OfType<T>().Single(x => x.AutomationId == id);
        Slider[] Sliders() => MinimalVisible(page).OfType<Slider>().ToArray();
        Label Range() => Control<Label>("creation-skills-active-catalog-range");
        Task ClickAsync(Button button) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() =>
            ((IButtonController)button).SendClicked()));
        var search = Control<SearchBar>("creation-skills-search");
        string firstRange = Range().Text;
        var oldNext = Control<Button>("creation-skills-active-catalog-next");
        Require(oldNext.IsEnabled, "SETUP: Skills catalog has no second page.");
        await ClickAsync(oldNext);
        var secondRange = Range();
        var oldPrevious = Control<Button>("creation-skills-active-catalog-previous");
        Require(secondRange.Text != firstRange && oldPrevious.IsEnabled, "The current Skills pager did not advance.");
        await ClickAsync(oldNext);
        Require(ReferenceEquals(secondRange, Range()), "A detached Next callback rebuilt the current catalog.");
        await ClickAsync(oldPrevious);
        var returnedRange = Range();
        Require(returnedRange.Text == firstRange, "The current Skills pager did not return to page one.");
        await ClickAsync(oldPrevious);
        Require(ReferenceEquals(returnedRange, Range()), "A detached Previous callback rebuilt the current catalog.");

        var releaseGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task gateOwner = (Task)typeof(NativePageBase).GetMethod("RunWithConditionalRefreshAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page,
                [new Func<Task<bool>>(() => releaseGate.Task)])!;
        try
        {
            await ClickAsync(Control<Button>("creation-skills-active-catalog-next"));
            Require(ReferenceEquals(returnedRange, Range()), "A Skills pager bypassed the page action gate.");
        }
        finally { releaseGate.TrySetResult(false); }
        await gateOwner.WaitAsync(TimeSpan.FromSeconds(5));
        await ui.DrainDispatchedAsyncVoidAsync();

        var unfiltered = Sliders();
        var pendingPager = Control<Button>("creation-skills-active-catalog-next");
        search.Text = query;
        Task pending = page.SearchRefresh;
        search.Text = " " + query + " ";
        ((ISearchBarController)search).OnSearchButtonPressed();
        Require(ReferenceEquals(pending, page.SearchRefresh) && Sliders().SequenceEqual(unfiltered),
            "Equivalent trimmed text or IME submission restarted pending search or rebuilt its controls.");
        await ClickAsync(pendingPager);
        Require(Sliders().SequenceEqual(unfiltered), "A pager from the old query bypassed the debounce.");
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        var filtered = Sliders();
        Require(filtered.Length > 0 && filtered.Length < unfiltered.Length,
            "The settled Skills query did not filter the complete catalog.");
        search.Text = query + "  ";
        Require(ReferenceEquals(pending, page.SearchRefresh), "A settled equivalent query started another debounce.");
        await page.SearchRefresh.WaitAsync(TimeSpan.FromSeconds(5));
        Require(Sliders().SequenceEqual(filtered)
            && ReferenceEquals(search, Control<SearchBar>("creation-skills-search")) && search.Text == query + "  ",
            "An equivalent query replaced controls or rewrote the retained keyboard text.");

        const string departedQuery = "no-such-skills-before-departure-13009";
        search.Text = departedQuery;
        Task departedSearch = page.SearchRefresh;
        Require(Sliders().SequenceEqual(filtered), "SETUP: Skills query rendered before departure within its debounce.");
        IssuedPageLifecycle(page, "OnDisappearing");
        await departedSearch.WaitAsync(TimeSpan.FromSeconds(5));
        Require(Sliders().SequenceEqual(filtered), "A canceled search rebuilt the departed appearance.");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        Require(Sliders().Length == 0 && search.Text == departedQuery
            && ReferenceEquals(search, Control<SearchBar>("creation-skills-search")),
            "Re-entry retained the typed text with the filter from the old appearance.");

        search.Text = "";
        await page.SearchRefresh.WaitAsync(TimeSpan.FromSeconds(5));
        var departedPager = Control<Button>("creation-skills-active-catalog-next");
        var departedRange = Range();
        IssuedPageLifecycle(page, "OnDisappearing");
        await ClickAsync(departedPager);
        Require(ReferenceEquals(departedRange, Range()), "A pager rebuilt its departed appearance.");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        var freshRange = Range();
        await ClickAsync(departedPager);
        Require(ReferenceEquals(freshRange, Range()) && freshRange.Text == firstRange,
            "A pager from an earlier appearance changed the retained page.");
        Console.WriteLine("PASS Skills pending/settled trimmed query deduplication, retained text/filter, IME control identity, stale/gated pagers");
    }

    internal static async Task VerifyMundaneEdgeAutosave496Async(string contentRoot)
    {
        string directory = Directory.CreateTempSubdirectory("chummer-496-edge-autosave-").FullName;
        try
        {
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                CharacterWorkspaceId id;
                var expected = new Dictionary<string, int>(StringComparer.Ordinal)
                {
                    ["BOD"] = 1, ["AGI"] = 1, ["REA"] = 1, ["STR"] = 1,
                    ["CHA"] = 1, ["INT"] = 1, ["LOG"] = 1, ["WIL"] = 1, ["EDG"] = 2
                };
                AttributesCommitProbe? probe = null;
                await using (var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: LocalOwners(),
                    creationPrerequisite: true, creationFinalization: true, creationAttributes: true, creationSkills: true,
                    productionCreationOverview: true, retainedStateDirectory: directory,
                    attributesDecorator: inner => probe = new(inner)))
                {
                    var coordinator = runtime.Coordinator;
                    await coordinator.InitializeAsync();
                    await AccountStartupTask(coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true,
                        fixtureAlias: "MundaneEdge496", mundaneEdge496: true);
                    id = before.Id;
                    await runtime.Shell.InitializeAsync(default);
                    await runtime.Presenter.InitializeAsync(default);
                    await runtime.Presenter.LoadAsync(id, default);
                    var loaded = coordinator.LoadCreationAttributes();
                    Require(loaded is { Outcome: CharacterCreationFoundationOutcomes.Success, Blockers.Count: 0, Value: { } }
                            && CreationAttributesPhoneAuthority.IsReady(loaded.Value, coordinator.State),
                        "496 stage=initial-authority; outcome=" + loaded.Outcome + "; blockers=" + string.Join(",", loaded.Blockers));
                    var state = loaded.Value!;
                    Require(state.PendingDraft is null && state.NormalPointBudget.Total == 20 && state.NormalPointBudget.Remaining == 20
                            && state.SpecialPointBudget.Total == 3 && state.SpecialPointBudget.Remaining == 3
                            && expected.All(choice => state.Attributes.Any(a => a.AttributeId == choice.Key && a.Current == choice.Value)),
                        "496 stage=fixture; code=unexpected-human-baselines-or-priority-budgets");
                    var page = new CreationAttributesPage(coordinator, state);
                    var window = new Window(new NavigationPage(page));
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    var revision = before.ContentRevision;
                    int gestures = 0;
                    foreach (var (attributeId, target) in new (string, int)[]
                    {
                        ("BOD", 4), ("AGI", 3), ("REA", 4), ("STR", 3), ("CHA", 2),
                        ("INT", 5), ("LOG", 4), ("WIL", 3), ("EDG", 5)
                    })
                    {
                        string stage = "496 stage=gesture-" + attributeId;
                        var slider = MinimalVisible(page).OfType<Slider>().SingleOrDefault(x =>
                            x.AutomationId == "creation-attributes-slider-" + attributeId.ToLowerInvariant())
                            ?? throw new InvalidOperationException(stage + "; code=slider-missing");
                        Require(slider.IsEnabled && slider.Value == expected[attributeId],
                            stage + "; code=slider-unavailable-or-wrong-start");
                        ((ISliderController)slider).SendDragStarted();
                        if (attributeId == "EDG")
                        {
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => slider.Value = 3));
                            typeof(RunnerSessionCoordinator).GetMethod("NotifyChanged",
                                BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(coordinator, null);
                            await ui.DrainDispatchedAsyncVoidAsync();
                            Require(MinimalVisible(page).Contains(slider), stage + "; code=slider-detached-during-drag");
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => slider.Value = 4));
                        }
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => slider.Value = target));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(probe!.ConfirmCalls == gestures, stage + "; code=write-before-drag-ended");
                        ((ISliderController)slider).SendDragCompleted();
                        bool saved;
                        if (attributeId == "EDG")
                        {
                            // Join the real idle save. A manual flush could hide a dropped gesture.
                            var status = MinimalVisible(page).OfType<Label>().Single(x =>
                                x.AutomationId == "creation-attributes-save-status");
                            string pending = PhoneStrings.Get("CreationAutosavePending", "Not saved yet…");
                            string saving = PhoneStrings.Get("CreationAutosaveSaving", "Saving…");
                            for (int wait = 0; wait < 400 && (status.Text == pending || status.Text == saving); wait++)
                                await Task.Delay(50);
                            saved = status.Text == PhoneStrings.Get("CreationAutosaveSaved", "Saved");
                        }
                        else saved = await page.FlushAutosaveAsync();
                        gestures++;
                        expected[attributeId] = target;
                        var authority = coordinator.LoadCreationAttributes();
                        Require(saved && probe!.ConfirmCalls == gestures
                                && authority is { Outcome: CharacterCreationFoundationOutcomes.Success, Blockers.Count: 0, Value: { } },
                            stage + "; code=autosave-result; saved=" + saved + "; confirms=" + probe!.ConfirmCalls
                                + "; outcome=" + authority.Outcome + "; blockers=" + string.Join(",", authority.Blockers));
                        var fresh = authority.Value!;
                        Require(coordinator.IsCreationAttributesStateCurrent(fresh)
                                && expected.All(choice => fresh.Attributes.Any(a => a.AttributeId == choice.Key && a.Current == choice.Value))
                                && fresh.NormalPointBudget.Remaining == 20 - expected.Where(x => x.Key != "EDG").Sum(x => x.Value - 1)
                                && fresh.SpecialPointBudget.Remaining == 3 - (expected["EDG"] - 2),
                            stage + "; code=authority-values-or-budgets");
                        var read = new FileWorkspaceStore(directory).Get(id);
                        Require(read.Success && read.Value is not null, stage + "; code=file-store-reopen-failed");
                        var cold = read.Value!;
                        Require(cold.ContentRevision > revision && cold.SavedRevision == cold.ContentRevision
                                && cold.Document.AuxiliaryState.CharacterCreationAttributesDraft is { } draft
                                && expected.All(choice => draft.Attributes.Any(a => a.AttributeId == choice.Key && a.Current == choice.Value)),
                            stage + "; code=persisted-revision-or-values");
                        revision = cold.ContentRevision;
                    }
                    IssuedPageLifecycle(page, "OnDisappearing");
                }

                var checkpoint = new FileWorkspaceStore(directory).Get(id);
                Require(checkpoint.Success && checkpoint.Value is not null, "496 stage=restart; code=checkpoint-missing");
                await using var reopened = new NativeRewardRuntime(contentRoot, linkedOwners: LocalOwners(),
                    creationPrerequisite: true, creationFinalization: true, creationAttributes: true, creationSkills: true,
                    productionCreationOverview: true, retainedStateDirectory: directory);
                reopened.Id = id;
                await reopened.Coordinator.InitializeAsync();
                await AccountStartupTask(reopened.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await reopened.Shell.InitializeAsync(default);
                await reopened.Presenter.InitializeAsync(default);
                await reopened.Presenter.LoadAsync(id, default);
                var reloaded = reopened.Coordinator.LoadCreationAttributes();
                Require(reloaded is { Outcome: CharacterCreationFoundationOutcomes.Success, Blockers.Count: 0, Value: { } }
                        && reopened.Coordinator.IsCreationAttributesStateCurrent(reloaded.Value),
                    "496 stage=fresh-authority; outcome=" + reloaded.Outcome + "; blockers=" + string.Join(",", reloaded.Blockers));
                var restored = reloaded.Value!;
                Require(expected["EDG"] == 5 && expected.All(choice =>
                            restored.Attributes.Any(a => a.AttributeId == choice.Key && a.Current == choice.Value))
                        && restored.NormalPointBudget.Remaining == 0 && restored.SpecialPointBudget.Remaining == 0,
                    "496 stage=fresh-authority; code=edge-or-normal-values-or-exhausted-budgets");
                var afterReload = new FileWorkspaceStore(directory).Get(id);
                Require(afterReload.Success && afterReload.Value is { } unchanged
                        && unchanged.ContentRevision == checkpoint.Value!.ContentRevision,
                    "496 stage=fresh-authority; code=reload-rewrote-checkpoint");
                Console.WriteLine("PASS 496 Mundane Edge autosave: nine gestures, cold reads, fresh authority, Edge 5 and no remaining points");
            });
        }
        finally { Directory.Delete(directory, recursive: true); }

        static AndroidAccountOwnerContextAccessor LocalOwners()
        {
            var account = new Chummer.Android.Platform.AndroidAccountLinkService(null!, null!, null!, null!);
            var owners = new AndroidAccountOwnerContextAccessor(account);
            var credentials = (SemaphoreSlim)account.GetType()
                .GetField("_credentialCommitGate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(account)!;
            credentials.Wait();
            try { account.OwnerAuthority.PublishLocal(); }
            finally { credentials.Release(); }
            return owners;
        }
    }

    internal static async Task VerifyAttributeWriterContentionAsync(string contentRoot, bool changeOwner)
    {
        var account = new Chummer.Android.Platform.AndroidAccountLinkService(null!, null!, null!, null!);
        var owners = new AndroidAccountOwnerContextAccessor(account);
        var credentials = (SemaphoreSlim)account.GetType()
            .GetField("_credentialCommitGate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(account)!;
        credentials.Wait();
        try { account.OwnerAuthority.PublishLocal(); }
        finally { credentials.Release(); }
        AttributesCommitProbe? probe = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationPrerequisite: true, creationFinalization: true, creationAttributes: true, creationSkills: true,
            productionCreationOverview: true, attributesDecorator: inner => probe = new(inner));
        var coordinator = runtime.Coordinator;
        await coordinator.InitializeAsync();
        await AccountStartupTask(coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true, mundaneEdge496: true);
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(before.Id, default);
        var state = coordinator.LoadCreationAttributes().Value!;
        var allocations = state.Attributes.Select(a => new CharacterCreationAttributeAllocation(a.AttributeId,
            a.AttributeId == "EDG" ? 3 : 0, 0)).ToArray();
        var preview = coordinator.PreviewCreationAttributes(state.Binding, allocations).Value!;
        Require(preview is { CanConfirm: true }, "Expected a legal Edge preview.");

        // Simulate account metadata work in the gap between the last preview
        // and Core taking the owner lease for its single atomic confirmation.
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        probe!.BeforeConfirm = () =>
        {
            Require(credentials.Wait(0), "Expected an idle credential gate before confirmation.");
            entered.SetResult();
        };
        var confirmation = coordinator.ConfirmCreationAttributesAsync(preview, allocations);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        try
        {
            await Task.WhenAny(confirmation, Task.Delay(150));
            if (changeOwner)
            {
                account.OwnerAuthority.Invalidate();
                account.OwnerAuthority.PublishLocal();
            }
        }
        finally { credentials.Release(); }

        var result = await confirmation.WaitAsync(TimeSpan.FromSeconds(60));
        var read = new FileWorkspaceStore(runtime.StateDirectory).Get(before.Id).Value!;
        Require(probe.ConfirmCalls == 1, "The original confirmation was repeated.");
        if (changeOwner)
        {
            Require(result.Receipt is null && result.RefreshedState is null
                && read.ContentRevision == before.ContentRevision
                && read.Document.AuxiliaryState.CharacterCreationAttributesDraft is null,
                "A new owner generation must invalidate a waiting Edge confirmation.");
        }
        else
        {
            Require(result.Receipt is not null && result.RefreshedState is not null
                && read.ContentRevision == result.Receipt.ContentRevision
                && read.Document.AuxiliaryState.CharacterCreationAttributesDraft?.Attributes
                    .Single(a => a.AttributeId == "EDG").Current == 5,
                "Same-owner credential work dropped the Edge edit: " + result.Outcome
                    + "; blockers=" + string.Join(",", result.Blockers));
        }
        Console.WriteLine("PASS Edge save during credential work, changed owner=" + changeOwner);
    }

    private static async Task VerifyAttributeReadContentionAsync(string contentRoot)
    {
        var account = new Chummer.Android.Platform.AndroidAccountLinkService(null!, null!, null!, null!);
        var owners = new AndroidAccountOwnerContextAccessor(account);
        var credentials = (SemaphoreSlim)account.GetType()
            .GetField("_credentialCommitGate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(account)!;
        credentials.Wait();
        try { account.OwnerAuthority.PublishLocal(); }
        finally { credentials.Release(); }

        AttributesCommitProbe? probe = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationPrerequisite: true, creationFinalization: true, creationAttributes: true, creationSkills: true,
            productionCreationOverview: true, attributesDecorator: inner => probe = new(inner));
        var coordinator = runtime.Coordinator;
        await coordinator.InitializeAsync();
        await AccountStartupTask(coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(before.Id, default);
        var state = coordinator.LoadCreationAttributes().Value!;
        var allocations = state.Attributes.Select(a =>
            new CharacterCreationAttributeAllocation(a.AttributeId, a.AttributeId == "STR" ? 2 : 0, 0)).ToArray();
        var preview = coordinator.PreviewCreationAttributes(state.Binding, allocations).Value!;
        Require(preview is { CanConfirm: true }, "Expected a legal Strength preview.");
        var owner = owners.Capture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        Task reader = Task.Run(() => owners.RunScheduledRead(owner, () =>
        {
            Require(owners.TryAcquire(owner, out var lease), "Could not hold the background reader lease.");
            using (lease)
            {
                entered.SetResult();
                return release.Wait(TimeSpan.FromSeconds(15));
            }
        }, default));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var confirmation = coordinator.ConfirmCreationAttributesAsync(preview, allocations);
        try
        {
            await Task.Delay(150);
            Require(!confirmation.IsCompleted && probe!.ConfirmCalls == 0,
                "The background reader caused a false stale review or a premature save.");
        }
        finally { release.Set(); await reader.WaitAsync(TimeSpan.FromSeconds(10)); }
        var result = await confirmation.WaitAsync(TimeSpan.FromSeconds(60));
        Require(result.Receipt is not null && result.RefreshedState is not null && probe!.ConfirmCalls == 1,
            "The original Attributes review did not save exactly once after the reader left.");
        var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
        Require(saved.Document.AuxiliaryState.CharacterCreationAttributesDraft!.Attributes
            .Single(a => a.AttributeId == "STR").Current == 3, "The confirmed Strength was missing on reopen.");
        Console.WriteLine("PASS attribute autosave after independent scheduled read");
    }

    private sealed class AllocationFeedbackProbe : CreationAutosavePage
    {
        private readonly string _outcome;
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal AllocationFeedbackProbe(RunnerSessionCoordinator coordinator, string outcome) : base(coordinator)
        {
            _outcome = outcome;
            SetAutosaveContent(new VerticalStackLayout(), "feedback-probe");
        }
        internal void Edit() => DraftChanged();
        internal void Refuse(string? message) => ShowAllocationFeedback(message);
        internal void CompleteSave() => _completion.SetResult();
        protected override bool HasSavedDraft => true;
        protected override void Refresh() { }
        protected override Task OpenNextStepAsync(long appearance) => Task.CompletedTask;
        protected override async Task<SaveResult> SaveDraftAsync()
        {
            await _completion.Task;
            return new(_outcome == "saved", "Focused save failure", _outcome == "unknown");
        }
    }
}
