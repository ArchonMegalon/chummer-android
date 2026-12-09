using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

/// <summary>Configures one typed Lifestyle draft without touching workspace XML.</summary>
public sealed class CreationLifestyleEditPage : NativePageBase
{
    private readonly Guid _lifestyleId;
    private readonly string? _optionId;
    private readonly bool _isCreate;
    private CreationLifestylesPhoneDraft _draft = new();
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private Button? _previewButton;
    private IReadOnlyList<string> _prepareBlockers = [];
    private CharacterCreationLifestylesInteractionLoadResult? _loaded;
    private readonly CreationLifestyleChoicesRecovery _recovery = new();
    private readonly CharacterOverviewState _recoveryOrigin;
    private CancellationTokenSource? _choicesLifetime;
    private string? _recoveryNotice;

    private CharacterOverviewState? _display;
    private bool _loading = true;
    private readonly ActivityIndicator _choicesProgress = NativeTheme.WithColors(new ActivityIndicator()
    {
        AutomationId = "creation-lifestyle-edit-loading", Color = NativeTheme.Signal,
        HeightRequest = 24
    }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
    private bool _admitted;
    private bool _preparing;
    private bool _qualitiesExpanded;
    private long _render;
    private CancellationTokenSource? _previewLifetime;
    private VerticalStackLayout _technicalDetails = new() { Spacing = 6 };
    private VerticalStackLayout _selectionDetails = new() { Spacing = 6 };
    private readonly HashSet<string> _inputIssues = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _fieldValues = new(StringComparer.Ordinal);

    internal CreationLifestyleEditPage(
        RunnerSessionCoordinator coordinator,
        Guid lifestyleId,
        string? optionId,
        bool isCreate) : base(coordinator)
    {
        if (lifestyleId == Guid.Empty)
            throw new ArgumentException("A stable Lifestyle identity is required.", nameof(lifestyleId));
        if (isCreate && string.IsNullOrWhiteSpace(optionId))
            throw new ArgumentException("A stable Core catalog option is required.", nameof(optionId));
        _lifestyleId = lifestyleId;
        _optionId = optionId;
        _isCreate = isCreate;
        Title = isCreate ? "Add lifestyle" : "Edit lifestyle";
        _recoveryOrigin = coordinator.State;
        AutomationId = "creation-lifestyle-edit-page";
        Content = new ScrollView { Content = _body };
    }

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
        => ReloadChoicesAsync(startFresh: false, cancellationToken);

    private async Task ReloadChoicesAsync(bool startFresh, CancellationToken cancellationToken = default)
    {
        if (_choicesLifetime is not null) return;
        if (!Coordinator.CanDisplayCreationPurchase(_recoveryOrigin))
        {
            _loading = false;
            _loaded = null; _display = null; _admitted = false;
            _recoveryNotice = CreationLifestyleChoicesRecovery.Reopen;
            return;
        }
        long appearance = CaptureAppearanceGeneration();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _choicesLifetime = lifetime;
        var display = Coordinator.State;
        bool Current() => IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(_choicesLifetime, lifetime)
            && Coordinator.IsCreationCatalogDisplayCurrent(display);
        void RetireChangedDisplay(object? sender, EventArgs args)
        {
            try { if (!Coordinator.IsCreationCatalogDisplayCurrent(display)) lifetime.Cancel(); }
            catch (ObjectDisposedException) { } // A notification captured before unsubscribe may arrive late.
        }
        Coordinator.Changed += RetireChangedDisplay;
        _loading = true;
        _recoveryNotice = null;
        _recovery.Close();
        Refresh(); // Render feedback before scheduling Core or taking its read gate.
        try
        {
            var loaded = await Coordinator.LoadCreationLifestylesForDisplayAsync(display, lifetime.Token)
                .WaitAsync(lifetime.Token);
            if (!Current() || lifetime.IsCancellationRequested) return;
            _loaded = loaded;
            _display = display;
            _admitted = loaded.Outcome == CharacterCreationLifestyleOutcomes.Available
                && loaded.Blockers.Count == 0 && loaded.State is { } state
                && CreationLifestylesPhoneAuthority.IsReady(state, display);
            bool ready = loaded.Outcome == CharacterCreationLifestyleOutcomes.Available
                && loaded.Blockers.Count == 0 && loaded.State is { } authority
                && CreationLifestylesPhoneAuthority.IsReady(authority, display);
            if (ready && loaded.State is { } fresh)
            {
                // Retain matching local choices even when a fresh reset cannot replace them.
                bool rebound = _draft.TryRebindForReload(fresh);
                if (startFresh && fresh.Binding.ContentRevision != fresh.Binding.SavedRevision)
                    _recoveryNotice = CreationLifestyleChoicesRecovery.SaveFirst;
                else if (startFresh)
                {
                    var replacement = new CreationLifestylesPhoneDraft();
                    bool bound = _isCreate ? replacement.BindCreate(fresh, _lifestyleId, _optionId!)
                        : CreationLifestylesPhoneAuthority.ResolveUniqueLifestyle(fresh, _lifestyleId) is { } saved
                            && replacement.BindEdit(fresh, saved);
                    if (!bound) _recoveryNotice = CreationLifestyleChoicesRecovery.RestartUnavailable;
                    else
                    {
                        _draft = replacement; // Local form only. No service mutation, receipt or workspace reset.
                        _inputIssues.Clear(); _fieldValues.Clear(); _prepareBlockers = [];
                        _qualitiesExpanded = false;
                        _recoveryNotice = CreationLifestyleChoicesRecovery.Fresh;
                    }
                }
                else if (rebound)
                    _recoveryNotice = CreationLifestyleChoicesRecovery.Reloaded;
            }
            if (!ready) _recoveryNotice = CreationLifestyleChoicesRecovery.Unavailable;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Never expose provider exception text, or treat a failed read as empty authority.
            if (Current())
            {
                _loaded = null;
                _admitted = false;
                _recoveryNotice = CreationLifestyleChoicesRecovery.Unavailable;
            }
        }
        finally
        {
            Coordinator.Changed -= RetireChangedDisplay;
            if (ReferenceEquals(_choicesLifetime, lifetime))
            {
                _choicesLifetime = null;
                _loading = false;
                if (!Coordinator.IsCreationCatalogDisplayCurrent(display))
                {
                    _loaded = null; _display = null; _admitted = false;
                    _recoveryNotice = CreationLifestyleChoicesRecovery.Reopen;
                }
                if (IsCurrentAppearanceGeneration(appearance)) Refresh();
            }
        }
    }

    private void AddRecovery()
    {
        long appearance = CaptureAppearanceGeneration();
        bool Current() => IsCurrentAppearanceGeneration(appearance)
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && Coordinator.CanDisplayCreationPurchase(_recoveryOrigin);
        _body.Add(_recovery.Controls("creation-lifestyle-edit", _loading || _preparing, Current,
            fresh => RunAsync(() => ReloadChoicesAsync(fresh)), Refresh, _recoveryNotice));
    }

    protected override void OnDisappearing()
    {
        _choicesLifetime?.Cancel();
        _choicesLifetime = null;
        _loading = false;
        _choicesProgress.IsRunning = false;
        _recovery.Close();
        _previewLifetime?.Cancel();
        base.OnDisappearing();
    }

    private bool Current(CharacterCreationLifestylesInteractionState state)
        => _admitted && ReferenceEquals(_loaded?.State, state) && _display is { } display
           && Coordinator.IsCreationCatalogDisplayCurrent(display);

    private bool CanEdit(CharacterCreationLifestylesInteractionState state, long render)
        => !_loading && !_preparing && render == _render && Current(state)
           && IsCurrentAppearanceGeneration(CaptureAppearanceGeneration());

    protected override void Refresh()
    {
        _choicesProgress.IsRunning = _loading;
        _render++;
        _body.Clear();
        _technicalDetails = new() { Spacing = 6 };
        _previewButton = null;
        _body.Add(NativeTheme.Eyebrow("Character creation · Lifestyle"));
        AddRecovery();
        if (_loading)
        {
            _body.Add(NativeTheme.Body(CreationLifestyleChoicesRecovery.Loading, NativeTheme.Muted));
            SemanticProperties.SetDescription(_choicesProgress, CreationLifestyleChoicesRecovery.Loading);
            _body.Add(_choicesProgress);
            return;
        }
        var load = _loaded;
        if (load is null || !string.Equals(load.Outcome, CharacterCreationLifestyleOutcomes.Available, StringComparison.Ordinal)
            || load.State is not { } state
            || !Current(state))
        {
            AddBlockers("Lifestyle authority unavailable", load?.Blockers ??
                [CharacterCreationLifestylesBlockers.AuthorityUnavailable], "creation-lifestyle-edit-blockers");
            return;
        }

        bool bound;
        if (_isCreate)
        {
            bound = _draft.BindCreate(state, _lifestyleId, _optionId!);
        }
        else if (CreationLifestylesPhoneAuthority.ResolveUniqueLifestyle(state, _lifestyleId) is { } existing)
        {
            bound = _draft.BindEdit(state, existing);
        }
        else
        {
            AddBlockers(
                "Lifestyle no longer exists",
                [CharacterCreationLifestylesBlockers.LifestyleNotFound],
                "creation-lifestyle-not-found");
            return;
        }
        if (bound) { _inputIssues.Clear(); _fieldValues.Clear(); _prepareBlockers = []; }

        if (_draft.Current(state) is not { } configuration)
        {
            AddBlockers(
                "Lifestyle draft could not bind",
                [CharacterCreationLifestylesBlockers.StaleWorkspaceRevision],
                "creation-lifestyle-draft-stale");
            return;
        }

        _body.Add(NativeTheme.Title(_isCreate ? "Add Lifestyle" : configuration.Name));
        AddBinding(state, configuration);
        AddBaseLifestyle(state, configuration);
        AddIdentityAndTiming(state, configuration);
        AddEconomicsInputs(state, configuration);
        AddLocation(state, configuration);
        _selectionDetails = new() { Spacing = 6, AutomationId = "creation-lifestyle-selection-details" };
        _body.Add(NativeTheme.Card(_selectionDetails));
        UpdateSelectionDetails(state);
        AddPreviewActions(state);
        AddQualities(state, configuration);
        long render = _render;
        _body.Add(NativeTheme.TechnicalDetails(_technicalDetails, "creation-lifestyle-edit-details",
            () => CanEdit(state, render)));
    }

    private void AddBinding(
        CharacterCreationLifestylesInteractionState state,
        CharacterCreationLifestyleConfiguration configuration)
    {
        Label binding = NativeTheme.Body(
            $"Revision {state.Binding.ContentRevision} · snapshot {ShortDigest(state.SnapshotDigest)} · "
            + $"Lifestyle {configuration.LifestyleId:D}",
            NativeTheme.Muted);
        binding.AutomationId = "creation-lifestyle-edit-binding";
        _technicalDetails.Add(binding);
    }

    private void AddBaseLifestyle(
        CharacterCreationLifestylesInteractionState state,
        CharacterCreationLifestyleConfiguration configuration)
    {
        long render = _render;
        CharacterCreationLifestyleCatalogOption[] options = state.Authority.LifestyleOptions
            .Where(option => option.IsSelectable && option.EligibilityIsExact && option.Blockers.Count == 0)
            .OrderBy(option => option.BaseCost)
            .ThenBy(option => option.Name, StringComparer.Ordinal)
            .ToArray();
        Picker picker = new()
        {
            AutomationId = "creation-lifestyle-base-option",
            Title = "Base Lifestyle"
        };
        foreach (CharacterCreationLifestyleCatalogOption option in options)
            picker.Items.Add($"{option.Name} · {option.BaseCost.ToString(CultureInfo.InvariantCulture)}");
        picker.SelectedIndex = Array.FindIndex(options, option => string.Equals(
            option.OptionId,
            configuration.BaseLifestyleOptionId,
            StringComparison.Ordinal));
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (CanEdit(state, render) && picker.SelectedIndex >= 0 && picker.SelectedIndex < options.Length)
            {
                _prepareBlockers = [];
                _draft.TrySelectBase(state, options[picker.SelectedIndex].OptionId);
                Refresh();
            }
        };
        VerticalStackLayout card = new() { Spacing = 7 };
        card.Add(NativeTheme.FieldLabel("Base Lifestyle"));
        card.Add(picker);
        card.Add(NativeTheme.Body(
            "Names, prices, increments and eligibility come from the active Core catalog.",
            NativeTheme.Muted));
        _body.Add(NativeTheme.Card(card));
    }

