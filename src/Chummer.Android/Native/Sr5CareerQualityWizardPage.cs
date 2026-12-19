using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed record Sr5CareerQualityWizardDependencies(
    Sr5CareerQualityCheckpointStore Store,
    ISr5CareerQualityCheckpointAuthority CheckpointAuthority);

internal sealed record Sr5CareerQualityChoiceGroup(IReadOnlyList<CharacterCareerQualityQuote> Options);

/// <summary>
/// Phone-deep choose step. Labels are display-only; selection and every later
/// transition use Operation + InternalId + SourceId + all Core digests.
/// </summary>
public sealed class Sr5CareerQualityWizardPage : NativePageBase
{
    private readonly CareerQualityEditorState _editor;
    private readonly Sr5CareerQualityCoordinator _authority;
    private readonly Sr5CareerQualityCheckpointStore _store;
    private readonly ISr5CareerQualityCheckpointAuthority _checkpointAuthority;
    private readonly IReadOnlyList<Sr5CareerQualityChoiceGroup> _choices;
    private readonly IReadOnlyDictionary<Sr5CareerQualityChoiceGroup, string> _choiceLabels;
    private IReadOnlyList<Sr5CareerQualityChoiceGroup> _visibleChoices;
    private readonly SearchBar _search;
    private string _searchText = string.Empty;
    private readonly Picker _qualities;
    private readonly Picker _levels;
    private readonly Label _levelLabel;
    private readonly Label _summary;
    private readonly Label _blocker;
    private readonly Label _recovery;
    private readonly Button _review;
    private readonly ActivityIndicator _reviewProgress;
    private readonly Button _resume;
    private readonly Button _resolve;
    private readonly Button _viewReceipt;
    private readonly Button _abandon;
    private CharacterCareerQualityQuote? _selected;
    private Sr5CareerQualityDraft? _recoveryDraft;
    private Sr5CareerQualityCheckpoint? _checkpoint;
    private int _automaticResolutionStarted;
    private bool _selecting;
    private bool _reviewPending;
    private bool _checkpointLoaded;
    private bool _checkpointBlocked;
    private int _reviewQualityIndex;
    private int _reviewLevelIndex;

