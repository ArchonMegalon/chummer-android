using System.Globalization;
using Chummer.Contracts.Characters;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed record Sr5AfterRunSettlementWizardDependencies(
    Sr5AfterRunSettlementCoordinator Coordinator,
    Sr5AfterRunSettlementCheckpointStore Store,
    ISr5AfterRunSettlementCheckpointAuthority CheckpointAuthority,
    ISr5CareerCheckpointOwnerAuthority Owner);

// A review is tied to one selection in this process. A saved Reviewed
// checkpoint can still be resumed explicitly after reopening the runner.
internal sealed record Sr5SettlementReviewOrigin(
    Sr5AfterRunRewardRunnerBinding Runner,
    Chummer.Application.Owners.OwnerContextStamp? DisplayOwner)
{
    internal static Sr5SettlementReviewOrigin Capture(RunnerSessionCoordinator coordinator, Guid ownerId)
        => new(coordinator.CaptureAfterRunRewardBinding(ownerId), coordinator.State.DisplayOwnerContext);

    internal bool IsSameSelection(RunnerSessionCoordinator coordinator, Guid ownerId)
        => coordinator.CaptureAfterRunRewardBinding(ownerId).SameSelection(Runner)
            && coordinator.State.DisplayOwnerContext == DisplayOwner;

    internal bool CanReview(RunnerSessionCoordinator coordinator, Guid ownerId,
        Sr5AfterRunSettlementEditorState editor)
    {
        var current = coordinator.CaptureAfterRunRewardBinding(ownerId);
        return current.SameSelection(Runner) && current.IsCleanSavedSr5()
            && coordinator.State.DisplayOwnerContext == DisplayOwner
            && current.WorkspaceId == editor.WorkspaceId && current.ContentRevision == editor.WorkspaceRevision;
    }
}

/// <summary>Step 1: choose one exact completed-run proposal.</summary>
public sealed class Sr5AfterRunSettlementWizardPage : NativePageBase
{
    private readonly Sr5AfterRunSettlementEditorState _editor;
    private readonly Sr5AfterRunSettlementCoordinator _authority;
    private readonly Sr5AfterRunSettlementCheckpointStore _store;
    private readonly ISr5AfterRunSettlementCheckpointAuthority _checkpointAuthority;
    private readonly Picker _proposals;
    private readonly Label _details;
    private readonly Label _recovery;
    private readonly Button _continue;
    private readonly Button _naturalRecovery;
    private readonly Sr5AfterRunInjuriesView _injuries;
    private readonly Sr5AfterRunSavedReceiptAction _savedReceipt;
    private readonly CareerSocialEntry? _recoveryEntry;
    private readonly Button _resume;
    private readonly Button _resolve;
    private readonly ActivityIndicator _checking;
    private readonly Sr5SettlementReviewOrigin _origin;
    private bool _resolving;
    private readonly Button _abandon;
    private readonly Func<string, string, string, string, Task<bool>> _confirmAbandon;
    private long _discardAppearanceGeneration;
    private bool _discardPageDeparted;
    private Sr5AfterRunSettlementCandidate? _selected;
    private Sr5AfterRunSettlementCheckpoint? _checkpoint;

    public Sr5AfterRunSettlementWizardPage(
        RunnerSessionCoordinator coordinator,
        Sr5AfterRunSettlementEditorState editor)
        : this(coordinator, editor, CreateDependencies(coordinator, editor))
    {
    }

    internal Sr5AfterRunSettlementWizardPage(
        RunnerSessionCoordinator coordinator,
        Sr5AfterRunSettlementEditorState editor,
        Sr5AfterRunSettlementWizardDependencies dependencies,
        Func<string, string, string, string, Task<bool>>? confirmAbandon = null)
        : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _authority = dependencies.Coordinator;
        _store = dependencies.Store;
        _checkpointAuthority = dependencies.CheckpointAuthority;
        _origin = Sr5SettlementReviewOrigin.Capture(coordinator, _checkpointAuthority.CurrentOwnerId);
        _confirmAbandon = confirmAbandon ?? ((title, message, accept, cancel) =>
            DisplayAlertAsync(title, message, accept, cancel));
        Sr5CareerRunnerGuard.RequireCreated(
            new RunnerSessionSr5AfterRunSettlementPresenter(coordinator).Binding);
        if (!editor.IsExact()
            || coordinator.State.WorkspaceId != editor.WorkspaceId
            || coordinator.State.ContentRevision != editor.WorkspaceRevision
            || coordinator.State.SavedRevision != editor.WorkspaceRevision
            || coordinator.State.IsDirty)
        {
            throw new InvalidOperationException(
                Text("The SR5 After Run route requires the exact current clean saved runner revision."));
        }