    private void AddIdentityAndTiming(
        CharacterCreationLifestylesInteractionState state,
        CharacterCreationLifestyleConfiguration configuration)
    {
        long render = _render;
        VerticalStackLayout card = new() { Spacing = 8 };
        card.Add(NativeTheme.Eyebrow("Identity and term"));
        Entry name = NativeTheme.TextField("creation-lifestyle-name", _fieldValues.GetValueOrDefault("creation-lifestyle-name", configuration.Name));
        name.TextChanged += (_, args) =>
        {
            if (CanEdit(state, render)) Update(_draft.TrySetName(state, args.NewTextValue), state, "creation-lifestyle-name", args.NewTextValue);
        };
        card.Add(NativeTheme.FieldLabel("Name"));
        card.Add(name);

        Picker style = PickerFor(
            "creation-lifestyle-style",
            CharacterCreationLifestyleStyleIds.All,
            configuration.StyleId);
        style.SelectedIndexChanged += (_, _) =>
        {
            if (CanEdit(state, render) && style.SelectedIndex >= 0)
            {
                _draft.TrySetStyle(state, CharacterCreationLifestyleStyleIds.All[style.SelectedIndex]);
                if (CharacterCreationLifestyleStyleIds.All[style.SelectedIndex] == CharacterCreationLifestyleStyleIds.Standard)
                    foreach (string id in new[] { "area", "comforts", "security", "bonus-lp" })
                    { _inputIssues.Remove("creation-lifestyle-" + id); _fieldValues.Remove("creation-lifestyle-" + id); }
                Refresh();
            }
        };
        card.Add(NativeTheme.FieldLabel("Style"));
        card.Add(style);
        card.Add(NativeTheme.Metric("Increment", configuration.IncrementId));
        card.Add(NumberEntry(
            "Increments",
            "creation-lifestyle-increments",
            configuration.Increments.ToString(CultureInfo.InvariantCulture),
            value => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && _draft.TrySetIncrements(state, parsed),
            state));
        card.Add(NumberEntry(
            "Percentage",
            "creation-lifestyle-percentage",
            configuration.Percentage.ToString(CultureInfo.CurrentCulture),
            value => Sr5PlayDecimalInput.TryParse(value, out decimal parsed)
                && _draft.TrySetPercentage(state, parsed),
            state));
        _body.Add(NativeTheme.Card(card));
    }

