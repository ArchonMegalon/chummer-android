using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
using Chummer.Android.Proof;
#endif

namespace Chummer.Android.Native;

/// <summary>
/// Phone catalog for the typed SR5 Resources authority. Every displayed amount
/// comes from Core and the only mutation route is preview plus explicit confirm.
/// </summary>
public sealed class CreationResourcesPage : NativePageBase
{
    private readonly ICharacterCreationResourcesInteractionPresenter _resources;
    private readonly ICharacterOverviewPresenter _overview;
    private readonly ICharacterCreationGearInteractionPresenter? _gear;
    private readonly AndroidSurfaceCopy _copy;
    private CharacterCreationResourcesInteractionState? _authority;
    private CharacterOverviewState? _initialAuthorityDisplay;
    private CharacterOverviewState? _loadedDisplay;
    private bool _ready;
    private bool _loading = true;
    private CancellationTokenSource? _continueLifetime;
    private CancellationTokenSource? _previewLifetime;
    private IReadOnlyList<string> _loadBlockers = [];
    private readonly VerticalStackLayout _technicalDetails = new() { Spacing = 10 };
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };

    protected override void OnDisappearing()
    {
        _continueLifetime?.Cancel();
        _continueLifetime = null;
        _previewLifetime?.Cancel();
        _previewLifetime = null;
        base.OnDisappearing();
    }

    public CreationResourcesPage(
        RunnerSessionCoordinator coordinator,
        ICharacterCreationResourcesInteractionPresenter resources,
        ICharacterOverviewPresenter overview) : this(coordinator, resources, overview, null, null)
    {
    }

    public CreationResourcesPage(
        RunnerSessionCoordinator coordinator,
        ICharacterCreationResourcesInteractionPresenter resources,
        ICharacterOverviewPresenter overview,
        ICharacterCreationGearInteractionPresenter? gear,
        CharacterCreationResourcesInteractionState? authority = null) : base(coordinator)
    {
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
        _overview = overview ?? throw new ArgumentNullException(nameof(overview));
        _gear = gear;
        _authority = authority;
        _initialAuthorityDisplay = authority is null ? null : coordinator.State;
        _copy = AndroidSurfaceStrings.Resolve();
        Title = _copy["Resources.PageTitle"];
        AutomationId = "creation-resources-page";
        Content = WithReviewNavigation(new ScrollView { Content = _body });
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken ct)
    {
        _previewLifetime?.Cancel();
        _previewLifetime = null;
        _continueLifetime?.Cancel();
        _continueLifetime = null;
        _loading = true;
        _ready = false;
        _loadedDisplay = null;
        Refresh();
        CharacterOverviewState original = Coordinator.State;
        try
        {
            await Coordinator.RefreshPendingResourcesAppearanceAsync(ct);
            original = Coordinator.State;
            // A prepared next-step read belongs to one exact owner/display and
            // one appearance, not another account with matching numeric revisions.
            var candidate = ReferenceEquals(_initialAuthorityDisplay, original) ? _authority : null;
            _initialAuthorityDisplay = null;
            var prepared = await Task.Run(() => Coordinator.ReadCreationAuthority(original, () =>
            {
                var load = candidate is not null && CreationResourcesPhoneAuthority.IsReady(candidate, original)
                    ? new CharacterCreationResourcesInteractionLoadResult(
                        CharacterCreationResourcesOutcomes.Available, candidate, [])
                    : _resources.Load(original);
                return (Load: load, Ready: load.State is { } state && CreationResourcesPhoneAuthority.IsReady(state, original));
            }, ct), ct);
            ct.ThrowIfCancellationRequested();
            _loadedDisplay = original;
            _authority = prepared.Load.State;
            _loadBlockers = prepared.Load.Blockers;
            _ready = prepared.Ready;
        }
        finally { if (!ct.IsCancellationRequested) _loading = false; }
    }

    protected override void Refresh()
    {
        if ((_continueLifetime is not null || _previewLifetime is not null) && _loadedDisplay is { } continuing
            && Coordinator.IsCreationCatalogDisplayCurrent(continuing)) return;
        _body.Clear();
        _technicalDetails.Clear();
        _technicalDetails.IsVisible = false;
        _body.Add(NativeTheme.Title(_copy["Resources.Title"]));
        _body.Add(NativeTheme.Body(_copy["Resources.Intro"], NativeTheme.Muted));

        if (_loading)
        {
            _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "creation-resources-loading" });
            return;
        }
        if (_loadedDisplay is not { } original || !Coordinator.IsCreationCatalogDisplayCurrent(original)
            || _authority is not { } state)
        {
            AddBlockers(_copy["Resources.AuthorityUnavailable"],
                _loadBlockers.DefaultIfEmpty(CharacterCreationResourcesBlockers.AuthorityUnavailable).ToArray(),
                "creation-resources-unavailable");
            return;
        }

        AddBudget(state.Budget, _copy["Resources.CurrentBudget"], "creation-resources-budget");
        AddBinding(state);
        if (!_ready)
        {
            AddBlockers(
                _copy["Resources.AuthorityBlocked"],
                state.Blockers.DefaultIfEmpty(CharacterCreationResourcesBlockers.AuthorityUnavailable).ToArray(),
                "creation-resources-blockers");
            AddTechnicalDetailsDisclosure();
            return;
        }

        if (state.PendingDraft is { } pending)
        {
            VerticalStackLayout saved = new() { Spacing = 6 };
            saved.Add(NativeTheme.Eyebrow(_copy["Resources.SavedDraft"]));
            saved.Add(NativeTheme.Metric(_copy["Resources.KarmaInvested"], pending.KarmaInvestment.ToString(_copy.DisplayCulture)));
            _technicalDetails.Add(NativeTheme.Metric(_copy["Common.DraftRevision"], pending.DraftRevision.ToString(_copy.DisplayCulture)));
            _technicalDetails.Add(ExactValue("Resources.Option", "creation-resources-saved-option-id", pending.SelectedOptionId));
            _technicalDetails.Add(ExactValue(
                "Common.DraftRevision",
                "creation-resources-saved-draft-revision",
                pending.DraftRevision.ToString(CultureInfo.InvariantCulture)));
            _technicalDetails.Add(ExactValue("Resources.DraftDigest", "creation-resources-saved-draft-digest", pending.DraftDigest));
            Border savedCard = NativeTheme.Card(saved);
            savedCard.AutomationId = "creation-resources-saved-draft";
            _body.Add(savedCard);
        }

        AddKarmaConversion(state);
        if (state.PendingDraft is not null) AddGearRoute(state);
        AddTechnicalDetailsDisclosure();

        AddAuthority(state);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        Api36ProofStatePublisher.TryPublishCreationResources(
            this,
            Coordinator,
            state.Binding,
            state.PendingDraft,
            state.Budget,
            state.SnapshotDigest);
