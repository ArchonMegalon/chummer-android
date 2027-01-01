using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed class Sr5CareerLiveReviewedCheckpointAuthority(
    ISr5CareerCheckpointOwnerAuthority ownerAuthority,
    CareerActiveSkillAdvanceEditorState editor,
    Func<Sr5CareerRunnerBinding> currentBinding,
    Func<bool>? isAccountCurrent = null,
    OwnerContextStamp? account = null,
    Func<IDisposable?>? acquireOwner = null) :
    ISr5CareerReviewedCheckpointAuthority
{
    private readonly ISr5CareerCheckpointOwnerAuthority _ownerAuthority =
        ownerAuthority ?? throw new ArgumentNullException(nameof(ownerAuthority));
    private readonly CareerActiveSkillAdvanceEditorState _editor =
        editor ?? throw new ArgumentNullException(nameof(editor));
    private readonly Func<Sr5CareerRunnerBinding> _currentBinding =
        currentBinding ?? throw new ArgumentNullException(nameof(currentBinding));

    // The session epoch is checked live. Persist only an opaque binding to
    // the stable account and this individual review, so a restart is safe.
    private string? ReviewOwner(Sr5CareerDraftCheckpoint checkpoint)
        => account is { IsValid: true } stamp
            ? Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
                { stamp.Owner.NormalizedValue, stamp.Owner.IsLocalSingleUser, checkpoint.IdempotencyKey })))
            : null;

    internal Sr5CareerDraftCheckpoint BindStandaloneReview(Sr5CareerDraftCheckpoint checkpoint)
        => checkpoint with { StandaloneReviewOwner = ReviewOwner(checkpoint) };

    internal bool MatchesAccount(Sr5CareerDraftCheckpoint checkpoint)
        => checkpoint.StandaloneReviewOwner is null || checkpoint.StandaloneReviewOwner == ReviewOwner(checkpoint);

    internal bool CanDiscardSuperseded(Sr5CareerDraftCheckpoint checkpoint)
    {
        if (checkpoint is not { Phase: Sr5CareerCheckpointPhase.Reviewed, Version: 1, StandaloneReviewOwner: not null }
            || acquireOwner is null || !MatchesAccount(checkpoint)
            || !checkpoint.IsStructurallyValid() || CurrentOwnerId != checkpoint.OwnerId) return false;
        Sr5CareerRunnerBinding binding = _currentBinding();
        return Sr5CareerWizardCatalog.IsSr5CareerRunner(binding.Created, binding.GameEdition)
            && binding.WorkspaceId?.Value == checkpoint.WorkspaceId
            && binding.WorkspaceId == _editor.WorkspaceId
            && binding.ContentRevision == _editor.ContentRevision
            && binding.ContentRevision > checkpoint.ExpectedContentRevision
            && binding.SavedRevision == binding.ContentRevision && !binding.IsDirty
            && string.IsNullOrWhiteSpace(binding.Error);
    }

    internal IDisposable? AcquireDiscardOwner() => acquireOwner?.Invoke();

    private Sr5VerifiedSkillHistory? _history;

    internal void Remember(Sr5VerifiedSkillHistory? history) => _history = history;

    internal Sr5CareerRecoveryResolution? HistoricalResult(Sr5CareerDraftCheckpoint checkpoint)
        => MatchesAccount(checkpoint) && CurrentOwnerId == checkpoint.OwnerId && _history is { } history && history.Matches(checkpoint)
            ? history.Resolution : null;

    public Guid CurrentOwnerId =>
        isAccountCurrent is null || isAccountCurrent() ? _ownerAuthority.CurrentOwnerId : Guid.Empty;

    public bool Owns(Sr5CareerDraftCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (CurrentOwnerId == Guid.Empty || CurrentOwnerId != checkpoint.OwnerId) return false;
        if (!checkpoint.TryResume(
                _editor,
                out Sr5CareerActiveSkillDraft draft,
                out _)
            || !checkpoint.MatchesReviewedDraft(draft))
        {
            return false;
        }
        Sr5CareerReviewedCheckpointAccess currentAccess =
            Sr5CareerReviewedCheckpointAccess.FromCurrent(
                CurrentOwnerId,
                draft,
                _currentBinding());
        return currentAccess.Owns(checkpoint)
            && OwnsCurrentRunner(checkpoint);
    }

    public bool OwnsCurrentRunner(Sr5CareerDraftCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (CurrentOwnerId == Guid.Empty || CurrentOwnerId != checkpoint.OwnerId) return false;
        Sr5CareerRunnerBinding binding = _currentBinding();
        if (!checkpoint.IsStructurallyValid()
            || !MatchesAccount(checkpoint)
            || CurrentOwnerId == Guid.Empty
            || checkpoint.OwnerId != CurrentOwnerId
            || !Sr5CareerWizardCatalog.IsSr5CareerRunner(
                binding.Created,
                binding.GameEdition)
            || binding.WorkspaceId?.Value != checkpoint.WorkspaceId)
        {
            return false;
        }

        return checkpoint.Phase switch
        {
            Sr5CareerCheckpointPhase.Reviewed =>
                OwnsExactCleanReviewedRevision(binding, checkpoint),
            Sr5CareerCheckpointPhase.Applying =>
                OwnsExactCleanReviewedRevision(binding, checkpoint)
                || OwnsExactSavedSuccessor(binding, checkpoint),
            Sr5CareerCheckpointPhase.Applied =>
                OwnsExactSavedSuccessor(binding, checkpoint) || HistoricalResult(checkpoint) is not null,
            _ => false
        };
    }

    private static bool OwnsExactCleanReviewedRevision(
        Sr5CareerRunnerBinding binding,
        Sr5CareerDraftCheckpoint checkpoint)
        => binding.ContentRevision == checkpoint.ExpectedContentRevision
            && binding.SavedRevision == checkpoint.ExpectedContentRevision
            && !binding.IsDirty
            && string.IsNullOrWhiteSpace(binding.Error);

    private static bool OwnsExactSavedSuccessor(
        Sr5CareerRunnerBinding binding,
        Sr5CareerDraftCheckpoint checkpoint)
        => checkpoint.ExpectedContentRevision < long.MaxValue
            && binding.ContentRevision == checkpoint.ExpectedContentRevision + 1
            && binding.SavedRevision == binding.ContentRevision
            && !binding.IsDirty
            && string.IsNullOrWhiteSpace(binding.Error);
}