    private void AddEconomicsInputs(
        CharacterCreationLifestylesInteractionState state,
        CharacterCreationLifestyleConfiguration configuration)
    {
        VerticalStackLayout card = new() { Spacing = 8 };
        card.Add(NativeTheme.Eyebrow("Household and advanced values"));
        card.Add(NumberEntry(
            "Roommates",
            "creation-lifestyle-roommates",
            configuration.Roommates.ToString(CultureInfo.InvariantCulture),
            value => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && _draft.TrySetRoommates(state, parsed),
            state));
        card.Add(Toggle(
            "Split cost with roommates",
            "creation-lifestyle-split-cost",
            configuration.SplitCostWithRoommates,
            value => _draft.TrySetSplit(state, value),
            state));
        card.Add(Toggle(
            "Trust Fund",
            "creation-lifestyle-trust-fund",
            configuration.TrustFund,
            value => _draft.TrySetTrustFund(state, value),
            state));

        bool advanced = !string.Equals(
            configuration.StyleId,
            CharacterCreationLifestyleStyleIds.Standard,
            StringComparison.Ordinal);
        if (advanced)
        {
            card.Add(NumberEntry("Area increase", "creation-lifestyle-area", configuration.Area.ToString(CultureInfo.InvariantCulture),
                value => int.TryParse(value, out int parsed) && _draft.TrySetArea(state, parsed), state));
            card.Add(NumberEntry("Comforts increase", "creation-lifestyle-comforts", configuration.Comforts.ToString(CultureInfo.InvariantCulture),
                value => int.TryParse(value, out int parsed) && _draft.TrySetComforts(state, parsed), state));
            card.Add(NumberEntry("Security increase", "creation-lifestyle-security", configuration.Security.ToString(CultureInfo.InvariantCulture),
                value => int.TryParse(value, out int parsed) && _draft.TrySetSecurity(state, parsed), state));
            card.Add(NumberEntry("Bonus Lifestyle Points", "creation-lifestyle-bonus-lp", configuration.BonusLifestylePoints.ToString(CultureInfo.InvariantCulture),
                value => int.TryParse(value, out int parsed) && _draft.TrySetBonusLifestylePoints(state, parsed), state));
        }
        _body.Add(NativeTheme.Card(card));
    }

