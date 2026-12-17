using System.Globalization;
using Chummer.Contracts.Characters;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
using Chummer.Android.Proof;
#endif

namespace Chummer.Android.Native;

/// <summary>
/// Phone-only Priority/Sum-to-Ten prerequisite stage. The page stores typed projected selections;
/// Core evaluates and persists the revision-bound draft.
/// </summary>
public sealed class CreationPrerequisitePage : NativePageBase
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private readonly ActivityIndicator _loading = new()
    {
        AutomationId = "creation-prerequisite-loading",
        HeightRequest = 24
    };
    private readonly Label _loadingStatus = NativeTheme.Body(
        WizardStrings.Get("Priority.LoadingChoices", "Loading choices…"), NativeTheme.Muted);
    private bool _choiceNavigationPending;
    private readonly CreationPrerequisitePhoneDraft _draft = new();
    private VerticalStackLayout _technicalDetails = new() { Spacing = 6 };
    private CharacterCreationPrerequisiteState _revalidationAuthority;
    private CharacterCreationPrerequisiteState? _dashboardAuthority;
    private CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>? _appearanceFailure;
    private long _renderGeneration;
    private IReadOnlyList<string> _prepareBlockers = [];
#if CHUMMER_API36_PROOF_INSTRUMENTATION
    private CharacterCreationPrerequisiteState? _latestApi36ProofReadyState;
    private bool _api36ProofRouteAppeared;
    private bool _api36ProofAttachmentPublished;
#endif

    public CreationPrerequisitePage(
        RunnerSessionCoordinator coordinator,
        CharacterCreationPrerequisiteState dashboardAuthority) : base(coordinator)
    {
        _revalidationAuthority = _dashboardAuthority = dashboardAuthority
            ?? throw new ArgumentNullException(nameof(dashboardAuthority));
        Title = WizardStrings.Get("Priority.PageTitle", "Priorities");
        AutomationId = "creation-prerequisite-page";
        _loadingStatus.AutomationId = "creation-prerequisite-loading-status";
        Content = new ScrollView { Content = _body };
        _body.IsEnabled = false;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        Loaded += OnApi36ProofLoaded;
#endif
    }

    protected override void OnAppearing()
    {
        // A returned page still contains callbacks from its preceding appearance.
        // Keep those controls inert until fresh owner-bound revalidation renders
        // this appearance; a failed preparation must not revive cached authority.
        _body.IsEnabled = false;
        _dashboardAuthority = null;
        _appearanceFailure = null;
        // Retain the disabled parents of old callbacks until Refresh retires
        // them, while collapsing their content to keep loading visible on return.
        foreach (View child in _body.Children.OfType<View>()) child.IsVisible = false;
        if (!_body.Children.Contains(_loading)) _body.Children.Insert(0, _loading);
        if (!_body.Children.Contains(_loadingStatus)) _body.Children.Insert(1, _loadingStatus);
        _loading.IsVisible = _loadingStatus.IsVisible = true;
        _loading.IsRunning = true;
        base.OnAppearing();
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        // NativePageBase may refresh synchronously before its first incomplete await, or later
        // after initialization. Retain the route, Loaded, and ready-state signals so every
        // lifecycle order reaches the same exact attachment gate.
        _api36ProofRouteAppeared = true;
        TryPublishApi36AttachmentProof();
#endif
    }

#if CHUMMER_API36_PROOF_INSTRUMENTATION
    protected override void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        // Loaded, OnAppearing, and Refresh can all complete before PushAsync has
        // made this page the exact top navigation entry. NavigatedTo supplies the
        // deterministic post-attachment edge; the exact guard below still owns
        // every authority and cardinality decision.
        TryPublishApi36AttachmentProof();
    }
