using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed record Sr5CareerSkillGroupWizardDependencies(
    Sr5CareerSkillGroupCheckpointStore Store,
    ISr5CareerSkillGroupCheckpointAuthority CheckpointAuthority);

/// <summary>
/// Phone-deep first step. The page only selects an exact Core quote and creates
/// a durable review checkpoint; no mutation is reachable from this surface.
/// </summary>
public sealed class Sr5CareerSkillGroupWizardPage : NativePageBase
{
    private readonly CareerSkillGroupAdvanceEditorState _editor;
    private readonly Sr5CareerSkillGroupCoordinator _authority;
    private readonly Sr5CareerSkillGroupCheckpointStore _store;
    private readonly ISr5CareerSkillGroupCheckpointAuthority _checkpointAuthority;
    private readonly VerticalStackLayout _choices;
    private readonly Label _pendingSummary;
    private readonly Picker _groups;
    private bool _checkingAdvancement;
    private readonly Label _rating;
    private readonly Label _cost;
    private readonly Label _blocker;
    private readonly Label _recovery;
    private readonly Button _review;
    private readonly Button _resume;
    private readonly Button _resolve;
    private readonly Button _abandon;
    private CharacterCareerSkillGroupAdvanceQuote? _selected;
    private Sr5CareerSkillGroupDraft? _recoveryDraft;
    private Sr5CareerSkillGroupCheckpoint? _checkpoint;
    private int _automaticResolutionStarted;
    private bool _checkpointLoaded;
    private bool _checkpointBlocked;