    private void AddLocation(
        CharacterCreationLifestylesInteractionState state,
        CharacterCreationLifestyleConfiguration configuration)
    {
        VerticalStackLayout card = new() { Spacing = 8 };
        card.Add(NativeTheme.Eyebrow("Location"));
        AddText(card, "City", "creation-lifestyle-city", configuration.City,
            value => _draft.TrySetCity(state, value), state);
        AddText(card, "District", "creation-lifestyle-district", configuration.District,
            value => _draft.TrySetDistrict(state, value), state);
        AddText(card, "Borough", "creation-lifestyle-borough", configuration.Borough,
            value => _draft.TrySetBorough(state, value), state);
        _body.Add(NativeTheme.Card(card));
    }

    private void AddQualities(
        CharacterCreationLifestylesInteractionState state,
        CharacterCreationLifestyleConfiguration configuration)
    {
        long render = _render;
        VerticalStackLayout choices = new() { Spacing = 10, IsVisible = _qualitiesExpanded && !_preparing };
        bool populated = false;
        string Copy() => CreationFlowStrings.Get(
            choices.IsVisible ? "Lifestyles.HideQualities" : "Lifestyles.ShowQualities",
            choices.IsVisible ? "Hide optional lifestyle qualities" : "Optional lifestyle qualities");
        Button toggle = NativeTheme.ReadingButton(Copy());
        toggle.AutomationId = "creation-lifestyle-qualities-toggle";
        toggle.IsEnabled = !_preparing;
        toggle.Clicked += (_, _) =>
        {
            if (!ReferenceEquals(toggle.Parent, _body) || !CanEdit(state, render)) return;
            _qualitiesExpanded = !choices.IsVisible;
            choices.IsVisible = _qualitiesExpanded;
            if (choices.IsVisible && !populated)
            {
                PopulateQualities(choices, state, configuration, render);
                populated = true;
            }
            toggle.Text = Copy();
        };
        _body.Add(toggle);
        _body.Add(choices);
        if (choices.IsVisible)
        {
            PopulateQualities(choices, state, configuration, render);
            populated = true;
        }
    }

