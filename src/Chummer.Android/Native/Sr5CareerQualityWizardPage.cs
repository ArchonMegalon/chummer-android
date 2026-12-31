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
    private readonly Label _choicePrompt;
    private readonly Label _qualityLabel;
    private readonly Label _levelLabel;
    private readonly Label _summary;
    private readonly Label _blocker;
    private readonly Label _recovery;
    private readonly Label _resolutionElapsed;
    private readonly TimeProvider _resolutionClock;
    private readonly Func<Microsoft.Maui.Dispatching.IDispatcherTimer>? _resolutionTimerFactory;
    private Microsoft.Maui.Dispatching.IDispatcherTimer? _resolutionTimer;
    private EventHandler? _resolutionTick;
    private CancellationTokenSource? _resolutionCancellation;
    private TaskCompletionSource? _resolutionFinished;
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
    private bool _choicesDisplayed;
    private bool _resolving;
    private string _recoveryMessage = string.Empty;
    private bool _recoveryFailed;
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
        ISr5CareerQualityCheckpointAuthority checkpointAuthority,
        TimeProvider? resolutionClock = null,
        Func<Microsoft.Maui.Dispatching.IDispatcherTimer>? resolutionTimerFactory = null) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _checkpointAuthority = checkpointAuthority
            ?? throw new ArgumentNullException(nameof(checkpointAuthority));
        _resolutionClock = resolutionClock ?? TimeProvider.System;
        _resolutionTimerFactory = resolutionTimerFactory;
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
        _choicePrompt = NativeTheme.Body(
            Text("Choose a quality, then check its Karma cost before applying the change."),
            NativeTheme.Muted);
        body.Add(_choicePrompt);
        _qualityLabel = NativeTheme.FieldLabel(Text("Quality"));
        body.Add(_qualityLabel);
        _search = NativeTheme.WithColors(new SearchBar
        {
            AutomationId = "sr5-career-quality-search",
            Placeholder = Text("Search qualities"),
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
            ItemsSource = Array.Empty<string>(),
            SelectedIndex = -1,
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
            ItemsSource = Array.Empty<string>(),
            SelectedIndex = -1,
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
        _resolutionElapsed = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _resolutionElapsed.AutomationId = "sr5-career-quality-resolution-elapsed";
        _resolutionElapsed.IsVisible = false;
        body.Add(_resolutionElapsed);

        if (editor.OmittedCandidateCount != 0 || editor.OmittedReceiptCount != 0)
        {
            Label omitted = NativeTheme.Body(
                Text("Some quality choices or past changes could not be verified. Reopen the quality list before making a change."),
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
        _abandon = NativeTheme.SecondaryButton(Text("Discard unconfirmed review"));
        _abandon.AutomationId = "sr5-career-quality-abandon-reviewed";
        _abandon.Clicked += async (_, _) => await RunAsync(AbandonReviewedAsync);
        body.Add(_abandon);
        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    protected override void OnAppearing()
    {
        if (!_resolving) _checkpointLoaded = false;
        RefreshEnabledState();
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        StopResolutionFeedback();
        _resolutionCancellation?.Cancel();
        base.OnDisappearing();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(
        CancellationToken cancellationToken)
    {
        long appearance = CaptureAppearanceGeneration();
        if (_resolutionFinished is { } pending)
        {
            // A read that ignores cancellation still owns the gate. Reappearance
            // joins its retirement, without repeating reads or accepting its result.
            await pending.Task.WaitAsync(cancellationToken);
            return;
        }
        await LoadRecoveryCheckpointAsync(cancellationToken);
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        cancellationToken.ThrowIfCancellationRequested();
        if (_checkpoint?.Phase is (Sr5CareerCheckpointPhase.Applying
            or Sr5CareerCheckpointPhase.Applied)
            && _checkpointAuthority.OwnsCurrentRunner(_checkpoint)
            && Interlocked.CompareExchange(ref _automaticResolutionStarted, 1, 0) == 0)
        {
            await RunAsync(() => ResolveCheckpointAsync(cancellationToken));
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
        => QualityName(group.Options[0]);

    private static string QualityName(CharacterCareerQualityQuote quote)
    {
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
            QualityName(quote),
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
        if (_reviewPending && CanDisplayChoices()) { RestoreReviewSelection(); return; }
        if (!CanChoose() || !_qualities.IsEnabled)
        {
            if (CanDisplayChoices()) SetSelectedQuality(VisibleChoiceIndex(_selected), _selected);
            RefreshEnabledState();
            return;
        }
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

    private bool CanDisplayChoices()
        => _checkpointLoaded && !_checkpointBlocked && !_resolving
            && IsOfferDisplayCurrent() && _checkpoint is null;

    private bool CanChoose()
        => !_reviewPending && CanDisplayChoices()
            && _editor.OmittedCandidateCount == 0 && _editor.OmittedReceiptCount == 0;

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
        if (_reviewPending && CanDisplayChoices()) { RestoreReviewSelection(); return; }
        if (!CanChoose() || !_levels.IsEnabled)
        {
            if (CanDisplayChoices()) SetSelectedQuality(VisibleChoiceIndex(_selected), _selected);
            RefreshEnabledState();
            return;
        }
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
        bool showChoices = CanDisplayChoices();
        bool discardOwned = _checkpoint is not null && CanAbandonReviewed(_checkpoint);
        bool recoveryOwned = _checkpointLoaded && !_checkpointBlocked && _checkpoint is not null
            && _checkpointAuthority.OwnsCurrentRunner(_checkpoint);
        if (_resolving && _checkpoint is not null && !_checkpointAuthority.CanDisplayResolutionProgress(_checkpoint))
        {
            StopResolutionFeedback();
            _resolutionCancellation?.Cancel();
        }
        bool completeAuthority = _editor.OmittedCandidateCount == 0
            && _editor.OmittedReceiptCount == 0;
        bool reviewedOwned = recoveryOwned && _checkpoint is not null
            && _recoveryDraft is not null
            && _checkpoint.MatchesActionDraft(_recoveryDraft)
            && _checkpointAuthority.OwnsReviewed(_checkpoint);
        _choicePrompt.IsVisible = showChoices;
        _qualityLabel.IsVisible = showChoices;
        _search.IsVisible = showChoices && _choices.Count > 10;
        _search.IsEnabled = CanChoose() && _search.IsVisible;
        _qualities.IsVisible = showChoices;
        _qualities.IsEnabled = CanChoose() && _visibleChoices.Count > 0;
        _selecting = true;
        try
        {
            if (showChoices && !_choicesDisplayed)
            {
                _qualities.ItemsSource = _visibleChoices.Select(group => _choiceLabels[group]).ToArray();
                SetSelectedQuality(VisibleChoiceIndex(_selected), _selected);
            }
            else if (!showChoices)
            {
                // Clear the native picker as well as hiding it. A queued callback
                // from the old picker must never restore a catalog alternative.
                _qualities.SelectedIndex = -1;
                _levels.SelectedIndex = -1;
                _qualities.ItemsSource = Array.Empty<string>();
                _levels.ItemsSource = Array.Empty<string>();
            }
            _choicesDisplayed = showChoices;
        }
        finally { _selecting = false; }
        var group = _qualities.SelectedIndex >= 0 && _qualities.SelectedIndex < _visibleChoices.Count
            ? _visibleChoices[_qualities.SelectedIndex] : null;
        _levels.IsVisible = showChoices && group?.Options.Count > 1;
        _levelLabel.IsVisible = showChoices && group is not null;
        _levelLabel.Text = group?.Options.Count == 1
            ? group.Options[0].Definition.NoLevels
                ? OperationLabel(group.Options[0].Operation)
                : $"{Text("Level")} {group.Options[0].LevelBefore} → {group.Options[0].LevelAfter}"
            : Text("Level");
        _levels.IsEnabled = _qualities.IsEnabled && _levels.IsVisible;
        CharacterCareerQualityQuote? displayed = recoveryOwned ? _checkpoint!.Draft.Review.Quote
            : showChoices ? _selected : null;
        _summary.IsVisible = showChoices || recoveryOwned;
        _summary.Text = !_summary.IsVisible ? string.Empty
            : displayed is null
            ? _choices.Count == 0 ? Text("No exact quality operation is available.")
                : _visibleChoices.Count == 0 ? Text("No matching qualities")
                : Text("Choose a quality, then check its Karma cost before applying the change.")
            : (recoveryOwned ? QualityLabel(displayed) + Environment.NewLine : string.Empty) + Format(
                "{0} · Karma {1} → {2}",
                KarmaChangeLabel(displayed.CharacterKarmaDelta),
                displayed.AvailableKarma,
                displayed.AvailableKarma + displayed.CharacterKarmaDelta);
        _blocker.Text = !showChoices ? string.Empty
            : !completeAuthority
                ? Text("Some quality choices or past changes could not be verified. Reopen the quality list before making a change.")
                : _selected is null
                    ? _choices.Count == 0 ? Text("No exact quality projection is available.") : string.Empty
                    : Sr5CareerQualityDraft.BlockerText(_selected.Blocker);
        bool sameOwnerRunner = Coordinator.State.WorkspaceId == _editor.WorkspaceId
            && _checkpointAuthority.CurrentOwnerId != Guid.Empty
            && _checkpointAuthority.CurrentOwnerId == Sr5CareerQualityDraft.CheckpointOwnerId(_editor.OwnerId);
        bool stale = !sameOwnerRunner || _checkpointLoaded && !_checkpointBlocked
            && (_checkpoint is not null ? !recoveryOwned && !discardOwned : !IsOfferDisplayCurrent());
        _recovery.Text = stale ? Text("Reopen Qualities with the original runner and account to check this change.")
            : !_checkpointLoaded ? Text("Checking saved actions…")
            : _checkpointBlocked ? Text("Saved quality changes could not be checked. Reopen Qualities to try again.")
            : _resolving ? Text("Checking…")
            : !string.IsNullOrEmpty(_recoveryMessage) ? _recoveryMessage
            : _checkpoint?.Phase switch
            {
                Sr5CareerCheckpointPhase.Reviewed => reviewedOwned
                    ? Text("Resume this quality review or discard it. Your runner has not changed.")
                    : discardOwned ? Text("The runner changed after review. This action cannot be saved.")
                    : Text("This quality review is out of date. Reopen Qualities to check it."),
                Sr5CareerCheckpointPhase.Applying => Text("Check whether this quality change was saved. Checking will not apply it again."),
                Sr5CareerCheckpointPhase.Applied => Text("Your quality change is saved. View the saved result."),
                _ => string.Empty
            };
        NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty,
            stale || _checkpointBlocked || _recoveryFailed ? NativeTheme.Danger : NativeTheme.Muted);
        _review.Text = Text(_reviewPending ? "Checking…" : "Review quality");
        _reviewProgress.IsVisible = !stale && (_reviewPending || !_checkpointLoaded || _resolving);
        _reviewProgress.IsRunning = _reviewProgress.IsVisible;
        _review.IsVisible = showChoices;
        _review.IsEnabled = CanChoose() && completeAuthority
            && _selected is { CanApply: true }
            && CharacterCareerQualityRules.IsCoherent(_selected)
            && _selected.Authority.Effects.IsExact
            && _selected.Authority.Effects.UnsupportedFamilies.Count == 0;
        _resume.IsVisible = reviewedOwned && !_resolving;
        _resume.IsEnabled = !_reviewPending && _resume.IsVisible;
        _resolve.IsVisible = recoveryOwned && !_resolving && _checkpoint?.Phase == Sr5CareerCheckpointPhase.Applying;
        _resolve.IsEnabled = !_reviewPending && _resolve.IsVisible;
        _viewReceipt.IsVisible = recoveryOwned && !_resolving && _checkpoint?.Phase == Sr5CareerCheckpointPhase.Applied;
        _viewReceipt.IsEnabled = !_reviewPending && _viewReceipt.IsVisible;
        _abandon.IsVisible = discardOwned;
        _abandon.IsEnabled = !_reviewPending && _abandon.IsVisible;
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
            if (!SameQuote(draft.Review.Quote, selected))
                throw new InvalidOperationException(Text("These choices are out of date. Reopen the quality list for the runner you want to change."));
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
                    await DisplayAlertAsync(Text("Review quality"),
                        Text("Your quality review could not be saved. Reopen Qualities to check it."), Text("OK"));
                return;
            }
            Sr5CareerQualityCheckpoint stored = created.Saved;
            _checkpoint = stored;
            _recoveryDraft = draft;
            RefreshEnabledState();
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

    internal bool OwnsReviewStore(Sr5CareerQualityCheckpointStore store) => ReferenceEquals(_store, store);

    private async Task ResumeReviewAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!CanResumeReview(appearance)) return;
        if (_recoveryDraft is null
            || _checkpoint is null
            || !_checkpointAuthority.OwnsReviewed(_checkpoint)
            || !_checkpoint.MatchesActionDraft(_recoveryDraft))
        {
            await DisplayAlertAsync(
                Text("Resume reviewed quality change"),
                Text("These choices are out of date. Reopen the quality list for the runner you want to change."),
                Text("OK"));
            return;
        }
        var review = new Sr5CareerQualityReviewPage(
            Coordinator,
            _recoveryDraft,
            _checkpoint,
            _authority,
            _store,
            _checkpointAuthority);
        if (!CanResumeReview(appearance)) return;
        await Navigation.PushAsync(review);
    }

    private bool CanResumeReview(long appearance)
        => IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && Navigation.ModalStack.Count == 0
            && _checkpointLoaded && !_checkpointBlocked && !_resolving && !_reviewPending;

    private Task ResolveCheckpointAsync() => ResolveCheckpointAsync(default);

    private async Task ResolveCheckpointAsync(CancellationToken appearanceToken)
    {
        if (_resolving || _reviewPending || !_checkpointLoaded || _checkpointBlocked) return;
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        appearanceToken.ThrowIfCancellationRequested();
        if (_checkpoint is null
            || _checkpoint.Phase is not (Sr5CareerCheckpointPhase.Applying
                or Sr5CareerCheckpointPhase.Applied)
            || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint))
        {
            RefreshEnabledState();
            return;
        }
        Sr5CareerQualityCheckpoint original = _checkpoint;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(appearanceToken);
        _resolutionCancellation = cancellation;
        var finished = _resolutionFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _resolving = true;
        _recoveryMessage = string.Empty;
        _recoveryFailed = false;
        RefreshEnabledState();
        try
        {
            StartResolutionFeedback(original, appearance, cancellation);
            await ResolveOwnedCheckpointAsync(original, appearance, cancellation.Token);
        }
        catch (Exception error) when (error is not OutOfMemoryException
            && !CanContinueResolution(original, appearance, cancellation.Token))
        {
            // A retired read may fail owner validation before returning a value.
            // Treat that as departure, without presenting the old runner's error.
            throw new OperationCanceledException(cancellation.Token);
        }
        finally
        {
            StopResolutionFeedback();
            _resolutionCancellation = null;
            _resolutionFinished = null;
            _resolving = false;
            finished.TrySetResult();
            if (IsCurrentAppearanceGeneration(appearance)) RefreshEnabledState();
        }
    }

    private void StartResolutionFeedback(Sr5CareerQualityCheckpoint original, long appearance,
        CancellationTokenSource cancellation)
    {
        StopResolutionFeedback();
        try
        {
            var timer = _resolutionTimer = _resolutionTimerFactory?.Invoke() ?? Dispatcher.CreateTimer();
            long started = _resolutionClock.GetTimestamp();
            var context = Coordinator.SaveFeedbackContext;
            _resolutionTick = (_, _) =>
            {
                try
                {
                    if (!ReferenceEquals(_resolutionTimer, timer)
                        || !ReferenceEquals(_resolutionCancellation, cancellation)) return;
                    if (cancellation.IsCancellationRequested || !IsCurrentAppearanceGeneration(appearance)
                        || context != Coordinator.SaveFeedbackContext
                        || !_checkpointAuthority.CanDisplayResolutionProgress(original))
                    {
                        StopResolutionFeedback();
                        cancellation.Cancel();
                        return;
                    }
                    long seconds = (long)_resolutionClock.GetElapsedTime(started).TotalSeconds;
                    if (seconds < 10) return;
                    _resolutionElapsed.Text = Format("Still working. {0} s elapsed.", seconds)
                        + Environment.NewLine + Text("You can go back and reopen Qualities to check the saved result. Checking does not apply the change again.");
                    _resolutionElapsed.IsVisible = true;
                }
                catch (Exception error) when (error is not OutOfMemoryException) { StopResolutionFeedback(); }
            };
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.IsRepeating = true;
            timer.Tick += _resolutionTick;
            timer.Start();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { StopResolutionFeedback(); }
    }

    private void StopResolutionFeedback()
    {
        var timer = _resolutionTimer;
        var tick = _resolutionTick;
        _resolutionTimer = null;
        _resolutionTick = null;
        // Optional feedback must never mask a verified result or delay departure.
        try { if (timer is not null && tick is not null) timer.Tick -= tick; }
        catch (Exception error) when (error is not OutOfMemoryException) { }
        try { timer?.Stop(); }
        catch (Exception error) when (error is not OutOfMemoryException) { }
        _resolutionElapsed.IsVisible = false;
    }

    private bool CanContinueResolution(Sr5CareerQualityCheckpoint original, long appearance,
        CancellationToken cancellationToken)
        => !cancellationToken.IsCancellationRequested && IsCurrentAppearanceGeneration(appearance)
            && _checkpointAuthority.OwnsCurrentRunner(original);

    private async Task ResolveOwnedCheckpointAsync(Sr5CareerQualityCheckpoint original, long appearance,
        CancellationToken cancellationToken)
    {
        var context = Coordinator.SaveFeedbackContext;
        bool IsCurrent() => CanContinueResolution(original, appearance, cancellationToken)
            && context == Coordinator.SaveFeedbackContext;
        var lookup = await Task.Run(() => _authority.ResolveCheckpointAsync(original, cancellationToken), cancellationToken);
        if (!IsCurrent()) return;
        if (lookup.Correction is { } corrected)
        {
            var removed = await Task.Run(() =>
            {
                bool success = _store.TryDeleteCorrected(Sr5CareerQualityCheckpointCas.From(original),
                    corrected.Receipt, corrected.Correction, out var failure);
                return (Success: success, Blocker: failure);
            }, cancellationToken);
            if (!IsCurrent()) return;
            if (!removed.Success)
            {
                _recoveryMessage = Text("Your undo is saved. Reopen Qualities to check the result.");
                _recoveryFailed = true;
                return;
            }
            await DisplayAlertAsync(Text("Correction saved"),
                Text("Your previous qualities and Karma have been restored."), Text("OK"));
            if (!IsCurrent()) return;
            await Navigation.PopToRootAsync();
            return;
        }
        Sr5CareerQualityRecoveryResolution resolution = lookup.Resolution
            ?? throw new InvalidOperationException("Quality recovery is unavailable.");
        if (resolution.Status == Sr5CareerQualityRecoveryStatus.OutcomeUnknown)
        {
            _recoveryMessage = Text("Your quality change could not be checked. Try again or reopen Qualities.");
            _recoveryFailed = true;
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
            }, cancellationToken);
            if (!IsCurrent()) return;
            if (!outcome.Success)
            {
                _recoveryMessage = Text("Your quality change could not be checked. Reopen Qualities to try again.");
                _recoveryFailed = true;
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
        await LoadRecoveryCheckpointAsync(cancellationToken);
        if (!IsCurrent()) return;
        _recoveryMessage = Text("This quality change was not saved. Resume the review to confirm it.");
    }

    private bool CanAbandonReviewed(Sr5CareerQualityCheckpoint checkpoint)
        => _checkpointLoaded && !_checkpointBlocked && !_resolving && !_reviewPending
            && ReferenceEquals(_checkpoint, checkpoint)
            && IsOfferDisplayCurrent()
            && _checkpointAuthority.OwnsDiscardableReviewed(checkpoint);

    private async Task AbandonReviewedAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentAppearanceGeneration(appearance) || _checkpoint is null || !CanAbandonReviewed(_checkpoint))
        {
            return;
        }
        Sr5CareerQualityCheckpoint original = _checkpoint;
        bool confirmed = await DisplayAlertAsync(
            Text("Discard unconfirmed review"),
            Text("This discards the review. Your qualities and Karma stay the same."),
            Text("Discard unconfirmed review"),
            Text("Keep"));
        if (!confirmed || !IsCurrentAppearanceGeneration(appearance) || !CanAbandonReviewed(original)) return;
        var removed = await Task.Run(() =>
        {
            bool success = _store.TryDeleteReviewed(original, out var failure);
            return (Success: success, Blocker: failure);
        });
        if (!IsCurrentAppearanceGeneration(appearance) || !CanAbandonReviewed(original)) return;
        if (!removed.Success)
        {
            await DisplayAlertAsync(Text("Discard unconfirmed review"),
                Text("The review could not be discarded. Reopen Qualities to check it."), Text("OK"));
            return;
        }
        _checkpoint = null;
        _recoveryDraft = null;
        if (original.Draft.ExpectedWorkspaceRevision != _editor.WorkspaceRevision)
            _selected = _choices.FirstOrDefault()?.Options[0];
        _recoveryMessage = string.Empty;
        _recoveryFailed = false;
        RefreshEnabledState();
    }

    private async Task LoadRecoveryCheckpointAsync(CancellationToken cancellationToken = default)
    {
        long appearance = CaptureAppearanceGeneration();
        Guid owner = _checkpointAuthority.CurrentOwnerId;
        var workspace = Coordinator.State.WorkspaceId;
        _checkpointLoaded = false;
        _recoveryMessage = string.Empty;
        _recoveryFailed = false;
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
        // Even a foreign review blocks this page. Never fall back to its old
        // catalog selection when the saved action cannot be used here.
        _checkpoint = loaded.Found ? loaded.Saved : null;
        _recoveryDraft = null;
        Sr5CareerQualityCheckpoint checkpoint = loaded.Saved;
        if (!loaded.Found || _checkpointBlocked) return;
        if (!_checkpointAuthority.OwnsCurrentRunner(checkpoint)) return;
        _selected = checkpoint.Draft.Review.Quote;
        if (checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            if (!checkpoint.TryResume(_editor, out Sr5CareerQualityDraft draft, out _)
                || !_checkpointAuthority.OwnsReviewed(checkpoint))
            {
                // A current owner's retained intent is not a new catalogue
                // offer. Keep it visible and locked even if its old quote is
                // no longer admitted; filtering must never erase recovery.
                return;
            }
            _recoveryDraft = draft;
            _selecting = true;
            try
            {
                // Recovery is resolved against the full catalogue, even when an
                // earlier search on this page hid the durable reviewed choice.
                _searchText = string.Empty;
                _search.Text = _searchText;
                _visibleChoices = _choices;
            }
            finally { _selecting = false; }
        }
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
    private readonly Button _returnToList;
    private readonly Label _blocker;
    private readonly VerticalStackLayout _details = new() { Spacing = 8 };
    private readonly Border _detailsCard;
    private bool _saving;
    private long _savingAppearance;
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
        _detailsCard = NativeTheme.Card(_details);
        body.Add(_detailsCard);
        _blocker = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        body.Add(_blocker);
        _apply = NativeTheme.PrimaryButton(Text("Apply quality change"));
        _apply.AutomationId = "sr5-career-quality-apply";
        _apply.Clicked += async (_, _) => await RunAsync(async () =>
        {
            long appearance = CaptureAppearanceGeneration();
            Refresh();
            if (_locked || !_apply.IsEnabled
                || !IsCurrentAppearanceGeneration(appearance)) return;
            _locked = true;
            _savingAppearance = appearance;
            _saving = true;
            _retryRead = false;
            try
            {
                Refresh();
                await ApplyAsync();
            }
            catch when (!IsCurrentAppearanceGeneration(appearance)
                || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint))
            {
                if (IsCurrentAppearanceGeneration(appearance)) Refresh();
            }
            finally
            {
                _saving = false;
                if (IsCurrentAppearanceGeneration(appearance)) Refresh();
            }
        });
        body.Add(_apply);
        _returnToList = NativeTheme.PrimaryButton(Text("Back to Qualities"));
        _returnToList.AutomationId = "sr5-career-quality-return-to-list";
        _returnToList.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (!IsCurrentAppearanceGeneration(CaptureAppearanceGeneration()) || !CanReturnToList()) return;
            // The original list reloads the durable checkpoint on appearance.
            // Returning must never dispatch Apply or replace the pending review.
            await Navigation.PopAsync();
        });
        body.Add(_returnToList);
        Content = new ScrollView { Content = body };
        Refresh();
    }

    protected override void OnAppearing()
    {
        Refresh();
        base.OnAppearing();
    }

    private bool CanReturnToList()
        => _locked && !_saving && Navigation.ModalStack.Count == 0
            && Navigation.NavigationStack is [.., Sr5CareerQualityWizardPage list, var top]
            && ReferenceEquals(top, this) && list.OwnsReviewStore(_store)
            && _checkpoint.MatchesActionDraft(_draft) && _checkpointAuthority.OwnsCurrentRunner(_checkpoint)
            && Coordinator.State.WorkspaceId == _draft.WorkspaceId
            && !Coordinator.State.IsDirty && string.IsNullOrWhiteSpace(Coordinator.State.Error);

    private bool IsReviewCurrent()
        => _draft.Matches(
                Coordinator.State.WorkspaceId,
                Coordinator.State.ContentRevision,
                Coordinator.State.SavedRevision)
            && !Coordinator.State.IsDirty
            && string.IsNullOrWhiteSpace(Coordinator.State.Error)
            && _checkpoint.MatchesActionDraft(_draft)
            && _checkpointAuthority.OwnsReviewed(_checkpoint);

    protected override void Refresh()
    {
        bool current = IsReviewCurrent();
        _detailsCard.IsVisible = current;
        if (!current)
        {
            foreach (Label label in _details.Children.OfType<Grid>().SelectMany(row => row.Children.OfType<Label>()))
                label.Text = string.Empty;
            _details.Clear();
        }
        else if (_details.Children.Count == 0)
        {
            CharacterCareerQualityQuote quote = _draft.Review.Quote;
            _details.Add(NativeTheme.Metric(Text("Quality"), QualityCatalogStrings.Name(quote.Definition.SourceId, quote.Definition.Name)));
            _details.Add(NativeTheme.Metric(Text("Operation"), Sr5CareerQualityWizardPage.OperationLabel(quote.Operation)));
            _details.Add(NativeTheme.Metric(Text("Level"), $"{quote.LevelBefore} → {quote.LevelAfter}"));
            _details.Add(NativeTheme.Metric(Text("Runner Karma"), $"{quote.AvailableKarma} → {quote.AvailableKarma + quote.CharacterKarmaDelta}"));
        }
        _apply.IsEnabled = current && !_locked;
        _returnToList.IsVisible = _returnToList.IsEnabled = CanReturnToList();
        _apply.IsVisible = !_returnToList.IsVisible;
        // Applying deliberately retires Reviewed custody and its private details.
        // Current runner custody permits status only, never another dispatch.
        bool submittedOwned = _locked
            && _checkpoint.Phase is (Sr5CareerCheckpointPhase.Applying or Sr5CareerCheckpointPhase.Applied)
            && _checkpoint.MatchesActionDraft(_draft)
            && _checkpointAuthority.OwnsCurrentRunner(_checkpoint)
            && Coordinator.State.WorkspaceId == _draft.WorkspaceId
            && !Coordinator.State.IsDirty
            && string.IsNullOrWhiteSpace(Coordinator.State.Error);
        _blocker.Text = !current && !submittedOwned
            ? Text("These choices are out of date. Reopen the quality list for the runner you want to change.")
            : _saving && IsCurrentAppearanceGeneration(_savingAppearance) ? Text("Saving your quality change…")
            : _locked ? Text("Go back to Qualities to check the saved change.")
            : _retryRead ? Text("Your change hasn’t been sent. Tap Apply to try again.")
            : string.Empty;
    }

    private async Task ApplyAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentAppearanceGeneration(appearance) || !IsReviewCurrent()) return;
        var expected = Sr5CareerQualityCheckpointCas.From(_checkpoint);
        // Explicit confirmation admits one operation. Navigation retires its UI,
        // while durable ownership and the exact runner still gate dispatch.
        var transition = await Task.Run(() =>
        {
            bool success = _store.TryBeginApply(expected, out var saved, out var failure, out var canRetryRead);
            return (Success: success, Saved: saved, CanRetryRead: canRetryRead);
        });
        if (IsCurrentAppearanceGeneration(appearance)) Refresh();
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
        if (IsCurrentAppearanceGeneration(appearance)) Refresh();
        if (!_checkpointAuthority.OwnsCurrentRunner(applying)
            || !_draft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision, Coordinator.State.SavedRevision)
            || Coordinator.State.IsDirty || !string.IsNullOrWhiteSpace(Coordinator.State.Error)) return;
        Sr5CareerQualityApplyResult result = await _authority.ApplyAsync(_draft, applying, _store);
        if (IsCurrentAppearanceGeneration(appearance)) Refresh();
        if (result.Status == Sr5CareerQualityApplyStatus.OutcomeUnknown)
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(applying)) return;
            await DisplayAlertAsync(
                Text("Check quality change"),
                Text("Go back to Qualities to check the saved change."),
                Text("OK"));
            return;
        }
        var outcome = await Task.Run(() =>
        {
            bool success = _store.TryRecordAuthoritativeResolution(
                Sr5CareerQualityCheckpointCas.From(applying), result.Resolution, out var saved, out var failure);
            return (Success: success, Saved: saved, Blocker: failure);
        });
        if (IsCurrentAppearanceGeneration(appearance)) Refresh();
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(applying)) return;
        if (!outcome.Success)
        {
            await DisplayAlertAsync(Text("Check quality change"),
                Text("Go back to Qualities to check the saved change."), Text("OK"));
            return;
        }
        _checkpoint = outcome.Saved;
        if (result.Status == Sr5CareerQualityApplyStatus.RejectedBeforeMutation)
        {
            await DisplayAlertAsync(
                Text("Not applied"),
                Text("This quality change was not saved. Resume the review to confirm it."),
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
    private readonly VerticalStackLayout _details = new() { Spacing = 8 };
    private readonly Border _detailsCard;
    private readonly Button _acknowledge;
    private readonly Button _correct;
    private readonly Label _correctionHelp;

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
        _detailsCard = NativeTheme.Card(_details);
        body.Add(_detailsCard);
        _durability = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        body.Add(_durability);
        _acknowledge = NativeTheme.PrimaryButton(Text("Back to Career"));
        _acknowledge.AutomationId = "sr5-career-quality-receipt-acknowledge";
        _acknowledge.Clicked += async (_, _) => await RunAsync(async () =>
        {
            long appearance = CaptureAppearanceGeneration();
            if (!CanUseReceipt(appearance)
                || !_checkpointAuthority.OwnsAcknowledgement(_checkpoint, _receipt)) return;
            var removed = await Task.Run(() =>
            {
                bool success = _store.TryDeleteApplied(
                    Sr5CareerQualityCheckpointCas.From(_checkpoint), _receipt, out var failure);
                return (Success: success, Blocker: failure);
            });
            if (!CanUseReceipt(appearance)) return;
            if (!removed.Success)
            {
                await DisplayAlertAsync(Text("Check quality change"),
                    Text("Go back to Qualities to check the saved change."), Text("OK"));
                return;
            }
            await Navigation.PopToRootAsync();
        });
        body.Add(_acknowledge);
        _correct = NativeTheme.SecondaryButton(Text("Undo this quality change"));
        _correct.AutomationId = "sr5-career-quality-receipt-correct";
        _correct.Clicked += async (_, _) => await RunAsync(CorrectAsync);
        body.Add(_correct);
        _correctionHelp = NativeTheme.Body(
            Text("Undo restores your previous qualities and Karma."),
            NativeTheme.Muted);
        body.Add(_correctionHelp);
        Content = new ScrollView { Content = body };
        Refresh();
    }

    protected override void OnAppearing()
    {
        Refresh();
        base.OnAppearing();
    }

    private async Task CorrectAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!CanUseReceipt(appearance, requireExact: true)) return;
        try
        {
            string? reason = await DisplayPromptAsync(
                Text("Undo this quality change"),
                Text("Why do you want to undo this change?"),
                accept: Text("Review correction"),
                cancel: Text("Keep"),
                initialValue: Text("User-requested correction"),
                maxLength: CharacterCareerQualityRules.MaximumReasonLength);
            if (!CanUseReceipt(appearance, requireExact: true) || string.IsNullOrWhiteSpace(reason))
            {
                return;
            }
            bool confirmed = await DisplayAlertAsync(
                Text("Undo this quality change?"),
                Text("Your previous qualities and Karma will be restored."),
                Text("Correct"),
                Text("Cancel"));
            if (!CanUseReceipt(appearance, requireExact: true) || !confirmed) return;
            CharacterCareerQualityCorrectionPlan correction = await _authority.CorrectAsync(
                _checkpoint,
                _receipt,
                Guid.NewGuid(),
                reason);
            if (IsCurrentAppearanceGeneration(appearance)) Refresh();
            var removed = await Task.Run(() =>
            {
                bool success = _store.TryDeleteCorrected(
                    Sr5CareerQualityCheckpointCas.From(_checkpoint), _receipt, correction, out var failure);
                return (Success: success, Blocker: failure);
            });
            if (!CanUseReceipt(appearance)) return;
            if (!removed.Success)
            {
                await DisplayAlertAsync(Text("Correction saved"),
                    Text("Your undo is saved. Reopen Qualities to check the result."), Text("OK"));
                return;
            }
            await DisplayAlertAsync(
                Text("Correction saved"),
                Text("Your previous qualities and Karma have been restored."),
                Text("OK"));
            if (!CanUseReceipt(appearance)) return;
            await Navigation.PopToRootAsync();
        }
        catch when (!CanUseReceipt(appearance))
        {
            // A departed account/runner cannot present a late correction error.
        }
    }

    private bool IsReceiptCurrent()
        => Coordinator.State.WorkspaceId == _checkpoint.Draft.WorkspaceId
            && !Coordinator.State.IsDirty
            && string.IsNullOrWhiteSpace(Coordinator.State.Error)
            && _checkpointAuthority.OwnsCurrentRunner(_checkpoint);

    private bool IsReceiptExact()
        => IsReceiptCurrent()
            && Coordinator.State.ContentRevision == _receipt.WorkspaceRevisionAfter
            && Coordinator.State.SavedRevision == _receipt.SavedRevisionAfter;

    private bool CanUseReceipt(long appearance, bool requireExact = false)
    {
        if (!IsCurrentAppearanceGeneration(appearance)) return false;
        // Coordinator refreshes are deferred while an action owns the gate.
        // Retire values here as well, before any prompt or late result UI.
        Refresh();
        return requireExact ? IsReceiptExact() : IsReceiptCurrent();
    }

    protected override void OnPageActionAvailabilityChanged() => Refresh();

    protected override void Refresh()
    {
        bool current = IsReceiptCurrent();
        bool exact = IsReceiptExact();
        _detailsCard.IsVisible = current;
        if (!current)
        {
            foreach (Label label in _details.Children.OfType<Grid>().SelectMany(row => row.Children.OfType<Label>()))
                label.Text = string.Empty;
            _details.Clear();
        }
        else if (_details.Children.Count == 0)
        {
            _details.Add(NativeTheme.Metric(Text("Quality"), QualityCatalogStrings.Name(_receipt.Definition.SourceId, _receipt.Definition.Name)));
            _details.Add(NativeTheme.Metric(Text("Operation"), Sr5CareerQualityWizardPage.OperationLabel(_receipt.Operation)));
            _details.Add(NativeTheme.Metric(Text("Level"), $"{_receipt.InstancesBefore.Count} → {_receipt.InstancesAfter.Count}"));
            _details.Add(NativeTheme.Metric(Text("Runner Karma"), $"{_receipt.CharacterKarmaBefore} → {_receipt.CharacterKarmaAfter}"));
        }
        bool canAcknowledge = current && _checkpointAuthority.OwnsAcknowledgement(_checkpoint, _receipt);
        _acknowledge.IsEnabled = canAcknowledge && !IsPageActionRunning;
        _correct.IsEnabled = exact && !IsPageActionRunning;
        _correctionHelp.IsVisible = exact;
        _durability.Text = !current
            ? Text("Reopen Qualities with the original runner and account to check this change.")
            : canAcknowledge
            ? Text("Your change is saved.")
            : Text("This runner has changed since this quality was saved.");
        NativeTheme.BindColor(_durability, global::Microsoft.Maui.Controls.Label.TextColorProperty, canAcknowledge ? NativeTheme.Muted : NativeTheme.Danger);
    }
}