#endif
    }

    private void AddKarmaConversion(CharacterCreationResourcesInteractionState state)
    {
        // Only Core can quote a conversion. Never interpolate a cost between its options.
        var available = state.Options.Where(option => option.IsEnabled && option.Blockers.Count == 0)
            .OrderBy(option => option.KarmaInvestment).ToArray();
        if (available.Length == 0)
        {
            AddBlockers(_copy["Resources.AuthorityBlocked"], state.Options.SelectMany(row => row.Blockers)
                .Distinct().DefaultIfEmpty(CharacterCreationResourcesBlockers.InvalidOption).ToArray(),
                "creation-resources-blockers");
            return;
        }
        var selected = available.FirstOrDefault(row => row.OptionId == state.PendingDraft?.SelectedOptionId)
            ?? available[0];
        Button? Next() => _body.Children.OfType<Button>().SingleOrDefault(b => b.AutomationId == "creation-resources-open-gear");
        CreationIntegerSlider? slider = null;
        var action = new VerticalStackLayout { Spacing = 6 };
        long appearance = CaptureAppearanceGeneration();
        bool Current() => _continueLifetime is null && _previewLifetime is null && _ready && ReferenceEquals(state, _authority)
            && _body.Contains(action) && IsCurrentAppearanceGeneration(appearance)
            && _loadedDisplay is { } display && Coordinator.IsCreationCatalogDisplayCurrent(display);
        string? appliedOption = null;
        void RenderChoice()
        {
            var option = selected;
            bool saved = option.OptionId == state.PendingDraft?.SelectedOptionId;
            if (Next() is { } next) next.IsEnabled = saved && _gear is not null;
            action.Clear();
            string detail = _copy.Format("Resources.OptionDetail", option.KarmaInvestment,
                option.NuyenFromKarma.ToString("N0", _copy.DisplayCulture),
                option.TotalStartingNuyen.ToString("N0", _copy.DisplayCulture));
            if (option.OptionId == appliedOption)
            {
                var message = NativeTheme.Body(_copy["Resources.AlreadyApplied"] + " " + detail);
                message.AutomationId = "creation-resources-already-applied";
                action.Add(message);
                if (Navigation.NavigationStack.Count > 1)
                {
                    var done = NativeTheme.PrimaryButton(_copy["Resources.Done"]);
                    done.AutomationId = "creation-resources-done";
                    done.Clicked += async (_, _) =>
                    {
                        if (!done.IsEnabled || !Current() || !action.Contains(done)
                            || Navigation.ModalStack.Count != 0 || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
                        done.IsEnabled = false;
                        await Navigation.PopAsync(animated: false);
                    };
                    action.Add(done);
                }
                return;
            }
            if (saved)
            {
                action.Add(NativeTheme.Body(detail));
                return;
            }
            Border? choice = null;
            choice = NativeTheme.NavigationRow(
                option.KarmaInvestment == 0 ? _copy["Resources.KeepAllKarma"]
                    : _copy.Format("Resources.ConvertKarma", option.KarmaInvestment),
                detail,
                () => Current() && ReferenceEquals(selected, option)
                    ? OpenPreviewAsync(state, option.OptionId, action, choice!, slider!, Next(),
                        () => ReferenceEquals(selected, option) && slider!.Value == option.KarmaInvestment,
                        () => { appliedOption = option.OptionId; RenderChoice(); }) : Task.CompletedTask,
                true, $"creation-resources-option-{Token(option.OptionId)}");
            action.Add(choice);
        }

        _body.Add(NativeTheme.FieldLabel(_copy["Resources.KarmaToNuyen"]));
        slider = new CreationIntegerSlider("creation-resources-karma-slider", _copy["Resources.KarmaToNuyen"],
            () => selected.KarmaInvestment,
            () => (available[0].KarmaInvestment, available[^1].KarmaInvestment,
                _previewLifetime is null && _continueLifetime is null),
            target =>
            {
                if (Current() && available.FirstOrDefault(row => row.KarmaInvestment == target) is { } option)
                {
                    selected = option;
                    RenderChoice();
                }
                return Task.CompletedTask;
            }, canSelect: value => available.Any(row => row.KarmaInvestment == value));
        _body.Add(slider);
        _body.Add(slider.RatingScale);
        if (!available.Any(option => option.KarmaInvestment > 0))
        {
            var explanation = NativeTheme.Body(_copy["Resources.ConversionUnavailable"], NativeTheme.Muted);
            explanation.AutomationId = "creation-resources-conversion-unavailable";
            _body.Add(explanation);
        }
        _body.Add(action);
        RenderChoice();
    }

    private void AddGearRoute(CharacterCreationResourcesInteractionState state)
    {
        Button next = NativeTheme.PrimaryButton(CreationFlowStrings.Get("Resources.ContinueNext", "Continue to gear"));
        next.AutomationId = "creation-resources-open-gear";
        next.IsEnabled = state.PendingDraft is { } pending && _gear is not null
            && state.Options.Any(option => option.IsEnabled && option.Blockers.Count == 0
                && option.OptionId == pending.SelectedOptionId);
        long appearance = CaptureAppearanceGeneration();
        next.Clicked += async (_, _) => await ContinueSavedAsync(state, next, appearance);
        SetReviewNavigationNext(next);
        // A saved budget needs a discoverable next action as well as menu/swipe navigation.
        next.IsVisible = true;
        _body.Add(next);
        if (_gear is null) _body.Add(NativeTheme.Body(_copy["Resources.GearUnavailable"], NativeTheme.Muted));
    }

    private async Task ContinueSavedAsync(CharacterCreationResourcesInteractionState state, Button next, long appearance)
    {
        if (!next.IsEnabled || _continueLifetime is not null || _previewLifetime is not null || _loadedDisplay is not { } display || _gear is null) return;
        var navigation = Navigation;
        var stack = navigation.NavigationStack.ToArray();
        bool Current() => _ready && IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(state, _authority) && state.PendingDraft is not null
            && ReferenceEquals(next.Parent, _body) && Coordinator.IsCreationCatalogDisplayCurrent(display)
            && ReferenceEquals(stack.LastOrDefault(), this) && navigation.NavigationStack.SequenceEqual(stack);
        if (!Current()) return;
        using var lifetime = new CancellationTokenSource();
        _continueLifetime = lifetime;
        next.IsEnabled = false;
        next.Text = CreationFlowStrings.Get("Resources.OpeningNext", "Opening gear…");
        bool unavailable = false;
        try
        {
            var page = await Coordinator.PrepareSavedCreationResourcesNextPageAsync(
                _resources, _gear, display, state, lifetime.Token);
            if (!Current() || lifetime.IsCancellationRequested) return;
            if (page is null || !page.IsPreparedDisplayCurrent) { unavailable = true; return; }
            await navigation.PushAsync(page, animated: false);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException) { unavailable = true; }
        finally
        {
            if (ReferenceEquals(_continueLifetime, lifetime)) _continueLifetime = null;
            if (Current())
            {
                next.IsEnabled = true;
                next.Text = CreationFlowStrings.Get("Resources.ContinueNext", "Continue to gear");
                const string id = "creation-resources-saved-next-unavailable";
                if (unavailable && !_body.Children.OfType<Label>().Any(x => x.AutomationId == id))
                {
                    var feedback = NativeTheme.Body(CreationFlowStrings.Get("Resources.NextUnavailable",
                        "Your budget is saved. Gear could not be opened. Try Continue again; this will not save twice."), NativeTheme.Muted);
                    feedback.AutomationId = id;
                    _body.Insert(_body.Children.IndexOf(next) + 1, feedback);
                }
            }
        }
    }

    private async Task OpenPreviewAsync(
        CharacterCreationResourcesInteractionState state,
        string optionId, VerticalStackLayout action, Border choice,
        CreationIntegerSlider slider, Button? next, Func<bool> isSelected, Action showApplied)
    {
        if (_continueLifetime is not null || _previewLifetime is not null
            || _loadedDisplay is not { } original) return;
        long appearance = CaptureAppearanceGeneration();
        var navigation = Navigation;
        var stack = navigation.NavigationStack.ToArray();
        if (choice.Content is not Grid choiceGrid
            || choiceGrid.Children.OfType<Button>().SingleOrDefault() is not { } button) return;
        bool Current() => _ready && IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(state, _authority) && ReferenceEquals(original, _loadedDisplay)
            && Coordinator.IsCreationCatalogDisplayCurrent(original)
            && CreationResourcesPhoneAuthority.IsBound(state, original)
            && ReferenceEquals(action.Parent, _body) && action.Contains(choice)
            && ReferenceEquals(choice.Content, choiceGrid) && ReferenceEquals(button.Parent, choiceGrid)
            && ReferenceEquals(slider.Parent, _body) && isSelected()
            && (next is null || ReferenceEquals(next.Parent, _body))
            && ReferenceEquals(stack.LastOrDefault(), this)
            && navigation.ModalStack.Count == 0 && navigation.NavigationStack.SequenceEqual(stack);
        if (!button.IsEnabled || !Current()) return;
        using var lifetime = new CancellationTokenSource();
        _previewLifetime = lifetime;
        button.IsEnabled = false;
        slider.UpdateProjection();
        if (next is not null) next.IsEnabled = false;
        foreach (var oldFeedback in action.Children.OfType<Label>()
            .Where(label => label.AutomationId == "creation-resources-preview-status").ToArray())
            action.Remove(oldFeedback);
        var progress = new ActivityIndicator { IsRunning = true, AutomationId = "creation-resources-preview-progress" };
        var feedback = NativeTheme.Body(_copy["Resources.Calculating"], NativeTheme.Muted);
        feedback.AutomationId = "creation-resources-preview-status";
        action.Add(progress);
        action.Add(feedback);
        bool unavailable = false;
        try
        {
            var review = await Task.Run(() => Coordinator.ReadCreationAuthority(original, () =>
            {
                var candidate = _resources.Prepare(original, optionId);
                bool exact = candidate.PreparedPreview is { } preview && candidate.State is { } reviewed
                    && string.Equals(preview.SelectedOption.OptionId, optionId, StringComparison.Ordinal)
                    && CreationResourcesPhoneAuthority.PreparedMatches(preview, state, original)
                    && CreationResourcesPhoneAuthority.PreparedMatches(preview, reviewed, original);
                return (Result: candidate, Exact: exact, AlreadyApplied: !exact &&
                    CreationResourcesPhoneAuthority.IsAppliedCompositeChoice(candidate, state, original, optionId));
            }, lifetime.Token), lifetime.Token);
            if (lifetime.IsCancellationRequested || !ReferenceEquals(_previewLifetime, lifetime) || !Current()) return;
            if (review.AlreadyApplied)
            {
                // Core has already applied this exact amount as part of the starter draft.
                // No standalone Resources receipt exists, so never confirm or synthesize one.
                progress.IsRunning = false;
                _previewLifetime = null;
                slider.UpdateProjection();
                showApplied();
                return;
            }
            var result = review.Result;
            if (result.PreparedPreview is not { } prepared || !review.Exact
                || !string.Equals(result.Outcome, CharacterCreationResourcesOutcomes.Available, StringComparison.Ordinal))
            {
                unavailable = true;
                return;
            }
            await navigation.PushAsync(new CreationResourcesPreviewPage(
                Coordinator, _resources, _overview, prepared, _copy, original, result.State));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException) { unavailable = true; }
        finally
        {
            bool ownsOperation = ReferenceEquals(_previewLifetime, lifetime);
            if (ownsOperation) _previewLifetime = null;
            if (ownsOperation && !lifetime.IsCancellationRequested && Current())
            {
                progress.IsRunning = false;
                action.Remove(progress);
                action.Remove(feedback);
                button.IsEnabled = true;
                slider.UpdateProjection();
                if (next is not null) next.IsEnabled = state.PendingDraft?.SelectedOptionId == optionId && _gear is not null;
                if (unavailable)
                {
                    feedback.Text = _copy["Resources.CalculationUnavailable"];
                    action.Add(feedback);
                }
            }
        }
    }

    private void AddBinding(CharacterCreationResourcesInteractionState state)
    {
        Label binding = NativeTheme.Body(_copy.Format(
            "Resources.Binding",
            state.Binding.ContentRevision,
            state.Binding.SavedRevision,
            ShortDigest(state.SnapshotDigest),
            ShortDigest(state.Binding.SourceDigest)), NativeTheme.Muted);
        binding.AutomationId = "creation-resources-binding";
        _technicalDetails.Add(binding);
        _technicalDetails.Add(ExactValue(
            "Common.WorkspaceRevision",
            "creation-resources-binding-content-revision",
            state.Binding.ContentRevision.ToString(CultureInfo.InvariantCulture)));
        _technicalDetails.Add(ExactValue(
            "Resources.SavedRevision",
            "creation-resources-binding-saved-revision",
            state.Binding.SavedRevision.ToString(CultureInfo.InvariantCulture)));
        _technicalDetails.Add(ExactValue("Resources.SnapshotDigest", "creation-resources-binding-snapshot-digest", state.SnapshotDigest));
        _technicalDetails.Add(ExactValue(
            "Resources.CharacterDigest",
            "creation-resources-binding-raw-character-xml-digest",
            state.Binding.RawCharacterXmlDigest));
        _technicalDetails.Add(ExactValue(
            "Resources.AuxiliaryDigest",
            "creation-resources-binding-auxiliary-state-digest",
            state.Binding.AuxiliaryStateDigest));
        _technicalDetails.Add(ExactValue(
            "Resources.PrerequisiteDigest",
            "creation-resources-binding-prerequisite-draft-digest",
            state.Binding.PrerequisiteDraftDigest));
    }

    private void AddBudget(
        CharacterCreationResourcesBudget budget,
        string title,
        string automationId)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(title));
        card.Add(NativeTheme.Metric(_copy["Resources.PriorityNuyen"], Nuyen(budget.PriorityNuyen)));
        card.Add(NativeTheme.Metric(_copy["Resources.KarmaInvested"], budget.KarmaInvestment.ToString(_copy.DisplayCulture)));
        card.Add(NativeTheme.Metric(_copy["Resources.StartingNuyen"], Nuyen(budget.TotalStartingNuyen)));
        card.Add(NativeTheme.Metric(_copy["Resources.KnownPurchases"], Nuyen(budget.KnownPurchaseCost)));
        card.Add(NativeTheme.Metric(_copy["Common.Remaining"], Nuyen(budget.RemainingNuyen)));
        card.Add(NativeTheme.Metric(_copy["Resources.CarryoverLimit"], Nuyen(budget.CarryoverLimit)));
        if (!budget.IsExact)
            card.Add(NativeTheme.Body(_copy["Resources.IncompleteBudget"], NativeTheme.Danger));
        _technicalDetails.Add(ExactValue(
            "Resources.PriorityNuyen",
            $"{automationId}-priority-nuyen",
            budget.PriorityNuyen.ToString(CultureInfo.InvariantCulture)));
        _technicalDetails.Add(ExactValue(
            "Resources.KarmaInvested",
            $"{automationId}-karma-investment",
            budget.KarmaInvestment.ToString(CultureInfo.InvariantCulture)));
        _technicalDetails.Add(ExactValue(
            "Resources.StartingNuyen",
            $"{automationId}-total-starting-nuyen",
            budget.TotalStartingNuyen.ToString(CultureInfo.InvariantCulture)));
        foreach (string blocker in budget.Blockers)
            card.Add(NativeTheme.Body(blocker, NativeTheme.Danger));
        Border border = NativeTheme.Card(card);
        border.AutomationId = automationId;
        SemanticProperties.SetDescription(
            border,
            _copy.Format("Resources.BudgetSemantic", budget.TotalStartingNuyen, budget.RemainingNuyen));
        _body.Add(border);
    }

    private void AddAuthority(CharacterCreationResourcesInteractionState state)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(_copy["Resources.CoreAuthority"]));
        card.Add(NativeTheme.Metric(_copy["Resources.BuildMethod"], state.Authority.BuildMethod));
        card.Add(NativeTheme.Metric(_copy["Resources.ResourceRank"], state.PendingDraft?.FinalizationContribution.PriorityRank
            ?? state.PrerequisiteDraft?.Assignments.SingleOrDefault(assignment => string.Equals(
                assignment.CategoryId,
                CharacterCreationPriorityCategoryIds.Resources,
                StringComparison.Ordinal))?.Rank
            ?? _copy["Common.Unavailable"]));
        card.Add(NativeTheme.Metric(_copy["Resources.MaximumConversion"], state.Authority.MaximumKarmaInvestment.ToString(_copy.DisplayCulture)));
        card.Add(NativeTheme.Metric(_copy["Resources.MaximumAvailability"], state.Authority.MaximumAvailability.ToString(_copy.DisplayCulture)));
        _technicalDetails.Add(ExactValue("Resources.CoreAuthority", "creation-resources-authority-digest", state.Binding.AuthorityDigest));
        _technicalDetails.Add(ExactValue("Resources.SourceDigest", "creation-resources-source-digest", state.Binding.SourceDigest));
        _technicalDetails.Add(ExactValue("Common.Rules", "creation-resources-rules-digest", state.Binding.RulesDigest));
        _technicalDetails.Add(ExactValue("Common.Runtime", "creation-resources-runtime-digest", state.Binding.RuntimeDigest));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "creation-resources-authority";
        _body.Add(border);
    }

    private void AddBlockers(string title, IReadOnlyList<string> blockers, string automationId)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(title));
        foreach (string blocker in blockers.Distinct(StringComparer.Ordinal))
            card.Add(NativeTheme.Body(blocker, NativeTheme.Danger));
        Border border = NativeTheme.Card(card);
        border.AutomationId = automationId;
        _body.Add(border);
    }

    private string Nuyen(decimal value)
        => value.ToString("N0", _copy.DisplayCulture) + " ¥";

    private static string Token(string value)
        => new string(value.Select(character => char.IsLetterOrDigit(character)
            ? char.ToLowerInvariant(character)
            : '-').ToArray()).Trim('-');

    private string ShortDigest(string value)
        => string.IsNullOrWhiteSpace(value) ? _copy["Common.Unavailable"] : value[..Math.Min(19, value.Length)];

    private void AddTechnicalDetailsDisclosure()
    {
        if (!NativeTheme.TechnicalDetailsEnabled) return;
        Button toggle = NativeTheme.SecondaryButton(_copy["Resources.ShowDetails"]);
        toggle.AutomationId = "creation-resources-technical-details-toggle";
        toggle.Clicked += (_, _) =>
        {
            // A refresh replaces the button but retains the details container.
            // A queued click from the detached tree must not toggle its successor.
            if (!ReferenceEquals(toggle.Parent, _body))
                return;
            _technicalDetails.IsVisible = !_technicalDetails.IsVisible;
            toggle.Text = _copy[_technicalDetails.IsVisible
                ? "Resources.HideDetails"
                : "Resources.ShowDetails"];
        };
        _body.Add(toggle);
        _body.Add(_technicalDetails);
    }

    private View ExactValue(string labelKey, string automationId, string value)
    {
        Label label = NativeTheme.Body(value, NativeTheme.Muted);
        label.AutomationId = automationId;
        label.LineBreakMode = LineBreakMode.CharacterWrap;
        return new VerticalStackLayout
        {
            Spacing = 2,
            Children = { NativeTheme.FieldLabel(_copy[labelKey]), label }
        };
    }
}

