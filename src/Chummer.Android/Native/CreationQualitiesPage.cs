using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

/// <summary>
/// SR5 Standard priority-table phone chooser. The page renders Core/Presentation projections and
/// delegates every proposed OptionId set back to Core before retaining it.
/// </summary>
public sealed class CreationQualitiesPage : NativePageBase
{
    private const int CatalogPageSize = 20;
    private int _catalogOffset;
    private string _filter = string.Empty;
    private CreationQualityFilters _filters = new();
    private IReadOnlyDictionary<string, QualityFitHint> _fitHints = new Dictionary<string, QualityFitHint>();
    private bool _fitReady;
    private bool _fitAttempted;
    private CancellationTokenSource? _fitLifetime;
    private CreationQualitiesPhoneDraft _draft = new();
    private readonly CharacterCreationQualitiesCheckpointStore _store;
    private readonly VerticalStackLayout _technicalDetails = new() { Spacing = 8 };
    private readonly VerticalStackLayout _catalog = new() { Spacing = 14 };
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private IReadOnlyList<string> _localBlockers = [];
    private CharacterOverviewState? _loadedDisplay;
    private CharacterCreationFoundationResult<CharacterCreationQualitiesState>? _loaded;
    private CharacterCreationQualitiesEditorState? _editor;
    private IReadOnlyList<CharacterCreationQualitiesDesktopOption> _availableOptions = [];
    private IReadOnlyDictionary<string, string> _inlineSummaries = new Dictionary<string, string>();
    private bool _canReview;
    private string? _reviewCheckpointDigest;
    private bool _loading = true;
    private bool _checkpointOwnsLane;
    private readonly ScrollView _scroll = new();
    private readonly VerticalStackLayout _actions = NativeTheme.WithColors(new VerticalStackLayout()
    {
        Padding = new Thickness(20, 8, 20, 12),
        BackgroundColor = NativeTheme.Paper,
        IsVisible = false
    }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
    private HelpReturnPosition? _helpReturn;
    private bool _returnedFromHelp;
    private long _renderGeneration;
    private (CharacterOverviewState Display, CharacterCreationFoundationResult<CharacterCreationQualitiesState> Load)? _initialLoad;

    private sealed record HelpReturnPosition(
        CreationQualityInfoPage Page, CharacterOverviewState Display, double Y, string Filter, int Offset,
        CreationQualityFilters Filters);

    public CreationQualitiesPage(RunnerSessionCoordinator coordinator)
        : this(coordinator, CharacterCreationQualitiesCheckpointStore.CreateDefault(
            coordinator.State.DisplayOwnerContext, coordinator.IsCreationQualitiesOwnerCurrent))
    {
    }

    internal CreationQualitiesPage(RunnerSessionCoordinator coordinator, CharacterOverviewState display,
        CharacterCreationFoundationResult<CharacterCreationQualitiesState> load) : this(coordinator)
    {
        _initialLoad = (display, load);
    }

    internal CreationQualitiesPage(
        RunnerSessionCoordinator coordinator,
        CharacterCreationQualitiesCheckpointStore store) : base(coordinator)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        Title = CreationFlowStrings.Get("Qualities.PageTitle", "Qualities");
        AutomationId = "creation-qualities-page";
        _scroll.Content = _body;
        _scroll.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ScrollView.ContentSize)) QueueHelpScrollRestore();
        };
        Grid layout = new() { RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        layout.Add(_scroll, 0, 0);
        layout.Add(_actions, 0, 1);
        Content = WithReviewNavigation(layout, () => _loaded?.Value is { } state
            && _draft.SelectedOptionIds.SequenceEqual(
                state.Preview.Selections.Select(row => row.OptionId).OrderBy(id => id, StringComparer.Ordinal)));
        Refresh();
    }

    protected override void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        RestoreAfterHelp(args.PreviousPage);
    }

    private void RestoreAfterHelp(Page? previousPage)
    {
        _returnedFromHelp = _helpReturn is { } position && ReferenceEquals(previousPage, position.Page);
        if (!_returnedFromHelp) _helpReturn = null;
        QueueHelpScrollRestore();
    }

    protected override void OnDisappearing()
    {
        _fitLifetime?.Cancel();
        // Keep the ticket while opening help, but never carry an unfinished
        // restoration into another navigation or background/foreground cycle.
        if (_returnedFromHelp) _helpReturn = null;
        _returnedFromHelp = false;
        base.OnDisappearing();
    }

    private async Task OpenInfoAsync(CreationQualityInfoPage page, CharacterOverviewState original)
    {
        if (!ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            || !Coordinator.IsCreationCatalogDisplayCurrent(original)) return;
        _helpReturn = double.IsFinite(_scroll.ScrollY) && _scroll.ScrollY > 0
            ? new(page, original, _scroll.ScrollY, _filter, _catalogOffset, _filters) : null;
        _returnedFromHelp = false;
        try { await Navigation.PushAsync(page); }
        catch { _helpReturn = null; throw; }
    }

    private void QueueHelpScrollRestore()
    {
        if (!_returnedFromHelp || _helpReturn is not { } position || _loading) return;
        if (!IsCatalogCurrent() || !Coordinator.IsCreationCatalogDisplayCurrent(position.Display)
            || position.Filter != _filter || position.Offset != _catalogOffset || position.Filters != _filters)
        {
            _helpReturn = null;
            return;
        }
        long appearance = CaptureAppearanceGeneration();
        long render = _renderGeneration;
        // The fresh appearance still loads and validates through Core. Restore
        // only presentation state, after the rebuilt content has been laid out.
        Dispatcher.Dispatch(async () =>
        {
            if (!ReferenceEquals(_helpReturn, position) || !_returnedFromHelp || _loading
                || render != _renderGeneration || !IsCurrentAppearanceGeneration(appearance)
                || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
                || !IsCatalogCurrent() || !Coordinator.IsCreationCatalogDisplayCurrent(position.Display)
                || position.Filter != _filter || position.Offset != _catalogOffset || position.Filters != _filters
                || _scroll.Height <= 0 || _scroll.ContentSize.Height <= _scroll.Height) return;
            _helpReturn = null; // One attempt; late layout callbacks cannot move the user again.
            try
            {
                await _scroll.ScrollToAsync(0, Math.Min(position.Y, _scroll.ContentSize.Height - _scroll.Height), animated: false);
            }
            catch (InvalidOperationException)
            {
                System.Diagnostics.Debug.WriteLine("Quality help scroll restoration unavailable after navigation.");
            }
        });
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _loaded = null;
        _loadedDisplay = null;
        _editor = null;
        _availableOptions = [];
        _inlineSummaries = new Dictionary<string, string>();
        _fitLifetime?.Cancel();
        _fitLifetime = null;
        _fitReady = false;
        _fitAttempted = false;
        _fitHints = new Dictionary<string, QualityFitHint>();
        _canReview = false;
        _reviewCheckpointDigest = null;
        _loading = true;
        Refresh();
        CharacterOverviewState original = Coordinator.State;
        CreationQualitiesPhoneDraft draft = _draft.Copy();
        var initial = _initialLoad;
        _initialLoad = null;
        try
        {
            // One exact, still-current wizard handoff avoids reading the large
            // catalogue twice. Later appearances always revalidate through Core.
            var loaded = initial is { } supplied && ReferenceEquals(supplied.Display, original)
                && Coordinator.IsCreationCatalogDisplayCurrent(original)
                ? supplied.Load
                : await Coordinator.LoadCreationQualitiesForDisplayAsync(original, cancellationToken);
            // Digest checks and Presentation projection are substantial too
            // (especially Android's crypto interop). Keep them off the UI,
            // not merely the initial Core store read.
            var prepared = await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Bind performs the full exact-state check for this invocation.
                // Avoid a second check before it and a third just to read its result.
                if (loaded.Value is not { } state || !draft.Bind(state, original))
                    return (Editor: (CharacterCreationQualitiesEditorState?)null, CanReview: false, CheckpointDigest: (string?)null,
                        Options: (IReadOnlyList<CharacterCreationQualitiesDesktopOption>)[],
                        Summaries: (IReadOnlyDictionary<string, string>)new Dictionary<string, string>());
                var editor = CreationQualitiesPhoneAuthority.ProjectEditor(state, original);
                bool canReview = CreationQualitiesPhoneAuthority.CanConfirmPreview(
                    state, original, draft.Preview ?? state.Preview, draft.SelectedOptionIds);
                string? checkpointDigest = _store.TryRead(out var checkpoint, out _)
                    && checkpoint.OwnsExactReview(state, original) ? checkpoint.CheckpointDigest : null;
                cancellationToken.ThrowIfCancellationRequested();
                var available = draft.AvailableOptions(state, original, editor, cancellationToken);
                // The source-backed explanation parses and hashes XML. Prepare
                // it once off the UI thread for this accepted appearance, not
                // for every row on search/clear/paging or rating callbacks.
                var availableIds = available.Select(option => option.OptionId).ToHashSet(StringComparer.Ordinal);
                var summaries = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var source in state.Authority.Options)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (availableIds.Contains(source.OptionId))
                        summaries.Add(source.OptionId,
                            CreationQualityInfo.Effects(source.SourceNodeXml, source.Rating).FirstOrDefault() ?? string.Empty);
                }
                return (Editor: editor, CanReview: canReview, CheckpointDigest: checkpointDigest, Options: available,
                    Summaries: (IReadOnlyDictionary<string, string>)summaries);
            }, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _loadedDisplay = original;
            _loaded = loaded;
            _editor = prepared.Editor;
            _availableOptions = prepared.Options;
            _inlineSummaries = prepared.Summaries;
            _canReview = prepared.CanReview;
            _reviewCheckpointDigest = prepared.CheckpointDigest;
            // A temporarily unavailable projection must not replace the previous
            // unsaved selection with the worker's rejected/cleared copy. It is
            // not actionable while blocked and is fully revalidated next time.
            if (prepared.Editor is not null) _draft = draft;
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
                _loading = false;
        }
    }

    protected override void Refresh()
    {
        _renderGeneration++;
        _catalog.Clear();
        _body.Clear();
        _actions.Clear();
        SetReviewNavigationNext(null, null);
        _actions.IsVisible = false;
        _technicalDetails.Clear();
        _technicalDetails.IsVisible = false;

        if (_loading)
        {
            _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "creation-qualities-loading" });
            _body.Add(NativeTheme.Body(CreationFlowStrings.Get(
                "Qualities.Loading", "Loading qualities…"), NativeTheme.Muted));
            return;
        }
        if (_loaded is not { } load || _loadedDisplay is not { } original
            || !Coordinator.IsCreationCatalogDisplayCurrent(original))
        {
            AddBlockers([CharacterCreationQualitiesBlockers.RevisionConflict]);
            return;
        }

        // Search, paging and coordinator renders consume only this appearance's
        // accepted snapshot. Preview/Confirm still revalidate through Core.
        if (load.Value is not { } state || _editor is not { } editor
            || !CreationQualitiesPhoneAuthority.MatchesOverview(state, Coordinator.State))
        {
            AddBlockers(load.Blockers.Count == 0
                ? [CharacterCreationQualitiesBlockers.AuthorityUnavailable]
                : load.Blockers);
            return;
        }
        AddBinding(state);
        if (BudgetCard(_draft.Preview ?? state.Preview) is { } budgets) _body.Add(budgets);
        CharacterCreationQualitiesCheckpoint? checkpoint = AddRecovery(state);
        bool checkpointOwnsLane = checkpoint is not null || HasMalformedCheckpoint();
        checkpointOwnsLane |= state.IsAugmentationContextLocked;
        if (state.IsAugmentationContextLocked)
        {
            var notice = NativeTheme.Body(CreationFlowStrings.AugmentationContextLockMessage, NativeTheme.Muted);
            notice.AutomationId = "creation-qualities-augmentation-lock";
            _body.Add(notice);
        }
        AddBlockers(_localBlockers);
        AddOptions(state, editor, checkpointOwnsLane);
        AddGranted(state);
        AddReview(state, checkpointOwnsLane);
        AddTechnicalDetailsDisclosure();
        QueueHelpScrollRestore();
    }

    private void AddBinding(CharacterCreationQualitiesState state)
    {
        Label binding = NativeTheme.Body(
            CreationFlowStrings.Format(
                "Qualities.Binding",
                "Revision {0} · prerequisite {1} · attributes {2}",
                state.Binding.ContentRevision.ToString(CultureInfo.InvariantCulture),
                state.Binding.PrerequisiteDraftRevision.ToString(CultureInfo.InvariantCulture),
                state.Binding.AttributesDraftRevision.ToString(CultureInfo.InvariantCulture)),
            NativeTheme.Muted);
        binding.AutomationId = "creation-qualities-binding";
        _technicalDetails.Add(binding);
        AddDigest("creation-qualities-authority-digest", state.Binding.AuthorityDigest);
        AddDigest("creation-qualities-runtime-digest", state.Binding.RuntimeDigest);
    }

    internal static Border? BudgetCard(CharacterCreationQualitiesPreview preview)
    {
        VerticalStackLayout budgets = new() { Spacing = 6 };
        var positive = preview.PositiveQualityBudget;
        if (positive.Remaining != 0 || positive.Blockers.Count > 0)
            budgets.Add(BudgetRow(
                CreationFlowStrings.Get("Qualities.Positive", "Positive qualities"),
                positive, "creation-qualities-budget-positive"));
        var negative = preview.NegativeQualityBudget;
        if (negative.Remaining != 0 || negative.Blockers.Count > 0)
            budgets.Add(BudgetRow(
                CreationFlowStrings.Get("Qualities.Negative", "Negative qualities"),
                negative, "creation-qualities-budget-negative"));
        if (preview.KarmaRemaining != 0)
        {
            Grid karma = NativeTheme.Metric(
                CreationFlowStrings.Get("Common.CreationKarma", "Creation Karma"),
                CreationFlowStrings.Format(
                    "Qualities.KarmaRemainingInline",
                    "{0} remaining",
                    Signed(preview.KarmaRemaining)));
            karma.AutomationId = "creation-qualities-budget-karma";
            budgets.Add(karma);
        }
        if (preview.MetagenicPositiveKarma != 0 || preview.MetagenicNegativeKarma != 0)
        {
            Label metagenic = NativeTheme.Body(
                CreationFlowStrings.Format(
                    "Qualities.Metagenic",
                    "Metagenic: +{0} / -{1}",
                    preview.MetagenicPositiveKarma.ToString(CultureInfo.InvariantCulture),
                    preview.MetagenicNegativeKarma.ToString(CultureInfo.InvariantCulture)),
                NativeTheme.Muted);
            metagenic.AutomationId = "creation-qualities-budget-metagenic";
            budgets.Add(metagenic);
        }
        if (budgets.Children.Count == 0) return null;
        Border card = NativeTheme.Card(budgets, new Thickness(12));
        card.AutomationId = "creation-qualities-budgets";
        return card;
    }

    internal static Grid BudgetRow(
        string label,
        CharacterCreationQualitiesBudget budget,
        string automationId)
    {
        Grid row = NativeTheme.Metric(label,
            CreationFlowStrings.Format("Qualities.BudgetCompact", "{0} · {1}",
                CreationFlowStrings.Format(
                "Qualities.Left",
                "{0} left",
                budget.Remaining.ToString(CultureInfo.InvariantCulture)),
                CreationFlowStrings.Format(
                "Qualities.BudgetKarma",
                "{0} / {1} Karma",
                budget.Used.ToString(CultureInfo.InvariantCulture),
                budget.Total.ToString(CultureInfo.InvariantCulture))));
        Label value = (Label)row.Children[1];
        value.LineBreakMode = LineBreakMode.WordWrap;
        NativeTheme.BindColor(value, global::Microsoft.Maui.Controls.Label.TextColorProperty, budget.Blockers.Count == 0 ? NativeTheme.Text : NativeTheme.Danger);
        row.AutomationId = automationId;
        return row;
    }

    private CharacterCreationQualitiesCheckpoint? AddRecovery(
        CharacterCreationQualitiesState state)
    {
        if (!_store.TryRead(
                out CharacterCreationQualitiesCheckpoint checkpoint,
                out string blocker))
        {
            if (!string.IsNullOrWhiteSpace(blocker))
            {
                Label malformed = NativeTheme.Body(blocker, NativeTheme.Danger);
                malformed.AutomationId = "creation-qualities-checkpoint-blocker";
                _body.Add(NativeTheme.Card(malformed));
            }
            return null;
        }

        VerticalStackLayout recovery = new() { Spacing = 8 };
        recovery.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get("Common.DurableRecovery", "Durable review recovery")));
        recovery.Add(NativeTheme.Body(
            checkpoint.Phase switch
            {
                CharacterCreationQualitiesCheckpointPhase.Reviewed =>
                    CreationFlowStrings.Get(
                        "Qualities.Recovery.Reviewed",
                        "A reviewed quality draft can be resumed without reconstructing rules data."),
                CharacterCreationQualitiesCheckpointPhase.Applying =>
                    CreationFlowStrings.Get(
                        "Common.Recovery.Applying",
                        "An interrupted atomic commit is locked. Resolve its exact idempotent command before continuing."),
                CharacterCreationQualitiesCheckpointPhase.Applied =>
                    CreationFlowStrings.Get(
                        "Qualities.Recovery.Applied",
                        "A verified quality-draft receipt is waiting for acknowledgement."),
                _ => CreationFlowStrings.Get("Qualities.Recovery.Locked", "The quality lane is locked.")
            },
            NativeTheme.Muted));

        if (checkpoint.Phase == CharacterCreationQualitiesCheckpointPhase.Reviewed
            && _reviewCheckpointDigest is not null
            && checkpoint.CheckpointDigest == _reviewCheckpointDigest)
        {
            Button resume = NativeTheme.PrimaryButton(CreationFlowStrings.Get(
                "Qualities.Recovery.Resume",
                "Resume reviewed qualities"));
            resume.AutomationId = "creation-qualities-resume-reviewed";
            resume.Clicked += async (_, _) => await RunAsync(() => ResumeReviewAsync(state, checkpoint));
            recovery.Add(resume);
            Button abandon = NativeTheme.SecondaryButton(CreationFlowStrings.Get(
                "Common.AbandonReviewedDraft",
                "Abandon reviewed draft"));
            abandon.AutomationId = "creation-qualities-abandon-reviewed";
            abandon.Clicked += async (_, _) => await RunAsync(() => AbandonReviewedAsync(checkpoint));
            recovery.Add(abandon);
        }
        else if (checkpoint.Phase == CharacterCreationQualitiesCheckpointPhase.Applying
                 && checkpoint.OwnsRecoveryRevision(Coordinator.State))
        {
            Button resolve = NativeTheme.PrimaryButton(CreationFlowStrings.Get(
                "Common.ResolveInterruptedCommit",
                "Resolve interrupted commit"));
            resolve.AutomationId = "creation-qualities-resolve-applying";
            resolve.Clicked += async (_, _) => await RunAsync(() => ResolveApplyingAsync(checkpoint));
            recovery.Add(resolve);
        }
        else if (checkpoint.Phase == CharacterCreationQualitiesCheckpointPhase.Applied
                 && checkpoint.OwnsRecoveryRevision(Coordinator.State)
                 && checkpoint.Receipt is { } receipt)
        {
            Button receiptButton = NativeTheme.PrimaryButton(CreationFlowStrings.Get(
                "Common.OpenSavedReceipt",
                "Open saved receipt"));
            receiptButton.AutomationId = "creation-qualities-open-receipt";
            receiptButton.Clicked += async (_, _) => await Navigation.PushAsync(
                new CreationQualitiesReceiptPage(Coordinator, checkpoint, receipt, _store));
            recovery.Add(receiptButton);
        }
        else
        {
            Label stale = NativeTheme.Body(
                CreationFlowStrings.Get(
                    "Qualities.Recovery.Stale",
                    "The checkpoint belongs to another revision or its authority changed. The lane remains fail-closed; reopen the exact runner or use support recovery."),
                NativeTheme.Danger);
            stale.AutomationId = "creation-qualities-stale-checkpoint";
            recovery.Add(stale);
        }

        Border card = NativeTheme.Card(recovery);
        card.AutomationId = "creation-qualities-recovery-card";
        _body.Add(card);
        return checkpoint;
    }

    private bool HasMalformedCheckpoint()
        => !_store.TryRead(out _, out string blocker) && !string.IsNullOrWhiteSpace(blocker);

    private void AddGranted(CharacterCreationQualitiesState state)
    {
        if (state.Authority.GrantedQualities.Count == 0)
            return;
        _body.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get(
            "Qualities.Granted",
            "Granted by earlier choices")));
        foreach (CharacterCreationGrantedQuality grant in state.Authority.GrantedQualities)
        {
            VerticalStackLayout card = new() { Spacing = 5 };
            string name = QualityCatalogStrings.Name(grant.SourceId, grant.Name);
            card.Add(NativeTheme.Title(name, 18));
            card.Add(NativeTheme.Body(
                CreationFlowStrings.Format(
                    "Qualities.GrantedDetail",
                    "{0} · rating {1} · Karma {2}",
                    grant.Origin,
                    grant.Rating.ToString(CultureInfo.InvariantCulture),
                    Signed(grant.KarmaCost)),
                NativeTheme.Muted));
            _technicalDetails.Add(NativeTheme.Body(
                string.Join(" · ", grant.SourceAnchorIds),
                NativeTheme.Muted));
            Grid content = new() { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 16 };
            content.Add(card, 0);
            Border border = NativeTheme.Card(content);
            border.AutomationId = $"creation-quality-granted-{Token(grant.GrantId)}";
            Button info = NativeTheme.SecondaryButton("!");
            info.AutomationId = $"creation-quality-granted-info-{Token(grant.GrantId)}";
            info.WidthRequest = 50;
            info.FontSize = 20;
            info.Padding = 0;
            info.VerticalOptions = LayoutOptions.Center;
            SemanticProperties.SetDescription(info, CreationFlowStrings.Format(
                "Qualities.Info.Accessible", "Explain {0}", name));
            info.Clicked += async (_, _) =>
            {
                if (!ReferenceEquals(border.Parent, _body) || _loadedDisplay is not { } original
                    || !Coordinator.IsCreationCatalogDisplayCurrent(original)) return;
                await OpenInfoAsync(new CreationQualityInfoPage(Coordinator, original, grant,
                    CreationQualityInfo.SourceForGrant(grant, state.Authority.Options)), original);
            };
            content.Add(info, 1);
            _body.Add(border);
        }
    }

    private void AddOptions(
        CharacterCreationQualitiesState state,
        CharacterCreationQualitiesEditorState editor,
        bool checkpointOwnsLane)
    {
        SearchBar search = NativeTheme.WithColors(new SearchBar()
        {
            AutomationId = "creation-qualities-search",
            Placeholder = CreationFlowStrings.Get("Qualities.Search", "Search qualities"),
            Text = _filter,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text,
            PlaceholderColor = NativeTheme.Muted
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.SearchBar.TextColorProperty, global::Microsoft.Maui.Controls.SearchBar.PlaceholderColorProperty);
        search.SearchButtonPressed += (_, _) =>
        {
            if (ReferenceEquals(search.Parent, _body)) ApplyFilter(search.Text);
        };
        search.TextChanged += (_, args) =>
        {
            if (ReferenceEquals(search.Parent, _body)
                && string.IsNullOrWhiteSpace(args.NewTextValue) && !string.IsNullOrWhiteSpace(_filter))
                ApplyFilter(string.Empty);
        };
        _body.Add(search);
        AddCatalogFilters();
        _body.Add(_catalog);
        _checkpointOwnsLane = checkpointOwnsLane;
        RenderCatalog(state, editor, checkpointOwnsLane);
    }

    private void AddCatalogFilters()
    {
        var filters = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 8, RowSpacing = 4,
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)]
        };
        Picker Picker(string id, string title, string[] items, int selected)
            => NativeTheme.WithColors(new Picker() { AutomationId = id, Title = title, ItemsSource = items, SelectedIndex = selected,
                TextColor = NativeTheme.Text, BackgroundColor = NativeTheme.Surface }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        var polarity = Picker("creation-qualities-polarity", CreationFlowStrings.Get("Qualities.Filter.Type", "Type"),
            [CreationFlowStrings.Get("Qualities.Filter.All", "All (+ / −)"),
             CreationFlowStrings.Get("Qualities.Filter.Positive", "+ Advantages"),
             CreationFlowStrings.Get("Qualities.Filter.Negative", "− Disadvantages")], _filters.Polarity);
        var cost = Picker("creation-qualities-cost", CreationFlowStrings.Get("Qualities.Filter.Karma", "Karma"),
            [CreationFlowStrings.Get("Qualities.Filter.AnyCost", "Any Karma"), "0", "1–5", "6–10", "11–15", "16–20", "21+"],
            _filters.CostBand);
        var sort = Picker("creation-qualities-sort", CreationFlowStrings.Get("Qualities.Filter.Sort", "Sort"),
            [CreationFlowStrings.Get("Qualities.Filter.Name", "Name"),
             CreationFlowStrings.Get("Qualities.Filter.CostUp", "Karma ↑"),
             CreationFlowStrings.Get("Qualities.Filter.CostDown", "Karma ↓"),
             CreationFlowStrings.Get("Qualities.Filter.Fit", "Matches my skills")], _filters.Sort);
        filters.Add(polarity, 0, 0);
        filters.Add(cost, 1, 0);
        filters.Add(sort, 0, 1);
        Grid.SetColumnSpan(sort, 2);
        void Changed()
        {
            if (!ReferenceEquals(filters.Parent, _body) || !IsCatalogCurrent()) return;
            _filters = new(Math.Max(0, polarity.SelectedIndex), Math.Max(0, cost.SelectedIndex), Math.Max(0, sort.SelectedIndex));
            ApplyFilter(_filter);
        }
        polarity.SelectedIndexChanged += (_, _) => Changed();
        cost.SelectedIndexChanged += (_, _) => Changed();
        sort.SelectedIndexChanged += async (_, _) =>
        {
            Changed();
            if (ReferenceEquals(filters.Parent, _body) && _filters.Sort == 3)
                await RunAsync(PrepareFitAsync);
        };
        _body.Add(filters);
        // An appearance reload invalidates hints, not the user's selected sort.
        // Dispatch after the current catalog has been attached to the page.
        if (_filters.Sort == 3 && !_fitReady && !_fitAttempted && _fitLifetime is null)
            Dispatcher.Dispatch(async () =>
            {
                if (ReferenceEquals(filters.Parent, _body) && _filters.Sort == 3)
                    await RunAsync(PrepareFitAsync);
            });
    }

    private async Task PrepareFitAsync()
    {
        if (_fitReady || _fitLifetime is not null || !IsCatalogCurrent()
            || _loaded?.Value is not { } state || _loadedDisplay is not { } original) return;
        using var lifetime = new CancellationTokenSource();
        _fitAttempted = true;
        _fitLifetime = lifetime;
        long appearance = CaptureAppearanceGeneration();
        ApplyFilter(_filter);
        try
        {
            var hints = await Task.Run(() => Coordinator.ReadCreationAuthority(original, () =>
            {
                var skills = Coordinator.LoadCreationSkills();
                return skills.Value is { } current && Coordinator.IsCreationSkillsStateCurrent(current)
                    && CreationSkillsPhoneAuthority.IsReady(current, original)
                    ? CreationQualityFit.Project(state.Authority.Options, current.Skills, lifetime.Token)
                    : new Dictionary<string, QualityFitHint>();
            }, lifetime.Token), lifetime.Token);
            if (lifetime.IsCancellationRequested || !IsCurrentAppearanceGeneration(appearance)
                || !Coordinator.IsCreationCatalogDisplayCurrent(original)) return;
            _fitHints = hints;
            _fitReady = true;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_fitLifetime, lifetime))
            {
                _fitLifetime = null;
                if (IsCurrentAppearanceGeneration(appearance) && IsCatalogCurrent()) ApplyFilter(_filter);
            }
        }
    }

    private void RenderCatalog(
        CharacterCreationQualitiesState state,
        CharacterCreationQualitiesEditorState editor,
        bool checkpointOwnsLane)
    {
        // Filtering must not detach the focused SearchBar. A whole-page rebuild
        // on clear can send the next Enter key to a different action (Review).
        _catalog.Clear();

        var matches = CreationQualityRatingChoices.Group(_filters.Apply(_availableOptions,
            option => QualityCatalogStrings.MatchesSearch(option.SourceId, option.Name, option.FollowUpChoiceLabel, _filter),
            _draft.IsSelected, _fitHints));
        if (_filters.Sort == 3)
        {
            _catalog.Add(NativeTheme.Body(CreationFlowStrings.Get(
                _fitLifetime is not null ? "Qualities.Filter.FitLoading" : _fitHints.Count == 0
                    ? "Qualities.Filter.FitEmpty" : "Qualities.Filter.FitHint",
                _fitLifetime is not null ? "Finding matches…" : _fitHints.Count == 0
                    ? "No clear matches yet. All available choices remain shown."
                    : "Suggestions based on your trained skills, not a best-build guarantee."), NativeTheme.Muted));
        }
        _catalogOffset = Math.Min(_catalogOffset, Math.Max(0, matches.Length - 1) / CatalogPageSize * CatalogPageSize);
        int end = Math.Min(matches.Length, _catalogOffset + CatalogPageSize);
        Label range = NativeTheme.Body(matches.Length == 0
            ? CreationFlowStrings.Get("Qualities.NoMatches", "No matching qualities")
            : CreationFlowStrings.Format("Qualities.Showing", "Showing {0}–{1} of {2}", _catalogOffset + 1, end, matches.Length),
            NativeTheme.Muted);
        range.AutomationId = "creation-qualities-catalog-range";
        _catalog.Add(range);

        // Keep navigation ahead of the bounded rows; neither review nor paging should
        // require scrolling through the entire Core catalog. Paging never edits the draft.
        HorizontalStackLayout pager = new() { Spacing = 10 };
        Button previous = NativeTheme.SecondaryButton(CreationFlowStrings.Get("Qualities.Previous", "Previous"));
        previous.AutomationId = "creation-qualities-catalog-previous";
        previous.IsEnabled = _catalogOffset > 0;
        previous.Clicked += (_, _) =>
        {
            if (!ReferenceEquals(pager.Parent, _catalog) || !IsCatalogCurrent()) return;
            _catalogOffset = Math.Max(0, _catalogOffset - CatalogPageSize);
            RenderCatalog(state, editor, checkpointOwnsLane);
        };
        pager.Add(previous);
        Button next = NativeTheme.SecondaryButton(CreationFlowStrings.Get("Qualities.Next", "Next"));
        next.AutomationId = "creation-qualities-catalog-next";
        next.IsEnabled = end < matches.Length;
        next.Clicked += (_, _) =>
        {
            if (!ReferenceEquals(pager.Parent, _catalog) || !IsCatalogCurrent()) return;
            _catalogOffset += CatalogPageSize;
            RenderCatalog(state, editor, checkpointOwnsLane);
        };
        pager.Add(next);
        _catalog.Add(pager);

        foreach (var group in matches.Skip(_catalogOffset).Take(CatalogPageSize))
        {
                var option = group.FirstOrDefault(candidate => _draft.IsSelected(candidate.OptionId))
                    ?? group.FirstOrDefault(candidate => _draft.IsAdmitted(candidate.OptionId)) ?? group[0];
                var ratings = group.Where(candidate => _draft.IsAdmitted(candidate.OptionId))
                    .OrderBy(candidate => candidate.Rating).ToArray();
                bool selected = _draft.IsSelected(option.OptionId);
                bool exact = CreationQualitiesPhoneAuthority.IsOptionConfigurable(option);
                string followUp = string.IsNullOrWhiteSpace(option.FollowUpChoiceLabel)
                    ? string.Empty
                    : CreationFlowStrings.Format(
                        "Common.DotValue",
                        " · {0}",
                        option.FollowUpChoiceLabel);
                string detail = CreationFlowStrings.Format(
                    "Qualities.OptionDetail",
                    "{0}rating {1} · Karma {2}{3}",
                    selected ? CreationFlowStrings.Get("Common.SelectedPrefix", "Selected · ") : string.Empty,
                    option.Rating.ToString(CultureInfo.InvariantCulture),
                    Signed(option.KarmaCost),
                    followUp);
                if (!exact)
                    detail += $" · {UnavailableReason(option.DisableReasonKey)}";
                string name = QualityCatalogStrings.Name(option.SourceId, option.Name);
                name = (option.Type == CharacterCreationQualityType.Positive ? "+ " : "− ") + name;
                if (_filters.Sort == 3 && _fitHints.TryGetValue(option.OptionId, out var hint))
                    detail += " · " + CreationFlowStrings.Format("Qualities.Filter.Related", "Related to {0}", hint.SkillName);
                Border? row = null;
                row = NativeTheme.NavigationRow(
                    name,
                    detail,
                    () => !ReferenceEquals(row?.Parent, _catalog) || !IsCatalogCurrent() || checkpointOwnsLane
                        ? Task.CompletedTask : Navigation.PushAsync(new CreationQualityConfigurePage(
                        Coordinator,
                        state,
                        editor,
                        option,
                        _draft,
                        original: _loadedDisplay!, ratingOptions: group)),
                    enabled: !checkpointOwnsLane,
                    automationId: $"creation-quality-option-{Token(option.OptionId)}");
                var rowGrid = (Grid)row.Content!;
                var rowAction = rowGrid.Children.OfType<Button>().Single();
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
                Button info = NativeTheme.SecondaryButton("!");
                info.AutomationId = $"creation-quality-info-{Token(option.OptionId)}";
                info.WidthRequest = 50;
                info.FontSize = 20;
                info.Padding = 0;
                info.VerticalOptions = LayoutOptions.Center;
                SemanticProperties.SetDescription(info, CreationFlowStrings.Format(
                    "Qualities.Info.Accessible", "Explain {0}", name));
                info.Clicked += async (_, _) =>
                {
                    if (!ReferenceEquals(row.Parent, _catalog) || !ReferenceEquals(_catalog.Parent, _body)
                        || _loadedDisplay is not { } original
                        || !Coordinator.IsCreationCatalogDisplayCurrent(original)) return;
                    var source = state.Authority.Options.Single(item => item.OptionId == option.OptionId);
                    await OpenInfoAsync(new CreationQualityInfoPage(Coordinator, original, source), original);
                };
                rowGrid.Add(info, 2);
                var extras = new VerticalStackLayout { Spacing = 6 };
                var explanation = NativeTheme.Body(string.Empty, NativeTheme.Muted);
                explanation.AutomationId = $"creation-quality-summary-{Token(group[0].OptionId)}";
                void Explain()
                {
                    explanation.Text = _inlineSummaries.GetValueOrDefault(option.OptionId, string.Empty);
                }
                Explain();
                extras.Add(explanation);
                foreach (var retained in group.Where(candidate => _draft.IsSelected(candidate.OptionId)
                    && !_draft.IsAdmitted(candidate.OptionId)))
                    extras.Add(NativeTheme.Body(CreationFlowStrings.Get("Common.SelectedPrefix", "Selected · ")
                        + RatingLabel(retained) + " · " + UnavailableReason(retained.DisableReasonKey), NativeTheme.Danger));
                if (ratings.Length > 1 || ratings.Length == 1 && ratings[0].OptionId != option.OptionId)
                {
                    var picker = RatingPicker(ratings, option, $"creation-quality-rating-{Token(group[0].OptionId)}");
                    picker.IsEnabled = !checkpointOwnsLane;
                    var detailLabel = rowGrid.Children.OfType<VerticalStackLayout>().Single().Children.OfType<Label>().Last();
                    picker.SelectedIndexChanged += (_, _) =>
                    {
                        if (!ReferenceEquals(row.Parent, _catalog) || !IsCatalogCurrent() || checkpointOwnsLane
                            || !picker.IsEnabled || picker.SelectedIndex < 0 || picker.SelectedIndex >= ratings.Length) return;
                        option = ratings[picker.SelectedIndex];
                        detailLabel.Text = (_draft.IsSelected(option.OptionId)
                            ? CreationFlowStrings.Get("Common.SelectedPrefix", "Selected · ") : string.Empty)
                            + RatingLabel(option) + followUp;
                        SemanticProperties.SetDescription(row, $"{name}. {detailLabel.Text}");
                        SemanticProperties.SetDescription(rowAction, $"{name}. {detailLabel.Text}");
                        Explain();
                    };
                    extras.Add(picker);
                }
                rowGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                rowGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                rowGrid.Add(extras, 0, 1);
                Grid.SetColumnSpan(extras, 3);
                _catalog.Add(row);
        }
    }

    internal static string RatingLabel(CharacterCreationQualitiesDesktopOption option)
        => CreationFlowStrings.Format("Qualities.OptionDetail", "{0}rating {1} · Karma {2}{3}",
            string.Empty, option.Rating.ToString(CultureInfo.InvariantCulture), Signed(option.KarmaCost), string.Empty);

    internal static Picker RatingPicker(IReadOnlyList<CharacterCreationQualitiesDesktopOption> ratings,
        CharacterCreationQualitiesDesktopOption selected, string automationId)
    {
        var picker = NativeTheme.WithColors(new Picker
        {
            AutomationId = automationId,
            Title = CreationFlowStrings.Get("Common.Rating", "Rating"),
            ItemsSource = ratings.Select(RatingLabel).ToArray(),
            SelectedIndex = ratings.ToList().FindIndex(option => option.OptionId == selected.OptionId),
            TextColor = NativeTheme.Text, BackgroundColor = NativeTheme.Surface
        }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        SemanticProperties.SetDescription(picker, CreationFlowStrings.Get("Common.Rating", "Rating"));
        return picker;
    }

    private void ApplyFilter(string? value)
    {
        if (!IsCatalogCurrent() || _loaded?.Value is not { } state || _editor is not { } editor) return;
        _filter = value?.Trim() ?? string.Empty;
        _catalogOffset = 0;
        RenderCatalog(state, editor, _checkpointOwnsLane);
    }

    private bool IsCatalogCurrent() => ReferenceEquals(_catalog.Parent, _body)
        && IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())
        && _loadedDisplay is { } original && Coordinator.IsCreationCatalogDisplayCurrent(original);

    private void AddReview(
        CharacterCreationQualitiesState state,
        bool checkpointOwnsLane)
    {
        if (state.IsAugmentationContextLocked)
        {
            AddLockedContinue();
            return;
        }
        Button review = NativeTheme.PrimaryButton(
            CreationFlowStrings.Format(
                "Qualities.ReviewSelected",
                "Review {0} selected qualities",
                _draft.SelectedOptionIds.Count.ToString(CultureInfo.InvariantCulture)));
        review.AutomationId = "creation-qualities-open-review";
        review.IsEnabled = !checkpointOwnsLane && _canReview;
        async Task OpenCurrentReviewAsync()
        {
            if (!ReferenceEquals(review.Parent, _actions) || !IsCatalogCurrent()
                || checkpointOwnsLane || !_canReview) return;
            await RunAsync(() => OpenReviewAsync(state));
        }
        review.Clicked += async (_, _) => await OpenCurrentReviewAsync();
        SetReviewNavigationNext(review, OpenCurrentReviewAsync);
        _actions.Add(review);
        _actions.IsVisible = true;
        Label finalization = NativeTheme.Body(
            CreationFlowStrings.Get(
                "Qualities.FinalizationBoundary",
                "Confirm your choices to save them. Their effects are applied when you finish creating your runner."),
            NativeTheme.Muted);
        finalization.AutomationId = "creation-qualities-finalization-boundary";
        _body.Add(finalization);
    }

    private async Task OpenReviewAsync(CharacterCreationQualitiesState state)
    {
        if (_loadedDisplay is not { } original || !Coordinator.IsCreationCatalogDisplayCurrent(original))
            return;
        CharacterCreationFoundationResult<CharacterCreationQualitiesPreview> result =
            await Task.Run(() => Coordinator.ReadCreationAuthority(original,
                () => Coordinator.PreviewCreationQualities(state.Binding, _draft.SelectedOptionIds, original), CancellationToken.None));
        if (!Coordinator.IsCreationCatalogDisplayCurrent(original)) return;
        if (!_draft.TryAdopt(state, Coordinator.State, result, _draft.SelectedOptionIds)
            || result.Value is not { } preview
            || !CreationQualitiesPhoneAuthority.CanConfirmPreview(
                state,
                Coordinator.State,
                preview,
                _draft.SelectedOptionIds))
        {
            _localBlockers = result.Blockers;
            _canReview = false;
            Refresh();
            return;
        }

        CharacterCreationQualitiesCheckpoint candidate =
            CharacterCreationQualitiesCheckpoint.CreateReviewed(
                preview,
                _draft.SelectedOptionIds,
                Guid.NewGuid());
        if (!_store.TryCreate(candidate, out CharacterCreationQualitiesCheckpoint stored, out string blocker))
        {
            await DisplayAlertAsync(
                CreationFlowStrings.Get("Common.ReviewNotCheckpointed", "Review not checkpointed"),
                blocker,
                CreationFlowStrings.Get("Common.OK", "OK"));
            Refresh();
            return;
        }
        await Navigation.PushAsync(new CreationQualitiesReviewPage(Coordinator, stored, _store, original));
    }

    private async Task ResumeReviewAsync(
        CharacterCreationQualitiesState state,
        CharacterCreationQualitiesCheckpoint checkpoint)
    {
        if (_loadedDisplay is not { } original || !Coordinator.IsCreationCatalogDisplayCurrent(original))
            return;
        CharacterCreationFoundationResult<CharacterCreationQualitiesPreview> result =
            await Task.Run(() => Coordinator.ReadCreationAuthority(original, () => Coordinator.PreviewCreationQualities(
                checkpoint.Preview.Binding,
                checkpoint.SelectedOptionIds, original), CancellationToken.None));
        if (!Coordinator.IsCreationCatalogDisplayCurrent(original)) return;
        if (!checkpoint.OwnsExactReview(state, Coordinator.State)
            || !CreationQualitiesPhoneAuthority.CanDisplayPreview(
                state,
                Coordinator.State,
                result,
                checkpoint.SelectedOptionIds)
            || result.Value is not { } refreshed
            || !CreationQualitiesPhoneAuthority.CanonicallyEquals(
                checkpoint.Preview,
                refreshed))
        {
            await DisplayAlertAsync(
                CreationFlowStrings.Get("Common.ReviewCannotResume", "Review cannot resume"),
                CreationFlowStrings.Get(
                    "Qualities.ReviewChanged",
                    "The Core preview, source authority or workspace revision changed."),
                CreationFlowStrings.Get("Common.OK", "OK"));
            return;
        }
        await Navigation.PushAsync(new CreationQualitiesReviewPage(Coordinator, checkpoint, _store, original));
    }

    private async Task AbandonReviewedAsync(CharacterCreationQualitiesCheckpoint checkpoint)
    {
        bool confirmed = await DisplayAlertAsync(
            CreationFlowStrings.Get("Qualities.Abandon.Title", "Abandon reviewed qualities?"),
            CreationFlowStrings.Get(
                "Qualities.Abandon.Message",
                "This removes only the durable phone review. It does not change the Creation draft or character."),
            CreationFlowStrings.Get("Common.Abandon", "Abandon"),
            CreationFlowStrings.Get("Common.Keep", "Keep"));
        if (!confirmed)
            return;
        if (!_store.TryDeleteReviewed(
                CharacterCreationQualitiesCheckpointCas.From(checkpoint),
                out string blocker))
        {
            await DisplayAlertAsync(
                CreationFlowStrings.Get("Common.CheckpointNotRemoved", "Checkpoint not removed"),
                blocker,
                CreationFlowStrings.Get("Common.OK", "OK"));
        }
        Refresh();
    }

    private async Task ResolveApplyingAsync(
        CharacterCreationQualitiesCheckpoint checkpoint)
    {
        if (_loadedDisplay is not { } original || !Coordinator.IsCreationCatalogDisplayCurrent(original)) return;
        CreationQualitiesPhoneConfirmResult result =
            await Coordinator.ConfirmCreationQualitiesAsync(checkpoint, display: original);
        if (result.MutationOutcomeKnown
            && string.Equals(result.Outcome, CreationQualitiesPhoneOutcomes.Applied, StringComparison.Ordinal)
            && result.Receipt is { } receipt)
        {
            if (_store.TryRecordApplied(
                    CharacterCreationQualitiesCheckpointCas.From(checkpoint),
                    receipt,
                    out CharacterCreationQualitiesCheckpoint applied,
                    out string appliedBlocker))
            {
                await Navigation.PushAsync(new CreationQualitiesReceiptPage(
                    Coordinator,
                    applied,
                    receipt,
                    _store));
                return;
            }
            await DisplayAlertAsync(
                CreationFlowStrings.Get("Common.ReceiptLocked", "Receipt remains locked"),
                appliedBlocker,
                CreationFlowStrings.Get("Common.OK", "OK"));
            Refresh();
            return;
        }
        if (result.MutationOutcomeKnown
            && string.Equals(
                result.Outcome,
                CreationQualitiesPhoneOutcomes.RejectedBeforeMutation,
                StringComparison.Ordinal))
        {
            if (_store.TryReturnToReviewed(
                    CharacterCreationQualitiesCheckpointCas.From(checkpoint),
                    out _,
                    out string returnBlocker))
            {
                await DisplayAlertAsync(
                    CreationFlowStrings.Get("Common.CommitNotSaved", "Commit was not saved"),
                    result.Blockers.Count == 0
                        ? CreationFlowStrings.Get(
                            "Qualities.NoMutation",
                            "Fresh authority proved that no mutation occurred; the reviewed draft can be resumed.")
                        : string.Join("\n", result.Blockers),
                    CreationFlowStrings.Get("Common.OK", "OK"));
            }
            else
            {
                await DisplayAlertAsync(
                    CreationFlowStrings.Get("Common.RecoveryLocked", "Recovery remains locked"),
                    returnBlocker,
                    CreationFlowStrings.Get("Common.OK", "OK"));
            }
            Refresh();
            return;
        }
        await DisplayAlertAsync(
            CreationFlowStrings.Get("Common.CommitLocked", "Commit remains locked"),
            string.Join("\n", result.Blockers),
            CreationFlowStrings.Get("Common.OK", "OK"));
        Refresh();
    }

    private void AddBlockers(IEnumerable<string> blockers)
    {
        string[] normalized = blockers
            .Where(static blocker => !string.IsNullOrWhiteSpace(blocker))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static blocker => blocker, StringComparer.Ordinal)
            .ToArray();
        if (normalized.Length == 0)
            return;
        VerticalStackLayout card = new() { Spacing = 5 };
        card.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get("Common.CoreBlockers", "Core blockers")));
        foreach (string blocker in normalized)
            card.Add(NativeTheme.Body(blocker == CharacterCreationDraftEditBlockers.AugmentationContextLocked
                ? CreationFlowStrings.AugmentationContextLockMessage : $"• {blocker}", NativeTheme.Danger));
        _body.Add(NativeTheme.Card(card));
    }

    private void AddLockedContinue()
    {
        var next = NativeTheme.PrimaryButton(CreationFlowStrings.Get("Qualities.Review.ContinueNext", "Continue"));
        next.AutomationId = "creation-qualities-locked-continue";
        async Task ContinueAsync() => await RunAsync(async () =>
        {
            long appearance = CaptureAppearanceGeneration();
            var display = Coordinator.State;
            var page = await Coordinator.PrepareCreationAfterLockedQualitiesPageAsync(display, CancellationToken.None);
            if (page is not null && IsCurrentAppearanceGeneration(appearance)
                && Coordinator.IsCreationCatalogDisplayCurrent(display)
                && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PushAsync(page, animated: false);
        });
        next.Clicked += async (_, _) => await ContinueAsync();
        SetReviewNavigationNext(next, ContinueAsync);
        _actions.Add(next);
        _actions.IsVisible = true;
    }

    private void AddDigest(string automationId, string digest)
    {
        Label label = NativeTheme.Body(digest, NativeTheme.Muted);
        label.AutomationId = automationId;
        label.LineBreakMode = LineBreakMode.CharacterWrap;
        _technicalDetails.Add(label);
    }

    private void AddTechnicalDetailsDisclosure()
    {
        if (!NativeTheme.TechnicalDetailsEnabled) return;
        Button toggle = NativeTheme.SecondaryButton(CreationFlowStrings.Get(
            "Qualities.ShowDetails", "Show technical details"));
        toggle.AutomationId = "creation-qualities-technical-details-toggle";
        toggle.Clicked += (_, _) =>
        {
            // A queued click from a replaced page must not toggle its successor.
            if (!ReferenceEquals(toggle.Parent, _body))
                return;
            _technicalDetails.IsVisible = !_technicalDetails.IsVisible;
            toggle.Text = _technicalDetails.IsVisible
                ? CreationFlowStrings.Get("Qualities.HideDetails", "Hide technical details")
                : CreationFlowStrings.Get("Qualities.ShowDetails", "Show technical details");
        };
        _body.Add(toggle);
        _body.Add(_technicalDetails);
    }

    internal static string UnavailableReason(string? reason)
        => reason == "creation-qualities-source-disabled"
            ? CreationFlowStrings.Get("Qualities.SourceDisabled", "The required source is not enabled for this runner.")
            : CreationFlowStrings.Get("Qualities.Unavailable", "This quality is currently unavailable for this runner.");

    internal static string Signed(int value)
        => value > 0
            ? $"+{value.ToString(CultureInfo.InvariantCulture)}"
            : value.ToString(CultureInfo.InvariantCulture);

    internal static string Token(string value)
        => new(value.Trim().ToLowerInvariant()
            .Select(static character => char.IsLetterOrDigit(character) ? character : '-')
            .ToArray());
}