    private void PopulateQualities(
        VerticalStackLayout choices,
        CharacterCreationLifestylesInteractionState state,
        CharacterCreationLifestyleConfiguration configuration,
        long render)
    {
        CharacterCreationLifestylesRules.TryProject(configuration, state.Authority, out var projection, out _);
        var finalSelection = projection.Configuration.BaseLifestyleOptionId == configuration.BaseLifestyleOptionId
            ? projection.Configuration : configuration;
        foreach (var option in state.Authority.QualityOptions
                     .OrderBy(item => item.Category, StringComparer.Ordinal)
                     .ThenBy(item => item.Name, StringComparer.Ordinal))
        {
            bool enabled = option.IsSelectable && option.EligibilityIsExact && option.Blockers.Count == 0;
            var selected = finalSelection.Qualities.Where(item => item.OptionId == option.OptionId).ToArray();
            // Unsupported catalogue entries are not offered. Retained selections can still be removed.
            if (!enabled && selected.Length == 0) continue;
            VerticalStackLayout card = new() { Spacing = 7 };
            card.Add(NativeTheme.Body(selected.Any(item => item.IsBuiltIn)
                ? $"{option.Name} · included with the base lifestyle · {option.SourceBook} {option.Page}"
                : enabled
                    ? $"{option.Name} · {option.Category} · LP {option.LifestylePointCost} · {option.SourceBook} {option.Page}"
                    : $"{option.Name} · unavailable selection; remove it to continue"));
            if (option.Mechanics is { } mechanics)
            {
                if (mechanics.Required.Count > 0)
                    card.Add(NativeTheme.Body("Requires: " + string.Join("; ", mechanics.Required.Select(row => CreationLifestyleDisplay.Predicate(row, state.Authority))), NativeTheme.Muted));
                if (mechanics.Forbidden.Count > 0)
                    card.Add(NativeTheme.Body("Cannot be combined with: " + string.Join("; ", mechanics.Forbidden.Select(row => CreationLifestyleDisplay.Predicate(row, state.Authority))), NativeTheme.Muted));
            }
            foreach (var selection in selected)
            {
                string instance = selection.InstanceId.ToString("N");
                card.Add(NativeTheme.Body(CreationLifestyleDisplay.Quality(selection, state.Authority)));
                if (!selection.IsBuiltIn)
                {
                    if (enabled) AddQualityText(card, state, option, selection, render);
                    Button remove = NativeTheme.SecondaryButton("Remove this selection");
                    remove.AutomationId = "creation-lifestyle-quality-remove-" + instance;
                    remove.Clicked += (_, _) =>
                    {
                        if (!CanEdit(state, render) || !_draft.TryRemoveQuality(state, selection.InstanceId)) return;
                        string field = "creation-lifestyle-quality-text-" + instance;
                        _inputIssues.Remove(field); _fieldValues.Remove(field);
                        _prepareBlockers = []; Refresh();
                    };
                    card.Add(remove);
                }
            }
            if (enabled && !selected.Any(item => item.IsBuiltIn)
                && (selected.Length == 0 || option.SelectionSemantics is { AllowMultiple: true }))
            {
                Button add = NativeTheme.SecondaryButton(selected.Length == 0 ? "Add quality" : "Add another selection");
                add.AutomationId = "creation-lifestyle-quality-add-" + Token(option.OptionId);
                add.Clicked += (_, _) =>
                {
                    if (!CanEdit(state, render) || !_draft.TryAddQuality(state, option.OptionId)) return;
                    _prepareBlockers = []; Refresh();
                };
                card.Add(add);
            }
            Border border = NativeTheme.Card(card, new Thickness(14));
            border.AutomationId = "creation-lifestyle-quality-card-" + Token(option.OptionId);
            choices.Add(border);
        }
    }