    public Sr5CareerQualityWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerQualityEditorState editor)
        : this(coordinator, editor, CreateDependencies(coordinator, editor))
    {
    }

    private Sr5CareerQualityWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerQualityEditorState editor,
        Sr5CareerQualityWizardDependencies dependencies)
        : this(
            coordinator,
            editor,
            new Sr5CareerQualityCoordinator(
                new RunnerSessionSr5CareerQualityPresenter(coordinator),
                dependencies.CheckpointAuthority),
            dependencies.Store,
            dependencies.CheckpointAuthority)
    {
    }

    private static Sr5CareerQualityWizardDependencies CreateDependencies(
        RunnerSessionCoordinator coordinator,
        CareerQualityEditorState editor)
    {
        RunnerSessionSr5CareerQualityPresenter ownerAuthority = new(coordinator);
        Sr5CareerQualityLiveCheckpointAuthority checkpointAuthority = new(
            ownerAuthority,
            editor,
            () => new RunnerSessionSr5CareerQualityPresenter(coordinator).Binding);
        return new(
            Sr5CareerQualityCheckpointStore.CreateDefault(checkpointAuthority),
            checkpointAuthority);
    }

    internal Sr5CareerQualityWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerQualityEditorState editor,
        Sr5CareerQualityCoordinator authority,
        Sr5CareerQualityCheckpointStore store,
        ISr5CareerQualityCheckpointAuthority checkpointAuthority) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _checkpointAuthority = checkpointAuthority
            ?? throw new ArgumentNullException(nameof(checkpointAuthority));
        if (coordinator.State.WorkspaceId != editor.WorkspaceId
            || coordinator.State.ContentRevision != editor.WorkspaceRevision
            || coordinator.State.SavedRevision != editor.SavedRevision)
        {
            throw new InvalidOperationException(
                Text("The SR5 quality route requires the exact clean saved runner revision."));
        }

        _choices = SelectableChoices(editor);
        _visibleChoices = _choices;
        _choiceLabels = CreateChoiceLabels(_choices.Select(group => (group, QualityName(group))).ToArray());
        _selected = _choices.FirstOrDefault()?.Options[0];
        Title = Text("Change quality");
        AutomationId = Sr5CareerWizardRoutes.QualityChoose;
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 1 of 3")));
        body.Add(NativeTheme.Title(Text("Change a quality")));
        body.Add(NativeTheme.Body(
            Text("Choose a quality, then check its Karma cost before applying the change."),
            NativeTheme.Muted));
        body.Add(NativeTheme.FieldLabel(Text("Quality")));
        _search = NativeTheme.WithColors(new SearchBar
        {
            AutomationId = "sr5-career-quality-search",
            Placeholder = CreationFlowStrings.Get("Qualities.Search", "Search qualities"),
            TextColor = NativeTheme.Text,
            PlaceholderColor = NativeTheme.Muted,
            BackgroundColor = NativeTheme.Paper
        }, global::Microsoft.Maui.Controls.SearchBar.TextColorProperty,
            global::Microsoft.Maui.Controls.SearchBar.PlaceholderColorProperty,
            global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        _search.TextChanged += (_, _) => SearchQualities();
        body.Add(_search);
        _qualities = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-career-quality-picker",
            Title = Text("Quality"),
            ItemsSource = _choices.Select(group => _choiceLabels[group]).ToArray(),
            SelectedIndex = _choices.Count > 0 ? 0 : -1,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _qualities.SelectedIndexChanged += (_, _) => SelectQuality();
        body.Add(_qualities);
        _levelLabel = NativeTheme.FieldLabel(Text("Level"));
        body.Add(_levelLabel);
        _levels = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-career-quality-level-picker",
            Title = Text("Level"),
            ItemsSource = _choices.Count > 0 ? LevelLabels(_choices[0]) : Array.Empty<string>(),
            SelectedIndex = _choices.Count > 0 ? 0 : -1,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _levels.SelectedIndexChanged += (_, _) => SelectLevel();
        body.Add(_levels);
        _summary = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _summary.AutomationId = "sr5-career-quality-summary";
        body.Add(_summary);
        _blocker = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        _blocker.AutomationId = "sr5-career-quality-blocker";
        body.Add(_blocker);
        _recovery = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _recovery.AutomationId = "sr5-career-quality-recovery";
        body.Add(_recovery);

        if (editor.OmittedCandidateCount != 0 || editor.OmittedReceiptCount != 0)
        {
            Label omitted = NativeTheme.Body(
                Format(
                    "{0} candidate(s) and {1} receipt(s) were omitted. The whole quality lane remains fail-closed.",
                    editor.OmittedCandidateCount.ToString(CultureInfo.InvariantCulture),
                    editor.OmittedReceiptCount.ToString(CultureInfo.InvariantCulture)),
                NativeTheme.Danger);
            omitted.AutomationId = "sr5-career-quality-omitted-authority";
            body.Add(NativeTheme.Card(omitted));
        }

        _review = NativeTheme.PrimaryButton(Text("Review quality"));
        _review.AutomationId = "sr5-career-quality-review";
        _review.Clicked += async (_, _) => await RunAsync(OpenReviewAsync);
        _reviewProgress = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "sr5-career-quality-review-progress",
            Color = NativeTheme.Text,
            WidthRequest = 24,
            HeightRequest = 24,
            IsVisible = false,
            IsRunning = false,
            VerticalOptions = LayoutOptions.Center
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        Grid reviewRow = new()
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new() { Width = GridLength.Auto },
                new() { Width = GridLength.Star }
            },
            ColumnSpacing = 8
        };
        reviewRow.Add(_reviewProgress, 0);
        reviewRow.Add(_review, 1);
        body.Add(reviewRow);
        _resume = NativeTheme.SecondaryButton(Text("Resume reviewed quality change"));
        _resume.AutomationId = "sr5-career-quality-resume";
        _resume.Clicked += async (_, _) => await RunAsync(ResumeReviewAsync);
        body.Add(_resume);
        _resolve = NativeTheme.PrimaryButton(Text("Check quality change"));
        _resolve.AutomationId = "sr5-career-quality-resolve-outcome";
        _resolve.Clicked += async (_, _) => await RunAsync(ResolveCheckpointAsync);
        body.Add(_resolve);
        _viewReceipt = NativeTheme.PrimaryButton(Text("View saved result"));
        _viewReceipt.AutomationId = "sr5-career-quality-view-receipt";
        _viewReceipt.Clicked += async (_, _) => await RunAsync(ResolveCheckpointAsync);
        body.Add(_viewReceipt);
        _abandon = NativeTheme.SecondaryButton(Text("Abandon reviewed draft"));
        _abandon.AutomationId = "sr5-career-quality-abandon-reviewed";
        _abandon.Clicked += async (_, _) => await RunAsync(AbandonReviewedAsync);
        body.Add(_abandon);
        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(
        CancellationToken cancellationToken)
    {
        long appearance = CaptureAppearanceGeneration();
        await LoadRecoveryCheckpointAsync(cancellationToken);
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        cancellationToken.ThrowIfCancellationRequested();
        if (_checkpoint?.Phase is (Sr5CareerCheckpointPhase.Applying
            or Sr5CareerCheckpointPhase.Applied)
            && _checkpointAuthority.OwnsCurrentRunner(_checkpoint)
            && Interlocked.CompareExchange(ref _automaticResolutionStarted, 1, 0) == 0)
        {
            await RunAsync(ResolveCheckpointAsync);
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    protected override void Refresh() => RefreshEnabledState();

    // These are display groups, never new rules or commands. In Career each
    // quote is one already-admitted +1, -1 or remove-all operation; its exact
    // target instance and first-level effects must survive grouping unchanged.
    internal static IReadOnlyList<Sr5CareerQualityChoiceGroup> SelectableChoices(CareerQualityEditorState editor)
        => editor.OmittedCandidateCount != 0 || editor.OmittedReceiptCount != 0
            ? Array.Empty<Sr5CareerQualityChoiceGroup>()
            : editor.Quotes.Where(quote => IsSelectableQuote(editor, quote))
                .GroupBy(quote => (quote.Definition.SourceId, quote.Definition.Type, quote.Extra, quote.SourceName))
                .Select(group => new Sr5CareerQualityChoiceGroup(group.ToArray()))
                .ToArray();

    private static bool IsSelectableQuote(CareerQualityEditorState editor, CharacterCareerQualityQuote quote)
        => quote.CanApply && CharacterCareerQualityRules.IsCoherent(quote)
            && Sr5CareerQualityDraft.EditorMatchesQuote(editor, quote)
            && quote.Authority.Effects.IsExact
            && quote.Authority.Effects.UnsupportedFamilies.Count == 0;

    private static string QualityName(Sr5CareerQualityChoiceGroup group)
    {
        var quote = group.Options[0];
        string name = QualityCatalogStrings.Name(quote.Definition.SourceId, quote.Definition.Name);
        return string.Join(" · ", new[] { name, quote.Extra, quote.SourceName }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    internal static IReadOnlyDictionary<Sr5CareerQualityChoiceGroup, string> CreateChoiceLabels(
        IReadOnlyList<(Sr5CareerQualityChoiceGroup Group, string Name)> choices)
    {
        // Project the full admitted catalog once, so filtering keeps both the
        // group identity and its disambiguating ordinal without changing quotes.
        var nameCounts = choices.GroupBy(choice => choice.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        return choices.Select((choice, index) => (choice.Group, Label:
            nameCounts[choice.Name] > 1
                ? choice.Name + " · " + Format("Option {0}", index + 1)
                : choice.Name)).ToDictionary(item => item.Group, item => item.Label);
    }

    private static string[] LevelLabels(Sr5CareerQualityChoiceGroup group)
    {
        string[] labels = group.Options.Select(quote =>
            $"{quote.LevelBefore} → {quote.LevelAfter} · {KarmaChangeLabel(quote.CharacterKarmaDelta)}"
            + (quote.Operation == CharacterCareerQualityOperation.RemoveAllLevels
                ? " · " + OperationLabel(quote.Operation) : string.Empty)
            + (quote.Operation == CharacterCareerQualityOperation.RemoveLevel
                && quote.Authority.Effects.AppliedFamilies.Contains(CharacterCareerQualityEffectFamily.FirstLevelBonus)
                ? " · " + Text("Also removes the first-level bonus") : string.Empty)).ToArray();
        // Two removable instances may have distinct effects/origins despite
        // identical labels. Keep both exact quotes; never deduplicate by level.
        return labels.Select((label, index) => labels.Count(other => other == label) > 1
            ? label + " · " + Format("Option {0}", index + 1) : label).ToArray();
    }

    private static string QualityLabel(CharacterCareerQualityQuote quote)
        => Format(
            "{0} · {1} · level {2} → {3} · {4}",
            OperationLabel(quote.Operation),
            QualityCatalogStrings.Name(quote.Definition.SourceId, quote.Definition.Name),
            quote.LevelBefore,
            quote.LevelAfter,
            quote.CanApply ? KarmaChangeLabel(quote.CharacterKarmaDelta) : Sr5CareerQualityDraft.BlockerText(quote.Blocker));

    // A quality's rule value is not necessarily the amount booked in Career
    // (for example, acquiring a negative quality may grant no Karma).
    internal static string KarmaChangeLabel(int karmaDelta)
        => karmaDelta switch
        {
            < 0 => Format("Spend {0} Karma", -(long)karmaDelta),
            > 0 => Format("Gain {0} Karma", karmaDelta),
            _ => Text("No Karma change")
        };

    internal static string OperationLabel(CharacterCareerQualityOperation operation)
        => operation switch
        {
            CharacterCareerQualityOperation.AcquireLevel => Text("Acquire level"),
            CharacterCareerQualityOperation.RemoveLevel => Text("Remove level"),
            CharacterCareerQualityOperation.RemoveAllLevels => Text("Remove all levels"),
            _ => Text("Unsupported operation")
        };

    private void SelectQuality()
    {
        if (_selecting) return;
        if (_reviewPending) { RestoreReviewSelection(); return; }
        if (!CanChoose() || !_qualities.IsEnabled)
        { RestoreSelection(); RefreshEnabledState(); return; }
        SetSelectedQuality(_qualities.SelectedIndex);
        RefreshEnabledState();
    }

    private void SetSelectedQuality(int index, CharacterCareerQualityQuote? retained = null)
    {
        bool wasSelecting = _selecting;
        _selecting = true;
        try
        {
            var group = index >= 0 && index < _visibleChoices.Count ? _visibleChoices[index] : null;
            _qualities.SelectedIndex = group is null ? -1 : index;
            _levels.ItemsSource = group is null ? Array.Empty<string>() : LevelLabels(group);
            int option = retained is null || group is null ? 0 : group.Options.ToList().FindIndex(quote =>
                SameQuote(quote, retained));
            _levels.SelectedIndex = group is null || option < 0 ? -1 : option;
            _selected = retained ?? (group is null ? null : group.Options[0]);
        }
        finally { _selecting = wasSelecting; }
    }

    private static bool SameQuote(CharacterCareerQualityQuote candidate, CharacterCareerQualityQuote retained)
        => ReferenceEquals(candidate, retained)
            || (candidate.Operation == retained.Operation && candidate.Identity == retained.Identity
                && candidate.LogicalRevision == retained.LogicalRevision
                && candidate.SourceRevision == retained.SourceRevision && candidate.RuleDigest == retained.RuleDigest
                && Sr5CareerQualityCheckpoint.QuotesMatch(candidate, retained));

    private int VisibleChoiceIndex(CharacterCareerQualityQuote? quote)
        => quote is null ? -1 : _visibleChoices.ToList().FindIndex(group =>
            group.Options.Any(candidate => SameQuote(candidate, quote)));

    private void RestoreSelection() => SetSelectedQuality(VisibleChoiceIndex(_selected), _selected);

    private bool CanChoose()
        => !_reviewPending && _checkpointLoaded && !_checkpointBlocked && IsOfferDisplayCurrent()
            && _editor.OmittedCandidateCount == 0 && _editor.OmittedReceiptCount == 0 && _checkpoint is null;

    private void SearchQualities()
    {
        if (_selecting) return;
        if (!CanChoose() || !_search.IsEnabled)
        {
            _selecting = true;
            try { _search.Text = _searchText; }
            finally { _selecting = false; }
            RefreshEnabledState();
            return;
        }
        _searchText = _search.Text ?? string.Empty;
        string filter = _searchText.Trim();
        _selecting = true;
        try
        {
            // Filter display groups only. Core's complete editor and every exact
            // level/instance/operation remain the authority for review and resume.
            _visibleChoices = _choices.Where(group => group.Options.Any(quote =>
                QualityCatalogStrings.MatchesSearch(quote.Definition.SourceId, quote.Definition.Name, null, filter)))
                .ToArray();
            int index = VisibleChoiceIndex(_selected);
            _qualities.ItemsSource = _visibleChoices.Select(group => _choiceLabels[group]).ToArray();
            // Clearing a filter must not silently restore a choice it removed.
            SetSelectedQuality(index, index >= 0 ? _selected : null);
        }
        finally { _selecting = false; }
        RefreshEnabledState();
    }

    private void SelectLevel()
    {
        if (_selecting) return;
        if (_reviewPending) { RestoreReviewSelection(); return; }
        if (!CanChoose() || !_levels.IsEnabled)
        { RestoreSelection(); RefreshEnabledState(); return; }
        var group = _qualities.SelectedIndex >= 0 && _qualities.SelectedIndex < _visibleChoices.Count
            ? _visibleChoices[_qualities.SelectedIndex] : null;
        _selected = group is not null && _levels.SelectedIndex >= 0 && _levels.SelectedIndex < group.Options.Count
            ? group.Options[_levels.SelectedIndex] : null;
        RefreshEnabledState();
    }

    private void RestoreReviewSelection()
    {
        // A delayed native picker callback must not change the displayed or
        // admitted choice after Review has captured it.
        _selecting = true;
        try
        {
            _qualities.SelectedIndex = _reviewQualityIndex;
            _levels.SelectedIndex = _reviewLevelIndex;
        }
        finally { _selecting = false; }
    }

    private bool IsOfferDisplayCurrent()
        => Coordinator.State.WorkspaceId == _editor.WorkspaceId
            && _checkpointAuthority.CurrentOwnerId != Guid.Empty
            && _checkpointAuthority.CurrentOwnerId == Sr5CareerQualityDraft.CheckpointOwnerId(_editor.OwnerId)
            && Coordinator.State.ContentRevision == _editor.WorkspaceRevision
            && Coordinator.State.SavedRevision == _editor.SavedRevision
            && !Coordinator.State.IsDirty
            && string.IsNullOrWhiteSpace(Coordinator.State.Error);

    private void RefreshEnabledState()
    {
        bool revisionMatches = _checkpointLoaded && !_checkpointBlocked && IsOfferDisplayCurrent();
        bool completeAuthority = _editor.OmittedCandidateCount == 0
            && _editor.OmittedReceiptCount == 0;
        bool reviewedOwned = _checkpoint is not null
            && _recoveryDraft is not null
            && _checkpoint.MatchesActionDraft(_recoveryDraft)
            && _checkpointAuthority.OwnsReviewed(_checkpoint);
        _search.IsVisible = _choices.Count > 10 && _checkpoint is null;
        _search.IsEnabled = CanChoose() && _search.IsVisible;
        _qualities.IsEnabled = CanChoose() && _visibleChoices.Count > 0;
        _qualities.IsVisible = _checkpoint is null;
        var group = _qualities.SelectedIndex >= 0 && _qualities.SelectedIndex < _visibleChoices.Count
            ? _visibleChoices[_qualities.SelectedIndex] : null;
        _levels.IsVisible = _checkpoint is null && group?.Options.Count > 1;
        _levelLabel.IsVisible = _checkpoint is null && group is not null;
        _levelLabel.Text = group?.Options.Count == 1
            ? group.Options[0].Definition.NoLevels
                ? OperationLabel(group.Options[0].Operation)
                : $"{Text("Level")} {group.Options[0].LevelBefore} → {group.Options[0].LevelAfter}"
            : Text("Level");
        _levels.IsEnabled = _qualities.IsEnabled && _levels.IsVisible;
        _summary.Text = _checkpoint is not null && !_checkpointAuthority.OwnsCurrentRunner(_checkpoint)
            ? Text("These choices are out of date. Reopen the quality list for the runner you want to change.")
            : _selected is null
            ? _choices.Count == 0 ? Text("No exact quality operation is available.")
                : _visibleChoices.Count == 0 ? CreationFlowStrings.Get("Qualities.NoMatches", "No matching qualities")
                : Text("Choose a quality, then check its Karma cost before applying the change.")
            : _checkpoint is not null
                ? QualityLabel(_selected)
            : Format(
                "{0} · Karma {1} → {2}",
                KarmaChangeLabel(_selected.CharacterKarmaDelta),
                _selected.AvailableKarma,
                _selected.AvailableKarma + _selected.CharacterKarmaDelta);
        _blocker.Text = !_checkpointLoaded ? Text("Checking…")
            : _checkpointBlocked ? string.Empty
            : !revisionMatches
            ? Text("These choices are out of date. Reopen the quality list for the runner you want to change.")
            : !completeAuthority
                ? Text("Some quality choices or past changes could not be verified. Reopen the quality list before making a change.")
                : _selected is null
                    ? _choices.Count == 0 ? Text("No exact quality projection is available.") : string.Empty
                    : Sr5CareerQualityDraft.BlockerText(_selected.Blocker);
        _review.Text = Text(_reviewPending ? "Checking…" : "Review quality");
        _reviewProgress.IsVisible = _reviewPending;
        _reviewProgress.IsRunning = _reviewPending;
        _review.IsEnabled = !_reviewPending && revisionMatches
            && completeAuthority
            && _checkpoint is null
            && _selected is { CanApply: true }
            && CharacterCareerQualityRules.IsCoherent(_selected)
            && _selected.Authority.Effects.IsExact
            && _selected.Authority.Effects.UnsupportedFamilies.Count == 0;
        _resume.IsVisible = reviewedOwned;
        _resume.IsEnabled = !_reviewPending && revisionMatches && reviewedOwned;
        _resolve.IsVisible = _checkpoint?.Phase == Sr5CareerCheckpointPhase.Applying;
        _resolve.IsEnabled = _checkpointLoaded && !_checkpointBlocked && !_reviewPending && _resolve.IsVisible
            && _checkpoint is not null
            && _checkpointAuthority.OwnsCurrentRunner(_checkpoint);
        _viewReceipt.IsVisible = _checkpoint?.Phase == Sr5CareerCheckpointPhase.Applied;
        _viewReceipt.IsEnabled = _checkpointLoaded && !_checkpointBlocked && !_reviewPending && _viewReceipt.IsVisible
            && _checkpoint is not null
            && _checkpointAuthority.OwnsCurrentRunner(_checkpoint);
        _abandon.IsVisible = reviewedOwned;
        _abandon.IsEnabled = !_reviewPending && revisionMatches && reviewedOwned;
    }

    private async Task OpenReviewAsync()
    {
        if (_reviewPending || !_review.IsEnabled) return;
        if (_selected is null)
        {
            await DisplayAlertAsync(Text("Cannot review"), Text("Choose an exact quality operation."), Text("OK"));
            return;
        }
        CharacterCareerQualityQuote selected = _selected;
        long appearance = CaptureAppearanceGeneration();
        if (!CanAcceptReview(appearance, selected)) return;
        _reviewQualityIndex = _qualities.SelectedIndex;
        _reviewLevelIndex = _levels.SelectedIndex;
        _reviewPending = true;
        RefreshEnabledState();
        try
        {
            Sr5CareerQualityDraft draft = await _authority.ReviewAsync(
                _editor,
                selected,
                Guid.NewGuid(),
                DateTime.Now);
            // A review is a read, not a committed mutation. Do not retain or
            // navigate its result after this appearance has been retired.
            if (!CanAcceptReview(appearance, selected)) return;
            Sr5CareerQualityCheckpoint candidate = Sr5CareerQualityCheckpoint.FromDraft(draft);
            var created = await Task.Run(() =>
            {
                bool success = _store.TryCreate(candidate, out var saved, out var failure);
                return (Success: success, Saved: saved, Blocker: failure);
            });
            // A durable review belongs to its original owner even if the page
            // departed during Commit. Keep it for recovery; do not navigate.
            if (!CanAcceptReview(appearance, selected)) return;
            if (!created.Success)
            {
                await LoadRecoveryCheckpointAsync();
                if (IsCurrentAppearanceGeneration(appearance)
                    && _checkpointAuthority.CurrentOwnerId == draft.OwnerId
                    && Coordinator.State.WorkspaceId == draft.WorkspaceId)
                    await DisplayAlertAsync(Text("Review not checkpointed"), created.Blocker, Text("OK"));
                return;
            }
            Sr5CareerQualityCheckpoint stored = created.Saved;
            _checkpoint = stored;
            _recoveryDraft = draft;
            await Navigation.PushAsync(new Sr5CareerQualityReviewPage(
                Coordinator,
                draft,
                stored,
                _authority,
                _store,
                _checkpointAuthority));
        }
        finally
        {
            _reviewPending = false;
            _reviewProgress.IsRunning = false;
            // Away -> back may have opened a new appearance while this read
            // was pending. Release only its busy UI, deriving enabled state
            // afresh; the old result is never admitted to that appearance.
            if (IsCurrentAppearanceGeneration(CaptureAppearanceGeneration()))
                RefreshEnabledState();
        }
    }

    private bool CanAcceptReview(long appearance, CharacterCareerQualityQuote selected)
        => IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && Navigation.ModalStack.Count == 0
            && _checkpointLoaded && !_checkpointBlocked && IsOfferDisplayCurrent()
            && _checkpoint is null
            && ReferenceEquals(_selected, selected);

    private async Task ResumeReviewAsync()
    {
        if (_recoveryDraft is null
            || _checkpoint is null
            || !_checkpointAuthority.OwnsReviewed(_checkpoint)
            || !_checkpoint.MatchesActionDraft(_recoveryDraft))
        {
            await DisplayAlertAsync(
                Text("Draft cannot resume"),
                Text("The exact quality review no longer owns this runner."),
                Text("OK"));
            return;
        }
        await Navigation.PushAsync(new Sr5CareerQualityReviewPage(
            Coordinator,
            _recoveryDraft,
            _checkpoint,
            _authority,
            _store,
            _checkpointAuthority));
    }

    private async Task ResolveCheckpointAsync()
    {
        if (_checkpoint is null
            || _checkpoint.Phase is not (Sr5CareerCheckpointPhase.Applying
                or Sr5CareerCheckpointPhase.Applied)
            || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint))
        {
            _recovery.Text = Text("This quality recovery lock belongs to another owner or runner revision.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }
        long appearance = CaptureAppearanceGeneration();
        Sr5CareerQualityCheckpoint original = _checkpoint;
        if (original.Phase == Sr5CareerCheckpointPhase.Applied
            && await _authority.ResolveCorrectionAsync(original) is { } corrected)
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(original)) return;
            var removed = await Task.Run(() =>
            {
                bool success = _store.TryDeleteCorrected(Sr5CareerQualityCheckpointCas.From(original),
                    corrected.Receipt, corrected.Correction, out var failure);
                return (Success: success, Blocker: failure);
            });
            if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(original)) return;
            if (!removed.Success)
            {
                _recovery.Text = removed.Blocker;
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            await DisplayAlertAsync(Text("Correction saved"),
                Text("Your previous qualities and Karma have been restored."), Text("OK"));
            if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(original)) return;
            await Navigation.PopToRootAsync();
            return;
        }
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(original)) return;
        Sr5CareerQualityRecoveryResolution resolution = await _authority.ResolveAsync(original);
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(original)) return;
        if (resolution.Status == Sr5CareerQualityRecoveryStatus.OutcomeUnknown)
        {
            _recovery.Text = resolution.Message;
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }
        Sr5CareerQualityCheckpoint stored = original;
        if (original.Phase == Sr5CareerCheckpointPhase.Applying)
        {
            var outcome = await Task.Run(() =>
            {
                bool success = _store.TryRecordAuthoritativeResolution(
                    Sr5CareerQualityCheckpointCas.From(original), resolution, out var saved, out var failure);
                return (Success: success, Saved: saved, Blocker: failure);
            });
            if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(original)) return;
            if (!outcome.Success)
            {
                _recovery.Text = outcome.Blocker;
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            stored = outcome.Saved;
        }
        _checkpoint = stored;
        if (resolution.Status == Sr5CareerQualityRecoveryStatus.AppliedVerified
            && resolution.Receipt is { } receipt)
        {
            await Navigation.PushAsync(new Sr5CareerQualityReceiptPage(
                Coordinator,
                receipt,
                stored,
                _authority,
                _store,
                _checkpointAuthority));
            return;
        }
        await LoadRecoveryCheckpointAsync();
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(original)) return;
        _recovery.Text = Text("Fresh authority proves the atomic transaction was not saved. Resume the reviewed draft.");
        NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
    }

    private async Task AbandonReviewedAsync()
    {
        if (_checkpoint is null || !_checkpointAuthority.OwnsReviewed(_checkpoint))
        {
            return;
        }
        long appearance = CaptureAppearanceGeneration();
        Sr5CareerQualityCheckpoint original = _checkpoint;
        bool confirmed = await DisplayAlertAsync(
            Text("Abandon reviewed quality change?"),
            Text("This removes only the durable review checkpoint. It never changes the runner."),
            Text("Abandon"),
            Text("Keep"));
        if (!confirmed || !IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsReviewed(original)) return;
        var removed = await Task.Run(() =>
        {
            bool success = _store.TryDeleteReviewed(Sr5CareerQualityCheckpointCas.From(original), out var failure);
            return (Success: success, Blocker: failure);
        });
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(original)) return;
        if (!removed.Success)
        {
            await DisplayAlertAsync(Text("Checkpoint not deleted"), removed.Blocker, Text("OK"));
            return;
        }
        _checkpoint = null;
        _recoveryDraft = null;
        _recovery.Text = string.Empty;
        RefreshEnabledState();
    }

    private async Task LoadRecoveryCheckpointAsync(CancellationToken cancellationToken = default)
    {
        long appearance = CaptureAppearanceGeneration();
        Guid owner = _checkpointAuthority.CurrentOwnerId;
        var workspace = Coordinator.State.WorkspaceId;
        _checkpointLoaded = false;
        RefreshEnabledState();
        // TryRead can reconcile a resolved shared owner, which commits a delete.
        var loaded = await Task.Run(() =>
        {
            bool found = _store.TryRead(out var saved, out var failure);
            return (Found: found, Saved: saved, Blocker: failure);
        }, cancellationToken);
        if (!IsCurrentAppearanceGeneration(appearance) || owner == Guid.Empty
            || _checkpointAuthority.CurrentOwnerId != owner || Coordinator.State.WorkspaceId != workspace) return;
        _checkpointLoaded = true;
        _checkpointBlocked = !string.IsNullOrWhiteSpace(loaded.Blocker);
        _checkpoint = null;
        _recoveryDraft = null;
        Sr5CareerQualityCheckpoint checkpoint = loaded.Saved;
        string blocker = loaded.Blocker;
        if (!loaded.Found)
        {
            _recovery.Text = blocker;
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, string.IsNullOrWhiteSpace(blocker) ? NativeTheme.Muted : NativeTheme.Danger);
            return;
        }
        if (checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            if (!checkpoint.TryResume(_editor, out Sr5CareerQualityDraft draft, out blocker)
                || !_checkpointAuthority.OwnsReviewed(checkpoint))
            {
                // A current owner's retained intent is not a new catalogue
                // offer. Keep it visible and locked even if its old quote is
                // no longer admitted; filtering must never erase recovery.
                if (_checkpointAuthority.OwnsCurrentRunner(checkpoint))
                {
                    _checkpoint = checkpoint;
                    SetSelectedQuality(-1, checkpoint.Draft.Review.Quote);
                }
                _recovery.Text = string.IsNullOrWhiteSpace(blocker)
                    ? Text("A saved quality review is not authorized for this exact runner.")
                    : blocker;
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            _checkpoint = checkpoint;
            _recoveryDraft = draft;
            _recovery.Text = Text("A durable reviewed quality operation can be resumed.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
            _selecting = true;
            try
            {
                // Recovery is resolved against the full catalogue, even when an
                // earlier search on this page hid the durable reviewed choice.
                _searchText = string.Empty;
                _search.Text = _searchText;
                _visibleChoices = _choices;
                _qualities.ItemsSource = _choices.Select(group => _choiceLabels[group]).ToArray();
                SetSelectedQuality(VisibleChoiceIndex(draft.Review.Quote), draft.Review.Quote);
            }
            finally { _selecting = false; }
            return;
        }
        if (!_checkpointAuthority.OwnsCurrentRunner(checkpoint))
        {
            _recovery.Text = Text("A saved quality commit lock is not authorized for this owner and runner.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }
        _checkpoint = checkpoint;
        SetSelectedQuality(-1, checkpoint.Draft.Review.Quote);
        _recovery.Text = checkpoint.Phase == Sr5CareerCheckpointPhase.Applying
            ? Text("An interrupted atomic commit is locked and will be resolved without replay.")
            : Text("A verified saved quality receipt is awaiting acknowledgement or correction.");
        NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
    }
}

public sealed class Sr5CareerQualityReviewPage : NativePageBase
{
    private readonly Sr5CareerQualityDraft _draft;
    private Sr5CareerQualityCheckpoint _checkpoint;
    private readonly Sr5CareerQualityCoordinator _authority;
    private readonly Sr5CareerQualityCheckpointStore _store;
    private readonly ISr5CareerQualityCheckpointAuthority _checkpointAuthority;
    private readonly Button _apply;
    private readonly Label _blocker;
    private bool _saving;
    private bool _locked;
    private bool _retryRead;

    internal Sr5CareerQualityReviewPage(
        RunnerSessionCoordinator coordinator,
        Sr5CareerQualityDraft draft,
        Sr5CareerQualityCheckpoint checkpoint,
        Sr5CareerQualityCoordinator authority,
        Sr5CareerQualityCheckpointStore store,
        ISr5CareerQualityCheckpointAuthority checkpointAuthority) : base(coordinator)
    {
        _draft = draft;
        _checkpoint = checkpoint;
        _authority = authority;
        _store = store;
        _checkpointAuthority = checkpointAuthority;
        if (!_checkpoint.MatchesActionDraft(_draft)
            || !_checkpointAuthority.OwnsReviewed(_checkpoint))
        {
            throw new InvalidOperationException(Text("The quality preview does not own its exact Reviewed checkpoint."));
        }

        Title = Text("Review quality");
        AutomationId = Sr5CareerWizardRoutes.QualityReview;
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 2 of 3")));
        body.Add(NativeTheme.Title(Text("Review quality")));
        CharacterCareerQualityQuote quote = draft.Review.Quote;
        VerticalStackLayout diff = new() { Spacing = 8 };
        diff.Add(NativeTheme.Metric(Text("Quality"), QualityCatalogStrings.Name(quote.Definition.SourceId, quote.Definition.Name)));
        diff.Add(NativeTheme.Metric(Text("Operation"), Sr5CareerQualityWizardPage.OperationLabel(quote.Operation)));
        diff.Add(NativeTheme.Metric(Text("Level"), $"{quote.LevelBefore} → {quote.LevelAfter}"));
        diff.Add(NativeTheme.Metric(Text("Runner Karma"), $"{quote.AvailableKarma} → {quote.AvailableKarma + quote.CharacterKarmaDelta}"));
        body.Add(NativeTheme.Card(diff));
        _blocker = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        body.Add(_blocker);
        _apply = NativeTheme.PrimaryButton(Text("Apply quality change"));
        _apply.AutomationId = "sr5-career-quality-apply";
        _apply.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (_locked || !_apply.IsEnabled) return;
            _locked = true;
            _saving = true;
            _retryRead = false;
            try
            {
                Refresh();
                await ApplyAsync();
            }
            finally
            {
                _saving = false;
            }
        });
        body.Add(_apply);
        Content = new ScrollView { Content = body };
        Refresh();
    }

    protected override void Refresh()
    {
        bool current = _draft.Matches(
                Coordinator.State.WorkspaceId,
                Coordinator.State.ContentRevision,
                Coordinator.State.SavedRevision)
            && _checkpoint.MatchesActionDraft(_draft)
            && _checkpointAuthority.OwnsReviewed(_checkpoint);
        _apply.IsEnabled = current && !_locked;
        _blocker.Text = !current
            ? Text("These choices are out of date. Reopen the quality list for the runner you want to change.")
            : _saving ? Text("Saving your quality change…")
            : _locked ? Text("Go back to Qualities to check the saved change.")
            : _retryRead ? Text("Your change hasn’t been sent. Tap Apply to try again.")
            : string.Empty;
    }

    private async Task ApplyAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!_checkpoint.MatchesActionDraft(_draft) || !_checkpointAuthority.OwnsReviewed(_checkpoint)) return;
        var expected = Sr5CareerQualityCheckpointCas.From(_checkpoint);
        // Explicit confirmation admits one operation. Navigation retires its UI,
        // while durable ownership and the exact runner still gate dispatch.
        var transition = await Task.Run(() =>
        {
            bool success = _store.TryBeginApply(expected, out var saved, out var failure, out var canRetryRead);
            return (Success: success, Saved: saved, CanRetryRead: canRetryRead);
        });
        if (!transition.Success)
        {
            if (transition.CanRetryRead && IsCurrentAppearanceGeneration(appearance)
                && _checkpointAuthority.OwnsReviewed(_checkpoint) && _checkpoint.MatchesActionDraft(_draft))
            {
                _retryRead = true;
                _locked = false;
            }
            return;
        }
        Sr5CareerQualityCheckpoint applying = transition.Saved;
        _checkpoint = applying;
        if (!_checkpointAuthority.OwnsCurrentRunner(applying)
            || !_draft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision, Coordinator.State.SavedRevision)
            || Coordinator.State.IsDirty || !string.IsNullOrWhiteSpace(Coordinator.State.Error)) return;
        Sr5CareerQualityApplyResult result = await _authority.ApplyAsync(_draft, applying, _store);
        if (result.Status == Sr5CareerQualityApplyStatus.OutcomeUnknown)
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(applying)) return;
            await DisplayAlertAsync(
                Text("Outcome unresolved"),
                Format("{0} The Applying lock cannot be cleared or replayed.", result.Message),
                Text("OK"));
            return;
        }
        var outcome = await Task.Run(() =>
        {
            bool success = _store.TryRecordAuthoritativeResolution(
                Sr5CareerQualityCheckpointCas.From(applying), result.Resolution, out var saved, out var failure);
            return (Success: success, Saved: saved, Blocker: failure);
        });
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(applying)) return;
        if (!outcome.Success)
        {
            await DisplayAlertAsync(Text("Outcome not checkpointed"), outcome.Blocker, Text("OK"));
            return;
        }
        _checkpoint = outcome.Saved;
        if (result.Status == Sr5CareerQualityApplyStatus.RejectedBeforeMutation)
        {
            await DisplayAlertAsync(
                Text("Not applied"),
                Text("Fresh atomic authority proves no quality/effect/expense/receipt transaction was saved."),
                Text("OK"));
            return;
        }
        await Navigation.PushAsync(new Sr5CareerQualityReceiptPage(
            Coordinator, result.Receipt!, outcome.Saved, _authority, _store, _checkpointAuthority));
    }

}