// Keep the picker aligned with its reviewed quote across save, storage and navigation awaits.
internal sealed class Sr5CareerActiveSkillSelection(
    IReadOnlyList<CharacterCareerActiveSkillAdvanceQuote> skills)
{
    internal int SelectedIndex { get; private set; } = skills.Count > 0 ? 0 : -1;
    internal CharacterCareerActiveSkillAdvanceQuote? Selected
        => SelectedIndex >= 0 ? skills[SelectedIndex] : null;
    internal bool IsReviewPending { get; private set; }

    internal void Select(int index)
    {
        if (!IsReviewPending) RestoreReviewed(index);
    }

    internal void RestoreReviewed(int index)
        => SelectedIndex = index >= 0 && index < skills.Count ? index : -1;

    internal async Task ReviewAsync(
        Func<CharacterCareerActiveSkillAdvanceQuote?, Task> openReview,
        Action refresh)
    {
        if (IsReviewPending) return;
        IsReviewPending = true;
        try
        {
            refresh();
            await openReview(Selected);
        }
        finally
        {
            IsReviewPending = false;
            refresh();
        }
    }
}

internal sealed record Sr5CareerActiveSkillWizardDependencies(
    Sr5CareerDraftCheckpointStore Store,
    ISr5CareerReviewedCheckpointAuthority ReviewedAuthority);

public sealed class Sr5CareerActiveSkillWizardPage : NativePageBase
{
    private readonly CareerActiveSkillAdvanceEditorState _editor;
    private readonly Sr5CareerActiveSkillCoordinator _authority;
    private readonly Sr5CareerDraftCheckpointStore _store;
    private readonly ISr5CareerReviewedCheckpointAuthority _reviewedAuthority;
    private readonly VerticalStackLayout _choices;
    private readonly Label _pendingSummary;
    private bool _canChooseSkill;
    private readonly Picker _skills;
    private readonly Label _rating;
    private readonly Label _cost;
    private readonly Label _blocker;
    private readonly Label _recovery;
    private readonly Button _review;
    private readonly Button _resume;
    private readonly Button _resolve;
    private readonly Button _abandon;
    private readonly Sr5CareerActiveSkillSelection _selection;
    private CharacterCareerActiveSkillAdvanceQuote? _selected => _selection.Selected;
    private Sr5CareerActiveSkillDraft? _recoveryDraft;
    private Sr5CareerDraftCheckpoint? _checkpoint;
    private int _automaticResolutionStarted;