    public Sr5CareerSkillGroupWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerSkillGroupAdvanceEditorState editor)
        : this(coordinator, editor, CreateDependencies(coordinator, editor))
    {
    }

    private Sr5CareerSkillGroupWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerSkillGroupAdvanceEditorState editor,
        Sr5CareerSkillGroupWizardDependencies dependencies)
        : this(
            coordinator,
            editor,
            new Sr5CareerSkillGroupCoordinator(
                new RunnerSessionSr5CareerSkillGroupPresenter(coordinator),
                dependencies.CheckpointAuthority),
            dependencies.Store,
            dependencies.CheckpointAuthority)
    {
    }

    private static Sr5CareerSkillGroupWizardDependencies CreateDependencies(
        RunnerSessionCoordinator coordinator,
        CareerSkillGroupAdvanceEditorState editor)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(editor);
        ISr5CareerCheckpointOwnerAuthority ownerAuthority = coordinator.CreateSkillGroupCheckpointOwnerAuthority();
        // An explicit reselection can return to the same owner, workspace and revision.
        // Keep the durable checkpoint available to the next wizard only.
        long activation = coordinator.RunnerSelectionGeneration;
        var account = coordinator.State.DisplayOwnerContext;
        bool IsCurrent() => account is not null && coordinator.IsCareerNavigationOwnerCurrent(account)
            && coordinator.State.ConflictState is null
            && coordinator.RunnerSelectionGeneration == activation;
        Sr5CareerSkillGroupLiveCheckpointAuthority checkpointAuthority = new(
            ownerAuthority,
            editor,
            () => new RunnerSessionSr5CareerSkillGroupPresenter(coordinator).Binding,
            IsCurrent,
            () => IsCurrent() && coordinator.TryAcquireDamageJournalOwner(account, editor.WorkspaceId, out var lease)
                ? lease : null);
        return new(
            Sr5CareerSkillGroupCheckpointStore.CreateDefault(checkpointAuthority),
            checkpointAuthority);
    }

    internal Sr5CareerSkillGroupWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerSkillGroupAdvanceEditorState editor,
        Sr5CareerSkillGroupCoordinator authority,
        Sr5CareerSkillGroupCheckpointStore store,
        ISr5CareerSkillGroupCheckpointAuthority checkpointAuthority) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _checkpointAuthority = checkpointAuthority
            ?? throw new ArgumentNullException(nameof(checkpointAuthority));
        Sr5CareerRunnerGuard.RequireCreated(
            new RunnerSessionSr5CareerSkillGroupPresenter(coordinator).Binding);
        if (coordinator.State.WorkspaceId != editor.WorkspaceId
            || coordinator.State.ContentRevision != editor.ContentRevision)
        {
            throw new InvalidOperationException(
                Text("The SR5 SkillGroup route requires the current exact runner revision."));
        }

        _selected = editor.SkillGroups.FirstOrDefault();
        Title = Text("Advance skill group");
        AutomationId = Sr5CareerWizardRoutes.SkillGroupChoose;

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 1 of 3")));
        _choices = new VerticalStackLayout { Spacing = 14 };
        body.Add(_choices);
        _choices.Add(NativeTheme.Title(Text(editor.SkillGroups.Count > 0
            ? "Choose a skill group" : "Advance skill group")));
        VerticalStackLayout selection = new()
        {
            Spacing = 14,
            IsVisible = editor.SkillGroups.Count > 0
        };
        _choices.Add(selection);
        selection.Add(NativeTheme.Body(
            Text("Choose a group to review its next rating and Karma cost. You spend Karma only when you confirm."),
            NativeTheme.Muted));

        selection.Add(NativeTheme.FieldLabel(Text("Skill group")));
        _groups = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-career-skill-group-picker",
            Title = Text("Saved skill group"),
            ItemsSource = editor.SkillGroups.Select(SkillGroupLabel).ToArray(),
            SelectedIndex = editor.SkillGroups.Count > 0 ? 0 : -1,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _groups.SelectedIndexChanged += (_, _) => SelectSkillGroup();
        selection.Add(_groups);

        _rating = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _rating.AutomationId = "sr5-career-skill-group-rating";
        _choices.Add(_rating);
        _cost = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _cost.AutomationId = "sr5-career-skill-group-cost";
        _choices.Add(_cost);
        _blocker = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        _blocker.AutomationId = "sr5-career-skill-group-blocker";
        _choices.Add(_blocker);
        _recovery = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _recovery.AutomationId = "sr5-career-skill-group-recovery";

        if (editor.OmittedSkillGroupCount > 0)
        {
            Label omitted = NativeTheme.Body(
                Format(
                    "Some skill groups are unavailable ({0}).",
                    editor.OmittedSkillGroupCount.ToString(CultureInfo.InvariantCulture)),
                NativeTheme.Danger);
            omitted.AutomationId = "sr5-career-skill-group-omitted";
            _choices.Add(NativeTheme.Card(omitted));
        }

        _pendingSummary = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _pendingSummary.AutomationId = "sr5-career-skill-group-pending";
        body.Add(_pendingSummary);
        body.Add(_recovery);
        _review = NativeTheme.PrimaryButton(Text("Review advancement"));
        _review.AutomationId = "sr5-career-skill-group-review";
        _review.Clicked += async (_, _) => await RunAsync(OpenReviewAsync);
        body.Add(_review);
        _resume = NativeTheme.SecondaryButton(Text("Resume reviewed advancement"));
        _resume.AutomationId = "sr5-career-skill-group-resume";
        _resume.Clicked += async (_, _) => await RunAsync(ResumeReviewAsync);
        body.Add(_resume);
        _resolve = NativeTheme.PrimaryButton(Text("Check whether the group advanced"));
        _resolve.AutomationId = "sr5-career-skill-group-resolve-outcome";
        _resolve.Clicked += async (_, _) => await RunAsync(ResolveCheckpointAsync);
        body.Add(_resolve);
        _abandon = NativeTheme.SecondaryButton(Text("Abandon reviewed draft"));
        _abandon.AutomationId = "sr5-career-skill-group-abandon-reviewed";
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
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrentAppearanceGeneration(appearance)) return;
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

    private static string SkillGroupLabel(CharacterCareerSkillGroupAdvanceQuote group)
        => group.CanAdvance
            ? Format(
                "{0} · {1} → {2} · {3} Karma",
                group.Name,
                group.GroupRating.ToString(CultureInfo.InvariantCulture),
                group.TargetGroupRating.ToString(CultureInfo.InvariantCulture),
                group.KarmaCost.ToString(CultureInfo.InvariantCulture))
            : Format("blocked · {0}", group.Name);

    private static string GroupBlocker(CharacterCareerSkillGroupAdvanceBlocker blocker)
        => blocker switch
        {
            CharacterCareerSkillGroupAdvanceBlocker.None => string.Empty,
            CharacterCareerSkillGroupAdvanceBlocker.NotCareerCharacter => Text("Finish creating this runner before advancing a skill group."),
            CharacterCareerSkillGroupAdvanceBlocker.UnsupportedRuleset => Text("This advancement requires an SR5 runner."),
            CharacterCareerSkillGroupAdvanceBlocker.ForeignTarget => Text("This group is not on the saved runner. Reopen skill groups."),
            CharacterCareerSkillGroupAdvanceBlocker.InvalidMemberProjection => Text("The skills in this group could not be verified."),
            CharacterCareerSkillGroupAdvanceBlocker.Broken => Text("This group is broken. Advance its skills individually."),
            CharacterCareerSkillGroupAdvanceBlocker.Disabled => Text("This group is disabled for this runner."),
            CharacterCareerSkillGroupAdvanceBlocker.AtMaximum => Text("This group has reached its maximum rating."),
            CharacterCareerSkillGroupAdvanceBlocker.InsufficientKarma => Text("The runner does not have enough Karma for this advancement."),
            _ => Text("This skill group cannot advance."),
        };

    private void SelectSkillGroup()
    {
        _selected = _groups.SelectedIndex >= 0
            && _groups.SelectedIndex < _editor.SkillGroups.Count
            ? _editor.SkillGroups[_groups.SelectedIndex]
            : null;
        RefreshEnabledState();
    }

    private void RefreshEnabledState()
    {
        bool sr5 = Sr5CareerWizardCatalog.IsSr5CareerRunner(
            Coordinator.State.Profile?.Created == true,
            Coordinator.State.Rules?.GameEdition);
        bool revisionMatches = sr5 && _checkpointAuthority.CurrentOwnerId != Guid.Empty
            && Coordinator.State.WorkspaceId == _editor.WorkspaceId
            && Coordinator.State.ContentRevision == _editor.ContentRevision;
        bool hasGroups = _editor.SkillGroups.Count > 0;
        bool showEmptyState = revisionMatches && !hasGroups
            && _editor.OmittedSkillGroupCount == 0
            && _checkpoint is null && !_checkpointBlocked;
        bool reviewedOwned = _checkpoint is not null
            && _recoveryDraft is not null
            && _checkpoint.MatchesActionDraft(_recoveryDraft)
            && _checkpointAuthority.OwnsReviewed(_checkpoint);
        // A newly loaded editor may quote a different group or the next rank.
        // Show only the original, owner-bound request while looking up its outcome.
        bool checkingPrior = _checkpoint?.Phase is Sr5CareerCheckpointPhase.Applying
            or Sr5CareerCheckpointPhase.Applied;
        bool canCheck = _checkpointLoaded && checkingPrior && _checkpoint is not null
            && _checkpointAuthority.OwnsCurrentRunner(_checkpoint);
        _choices.IsVisible = _checkpointLoaded && !checkingPrior && !_checkpointBlocked
            && revisionMatches && (_checkpoint is null || reviewedOwned);
        _review.IsVisible = _choices.IsVisible && hasGroups;
        _pendingSummary.Text = canCheck ? SkillGroupLabel(_checkpoint!.Draft.Quote) : string.Empty;
        _pendingSummary.IsVisible = canCheck;
        _groups.IsEnabled = _checkpointLoaded && revisionMatches && _checkpoint is null && _editor.SkillGroups.Count > 0;
        _rating.IsVisible = hasGroups || showEmptyState;
        _rating.Text = showEmptyState
            ? Text("No skill groups are available to advance.")
            : _selected is null
                ? (hasGroups ? Text("No exact skill-group quote is available.") : string.Empty)
                : !_selected.CanAdvance
                    ? Format("Group {0} · cost rating {1} · maximum {2}",
                        _selected.GroupRating.ToString(CultureInfo.InvariantCulture),
                        _selected.CostRating.ToString(CultureInfo.InvariantCulture),
                        _selected.RatingMaximum.ToString(CultureInfo.InvariantCulture))
                    : Format(
                        "Group {0} → {1} · cost rating {2} → {3} · {4} enabled member(s) · maximum {5}",
                        _selected.GroupRating.ToString(CultureInfo.InvariantCulture),
                        _selected.TargetGroupRating.ToString(CultureInfo.InvariantCulture),
                        _selected.CostRating.ToString(CultureInfo.InvariantCulture),
                        _selected.TargetCostRating.ToString(CultureInfo.InvariantCulture),
                        _selected.EnabledMemberCount.ToString(CultureInfo.InvariantCulture),
                        _selected.RatingMaximum.ToString(CultureInfo.InvariantCulture));
        _cost.IsVisible = hasGroups;
        _cost.Text = _selected is null
            ? string.Empty
            : _selected.KarmaCost < 0
                ? Text("Karma cost unavailable")
                : !_selected.CanAdvance
                    ? Format(
                        "Cost {0} Karma · available {1}",
                        _selected.KarmaCost.ToString(CultureInfo.InvariantCulture),
                        _selected.AvailableKarma.ToString(CultureInfo.InvariantCulture))
                    : Format(
                        "Cost {0} Karma · available {1} · after {2}",
                        _selected.KarmaCost.ToString(CultureInfo.InvariantCulture),
                        _selected.AvailableKarma.ToString(CultureInfo.InvariantCulture),
                        (_selected.AvailableKarma - _selected.KarmaCost).ToString(CultureInfo.InvariantCulture));
        _blocker.Text = !sr5
            ? Text("This action is available only to a created SR5 runner.")
            : !revisionMatches
                ? Text("This runner changed. Reopen skill-group advancement.")
                : _selected is null
                    ? (hasGroups ? Text("No exact skill-group projection is available.") : string.Empty)
                    : GroupBlocker(_selected.Blocker);
        _review.IsEnabled = _checkpointLoaded && !_checkpointBlocked && revisionMatches
            && _checkpoint is null
            && _selected is { CanAdvance: true }
            && CharacterCareerSkillGroupAdvanceRules.IsCoherent(_selected);
        _resume.IsVisible = reviewedOwned;
        _resume.IsEnabled = _checkpointLoaded && revisionMatches && reviewedOwned;
        _resolve.IsVisible = canCheck;
        _resolve.IsEnabled = canCheck && !_checkingAdvancement;
        _resolve.Text = _checkingAdvancement
            ? Text("Checking saved advancement…")
            : Text("Check whether the group advanced");
        _abandon.IsVisible = _checkpoint?.Phase == Sr5CareerCheckpointPhase.Reviewed;
        _abandon.IsEnabled = _checkpointLoaded && _abandon.IsVisible && _checkpoint is not null
            && _checkpointAuthority.OwnsCurrentRunner(_checkpoint);
        if (_checkpointLoaded && _checkpoint?.Phase == Sr5CareerCheckpointPhase.Reviewed && !reviewedOwned)
        {
            _recovery.Text = !_abandon.IsEnabled
                ? Text("A saved reviewed action is not authorized for this current SR5 owner and runner revision.")
                : Coordinator.State.ContentRevision > _checkpoint.Draft.ExpectedContentRevision
                    ? Text("The runner changed. Discard this review to choose a skill group again.")
                    : Text("This review uses an earlier version. Discard it, then review the advancement again before spending Karma.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty,
                _abandon.IsEnabled ? NativeTheme.Muted : NativeTheme.Danger);
        }
        else if (_checkpointLoaded && _checkpoint is null && !_checkpointBlocked && !revisionMatches)
        {
            _recovery.Text = Text("This runner changed. Reopen skill-group advancement.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
        }
    }

    private async Task OpenReviewAsync()
    {
        RefreshEnabledState();
        if (!_review.IsEnabled) return;
        long appearance = CaptureAppearanceGeneration();
        Sr5CareerRunnerGuard.RequireCreated(
            new RunnerSessionSr5CareerSkillGroupPresenter(Coordinator).Binding);
        if (!Sr5CareerSkillGroupDraft.TryCreate(
                _editor,
                _selected,
                _checkpointAuthority.CurrentOwnerId,
                Guid.NewGuid(),
                DateTime.Now,
                out Sr5CareerSkillGroupDraft draft,
                out string blocker))
        {
            await DisplayAlertAsync(Text("Cannot review"), blocker, Text("OK"));
            return;
        }
        if (!draft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision))
        {
            await DisplayAlertAsync(Text("Runner changed"), Text("Reopen skill-group advancement."), Text("OK"));
            return;
        }

        Sr5CareerSkillGroupCheckpoint candidate = Sr5CareerSkillGroupCheckpoint.FromDraft(draft);
        var created = await Task.Run(() =>
        {
            bool success = _store.TryCreate(candidate, out var saved, out var failure);
            return (Success: success, Saved: saved, Blocker: failure);
        });
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        Sr5CareerSkillGroupCheckpoint stored = created.Saved;
        blocker = created.Blocker;
        if (!created.Success)
        {
            await DisplayAlertAsync(Text("Review not checkpointed"), blocker, Text("OK"));
            return;
        }
        if (!_checkpointAuthority.OwnsReviewed(stored)) return;
        _checkpoint = stored;
        _recoveryDraft = draft;
        await Navigation.PushAsync(new Sr5CareerSkillGroupReviewPage(
            Coordinator,
            draft,
            stored,
            _authority,
            _store,
            _checkpointAuthority));
    }

    private async Task ResumeReviewAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!CanResumeReview(appearance)) return;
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
        var review = new Sr5CareerSkillGroupReviewPage(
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
           && _checkpointLoaded && !_checkpointBlocked && !_checkingAdvancement;

    private async Task ResolveCheckpointAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        if (_checkpoint is null
            || _checkpoint.Phase is not (Sr5CareerCheckpointPhase.Applying
                or Sr5CareerCheckpointPhase.Applied)
            || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint))
        {
            _recovery.Text = Text("This recovery lock belongs to another owner or SR5 runner context.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }

        if (_checkingAdvancement) return;
        _checkingAdvancement = true;
        RefreshEnabledState();
        try
        {
            await CheckSavedAdvancementAsync(_checkpoint, appearance);
        }
        finally
        {
            _checkingAdvancement = false;
            // A lookup can outlive a departure and return to this same page.
            // Release its busy state for the current appearance without using its result.
            if (IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())) RefreshEnabledState();
        }
    }

    private async Task CheckSavedAdvancementAsync(Sr5CareerSkillGroupCheckpoint original, long appearance)
    {
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(original)) return;
        Sr5CareerSkillGroupRecoveryResolution resolution;
        try
        {
            resolution = await _authority.ResolveAsync(original, _store);
        }
        catch (InvalidOperationException) when (original.Phase == Sr5CareerCheckpointPhase.Applying)
        {
            // The departing review may have recorded the outcome before we acquired its lease.
            await RefreshAfterConcurrentSaveAsync(original, appearance);
            return;
        }
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(original)) return;
        if (resolution.Status == Sr5CareerSkillGroupRecoveryStatus.OutcomeUnknown
            || (original.Phase == Sr5CareerCheckpointPhase.Applied
                && (resolution.Status != Sr5CareerSkillGroupRecoveryStatus.AppliedVerified
                    || original.Receipt != resolution.Receipt)))
        {
            _recovery.Text = Text("The result is still unknown. Check again to see whether the group advanced. This check costs no Karma.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }

        Sr5CareerSkillGroupCheckpoint stored = original;
        if (original.Phase == Sr5CareerCheckpointPhase.Applying)
        {
            var recorded = await Task.Run(() =>
            {
                bool success = _store.TryRecordAuthoritativeResolution(
                    Sr5CareerSkillGroupCheckpointCas.From(original), resolution, out var saved, out _);
                return (Success: success, Saved: saved);
            });
            if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(original)) return;
            if (!recorded.Success)
            {
                await RefreshAfterConcurrentSaveAsync(original, appearance);
                return;
            }
            stored = recorded.Saved;
        }
        _checkpoint = stored;
        if (resolution.Status == Sr5CareerSkillGroupRecoveryStatus.AppliedVerified
            && resolution.Receipt is { } receipt && receipt == stored.Receipt)
        {
            _recovery.Text = Text("The saved receipt confirms this advancement.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
            await Navigation.PushAsync(new Sr5CareerSkillGroupReceiptPage(
                Coordinator,
                receipt,
                stored,
                _authority,
                _store,
                _checkpointAuthority));
            return;
        }

        await LoadRecoveryCheckpointAsync();
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        if (resolution.Status != Sr5CareerSkillGroupRecoveryStatus.NotAppliedVerified
            || _checkpoint is null || !_checkpoint.MatchesRecoveryDraft(original.Draft)
            || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint)
            || (_checkpoint.Draft.IsExact() && !_checkpointAuthority.OwnsReviewed(_checkpoint))) return;
        _recovery.Text = !_checkpoint.Draft.IsExact()
            ? Text("This advancement was not saved. Discard the old review, then review the advancement again.")
            : Text("This advancement was not saved. Resume the review to confirm it.");
        NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
    }

    private async Task RefreshAfterConcurrentSaveAsync(Sr5CareerSkillGroupCheckpoint original, long appearance)
    {
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(original)) return;
        await LoadRecoveryCheckpointAsync();
        if (!IsCurrentAppearanceGeneration(appearance) || _checkpoint is not { } current
            || !current.MatchesRecoveryDraft(original.Draft) || !_checkpointAuthority.OwnsCurrentRunner(current)) return;

        // Only a matching Applied successor permits one more read. Applied cannot
        // enter the Applying lease or recording path, and never resends advancement.
        if (current.Phase == Sr5CareerCheckpointPhase.Applied && current.Version - 1 == original.Version)
        {
            await CheckSavedAdvancementAsync(current, appearance);
        }
        else if (current.Phase == Sr5CareerCheckpointPhase.Applying)
        {
            _recovery.Text = Text("The result is still unknown. Check again to see whether the group advanced. This check costs no Karma.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
        }
    }

    private async Task AbandonReviewedAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        var review = _checkpoint;
        if (review is null || review.Phase != Sr5CareerCheckpointPhase.Reviewed || !_checkpointAuthority.OwnsCurrentRunner(review))
        {
            await DisplayAlertAsync(
                Text("Cannot abandon"),
                Text("Only the current owner and saved runner may abandon this review."),
                Text("OK"));
            return;
        }
        var expected = Sr5CareerSkillGroupCheckpointCas.From(review);
        bool confirmed = await DisplayAlertAsync(
            Text("Abandon reviewed skill group?"),
            Text("This removes only the durable review checkpoint and does not change the runner."),
            Text("Abandon"),
            Text("Keep"));
        if (!confirmed || !IsCurrentAppearanceGeneration(appearance) || _checkpoint != review) return;
        var removed = await Task.Run(() =>
        {
            bool success = _store.TryDeleteReviewed(expected, out var failure);
            return (Success: success, Blocker: failure);
        });
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        string blocker = removed.Blocker;
        if (!removed.Success)
        {
            await DisplayAlertAsync(Text("Checkpoint not deleted"), blocker, Text("OK"));
            return;
        }
        _checkpoint = null;
        _recoveryDraft = null;
        _recovery.Text = string.Empty;
        RefreshEnabledState();
    }

    private async Task LoadRecoveryCheckpointAsync(CancellationToken token = default)
    {
        long appearance = CaptureAppearanceGeneration();
        _checkpointLoaded = false;
        _recovery.Text = Text("Checking for a saved skill group advancement…");
        NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        RefreshEnabledState();
        var loaded = await Task.Run(() =>
        {
            bool found = _store.TryRead(out var saved, out var failure);
            return (Found: found, Saved: saved, Blocker: failure);
        }, token);
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        _checkpointLoaded = true;
        _checkpointBlocked = !string.IsNullOrWhiteSpace(loaded.Blocker);
        _checkpoint = null;
        _recoveryDraft = null;
        Sr5CareerSkillGroupCheckpoint checkpoint = loaded.Saved;
        string blocker = loaded.Blocker;
        if (!loaded.Found)
        {
            _recovery.Text = blocker;
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, string.IsNullOrWhiteSpace(blocker)
                ? NativeTheme.Muted
                : NativeTheme.Danger);
            return;
        }
        _checkpoint = checkpoint;
        if (checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            if (Coordinator.State.ContentRevision > checkpoint.Draft.ExpectedContentRevision
                && _checkpointAuthority.OwnsCurrentRunner(checkpoint))
            {
                _recovery.Text = Text("The runner changed. Discard this review to choose a skill group again.");
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
                return;
            }
            if (!checkpoint.Draft.IsExact() && _checkpointAuthority.OwnsCurrentRunner(checkpoint))
            {
                _recovery.Text = Text("This review uses an earlier version. Discard it, then review the advancement again before spending Karma.");
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
                return;
            }
            if (!checkpoint.TryResume(
                    _editor,
                    out Sr5CareerSkillGroupDraft draft,
                    out _)
                || !_checkpointAuthority.OwnsReviewed(checkpoint))
            {
                _recovery.Text = Text("A saved reviewed action is not authorized for this current SR5 owner and runner revision.");
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            _checkpoint = checkpoint;
            _recoveryDraft = draft;
            _recovery.Text = Text("You can resume your review. No Karma has been spent.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
            int index = _editor.SkillGroups
                .Select((candidate, candidateIndex) => (candidate, candidateIndex))
                .First(pair => pair.candidate.Identity == draft.Quote.Identity)
                .candidateIndex;
            _groups.SelectedIndex = index;
            return;
        }
        if (!_checkpointAuthority.OwnsCurrentRunner(checkpoint))
        {
            _recovery.Text = Text("Reopen the original runner with the same account to check the saved advancement.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }
        _checkpoint = checkpoint;
        _recovery.Text = checkpoint.Phase == Sr5CareerCheckpointPhase.Applying
            ? Text("Check whether this advancement was saved. Checking will not spend Karma again.")
            : Text("This advancement was saved. Open the receipt to see the new rating and Karma balance.");
        NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
    }
}

/// <summary>
/// Step two is a pure preview. Apply is exposed only after the durable CAS
/// journal has moved this exact owner/action from Reviewed to Applying.
/// </summary>
public sealed class Sr5CareerSkillGroupReviewPage : NativePageBase
{
    private readonly Sr5CareerSkillGroupDraft _draft;
    private Sr5CareerSkillGroupCheckpoint _checkpoint;
    private readonly Sr5CareerSkillGroupCoordinator _authority;
    private readonly Sr5CareerSkillGroupCheckpointStore _store;
    private readonly ISr5CareerSkillGroupCheckpointAuthority _checkpointAuthority;
    private readonly Button _apply;
    private readonly Label _blocker;
    private int _attempted;

    internal Sr5CareerSkillGroupReviewPage(
        RunnerSessionCoordinator coordinator,
        Sr5CareerSkillGroupDraft draft,
        Sr5CareerSkillGroupCheckpoint checkpoint,
        Sr5CareerSkillGroupCoordinator authority,
        Sr5CareerSkillGroupCheckpointStore store,
        ISr5CareerSkillGroupCheckpointAuthority checkpointAuthority) : base(coordinator)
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
                Text("The skill-group preview does not own its durable review checkpoint."));
        }

        Title = Text("Review skill group");
        AutomationId = Sr5CareerWizardRoutes.SkillGroupReview;
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 2 of 3")));
        body.Add(NativeTheme.Title(Text("Review advancement")));
        VerticalStackLayout diff = new() { Spacing = 8 };
        diff.Add(NativeTheme.Metric(Text("Skill group"), _draft.Quote.Name));
        diff.Add(NativeTheme.Metric(
            Text("Group rating"),
            $"{_draft.Quote.GroupRating} → {_draft.Quote.TargetGroupRating}"));
        diff.Add(NativeTheme.Metric(Text("Runner Karma"),
            $"{_draft.Quote.AvailableKarma} → {_draft.Plan.SavedCharacterKarma}"));
        diff.Add(NativeTheme.Metric(Text("Karma cost"), _draft.Quote.KarmaCost.ToString(CultureInfo.InvariantCulture)));
        body.Add(NativeTheme.Card(diff));
        _blocker = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        body.Add(_blocker);
        _apply = NativeTheme.PrimaryButton(Text("Confirm advancement"));
        _apply.AutomationId = "sr5-career-skill-group-apply";
        _apply.Clicked += async (_, _) =>
        {
            long appearance = CaptureAppearanceGeneration();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            if (Interlocked.CompareExchange(ref _attempted, 1, 0) == 0)
            {
                RefreshEnabledState();
                await RunAsync(() => ApplyAsync(appearance));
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
            technical.Add(NativeTheme.Metric(
                Text("Cost rating"),
                $"{_draft.Quote.CostRating} → {_draft.Quote.TargetCostRating}"));
            technical.Add(NativeTheme.Metric(
                Text("Group Karma points"),
                $"{_draft.Quote.KarmaPoints} → {_draft.Plan.SavedGroupKarmaPoints}"));
            technical.Add(NativeTheme.Metric(Text("Enabled members"), _draft.Quote.EnabledMemberCount.ToString(CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(Text("Rating maximum"), _draft.Quote.RatingMaximum.ToString(CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(
                Text("Application time"),
                $"{_draft.Quote.ApplicationDuration} · {_draft.Quote.TimeAuthority}"));
            foreach (CharacterCareerSkillGroupPrerequisiteResult prerequisite in _draft.Quote.Prerequisites)
            {
                technical.Add(NativeTheme.Metric(
                    Format("Prerequisite · {0}", prerequisite.Prerequisite),
                    Format(
                        prerequisite.Satisfied ? "satisfied · {0}" : "blocked · {0}",
                        prerequisite.Authority)));
            }
            technical.Add(NativeTheme.Metric(Text("Expense"), _draft.Plan.ExpenseReason));
            technical.Add(NativeTheme.Metric(Text("Transaction"), _draft.Plan.TransactionId.ToString("D")));
            technical.Add(NativeTheme.Metric(Text("Expense identity"), _draft.Plan.ExpenseId.ToString("D")));
            technical.Add(NativeTheme.Metric(Text("Content authority"), _draft.RuntimeAuthority.ContentDigest));
            technical.Add(NativeTheme.Metric(Text("Runtime authority"), _draft.RuntimeAuthority.RuntimeDigest));
            technical.Add(NativeTheme.Metric(Text("Date"), _draft.Plan.ExpenseDateLocal.ToString("O", CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(Text("Undo"), $"{_draft.Plan.KarmaUndoType} · {_draft.Plan.UndoObjectId}"));
            technical.Add(NativeTheme.Body(
                Text("The exact checkpoint moves to Applying before mutation. Success is shown only after the atomic Core service returns a digest-verified persisted receipt for the reviewed identity, costs and revisions."),
                NativeTheme.Muted));
            body.Add(NativeTheme.TechnicalDetails(technical, "sr5-career-skill-group-review-details"));
        }
    }

    protected override void Refresh() => RefreshEnabledState();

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
                ? Text("Saving the skill group advancement…")
                : string.Empty;
    }

    private async Task ApplyAsync(long appearance)
    {
        if (!_checkpoint.MatchesActionDraft(_draft)
            || !_checkpointAuthority.OwnsReviewed(_checkpoint))
        {
            await DisplayAlertAsync(
                Text("Apply blocked"),
                Text("The exact reviewed action no longer owns this runner."),
                Text("OK"));
            return;
        }
        var expected = Sr5CareerSkillGroupCheckpointCas.From(_checkpoint);
        // Confirmation admits one operation. Navigation only retires its UI;
        // storage and the original runner authority still gate dispatch.
        var transition = await Task.Run(() =>
        {
            bool began = _store.TryBeginApply(expected, out var saved, out var failure);
            return (Began: began, Saved: saved, Blocker: failure);
        });
        Sr5CareerSkillGroupCheckpoint applying = transition.Saved;
        string blocker = transition.Blocker;
        if (!transition.Began)
        {
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            await DisplayAlertAsync(
                Text("Apply blocked"),
                blocker,
                Text("OK"));
            return;
        }
        _checkpoint = applying;
        if (!_checkpointAuthority.OwnsCurrentRunner(applying)
            || !_draft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision)
            || Coordinator.State.SavedRevision != _draft.ExpectedContentRevision
            || Coordinator.State.IsDirty) return;

        Sr5CareerSkillGroupApplyResult result = await _authority.ApplyAsync(
            _draft,
            applying,
            _store);
        if (result.Status == Sr5CareerSkillGroupApplyStatus.OutcomeUnknown)
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(applying)) return;
            await DisplayAlertAsync(
                Text("Outcome unresolved"),
                Format("{0} Go back to Skill Groups to check whether the advancement was saved. Checking will not spend Karma again.", result.Message),
                Text("OK"));
            return;
        }
        var outcome = await Task.Run(() =>
        {
            bool recorded = _store.TryRecordAuthoritativeResolution(
                Sr5CareerSkillGroupCheckpointCas.From(applying), result.Resolution, out var saved, out var failure);
            return (Recorded: recorded, Saved: saved, Blocker: failure);
        });
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(applying)) return;
        Sr5CareerSkillGroupCheckpoint resolved = outcome.Saved;
        blocker = outcome.Blocker;
        if (!outcome.Recorded)
        {
            await DisplayAlertAsync(Text("Outcome not checkpointed"), blocker, Text("OK"));
            return;
        }
        _checkpoint = resolved;
        if (result.Status == Sr5CareerSkillGroupApplyStatus.RejectedBeforeMutation)
        {
            await DisplayAlertAsync(
                Text("Not applied"),
                Text("Core rejected the exact command and the runner stayed at the reviewed revision. Return and resume the review before retrying."),
                Text("OK"));
            return;
        }

        await Navigation.PushAsync(new Sr5CareerSkillGroupReceiptPage(
            Coordinator,
            result.Receipt!,
            resolved,
            _authority,
            _store,
            _checkpointAuthority));
    }
}

public sealed class Sr5CareerSkillGroupReceiptPage : NativePageBase
{
    private readonly CharacterCareerSkillGroupAdvanceReceipt _receipt;
    private readonly Sr5CareerSkillGroupCheckpoint _checkpoint;
    private readonly Sr5CareerSkillGroupCoordinator _authority;
    private readonly Sr5CareerSkillGroupCheckpointStore _store;
    private readonly ISr5CareerSkillGroupCheckpointAuthority _checkpointAuthority;
    private readonly Label _durability;
    private readonly Button _acknowledge;

    internal Sr5CareerSkillGroupReceiptPage(
        RunnerSessionCoordinator coordinator,
        CharacterCareerSkillGroupAdvanceReceipt receipt,
        Sr5CareerSkillGroupCheckpoint checkpoint,
        Sr5CareerSkillGroupCoordinator authority,
        Sr5CareerSkillGroupCheckpointStore store,
        ISr5CareerSkillGroupCheckpointAuthority checkpointAuthority) : base(coordinator)
    {
        _receipt = receipt ?? throw new ArgumentNullException(nameof(receipt));
        _checkpoint = checkpoint ?? throw new ArgumentNullException(nameof(checkpoint));
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _checkpointAuthority = checkpointAuthority
            ?? throw new ArgumentNullException(nameof(checkpointAuthority));
        if (checkpoint.Phase != Sr5CareerCheckpointPhase.Applied
            || !Sr5CareerSkillGroupCoordinator.ReceiptMatchesDraft(checkpoint.Draft, receipt)
            || !_checkpointAuthority.OwnsCurrentRunner(checkpoint))
        {
            throw new InvalidOperationException(
                Text("The typed skill-group receipt does not own the resolved checkpoint."));
        }

        Title = Text("Skill-group receipt");
        AutomationId = Sr5CareerWizardRoutes.SkillGroupReceipt;
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 3 of 3")));
        body.Add(NativeTheme.Title(Text("Advancement saved")));
        VerticalStackLayout details = new() { Spacing = 8 };
        details.Add(NativeTheme.Metric(Text("Skill group"), checkpoint.Draft.Quote.Name));
        details.Add(NativeTheme.Metric(Text("Group rating"), $"{receipt.GroupRatingBefore} → {receipt.GroupRatingAfter}"));
        details.Add(NativeTheme.Metric(Text("Runner Karma"), $"{receipt.CharacterKarmaBefore} → {receipt.CharacterKarmaAfter}"));
        details.Add(NativeTheme.Metric(Text("Expense"), receipt.ExpenseAmount.ToString(CultureInfo.InvariantCulture)));
        body.Add(NativeTheme.Card(details));
        _durability = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        body.Add(_durability);
        _acknowledge = NativeTheme.PrimaryButton(Text("Continue"));
        _acknowledge.AutomationId = "sr5-career-skill-group-receipt-acknowledge";
        _acknowledge.Clicked += async (_, _) =>
        {
            long appearance = CaptureAppearanceGeneration();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            await RunAsync(async () =>
            {
                if (!_checkpointAuthority.OwnsCurrentRunner(_checkpoint))
                {
                    Refresh();
                    return;
                }
                var removed = await Task.Run(() =>
                {
                    bool success = _store.TryDeleteApplied(
                        Sr5CareerSkillGroupCheckpointCas.From(_checkpoint), _receipt, out var failure);
                    return (Success: success, Blocker: failure);
                });
                if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint))
                    return;
                string blocker = removed.Blocker;
                if (!removed.Success)
                {
                    await DisplayAlertAsync(Text("Receipt remains pending"), blocker, Text("OK"));
                    return;
                }
                await Navigation.PopToRootAsync();
            });
        };
        body.Add(_acknowledge);
        if (NativeTheme.TechnicalDetailsEnabled)
        {
            AddTechnicalDetails();
        }
        Button correct = NativeTheme.SecondaryButton(Text("Correct this advancement"));
        correct.AutomationId = "sr5-career-skill-group-receipt-correct";
        correct.IsEnabled = false;
        body.Add(correct);
        body.Add(NativeTheme.Body(
            Text("You cannot undo a saved skill group advancement here."),
            NativeTheme.Danger));
        Content = new ScrollView { Content = body };
        Refresh();

        void AddTechnicalDetails()
        {
            VerticalStackLayout technical = new() { Spacing = 8 };
            technical.Add(NativeTheme.Metric(Text("Cost rating"), $"{receipt.CostRatingBefore} → {receipt.CostRatingAfter}"));
            technical.Add(NativeTheme.Metric(Text("Group Karma"), $"{receipt.GroupKarmaBefore} → {receipt.GroupKarmaAfter}"));
            technical.Add(NativeTheme.Metric(Text("Transaction"), receipt.TransactionId.ToString("D")));
            technical.Add(NativeTheme.Metric(
                Text("Saved revision"),
                checked(checkpoint.Draft.ExpectedContentRevision + 1).ToString(CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Body(
                Format(
                    "receipt {0} · reviewed source {1} · rule {2} · content {3} · runtime {4} · owner {5}",
                    receipt.ReceiptDigest,
                    receipt.SourceRevisionBefore,
                    receipt.RuleDigestBefore,
                    checkpoint.Draft.RuntimeAuthority.ContentDigest,
                    checkpoint.Draft.RuntimeAuthority.RuntimeDigest,
                    checkpoint.Draft.OwnerId.ToString("D")),
                NativeTheme.Muted));
            body.Add(NativeTheme.TechnicalDetails(technical, "sr5-career-skill-group-receipt-details"));
        }
    }

    private async Task CorrectAsync()
    {
        string? reason = await DisplayPromptAsync(
            Text("Correct skill-group advancement"),
            Text("Enter the reason recorded with this compensating transaction."),
            accept: Text("Review correction"),
            cancel: Text("Keep advancement"),
            initialValue: Text("User-requested correction"),
            maxLength: CharacterCareerSkillGroupAdvanceRules.MaximumNameLength);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return;
        }
        bool confirmed = await DisplayAlertAsync(
            Text("Apply compensating correction?"),
            Text("This atomically restores the pre-advance group and Karma values and removes the exact expense."),
            Text("Correct"),
            Text("Cancel"));
        if (!confirmed)
        {
            return;
        }

        CharacterCareerSkillGroupCorrectionPlan correction = await _authority.CorrectAsync(
            _checkpoint,
            _receipt,
            Guid.NewGuid(),
            reason.Trim());
        if (!_store.TryDeleteCorrected(
                Sr5CareerSkillGroupCheckpointCas.From(_checkpoint),
                _receipt,
                correction,
                out string blocker))
        {
            await DisplayAlertAsync(
                Text("Correction saved; checkpoint remains locked"),
                blocker,
                Text("OK"));
            return;
        }

        await DisplayAlertAsync(
            Text("Correction saved"),
            Format("Compensating transaction {0} restored the reviewed values.", correction.CorrectionId.ToString("D")),
            Text("OK"));
        await Navigation.PopToRootAsync();
    }

    protected override void Refresh()
    {
        _acknowledge.IsEnabled = _checkpointAuthority.OwnsCurrentRunner(_checkpoint);
        if (!_acknowledge.IsEnabled)
        {
            _durability.Text = Text("Reopen the skill-group wizard for the saved runner to check this receipt.");
            NativeTheme.BindColor(_durability, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }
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