/// <summary>Read-only source-backed help; never a selection or a rules calculation.</summary>
public sealed class CreationQualityInfoPage : NativePageBase
{
    private readonly CharacterOverviewState _original;
    private readonly string _name;
    private readonly string _detail;
    private readonly string? _followUp;
    private readonly string? _sourceXml;
    private readonly int _rating;
    private readonly VerticalStackLayout _body = new() { Padding = 20, Spacing = 14 };

    internal CreationQualityInfoPage(RunnerSessionCoordinator coordinator, CharacterOverviewState original,
        CharacterCreationQualityCatalogOption option) : this(coordinator, original, QualityCatalogStrings.Name(option.SourceId, option.Name),
            CreationFlowStrings.Format("Qualities.Info.Cost", "Rating {0} · Karma {1}",
                option.Rating, CreationQualitiesPage.Signed(option.KarmaCost)), option.FollowUpChoiceLabel, option.SourceNodeXml, option.Rating)
    {
    }

    internal CreationQualityInfoPage(RunnerSessionCoordinator coordinator, CharacterOverviewState original,
        CharacterCreationGrantedQuality grant, string? sourceXml) : this(coordinator, original, QualityCatalogStrings.Name(grant.SourceId, grant.Name),
            CreationFlowStrings.Format("Qualities.GrantedDetail", "{0} · rating {1} · Karma {2}",
                grant.Origin, grant.Rating, CreationQualitiesPage.Signed(grant.KarmaCost)), null, sourceXml, grant.Rating)
    {
    }