    public Sr5CareerActiveSkillWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerActiveSkillAdvanceEditorState editor)
        : this(
            coordinator,
            editor,
            CreateDependencies(coordinator, editor))
    {
    }

    private Sr5CareerActiveSkillWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerActiveSkillAdvanceEditorState editor,
        Sr5CareerActiveSkillWizardDependencies dependencies)
        : this(
            coordinator,
            editor,
            new Sr5CareerActiveSkillCoordinator(
                new RunnerSessionSr5CareerActiveSkillPresenter(coordinator),
                dependencies.ReviewedAuthority),
            dependencies.Store,
            dependencies.ReviewedAuthority)
    {
    }

    private static Sr5CareerActiveSkillWizardDependencies CreateDependencies(
        RunnerSessionCoordinator coordinator,
        CareerActiveSkillAdvanceEditorState editor)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(editor);
        PreferencesSr5CareerCheckpointOwnerAuthority ownerAuthority = new();
        var account = coordinator.State.DisplayOwnerContext;
        // An ordinary save can advance the revision. Reselecting the same runner ends this review.
        long activation = coordinator.RunnerSelectionGeneration;
        bool IsCurrent() => account is not null && coordinator.IsCareerNavigationOwnerCurrent(account)
            && coordinator.State.ConflictState is null
            && coordinator.RunnerSelectionGeneration == activation;
        Sr5CareerLiveReviewedCheckpointAuthority reviewedAuthority = new(
            ownerAuthority,
            editor,
            () => new RunnerSessionSr5CareerActiveSkillPresenter(coordinator).Binding,
            IsCurrent,
            account,
            () => IsCurrent() && coordinator.TryAcquireDamageJournalOwner(account, editor.WorkspaceId, out var lease)
                ? lease : null);
        return new(
            Sr5CareerDraftCheckpointStore.CreateDefault(reviewedAuthority),
            reviewedAuthority);
    }

    internal Sr5CareerActiveSkillWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerActiveSkillAdvanceEditorState editor,
        Sr5CareerActiveSkillCoordinator authority,
        Sr5CareerDraftCheckpointStore store,
        ISr5CareerReviewedCheckpointAuthority reviewedAuthority) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _reviewedAuthority = reviewedAuthority ?? throw new ArgumentNullException(nameof(reviewedAuthority));
        Sr5CareerRunnerGuard.RequireCreated(
            new RunnerSessionSr5CareerActiveSkillPresenter(coordinator).Binding);
        if (coordinator.State.WorkspaceId != editor.WorkspaceId
            || coordinator.State.ContentRevision != editor.ContentRevision)
        {
            throw new InvalidOperationException(
                Text("The SR5 Active Skill route requires the current exact runner revision."));
        }

        _selection = new(editor.Skills);
        Title = Text("Advance skill");
        AutomationId = Sr5CareerWizardRoutes.ActiveSkillChoose;

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 1 of 3")));
        _choices = new VerticalStackLayout { Spacing = 14 };
        body.Add(_choices);
        _choices.Add(NativeTheme.Title(Text("Choose an active skill")));
        _pendingSummary = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _pendingSummary.AutomationId = "sr5-career-active-skill-pending-summary";
        body.Add(_pendingSummary);
        _skills = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-career-active-skill-picker",
            Title = Text("Saved active skill"),
            ItemsSource = editor.Skills.Select(SkillLabel).ToArray(),
            SelectedIndex = _selection.SelectedIndex,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _skills.SelectedIndexChanged += (_, _) => SelectSkill();
        _choices.Add(_skills);

        _rating = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _rating.AutomationId = "sr5-career-active-skill-rating";
        _choices.Add(_rating);
        _cost = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _cost.AutomationId = "sr5-career-active-skill-cost";
        _choices.Add(_cost);
        _blocker = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        _blocker.AutomationId = "sr5-career-active-skill-blocker";
        body.Add(_blocker);

        _recovery = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _recovery.AutomationId = "sr5-career-active-skill-recovery";
        body.Add(_recovery);

        if (editor.OmittedSkillCount > 0)
        {
            Label omitted = NativeTheme.Body(
                Format(
                    "{0} skill(s) are omitted because their exact authority cannot be reproduced safely.",
                    editor.OmittedSkillCount.ToString(CultureInfo.InvariantCulture)),
                NativeTheme.Danger);
            omitted.AutomationId = "sr5-career-active-skill-omitted";
            _choices.Add(NativeTheme.Card(omitted));
        }

        _review = NativeTheme.PrimaryButton(Text("Review advancement"));
        _review.AutomationId = "sr5-career-active-skill-review";
        _review.Clicked += async (_, _) => await RunAsync(
            () => _selection.ReviewAsync(OpenReviewAsync, RefreshEnabledState));
        body.Add(_review);

        _resume = NativeTheme.SecondaryButton(Text("Resume reviewed advancement"));
        _resume.AutomationId = "sr5-career-active-skill-resume";
        _resume.Clicked += async (_, _) => await RunAsync(ResumeReviewAsync);
        body.Add(_resume);

        _resolve = NativeTheme.PrimaryButton(Text("Check saved result"));
        _resolve.AutomationId = "sr5-career-active-skill-resolve-outcome";
        _resolve.Clicked += async (_, _) => await RunAsync(RefreshAndResolveCheckpointAsync);
        body.Add(_resolve);

        _abandon = NativeTheme.SecondaryButton(Text("Abandon reviewed draft"));
        _abandon.AutomationId = "sr5-career-active-skill-abandon-reviewed";
        _abandon.Clicked += async (_, _) => await RunAsync(AbandonReviewedAsync);
        body.Add(_abandon);

        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(
        CancellationToken cancellationToken)
    {
        // NativePageBase has already initialized the coordinator. Keep recovery in
        // the same awaited appearance pipeline so it cannot race a second page load.
        cancellationToken.ThrowIfCancellationRequested();
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentRecoveryAppearance(appearance)) return;
        // A child review page may have durably moved Applying back to
        // Reviewed, or forward to Applied, while this chooser was hidden.
        // Re-read the journal before deciding whether recovery may run.
        await LoadRecoveryCheckpointAsync(cancellationToken);
        if (!IsCurrentRecoveryAppearance(appearance)) return;
        RefreshEnabledState();
        if (_checkpoint?.Phase is (Sr5CareerCheckpointPhase.Applying
            or Sr5CareerCheckpointPhase.Applied)
            && (_reviewedAuthority.OwnsCurrentRunner(_checkpoint) || HistoricalResult(_checkpoint) is not null)
            && Interlocked.CompareExchange(ref _automaticResolutionStarted, 1, 0) == 0)
        {
            await RunAsync(ResolveCheckpointAsync);
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    protected override void Refresh() => RefreshEnabledState();

    private static string SkillLabel(CharacterCareerActiveSkillAdvanceQuote skill)
        => SkillLabel(skill.Name, skill.TotalBaseRating, skill.TotalBaseRating + 1, skill.KarmaCost);

    private static string SkillLabel(string name, int from, int to, int cost)
        => Format("{0} · {1} → {2} · {3} Karma", name,
            from.ToString(CultureInfo.InvariantCulture),
            to.ToString(CultureInfo.InvariantCulture),
            cost.ToString(CultureInfo.InvariantCulture));

    private void SelectSkill()
    {
        _selection.Select(_skills.SelectedIndex);
        if (_skills.SelectedIndex != _selection.SelectedIndex)
            _skills.SelectedIndex = _selection.SelectedIndex;
        RefreshEnabledState();
    }

    private void RefreshEnabledState()
    {
        bool sr5 = Sr5CareerWizardCatalog.IsSr5CareerRunner(
            Coordinator.State.Profile?.Created == true,
            Coordinator.State.Rules?.GameEdition);
        bool revisionMatches = sr5 && _reviewedAuthority.CurrentOwnerId != Guid.Empty
            && Coordinator.State.WorkspaceId == _editor.WorkspaceId
            && Coordinator.State.ContentRevision == _editor.ContentRevision;
        bool reviewedOwned = TryAuthenticateReviewedCheckpoint(
            _checkpoint,
            _recoveryDraft,
            out _);
        bool canCheck = _checkpoint is { Phase: Sr5CareerCheckpointPhase.Applying or Sr5CareerCheckpointPhase.Applied } prior
            && sr5 && Coordinator.State.WorkspaceId?.Value == prior.WorkspaceId
            && (_reviewedAuthority.OwnsCurrentRunner(prior) || CanInspectLaterSave(prior));
        // A fresh editor describes the next purchase, not the one awaiting a result.
        _pendingSummary.Text = (canCheck || reviewedOwned) && _checkpoint is { } saved
            ? SkillLabel(saved.SkillName, saved.PreviousRating, saved.TargetRating, -(int)saved.ExpenseAmount)
            : string.Empty;
        _pendingSummary.IsVisible = !string.IsNullOrEmpty(_pendingSummary.Text);
        _choices.IsVisible = _canChooseSkill && _checkpoint is null && revisionMatches;
        _skills.IsEnabled = _choices.IsVisible && _editor.Skills.Count > 0 && !_selection.IsReviewPending;
        _recovery.IsVisible = !string.IsNullOrWhiteSpace(_recovery.Text);
        _blocker.IsVisible = _choices.IsVisible || (!revisionMatches && !canCheck);
        _rating.Text = _selected is null
            ? Text("No exact active-skill quote is available.")
            : Format(
                "Current {0} · after {1} · maximum {2}",
                _selected.TotalBaseRating.ToString(CultureInfo.InvariantCulture),
                (_selected.TotalBaseRating + 1).ToString(CultureInfo.InvariantCulture),
                _selected.RatingMaximum.ToString(CultureInfo.InvariantCulture));
        _cost.Text = _selected is null
            ? string.Empty
            : Format(
                "Cost {0} Karma · available {1} · after {2}",
                _selected.KarmaCost.ToString(CultureInfo.InvariantCulture),
                _selected.AvailableKarma.ToString(CultureInfo.InvariantCulture),
                (_selected.AvailableKarma - _selected.KarmaCost).ToString(CultureInfo.InvariantCulture));
        _blocker.Text = !sr5
            ? Text("This public action is available only to a created SR5 runner.")
            : !revisionMatches
                ? Text("This runner changed. Reopen advancement.")
                : _selected?.Blocker switch
                {
                    CharacterCareerActiveSkillAdvanceBlocker.AtMaximum =>
                        Text("This skill is already at its exact career maximum."),
                    CharacterCareerActiveSkillAdvanceBlocker.InsufficientKarma =>
                        Text("The runner does not have enough Karma for this advancement."),
                    _ => string.Empty
                };
        _review.IsVisible = _choices.IsVisible && _editor.Skills.Count > 0;
        _review.IsEnabled = _review.IsVisible
            && _selected is { CanAdvance: true }
            && CharacterCareerActiveSkillAdvanceRules.IsCoherent(_selected);
        _resume.IsVisible = reviewedOwned;
        _resume.IsEnabled = revisionMatches && reviewedOwned;
        _resolve.IsVisible = canCheck;
        _resolve.IsEnabled = canCheck;
        _resolve.Text = _checkpoint?.Phase == Sr5CareerCheckpointPhase.Applied
            ? Text("View saved result") : Text("Check saved result");
        _abandon.IsVisible = reviewedOwned || CanDiscardSuperseded(_checkpoint);
        _abandon.IsEnabled = revisionMatches && _abandon.IsVisible;
    }

    private async Task OpenReviewAsync(CharacterCareerActiveSkillAdvanceQuote? selected)
    {
        RefreshEnabledState();
        if (!_review.IsEnabled) return;
        long appearance = CaptureAppearanceGeneration();
        CharacterOverviewState original = Coordinator.State;
        Sr5CareerRunnerGuard.RequireCreated(
            new RunnerSessionSr5CareerActiveSkillPresenter(Coordinator).Binding);
        if (!Sr5CareerActiveSkillDraft.TryCreate(
                _editor,
                selected,
                _reviewedAuthority.CurrentOwnerId,
                Guid.NewGuid(),
                DateTime.Now,
                out Sr5CareerActiveSkillDraft draft,
                out string blocker))
        {
            await DisplayAlertAsync(Text("Cannot review"), blocker, Text("OK"));
            return;
        }
        if (!draft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision)
            || !Coordinator.IsCareerNavigationOwnerCurrent(original.DisplayOwnerContext))
        {
            await DisplayAlertAsync(
                Text("Runner changed"),
                Text("Reopen active-skill advancement."),
                Text("OK"));
            return;
        }

        // Import persists a workspace at revision 1/saved revision 0. Establish
        // the exact saved baseline before creating its first Reviewed checkpoint.
        // The store still rejects dirty, failed, or mismatched save results.
        if (original.IsDirty || original.SavedRevision != original.ContentRevision)
        {
            await Coordinator.SaveAsync();
            if (!IsCurrentAppearanceGeneration(appearance))
            {
                return;
            }
            if (!draft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision)
                || !Coordinator.IsCareerNavigationOwnerCurrent(original.DisplayOwnerContext))
            {
                await DisplayAlertAsync(
                    Text("Runner changed"),
                    Text("Reopen active-skill advancement."),
                    Text("OK"));
                return;
            }
        }

        Sr5CareerDraftCheckpoint candidate = Sr5CareerDraftCheckpoint.FromDraft(draft);
        if (_reviewedAuthority is Sr5CareerLiveReviewedCheckpointAuthority live)
            candidate = live.BindStandaloneReview(candidate);
        var created = await Task.Run(() =>
        {
            bool success = _store.TryCreate(candidate, out var saved, out var failure);
            return (Success: success, Saved: saved, Blocker: failure);
        });
        Sr5CareerDraftCheckpoint stored = created.Saved;
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        blocker = created.Blocker;
        if (!created.Success)
        {
            await LoadRecoveryCheckpointAsync();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            RefreshEnabledState();
            await DisplayAlertAsync(Text("Review not checkpointed"), blocker, Text("OK"));
            return;
        }
        _canChooseSkill = false;
        _checkpoint = stored;
        _recoveryDraft = draft;
        await Navigation.PushAsync(new Sr5CareerActiveSkillReviewPage(
            Coordinator,
            draft,
            stored,
            _authority,
            _store,
            _reviewedAuthority));
    }

    private async Task ResumeReviewAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentRecoveryAppearance(appearance)) return;
        if (_recoveryDraft is null
            || _checkpoint is null
            || _checkpoint.Phase != Sr5CareerCheckpointPhase.Reviewed
            || !TryAuthenticateReviewedCheckpoint(_checkpoint, _recoveryDraft, out _)
            || !_recoveryDraft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision))
        {
            await DisplayAlertAsync(
                Text("Draft cannot resume"),
                Text("The saved review no longer owns this exact revision."),
                Text("OK"));
            return;
        }
        var review = new Sr5CareerActiveSkillReviewPage(
            Coordinator,
            _recoveryDraft,
            _checkpoint,
            _authority,
            _store,
            _reviewedAuthority);
        if (!IsCurrentRecoveryAppearance(appearance)) return;
        await Navigation.PushAsync(review);
    }

    private Sr5CareerRecoveryResolution? HistoricalResult(Sr5CareerDraftCheckpoint checkpoint)
        => (_reviewedAuthority as Sr5CareerLiveReviewedCheckpointAuthority)?.HistoricalResult(checkpoint);

    private bool CanInspectLaterSave(Sr5CareerDraftCheckpoint checkpoint)
        => _reviewedAuthority is Sr5CareerLiveReviewedCheckpointAuthority live
            && live.MatchesAccount(checkpoint) && live.CurrentOwnerId == checkpoint.OwnerId
            && Coordinator.State.WorkspaceId?.Value == checkpoint.WorkspaceId
            && checkpoint.ExpectedContentRevision < long.MaxValue
            && Coordinator.State.ContentRevision > checkpoint.ExpectedContentRevision + 1;

    private bool IsCurrentRecoveryAppearance(long appearance)
        => IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && Navigation.ModalStack.Count == 0;

    private async Task RefreshAndResolveCheckpointAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentRecoveryAppearance(appearance)) return;
        if (_checkpoint is not { } expected) return;
        if (CanInspectLaterSave(expected))
        {
            await LoadRecoveryCheckpointAsync();
            if (!IsCurrentRecoveryAppearance(appearance)) return;
            RefreshEnabledState();
            if (_checkpoint != expected || HistoricalResult(expected) is null) return;
        }
        await ResolveCheckpointAsync();
    }

    private async Task ResolveCheckpointAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentRecoveryAppearance(appearance)) return;
        if (_checkpoint is null
            || _checkpoint.Phase is not (Sr5CareerCheckpointPhase.Applying
                or Sr5CareerCheckpointPhase.Applied)
            || !(_reviewedAuthority.OwnsCurrentRunner(_checkpoint) || HistoricalResult(_checkpoint) is not null))
        {
            _recovery.Text = Text("This recovery lock belongs to another local owner or SR5 runner context.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }

        var pending = _checkpoint;
        var historical = HistoricalResult(pending);
        Sr5CareerRecoveryResolution resolution =
            historical ?? await _authority.ResolveAsync(_checkpoint);
        if (!IsCurrentRecoveryAppearance(appearance) || _checkpoint != pending
            || !(_reviewedAuthority.OwnsCurrentRunner(pending) || HistoricalResult(pending) is not null)) return;
        if (resolution.Status == Sr5CareerRecoveryStatus.OutcomeUnknown)
        {
            _recovery.Text = resolution.Message;
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }

        Sr5CareerDraftCheckpoint stored = _checkpoint;
        if (stored.Phase == Sr5CareerCheckpointPhase.Applying)
        {
            var expected = Sr5CareerCheckpointCas.From(stored);
            var outcome = await Task.Run(() =>
            {
                bool recorded = _store.TryRecordAuthoritativeResolution(
                    expected, resolution, out var saved, out var failure);
                return (Recorded: recorded, Saved: saved, Blocker: failure);
            });
            if (!IsCurrentRecoveryAppearance(appearance)) return;
            if (!outcome.Recorded)
            {
                _recovery.Text = outcome.Blocker;
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            stored = outcome.Saved;
        }
        if (!_reviewedAuthority.OwnsCurrentRunner(stored)
            || (historical is not null && HistoricalResult(stored) != historical))
        {
            _recovery.Text = Text("This runner changed. Reopen advancement.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }
        _checkpoint = stored;

        if (resolution.Status == Sr5CareerRecoveryStatus.AppliedVerified
            && resolution.Receipt is { } receipt)
        {
            _recovery.Text = Text("The saved receipt confirms this advancement.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
            await Navigation.PushAsync(new Sr5CareerActiveSkillReceiptPage(
                Coordinator,
                receipt,
                stored,
                _store,
                _reviewedAuthority));
            return;
        }

        await LoadRecoveryCheckpointAsync();
        if (IsCurrentRecoveryAppearance(appearance)) RefreshEnabledState();
    }

    private bool CanDiscardSuperseded(Sr5CareerDraftCheckpoint? checkpoint)
        => checkpoint is not null && _reviewedAuthority is Sr5CareerLiveReviewedCheckpointAuthority live
            && live.CanDiscardSuperseded(checkpoint);

    private async Task AbandonReviewedAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        var review = _checkpoint;
        bool superseded = CanDiscardSuperseded(review);
        if (review is null || (!superseded && !TryAuthenticateReviewedCheckpoint(review, _recoveryDraft, out _)))
        {
            await DisplayAlertAsync(
                Text("Cannot abandon"),
                Text("Only the current authenticated SR5 owner and exact runner revision may abandon this Reviewed action."),
                Text("OK"));
            return;
        }
        var expected = Sr5CareerCheckpointCas.From(review);
        bool confirmed = await DisplayAlertAsync(
            Text("Abandon reviewed draft?"),
            Text("This removes only the durable review checkpoint and does not change the runner."),
            Text("Abandon"),
            Text("Keep"));
        if (!confirmed || !IsCurrentAppearanceGeneration(appearance) || _checkpoint != review
            || _reviewedAuthority.CurrentOwnerId != review.OwnerId)
        {
            return;
        }
        var removed = await Task.Run(() =>
        {
            string failure;
            bool success = superseded
                ? _store.TryDiscardSuperseded(review, out failure)
                : _store.TryDeleteReviewed(expected, out failure);
            return (Success: success, Blocker: failure);
        });
        if (!IsCurrentAppearanceGeneration(appearance) || _reviewedAuthority.CurrentOwnerId != review.OwnerId) return;
        string blocker = removed.Blocker;
        if (!removed.Success)
        {
            await DisplayAlertAsync(Text("Checkpoint not deleted"), blocker, Text("OK"));
            return;
        }
        _checkpoint = null;
        _recoveryDraft = null;
        _canChooseSkill = true;
        _recovery.Text = string.Empty;
    }

    private async Task LoadRecoveryCheckpointAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentRecoveryAppearance(appearance)) return;
        _canChooseSkill = false;
        _checkpoint = null;
        _recoveryDraft = null;
        _recovery.Text = Text("Checking saved advancement…");
        RefreshEnabledState();
        var live = _reviewedAuthority as Sr5CareerLiveReviewedCheckpointAuthority;
        live?.Remember(null);
        var loaded = await Task.Run(() =>
        {
            bool found = _store.TryRead(out var saved, out var receipt, out var failure);
            return (Found: found, Saved: saved, Receipt: receipt, Blocker: failure);
        });
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrentRecoveryAppearance(appearance)) return;
        Sr5CareerDraftCheckpoint checkpoint = loaded.Saved;
        string loadBlocker = loaded.Blocker;
        if (!loaded.Found)
        {
            _canChooseSkill = string.IsNullOrWhiteSpace(loadBlocker);
            _recovery.Text = loadBlocker;
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, string.IsNullOrWhiteSpace(loadBlocker)
                ? NativeTheme.Muted
                : NativeTheme.Danger);
            return;
        }
        if (checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            if (CanDiscardSuperseded(checkpoint))
            {
                _checkpoint = checkpoint;
                _recovery.Text = Text("The runner changed since this review. Discard it to choose a skill again.");
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
                return;
            }
            if (!checkpoint.TryResume(
                    _editor,
                    out Sr5CareerActiveSkillDraft draft,
                    out _)
                || !TryAuthenticateReviewedCheckpoint(checkpoint, draft, out _))
            {
                _recovery.Text = Text("A saved reviewed action is not authorized for this current SR5 owner and runner revision.");
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            _checkpoint = checkpoint;
            _recoveryDraft = draft;
            _recovery.Text = string.Empty;
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
            int selectedIndex = _editor.Skills
                .Select((candidate, index) => (candidate, index))
                .First(pair => pair.candidate.Identity == draft.Quote.Identity)
                .index;
            _selection.RestoreReviewed(selectedIndex);
            _skills.SelectedIndex = _selection.SelectedIndex;
            return;
        }
        if (live is not null && CanInspectLaterSave(checkpoint))
        {
            var history = await _authority.ObserveHistoryAsync(
                Coordinator.VerifySavedActiveSkillAsync, checkpoint, loaded.Receipt, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentRecoveryAppearance(appearance)) return;
            live.Remember(history);
        }
        if (!_reviewedAuthority.OwnsCurrentRunner(checkpoint) && HistoricalResult(checkpoint) is null)
        {
            // The same runner may have advanced beyond an unresolved purchase.
            // Keep the lock visible and block a second review until we have proof.
            if (live is not null && live.MatchesAccount(checkpoint) && live.CurrentOwnerId == checkpoint.OwnerId
                && Coordinator.State.WorkspaceId?.Value == checkpoint.WorkspaceId)
            {
                _checkpoint = checkpoint;
                _recovery.Text = Text("The purchase result is unknown. Check the saved result again. The purchase will not be repeated.");
            }
            else
            {
                _recovery.Text = Text("A saved apply lock is not authorized for this current local owner and SR5 runner.");
            }
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }
        _checkpoint = checkpoint;
        _recovery.Text = Text("Checking saved advancement…");
        NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
    }

    private bool TryAuthenticateReviewedCheckpoint(
        Sr5CareerDraftCheckpoint? checkpoint,
        Sr5CareerActiveSkillDraft? draft,
        out Sr5CareerReviewedCheckpointAccess currentAccess)
    {
        currentAccess = null!;
        if (checkpoint is null
            || draft is null
            || checkpoint.Phase != Sr5CareerCheckpointPhase.Reviewed
            || !checkpoint.MatchesReviewedDraft(draft))
        {
            return false;
        }
        currentAccess = Sr5CareerReviewedCheckpointAccess.FromCurrent(
            _reviewedAuthority.CurrentOwnerId,
            draft,
            new RunnerSessionSr5CareerActiveSkillPresenter(Coordinator).Binding);
        return currentAccess.Owns(checkpoint)
            && _reviewedAuthority.Owns(checkpoint);
    }
}