public sealed class CreationResourcesPreviewPage : NativePageBase
{
    private readonly ICharacterCreationResourcesInteractionPresenter _resources;
    private readonly ICharacterOverviewPresenter _overview;
    private readonly CharacterCreationResourcesPreparedPreview _prepared;
    private readonly CharacterOverviewState _original;
    private CharacterCreationResourcesInteractionState? _initialAuthority;
    private bool _ready;
    private bool _loading = true;
    private bool _submitted;
    private bool _saving;
    private Button? _confirm;
    private Label? _confirmationStatus;
    private ActivityIndicator? _saveProgress;
    private readonly AndroidSurfaceCopy _copy;
    private VerticalStackLayout _technicalDetails = new() { Spacing = 6 };
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private CharacterCreationResourcesReceipt? _receipt;
    private string? _failure;
    private CancellationTokenSource? _forwardLifetime;
    private bool _nextStepUnavailable;

    public CreationResourcesPreviewPage(
        RunnerSessionCoordinator coordinator,
        ICharacterCreationResourcesInteractionPresenter resources,
        ICharacterOverviewPresenter overview,
        CharacterCreationResourcesPreparedPreview prepared,
        AndroidSurfaceCopy copy, CharacterOverviewState? original = null,
        CharacterCreationResourcesInteractionState? authority = null) : base(coordinator)
    {
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
        _overview = overview ?? throw new ArgumentNullException(nameof(overview));
        _prepared = prepared ?? throw new ArgumentNullException(nameof(prepared));
        _original = original ?? coordinator.State;
        _initialAuthority = authority;
        _copy = copy ?? throw new ArgumentNullException(nameof(copy));
        Title = _copy["ResourcesPreview.PageTitle"];
        AutomationId = "creation-resources-preview-page";
        Content = WithReviewNavigation(new ScrollView { Content = _body });
    }