    private void AddQualityText(VerticalStackLayout card, CharacterCreationLifestylesInteractionState state,
        CharacterCreationLifestyleQualityCatalogOption option, CharacterCreationLifestyleQualitySelection selection, long render)
    {
        string instance = selection.InstanceId.ToString("N");
        if (option.Mechanics?.Prompt is { } prompt)
        {
            Picker picker = new() { Title = "Choose catalogue or custom text", AutomationId = "creation-lifestyle-quality-choice-" + instance };
            foreach (var choice in prompt.Choices) picker.Items.Add(choice.Text + " (catalogue)");
            if (prompt.AllowCustom) picker.Items.Add("Custom text");
            picker.SelectedIndex = selection.TextSelection?.Kind == "custom" && prompt.AllowCustom
                ? prompt.Choices.Count
                : prompt.Choices.ToList().FindIndex(choice => selection.TextSelection?.Kind == "catalogue"
                    && choice.ChoiceId == selection.TextSelection.ChoiceId && choice.Text == selection.Extra);
            picker.SelectedIndexChanged += (_, _) =>
            {
                if (!CanEdit(state, render)) return;
                bool changed = picker.SelectedIndex >= 0 && picker.SelectedIndex < prompt.Choices.Count
                    ? _draft.TrySelectQualityText(state, selection.InstanceId, prompt.Choices[picker.SelectedIndex].ChoiceId)
                    : picker.SelectedIndex == prompt.Choices.Count && prompt.AllowCustom
                        && _draft.TrySetQualityText(state, selection.InstanceId, selection.TextSelection?.Kind == "custom" ? selection.Extra : string.Empty);
                if (changed)
                {
                    string field = "creation-lifestyle-quality-text-" + instance;
                    _inputIssues.Remove(field); _fieldValues.Remove(field);
                    _prepareBlockers = []; Refresh();
                }
            };
            card.Add(picker);
            if (selection.TextSelection?.Kind != "custom") return;
        }
        else if (option.SelectionSemantics is not { RequiresText: true }) return;
        AddText(card, "Custom text", "creation-lifestyle-quality-text-" + instance, selection.Extra,
            value => _draft.TrySetQualityText(state, selection.InstanceId, value), state);
    }

    private void UpdateSelectionDetails(CharacterCreationLifestylesInteractionState state)
    {
        _selectionDetails.Clear();
        if (_draft.Current(state) is not { } configuration) return;
        bool valid = CharacterCreationLifestylesRules.TryProject(configuration, state.Authority, out var projection, out var blockers);
        _selectionDetails.Add(NativeTheme.Eyebrow("Proposed selection"));
        if (projection.Aspects is { } aspects)
        {
            _selectionDetails.Add(NativeTheme.Body($"Area total {aspects.Area} · increase {configuration.Area} / {aspects.MaximumAreaIncrease}"));
            _selectionDetails.Add(NativeTheme.Body($"Comforts total {aspects.Comforts} · increase {configuration.Comforts} / {aspects.MaximumComfortsIncrease}"));
            _selectionDetails.Add(NativeTheme.Body($"Security total {aspects.Security} · increase {configuration.Security} / {aspects.MaximumSecurityIncrease}"));
        }
        if (valid && _inputIssues.Count == 0)
        {
            _selectionDetails.Add(NativeTheme.Metric("Nuyen per increment", projection.Economics.CostPerIncrement.ToString(CultureInfo.InvariantCulture)));
            _selectionDetails.Add(NativeTheme.Metric("Lifestyle total nuyen", projection.Economics.TotalCost.ToString(CultureInfo.InvariantCulture)));
            _selectionDetails.Add(NativeTheme.Metric("Lifestyle points remaining", projection.Economics.LifestylePointsRemaining.ToString(CultureInfo.InvariantCulture)));
            _selectionDetails.Add(NativeTheme.Body("Review changes checks these choices against the current runner before saving.", NativeTheme.Muted));
        }
        else _selectionDetails.Add(NativeTheme.Body("Correct the selection before costs can be confirmed.", NativeTheme.Danger));
        _selectionDetails.Add(NativeTheme.Metric("Starting nuyen remaining before change", state.Budget.Remaining.ToString(CultureInfo.InvariantCulture)));
        foreach (string blocker in blockers.Concat(_prepareBlockers).Distinct(StringComparer.Ordinal))
            _selectionDetails.Add(NativeTheme.Body(CreationLifestyleDisplay.Blocker(blocker, state.Authority), NativeTheme.Danger));
        if (_inputIssues.Count > 0)
            _selectionDetails.Add(NativeTheme.Body("Correct invalid text or numbers before reviewing.", NativeTheme.Danger));
    }