    private CreationQualityInfoPage(RunnerSessionCoordinator coordinator, CharacterOverviewState original,
        string name, string detail, string? followUp, string? sourceXml, int rating) : base(coordinator)
    {
        _original = original;
        _name = name;
        _detail = detail;
        _followUp = followUp;
        _sourceXml = sourceXml;
        _rating = rating;
        Title = name;
        AutomationId = "creation-quality-info-page";
        Content = new ScrollView { Content = _body };
        Refresh();
    }

    protected override void Refresh()
    {
        _body.Clear();
        if (!Coordinator.IsCreationCatalogDisplayCurrent(_original))
        {
            _body.Add(NativeTheme.Body(CreationFlowStrings.Get("Qualities.Info.Stale",
                "Reopen Qualities for the current runner.")));
            return;
        }
        _body.Add(NativeTheme.Title(_name));
        _body.Add(NativeTheme.Body(_detail));
        if (!string.IsNullOrWhiteSpace(_followUp))
            _body.Add(NativeTheme.Body(_followUp));
        if (_sourceXml is not null)
            AddEffects(_body, CreationQualityInfo.Effects(_sourceXml, _rating), _rating,
                "creation-quality-info", () => Coordinator.IsCreationCatalogDisplayCurrent(_original));
        else
            _body.Add(NativeTheme.Body(CreationFlowStrings.Get("Qualities.Info.MissingSource",
                "The description for this granted quality is not available yet.")));
        Button back = NativeTheme.ReadingButton(CreationFlowStrings.Get("Qualities.Configure.Back", "Back to qualities"));
        back.AutomationId = "creation-quality-info-back";
        back.Clicked += async (_, _) => await Navigation.PopAsync();
        _body.Add(back);
    }

