using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

/// <summary>
/// Phone deep-navigation list for the exact Heritage or Talent choices nested under the selected
/// Core Priority rank. The phone never reads legacy XML or derives rules values.
/// </summary>
public sealed class CreationPriorityDetailPage : NativePageBase
{
    private readonly CreationPrerequisitePhoneDraft _draft;
    private readonly CharacterCreationPrerequisiteState _state;
    private long _renderGeneration;
    private VerticalStackLayout _technicalDetails = new() { Spacing = 6 };
    private readonly string _categoryId;
    private string? _heritageMetatypeName;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };

    internal CreationPriorityDetailPage(
        RunnerSessionCoordinator coordinator,
        CreationPrerequisitePhoneDraft draft,
        CharacterCreationPrerequisiteState state,
        string categoryId,
        string? heritageMetatypeName = null) : base(coordinator)
    {
        _draft = draft ?? throw new ArgumentNullException(nameof(draft));
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _categoryId = categoryId is (CharacterCreationPriorityCategoryIds.Heritage
            or CharacterCreationPriorityCategoryIds.Talent)
            ? categoryId
            : throw new ArgumentException(
                "An authority-projected Heritage or Talent category is required.",
                nameof(categoryId));
        _heritageMetatypeName = _categoryId == CharacterCreationPriorityCategoryIds.Heritage
            ? heritageMetatypeName : null;
        Title = string.Equals(
            _categoryId,
            CharacterCreationPriorityCategoryIds.Heritage,
            StringComparison.Ordinal)
            ? WizardStrings.Get("Priority.DetailPage.ChooseHeritage", "Choose heritage")
            : WizardStrings.Get("Priority.DetailPage.ChooseTalent", "Choose talent");
        if (_heritageMetatypeName is not null)
            Title = MagicCatalogStrings.MetatypeName(_heritageMetatypeName);
        AutomationId = $"creation-prerequisite-{Token(_categoryId)}-page";
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        _renderGeneration++;
        _body.Clear();
        _technicalDetails = new() { Spacing = 6 };
        Title = _heritageMetatypeName is null
            ? _categoryId == CharacterCreationPriorityCategoryIds.Heritage
                ? WizardStrings.Get("Priority.DetailPage.ChooseHeritage", "Choose heritage")
                : WizardStrings.Get("Priority.DetailPage.ChooseTalent", "Choose talent")
            : MagicCatalogStrings.MetatypeName(_heritageMetatypeName);
        string categoryFallback = RunnerSessionCoordinator.HumanizeId(_categoryId);
        _body.Add(NativeTheme.Title(_heritageMetatypeName is null
            ? WizardStrings.PriorityCategory(_categoryId, categoryFallback)
            : MagicCatalogStrings.MetatypeName(_heritageMetatypeName)));

        CharacterCreationPrerequisiteState state = _state;
        if (!Coordinator.IsCreationPrerequisiteStateCurrent(state)
            || !_draft.Matches(state, Coordinator.State))
        {
            AddBlockers([CharacterCreationPrerequisiteBlockers.StaleWorkspaceRevision]);
            return;
        }

        CharacterCreationPriorityOptionProjection? rank =
            _draft.SelectedOption(state, Coordinator.State, _categoryId);
        if (rank is null)
        {
            AddBlockers([CharacterCreationPrerequisiteBlockers.SelectionIncomplete]);
            return;
        }

        Label binding = NativeTheme.Body(
            WizardStrings.Format(
                "Priority.DetailPage.Binding",
                "Rank {0} · source {1} · snapshot {2}",
                rank.Rank,
                rank.SourceId,
                ShortDigest(state.SnapshotDigest)),
            NativeTheme.Muted);
        binding.AutomationId = "creation-prerequisite-detail-binding";
        _technicalDetails.Add(binding);
        _body.Add(NativeTheme.Body(WizardStrings.Format("Common.Rank", "Rank {0}", rank.Rank), NativeTheme.Muted));

        if (string.Equals(
                _categoryId,
                CharacterCreationPriorityCategoryIds.Heritage,
                StringComparison.Ordinal))
        {
            AddHeritageOptions(state, rank);
        }
        else
        {
            AddTalentOptions(state, rank);
        }
        _body.Add(NativeTheme.TechnicalDetails(_technicalDetails, "creation-prerequisite-detail-diagnostics"));
    }

    private void AddHeritageOptions(
        CharacterCreationPrerequisiteState state,
        CharacterCreationPriorityOptionProjection rank)
    {
        long render = _renderGeneration;
        long appearance = CaptureAppearanceGeneration();
        IReadOnlyList<CharacterCreationPriorityHeritageOptionProjection> options =
            _draft.HeritageOptions(state, Coordinator.State);
        if (options.Count == 0)
        {
            AddBlockers([CharacterCreationPrerequisiteBlockers.AuthorityUnavailable]);
            return;
        }

        CharacterCreationPriorityHeritageOptionProjection? selected =
            _draft.SelectedHeritage(state, Coordinator.State);
        foreach (CharacterCreationPriorityHeritageOptionProjection option in options)
        {
            _technicalDetails.Add(NativeTheme.Body(JoinDetails(
                option.SelectionId,
                option.SourceAnchorIds.Count > 0
                    ? WizardStrings.Format(
                        "Common.Anchors",
                        "Anchors {0}",
                        string.Join(" · ", option.SourceAnchorIds))
                    : null,
                string.Join(" · ", option.Blockers)), NativeTheme.Muted));
        }

        if (_heritageMetatypeName is null)
        {
            if (options.Any(option => string.Equals(option.MetatypeName, "A.I.", StringComparison.Ordinal)
                    && option.Kind == CharacterCreationPriorityChildKinds.Metatype
                    && option.MetavariantSourceId is null && option.MetavariantName is null)
                && !options.Any(option => string.Equals(option.MetatypeName, "A.I.", StringComparison.Ordinal)
                    && option.IsEnabled && option.Blockers.Count == 0))
            {
                Label note = NativeTheme.Body(CreationFlowStrings.Get(
                    "Priority.Heritage.AiUnavailableNote",
                    "Data Trails lists A.I. at Heritage A, B and C. This wizard cannot create A.I. characters yet."),
                    NativeTheme.Muted);
                note.AutomationId = "creation-prerequisite-heritage-ai-unavailable-note";
                _body.Add(note);
            }

            // Drill into the family on this page. Only an exact Core leaf selects;
            // keeping one detail page lets selection return straight to the overview.
            foreach (var group in options.GroupBy(option => option.MetatypeName, StringComparer.Ordinal))
            {
                if (!group.Any(option => option.IsEnabled && option.Blockers.Count == 0
                        && HasHeritageChoiceEvidence(option)))
                    continue;

                bool isSelected = selected is not null
                    && string.Equals(selected.MetatypeName, group.Key, StringComparison.Ordinal);
                _body.Add(NativeTheme.NavigationRow(
                    MagicCatalogStrings.MetatypeName(group.Key),
                    isSelected ? JoinDetails(
                        HeritageTitle(selected!),
                        WizardStrings.Get("Priority.DetailPage.CurrentSelection", "Current selection")) : null,
                    () =>
                    {
                        if (IsCurrentSelection(render, appearance, rank))
                        {
                            _heritageMetatypeName = group.Key;
                            Refresh();
                        }
                        return Task.CompletedTask;
                    },
                    automationId: $"creation-prerequisite-heritage-option-metatype-{Token(group.Key)}"));
            }
            var blockedFamilies = options.GroupBy(option => option.MetatypeName, StringComparer.Ordinal)
                .Where(group => group.All(option => !option.IsEnabled || option.Blockers.Count != 0))
                .SelectMany(group => group.Where(HasHeritageChoiceEvidence)).ToArray();
            if (blockedFamilies.Length > 0)
            {
                Button explain = NativeTheme.SecondaryButton(CreationFlowStrings.Get(
                    "Priority.Heritage.Rook.BlockedFamilies", "Ask Rook · Explain unavailable families"));
                explain.AutomationId = "creation-heritage-blocked-families-rook";
                VerticalStackLayout answer = new() { Spacing = 8, IsVisible = false,
                    AutomationId = "creation-heritage-blocked-families-answer" };
                explain.Clicked += (_, _) =>
                {
                    if (!IsCurrentSelection(render, appearance, rank)) return;
                    if (answer.Children.Count == 0)
                    {
                        foreach (var option in blockedFamilies)
                            answer.Add(NativeTheme.Body(ExplainHeritageChoice(option, options)));
                    }
                    answer.IsVisible = !answer.IsVisible;
                };
                _body.Add(explain);
                _body.Add(answer);
            }
            if (!options.Any(option => option.IsEnabled && option.Blockers.Count == 0))
                AddBlockers([CharacterCreationPrerequisiteBlockers.AuthorityUnavailable]);
            return;
        }

        Button families = NativeTheme.SecondaryButton(
            WizardStrings.Get("Priority.DetailPage.ChooseHeritage", "Choose heritage"));
        families.AutomationId = "creation-prerequisite-heritage-metatypes";
        families.Clicked += (_, _) =>
        {
            if (!IsCurrentSelection(render, appearance, rank)) return;
            _heritageMetatypeName = null;
            Refresh();
        };
        _body.Add(families);

        CharacterCreationPriorityHeritageOptionProjection[] leaves = options
            .Where(option => string.Equals(option.MetatypeName, _heritageMetatypeName, StringComparison.Ordinal))
            .ToArray();
        if (string.Equals(_heritageMetatypeName, "Elf", StringComparison.Ordinal)
            && leaves.Any(option => option.Kind == CharacterCreationPriorityChildKinds.Metatype
                && option.MetavariantSourceId is null && option.MetavariantName is null
                && option.IsEnabled && option.Blockers.Count == 0)
            && leaves.Any(option => option.Kind == CharacterCreationPriorityChildKinds.Metavariant
                && (!option.IsEnabled || option.Blockers.Count != 0))
            && !leaves.Any(option => option.Kind == CharacterCreationPriorityChildKinds.Metavariant
                && option.IsEnabled && option.Blockers.Count == 0))
        {
            Label note = NativeTheme.Body(CreationFlowStrings.Get(
                "Priority.Heritage.ElfVariantsUnavailableNote",
                "Standard Elf is available. The listed Elf variants are unavailable in this draft."),
                NativeTheme.Muted);
            note.AutomationId = "creation-prerequisite-heritage-elf-variants-unavailable-note";
            _body.Add(note);
        }
        if (leaves.Any(HasHeritageChoiceEvidence))
        {
            // The rank can be an unsaved draft. Explain the same typed leaves the picker uses.
            Button ask = NativeTheme.SecondaryButton(CreationFlowStrings.Get(
                "Priority.Heritage.Rook.Ask", "Ask Rook · Why these choices?"));
            ask.AutomationId = "creation-heritage-ask-rook";
            VerticalStackLayout answer = new() { Spacing = 8, IsVisible = false };
            answer.AutomationId = "creation-heritage-rook-answer";
            ask.Clicked += (_, _) =>
            {
                if (!IsCurrentSelection(render, appearance, rank)) return;
                if (answer.Children.Count == 0)
                {
                    answer.Add(NativeTheme.FieldLabel(CreationFlowStrings.Format(
                        "Priority.Heritage.Rook.Heading", "Rook · Heritage {0} · {1}",
                        rank.Rank, MagicCatalogStrings.MetatypeName(leaves[0].MetatypeName))));
                    foreach (var leaf in leaves.Where(HasHeritageChoiceEvidence))
                        answer.Add(NativeTheme.Body(ExplainHeritageChoice(leaf, options)));
                    if (!leaves.Any(leaf => leaf.Kind == CharacterCreationPriorityChildKinds.Metavariant))
                        answer.Add(NativeTheme.Body(CreationFlowStrings.Get(
                            "Priority.Heritage.Rook.NoVariants",
                            "This draft lists no variants for this family. I can’t tell whether another rank would offer any.")));
                }
                answer.IsVisible = !answer.IsVisible;
            };
            _body.Add(ask);
            _body.Add(answer);
        }

        foreach (CharacterCreationPriorityHeritageOptionProjection option in leaves)
        {
            // Keep Core's rejected choices in diagnostics, not in the selectable list.
            // Selection and save still revalidate the original authority projection.
            if (!option.IsEnabled || option.Blockers.Count != 0 || !HasHeritageChoiceEvidence(option))
                continue;

            bool isSelected = selected is not null
                              && string.Equals(
                                  selected.SelectionId,
                                  option.SelectionId,
                                  StringComparison.Ordinal);
            string title = HeritageTitle(option);
            string detail = JoinDetails(
                isSelected ? WizardStrings.Get("Priority.DetailPage.CurrentSelection", "Current selection") : null,
                WizardStrings.PriorityHeritageKind(
                    option.Kind,
                    RunnerSessionCoordinator.HumanizeId(option.Kind)),
                WizardStrings.Format(
                    "Common.SpecialAttributePoints",
                    "Special Attribute points {0}",
                    option.SpecialAttributePoints.ToString(CultureInfo.InvariantCulture)),
                WizardStrings.Format(
                    "Priority.DetailPage.Karma",
                    "Karma {0}",
                    option.KarmaCost.ToString(CultureInfo.InvariantCulture)),
                option.HalvesNormalAttributePoints
                    ? WizardStrings.Get("Priority.DetailPage.HalvesAttributes", "Halves normal Attribute points")
                    : null,
                ChoiceBlockerDetails(option.Blockers));
            _body.Add(NativeTheme.NavigationRow(
                title,
                detail,
                () => IsCurrentSelection(render, appearance, rank)
                    ? SelectHeritageAsync(state, option.SelectionId) : Task.CompletedTask,
                option.IsEnabled && option.Blockers.Count == 0,
                $"creation-prerequisite-heritage-option-{Token(option.SelectionId)}"));
        }
        if (!leaves.Any(option => option.IsEnabled && option.Blockers.Count == 0))
            AddBlockers([CharacterCreationPrerequisiteBlockers.AuthorityUnavailable]);
    }

    internal static bool HasHeritageChoiceEvidence(CharacterCreationPriorityHeritageOptionProjection option)
        => CreationPrerequisitePhoneAuthority.IsExactHeritageOption(option);

    internal static string ExplainHeritageChoice(
        CharacterCreationPriorityHeritageOptionProjection option,
        IReadOnlyList<CharacterCreationPriorityHeritageOptionProjection> options)
    {
        string title = option.Kind == CharacterCreationPriorityChildKinds.Metavariant
            && string.IsNullOrWhiteSpace(option.MetavariantName)
            ? CreationFlowStrings.Get("Priority.Heritage.Rook.Unnamed", "Unnamed variant")
            : HeritageTitle(option);
        if (string.IsNullOrWhiteSpace(option.SelectionId)
            || options.Count(row => row.SelectionId == option.SelectionId) != 1)
            return JoinDetails(title, CreationFlowStrings.Get("Priority.Heritage.Rook.Duplicate",
                "I can’t identify this choice uniquely. Reopen Heritage before choosing."));

        if (!option.IsEnabled || option.Blockers.Count != 0 || !HasHeritageChoiceEvidence(option))
        {
            // A missing projection or unknown blocker is not evidence that the rank is too low.
            string[] reasons = option.Blockers.Select(CreationFlowStrings.KnownPrerequisiteChoiceBlocker)
                .OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
            if (option.Blockers.Any(code => CreationFlowStrings.KnownPrerequisiteChoiceBlocker(code) is null))
                reasons = [.. reasons, CreationFlowStrings.Get("Priority.Heritage.Rook.UnknownRestriction",
                    "The current rules supply a restriction that I can’t explain here.")];
            return JoinDetails(title, option.Blockers.Count == 0
                ? CreationFlowStrings.Get("Priority.Heritage.Rook.Unclear",
                    "Unavailable here. The current rules give no specific reason.")
                : string.Join(" ", reasons));
        }

        return JoinDetails(title, CreationFlowStrings.Format("Priority.Heritage.Rook.Available",
                "Available for this rank. Special Attribute points {0} · Karma {1}",
                option.SpecialAttributePoints, option.KarmaCost),
            option.HalvesNormalAttributePoints
                ? CreationFlowStrings.Get("Priority.Heritage.Rook.Half", "Normal Attribute points are halved.")
                : null);
    }

    private static string HeritageTitle(CharacterCreationPriorityHeritageOptionProjection option)
        => string.IsNullOrWhiteSpace(option.MetavariantName)
            ? MagicCatalogStrings.MetatypeName(option.MetatypeName)
            : JoinDetails(MagicCatalogStrings.MetatypeName(option.MetatypeName), option.MetavariantName);

    private void AddTalentOptions(
        CharacterCreationPrerequisiteState state,
        CharacterCreationPriorityOptionProjection rank)
    {
        long render = _renderGeneration;
        long appearance = CaptureAppearanceGeneration();
        IReadOnlyList<CharacterCreationPriorityTalentOptionProjection> options =
            _draft.TalentOptions(state, Coordinator.State);
        if (options.Count == 0)
        {
            AddBlockers([CharacterCreationPrerequisiteBlockers.AuthorityUnavailable]);
            return;
        }

        CharacterCreationPriorityTalentOptionProjection? selected =
            _draft.SelectedTalent(state, Coordinator.State);
        foreach (CharacterCreationPriorityTalentOptionProjection option in options)
        {
            bool isSelected = selected is not null
                              && string.Equals(
                                  selected.SelectionId,
                                  option.SelectionId,
                                  StringComparison.Ordinal);
            IReadOnlyList<string> grantBlockers =
                CreationPrerequisitePhoneAuthority.TalentGrantAuthorityBlockers(option);
            int selectedGrantCount = isSelected
                ? option.ActiveSkillGrant is not null
                    ? _draft.TalentActiveSkillSelectionIds(state, Coordinator.State).Count
                    : _draft.TalentSkillGroupSelectionIds(state, Coordinator.State).Count
                : 0;
            int? requiredGrantCount = option.ActiveSkillGrant?.Quantity
                                      ?? option.SkillGroupGrant?.Quantity;
            string detail = JoinDetails(
                isSelected ? WizardStrings.Get("Priority.DetailPage.CurrentSelection", "Current selection") : null,
                option.Value,
                WizardStrings.Format(
                    "Common.SpecialAttributePoints",
                    "Special Attribute points {0}",
                    option.SpecialAttributePoints.ToString(CultureInfo.InvariantCulture)),
                option.GrantedQualities.Count > 0
                    ? WizardStrings.Format(
                        "Priority.DetailPage.GrantedQualities",
                        "Granted qualities {0}",
                        string.Join(" · ", option.GrantedQualities))
                    : null,
                option.ActiveSkillGrant is { } activeGrant
                    ? WizardStrings.Format(
                        "Priority.DetailPage.ChooseActiveSkills",
                        "Choose {0} active skills at rating {1}",
                        activeGrant.Quantity.ToString(CultureInfo.InvariantCulture),
                        activeGrant.BaseRating.ToString(CultureInfo.InvariantCulture))
                    : option.SkillGroupGrant is { } groupGrant
                        ? WizardStrings.Format(
                            "Priority.DetailPage.ChooseSkillGroups",
                            "Choose {0} skill groups at rating {1}",
                            groupGrant.Quantity.ToString(CultureInfo.InvariantCulture),
                            groupGrant.BaseRating.ToString(CultureInfo.InvariantCulture))
                        : null,
                requiredGrantCount is int required
                    ? WizardStrings.Format(
                        "Priority.DetailPage.GrantProgress",
                        "Grant progress {0} / {1}",
                        selectedGrantCount.ToString(CultureInfo.InvariantCulture),
                        required.ToString(CultureInfo.InvariantCulture))
                    : null,
                ChoiceBlockerDetails(grantBlockers),
                ChoiceBlockerDetails(option.Blockers));
            _technicalDetails.Add(NativeTheme.Body(JoinDetails(
                option.SelectionId,
                option.SourceAnchorIds.Count > 0
                    ? WizardStrings.Format(
                        "Common.Anchors",
                        "Anchors {0}",
                        string.Join(" · ", option.SourceAnchorIds))
                    : null,
                string.Join(" · ", option.Blockers.Concat(grantBlockers))), NativeTheme.Muted));
            _body.Add(NativeTheme.NavigationRow(
                MagicCatalogStrings.TalentName(option.Name),
                detail,
                () => IsCurrentSelection(render, appearance, rank)
                    ? SelectTalentAsync(state, option.SelectionId) : Task.CompletedTask,
                option.IsEnabled && option.Blockers.Count == 0 && grantBlockers.Count == 0,
                $"creation-prerequisite-talent-option-{Token(option.SelectionId)}"));
        }
    }

    private async Task SelectHeritageAsync(
        CharacterCreationPrerequisiteState state,
        string selectionId)
    {
        if (!_draft.TrySelectHeritage(state, Coordinator.State, selectionId))
        {
            Refresh();
            return;
        }
        await Navigation.PopAsync(animated: false);
    }

    private async Task SelectTalentAsync(
        CharacterCreationPrerequisiteState state,
        string selectionId)
    {
        if (!_draft.TrySelectTalent(state, Coordinator.State, selectionId))
        {
            Refresh();
            return;
        }
        CharacterCreationPriorityTalentOptionProjection? selected =
            _draft.SelectedTalent(state, Coordinator.State);
        if (selected?.ActiveSkillGrant is not null || selected?.SkillGroupGrant is not null)
        {
            await Navigation.PushAsync(new CreationTalentSkillGrantPage(
                Coordinator,
                _draft,
                state,
                selectionId));
            return;
        }
        await Navigation.PopAsync(animated: false);
    }

    private bool IsCurrentSelection(
        long render,
        long appearance,
        CharacterCreationPriorityOptionProjection rank)
        => render == _renderGeneration && IsCurrentAppearanceGeneration(appearance)
           && Navigation.ModalStack.Count == 0
           && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
           && Coordinator.IsCreationPrerequisiteStateCurrent(_state)
           && _draft.SelectedOption(_state, Coordinator.State, _categoryId) is { } current
           && string.Equals(current.Rank, rank.Rank, StringComparison.Ordinal)
           && string.Equals(current.SourceId, rank.SourceId, StringComparison.Ordinal);

    private void AddBlockers(IReadOnlyList<string> blockers)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(WizardStrings.Get("Common.Blockers", "Blockers")));
        foreach (string blocker in blockers.Where(static value => !string.IsNullOrWhiteSpace(value)))
            card.Add(NativeTheme.Body(blocker, NativeTheme.Danger));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "creation-prerequisite-detail-blockers";
        _body.Add(border);
    }

    private static string ShortDigest(string digest)
        => string.IsNullOrWhiteSpace(digest)
            ? WizardStrings.Get("Common.Unavailable", "unavailable")
            : digest[..Math.Min(12, digest.Length)];

    private static string ChoiceBlockerDetails(IReadOnlyList<string> blockers)
        => string.Join(" · ", blockers.Select(CreationFlowStrings.PrerequisiteChoiceBlocker)
            .Distinct(StringComparer.Ordinal));

    private static string JoinDetails(params string?[] parts)
        => string.Join(
            " · ",
            parts.Where(static part => !string.IsNullOrWhiteSpace(part)).Select(static part => part!));

    private static string Token(string value)
        => new(value.Trim().ToLowerInvariant().Select(character =>
            char.IsLetterOrDigit(character) ? character : '-').ToArray());
}