    private void AddPreviewActions(CharacterCreationLifestylesInteractionState state)
    {
        long render = _render;
        _previewButton = NativeTheme.PrimaryButton(CreationFlowStrings.Get("Contacts.Review", "Review changes"));
        _previewButton.AutomationId = "creation-lifestyle-preview";
        _previewButton.IsEnabled = !_preparing && _inputIssues.Count == 0 && _draft.HasChanges(state);
        _previewButton.Clicked += async (_, _) =>
        {
            if (CanEdit(state, render)) await PreparePreviewAsync(state, delete: false);
        };
        _body.Add(_previewButton);

        if (!_isCreate)
        {
            Button delete = NativeTheme.SecondaryButton("Review Lifestyle deletion");
            delete.AutomationId = "creation-lifestyle-delete-preview";
            delete.IsEnabled = !_preparing;
            delete.Clicked += async (_, _) =>
            {
                if (CanEdit(state, render)) await PreparePreviewAsync(state, delete: true);
            };
            _body.Add(delete);
        }

        Label scope = NativeTheme.Body(
            "The draft contains typed option identities only. Core recalculates the exact nuyen/LP result, "
            + "proves unknown sibling and nested state preservation, and requires a separate confirmation.",
            NativeTheme.Muted);
        scope.AutomationId = "creation-lifestyle-draft-scope";
        _technicalDetails.Add(scope);
        if (_preparing)
        {
            _body.Add(NativeTheme.Body("Checking the selection and costs… You can go back while it loads.", NativeTheme.Muted));
            _body.Add(NativeTheme.WithColors(new ActivityIndicator { IsRunning = true, Color = NativeTheme.Signal, AutomationId = "creation-lifestyle-preview-loading" }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty));
        }
    }