    internal static void AddEffects(VerticalStackLayout body, IReadOnlyList<string> effects,
        int rating, string automationPrefix, Func<bool> isCurrent)
    {
        // Keep the concise explanation (or first known effect) and every
        // completeness/level warning visible. Only the supporting values fold.
        var notices = new HashSet<string>(StringComparer.Ordinal)
        {
            CreationFlowStrings.Get("Qualities.Info.Manual", "A description of this quality is not available yet."),
            CreationFlowStrings.Get("Qualities.Info.Additional", "Some additional effects are not yet described here."),
            CreationFlowStrings.Get("Qualities.Info.ChangedDefinition",
                "This quality uses a different definition. Its full explanation is not available yet; any effects below come from this version."),
            CreationFlowStrings.Format("Qualities.Info.BaseEffects",
                "Selected level: {0}. The values below are base effects, not the combined total for this level. One-time effects are marked separately.", rating)
        };
        var details = new VerticalStackLayout
        {
            AutomationId = automationPrefix + "-effects", Spacing = 10, IsVisible = false
        };
        for (int i = 0; i < effects.Count; i++)
        {
            var label = NativeTheme.Body(effects[i]);
            if (i == 0 || notices.Contains(effects[i])) body.Add(label);
            else details.Add(label);
        }
        if (details.Count == 0) return;
        Button toggle = NativeTheme.ReadingButton(CreationFlowStrings.Get("Qualities.Info.ShowEffects", "Show effect details"));
        toggle.AutomationId = automationPrefix + "-effects-toggle";
        toggle.Clicked += (_, _) =>
        {
            if (!ReferenceEquals(toggle.Parent, body) || !isCurrent()) return;
            details.IsVisible = !details.IsVisible;
            toggle.Text = details.IsVisible
                ? CreationFlowStrings.Get("Qualities.Info.HideEffects", "Hide effect details")
                : CreationFlowStrings.Get("Qualities.Info.ShowEffects", "Show effect details");
        };
        body.Add(toggle);
        body.Add(details);
    }
}

internal static class CreationQualityInfo
{
    // Resolve only within this accepted authority by source identity, never by
    // a display name or an ambient catalog. Conflicting source bytes are not help.
    internal static string? SourceForGrant(CharacterCreationGrantedQuality grant,
        IReadOnlyList<CharacterCreationQualityCatalogOption> options)
    {
        var sources = options.Where(option => option.SourceId == grant.SourceId)
            .Select(option => option.SourceNodeXml).Distinct(StringComparer.Ordinal).Take(2).ToArray();
        return sources.Length == 1 ? sources[0] : null;
    }