#endif

    protected override void OnDisappearing()
    {
        _body.IsEnabled = false;
        _dashboardAuthority = null;
        _appearanceFailure = null;
        _loading.IsRunning = false;
        _body.Children.Remove(_loading);
        _body.Children.Remove(_loadingStatus);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        _api36ProofRouteAppeared = false;
        _latestApi36ProofReadyState = null;
        _api36ProofAttachmentPublished = false;
#endif
        base.OnDisappearing();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        long appearance = CaptureAppearanceGeneration();
        try
        {
            // A rank selection returns here through PopAsync. Give the loading
            // surface a render turn before synchronous revalidation work starts.
            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            var loaded = await Coordinator.RevalidateCreationPrerequisiteAsync(_revalidationAuthority, cancellationToken,
                () => IsCurrentAppearanceGeneration(appearance));
            if (!IsCurrentAppearanceGeneration(appearance))
                return;

            CharacterCreationPrerequisiteState? current = null;
            CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>? failure = null;
            if (!string.Equals(loaded.Outcome, CharacterCreationFoundationOutcomes.Success, StringComparison.Ordinal))
                failure = CaptureAppearanceFailure(loaded.Outcome, loaded.Blockers);
            else if (loaded.Value is not { } loadedState)
                failure = CaptureAppearanceFailure(CharacterCreationFoundationOutcomes.Blocked,
                    [CharacterCreationPrerequisiteBlockers.AuthorityUnavailable]);
            else if (!Coordinator.IsCreationPrerequisiteStateCurrent(loadedState))
                failure = CaptureAppearanceFailure(CharacterCreationFoundationOutcomes.Conflict,
                    [CharacterCreationPrerequisiteBlockers.StaleWorkspaceRevision]);
            else
                current = loadedState;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            if (AndroidE2EAuthority.Enabled && current is { } proofState)
            {
                // Confirmation reloads the presenter, which invalidates its diagnostic
                // workspace snapshot. Revalidation alone does not recapture that
                // snapshot. Read the actual current bytes before publishing this
                // appearance; never synthesize proof from the retained page state.
                if (!CreationResourcesPhoneAuthority.TryNormalizeRawCharacterXmlSha256(
                        proofState.Binding.RawCharacterXmlDigest,
                        out string expectedPayloadSha256))
                {
                    current = null;
                    failure = CaptureAppearanceFailure(CharacterCreationFoundationOutcomes.Blocked,
                        ["creation-prerequisite-proof-raw-digest-invalid"]);
                }
                else
                {
                    NativeWorkspaceAuthoritySnapshot? proofAuthority =
                        await Coordinator.RefreshApi36ProofWorkspaceAuthorityAsync(
                            proofState.Binding.WorkspaceId,
                            proofState.Binding.ContentRevision,
                            proofState.Binding.SavedRevision,
                            expectedPayloadSha256,
                            cancellationToken);
                    if (proofAuthority is null)
                    {
                        current = null;
                        failure = CaptureAppearanceFailure(CharacterCreationFoundationOutcomes.Blocked,
                            ["creation-prerequisite-proof-workspace-capture-unavailable"]);
                    }
                }
            }
#endif
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentAppearanceGeneration(appearance))
                return;
            if (current is { } state)
            {
                if (!Coordinator.IsCreationPrerequisiteStateCurrent(state))
                {
                    current = null;
                    failure = CaptureAppearanceFailure(CharacterCreationFoundationOutcomes.Conflict,
                        [CharacterCreationPrerequisiteBlockers.StaleWorkspaceRevision]);
                }
                else if (!CreationPrerequisitePhoneAuthority.IsReady(state, Coordinator.State))
                {
                    current = null;
                    failure = RuleAuthorityNotReady(state);
                }
            }
            _dashboardAuthority = current;
            _appearanceFailure = failure;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (IsCurrentAppearanceGeneration(appearance))
            {
                _dashboardAuthority = null;
                _appearanceFailure = CaptureAppearanceFailure(CharacterCreationFoundationOutcomes.Blocked,
                    ["creation-prerequisite-appearance-load-failed"]);
            }
            // NativePageBase still owns the exception alert. The page records only
            // a safe failure code, never exception text, document bytes or owner data.
            throw;
        }
    }

    private static CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>
        CaptureAppearanceFailure(string outcome, IEnumerable<string> blockers)
        => new(outcome, null, Array.AsReadOnly(blockers.ToArray()));

    private static CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>
        RuleAuthorityNotReady(CharacterCreationPrerequisiteState state)
        => CaptureAppearanceFailure(CharacterCreationFoundationOutcomes.Blocked,
            new[] { "creation-prerequisite-rule-authority-not-ready" }
                .Concat(state.Blockers)
                .Concat(state.Authority.Blockers)
                .Concat(state.CreationKarmaBudget.Blockers)
                .Distinct(StringComparer.Ordinal));

    protected override void Refresh()
    {
        _body.IsEnabled = false;
        _loading.IsRunning = false;
        _renderGeneration++;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        _api36ProofAttachmentPublished = false;
        _latestApi36ProofReadyState = null;
#endif
        _body.Clear();
        _technicalDetails = new() { Spacing = 6 };
        _body.Add(NativeTheme.Title(WizardStrings.Get("Priority.Heading", "Priority / Sum-to-Ten")));
        CharacterCreationFoundationResult<CharacterCreationPrerequisiteState> load =
            ResolveCurrentAuthority();
        if (!string.Equals(
                load.Outcome,
                CharacterCreationFoundationOutcomes.Success,
                StringComparison.Ordinal)
            || load.Value is not { } state)
        {
            AddBlockers(
                WizardStrings.Get("Priority.AuthorityUnavailable", "Creation prerequisite authority unavailable"),
                load.Blockers.Count > 0 ? load.Blockers : [load.Outcome],
                "creation-prerequisite-unavailable");
            return;
        }

        _draft.Bind(state, Coordinator.State);
        // Keep player choices above diagnostic details. The latter retain the
        // same exact values and automation anchors in an explicit disclosure.
        AddMethod(state);
        AddBinding(state);
        AddCreationKarma(state.CreationKarmaBudget);
        if (state.PendingDraft is { } pending)
            AddPendingDraft(pending);

        if (!CreationPrerequisitePhoneAuthority.IsReady(state, Coordinator.State))
        {
            AddBlockers(
                WizardStrings.Get("Priority.AuthorityBlocked", "Creation prerequisite authority blocked"),
                state.Blockers
                    .Concat(state.Authority.Blockers)
                    .Concat(state.CreationKarmaBudget.Blockers)
                    .DefaultIfEmpty(CharacterCreationPrerequisiteBlockers.AuthorityUnavailable)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray(),
                "creation-prerequisite-blockers");
            AddAttributesGate(state, _draft.BaseNormalAttributePoints(state, Coordinator.State));
            return;
        }

        AddCategories(state);
        AddRawAttributeGrant(state);
        AddSourceAuthority(state);
        if (_prepareBlockers.Count > 0)
            AddBlockers(
                WizardStrings.Get("Common.PreviewBlockers", "Preview blockers"),
                _prepareBlockers,
                "creation-prerequisite-preview-blockers");
        AddActions(state);
        _body.Add(NativeTheme.TechnicalDetails(_technicalDetails, "creation-prerequisite-details"));
        _body.IsEnabled = IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())
            && Coordinator.IsCreationPrerequisiteStateCurrent(state);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        _latestApi36ProofReadyState = state;
        TryPublishApi36AttachmentProof();
