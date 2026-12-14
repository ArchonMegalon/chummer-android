using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCreationAutosaveAsync(string contentRoot)
    {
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
        });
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