    private static XElement Read(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
        { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true, MaxCharactersInDocument = 262144 });
        return XElement.Load(reader);
    }

    public static IReadOnlyList<string> Effects(string xml, int rating = 1)
    {
        var source = Read(xml);
        var result = new List<string>();
        // An ID survives custom-data amendments. Prose written for the original
        // definition must not contradict changed effects, costs or prerequisites.
        // Parse normalization ignores indentation, not changes to rule content.
        // This binds display copy only; Core still owns all selection admission.
        string summary = Guid.TryParse(source.Element("id")?.Value, out var id)
            ? CreationFlowStrings.Get("Qualities.Summary." + id.ToString("D"), string.Empty) : string.Empty;
        if (summary.Length > 0)
        {
            string expected = CreationFlowStrings.Get("Qualities.SummarySource." + id.ToString("D"),
                string.Empty, CultureInfo.InvariantCulture);
            string actual = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting))));
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                summary = string.Empty;
                result.Add(CreationFlowStrings.Get("Qualities.Info.ChangedDefinition",
                    "This quality uses a different definition. Its full explanation is not available yet; any effects below come from this version."));
            }
        }
        if (!string.IsNullOrWhiteSpace(summary)) result.Add(summary);
        int baseEffectIndex = result.Count;
        bool hasBaseEffects = false;
        bool hasReputationEffect = false;
        bool hasPrimaryEffect = false;
        bool incomplete = false;
        foreach (var scope in source.Elements().Where(node => node.Name.LocalName is "bonus" or "firstlevelbonus" or "naturalweapons"))
        {
            // A first-level modifier is applied once, not once per purchased level.
            // Wrapper conditions that we cannot explain must not disappear.
            incomplete |= scope.HasAttributes;
            foreach (var effect in scope.Elements())
            {
                string? description = scope.Name.LocalName == "naturalweapons" && effect.Name.LocalName != "naturalweapon"
                    ? null : effect.Name.LocalName switch
                {
                    "ambidextrous" => CreationFlowStrings.Get("Qualities.Info.Ambidextrous", "Use either hand without the off-hand penalty."),
                    "skillattribute" => Fields(effect, "Attribute-based tests"),
                    "skill" or "specificskill" => Fields(effect, "Skill"),
                    "skillcategory" => Fields(effect, "Skill category"),
                    "skillgroup" => Fields(effect, "Skill group"),
                    "specificattribute" => Fields(effect, "Attribute changes"),
                    "enableattribute" => Fields(effect, "Enables attribute"),
                    "enabletab" => Fields(effect, "Enables capabilities"),
                    "unlockskills" => Scalar(effect, "Unlocks skills"),
                    "conditionmonitor" => Fields(effect, "Condition monitor"),
                    "selectskill" => effect.Elements().Any(field => field.Name.LocalName == "disablespecializationeffects"
                        || ((field.Name.LocalName is "val" or "max") && !string.IsNullOrWhiteSpace(field.Value)))
                        ? Fields(effect, "Chosen skill") : null,
                    "selectattributes" => string.Join("\n", effect.Elements("selectattribute")
                        .Select(attribute => Fields(attribute, "Chosen attributes"))),
                    "limitmodifier" => Fields(effect, "Limit"),
                    "spelldicepool" => Fields(effect, "Spell tests"),
                    "damageresistance" => Scalar(effect, "Damage resistance"),
                    "physicalcmrecovery" => Scalar(effect, "Physical healing"),
                    "stuncmrecovery" => Scalar(effect, "Stun recovery"),
                    "nativelanguagelimit" => Scalar(effect, "Additional native languages"),
                    "notoriety" => Scalar(effect, "Notoriety"),
                    "publicawareness" => Scalar(effect, "Public awareness"),
                    "surprise" => Scalar(effect, "Surprise tests"),
                    "dodge" => Scalar(effect, "Defense tests"),
                    "reach" => Scalar(effect, "Reach"),
                    "fatigueresist" => Scalar(effect, "Fatigue resistance"),
                    "toxiningestionresist" => Scalar(effect, "Ingested toxin resistance"),
                    "toxininjectionresist" => Scalar(effect, "Injected toxin resistance"),
                    "pathogencontactresist" => Scalar(effect, "Contact pathogen resistance"),
                    "pathogeninhalationresist" => Scalar(effect, "Inhaled pathogen resistance"),
                    "pathogeningestionresist" => Scalar(effect, "Ingested pathogen resistance"),
                    "pathogeninjectionresist" => Scalar(effect, "Injected pathogen resistance"),
                    "initiative" => Scalar(effect, "Initiative"),
                    "initiativedice" or "initiativepass" => Scalar(effect, "Initiative dice"),
                    "armor" => Scalar(effect, "Armor"),
                    "physicalcm" => Scalar(effect, "Physical condition monitor"),
                    "stuncm" => Scalar(effect, "Stun condition monitor"),
                    "painresistance" => Scalar(effect, "Wound penalty resistance"),
                    "composure" => Scalar(effect, "Composure"),
                    "judgeintentions" => Scalar(effect, "Judge Intentions"),
                    "memory" => Scalar(effect, "Memory"),
                    "drainresist" => Scalar(effect, "Drain resistance"),
                    "fadingresist" => Scalar(effect, "Fading resistance"),
                    "spellresistance" => Scalar(effect, "Spell resistance"),
                    "toxincontactresist" => Scalar(effect, "Contact toxin resistance"),
                    "toxininhalationresist" => Scalar(effect, "Inhaled toxin resistance"),
                    "diseaseresist" => Scalar(effect, "Disease resistance"),
                    "sociallimit" => Scalar(effect, "Social limit"),
                    "mentallimit" => Scalar(effect, "Mental limit"),
                    "physicallimit" => Scalar(effect, "Physical limit"),
                    // A prompt is not itself a modifier. Authored copy explains
                    // the choice; the accepted option retains its follow-up label.
                    "selecttext" when summary.Length > 0 => string.Empty,
                    _ => AdditionalEffect(effect)
                };
                if (description is null)
                    incomplete = true;
                else
                {
                    // Unknown nested fields must not silently turn a partial
                    // modifier into an apparently complete explanation, including
                    // when its known text duplicates an earlier effect.
                    incomplete |= HasUndescribedDetail(effect);
                    hasBaseEffects |= scope.Name.LocalName == "bonus" && !string.IsNullOrWhiteSpace(description);
                    if (!string.IsNullOrWhiteSpace(description))
                    {
                        bool reputation = effect.Name.LocalName is "notoriety" or "publicawareness" or "astralreputation";
                        hasReputationEffect |= reputation;
                        hasPrimaryEffect |= !reputation;
                    }
                    if (!string.IsNullOrWhiteSpace(description) && scope.Name.LocalName == "firstlevelbonus")
                        description = $"{Label("Once, at the first level only")}: {description}";
                    bool repeatedGrant = effect.Name.LocalName is "addspirit" or "addsprite" or "addcontact" or "addgear" or "critterpowers" or "addqualities" or "naturalweapon";
                    if (!string.IsNullOrWhiteSpace(description) && (repeatedGrant || !result.Contains(description, StringComparer.Ordinal)))
                        result.Add(description);
                }
            }
        }
        // A first-level side effect by itself is not the quality's full rules
        // (for example Gremlins' Notoriety does not explain its glitch rules).
        incomplete |= summary.Length == 0 && source.Element("firstlevelbonus") is not null
            && !(source.Element("bonus")?.HasElements ?? false);
        // Bad Luck, for example, encodes its Notoriety but not its main rule.
        // Preserve that side effect without presenting it as complete help.
        incomplete |= summary.Length == 0 && hasReputationEffect && !hasPrimaryEffect;
        foreach (var weapon in source.Elements("addweapon"))
        {
            // This reference names a separate catalog entry. Do not resolve it
            // from an ambient weapons file or invent its damage profile.
            incomplete = true;
            if (!weapon.HasElements && !string.IsNullOrWhiteSpace(weapon.Value) && !Guid.TryParse(weapon.Value, out _))
                result.Add(Scalar(weapon, "Granted weapon; attack details not yet available"));
        }
        // The accepted option/grant supplies its level. Source modifiers are
        // not an evaluated total; never multiply them or replace Rating in an
        // expression here. Keep the original explanation first and distinguish
        // the base values from the selected level beside the actual effects.
        if (rating > 1 && hasBaseEffects)
            result.Insert(baseEffectIndex, CreationFlowStrings.Format("Qualities.Info.BaseEffects",
                "Selected level: {0}. The values below are base effects, not the combined total for this level. One-time effects are marked separately.", rating));
        if (result.Count == 0)
            result.Add(CreationFlowStrings.Get("Qualities.Info.Manual", "A description of this quality is not available yet."));
        else if (incomplete)
            result.Add(CreationFlowStrings.Get("Qualities.Info.Additional", "Some additional effects are not yet described here."));
        return result;
    }

    private static string Label(string value) => CreationFlowStrings.Get("Qualities.Effect." + value, value);

    private static string Scalar(XElement effect, string label, bool hundredths = false)
        => effect.HasElements ? Fields(effect, label)
            : string.Join(" · ", new[] { string.IsNullOrWhiteSpace(effect.Value)
                ? Label(label) : $"{Label(label)}: {(hundredths ? DisplayHundredths(effect.Value) : DisplayValue(effect.Value))}" }.Concat(Attributes(effect)));

    // Formatting source units is not evaluating an improvement. Keep symbolic
    // expressions symbolic; in particular never substitute the current rating.
    private static string DisplayHundredths(string value)
        => decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            CultureInfo.InvariantCulture, out var number)
            ? (number / 100m).ToString("0.############################", CultureInfo.CurrentUICulture)
            : Guid.TryParse(value, out _) ? string.Empty : $"({DisplayValue(value)}) / 100";

    private static string? ReplacementMovement(XElement effect)
    {
        string speed = (effect.Element("speed")?.Value ?? "walk").ToLowerInvariant();
        string? label = speed switch
        {
            "walk" => "Replacement walking multiplier", "run" => "Replacement running multiplier",
            "sprint" => "Replacement sprint distance", _ => null
        };
        if (label is null) return null;
        string text = Fields(effect, label, speed == "sprint" ? "Meters per hit" : "Multiplier", speed == "sprint");
        return string.IsNullOrWhiteSpace(effect.Element("category")?.Value)
            ? $"{text} · {Label("All movement types")}" : text;
    }

    // These are display mappings of the accepted source XML, not another rules
    // evaluator. In particular percentages remain percentages, not dice bonuses.
    private static string? AdditionalEffect(XElement effect) => effect.Name.LocalName switch
    {
        "coldarmor" => Scalar(effect, "Cold resistance armor"),
        "firearmor" => Scalar(effect, "Fire resistance armor"),
        "defensetest" => Scalar(effect, "Defense tests"),
        "astralreputation" => Scalar(effect, "Astral reputation"),
        "judgeintentionsdefense" => Scalar(effect, "Resisting Judge Intentions"),
        "judgeintentionsoffense" => Scalar(effect, "Reading another person's intentions"),
        "detectionspellresist" => Scalar(effect, "Detection spell resistance"),
        "decreaseintresist" => Scalar(effect, "Decrease Intuition resistance"),
        "decreaselogresist" => Scalar(effect, "Decrease Logic resistance"),
        "manaillusionresist" => Scalar(effect, "Mana illusion resistance"),
        "physicalillusionresist" => Scalar(effect, "Physical illusion resistance"),
        "mentalmanipulationresist" => Scalar(effect, "Mental manipulation resistance"),
        "physiologicaladdictionfirsttime" => Scalar(effect, "Resisting a new physical addiction"),
        "physiologicaladdictionalreadyaddicted" => Scalar(effect, "Resisting an existing physical addiction"),
        "psychologicaladdictionfirsttime" => Scalar(effect, "Resisting a new psychological addiction"),
        "psychologicaladdictionalreadyaddicted" => Scalar(effect, "Resisting an existing psychological addiction"),
        "drainvalue" => Scalar(effect, "Drain value change"),
        "fadingvalue" => Scalar(effect, "Fading value change"),
        "adeptpowerpoints" => Scalar(effect, "Adept Power Points"),
        "unarmeddv" => Scalar(effect, "Unarmed damage change"),
        "unarmeddvphysical" => Scalar(effect, "Unarmed attacks deal Physical damage"),
        "addesstophysicalcmrecovery" => Scalar(effect, "Add Essence to Physical healing tests"),
        "addesstostuncmrecovery" => Scalar(effect, "Add Essence to Stun recovery tests"),
        "disablebioware" => Scalar(effect, "Cannot use bioware"),
        "disablebiowaregrade" => Scalar(effect, "Unavailable bioware grade"),
        "disablecyberwaregrade" => Scalar(effect, "Unavailable cyberware grade"),
        "cyberwareessmultiplier" or "cyberwaretotalessmultiplier" => Scalar(effect, "Cyberware Essence cost (% of normal)"),
        "biowareessmultiplier" => Scalar(effect, "Bioware Essence cost (% of normal)"),
        "lifestylecost" => Scalar(effect, "Lifestyle cost change (%)"),
        "availability" => Scalar(effect, "Availability change"),
        "essencemax" => Scalar(effect, "Maximum Essence change"),
        "essencepenalty" => Scalar(effect, "Essence change"),
        "essencepenaltyt100" => Scalar(effect, "Essence change", hundredths: true),
        "essencepenaltymagonlyt100" => Scalar(effect, "Essence adjustment for Magic loss only", hundredths: true),
        "specialattburnmultiplier" => Scalar(effect, "Essence-related special-attribute loss (% of normal)"),
        "streetcredmultiplier" => Scalar(effect, "Extra earned Karma needed per Street Cred"),
        "walkmultiplier" => Fields(effect, "Walking multiplier change"),
        "runmultiplier" => Fields(effect, "Running multiplier change"),
        "sprintbonus" => Fields(effect, "Sprint distance change", "Meters per hit", hundredths: true),
        "movementreplace" => ReplacementMovement(effect),
        "skilldisable" => Scalar(effect, "Unavailable skill"),
        "skillgroupdisable" => Scalar(effect, "Unavailable skill group"),
        "skillgroupdisablechoice" => Scalar(effect, "Unavailable chosen skill group"),
        "skillgroupcategorydisable" => Scalar(effect, "Unavailable skill-group category"),
        "blockskillcategorydefaulting" => Scalar(effect, "Cannot default in this skill category"),
        "skillcategorykarmacost" => Fields(effect, "Skill-category Karma cost change"),
        "activeskillkarmacost" => Fields(effect, "Active-skill Karma cost change"),
        "knowledgeskillkarmacost" => Fields(effect, "Knowledge-skill Karma cost change"),
        "knowledgeskillkarmacostmin" => Fields(effect, "Minimum Knowledge-skill Karma cost"),
        "skillcategorykarmacostmultiplier" => Fields(effect, "Skill-category Karma cost", "Percent of normal cost"),
        "skillcategorypointcostmultiplier" => Fields(effect, "Skill-category creation-point cost", "Percent of normal cost"),
        "skillcategoryspecializationkarmacostmultiplier" => Fields(effect, "Specialization Karma cost", "Percent of normal cost"),
        "skillgroupcategorykarmacostmultiplier" => Fields(effect, "Skill-group-category Karma cost", "Percent of normal cost"),
        "knowledgeskillpoints" => Fields(effect, "Knowledge skill points"),
        "newspellkarmacost" => Scalar(effect, "New spell Karma cost change"),
        "contactkarma" => Scalar(effect, "Contact Karma cost change"),
        "contactkarmaminimum" => Scalar(effect, "Minimum contact Karma cost change"),
        "nuyenamt" => Scalar(effect, "Starting nuyen change"),
        "nuyenmaxbp" => Scalar(effect, "Karma-to-nuyen purchase limit change"),
        "restrictedgear" => Fields(effect, "Restricted gear allowance"),
        "specialmodificationlimit" => Scalar(effect, "Special modification allowance"),
        "spellcategorydamage" => Fields(effect, "Spell damage change"),
        "spellcategorydrain" => Fields(effect, "Spell Drain change"),
        "spelldescriptordamage" => Fields(effect, "Spell damage change"),
        "spelldescriptordrain" => Fields(effect, "Spell Drain change"),
        "focusbindingkarmacost" => Fields(effect, "Focus-binding Karma cost change"),
        "swapskillattribute" or "swapskillspecattribute" => Fields(effect, "Use a different test attribute"),
        "livingpersona" => Fields(effect, "Living persona attribute changes"),
        "addlimb" => Fields(effect, "Additional limbs"),
        "replaceattributes" => string.Join("\n", effect.Elements("replaceattribute")
            .Select(attribute => Fields(attribute, "Replacement attribute limits"))),
        "addqualities" => string.Join("\n", effect.Elements("addquality").Select(quality => Scalar(quality, "Grants quality"))),
        "addmetamagic" => Scalar(effect, "Grants metamagic"),
        "addecho" => Scalar(effect, "Grants echo"),
        "addspell" => Scalar(effect, "Grants spell"),
        "critterpowers" => PowerReferences(effect, optional: false),
        "optionalpowers" => PowerReferences(effect, optional: true),
        "limitcritterpowercategory" => Scalar(effect, "Power choices restricted to category"),
        "addgear" => Equipment(effect),
        "addskillspecializationoption" => SpecializationOptions(effect),
        "selectexpertise" => Scalar(effect, "Choose a free expertise specialization"),
        "addcontact" => ContactEffect(effect, existing: false),
        "selectcontact" => ContactEffect(effect, existing: true),
        "weaponskillaccuracy" => WeaponEffect(effect, "Weapon Accuracy change, not bonus dice"),
        "weaponcategorydv" => WeaponEffect(effect, "Weapon damage change, not bonus dice"),
        "limitspellcategory" => Scalar(effect, string.IsNullOrWhiteSpace(effect.Value)
            ? "Spell choices restricted to one chosen category" : "Spell choices restricted to category"),
        "allowspellcategory" => Scalar(effect, string.IsNullOrWhiteSpace(effect.Value)
            ? "Choose an additionally permitted spell category" : "Additionally permitted spell category"),
        "blockspelldescriptor" => Scalar(effect, string.IsNullOrWhiteSpace(effect.Value)
            ? "Choose an excluded spell trait" : "Excluded spell trait"),
        "limitspiritcategory" => SpiritChoices(effect, restricted: true),
        "addspirit" => SpiritChoices(effect, restricted: false),
        "allowspellrange" => Scalar(effect, "Permitted spell range"),
        "freespells" => Scalar(effect, "Free-spell allowance"),
        "addware" => Fields(effect, "Grants augmentation"),
        "naturalweapon" => NaturalWeapon(effect),
        "attributemaxclamp" when !effect.HasElements && effect.Value.Trim() is "BOD" or "AGI" or "REA" or "STR" or "CHA" or "INT" or "LOG" or "WIL"
            => Scalar(effect, "Augmentations cannot raise this attribute above its natural maximum"),
        "dealerconnection" => DealerChoices(effect),
        "trustfund" => TrustFundLifestyle(effect),
        "cyberseeker" when !effect.HasElements => effect.Value.Trim() switch
        {
            "WIL" or "AGI" or "STR" => Scalar(effect, "Cyberlimb attribute bonus: +1 per eligible pair, at most +2"),
            "BOX" => Annotated(effect, Label("Physical condition monitor: lose 3 boxes per eligible cyberlimb pair, at most 6")),
            _ => null
        },
        "overclocker" when !effect.HasElements && string.IsNullOrWhiteSpace(effect.Value)
            => Annotated(effect, Label("Add 1 to one chosen overclocked Matrix attribute")),
        // Entries whose rules are not encoded (including enum-like flags such
        // as fame) need authored copy. Never turn their raw value into a
        // made-up benefit, or a selection prompt into a rule explanation.
        _ => null
    };

    private static string? TrustFundLifestyle(XElement effect)
    {
        // Source levels identify eligible lifestyles, not monthly nuyen or a
        // dice modifier. Income/other manual conditions are not encoded here.
        if (effect.HasElements) return null;
        string? lifestyle = effect.Value.Trim() switch
        { "1" or "4" => "Medium", "2" => "Low", "3" => "High", _ => null };
        return lifestyle is null ? null : Annotated(effect, $"{Label("Lifestyle eligible for trust-fund support")}: {DisplayValue(lifestyle)}");
    }

    private static string? DealerChoices(XElement effect)
    {
        var categories = effect.Elements("category").ToArray();
        if (categories.Length == 0 || categories.Any(category => category.HasElements
            || category.Value is not ("Drones" or "Groundcraft" or "Watercraft" or "Aircraft"))) return null;
        // Each listed category is an alternative, not a simultaneous discount.
        return Annotated(effect, Label("Choose one vehicle category for a 10% purchase discount")) + "\n"
            + string.Join("\n", categories.Select(category => Scalar(category, "Choose from")));
    }

    private static string Annotated(XElement effect, string text)
        => string.Join(" · ", new[] { text }.Concat(Attributes(effect)));

    private static string PowerReferences(XElement effect, bool optional)
    {
        var lines = new List<string>();
        if (optional)
        {
            lines.Add(Label("Choose from these powers, not all of them"));
            lines.Add($"{Label("Number of choices")}: {DisplayValue(effect.Attribute("count")?.Value ?? "1")}");
        }
        foreach (var power in effect.Elements(optional ? "optionalpower" : "power"))
        {
            // Names/selected parameters are source references, not an expanded
            // power definition. Never borrow rules from an ambient catalog.
            if (power.HasElements || string.IsNullOrWhiteSpace(power.Value) || Guid.TryParse(power.Value, out _)) continue;
            var parts = new List<string> { $"{Label(optional ? "Power option" : "Granted power")}: {DisplayValue(power.Value)}" };
            if (power.Attribute("rating") is { } rating)
                parts.Add($"{Label("Rating")}: {DisplayValue(rating.Value)}");
            if (power.Attribute("select") is { } selection)
                parts.Add($"{Label("Fixed detail")}: {DisplayValue(selection.Value)}");
            lines.Add(string.Join(" · ", parts));
        }
        return string.Join("\n", lines);
    }

    private static string Equipment(XElement effect)
    {
        static string Item(XElement item, string label) => Fields(item, label)
            + (item.Element("fullcost") is null ? $" · {Label("No nuyen cost for this granted item")}" : string.Empty);
        var lines = new List<string> { Item(effect, "Granted equipment") };
        // Core addgear admits immediate children. Preserve multiplicity: four
        // identical included licenses must not become a single displayed item.
        lines.AddRange(effect.Elements("children").Elements("child")
            .Select(child => Item(child, "Included equipment")));
        return string.Join("\n", lines);
    }

    private static string SpecializationOptions(XElement effect)
    {
        var lines = new List<string> { Fields(effect, "Additional specialization option, not automatically learned") };
        lines.AddRange(effect.Elements("skills").Elements("skill")
            .Where(skill => !skill.HasElements && !string.IsNullOrWhiteSpace(skill.Value) && !Guid.TryParse(skill.Value, out _))
            .Select(skill => Scalar(skill, "Skill")));
        return string.Join("\n", lines);
    }

    private static string? ContactEffect(XElement effect, bool existing)
    {
        // Choosing an existing contact alone does not explain Sensei or Black
        // Market Pipeline. Only show changes actually encoded on that contact.
        if (existing && !effect.Elements().Any(field => field.Name.LocalName is "forcedloyalty" or "free" or "forcegroup")) return null;
        var parts = new List<string> { Fields(effect, existing ? "Chosen existing contact" : "Granted contact") };
        if (!existing)
        {
            if (effect.Element("connection") is null) parts.Add($"{Label("Connection")}: 1");
            if (effect.Element("loyalty") is null) parts.Add($"{Label("Base Loyalty")}: 1");
        }
        return string.Join(" · ", parts);
    }

    private static string? WeaponEffect(XElement effect, string label)
    {
        // Without a modifier or a target, a selection prompt is not a rule.
        if (string.IsNullOrWhiteSpace(effect.Element(effect.Name.LocalName == "weaponskillaccuracy" ? "value" : "bonus")?.Value)
            || (effect.Element("selectskill") is null && string.IsNullOrWhiteSpace(effect.Element("name")?.Value))) return null;
        var parts = new List<string> { Fields(effect, label) };
        parts.AddRange(effect.Elements("selectskill").Select(skill => Fields(skill, "Chosen skill")));
        return string.Join(" · ", parts);
    }

    private static string? SpiritChoices(XElement effect, bool restricted)
    {
        var parts = new List<string> { Fields(effect, restricted
            ? "Summoning restricted to one chosen spirit type"
            : "Choose an additional summonable spirit type, not a summoned spirit") };
        if (!restricted)
        {
            string? skill = effect.Attribute("skill")?.Value;
            if (string.IsNullOrEmpty(skill)) parts.Add($"{Label("Number of choices")}: 1");
            else
            {
                string divisor = effect.Attribute("ratingdivisor")?.Value ?? "1";
                if (!int.TryParse(divisor, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) || parsed < 1) return null;
                parts.Add($"{Label("Number of choices")}: {Label("Base skill rating")} / {parsed} ({Label("Rounded down")})");
            }
        }
        return string.Join(" · ", parts);
    }

    private static string? AttributeLabel(string name) => name switch
    {
        "condition" => "When", "specific" => "Only for", "lifestyle" => "Lifestyle",
        "type" => "Type", "limittoskill" => "Choose from", "excludecategory" => "Except",
        "minimumrating" => "Minimum skill rating", "select" => "Choice", "rating" => "Rating",
        "alchemical" => "Alchemical", "forced" => "Fixed choice",
        "attribute" => "Based on attribute", "skill" => "Based on skill", "limit" => "Restriction",
        "limittospecialization" => "Choose specialization from", "exclude" => "Except", _ => null
    };

    private static IEnumerable<string> Attributes(XElement effect)
        => effect.Attributes().Where(attribute => AttributeLabel(attribute.Name.LocalName) is not null)
            .Select(attribute => $"{Label(AttributeLabel(attribute.Name.LocalName)!)}: {DisplayValue(attribute.Value)}");

    private static string? FieldLabel(XElement field, string valueLabel) => field.Name.LocalName switch
    {
        "name" => "", "val" or "value" => valueLabel, "bonus" => "Bonus",
        "min" when field.Parent?.Name.LocalName is "specificattribute" or "selectattribute" => "Minimum change",
        "max" when field.Parent?.Name.LocalName is "specificattribute" or "selectattribute" or "selectskill" => "Maximum change",
        "aug" when field.Parent?.Name.LocalName is "specificattribute" or "selectattribute" => "Augmented maximum change",
        "min" => "Minimum", "max" => "Maximum", "aug" => "Augmented maximum",
        "condition" => "When", "applytorating" => "Applies to rating",
        "thresholdoffset" => "Wound-penalty threshold offset", "threshold" => "Wound-penalty interval change",
        "overflow" => "Additional overflow boxes", "physical" => "Physical boxes", "stun" => "Stun boxes",
        "exclude" or "excludeattribute" => "Except", "attribute" => "Attribute",
        "limit" => "Limit", "category" => "Category", "descriptor" => "Spell traits",
        "limittoskill" => "Skill", "spec" => "Specialization", "extracontains" => "Only for",
        "availability" => "Maximum Availability", "amount" => "Number of items",
        "disablespecializationeffects" => "Specialization bonuses do not apply",
        "attack" => "Attack", "sleaze" => "Sleaze", "dataprocessing" => "Data Processing", "firewall" => "Firewall",
        "limbslot" => "Limb", "grade" => "Grade", "type" => "Type",
        "percent" => "Percentage change", "speed" => "Pace", "skillgroup" => "Choose from",
        "rating" => "Rating", "quantity" => "Quantity", "skill" => "Skill",
        "spirit" when field.Parent?.Name.LocalName is "addspirit" or "limitspiritcategory" => "Choose from",
        "connection" when field.Parent?.Name.LocalName is "addcontact" => "Connection",
        "loyalty" when field.Parent?.Name.LocalName is "addcontact" => "Base Loyalty",
        "forcedloyalty" when field.Parent?.Name.LocalName is "addcontact" or "selectcontact" => "Fixed Loyalty",
        "free" when field.Parent?.Name.LocalName is "addcontact" or "selectcontact" => "Does not cost contact points",
        "group" when field.Parent?.Name.LocalName == "addcontact" => "Group contact",
        "forcegroup" when field.Parent?.Name.LocalName is "addcontact" or "selectcontact" => "Must remain a group contact",
        "canwrite" when field.Parent?.Name.LocalName == "addcontact" => "Contact details may be edited",
        "fullcost" when field.Parent?.Name.LocalName is "addgear" or "child" => "Pay full price", _ => null
    };

    private static readonly string[] NaturalWeaponFields = ["name", "reach", "damage", "ap", "useskill", "accuracy"];

    private static string? NaturalWeapon(XElement effect)
    {
        var name = effect.Element("name");
        if (name is null || name.HasElements || string.IsNullOrWhiteSpace(name.Value) || Guid.TryParse(name.Value, out _)) return null;
        var parts = new List<string> { $"{Label("Natural weapon")}: {DisplayValue(name.Value)}" };
        parts.AddRange(Attributes(effect));
        foreach (var (field, label) in new[] { ("reach", "Reach"), ("damage", "Damage formula"),
            ("ap", "Armor penetration"), ("useskill", "Skill"), ("accuracy", "Accuracy limit") })
        {
            var value = effect.Element(field);
            if (value is null || value.HasElements || string.IsNullOrWhiteSpace(value.Value) || Guid.TryParse(value.Value, out _)) continue;
            string text = DisplayValue(value.Value);
            if (field == "damage")
            {
                // Spell out source tokens without evaluating Strength or rating.
                text = text.Replace("{STR}", DisplayValue("STR"), StringComparison.Ordinal);
                if (text.EndsWith('P')) text = text[..^1] + " " + Label("Physical damage");
                else if (text.EndsWith('S')) text = text[..^1] + " " + Label("Stun damage");
            }
            parts.Add($"{Label(label)}: {text}");
        }
        return string.Join(" · ", parts);
    }

    private static bool HasUndescribedDetail(XElement effect)
    {
        // Listing a granted/optional power does not explain that power's own
        // rules. Keep these entries partial until those definitions are bound.
        if (effect.Name.LocalName is "critterpowers" or "optionalpowers") return true;
        // The encoded trust-fund level explains lifestyle eligibility only;
        // it does not supply the complete income and narrative conditions.
        if (effect.Name.LocalName == "trustfund") return true;
        if (!effect.HasElements && Guid.TryParse(effect.Value, out _)) return true;
        if (effect.Attributes().Any(attribute => AttributeLabel(attribute.Name.LocalName) is null
            && !(effect.Name.LocalName == "addspirit" && attribute.Name.LocalName == "ratingdivisor"))) return true;
        if (effect.Name.LocalName == "naturalweapon")
            return NaturalWeaponFields.Any(name => effect.Elements(name).Count() != 1
                    || string.IsNullOrWhiteSpace(effect.Element(name)?.Value))
                || effect.Elements().Any(field => (!NaturalWeaponFields.Contains(field.Name.LocalName, StringComparer.Ordinal)
                        && field.Name.LocalName is not "source" and not "page")
                    || field.HasElements || field.HasAttributes || Guid.TryParse(field.Value, out _));
        foreach (var field in effect.Elements())
        {
            if (effect.Name.LocalName is "addspirit" or "limitspiritcategory" && field.Name.LocalName == "addtoselected")
            {
                // Core's display-name bookkeeping flag does not change the
                // selected spirit type; only admit its known boolean shape.
                if (field.HasElements || field.HasAttributes || !bool.TryParse(field.Value, out _)) return true;
                continue;
            }
            if (effect.Name.LocalName is "weaponskillaccuracy" or "weaponcategorydv" && field.Name.LocalName == "selectskill")
            {
                if (HasUndescribedDetail(field)) return true;
                continue;
            }
            if (effect.Name.LocalName == "addgear" && field.Name.LocalName == "children")
            {
                if (field.HasAttributes || field.Elements().Any(child => child.Name.LocalName != "child" || HasUndescribedDetail(child))) return true;
                continue;
            }
            if (effect.Name.LocalName == "addskillspecializationoption" && field.Name.LocalName == "skills")
            {
                if (field.HasAttributes || field.Elements().Any(skill => skill.Name.LocalName != "skill"
                    || skill.HasElements || skill.HasAttributes || Guid.TryParse(skill.Value, out _))) return true;
                continue;
            }
            if (field.Name.LocalName is "selectattribute" or "replaceattribute" or "addquality")
            {
                if (HasUndescribedDetail(field)) return true;
                continue;
            }
            if (FieldLabel(field, "Modifier") is null || field.HasElements || field.HasAttributes || Guid.TryParse(field.Value, out _)) return true;
        }
        return false;
    }

    private static string DisplayValue(string value)
        => Guid.TryParse(value, out _) ? string.Empty
            : CreationFlowStrings.Get("Qualities.Value." + (value switch
                { "Magician" => "magician", "Adept" => "adept", "Technomancer" => "technomancer", _ => value }), value);

    // Preserve source expressions and conditions; only convert known display
    // units. Do not evaluate Rating or mistake a cap increase for dice.
    private static string Fields(XElement effect, string label, string valueLabel = "Modifier", bool hundredths = false)
    {
        var parts = new List<string> { Label(label) };
        parts.AddRange(Attributes(effect));
        foreach (var field in effect.Elements())
        {
            string? fieldLabel = FieldLabel(field, valueLabel);
            if (fieldLabel is null || field.HasElements || Guid.TryParse(field.Value, out _)) continue;
            if (field.Name.LocalName is "disablespecializationeffects" or "fullcost" or "free" or "group" or "forcegroup" or "canwrite") parts.Add(Label(fieldLabel));
            else if (!string.IsNullOrWhiteSpace(field.Value))
            {
                string value = hundredths && field.Name.LocalName is "val" or "value"
                    ? DisplayHundredths(field.Value) : DisplayValue(field.Value);
                parts.Add(fieldLabel.Length == 0 ? value : $"{Label(fieldLabel)}: {value}");
            }
        }
        return string.Join(" · ", parts);
    }
}