    protected override void OnDisappearing()
    {
        // Cancel only next-page reads, never an already admitted durable save.
        _forwardLifetime?.Cancel();
        base.OnDisappearing();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken ct)
    {
        _ready = false;
        _loading = true;
        Refresh();
        // Prepare already read and validated this exact Core state. Consume it
        // only for the first appearance; returning to the page must read again.
        var candidate = _initialAuthority;
        _initialAuthority = null;
        try
        {
            if (_submitted || !Coordinator.IsCreationCatalogDisplayCurrent(_original)) return;
            _ready = await Task.Run(() => Coordinator.ReadCreationAuthority(_original, () =>
            {
                if (candidate is not null
                    && CreationResourcesPhoneAuthority.PreparedMatches(_prepared, candidate, _original))
                    return true;
                var load = _resources.Load(_original);
                return load.State is { } current
                    && CreationResourcesPhoneAuthority.PreparedMatches(_prepared, current, _original);
            }, ct), ct);
        }
        finally { if (!ct.IsCancellationRequested) _loading = false; }
    }

    protected override void Refresh()
    {
        // Preserve the issued controls and scroll position during confirmation,
        // but never retain another account or runner's private preview.
        if ((_saving || _forwardLifetime is not null) && Coordinator.CanDisplayCreationPurchase(_original)) return;
        if (_saveProgress is { } previousProgress)
            previousProgress.IsVisible = previousProgress.IsRunning = false;
        _confirm = null;
        _confirmationStatus = null;
        _saveProgress = null;
        _body.Clear();
        _technicalDetails = new() { Spacing = 6 };
        _body.Add(NativeTheme.Title(_copy["ResourcesPreview.Title"]));
        if (!Coordinator.CanDisplayCreationPurchase(_original))
        {
            _body.Add(NativeTheme.Body(_copy["ResourcesPreview.ConfirmStale"], NativeTheme.Danger));
            return;
        }
        if (_loading)
        {
            _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "creation-resources-preview-loading" });
            return;
        }
        AddBudgetComparison();
        AddContribution();

        if (_receipt is { } receipt)
        {
            VerticalStackLayout applied = new() { Spacing = 6 };
            applied.Add(NativeTheme.Eyebrow(_copy["ResourcesPreview.Saved"]));
            if (_nextStepUnavailable) applied.Add(NativeTheme.Body(
                CreationFlowStrings.Get("Resources.NextUnavailable", "Your budget is saved. Gear could not be opened. Try Continue again; this will not save twice."), NativeTheme.Muted));
            else if (_failure is not null) applied.Add(NativeTheme.Body(_failure, NativeTheme.Muted));
            _technicalDetails.Add(NativeTheme.Metric(_copy["Common.Receipt"], receipt.ReceiptId));
            _technicalDetails.Add(NativeTheme.Metric(_copy["Common.WorkspaceRevision"], receipt.WorkspaceRevision.ToString(_copy.DisplayCulture)));
            _technicalDetails.Add(NativeTheme.Metric(_copy["Common.DraftRevision"], receipt.DraftRevision.ToString(_copy.DisplayCulture)));
            _technicalDetails.Add(NativeTheme.Body(_copy.Format("ResourcesPreview.ReceiptDigest", ShortDigest(receipt.ReceiptDigest)), NativeTheme.Muted));
            _technicalDetails.Add(CreateReceiptDetails(receipt));
            Border receiptCard = NativeTheme.Card(applied);
            receiptCard.AutomationId = "creation-resources-confirm-receipt";
            _body.Add(receiptCard);
            Button next = NativeTheme.PrimaryButton(CreationFlowStrings.Get("Resources.ContinueNext", "Continue to gear"));
            next.AutomationId = "creation-resources-continue-next";
            next.IsEnabled = CanContinueSaved();
            next.Clicked += async (_, _) => await RunAsync(() => ContinueToNextAsync(CaptureAppearanceGeneration()));
            _confirm = next;
            SetReviewNavigationNext(next);
            // Save now acknowledges its receipt before loading the next catalog.
            next.IsVisible = true;
            _body.Add(next);
            _body.Add(NativeTheme.TechnicalDetails(_technicalDetails, "creation-resources-preview-details"));
            return;
        }

        if (!string.IsNullOrWhiteSpace(_failure))
        {
            Label failure = NativeTheme.Body(_failure, NativeTheme.Danger);
            failure.AutomationId = "creation-resources-confirm-failed";
            _body.Add(NativeTheme.Card(failure));
        }

        bool exact = !_submitted && _ready && Coordinator.IsCreationCatalogDisplayCurrent(_original);
        Button confirm = NativeTheme.PrimaryButton(_copy["ResourcesPreview.Confirm"]);
        confirm.AutomationId = "creation-resources-confirm";
        confirm.IsEnabled = exact;
        confirm.Clicked += async (_, _) => await RunAsync(ConfirmAsync);
        _confirm = confirm;
        _body.Add(confirm);
        Label warning = NativeTheme.Body(
            exact
                ? _copy["ResourcesPreview.ConfirmExact"]
                : _copy["ResourcesPreview.ConfirmStale"],
            exact ? NativeTheme.Muted : NativeTheme.Danger);
        warning.AutomationId = "creation-resources-confirm-authority";
        _confirmationStatus = warning;
        _body.Add(warning);
        _saveProgress = new ActivityIndicator
        {
            IsVisible = false, IsRunning = false,
            AutomationId = "creation-resources-save-progress"
        };
        _body.Add(_saveProgress);
        _body.Add(NativeTheme.TechnicalDetails(_technicalDetails, "creation-resources-preview-details"));
    }

    private async Task ConfirmAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (_submitted || !_ready || !IsCurrentAppearanceGeneration(appearance)
            || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            || !Coordinator.IsCreationCatalogDisplayCurrent(_original)) return;
        _submitted = true;
        _ready = false;
        _failure = null;
        _saving = true;
        if (_confirm is { } confirm)
        {
            confirm.IsEnabled = false;
            confirm.Text = CreationFlowStrings.Get("Resources.Saving", "Saving budget…");
        }
        if (_confirmationStatus is { } status)
        {
            status.Text = CreationFlowStrings.Get("Resources.SavingDetail", "Saving your resource budget. Please wait…");
            NativeTheme.BindColor(status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        }
        ActivityIndicator? progress = _saveProgress;
        if (progress is not null) progress.IsVisible = progress.IsRunning = true;
        try
        {
            // The ordinary wizard acknowledges the committed budget first.
            // Continue retains the full fresh-authority checks for the next step.
            bool refreshForProof = false;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            refreshForProof = AndroidE2EAuthority.Enabled;
#endif
            var result = await Coordinator.ConfirmCreationResourcesPurchaseAsync(
                _resources, _original, _prepared, refreshAfterCommit: refreshForProof);
            if (result.Receipt is not { } receipt
                || result.Outcome is not (CharacterCreationResourcesOutcomes.Applied or CharacterCreationResourcesOutcomes.Replayed)
                || !CreationResourcesPhoneAuthority.ReceiptMatches(_prepared, receipt))
            {
                _failure = result.Outcome == "outcome-unknown"
                    ? CreationFlowStrings.Get("Purchases.OutcomeUnknown", "The result could not be verified. Reopen the character before making another purchase.")
                    : result.Blockers.FirstOrDefault() ?? CharacterCreationResourcesInteractionBlockers.ReceiptMismatch;
                return;
            }
            // Retain the durable receipt before refreshing. Refresh failure is not
            // mutation failure and must not permit a second submission.
            _receipt = receipt;
            // Saved is justified by the verified receipt, not by an optimistic
            // overview revision. An account change still hides this whole view.
            if (!refreshForProof) return;
            if (result.RefreshedState is not { } refreshed
                || !CreationResourcesPhoneAuthority.RefreshedStateMatches(_prepared, receipt, refreshed)
                || !Coordinator.CanDisplayCreationPurchase(_original))
            {
                _failure = CreationFlowStrings.Get("Purchases.SavedReopen", "Saved. Reopen the character to refresh this view.");
                return;
            }
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            if (AndroidE2EAuthority.Enabled)
            {
                if (!CreationResourcesPhoneAuthority.TryNormalizeRawCharacterXmlSha256(
                        receipt.RawCharacterXmlDigest,
                        out string expectedPayloadSha256))
                {
                    _failure = CharacterCreationResourcesInteractionBlockers.RefreshAuthorityRequired;
                    return;
                }
                NativeWorkspaceAuthoritySnapshot? proofAuthority =
                    await Coordinator.RefreshApi36ProofWorkspaceAuthorityAsync(
                        receipt.WorkspaceId,
                        receipt.WorkspaceRevision,
                        receipt.SavedRevision,
                        expectedPayloadSha256,
                        CancellationToken.None);
                if (proofAuthority is null)
                {
                    _failure = CharacterCreationResourcesInteractionBlockers.RefreshAuthorityRequired;
                    return;
                }
            }
#endif
            await ContinueToNextAsync(appearance);
        }
        finally
        {
            _saving = false;
            if (progress is not null) progress.IsVisible = progress.IsRunning = false;
        }
    }

    private bool CanContinueSaved() => _receipt is not null
        && Coordinator.CanDisplayCreationPurchase(_original) && Coordinator.State.Profile?.Created == false;

    internal static View CreateReceiptDetails(CharacterCreationResourcesReceipt receipt)
    {
        var details = new VerticalStackLayout { Spacing = 6, AutomationId = "creation-resources-receipt-details" };
        details.Add(ExactValue("creation-resources-receipt-option-id", receipt.OptionId));
        details.Add(ExactValue("creation-resources-receipt-workspace-revision", receipt.WorkspaceRevision.ToString(CultureInfo.InvariantCulture)));
        details.Add(ExactValue("creation-resources-receipt-saved-revision", receipt.SavedRevision.ToString(CultureInfo.InvariantCulture)));
        details.Add(ExactValue("creation-resources-receipt-draft-revision", receipt.DraftRevision.ToString(CultureInfo.InvariantCulture)));
        details.Add(ExactValue("creation-resources-receipt-total-starting-nuyen", receipt.TotalStartingNuyen.ToString(CultureInfo.InvariantCulture)));
        details.Add(ExactValue("creation-resources-receipt-preview-digest", receipt.PreviewDigest));
        details.Add(ExactValue("creation-resources-receipt-draft-digest", receipt.DraftDigest));
        details.Add(ExactValue("creation-resources-receipt-digest", receipt.ReceiptDigest));
        return details;
    }

    private async Task ContinueToNextAsync(long appearance)
    {
        if (_forwardLifetime is not null || !CanContinueSaved()) return;
        var navigation = Navigation;
        var stack = navigation.NavigationStack.ToArray();
        bool Current() => IsCurrentAppearanceGeneration(appearance) && CanContinueSaved()
            && ReferenceEquals(stack.LastOrDefault(), this) && navigation.NavigationStack.SequenceEqual(stack);
        if (!Current()) return;
        using var lifetime = new CancellationTokenSource();
        _forwardLifetime = lifetime;
        _nextStepUnavailable = false;
        if (_confirm is { } next)
        {
            next.IsEnabled = false;
            next.Text = CreationFlowStrings.Get("Resources.OpeningNext", "Opening gear…");
        }
        if (_confirmationStatus is { } status)
            status.Text = CreationFlowStrings.Get("Resources.OpeningNext", "Opening gear…");
        try
        {
            var page = await Coordinator.PrepareCreationAfterResourcesPageAsync(
                _resources, _original, _prepared, _receipt!, lifetime.Token);
            if (!Current() || lifetime.IsCancellationRequested) return;
            if (page is null || !page.IsPreparedDisplayCurrent) { _nextStepUnavailable = true; return; }
            await navigation.PushAsync(page, animated: false);
            if (navigation.NavigationStack.SequenceEqual(stack.Append(page))) navigation.RemovePage(this);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        { if (Current()) _nextStepUnavailable = true; }
        finally
        {
            if (ReferenceEquals(_forwardLifetime, lifetime)) _forwardLifetime = null;
            if (!_saving) Refresh();
        }
    }

    private void AddBudgetComparison()
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(_copy["ResourcesPreview.ExactDelta"]));
        card.Add(NativeTheme.Metric(_copy["ResourcesPreview.KarmaBefore"], _prepared.BudgetBefore.KarmaInvestment.ToString(_copy.DisplayCulture)));
        card.Add(NativeTheme.Metric(_copy["ResourcesPreview.KarmaAfter"], _prepared.BudgetAfter.KarmaInvestment.ToString(_copy.DisplayCulture)));
        card.Add(NativeTheme.Metric(_copy["ResourcesPreview.StartingBefore"], Nuyen(_prepared.BudgetBefore.TotalStartingNuyen)));
        card.Add(NativeTheme.Metric(_copy["ResourcesPreview.StartingAfter"], Nuyen(_prepared.BudgetAfter.TotalStartingNuyen)));
        card.Add(NativeTheme.Metric(_copy["ResourcesPreview.RemainingAfter"], Nuyen(_prepared.BudgetAfter.RemainingNuyen)));
        card.Add(NativeTheme.Metric(_copy["ResourcesPreview.CarryoverExcess"], Nuyen(_prepared.BudgetAfter.CarryoverExcess)));
        _technicalDetails.Add(ExactValue(
            "creation-resources-preview-total-starting-nuyen",
            _prepared.BudgetAfter.TotalStartingNuyen.ToString(CultureInfo.InvariantCulture)));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "creation-resources-preview-budget";
        _body.Add(border);
    }

    private void AddContribution()
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(_copy["ResourcesPreview.Finalization"]));
        card.Add(NativeTheme.Metric(_copy["ResourcesPreview.PriorityRank"], _prepared.FinalizationContribution.PriorityRank));
        card.Add(NativeTheme.Metric(_copy["ResourcesPreview.PriorityGrant"], Nuyen(_prepared.FinalizationContribution.StartingNuyen)));
        card.Add(NativeTheme.Metric(_copy["ResourcesPreview.KarmaConverted"], _prepared.FinalizationContribution.NuyenKarma.ToString(_copy.DisplayCulture)));
        _technicalDetails.Add(NativeTheme.Body(_copy.Format("ResourcesPreview.Preview", ShortDigest(_prepared.PreviewDigest)), NativeTheme.Muted));
        _technicalDetails.Add(ExactValue("creation-resources-preview-option-id", _prepared.SelectedOption.OptionId));
        _technicalDetails.Add(ExactValue(
            "creation-resources-preview-priority-grant",
            _prepared.FinalizationContribution.StartingNuyen.ToString(CultureInfo.InvariantCulture)));
        _technicalDetails.Add(ExactValue("creation-resources-preview-digest", _prepared.PreviewDigest));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "creation-resources-preview-contribution";
        _body.Add(border);
    }

    private string Nuyen(decimal value)
        => value.ToString("N0", _copy.DisplayCulture) + " ¥";

    private string ShortDigest(string value)
        => string.IsNullOrWhiteSpace(value) ? _copy["Common.Unavailable"] : value[..Math.Min(19, value.Length)];

    private static Label ExactValue(string automationId, string value)
    {
        Label label = NativeTheme.Body(value, NativeTheme.Muted);
        label.AutomationId = automationId;
        label.LineBreakMode = LineBreakMode.CharacterWrap;
        return label;
    }
}