        _recoveryEntry = coordinator.CaptureNaturalRecoveryEntry();
        _selected = editor.Candidates.FirstOrDefault();
        Title = Text("After the run");
        AutomationId = Sr5CareerWizardRoutes.AfterRunChoose;
        VerticalStackLayout body = Body();
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · After Run · 1 of 7")));
        body.Add(NativeTheme.Title(Text("Choose the completed run")));
        body.Add(NativeTheme.Body(
            Text("Choose a recorded completed run. Your runner file alone is not a run record."),
            NativeTheme.Muted));
        _savedReceipt = new(coordinator, () =>
        {
            // Observe current checkpoint custody again on click and after the
            // awaited read. A saved result never replaces Applying recovery.
            LoadCheckpoint();
            return !_resolving && !_discardPageDeparted && Navigation.ModalStack.Count == 0
                && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
                && (_checkpoint?.Phase == Sr5CareerCheckpointPhase.Reviewed
                    || _checkpoint is null && string.IsNullOrWhiteSpace(_recovery.Text));
        }, RunAsync, page => Navigation.PushAsync(page));
        body.Add(_savedReceipt);
        _naturalRecovery = NativeTheme.SecondaryButton(Text("Review recorded Play ammunition and wounds"));
        _naturalRecovery.AutomationId = "sr5-after-run-natural-recovery";
        _naturalRecovery.Clicked += async (_, _) =>
        {
            if (!CanOpenNaturalRecovery() || Navigation.ModalStack.Count != 0
                || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
            _naturalRecovery.IsEnabled = false;
            await RunAsync(() => CanOpenNaturalRecovery()
                ? Navigation.PushAsync(new Sr5NaturalRecoveryPage(Coordinator)) : Task.CompletedTask);
        };
        _injuries = new(coordinator,
            () => !_resolving && !_discardPageDeparted && _checkpoint is null && _recovery is not null && string.IsNullOrWhiteSpace(_recovery.Text)
                && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this),
            RunAsync, page => Navigation.PushAsync(page));
        body.Add(_injuries);
        body.Add(_naturalRecovery);
        body.Add(NativeTheme.Body(Text("Record shots and reloads in Play. Compare saved and current Play rounds and wounds, then confirm to save them together. Ammunition stock is unchanged. After saving, reopen After Run for rewards and consequences.")));
        _proposals = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-after-run-proposal-picker",
            Title = Text("Completed run proposal"),
            ItemsSource = editor.Candidates.Select(CandidateLabel).ToArray(),
            SelectedIndex = editor.Candidates.Count > 0 ? 0 : -1,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _proposals.SelectedIndexChanged += (_, _) => SelectProposal();
        body.Add(_proposals);
        _details = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _details.AutomationId = "sr5-after-run-proposal-context";
        body.Add(NativeTheme.Card(_details));
        if (editor.OmittedProposalCount > 0)
        {
            Label omitted = NativeTheme.Body(
                Format(
                    "{0} proposal(s) were omitted because exact catalog or Core quote authority was unavailable.",
                    editor.OmittedProposalCount.ToString(CultureInfo.InvariantCulture)),
                NativeTheme.Danger);
            omitted.AutomationId = "sr5-after-run-omitted-proposals";
            body.Add(NativeTheme.Card(omitted));
        }
        if (editor.Status != Sr5AfterRunCatalogStatus.Available)
        {
            Label unavailable = NativeTheme.Body(
                editor.Blockers.FirstOrDefault()
                    ?? Text("The governed After Run settlement authority is unavailable."),
                NativeTheme.Danger);
            unavailable.AutomationId = "sr5-after-run-authority-unavailable";
            body.Add(NativeTheme.Card(unavailable));
        }
        _recovery = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _recovery.AutomationId = "sr5-after-run-recovery-status";
        body.Add(_recovery);
        _continue = NativeTheme.PrimaryButton(Text("Review rewards"));
        _continue.AutomationId = "sr5-after-run-open-rewards";
        _continue.Clicked += async (_, _) => await RunAsync(OpenRewardsAsync);
        body.Add(_continue);
        _resume = NativeTheme.SecondaryButton(Text("Resume reviewed settlement"));
        _resume.AutomationId = "sr5-after-run-resume";
        _resume.Clicked += async (_, _) => await RunAsync(ResumeAsync);
        body.Add(_resume);
        _resolve = NativeTheme.PrimaryButton(Text("Check whether settlement was saved"));
        _resolve.AutomationId = "sr5-after-run-resolve";
        _resolve.Clicked += async (_, _) => await RunAsync(ResolveAsync);
        body.Add(_resolve);
        _checking = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "sr5-after-run-recovery-checking",
            Color = NativeTheme.Success,
            IsVisible = false
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        body.Add(_checking);
        _abandon = NativeTheme.SecondaryButton(Text("Abandon reviewed settlement"));
        _abandon.AutomationId = "sr5-after-run-abandon";
        _abandon.Clicked += async (_, _) => await AbandonReviewedAsync();
        body.Add(_abandon);
        Content = new ScrollView { Content = body };
        LoadCheckpoint();
        RefreshEnabledState();
    }

    private static Sr5AfterRunSettlementWizardDependencies CreateDependencies(
        RunnerSessionCoordinator coordinator,
        Sr5AfterRunSettlementEditorState editor)
    {
        var owner = new PreferencesSr5CareerCheckpointOwnerAuthority();
        var checkpointAuthority = new Sr5AfterRunSettlementLiveCheckpointAuthority(
            owner,
            editor,
            () => new RunnerSessionSr5AfterRunSettlementPresenter(coordinator).Binding);
        return new(
            new Sr5AfterRunSettlementCoordinator(
                new RunnerSessionSr5AfterRunSettlementPresenter(coordinator),
                owner),
            Sr5AfterRunSettlementCheckpointStore.CreateDefault(checkpointAuthority),
            checkpointAuthority,
            owner);
    }

    internal static async Task<Page> CreateEntryDestinationAsync(
        RunnerSessionCoordinator coordinator,
        Sr5AfterRunSettlementEditorState editor,
        CancellationToken cancellationToken = default,
        Func<Sr5AfterRunSettlementWizardDependencies>? createDependencies = null,
        bool requestGovernedProposal = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Catalog preparation awaited work. Bind the destination to that same
        // saved runner, not whichever runner happens to be selected afterward.
        RequireCurrentEntry();
        Sr5AfterRunSettlementWizardDependencies dependencies =
            createDependencies is null ? CreateDependencies(coordinator, editor) : createDependencies();
        bool ownsRecovery = dependencies.Store.TryReadOwnedRecovery(
            out var owningCheckpoint,
            out string recoveryBlocker);
        Sr5AfterRunSettlementCheckpoint? recorded = ownsRecovery
            && owningCheckpoint.Phase == Sr5CareerCheckpointPhase.Applied ? owningCheckpoint : null;
        if (!ownsRecovery && dependencies.Store.TryReadOwnedRecordedReceipt(
                out var historical, out _)) recorded = historical;
        bool ownsDiscardableReview = dependencies.Store.TryReadOwnedDiscardableReview(out _, out _);
        bool canObserveLocalRecovery = recorded is not null
            || ownsDiscardableReview
            || ownsRecovery && owningCheckpoint.Phase == Sr5CareerCheckpointPhase.Reviewed
            || !ownsRecovery && string.IsNullOrWhiteSpace(recoveryBlocker);
        if (canObserveLocalRecovery && coordinator.SupportsAfterRunRewardEntry)
        {
            // Recovery takes priority even when a catalog has appeared since
            // the local reward was confirmed. An old settled receipt or a
            // not-yet-applying review must not hide an active local reward.
            var reward = await coordinator.PrepareAfterRunRewardEntryAsync(
                allowNewReward: !ownsRecovery && recorded is null && !ownsDiscardableReview
                    && editor.Status == Sr5AfterRunCatalogStatus.Missing && !requestGovernedProposal,
                cancellationToken,
                owner: dependencies.Owner,
                allowRecordedReceiptFallback: recorded is not null);
            cancellationToken.ThrowIfCancellationRequested();
            RequireCurrentEntry();
            if (reward is not null)
                return new Sr5AfterRunRewardWizardPage(coordinator, reward);
        }

        if (recorded is not null
            && dependencies.Store.TryReadOwnedRecordedReceipt(out var currentReceipt, out _)
            && Sr5AfterRunSettlementCheckpointCas.From(recorded).Matches(currentReceipt))
        {
            return new Sr5AfterRunSettlementReceiptPage(coordinator, currentReceipt,
                currentReceipt.Receipt!, dependencies.Store);
        }

        // Advanced, explicit intake is separate from ordinary local rewards.
        // Neither this preference nor missing catalog data can bypass retained
        // recovery, a discard-only review, or an unreadable ownership journal.
        if (requestGovernedProposal && !ownsRecovery && recorded is null
            && !ownsDiscardableReview && string.IsNullOrWhiteSpace(recoveryBlocker)
            && editor.Status == Sr5AfterRunCatalogStatus.Missing
            && coordinator.SupportsManualAfterRunProposalEntry)
            return new Sr5AfterRunManualProposalPage(coordinator,
                editor.WorkspaceId, editor.WorkspaceRevision);

        return new Sr5AfterRunSettlementWizardPage(
            coordinator,
            editor,
            dependencies);

        void RequireCurrentEntry()
        {
            var current = coordinator.State;
            if (!editor.IsExact() || current.WorkspaceId != editor.WorkspaceId
                || current.ContentRevision != editor.WorkspaceRevision
                || current.SavedRevision != editor.WorkspaceRevision
                || current.IsDirty || current.IsBusy || !string.IsNullOrWhiteSpace(current.Error))
                throw new InvalidOperationException(
                    Text("The SR5 After Run route requires the exact current clean saved runner revision."));
        }
    }

    protected override void Refresh() => RefreshEnabledState();

    protected override void OnAppearing()
    {
        Interlocked.Increment(ref _discardAppearanceGeneration);
        _discardPageDeparted = false;
        _savedReceipt.Appear();
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        _discardPageDeparted = true;
        _savedReceipt.Disappear();
        Interlocked.Increment(ref _discardAppearanceGeneration);
        base.OnDisappearing();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LoadCheckpoint();
        await _injuries.LoadAsync(cancellationToken);
        RefreshEnabledState();
    }

    private void SelectProposal()
    {
        if (!_origin.CanReview(Coordinator, _checkpointAuthority.CurrentOwnerId, _editor)) return;
        _selected = _proposals.SelectedIndex >= 0
            && _proposals.SelectedIndex < _editor.Candidates.Count
                ? _editor.Candidates[_proposals.SelectedIndex]
                : null;
        RefreshEnabledState();
    }

    internal static void ShowRestartRequired(Label label)
    {
        label.Text = Text("The last save could not be verified. Restart Chummer and reopen After Run to check the original settlement.");
        label.IsVisible = true;
        NativeTheme.BindColor(label, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
    }

    private void LoadCheckpoint()
    {
        if (_store.TryReadOwnedRecovery(
                out Sr5AfterRunSettlementCheckpoint checkpoint,
                out string blocker))
        {
            _checkpoint = checkpoint;
            _recovery.Text = checkpoint.Phase switch
            {
                Sr5CareerCheckpointPhase.Reviewed =>
                    Text("A reviewed settlement is durable and can be resumed or abandoned."),
                Sr5CareerCheckpointPhase.Applying =>
                    Text("An interrupted settlement owns the runner. Resolve the exact command before any other Career mutation."),
                Sr5CareerCheckpointPhase.Applied =>
                    Text("A verified Core receipt is durable and ready to inspect."),
                _ => Text("The durable After Run checkpoint is unavailable.")
            };
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, checkpoint.Phase == Sr5CareerCheckpointPhase.Applying
                ? NativeTheme.Danger
                : NativeTheme.Muted);
        }
        else if (_store.TryReadOwnedDiscardableReview(out var discardedReview, out _))
        {
            _checkpoint = discardedReview;
            _recovery.Text = Text(
                "This saved review no longer matches the current catalog or runner. You can discard it, but cannot resume or apply it.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        }
        else
        {
            _checkpoint = null;
            _recovery.Text = blocker;
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, string.IsNullOrWhiteSpace(blocker)
                ? NativeTheme.Muted
                : NativeTheme.Danger);
        }
    }

    private bool CanOpenNaturalRecovery() => !_resolving && !_discardPageDeparted && _recoveryEntry is { } entry
        && _checkpoint?.Phase is not (Sr5CareerCheckpointPhase.Applying or Sr5CareerCheckpointPhase.Applied)
        && Coordinator.IsNaturalRecoveryEntryCurrent(entry);

    private void RefreshEnabledState()
    {
        _injuries.Refresh();
        _savedReceipt.Refresh();
        _naturalRecovery.IsEnabled = CanOpenNaturalRecovery();
        if (Sr5DurablePreferences.RequiresRestart)
        {
            _proposals.IsEnabled = _continue.IsEnabled = _resume.IsEnabled = false;
            _abandon.IsEnabled = _resolve.IsEnabled = false;
            ShowRestartRequired(_recovery);
            return;
        }
        bool exact = _origin.CanReview(Coordinator, _checkpointAuthority.CurrentOwnerId, _editor);
        _details.Text = !_origin.IsSameSelection(Coordinator, _checkpointAuthority.CurrentOwnerId)
            ? Text("The selected runner changed. Reopen After Run for the current saved runner.")
            : _selected is null
            ? Text("No exact completed-run proposal is available.")
            : Format(
                "{0} · completed {1}\nProposal {2}\nRun {3}\nStatus: {4}",
                _selected.RewardContext.RunTitle,
                _selected.RewardContext.CompletedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
                _selected.Quote.Identity.ProposalId.ToString("D"),
                _selected.Quote.Identity.RunId.ToString("D"),
                _selected.Quote.CanSettle
                    ? Text("all Core prerequisites satisfied")
                    : Sr5AfterRunSettlementDraft.BlockerText(_selected.Quote.Blocker));
        _proposals.IsEnabled = !_resolving && exact && _checkpoint is null;
        _continue.IsEnabled = !_resolving && exact
            && _editor.Status == Sr5AfterRunCatalogStatus.Available
            && _selected is not null
            && _checkpoint is null;
        bool reviewed = _checkpoint?.Phase == Sr5CareerCheckpointPhase.Reviewed
            && _checkpointAuthority.OwnsReviewed(_checkpoint);
        _resume.IsVisible = reviewed;
        _resume.IsEnabled = reviewed && !_resolving && exact;
        bool discardable = _checkpoint is not null
            && _store.IsDiscardableReviewForCurrentRunner(_checkpoint);
        _abandon.IsVisible = discardable;
        _abandon.IsEnabled = discardable && !_resolving && !Coordinator.State.IsBusy
            && _origin.IsSameSelection(Coordinator, _checkpointAuthority.CurrentOwnerId);
        bool interrupted = _checkpoint?.Phase is Sr5CareerCheckpointPhase.Applying
            or Sr5CareerCheckpointPhase.Applied;
        _resolve.IsVisible = interrupted || _resolving;
        _resolve.IsEnabled = interrupted && !_resolving
            && _checkpoint is not null
            && CanPresentResolution(CaptureAppearanceGeneration(), _checkpoint);
    }

    private bool CanOpenReview()
        => !Sr5DurablePreferences.RequiresRestart && !_resolving && !_discardPageDeparted
            && IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && _origin.CanReview(Coordinator, _checkpointAuthority.CurrentOwnerId, _editor);

    private Task OpenRewardsAsync()
        => !CanOpenReview() || _checkpoint is not null || _selected is null
            || _editor.Status != Sr5AfterRunCatalogStatus.Available
            || !_selected.IsExact(_editor.WorkspaceId, _editor.WorkspaceRevision)
            ? Task.CompletedTask
            : Navigation.PushAsync(new Sr5AfterRunSettlementStagePage(
                Coordinator,
                _editor,
                _selected,
                Sr5AfterRunSettlementStage.Rewards,
                new(false, false, false, false, false, false),
                _authority,
                _store,
                _checkpointAuthority,
                _origin));

    private Task ResumeAsync()
        => CanOpenReview() && _checkpoint is { Phase: Sr5CareerCheckpointPhase.Reviewed }
            && _checkpointAuthority.OwnsReviewed(_checkpoint)
            && _checkpoint.TryResume(_editor, out Sr5AfterRunSettlementDraft draft, out _)
                ? Navigation.PushAsync(new Sr5AfterRunSettlementReviewPage(
                    Coordinator,
                    _editor,
                    draft,
                    _checkpoint,
                    _authority,
                    _store,
                    _checkpointAuthority,
                    _origin))
                : Task.CompletedTask;

    private bool CanPresentResolution(long appearance, Sr5AfterRunSettlementCheckpoint checkpoint)
        => IsCurrentAppearanceGeneration(appearance)
            && !Coordinator.State.IsBusy
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && _origin.IsSameSelection(Coordinator, _checkpointAuthority.CurrentOwnerId)
            && (checkpoint.Phase == Sr5CareerCheckpointPhase.Applied
                ? _checkpointAuthority.OwnsRecordedReceipt(checkpoint)
                : _checkpointAuthority.OwnsRecoveryLookup(checkpoint));

    private async Task ResolveAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        Sr5AfterRunSettlementCheckpoint? original = _checkpoint;
        if (Sr5DurablePreferences.RequiresRestart || _resolving || original is null
            || original.Phase is not (Sr5CareerCheckpointPhase.Applying or Sr5CareerCheckpointPhase.Applied)
            || !CanPresentResolution(appearance, original)) return;

        if (original.Phase == Sr5CareerCheckpointPhase.Applied)
        {
            if (original.Receipt is { } persisted && _store.IsRecordedReceiptForCurrentRunner(original))
                await Navigation.PushAsync(new Sr5AfterRunSettlementReceiptPage(
                    Coordinator, original, persisted, _store));
            return;
        }

        // Keep the original command and CAS across the read, even if an
        // appearance refresh observes another checkpoint while it is pending.
        var expected = Sr5AfterRunSettlementCheckpointCas.From(original);
        _resolving = true;
        _resolve.Text = Text("Checking whether settlement was saved…");
        _checking.IsVisible = _checking.IsRunning = true;
        RefreshEnabledState();
        try
        {
            await Task.Yield();
            if (!CanPresentResolution(appearance, original)) return;
            Sr5AfterRunSettlementRecoveryResolution resolution = await _authority.ResolveAsync(original, _store);
            if (!CanPresentResolution(appearance, original)) return;
            if (resolution.Status == Sr5AfterRunSettlementRecoveryStatus.OutcomeUnknown)
            {
                _recovery.Text = resolution.Message;
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            if (!_store.TryRecordAuthoritativeResolution(expected, resolution,
                    out Sr5AfterRunSettlementCheckpoint stored, out string blocker))
            {
                _recovery.Text = blocker;
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            _checkpoint = stored;
            if (stored.Phase == Sr5CareerCheckpointPhase.Applied && stored.Receipt is { } receipt
                && CanPresentResolution(appearance, stored))
            {
                await Navigation.PushAsync(new Sr5AfterRunSettlementReceiptPage(
                    Coordinator, stored, receipt, _store));
                return;
            }
            _recovery.Text = resolution.Message;
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        }
        finally
        {
            _resolving = false;
            _resolve.Text = Text("Check whether settlement was saved");
            _checking.IsVisible = _checking.IsRunning = false;
            RefreshEnabledState();
        }
    }

    internal Task AbandonReviewedAsync() => RunAsync(AbandonAsync);

    private async Task AbandonAsync()
    {
        if (Sr5DurablePreferences.RequiresRestart || _discardPageDeparted || _checkpoint is null
            || !_origin.IsSameSelection(Coordinator, _checkpointAuthority.CurrentOwnerId)
            || !_store.IsDiscardableReviewForCurrentRunner(_checkpoint))
        {
            return;
        }
        // The dialog confirms this exact checkpoint, not whichever review an
        // appearance refresh might load while the user is deciding.
        var expected = Sr5AfterRunSettlementCheckpointCas.From(_checkpoint);
        long appearance = Volatile.Read(ref _discardAppearanceGeneration);
        // The existing session selection generation also fences A -> B -> A
        // and disposal. An old dialog must not borrow a later page/selection.
        var runner = Coordinator.CaptureAfterRunRewardBinding(expected.OwnerId);
        if (!runner.IsCleanSavedSr5()) return;
        bool confirmed = await _confirmAbandon(
            Text("Abandon reviewed settlement?"),
            Format(
                "Discard the saved review for {0} (runner revision {1})? This removes only the local review, not runner data or proposal approvals.",
                _checkpoint.Draft.Candidate.RewardContext.RunTitle,
                _checkpoint.Draft.ExpectedWorkspaceRevision),
            Text("Abandon"),
            Text("Keep"));
        if (Sr5DurablePreferences.RequiresRestart || appearance != Volatile.Read(ref _discardAppearanceGeneration)
            || runner != Coordinator.CaptureAfterRunRewardBinding(expected.OwnerId)
            || !_origin.IsSameSelection(Coordinator, _checkpointAuthority.CurrentOwnerId))
            return;
        if (!confirmed)
        {
            RefreshEnabledState();
            return;
        }
        if (_store.TryDeleteReviewed(
                expected,
                out string blocker))
        {
            _checkpoint = null;
            _recovery.Text = Text("Reviewed settlement abandoned; no runner mutation occurred.");
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        }
        else
        {
            // Another page may have replaced or started applying this review
            // while confirmation was open. Re-observe before enabling actions.
            LoadCheckpoint();
            _recovery.Text = blocker;
            NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
        }
        RefreshEnabledState();
    }

    private static string CandidateLabel(Sr5AfterRunSettlementCandidate candidate)
        => Format(
            "{0} · {1}",
            candidate.RewardContext.RunTitle,
            candidate.RewardContext.CompletedAt.ToLocalTime().ToString("d", CultureInfo.CurrentCulture));

    internal static VerticalStackLayout Body()
        => new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
}

internal enum Sr5AfterRunSettlementStage
{
    Rewards,
    Consequences,
    Contacts,
    GameMasterReview,
    OwnerReview
}

/// <summary>Steps 2–6: separate phone-deep review pages.</summary>
internal sealed class Sr5AfterRunSettlementStagePage : NativePageBase
{
    private readonly Sr5AfterRunSettlementEditorState _editor;
    private readonly Sr5AfterRunSettlementCandidate _candidate;
    private readonly Sr5AfterRunSettlementStage _stage;
    private readonly Label _runnerChanged;
    private readonly ActivityIndicator _savingReview;
    private readonly Sr5SettlementReviewOrigin _origin;
    private readonly Sr5AfterRunReviewAcknowledgements _acknowledgements;
    private readonly Sr5AfterRunSettlementCoordinator _authority;
    private readonly Sr5AfterRunSettlementCheckpointStore _store;
    private readonly ISr5AfterRunSettlementCheckpointAuthority _checkpointAuthority;
    private readonly Button _continue;

    internal Sr5AfterRunSettlementStagePage(
        RunnerSessionCoordinator coordinator,
        Sr5AfterRunSettlementEditorState editor,
        Sr5AfterRunSettlementCandidate candidate,
        Sr5AfterRunSettlementStage stage,
        Sr5AfterRunReviewAcknowledgements acknowledgements,
        Sr5AfterRunSettlementCoordinator authority,
        Sr5AfterRunSettlementCheckpointStore store,
        ISr5AfterRunSettlementCheckpointAuthority checkpointAuthority,
        Sr5SettlementReviewOrigin origin)
        : base(coordinator)
    {
        _editor = editor;
        _candidate = candidate;
        _stage = stage;
        _origin = origin;
        _acknowledgements = acknowledgements;
        _authority = authority;
        _store = store;
        _checkpointAuthority = checkpointAuthority;
        Title = StageTitle(stage);
        AutomationId = StageRoute(stage);
        VerticalStackLayout body = Sr5AfterRunSettlementWizardPage.Body();
        body.Add(NativeTheme.Eyebrow(Format("SR5 Career · After Run · {0} of 7", StageNumber(stage))));
        body.Add(NativeTheme.Title(StageTitle(stage)));
        AddStageContent(body);
        _runnerChanged = NativeTheme.Body(
            Text("The selected runner changed. Reopen After Run for the current saved runner."), NativeTheme.Danger);
        _runnerChanged.AutomationId = "sr5-after-run-stage-runner-changed";
        body.Add(_runnerChanged);
        _savingReview = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "sr5-after-run-saving-review",
            Color = NativeTheme.Success,
            IsVisible = false
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        body.Add(_savingReview);
        _continue = NativeTheme.PrimaryButton(ContinueLabel(stage));
        _continue.AutomationId = $"sr5-after-run-acknowledge-{StageToken(stage)}";
        _continue.Clicked += async (_, _) => await RunAsync(ContinueAsync);
        body.Add(_continue);
        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();

    private void AddStageContent(VerticalStackLayout body)
    {
        CharacterAfterRunSettlementQuote quote = _candidate.Quote;
        switch (_stage)
        {
            case Sr5AfterRunSettlementStage.Rewards:
                body.Add(NativeTheme.Body(
                    Text("These rewards come from the reviewed run context. This settlement only applies Heat, reputation, contacts and their Karma cost; it does not duplicate the reward ledger."),
                    NativeTheme.Muted));
                body.Add(NativeTheme.Card(new VerticalStackLayout
                {
                    Spacing = 7,
                    Children =
                    {
                        NativeTheme.Metric(Text("Run"), _candidate.RewardContext.RunTitle),
                        NativeTheme.Metric(Text("Karma award"), _candidate.RewardContext.KarmaAward.ToString(CultureInfo.InvariantCulture)),
                        NativeTheme.Metric(Text("Nuyen award"), _candidate.RewardContext.NuyenAward.ToString("N0", CultureInfo.CurrentCulture)),
                        NativeTheme.Metric(Text("Reward receipt"), Short(_candidate.RewardContext.RewardReceiptDigest))
                    }
                }));
                break;
            case Sr5AfterRunSettlementStage.Consequences:
                body.Add(NativeTheme.Body(
                    Text("Review every Core-calculated before → delta → after value. None is editable on this page."),
                    NativeTheme.Muted));
                body.Add(NativeTheme.Card(new VerticalStackLayout
                {
                    Spacing = 7,
                    Children =
                    {
                        Delta(Text("Heat"), quote.HeatBefore, quote.HeatDelta, quote.HeatAfter),
                        Delta(Text("Street Cred adjustment"), quote.StreetCredBefore, quote.StreetCredDelta, quote.StreetCredAfter),
                        Delta(Text("Notoriety adjustment"), quote.NotorietyBefore, quote.NotorietyDelta, quote.NotorietyAfter),
                        NativeTheme.Metric(Text("Public Awareness adjustment"), $"{quote.PublicAwarenessBefore} → {quote.PublicAwarenessAfter}"),
                        NativeTheme.Metric(Text("GM policy"), Short(quote.GmPolicyDigest))
                    }
                }));
                break;
            case Sr5AfterRunSettlementStage.Contacts:
                body.Add(NativeTheme.Body(
                    Text("Contacts retain stable IDs, origin kind, Connection, Loyalty and exact Karma cost."),
                    NativeTheme.Muted));
                if (quote.Contacts.Count == 0)
                {
                    body.Add(NativeTheme.Card(NativeTheme.Body(Text("No contacts are proposed."), NativeTheme.Muted)));
                }
                foreach (CharacterAfterRunContactSettlement contact in quote.Contacts)
                {
                    body.Add(NativeTheme.Card(new VerticalStackLayout
                    {
                        Spacing = 5,
                        Children =
                        {
                            NativeTheme.Title(contact.Name, 19),
                            NativeTheme.Body($"{contact.Role} · {contact.Location}", NativeTheme.Muted),
                            NativeTheme.Metric(Text("Connection / Loyalty"), $"{contact.Connection} / {contact.Loyalty}"),
                            NativeTheme.Metric(Text("Origin"), contact.Kind.ToString()),
                            NativeTheme.Metric(Text("Karma cost"), contact.KarmaCost.ToString(CultureInfo.InvariantCulture))
                        }
                    }));
                }
                body.Add(NativeTheme.Metric(Text("Total contact Karma"), quote.ContactKarmaCost.ToString(CultureInfo.InvariantCulture)));
                body.Add(NativeTheme.Metric(Text("Karma"), $"{quote.KarmaBefore} → {quote.KarmaAfter}"));
                break;
            case Sr5AfterRunSettlementStage.GameMasterReview:
                AddReview(body, CharacterAfterRunSettlementPrerequisite.GmApproved, quote.GmReviewDigest, Text("GM"));
                break;
            case Sr5AfterRunSettlementStage.OwnerReview:
                AddReview(body, CharacterAfterRunSettlementPrerequisite.OwnerApproved, quote.OwnerReviewDigest, Text("character owner"));
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    private void AddReview(
        VerticalStackLayout body,
        CharacterAfterRunSettlementPrerequisite prerequisite,
        string digest,
        string actor)
    {
        bool approved = Approved(prerequisite);
        Label statement = NativeTheme.Body(
            approved
                ? Format("The exact {0} approval is present and digest-bound. Continue only after reviewing that approval.", actor)
                : Format("The exact {0} approval is missing or rejected. Android cannot create or infer it.", actor),
            approved ? NativeTheme.Text : NativeTheme.Danger);
        statement.AutomationId = $"sr5-after-run-{StageToken(_stage)}-authority";
        body.Add(NativeTheme.Card(statement));
        body.Add(NativeTheme.Metric(Text("Review digest"), Short(digest)));
        body.Add(NativeTheme.Metric(Text("Proposal logical digest"), Short(_candidate.Quote.LogicalDigest)));
    }

    private void RefreshEnabledState()
    {
        if (Sr5DurablePreferences.RequiresRestart)
        {
            _continue.IsEnabled = false;
            Sr5AfterRunSettlementWizardPage.ShowRestartRequired(_runnerChanged);
            return;
        }
        _runnerChanged.IsVisible = !_origin.IsSameSelection(Coordinator, _checkpointAuthority.CurrentOwnerId);
        _continue.IsEnabled = !_savingReview.IsRunning && CanContinue();
    }

    private bool CanContinue()
    {
        if (Sr5DurablePreferences.RequiresRestart
            || !_origin.CanReview(Coordinator, _checkpointAuthority.CurrentOwnerId, _editor)
            || !_candidate.IsExact(_editor.WorkspaceId, _editor.WorkspaceRevision))
            return false;
        return _stage switch
        {
            Sr5AfterRunSettlementStage.GameMasterReview =>
                Approved(CharacterAfterRunSettlementPrerequisite.GmApproved),
            Sr5AfterRunSettlementStage.OwnerReview =>
                Approved(CharacterAfterRunSettlementPrerequisite.OwnerApproved),
            _ => true
        };
    }

    private async Task ContinueAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        bool Active() => IsCurrentAppearanceGeneration(appearance)
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
        if (!Active() || !CanContinue()) return;

        Sr5AfterRunReviewAcknowledgements next = _stage switch
        {
            Sr5AfterRunSettlementStage.Rewards => _acknowledgements with
            {
                RunContextReviewed = true,
                RewardsReviewed = true
            },
            Sr5AfterRunSettlementStage.Consequences => _acknowledgements with
            {
                ConsequencesReviewed = true
            },
            Sr5AfterRunSettlementStage.Contacts => _acknowledgements with
            {
                ContactsReviewed = true
            },
            Sr5AfterRunSettlementStage.GameMasterReview => _acknowledgements with
            {
                GmApprovalReviewed = true
            },
            Sr5AfterRunSettlementStage.OwnerReview => _acknowledgements with
            {
                OwnerApprovalReviewed = true
            },
            _ => throw new ArgumentOutOfRangeException()
        };
        if (_stage != Sr5AfterRunSettlementStage.OwnerReview)
        {
            await Navigation.PushAsync(new Sr5AfterRunSettlementStagePage(
                Coordinator,
                _editor,
                _candidate,
                (Sr5AfterRunSettlementStage)((int)_stage + 1),
                next,
                _authority,
                _store,
                _checkpointAuthority,
                _origin));
            return;
        }

        if (!Sr5AfterRunSettlementDraft.TryCreate(
                _editor,
                _candidate,
                _origin.Runner.OwnerId,
                Guid.NewGuid(),
                next,
                out Sr5AfterRunSettlementDraft draft,
                out string blocker))
        {
            await DisplayAlertAsync(Text("Settlement blocked"), blocker, Text("OK"));
            return;
        }
        Sr5AfterRunSettlementCheckpoint reviewed =
            Sr5AfterRunSettlementCheckpoint.FromDraft(draft);
        // Only check immutable runner state and the page lifetime on the store thread.
        bool StillCurrent() => IsCurrentAppearanceGeneration(appearance)
            && _origin.CanReview(Coordinator, _checkpointAuthority.CurrentOwnerId, _editor);
        _continue.IsEnabled = false;
        _savingReview.IsVisible = _savingReview.IsRunning = true;
        (bool Created, Sr5AfterRunSettlementCheckpoint Stored, string Blocker) save;
        try
        {
            save = await Task.Run(() =>
            {
                bool created = _store.TryCreateForReview(reviewed, StillCurrent, out var stored, out var failure);
                return (created, stored, failure);
            });
        }
        finally
        {
            _savingReview.IsVisible = _savingReview.IsRunning = false;
            RefreshEnabledState();
        }
        if (!Active() || !CanContinue()) return;
        if (!save.Created)
        {
            await DisplayAlertAsync(Text("Review checkpoint blocked"), save.Blocker, Text("OK"));
            return;
        }
        await Navigation.PushAsync(new Sr5AfterRunSettlementReviewPage(
            Coordinator,
            _editor,
            draft,
            save.Stored,
            _authority,
            _store,
            _checkpointAuthority,
            _origin));
    }

    private bool Approved(CharacterAfterRunSettlementPrerequisite prerequisite)
        => _candidate.Quote.Prerequisites.Count(candidate =>
                candidate.Prerequisite == prerequisite && candidate.Satisfied) == 1;

    private static Grid Delta(string name, int before, int delta, int after)
        => NativeTheme.Metric(
            name,
            $"{before.ToString(CultureInfo.InvariantCulture)} → {delta:+#;-#;0} → {after.ToString(CultureInfo.InvariantCulture)}");

    private static int StageNumber(Sr5AfterRunSettlementStage stage) => (int)stage + 2;

    private static string StageTitle(Sr5AfterRunSettlementStage stage)
        => stage switch
        {
            Sr5AfterRunSettlementStage.Rewards => Text("Review rewards"),
            Sr5AfterRunSettlementStage.Consequences => Text("Review Heat and reputation"),
            Sr5AfterRunSettlementStage.Contacts => Text("Review contact proposals"),
            Sr5AfterRunSettlementStage.GameMasterReview => Text("Review GM approval"),
            Sr5AfterRunSettlementStage.OwnerReview => Text("Review owner approval"),
            _ => throw new ArgumentOutOfRangeException(nameof(stage))
        };

    private static string ContinueLabel(Sr5AfterRunSettlementStage stage)
        => stage == Sr5AfterRunSettlementStage.OwnerReview
            ? Text("Create exact settlement review")
            : Format("Reviewed · continue to {0}", StageTitle((Sr5AfterRunSettlementStage)((int)stage + 1)));

    private static string StageToken(Sr5AfterRunSettlementStage stage)
        => stage switch
        {
            Sr5AfterRunSettlementStage.Rewards => "rewards",
            Sr5AfterRunSettlementStage.Consequences => "consequences",
            Sr5AfterRunSettlementStage.Contacts => "contacts",
            Sr5AfterRunSettlementStage.GameMasterReview => "gm-review",
            Sr5AfterRunSettlementStage.OwnerReview => "owner-review",
            _ => throw new ArgumentOutOfRangeException(nameof(stage))
        };

    private static string StageRoute(Sr5AfterRunSettlementStage stage)
        => stage switch
        {
            Sr5AfterRunSettlementStage.Rewards => Sr5CareerWizardRoutes.AfterRunRewards,
            Sr5AfterRunSettlementStage.Consequences => Sr5CareerWizardRoutes.AfterRunConsequences,
            Sr5AfterRunSettlementStage.Contacts => Sr5CareerWizardRoutes.AfterRunContacts,
            Sr5AfterRunSettlementStage.GameMasterReview => Sr5CareerWizardRoutes.AfterRunGmReview,
            Sr5AfterRunSettlementStage.OwnerReview => Sr5CareerWizardRoutes.AfterRunOwnerReview,
            _ => throw new ArgumentOutOfRangeException(nameof(stage))
        };

    private static string Short(string digest)
        => digest.Length <= 12 ? digest : digest[..12];
}

/// <summary>Step 7: explicit owner confirmation and atomic apply.</summary>
public sealed class Sr5AfterRunSettlementReviewPage : NativePageBase
{
    private readonly Sr5AfterRunSettlementEditorState _editor;
    private readonly Sr5AfterRunSettlementDraft _draft;
    private Sr5AfterRunSettlementCheckpoint _checkpoint;
    private readonly Sr5AfterRunSettlementCoordinator _authority;
    private readonly Sr5AfterRunSettlementCheckpointStore _store;
    private readonly ISr5AfterRunSettlementCheckpointAuthority _checkpointAuthority;
    private readonly Label _status;
    private readonly Button _apply;
    private readonly Button _resolve;
    private readonly ActivityIndicator _saving;
    private readonly Sr5SettlementReviewOrigin _origin;
    private bool _applying;
    private bool _resolving;

    internal Sr5AfterRunSettlementReviewPage(
        RunnerSessionCoordinator coordinator,
        Sr5AfterRunSettlementEditorState editor,
        Sr5AfterRunSettlementDraft draft,
        Sr5AfterRunSettlementCheckpoint checkpoint,
        Sr5AfterRunSettlementCoordinator authority,
        Sr5AfterRunSettlementCheckpointStore store,
        ISr5AfterRunSettlementCheckpointAuthority checkpointAuthority,
        Sr5SettlementReviewOrigin? origin = null)
        : base(coordinator)
    {
        _editor = editor;
        _draft = draft;
        _checkpoint = checkpoint;
        _authority = authority;
        _store = store;
        _checkpointAuthority = checkpointAuthority;
        _origin = origin ?? Sr5SettlementReviewOrigin.Capture(coordinator, checkpoint.Draft.OwnerId);
        Title = Text("Confirm settlement");
        AutomationId = Sr5CareerWizardRoutes.AfterRunReview;
        VerticalStackLayout body = Sr5AfterRunSettlementWizardPage.Body();
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · After Run · 7 of 7")));
        body.Add(NativeTheme.Title(Text("Review and confirm once")));
        body.Add(NativeTheme.Body(
            Text("This single atomic command applies only the Core plan below. The reward receipt stays external and is not replayed as manual Karma or Nuyen."),
            NativeTheme.Muted));
        CharacterAfterRunSettlementQuote quote = draft.Quote;
        body.Add(NativeTheme.Card(new VerticalStackLayout
        {
            Spacing = 7,
            Children =
            {
                NativeTheme.Metric(Text("Run"), draft.Candidate.RewardContext.RunTitle),
                NativeTheme.Metric(Text("Heat"), $"{quote.HeatBefore} → {quote.HeatAfter}"),
                NativeTheme.Metric(Text("Street Cred adjustment"), $"{quote.StreetCredBefore} → {quote.StreetCredAfter}"),
                NativeTheme.Metric(Text("Notoriety adjustment"), $"{quote.NotorietyBefore} → {quote.NotorietyAfter}"),
                NativeTheme.Metric(Text("Public Awareness adjustment"), $"{quote.PublicAwarenessBefore} → {quote.PublicAwarenessAfter}"),
                NativeTheme.Metric(Text("Contacts"), quote.Contacts.Count.ToString(CultureInfo.InvariantCulture)),
                NativeTheme.Metric(Text("Contact Karma"), quote.ContactKarmaCost.ToString(CultureInfo.InvariantCulture)),
                NativeTheme.Metric(Text("Karma"), $"{quote.KarmaBefore} → {quote.KarmaAfter}"),
                NativeTheme.Metric(Text("Binding"), Short(draft.Binding.BindingDigest)),
                NativeTheme.Metric(Text("Plan"), Short(draft.Plan.PlanDigest))
            }
        }));
        _status = NativeTheme.Body(
            Text("Check the changes above, then confirm to save this run."),
            NativeTheme.Muted);
        _status.AutomationId = "sr5-after-run-review-status";
        body.Add(_status);
        _apply = NativeTheme.PrimaryButton(Text("Confirm and settle once"));
        _apply.AutomationId = "sr5-after-run-confirm";
        _apply.Clicked += async (_, _) => await RunAsync(ApplyAsync);
        body.Add(_apply);
        _resolve = NativeTheme.SecondaryButton(Text("Check whether settlement was saved"));
        _resolve.AutomationId = "sr5-after-run-review-resolve";
        _resolve.Clicked += async (_, _) => await RunAsync(ResolveAsync);
        body.Add(_resolve);
        _saving = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "sr5-after-run-saving",
            Color = NativeTheme.Success,
            IsVisible = false
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        body.Add(_saving);
        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();

    private void RefreshEnabledState()
    {
        // The last in-memory checkpoint can still say Reviewed after a failed
        // Applying commit. It cannot authorize another confirmation or lookup.
        if (Sr5DurablePreferences.RequiresRestart)
        {
            _apply.IsEnabled = _resolve.IsEnabled = false;
            Sr5AfterRunSettlementWizardPage.ShowRestartRequired(_status);
            return;
        }
        _apply.IsEnabled = !_applying && !_resolving
            && !Coordinator.State.IsBusy
            && _checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed
            && _checkpointAuthority.OwnsReviewed(_checkpoint)
            && IsOriginalRunnerCurrent(_checkpoint)
            && _draft.Matches(
                Coordinator.State.WorkspaceId,
                Coordinator.State.ContentRevision)
            && Coordinator.State.SavedRevision == _draft.ExpectedWorkspaceRevision
            && !Coordinator.State.IsDirty;
        _resolve.IsVisible = _checkpoint.Phase is Sr5CareerCheckpointPhase.Applying
            or Sr5CareerCheckpointPhase.Applied;
        _resolve.IsEnabled = _resolve.IsVisible && !_applying && !_resolving
            && CanPresentResult(CaptureAppearanceGeneration(), _checkpoint);
    }

    private bool IsActiveReviewPage(long appearance)
        => IsCurrentAppearanceGeneration(appearance)
            && !Coordinator.State.IsBusy
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private bool CanPresentResult(long appearance, Sr5AfterRunSettlementCheckpoint checkpoint)
        => IsActiveReviewPage(appearance)
            && _origin.IsSameSelection(Coordinator, _checkpointAuthority.CurrentOwnerId)
            && (checkpoint.Phase == Sr5CareerCheckpointPhase.Applied
                ? _checkpointAuthority.OwnsRecordedReceipt(checkpoint)
                : _checkpointAuthority.OwnsRecoveryLookup(checkpoint));

    private bool IsOriginalRunnerCurrent(Sr5AfterRunSettlementCheckpoint checkpoint)
        => !Coordinator.State.IsBusy
            && _origin.IsSameSelection(Coordinator, _checkpointAuthority.CurrentOwnerId)
            && _checkpointAuthority.OwnsCurrentRunner(checkpoint);

    private async Task ResolveAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        Sr5AfterRunSettlementCheckpoint original = _checkpoint;
        if (Sr5DurablePreferences.RequiresRestart || _applying || _resolving
            || original.Phase is not (Sr5CareerCheckpointPhase.Applying or Sr5CareerCheckpointPhase.Applied)
            || !CanPresentResult(appearance, original)) return;

        if (original.Phase == Sr5CareerCheckpointPhase.Applied)
        {
            if (original.Receipt is { } persisted && _store.IsRecordedReceiptForCurrentRunner(original))
                await Navigation.PushAsync(new Sr5AfterRunSettlementReceiptPage(
                    Coordinator, original, persisted, _store));
            return;
        }

        // Observe the captured command only. Neither an unavailable lookup nor
        // departure releases Applying custody or permits another settlement.
        Sr5AfterRunSettlementCheckpointCas expected = Sr5AfterRunSettlementCheckpointCas.From(original);
        string previousStatus = _status.Text;
        _resolving = true;
        _status.Text = Text("Checking whether settlement was saved…");
        _saving.IsVisible = _saving.IsRunning = true;
        RefreshEnabledState();
        try
        {
            await Task.Yield();
            if (!CanPresentResult(appearance, original)) return;
            Sr5AfterRunSettlementRecoveryResolution resolution = await _authority.ResolveAsync(original, _store);
            if (!CanPresentResult(appearance, original)) return;
            if (resolution.Status == Sr5AfterRunSettlementRecoveryStatus.OutcomeUnknown)
            {
                _status.Text = resolution.Message;
                NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            if (!_store.TryRecordAuthoritativeResolution(expected, resolution,
                    out Sr5AfterRunSettlementCheckpoint stored, out string blocker))
            {
                _status.Text = blocker;
                NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            _checkpoint = stored;
            _status.Text = resolution.Message;
            NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
            if (stored.Phase == Sr5CareerCheckpointPhase.Applied && stored.Receipt is { } receipt
                && CanPresentResult(appearance, stored))
                await Navigation.PushAsync(new Sr5AfterRunSettlementReceiptPage(Coordinator, stored, receipt, _store));
        }
        finally
        {
            _resolving = false;
            if (_status.Text == Text("Checking whether settlement was saved…")) _status.Text = previousStatus;
            _saving.IsVisible = _saving.IsRunning = false;
            RefreshEnabledState();
        }
    }

    private async Task ApplyAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        // A queued click must still belong to the visible, active review before
        // it can take durable Applying custody. Admitted work keeps its lifetime.
        if (Sr5DurablePreferences.RequiresRestart || _applying || _resolving || !_apply.IsVisible || !_apply.IsEnabled
            || !IsActiveReviewPage(appearance)) return;
        var expected = Sr5AfterRunSettlementCheckpointCas.From(_checkpoint);
        _applying = true;
        RefreshEnabledState();
        _apply.Text = Text("Saving run settlement…");
        _saving.IsVisible = true;
        _saving.IsRunning = true;
        Sr5AfterRunSettlementCheckpoint applying;
        Sr5AfterRunSettlementApplyResult result;
        string blocker = string.Empty;
        try
        {
            // Commit is a synchronous disk fence. Keep it off the UI thread so
            // the saving indication can render even when storage is blocked.
            // Do not cancel an in-progress fence or turn departure into a retry.
            var transition = await Task.Run(() =>
            {
                // A -> B -> A can restore the revision without restoring the
                // captured selection. Reject it before taking Applying custody.
                if (!IsOriginalRunnerCurrent(_checkpoint))
                    return (Began: false, Saved: _checkpoint,
                        Pending: (Sr5AfterRunSettlementCheckpointStore.PendingApply?)null,
                        Blocker: Text("The selected runner changed. Reopen After Run for the current saved runner."));
                if (Coordinator.ReadAfterRunConditionTransferBlocker(
                        Coordinator.State.DisplayOwnerContext, _draft.WorkspaceId) is { } transferBlocker)
                    return (Began: false, Saved: _checkpoint,
                        Pending: (Sr5AfterRunSettlementCheckpointStore.PendingApply?)null,
                        Blocker: transferBlocker);
                bool began = _store.TryBeginApplyForDispatch(expected, out var saved, out var pending, out var failure);
                return (Began: began, Saved: saved, Pending: pending, Blocker: failure);
            });
            using var pendingApply = transition.Pending;
            if (!transition.Began)
            {
                _status.Text = transition.Blocker;
                NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            applying = transition.Saved;
            _checkpoint = applying;
            // The player already confirmed. Leaving this page can suppress the
            // receipt, but must not strand the saved operation before dispatch.
            // A clean successor can recover a receipt, but original dispatch
            // still requires the exact reviewed save. Withdraw before taking
            // the execution lease consumes the pending release capability.
            if (!IsOriginalRunnerCurrent(applying)
                || Coordinator.State.ContentRevision != _draft.ExpectedWorkspaceRevision
                || Coordinator.State.SavedRevision != _draft.ExpectedWorkspaceRevision
                || Coordinator.State.IsDirty)
            {
                if (pendingApply is not null)
                {
                    var withdrawal = await Task.Run(() =>
                    {
                        bool released = _store.TryReleaseBeforeDispatch(pendingApply, out var reviewed, out var failure);
                        return (Released: released, Reviewed: reviewed, Blocker: failure);
                    });
                    if (withdrawal.Released) _checkpoint = withdrawal.Reviewed;
                    else blocker = withdrawal.Blocker;
                }
                _status.Text = string.IsNullOrWhiteSpace(blocker)
                    ? Text("The selected runner changed. Reopen After Run for the current saved runner.")
                    : blocker;
                NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            result = await _authority.ApplyAsync(_draft, applying, _store);
        }
        finally
        {
            _applying = false;
            _saving.IsRunning = false;
            _saving.IsVisible = false;
            _apply.Text = Text("Confirm and settle once");
            RefreshEnabledState();
        }
        if (Coordinator.State.IsBusy) return;
        if (result.Status == Sr5AfterRunSettlementApplyStatus.OutcomeUnknown
            || !_store.TryRecordAuthoritativeResolution(
                Sr5AfterRunSettlementCheckpointCas.From(applying),
                result.Resolution,
                out Sr5AfterRunSettlementCheckpoint stored,
                out blocker))
        {
            _status.Text = result.Status == Sr5AfterRunSettlementApplyStatus.OutcomeUnknown
                ? result.Message
                : blocker;
            NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            if (Sr5DurablePreferences.RequiresRestart) RefreshEnabledState();
            return;
        }
        _checkpoint = stored;
        if (stored.Phase == Sr5CareerCheckpointPhase.Applied
            && stored.Receipt is { } receipt
            && CanPresentResult(appearance, stored))
        {
            await Navigation.PushAsync(new Sr5AfterRunSettlementReceiptPage(
                Coordinator,
                stored,
                receipt,
                _store));
            return;
        }
        _status.Text = result.Message;
        NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
        RefreshEnabledState();
    }

    private static string Short(string digest)
        => digest.Length <= 12 ? digest : digest[..12];
}

/// <summary>Durable, digest-bound Core receipt; acknowledgment removes only the journal.</summary>
public sealed class Sr5AfterRunSettlementReceiptPage : NativePageBase
{
    private readonly Sr5AfterRunSettlementCheckpoint _checkpoint;
    private readonly Sr5AfterRunSettlementCheckpointStore _store;
    private readonly Button _acknowledge;
    private readonly Label _status;
    private readonly Label _revision;
    private readonly Label _savedSync;
    private readonly Chummer.Application.Owners.OwnerContextStamp? _savedOwner;
    private readonly Sr5AfterRunRewardRunnerBinding _selection;
    private readonly Border _summary;
    private bool _acknowledged;
    private readonly Sr5AfterRunInjuriesView _injuries;
    private readonly Sr5AfterRunExpenseView _expense;
    private CancellationTokenSource? _lifetime;

    internal Sr5AfterRunSettlementReceiptPage(
        RunnerSessionCoordinator coordinator,
        Sr5AfterRunSettlementCheckpoint checkpoint,
        CharacterAfterRunSettlementReceipt receipt,
        Sr5AfterRunSettlementCheckpointStore store)
        : base(coordinator)
    {
        if (checkpoint.Phase != Sr5CareerCheckpointPhase.Applied
            || !Sr5AfterRunSettlementCoordinator.ReceiptMatchesDraft(
                checkpoint.Draft,
                receipt))
        {
            throw new InvalidOperationException(
                Text("The After Run receipt page requires the exact durable Applied checkpoint."));
        }
        _checkpoint = checkpoint;
        _store = store;
        _savedOwner = coordinator.State.DisplayOwnerContext;
        _selection = coordinator.CaptureAfterRunRewardBinding(checkpoint.Draft.OwnerId);
        _injuries = new(coordinator,
            () => IsCurrentReceipt()
                && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this),
            RunAsync, page => Navigation.PushAsync(page), pageLifetime: InjuryLifetime);
        Title = Text("Settlement receipt");
        AutomationId = Sr5CareerWizardRoutes.AfterRunReceipt;
        VerticalStackLayout body = Sr5AfterRunSettlementWizardPage.Body();
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · After Run")));
        body.Add(NativeTheme.Title(Text("Recorded settlement")));
        body.Add(NativeTheme.Body(
            Text(
                "This receipt records a saved settlement, not the runner's current values or permission to apply it again. Acknowledging removes only this local checkpoint; the saved runner and Core ledger remain unchanged."),
            NativeTheme.Muted));
        _revision = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _revision.AutomationId = "sr5-after-run-receipt-revisions";
        body.Add(_revision);
        _savedSync = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _savedSync.AutomationId = "sr5-after-run-receipt-saved-sync";
        body.Add(_savedSync);
        _summary = NativeTheme.Card(new VerticalStackLayout
        {
            Spacing = 7,
            Children =
            {
                NativeTheme.Metric(Text("Heat"), $"{receipt.HeatBefore} → {receipt.HeatAfter}"),
                NativeTheme.Metric(Text("Street Cred adjustment"), $"{receipt.StreetCredBefore} → {receipt.StreetCredAfter}"),
                NativeTheme.Metric(Text("Notoriety adjustment"), $"{receipt.NotorietyBefore} → {receipt.NotorietyAfter}"),
                NativeTheme.Metric(Text("Public Awareness adjustment"), $"{receipt.PublicAwarenessBefore} → {receipt.PublicAwarenessAfter}"),
                NativeTheme.Metric(Text("Karma"), $"{receipt.KarmaBefore} → {receipt.KarmaAfter}"),
                NativeTheme.Metric(Text("Contacts added"), receipt.AddedContacts.Count.ToString(CultureInfo.InvariantCulture)),
                ReceiptIdentity(Text("Transaction"), receipt.TransactionId.ToString("D"),
                    "sr5-after-run-receipt-transaction-id"),
                ReceiptIdentity(Text("Receipt"), receipt.ReceiptDigest,
                    "sr5-after-run-receipt-digest")
            }
        });
        _summary.AutomationId = "sr5-after-run-receipt-summary";
        body.Add(_summary);
        _expense = new Sr5AfterRunExpenseView(receipt);
        body.Add(_expense);
        body.Add(_injuries);
        _status = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _status.AutomationId = "sr5-after-run-receipt-status";
        body.Add(_status);
        _acknowledge = NativeTheme.PrimaryButton(Text("Acknowledge receipt"));
        _acknowledge.AutomationId = "sr5-after-run-receipt-acknowledge";
        _acknowledge.Clicked += async (_, _) => await RunAsync(AcknowledgeAsync);
        body.Add(_acknowledge);
        Content = new ScrollView { Content = body };
        RefreshReceipt();
    }

    private static View ReceiptIdentity(string title, string value, string automationId)
    {
        Label identity = NativeTheme.Body(value);
        identity.AutomationId = automationId;
        identity.LineBreakMode = LineBreakMode.CharacterWrap;
        return new VerticalStackLayout
        {
            Spacing = 2,
            Children = { NativeTheme.FieldLabel(title), identity }
        };
    }

    private CancellationToken InjuryLifetime()
        => _lifetime is { IsCancellationRequested: false } lifetime
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            ? lifetime.Token : new CancellationToken(canceled: true);

    protected override void OnAppearing()
    {
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = new();
        RefreshReceipt();
        Coordinator.Changed -= OnReceiptContextChanged;
        Coordinator.Changed += OnReceiptContextChanged;
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        Coordinator.Changed -= OnReceiptContextChanged;
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        base.OnDisappearing();
    }

    private void OnReceiptContextChanged(object? sender, EventArgs args)
    {
        // The normal refresh waits for injury reads. Hide a stale receipt immediately.
        long appearance = CaptureAppearanceGeneration();
        Dispatcher.Dispatch(() =>
        {
            if (IsCurrentAppearanceGeneration(appearance) && _summary.IsVisible && !IsCurrentReceipt())
                RefreshReceipt();
        });
    }

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
        => IsCurrentReceipt() ? _injuries.LoadAsync(InjuryLifetime()) : Task.CompletedTask;

    protected override void Refresh()
    {
        RefreshReceipt();
        _injuries.Refresh();
    }

    // A later save may retain this receipt, but a new selection must reopen it.
    private bool IsCurrentReceipt()
        => !_acknowledged && Coordinator.State.ConflictState is null
            && Coordinator.IsCareerNavigationOwnerCurrent(_savedOwner)
            && _selection.SameSelection(Coordinator.CaptureAfterRunRewardBinding(_checkpoint.Draft.OwnerId))
            && _store.IsRecordedReceiptForCurrentRunner(_checkpoint);

    private void RefreshReceipt()
    {
        bool owned = IsCurrentReceipt();
        _summary.IsVisible = owned;
        _injuries.IsVisible = owned;
        _expense.IsVisible = owned;
        if (!owned) _status.Text = string.Empty;
        _savedSync.Text = owned
            ? Coordinator.AfterRunSavedSyncHint(_checkpoint.Draft.WorkspaceId, _savedOwner) ?? string.Empty
            : string.Empty;
        _savedSync.IsVisible = !string.IsNullOrEmpty(_savedSync.Text);
        _acknowledge.IsVisible = owned;
        _acknowledge.IsEnabled = !Sr5DurablePreferences.RequiresRestart && owned
            && _savedOwner is { IsValid: true } && !Coordinator.State.IsBusy;
        if (Sr5DurablePreferences.RequiresRestart) Sr5AfterRunSettlementWizardPage.ShowRestartRequired(_status);
        _revision.Text = owned
            ? Format(
                "Recorded revision: {0}. Current saved runner revision: {1}.",
                _checkpoint.Draft.ExpectedWorkspaceRevision + 1,
                Coordinator.State.SavedRevision)
            : Text(
                "The selected runner changed. Reopen After Run for the current saved runner.");
    }

    private async Task AcknowledgeAsync()
    {
        if (Navigation.ModalStack.Count != 0 || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            || Sr5DurablePreferences.RequiresRestart || !IsCurrentReceipt() || Coordinator.State.IsBusy) return;
        if (!Coordinator.TryAcquireDamageJournalOwner(_savedOwner, _checkpoint.Draft.WorkspaceId, out var lease))
        {
            RefreshReceipt();
            _status.Text = Text("The selected runner changed. Reopen After Run for the current saved runner.");
            return;
        }
        string blocker;
        using (lease)
        {
            if (!IsCurrentReceipt()) return;
            _acknowledged = _store.TryDeleteApplied(
                Sr5AfterRunSettlementCheckpointCas.From(_checkpoint), out blocker);
        }
        if (!_acknowledged)
        {
            if (Sr5DurablePreferences.RequiresRestart)
            {
                RefreshReceipt();
                return;
            }
            _status.Text = blocker;
            NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }
        _acknowledge.IsEnabled = false;
        _status.Text = Text("Receipt acknowledged. The saved runner and Core transaction ledger remain unchanged.");
        NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        await Navigation.PopToRootAsync();
    }
}