    private Task PreparePreviewAsync(
        CharacterCreationLifestylesInteractionState state,
        bool delete)
        => RunAsync(async () =>
    {
        if (!Current(state) || _display is not { } original || _preparing || !delete && _inputIssues.Count > 0) return;
        long appearance = CaptureAppearanceGeneration();
        var navigation = Navigation;
        var stack = navigation.NavigationStack.ToArray();
        if (stack.LastOrDefault() != this) return;
        _prepareBlockers = [];
        CharacterCreationLifestyleMutationInput? input = delete
            ? _draft.ToDeleteInput(state)
            : _draft.ToInput(state);
        if (input is null)
        {
            _prepareBlockers = [CharacterCreationLifestylesBlockers.NoChange];
            Refresh();
            return;
        }
        using var lifetime = new CancellationTokenSource();
        _previewLifetime = lifetime;
        _preparing = true;
        Refresh();
        try
        {
            CharacterCreationLifestylesInteractionPrepareResult result =
                await Coordinator.PrepareCreationLifestyleForDisplayAsync(original, input, lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            if (!IsCurrentAppearanceGeneration(appearance) || !Current(state)
                || !navigation.NavigationStack.SequenceEqual(stack)) return;
            if (!string.Equals(result.Outcome, CharacterCreationLifestyleOutcomes.Available, StringComparison.Ordinal)
                || result.State is not { } preparedState
                || result.PreparedPreview is not { } prepared
                || result.Blockers.Count > 0
                || !CreationLifestylesPhoneAuthority.PreparedMatches(prepared, preparedState, Coordinator.State))
            {
                _prepareBlockers = result.Blockers.Count > 0
                    ? result.Blockers
                    : [CharacterCreationLifestylesBlockers.AuthorityUnavailable];
                Refresh();
                return;
            }
            await navigation.PushAsync(new CreationLifestylePreviewPage(Coordinator, prepared));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (IsCurrentAppearanceGeneration(appearance) && Current(state))
                _prepareBlockers = [CharacterCreationLifestylesBlockers.AuthorityUnavailable];
        }
        finally
        {
            if (ReferenceEquals(_previewLifetime, lifetime)) _previewLifetime = null;
            _preparing = false;
            if (IsCurrentAppearanceGeneration(appearance) && Current(state)
                && ReferenceEquals(navigation.NavigationStack.LastOrDefault(), this)) Refresh();
        }
    });

    private View NumberEntry(
        string label,
        string automationId,
        string value,
        Func<string, bool> apply,
        CharacterCreationLifestylesInteractionState state)
    {
        long render = _render;
        VerticalStackLayout container = new() { Spacing = 5 };
        container.Add(NativeTheme.FieldLabel(label));
        Entry entry = NativeTheme.TextField(automationId, _fieldValues.GetValueOrDefault(automationId, value));
        entry.Keyboard = Keyboard.Numeric;
        entry.TextChanged += (_, args) =>
        {
            if (CanEdit(state, render)) Update(apply(args.NewTextValue ?? string.Empty), state, automationId, args.NewTextValue);
        };
        container.Add(entry);
        return container;
    }

    private View Toggle(
        string label,
        string automationId,
        bool value,
        Func<bool, bool> apply,
        CharacterCreationLifestylesInteractionState state)
    {
        long render = _render;
        Switch toggle = new()
        {
            AutomationId = automationId,
            IsToggled = value,
            HorizontalOptions = LayoutOptions.Start
        };
        toggle.Toggled += (_, args) =>
        {
            if (!CanEdit(state, render)) return;
            Update(apply(args.Value), state);
            Refresh();
        };
        VerticalStackLayout container = new() { Spacing = 5 };
        container.Add(NativeTheme.FieldLabel(label));
        container.Add(toggle);
        return container;
    }

    private void AddText(
        VerticalStackLayout card,
        string label,
        string automationId,
        string value,
        Func<string?, bool> apply,
        CharacterCreationLifestylesInteractionState state)
    {
        long render = _render;
        card.Add(NativeTheme.FieldLabel(label));
        Entry entry = NativeTheme.TextField(automationId, _fieldValues.GetValueOrDefault(automationId, value));
        entry.TextChanged += (_, args) =>
        {
            if (CanEdit(state, render)) Update(apply(args.NewTextValue), state, automationId, args.NewTextValue);
        };
        card.Add(entry);
    }

    private static Picker PickerFor(
        string automationId,
        IReadOnlyList<string> values,
        string selected)
    {
        Picker picker = new() { AutomationId = automationId };
        foreach (string value in values)
            picker.Items.Add(RunnerSessionCoordinator.HumanizeId(value));
        picker.SelectedIndex = values.ToList().FindIndex(value => string.Equals(value, selected, StringComparison.Ordinal));
        return picker;
    }

    private void Update(bool accepted, CharacterCreationLifestylesInteractionState state, string? field = null, string? raw = null)
    {
        _prepareBlockers = accepted ? [] : [CharacterCreationLifestylesBlockers.InvalidMutation];
        if (field is not null)
        {
            if (accepted) { _inputIssues.Remove(field); _fieldValues.Remove(field); }
            else { _inputIssues.Add(field); _fieldValues[field] = raw ?? string.Empty; }
        }
        UpdateSelectionDetails(state);
        UpdatePreviewEnabled(state);
    }

    private void UpdatePreviewEnabled(CharacterCreationLifestylesInteractionState state)
    {
        if (_previewButton is not null)
            _previewButton.IsEnabled = !_preparing && _inputIssues.Count == 0 && Current(state) && _draft.HasChanges(state);
    }

    private void AddBlockers(string title, IReadOnlyList<string> blockers, string automationId)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(title));
        foreach (string blocker in blockers.DefaultIfEmpty(
                     CharacterCreationLifestylesBlockers.AuthorityUnavailable).Distinct(StringComparer.Ordinal))
        {
            card.Add(NativeTheme.Body(CreationLifestyleDisplay.Blocker(blocker, _loaded?.State?.Authority), NativeTheme.Danger));
        }
        // Preserve exact typed authority/source reasons without exposing provider exception text.
        var reasons = new VerticalStackLayout { Spacing = 6 };
        foreach (string code in blockers.Distinct(StringComparer.Ordinal))
            reasons.Add(NativeTheme.Body(code, NativeTheme.Muted));
        long appearance = CaptureAppearanceGeneration();
        card.Add(NativeTheme.TechnicalDetails(reasons, automationId + "-details",
            () => IsCurrentAppearanceGeneration(appearance) && Coordinator.CanDisplayCreationPurchase(_recoveryOrigin)));
        Border border = NativeTheme.Card(card);
        border.AutomationId = automationId;
        _body.Add(border);
    }

    private static string Token(string value)
        => new string(value.Select(character => char.IsLetterOrDigit(character)
            ? char.ToLowerInvariant(character)
            : '-').ToArray()).Trim('-');

    private static string ShortDigest(string value)
        => string.IsNullOrWhiteSpace(value) ? "unavailable" : value[..Math.Min(19, value.Length)];
}