#endif
    }

    private CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>
        ResolveCurrentAuthority()
    {
        if (_dashboardAuthority is { } authority
            && Coordinator.IsCreationPrerequisiteStateCurrent(authority)
            && CreationPrerequisitePhoneAuthority.IsReady(authority, Coordinator.State))
        {
            return new CharacterCreationFoundationResult<CharacterCreationPrerequisiteState>(
                CharacterCreationFoundationOutcomes.Success,
                authority,
                []);
        }

        // Refresh only renders this page's issued authority. Appearance performs
        // bounded asynchronous revalidation; another owner's cache is never a fallback.
        if (_appearanceFailure is { } failure)
            return failure;
        if (_dashboardAuthority is { } unavailable)
            return Coordinator.IsCreationPrerequisiteStateCurrent(unavailable)
                ? RuleAuthorityNotReady(unavailable)
                : CaptureAppearanceFailure(CharacterCreationFoundationOutcomes.Conflict,
                    [CharacterCreationPrerequisiteBlockers.StaleWorkspaceRevision]);
        return CaptureAppearanceFailure(CharacterCreationFoundationOutcomes.Blocked,
            [CharacterCreationPrerequisiteBlockers.AuthorityUnavailable]);
    }

#if CHUMMER_API36_PROOF_INSTRUMENTATION
    private void OnApi36ProofLoaded(object? sender, EventArgs args)
    {
        TryPublishApi36AttachmentProof();
    }

    private void TryPublishApi36AttachmentProof()
    {
        IReadOnlyList<Page> navigationStack = Navigation.NavigationStack;
        if (_api36ProofAttachmentPublished
            || !_api36ProofRouteAppeared
            || !_body.IsEnabled
            || !IsLoaded
            || Handler is null
            || Window is null
            || navigationStack.Count < 2
            || !ReferenceEquals(navigationStack[^1], this)
            || navigationStack.Count(candidate => ReferenceEquals(candidate, this)) != 1
            || _latestApi36ProofReadyState is not { } state
            || !Coordinator.IsCreationPrerequisiteStateCurrent(state)
            || !CreationPrerequisitePhoneAuthority.IsReady(state, Coordinator.State))
        {
            return;
        }

        if (Api36ProofStatePublisher.TryPublishCreationPrerequisiteAttachment(
                this,
                Coordinator,
                state.Binding.WorkspaceId.Value,
                state.Binding.ContentRevision,
                state.Binding.SavedRevision,
                state.Binding.RawCharacterXmlDigest,
                state.SnapshotDigest,
                prerequisiteAuthorityReady: true))
        {
            _api36ProofAttachmentPublished = true;
        }
    }
