using Chummer.Application.Characters;
using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed record Sr5CareerKnowledgeSkillWizardDependencies(
    Sr5CareerKnowledgeSkillCheckpointStore Store,
    ISr5CareerKnowledgeSkillCheckpointAuthority CheckpointAuthority);

/// <summary>
/// Phone-deep first step. The page only selects an exact Core quote and creates
/// a durable review checkpoint; no mutation is reachable from this surface.
/// </summary>
public sealed class Sr5CareerKnowledgeSkillWizardPage : NativePageBase
{
    private readonly CareerKnowledgeSkillAdvanceEditorState _editor;
    private readonly Sr5CareerKnowledgeSkillCoordinator _authority;
    private readonly Sr5CareerKnowledgeSkillCheckpointStore _store;
    private readonly ISr5CareerKnowledgeSkillCheckpointAuthority _checkpointAuthority;
    private readonly Guid _pageOwnerId;
    private readonly VerticalStackLayout _selection;
    private readonly Label _pendingSummary;
    private readonly Label _liveBalance;
    private readonly Picker _skills;
    private readonly Picker _mode;
    private readonly Entry _customName;
    private readonly Picker _customCategory;
    private readonly Button _quoteCustom;
    private CharacterCareerKnowledgeSkillLearningIntent? _selectedLearning;
    private IReadOnlyList<CharacterCareerKnowledgeSkillAdvanceQuote> _choices = [];
    private readonly Label _rating;
    private readonly Label _cost;
    private readonly Label _blocker;
    private readonly Label _recovery;
    private readonly Button _review;
    private readonly Button _resume;
    private readonly Button _resolve;
    private readonly Button _abandon;
    private CharacterCareerKnowledgeSkillAdvanceQuote? _selected;
    private Sr5CareerKnowledgeSkillDraft? _recoveryDraft;
    private Sr5CareerKnowledgeSkillCheckpoint? _checkpoint;
    private int _automaticResolutionStarted;
    private long _checkpointLoadGeneration;
    private bool _checkpointLoaded;
    private bool _checkpointBlocked;
    private bool _checkingAdvancement;
    private bool _creatingReview;

    public Sr5CareerKnowledgeSkillWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerKnowledgeSkillAdvanceEditorState editor)
        : this(coordinator, editor, CreateDependencies(coordinator, editor))
    {
    }

    private Sr5CareerKnowledgeSkillWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerKnowledgeSkillAdvanceEditorState editor,
        Sr5CareerKnowledgeSkillWizardDependencies dependencies)
        : this(
            coordinator,
            editor,
            new Sr5CareerKnowledgeSkillCoordinator(
                new RunnerSessionSr5CareerKnowledgeSkillPresenter(coordinator),
                dependencies.CheckpointAuthority),
            dependencies.Store,
            dependencies.CheckpointAuthority)
    {
    }

    private static Sr5CareerKnowledgeSkillWizardDependencies CreateDependencies(
        RunnerSessionCoordinator coordinator,
        CareerKnowledgeSkillAdvanceEditorState editor)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(editor);
        PreferencesSr5CareerCheckpointOwnerAuthority ownerAuthority = new();
        var account = coordinator.State.DisplayOwnerContext;
        Sr5CareerKnowledgeSkillLiveCheckpointAuthority checkpointAuthority = new(
            ownerAuthority,
            editor,
            () => new RunnerSessionSr5CareerKnowledgeSkillPresenter(coordinator).Binding, coordinator,
            account, () => coordinator.TryAcquireDamageJournalOwner(account, editor.WorkspaceId, out var lease) ? lease : null,
            selectionGeneration: () => coordinator.RunnerSelectionGeneration);
        return new(
            Sr5CareerKnowledgeSkillCheckpointStore.CreateDefault(checkpointAuthority),
            checkpointAuthority);
    }

    internal Sr5CareerKnowledgeSkillWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerKnowledgeSkillAdvanceEditorState editor,
        Sr5CareerKnowledgeSkillCoordinator authority,
        Sr5CareerKnowledgeSkillCheckpointStore store,
        ISr5CareerKnowledgeSkillCheckpointAuthority checkpointAuthority) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _checkpointAuthority = checkpointAuthority
            ?? throw new ArgumentNullException(nameof(checkpointAuthority));
        _pageOwnerId = _checkpointAuthority.CurrentOwnerId;
        Sr5CareerRunnerGuard.RequireCreated(
            new RunnerSessionSr5CareerKnowledgeSkillPresenter(coordinator).Binding);
        if (coordinator.State.WorkspaceId != editor.WorkspaceId
            || coordinator.State.ContentRevision != editor.ContentRevision)
        {
            throw new InvalidOperationException(
                Text("The SR5 Knowledge/Language route requires the current exact runner revision."));
        }

        Title = Text("Knowledge and languages");
        AutomationId = Sr5CareerWizardRoutes.KnowledgeSkillChoose;

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 1 of 3")));
        body.Add(NativeTheme.Title(Text("Knowledge and languages")));
        _selection = new VerticalStackLayout { Spacing = 14, IsVisible = false,
            AutomationId = "sr5-career-knowledge-skill-selection" };
        body.Add(_selection);
        _selection.Add(NativeTheme.Body(
            Text("Advance a saved skill, choose an enabled source, or enter a name and category. New languages start at rating 1 and are not native languages."),
            NativeTheme.Muted));

        _mode = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-career-knowledge-skill-mode",
            Title = Text("Action"),
            ItemsSource = new[] { Text("Advance a saved skill"), Text("Learn a Knowledge skill"), Text("Learn a language"), Text("Enter a Knowledge / language name") },
            SelectedIndex = editor.Skills.Count > 0 ? 0
                : editor.LearningSkills.Any(choice => choice.Quote.SkillType != "Language") ? 1 : 2,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _selection.Add(_mode);
        _selection.Add(NativeTheme.FieldLabel(Text("Knowledge / Language skill")));
        _skills = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-career-knowledge-skill-picker",
            Title = Text("Choose a skill"),
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _skills.SelectedIndexChanged += (_, _) => SelectKnowledgeSkill();
        _selection.Add(_skills);

        _customName = NativeTheme.WithColors(new Entry
        {
            AutomationId = "sr5-career-knowledge-custom-name",
            Placeholder = Text("Knowledge or language name"),
            MaxLength = CharacterCareerKnowledgeSkillAdvanceRules.MaximumNameLength,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        _customCategory = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-career-knowledge-custom-category",
            Title = Text("Category"),
            ItemsSource = editor.CustomLearningCategories.ToArray(),
            SelectedIndex = -1,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _quoteCustom = NativeTheme.SecondaryButton(Text("Check name and price"));
        _quoteCustom.AutomationId = "sr5-career-knowledge-custom-quote";
        _quoteCustom.Clicked += async (_, _) => await RunAsync(() =>
        {
            if (!CanChooseNew()) return Task.CompletedTask;
            if (_mode.SelectedIndex == 3
                && _editor.TryCreateNamedLearning(_customName.Text ?? "", _customCategory.SelectedItem as string ?? "", out var choice))
            {
                _selected = choice.Quote;
                _selectedLearning = choice.Intent;
            }
            else { _selected = null; _selectedLearning = null; }
            RefreshEnabledState();
            return Task.CompletedTask;
        });
        _customName.TextChanged += (_, _) => InvalidateNamedSelection();
        _customCategory.SelectedIndexChanged += (_, _) => InvalidateNamedSelection();
        _selection.Add(_customName);
        _selection.Add(_customCategory);
        _selection.Add(_quoteCustom);
        _rating = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _rating.AutomationId = "sr5-career-knowledge-skill-rating";
        _selection.Add(_rating);
        _cost = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _cost.AutomationId = "sr5-career-knowledge-skill-cost";
        _selection.Add(_cost);
        _blocker = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        _blocker.AutomationId = "sr5-career-knowledge-skill-blocker";
        _selection.Add(_blocker);
        _pendingSummary = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _pendingSummary.AutomationId = "sr5-career-knowledge-skill-pending";
        body.Add(_pendingSummary);
        _liveBalance = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _liveBalance.AutomationId = "sr5-career-knowledge-skill-live-balance";
        body.Add(_liveBalance);
        _recovery = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _recovery.AutomationId = "sr5-career-knowledge-skill-recovery";
        body.Add(_recovery);

        if (editor.OmittedSkillCount > 0 || editor.OmittedReceiptCount > 0)
        {
            Label omitted = NativeTheme.Body(
                Format(
                    "{0} knowledge skill quote(s) and {1} receipt(s) were omitted because exact authority could not be reproduced.",
                    editor.OmittedSkillCount.ToString(CultureInfo.InvariantCulture),
                    editor.OmittedReceiptCount.ToString(CultureInfo.InvariantCulture)),
                NativeTheme.Danger);
            omitted.AutomationId = "sr5-career-knowledge-skill-omitted";
            _selection.Add(NativeTheme.Card(omitted));
        }

        _review = NativeTheme.PrimaryButton(Text("Review exact advancement"));
        _review.AutomationId = "sr5-career-knowledge-skill-review";
        _review.Clicked += async (_, _) => await RunAsync(OpenReviewAsync);
        body.Add(_review);
        _resume = NativeTheme.SecondaryButton(Text("Resume reviewed advancement"));
        _resume.AutomationId = "sr5-career-knowledge-skill-resume";
        _resume.Clicked += async (_, _) => await RunAsync(ResumeReviewAsync);
        body.Add(_resume);
        _resolve = NativeTheme.PrimaryButton(Text("Check saved result"));
        _resolve.AutomationId = "sr5-career-knowledge-skill-resolve-outcome";
        _resolve.Clicked += async (_, _) => await RunAsync(ResolveCheckpointAsync);
        body.Add(_resolve);
        _abandon = NativeTheme.SecondaryButton(Text("Abandon reviewed draft"));
        _abandon.AutomationId = "sr5-career-knowledge-skill-abandon-reviewed";
        _abandon.Clicked += async (_, _) => await RunAsync(AbandonReviewedAsync);
        body.Add(_abandon);

        Button cancel = NativeTheme.SecondaryButton(Text("Cancel"));
        cancel.AutomationId = "sr5-career-knowledge-skill-cancel";
        cancel.Clicked += async (_, _) => await RunAsync(async () =>
        {
            long appearance = CaptureAppearanceGeneration();
            var binding = new RunnerSessionSr5CareerKnowledgeSkillPresenter(Coordinator).Binding;
            if (!_checkpointLoaded || !IsCurrentRequest(appearance, _checkpointLoadGeneration, binding)) return;
            if (_checkpoint is null) await Navigation.PopAsync();
            else if (_checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed) await AbandonReviewedAsync();
        });
        body.Add(cancel);
        _mode.SelectedIndexChanged += (_, _) => SelectMode();
        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // A child review page may have durably moved Applying back to
        // Reviewed, or forward to Applied, while this chooser was hidden.
        // Re-read the journal before deciding whether recovery may run.
        await LoadRecoveryCheckpointAsync(cancellationToken);
        RefreshEnabledState();
        if (_checkpointLoaded && !_checkpointBlocked
            && _checkpoint?.Phase is (Sr5CareerCheckpointPhase.Applying
            or Sr5CareerCheckpointPhase.Applied)
            && _checkpointAuthority.OwnsCurrentRunner(_checkpoint)
            && Interlocked.CompareExchange(ref _automaticResolutionStarted, 1, 0) == 0)
        {
            await RunAsync(ResolveCheckpointAsync);
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    protected override void Refresh() => RefreshEnabledState();

    private bool OwnsPageRunner()
        => _pageOwnerId != Guid.Empty && _checkpointAuthority.CurrentOwnerId == _pageOwnerId
            && Coordinator.State.WorkspaceId == _editor.WorkspaceId
            && Sr5CareerWizardCatalog.IsSr5CareerRunner(
                Coordinator.State.Profile?.Created == true, Coordinator.State.Rules?.GameEdition);

    private bool IsCurrentRequest(long appearance, long loadGeneration, Sr5CareerRunnerBinding binding)
        => IsCurrentAppearanceGeneration(appearance) && OwnsPageRunner()
            && loadGeneration == _checkpointLoadGeneration
            && new RunnerSessionSr5CareerKnowledgeSkillPresenter(Coordinator).Binding == binding
            && Navigation.ModalStack.Count == 0
            && (Navigation.NavigationStack.Count == 0 || Navigation.NavigationStack.Last() == this);

    private bool CanChooseNew()
        => _checkpointLoaded && !_checkpointBlocked && _checkpoint is null
            && !_creatingReview && !_checkingAdvancement && OwnsPageRunner()
            && IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())
            && Navigation.ModalStack.Count == 0
            && (Navigation.NavigationStack.Count == 0 || Navigation.NavigationStack.Last() == this)
            && Coordinator.State.ContentRevision == _editor.ContentRevision
            && Coordinator.State.SavedRevision == _editor.ContentRevision
            && !Coordinator.State.IsDirty && string.IsNullOrWhiteSpace(Coordinator.State.Error);

    private static string KnowledgeSkillLabel(CharacterCareerKnowledgeSkillAdvanceQuote skill)
    {
        var preview = KnowledgeSkillPreview.From(skill);
        return preview.NextRating is int next && preview.Cost is int cost
            ? Format(
                "{0} · {1} · {2} → {3} · {4} Karma",
                skill.Name,
                skill.SkillType,
                skill.TotalBaseRating.ToString(CultureInfo.InvariantCulture),
                next.ToString(CultureInfo.InvariantCulture),
                cost.ToString(CultureInfo.InvariantCulture))
            : Format(
                "{0} · {1} · rating {2} · blocked",
                skill.Name,
                skill.SkillType,
                skill.TotalBaseRating.ToString(CultureInfo.InvariantCulture));
    }

    private void SelectMode()
    {
        if (!CanChooseNew()) return;
        bool named = _mode.SelectedIndex == 3;
        _customName.IsVisible = _customCategory.IsVisible = _quoteCustom.IsVisible = named;
        _skills.IsVisible = !named;
        _selectedLearning = null;
        _choices = named ? [] : _mode.SelectedIndex == 0 ? _editor.Skills
            : _editor.LearningSkills.Where(choice =>
                (choice.Quote.SkillType == "Language") == (_mode.SelectedIndex == 2))
                .Select(choice => choice.Quote).ToArray();
        _skills.ItemsSource = _choices.Select(KnowledgeSkillLabel).ToArray();
        _skills.SelectedIndex = _choices.Count > 0 ? 0 : -1;
        SelectKnowledgeSkill();
    }

    private void InvalidateNamedSelection()
    {
        if (!CanChooseNew() || _mode.SelectedIndex != 3) return;
        _selected = null;
        _selectedLearning = null;
        RefreshEnabledState();
    }

    private void SelectKnowledgeSkill()
    {
        if (!CanChooseNew()) return;
        _selectedLearning = null;
        _selected = _skills.SelectedIndex >= 0
            && _skills.SelectedIndex < _choices.Count
            ? _choices[_skills.SelectedIndex]
            : null;
        RefreshEnabledState();
    }

    private void RefreshEnabledState()
    {
        bool sr5 = Sr5CareerWizardCatalog.IsSr5CareerRunner(
            Coordinator.State.Profile?.Created == true,
            Coordinator.State.Rules?.GameEdition);
        bool revisionMatches = OwnsPageRunner()
            && Coordinator.State.WorkspaceId == _editor.WorkspaceId
            && Coordinator.State.ContentRevision == _editor.ContentRevision;
        bool reviewedOwned = _checkpointLoaded && !_checkpointBlocked && OwnsPageRunner()
            && _checkpoint is not null
            && _recoveryDraft is not null
            && _checkpoint.MatchesActionDraft(_recoveryDraft)
            && _checkpointAuthority.OwnsReviewed(_checkpoint);
        bool discardOwned = _checkpointLoaded && !_checkpointBlocked && OwnsPageRunner()
            && CanDiscardSuperseded(_checkpoint);
        bool canChoose = CanChooseNew();
        bool savedOwned = _checkpointLoaded && !_checkpointBlocked && OwnsPageRunner()
            && _checkpoint is not null && (_checkpointAuthority.OwnsCurrentRunner(_checkpoint) || discardOwned);
        _selection.IsVisible = canChoose;
        _review.IsVisible = canChoose;
        _mode.IsEnabled = canChoose;
        _customName.IsEnabled = _customCategory.IsEnabled = _quoteCustom.IsEnabled = canChoose;
        _skills.IsEnabled = canChoose && _choices.Count > 0;
        _pendingSummary.IsVisible = savedOwned;
        _pendingSummary.Text = savedOwned
            ? Format("Reviewed {0} {1} → {2}\nCost {3} Karma · Expected balance {4} Karma",
                string.Join(" · ", new[] { _checkpoint!.Draft.Quote.Name, _checkpoint.Draft.Quote.SkillType,
                    _checkpoint.Draft.Quote.SkillCategory }.Distinct()),
                _checkpoint.Draft.Quote.TotalBaseRating, _checkpoint.Draft.Quote.TotalBaseRating + 1,
                _checkpoint.Draft.Quote.KarmaCost, _checkpoint.Draft.Plan.SavedCharacterKarma)
            : string.Empty;
        // A current editor balance is separate from the original review's expected balance.
        // Do not infer a live balance from a stale or contradictory projection.
        int[] balances = savedOwned && revisionMatches
            ? _editor.Skills.Concat(_editor.LearningSkills.Select(choice => choice.Quote))
                .Where(CharacterCareerKnowledgeSkillAdvanceRules.IsCoherent)
                .Select(quote => quote.AvailableKarma).Distinct().Take(2).ToArray()
            : [];
        _liveBalance.IsVisible = balances.Length == 1;
        _liveBalance.Text = balances.Length == 1 ? Format("{0} Karma available", balances[0]) : string.Empty;
        if (!canChoose)
        {
            _rating.Text = _cost.Text = string.Empty;
        }
        else if (_selected is null)
        {
            _rating.Text = Text("No exact knowledge skill quote is available.");
            _cost.Text = string.Empty;
        }
        else
        {
            var preview = KnowledgeSkillPreview.From(_selected);
            string current = _selected.TotalBaseRating.ToString(CultureInfo.InvariantCulture);
            string maximum = _selected.RatingMaximum.ToString(CultureInfo.InvariantCulture);
            string available = _selected.AvailableKarma.ToString(CultureInfo.InvariantCulture);
            _rating.Text = preview.NextRating is int next
                ? Format("Current {0} · after {1} · maximum {2}", current, next.ToString(CultureInfo.InvariantCulture), maximum)
                : Format("Current {0} · maximum {1}", current, maximum);
            _cost.Text = preview.Cost is not int cost
                ? Format("{0} Karma available", available)
                : preview.RemainingKarma is int remaining
                    ? Format("Cost {0} Karma · available {1} · after {2}",
                        cost.ToString(CultureInfo.InvariantCulture), available, remaining.ToString(CultureInfo.InvariantCulture))
                    : Format("Cost {0} Karma · available {1}", cost.ToString(CultureInfo.InvariantCulture), available);
        }
        _blocker.Text = !sr5
            ? Text("This action is available only to a created SR5 runner.")
            : !revisionMatches
                ? Text("This runner changed. Reopen knowledge skill advancement.")
                : _selected is null
                    ? _mode.SelectedIndex == 3
                        ? Text("Enter an exact name and supported category, then check the price. A catalog name must use its own category.")
                        : Text("No available skills in this action. Check your sources or choose another action.")
                    : Sr5CareerKnowledgeSkillDraft.BlockerText(_selected.Blocker);
        _review.IsEnabled = canChoose
            && _selected is { CanAdvance: true }
            && CharacterCareerKnowledgeSkillAdvanceRules.IsCoherent(_selected);
        _resume.IsVisible = reviewedOwned;
        _resume.IsEnabled = revisionMatches && reviewedOwned;
        _resolve.IsVisible = savedOwned && _checkpoint?.Phase is (Sr5CareerCheckpointPhase.Applying
            or Sr5CareerCheckpointPhase.Applied);
        _resolve.IsEnabled = _resolve.IsVisible && !_checkingAdvancement;
        _resolve.Text = Text(_checkingAdvancement ? "Checking saved advancement…" : "Check saved result");
        _abandon.IsVisible = reviewedOwned || discardOwned;
        _abandon.IsEnabled = revisionMatches && _abandon.IsVisible;
        if (!OwnsPageRunner())
            _recovery.Text = Text("Reopen the original runner with the same account to check the saved advancement.");
    }

    private async Task OpenReviewAsync()
    {
        if (!CanChooseNew() || _selected is not { CanAdvance: true }) return;
        long appearance = CaptureAppearanceGeneration();
        long generation = _checkpointLoadGeneration;
        var binding = new RunnerSessionSr5CareerKnowledgeSkillPresenter(Coordinator).Binding;
        Sr5CareerRunnerGuard.RequireCreated(
            new RunnerSessionSr5CareerKnowledgeSkillPresenter(Coordinator).Binding);
        if (!Sr5CareerKnowledgeSkillDraft.TryCreate(
                _editor,
                _selected,
                _checkpointAuthority.CurrentOwnerId,
                Guid.NewGuid(),
                DateTime.Now,
                out Sr5CareerKnowledgeSkillDraft draft,
                out string blocker,
                _selectedLearning))
        {
            await DisplayAlertAsync(Text("Cannot review"), blocker, Text("OK"));
            return;
        }
        if (!draft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision))
        {
            await DisplayAlertAsync(
                Text("Runner changed"),
                Text("Reopen knowledge skill advancement."),
                Text("OK"));
            return;
        }

        Sr5CareerKnowledgeSkillCheckpoint candidate = Sr5CareerKnowledgeSkillCheckpoint.FromDraft(draft);
        if (_checkpointAuthority is Sr5CareerKnowledgeSkillLiveCheckpointAuthority live)
            candidate = live.BindStandaloneReview(candidate);
        _creatingReview = true;
        _checkpointLoaded = false;
        RefreshEnabledState();
        try
        {
            var created = await Task.Run(() =>
            {
                bool success = _store.TryCreate(candidate, out var saved, out var failure);
                return (Success: success, Saved: saved, Blocker: failure);
            });
            Sr5CareerKnowledgeSkillCheckpoint stored = created.Saved;
            if (!IsCurrentRequest(appearance, generation, binding))
            {
                // Creation may have completed after a newer journal read. Only a
                // fresh read may unlock choices; the old callback cannot navigate.
                await LoadRecoveryCheckpointAsync();
                return;
            }
            if (!created.Success)
            {
                await LoadRecoveryCheckpointAsync();
                return;
            }
            _checkpointLoaded = true;
            _checkpoint = stored;
            if (!_checkpointAuthority.OwnsReviewed(stored)) return;
            _recoveryDraft = draft;
            RefreshEnabledState();
            await Navigation.PushAsync(new Sr5CareerKnowledgeSkillReviewPage(
                Coordinator,
                draft,
                stored,
                _authority,
                _store,
                _checkpointAuthority));
        }
        finally
        {
            _creatingReview = false;
            if (IsCurrentAppearanceGeneration(appearance))
            {
                if (CanChooseNew()) SelectMode();
                RefreshEnabledState();
            }
        }
    }

    private async Task ResumeReviewAsync()
    {
        var binding = new RunnerSessionSr5CareerKnowledgeSkillPresenter(Coordinator).Binding;
        if (!_checkpointLoaded || _checkpointBlocked || !OwnsPageRunner()
            || !IsCurrentRequest(CaptureAppearanceGeneration(), _checkpointLoadGeneration, binding)) return;
        if (_recoveryDraft is null
            || _checkpoint is null
            || !_checkpointAuthority.OwnsReviewed(_checkpoint)
            || !_checkpoint.MatchesActionDraft(_recoveryDraft)
            || !_recoveryDraft.Matches(
                Coordinator.State.WorkspaceId,
                Coordinator.State.ContentRevision))
        {
            await DisplayAlertAsync(
                Text("Draft cannot resume"),
                Text("The saved review no longer owns this exact runner revision."),
                Text("OK"));
            return;
        }
        await Navigation.PushAsync(new Sr5CareerKnowledgeSkillReviewPage(
            Coordinator,
            _recoveryDraft,
            _checkpoint,
            _authority,
            _store,
            _checkpointAuthority));
    }

    private async Task ResolveCheckpointAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        long generation = _checkpointLoadGeneration;
        var binding = new RunnerSessionSr5CareerKnowledgeSkillPresenter(Coordinator).Binding;
        if (!_checkpointLoaded || _checkpointBlocked || _checkingAdvancement
            || !IsCurrentRequest(appearance, generation, binding)
            || _checkpoint is not { Phase: Sr5CareerCheckpointPhase.Applying or Sr5CareerCheckpointPhase.Applied } original
            || !_checkpointAuthority.OwnsCurrentRunner(original)) return;

        bool Current() => IsCurrentRequest(appearance, generation, binding)
            && ReferenceEquals(_checkpoint, original) && _checkpointAuthority.OwnsCurrentRunner(original);
        _checkingAdvancement = true;
        RefreshEnabledState();
        try
        {
            var resolution = await _authority.ResolveAsync(original);
            if (!Current()) return;
            if (resolution.Status == Sr5CareerKnowledgeSkillRecoveryStatus.OutcomeUnknown
                || original.Phase == Sr5CareerCheckpointPhase.Applied
                    && resolution.Status != Sr5CareerKnowledgeSkillRecoveryStatus.AppliedVerified)
            {
                ShowUnknownResult();
                return;
            }

            Sr5CareerKnowledgeSkillCheckpoint stored = original;
            if (original.Phase == Sr5CareerCheckpointPhase.Applying)
            {
                var outcome = await Task.Run(() =>
                {
                    bool recorded = _store.TryRecordAuthoritativeResolution(
                        Sr5CareerKnowledgeSkillCheckpointCas.From(original), resolution, out var saved, out _);
                    return (Recorded: recorded, Saved: saved);
                });
                if (!Current()) return;
                if (!outcome.Recorded)
                {
                    await LoadRecoveryCheckpointAsync();
                    return;
                }
                stored = outcome.Saved;
            }
            else
            {
                // Applied has no recording CAS. Still require the same durable journal
                // before presenting a late read result; never acknowledge it here.
                bool unchanged = await Task.Run(() => _store.TryRead(out var saved, out var blocker)
                    && string.IsNullOrWhiteSpace(blocker)
                    && Sr5CareerKnowledgeSkillCheckpointCas.From(original).Matches(saved));
                if (!Current()) return;
                if (!unchanged)
                {
                    await LoadRecoveryCheckpointAsync();
                    return;
                }
            }
            _checkpoint = stored;
            if (resolution.Status == Sr5CareerKnowledgeSkillRecoveryStatus.AppliedVerified
                && stored.Phase == Sr5CareerCheckpointPhase.Applied && resolution.Receipt is { } receipt)
            {
                _recovery.Text = Text("The saved receipt confirms this advancement.");
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
                await Navigation.PushAsync(new Sr5CareerKnowledgeSkillReceiptPage(
                    Coordinator, receipt, stored, _store, _checkpointAuthority));
                return;
            }

            await LoadRecoveryCheckpointAsync();
            if (!IsCurrentAppearanceGeneration(appearance) || !OwnsPageRunner()
                || _checkpoint is null || !_checkpoint.MatchesActionDraft(original.Draft)
                || !_checkpointAuthority.OwnsReviewed(_checkpoint)) return;
            _recovery.Text = Text("This advancement was not saved. Resume the review to confirm it.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        }
        catch (Exception)
        {
            // Lookup failure is uncertainty, not permission to repeat the advance.
            if (Current()) ShowUnknownResult();
        }
        finally
        {
            _checkingAdvancement = false;
            // A newer appearance may have reloaded the checkpoint while this
            // lookup was pending. Refresh its controls from current authority;
            // the old result still cannot update the journal or navigate.
            if (IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())) RefreshEnabledState();
        }
    }

    private void ShowUnknownResult()
    {
        _recovery.Text = Text("The previous result is still unknown. Check again before making another change.");
        NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
    }

    private bool CanDiscardSuperseded(Sr5CareerKnowledgeSkillCheckpoint? checkpoint)
        => checkpoint is not null && _checkpointAuthority is Sr5CareerKnowledgeSkillLiveCheckpointAuthority live
            && live.CanDiscardSuperseded(checkpoint);

    private async Task AbandonReviewedAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        long generation = _checkpointLoadGeneration;
        var binding = new RunnerSessionSr5CareerKnowledgeSkillPresenter(Coordinator).Binding;
        if (!_checkpointLoaded || _checkpointBlocked || !IsCurrentRequest(appearance, generation, binding)) return;
        bool superseded = CanDiscardSuperseded(_checkpoint);
        if (_checkpoint is null || (!superseded && !_checkpointAuthority.OwnsReviewed(_checkpoint)))
        {
            await DisplayAlertAsync(
                Text("Cannot abandon"),
                Text("Only the current owner and exact runner revision may abandon this review."),
                Text("OK"));
            return;
        }
        var original = _checkpoint;
        var expected = Sr5CareerKnowledgeSkillCheckpointCas.From(original);
        bool confirmed = await DisplayAlertAsync(
            Text("Abandon reviewed knowledge skill?"),
            Text("This removes only the durable review checkpoint and does not change the runner."),
            Text("Abandon"),
            Text("Keep"));
        if (!confirmed || !IsCurrentRequest(appearance, generation, binding)
            || !ReferenceEquals(_checkpoint, original)
            || !(superseded ? CanDiscardSuperseded(original) : _checkpointAuthority.OwnsReviewed(original)))
        {
            return;
        }
        var removed = await Task.Run(() =>
        {
            string failure;
            bool success = superseded
                ? _store.TryDiscardSuperseded(original, out failure)
                : _store.TryDeleteReviewed(expected, out failure);
            return (Success: success, Blocker: failure);
        });
        if (!IsCurrentRequest(appearance, generation, binding) || !ReferenceEquals(_checkpoint, original)) return;
        string blocker = removed.Blocker;
        if (!removed.Success)
        {
            await DisplayAlertAsync(Text("Checkpoint not deleted"), blocker, Text("OK"));
            return;
        }
        _checkpoint = null;
        _recoveryDraft = null;
        _recovery.Text = string.Empty;
        SelectMode();
        RefreshEnabledState();
    }

    private async Task LoadRecoveryCheckpointAsync(CancellationToken cancellationToken = default)
    {
        long appearance = CaptureAppearanceGeneration();
        long generation = ++_checkpointLoadGeneration;
        var binding = new RunnerSessionSr5CareerKnowledgeSkillPresenter(Coordinator).Binding;
        _checkpointLoaded = false;
        _selected = null;
        _selectedLearning = null;
        _recovery.Text = Text("Checking saved actions…");
        NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        RefreshEnabledState();
        if (!IsCurrentRequest(appearance, generation, binding)) return;
        var loaded = await Task.Run(() =>
        {
            bool found = _store.TryRead(out var saved, out var failure);
            return (Found: found, Saved: saved, Blocker: failure);
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrentRequest(appearance, generation, binding)) return;
        _checkpointLoaded = true;
        _checkpointBlocked = !string.IsNullOrWhiteSpace(loaded.Blocker);
        _checkpoint = loaded.Found ? loaded.Saved : null;
        _recoveryDraft = null;
        if (_checkpointBlocked)
        {
            _recovery.Text = Text("The review or result is unavailable. Reload to inspect the original operation before trying another change.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
        }
        else if (_checkpoint is null)
        {
            _recovery.Text = string.Empty;
            SelectMode();
        }
        else if (CanDiscardSuperseded(_checkpoint))
        {
            _recovery.Text = Text("The runner changed since this Knowledge/Language review. Discard it to choose again.");
        }
        else if (!OwnsPageRunner() || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint))
        {
            _recovery.Text = Text("Reopen the original runner with the same account to check the saved advancement.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
        }
        else if (_checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            if (_checkpoint.TryResume(_editor, out var draft, out _)
                && _checkpointAuthority.OwnsReviewed(_checkpoint))
            {
                _recoveryDraft = draft;
                _recovery.Text = Text("You can resume your review. No Karma has been spent.");
            }
            else
            {
                _recovery.Text = Text("Open the original runner and account to review this advancement. If the runner changed, discard the old review first.");
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            }
        }
        else
        {
            _recovery.Text = Text(_checkpoint.Phase == Sr5CareerCheckpointPhase.Applying
                ? "Check whether this advancement was saved. Checking will not spend Karma again."
                : "This advancement was saved. Open the receipt to see the new rating and Karma balance.");
        }
        RefreshEnabledState();
    }

}

/// <summary>
/// Step two is a pure preview. Apply is exposed only after the durable CAS
/// journal has moved this exact owner/action from Reviewed to Applying.
/// </summary>
public sealed class Sr5CareerKnowledgeSkillReviewPage : NativePageBase
{
    private readonly Sr5CareerKnowledgeSkillDraft _draft;
    private Sr5CareerKnowledgeSkillCheckpoint _checkpoint;
    private readonly Sr5CareerKnowledgeSkillCoordinator _authority;
    private readonly Sr5CareerKnowledgeSkillCheckpointStore _store;
    private readonly ISr5CareerKnowledgeSkillCheckpointAuthority _checkpointAuthority;
    private readonly Button _apply;
    private readonly Label _blocker;
    private int _attempted;

    internal Sr5CareerKnowledgeSkillReviewPage(
        RunnerSessionCoordinator coordinator,
        Sr5CareerKnowledgeSkillDraft draft,
        Sr5CareerKnowledgeSkillCheckpoint checkpoint,
        Sr5CareerKnowledgeSkillCoordinator authority,
        Sr5CareerKnowledgeSkillCheckpointStore store,
        ISr5CareerKnowledgeSkillCheckpointAuthority checkpointAuthority) : base(coordinator)
    {
        _draft = draft ?? throw new ArgumentNullException(nameof(draft));
        _checkpoint = checkpoint ?? throw new ArgumentNullException(nameof(checkpoint));
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _checkpointAuthority = checkpointAuthority
            ?? throw new ArgumentNullException(nameof(checkpointAuthority));
        if (!_checkpoint.MatchesActionDraft(_draft)
            || !_checkpointAuthority.OwnsReviewed(_checkpoint))
        {
            throw new InvalidOperationException(
                Text("The knowledge skill preview does not own its durable review checkpoint."));
        }

        Title = Text("Review knowledge skill");
        AutomationId = Sr5CareerWizardRoutes.KnowledgeSkillReview;
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 2 of 3")));
        body.Add(NativeTheme.Title(Text(_draft.LearningIntent is null ? "Review advancement" : "Review learning")));
        VerticalStackLayout diff = new() { Spacing = 8 };
        diff.Add(NativeTheme.Metric(Text("Knowledge / Language"), $"{_draft.Quote.Name} · {_draft.Quote.SkillType}"));
        diff.Add(NativeTheme.Metric(
            Text("Rating"),
            $"{_draft.Quote.TotalBaseRating} → {_draft.Quote.TotalBaseRating + 1}"));
        diff.Add(NativeTheme.Metric(
            Text("Runner Karma"),
            $"{_draft.Quote.AvailableKarma} → {_draft.Plan.SavedCharacterKarma}"));
        diff.Add(NativeTheme.Metric(Text("Karma cost"), _draft.Quote.KarmaCost.ToString(CultureInfo.InvariantCulture)));
        body.Add(NativeTheme.Card(diff));
        _blocker = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        body.Add(_blocker);
        _apply = NativeTheme.PrimaryButton(Text(_draft.LearningIntent is null ? "Confirm advancement" : "Confirm learning"));
        _apply.AutomationId = "sr5-career-knowledge-skill-apply";
        _apply.Clicked += async (_, _) =>
        {
            if (!IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())) return;
            if (Interlocked.CompareExchange(ref _attempted, 1, 0) == 0)
            {
                RefreshEnabledState();
                await RunAsync(ApplyAsync);
            }
        };
        body.Add(_apply);
        Button cancel = NativeTheme.SecondaryButton(Text("Cancel"));
        cancel.AutomationId = "sr5-career-knowledge-skill-review-cancel";
        cancel.Clicked += async (_, _) => await RunAsync(async () =>
        {
            long appearance = CaptureAppearanceGeneration();
            // RunAsync admits the action before checking page lifetime. A retained
            // Cancel must not schedule deletion for a hidden or covered review.
            if (!IsCurrentReviewAppearance(appearance)
                || Volatile.Read(ref _attempted) != 0 || !_checkpoint.MatchesActionDraft(_draft)
                || !_checkpointAuthority.OwnsReviewed(_checkpoint)) return;
            var expected = Sr5CareerKnowledgeSkillCheckpointCas.From(_checkpoint);
            var removed = await Task.Run(() =>
            {
                bool success = _store.TryDeleteReviewed(expected, out var failure);
                return (Success: success, Blocker: failure);
            });
            if (!IsCurrentReviewAppearance(appearance) || _checkpointAuthority.CurrentOwnerId == Guid.Empty
                || !_checkpointAuthority.OwnsReviewed(_checkpoint)) return;
            if (removed.Success) await Navigation.PopAsync();
            else await DisplayAlertAsync(Text("Review remains pending"), removed.Blocker, Text("OK"));
        });
        body.Add(cancel);
        if (NativeTheme.TechnicalDetailsEnabled)
        {
            AddTechnicalDetails();
        }
        Content = new ScrollView { Content = body };
        RefreshEnabledState();

        void AddTechnicalDetails()
        {
            VerticalStackLayout technical = new() { Spacing = 8 };
            technical.Add(NativeTheme.Metric(Text("Skill Karma points"),
                $"{_draft.Quote.KarmaPoints} → {_draft.Plan.SavedSkillKarmaPoints}"));
            technical.Add(NativeTheme.Metric(Text("Maximum"), _draft.Quote.RatingMaximum.ToString(CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(
                Text("Source identity"),
                _draft.Quote.Identity.SourceSkillId?.ToString("D") ?? Text("custom saved skill")));
            technical.Add(NativeTheme.Metric(Text("Expense"), _draft.Plan.ExpenseReason));
            technical.Add(NativeTheme.Metric(Text("Expense identity"), _draft.Plan.ExpenseId.ToString("D")));
            technical.Add(NativeTheme.Metric(Text("Date"), _draft.Plan.ExpenseDateLocal.ToString("O", CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(Text("Undo"), $"{_draft.Plan.KarmaUndoType} · {_draft.Plan.UndoObjectId}"));
            technical.Add(NativeTheme.Body(
                Text("The exact checkpoint moves to Applying before mutation. Success is shown only after atomic save and a fresh recoverable receipt projection match the reviewed identity, costs and digests."),
                NativeTheme.Muted));
            body.Add(NativeTheme.TechnicalDetails(technical, "sr5-career-knowledge-skill-review-details"));
        }
    }

    protected override void Refresh() => RefreshEnabledState();

    private bool IsCurrentReviewAppearance(long appearance)
        => IsCurrentAppearanceGeneration(appearance)
            && Navigation.ModalStack.Count == 0
            && (Navigation.NavigationStack.Count == 0 || Navigation.NavigationStack.Last() == this);

    private void RefreshEnabledState()
    {
        bool current = _draft.Matches(
                Coordinator.State.WorkspaceId,
                Coordinator.State.ContentRevision)
            && _checkpoint.MatchesActionDraft(_draft)
            && _checkpointAuthority.OwnsReviewed(_checkpoint);
        bool attempted = Volatile.Read(ref _attempted) != 0;
        _apply.IsEnabled = current && !attempted;
        _blocker.Text = !current
            ? Text("The runner revision, owner, quote, or durable checkpoint changed. This preview cannot apply.")
            : attempted
                ? Text("The one-shot apply is running or awaiting authoritative recovery.")
                : string.Empty;
    }

    private async Task ApplyAsync()
    {
        if (!IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())) return;
        if (!_checkpoint.MatchesActionDraft(_draft)
            || !_checkpointAuthority.OwnsReviewed(_checkpoint))
        {
            await DisplayAlertAsync(
                Text("Apply blocked"),
                Text("The exact reviewed action no longer owns this runner."),
                Text("OK"));
            return;
        }
        long appearance = CaptureAppearanceGeneration();
        var expected = Sr5CareerKnowledgeSkillCheckpointCas.From(_checkpoint);
        // Commit blocks until disk completion. Departure does not cancel the
        // confirmed operation; only presentation is tied to this appearance.
        var transition = await Task.Run(() =>
        {
            bool began = _store.TryBeginApply(expected, out var saved, out var failure);
            return (Began: began, Saved: saved, Blocker: failure);
        });
        Sr5CareerKnowledgeSkillCheckpoint applying = transition.Saved;
        string blocker = transition.Blocker;
        if (!transition.Began)
        {
            if (!IsCurrentAppearanceGeneration(appearance) || _checkpointAuthority.CurrentOwnerId == Guid.Empty) return;
            await DisplayAlertAsync(
                Text("Apply blocked"),
                blocker,
                Text("OK"));
            return;
        }
        _checkpoint = applying;
        // Recheck the original owner/runner after waiting for storage, even if
        // this page is no longer visible. The coordinator checks the lease too.
        if (!_checkpointAuthority.OwnsCurrentRunner(applying)
            || !_draft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision)
            || Coordinator.State.SavedRevision != _draft.ExpectedContentRevision
            || Coordinator.State.IsDirty) return;
        RefreshEnabledState();
        Sr5CareerKnowledgeSkillApplyResult result = await _authority.ApplyAsync(
            _draft,
            applying,
            _store);
        if (result.Status == Sr5CareerKnowledgeSkillApplyStatus.OutcomeUnknown)
        {
            if (!IsCurrentAppearanceGeneration(appearance) || _checkpointAuthority.CurrentOwnerId == Guid.Empty) return;
            await DisplayAlertAsync(
                Text("Outcome unresolved"),
                Format("{0} The Applying checkpoint cannot be cleared or replayed.", result.Message),
                Text("OK"));
            return;
        }
        var outcome = await Task.Run(() =>
        {
            bool recorded = _store.TryRecordAuthoritativeResolution(
                Sr5CareerKnowledgeSkillCheckpointCas.From(applying), result.Resolution, out var saved, out var failure);
            return (Recorded: recorded, Saved: saved, Blocker: failure);
        });
        if (!IsCurrentAppearanceGeneration(appearance) || _checkpointAuthority.CurrentOwnerId == Guid.Empty) return;
        Sr5CareerKnowledgeSkillCheckpoint resolved = outcome.Saved;
        blocker = outcome.Blocker;
        if (!outcome.Recorded)
        {
            await DisplayAlertAsync(Text("Outcome not checkpointed"), blocker, Text("OK"));
            return;
        }
        _checkpoint = resolved;
        if (!_checkpointAuthority.OwnsCurrentRunner(resolved)) return;
        if (result.Status == Sr5CareerKnowledgeSkillApplyStatus.RejectedBeforeMutation)
        {
            await DisplayAlertAsync(
                Text("Not applied"),
                Text("Fresh typed projections prove no knowledge skill or receipt mutation was saved. Return and resume the review before retrying."),
                Text("OK"));
            return;
        }

        await Navigation.PushAsync(new Sr5CareerKnowledgeSkillReceiptPage(
            Coordinator,
            result.Receipt!,
            resolved,
            _store,
            _checkpointAuthority));
    }
}

public sealed class Sr5CareerKnowledgeSkillReceiptPage : NativePageBase
{
    private readonly CharacterCareerKnowledgeSkillAdvanceReceipt _receipt;
    private readonly Sr5CareerKnowledgeSkillCheckpoint _checkpoint;
    private readonly Sr5CareerKnowledgeSkillCheckpointStore _store;
    private readonly ISr5CareerKnowledgeSkillCheckpointAuthority _checkpointAuthority;
    private readonly Label _durability;

    internal Sr5CareerKnowledgeSkillReceiptPage(
        RunnerSessionCoordinator coordinator,
        CharacterCareerKnowledgeSkillAdvanceReceipt receipt,
        Sr5CareerKnowledgeSkillCheckpoint checkpoint,
        Sr5CareerKnowledgeSkillCheckpointStore store,
        ISr5CareerKnowledgeSkillCheckpointAuthority checkpointAuthority) : base(coordinator)
    {
        _receipt = receipt ?? throw new ArgumentNullException(nameof(receipt));
        _checkpoint = checkpoint ?? throw new ArgumentNullException(nameof(checkpoint));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _checkpointAuthority = checkpointAuthority
            ?? throw new ArgumentNullException(nameof(checkpointAuthority));
        if (checkpoint.Phase != Sr5CareerCheckpointPhase.Applied
            || !Sr5CareerKnowledgeSkillCoordinator.ReceiptMatchesDraft(checkpoint.Draft, receipt)
            || !_checkpointAuthority.OwnsCurrentRunner(checkpoint))
        {
            throw new InvalidOperationException(
                Text("The typed knowledge skill receipt does not own the resolved checkpoint."));
        }

        Title = Text("Knowledge / Language receipt");
        AutomationId = Sr5CareerWizardRoutes.KnowledgeSkillReceipt;
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 3 of 3")));
        body.Add(NativeTheme.Title(Text("Advancement saved")));
        VerticalStackLayout details = new() { Spacing = 8 };
        details.Add(NativeTheme.Metric(Text("Knowledge / Language"), $"{receipt.Name} · {receipt.SkillType}"));
        details.Add(NativeTheme.Metric(Text("Rating"), $"{checkpoint.Draft.Quote.TotalBaseRating} → {checkpoint.Draft.Quote.TotalBaseRating + 1}"));
        details.Add(NativeTheme.Metric(Text("Runner Karma"), $"{receipt.CharacterKarmaBefore} → {receipt.CharacterKarmaAfter}"));
        details.Add(NativeTheme.Metric(Text("Expense"), receipt.ExpenseAmount.ToString(CultureInfo.InvariantCulture)));
        body.Add(NativeTheme.Card(details));
        _durability = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        body.Add(_durability);
        Button acknowledge = NativeTheme.PrimaryButton(Text("Continue"));
        var retainTrainingReceipt = Sr5TrainingReceiptRetention.Capture(coordinator,
            (plans, owner, current) => plans.RetainReceipt(owner, current, checkpoint, receipt));
        acknowledge.AutomationId = "sr5-career-knowledge-skill-receipt-acknowledge";
        acknowledge.Clicked += async (_, _) => await RunAsync(async () =>
        {
            long appearance = CaptureAppearanceGeneration();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            var expected = Sr5CareerKnowledgeSkillCheckpointCas.From(_checkpoint);
            var removed = await Task.Run(() =>
            {
                bool success = _store.TryDeleteApplied(expected, _receipt, out var failure, retainTrainingReceipt);
                return (Success: success, Blocker: failure);
            });
            if (!IsCurrentAppearanceGeneration(appearance) || _checkpointAuthority.CurrentOwnerId == Guid.Empty) return;
            string blocker = removed.Blocker;
            if (!removed.Success)
            {
                await DisplayAlertAsync(Text("Receipt remains pending"), blocker, Text("OK"));
                return;
            }
            await Navigation.PopToRootAsync();
        });
        body.Add(acknowledge);
        if (NativeTheme.TechnicalDetailsEnabled)
        {
            AddTechnicalDetails();
        }
        Content = new ScrollView { Content = body };
        Refresh();

        void AddTechnicalDetails()
        {
            VerticalStackLayout technical = new() { Spacing = 8 };
            technical.Add(NativeTheme.Metric(Text("Skill Karma"), $"{receipt.SkillKarmaBefore} → {receipt.SkillKarmaAfter}"));
            technical.Add(NativeTheme.Metric(Text("Transaction"), receipt.TransactionId.ToString("D")));
            technical.Add(NativeTheme.Metric(
                Text("Saved revision"),
                checked(checkpoint.Draft.ExpectedContentRevision + 1).ToString(CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Body(
                Format(
                    "receipt {0} · reviewed source {1} · rule {2} · owner {3}",
                    receipt.ReceiptDigest,
                    receipt.SourceRevision,
                    receipt.RuleDigest,
                    checkpoint.Draft.OwnerId.ToString("D")),
                NativeTheme.Muted));
            body.Add(NativeTheme.TechnicalDetails(technical, "sr5-career-knowledge-skill-receipt-details"));
        }
    }

    protected override void Refresh()
    {
        long savedRevision = checked(_checkpoint.Draft.ExpectedContentRevision + 1);
        bool stillExact = Coordinator.State.WorkspaceId == _checkpoint.Draft.WorkspaceId
            && Coordinator.State.ContentRevision == savedRevision
            && Coordinator.State.SavedRevision == savedRevision
            && !Coordinator.State.IsDirty;
        _durability.Text = stillExact
            ? Text("The receipt was recovered from the exact clean saved revision.")
            : Text("The runner moved past this receipt; it remains bound to its earlier saved revision.");
        NativeTheme.BindColor(_durability, global::Microsoft.Maui.Controls.Label.TextColorProperty, stillExact ? NativeTheme.Muted : NativeTheme.Danger);
    }
}