internal static class CreationResourcesPhoneAuthority
{
    public static bool TryNormalizeRawCharacterXmlSha256(
        string? digest,
        out string sha256)
    {
        sha256 = string.Empty;
        if (!CharacterCreationResourcesRules.IsCanonicalDigest(digest))
        {
            return false;
        }
        sha256 = digest!.Substring("sha256:".Length, 64);
        return true;
    }

    public static bool IsBound(
        CharacterCreationResourcesInteractionState state,
        CharacterOverviewState overview)
        => overview.Profile?.Created == false
           && overview.WorkspaceId is { } workspaceId
           && overview.CreationWizard is { CharacterCreated: false } wizard
           && state.Binding.WorkspaceId == workspaceId
           && state.Binding.WorkspaceRevision == overview.ContentRevision
           && state.Binding.ContentRevision == overview.ContentRevision
           && state.Binding.SavedRevision == overview.SavedRevision
           && wizard.WorkspaceRevision == overview.ContentRevision
           && string.Equals(wizard.WorkspaceId, workspaceId.Value, StringComparison.Ordinal)
           && CharacterCreationResourcesRules.DigestsEqual(
               state.Binding.RawCharacterXmlDigest,
               wizard.ContentDigest)
           && CharacterCreationResourcesRules.IsCanonicalDigest(state.SnapshotDigest)
           && IsLowerRawSha256(state.Binding.AuxiliaryStateDigest)
           && CharacterCreationResourcesRules.IsCanonicalDigest(state.Binding.PrerequisiteDraftDigest)
           && CharacterCreationResourcesRules.IsCanonicalDigest(state.Binding.AuthorityDigest)
           && CharacterCreationResourcesRules.IsCanonicalDigest(state.Binding.SourceDigest)
           && CharacterCreationResourcesRules.IsCanonicalDigest(state.Binding.RulesDigest)
           && CharacterCreationResourcesRules.IsCanonicalDigest(state.Binding.RuntimeDigest);