public sealed class Sr5CareerActiveSkillReviewPage : NativePageBase
{
    private readonly Sr5CareerActiveSkillDraft _draft;
    private Sr5CareerDraftCheckpoint _checkpoint;
    private readonly Sr5CareerActiveSkillCoordinator _authority;
    private readonly Sr5CareerDraftCheckpointStore _store;
    private readonly ISr5CareerReviewedCheckpointAuthority _reviewedAuthority;
    private readonly Button _apply;
    private readonly Label _blocker;
    private int _attempted;

    internal Sr5CareerActiveSkillReviewPage(
        RunnerSessionCoordinator coordinator,
        Sr5CareerActiveSkillDraft draft,
        Sr5CareerDraftCheckpoint checkpoint,
        Sr5CareerActiveSkillCoordinator authority,
        Sr5CareerDraftCheckpointStore store,
        ISr5CareerReviewedCheckpointAuthority reviewedAuthority) : base(coordinator)
    {
        _draft = draft ?? throw new ArgumentNullException(nameof(draft));
        _checkpoint = checkpoint ?? throw new ArgumentNullException(nameof(checkpoint));
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _reviewedAuthority = reviewedAuthority ?? throw new ArgumentNullException(nameof(reviewedAuthority));
        Sr5CareerRunnerGuard.RequireCreated(
            new RunnerSessionSr5CareerActiveSkillPresenter(coordinator).Binding);
        if (!OwnsCurrentReviewedCheckpoint())
        {
            throw new InvalidOperationException(Text("The review does not own the durable Career checkpoint."));
        }

        Title = Text("Review advancement");
        AutomationId = Sr5CareerWizardRoutes.ActiveSkillReview;
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 2 of 3")));
        body.Add(NativeTheme.Title(Text("Review advancement")));

        VerticalStackLayout diff = new() { Spacing = 8 };
        diff.Add(NativeTheme.Metric(Text("Skill"), _draft.Quote.Name));
        diff.Add(NativeTheme.Metric(Text("Rating"), $"{_draft.Quote.TotalBaseRating} → {_draft.Quote.TotalBaseRating + 1}"));
        diff.Add(NativeTheme.Metric(Text("Karma"), $"{_draft.Quote.AvailableKarma} → {_draft.Plan.SavedCharacterKarma}"));
        diff.Add(NativeTheme.Metric(Text("Karma cost"), _draft.Quote.KarmaCost.ToString(CultureInfo.InvariantCulture)));
        body.Add(NativeTheme.Card(diff));
        _blocker = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        body.Add(_blocker);
        _apply = NativeTheme.PrimaryButton(Text("Confirm advancement"));
        _apply.AutomationId = "sr5-career-active-skill-apply";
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
        if (NativeTheme.TechnicalDetailsEnabled)
        {
            AddTechnicalDetails();
        }
        Content = new ScrollView { Content = body };
        RefreshEnabledState();

        void AddTechnicalDetails()
        {
            VerticalStackLayout technical = new() { Spacing = 8 };
            technical.Add(NativeTheme.Metric(Text("Expense"), _draft.Plan.ExpenseReason));
            technical.Add(NativeTheme.Metric(Text("Date"), _draft.Plan.ExpenseDateLocal.ToString("O", CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(Text("Undo type"), _draft.Plan.KarmaUndoType));
            technical.Add(NativeTheme.Metric(Text("Skill identity"), _draft.Quote.Identity.SkillId.ToString("D")));
            technical.Add(NativeTheme.Metric(Text("Source identity"), _draft.Quote.Identity.SourceSkillId.ToString("D")));
            technical.Add(NativeTheme.Metric(Text("Expense identity"), _draft.Plan.ExpenseId.ToString("D")));
            technical.Add(NativeTheme.Body(
                Text("Before mutation, the exact owner/action checkpoint moves from Reviewed to Applying by CAS. A receipt appears only after fresh typed skill and expense reloads match every reviewed identity and value."),
                NativeTheme.Muted));
            body.Add(NativeTheme.TechnicalDetails(technical, "sr5-career-active-skill-review-details"));
        }
    }

    protected override void Refresh() => RefreshEnabledState();

    private void RefreshEnabledState()
    {
        bool sr5 = Sr5CareerWizardCatalog.IsSr5CareerRunner(
            Coordinator.State.Profile?.Created == true,
            Coordinator.State.Rules?.GameEdition);
        bool current = sr5
            && _draft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision)
            && OwnsCurrentReviewedCheckpoint();
        bool attempted = Volatile.Read(ref _attempted) != 0;
        _apply.IsEnabled = current && !attempted;
        _blocker.Text = !sr5
            ? Text("This public action boundary is no longer a created SR5 runner.")
            : !current
                ? Text("The runner revision or durable checkpoint changed. This review cannot apply.")
                : attempted
                    ? Text("The one-shot apply is in progress or awaiting authoritative recovery.")
                    : string.Empty;
    }

    private async Task ApplyAsync()
    {
        Sr5CareerRunnerGuard.RequireCreated(
            new RunnerSessionSr5CareerActiveSkillPresenter(Coordinator).Binding);
        if (!OwnsCurrentReviewedCheckpoint())
        {
            await DisplayAlertAsync(
                Text("Apply blocked"),
                Text("The current SR5 owner, runner revision, action or schema no longer owns this review."),
                Text("OK"));
            return;
        }
        long appearance = CaptureAppearanceGeneration();
        var expected = Sr5CareerCheckpointCas.From(_checkpoint);
        // Commit blocks until disk completion. Departure does not cancel the
        // confirmed operation; only presentation is tied to this appearance.
        var transition = await Task.Run(() =>
        {
            bool began = _store.TryBeginApply(expected, out var saved, out var failure);
            return (Began: began, Saved: saved, Blocker: failure);
        });
        Sr5CareerDraftCheckpoint applying = transition.Saved;
        string blocker = transition.Blocker;
        if (!transition.Began)
        {
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            await DisplayAlertAsync(Text("Apply blocked"), blocker, Text("OK"));
            return;
        }
        _checkpoint = applying;
        // Recheck the original owner/runner after waiting for storage, even if
        // this page is no longer visible. The coordinator checks the lease too.
        if (!_reviewedAuthority.OwnsCurrentRunner(applying)
            || !_draft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision)
            || Coordinator.State.SavedRevision != _draft.ExpectedContentRevision
            || Coordinator.State.IsDirty) return;

        Sr5CareerApplyResult result = await _authority.ApplyAsync(_draft, applying, _store);
        if (result.Status == Sr5CareerApplyStatus.OutcomeUnknown)
        {
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            await DisplayAlertAsync(
                Text("Outcome unresolved"),
                Format("{0} This Applying checkpoint cannot be cleared or replayed.", result.Message),
                Text("OK"));
            return;
        }
        var outcome = await Task.Run(() =>
        {
            bool recorded = _store.TryRecordAuthoritativeResolution(
                Sr5CareerCheckpointCas.From(applying), result.Resolution, out var saved, out var failure);
            return (Recorded: recorded, Saved: saved, Blocker: failure);
        });
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        Sr5CareerDraftCheckpoint resolved = outcome.Saved;
        blocker = outcome.Blocker;
        if (!outcome.Recorded)
        {
            await DisplayAlertAsync(Text("Outcome not checkpointed"), blocker, Text("OK"));
            return;
        }
        _checkpoint = resolved;
        if (!_reviewedAuthority.OwnsCurrentRunner(resolved)) return;
        if (result.Status == Sr5CareerApplyStatus.RejectedBeforeMutation)
        {
            await DisplayAlertAsync(
                Text("Not applied"),
                Text("Fresh typed projections prove no mutation was saved. Reopen the reviewed draft before another attempt."),
                Text("OK"));
            return;
        }

        await Navigation.PushAsync(new Sr5CareerActiveSkillReceiptPage(
            Coordinator,
            result.Receipt!,
            resolved,
            _store,
            _reviewedAuthority));
    }

