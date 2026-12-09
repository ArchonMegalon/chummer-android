using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.LifeModules;
using Chummer.Contracts.Characters;
using Chummer.Contracts.LifeModules;
using Chummer.Infrastructure.Workspaces;
using Chummer.Infrastructure.Xml;
using Microsoft.Maui.Controls;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    // Priority does not admit metavariants. Exercise selectable variants through
    // the real Life Modules bootstrap/profile, without rewriting Core authority.
    private static async Task RunLifeModuleMetatypeHierarchyAsync(string contentRoot)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
            productionCreationOverview: true, lifeModuleInputDrafts: true, linkedOwners: new ControlledLinkedOwner(),
            lifeCompletionDecorator: actual => actual);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.Coordinator.CreateRunnerAsync();
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Metatype hierarchy", default);
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", CharacterCreationBuildMethods.LifeModules, default);
        await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
        var id = runtime.Coordinator.State.WorkspaceId!.Value;
        var before = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
        await VerifyLifeModuleMetatypeNavigation10460Async(runtime, JsonSerializer.Serialize(before));
    }

    private static void RequireMetatypeNavigationTarget10628(Button button)
    {
        Require(!string.IsNullOrWhiteSpace(button.Text)
            || !string.IsNullOrWhiteSpace(SemanticProperties.GetDescription(button)),
            "Metatype navigation must have an accessible name: " + button.AutomationId);
        Require(button.MinimumHeightRequest >= 48 || button.HeightRequest >= 48
            || (button.Parent is Grid { MinimumHeightRequest: >= 48 }
                && button.VerticalOptions.Equals(LayoutOptions.Fill)),
            "Metatype navigation must retain its 48dp target: " + button.AutomationId);
    }

    private static async Task VerifyLifeModuleMetatypeNavigation10460Async(NativeRewardRuntime runtime, string beforeBytes, bool centaur10691 = false)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var loaded = runtime.Coordinator.LoadCreationFoundation();
            Require(loaded is { Outcome: CharacterCreationFoundationOutcomes.Success, State: not null },
                "Real Foundation presenter refused the current bootstrap binding: " + string.Join(",", loaded.Blockers));
            var state = loaded.State!;
            Require(state.RulesetId == "sr5" && state.BuildMethod == CharacterCreationBuildMethods.LifeModules
                && state.AuthorityBlockers.Count == 0,
                "Variant navigation requires the authoritative SR5 Life Modules route.");
            var troll = state.MetatypeOptions.Single(option => option.Label == (centaur10691 ? "Centaur" : "Troll"));
            var cyclops = state.MetatypeOptions.Single(option => option.Label == (centaur10691 ? "Centaur" : "Cyclops"));
            Require(troll.IsEnabled && cyclops.IsEnabled
                && string.IsNullOrWhiteSpace(troll.DisableReasonKey) && string.IsNullOrWhiteSpace(cyclops.DisableReasonKey)
                && (centaur10691 ? cyclops.MetatypeIdentity is null && cyclops.OptionId == "8768ec05-4fbb-43ae-b3ba-94ba57610069"
                    : cyclops.MetatypeIdentity?.ParentMetatypeOptionId == troll.OptionId),
                "The real Core projection must authorize the exact selected metatype relationship.");
            string foundationBefore = JsonSerializer.Serialize(state);
            var host = new CreationFoundationPage(runtime.Coordinator);
            var navigation = new NavigationPage(host);
            var window = new Window(navigation);
            var appearedPages = new HashSet<NativePageBase>();
            try
            {
                await Appear();
                var draft = (CreationFoundationPhoneDraft)typeof(CreationFoundationPage)
                    .GetField("_phoneDraft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
                Require(draft.Matches(state), "The real Foundation page must own the current phone draft.");
                await Click("creation-foundation-open-metatype");
                Require(Current() is CreationMetatypePage, "The Foundation row must open the real metatype list.");
                var page = (CreationMetatypePage)Current();
                string Token(string value) => new(value.Trim().ToLowerInvariant()
                    .Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray());
                foreach (var family in state.MetatypeOptions.GroupBy(
                    option => option.MetatypeIdentity?.ParentMetatypeOptionId ?? option.OptionId, StringComparer.Ordinal))
                {
                    Require(!IssuedElements(Current()).OfType<Button>().Any(button =>
                        button.AutomationId?.StartsWith("creation-metatype-option-", StringComparison.Ordinal) == true),
                        "The Foundation parent list must not expose flat leaves.");
                    await Click("creation-metatype-parent-" + Token(family.Key));
                    var leaves = IssuedElements(Current()).OfType<Button>().Where(button =>
                        button.AutomationId?.StartsWith("creation-metatype-option-", StringComparison.Ordinal) == true).ToArray();
                    Require(leaves.Length == family.Count(), "A Foundation family lost or gained a Core leaf.");
                    foreach (var option in family)
                    {
                        var leaf = leaves.Single(button => button.AutomationId == "creation-metatype-option-" + Token(option.OptionId));
                        Require(leaf.IsEnabled == (option.IsEnabled && string.IsNullOrWhiteSpace(option.DisableReasonKey)),
                            "Foundation leaf admission differs from Core: " + option.Label);
                        RequireMetatypeNavigationTarget10628(leaf);
                    }
                    await Back();
                    Require(ReferenceEquals(page, Current()) && draft.ConfirmedMetatypeOptionId is null,
                        "Family navigation must return without selecting a metatype.");
                }
                string parentId = "creation-metatype-parent-" + troll.OptionId;
                string childId = "creation-metatype-option-" + cyclops.OptionId;
                Require(!IssuedElements(page).OfType<Button>().Any(button => button.AutomationId == childId),
                    "A variant belongs in its Core parent family rather than the base list.");
                Button retiredParent = Element<Button>(parentId);
                typeof(CreationMetatypePage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                await ui.BeginAsyncVoid(() => ((IButtonController)retiredParent).SendClicked());
                Require(ReferenceEquals(page, Current()) && draft.ConfirmedMetatypeOptionId is null,
                    "A retired Foundation parent callback must not navigate or select.");
                await Click(parentId);
                Require(draft.ConfirmedMetatypeOptionId is null
                    && Element<Button>("creation-metatype-option-" + troll.OptionId).IsEnabled
                    && Element<Button>(childId).IsEnabled,
                    "Opening Troll must retain both exact legal standard and Cyclops choices without selecting.");
                Button staleLeaf = Element<Button>(childId);
                draft.Bind(state with { FoundationSnapshotDigest = state.FoundationSnapshotDigest + "-stale" });
                await ui.BeginAsyncVoid(() => ((IButtonController)staleLeaf).SendClicked());
                Require(Current() is CreationMetatypePage && draft.ConfirmedMetatypeOptionId is null,
                    "A leaf callback must refuse a changed Foundation binding before opening preview.");
                draft.Bind(state);
                await Back();
                Require(ReferenceEquals(page, Current()) && draft.ConfirmedMetatypeOptionId is null,
                    "Back from the Foundation family must preserve the pending selection.");
                await Click(parentId);
                await Click(childId);
                Require(Current() is CreationMetatypePreviewPage && draft.ConfirmedMetatypeOptionId is null,
                    "Opening the exact child preview must not select it.");
                await Back();
                Require(Current() is CreationMetatypePage && draft.ConfirmedMetatypeOptionId is null,
                    "Back from preview must retain the family without selecting.");
                await Click(childId);
                Page confirmationPreview = Current();
                await Click("creation-metatype-confirm");
                ui.AssertHealthy();
                // Observe only after the actual async-void Clicked callback and returned
                // page appearance have joined. Never infer selection from immutable state.
                bool exactChoice = string.Equals(draft.ConfirmedMetatypeOptionId, cyclops.OptionId, StringComparison.Ordinal);
                bool returnedToFoundation = ReferenceEquals(host, Current());
                bool immutableFoundation = JsonSerializer.Serialize(state) == foundationBefore;
                bool unchangedDocument = JsonSerializer.Serialize(new FileWorkspaceStore(runtime.StateDirectory)
                    .Get(state.Binding.WorkspaceId).Value!) == beforeBytes;
                string? foundationChoiceDescription = returnedToFoundation
                    ? SemanticProperties.GetDescription(Element<Button>("creation-foundation-open-metatype")) : null;
                bool foundationShowsChoice = foundationChoiceDescription?.Contains("ID " + cyclops.OptionId,
                    StringComparison.Ordinal) == true;
                string confirmationFacts = JsonSerializer.Serialize(new
                {
                    expectedOptionId = cyclops.OptionId, actualOptionId = draft.ConfirmedMetatypeOptionId,
                    exactChoice, returnedToFoundation, foundationShowsChoice, immutableFoundation, unchangedDocument,
                    draftBindingMatches = draft.Matches(state), previewDetached = confirmationPreview.Parent is null,
                    previewStackCount = confirmationPreview.Navigation.NavigationStack.Count,
                    ownerStack = navigation.Navigation.NavigationStack.Select(item => new
                    {
                        page = item.GetType().Name, item.AutomationId, isFoundation = ReferenceEquals(item, host)
                    }).ToArray()
                });
                Console.WriteLine("METATYPE_CONFIRMATION_10642 " + confirmationFacts);
                Require(exactChoice, "Explicit child confirmation lost its exact option ID: " + confirmationFacts);
                Require(returnedToFoundation, "Explicit child confirmation did not return past both family lists: " + confirmationFacts);
                Require(foundationShowsChoice, "The returned Foundation row does not show the exact selected child: " + confirmationFacts);
                Require(immutableFoundation, "Metatype confirmation mutated its authoritative input snapshot: " + confirmationFacts);
                Require(unchangedDocument, "Metatype confirmation changed the stored character document: " + confirmationFacts);
                // A rejected projected option may never replace the confirmed legal child.
                var disabled = state with { MetatypeOptions = state.MetatypeOptions.Select(option => option.OptionId == troll.OptionId
                    ? option with { IsEnabled = false, DisableReasonKey = "test-disabled-metatype" } : option).ToArray() };
                Require(!draft.TryConfirmMetatype(disabled, troll.OptionId) && draft.ConfirmedMetatypeOptionId == cyclops.OptionId,
                    "A disabled Foundation option must not replace the selected variant.");
                await Click("creation-foundation-open-metatype");
                Require(Current() is CreationMetatypePage, "Reopening Foundation must return to the real metatype list.");
                page = (CreationMetatypePage)Current();
                Require(IssuedElements(page).OfType<Label>().Any(label => label.Text?.Contains(cyclops.Label, StringComparison.Ordinal) == true),
                    "Returning to the base list must disclose the current child selection.");
                await Back();
                Require(draft.ConfirmedMetatypeOptionId == cyclops.OptionId
                    && JsonSerializer.Serialize(new FileWorkspaceStore(runtime.StateDirectory).Get(state.Binding.WorkspaceId).Value!) == beforeBytes,
                    "Hierarchy navigation, Back and pending selection must not write the character or its stories.");
            }
            finally
            {
                // The returned host still subscribes to this runtime. Leave every
                // synthetic appearance before its managed UI pump is disposed.
                foreach (NativePageBase appeared in appearedPages) Depart(appeared);
                await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
                Require(appearedPages.All(appeared => IssuedPageField<int>(appeared, "_subscribed") == 0),
                    "A metatype route page retained its coordinator subscription after cleanup.");
            }
            Console.WriteLine("PASS Foundation metatype hierarchy: all Core families/leaves, accessible 48dp targets, authorized "
                + (centaur10691 ? "Centaur" : "Troll/Cyclops") + ", explicit preview, Back, current child, stale callbacks, disabled draft refusal, unchanged document");

            Page Current() => navigation.Navigation.NavigationStack.Last();
            T Element<T>(string id) where T : Element => IssuedElements(Current()).OfType<T>().Single(element => element.AutomationId == id);
            async Task Appear()
            {
                if (Current() is NativePageBase current)
                {
                    appearedPages.Add(current);
                    if (IssuedPageField<int>(current, "_subscribed") == 0)
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(current, "OnAppearing")));
                }
            }
            void Depart(Page page)
            {
                if (page is NativePageBase departed && IssuedPageField<int>(departed, "_subscribed") != 0)
                    IssuedPageLifecycle(departed, "OnDisappearing");
            }
            async Task Click(string id)
            {
                Page previous = Current();
                Button button = Element<Button>(id);
                Require(button.IsEnabled, "Disabled hierarchy action: " + id);
                RequireMetatypeNavigationTarget10628(button);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                if (!ReferenceEquals(previous, Current())) Depart(previous);
                await Appear();
            }
            async Task Back()
            {
                Depart(Current());
                await navigation.PopAsync(false);
                await Appear();
            }
        });
    }

    // Uses the existing local native harness and real retained stock documents.
    // No provider call, generated character, or substitute metatype fixture.
    internal static async Task RunLifeModuleMetatypeCoverageAsync(string contentRoot, bool includeAdditionalVariants8589 = false, string? caseFilter = null,
        Func<LifeModuleCompletionSession, RunnerSessionCoordinator, string, ICharacterSourceDataResolver, Task<LifeModuleCompletionSession>>? pixieBeforeConfirm9115 = null,
        string pixieTalent9115 = "Mundane", bool pixieCareer9115 = false, bool pixieExtendedChecks10679 = true, bool pixieProfilesOnly10679 = false, bool includeCentaur10691 = false)
    {
        var expected = new Dictionary<string, int>(StringComparer.Ordinal)
        { ["Human"] = 0, ["Elf"] = 40, ["Dwarf"] = 50, ["Ork"] = 50, ["Troll"] = 90 };
        if (includeCentaur10691) expected.Add("Centaur", 60);
        var document = XDocument.Load(Path.Combine(contentRoot, "data", "metatypes.xml"));
        var stock = document.Root!.Element("metatypes")!;
        var trollSource = stock.Elements("metatype").Single(row => row.Element("name")?.Value == "Troll");
        var cyclopsSource = trollSource.Element("metavariants")!.Elements("metavariant")
            .Single(row => row.Element("name")?.Value == "Cyclops");
        string cyclopsId = cyclopsSource.Element("id")!.Value;
        Require(cyclopsSource.Element("karma")!.Value == "100"
            && cyclopsSource.Element("strmin")!.Value == "6"
            && cyclopsSource.Element("strmax")!.Value == "11"
            && cyclopsSource.Element("bonus")!.Element("armor") is null
            && cyclopsSource.Element("bonus")!.Element("reach")!.Value == "1"
            && cyclopsSource.Element("bonus")!.Element("lifestylecost")!.Value == "100",
            "Stock Cyclops source costs/ranges/bonuses changed; do not substitute Troll traits.");
        Require(cyclopsSource.Element("qualities")!.Element("negative")!.Element("quality")!.Value == "Cyclopean Eye",
            "Cyclops must retain its source-defined negative quality.");

        var cases = expected.Append(new KeyValuePair<string, int>("Cyclops", 100));
        if (includeAdditionalVariants8589) cases = cases.Append(new KeyValuePair<string, int>("Oni", 50));
        cases = cases.Append(new KeyValuePair<string, int>("Pixie", 70));
        string[]? selectedCases = caseFilter?.Split(',');
        if (selectedCases is not null)
        {
            var available = cases.Select(row => row.Key).ToArray();
            Require(selectedCases.All(label => available.Contains(label, StringComparer.Ordinal))
                && selectedCases.Distinct(StringComparer.Ordinal).Count() == selectedCases.Length,
                "Case filter must contain distinct exact labels from: " + string.Join(",", available));
            cases = cases.Where(row => selectedCases.Contains(row.Key, StringComparer.Ordinal));
            Console.WriteLine("SCOPE Life Modules metatype coverage: filter=" + caseFilter
                + "; selected=" + string.Join(",", cases.Select(row => row.Key)) + "; targeted, not full coverage.");
        }
        if (selectedCases is null || selectedCases.Contains("Cyclops", StringComparer.Ordinal))
            VerifyLifeModuleRetainedCatalogParity8587(contentRoot);
        foreach (var (label, baseCost) in cases)
        {
            await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                retainedRuleSources: label == "Pixie",
                productionCreationOverview: true, lifeModuleInputDrafts: true, linkedOwners: new ControlledLinkedOwner(),
                lifeCompletionDecorator: actual => actual);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.Coordinator.CreateRunnerAsync();
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Metatype coverage " + label, default);
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", CharacterCreationBuildMethods.LifeModules, default);
            await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
            var id = runtime.Coordinator.State.WorkspaceId!.Value;
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var before = store.Get(id).Value!;
            string beforeBytes = JsonSerializer.Serialize(before);
            var foundation = runtime.Services.GetRequiredService<CharacterCreationFoundationService>();
            var loaded = foundation.Load(new(id));
            Require(loaded.Value is { AuthorityBlockers.Count: 0 }, "Foundation load blocked: " + string.Join(",", loaded.Blockers));
            var state = loaded.Value!;
            if (label is "Troll" or "Centaur")
                await VerifyLifeModuleMetatypeNavigation10460Async(runtime, beforeBytes, centaur10691: label == "Centaur");
            Require(state.MetatypeOptions.Where(option => option.MetatypeIdentity is null && (includeCentaur10691 || option.Label != "Centaur")).Select(option => option.Label).Order(StringComparer.Ordinal)
                .SequenceEqual(expected.Keys.Append("Pixie").Order(StringComparer.Ordinal)), "Fresh Life Modules must expose stock base metatypes and source-backed Pixie.");
            var context = runtime.Services.GetRequiredService<ICharacterSourceDataResolver>().TryCreateContext(before.Document.Content)!;
            Require(context.TryResolveCreationMetatypeCatalog(out var catalog) && catalog.IsAuthoritative,
                "The actual retained source catalog was unavailable.");
            if (label == "Human")
                LifeModuleDormantResonanceTests.Run(document, catalog.SourceContext,
                    typeof(CharacterCreationFoundationService).Assembly, typeof(FileSystemCharacterSourceDataResolver).Assembly);
            VerifyLifeModulePixieSourceShape9254(context, catalog);
            var option = label is "Cyclops" or "Oni" ? catalog.MetavariantOptions!.Single(row => row.Label == label)
                : catalog.Options.Single(row => row.Label == label);
            string optionFacts = $"label={label}, enabled={option.IsEnabled}, blockerCount={option.Blockers.Count}, "
                + $"blockers=[{string.Join(",", option.Blockers)}], baseKarma={option.BaseKarma}, "
                + $"karmaCost={option.KarmaCost}, multiplier={catalog.SourceContext.MetatypeKarmaMultiplier}, expectedBase={baseCost}";
            Require(option.IsEnabled && option.Blockers.Count == 0,
                "Stock metatype catalog admission failed: " + optionFacts);
            Require(option.BaseKarma == baseCost,
                "Base cost must come from the exact stock row: " + optionFacts);
            Require(option.KarmaCost == baseCost * catalog.SourceContext.MetatypeKarmaMultiplier,
                "Karma cost must use the exact selected multiplier: " + optionFacts);
            Require(context.TryResolveCreationLifeModuleMetatypeSources(option.MetatypeIdentity ?? new(option.OptionId), out var grants)
                && grants.Select(row => row.Name).SequenceEqual(option.GrantedQualities.Select(row => row.Name)),
                "Racial quality definitions must resolve exactly for " + label);
            if (label == "Dwarf") Require(option.BaseBonuses is { Armor: 0, Reach: 0, LifestyleCostPercent: 20 }, "Dwarf cost lost.");
            if (label == "Troll") Require(option.BaseBonuses is { Armor: 1, Reach: 1, LifestyleCostPercent: 100 }, "Troll traits lost.");

            if (label == "Oni") VerifyOniSourceCoverage8589(document, catalog, option, grants);
            if (label == "Pixie") VerifyPixieSource9115(option, grants, catalog);

            if (label == "Human")
            {
                // Test the exact legacy dispatcher called by the resolver, not an
                // independently duplicated bool expression in this test.
                var projector = typeof(FileSystemCharacterSourceDataResolver).Assembly.GetType(
                    "Chummer.Infrastructure.Xml.CharacterCreationMetatypeCatalogProjector", throwOnError: true)!;
                var method = projector.GetMethod("ProjectLegacyForBuildMethod", BindingFlags.Static | BindingFlags.NonPublic)!;
                foreach (string build in new[] { CharacterCreationBuildMethods.LifeModules, CharacterCreationBuildMethods.Karma,
                             CharacterCreationBuildMethods.Priority, CharacterCreationBuildMethods.SumToTen })
                {
                    var legacy = (CharacterCreationMetatypeCatalogAuthority)method.Invoke(null,
                        new object?[] { document, catalog.SourceContext, build, null })!;
                    string[] labels = build is CharacterCreationBuildMethods.Karma or CharacterCreationBuildMethods.LifeModules
                        ? expected.Keys.ToArray() : ["Human", "Elf", "Ork"];
                    if (build == CharacterCreationBuildMethods.LifeModules && !labels.Contains("Centaur")) labels = [.. labels, "Centaur"];
                    Require(legacy.IsAuthoritative && legacy.Options.All(row => row.IsEnabled)
                        && legacy.Options.Select(row => row.Label).Order(StringComparer.Ordinal).SequenceEqual(labels.Order(StringComparer.Ordinal)),
                        "Legacy catalog admission changed unexpectedly for " + build);
                    if (build == CharacterCreationBuildMethods.LifeModules)
                        Require(legacy.Options.Single(row => row.Label == "Troll").BaseBonuses
                            is { Armor: 1, Reach: 1, LifestyleCostPercent: 100 }, "Legacy Life Modules lost Troll effects.");
                }
                var troll = catalog.Options.Single(row => row.Label == "Troll");
                var cyclops = troll.ExcludedMetavariants.Single(row => row.OptionId == cyclopsId);
                Require(cyclops.Label == "Cyclops" && cyclops.SourceBook == "RF" && cyclops.SourcePage == 104
                    && cyclops.Blockers.Contains(CharacterCreationMetatypeCatalogBlockers.MetavariantUnsupported)
                    && cyclops.SourceAnchorIds.Contains($"metatypes.xml#metatype:{troll.OptionId}/metavariant:{cyclopsId}")
                    && !catalog.Options.Where(row => row.Label != "Troll")
                        .SelectMany(row => row.ExcludedMetavariants).Any(row => row.OptionId == cyclopsId),
                    "Historical base projection must retain the original excluded-child locator bytes.");
                var decision = new CharacterCreationFoundationLifeModuleDecisionAuthority(store, foundation,
                    runtime.Services.GetRequiredService<ICharacterFileQueries>()).Load(id.Value);
                Require(decision.Value is not null && expected.Keys.All(name => decision.Value.LegalChoices.Any(choice =>
                    choice.MechanicsPreview.Items.Any(item => item.Domain == "metatype-choice" && item.AfterValue == name))),
                    "Origin composite candidates dropped an admitted base metatype.");
            }

            // The variant journey also exercises its parent-bound requirement at
            // final compilation, not just during the initial picker preview.
            var nation = label == "Cyclops"
                ? state.NationalityOptions.Single(row => row.ModuleId == "83c132b5-fcf5-4a43-b9de-6c8ab206a586")
                : state.NationalityOptions.Single(row => row.Name == "United Canadian American States");
            var selections = nation.Versions.Count == 0
                ? new[] { new CharacterCreationFoundationSelection(nation.ModuleId, null) }
                : nation.Versions.Select(version => new CharacterCreationFoundationSelection(nation.ModuleId, version.VersionId)).ToArray();
            // UCAS requires its module-level language answer for every version.
            // Keep versions needing additional answers blocked; the existing
            // first-confirmable search can choose a fully answered source version.
            var nationalityAnswers = nation.FollowUps.Where(prompt => prompt.IsRequired)
                .ToDictionary(prompt => prompt.PromptId,
                    prompt => prompt.Options.First(row => row.IsEnabled).SourceValue, StringComparer.Ordinal);
            var previewAttempts = selections.Select(selection => foundation.Preview(
                new(state.Binding, option.OptionId, selection, nationalityAnswers)
                { MetatypeIdentity = option.MetatypeIdentity })).ToArray();
            var preview = previewAttempts.Select(result => result.Value)
                .FirstOrDefault(value => value is { CanConfirm: true });
            Require(preview is not null, "No confirmable Foundation preview for " + label + ": "
                + string.Join("; ", previewAttempts.Select((result, index) =>
                    $"{selections[index].VersionId ?? "<none>"}: outcome={result.Outcome}, "
                    + $"canConfirm={result.Value?.CanConfirm}, blockers=[{string.Join(",", result.Blockers)}]")));
            Require(preview is not null && preview.RequestedMetatype == label
                && preview.Diff.Any(diff => diff.Domain == "metatype-choice" && diff.TargetId == (option.MetatypeIdentity?.ParentMetatypeOptionId ?? option.OptionId))
                && preview.LifeModuleBudgetAfter.Used - preview.LifeModuleBudgetBefore.Used
                    == option.KarmaCost + preview.SelectionCost.Delta,
                "Foundation identity or exact budget is wrong for " + label);
            var selected = preview!;
            if (label == "Oni")
            {
                var pair = option.MetatypeIdentity!;
                Require(selected.MetatypeIdentity == pair && selected.RequestedMetatype == "Oni",
                    "Oni preview lost its exact parent/child identity.");
                var foreign = pair with { ParentMetatypeOptionId = expectedHuman8582 };
                Require(foundation.Preview(new(state.Binding, option.OptionId, selected.Selection)
                        { MetatypeIdentity = foreign }).Value is not { CanConfirm: true }
                    && foundation.Preview(new(state.Binding, option.OptionId, selected.Selection)).Value is not { CanConfirm: true }
                    && !context.TryResolveCreationLifeModuleMetatypeSources(foreign, out _)
                    && !context.TryResolveCreationLifeModuleMetatypeSources(option.OptionId, out _)
                    && foundation.Confirm(new(selected.Binding, label, selected.Selection, selected.PreviewDigest,
                        true, selected.FollowUpValues) { MetatypeIdentity = foreign }).Value is null,
                    "Oni foreign-pair/child-only lookup reused source authority or a confirmation digest.");
            }
            if (label == "Cyclops")
            {
                var pair = option.MetatypeIdentity!;
                Require(pair.ParentMetatypeOptionId == trollSource.Element("id")!.Value
                    && pair.MetavariantOptionId == cyclopsId && selected.MetatypeIdentity == pair
                    && option.ParentMetatypeLabel == "Troll" && option.BaseBonuses is { Armor: 0, Reach: 1, LifestyleCostPercent: 100 }
                    && option.Attributes.Single(row => row.AttributeId == "STR") is { Minimum: 6, Maximum: 11, AugmentedMaximum: 15 }
                    && option.Attributes.Single(row => row.AttributeId == "LOG") is { Minimum: 1, Maximum: 4, AugmentedMaximum: 8 }
                    && option.Movement == catalog.Options.Single(row => row.Label == "Troll").Movement
                    && option.GrantedQualities.Select(row => row.Name).SequenceEqual(new[] { "Thermographic Vision", "Cyclopean Eye" }),
                    "Cyclops must replace the parent row, with only source-backed movement fallback.");
                Require(option.SourceAnchorIds.Contains($"metatypes.xml#metatype:{pair.ParentMetatypeOptionId}/metavariant:{cyclopsId}")
                    && option.SourceAnchorIds.Contains($"metatypes.xml#metatype:{pair.ParentMetatypeOptionId}/walk"),
                    "Variant or inherited movement source anchor missing.");
                foreach (var bad in new[] { pair with { ParentMetatypeOptionId = expectedHuman8582 },
                             pair with { MetavariantOptionId = Guid.NewGuid().ToString("D") },
                             pair with { MetavariantOptionId = pair.ParentMetatypeOptionId } })
                {
                    Require(foundation.Preview(new(state.Binding, cyclopsId, selected.Selection) { MetatypeIdentity = bad }).Value is not { CanConfirm: true },
                        "Foreign, missing or parent-as-child identity was accepted.");
                    Require(!context.TryResolveCreationLifeModuleMetatypeSources(bad, out _), "Source resolver accepted a foreign pair.");
                    Require(foundation.Confirm(new(selected.Binding, label, selected.Selection, selected.PreviewDigest, true,
                        selected.FollowUpValues) { MetatypeIdentity = bad }).Value is null, "Changed pair reused a confirmation digest.");
                }
                Require(!context.TryResolveCreationLifeModuleMetatypeSources(cyclopsId, out _),
                    "Global child-ID-only grant lookup must be refused.");
                var restrictedNation = state.NationalityOptions.Single(row => row.ModuleId == "83c132b5-fcf5-4a43-b9de-6c8ab206a586");
                foreach (var version in restrictedNation.Versions)
                {
                    var restricted = foundation.Preview(new(state.Binding, cyclopsId,
                        new(restrictedNation.ModuleId, version.VersionId)) { MetatypeIdentity = pair }).Value;
                    bool parentAllowed = version.Requirements.All(requirement => requirement.AcceptedValues.Contains("Troll"));
                    Require(restricted is { RequirementEvaluations.Count: > 0 }
                        && restricted.RequirementEvaluations.All(requirement => requirement.IsMet == parentAllowed),
                        "Nationality requirements evaluated Cyclops as an invented base instead of source parent Troll.");
                }
                var decision = new CharacterCreationFoundationLifeModuleDecisionAuthority(store, foundation,
                    runtime.Services.GetRequiredService<ICharacterFileQueries>()).Load(id.Value);
                Require(decision.Value!.LegalChoices.Any(choice => choice.MechanicsPreview.Items.Any(item =>
                    item.Domain == "metatype-choice" && item.TargetId == pair.ParentMetatypeOptionId && item.AfterValue == "Troll")
                    && choice.MechanicsPreview.Items.Any(item => item.Domain == "metavariant-choice"
                        && item.TargetId == cyclopsId && item.ParentOptionId == pair.ParentMetatypeOptionId && item.AfterValue == "Cyclops")),
                    "Origin lost typed parent/child metadata.");
                var mechanics = decision.Value.LegalChoices.First(choice => choice.MechanicsPreview.Items
                    .Any(item => item.Domain == "metavariant-choice" && item.TargetId == cyclopsId
                        && item.ParentOptionId == pair.ParentMetatypeOptionId)).MechanicsPreview;
                var seal = typeof(LifeModuleOriginDossierService).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                    .Single(method => method.Name == "SealPreview" && method.GetParameters().Length == 1);
                var sealedMechanics = (LifeModuleMechanicsPreview)seal.Invoke(null, new object[] { mechanics })!;
                var sealedChild = sealedMechanics.Items.Single(item => item.Domain == "metavariant-choice");
                Require(sealedChild.ParentOptionId == pair.ParentMetatypeOptionId,
                    "Origin sealing discarded parent metadata before Presentation could render it.");
                var changedMechanics = mechanics with { Items = mechanics.Items.Select(item => item.Domain == "metavariant-choice"
                    ? item with { ParentOptionId = expectedHuman8582 } : item).ToArray() };
                var resealed = (LifeModuleMechanicsPreview)seal.Invoke(null, new object[] { changedMechanics })!;
                Require(resealed.PreviewDigest != sealedMechanics.PreviewDigest
                    && resealed.Items.Single(item => item.Domain == "metavariant-choice").ItemDigest != sealedChild.ItemDigest,
                    "Origin parent identity was omitted from item/preview digest binding.");
                TestLifeModuleVariantProjection8582(document, catalog);
                TestLifeModuleRacialDiceOutputGuard8582(grants, catalog.SourceContext.AuthorityDigest);
                Require(context.TryResolveCreationMetatypeCatalog(out var detached), "Second source projection failed.");
                var mutable = (CharacterCreationMetatypeOptionProjection[])detached.MetavariantOptions!;
                int offset = Array.FindIndex(mutable, row => row.Label == "Cyclops");
                mutable[offset] = mutable[offset] with { KarmaCost = 0, ParentMetatypeLabel = "Human" };
                Require(context.TryResolveCreationMetatypeCatalog(out var fresh)
                    && fresh.MetavariantOptions!.Single(row => row.Label == "Cyclops").KarmaCost == option.KarmaCost
                    && fresh.MetavariantOptions.Single(row => row.Label == "Cyclops").ParentMetatypeLabel == "Troll",
                    "Mutable returned DTO became source authority.");
            }

            foreach (string unsupported in new[] { "Cyclops", cyclopsId, "Dwarf/Cyclops" })
                Require(foundation.Preview(new(state.Binding, unsupported, selected.Selection)).Value is not { CanConfirm: true },
                    "Unsupported/foreign variant was admitted: " + unsupported);
            Require(foundation.Confirm(new(selected.Binding, label == "Troll" ? "Dwarf" : "Troll", selected.Selection,
                selected.PreviewDigest, true, selected.FollowUpValues)).Value is null,
                "A different parent/base reused the reviewed selection digest.");
            Require(foundation.Confirm(new(selected.Binding with { ContentRevision = selected.Binding.ContentRevision + 1 }, label,
                selected.Selection, selected.PreviewDigest, true, selected.FollowUpValues)).Value is null,
                "A stale workspace selection was accepted.");
            Require(foundation.Confirm(new(selected.Binding, label, selected.Selection, selected.PreviewDigest,
                false, selected.FollowUpValues) { MetatypeIdentity = selected.MetatypeIdentity }).Value is null, "Explicit confirmation was bypassed.");
            Require(JsonSerializer.Serialize(store.Get(id).Value!) == beforeBytes, "Read/rejected selection mutated the runner.");

            var confirmed = foundation.Confirm(new(selected.Binding, label, selected.Selection,
                selected.PreviewDigest, true, selected.FollowUpValues) { MetatypeIdentity = selected.MetatypeIdentity });
            Require(confirmed.Value is not null, "Reviewed Foundation selection did not persist: " + label);
            var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
            Require(saved.Document.Content == before.Document.Content
                && saved.ContentRevision == before.ContentRevision + 1
                && saved.Document.AuxiliaryState.CharacterCreationFoundationDraft is { } draft
                && draft.RequestedMetatype == label && draft.MetatypeIdentity == option.MetatypeIdentity
                && draft.ParentMetatypeLabel == option.ParentMetatypeLabel
                && !string.IsNullOrWhiteSpace(draft.DraftDigest),
                "Foundation must atomically save a valid draft without rewriting immutable character XML.");
            Require(foundation.Load(new(id)).Value?.PendingDraft?.RequestedMetatype == label,
                "Saved base selection did not reopen: " + label);
            Console.WriteLine("PASS stock Life Modules base metatype catalog/preview/draft/reopen: " + label);
            if (label is "Dwarf" or "Troll" or "Cyclops" or "Oni" or "Centaur" or "Pixie")
            {
                // Reuse the whole-character fixture for admitted bases/variants;
                // never substitute catalog-only coverage for materialization.
                foreach (string moduleId in new[] { "924ccfd0-136c-4385-94fe-a8d7be2eb7ed", "f0393b9e-2698-4955-bd31-112b619ac7b8",
                             "5a2eee69-cedb-403e-9649-fdc9a1377374", "47bf63cf-9a2a-4008-b455-c8ab68add581" })
                {
                    var journey = foundation.LoadJourney(new(id)).Value!;
                    var module = journey.Options.Single(row => row.ModuleId == moduleId);
                    var answers = module.FollowUps.ToDictionary(prompt => prompt.PromptId,
                        prompt => prompt.Options.FirstOrDefault(row => row.IsEnabled)?.SourceValue ?? "Renraku");
                    var proposed = foundation.PreviewModule(new(journey.Binding, journey.DraftRevision,
                        journey.DraftDigest, new(moduleId, null), answers));
                    Require(proposed.Value is { CanConfirm: true }, "Module setup blocked: " + string.Join(",", proposed.Blockers));
                    Require(foundation.ConfirmModule(new(proposed.Value!.Request, proposed.Value.PreviewDigest, true)).Value is not null,
                        "Module setup did not persist.");
                }
                var last = foundation.LoadJourney(new(id)).Value!;
                var finish = new CharacterCreationLifeModuleFinishRequest(last.Binding, last.DraftRevision, last.DraftDigest);
                var finishPreview = foundation.PreviewFinishSelection(finish).Value!;
                Require(foundation.ConfirmFinishSelection(new(finish, finishPreview.PreviewDigest, true)).Value is not null,
                    "Source-backed sequence did not finish.");
                await runtime.Presenter.LoadAsync(id, default);
                var session = new LifeModuleCompletionSession(runtime.Coordinator, new(runtime.StateDirectory));
                await session.OpenAsync(default, () => true);
                Require(session.Ready && session.Preview?.ModuleSequence is not null, "Life Modules completion unavailable.");
                session.Change(session.Input! with
                {
                    QualityInstanceValues = session.Preview!.ModuleSequence!.QualityLevels.Where(row => row.InstancePrompt is not null)
                        .ToDictionary(row => row.InstancePrompt!.PromptId, _ => "Renraku"),
                    TalentSelection = new("mundane"), AttributePurchases = []
                });
                await session.ReviewAsync(default, () => true);
                var language = session.Preview!.SkillsCatalog!.KnowledgeSkills.First(row => row.CanBeNativeLanguage);
                session.Change(session.Input! with
                {
                    SkillSelection = new([new(language.SourceSkillId, language.Kind, 0, IsNativeLanguage: true)], []),
                    KarmaResourceInvestment = 0, GearSelection = [], LifestyleSelection = [], ContactSelection = [],
                    MagicSelection = new(null, null, [], [], []), StartingNuyenDiceTotal = 6
                });
                await session.ReviewAsync(default, () => true);
                Require(session.CanConfirm, "Base-race full materialization blocked: " + label + ": " + string.Join(",", session.Blockers));
                if (label == "Pixie")
                {
                    await VerifyPixieTalentBudget9115(session);
                    await SelectPixieTalent9115(session, pixieTalent9115);
                    if (pixieBeforeConfirm9115 is not null)
                        session = await pixieBeforeConfirm9115(session, runtime.Coordinator, runtime.StateDirectory,
                            runtime.Services.GetRequiredService<ICharacterSourceDataResolver>());
                }
                var exactBudget = session.Preview!.FinalizationBudget!;
                var beforeFinish = store.Get(id).Value!;
                await session.ConfirmAsync(default, () => true);
                var finished = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                var character = XDocument.Parse(finished.Document.Content).Root!;
                Require(session.Receipt is { CharacterCreated: true }
                    && finished.ContentRevision == beforeFinish.ContentRevision + 1
                    && finished.SavedRevision == finished.ContentRevision
                    && character.Element("metatype")?.Value == (option.ParentMetatypeLabel ?? label)
                    && character.Element("metatypeid")?.Value == (option.MetatypeIdentity?.ParentMetatypeOptionId ?? option.OptionId)
                    && character.Element("metavariantid")?.Value == (option.MetatypeIdentity?.MetavariantOptionId ?? Guid.Empty.ToString("D")),
                    "Base-race identity was not atomically persisted.");
                Require(decimal.Parse(character.Element("karma")!.Value, System.Globalization.CultureInfo.InvariantCulture) == exactBudget.KarmaCarried
                    && decimal.Parse(character.Element("nuyen")!.Value, System.Globalization.CultureInfo.InvariantCulture) == exactBudget.CareerNuyen,
                    "Materialized runner lost its reviewed budget.");
                var racialEffects = character.Element("improvements")!.Elements("improvement")
                    .Where(row => row.Element("improvementsource")?.Value == "Metatype").ToArray();
                foreach (var (type, value) in new[] { ("Armor", option.BaseBonuses?.Armor ?? 0), ("Reach", option.BaseBonuses?.Reach ?? 0),
                             ("LifestyleCost", option.BaseBonuses?.LifestyleCostPercent ?? 0) }.Where(pair => pair.Item2 != 0))
                    Require(racialEffects.Any(row => row.Element("improvementttype")?.Value == type
                        && row.Element("sourcename")?.Value == (option.MetatypeIdentity?.ParentMetatypeOptionId ?? option.OptionId)
                        && row.Element("val")?.Value == value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        "Source-defined racial effect lost its value/owner: " + type);
                Require(option.GrantedQualities.All(quality => character.Element("qualities")!.Elements("quality").Any(row =>
                    row.Element("name")?.Value == quality.Name && row.Element("qualitysource")?.Value == (quality.Removable9115 == true ? "MetatypeRemovable" : "Metatype"))),
                    "Source-defined racial qualities were not applied.");
                RequireSameRewardDocument(finished, new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!);
                if (label == "Centaur") VerifyCentaurFinalized10691(finished, exactBudget,
                    new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!, runtime.Services.GetRequiredService<ICharacterSourceDataResolver>());
                if (label == "Centaur")
                {
                    await runtime.Presenter.LoadAsync(id, default);
                    var currentAttributes = await runtime.Coordinator.PrepareCareerAttributeAdvanceAsync();
                    Require(currentAttributes is not null, "Centaur Career attributes unavailable: " + runtime.Coordinator.State.Error);
                    var magic = currentAttributes!.Attributes.Single(row => row.Identity.Abbreviation == "MAG");
                    Require(magic.EffectiveValue == 1 && magic.TargetValue == 2 && magic.KarmaCost == 10
                        && magic.AvailableKarma == 7 && !magic.CanAdvance
                        && currentAttributes.Attributes.All(row => row.Identity.Abbreviation != "RES"
                            || !row.CanAdvance && row.EffectiveValue == 0 && row.NaturalMaximum == 0),
                        "Centaur Career must consume innate MAG exactly, preserve the 7-Karma wallet and keep RES dormant.");
                    RequireSameRewardDocument(finished, new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!);
                    Console.WriteLine("CENTAUR_CAREER_10691 " + JsonSerializer.Serialize(new
                        { Magic = magic, currentAttributes.OmittedAttributeCount, unchangedSavedDocument = true }));
            }
                if (label == "Pixie")
                {
                    VerifyPersistedPixie9115(new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!,
                        runtime.Services.GetRequiredService<ICharacterSourceDataResolver>(), runtime.Services.GetRequiredService<ICharacterFileQueries>());
                    if (pixieCareer9115)
                        await VerifyPixieCurrentCareer9115(contentRoot, runtime.StateDirectory, id, pixieTalent9115, pixieExtendedChecks10679, pixieProfilesOnly10679);
                }
                if (label == "Oni") VerifyConstructedOniCoverage8589(
                    new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!, option, grants,
                    runtime.Services.GetRequiredService<ICharacterSourceDataResolver>());
                if (label == "Cyclops")
                {
                    Require(character.Element("metavariant")?.Value == "Cyclops"
                        && character.Element("metatypeguid")?.Value == option.MetatypeIdentity!.ParentMetatypeOptionId
                        && character.Element("metavariantguid")?.Value == cyclopsId
                        && !racialEffects.Any(row => row.Element("improvementttype")?.Value == "Armor"),
                        "Cold-saved Cyclops inherited Troll armor or lost the true parent/variant aliases.");
                    var eye = character.Element("qualities")!.Elements("quality").Single(row => row.Element("name")?.Value == "Cyclopean Eye");
                    var owned = character.Element("improvements")!.Elements("improvement")
                        .Where(row => row.Element("sourcename")?.Value == eye.Element("guid")?.Value).ToArray();
                    Require(owned.Length == 2 && new[] { ("SkillCategory", "Combat Active"), ("Skill", "Gunnery") }
                        .All(effect => owned.Count(row => row.Element("improvementttype")?.Value == effect.Item1
                            && row.Element("improvedname")?.Value == effect.Item2 && row.Element("val")?.Value == "-1"
                            && row.Element("addtorating")?.Value == "0" && row.Element("improvementsource")?.Value == "Quality") == 1),
                        "Cyclopean Eye did not persist its exact owner-bound skill dice effects.");
                    Require(eye.Element("bonus")?.Element("defensetest")?.Value == "-1"
                        && !character.Element("improvements")!.Elements("improvement")
                            .Any(row => row.Element("improvementttype")?.Value == "DefenseTest"),
                        "Cyclopean Eye lost its source defense penalty or invented a legacy improvement row.");
                    VerifyConstructedCyclopsDefense8587(new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!,
                        runtime.Services.GetRequiredService<ICharacterSourceDataResolver>());
                    var reopenedContext = runtime.Services.GetRequiredService<ICharacterSourceDataResolver>().TryCreateContext(finished.Document.Content)!;
                    Require(reopenedContext.TryResolveCreationMetatypeCatalog(out var reopenedCatalog)
                        && CharacterCreationMetatypeSelectionRules.ResolveSaved(reopenedCatalog, character, true)?.MetatypeIdentity == option.MetatypeIdentity,
                        "Fresh saved-identity read did not resolve the same source pair.");
                    var foreign = new XElement(character); foreign.SetElementValue("metatypeid", expectedHuman8582);
                    Require(CharacterCreationMetatypeSelectionRules.ResolveSaved(reopenedCatalog, foreign, true) is null,
                        "Current reader accepted conflicting parent aliases.");
                }

                Console.WriteLine("PASS base racial materialization/exact budget/fresh-store reopen: " + label);
            }
        }
        if (selectedCases is null || selectedCases.Contains("Cyclops", StringComparer.Ordinal))
            await TestLifeModuleVariantSourceDrift8582(contentRoot);
        if (selectedCases is not null)
            Console.WriteLine("PASS targeted Life Modules metatype coverage: filter=" + caseFilter
                + "; full coverage was not run.");
    }

    private static void TestLifeModuleRacialDiceOutputGuard8582(
        IReadOnlyList<CharacterCreationTalentQualitySource> sources, string seed)
    {
        Require(CharacterCreationPriorityRacialQualities.TryProjectCurrentNativeSkillCosts(sources, seed,
            out var qualities, out var improvements, allowLifeModuleRacialDice: true),
            "Exact source-bound Cyclopean Eye effects were refused.");
        Require(!CharacterCreationPriorityRacialQualities.TryProjectCurrentNativeSkillCosts(sources, seed, out _, out _),
            "Variant opt-in widened historical base/Priority racial admission.");
        var definition = XElement.Parse(sources.Single(source => source.Name == "Cyclopean Eye").CanonicalSourceXml);
        string owner = qualities.Single(row => row.Element("name")?.Value == "Cyclopean Eye").Element("guid")!.Value;
        var output = improvements.Where(row => row.Element("sourcename")?.Value == owner).ToArray();
        var guard = typeof(CharacterCreationPriorityRacialQualities).GetMethod("TryValidateRacialDiceOutputs8582",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        bool Accepts(XElement source, XElement[] rows)
            => (bool)guard.Invoke(null, new object?[] { source, owner, rows, null })!;
        Require(Accepts(definition, output), "Typed racial-output guard rejected the exact compiler result.");
        foreach (var (field, value) in new[] { ("sourcename", Guid.NewGuid().ToString("D")), ("val", "1"),
                     ("enabled", "0"), ("addtorating", "1"), ("condition", "unexpected"),
                     ("improvementttype", "UnsupportedRacialEffect"), ("improvementsource", "Metatype") })
        {
            var altered = output.Select(row => new XElement(row)).ToArray();
            altered[0].SetElementValue(field, value);
            Require(!Accepts(definition, altered), "Racial-output guard admitted altered " + field);
        }
        Require(!Accepts(definition, output.Take(1).ToArray())
            && !Accepts(definition, output.Append(new XElement(output[0])).ToArray())
            && !Accepts(definition, new[] { output[0], output[0] }),
            "Missing, extra or duplicate racial outputs were admitted.");
        var changed = new XElement(definition);
        changed.Element("bonus")!.Element("defensetest")!.SetAttributeValue("unexpected", "true");
        Require(!Accepts(changed, output), "Unknown source grammar was accepted by type name alone.");
    }

    private static async Task TestLifeModuleVariantSourceDrift8582(string contentRoot,
        string parentLabel = "Troll", string variantLabel = "Cyclops", bool qualitySourceDrift = false)
    {
        string isolated = Directory.CreateTempSubdirectory("chummer-life-variant-source-").FullName;
        try
        {
            string data = Directory.CreateDirectory(Path.Combine(isolated, "data")).FullName;
            foreach (string path in Directory.EnumerateFiles(Path.Combine(contentRoot, "data"), "*.xml"))
                File.Copy(path, Path.Combine(data, Path.GetFileName(path)));
            // Native Life Modules settings require this exact two-file package.
            // Keep production package identity/hash validation and omit unrelated packs.
            string package = Directory.CreateDirectory(Path.Combine(isolated, "customdata",
                NativeSr5CreationProfiles.PackageDirectory)).FullName;
            foreach (string asset in new[] { "manifest.xml", "amend_lifestyles.xml" })
                File.Copy(Path.Combine(contentRoot, "customdata", NativeSr5CreationProfiles.PackageDirectory, asset),
                    Path.Combine(package, asset));
            await using var runtime = new NativeRewardRuntime(isolated, creationBootstrap: true,
                productionCreationOverview: true, lifeModuleInputDrafts: true, linkedOwners: new ControlledLinkedOwner());
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.Coordinator.CreateRunnerAsync();
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Variant source drift", default);
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", CharacterCreationBuildMethods.LifeModules, default);
            await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            int workspaceCount = store.List().Count;
            Require(runtime.Coordinator.State.WorkspaceId is not null
                && runtime.Coordinator.State.Error is null
                && runtime.Coordinator.State.ActiveDialog is null
                && runtime.Coordinator.State.Profile?.Created == false
                && workspaceCount == 1,
                "Source-drift fixture did not create exactly one authoritative Life Modules runner: "
                    + JsonSerializer.Serialize(new { parentLabel, variantLabel, qualitySourceDrift,
                        runtime.Coordinator.State.Error, runtime.Coordinator.State.Notice,
                        dialog = runtime.Coordinator.State.ActiveDialog?.Id,
                        runtime.Coordinator.State.WorkspaceId, runtime.Coordinator.State.Profile, workspaceCount }));
            var id = runtime.Coordinator.State.WorkspaceId!.Value;
            var before = JsonSerializer.Serialize(store.Get(id).Value!);
            string workspacePath = Directory.EnumerateFiles(runtime.StateDirectory, id.Value + ".json",
                SearchOption.AllDirectories).Single();
            byte[] beforeStoreBytes = File.ReadAllBytes(workspacePath);
            var foundation = runtime.Services.GetRequiredService<CharacterCreationFoundationService>();
            var loaded = foundation.Load(new(id));
            Require(loaded.Value is { AuthorityBlockers.Count: 0 },
                "Source-drift fixture Foundation load blocked for " + variantLabel + ": outcome=" + loaded.Outcome
                    + "; blockers=[" + string.Join(",", loaded.Blockers) + "]; authority=["
                    + string.Join(",", loaded.Value?.AuthorityBlockers ?? []) + "]");
            var state = loaded.Value!;
            var option = state.MetatypeOptions.Single(row => row.Label == variantLabel);
            var nation = state.NationalityOptions.Single(row => row.Name == "United Canadian American States");
            var choices = nation.Versions.Count == 0 ? new[] { new CharacterCreationFoundationSelection(nation.ModuleId, null) }
                : nation.Versions.Select(version => new CharacterCreationFoundationSelection(nation.ModuleId, version.VersionId)).ToArray();
            var nationalityAnswers = nation.FollowUps.Where(prompt => prompt.IsRequired)
                .ToDictionary(prompt => prompt.PromptId,
                    prompt => prompt.Options.First(row => row.IsEnabled).SourceValue, StringComparer.Ordinal);
            var previewAttempts = choices.Select(choice => foundation.Preview(
                new(state.Binding, option.OptionId, choice, nationalityAnswers)
                { MetatypeIdentity = option.MetatypeIdentity })).ToArray();
            var preview = previewAttempts.Select(result => result.Value)
                .FirstOrDefault(value => value is { CanConfirm: true, CanApply: true, AuthorityBlockers.Count: 0 });
            Require(preview is not null, "No confirmable source-drift Foundation preview for " + variantLabel + ": "
                + string.Join("; ", previewAttempts.Select((result, index) =>
                    $"{choices[index].VersionId ?? "<none>"}: outcome={result.Outcome}, "
                    + $"canConfirm={result.Value?.CanConfirm}, canApply={result.Value?.CanApply}, "
                    + $"blockers=[{string.Join(",", result.Blockers)}], authority=[{string.Join(",", result.Value?.AuthorityBlockers ?? [])}]")));
            Require(JsonSerializer.Serialize(store.Get(id).Value!) == before
                && File.ReadAllBytes(workspacePath).SequenceEqual(beforeStoreBytes),
                "Source-drift preview mutated the stored runner or pending draft for " + variantLabel + ".");
            string pathToSource = Path.Combine(data, qualitySourceDrift ? "qualities.xml" : "metatypes.xml");
            byte[] beforeSourceBytes = File.ReadAllBytes(pathToSource);
            var changed = XDocument.Load(pathToSource);
            if (qualitySourceDrift)
                changed.Root!.Element("qualities")!.Elements("quality")
                    .Single(row => row.Element("name")?.Value == "Striking Skin Pigmentation")
                    .Element("bonus")!.Add(new XElement("spellresistance", 2));
            else
            {
                var karma = changed.Root!.Element("metatypes")!.Elements("metatype")
                    .Single(row => row.Element("name")?.Value == parentLabel)
                    .Element("metavariants")!.Elements("metavariant")
                    .Single(row => row.Element("name")?.Value == variantLabel).Element("karma")!;
                karma.Value = (int.Parse(karma.Value, System.Globalization.CultureInfo.InvariantCulture) + 1)
                    .ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            changed.Save(pathToSource);
            Require(!File.ReadAllBytes(pathToSource).SequenceEqual(beforeSourceBytes),
                "Source-drift fixture did not change the current source bytes for " + variantLabel + ".");
            var reviewed = preview!;
            var refused = foundation.Confirm(new(reviewed.Binding, reviewed.RequestedMetatype, reviewed.Selection,
                reviewed.PreviewDigest, true, reviewed.FollowUpValues) { MetatypeIdentity = reviewed.MetatypeIdentity });
            Require(refused.Value is null && refused.Outcome != CharacterCreationFoundationOutcomes.Success
                && refused.Blockers.Count > 0
                && JsonSerializer.Serialize(store.Get(id).Value!) == before
                && File.ReadAllBytes(workspacePath).SequenceEqual(beforeStoreBytes),
                "A changed current source reused its reviewed quote or mutated the stored runner/draft: "
                    + JsonSerializer.Serialize(new { parentLabel, variantLabel, qualitySourceDrift,
                        refused.Outcome, refused.Blockers }));
        }
        finally { Directory.Delete(isolated, recursive: true); }
    }

    private const string expectedHuman8582 = "a53d885d-a4a4-443d-b6a6-b0a55b0a96c7";

    private static void TestLifeModuleVariantProjection8582(XDocument stock, CharacterCreationMetatypeCatalogAuthority catalog)
    {
        var projector = typeof(FileSystemCharacterSourceDataResolver).Assembly.GetType(
            "Chummer.Infrastructure.Xml.CharacterCreationMetatypeCatalogProjector", true)!;
        var method = projector.GetMethod("ProjectLifeModuleVariants", BindingFlags.Static | BindingFlags.NonPublic)!;
        CharacterCreationMetatypeCatalogAuthority Project(XDocument xml, CharacterCreationMetatypeCatalogAuthority? basis = null)
            => (CharacterCreationMetatypeCatalogAuthority)method.Invoke(null, new object?[] { xml, basis ?? catalog, null, false })!;
        XElement Child(XDocument xml) => xml.Root!.Element("metatypes")!.Elements("metatype")
            .Single(row => row.Element("name")?.Value == "Troll").Element("metavariants")!.Elements("metavariant")
            .Single(row => row.Element("name")?.Value == "Cyclops");
        var original = Project(stock);
        Require(original.MetavariantOptions?.Count == 17, "Nested stock inventory must contain all 17 actual variants.");
        var cyclops = original.MetavariantOptions!.Single(row => row.Label == "Cyclops");
        var malformedIdentity = original with
        {
            MetavariantOptions = original.MetavariantOptions.Select(row => row.Label == "Cyclops"
                ? row with { MetatypeIdentity = null } : row).ToArray()
        };
        Require(CharacterCreationMetatypeSelectionRules.Resolve(malformedIdentity, cyclops.OptionId, null) is null
            && CharacterCreationMetatypeSelectionRules.Resolve(malformedIdentity, cyclops.OptionId, cyclops.MetatypeIdentity) is null,
            "A child without its structured pair masqueraded as a base choice.");
        var disabledChild = original with
        {
            MetavariantOptions = original.MetavariantOptions.Select(row => row.Label == "Cyclops"
                ? row with { IsEnabled = false, Blockers = [CharacterCreationMetatypeCatalogBlockers.MetavariantUnsupported] } : row).ToArray()
        };
        Require(CharacterCreationMetatypeSelectionRules.Resolve(disabledChild, cyclops.OptionId, cyclops.MetatypeIdentity) is null,
            "An explicitly disabled child was resolved by its valid pair.");
        var missing = new XDocument(stock); Child(missing).Remove();
        Require(Project(missing).MetavariantOptions!.All(row => row.Label != "Cyclops"), "Missing source child was synthesized.");
        var duplicate = new XDocument(stock); var child = Child(duplicate); child.Parent!.Add(new XElement(child));
        Require(!Project(duplicate).IsAuthoritative, "Duplicate child locator was admitted.");
        var disabled = Project(stock, catalog with { SourceContext = catalog.SourceContext with
            { EnabledSourcebooks = catalog.SourceContext.EnabledSourcebooks.Where(book => book != "RF").ToArray() } });
        Require(disabled.MetavariantOptions!.Single(row => row.Label == "Cyclops") is { IsEnabled: false }
            && disabled.MetavariantOptions.Single(row => row.Label == "Cyclops").Blockers.Contains(CharacterCreationMetatypeCatalogBlockers.SourceDisabled),
            "Source-disabled Cyclops was enabled.");
        var changed = new XDocument(stock); Child(changed).Element("karma")!.Value = "101";
        Require(Project(changed).MetavariantOptions!.Single(row => row.Label == "Cyclops").KarmaCost
            == 101 * catalog.SourceContext.MetatypeKarmaMultiplier, "Changed child Karma was replaced by a cached or parent value.");
        var malformed = new XDocument(stock); Child(malformed).Element("strmax")!.Value = "0";
        Require(!Project(malformed).MetavariantOptions!.Single(row => row.Label == "Cyclops").IsEnabled,
            "Invalid variant range was admitted.");
    }

}