/// <summary>Phone-deep details for one immutable Core option; no label-based identity.</summary>
public sealed class CreationQualityConfigurePage : NativePageBase
{
    private readonly CharacterOverviewState _original;
    private readonly CharacterCreationQualitiesState _state;
    private readonly CharacterCreationQualitiesEditorState _editor;
    private CharacterCreationQualitiesDesktopOption _option;
    private readonly IReadOnlyList<CharacterCreationQualitiesDesktopOption> _ratings;
    private readonly IReadOnlyList<CharacterCreationQualitiesDesktopOption> _ratingFamily;
    private readonly CreationQualitiesPhoneDraft _draft;
    private readonly VerticalStackLayout _details = new() { Spacing = 14 };
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private IReadOnlyList<string> _blockers = [];

    internal CreationQualityConfigurePage(
        RunnerSessionCoordinator coordinator,
        CharacterCreationQualitiesState state,
        CharacterCreationQualitiesEditorState editor,
        CharacterCreationQualitiesDesktopOption option,
        CreationQualitiesPhoneDraft draft,
        CharacterOverviewState? original = null,
        IReadOnlyList<CharacterCreationQualitiesDesktopOption>? ratingOptions = null) : base(coordinator)
    {
        _original = original ?? coordinator.State;
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _option = option ?? throw new ArgumentNullException(nameof(option));
        _ratingFamily = (ratingOptions ?? [option]).Where(candidate =>
                CreationQualityRatingChoices.SameQuality(option, candidate)
                && editor.Options.Any(exact => exact == candidate)).OrderBy(candidate => candidate.Rating).ToArray();
        _draft = draft ?? throw new ArgumentNullException(nameof(draft));
        _ratings = _ratingFamily.Where(candidate => _draft.IsAdmitted(candidate.OptionId)).ToArray();
        if (ratingOptions is null && Coordinator.IsCreationCatalogDisplayCurrent(_original)
            && _draft.Matches(_state, _original))
        {
            // Legacy single-option callers may not have loaded the catalog.
            // Prove this exact proposal with Core; source-configurable alone
            // does not mean the rating fits the current selection or budget.
            var proposed = _draft.SelectedOptionIds.Where(id => id != option.OptionId)
                .Append(option.OptionId).ToArray();
            var preview = CharacterCreationQualitiesRules.Evaluate(new(_state.Binding, _state.Authority, proposed));
            _ratings = preview.Blockers.All(blocker => blocker == CharacterCreationQualitiesBlockers.MetagenicImbalanced)
                ? _ratingFamily : [];
        }
        Title = CreationFlowStrings.Get("Qualities.Configure.PageTitle", "Configure quality");
        AutomationId = "creation-quality-configure-page";
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        _body.Clear();
        _body.IsEnabled = Coordinator.IsCreationCatalogDisplayCurrent(_original);
        _body.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get("Qualities.Step2", "SR5 · 2 of 4")));
        if (!Coordinator.IsCreationCatalogDisplayCurrent(_original))
        {
            _body.Add(NativeTheme.Body(CreationFlowStrings.Get("Qualities.Info.Stale",
                "Reopen Qualities for the current runner."), NativeTheme.Muted));
            return;
        }
        _body.Add(NativeTheme.Title(QualityCatalogStrings.Name(_option.SourceId, _option.Name)));
        if (_ratings.Count > 1 || _ratings.Count == 1 && _ratings[0].OptionId != _option.OptionId)
        {
            var picker = CreationQualitiesPage.RatingPicker(_ratings, _option, "creation-quality-configure-rating");
            long appearance = CaptureAppearanceGeneration();
            picker.SelectedIndexChanged += (_, _) =>
            {
                if (!ReferenceEquals(picker.Parent, _body) || !_body.IsEnabled || !IsCurrentAppearanceGeneration(appearance)
                    || !Coordinator.IsCreationCatalogDisplayCurrent(_original) || !picker.IsEnabled
                    || picker.SelectedIndex < 0 || picker.SelectedIndex >= _ratings.Count) return;
                _option = _ratings[picker.SelectedIndex];
                _blockers = [];
                RefreshSelectionDetails();
            };
            _body.Add(picker);
        }
        _body.Add(_details);
        RefreshSelectionDetails();
    }

    private void RefreshSelectionDetails()
    {
        // Keep the active native Picker attached while only its dependent copy changes.
        _details.Clear();
        VerticalStackLayout details = new() { Spacing = 6 };
        VerticalStackLayout technical = new() { Spacing = 6 };
        technical.Add(NativeTheme.Metric(CreationFlowStrings.Get("Qualities.StableOption", "Stable option"), _option.OptionId));
        technical.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.SourceId", "Source id"), _option.SourceId.ToString("D")));
        details.Add(NativeTheme.Eyebrow(_option.Type == CharacterCreationQualityType.Positive
            ? CreationFlowStrings.Get("Qualities.Positive", "Positive qualities")
            : CreationFlowStrings.Get("Qualities.Negative", "Negative qualities")));
        details.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.Rating", "Rating"), _option.Rating.ToString(CultureInfo.InvariantCulture)));
        details.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.SignedKarma", "Signed Karma"), CreationQualitiesPage.Signed(_option.KarmaCost)));
        if (_option.IsMetagenic)
            details.Add(NativeTheme.Body(CreationFlowStrings.Get("Qualities.MetagenicLabel", "Metagenic")));
        if (!string.IsNullOrWhiteSpace(_option.FollowUpChoiceLabel))
        {
            details.Add(NativeTheme.Metric(CreationFlowStrings.Get("Qualities.FollowUp", "Follow-up"), _option.FollowUpChoiceLabel));
            technical.Add(NativeTheme.Metric(CreationFlowStrings.Get("Qualities.FollowUpId", "Follow-up id"), _option.FollowUpChoiceId!));
        }
        technical.Add(NativeTheme.Body(
            string.Join("\n", _option.SourceAnchorIds),
            NativeTheme.Muted));
        Border detailCard = NativeTheme.Card(details);
        detailCard.AutomationId = "creation-quality-configure-authority";
        _details.Add(detailCard);

        // Explain the exact catalog option next to its cost and add action.
        // Use the same source-bound original summaries and level warnings as !.
        var source = _state.Authority.Options.SingleOrDefault(item => item.OptionId == _option.OptionId);
        if (source is not null)
            CreationQualityInfoPage.AddEffects(_details,
                CreationQualityInfo.Effects(source.SourceNodeXml, _option.Rating), _option.Rating,
                "creation-quality-configure", () => Coordinator.IsCreationCatalogDisplayCurrent(_original));

        CharacterCreationQualitiesPreview preview = _draft.Preview ?? _state.Preview;
        _details.Add(NativeTheme.Body(
            CreationFlowStrings.Format(
                "Qualities.Configure.Preview",
                "Selected: +{0} positive · -{1} negative · {2} Karma remaining",
                preview.PositiveQualityBudget.Used.ToString(CultureInfo.InvariantCulture),
                preview.NegativeQualityBudget.Used.ToString(CultureInfo.InvariantCulture),
                CreationQualitiesPage.Signed(preview.KarmaRemaining)),
            preview.Blockers.Count == 0 ? NativeTheme.Muted : NativeTheme.Danger));

        foreach (string blocker in preview.Blockers.Concat(_blockers).Distinct(StringComparer.Ordinal))
            _details.Add(NativeTheme.Body($"• {blocker}", NativeTheme.Danger));

        bool exact = (_draft.IsSelected(_option.OptionId)
                     || CreationQualitiesPhoneAuthority.IsOptionConfigurable(_option)
                        && _ratings.Any(candidate => candidate.OptionId == _option.OptionId))
                     && Coordinator.IsCreationCatalogDisplayCurrent(_original)
                     && _draft.Matches(_state, Coordinator.State)
                     && _editor.Options.Count(candidate => string.Equals(
                         candidate.OptionId,
                         _option.OptionId,
                         StringComparison.Ordinal)) == 1;
        Button toggle = NativeTheme.PrimaryButton(
            _draft.IsSelected(_option.OptionId)
                ? CreationFlowStrings.Get("Qualities.Configure.Remove", "Remove from draft")
                : CreationFlowStrings.Get("Qualities.Configure.Add", "Add to draft"));
        toggle.AutomationId = "creation-quality-configure-toggle";
        toggle.IsEnabled = exact;
        long generation = CaptureAppearanceGeneration();
        toggle.Clicked += async (_, _) =>
        {
            if (!ReferenceEquals(toggle.Parent, _details) || !_body.IsEnabled || !toggle.IsEnabled
                || !IsCurrentAppearanceGeneration(generation)
                || !Coordinator.IsCreationCatalogDisplayCurrent(_original)) return;
            await RunAsync(ToggleAsync);
        };
        _details.Add(toggle);
        if (!exact)
        {
            Label disabled = NativeTheme.Body(
                CreationQualitiesPage.UnavailableReason(_option.DisableReasonKey),
                NativeTheme.Danger);
            disabled.AutomationId = "creation-quality-configure-disabled-reason";
            _details.Add(disabled);
        }
        Button done = NativeTheme.SecondaryButton(CreationFlowStrings.Get(
            "Qualities.Configure.Back",
            "Back to qualities"));
        done.AutomationId = "creation-quality-configure-done";
        done.Clicked += async (_, _) => await Navigation.PopAsync();
        _details.Add(done);
        _details.Add(NativeTheme.TechnicalDetails(technical, "creation-quality-configure-technical-details"));
    }

    private async Task ToggleAsync()
    {
        if (!Coordinator.IsCreationCatalogDisplayCurrent(_original)) return;
        long appearance = CaptureAppearanceGeneration();
        _body.IsEnabled = false;
        IReadOnlyList<string> proposed = _draft.WithToggle(_option, _ratingFamily);
        try
        {
            CharacterCreationFoundationResult<CharacterCreationQualitiesPreview> result =
                await Task.Run(() => Coordinator.ReadCreationAuthority(_original,
                    () => Coordinator.PreviewCreationQualities(_state.Binding, proposed, _original), CancellationToken.None));
            if (!IsCurrentAppearanceGeneration(appearance) || !Coordinator.IsCreationCatalogDisplayCurrent(_original)) return;
            _blockers = result.Blockers;
            _draft.TryAdopt(_state, Coordinator.State, result, proposed);
            Refresh();
        }
        finally
        {
            if (IsCurrentAppearanceGeneration(appearance) && Coordinator.IsCreationCatalogDisplayCurrent(_original))
                _body.IsEnabled = true;
        }
    }
}

