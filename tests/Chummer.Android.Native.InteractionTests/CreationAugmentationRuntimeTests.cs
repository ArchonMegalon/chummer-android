using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCreationAugmentationAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var priorCulture = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
                await VerifyAugmentationFirstAsync(ui, contentRoot);
                foreach (string scenario in new[] { "purchase-reopen", "owner-aba" })
                {
                    var owners = new ControlledLinkedOwner();
                    SkillsRatingProbe? skillsProbe = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                        creationFinalization: true, creationSkills: true, productionCreationOverview: true,
                        skillsDecorator: actual => skillsProbe = new(actual));
                    var before = PrepareActualFinalizationReadyContext(runtime);
                    await runtime.Coordinator.InitializeAsync();
                    await HydrateFinalizationOwnerAsync(runtime, owners, before);
                    var page = new CreationAugmentationPage(runtime.Coordinator, runtime.Coordinator.State);
                    var navigation = new NavigationPage(page);
                    var window = new Window(navigation);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    Button Button(string id) => MinimalVisible(page).OfType<Button>().Single(b => b.AutomationId == id);
                    var search = MinimalVisible(page).OfType<Entry>().Single(e => e.AutomationId == "creation-augmentation-search");
                    search.Text = "Simrig";
                    ((IEntryController)search).SendCompleted();
                    var select = Button("creation-augmentation-option-ed88f7857d6143ecb4ed0ebb94736f5e");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)select).SendClicked()));
                    var grades = MinimalVisible(page).OfType<Picker>().Single(p => p.AutomationId == "creation-augmentation-grade");
                    grades.SelectedIndex = grades.ItemsSource.Cast<string>().ToList().IndexOf("Standard");
                    Require(grades.SelectedIndex >= 0, "Create did not offer canonical Standard grade.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Button("creation-augmentation-preview")).SendClicked()));
                    Require(MinimalVisible(page).OfType<Label>().Any(l => l.AutomationId == "creation-augmentation-review-money")
                        && MinimalVisible(page).OfType<Label>().Any(l => l.AutomationId == "creation-augmentation-review-essence")
                        && MinimalVisible(page).OfType<Label>().Any(l => l.AutomationId == "creation-augmentation-review-special"),
                        "Create review omitted shared funds, Essence or special-attribute consequences.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Button("creation-augmentation-cancel")).SendClicked()));
                    var store = new FileWorkspaceStore(runtime.StateDirectory);
                    Require(store.Get(runtime.Id).Value!.ContentRevision == before.ContentRevision,
                        "Cancel applied an augmentation purchase.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Button("creation-augmentation-preview")).SendClicked()));
                    var confirm = Button("creation-augmentation-confirm");
                    if (scenario == "owner-aba")
                    {
                        owners.Set(new OwnerScope("augmentation-owner-b"));
                        owners.Set(OwnerScope.LocalSingleUser);
                    }
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
                    var saved = store.Get(runtime.Id).Value!;
                    if (scenario == "owner-aba")
                        Require(saved.ContentRevision == before.ContentRevision
                            && saved.Document.AuxiliaryState.CharacterCreationAugmentationDraft is null,
                            "A stale owner callback purchased into an ABA session.");
                    else
                    {
                        Require(saved.ContentRevision == before.ContentRevision + 1
                            && saved.Document.Content == before.Document.Content
                            && saved.Document.AuxiliaryState.CharacterCreationAugmentationReceipts?.Count == 1,
                            "Create did not persist exactly one reservation while preserving source XML.");
                        var cold = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                        var line = cold.Document.AuxiliaryState.CharacterCreationAugmentationDraft!.Lines.Single();
                        Require(line.Name == "Simrig" && line.Quote.GradeName == "Standard" && line.Selection.Rating == 0,
                            "Cold store reopen lost source, grade or rating.");
                        // A retained old button must not dispatch a second purchase.
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
                        Require(store.Get(runtime.Id).Value!.ContentRevision == saved.ContentRevision,
                            "A repeated callback charged the same selection twice.");
                        Require(!MinimalVisible(page).Any(view => view.AutomationId == "creation-augmentation-load"),
                            "A confirmed purchase must reload the implant catalog automatically.");
                        await ContinueAugmentationPurchasesAsync(ui, runtime, owners, page, window, saved);
                        await VerifyAugmentationLockedLanguagesAsync(ui, runtime, skillsProbe!, window);
                    }
                    IssuedPageLifecycle(page, "OnDisappearing");
                    window.Page = null;
                }
                await RunCreationAugmentationRestartAsync(ui, contentRoot);
            }
            finally { CultureInfo.CurrentUICulture = priorCulture; }
        });
    }

    private static async Task VerifyAugmentationFirstAsync(IssuedPageUiContext ui, string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationFinalization: true, productionCreationOverview: true);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeGear: true);
        await HydrateFinalizationOwnerAsync(runtime, owners, before);
        var page = new CreationGearPage(runtime.Coordinator,
            new CharacterCreationGearInteractionPresenter(
                runtime.Services.GetRequiredService<ICharacterCreationGearService>(),
                runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationGearService>()), runtime.Presenter);
        var navigation = new NavigationPage(page);
        var window = new Window(navigation);
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        var views = MinimalVisible(page).ToArray();
        var entry = CompletionPageControl<Button>(page, "creation-gear-augmentations");
        Require(entry.IsEnabled && Array.IndexOf(views, entry) < Array.FindIndex(views, x => x.AutomationId == "creation-loadout-type"),
            "Augmentations must open before choosing any weapons or ordinary gear.");
        await ClickCompletionControlAsync(ui, entry);
        var ware = navigation.Navigation.NavigationStack.Last() as CreationAugmentationPage
            ?? throw new InvalidOperationException("Choose augmentations did not open the implant catalog.");
        Require(MinimalVisible(ware).Any(x => x.AutomationId == "creation-augmentation-loading")
            && !MinimalVisible(ware).Any(x => x.AutomationId == "creation-augmentation-load"),
            "Catalog startup should show progress without a redundant manual load button.");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(ware, "OnAppearing")));
        Require(AugmentationPageState(ware).Catalog.Entries.Count > 0
            && MinimalVisible(ware).Any(x => x.AutomationId == "creation-augmentation-search"),
            "Cyberware was not available at first entry.");
        var search = CompletionPageControl<Entry>(ware, "creation-augmentation-search");
        search.Text = "no such implant 123456";
        ((IEntryController)search).SendCompleted();
        Require(MinimalVisible(ware).Any(x => x.AutomationId == "creation-augmentation-empty"),
            "A search with no results must explain the empty list.");
        var kind = CompletionPageControl<Picker>(ware, "creation-augmentation-kind");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => kind.SelectedIndex = 1));
        await ui.DrainDispatchedAsyncVoidAsync();
        ((IEntryController)search).SendCompleted();
        Require(CompletionPageControl<Picker>(ware, "creation-augmentation-kind").SelectedIndex == 1
            && string.IsNullOrEmpty(CompletionPageControl<Entry>(ware, "creation-augmentation-search").Text)
            && MinimalVisible(ware).OfType<Button>().Any(b => b.IsEnabled
                && b.AutomationId?.StartsWith("creation-augmentation-option-", StringComparison.Ordinal) == true),
            "Switching to Bioware should open its catalog and clear the previous search.");
        RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
        IssuedPageLifecycle(ware, "OnDisappearing");
        IssuedPageLifecycle(page, "OnDisappearing");
        GC.KeepAlive(window);
        Console.WriteLine("PASS empty equipment: open Augmentations before weapons with no save");
    }

    private static async Task VerifyAugmentationLockedLanguagesAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, SkillsRatingProbe probe, Window window)
    {
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var saved = store.Get(runtime.Id).Value!;
        var state = runtime.Coordinator.LoadCreationSkills().Value!;
        Require(state.IsAugmentationContextLocked && saved.Document.AuxiliaryState.CharacterCreationAugmentationDraft is not null,
            "Saved augmentations did not lock the Skills language context.");
        var selectedNative = state.Authority.KnowledgeSkills.Single(source => state.Skills.Any(choice =>
            choice.SourceSkillId == source.SourceSkillId && choice.IsNativeLanguage));
        var otherLanguage = state.Authority.KnowledgeSkills.First(source => source.CanBeNativeLanguage
            && source.SourceSkillId != selectedNative.SourceSkillId);
        var page = new CreationSkillsPage(runtime.Coordinator, state);
        var navigation = new NavigationPage(page);
        window.Page = navigation;
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        var nativeSummary = CompletionPageControl<Border>(page, "creation-skills-native-language");
        Require(MinimalVisible(nativeSummary).OfType<Label>().Any(label => label.Text == SkillCatalogStrings.SkillName(
            selectedNative.Kind, selectedNative.SourceSkillId, selectedNative.Name)),
            "Locked Skills hid the saved native language.");
        var draft = (CreationSkillsPhoneDraft)typeof(CreationSkillsPage)
            .GetField("_draft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        string choices = JsonSerializer.Serialize(new { draft.Skills, draft.Groups });
        int previews = probe.PreviewCalls, confirms = probe.ConfirmCalls;
        foreach (var source in new[] { selectedNative, otherLanguage })
        {
            for (int count = 0; count < state.Authority.KnowledgeSkills.Count; count++)
            {
                var previous = CompletionPageControl<Button>(page, "creation-skills-knowledge-catalog-previous");
                if (!previous.IsEnabled) break;
                await ClickCompletionControlAsync(ui, previous);
            }
            string token = new(source.SourceSkillId.ToLowerInvariant()
                .Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
            Border? Card() => MinimalVisible(page).OfType<Border>().SingleOrDefault(row =>
                row.AutomationId == "creation-skill-" + token);
            for (int count = 0; Card() is null && count < state.Authority.KnowledgeSkills.Count; count++)
            {
                var next = CompletionPageControl<Button>(page, "creation-skills-knowledge-catalog-next");
                Require(next.IsEnabled, "Locked language was omitted from the paged catalog.");
                await ClickCompletionControlAsync(ui, next);
            }
            Require(Card() is not null, "Locked language row was not reachable.");
            string action = source == selectedNative
                ? CreationAllocationStrings.Get("Skills.RemoveNative", "Remove native")
                : CreationAllocationStrings.Get("Skills.NativeAction", "Native");
            var native = MinimalVisible(Card()!).OfType<Button>().Single(button => button.Text == action);
            Require(!native.IsEnabled, "Augmentation-locked language still offered " + action + ".");
            // Attempt activation through the native controller before flushing any pending save.
            ((IButtonController)native).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        Require(await page.FlushAutosaveAsync() && probe.PreviewCalls == previews && probe.ConfirmCalls == confirms
            && JsonSerializer.Serialize(new { draft.Skills, draft.Groups }) == choices,
            "Locked language callbacks changed choices or dispatched an autosave.");
        RequireSameRewardDocument(saved, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
        var nextAction = page.ToolbarItems.Single(item => item.AutomationId == "creation-review-next-action");
        var command = nextAction.Command ?? throw new InvalidOperationException("Missing Skills Continue command.");
        Require(command.CanExecute(nextAction.CommandParameter), "The augmentation language lock disabled Continue.");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => command.Execute(nextAction.CommandParameter)));
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(navigation.Navigation.NavigationStack.Last() is CreationQualitiesPage
            && probe.PreviewCalls == previews && probe.ConfirmCalls == confirms,
            "Locked Skills Continue failed to navigate without another mutation.");
        RequireSameRewardDocument(saved, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
        IssuedPageLifecycle(page, "OnDisappearing");
    }

    private static CharacterCreationAugmentationState AugmentationPageState(CreationAugmentationPage page)
    {
        var state = (CharacterCreationAugmentationState?)typeof(CreationAugmentationPage)
            .GetField("_state", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
        Require(state is { Catalog.Exact: true }, "The actual augmentation page failed to reload its saved purchase authority.");
        Require(MinimalVisible(page).Any(row => row.AutomationId == "creation-augmentation-funds"),
            "Reload omitted the visible shared funds.");
        return state!;
    }

    private static async Task ReviewSimrigAugmentationAsync(IssuedPageUiContext ui, CreationAugmentationPage page)
    {
        var search = CompletionPageControl<Entry>(page, "creation-augmentation-search");
        search.Text = "Simrig";
        ((IEntryController)search).SendCompleted();
        await ClickCompletionControlAsync(ui,
            CompletionPageControl<Button>(page, "creation-augmentation-option-ed88f7857d6143ecb4ed0ebb94736f5e"));
        var grade = CompletionPageControl<Picker>(page, "creation-augmentation-grade");
        grade.SelectedIndex = grade.ItemsSource.Cast<string>().ToList().IndexOf("Standard");
        Require(grade.SelectedIndex >= 0, "Reload lost the supported Standard grade.");
        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-augmentation-preview"));
        Require(CompletionPageControl<Button>(page, "creation-augmentation-confirm").IsEnabled,
            "A second legal augmentation could not reach confirmation.");
    }

    private static async Task ContinueAugmentationPurchasesAsync(IssuedPageUiContext ui, NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, CreationAugmentationPage page, Window window, WorkspaceStoredDocument first)
    {
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var firstDraft = first.Document.AuxiliaryState.CharacterCreationAugmentationDraft!;
        var loaded = AugmentationPageState(page);
        Require(loaded.Binding.ContentRevision == first.ContentRevision && loaded.Draft!.Lines.Count == 1
            && loaded.ReservedAugmentations == firstDraft.PurchaseCost
            && loaded.RemainingNuyen == loaded.TotalStartingNuyen - loaded.OtherPurchases - firstDraft.PurchaseCost,
            "Page reload lost or charged the first reservation again.");
        Require(MinimalVisible(page).Count(row => row.AutomationId?.StartsWith("creation-augmentation-saved-", StringComparison.Ordinal) == true) == 1,
            "Reload did not show the actual saved augmentation.");
        await ReviewSimrigAugmentationAsync(ui, page);
        var canceledConfirm = CompletionPageControl<Button>(page, "creation-augmentation-confirm");
        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-augmentation-cancel"));
        await ClickCompletionControlAsync(ui, canceledConfirm);
        Require(store.Get(runtime.Id).Value!.ContentRevision == first.ContentRevision,
            "Cancel or its retained confirmation callback purchased a second augmentation.");
        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-augmentation-preview"));
        var confirm = CompletionPageControl<Button>(page, "creation-augmentation-confirm");
        await ClickCompletionControlAsync(ui, confirm);
        var second = store.Get(runtime.Id).Value!;
        var secondDraft = second.Document.AuxiliaryState.CharacterCreationAugmentationDraft!;
        Require(second.ContentRevision == first.ContentRevision + 1 && second.Document.Content == first.Document.Content
            && secondDraft.Lines.Count == 2 && second.Document.AuxiliaryState.CharacterCreationAugmentationReceipts?.Count == 2
            && secondDraft.PurchaseCost == secondDraft.Lines.Sum(row => row.Quote.ChargedCost)
            && secondDraft.Lines[0].InstanceId == firstDraft.Lines[0].InstanceId,
            "Second legal purchase did not preserve exactly two separately identified reservations.");
        await ClickCompletionControlAsync(ui, confirm);
        Require(store.Get(runtime.Id).Value!.ContentRevision == second.ContentRevision,
            "A repeated second-purchase callback charged twice.");
        Require(!MinimalVisible(page).Any(view => view.AutomationId == "creation-augmentation-load"),
            "A confirmed purchase must reload the implant catalog automatically.");
        var twice = AugmentationPageState(page);
        Require(twice.RemainingNuyen == loaded.RemainingNuyen - secondDraft.Lines[1].Quote.ChargedCost,
            "The second purchase did not reduce shared funds exactly once.");
        IssuedPageLifecycle(page, "OnDisappearing");

        var gear = new CreationGearPage(runtime.Coordinator, new CharacterCreationGearInteractionPresenter(
            runtime.Services.GetRequiredService<ICharacterCreationGearService>(),
            runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationGearService>()), runtime.Presenter);
        window.Page = new NavigationPage(gear);
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(gear, "OnAppearing")));
        decimal loadoutCost = 0m;
        foreach (string kind in new[] { CharacterCreationLoadoutKinds.Weapon, CharacterCreationLoadoutKinds.Armor })
        {
            var prepared = runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationLoadoutService>()
                .Prepare(owners.Capture(), runtime.Id);
            Require(prepared.Value is not null, "Weapon/armor authority failed after augmentation: " + string.Join(",", prepared.Blockers));
            var option = prepared.Value!.Inputs.Authority.Options.Where(row => row.Kind == kind && row.IsSelectable
                && row.PricingIsExact && row.AvailabilityIsExact && row.Blockers.Count == 0 && row.UnitCost > 0)
                .OrderBy(row => row.UnitCost).ThenBy(row => row.OptionId, StringComparer.Ordinal).First();
            CompletionPageControl<Picker>(gear, "creation-loadout-type").SelectedIndex = kind == CharacterCreationLoadoutKinds.Weapon ? 0 : 1;
            var search = CompletionPageControl<SearchBar>(gear, "creation-loadout-search");
            search.Text = option.Name;
            ((ISearchBarController)search).OnSearchButtonPressed();
            string token = new(option.OptionId.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray());
            ((IButtonController)CompletionPageControl<Button>(gear, "creation-loadout-add-" + token)).SendClicked();
            await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(gear, "creation-loadout-preview"));
            long beforeRevision = store.Get(runtime.Id).Value!.ContentRevision;
            var canceled = CompletionPageControl<Button>(gear, "creation-loadout-confirm");
            ((IButtonController)CompletionPageControl<Button>(gear, "creation-loadout-cancel")).SendClicked();
            await ClickCompletionControlAsync(ui, canceled);
            Require(store.Get(runtime.Id).Value!.ContentRevision == beforeRevision, "Canceled loadout spent reserved augmentation funds.");
            await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(gear, "creation-loadout-preview"));
            await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(gear, "creation-loadout-confirm"));
            loadoutCost += option.UnitCost;
            var saved = store.Get(runtime.Id).Value!;
            Require(saved.ContentRevision == beforeRevision + 1 && saved.Document.Content == first.Document.Content
                && saved.Document.AuxiliaryState.CharacterCreationLoadoutDraft!.PurchaseCost == loadoutCost
                && JsonSerializer.Serialize(saved.Document.AuxiliaryState.CharacterCreationAugmentationDraft) == JsonSerializer.Serialize(secondDraft),
                "Weapon/armor continuation lost a reservation or changed source XML.");
            var budget = (CharacterCreationResourcesBudget)typeof(CreationGearPage)
                .GetField("_sharedPurchaseBudget", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(gear)!;
            Require(budget.RemainingNuyen == twice.RemainingNuyen - loadoutCost,
                "Gear did not display the same shared augmentation and loadout budget.");
        }
        IssuedPageLifecycle(gear, "OnDisappearing");
        var reopened = new CreationAugmentationPage(runtime.Coordinator, runtime.Coordinator.State);
        window.Page = new NavigationPage(reopened);
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing")));
        var afterLoadout = AugmentationPageState(reopened);
        Require(afterLoadout.Draft!.Lines.Count == 2 && afterLoadout.RemainingNuyen == twice.RemainingNuyen - loadoutCost,
            "Returning from weapons/armor did not preserve the two augmentations and remaining funds.");
        IssuedPageLifecycle(reopened, "OnDisappearing");
    }

    private static async Task RunCreationAugmentationRestartAsync(IssuedPageUiContext ui, string contentRoot)
    {
        string directory = Directory.CreateTempSubdirectory("chummer-augmentation-restart-").FullName;
        var priorApp = Application.Current;
        CharacterWorkspaceId workspace = default;
        try
        {
            var owners = new ControlledLinkedOwner();
            await using (var first = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                retainedStateDirectory: directory, creationFinalization: true, productionCreationOverview: true))
            {
                var before = PrepareActualFinalizationReadyContext(first);
                workspace = first.Id;
                await first.Coordinator.InitializeAsync();
                await HydrateFinalizationOwnerAsync(first, owners, before);
                var page = new CreationAugmentationPage(first.Coordinator, first.Coordinator.State);
                var window = new Window(new NavigationPage(page));
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ReviewSimrigAugmentationAsync(ui, page);
                await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-augmentation-confirm"));
                Require(new FileWorkspaceStore(directory).Get(workspace).Value!.ContentRevision == before.ContentRevision + 1,
                    "Restart setup did not persist its first augmentation through the page.");
                IssuedPageLifecycle(page, "OnDisappearing");
                window.Page = null;
            }
            // Dispose the first service graph; the new page reads only persisted state.
            var coldOwners = new ControlledLinkedOwner();
            await using (var cold = new NativeRewardRuntime(contentRoot, linkedOwners: coldOwners,
                retainedStateDirectory: directory, creationFinalization: true, productionCreationOverview: true))
            {
                cold.Id = workspace;
                var saved = new FileWorkspaceStore(directory).Get(workspace).Value!;
                await cold.Coordinator.InitializeAsync();
                await HydrateFinalizationOwnerAsync(cold, coldOwners, saved);
                var page = new CreationAugmentationPage(cold.Coordinator, cold.Coordinator.State);
                var window = new Window(new NavigationPage(page));
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ContinueAugmentationPurchasesAsync(ui, cold, coldOwners, page, window, saved);
                window.Page = null;
            }
        }
        finally
        {
            Application.Current = priorApp;
            Directory.Delete(directory, recursive: true);
        }
    }
}