    private static bool IsLowerRawSha256(string? value)
        => value is { Length: 64 }
           && value.All(static character =>
               character is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static bool IsReady(
        CharacterCreationResourcesInteractionState state,
        CharacterOverviewState overview)
        => IsBound(state, overview)
           && state.CanEdit
           && state.Blockers.Count == 0
           && state.Budget.IsExact
           && state.Budget.Blockers.Count == 0
           && CharacterCreationResourcesRules.IsValidAuthority(state.Authority)
           && CharacterCreationResourcesRules.DigestsEqual(
               state.Binding.AuthorityDigest,
               state.Authority.AuthorityDigest)
           && CharacterCreationResourcesRules.DigestsEqual(
               state.Binding.SourceDigest,
               state.Authority.SourceDigest)
           && CharacterCreationResourcesRules.DigestsEqual(
               state.Binding.RulesDigest,
               state.Authority.RulesDigest)
           && CharacterCreationResourcesRules.DigestsEqual(
               state.Binding.RuntimeDigest,
               state.Authority.RuntimeDigest)
           && state.Options.Any(option => BudgetMatchesEnabledOption(option, state.Budget));

    private static bool BudgetMatchesEnabledOption(
        CharacterCreationResourceAllocationOption option,
        CharacterCreationResourcesBudget budget)
        => option.IsEnabled
           && option.Blockers.Count == 0
           && CharacterCreationResourcesRules.IsCanonicalDigest(option.OptionDigest)
           && CharacterCreationResourcesRules.DigestsEqual(
               option.OptionDigest,
               CharacterCreationResourcesRules.ComputeAllocationOptionDigest(option))
           && option.KarmaInvestment == budget.KarmaInvestment
           && option.NuyenFromKarma == budget.NuyenFromKarma
           && option.TotalStartingNuyen == budget.TotalStartingNuyen
           && budget.PriorityNuyen + budget.NuyenFromKarma == budget.TotalStartingNuyen;

    public static bool PreparedMatches(
        CharacterCreationResourcesPreparedPreview prepared,
        CharacterCreationResourcesInteractionState state,
        CharacterOverviewState overview)
        => prepared.CanConfirm && prepared.Blockers.Count == 0 && MatchesReview(prepared, state, overview);

    internal static bool IsAppliedCompositeChoice(
        CharacterCreationResourcesInteractionPrepareResult result,
        CharacterCreationResourcesInteractionState issued,
        CharacterOverviewState overview, string optionId)
        => result.Outcome == CharacterCreationResourcesOutcomes.Blocked
           && result.Blockers is [CharacterCreationResourcesBlockers.NoChange]
           && result.PreparedPreview is { CanConfirm: false, Blockers: [CharacterCreationResourcesBlockers.NoChange] } review
           && review.SelectedOption.OptionId == optionId
           && CharacterCreationResourcesRules.IsCanonicalDigest(review.CompositeReviewDigest)
           && result.State is { } current
           && BudgetMatchesEnabledOption(review.SelectedOption, issued.Budget)
           && BudgetMatchesEnabledOption(review.SelectedOption, current.Budget)
           && MatchesReview(review, issued, overview) && MatchesReview(review, current, overview);

    private static bool MatchesReview(
        CharacterCreationResourcesPreparedPreview prepared,
        CharacterCreationResourcesInteractionState state,
        CharacterOverviewState overview)
        => IsReady(state, overview)
           && prepared.Binding == state.Binding
           && CharacterCreationResourcesRules.DigestsEqual(
               prepared.StateSnapshotDigest,
               state.SnapshotDigest)
           && state.Options.Count(option => string.Equals(
               option.OptionId,
               prepared.SelectedOption.OptionId,
               StringComparison.Ordinal)) == 1
           && state.Options.Any(option => string.Equals(
                   option.OptionId,
                   prepared.SelectedOption.OptionId,
                   StringComparison.Ordinal)
               && option.IsEnabled
               && option.Blockers.Count == 0
               && CharacterCreationResourcesRules.DigestsEqual(
                   option.OptionDigest,
                   prepared.SelectedOption.OptionDigest))
           && prepared.RequiresExplicitConfirmation
           && CharacterCreationResourcesRules.IsCanonicalDigest(prepared.PreviewDigest)
           && CharacterCreationResourcesRules.DigestsEqual(
               prepared.PreviewDigest,
               CharacterCreationResourcesRules.ComputePreviewDigest(new CharacterCreationResourcesPreview(
                   CharacterCreationResourcesSchemas.PreviewV1,
                   CharacterCreationWizardStepIds.Resources,
                   prepared.Binding,
                   prepared.Before,
                   prepared.After,
                   prepared.SelectedOption,
                   prepared.BudgetBefore,
                   prepared.BudgetAfter,
                   prepared.FinalizationContribution,
                   prepared.Blockers,
                   prepared.RequiresExplicitConfirmation,
                   prepared.CanConfirm,
                   prepared.PreviewDigest)
               {
                   CompositeReviewDigest = prepared.CompositeReviewDigest
               }))
           && prepared.IdempotencyKey is { Length: > 0 and <= 200 };

    public static bool ReceiptMatches(
        CharacterCreationResourcesPreparedPreview prepared,
        CharacterCreationResourcesReceipt receipt)
        => receipt.WorkspaceId == prepared.Binding.WorkspaceId
           && receipt.PreviousWorkspaceRevision == prepared.Binding.WorkspaceRevision
           && receipt.WorkspaceRevision == receipt.PreviousWorkspaceRevision + 1
           && receipt.PreviousSavedRevision == prepared.Binding.SavedRevision
           && receipt.SavedRevision == receipt.WorkspaceRevision
           && string.Equals(receipt.OptionId, prepared.SelectedOption.OptionId, StringComparison.Ordinal)
           && receipt.KarmaInvestment == prepared.SelectedOption.KarmaInvestment
           && receipt.TotalStartingNuyen == prepared.BudgetAfter.TotalStartingNuyen
           && receipt.RemainingNuyen == prepared.BudgetAfter.RemainingNuyen
           && receipt.DraftRevision == prepared.After.DraftRevision
           && CharacterCreationResourcesRules.DigestsEqual(receipt.PreviewDigest, prepared.PreviewDigest)
           && !receipt.CharacterDocumentChanged
           && CharacterCreationResourcesRules.IsCanonicalDigest(receipt.DraftDigest)
           && CharacterCreationResourcesRules.IsCanonicalDigest(receipt.ReceiptDigest)
           && CharacterCreationResourcesRules.DigestsEqual(
               receipt.ReceiptDigest,
               CharacterCreationResourcesRules.ComputeReceiptDigest(receipt));

    public static bool RefreshedStateMatches(
        CharacterCreationResourcesPreparedPreview prepared,
        CharacterCreationResourcesReceipt receipt,
        CharacterCreationResourcesInteractionState refreshed)
        => refreshed.Binding.WorkspaceId == receipt.WorkspaceId
           && refreshed.Binding.WorkspaceRevision == receipt.WorkspaceRevision
           && refreshed.Binding.ContentRevision == receipt.WorkspaceRevision
           && refreshed.Binding.SavedRevision == receipt.SavedRevision
           && CharacterCreationResourcesRules.DigestsEqual(
               refreshed.Binding.RawCharacterXmlDigest,
               receipt.RawCharacterXmlDigest)
           && CharacterCreationResourcesRules.DigestsEqual(
               refreshed.Binding.PrerequisiteDraftDigest,
               receipt.PrerequisiteDraftDigest)
           && CharacterCreationResourcesRules.DigestsEqual(
               refreshed.Binding.AuthorityDigest,
               receipt.AuthorityDigest)
           && refreshed.PendingDraft is { } draft
           && draft.DraftRevision == receipt.DraftRevision
           && CharacterCreationResourcesRules.DigestsEqual(draft.DraftDigest, receipt.DraftDigest)
           && string.Equals(draft.SelectedOptionId, prepared.SelectedOption.OptionId, StringComparison.Ordinal)
           && refreshed.Budget.TotalStartingNuyen == prepared.BudgetAfter.TotalStartingNuyen
           && refreshed.Budget.RemainingNuyen == prepared.BudgetAfter.RemainingNuyen;
}
