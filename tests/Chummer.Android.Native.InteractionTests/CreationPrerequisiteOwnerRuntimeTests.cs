using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunPriorityChoiceGuidanceAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, creationPrerequisite: true);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            var seed = PreparePrerequisiteOwnerFixture(runtime, CharacterCreationBuildMethods.Priority);
            CloneFinalizationRecordFixture(runtime, ContactsOwnerA, seed);
            CloneFinalizationRecordFixture(runtime, ContactsOwnerB, seed);
            await HydrateFinalizationOwnerAsync(runtime, owners, seed);
            var loaded = await runtime.Coordinator.LoadCreationPrerequisiteAsync();
            var state = loaded.Value ?? throw new InvalidOperationException("SETUP: prerequisite choices missing.");
            var draft = new CreationPrerequisitePhoneDraft();
            Require(draft.Bind(state, runtime.Coordinator.State)
                && draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Heritage, "A"),
                "SETUP: heritage rank missing.");
            const string talentCategory = CharacterCreationPriorityCategoryIds.Talent;
            Require(draft.TrySelect(state, runtime.Coordinator.State, talentCategory, "E")
                && draft.SelectedTalent(state, runtime.Coordinator.State) is { } mundane
                && mundane.Value.Equals(CharacterCreationMagicResonanceKinds.Mundane, StringComparison.OrdinalIgnoreCase),
                "Selecting the sole Mundane rank must complete Talent without a second tap.");
            var rankE = draft.SelectedOption(state, runtime.Coordinator.State, talentCategory)!;
            var original = draft.SelectedTalent(state, runtime.Coordinator.State)!;
            Require(CreationPrerequisitePhoneDraft.SoleMundane(rankE with
                    { TalentOptions = [original, original with { SelectionId = "other", Value = "Other" }] }) is null
                && CreationPrerequisitePhoneDraft.SoleMundane(rankE with
                    { TalentOptions = [original with { IsEnabled = false }] }) is null,
                "Alternative or blocked choices must not be silently selected.");
            Require(draft.TrySelect(state, runtime.Coordinator.State, talentCategory, "C")
                && draft.SelectedTalent(state, runtime.Coordinator.State) is null
                && draft.TryClearSelection(state, runtime.Coordinator.State, talentCategory),
                "Changing rank carried over an automatic choice.");
            var options = draft.HeritageOptions(state, runtime.Coordinator.State);
            Require(options.Any(option => option.IsEnabled && option.MetatypeName == "Elf")
                && options.Any(option => !option.IsEnabled && option.Blockers.Contains(
                    CharacterCreationPrerequisiteBlockers.HeritageSelectionUnsupported)),
                "SETUP: both supported and unsupported Core choices are required.");
            var cyclops = options.Single(option => option.IsEnabled && option.Blockers.Count == 0
                && option.MetatypeName == "Troll" && option.MetavariantName == "Cyclops");
            var before = PrerequisiteColdRows(runtime);
            var previousCulture = System.Globalization.CultureInfo.CurrentUICulture;
            var navigation = new NavigationPage(new ContentPage { Title = "Heritage origin" });
            var window = new Window(navigation);
            string Token(string value) => new(value.Trim().ToLowerInvariant()
                .Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray());
            string GroupId(string name) => "creation-prerequisite-heritage-option-metatype-" + Token(name);
            string LeafId(string id) => "creation-prerequisite-heritage-option-" + Token(id);
            const string aiNoteId = "creation-prerequisite-heritage-ai-unavailable-note";
            const string aiNoteKey = "Priority.Heritage.AiUnavailableNote";
            const string elfNoteId = "creation-prerequisite-heritage-elf-variants-unavailable-note";
            const string elfNoteKey = "Priority.Heritage.ElfVariantsUnavailableNote";
            void AssertAiNote(Page page, string? expected, string checkpoint)
            {
                var notes = MinimalVisible(page).Where(view => view.AutomationId == aiNoteId).ToArray();
                Label? label = notes.Length == 1 ? notes[0] as Label : null;
                Require(expected is null ? notes.Length == 0
                        : label is not null && label.Text == expected,
                    "A.I. guidance must be one localized secondary label only on the relevant family chooser. "
                    + $"checkpoint={checkpoint}; locale={System.Globalization.CultureInfo.CurrentUICulture.Name}; "
                    + $"rank={draft.SelectedOption(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Heritage)?.Rank ?? "none"}; "
                    + $"noteExpected={expected is not null}; noteCount={notes.Length}; labelCount={notes.OfType<Label>().Count()}; "
                    + $"textMatches={label is not null && label.Text == expected}; "
                    + $"creationResourceMatches={expected is not null && CreationFlowStrings.Get(aiNoteKey, string.Empty) == expected}; "
                    + $"wizardResourcePresent={WizardStrings.Get(aiNoteKey, string.Empty).Length > 0}; "
                    + $"neutralTextMatches={label is not null && label.Text == CreationFlowStrings.Get(aiNoteKey, string.Empty, System.Globalization.CultureInfo.InvariantCulture)}.");
            }
            void AssertElfNote(Page page, string? expected)
            {
                var notes = MinimalVisible(page).Where(view => view.AutomationId == elfNoteId).ToArray();
                Require(expected is null ? notes.Length == 0
                        : notes.Length == 1 && notes[0] is Label label && label.Text == expected,
                    "Elf guidance must be one localized label confined to the unavailable-variant Elf family.");
            }
            Button FindButton(Page page, string id) => MinimalVisible(page).OfType<Button>()
                .Single(button => button.AutomationId == id);
            Task Click(Button button) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
            Task Appear(NativePageBase page) => JoinIssuedPageAsync(ui.BeginAsyncVoid(
                () => IssuedPageLifecycle(page, "OnAppearing")));
            void Depart(NativePageBase page) => IssuedPageLifecycle(page, "OnDisappearing");
            string? Selection() => draft.SelectedHeritage(state, runtime.Coordinator.State)?.SelectionId;

            async Task<CreationPriorityDetailPage> OpenGroup(CreationPriorityDetailPage page, string metatype)
            {
                string? selection = Selection();
                var stack = navigation.Navigation.NavigationStack.ToArray();
                await Click(FindButton(page, GroupId(metatype)));
                Require(navigation.Navigation.NavigationStack.SequenceEqual(stack)
                    && page.Title == MagicCatalogStrings.MetatypeName(metatype)
                    && MinimalVisible(page).Any(view => view.AutomationId == "creation-prerequisite-heritage-metatypes"),
                    "Metatype tap did not directly open its choices on the current native page.");
                Require(Selection() == selection, "Parent navigation committed a metatype selection.");
                return page;
            }
            void Back(CreationPriorityDetailPage leaf, CreationPriorityDetailPage parent)
            {
                string? selection = Selection();
                ((IButtonController)FindButton(leaf, "creation-prerequisite-heritage-metatypes")).SendClicked();
                Require(ReferenceEquals(navigation.Navigation.NavigationStack.Last(), parent) && Selection() == selection,
                    "Returning to the families changed the draft or left the compact detail page.");
            }
            async Task AssertGroups(CreationPriorityDetailPage page,
                IReadOnlyList<CharacterCreationPriorityHeritageOptionProjection> projected)
            {
                AssertElfNote(page, null);
                foreach (var group in projected.GroupBy(option => option.MetatypeName, StringComparer.Ordinal))
                {
                    var parent = MinimalVisible(page).OfType<Button>()
                        .SingleOrDefault(button => button.AutomationId == GroupId(group.Key));
                    bool legal = group.Any(option => option.IsEnabled && option.Blockers.Count == 0);
                    Require(legal ? parent is { IsEnabled: true } : parent is null,
                        "Parent availability differs from Core's legal leaves: " + group.Key);
                    Require(group.All(option => !MinimalVisible(page).Any(view => view.AutomationId == LeafId(option.SelectionId))),
                        "Metatype list still exposes flat heritage leaves.");
                    if (!legal) continue;
                    var leaf = await OpenGroup(page, group.Key);
                    AssertAiNote(leaf, null, "group-leaf");
                    if (group.Key != "Elf") AssertElfNote(leaf, null);
                    MinimalRequireNoMachineValues(leaf);
                    foreach (var option in projected)
                    {
                        var row = MinimalVisible(leaf).OfType<Button>()
                            .SingleOrDefault(button => button.AutomationId == LeafId(option.SelectionId));
                        bool allowed = option.MetatypeName == group.Key && option.IsEnabled && option.Blockers.Count == 0;
                        Require(allowed ? row is { IsEnabled: true } : row is null,
                            "Native leaves differ from the exact Core metatype/rank projection.");
                        if (!option.IsEnabled || option.Blockers.Count != 0)
                            Require(!draft.TrySelectHeritage(state, runtime.Coordinator.State, option.SelectionId),
                                "A hidden rejected Heritage choice bypassed Core admission.");
                    }
                    Back(leaf, page);
                    AssertElfNote(page, null);
                    var stack = navigation.Navigation.NavigationStack.ToArray();
                    string? selection = Selection();
                    await Click(parent!);
                    Require(navigation.Navigation.NavigationStack.SequenceEqual(stack) && Selection() == selection
                        && !MinimalVisible(page).Any(view => view.AutomationId == "creation-prerequisite-heritage-metatypes"),
                        "An obsolete family callback reopened choices after returning to the family list.");
                }
            }
            async Task CheckAiGuidance(string locale, string rank, string? expected)
            {
                Require(draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Heritage, rank),
                    "SETUP: Heritage rank unavailable for A.I. guidance: " + rank);
                var projected = draft.HeritageOptions(state, runtime.Coordinator.State);
                var ai = projected.Where(option => option.MetatypeName == "A.I.").ToArray();
                Require(expected is null ? ai.Length == 0
                        : ai.Any(option => option.Kind == CharacterCreationPriorityChildKinds.Metatype
                            && option.MetavariantSourceId is null && option.MetavariantName is null)
                          && ai.All(option => !option.IsEnabled || option.Blockers.Count != 0),
                    "SETUP: Core must list unsupported base A.I. at A/B/C only: " + rank);
                var assignments = draft.Assignments(state, runtime.Coordinator.State);
                string? selection = Selection();
                var page = new CreationPriorityDetailPage(runtime.Coordinator, draft, state,
                    CharacterCreationPriorityCategoryIds.Heritage);
                await navigation.PushAsync(page, animated: false);
                await Appear(page);
                bool currentPage = ReferenceEquals(navigation.Navigation.NavigationStack.LastOrDefault(), page);
                bool currentWorkspace = runtime.Coordinator.IsCreationPrerequisiteStateCurrent(state);
                bool matchingDraft = draft.Matches(state, runtime.Coordinator.State);
                bool matchingRank = draft.SelectedOption(state, runtime.Coordinator.State,
                    CharacterCreationPriorityCategoryIds.Heritage)?.Rank == rank;
                bool matchingCulture = System.Globalization.CultureInfo.CurrentUICulture.Name == locale;
                Require(currentPage && currentWorkspace && matchingDraft && matchingRank && matchingCulture,
                    $"SETUP: A.I. guidance render context; locale={locale}; rank={rank}; "
                    + $"currentPage={currentPage}; currentWorkspace={currentWorkspace}; matchingDraft={matchingDraft}; "
                    + $"matchingRank={matchingRank}; matchingCulture={matchingCulture}.");
                AssertAiNote(page, expected, "family-appearance");
                AssertElfNote(page, null);
                Require(!MinimalVisible(page).Any(view => view.AutomationId == GroupId("A.I.")
                        || view.AutomationId == "creation-prerequisite-detail-blockers"
                        || ai.Any(option => view.AutomationId == LeafId(option.SelectionId))),
                    "A.I. guidance exposed an unavailable choice or added a blocker.");
                foreach (var option in ai)
                    Require(!draft.TrySelectHeritage(state, runtime.Coordinator.State, option.SelectionId),
                        "A.I. guidance bypassed exact Core admission.");
                const string blockedAskId = "creation-heritage-blocked-families-rook";
                const string blockedAnswerId = "creation-heritage-blocked-families-answer";
                Require(!MinimalVisible(page).Any(view => view.AutomationId == blockedAnswerId),
                    "Blocked-only family explanations must be opt-in.");
                if (ai.Length > 0)
                {
                    // Rook toggles the disclosure synchronously, like the Back control.
                    var askBlocked = FindButton(page, blockedAskId);
                    ((IButtonController)askBlocked).SendClicked();
                    var answer = MinimalVisible(page).OfType<VerticalStackLayout>()
                        .Single(view => view.AutomationId == blockedAnswerId);
                    Require(answer.Children.All(view => view is Label)
                        && answer.Children.OfType<Label>().Any(label =>
                            label.Text?.Contains(MagicCatalogStrings.MetatypeName("A.I.")) == true)
                        && !MinimalVisibleText(answer).Contains("creation-prerequisite-", StringComparison.Ordinal)
                        && !MinimalVisible(page).Any(view => view.AutomationId == GroupId("A.I.")
                            || ai.Any(option => view.AutomationId == LeafId(option.SelectionId)))
                        && Selection() == selection,
                        "Blocked-only families need read-only explanations without selectable rows or mutation.");
                    ((IButtonController)askBlocked).SendClicked();
                    Require(!MinimalVisible(page).Any(view => view.AutomationId == blockedAnswerId),
                        "Blocked-family explanation did not close.");
                    MinimalRender(page);
                    ((IButtonController)askBlocked).SendClicked();
                    Require(!MinimalVisible(page).Any(view => view.AutomationId == blockedAnswerId),
                        "An obsolete blocked-family callback displayed old facts.");
                }
                MinimalRender(page);
                AssertAiNote(page, expected, "family-refresh");
                AssertElfNote(page, null);
                await OpenGroup(page, projected.First(option => option.IsEnabled && option.Blockers.Count == 0).MetatypeName);
                AssertAiNote(page, null, "guidance-leaf");
                Back(page, page);
                AssertAiNote(page, expected, "family-return");
                AssertElfNote(page, null);
                var currentAssignments = draft.Assignments(state, runtime.Coordinator.State);
                Require(Selection() == selection && currentAssignments.Count == assignments.Count
                    && assignments.All(pair => currentAssignments.TryGetValue(pair.Key, out string? value) && value == pair.Value),
                    "Showing A.I. guidance changed the Heritage selection or assigned ranks.");
                Depart(page);
                await navigation.PopAsync(animated: false);
            }
            async Task CheckElfGuidance(string expected)
            {
                Require(draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Heritage, "D"),
                    "SETUP: Heritage D unavailable for Elf guidance.");
                var projected = draft.HeritageOptions(state, runtime.Coordinator.State);
                var elf = projected.Single(option => option.MetatypeName == "Elf"
                    && option.Kind == CharacterCreationPriorityChildKinds.Metatype
                    && option.MetavariantSourceId is null && option.MetavariantName is null
                    && option.IsEnabled && option.Blockers.Count == 0);
                var variants = projected.Where(option => option.MetatypeName == "Elf"
                    && option.Kind == CharacterCreationPriorityChildKinds.Metavariant).ToArray();
                Require(variants.Length > 0 && variants.All(option => !option.IsEnabled || option.Blockers.Count != 0),
                    "SETUP: real Core Heritage D must include blocked Elf variants and no usable variant.");
                var assignments = draft.Assignments(state, runtime.Coordinator.State);
                string? selection = Selection();
                var page = new CreationPriorityDetailPage(runtime.Coordinator, draft, state,
                    CharacterCreationPriorityCategoryIds.Heritage);
                await navigation.PushAsync(page, animated: false);
                await Appear(page);
                AssertElfNote(page, null);
                await OpenGroup(page, "Human");
                AssertElfNote(page, null);
                Back(page, page);
                await OpenGroup(page, elf.MetatypeName);
                AssertElfNote(page, expected);
                const string askId = "creation-heritage-ask-rook";
                const string answerId = "creation-heritage-rook-answer";
                var ask = FindButton(page, askId);
                Require(!MinimalVisible(page).Any(view => view.AutomationId == answerId),
                    "Heritage help should be opt-in.");
                ((IButtonController)ask).SendClicked();
                var explanation = MinimalVisible(page).OfType<VerticalStackLayout>()
                    .Single(view => view.AutomationId == answerId);
                var lines = explanation.Children.OfType<Label>().Select(label => label.Text ?? string.Empty).ToArray();
                Require(lines.Length == variants.Length + 2 && lines[0].Contains("D")
                    && lines.Any(line => line.Contains(elf.SpecialAttributePoints.ToString())
                        && line.Contains(elf.KarmaCost.ToString())),
                    "Rook needs the actual draft rank, standard Elf cost and all variants.");
                foreach (var variant in variants)
                    Require(lines.Any(line => line.Contains(variant.MetavariantName!)
                        && !line.Contains(variant.SelectionId, StringComparison.Ordinal)),
                        "Missing or unredacted Rook variant explanation.");
                ((IButtonController)ask).SendClicked();
                Require(!MinimalVisible(page).Any(view => view.AutomationId == answerId),
                    "Rook disclosure did not close.");
                MinimalRender(page);
                ((IButtonController)ask).SendClicked();
                Require(!MinimalVisible(page).Any(view => view.AutomationId == answerId),
                    "A stale Rook callback displayed an earlier draft.");
                AssertElfNote(page, expected);
                MinimalRequireNoMachineValues(page);
                foreach (var variant in variants)
                    Require(!MinimalVisible(page).Any(view => view.AutomationId == LeafId(variant.SelectionId))
                        && !draft.TrySelectHeritage(state, runtime.Coordinator.State, variant.SelectionId),
                        "Elf guidance exposed a blocked variant or bypassed exact Core admission.");
                Require(FindButton(page, LeafId(elf.SelectionId)).IsEnabled,
                    "Elf guidance disabled the standard Core Elf choice.");
                Back(page, page);
                AssertElfNote(page, null);
                var currentAssignments = draft.Assignments(state, runtime.Coordinator.State);
                Require(Selection() == selection && currentAssignments.Count == assignments.Count
                    && assignments.All(pair => currentAssignments.TryGetValue(pair.Key, out string? value) && value == pair.Value),
                    "Elf guidance changed the Heritage selection or assigned ranks.");
                await OpenGroup(page, elf.MetatypeName);
                await Click(FindButton(page, LeafId(elf.SelectionId)));
                Require(navigation.Navigation.NavigationStack.Count == 1 && Selection() == elf.SelectionId,
                    "Elf guidance broke exact standard Elf selection or return to the overview.");
                Depart(page);
            }
            try
            {
                foreach (var (locale, aiNote, elfNote) in new[]
                {
                    ("en-GB", "Data Trails lists A.I. at Heritage A, B and C. This wizard cannot create A.I. characters yet.",
                        "Standard Elf is available. The listed Elf variants are unavailable in this draft."),
                    ("de-AT", "Data Trails führt A.I. unter Herkunft A, B und C auf. Dieser Assistent kann noch keine A.I.-Charaktere erstellen.",
                        "Standardelf ist verfügbar. Die aufgeführten Elfenvarianten sind in diesem Entwurf nicht verfügbar."),
                    ("es-MX", "Data Trails incluye A.I. en Herencia A, B y C. Este asistente aún no permite crear personajes A.I.",
                        "El elfo estándar está disponible. Las variantes de elfo indicadas no están disponibles en este borrador.")
                })
                {
                    System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(locale);
                    Require(CreationFlowStrings.Get(aiNoteKey, "missing") == aiNote,
                        "Missing explicit localized A.I. guidance: " + locale);
                    Require(CreationFlowStrings.Get(elfNoteKey, "missing") == elfNote,
                        "Missing explicit localized Elf guidance: " + locale);
                    foreach (string rank in new[] { "A", "B", "C", "D", "E" })
                        await CheckAiGuidance(locale, rank, rank is "A" or "B" or "C" ? aiNote : null);
                    await CheckElfGuidance(elfNote);
                    var blocked = options.First(option => !option.IsEnabled && option.Blockers.Contains(
                        CharacterCreationPrerequisiteBlockers.HeritageSelectionUnsupported));
                    string noReason = CreationPriorityDetailPage.ExplainHeritageChoice(
                        blocked with { Blockers = [] }, [blocked]);
                    string unknown = CreationPriorityDetailPage.ExplainHeritageChoice(
                        blocked with { Blockers = ["private-unknown-restriction"] }, [blocked]);
                    string mixed = CreationPriorityDetailPage.ExplainHeritageChoice(blocked with
                        { Blockers = [CharacterCreationPrerequisiteBlockers.HeritageSelectionUnsupported,
                            "private-unknown-restriction"] }, [blocked]);
                    string missingReason = CreationFlowStrings.Get("Priority.Heritage.Rook.Unclear", "missing");
                    string unknownReason = CreationFlowStrings.Get("Priority.Heritage.Rook.UnknownRestriction", "missing");
                    Require(noReason.Contains(missingReason) && !noReason.Contains(unknownReason)
                        && unknown.Contains(unknownReason) && !unknown.Contains(missingReason)
                        && mixed.Contains(unknownReason)
                        && mixed.Contains(CreationFlowStrings.Get("Priority.Choice.Unsupported", "missing"))
                        && !mixed.Contains("private-unknown-restriction")
                        && !mixed.Contains(CharacterCreationPrerequisiteBlockers.HeritageSelectionUnsupported),
                        "Rook must distinguish absent, unknown and mixed restrictions without exposing codes: " + locale);
                    Require(CreationPriorityDetailPage.HasHeritageChoiceEvidence(blocked)
                        && !CreationPriorityDetailPage.HasHeritageChoiceEvidence(blocked with
                            { PriorityChildNodeDigest = "placeholder", SourceAnchorIds = [] }),
                        "Unsupported placeholders must not enable an explanation action.");
                    Require(draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Heritage, "A"),
                        "SETUP: restore Heritage A after guidance checks.");
                    var page = new CreationPriorityDetailPage(runtime.Coordinator, draft, state,
                        CharacterCreationPriorityCategoryIds.Heritage);
                    await navigation.PushAsync(page, animated: false);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await Appear(page);
                    string text = MinimalVisibleText(page);
                    string explanation = CreationFlowStrings.Get("Priority.Choice.Unsupported", "missing");
                    Require(explanation != "missing" && !text.Contains(explanation)
                        && !text.Contains("creation-prerequisite-"),
                        "Hidden Heritage choices leaked raw blockers or explanations: " + locale);
                    MinimalRequireNoMachineValues(page);
                    await AssertGroups(page, options);

                    var leaf = await OpenGroup(page, cyclops.MetatypeName);
                    Button staleLeaf = FindButton(leaf, LeafId(cyclops.SelectionId));
                    string? originalSelection = Selection();
                    MinimalRender(leaf);
                    var stack = navigation.Navigation.NavigationStack.ToArray();
                    await Click(staleLeaf);
                    Require(navigation.Navigation.NavigationStack.SequenceEqual(stack) && Selection() == originalSelection,
                        "An obsolete render selected a variant or popped the current page.");
                    await Click(FindButton(leaf, LeafId(cyclops.SelectionId)));
                    Require(navigation.Navigation.NavigationStack.Count == 1
                        && Selection() == cyclops.SelectionId,
                        "Real Troll -> Cyclops tap did not select its exact Core leaf and return to the overview.");
                    Depart(leaf);
                    await navigation.PushAsync(page, animated: false);
                    await Appear(page);
                    Back(page, page);
                    string current = WizardStrings.Get("Priority.DetailPage.CurrentSelection", "Current typed draft selection");
                    string parentDescription = SemanticProperties.GetDescription(FindButton(page, GroupId(cyclops.MetatypeName)));
                    Require(parentDescription.Contains(cyclops.MetavariantName!) && parentDescription.Contains(current),
                        "Metatype parent lost the current variant label.");
                    leaf = await OpenGroup(page, cyclops.MetatypeName);
                    Require(SemanticProperties.GetDescription(FindButton(leaf, LeafId(cyclops.SelectionId))).Contains(current),
                        "Reopened variant leaf lost the current selection indicator.");
                    Back(leaf, page);

                    var disclosure = MinimalVisible(page).Single(element =>
                        element.AutomationId == "creation-prerequisite-detail-diagnostics");
                    ((IButtonController)MinimalVisible(disclosure).OfType<Button>().Single()).SendClicked();
                    Require(options.SelectMany(option => option.Blockers).All(code => MinimalVisibleText(page).Contains(code)),
                        "Technical details must retain the exact Core blockers.");
                    foreach (string key in new[] { "Priority.Choice.Changed", "Priority.Choice.Unavailable" })
                        Require(CreationFlowStrings.Get(key, "missing") != "missing", "Missing choice guidance: " + locale + "/" + key);
                    Require(CreationFlowStrings.PrerequisiteChoiceBlocker("unknown-choice-blocker")
                            == CreationFlowStrings.Get("Priority.Choice.Unavailable", "missing"),
                        "Unknown blockers invented a rule explanation or exposed raw codes.");
                    Depart(page);
                    await navigation.PopAsync(animated: false);
                }

                foreach (string rank in new[] { "A", "B" })
                {
                    Require(draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Heritage, rank),
                        "SETUP: Heritage rank unavailable: " + rank);
                    var projected = draft.HeritageOptions(state, runtime.Coordinator.State);
                    var rankPage = new CreationPriorityDetailPage(runtime.Coordinator, draft, state,
                        CharacterCreationPriorityCategoryIds.Heritage);
                    await navigation.PushAsync(rankPage, animated: false);
                    await Appear(rankPage);
                    await AssertGroups(rankPage, projected);
                    Depart(rankPage);
                    await navigation.PopAsync(animated: false);

                    foreach (string family in new[] { "Dwarf", "Troll" })
                    {
                        var allowed = projected.Where(option => option.MetatypeName == family
                            && option.IsEnabled && option.Blockers.Count == 0).ToArray();
                        Require(allowed.Any(option => option.Kind == CharacterCreationPriorityChildKinds.Metatype)
                            && (family != "Dwarf" || allowed.Any(option => option.Kind == CharacterCreationPriorityChildKinds.Metavariant)),
                            "SETUP: Core must project the standard family and allowed Dwarf subtypes: " + family + "/" + rank);
                        foreach (var option in allowed)
                        {
                            var page = new CreationPriorityDetailPage(runtime.Coordinator, draft, state,
                                CharacterCreationPriorityCategoryIds.Heritage);
                            await navigation.PushAsync(page, animated: false);
                            await Appear(page);
                            await OpenGroup(page, family);
                            var renderedIds = MinimalVisible(page).OfType<Button>()
                                .Select(button => button.AutomationId)
                                .Where(id => id?.StartsWith("creation-prerequisite-heritage-option-", StringComparison.Ordinal) == true)
                                .ToHashSet(StringComparer.Ordinal);
                            Require(renderedIds.SetEquals(allowed.Select(item => LeafId(item.SelectionId))),
                                "A family tap omitted an allowed subtype or exposed a disabled/other-family leaf: " + family + "/" + rank);
                            Button row = FindButton(page, LeafId(option.SelectionId));
                            string description = SemanticProperties.GetDescription(row);
                            Require(row.IsEnabled && description.Contains(MagicCatalogStrings.MetatypeName(family))
                                && (option.MetavariantName is null || description.Contains(option.MetavariantName))
                                && description.Contains(WizardStrings.Format("Priority.DetailPage.Karma", "Karma {0}",
                                    option.KarmaCost.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                                && description.Contains(WizardStrings.Format("Common.SpecialAttributePoints", "Special Attribute points {0}",
                                    option.SpecialAttributePoints.ToString(System.Globalization.CultureInfo.InvariantCulture))),
                                "An enabled family/leaf lost its name or exact Core costs: " + family + "/" + rank);
                            await Click(row);
                            Require(navigation.Navigation.NavigationStack.Count == 1 && Selection() == option.SelectionId,
                                "A real family/leaf tap failed to select the exact Core ID and return to the overview: " + family + "/" + rank);
                            var stack = navigation.Navigation.NavigationStack.ToArray();
                            await Click(row);
                            Require(navigation.Navigation.NavigationStack.SequenceEqual(stack) && Selection() == option.SelectionId,
                                "A repeated leaf callback navigated again after returning to the overview.");
                            Depart(page);
                        }
                    }
                }

                // Check the actual callback guard even before a delayed departure event arrives.
                Require(draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Heritage, "A"),
                    "SETUP: rank A unavailable for navigation/rank guard.");
                var guardedPage = new CreationPriorityDetailPage(runtime.Coordinator, draft, state,
                    CharacterCreationPriorityCategoryIds.Heritage);
                await navigation.PushAsync(guardedPage, animated: false);
                await Appear(guardedPage);
                Button familyCallback = FindButton(guardedPage, GroupId("Dwarf"));
                await navigation.PushAsync(new ContentPage { Title = "Covering page" }, animated: false);
                var coveredStack = navigation.Navigation.NavigationStack.ToArray();
                string? beforeCoveredTap = Selection();
                await Click(familyCallback);
                Require(navigation.Navigation.NavigationStack.SequenceEqual(coveredStack) && Selection() == beforeCoveredTap
                    && !MinimalVisible(guardedPage).Any(view => view.AutomationId == "creation-prerequisite-heritage-metatypes"),
                    "A covered family callback changed the hidden page or navigated.");
                await navigation.PopAsync(animated: false);
                await OpenGroup(guardedPage, "Dwarf");
                var oldRankOption = draft.HeritageOptions(state, runtime.Coordinator.State).First(option =>
                    option.IsEnabled && option.Blockers.Count == 0 && option.MetatypeName == "Dwarf");
                Button rankCallback = FindButton(guardedPage, LeafId(oldRankOption.SelectionId));
                Require(draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Heritage, "B"),
                    "SETUP: rank B unavailable for stale-rank callback.");
                var rankStack = navigation.Navigation.NavigationStack.ToArray();
                string? beforeRankTap = Selection();
                await Click(rankCallback);
                Require(navigation.Navigation.NavigationStack.SequenceEqual(rankStack) && Selection() == beforeRankTap,
                    "A callback rendered for a different rank selected or navigated.");
                MinimalRender(guardedPage);
                var currentRankOption = draft.HeritageOptions(state, runtime.Coordinator.State).First(option =>
                    option.IsEnabled && option.Blockers.Count == 0 && option.MetatypeName == "Dwarf");
                Require(!draft.TrySelectHeritage(state, runtime.Coordinator.State, currentRankOption.SelectionId + "-not-projected"),
                    "The phone draft accepted an ID absent from the current Core projection.");
                await Click(FindButton(guardedPage, LeafId(currentRankOption.SelectionId)));
                Require(navigation.Navigation.NavigationStack.Count == 1 && Selection() == currentRankOption.SelectionId,
                    "A refreshed rank B Dwarf leaf failed the real tap guard.");
                Depart(guardedPage);

                // Rank C, including Dwarf, follows the real projection; no phone-specific eligibility table.
                Require(draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Heritage, "C"),
                    "SETUP: rank C unavailable.");
                var rankCPage = new CreationPriorityDetailPage(runtime.Coordinator, draft, state,
                    CharacterCreationPriorityCategoryIds.Heritage);
                await navigation.PushAsync(rankCPage, animated: false);
                await Appear(rankCPage);
                var rankCOptions = draft.HeritageOptions(state, runtime.Coordinator.State);
                await AssertGroups(rankCPage, rankCOptions);
                var legalC = rankCOptions.First(option => option.IsEnabled && option.Blockers.Count == 0);
                var currentLeaf = await OpenGroup(rankCPage, legalC.MetatypeName);
                Button staleOwnerLeaf = FindButton(currentLeaf, LeafId(legalC.SelectionId));
                var originalOverview = runtime.Coordinator.State;
                string? beforeOwnerChange = Selection();
                var currentStack = navigation.Navigation.NavigationStack.ToArray();
                owners.Set(ContactsOwnerB);
                var replacement = new FileWorkspaceStore(runtime.StateDirectory).Get(owners.Current, runtime.Id).Value!;
                await HydrateFinalizationOwnerAsync(runtime, owners, replacement);
                await Click(staleOwnerLeaf);
                Require(navigation.Navigation.NavigationStack.SequenceEqual(currentStack)
                    && draft.SelectedHeritage(state, originalOverview)?.SelectionId == beforeOwnerChange,
                    "A stale owner/revision leaf changed selection or navigated under a replacement runner.");
                // Both owners have the same runner, revisions and projection. Owner identity lives on the coordinator.
                Require(!runtime.Coordinator.IsCreationPrerequisiteStateCurrent(state),
                    "The coordinator accepted an earlier owner's prerequisite state.");
                MinimalRender(rankCPage);
                AssertAiNote(rankCPage, null, "stale-owner");
                Require(!MinimalVisible(rankCPage).Any(view => view.AutomationId == LeafId(legalC.SelectionId)),
                    "Refreshing the previous owner's screen exposed their choices.");
                var changedRevision = state.Binding with { ContentRevision = state.Binding.ContentRevision + 1 };
                Require(!draft.TrySelectHeritage(state with { Binding = changedRevision }, originalOverview, legalC.SelectionId),
                    "A projected Heritage ID bypassed the draft's current revision check.");
                Depart(rankCPage);
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentUICulture = previousCulture;
            }
            Require(PrerequisiteColdRows(runtime).All(pair => pair.Value.Digest == before[pair.Key].Digest),
                "Hierarchy navigation or local draft selection changed saved runner data.");
            ui.AssertHealthy();
            Console.WriteLine("PASS actual Core/native Heritage choices: EN/DE/ES A.I. guidance at A/B/C only, Elf D family guidance, compact family/leaf taps, Dwarf/Troll A/B, overview return, current selection, rank C, stale render/rank/owner/navigation callbacks, rejected admission, exact diagnostics, unchanged storage");
        });
    }

    public static async Task RunCreationRankCorrectionAsync(string contentRoot)
    {
        foreach (var (locale, expected) in new[] { ("en-GB", "Clear this rank"), ("de-AT", "Diesen Rang freigeben"), ("es-MX", "Quitar este rango") })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(locale);
            Require(WizardStrings.Get("Priority.CategoryPage.ClearRank", "missing", culture) == expected
                && WizardStrings.Get("Priority.CategoryPage.ClearRankHelp", "missing", culture) != "missing",
                "Rank correction must use real localized resources: " + locale);
        }
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (string method in new[] { CharacterCreationBuildMethods.Priority, CharacterCreationBuildMethods.SumToTen })
            {
                var owners = new ControlledLinkedOwner();
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, creationPrerequisite: true);
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                WorkspaceStoredDocument seed = PreparePrerequisiteOwnerFixture(runtime, method);
                CloneFinalizationRecordFixture(runtime, ContactsOwnerA, seed);
                CloneFinalizationRecordFixture(runtime, ContactsOwnerB, seed);
                owners.Set(ContactsOwnerA);
                await HydrateFinalizationOwnerAsync(runtime, owners, seed);
                var loaded = await runtime.Coordinator.LoadCreationPrerequisiteAsync();
                Require(loaded.Value is { } && runtime.Coordinator.IsCreationPrerequisiteStateCurrent(loaded.Value),
                    "SETUP: current Core prerequisite authority missing.");
                var state = loaded.Value!;
                var draft = new CreationPrerequisitePhoneDraft();
                draft.Bind(state, runtime.Coordinator.State);
                var (ranks, selections) = PrerequisiteSelections(state);
                foreach (var entry in ranks)
                    Require(draft.TrySelect(state, runtime.Coordinator.State, entry.Key, entry.Value), "SETUP: rank unavailable.");
                Require(draft.TrySelectHeritage(state, runtime.Coordinator.State, selections.HeritageSelectionId)
                    && draft.TrySelectTalent(state, runtime.Coordinator.State, selections.TalentSelectionId)
                    && draft.CanPrepare(state, runtime.Coordinator.State), "SETUP: complete draft missing.");
                var before = PrerequisiteColdRows(runtime);
                var navigation = new NavigationPage(new ContentPage());
                var window = new Window(navigation);
                CreationPriorityCategoryPage? page = null;
                try
                {
                    var reviewed = await runtime.Coordinator.PreviewCreationPrerequisiteAsync(state.Binding, ranks, selections);
                    Require(reviewed.Value is { CanConfirm: true }, "SETUP: rank review unavailable.");
                    var review = new CreationPrerequisitePreviewPage(runtime.Coordinator, reviewed.Value!, ranks, selections, method);
                    await navigation.PushAsync(review, animated: false);
                    try
                    {
                        using var reviewAlerts = new IssuedPageAlerts(review, window);
                        await reviewAlerts.PreflightAsync();
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(review, "OnAppearing")));
                        var labels = IssuedElements(review).OfType<Label>().Select(label => label.Text).ToArray();
                        var points = WizardStrings.Get("Priority.Preview.SumToTenValue", "Sum-to-Ten value");
                        Require(labels.Count(label => label == points) == (method == CharacterCreationBuildMethods.SumToTen ? 5 : 0),
                            "Only Sum-to-Ten shows a point value for each rank.");
                        Require(!labels.Any(label => label?.Contains("preview digest", StringComparison.OrdinalIgnoreCase) == true
                            || label == "Exact authoritative budget"), "The player review exposed internal validation details.");
                        Require(IssuedElements(review).OfType<Button>().Single(button =>
                            button.AutomationId == "creation-prerequisite-confirm").IsEnabled, "Valid ranks cannot be confirmed.");
                    }
                    finally
                    {
                        IssuedPageLifecycle(review, "OnDisappearing");
                        await navigation.PopAsync(animated: false);
                    }

                    foreach (string category in new[] { CharacterCreationPriorityCategoryIds.Attributes, CharacterCreationPriorityCategoryIds.Resources })
                    {
                        page = new(runtime.Coordinator, draft, state, category);
                        await navigation.PushAsync(page, animated: false);
                        using var alerts = new IssuedPageAlerts(page, window);
                        await alerts.PreflightAsync();
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                        Button? old = IssuedElements(page).OfType<Button>().SingleOrDefault(item => item.AutomationId == "creation-prerequisite-clear-rank");
                        Require(old is { IsEnabled: true }, method + ": complete assignments cannot be corrected without resetting the whole draft.");
                        typeof(CreationPriorityCategoryPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.Invoke(page, null);
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)old!).SendClicked()));
                        Require(draft.SelectedOption(state, runtime.Coordinator.State, category) is not null,
                            "A previous render cleared the current rank.");
                        Button current = IssuedElements(page).OfType<Button>().Single(item => item.AutomationId == "creation-prerequisite-clear-rank");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)current).SendClicked()));
                        Require(draft.SelectedOption(state, runtime.Coordinator.State, category) is null
                            && draft.SelectedHeritage(state, runtime.Coordinator.State)?.SelectionId == selections.HeritageSelectionId
                            && draft.SelectedTalent(state, runtime.Coordinator.State)?.SelectionId == selections.TalentSelectionId
                            && !draft.CanPrepare(state, runtime.Coordinator.State),
                            "Clearing one rank lost unrelated choices or admitted an incomplete draft.");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        if (navigation.Navigation.NavigationStack.Contains(page)) await navigation.PopAsync(animated: false);
                        page = null;
                    }
                    string attributeRank = method == CharacterCreationBuildMethods.Priority ? "D" : "B";
                    Require(draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Attributes, attributeRank)
                        && draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Resources, "B")
                        && draft.CanPrepare(state, runtime.Coordinator.State), "Corrected ranks did not restore an exact draft.");
                    Require(!draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Resources, "A"),
                        "Rank correction weakened duplicate-rank or exact-total admission.");
                    Require(!draft.TryClearSelection(state, runtime.Coordinator.State, "unknown-category")
                        && !draft.TryClearSelection(state with { SnapshotDigest = "stale" }, runtime.Coordinator.State,
                            CharacterCreationPriorityCategoryIds.Talent), "Unknown or stale categories were cleared.");
                    Require(draft.TryClearSelection(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Talent)
                        && draft.SelectedTalent(state, runtime.Coordinator.State) is null
                        && draft.SelectedHeritage(state, runtime.Coordinator.State)?.SelectionId == selections.HeritageSelectionId,
                        "Talent clearing retained its selection or erased the metatype.");
                    Require(draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Talent, ranks[CharacterCreationPriorityCategoryIds.Talent])
                        && draft.TrySelectTalent(state, runtime.Coordinator.State, selections.TalentSelectionId), "Could not restore talent.");
                    Require(draft.TryClearSelection(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Heritage)
                        && draft.SelectedHeritage(state, runtime.Coordinator.State) is null
                        && draft.SelectedTalent(state, runtime.Coordinator.State)?.SelectionId == selections.TalentSelectionId,
                        "Metatype clearing retained its selection or erased the talent.");
                    Require(draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Heritage, ranks[CharacterCreationPriorityCategoryIds.Heritage])
                        && draft.TrySelectHeritage(state, runtime.Coordinator.State, selections.HeritageSelectionId)
                        && draft.CanPrepare(state, runtime.Coordinator.State), "Could not restore an exact draft.");

                    page = new(runtime.Coordinator, draft, state, CharacterCreationPriorityCategoryIds.Talent);
                    await navigation.PushAsync(page, animated: false);
                    using var finalAlerts = new IssuedPageAlerts(page, window);
                    await finalAlerts.PreflightAsync();
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    Button retained = IssuedElements(page).OfType<Button>().Single(item => item.AutomationId == "creation-prerequisite-clear-rank");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)retained).SendClicked()));
                    Require(draft.Assignments(state, runtime.Coordinator.State).Count == 5,
                        "A callback on a departed page cleared its rank.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    retained = IssuedElements(page).OfType<Button>().Single(item => item.AutomationId == "creation-prerequisite-clear-rank");
                    var originalOverview = runtime.Coordinator.State;
                    owners.Set(ContactsOwnerB); owners.Set(ContactsOwnerA);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)retained).SendClicked()));
                    Require(draft.Assignments(state, originalOverview).Count == 5,
                        "An old-owner callback changed the local draft after A→B→A.");
                    Require(PrerequisiteColdRows(runtime).All(pair => pair.Value.Digest == before[pair.Key].Digest),
                        "Local rank correction mutated a saved owner partition.");
                    ui.AssertHealthy();
                    Console.WriteLine("PASS actual Core/native rank correction: " + method + ", retained choices, exact admission, stale render/owner, unchanged storage");
                }
                finally
                {
                    if (page is not null) IssuedPageLifecycle(page, "OnDisappearing");
                }
            }
        });
    }

    public static async Task RunCreationPrerequisiteOwnerCasesAsync(string contentRoot)
        => await RunCreationPrerequisiteCasesAsync(contentRoot, parentReadinessOnly: false);

    public static Task RunCreationPrerequisiteParentReadinessCasesAsync(string contentRoot)
        => RunCreationPrerequisiteCasesAsync(contentRoot, parentReadinessOnly: true);

    public static async Task RunCreationPrerequisiteProofCaptureCasesAsync(string contentRoot)
    {
        if (!Path.IsPathFullyQualified(contentRoot) || !Directory.Exists(Path.Combine(contentRoot, "data")))
            throw new ArgumentException("Supply the explicit canonical Core content root.", nameof(contentRoot));
        // This selector is never an optional skip. The referenced native assembly
        // must contain the real conditional page/coordinator/publisher source.
        Require(typeof(RunnerSessionCoordinator).GetMethod("RefreshApi36ProofWorkspaceAuthorityAsync",
                BindingFlags.Instance | BindingFlags.NonPublic) is not null,
            "Build the native test reference with ChummerNativeProofCaptureTests=true; proof capture was not compiled.");
        PropertyInfo debugAuthority = typeof(RunnerSessionCoordinator).GetProperty("DebugWorkspaceAuthority")
            ?? throw new InvalidOperationException("Proof capture requires the actual Debug native assembly.");
        Type publisher = typeof(RunnerSessionCoordinator).Assembly.GetType("Chummer.Android.Proof.Api36ProofStatePublisher", true)!;
        using var ui = new IssuedPageUiContext();
        bool priorOptIn = AndroidE2EAuthority.Enabled;
        // Configure before constructing any coordinator: its Changed subscriber
        // otherwise launches an unrelated fire-and-forget authority refresh.
        try
        {
            AndroidE2EAuthority.ConfigureForCurrentProcess(true);
            await ui.RunAsync(async () =>
            {
                foreach (bool missingWorkspace in new[] { false, true })
                {
                    await RunPrerequisiteProofCaptureCaseAsync(contentRoot, ui, debugAuthority, publisher, missingWorkspace);
                    ui.AssertHealthy();
                    Console.WriteLine("PASS actual native prerequisite proof capture: "
                        + (missingWorkspace ? "missing-workspace-after-real-load" : "unchanged-workspace"));
                }
                Console.WriteLine("PASS actual native prerequisite proof capture cases: 2");
            });
        }
        finally
        {
            // Each case's actual runtime is disposed/joined before changing this
            // process flag. No publisher, synthetic build identity or proof file.
            AndroidE2EAuthority.ConfigureForCurrentProcess(priorOptIn);
        }
    }

    private static async Task RunPrerequisiteProofCaptureCaseAsync(string contentRoot, IssuedPageUiContext ui,
        PropertyInfo debugAuthority, Type publisher, bool missingWorkspace)
    {
        var owners = new ControlledLinkedOwner();
        PrerequisiteCoreProbe? probe = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, creationPrerequisite: true,
            prerequisiteDecorator: actual => probe = new(actual, owners, ui));
        Require(runtime.Services.GetService(publisher) is null
            && Microsoft.Maui.IPlatformApplication.Current?.Services.GetService(publisher) is null,
            "SETUP: managed capture tests must not register or construct a proof-file publisher.");
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        WorkspaceStoredDocument seed = PreparePrerequisiteOwnerFixture(runtime);
        CloneFinalizationRecordFixture(runtime, ContactsOwnerA, seed);
        CloneFinalizationRecordFixture(runtime, ContactsOwnerB, seed);
        owners.Set(ContactsOwnerA);
        await HydrateFinalizationOwnerAsync(runtime, owners, seed);
        var before = PrerequisiteColdRows(runtime);
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        WorkspaceStoredDocument expected = store.Get(ContactsOwnerA, runtime.Id).Value!;
        var loaded = await runtime.Coordinator.LoadCreationPrerequisiteAsync();
        Require(loaded is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null }
            && runtime.Coordinator.IsCreationPrerequisiteStateCurrent(loaded.Value),
            "SETUP: real Core did not issue the initial prerequisite authority.");
        var page = new CreationPrerequisitePage(runtime.Coordinator, loaded.Value!);
        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
        var navigation = new NavigationPage(new ContentPage { Title = "Proof capture origin" });
        await navigation.PushAsync(page, animated: false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        await alerts.PreflightAsync();
        Task? pending = null;
        int renders = 0, offUiRenders = 0, afterLoadCalls = 0, injectedDeletes = 0;
        CharacterCreationPrerequisiteState? returnedState = null;
        void Observe(object? sender, ElementEventArgs args)
        {
            renders++;
            if (!ReferenceEquals(SynchronizationContext.Current, ui) || page.Dispatcher.IsDispatchRequired) offUiRenders++;
        }
        body.ChildAdded += Observe; body.ChildRemoved += Observe;
        try
        {
            int calls = probe!.Calls.Count;
            await AppearAsync();
            Require(probe.Calls.Count == calls + 1, "SETUP: initial appearance did not perform exactly one real Core Load.");
            NativeWorkspaceAuthoritySnapshot first = AssertReadyCapture();
            IssuedPageLifecycle(page, "OnDisappearing");
            probe.AfterSuccessfulAppearanceLoad = state =>
            {
                // Injection is AFTER actual owner-bound Core work succeeds; never
                // change its result, binding, revisions, digest or source authority.
                afterLoadCalls++;
                returnedState = state;
                Require(state.Binding.WorkspaceId == runtime.Id && owners.Current == ContactsOwnerA,
                    "SETUP: the post-load fixture hook targeted another owner/workspace.");
                if (!missingWorkspace) return;
                Require(Path.GetFileName(runtime.StateDirectory).StartsWith("chummer-native-reward-runtime-", StringComparison.Ordinal)
                    && Path.IsPathFullyQualified(runtime.StateDirectory), "SETUP: deletion is restricted to the owned temporary fixture.");
                var deleted = store.Delete(ContactsOwnerA, runtime.Id, expected.ContentRevision);
                Require(deleted.Success && !store.Get(ContactsOwnerA, runtime.Id).Success,
                    "SETUP: the exact temporary owner-scoped workspace was not removed.");
                injectedDeletes++;
            };
            calls = probe.Calls.Count;
            await AppearAsync();
            Require(probe.Calls.Count == calls + 1 && afterLoadCalls == 1 && returnedState is not null
                && runtime.Coordinator.IsCreationPrerequisiteStateCurrent(returnedState),
                "The second appearance did not retain a genuinely successful/current Core issuance before proof capture.");
            if (missingWorkspace)
            {
                Require(injectedDeletes == 1 && debugAuthority.GetValue(runtime.Coordinator) is null
                    && !body.IsEnabled && !IssuedElements(page).OfType<Button>().Any(),
                    "Missing workspace recapture retained its old proof snapshot or active controls.");
                var unavailable = IssuedElements(page).OfType<Border>()
                    .Single(item => item.AutomationId == "creation-prerequisite-unavailable");
                string[] blockers = ((VerticalStackLayout)unavailable.Content!).Children.OfType<Label>()
                    .Skip(1).Select(item => item.Text).ToArray();
                Require(blockers.SequenceEqual(new[] { "creation-prerequisite-proof-workspace-capture-unavailable" }),
                    "Successful Core Load followed by failed proof capture lost its exact failure class: " + JsonSerializer.Serialize(blockers));
                Require(!store.Get(ContactsOwnerA, runtime.Id).Success, "The page recreated the deliberately missing fixture workspace.");
            }
            else
            {
                Require(injectedDeletes == 0 && !ReferenceEquals(first, AssertReadyCapture()),
                    "A new appearance reused the old snapshot instead of recapturing the actual current document.");
                Require(FinalizationDocumentDigest(store.Get(ContactsOwnerA, runtime.Id).Value!) == before["account-a"].Digest,
                    "Successful read-only proof capture changed its owner workspace.");
            }
            Require(FinalizationDocumentDigest(store.Get(runtime.Id).Value!) == before["local"].Digest
                && FinalizationDocumentDigest(store.Get(ContactsOwnerB, runtime.Id).Value!) == before["account-b"].Digest,
                "Proof capture/injection changed a different owner partition.");
            Require(alerts.Titles.Count == 0 && probe.ConfirmCalls == 0 && owners.ActiveLeases == 0
                && !IssuedElements(page).OfType<ActivityIndicator>().Any(item => item.IsRunning),
                "Proof preparation alerted, confirmed, retained an owner lease or never settled.");
        }
        finally
        {
            probe!.AfterSuccessfulAppearanceLoad = null;
            try
            {
                if (pending is not null) await JoinIssuedPageAsync(pending);
                if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.RunAsync(() => Task.CompletedTask));
                Require(renders > 0 && offUiRenders == 0 && owners.ActiveLeases == 0,
                    "Proof preparation escaped the managed UI dispatcher or retained an owner lease.");
                Console.WriteLine("PREREQUISITE_PROOF_CAPTURE " + JsonSerializer.Serialize(new
                { missingWorkspace, afterLoadCalls, injectedDeletes, renders, offUiRenders, probe.ConfirmCalls,
                    alerts = alerts.Titles.ToArray(), scope = "actual conditional page/coordinator and file-backed Core; no Android attachment/file publication" }));
            }
            finally { body.ChildAdded -= Observe; body.ChildRemoved -= Observe; }
        }
        async Task AppearAsync()
        {
            pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await JoinIssuedPageAsync(pending); pending = null;
        }
        NativeWorkspaceAuthoritySnapshot AssertReadyCapture()
        {
            var snapshot = debugAuthority.GetValue(runtime.Coordinator) as NativeWorkspaceAuthoritySnapshot;
            string rawDigest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                new System.Text.UTF8Encoding(false, true).GetBytes(expected.Document.Content))).ToLowerInvariant();
            var state = (CharacterCreationPrerequisiteState?)typeof(CreationPrerequisitePage)
                .GetField("_dashboardAuthority", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
            Require(snapshot is not null && state is not null && runtime.Coordinator.IsCreationPrerequisiteStateCurrent(state)
                && body.IsEnabled && !IssuedElements(page).Any(item => item.AutomationId == "creation-prerequisite-unavailable")
                && IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "creation-prerequisite-prepare-preview"),
                "The real proof-enabled appearance did not publish a current ready dashboard and actual workspace snapshot.");
            Require(snapshot!.WorkspaceId == runtime.Id.Value && snapshot.ContentRevision == expected.ContentRevision
                && snapshot.SavedRevision == expected.SavedRevision && snapshot.PayloadSha256 == rawDigest
                && snapshot.DocumentSha256 == RunnerSessionCoordinator.ComputeDocumentAuthoritySha256(expected.Document)
                && state!.Binding.RawCharacterXmlDigest == "sha256:" + rawDigest
                && state.Binding.ContentRevision == expected.ContentRevision && state.Binding.SavedRevision == expected.SavedRevision,
                "Proof capture was not bound to the actual cold-stored raw XML, document metadata and both revisions.");
            return snapshot!;
        }
    }

    public static Task RunCreationPrerequisiteForwardCasesAsync(string contentRoot)
        => RunCreationPrerequisiteCasesAsync(contentRoot, false, forwardOnly: true);

    private static async Task RunCreationPrerequisiteCasesAsync(string contentRoot, bool parentReadinessOnly,
        bool forwardOnly = false)
    {
        if (!Path.IsPathFullyQualified(contentRoot) || !Directory.Exists(Path.Combine(contentRoot, "data")))
            throw new ArgumentException("Supply the explicit canonical Core content root.", nameof(contentRoot));
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var failures = new List<string>();
            string[] cases = ["local", "linked", "issued-b", "issued-aba", "same-owner-reload",
                "queued-confirm-b", "queued-confirm-aba", "queued-load-b", "queued-preview-b",
                "missing-service", "cancel-before-dispatch", "postcommit-cancel", "postcommit-load-fault",
                "postcommit-owner-b", "postcommit-observer", "entered-unknown",
                "page-same", "page-departure", "page-old-render", "page-queued-departure", "page-load-fault",
                "page-back-departure", "page-back-old-render", "page-back-owner-b", "page-back-owner-aba",
                "parent-return", "parent-return-fault", "parent-return-departure", "parent-return-owner-b", "parent-return-owner-aba",
                "parent-return-confirmed", "parent-return-confirmed-sum", "parent-return-confirmed-owner-aba",
                "parent-return-confirmed-heritage-troll", "parent-return-confirmed-heritage-troll-variant",
                "parent-return-confirmed-heritage-ork-c-variant",
                "parent-return-confirmed-load-fault",
                "parent-return-core-blocked", "parent-return-core-invalid", "parent-return-core-empty",
                "parent-return-core-copy", "parent-return-core-recovery", "parent-return-core-fault-recovery",
                "parent-return-core-currentness", "forward", "forward-sum", "forward-load-fault",
                "forward-owner-b", "forward-owner-aba", "forward-departure", "forward-old-render"];
            if (forwardOnly)
                cases = cases.Where(scenario => scenario.StartsWith("forward", StringComparison.Ordinal)).ToArray();
            if (parentReadinessOnly)
                cases = cases.Where(scenario => scenario.StartsWith("parent-return", StringComparison.Ordinal)).ToArray();
            foreach (string scenario in cases)
            {
                try
                {
                    await RunPrerequisiteOwnerCaseAsync(contentRoot, ui, scenario);
                    ui.AssertHealthy();
                    Console.WriteLine("PASS actual native prerequisite: " + scenario);
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    Console.WriteLine("PREREQUISITE_FAILURE " + scenario + "\n" + error);
                    // Missing setup or a live/unjoined callback cannot be used as an owner diagnosis.
                    if (error is IssuedPageUnjoinedException || error.ToString().Contains("SETUP:", StringComparison.Ordinal)) throw;
                    failures.Add(scenario + ": " + error.Message);
                }
            }
            Require(failures.Count == 0, "Native prerequisite regressions:\n" + string.Join("\n", failures));
            Console.WriteLine("PASS actual native prerequisite owner/dispatch cases: " + cases.Length);
        });
    }

    private static async Task RunPrerequisiteOwnerCaseAsync(string contentRoot, IssuedPageUiContext ui, string scenario)
    {
        var owners = new ControlledLinkedOwner();
        PrerequisiteCoreProbe? probe = null;
        AttributesCommitProbe? attributes = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, creationPrerequisite: true,
            creationAttributes: scenario.StartsWith("forward", StringComparison.Ordinal),
            productionCreationOverview: scenario is "forward" or "forward-sum" or "forward-load-fault",
            attributesDecorator: actual => attributes = new(actual),
            prerequisiteDecorator: actual =>
            {
                probe = new(actual, owners, ui);
                return scenario == "missing-service" ? null : probe;
            });
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        WorkspaceStoredDocument seed = PreparePrerequisiteOwnerFixture(runtime,
            scenario is "parent-return-confirmed-sum" or "forward-sum"
                ? CharacterCreationBuildMethods.SumToTen : CharacterCreationBuildMethods.Priority);
        CloneFinalizationRecordFixture(runtime, ContactsOwnerA, seed);
        CloneFinalizationRecordFixture(runtime, ContactsOwnerB, seed);
        if (scenario != "local") owners.Set(ContactsOwnerA);
        await HydrateFinalizationOwnerAsync(runtime, owners, seed);
        OwnerContextStamp originalOwner = owners.Capture();
        var originalDisplay = runtime.Coordinator.State;
        var before = PrerequisiteColdRows(runtime);
        var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
            .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        CreationPrerequisitePhoneConfirmResult? result = null;
        CharacterCreationPrerequisitePreview? preview = null;
        Task? liveOperation = null;
        bool observerFault = false;
        int observerFaultCalls = 0;
        EventHandler changed = (_, _) =>
        {
            // Presenter/Shell notifications are thread-neutral. NativePageBase
            // dispatches actual rendering; observe that control boundary below.
            if (observerFault && probe!.SuccessfulConfirms > 0)
            {
                Interlocked.Increment(ref observerFaultCalls);
                throw new InvalidOperationException("diagnostic postcommit observer fault");
            }
        };
        runtime.Coordinator.Changed += changed;
        try
        {
            if (scenario == "queued-load-b")
            {
                await gate.WaitAsync();
                Task<CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>> pending;
                try
                {
                    pending = runtime.Coordinator.LoadCreationPrerequisiteAsync();
                    liveOperation = pending;
                    Require(!pending.IsCompleted, "SETUP: Load did not wait at the real activation gate.");
                    await ReplaceOwnerAsync();
                }
                finally { gate.Release(); }
                var rejected = await pending;
                liveOperation = null;
                Require(rejected.Value is null && probe!.Calls.Count == 0,
                    "Queued Load recaptured a replacement owner or entered Core.");
                return;
            }

            var loaded = await runtime.Coordinator.LoadCreationPrerequisiteAsync();
            if (scenario == "missing-service")
            {
                Require(loaded.Value is null && loaded.Blockers.Contains(CharacterCreationPrerequisiteBlockers.WorkspaceUnavailable)
                    && probe!.Calls.Count == 0, "Missing bound adapter fell back to ambient Core.");
                return;
            }
            Require(loaded.Value is { } && CreationPrerequisitePhoneAuthority.IsReady(loaded.Value, runtime.Coordinator.State)
                    && runtime.Coordinator.IsCreationPrerequisiteStateCurrent(loaded.Value),
                "SETUP: actual Bootstrap/Load did not issue an actionable Priority prerequisite: " + JsonSerializer.Serialize(loaded));
            var state = loaded.Value!;
            if (scenario.StartsWith("parent-return-confirmed", StringComparison.Ordinal)
                || scenario.StartsWith("forward", StringComparison.Ordinal))
            {
                await RunPrerequisiteConfirmedParentReturnAsync(runtime, owners, ui, probe!, state, scenario, attributes);
                return;
            }
            if (scenario.StartsWith("parent-return-core-", StringComparison.Ordinal))
            {
                await RunPrerequisiteAppearanceFailureAsync(runtime, owners, ui, probe!, state, scenario);
                return;
            }
            if (scenario.StartsWith("parent-return", StringComparison.Ordinal))
            {
                await RunPrerequisiteParentReturnAsync(runtime, owners, ui, probe!, state, scenario);
                return;
            }
            var (assignments, selections) = PrerequisiteSelections(state);

            if (scenario == "queued-preview-b")
            {
                await gate.WaitAsync();
                Task<CharacterCreationFoundationResult<CharacterCreationPrerequisitePreview>> pending;
                try
                {
                    pending = runtime.Coordinator.PreviewCreationPrerequisiteAsync(state.Binding, assignments, selections);
                    liveOperation = pending;
                    Require(!pending.IsCompleted, "SETUP: Preview did not wait at the real activation gate.");
                    await ReplaceOwnerAsync();
                }
                finally { gate.Release(); }
                Require((await pending).Value is null && probe!.Calls.SequenceEqual(["load"]),
                    "Queued Preview borrowed a replacement owner.");
                liveOperation = null;
                return;
            }

            // Byte-identical cloned DTOs are not an issuance. No Core call may be made.
            int beforeForged = probe!.Calls.Count;
            Require((await runtime.Coordinator.PreviewCreationPrerequisiteAsync(state.Binding with { }, assignments, selections)).Value is null
                && probe.Calls.Count == beforeForged, "A copied binding acquired native issuance.");

            CharacterCreationFoundationResult<CharacterCreationPrerequisitePreview> reviewed;
            if (scenario is "local" or "linked")
            {
                // Copy happens before queuing; mutate the caller's dictionary/list while blocked.
                var mutableAssignments = new Dictionary<string, string>(assignments, StringComparer.Ordinal);
                var mutableSkills = new List<string>();
                var mutableGroups = new List<string>();
                var mutableSelections = selections with
                    { TalentActiveSkillSelectionIds = mutableSkills, TalentSkillGroupSelectionIds = mutableGroups };
                await gate.WaitAsync();
                Task<CharacterCreationFoundationResult<CharacterCreationPrerequisitePreview>> pending;
                try
                {
                    pending = runtime.Coordinator.PreviewCreationPrerequisiteAsync(state.Binding, mutableAssignments, mutableSelections);
                    liveOperation = pending;
                    Require(!pending.IsCompleted, "SETUP: copied input Preview never queued.");
                    mutableAssignments.Clear(); mutableSkills.Add("not-a-core-choice"); mutableGroups.Add("not-a-core-group");
                }
                finally { gate.Release(); }
                reviewed = await pending;
                liveOperation = null;
            }
            else reviewed = await runtime.Coordinator.PreviewCreationPrerequisiteAsync(state.Binding, assignments, selections);
            Require(reviewed.Value is { CanConfirm: true, Blockers.Count: 0 },
                "SETUP: actual Core Preview was not confirmable: " + JsonSerializer.Serialize(reviewed));
            preview = reviewed.Value!;
            beforeForged = probe.Calls.Count;
            Require((await runtime.Coordinator.ConfirmCreationPrerequisiteAsync(preview with { }, assignments, selections)).Receipt is null
                && probe.Calls.Count == beforeForged, "A copied preview acquired native confirmation authority.");
            Require(PrerequisiteColdRows(runtime).All(pair => pair.Value.Digest == before[pair.Key].Digest),
                "Load/Preview changed a cold owner partition.");

            if (scenario.StartsWith("page-", StringComparison.Ordinal))
            {
                result = await RunPrerequisitePageAsync(runtime, owners, ui, probe, preview, assignments, selections, scenario);
            }
            else
            {
                if (scenario is "issued-b" or "issued-aba" or "same-owner-reload") await ReplaceOwnerAsync();
                using var cancellation = new CancellationTokenSource();
                if (scenario == "postcommit-cancel") probe.AfterCommit = cancellation.Cancel;
                if (scenario == "postcommit-owner-b") probe.AfterCommit = () => owners.Set(ContactsOwnerB);
                if (scenario == "postcommit-load-fault") probe.FailPostCommitLoad = true;
                if (scenario == "postcommit-observer") observerFault = true;
                if (scenario == "entered-unknown") probe.AfterCommit = () => throw new InvalidOperationException("diagnostic lost Core return");

                bool queued = scenario.StartsWith("queued-confirm", StringComparison.Ordinal) || scenario == "cancel-before-dispatch";
                if (queued) await gate.WaitAsync();
                Task<CreationPrerequisitePhoneConfirmResult> pending;
                try
                {
                    pending = runtime.Coordinator.ConfirmCreationPrerequisiteAsync(preview, assignments, selections, cancellation.Token);
                    liveOperation = pending;
                    if (queued)
                    {
                        Require(!pending.IsCompleted, "SETUP: Confirm did not wait at the real activation gate.");
                        if (scenario == "cancel-before-dispatch") cancellation.Cancel();
                        else await ReplaceOwnerAsync();
                    }
                }
                finally { if (queued) gate.Release(); }
                try { result = await pending; }
                catch (OperationCanceledException) when (scenario == "cancel-before-dispatch") { }
                liveOperation = null;
                if (scenario is "cancel-before-dispatch" or "postcommit-cancel")
                    Require(cancellation.IsCancellationRequested, "The intended cancellation was never issued.");
            }

            Require(probe.PostCommitLoadFaultCalls == (scenario is "postcommit-load-fault" or "page-load-fault" ? 1 : 0),
                "The intended postcommit Load fault was not reached exactly once, or another case injected it.");
            Require(probe.AfterCommitCalls == (scenario is "postcommit-cancel" or "postcommit-owner-b" or "entered-unknown" ? 1 : 0),
                "The intended after-commit callback was not reached exactly once, or another case invoked it.");
            Require(scenario == "postcommit-observer" ? observerFaultCalls > 0 : observerFaultCalls == 0,
                "The intended observer fault was never reached, or another case injected it.");
            if (scenario == "postcommit-owner-b")
                Require(owners.Current == ContactsOwnerB, "The actual postcommit owner transition was not reached.");

            bool shouldCommit = scenario is "local" or "linked" or "postcommit-cancel" or "postcommit-load-fault"
                or "postcommit-owner-b" or "postcommit-observer" or "entered-unknown" or "page-same" or "page-load-fault"
                || scenario.StartsWith("page-back-", StringComparison.Ordinal);
            var after = PrerequisiteColdRows(runtime);
            string ownKey = scenario == "local" ? "local" : "account-a";
            Require(after.All(pair => pair.Key == ownKey && shouldCommit
                ? pair.Value.Content == before[pair.Key].Content + 1 && pair.Value.Saved == pair.Value.Content
                  && pair.Value.RawXml == before[pair.Key].RawXml && pair.Value.Draft is not null
                : pair.Value.Digest == before[pair.Key].Digest), "Unexpected cold partition/document/revision change.");
            Require(probe.SuccessfulConfirms == (shouldCommit ? 1 : 0), "Unexpected actual Core successful Confirm count.");
            if (shouldCommit && scenario != "entered-unknown")
                Require(result?.Receipt is { } receipt && receipt.ContentRevision == after[ownKey].Content
                    && receipt.SavedRevision == after[ownKey].Saved && receipt.DraftDigest == after[ownKey].Draft!.DraftDigest,
                    "A genuine committed receipt was lost or no longer matches its cold atomic draft.");
            else Require(result?.Receipt is null, "Rejected/unknown operation exposed a receipt it did not receive.");

            if (scenario is "local" or "linked" or "page-same")
                Require(result?.RefreshedState is { } refreshed
                    && runtime.Coordinator.IsCreationPrerequisiteReceiptCurrent(result.Receipt!, refreshed),
                    "Successful same-owner confirmation did not return a joined current receipt/state.");
            if (scenario.StartsWith("postcommit-", StringComparison.Ordinal) || scenario == "page-load-fault")
                Require(result is { RefreshedState: null } && result.Blockers.Contains(RunnerSessionCoordinator.PrerequisitePostCommitRefreshRequired),
                    "Failed postcommit refresh was described as current/reloaded.");
            if (scenario == "postcommit-owner-b")
                Require(!runtime.Coordinator.CanDisplayCreationPrerequisiteReceipt(result!.Receipt!),
                    "Original A receipt is visible under replacement B.");
            if (scenario == "entered-unknown")
                Require(result?.Blockers.Contains(RunnerSessionCoordinator.PrerequisiteOutcomeUnknown) == true,
                    "Entered exception was silently treated as a safe retry or successful confirmation.");
            if (scenario == "cancel-before-dispatch")
                Require(runtime.Coordinator.IsCreationPrerequisitePreviewCurrent(preview) && probe.ConfirmCalls == 0,
                    "Proven predispatch cancellation consumed the preview or entered Core.");

            if (probe.ConfirmCalls > 0)
            {
                int confirmIndex = probe.Calls.IndexOf("confirm");
                Require(confirmIndex > 0 && probe.Calls[confirmIndex - 1] == (scenario.StartsWith("page-", StringComparison.Ordinal) ? "load" : "preview")
                    && probe.Calls.Take(confirmIndex).Count(call => call == "load") == (scenario.StartsWith("page-", StringComparison.Ordinal) ? 2 : 1),
                    "Confirm added a redundant pre-evaluation Core Load.");
                int calls = probe.ConfirmCalls;
                observerFault = false;
                var duplicate = await runtime.Coordinator.ConfirmCreationPrerequisiteAsync(preview, assignments, selections);
                Require(duplicate.Receipt is null && probe.ConfirmCalls == calls
                    && PrerequisiteColdRows(runtime).All(pair => pair.Value.Digest == after[pair.Key].Digest),
                    "Consumed preview replayed Core or changed a cold row.");
            }
        }
        finally
        {
            observerFault = false;
            runtime.Coordinator.Changed -= changed;
            if (liveOperation is not null)
            {
                try { await JoinIssuedPageAsync(liveOperation); }
                catch (IssuedPageUnjoinedException) { throw; }
                catch (Exception error) when (error is not OutOfMemoryException)
                { Console.WriteLine("PREREQUISITE_JOINED_EXCEPTION " + error); }
            }
            Require(owners.ActiveLeases == 0, "Prerequisite leaked a real Core owner lease.");
            var after = PrerequisiteColdRows(runtime);
            Console.WriteLine("PREREQUISITE_OWNER_OBSERVATION " + JsonSerializer.Serialize(new
            {
                scenario, originalOwner, liveOwner = owners.Capture(), displayOwner = runtime.Coordinator.State.DisplayOwnerContext,
                calls = probe!.Calls, probe.SuccessfulConfirms, probe.UiTicks, outcome = result?.Outcome,
                probe.PostCommitLoadFaultCalls, probe.AfterCommitCalls, observerFaultCalls,
                receipt = result?.Receipt, refreshed = result?.RefreshedState is not null, blockers = result?.Blockers,
                before = before.ToDictionary(pair => pair.Key, pair => new { pair.Value.Content, pair.Value.Saved, pair.Value.Digest }),
                after = after.ToDictionary(pair => pair.Key, pair => new { pair.Value.Content, pair.Value.Saved, pair.Value.Digest })
            }));
            if (scenario is "queued-load-b" or "queued-preview-b" or "missing-service"
                || scenario.StartsWith("parent-return", StringComparison.Ordinal)
                   && !scenario.StartsWith("parent-return-confirmed", StringComparison.Ordinal))
                Require(after.All(pair => pair.Value.Digest == before[pair.Key].Digest), "Rejected read changed a cold partition.");
            if (scenario.StartsWith("parent-return-confirmed", StringComparison.Ordinal)
                || scenario.StartsWith("forward", StringComparison.Ordinal))
            {
                int expectedSaves = scenario is "forward" or "forward-sum" or "forward-load-fault" ? 2 : 1;
                Require(after["account-a"].Content == before["account-a"].Content + expectedSaves
                    && after["account-a"].Saved == after["account-a"].Content
                    && after["account-a"].Draft is not null
                    && (attributes?.ConfirmCalls ?? 0) == expectedSaves - 1
                    && after.Where(pair => pair.Key != "account-a").All(pair => pair.Value.Digest == before[pair.Key].Digest),
                    "Confirmed return did not preserve the prerequisite save, expected Attribute autosave, and untouched other partitions.");
            }
        }

        async Task ReplaceOwnerAsync()
        {
            if (scenario != "same-owner-reload") owners.Set(ContactsOwnerB);
            if (scenario.EndsWith("aba", StringComparison.Ordinal)) owners.Set(ContactsOwnerA);
            await HydrateFinalizationOwnerAsync(runtime, owners, seed);
            Require(!ReferenceEquals(originalDisplay.Profile, runtime.Coordinator.State.Profile)
                    && (scenario == "same-owner-reload" || owners.Capture() != originalOwner),
                "SETUP: same-ID replacement/owner epoch never changed.");
            Require(runtime.Coordinator.LoadCreationPrerequisite().Value is null,
                "Cache-only read reattached old authority to a replacement display.");
            if (scenario is "issued-b" or "issued-aba" or "same-owner-reload")
            {
                var replacement = await runtime.Coordinator.LoadCreationPrerequisiteAsync();
                Require(replacement.Value is { } && runtime.Coordinator.IsCreationPrerequisiteStateCurrent(replacement.Value),
                    "SETUP: same-ID replacement did not issue its own fresh authority.");
                Require(preview is not null && !runtime.Coordinator.IsCreationPrerequisitePreviewCurrent(preview),
                    "A replacement's same-digest cache reattached the original preview.");
            }
        }
    }

    private static WorkspaceStoredDocument PreparePrerequisiteOwnerFixture(NativeRewardRuntime runtime,
        string buildMethod = CharacterCreationBuildMethods.Priority)
    {
        Require(CharacterCreationBootstrapProfiles.TryResolveCanonicalSettingsProfileId(buildMethod, out string profile),
            "SETUP: canonical creation profile missing.");
        var created = runtime.Services.GetRequiredService<ICharacterCreationBootstrapService>().Create(new(
            CharacterCreationBootstrapSchemas.RequestV1, CharacterCreationBootstrapStages.AwaitingFoundationSelection,
            "sr5", "Prerequisite owner fixture", "Prerequisite", buildMethod, profile));
        Require(created is { Outcome: CharacterCreationBootstrapOutcomes.Success, Value: not null },
            "SETUP: real Bootstrap failed: " + JsonSerializer.Serialize(created));
        runtime.Id = created.Value!.WorkspaceId;
        var row = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id);
        Require(row.Success && row.Value is { ContentRevision: 1, SavedRevision: 0 },
            "SETUP: actual Bootstrap did not retain its canonical initial 1/0 revisions.");
        return row.Value!;
    }

    private static (IReadOnlyDictionary<string, string>, CreationPrerequisitePhoneSelections)
        PrerequisiteSelections(CharacterCreationPrerequisiteState state, bool mysticAdept = false)
    {
        // Choose exact real Core-projected options, as the existing finalization fixture does.
        var ranks = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [CharacterCreationPriorityCategoryIds.Heritage] = "A", [CharacterCreationPriorityCategoryIds.Talent] = "E",
            [CharacterCreationPriorityCategoryIds.Attributes] = "B", [CharacterCreationPriorityCategoryIds.Skills] = "C",
            [CharacterCreationPriorityCategoryIds.Resources] = "D"
        };
        if (state.BuildMethod == CharacterCreationBuildMethods.SumToTen)
        {
            ranks[CharacterCreationPriorityCategoryIds.Heritage] = "E";
            ranks[CharacterCreationPriorityCategoryIds.Attributes] = "A";
            ranks[CharacterCreationPriorityCategoryIds.Skills] = "A";
            ranks[CharacterCreationPriorityCategoryIds.Resources] = "C";
        }
        if (mysticAdept)
        {
            ranks[CharacterCreationPriorityCategoryIds.Heritage] = "E";
            ranks[CharacterCreationPriorityCategoryIds.Talent] = "C";
            ranks[CharacterCreationPriorityCategoryIds.Attributes] = "A";
            ranks[CharacterCreationPriorityCategoryIds.Skills] = state.BuildMethod == CharacterCreationBuildMethods.SumToTen ? "C" : "B";
            ranks[CharacterCreationPriorityCategoryIds.Resources] = state.BuildMethod == CharacterCreationBuildMethods.SumToTen ? "C" : "D";
        }
        var human = state.Authority.Options.Single(item => item.CategoryId == CharacterCreationPriorityCategoryIds.Heritage
                && item.Rank == ranks[CharacterCreationPriorityCategoryIds.Heritage])
            .HeritageOptions.First(item => item.IsEnabled && item.MetavariantSourceId is null && item.MetatypeName == "Human");
        var talent = state.Authority.Options.Single(item => item.CategoryId == CharacterCreationPriorityCategoryIds.Talent
                && item.Rank == ranks[CharacterCreationPriorityCategoryIds.Talent])
            .TalentOptions.First(item => item.IsEnabled && (mysticAdept ? item.Value == "Mystic Adept"
                : item.Value.Equals(CharacterCreationMagicResonanceKinds.Mundane, StringComparison.OrdinalIgnoreCase)
                    && item.Magic is null && item.Resonance is null && item.Depth is null
                    && item.ActiveSkillGrant is null && item.SkillGroupGrant is null));
        string[] skills = talent.ActiveSkillGrant?.Options.Where(item => item.IsEnabled)
            .Take(talent.ActiveSkillGrant.Quantity).Select(item => item.SelectionId).ToArray() ?? [];
        return (ranks, new(human.SelectionId, talent.SelectionId, skills, []));
    }

    private static async Task SelectPrerequisiteHeritageThroughUiAsync(CreationPrerequisitePage page,
        NavigationPage navigation, IssuedPageUiContext ui, CharacterCreationPriorityHeritageOptionProjection option)
    {
        string Token(string value) => new(value.Trim().ToLowerInvariant()
            .Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray());
        Task Click(Page target, string id)
        {
            Button button = MinimalVisible(target).OfType<Button>().Single(item => item.AutomationId == id);
            Require(button.IsEnabled, "Core-enabled Heritage control was disabled: " + id);
            return JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
        }

        typeof(CreationPrerequisitePage).GetMethod("Refresh",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.Invoke(page, null);
        await Click(page, "creation-prerequisite-heritage-selection");
        var metatypes = navigation.Navigation.NavigationStack.Last() as CreationPriorityDetailPage;
        Require(metatypes is not null, "Real Heritage action did not open the metatype list.");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(metatypes!, "OnAppearing")));
        await Click(metatypes!, "creation-prerequisite-heritage-option-metatype-" + Token(option.MetatypeName));
        var variants = navigation.Navigation.NavigationStack.Last() as CreationPriorityDetailPage;
        Require(ReferenceEquals(variants, metatypes),
            "Real metatype action added an unnecessary page before its choices.");
        await Click(variants!, "creation-prerequisite-heritage-option-" + Token(option.SelectionId));
        Require(ReferenceEquals(navigation.Navigation.NavigationStack.Last(), page),
            "Real Heritage leaf selection did not return directly to the priority overview.");
        IssuedPageLifecycle(variants!, "OnDisappearing");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
    }

    private static async Task RunPrerequisiteConfirmedParentReturnAsync(NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, IssuedPageUiContext ui, PrerequisiteCoreProbe probe,
        CharacterCreationPrerequisiteState state, string scenario, AttributesCommitProbe? attributes = null)
    {
        var page = new CreationPrerequisitePage(runtime.Coordinator, state);
        ContentPage root = attributes is not null ? new BuildPage(runtime.Coordinator) : new ContentPage();
        if (root.Content is ScrollView scroll)
            scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
        var navigation = new NavigationPage(root);
        await navigation.PushAsync(page, animated: false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        await alerts.PreflightAsync();
        CreationPrerequisitePreviewPage? review = null;
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            state = (CharacterCreationPrerequisiteState)typeof(CreationPrerequisitePage)
                .GetField("_dashboardAuthority", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            var draft = (CreationPrerequisitePhoneDraft)typeof(CreationPrerequisitePage)
                .GetField("_draft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            var (assignments, selections) = PrerequisiteSelections(state, mysticAdept: scenario == "forward");
            CharacterCreationPriorityHeritageOptionProjection? heritageCaseOption = null;
            if (scenario.StartsWith("parent-return-confirmed-heritage-", StringComparison.Ordinal))
            {
                bool orkC = scenario == "parent-return-confirmed-heritage-ork-c-variant";
                if (orkC)
                {
                    var ranks = new Dictionary<string, string>(assignments, StringComparer.Ordinal);
                    (ranks[CharacterCreationPriorityCategoryIds.Heritage], ranks[CharacterCreationPriorityCategoryIds.Skills]) =
                        (ranks[CharacterCreationPriorityCategoryIds.Skills], ranks[CharacterCreationPriorityCategoryIds.Heritage]);
                    assignments = ranks;
                    Require(ranks[CharacterCreationPriorityCategoryIds.Heritage] == "C", "SETUP: Ork C rank missing.");
                }
                bool variant = scenario.EndsWith("-variant", StringComparison.Ordinal);
                var heritageRank = state.Authority.Options.Single(item =>
                    item.CategoryId == CharacterCreationPriorityCategoryIds.Heritage
                    && item.Rank == assignments[CharacterCreationPriorityCategoryIds.Heritage]);
                heritageCaseOption = heritageRank.HeritageOptions.First(item =>
                    item.IsEnabled && item.Blockers.Count == 0 && item.MetatypeName == (orkC ? "Ork" : "Troll")
                    && item.Kind == (variant ? CharacterCreationPriorityChildKinds.Metavariant : CharacterCreationPriorityChildKinds.Metatype)
                    && (!orkC || item.KarmaCost < 0));
                selections = selections with { HeritageSelectionId = heritageCaseOption.SelectionId };
                var baseOption = heritageRank.HeritageOptions.First(item => item.IsEnabled
                    && item.MetatypeName == heritageCaseOption.MetatypeName
                    && item.Kind == CharacterCreationPriorityChildKinds.Metatype);
                Require(CreationPrerequisitePhoneAuthority.IsExactHeritageOption(heritageCaseOption)
                    && !CreationPrerequisitePhoneAuthority.IsExactHeritageOption(baseOption with { KarmaCost = -1 })
                    && !CreationPrerequisitePhoneAuthority.IsExactHeritageOption(heritageCaseOption with { SpecialAttributePoints = -1 })
                    && !CreationPrerequisitePhoneAuthority.IsExactHeritageOption(heritageCaseOption with { MetatypeSourceId = Guid.Empty.ToString("D") })
                    && !CreationPrerequisitePhoneAuthority.IsExactHeritageOption(heritageCaseOption with { PriorityChildNodeDigest = "invalid" })
                    && !CreationPrerequisitePhoneAuthority.IsExactHeritageOption(heritageCaseOption with
                        { Blockers = [CharacterCreationPrerequisiteBlockers.HeritageSelectionUnsupported] }),
                    "Signed variant karma weakened another Heritage authority validation.");
            }
            foreach (var pair in assignments)
                Require(draft.TrySelect(state, runtime.Coordinator.State, pair.Key, pair.Value), "SETUP: rank unavailable.");
            Require(draft.TrySelectTalent(state, runtime.Coordinator.State, selections.TalentSelectionId),
                "SETUP: exact heritage/talent selections unavailable.");
            if (heritageCaseOption is null)
                Require(draft.TrySelectHeritage(state, runtime.Coordinator.State, selections.HeritageSelectionId),
                    "SETUP: exact heritage selection unavailable.");
            else
            {
                var beforeSelection = PrerequisiteColdRows(runtime);
                await SelectPrerequisiteHeritageThroughUiAsync(page, navigation, ui, heritageCaseOption);
                state = (CharacterCreationPrerequisiteState)typeof(CreationPrerequisitePage)
                    .GetField("_dashboardAuthority", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                Require(draft.SelectedHeritage(state, runtime.Coordinator.State)?.SelectionId == heritageCaseOption.SelectionId
                    && PrerequisiteColdRows(runtime).All(pair => pair.Value.Digest == beforeSelection[pair.Key].Digest),
                    "Real Heritage selection lost its exact enabled option or changed persisted data before review.");
            }
            foreach (string selectionId in selections.TalentActiveSkillSelectionIds)
                Require(draft.TryToggleTalentActiveSkill(state, runtime.Coordinator.State, selectionId),
                    "SETUP: exact talent skill choice unavailable.");
            typeof(CreationPrerequisitePage).GetMethod("Refresh",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.Invoke(page, null);
            Button oldPreview = IssuedElements(page).OfType<Button>()
                .Single(item => item.AutomationId == "creation-prerequisite-prepare-preview");
            Require(oldPreview.IsEnabled, "SETUP: complete assignments cannot be reviewed.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)oldPreview).SendClicked()));
            review = navigation.Navigation.NavigationStack.Last() as CreationPrerequisitePreviewPage;
            Require(review is not null, "SETUP: real parent action did not open review.");
            navigation.Pushed += (_, args) =>
            {
                if (args.Page is CreationAttributesPage) IssuedPageLifecycle(review!, "OnDisappearing");
            };
            IssuedPageLifecycle(page, "OnDisappearing");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(review!, "OnAppearing")));
            Button confirm = IssuedElements(review!).OfType<Button>()
                .Single(item => item.AutomationId == "creation-prerequisite-confirm");
            Require(confirm.IsEnabled, "SETUP: real review not confirmable.");
            probe.FailPostCommitLoad = scenario == "parent-return-confirmed-load-fault";
            if (attributes is not null)
                attributes.BeforeRead = () =>
                {
                    Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                        "Forward navigation loaded Attributes on the UI thread.");
                    if (scenario == "forward-load-fault") throw new InvalidOperationException("diagnostic next-step read fault");
                    var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    ui.Post(_ =>
                    {
                        try
                        {
                            // An overlapping tap must not replay the saved assignment.
                            ((IButtonController)confirm).SendClicked();
                            if (scenario.StartsWith("forward-owner", StringComparison.Ordinal)) owners.Set(ContactsOwnerB);
                            if (scenario == "forward-owner-aba") owners.Set(ContactsOwnerA);
                            if (scenario == "forward-departure") IssuedPageLifecycle(review!, "OnDisappearing");
                            if (scenario == "forward-old-render")
                                typeof(CreationPrerequisitePreviewPage).GetMethod("Refresh",
                                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.Invoke(review, null);
                            observed.TrySetResult();
                        }
                        catch (Exception error) { observed.TrySetException(error); }
                    }, null);
                    Require(observed.Task.Wait(TimeSpan.FromSeconds(5)), "Forward read blocked the UI pump.");
                    observed.Task.GetAwaiter().GetResult();
                };
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
            Require(probe.SuccessfulConfirms == 1, "SETUP: confirmation did not commit exactly once.");
            var result = (CreationPrerequisitePhoneConfirmResult)typeof(CreationPrerequisitePreviewPage)
                .GetField("_confirmation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(review)!;
            Require(result.Receipt is not null, "SETUP: committed receipt missing.");
            if (attributes is not null)
            {
                Require(attributes.LoadCalls == 1 && attributes.PreviewCalls == 0 && attributes.ConfirmCalls == 0,
                    "Confirmation must load the next step once, without an Attribute mutation.");
                bool advanced = scenario is "forward" or "forward-sum";
                if (!advanced)
                    Require(navigation.Navigation.NavigationStack.SequenceEqual(new[] { root, page, review! }),
                        "Failed/stale/departed next-step load stole navigation or retired its issuing page.");
                if (scenario == "forward-load-fault")
                {
                    Require(IssuedElements(review!).Any(item => item.AutomationId == "creation-prerequisite-next-unavailable"),
                        "Next-step failure hid the saved result or offered no feedback.");
                    attributes.BeforeRead = null;
                    var retry = IssuedElements(review!).OfType<Button>()
                        .Single(item => item.AutomationId == "creation-prerequisite-continue-attributes");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)retry).SendClicked()));
                    Require(navigation.Navigation.NavigationStack.Last() is CreationAttributesPage
                        && attributes.LoadCalls == 2 && probe.ConfirmCalls == 1,
                        "Continuing after a read failure must retry only the read, never the committed assignment.");
                    advanced = true;
                }
                if (advanced)
                {
                    Require(navigation.Navigation.NavigationStack.Last() is CreationAttributesPage,
                        "Successful assignment confirmation did not open Attributes.");
                    var next = (CreationAttributesPage)navigation.Navigation.NavigationStack.Last();
                    Require(navigation.Navigation.NavigationStack.SequenceEqual(new[] { root, next }),
                        "Forward navigation must preserve Build and retire both consumed prerequisite pages.");
                    var confirmed = new FileWorkspaceStore(runtime.StateDirectory).Get(owners.Current, runtime.Id).Value!;
                    Require(confirmed.ContentRevision == 2 && probe.ConfirmCalls == 1,
                        "Assignment confirmation must commit exactly one revision.");
                    attributes.BeforeRead = null;
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(next, "OnAppearing")));
                    Require(IssuedElements(next).Any(item => item.AutomationId == "creation-attributes-normal-heading"),
                        "Forward navigation did not render the actual Attribute allocation controls.");
                    var slider = MinimalVisible(next).OfType<Slider>()
                        .Single(item => item.AutomationId == "creation-attributes-slider-bod");
                    ((ISliderController)slider).SendDragStarted();
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => slider.Value = 2));
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => slider.Value = 3));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(attributes.ConfirmCalls == 0, "The Body drag wrote an intermediate rating.");
                    ((ISliderController)slider).SendDragCompleted();
                    var status = MinimalVisible(next).OfType<Label>()
                        .Single(item => item.AutomationId == "creation-attributes-save-status");
                    for (int wait = 0; wait < 400 && status.Text != PhoneStrings.Get("CreationAutosaveSaved", "Saved"); wait++)
                        await Task.Delay(50);
                    Require(status.Text == PhoneStrings.Get("CreationAutosaveSaved", "Saved")
                        && attributes.ConfirmCalls == 1 && await next.FlushAutosaveAsync(),
                        "The automatic Body save did not finish exactly once.");
                    var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(owners.Current, runtime.Id).Value!;
                    Require(saved.ContentRevision == 3
                        && saved.Document.AuxiliaryState.CharacterCreationAttributesDraft!.Attributes
                            .Single(item => item.AttributeId == "BOD").Current == 3,
                        "Body 3 must persist at revision 3 before Back.");
                    IssuedPageLifecycle(next, "OnDisappearing");
                    await navigation.PopAsync(animated: false);
                    Require(navigation.Navigation.NavigationStack.SequenceEqual(new[] { root }),
                        "Back after Attribute autosave must return to Build with no consumed pages.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle((BuildPage)root, "OnAppearing")));
                    Require(runtime.Coordinator.State.ContentRevision == saved.ContentRevision
                        && runtime.Coordinator.State.CreationWizard?.WorkspaceRevision == saved.ContentRevision
                        && IssuedElements(root).Any(item => item.AutomationId == "creation-wizard-dashboard")
                        && IssuedElements(root).OfType<Label>().Single(item => item.AutomationId == "creation-wizard-binding")
                            .Text.StartsWith($"Revision {saved.ContentRevision} ·", StringComparison.Ordinal)
                        && root.ToolbarItems.Single(item => item.AutomationId == "build-save-runner").IsEnabled,
                        "Back did not refresh the usable Build root from the saved Attribute revision.");
                    Require(probe.ConfirmCalls == 1 && attributes.ConfirmCalls == 1,
                        "Returning to Build replayed a prerequisite or Attribute mutation.");
                    Console.WriteLine("PREREQUISITE_FORWARD_RETURN " + JsonSerializer.Serialize(new
                        { scenario, buildMethod = state.BuildMethod, revision = saved.ContentRevision, body = 3,
                            prerequisiteConfirms = probe.ConfirmCalls, attributeConfirms = attributes.ConfirmCalls,
                            scope = "actual managed slider/autosave and Back to Build; device smoke is separate" }));
                }
                var committed = PrerequisiteColdRows(runtime);
                Page[] returnedStack = navigation.Navigation.NavigationStack.ToArray();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)oldPreview).SendClicked()));
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
                Require(probe.ConfirmCalls == 1 && attributes.ConfirmCalls == (advanced ? 1 : 0) && alerts.Titles.Count == 0
                    && navigation.Navigation.NavigationStack.SequenceEqual(returnedStack)
                    && PrerequisiteColdRows(runtime).All(pair => pair.Value.Digest == committed[pair.Key].Digest),
                    "Forward navigation replayed a consumed confirmation, changed storage or raised an unhandled alert.");
                return;
            }
            if (scenario == "parent-return-confirmed-owner-aba")
            {
                owners.Set(ContactsOwnerB);
                owners.Set(ContactsOwnerA);
                var row = new FileWorkspaceStore(runtime.StateDirectory).Get(owners.Current, runtime.Id).Value!;
                await HydrateFinalizationOwnerAsync(runtime, owners, row);
            }
            IssuedPageLifecycle(review!, "OnDisappearing");
            await navigation.PopAsync(animated: false);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
            bool success = scenario is "parent-return-confirmed" or "parent-return-confirmed-sum"
                || heritageCaseOption is not null;
            if (success)
            {
                var current = (CharacterCreationPrerequisiteState?)typeof(CreationPrerequisitePage)
                    .GetField("_dashboardAuthority", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
                Require(body.IsEnabled && current is { PendingDraft: not null, CanEnterAttributes: true }
                    && runtime.Coordinator.IsCreationPrerequisiteReceiptCurrent(result.Receipt!, current),
                    "Returning from a successful confirmation stranded the parent on its pre-commit revision.");
                Require(draft.Assignments(current!, runtime.Coordinator.State).OrderBy(pair => pair.Key)
                        .SequenceEqual(assignments.OrderBy(pair => pair.Key)),
                    "Confirmed assignments were not restored from the exact current Core state.");
                if (heritageCaseOption is not null)
                {
                    var selected = current!.PendingDraft!.HeritageSelection;
                    string sourceId = current.Authority.Options.Single(item =>
                        item.CategoryId == CharacterCreationPriorityCategoryIds.Heritage
                        && item.Rank == assignments[CharacterCreationPriorityCategoryIds.Heritage]).SourceId;
                    Require(selected is not null
                        && CreationPrerequisitePhoneAuthority.HeritageSelectionMatchesOption(selected, heritageCaseOption, sourceId)
                        && !CreationPrerequisitePhoneAuthority.HeritageSelectionMatchesOption(
                            selected with { KarmaCost = selected.KarmaCost + 1 }, heritageCaseOption, sourceId)
                        && !CreationPrerequisitePhoneAuthority.HeritageSelectionMatchesOption(
                            selected with { SelectionId = selected.SelectionId + "-changed" }, heritageCaseOption, sourceId)
                        && draft.SelectedHeritage(current!, runtime.Coordinator.State)?.SelectionId == heritageCaseOption.SelectionId,
                        "Real UI preview/confirmation did not persist and restore the exact Core Heritage identity and signed cost.");
                }
            }
            else Require(!body.IsEnabled, "Failed reload or owner ABA revived a stale parent.");
            int calls = probe.Calls.Count;
            var stack = navigation.Navigation.NavigationStack.ToArray();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)oldPreview).SendClicked()));
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
            Require(probe.Calls.Count == calls && probe.ConfirmCalls == 1
                && navigation.Navigation.NavigationStack.SequenceEqual(stack) && alerts.Titles.Count == 0,
                "Returning revived an old preview/confirmation callback or changed navigation.");
            Console.WriteLine("PREREQUISITE_CONFIRMED_RETURN " + JsonSerializer.Serialize(new
                { scenario, buildMethod = state.BuildMethod, ready = body.IsEnabled, probe.ConfirmCalls,
                    scope = "actual managed page navigation and Core persistence; device smoke is separate" }));
        }
        finally
        {
            if (review is not null) IssuedPageLifecycle(review, "OnDisappearing");
            IssuedPageLifecycle(page, "OnDisappearing");
            if (root is BuildPage buildRoot) IssuedPageLifecycle(buildRoot, "OnDisappearing");
            await JoinIssuedPageAsync(ui.RunAsync(() => Task.CompletedTask));
        }
    }

    private sealed record PrerequisiteColdRow(long Content, long Saved, string Digest, string RawXml,
        CharacterCreationPrerequisiteDraft? Draft);

    private static Dictionary<string, PrerequisiteColdRow> PrerequisiteColdRows(NativeRewardRuntime runtime)
    {
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        return new Dictionary<string, OwnerScope> { ["local"] = OwnerScope.LocalSingleUser,
            ["account-a"] = ContactsOwnerA, ["account-b"] = ContactsOwnerB }.ToDictionary(pair => pair.Key, pair =>
        {
            var row = pair.Value.IsLocalSingleUser
                ? store.Get(runtime.Id)
                : store.Get(pair.Value, runtime.Id);
            Require(row.Success && row.Value is not null, "SETUP: cold owner fixture missing: " + pair.Key);
            return new PrerequisiteColdRow(row.Value!.ContentRevision, row.Value.SavedRevision,
                FinalizationDocumentDigest(row.Value), row.Value.Document.Content,
                row.Value.Document.AuxiliaryState.CharacterCreationPrerequisiteDraft);
        });
    }

    private sealed class PrerequisiteCoreProbe(IOwnerBoundCharacterCreationPrerequisiteService actual,
        ControlledLinkedOwner owners, IssuedPageUiContext ui) : IOwnerBoundCharacterCreationPrerequisiteService
    {
        public List<string> Calls { get; } = [];
        public int ConfirmCalls { get; private set; }
        public int SuccessfulConfirms { get; private set; }
        public int UiTicks { get; private set; }
        public int PostCommitLoadFaultCalls { get; private set; }
        public int AfterCommitCalls { get; private set; }
        public int AppearanceLoadFaultCalls { get; private set; }
        public int AppearanceOutcomeCalls { get; private set; }
        public string? AppearanceOutcomeOverride { get; set; }
        public List<string> AppearanceBlockers { get; } = [];
        public bool FailAppearanceLoad { get; set; }
        public bool FailPostCommitLoad { get; set; }
        public Action? AfterCommit { get; set; }
        public Action<CharacterCreationPrerequisiteState>? AfterSuccessfulAppearanceLoad { get; set; }

        private T Invoke<T>(string operation, Func<T> work)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Actual Core prerequisite work ran on the managed UI pump.");
            Calls.Add(operation);
            owners.AfterAcquire = () =>
            {
                Require(owners.ActiveLeases == 1, "Actual Core entry did not acquire its owner lease.");
                var tick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                ui.Post(_ => { UiTicks++; tick.TrySetResult(); }, null);
                Require(tick.Task.Wait(TimeSpan.FromSeconds(5)), "Managed UI pump failed to progress during real leased Core work.");
            };
            try { return work(); }
            finally { owners.AfterAcquire = null; Require(owners.ActiveLeases == 0, "Core retained a lease after its synchronous call."); }
        }
        public CharacterCreationFoundationResult<CharacterCreationPrerequisiteState> Load(OwnerContextStamp owner,
            CharacterCreationPrerequisiteLoadRequest request) => Invoke("load", () =>
            {
                if (FailAppearanceLoad)
                {
                    AppearanceLoadFaultCalls++;
                    throw new InvalidOperationException("diagnostic appearance Load fault");
                }
                if (FailPostCommitLoad && SuccessfulConfirms > 0)
                {
                    PostCommitLoadFaultCalls++;
                    throw new InvalidOperationException("diagnostic postcommit Load fault");
                }
                var result = actual.Load(owner, request);
                if (AppearanceOutcomeOverride is { } outcome)
                {
                    // Keep actual owner acquisition/source loading as the setup;
                    // substitute only a negative response, never successful authority.
                    Require(result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null },
                        "SETUP: real Core Load was not successful before the negative response injection.");
                    AppearanceOutcomeCalls++;
                    return new(outcome, null, AppearanceBlockers);
                }
                if (AfterSuccessfulAppearanceLoad is { } afterLoad)
                {
                    Require(result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null },
                        "SETUP: post-load injection requires a genuine successful Core result.");
                    AfterSuccessfulAppearanceLoad = null;
                    afterLoad(result.Value!);
                }
                return result;
            });
        public CharacterCreationFoundationResult<CharacterCreationPrerequisitePreview> Preview(OwnerContextStamp owner,
            CharacterCreationPrerequisitePreviewRequest request) => Invoke("preview", () => actual.Preview(owner, request));
        public CharacterCreationFoundationResult<CharacterCreationPrerequisiteReceipt> Confirm(OwnerContextStamp owner,
            CharacterCreationPrerequisiteConfirmRequest request)
        {
            ConfirmCalls++;
            var result = Invoke("confirm", () => actual.Confirm(owner, request));
            if (result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null })
            {
                SuccessfulConfirms++;
                if (AfterCommit is { } afterCommit)
                {
                    AfterCommitCalls++;
                    afterCommit();
                }
            }
            return result;
        }
    }

    private static async Task RunPrerequisiteAppearanceFailureAsync(NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, IssuedPageUiContext ui, PrerequisiteCoreProbe probe,
        CharacterCreationPrerequisiteState state, string scenario)
    {
        var page = new CreationPrerequisitePage(runtime.Coordinator, state);
        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
        var navigation = new NavigationPage(new ContentPage { Title = "Prerequisite diagnostics origin" });
        await navigation.PushAsync(page, animated: false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        await alerts.PreflightAsync();
        Task? pending = null;
        int renders = 0, offUiRenders = 0;
        void Observe(object? sender, ElementEventArgs args)
        {
            renders++;
            if (!ReferenceEquals(SynchronizationContext.Current, ui) || page.Dispatcher.IsDispatchRequired) offUiRenders++;
        }
        body.ChildAdded += Observe; body.ChildRemoved += Observe;
        try
        {
            await AppearAsync();
            Require(body.IsEnabled && alerts.Titles.Count == 0
                && IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "creation-prerequisite-prepare-preview"),
                "SETUP: actual initial prerequisite appearance never rendered its ready surface.");
            IssuedPageLifecycle(page, "OnDisappearing");
            bool fault = scenario == "parent-return-core-fault-recovery";
            bool invalid = scenario is "parent-return-core-invalid" or "parent-return-core-empty";
            string[] expected = scenario == "parent-return-core-empty" ? [CharacterCreationFoundationOutcomes.Invalid]
                : invalid ? ["diagnostic-core-prerequisite-invalid"]
                : ["diagnostic-core-prerequisite-source-unavailable", "diagnostic-core-prerequisite-profile-unavailable"];
            probe.AppearanceOutcomeOverride = fault ? null
                : invalid ? CharacterCreationFoundationOutcomes.Invalid : CharacterCreationFoundationOutcomes.Blocked;
            if (scenario != "parent-return-core-empty") probe.AppearanceBlockers.AddRange(expected);
            probe.FailAppearanceLoad = fault;
            int calls = probe.Calls.Count;
            await AppearAsync();
            Require(probe.Calls.Count == calls + 1 && probe.AppearanceOutcomeCalls == (fault ? 0 : 1)
                && probe.AppearanceLoadFaultCalls == (fault ? 1 : 0),
                "The intended appearance result/exception was not reached exactly once.");
            Require(alerts.Titles.Count == (fault ? 1 : 0), "Negative Core result was mistaken for an exception, or load exception did not alert.");
            AssertUnavailable(fault ? ["creation-prerequisite-appearance-load-failed"] : expected);

            if (scenario == "parent-return-core-copy")
            {
                probe.AppearanceBlockers.Clear(); probe.AppearanceBlockers.Add("forged-after-return-blocker");
                calls = probe.Calls.Count;
                typeof(CreationPrerequisitePage).GetMethod("Refresh",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.Invoke(page, null);
                Require(probe.Calls.Count == calls, "A diagnostic rerender re-entered Core.");
                AssertUnavailable(expected);
            }
            if (scenario == "parent-return-core-currentness")
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                var oldDisplay = runtime.Coordinator.State;
                OwnerContextStamp owner = owners.Capture();
                var target = new FileWorkspaceStore(runtime.StateDirectory).Get(owners.Current, runtime.Id).Value!;
                await HydrateFinalizationOwnerAsync(runtime, owners, target);
                Require(owners.Capture() == owner && !ReferenceEquals(oldDisplay.Profile, runtime.Coordinator.State.Profile)
                    && oldDisplay.ContentRevision == runtime.Coordinator.State.ContentRevision
                    && oldDisplay.SavedRevision == runtime.Coordinator.State.SavedRevision,
                    "SETUP: same-owner/revision display replacement never happened.");
                calls = probe.Calls.Count;
                await AppearAsync();
                Require(probe.Calls.Count == calls && probe.AppearanceOutcomeCalls == 1,
                    "A retained stale issuance entered Core or borrowed the replacement display.");
                AssertUnavailable([CharacterCreationPrerequisiteBlockers.StaleWorkspaceRevision]);
                Require(alerts.Titles.Count == 0, "A currentness rejection raised an unrelated exception.");
            }
            if (scenario is "parent-return-core-recovery" or "parent-return-core-fault-recovery")
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                probe.AppearanceOutcomeOverride = null; probe.FailAppearanceLoad = false;
                calls = probe.Calls.Count;
                await AppearAsync();
                Require(probe.Calls.Count == calls + 1 && body.IsEnabled
                    && !IssuedElements(page).Any(item => item.AutomationId == "creation-prerequisite-unavailable")
                    && IssuedElements(page).OfType<Button>().Any(item => item.AutomationId == "creation-prerequisite-prepare-preview")
                    && alerts.Titles.Count == (fault ? 1 : 0),
                    "Later actual Core success retained the prior failure or repeated its alert.");
                var current = (CharacterCreationPrerequisiteState?)typeof(CreationPrerequisitePage)
                    .GetField("_dashboardAuthority", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
                Require(current is not null && runtime.Coordinator.IsCreationPrerequisiteStateCurrent(current),
                    "Recovered controls were not backed by an actual fresh Core issuance.");
            }
            Require(probe.ConfirmCalls == 0 && owners.ActiveLeases == 0, "Diagnostic appearance mutated or retained an owner lease.");
        }
        finally
        {
            try
            {
                if (pending is not null) await JoinIssuedPageAsync(pending);
                if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.RunAsync(() => Task.CompletedTask));
                Require(renders > 0 && offUiRenders == 0 && owners.ActiveLeases == 0,
                    "Diagnostic page renders escaped the actual managed dispatcher or leaked a lease.");
                Console.WriteLine("PREREQUISITE_APPEARANCE_DIAGNOSTIC " + JsonSerializer.Serialize(new
                { scenario, renders, offUiRenders, probe.AppearanceOutcomeCalls, probe.AppearanceLoadFaultCalls,
                    alerts = alerts.Titles.ToArray(), scope = "actual managed Core/native lifecycle; proof-instrumentation branch not compiled" }));
            }
            finally { body.ChildAdded -= Observe; body.ChildRemoved -= Observe; }
        }
        async Task AppearAsync()
        {
            pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await JoinIssuedPageAsync(pending); pending = null;
        }
        void AssertUnavailable(string[] blockers)
        {
            Require(!body.IsEnabled && !IssuedElements(page).OfType<Button>().Any()
                && !IssuedElements(page).OfType<ActivityIndicator>().Any(item => item.IsRunning),
                "Unavailable appearance left controls active or a loading operation running.");
            var border = IssuedElements(page).OfType<Border>().Single(item => item.AutomationId == "creation-prerequisite-unavailable");
            string[] rendered = ((VerticalStackLayout)border.Content!).Children.OfType<Label>().Skip(1).Select(item => item.Text).ToArray();
            Require(rendered.SequenceEqual(blockers), "Unavailable card replaced/lost/reordered blockers: " + JsonSerializer.Serialize(rendered));
        }
    }

    private static async Task RunPrerequisiteParentReturnAsync(NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, IssuedPageUiContext ui, PrerequisiteCoreProbe probe,
        CharacterCreationPrerequisiteState state, string scenario)
    {
        var page = new CreationPrerequisitePage(runtime.Coordinator, state);
        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
        bool initiallyDisabled = !body.IsEnabled;
        var navigation = new NavigationPage(new ContentPage { Title = "Prerequisite origin" });
        await navigation.PushAsync(page, animated: false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        await alerts.PreflightAsync();
        var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
            .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        Task? pending = null;
        bool held = false;
        bool returnGateReached = false;
        string stage = "initial-appearance";
        Exception? primaryFailure = null;
        int renderChanges = 0, offUiRenderChanges = 0;
        void ObserveRender(object? sender, ElementEventArgs args)
        {
            Interlocked.Increment(ref renderChanges);
            if (!ReferenceEquals(SynchronizationContext.Current, ui) || page.Dispatcher.IsDispatchRequired)
                Interlocked.Increment(ref offUiRenderChanges);
        }
        body.ChildAdded += ObserveRender;
        body.ChildRemoved += ObserveRender;
        try
        {
            int initialCalls = probe.Calls.Count;
            pending = ui.BeginAsyncVoid(() => Lifecycle("OnAppearing"));
            await JoinIssuedPageAsync(pending); pending = null;
            Require(renderChanges > 0 && probe.Calls.Count == initialCalls + 1,
                "SETUP: actual initial appearance did not load Core and render controls.");
            Require(body.IsEnabled && !Loading() && alerts.Titles.Count == 0,
                "SETUP: current prerequisite appearance did not become ready.");
            stage = "ranked-heritage-navigation";
            state = (CharacterCreationPrerequisiteState)typeof(CreationPrerequisitePage)
                .GetField("_dashboardAuthority", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            var draft = (CreationPrerequisitePhoneDraft)typeof(CreationPrerequisitePage)
                .GetField("_draft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            // Seed local ranks through the actual typed draft, never a fabricated
            // authority or saved state. The navigation/callbacks below are real.
            Require(draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Heritage, "A")
                && draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Talent, "E"),
                "SETUP: real prerequisite ranks were unavailable.");
            typeof(CreationPrerequisitePage).GetMethod("Refresh",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.Invoke(page, null);
            Require(!MinimalVisible(page).Any(view => view.AutomationId == "creation-prerequisite-talent-selection")
                && draft.SelectedTalent(state, runtime.Coordinator.State) is not null,
                "E still requires a second Talent tap.");
            Require(draft.TrySelect(state, runtime.Coordinator.State, CharacterCreationPriorityCategoryIds.Talent, "C"),
                "SETUP: a rank with real Talent choices is required for the navigation checks.");
            typeof(CreationPrerequisitePage).GetMethod("Refresh",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.Invoke(page, null);
            Button oldTalent = FindButton("creation-prerequisite-talent-selection");
            Button heritage = FindButton("creation-prerequisite-heritage-selection");
            Require(oldTalent.IsEnabled && heritage.IsEnabled, "SETUP: ranked navigation was disabled.");
            pending = ui.BeginAsyncVoid(() => ((IButtonController)heritage).SendClicked());
            await JoinIssuedPageAsync(pending); pending = null;
            Require(navigation.Navigation.NavigationStack.Last() is CreationPriorityDetailPage
                { AutomationId: "creation-prerequisite-heritage-page" }, "Actual Heritage tap did not push its detail page.");
            // The managed navigation has not delivered OnDisappearing yet, so
            // RunAsync can refresh the parent after the Heritage callback joins.
            // Observe the current control tree at departure; the earlier Talent
            // button may already be detached and no longer inherits body state.
            oldTalent = FindButton("creation-prerequisite-talent-selection");
            Lifecycle("OnDisappearing");
            bool departedDisabled = !body.IsEnabled && !Loading();
            await navigation.PopAsync(animated: false);
            int callsBeforeReturn = probe.Calls.Count;
            await gate.WaitAsync(); held = true;
            if (scenario == "parent-return-fault") probe.FailAppearanceLoad = true;
            stage = "return-appearance";
            pending = ui.BeginAsyncVoid(() => Lifecycle("OnAppearing"));
            Require(!pending.IsCompleted && probe.Calls.Count == callsBeforeReturn,
                "SETUP: return appearance did not await the actual Core activation gate.");
            returnGateReached = true;
            stage = "gate-held-readiness";
            Require(!body.IsEnabled && !oldTalent.IsEnabled && initiallyDisabled && departedDisabled,
                "Returned parent exposed stale enabled controls while authority revalidation was pending.");
            Require(Loading(), "Pending parent did not expose its running loading indicator.");
            var tick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ui.Post(_ => tick.TrySetResult(), null);
            await tick.Task.WaitAsync(TimeSpan.FromSeconds(5));
            OwnerContextStamp originalOwner = owners.Capture();
            if (scenario == "parent-return-departure") Lifecycle("OnDisappearing");
            if (scenario is "parent-return-owner-b" or "parent-return-owner-aba")
            {
                owners.Set(ContactsOwnerB);
                if (scenario == "parent-return-owner-aba") owners.Set(ContactsOwnerA);
                var target = new FileWorkspaceStore(runtime.StateDirectory).Get(owners.Current, runtime.Id).Value!;
                await HydrateFinalizationOwnerAsync(runtime, owners, target);
                Require(owners.Capture() != originalOwner, "SETUP: owner epoch did not change.");
            }
            gate.Release(); held = false;
            stage = "return-completion";
            await JoinIssuedPageAsync(pending); pending = null;
            Require(!Loading() && probe.AppearanceLoadFaultCalls == (scenario == "parent-return-fault" ? 1 : 0),
                "Return stayed busy or did not reach exactly the intended appearance fault.");
            Require(alerts.Titles.Count == (scenario == "parent-return-fault" ? 1 : 0),
                "Unexpected/missing appearance error alert.");
            var stack = navigation.Navigation.NavigationStack.ToArray();
            if (scenario == "parent-return")
            {
                Button freshTalent = FindButton("creation-prerequisite-talent-selection");
                Require(body.IsEnabled && freshTalent.IsEnabled && !ReferenceEquals(oldTalent, freshTalent)
                    && probe.Calls.Count == callsBeforeReturn + 1, "Fresh return did not rebuild current actionable controls.");
                // The retained old control is now detached from the disabled
                // body. Its callback must still reject the old appearance.
                Require(oldTalent.IsEnabled, "SETUP: retained old callback is not independently invocable.");
                pending = ui.BeginAsyncVoid(() => ((IButtonController)oldTalent).SendClicked());
                await JoinIssuedPageAsync(pending); pending = null;
                Require(navigation.Navigation.NavigationStack.SequenceEqual(stack), "Old appearance callback navigated after fresh render.");
                // RunAsync also refreshes after rejecting the detached callback.
                // A real tap addresses the newly rendered control, not the one
                // retained before that callback completed.
                freshTalent = FindButton("creation-prerequisite-talent-selection");
                pending = ui.BeginAsyncVoid(() => ((IButtonController)freshTalent).SendClicked());
                await JoinIssuedPageAsync(pending); pending = null;
                Require(navigation.Navigation.NavigationStack.Count == stack.Length + 1
                    && navigation.Navigation.NavigationStack.Last() is CreationPriorityDetailPage
                    { AutomationId: "creation-prerequisite-talent-page" }, "One fresh Talent tap did not push the real detail page.");
            }
            else
            {
                Require(!body.IsEnabled && navigation.Navigation.NavigationStack.SequenceEqual(stack),
                    "Failed/departed/replaced return revived the old editor.");
                if (scenario != "parent-return-fault")
                    Require(probe.Calls.Count == callsBeforeReturn, "Stale return entered Core under a replacement/departed frame.");
            }
            Require(probe.ConfirmCalls == 0 && owners.ActiveLeases == 0,
                "Readiness/navigation committed a draft or retained an owner lease.");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            primaryFailure = error;
            Console.WriteLine("PREREQUISITE_PARENT_PRIMARY " + scenario + " stage=" + stage + "\n" + error);
            throw;
        }
        finally
        {
            try
            {
                if (held) { gate.Release(); held = false; }
                if (pending is not null) await JoinIssuedPageAsync(pending);
                Lifecycle("OnDisappearing");
                await JoinIssuedPageAsync(ui.RunAsync(() => Task.CompletedTask));
                Require(renderChanges > 0 && offUiRenderChanges == 0 && owners.ActiveLeases == 0,
                    "Parent readiness rendering escaped the managed UI context or leaked a lease.");
            }
            catch (Exception cleanup) when (primaryFailure is not null && cleanup is not OutOfMemoryException)
            {
                throw new AggregateException("Parent readiness primary and cleanup failures.", primaryFailure, cleanup);
            }
            finally
            {
                Console.WriteLine("PREREQUISITE_PARENT_READINESS " + JsonSerializer.Serialize(new
                { scenario, stage, returnGateReached, renderChanges, offUiRenderChanges,
                    activeLeases = owners.ActiveLeases, coreCalls = probe.Calls.Count,
                    probe.AppearanceLoadFaultCalls, primaryFailure = primaryFailure?.GetType().Name,
                    scope = "managed page lifecycle/navigation only; no device accessibility proof" }));
                body.ChildAdded -= ObserveRender; body.ChildRemoved -= ObserveRender;
            }
        }
        Button FindButton(string id) => IssuedElements(page).OfType<Button>().Single(item => item.AutomationId == id);
        bool Loading() => IssuedElements(page).OfType<ActivityIndicator>()
            .Any(indicator => indicator.AutomationId == "creation-prerequisite-loading" && indicator.IsRunning);
        // Use the same exact zero-argument virtual entry as the established page
        // harness; a name-only reflection lookup can select ambiguous overloads.
        void Lifecycle(string method) => IssuedPageLifecycle(page, method);
    }

    private static async Task<CreationPrerequisitePhoneConfirmResult?> RunPrerequisitePageAsync(NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, IssuedPageUiContext ui, PrerequisiteCoreProbe probe, CharacterCreationPrerequisitePreview preview,
        IReadOnlyDictionary<string, string> assignments, CreationPrerequisitePhoneSelections selections, string scenario)
    {
        var page = new CreationPrerequisitePreviewPage(runtime.Coordinator, preview, assignments, selections, CharacterCreationBuildMethods.Priority);
        var navigation = new NavigationPage(new ContentPage { Title = "Prerequisite origin" });
        await navigation.PushAsync(page, animated: false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        await alerts.PreflightAsync();
        var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
            .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        Task? pending = null;
        bool held = false;
        bool completed = false;
        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
        int renderedChildChanges = 0;
        int offUiRenderedChildChanges = 0;
        void ObserveRenderedChild(object? sender, ElementEventArgs args)
        {
            // Observe actual Refresh control mutations, not raw Changed delivery.
            // Record first; throwing here would alter the product's error path.
            Interlocked.Increment(ref renderedChildChanges);
            if (!ReferenceEquals(SynchronizationContext.Current, ui) || page.Dispatcher.IsDispatchRequired)
                Interlocked.Increment(ref offUiRenderedChildChanges);
        }
        body.ChildAdded += ObserveRenderedChild;
        body.ChildRemoved += ObserveRenderedChild;
        try
        {
            pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await JoinIssuedPageAsync(pending); pending = null;
            Require(renderedChildChanges > 0, "SETUP: actual appearance never reached the observed render controls.");
            Require(alerts.Titles.Count == 0 && runtime.Coordinator.IsCreationPrerequisitePreviewCurrent(preview),
                "SETUP: real page appearance failed/replaced the issued preview.");
            Button button = IssuedElements(page).OfType<Button>().Single(item => item.AutomationId == "creation-prerequisite-confirm");
            Require(button.IsEnabled, "SETUP: actual page did not render an enabled Confirm.");
            int calls = probe.Calls.Count;
            RefreshPage();
            Require(probe.Calls.Count == calls, "PreviewPage.Refresh invoked Core.");
            if (scenario != "page-old-render")
                button = IssuedElements(page).OfType<Button>().Single(item => item.AutomationId == "creation-prerequisite-confirm");
            if (scenario == "page-departure") IssuedPageLifecycle(page, "OnDisappearing");
            if (scenario == "page-load-fault") probe.FailPostCommitLoad = true;
            if (scenario == "page-queued-departure") { await gate.WaitAsync(); held = true; }
            pending = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            if (held)
            {
                Require(!pending.IsCompleted && probe.ConfirmCalls == 0, "SETUP: page Confirm did not queue before Core.");
                IssuedPageLifecycle(page, "OnDisappearing"); gate.Release(); held = false;
            }
            await JoinIssuedPageAsync(pending); pending = null;
            Require(alerts.Titles.Count == 0, "Unexpected native prerequisite alert: " + string.Join(",", alerts.Titles));
            var result = (CreationPrerequisitePhoneConfirmResult?)typeof(CreationPrerequisitePreviewPage)
                .GetField("_confirmation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
            var ids = IssuedElements(page).Select(item => item.AutomationId).ToArray();
            if (scenario == "page-same")
                Require(ids.Contains("creation-prerequisite-confirmed") && ids.Contains("creation-prerequisite-confirm-receipt"),
                    "Current receipt/reload markers were not rendered after a real saved confirmation.");
            if (scenario == "page-load-fault")
                Require(result?.Receipt is not null && ids.Contains("creation-prerequisite-saved-reopen-required")
                    && !ids.Contains("creation-prerequisite-confirmed") && !ids.Contains("creation-prerequisite-confirm-receipt")
                    && !ids.Contains("creation-prerequisite-confirm"), "Failed reload exposed successful-reload or retry controls.");
            if (scenario.StartsWith("page-back-", StringComparison.Ordinal))
            {
                Require(result?.Receipt is not null && result.RefreshedState is not null
                    && runtime.Coordinator.IsCreationPrerequisiteReceiptCurrent(result.Receipt, result.RefreshedState),
                    "SETUP: Back negative did not start from an actually current committed receipt.");
                Button back = IssuedElements(page).OfType<Button>().Single(item => item.AutomationId == "creation-prerequisite-back-to-build");
                Require(back.IsEnabled && Shell.Current is null,
                    "SETUP: this bounded no-navigation negative requires a real enabled Back and no ambient Shell.");
                if (scenario == "page-back-departure") IssuedPageLifecycle(page, "OnDisappearing");
                if (scenario == "page-back-old-render") RefreshPage();
                if (scenario is "page-back-owner-b" or "page-back-owner-aba")
                {
                    owners.Set(ContactsOwnerB);
                    if (scenario == "page-back-owner-aba") owners.Set(ContactsOwnerA);
                    var target = new FileWorkspaceStore(runtime.StateDirectory).Get(owners.Current, runtime.Id).Value!;
                    await HydrateFinalizationOwnerAsync(runtime, owners, target);
                }
                var stack = navigation.Navigation.NavigationStack.ToArray();
                int coreCalls = probe.Calls.Count;
                pending = ui.BeginAsyncVoid(() => ((IButtonController)back).SendClicked());
                await JoinIssuedPageAsync(pending); pending = null;
                // Without the guard, the real handler reaches the absent-MainShell
                // error and alerts. This proves rejection before navigation only;
                // it is not a successful real Android/Shell route test.
                Require(alerts.Titles.Count == 0 && Shell.Current is null
                    && navigation.Navigation.NavigationStack.SequenceEqual(stack) && probe.Calls.Count == coreCalls,
                    "A stale Back handler reached Shell navigation or changed the current stack/Core.");
                Console.WriteLine("PREREQUISITE_BACK_SCOPE managed stale-callback rejection; real Shell navigation untested");
            }
            completed = true;
            return result;
        }
        finally
        {
            if (held) gate.Release();
            try
            {
                if (pending is not null) await JoinIssuedPageAsync(pending);
                if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
                // Drain already queued dispatcher callbacks after departure has
                // fenced further renders; keep observing through that boundary.
                await JoinIssuedPageAsync(ui.RunAsync(() => Task.CompletedTask));
                Console.WriteLine("PREREQUISITE_RENDER_OBSERVATION " + JsonSerializer.Serialize(new
                { scenario, renderedChildChanges, offUiRenderedChildChanges }));
                if (completed)
                    Require(offUiRenderedChildChanges == 0,
                        "Actual prerequisite page rendered controls outside its managed UI dispatcher.");
            }
            finally
            {
                body.ChildAdded -= ObserveRenderedChild;
                body.ChildRemoved -= ObserveRenderedChild;
            }
        }
        void RefreshPage() => typeof(CreationPrerequisitePreviewPage).GetMethod("Refresh",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.Invoke(page, null);
    }
}