    private bool OwnsCurrentReviewedCheckpoint()
    {
        Sr5CareerReviewedCheckpointAccess currentAccess =
            Sr5CareerReviewedCheckpointAccess.FromCurrent(
                _reviewedAuthority.CurrentOwnerId,
                _draft,
                new RunnerSessionSr5CareerActiveSkillPresenter(Coordinator).Binding);
        return _checkpoint.MatchesReviewedDraft(_draft)
            && currentAccess.Owns(_checkpoint)
            && _reviewedAuthority.Owns(_checkpoint);
    }
}

public sealed class Sr5CareerActiveSkillReceiptPage : NativePageBase
{
    private readonly Sr5CareerActiveSkillReceipt _receipt;
    private readonly Sr5CareerDraftCheckpoint _checkpoint;
    private readonly Sr5CareerDraftCheckpointStore _store;
    private readonly ISr5CareerReviewedCheckpointAuthority _checkpointAuthority;
    private readonly Label _durability;

    internal Sr5CareerActiveSkillReceiptPage(
        RunnerSessionCoordinator coordinator,
        Sr5CareerActiveSkillReceipt receipt,
        Sr5CareerDraftCheckpoint checkpoint,
        Sr5CareerDraftCheckpointStore store,
        ISr5CareerReviewedCheckpointAuthority checkpointAuthority) : base(coordinator)
    {
        _receipt = receipt ?? throw new ArgumentNullException(nameof(receipt));
        _checkpoint = checkpoint ?? throw new ArgumentNullException(nameof(checkpoint));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _checkpointAuthority = checkpointAuthority ?? throw new ArgumentNullException(nameof(checkpointAuthority));
        if (!Sr5CareerDraftCheckpointStore.ReceiptMatchesCheckpoint(checkpoint, receipt)
            || !_checkpointAuthority.OwnsCurrentRunner(checkpoint))
        {
            throw new InvalidOperationException(Text("The typed receipt does not own the resolved checkpoint."));
        }

        Title = Text("Advancement receipt");
        AutomationId = Sr5CareerWizardRoutes.ActiveSkillReceipt;
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 3 of 3")));
        body.Add(NativeTheme.Title(Text("Advancement saved")));
        VerticalStackLayout details = new() { Spacing = 8 };
        details.Add(NativeTheme.Metric(Text("Skill"), receipt.SkillName));
        details.Add(NativeTheme.Metric(Text("Rating"), $"{receipt.PreviousRating} → {receipt.SavedRating}"));
        details.Add(NativeTheme.Metric(Text("Karma spent"), receipt.KarmaCost.ToString(CultureInfo.InvariantCulture)));
        details.Add(NativeTheme.Metric(Text("Saved Karma"), receipt.SavedKarma.ToString(CultureInfo.InvariantCulture)));
        body.Add(NativeTheme.Card(details));
        _durability = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        body.Add(_durability);

        Button acknowledge = NativeTheme.PrimaryButton(Text("Continue"));
        var retainTrainingReceipt = Sr5TrainingReceiptRetention.Capture(coordinator,
            (plans, owner, current) => plans.RetainReceipt(owner, current, checkpoint, receipt));
        var isCurrent = RunnerSessionSr5CareerActiveSkillPresenter.CaptureReceiptContext(coordinator, receipt,
            () => _checkpointAuthority is Sr5CareerLiveReviewedCheckpointAuthority live
                && live.HistoricalResult(checkpoint)?.Receipt == receipt);
        acknowledge.AutomationId = "sr5-career-active-skill-receipt-acknowledge";
        acknowledge.Clicked += async (_, _) => await RunAsync(async () =>
        {
            long appearance = CaptureAppearanceGeneration();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            var expected = Sr5CareerCheckpointCas.From(_checkpoint);
            var removed = await Task.Run(() =>
            {
                bool success = _store.TryDeleteApplied(expected, _receipt, out var failure,
                    retainTrainingReceipt, isCurrent);
                return (Success: success, Blocker: failure);
            });
            if (!IsCurrentAppearanceGeneration(appearance)) return;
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
            technical.Add(NativeTheme.Metric(Text("Saved revision"), receipt.SavedContentRevision.ToString(CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(Text("Expense identity"), receipt.ExpenseId.ToString("D")));
            technical.Add(NativeTheme.Metric(Text("Expense date"), receipt.ExpenseDateLocal.ToString("O", CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(Text("Expense reason"), receipt.ExpenseReason));
            technical.Add(NativeTheme.Metric(Text("Expense type"), receipt.ExpenseType));
            technical.Add(NativeTheme.Metric(Text("Refund"), receipt.ExpenseRefund.ToString(CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(Text("Career visible"), receipt.ExpenseForceCareerVisible.ToString(CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(Text("Karma undo type"), receipt.KarmaUndoType));
            technical.Add(NativeTheme.Metric(Text("Nuyen undo type"), receipt.NuyenUndoType));
            technical.Add(NativeTheme.Metric(Text("Undo object"), receipt.UndoObjectId));
            technical.Add(NativeTheme.Metric(Text("Undo quantity"), receipt.UndoQuantity.ToString(CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(Text("Undo extra"), receipt.UndoExtra));
            technical.Add(NativeTheme.Body(
                Format(
                    "skill {0} · source {1} · source digest {2} · reviewed rule {3} · loaded rule {4} · loaded quote {5} · owner {6} · action {7}",
                    receipt.SkillId.ToString("D"),
                    receipt.SourceSkillId.ToString("D"),
                    receipt.SourceRevision,
                    receipt.ReviewedRuleDigest,
                    receipt.RuleDigest,
                    receipt.LogicalRevision,
                    receipt.OwnerId.ToString("D"),
                    receipt.ActionId.ToString("D")),
                NativeTheme.Muted));
            body.Add(NativeTheme.TechnicalDetails(technical, "sr5-career-active-skill-receipt-details"));
        }
    }

    protected override void Refresh()
    {
        bool stillExact = Coordinator.State.WorkspaceId == _receipt.WorkspaceId
            && Coordinator.State.ContentRevision == _receipt.SavedContentRevision
            && Coordinator.State.SavedRevision == _receipt.SavedContentRevision
            && !Coordinator.State.IsDirty;
        _durability.Text = stillExact
            ? Text("Receipt values came from fresh typed skill and expense projections for this clean saved revision.")
            : Text("The runner moved past this verified receipt; the receipt remains bound to its earlier saved revision.");
        NativeTheme.BindColor(_durability, global::Microsoft.Maui.Controls.Label.TextColorProperty, stillExact ? NativeTheme.Muted : NativeTheme.Danger);
    }
}