#endif

    private void AddBinding(CharacterCreationPrerequisiteState state)
    {
        Label binding = NativeTheme.Body(
            WizardStrings.Format(
                "Priority.Binding",
                "Revision {0} · saved {1} · snapshot {2} · authority {3}",
                state.Binding.ContentRevision,
                state.Binding.SavedRevision,
                ShortDigest(state.SnapshotDigest),
                ShortDigest(state.Binding.AuthorityDigest)),
            NativeTheme.Muted);
        binding.AutomationId = "creation-prerequisite-binding";
        _technicalDetails.Add(binding);
        AddDigestBinding(
            "creation-prerequisite-snapshot-digest",
            state.SnapshotDigest);
        AddDigestBinding(
            "creation-prerequisite-raw-character-xml-digest",
            state.Binding.RawCharacterXmlDigest);
        AddDigestBinding(
            "creation-prerequisite-auxiliary-state-digest",
            state.Binding.AuxiliaryStateDigest);
        AddDigestBinding(
            "creation-prerequisite-authority-digest",
            state.Binding.AuthorityDigest);
    }

    private void AddDigestBinding(string automationId, string digest)
    {
        Label label = NativeTheme.Body(digest, NativeTheme.Muted);
        label.AutomationId = automationId;
        _technicalDetails.Add(label);
    }

    private void AddCreationKarma(CharacterCreationBudgetState budget)
    {
        string total = FormatBudget(budget.Total, budget.Unit);
        string used = FormatBudget(budget.Used, budget.Unit);
        string remaining = FormatBudget(budget.Remaining, budget.Unit);
        VerticalStackLayout card = new() { Spacing = 7 };
        card.Add(NativeTheme.Eyebrow(WizardStrings.Get("Priority.Karma.Heading", "Global Creation Karma")));
        _technicalDetails.Add(NativeTheme.Metric(WizardStrings.Get("Priority.Karma.BudgetId", "Budget ID"), budget.BudgetId));
        card.Add(NativeTheme.Metric(WizardStrings.Get("Common.Total", "Total"), total));
        card.Add(NativeTheme.Metric(WizardStrings.Get("Common.Used", "Used"), used));
        card.Add(NativeTheme.Metric(WizardStrings.Get("Common.Remaining", "Remaining"), remaining));
        if (!budget.IsExact)
            card.Add(NativeTheme.Body(WizardStrings.Get("Priority.Karma.Inexact", "Budget is not exact"), NativeTheme.Danger));
        foreach (string blocker in budget.Blockers)
            card.Add(NativeTheme.Body(blocker, NativeTheme.Danger));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "creation-prerequisite-karma-budget";
        SemanticProperties.SetDescription(
            border,
            WizardStrings.Format(
                "Priority.Karma.Semantic",
                "Global Creation Karma. Total {0}. Used {1}. Remaining {2}.",
                total,
                used,
                remaining));
        _body.Add(border);
    }

    private void AddMethod(CharacterCreationPrerequisiteState state)
    {
        VerticalStackLayout card = new() { Spacing = 7 };
        card.Add(NativeTheme.Title(
            string.Equals(
                state.BuildMethod,
                CharacterCreationBuildMethods.SumToTen,
                StringComparison.Ordinal)
                ? WizardStrings.Get("Priority.SumToTen", "Sum-to-Ten")
                : string.Equals(
                    state.BuildMethod,
                    CharacterCreationBuildMethods.Priority,
                    StringComparison.Ordinal)
                    ? WizardStrings.Get("Priority.Priority", "Priority")
                    : state.BuildMethod,
            21));
        _technicalDetails.Add(NativeTheme.Metric(WizardStrings.Get("Priority.Method.SettingsProfile", "Settings profile"), state.Authority.SettingsProfileId));
        _technicalDetails.Add(NativeTheme.Metric(WizardStrings.Get("Priority.Method.PriorityTable", "Priority table"), state.Authority.PriorityTable));
        if (string.Equals(
                state.BuildMethod,
                CharacterCreationBuildMethods.Priority,
                StringComparison.Ordinal))
        {
            card.Add(NativeTheme.Metric(
                WizardStrings.Get("Priority.Method.RequiredProfile", "Required ranks"),
                string.Join(" · ", state.Authority.PriorityArray)));
        }
        else
        {
            int used = _draft.SumToTenUsed(state, Coordinator.State) ?? 0;
            card.Add(NativeTheme.Metric(
                WizardStrings.Get("Priority.SumToTen", "Sum-to-Ten"),
                $"{used.ToString(CultureInfo.InvariantCulture)} / "
                + (state.Authority.SumToTenTarget?.ToString(CultureInfo.InvariantCulture) ?? "—")));
            card.Add(NativeTheme.Body(
                WizardStrings.Get(
                    "Priority.Method.RepeatedRanks",
                    "Ranks can repeat if you can still reach the target total."),
                NativeTheme.Muted));
        }
        Border border = NativeTheme.Card(card);
        border.AutomationId = "creation-prerequisite-method";
        SemanticProperties.SetDescription(border, state.BuildMethod);
        _body.Add(NativeAuthoritySemantics.Overlay(
            border,
            NativeAuthoritySemantics.Identifier(
                "creation-prerequisite-build-method-id",
                state.BuildMethod)));
    }

    private void AddPendingDraft(CharacterCreationPrerequisiteDraft pending)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(WizardStrings.Get("Priority.Draft.Resumed", "Saved draft")));
        card.Add(NativeTheme.Metric(
            WizardStrings.Get("Priority.Draft.Revision", "Draft revision"),
            pending.DraftRevision.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(WizardStrings.Get("Priority.Draft.Digest", "Draft digest"), ShortDigest(pending.DraftDigest)));
        Label fullDraftDigest = NativeTheme.Body(pending.DraftDigest, NativeTheme.Muted);
        fullDraftDigest.AutomationId = "creation-prerequisite-pending-draft-digest";
        card.Add(fullDraftDigest);
        card.Add(NativeTheme.Metric(
            WizardStrings.Get("Priority.Draft.BaseRevision", "Base revision"),
            pending.BaseContentRevision.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Body(
            WizardStrings.Get(
                "Priority.Draft.Restored",
                "Your draft choices have been restored."),
            NativeTheme.Muted));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "creation-prerequisite-pending-draft";
        _technicalDetails.Add(border);
    }

    private void AddCategories(CharacterCreationPrerequisiteState state)
    {
        long render = _renderGeneration;
        long appearance = CaptureAppearanceGeneration();
        _body.Add(NativeTheme.Eyebrow(WizardStrings.Get("Priority.Categories.Heading", "Choose your priorities")));
        for (int index = 0; index < CharacterCreationPriorityCategoryIds.Ordered.Count; index++)
        {
            string category = CharacterCreationPriorityCategoryIds.Ordered[index];
            CharacterCreationPriorityOptionProjection? selected =
                _draft.SelectedOption(state, Coordinator.State, category);
            string projectedLabel = state.Authority.Options
                .Where(option => string.Equals(option.CategoryId, category, StringComparison.Ordinal))
                .Select(option => option.CategoryName)
                .Distinct(StringComparer.Ordinal)
                .Single();
            string label = WizardStrings.PriorityCategory(category, projectedLabel);
            string detail = selected is null
                ? WizardStrings.Format(
                    "Priority.Categories.SelectRank",
                    "{0}. Choose a rank",
                    index + 1)
                : JoinDetails(
                    WizardStrings.Format("Priority.Categories.Rank", "{0}. Rank {1}", index + 1, selected.Rank),
                    MagicCatalogStrings.OptionName("priority-rank", selected.SourceId, selected.Label),
                    string.Equals(
                        category,
                        CharacterCreationPriorityCategoryIds.Attributes,
                        StringComparison.Ordinal)
                        ? WizardStrings.Format(
                            "Priority.Categories.RawGrantInline",
                            "base points {0}",
                            selected.BaseNormalAttributePoints?.ToString(CultureInfo.InvariantCulture))
                        : null);
            var automatic = CreationPrerequisitePhoneDraft.SoleMundane(selected);
            bool showMundane = automatic is not null
                && _draft.SelectedTalent(state, Coordinator.State)?.SelectionId == automatic.SelectionId;
            if (showMundane)
                detail = JoinDetails(
                    WizardStrings.Format("Priority.Categories.Rank", "{0}. Rank {1}", index + 1, selected!.Rank),
                    MagicCatalogStrings.TalentName(automatic!.Name));
            _body.Add(ChoiceNavigationRow(
                state, render, appearance, label, detail,
                () => new CreationPriorityCategoryPage(Coordinator, _draft, state, category),
                automationId: $"creation-prerequisite-category-{Token(category)}",
                missingRequired: selected is null));

            if (string.Equals(
                    category,
                    CharacterCreationPriorityCategoryIds.Heritage,
                    StringComparison.Ordinal))
            {
                CharacterCreationPriorityHeritageOptionProjection? selectedHeritage =
                    _draft.SelectedHeritage(state, Coordinator.State);
                _body.Add(ChoiceNavigationRow(
                    state, render, appearance,
                    WizardStrings.Get("Priority.Heritage.Choice", "Choose Heritage"),
                    selectedHeritage is null
                        ? WizardStrings.Get(
                            "Priority.Heritage.Prompt",
                            "Choose a metatype or metavariant")
                        : JoinDetails(
                            MagicCatalogStrings.MetatypeName(selectedHeritage.MetatypeName),
                            selectedHeritage.MetavariantName),
                    () => new CreationPriorityDetailPage(Coordinator, _draft, state, category),
                    enabled: selected is not null,
                    automationId: "creation-prerequisite-heritage-selection",
                    missingRequired: selectedHeritage is null));
                if (selectedHeritage is not null)
                {
                    Label selectionId = NativeTheme.Body(
                        selectedHeritage.SelectionId,
                        NativeTheme.Muted);
                    selectionId.AutomationId =
                        "creation-prerequisite-heritage-selection-id";
                    _technicalDetails.Add(selectionId);
                }
            }
            else if (!showMundane && string.Equals(
                         category,
                         CharacterCreationPriorityCategoryIds.Talent,
                         StringComparison.Ordinal))
            {
                CharacterCreationPriorityTalentOptionProjection? selectedTalent =
                    _draft.SelectedTalent(state, Coordinator.State);
                bool missingTalentChoice = selectedTalent is null
                    || !CreationPrerequisitePhoneAuthority.TalentGrantSelectionsComplete(
                        selectedTalent,
                        _draft.TalentActiveSkillSelectionIds(state, Coordinator.State),
                        _draft.TalentSkillGroupSelectionIds(state, Coordinator.State));
                _body.Add(ChoiceNavigationRow(
                    state, render, appearance,
                    WizardStrings.Get("Priority.Talent.Choice", "Choose Talent"),
                    selectedTalent is null
                        ? WizardStrings.Get(
                            "Priority.Talent.Prompt",
                            "Choose a Talent and any required skills or skill groups")
                        : JoinDetails(
                            MagicCatalogStrings.TalentName(selectedTalent.Name),
                            selectedTalent.Value,
                            TalentGrantProgress(selectedTalent, state)),
                    () => new CreationPriorityDetailPage(Coordinator, _draft, state, category),
                    enabled: selected is not null,
                    automationId: "creation-prerequisite-talent-selection",
                    missingRequired: missingTalentChoice));
                if (selectedTalent is not null)
                {
                    Label selectionId = NativeTheme.Body(
                        selectedTalent.SelectionId,
                        NativeTheme.Muted);
                    selectionId.AutomationId =
                        "creation-prerequisite-talent-selection-id";
                    _technicalDetails.Add(selectionId);
                }
            }
        }
    }

    private void AddRawAttributeGrant(CharacterCreationPrerequisiteState state)
    {
        int? rawGrant = _draft.BaseNormalAttributePoints(state, Coordinator.State)
                        ?? state.BaseNormalAttributePoints;
        AddAttributesGate(state, rawGrant);
    }

    private void AddAttributesGate(CharacterCreationPrerequisiteState state, int? rawGrant)
    {
        string adjustmentReason = state.RequiresMetatypeAttributeAdjustment
            ? WizardStrings.Get(
                "Priority.Attributes.AdjustmentRequired",
                "Waiting for the metatype adjustment.")
            : state.CanEnterAttributes
                ? WizardStrings.Get(
                    "Priority.Attributes.NextStage",
                    "Allocate your points in Attributes.")
                : WizardStrings.Get(
                    "Priority.Attributes.NotEnabled",
                    "Finish choosing your priorities first.");
        string detail = JoinDetails(
            WizardStrings.Format(
                "Priority.Attributes.RawGrant",
                "Base points: {0}",
                rawGrant?.ToString(CultureInfo.InvariantCulture)
                ?? WizardStrings.Get("Common.NotSelected", "not selected")),
            state.EffectiveNormalAttributePoints is int effective
                ? WizardStrings.Format(
                    "Priority.Attributes.EffectiveGrant",
                    "After metatype adjustment: {0}",
                    effective.ToString(CultureInfo.InvariantCulture))
                : null,
            state.TotalSpecialAttributePoints is int special
                ? WizardStrings.Format(
                    "Priority.Attributes.SpecialPoints",
                    "Special Attribute points: {0}",
                    special.ToString(CultureInfo.InvariantCulture))
                : null,
            adjustmentReason,
            state.CanEnterAttributes
                ? WizardStrings.Get("Priority.Attributes.Complete", "Ready")
                : WizardStrings.Get("Priority.Attributes.Disabled", "Not ready yet"));
        Border row = NativeTheme.NavigationRow(
            WizardStrings.PriorityCategory(
                CharacterCreationPriorityCategoryIds.Attributes,
                "Attributes"),
            detail,
            () => Task.CompletedTask,
            enabled: false,
            automationId: state.CanEnterAttributes
                ? "creation-prerequisite-attributes-ready"
                : "creation-prerequisite-attributes-disabled");
        _body.Add(row);
    }

    private void AddSourceAuthority(CharacterCreationPrerequisiteState state)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(WizardStrings.Get("Priority.Source.Heading", "Source authority")));
        card.Add(SourceAuthorityMetric(
            WizardStrings.Get("Priority.Source.AuthorityDigest", "Authority digest"),
            state.Authority.AuthorityDigest,
            "creation-prerequisite-authority-digest"));
        card.Add(SourceAuthorityMetric(
            WizardStrings.Get("Priority.Source.ProfileInputs", "Profile inputs"),
            state.Authority.RawProfileInputsDigest,
            "creation-prerequisite-profile-inputs-digest"));
        card.Add(SourceAuthorityMetric(
            WizardStrings.Get("Priority.Source.PrioritiesXml", "Priorities XML"),
            state.Authority.RawPrioritiesXmlDigest,
            "creation-prerequisite-priorities-xml-digest"));
        foreach (string anchor in state.Authority.SourceAnchorIds)
            card.Add(NativeTheme.Body(
                WizardStrings.Format("Common.SourceAnchor", "Source anchor · {0}", anchor),
                NativeTheme.Muted));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "creation-prerequisite-source-authority";
        _technicalDetails.Add(border);
    }

    private static VerticalStackLayout SourceAuthorityMetric(
        string label,
        string value,
        string automationId)
    {
        Label labelView = NativeTheme.Body(label, NativeTheme.Muted);
        labelView.AutomationId = $"{automationId}-label";
        Label valueView = NativeTheme.Body(string.IsNullOrWhiteSpace(value) ? "—" : value);
        valueView.AutomationId = automationId;
        valueView.FontAttributes = FontAttributes.Bold;
        valueView.LineBreakMode = LineBreakMode.CharacterWrap;
        return new VerticalStackLayout
        {
            Spacing = 2,
            Children = { labelView, valueView }
        };
    }

    private void AddActions(CharacterCreationPrerequisiteState state)
    {
        Button preview = NativeTheme.PrimaryButton(WizardStrings.Get("Priority.Actions.Preview", "Review draft"));
        preview.AutomationId = "creation-prerequisite-prepare-preview";
        long render = _renderGeneration;
        long appearance = CaptureAppearanceGeneration();
        preview.IsEnabled = Coordinator.IsCreationPrerequisiteStateCurrent(state)
                            && _draft.CanPrepare(state, Coordinator.State);
        preview.Clicked += async (_, _) => await RunAsync(() => PreparePreviewAsync(state, render, appearance));
        _body.Add(preview);

        Button reset = NativeTheme.SecondaryButton(WizardStrings.Get("Priority.Actions.Reset", "Reset rank selections"));
        reset.AutomationId = "creation-prerequisite-reset";
        reset.IsEnabled = _draft.Assignments(state, Coordinator.State).Count > 0;
        reset.Clicked += (_, _) =>
        {
            if (_choiceNavigationPending || !IsCurrentEditor(state, render, appearance)) return;
            _prepareBlockers = [];
            _draft.Reset(state, Coordinator.State);
            Refresh();
        };
        _body.Add(reset);

        Label scope = NativeTheme.Body(
            WizardStrings.Get(
                "Priority.Actions.Scope",
                "Review your choices, then confirm and save your draft."),
            NativeTheme.Muted);
        scope.AutomationId = "creation-prerequisite-draft-scope";
        _body.Add(scope);
    }

    private Border ChoiceNavigationRow(
        CharacterCreationPrerequisiteState state, long render, long appearance,
        string title, string? detail, Func<Page> destination,
        string automationId, bool enabled = true, bool missingRequired = false)
    {
        Border? row = null;
        row = NativeTheme.NavigationRow(title, detail,
            () => RunAsync(async () =>
            {
                if (_choiceNavigationPending || render != _renderGeneration
                    || !IsCurrentAppearanceGeneration(appearance)) return;
                _choiceNavigationPending = true;
                bool wasEnabled = _body.IsEnabled;
                var originalContent = row!.Content;
                ActivityIndicator spinner = new()
                {
                    AutomationId = "creation-prerequisite-navigation-loading",
                    HeightRequest = 24,
                    IsRunning = true
                };
                Label status = NativeTheme.Body(WizardStrings.Get("Priority.LoadingChoices",
                    "Loading choices…"), NativeTheme.Muted);
                status.AutomationId = "creation-prerequisite-navigation-status";
                VerticalStackLayout feedback = new() { Spacing = 4 };
                feedback.Add(spinner);
                feedback.Add(status);
                try
                {
                    row.Content = feedback;
                    _body.IsEnabled = false;
                    await Task.Delay(TimeSpan.FromMilliseconds(50));
                    if (!IsCurrentEditor(state, render, appearance)) return;
                    await Navigation.PushAsync(destination());
                }
                finally
                {
                    spinner.IsRunning = false;
                    row.Content = originalContent;
                    _choiceNavigationPending = false;
                    if (render == _renderGeneration && IsCurrentAppearanceGeneration(appearance))
                        _body.IsEnabled = wasEnabled;
                }
            }), enabled, automationId, missingRequired: missingRequired);
        return row;
    }

    private bool IsCurrentEditor(CharacterCreationPrerequisiteState state, long render, long appearance)
        => render == _renderGeneration && IsCurrentAppearanceGeneration(appearance)
           && Coordinator.IsCreationPrerequisiteStateCurrent(state);

    private async Task PreparePreviewAsync(CharacterCreationPrerequisiteState state, long render, long appearance)
    {
        if (!IsCurrentEditor(state, render, appearance)) return;
        _prepareBlockers = [];
        if (!_draft.CanPrepare(state, Coordinator.State))
        {
            _prepareBlockers = [CharacterCreationPrerequisiteBlockers.SelectionIncomplete];
            Refresh();
            return;
        }

        IReadOnlyDictionary<string, string> assignments = _draft.Assignments(
            state,
            Coordinator.State);
        CreationPrerequisitePhoneSelections? selections = _draft.Selections(
            state,
            Coordinator.State);
        if (selections is null)
        {
            _prepareBlockers = [CharacterCreationPrerequisiteBlockers.SelectionIncomplete];
            Refresh();
            return;
        }
        CharacterCreationFoundationResult<CharacterCreationPrerequisitePreview> result =
            await Coordinator.PreviewCreationPrerequisiteAsync(state.Binding, assignments, selections,
                isCurrentEditor: () => IsCurrentEditor(state, render, appearance));
        if (!IsCurrentEditor(state, render, appearance)) return;
        if (!string.Equals(
                result.Outcome,
                CharacterCreationFoundationOutcomes.Success,
                StringComparison.Ordinal)
            || result.Value is not { CanConfirm: true } prepared
            || prepared.Blockers.Count > 0)
        {
            _prepareBlockers = result.Blockers.Count > 0
                ? result.Blockers
                : result.Value?.Blockers ?? [result.Outcome];
            Refresh();
            return;
        }

        if (!Coordinator.IsCreationPrerequisitePreviewCurrent(prepared)) return;
        await Navigation.PushAsync(new CreationPrerequisitePreviewPage(
            Coordinator,
            prepared,
            assignments,
            selections,
            state.BuildMethod,
            AcceptConfirmedReturn));
    }

    private void AcceptConfirmedReturn(CreationPrerequisitePhoneConfirmResult confirmation)
    {
        // Only this page's explicitly confirmed child may advance its return
        // binding. Never replace it with the ambient dashboard/cache: an owner
        // switch, unrelated mutation or failed reload must still fail closed.
        if (confirmation is { Outcome: CharacterCreationFoundationOutcomes.Success,
                Receipt: { } receipt, RefreshedState: { } state, Blockers.Count: 0 }
            && Coordinator.IsCreationPrerequisiteReceiptCurrent(receipt, state))
            _revalidationAuthority = state;
        // OnAppearing still re-reads Core under the issued owner and renders a
        // fresh draft. No old control/preview is made current here.
    }

    private void AddBlockers(
        string title,
        IReadOnlyList<string> blockers,
        string automationId)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(title));
        foreach (string blocker in blockers.Where(static value => !string.IsNullOrWhiteSpace(value)))
            card.Add(NativeTheme.Body(blocker, NativeTheme.Danger));
        Border border = NativeTheme.Card(card);
        border.AutomationId = automationId;
        _body.Add(border);
    }

    private static string FormatBudget(decimal value, string unit)
        => $"{value.ToString("0.##", CultureInfo.InvariantCulture)} {unit}".TrimEnd();

    private string? TalentGrantProgress(
        CharacterCreationPriorityTalentOptionProjection talent,
        CharacterCreationPrerequisiteState state)
    {
        if (talent.ActiveSkillGrant is { } active)
        {
            return WizardStrings.Format(
                "Priority.Talent.ActiveGrantProgress",
                "Active skills chosen {0} / {1}",
                _draft.TalentActiveSkillSelectionIds(state, Coordinator.State).Count.ToString(CultureInfo.InvariantCulture),
                active.Quantity.ToString(CultureInfo.InvariantCulture));
        }
        if (talent.SkillGroupGrant is { } group)
        {
            return WizardStrings.Format(
                "Priority.Talent.GroupGrantProgress",
                "Skill groups chosen {0} / {1}",
                _draft.TalentSkillGroupSelectionIds(state, Coordinator.State).Count.ToString(CultureInfo.InvariantCulture),
                group.Quantity.ToString(CultureInfo.InvariantCulture));
        }
        return null;
    }

    private static string ShortDigest(string digest)
        => CreationPrerequisiteDigestText.CanonicalPrefix(digest);

    private static string JoinDetails(params string?[] parts)
        => string.Join(
            " · ",
            parts.Where(static part => !string.IsNullOrWhiteSpace(part)).Select(static part => part!));

    private static string Token(string value)
        => new(value.Trim().ToLowerInvariant().Select(character =>
            char.IsLetterOrDigit(character) ? character : '-').ToArray());
}