/// <summary>Immutable Core preview followed by one explicit durable apply transition.</summary>
public sealed class CreationQualitiesReviewPage : NativePageBase
{
    private readonly CharacterOverviewState _original;
    private CharacterCreationQualitiesCheckpoint _checkpoint;
    private readonly CharacterCreationQualitiesCheckpointStore _store;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private IReadOnlyList<string> _blockers = [];
    private readonly Button _apply;
    private readonly Label _applyProgress = NativeTheme.Body(string.Empty);
    private int _applyStarted;
    private CharacterCreationQualitiesState? _confirmedState;
    private CancellationTokenSource? _forwardLifetime;
    private bool _nextStepUnavailable;
    private bool _stageSelectionUnavailable;
    private CreationQualitiesContinuationBoundary? _lastForwardRefusal;
    private bool _choosingStage;
    private bool _acknowledged;
    private readonly HashSet<string> _removableOptionIds = new(StringComparer.Ordinal);
    private readonly List<Button> _removeButtons = [];
    private IReadOnlyList<CharacterCreationGrantedQuality> _grantedQualities = [];
    private bool _removalRequiresReopen;

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _removableOptionIds.Clear();
        _grantedQualities = [];
        if (_checkpoint.Phase != CharacterCreationQualitiesCheckpointPhase.Reviewed || _removalRequiresReopen)
            return;
        var checkpoint = _checkpoint;
        long appearance = CaptureAppearanceGeneration();
        var live = await Coordinator.LoadCreationQualitiesForDisplayAsync(_original, cancellationToken);
        if (!IsCurrentAppearanceGeneration(appearance) || !ReferenceEquals(checkpoint, _checkpoint)
            || !Coordinator.IsCreationCatalogDisplayCurrent(_original) || live.Value is not { } state)
            return;
        var prepared = await Task.Run(() =>
        {
            if (!checkpoint.OwnsExactReview(state, Coordinator.State)
                || !CreationQualitiesPhoneAuthority.CanConfirmPreview(state, Coordinator.State,
                    checkpoint.Preview, checkpoint.SelectedOptionIds))
                return (Valid: false, Removable: Array.Empty<string>());
            var removable = state.Authority.Options.Where(option => !option.IsFreeOrGranted
                && checkpoint.SelectedOptionIds.Contains(option.OptionId, StringComparer.Ordinal))
                .Select(option => option.OptionId).ToArray();
            return (Valid: true, Removable: removable);
        }, cancellationToken);
        if (IsCurrentAppearanceGeneration(appearance) && ReferenceEquals(checkpoint, _checkpoint)
            && Coordinator.IsCreationCatalogDisplayCurrent(_original))
        {
            if (!prepared.Valid)
            {
                _blockers = [CharacterCreationQualitiesBlockers.PreviewChanged];
                return;
            }
            _removableOptionIds.UnionWith(prepared.Removable);
            _grantedQualities = state.Authority.GrantedQualities.ToArray();
        }
    }

    internal CreationQualitiesReviewPage(
        RunnerSessionCoordinator coordinator,
        CharacterCreationQualitiesCheckpoint checkpoint,
        CharacterCreationQualitiesCheckpointStore store,
        CharacterOverviewState? original = null) : base(coordinator)
    {
        _original = original ?? coordinator.State;
        _checkpoint = checkpoint ?? throw new ArgumentNullException(nameof(checkpoint));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        if (!_checkpoint.IsStructurallyValid()
            || _checkpoint.Phase != CharacterCreationQualitiesCheckpointPhase.Reviewed)
            throw new InvalidOperationException("The review page requires one exact Reviewed checkpoint.");
        Title = CreationFlowStrings.Get("Qualities.Review.PageTitle", "Review qualities");
        AutomationId = "creation-qualities-review-page";
        _apply = NativeTheme.PrimaryButton(CreationFlowStrings.Get("Qualities.Review.Confirm", "Save qualities"));
        _apply.AutomationId = "creation-qualities-confirm-draft";
        _apply.Clicked += async (_, _) => await RunAsync(ApplyAsync);
        _applyProgress.AutomationId = "creation-qualities-confirm-progress";
        _applyProgress.IsVisible = false;
        Content = WithReviewNavigation(new ScrollView { Content = _body },
            () => Volatile.Read(ref _applyStarted) == 0 && _forwardLifetime is null);
    }

    protected override void OnDisappearing()
    {
        // Cancel only preparation of the next screen, never an admitted save.
        _forwardLifetime?.Cancel();
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        UpdateConfirmationFeedback();
        _body.Clear();
        _removeButtons.Clear();
        SetReviewNavigationNext(null, null);
        if (_checkpoint.Phase == CharacterCreationQualitiesCheckpointPhase.Applied)
        {
            if (!CanContinueSaved())
            {
                _body.Add(NativeTheme.Body(CreationFlowStrings.Get("Qualities.Review.SavedViewChanged",
                    "Your qualities are saved. Go back to see the current creation steps."), NativeTheme.Muted));
                return;
            }
            _body.Add(NativeTheme.Title(CreationFlowStrings.Get("Qualities.Receipt.Safe", "Draft saved")));
            _body.Add(NativeTheme.Body(CreationFlowStrings.Get("Qualities.Review.Boundary",
                "Your choices are saved with this draft. Their effects are applied when you finish creating your runner.")));
            _body.Add(_applyProgress);
            if (_nextStepUnavailable)
            {
                var message = NativeTheme.Body(CreationFlowStrings.Get("Qualities.Review.SavedRecovery",
                    "Your qualities are saved. Try Continue again or choose a creation step."), NativeTheme.Muted);
                message.AutomationId = $"creation-qualities-saved-refusal-{_lastForwardRefusal}";
                _body.Add(message);
            }
            if (_stageSelectionUnavailable)
                _body.Add(NativeTheme.Body(CreationFlowStrings.Get("Qualities.Review.StageSelectionUnavailable",
                    "Your qualities are saved. Use Back to return to your runner."), NativeTheme.Muted));
            var next = NativeTheme.PrimaryButton(CreationFlowStrings.Get("Qualities.Review.ContinueNext", "Continue"));
            next.AutomationId = "creation-qualities-continue-next";
            next.IsEnabled = Volatile.Read(ref _applyStarted) == 0 && _forwardLifetime is null && CanContinueSaved();
            Task ContinueAsync() => RunAsync(() => ContinueToNextAsync(CaptureAppearanceGeneration()));
            next.Clicked += async (_, _) => await ContinueAsync();
            SetReviewNavigationNext(next, ContinueAsync);
            _body.Add(next);
            var choose = NativeTheme.SecondaryButton(CreationFlowStrings.Get(
                "Qualities.Review.ChooseStage", "Choose creation step"));
            choose.AutomationId = "creation-qualities-choose-stage";
            choose.IsEnabled = next.IsEnabled && CurrentCreationStageSelection() is not null;
            choose.Clicked += async (_, _) => await RunAsync(() =>
                ContinueToNextAsync(CaptureAppearanceGeneration(), chooseStage: true));
            _body.Add(choose);
            return;
        }
        if (!Coordinator.IsCreationCatalogDisplayCurrent(_original))
        {
            _body.Add(NativeTheme.Body(CreationFlowStrings.Get("Qualities.Info.Stale",
                "Reopen Qualities for the current runner."), NativeTheme.Muted));
            return;
        }
        CharacterCreationQualitiesPreview preview = _checkpoint.Preview;
        _body.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get("Qualities.Step3", "SR5 · 3 of 4")));
        _body.Add(NativeTheme.Title(CreationFlowStrings.Get(
            "Qualities.Review.Heading",
            "Review qualities")));
        VerticalStackLayout technical = new() { Spacing = 6 };
        technical.Add(NativeTheme.Body(
            CreationFlowStrings.Format(
                "Qualities.Review.Binding",
                "Revision {0} · transaction {1}",
                preview.Binding.ContentRevision.ToString(CultureInfo.InvariantCulture),
                _checkpoint.TransactionId.ToString("D")),
            NativeTheme.Muted));
        AddDigest(technical, "creation-qualities-review-preview-digest", preview.PreviewDigest);
        AddDigest(technical, "creation-qualities-review-authority-digest", preview.AuthorityDigest);
        AddDigest(technical, "creation-qualities-review-raw-digest", preview.Binding.RawCharacterXmlDigest);
        AddDigest(technical, "creation-qualities-review-auxiliary-digest", preview.Binding.AuxiliaryStateDigest);

        VerticalStackLayout budgets = new() { Spacing = 6 };
        budgets.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get("Qualities.CoreLedgers", "Quality budgets")));
        budgets.Add(NativeTheme.Metric(
            CreationFlowStrings.Get("Qualities.PositiveKarma", "Positive quality Karma"),
            $"{preview.PositiveQualityBudget.Used.ToString(CultureInfo.InvariantCulture)} / {preview.PositiveQualityBudget.Total.ToString(CultureInfo.InvariantCulture)}"));
        budgets.Add(NativeTheme.Metric(
            CreationFlowStrings.Get("Qualities.NegativeKarma", "Negative quality Karma"),
            $"-{preview.NegativeQualityBudget.Used.ToString(CultureInfo.InvariantCulture)} / -{preview.NegativeQualityBudget.Total.ToString(CultureInfo.InvariantCulture)}"));
        budgets.Add(NativeTheme.Metric(
            CreationFlowStrings.Get("Common.CreationKarmaRemaining", "Creation Karma remaining"),
            CreationQualitiesPage.Signed(preview.KarmaRemaining)));
        _body.Add(NativeTheme.Card(budgets));

        if (preview.Selections.Count == 0)
            _body.Add(NativeTheme.Body(CreationFlowStrings.Get("Qualities.Review.Empty", "No additional qualities selected.")));
        foreach (CharacterCreationQualitySelection selection in preview.Selections)
        {
            VerticalStackLayout card = new() { Spacing = 5 };
            card.Add(NativeTheme.Title(QualityCatalogStrings.Name(selection.SourceId, selection.Name), 18));
            technical.Add(NativeTheme.Title(selection.Name, 18));
            technical.Add(NativeTheme.Metric(CreationFlowStrings.Get("Qualities.OptionId", "Option id"), selection.OptionId));
            technical.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.SourceId", "Source id"), selection.SourceId.ToString("D")));
            card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.Rating", "Rating"), selection.Rating.ToString(CultureInfo.InvariantCulture)));
            card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.SignedKarma", "Signed Karma"), CreationQualitiesPage.Signed(selection.KarmaCost)));
            if (!string.IsNullOrWhiteSpace(selection.FollowUpChoiceLabel))
                card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Qualities.FollowUp", "Follow-up"), selection.FollowUpChoiceLabel));
            if (_removableOptionIds.Contains(selection.OptionId))
            {
                var checkpoint = _checkpoint;
                var remove = NativeTheme.SecondaryButton(CreationFlowStrings.Get("Qualities.Configure.Remove", "Remove from draft"));
                remove.AutomationId = $"creation-qualities-review-remove-{CreationQualitiesPage.Token(selection.OptionId)}";
                remove.IsEnabled = Volatile.Read(ref _applyStarted) == 0 && !_removalRequiresReopen;
                remove.Clicked += async (_, _) => await RunAsync(() => RemoveSelectionAsync(checkpoint, selection.OptionId));
                _removeButtons.Add(remove);
                card.Add(remove);
            }
            technical.Add(NativeTheme.Body(string.Join("\n", selection.SourceAnchorIds), NativeTheme.Muted));
            Border border = NativeTheme.Card(card);
            border.AutomationId = $"creation-qualities-review-selection-{CreationQualitiesPage.Token(selection.OptionId)}";
            _body.Add(border);
        }

        if (_grantedQualities.Count > 0)
        {
            _body.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get("Qualities.Granted", "Granted by earlier choices")));
            foreach (var grant in _grantedQualities)
            {
                var card = new VerticalStackLayout { Spacing = 5 };
                card.Add(NativeTheme.Title(QualityCatalogStrings.Name(grant.SourceId, grant.Name), 18));
                card.Add(NativeTheme.Body(CreationFlowStrings.Format("Qualities.GrantedDetail",
                    "{0} · rating {1} · Karma {2}", grant.Origin,
                    grant.Rating.ToString(CultureInfo.InvariantCulture), CreationQualitiesPage.Signed(grant.KarmaCost)), NativeTheme.Muted));
                var border = NativeTheme.Card(card);
                border.AutomationId = "creation-qualities-review-granted-" + CreationQualitiesPage.Token(grant.GrantId);
                _body.Add(border);
            }
        }

        foreach (string blocker in preview.Blockers.Concat(_blockers).Distinct(StringComparer.Ordinal))
            _body.Add(NativeTheme.Body($"• {blocker}", NativeTheme.Danger));

        _body.Add(_applyProgress);
        _body.Add(_apply);
        Label boundary = NativeTheme.Body(
            CreationFlowStrings.Get(
                "Qualities.Review.Boundary",
                "Your choices are saved with this draft. Their effects are applied when you finish creating your runner."),
            NativeTheme.Muted);
        boundary.AutomationId = "creation-qualities-review-preview-only";
        _body.Add(boundary);
        _body.Add(NativeTheme.TechnicalDetails(technical, "creation-qualities-review-technical-details"));
    }

    private void UpdateConfirmationFeedback()
    {
        bool pending = Volatile.Read(ref _applyStarted) != 0;
        bool opening = _forwardLifetime is not null;
        string openingText = _choosingStage
            ? CreationFlowStrings.Get("Qualities.Review.OpeningCreate", "Opening creation steps…")
            : CreationFlowStrings.Get("Qualities.Review.OpeningNext", "Opening the next step…");
        _apply.Text = opening
            ? openingText
            : pending ? CreationFlowStrings.Get("Qualities.Review.Saving", "Saving…")
            : CreationFlowStrings.Get("Qualities.Review.Confirm", "Save qualities");
        _apply.IsEnabled = !pending
            && !_removalRequiresReopen
            && _checkpoint.Phase == CharacterCreationQualitiesCheckpointPhase.Reviewed
            && Coordinator.IsCreationCatalogDisplayCurrent(_original)
            && _checkpoint.Preview.CanConfirm
            && _checkpoint.Preview.RequiresExplicitConfirmation
            && _checkpoint.Preview.Blockers.Count == 0;
        _applyProgress.Text = opening
            ? openingText
            : CreationFlowStrings.Get("Qualities.Review.Confirming", "Checking and saving qualities…");
        _applyProgress.IsVisible = pending || opening;
        foreach (var remove in _removeButtons)
            remove.IsEnabled = !pending && !opening && !_removalRequiresReopen
                && Coordinator.IsCreationCatalogDisplayCurrent(_original);
    }

    private async Task RemoveSelectionAsync(CharacterCreationQualitiesCheckpoint expected, string optionId)
    {
        if (_removalRequiresReopen || Interlocked.CompareExchange(ref _applyStarted, 1, 0) != 0)
            return;
        long appearance = CaptureAppearanceGeneration();
        var stack = Navigation.NavigationStack.ToArray();
        bool Current() => IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(_checkpoint, expected)
            && ReferenceEquals(stack.LastOrDefault(), this)
            && Navigation.NavigationStack.SequenceEqual(stack)
            && Coordinator.IsCreationCatalogDisplayCurrent(_original);
        try
        {
            UpdateConfirmationFeedback();
            if (!Current() || expected.Phase != CharacterCreationQualitiesCheckpointPhase.Reviewed)
                return;
            var live = await Coordinator.LoadCreationQualitiesForDisplayAsync(_original, CancellationToken.None);
            var reviewed = await Task.Run(() => Coordinator.ReadCreationAuthority(_original,
                () => Coordinator.PreviewCreationQualities(expected.Preview.Binding, expected.SelectedOptionIds, _original),
                CancellationToken.None));
            if (!Current() || live.Value is not { } state || !expected.OwnsExactReview(state, Coordinator.State)
                || reviewed.Value is not { } canonical
                || !CreationQualitiesPhoneAuthority.CanonicallyEquals(expected.Preview, canonical)
                || !CreationQualitiesPhoneAuthority.TryRemoveReviewedSelection(state, Coordinator.State,
                    reviewed, optionId, out var retained))
            {
                _blockers = reviewed.Blockers.Append(CharacterCreationQualitiesBlockers.PreviewChanged)
                    .Distinct(StringComparer.Ordinal).ToArray();
                return;
            }
            var proposal = await Task.Run(() => Coordinator.ReadCreationAuthority(_original,
                () => Coordinator.PreviewCreationQualities(expected.Preview.Binding, retained, _original), CancellationToken.None));
            if (!Current()) return;
            if (proposal.Value is not { } preview
                || !CreationQualitiesPhoneAuthority.CanConfirmPreview(state, Coordinator.State, preview, retained))
            {
                _blockers = proposal.Blockers.Count > 0 ? proposal.Blockers : [CharacterCreationQualitiesBlockers.PreviewChanged];
                return;
            }
            var replacement = CharacterCreationQualitiesCheckpoint.CreateReviewed(preview, retained, Guid.NewGuid());
            if (!_store.TryReplaceReviewed(CharacterCreationQualitiesCheckpointCas.From(expected), replacement,
                out var stored, out string blocker))
            {
                // A failed persistence/read-back is not permission to replay the
                // proposal or apply the old preview. Reopen the durable owner lane.
                _removalRequiresReopen = true;
                _blockers = [blocker];
                return;
            }
            _checkpoint = stored;
            _removableOptionIds.Remove(optionId);
            _blockers = [];
        }
        finally
        {
            Interlocked.Exchange(ref _applyStarted, 0);
            if (IsCurrentAppearanceGeneration(appearance)) Refresh();
        }
    }

    private async Task ApplyAsync()
    {
        if (_removalRequiresReopen || Interlocked.CompareExchange(ref _applyStarted, 1, 0) != 0)
            return;
        long appearance = CaptureAppearanceGeneration();
        var stack = Navigation.NavigationStack.ToArray();
        bool CurrentReview() => IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(stack.LastOrDefault(), this)
            && Navigation.NavigationStack.SequenceEqual(stack);
        try
        {
            // RunAsync suppresses coordinator refresh while work is pending.
            // Update the displayed controls before the first await, in place.
            UpdateConfirmationFeedback();
            if (!CurrentReview() || _checkpoint.Phase != CharacterCreationQualitiesCheckpointPhase.Reviewed
                || !Coordinator.IsCreationCatalogDisplayCurrent(_original))
            {
                _blockers = [CharacterCreationQualitiesBlockers.RevisionConflict];
                return;
            }
            CharacterCreationFoundationResult<CharacterCreationQualitiesState> live =
                await Coordinator.LoadCreationQualitiesForDisplayAsync(_original, CancellationToken.None);
            CharacterCreationFoundationResult<CharacterCreationQualitiesPreview> reprojection =
                await Task.Run(() => Coordinator.ReadCreationAuthority(_original, () => Coordinator.PreviewCreationQualities(
                    _checkpoint.Preview.Binding,
                    _checkpoint.SelectedOptionIds, _original), CancellationToken.None));
            if (!CurrentReview() || !Coordinator.IsCreationCatalogDisplayCurrent(_original) || live.Value is not { } state
                || !_checkpoint.OwnsExactReview(state, Coordinator.State)
                || !CreationQualitiesPhoneAuthority.CanDisplayPreview(
                    state,
                    Coordinator.State,
                    reprojection,
                    _checkpoint.SelectedOptionIds)
                || reprojection.Value is not { } canonical
                || !CreationQualitiesPhoneAuthority.CanonicallyEquals(
                    _checkpoint.Preview,
                    canonical))
            {
                _blockers = reprojection.Blockers
                    .Append(CharacterCreationQualitiesBlockers.PreviewChanged)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                return;
            }
            if (!_store.TryBeginApply(
                    CharacterCreationQualitiesCheckpointCas.From(_checkpoint),
                    out CharacterCreationQualitiesCheckpoint applying,
                    out string beginBlocker))
            {
                _blockers = [beginBlocker];
                return;
            }
            _checkpoint = applying;
            CreationQualitiesPhoneConfirmResult result =
                await Coordinator.ConfirmCreationQualitiesAsync(applying, display: _original);
            _blockers = result.Blockers;
            if (result.MutationOutcomeKnown
                && string.Equals(result.Outcome, CreationQualitiesPhoneOutcomes.Applied, StringComparison.Ordinal)
                && result.Receipt is { } receipt)
            {
                if (!_store.TryRecordApplied(
                        CharacterCreationQualitiesCheckpointCas.From(applying),
                        receipt,
                        out CharacterCreationQualitiesCheckpoint applied,
                        out string appliedBlocker))
                {
                    _blockers = [appliedBlocker, CreationQualitiesPhoneBlockers.OutcomeUnknown];
                    return;
                }
                _checkpoint = applied;
                _confirmedState = result.RefreshedState;
                if (CurrentReview() && result.Blockers.Count == 0)
                    await ContinueToNextAsync(appearance);
                return;
            }
            if (result.MutationOutcomeKnown
                && string.Equals(
                    result.Outcome,
                    CreationQualitiesPhoneOutcomes.RejectedBeforeMutation,
                    StringComparison.Ordinal)
                && _store.TryReturnToReviewed(
                    CharacterCreationQualitiesCheckpointCas.From(applying),
                    out CharacterCreationQualitiesCheckpoint reviewed,
                    out string returnBlocker))
            {
                _checkpoint = reviewed;
                _blockers = result.Blockers;
                return;
            }
            _blockers = result.Blockers.Count == 0
                ? [CreationQualitiesPhoneBlockers.OutcomeUnknown]
                : result.Blockers;
        }
        finally
        {
            Interlocked.Exchange(ref _applyStarted, 0);
            if (CurrentReview() && Coordinator.IsCreationQualitiesOwnerCurrent(_original.DisplayOwnerContext))
                Refresh();
        }
    }

    private bool CanContinueSaved()
        => _checkpoint.Phase == CharacterCreationQualitiesCheckpointPhase.Applied
           && _checkpoint.Receipt is { CharacterDocumentChanged: false }
           && _confirmedState is not null
           && Coordinator.IsCreationQualitiesOwnerCurrent(_original.DisplayOwnerContext)
           && _checkpoint.OwnsRecoveryRevision(Coordinator.State);

    private BuildPage? CurrentCreationStageSelection()
    {
        // Shell can expose a root sentinel in NavigationStack. Resolve the
        // selected ShellContent's existing DI-composed page in that case, and
        // require it to own this exact navigation stack, never another tab.
        var root = Navigation.NavigationStack.FirstOrDefault() as BuildPage
            ?? Shell.Current?.CurrentItem?.CurrentItem?.CurrentItem?.Content as BuildPage;
        return root is not null && root.Navigation.NavigationStack.SequenceEqual(Navigation.NavigationStack)
            ? root : null;
    }

    private async Task ContinueToNextAsync(long appearance, bool chooseStage = false)
    {
        if (_forwardLifetime is not null || !CanContinueSaved()) return;
        var navigation = Navigation;
        var stack = navigation.NavigationStack.ToArray();
        var display = Coordinator.State;
        var stageSelection = chooseStage ? CurrentCreationStageSelection() : null;
        bool Current() => IsCurrentAppearanceGeneration(appearance) && CanContinueSaved()
            && Coordinator.IsCreationCatalogDisplayCurrent(display)
            && ReferenceEquals(stack.LastOrDefault(), this)
            && navigation.NavigationStack.SequenceEqual(stack);
        if (!Current()) return;
        using var lifetime = new CancellationTokenSource();
        _forwardLifetime = lifetime;
        _choosingStage = chooseStage;
        _stageSelectionUnavailable = false;
        if (!chooseStage) _nextStepUnavailable = false;
        var boundary = CreationQualitiesContinuationBoundary.ReceiptIntegrity;
        void Refused(Exception? error = null)
        {
            CreationQualitiesContinuationDiagnostic.Record(boundary, error);
            if (chooseStage) _stageSelectionUnavailable = true;
            else
            {
                _lastForwardRefusal = boundary;
                _nextStepUnavailable = true;
            }
        }
        UpdateConfirmationFeedback();
        try
        {
            // The saved Core receipt, not a click or a matching runner ID, admits
            // continuation. All catalogue validation stays off the UI thread.
            bool saved = await Task.Run(() => CreationQualitiesPhoneAuthority.ReceiptMatches(
                _checkpoint, _checkpoint.Receipt!, _confirmedState!, display), lifetime.Token);
            if (!Current() || lifetime.IsCancellationRequested) return;
            if (!saved) { Refused(); return; }
            if (chooseStage)
            {
                boundary = CreationQualitiesContinuationBoundary.StageSelection;
                // Return to the existing, fully composed normal dashboard. It
                // will load current Core stage authority on appearance. Do not
                // acknowledge/discard a retained claim or submit another save.
                if (stageSelection is null || !ReferenceEquals(stageSelection, CurrentCreationStageSelection()))
                { Refused(); return; }
                await navigation.PopToRootAsync(animated: false);
                if (Current()) Refused(); // A no-op is not successful recovery.
                return;
            }
            boundary = CreationQualitiesContinuationBoundary.AuthoritativeNextPage;
            var next = await Coordinator.PrepareCreationAfterQualitiesPageAsync(display, lifetime.Token);
            if (!Current() || lifetime.IsCancellationRequested) return;
            if (next is null) { Refused(); return; }
            // Retain the existing durable CAS acknowledgement. A failed read or
            // departed/changed owner must never discard an unacknowledged claim.
            boundary = CreationQualitiesContinuationBoundary.Acknowledge;
            if (!_acknowledged && !_store.TryAcknowledgeApplied(
                    CharacterCreationQualitiesCheckpointCas.From(_checkpoint), out _))
            { Refused(); return; }
            _acknowledged = true;
            // The preference backend checks ownership on each access. Check
            // the whole display/lifetime again before navigation as well.
            if (!Current() || lifetime.IsCancellationRequested) return;
            boundary = CreationQualitiesContinuationBoundary.Navigation;
            await navigation.PushAsync(next, animated: false);
            // A successful push normally ends this appearance. Only that one
            // departure, the same saved display and the exact stack may remove
            // the old review; an away/back or owner/revision change may not.
            if (CaptureAppearanceGeneration() == appearance + 1 && CanContinueSaved()
                && Coordinator.IsCreationCatalogDisplayCurrent(display)
                && navigation.NavigationStack.SequenceEqual(stack.Append(next))) navigation.RemovePage(this);
            else if (Current()) Refused();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (Current()) Refused(error);
            else CreationQualitiesContinuationDiagnostic.Record(boundary, error);
        }
        finally
        {
            if (ReferenceEquals(_forwardLifetime, lifetime)) _forwardLifetime = null;
            if (Current() && !lifetime.IsCancellationRequested) Refresh();
        }
    }

    private static void AddDigest(VerticalStackLayout technical, string automationId, string digest)
    {
        Label label = NativeTheme.Body(digest, NativeTheme.Muted);
        label.AutomationId = automationId;
        label.LineBreakMode = LineBreakMode.CharacterWrap;
        technical.Add(label);
    }
}