public sealed class Sr5CareerQualityReceiptPage : NativePageBase
{
    private readonly CharacterCareerQualityReceipt _receipt;
    private readonly Sr5CareerQualityCheckpoint _checkpoint;
    private readonly Sr5CareerQualityCoordinator _authority;
    private readonly Sr5CareerQualityCheckpointStore _store;
    private readonly ISr5CareerQualityCheckpointAuthority _checkpointAuthority;
    private readonly Label _durability;

    internal Sr5CareerQualityReceiptPage(
        RunnerSessionCoordinator coordinator,
        CharacterCareerQualityReceipt receipt,
        Sr5CareerQualityCheckpoint checkpoint,
        Sr5CareerQualityCoordinator authority,
        Sr5CareerQualityCheckpointStore store,
        ISr5CareerQualityCheckpointAuthority checkpointAuthority) : base(coordinator)
    {
        _receipt = receipt;
        _checkpoint = checkpoint;
        _authority = authority;
        _store = store;
        _checkpointAuthority = checkpointAuthority;
        if (checkpoint.Phase != Sr5CareerCheckpointPhase.Applied
            || !Sr5CareerQualityCoordinator.ReceiptMatchesDraft(checkpoint.Draft, receipt)
            || !_checkpointAuthority.OwnsCurrentRunner(checkpoint))
        {
            throw new InvalidOperationException(Text("The quality receipt does not own this resolved checkpoint."));
        }

        Title = Text("Quality saved");
        AutomationId = Sr5CareerWizardRoutes.QualityReceipt;
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 3 of 3")));
        body.Add(NativeTheme.Title(Text("Quality saved")));
        VerticalStackLayout details = new() { Spacing = 8 };
        details.Add(NativeTheme.Metric(Text("Quality"), QualityCatalogStrings.Name(receipt.Definition.SourceId, receipt.Definition.Name)));
        details.Add(NativeTheme.Metric(Text("Operation"), Sr5CareerQualityWizardPage.OperationLabel(receipt.Operation)));
        details.Add(NativeTheme.Metric(Text("Level"), $"{receipt.InstancesBefore.Count} → {receipt.InstancesAfter.Count}"));
        details.Add(NativeTheme.Metric(Text("Runner Karma"), $"{receipt.CharacterKarmaBefore} → {receipt.CharacterKarmaAfter}"));
        body.Add(NativeTheme.Card(details));
        _durability = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        body.Add(_durability);
        Button acknowledge = NativeTheme.PrimaryButton(Text("Back to Career"));
        acknowledge.AutomationId = "sr5-career-quality-receipt-acknowledge";
        acknowledge.Clicked += async (_, _) => await RunAsync(async () =>
        {
            long appearance = CaptureAppearanceGeneration();
            var removed = await Task.Run(() =>
            {
                bool success = _store.TryDeleteApplied(
                    Sr5CareerQualityCheckpointCas.From(_checkpoint), _receipt, out var failure);
                return (Success: success, Blocker: failure);
            });
            if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint)) return;
            if (!removed.Success)
            {
                await DisplayAlertAsync(Text("Receipt remains pending"), removed.Blocker, Text("OK"));
                return;
            }
            await Navigation.PopToRootAsync();
        });
        body.Add(acknowledge);
        Button correct = NativeTheme.SecondaryButton(Text("Undo this quality change"));
        correct.AutomationId = "sr5-career-quality-receipt-correct";
        correct.Clicked += async (_, _) => await RunAsync(CorrectAsync);
        body.Add(correct);
        body.Add(NativeTheme.Body(
            Text("Undo restores your previous qualities and Karma."),
            NativeTheme.Muted));
        Content = new ScrollView { Content = body };
        Refresh();
    }

    private async Task CorrectAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        string? reason = await DisplayPromptAsync(
            Text("Correct quality transaction"),
            Text("Why do you want to undo this change?"),
            accept: Text("Review correction"),
            cancel: Text("Keep transaction"),
            initialValue: Text("User-requested correction"),
            maxLength: CharacterCareerQualityRules.MaximumReasonLength);
        if (string.IsNullOrWhiteSpace(reason) || !IsCurrentAppearanceGeneration(appearance)
            || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint))
        {
            return;
        }
        bool confirmed = await DisplayAlertAsync(
            Text("Undo this quality change?"),
            Text("Your previous qualities and Karma will be restored."),
            Text("Correct"),
            Text("Cancel"));
        if (!confirmed || !IsCurrentAppearanceGeneration(appearance)
            || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint)) return;
        CharacterCareerQualityCorrectionPlan correction = await _authority.CorrectAsync(
            _checkpoint,
            _receipt,
            Guid.NewGuid(),
            reason);
        var removed = await Task.Run(() =>
        {
            bool success = _store.TryDeleteCorrected(
                Sr5CareerQualityCheckpointCas.From(_checkpoint), _receipt, correction, out var failure);
            return (Success: success, Blocker: failure);
        });
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint)) return;
        if (!removed.Success)
        {
            await DisplayAlertAsync(Text("Correction saved; checkpoint remains locked"), removed.Blocker, Text("OK"));
            return;
        }
        await DisplayAlertAsync(
            Text("Correction saved"),
            Text("Your previous qualities and Karma have been restored."),
            Text("OK"));
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint)) return;
        await Navigation.PopToRootAsync();
    }

    protected override void Refresh()
    {
        bool exact = Coordinator.State.WorkspaceId == _checkpoint.Draft.WorkspaceId
            && Coordinator.State.ContentRevision == _receipt.WorkspaceRevisionAfter
            && Coordinator.State.SavedRevision == _receipt.SavedRevisionAfter
            && !Coordinator.State.IsDirty;
        _durability.Text = exact
            ? Text("Your change is saved.")
            : Text("This runner has changed since this quality was saved.");
        NativeTheme.BindColor(_durability, global::Microsoft.Maui.Controls.Label.TextColorProperty, exact ? NativeTheme.Muted : NativeTheme.Danger);
    }
}