/// <summary>Receipt acknowledgement; no direct character-apply action exists on this page.</summary>
public sealed class CreationQualitiesReceiptPage : NativePageBase
{
    private readonly Chummer.Application.Owners.OwnerContextStamp? _originalOwner;
    private readonly CharacterCreationQualitiesCheckpoint _checkpoint;
    private readonly CharacterCreationQualitiesDraftReceipt _receipt;
    private readonly CharacterCreationQualitiesCheckpointStore _store;
    private CancellationTokenSource? _forwardLifetime;
    private bool _nextStepUnavailable;
    private bool _acknowledged;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };

    internal CreationQualitiesReceiptPage(
        RunnerSessionCoordinator coordinator,
        CharacterCreationQualitiesCheckpoint checkpoint,
        CharacterCreationQualitiesDraftReceipt receipt,
        CharacterCreationQualitiesCheckpointStore store) : base(coordinator)
    {
        _originalOwner = coordinator.State.DisplayOwnerContext;
        _checkpoint = checkpoint ?? throw new ArgumentNullException(nameof(checkpoint));
        _receipt = receipt ?? throw new ArgumentNullException(nameof(receipt));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        if (!_checkpoint.IsStructurallyValid()
            || _checkpoint.Phase != CharacterCreationQualitiesCheckpointPhase.Applied
            || _checkpoint.Receipt != _receipt)
            throw new InvalidOperationException("The receipt page requires one exact durable Applied checkpoint.");
        Title = CreationFlowStrings.Get("Qualities.Receipt.PageTitle", "Qualities saved");
        AutomationId = "creation-qualities-receipt-page";
        Content = new ScrollView { Content = _body };
    }

    protected override void OnDisappearing()
    {
        _forwardLifetime?.Cancel();
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        _body.Clear();
        _body.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get("Qualities.Step4", "SR5 · 4 of 4")));
        if (!Coordinator.IsCreationQualitiesOwnerCurrent(_originalOwner))
        {
            _body.Add(NativeTheme.Body(CreationFlowStrings.Get("Qualities.Info.Stale",
                "Reopen Qualities for the current runner."), NativeTheme.Muted));
            return;
        }
        _body.Add(NativeTheme.Title(CreationFlowStrings.Get("Common.DraftSaved", "Creation draft saved")));
        VerticalStackLayout card = new() { Spacing = 6 };
        VerticalStackLayout technical = new() { Spacing = 6 };
        technical.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.Transaction", "Transaction"), _receipt.TransactionId.ToString("D")));
        technical.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.PreviousRevision", "Previous revision"), _receipt.PreviousContentRevision.ToString(CultureInfo.InvariantCulture)));
        technical.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.ContentRevision", "Content revision"), _receipt.ContentRevision.ToString(CultureInfo.InvariantCulture)));
        technical.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.SavedRevision", "Saved revision"), _receipt.SavedRevision.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Qualities.PositiveKarmaUsed", "Positive Karma used"), _checkpoint.Preview.PositiveQualityBudget.Used.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Qualities.NegativeKarmaUsed", "Negative Karma used"), $"-{_checkpoint.Preview.NegativeQualityBudget.Used.ToString(CultureInfo.InvariantCulture)}"));
        card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.KarmaRemaining", "Karma remaining"), CreationQualitiesPage.Signed(_checkpoint.Preview.KarmaRemaining)));
        technical.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.DocumentChanged", "Character document changed"), _receipt.CharacterDocumentChanged.ToString().ToLowerInvariant()));
        AddDigest(technical, "creation-qualities-receipt-digest", _receipt.ReceiptDigest);
        AddDigest(technical, "creation-qualities-receipt-draft-digest", _receipt.DraftDigest);
        AddDigest(technical, "creation-qualities-receipt-plan-digest", _receipt.PlanDigest);
        AddDigest(technical, "creation-qualities-receipt-command-digest", _receipt.CommandDigest);
        Border receiptCard = NativeTheme.Card(card);
        receiptCard.AutomationId = "creation-qualities-confirm-receipt";
        _body.Add(receiptCard);
        Label boundary = NativeTheme.Body(
            !_receipt.CharacterDocumentChanged
                ? CreationFlowStrings.Get(
                    "Qualities.Receipt.Safe",
                    "Your choices are saved. Their effects are applied when you finish creating your runner.")
                : CreationFlowStrings.Get(
                    "Qualities.Receipt.Unsafe",
                    "Unsafe receipt: the character document changed before finalization."),
            !_receipt.CharacterDocumentChanged ? NativeTheme.Muted : NativeTheme.Danger);
        boundary.AutomationId = "creation-qualities-receipt-finalization-state";
        _body.Add(boundary);
        if (_nextStepUnavailable)
            _body.Add(NativeTheme.Body(CreationFlowStrings.Get("Qualities.Review.NextUnavailable",
                "Your qualities are saved. The next step could not be opened. Try Continue again; this will not save twice."), NativeTheme.Muted));
        Button acknowledge = NativeTheme.PrimaryButton(_forwardLifetime is null
            ? CreationFlowStrings.Get("Qualities.Receipt.Continue", "Continue")
            : CreationFlowStrings.Get("Qualities.Review.OpeningNext", "Opening the next step…"));
        acknowledge.AutomationId = "creation-qualities-receipt-acknowledge";
        acknowledge.IsEnabled = _forwardLifetime is null && !_receipt.CharacterDocumentChanged
                                && _checkpoint.OwnsRecoveryRevision(Coordinator.State);
        acknowledge.Clicked += async (_, _) => await RunAsync(AcknowledgeAsync);
        _body.Add(acknowledge);
        _body.Add(NativeTheme.TechnicalDetails(technical, "creation-qualities-receipt-technical-details"));
    }

    private async Task AcknowledgeAsync()
    {
        if (_forwardLifetime is not null) return;
        long appearance = CaptureAppearanceGeneration();
        var navigation = Navigation;
        var stack = navigation.NavigationStack.ToArray();
        var display = Coordinator.State;
        bool Current() => IsCurrentAppearanceGeneration(appearance)
            && Coordinator.IsCreationQualitiesOwnerCurrent(_originalOwner)
            && Coordinator.IsCreationCatalogDisplayCurrent(display)
            && !_receipt.CharacterDocumentChanged && _checkpoint.OwnsRecoveryRevision(display)
            && ReferenceEquals(stack.LastOrDefault(), this)
            && navigation.NavigationStack.SequenceEqual(stack);
        if (!Current()) return;
        using var lifetime = new CancellationTokenSource();
        _forwardLifetime = lifetime;
        _nextStepUnavailable = false;
        Refresh();
        try
        {
            var loaded = await Coordinator.LoadCreationQualitiesForDisplayAsync(display, lifetime.Token);
            bool saved = await Task.Run(() => loaded.Value is { } state
                && CreationQualitiesPhoneAuthority.ReceiptMatches(_checkpoint, _receipt, state, display), lifetime.Token);
            if (!Current() || lifetime.IsCancellationRequested) return;
            if (!saved) { _nextStepUnavailable = true; return; }
            var next = await Coordinator.PrepareCreationAfterQualitiesPageAsync(display, lifetime.Token);
            if (!Current() || lifetime.IsCancellationRequested) return;
            if (next is null || !_acknowledged && !_store.TryAcknowledgeApplied(
                    CharacterCreationQualitiesCheckpointCas.From(_checkpoint), out _))
            { _nextStepUnavailable = true; return; }
            _acknowledged = true;
            await navigation.PushAsync(next, animated: false);
            if (navigation.NavigationStack.SequenceEqual(stack.Append(next))) navigation.RemovePage(this);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        { if (Current()) _nextStepUnavailable = true; }
        finally
        {
            if (ReferenceEquals(_forwardLifetime, lifetime)) _forwardLifetime = null;
            Refresh();
        }
    }

    private static void AddDigest(
        VerticalStackLayout card,
        string automationId,
        string digest)
    {
        Label label = NativeTheme.Body(digest, NativeTheme.Muted);
        label.AutomationId = automationId;
        label.LineBreakMode = LineBreakMode.CharacterWrap;
        card.Add(label);
    }
}
