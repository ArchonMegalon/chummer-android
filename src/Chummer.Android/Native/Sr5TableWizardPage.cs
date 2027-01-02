using Chummer.Contracts.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
using Chummer.Android.Proof;
#endif

namespace Chummer.Android.Native;

public sealed class Sr5TableWizardPage : NativePageBase, ISr5QuickDiceHost
{
    private View? _tableBeforeDice;
    private Action? _dismissDice;
    private readonly Sr5TableWizardLane _lane;
    private readonly Sr5LocalPlayPanel? _durablePlay;
    private readonly Sr5AfterRunInjuriesView? _playDamageEntry;
    private CancellationToken _playDamageLifetime = new(true);
    private readonly RunnerSessionSr5TableWizardPhoneAuthority _authority;
    private readonly Sr5TableWizardTransactionStore _transactionStore;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private readonly ActivityIndicator _openingProgress = NativeTheme.WithColors(
        new ActivityIndicator { AutomationId = "sr5-table-opening-progress", Color = NativeTheme.Text, HeightRequest = 28 },
        ActivityIndicator.ColorProperty);
    private CancellationTokenSource? _loadLifetime;
    private Label? _openingStatus;
    private NativePlayOpeningProgress? _openingFeedback;
    private bool _leavingOpening;
    private string _openingStage = "Loading runner actions…";
    private long? _openingElapsed;
    private readonly TimeProvider _openingClock;
    private bool _playAppearanceRendered;
    private Sr5TableWizardSession? _session;
    private Sr5TableWizardSnapshot? _snapshot;
    private Chummer.Application.Owners.OwnerContextStamp? _snapshotOwner;
    private Sr5TableWizardTransactionJournal? _transaction;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
    private Sr5TableWizardCheckpointReadStatus _checkpointReadStatus =
        Sr5TableWizardCheckpointReadStatus.Empty;
#endif
    private string? _notice;
    private bool _loading;
    private bool _savingRunner;
    private bool _runnerSaveAttempted;
    private string? _runnerSaveOutcome;
    private CharacterOverviewState? _runnerSaveVerifiedContext;
    private long _runnerSaveAppearance;
    private Button? _saveRunnerButton;
    private long _loadVersion;
    private CharacterConditionMonitorSection? _beforeRunConditionMonitor;
    private Func<bool>? _beforeRunIsCurrent;
    private CareerSocialEntry? _beforeRunEntry;
    private Sr5BeforeRunGearFrame? _beforeRunGear;
    private Sr5BeforeRunSustainedSpellFrame? _beforeRunSustainedSpells;
    private Sr5RunContactsFrame? _beforeRunContacts;
    private bool _beforeRunJournalReadable;

    internal Sr5TableWizardLane Lane => _lane;

    public Sr5TableWizardPage(
        RunnerSessionCoordinator coordinator,
        Sr5TableWizardLane lane) : this(coordinator, lane, TimeProvider.System) { }

    internal Sr5TableWizardPage(RunnerSessionCoordinator coordinator,
        Sr5TableWizardLane lane, TimeProvider openingClock) : base(coordinator)
    {
        if (!Enum.IsDefined(lane))
            throw new ArgumentOutOfRangeException(nameof(lane));
        _lane = lane;
        _openingClock = openingClock;
        if (lane == Sr5TableWizardLane.Playtime)
        {
            _durablePlay = new Sr5LocalPlayPanel(coordinator, _body,
                (title, message) => DisplayAlertAsync(title, message, Text("Confirm"), Text("Cancel")),
                () => Navigation.PushAsync(new Sr5NaturalRecoveryPage(Coordinator, openedFromPlay: true)),
                openDrugDoseReview: OpenDrugDoseReviewAsync,
                openSavedGearReview: frame => Navigation.PushAsync(new Sr5BeforeRunGearPage(Coordinator, frame)),
                showQuickActionExplanation: (title, message) => DisplayAlertAsync(title, message, Sr5QuickActionsText.Text("Close")),
                renderSavedDamage: () =>
                {
                    _playDamageEntry!.Refresh();
                    _body.Add(_playDamageEntry);
                },
                waitForSavedDamageRead: token => _playDamageEntry!.WaitForReadToDrainAsync(token),
                readOpeningSavedDamage: async () =>
                {
                    // This is awaited before full Play starts. Refresh cannot
                    // start an auxiliary observation during opening.
                    if (!_body.Children.Contains(_playDamageEntry!)) _body.Add(_playDamageEntry!);
                    return await _playDamageEntry!.LoadOpeningAsync(_playDamageLifetime);
                },
                invalidateSavedDamage: () => _playDamageEntry?.Invalidate(),
                renderOpeningBack: AddPlayOpeningBack);
            _playDamageEntry = new Sr5AfterRunInjuriesView(coordinator,
                () => _durablePlay.CanReviewSavedDamage, RunAsync,
                page => Navigation.PushAsync(page),
                // A canceled prior reader may finish after reappearance. Its
                // cleanup must not start another read during Play admission.
                pageLifetime: () => _durablePlay.CanRefreshSavedDamage || _durablePlay.CanDisplayOpeningSavedDamage
                    ? _playDamageLifetime : new CancellationToken(true),
                playtimeEntry: true, playAdmission: () => _durablePlay.AdmissionGeneration,
                canRefresh: () => _durablePlay.CanRefreshSavedDamage,
                openingObservation: () => _durablePlay.CanDisplayOpeningSavedDamage);
        }
        _authority = new RunnerSessionSr5TableWizardPhoneAuthority(coordinator);
        _transactionStore = new Sr5TableWizardTransactionStore(
            new PreferencesSr5TableWizardCheckpointBackend(lane));
        Title = lane == Sr5TableWizardLane.BeforeRun
            ? Text("Before the run")
            : Text("Live / playtime");
        AutomationId = lane == Sr5TableWizardLane.BeforeRun
            ? Sr5CareerWizardRoutes.BeforeRun
            : Sr5CareerWizardRoutes.Playtime;
        Content = new ScrollView { Content = _body };
    }

    private Task OpenDrugDoseReviewAsync(CareerSocialEntry entry) => RunAsync(async () =>
    {
        if (!Coordinator.IsDrugDoseCurrent(entry)) return;
        var page = new Sr5DrugDoseReviewPage(Coordinator, entry);
        await Navigation.PushAsync(page);
        await page.CompleteInitialNavigationAsync();
    });

    protected override void OnAppearing()
    {
        StopOpeningFeedback();
        _openingElapsed = null;
        _openingStage = "Loading runner actions…";
        _body.Clear();
        _openingProgress.IsRunning = true;
        SemanticProperties.SetDescription(_openingProgress, Text("Loading runner actions…"));
        _body.Add(_openingProgress);
        var status = _openingStatus = NativeTheme.Body(Text("Loading runner actions…"), NativeTheme.Muted);
        status.AutomationId = "sr5-table-opening-status";
        _body.Add(status);
        base.OnAppearing();
    }

    private void AddPlayOpeningBack()
    {
        if (_durablePlay is not { } play || Navigation.NavigationStack.Count < 2) return;
        long appearance = CaptureAppearanceGeneration();
        long admission = play.AdmissionGeneration;
        var back = NativeTheme.SecondaryButton(Text("Back"));
        back.AutomationId = "sr5-table-opening-back";
        back.Clicked += async (_, _) =>
        {
            // The projection can hold the runner lease. Back needs only the live
            // page and opening, never the presenter, runner or an action lock.
            if (_leavingOpening || !IsCurrentAppearanceGeneration(appearance)
                || !play.IsOpening(admission) || !_body.Children.Contains(back) || _dismissDice is not null
                || Navigation.ModalStack.Count != 0 || Navigation.NavigationStack.Count < 2
                || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
            _leavingOpening = true;
            back.IsEnabled = false;
            try
            {
                // OnDisappearing cancels the observation and retires its callbacks.
                // A later appearance still joins the original producer.
                await Navigation.PopAsync(animated: false);
            }
            catch (Exception error) when (error is InvalidOperationException or OperationCanceledException)
            {
                // A concurrent platform Back can already have removed this page.
                if (IsCurrentAppearanceGeneration(appearance) && _body.Children.Contains(back))
                    back.IsEnabled = true;
            }
            finally { _leavingOpening = false; }
        };
        _body.Add(back);
    }

    private void ShowPlayOpeningStage(Sr5LocalPlayLoadStage stage)
    {
        if (_openingStatus is not { } status || !_body.Children.Contains(status)
            || !_openingProgress.IsRunning) return;
        _openingStage = stage switch
        {
            Sr5LocalPlayLoadStage.PendingRequests => "Checking saved actions…",
            Sr5LocalPlayLoadStage.RuntimeRefresh => "Loading saved runner…",
            Sr5LocalPlayLoadStage.Projection => "Reading runner rules…",
            Sr5LocalPlayLoadStage.RuntimeValidation => "Checking runner readiness…",
            Sr5LocalPlayLoadStage.Actions => "Preparing runner actions…",
            _ => "Loading runner actions…"
        };
        string message = Text(_openingStage);
        SemanticProperties.SetDescription(_openingProgress, message);
        SemanticProperties.SetDescription(status,
            message + " " + Text("You can leave this preview. Edge is only spent after confirmation."));
        UpdateOpeningStatus();
    }

    private void UpdateOpeningStatus()
    {
        if (_openingStatus is not { } status || !_body.Children.Contains(status)
            || !_openingProgress.IsRunning) return;
        string message = Text(_openingStage);
        status.Text = _openingElapsed is { } seconds
            ? $"{message}\n{Format("Still working. {0} s elapsed.", seconds)}\n{Text("You can leave this preview. Edge is only spent after confirmation.")}"
            : message;
        // Elapsed ticks update visible text only. Accessible descriptions change
        // with real stages, and no screen reader announcement is issued here.
    }

    private void StopOpeningFeedback()
    {
        _openingFeedback?.Dispose();
        _openingFeedback = null;
    }

    private NativePlayOpeningProgress StartOpeningFeedback(CancellationToken cancellationToken)
    {
        StopOpeningFeedback();
        long appearance = CaptureAppearanceGeneration();
        var status = _openingStatus;
        bool CurrentOpening()
        {
            bool sameAppearance = IsCurrentAppearanceGeneration(appearance) && ReferenceEquals(status, _openingStatus);
            bool current = !cancellationToken.IsCancellationRequested
                && _durablePlay is not null && _durablePlay.IsOpeningViewCurrent();
            if (sameAppearance && !current) _playDamageEntry?.Invalidate();
            if (sameAppearance)
            {
                _durablePlay?.ReconcileOpeningSavedDamage();
                _playDamageEntry?.ReconcileOpeningObservation();
            }
            return sameAppearance && current && _openingProgress.IsRunning
                && status is not null && _body.Children.Contains(status);
        }
        var feedback = new NativePlayOpeningProgress(_openingClock, _body.Dispatcher.CreateTimer(),
            CurrentOpening,
            seconds => { _openingElapsed = seconds; UpdateOpeningStatus(); });
        return _openingFeedback = feedback;
    }

    protected override async Task PrepareForAppearanceRefreshAsync(
        CancellationToken cancellationToken)
    {
        _playAppearanceRendered = false;
        _loadLifetime?.Cancel();
        _loadLifetime?.Dispose();
        _loadLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _playDamageLifetime = _loadLifetime.Token;
        if (_durablePlay is not null)
        {
            // Let the panel check this runner's favorites after owner admission.
            // Full actions remain available through the initial Edge view.
            var load = _durablePlay.AppearAsync(cancellationToken, ShowPlayOpeningStage);
            var feedback = StartOpeningFeedback(cancellationToken);
            try { _playAppearanceRendered = await load; }
            finally
            {
                feedback.Dispose();
                if (ReferenceEquals(_openingFeedback, feedback)) _openingFeedback = null;
            }
            return;
        }
        await LoadLatestAsync(_loadLifetime.Token, initializeCoordinator: false);
        cancellationToken.ThrowIfCancellationRequested();
    }

    bool ISr5QuickDiceHost.TryShowDiceResult(View result, Action dismiss)
    {
        if (_durablePlay is null || _dismissDice is not null || Content is null
            || _playDamageLifetime.IsCancellationRequested || Navigation.ModalStack.Count != 0)
            return false;
        _tableBeforeDice = Content;
        _dismissDice = dismiss;
        Content = result;
        return true;
    }

    void ISr5QuickDiceHost.HideDiceResult(View result, bool ownerCurrent)
    {
        if (_tableBeforeDice is not { } table || !ReferenceEquals(Content, result)) return;
        _dismissDice = null;
        _tableBeforeDice = null;
        if (!ownerCurrent) _body.Clear();
        Content = table;
    }

    protected override bool OnBackButtonPressed()
    {
        if (_dismissDice is not { } dismiss) return base.OnBackButtonPressed();
        dismiss();
        return true;
    }

    protected override void OnDisappearing()
    {
        _dismissDice?.Invoke();
        StopOpeningFeedback();
        _playAppearanceRendered = false;
        _openingStatus = null;
        _openingProgress.IsRunning = false;
        _loadLifetime?.Cancel();
        _loadLifetime?.Dispose();
        _loadLifetime = null;
        _playDamageLifetime = new CancellationToken(true);
        Interlocked.Increment(ref _loadVersion);
        _loading = false;
        _durablePlay?.Disappear();
        ClearBeforeRunConditionMonitor();
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        if (_durablePlay is not null && _openingProgress.IsRunning && _durablePlay.IsOpeningViewCurrent())
        {
            // A delayed notification must not retire elapsed feedback while
            // the panel is still draining or reading its opening projection.
            _durablePlay.Render();
            return;
        }
        StopOpeningFeedback();
        _openingStatus = null;
        _openingProgress.IsRunning = false;
        _saveRunnerButton = null;
        if (_durablePlay is not null)
        {
            if (_playAppearanceRendered)
            {
                _playAppearanceRendered = false;
                return;
            }
            _durablePlay.Render();
            return;
        }
        if (_snapshot is { } displayed && (Coordinator.State.DisplayOwnerContext != _snapshotOwner
            || Coordinator.State.WorkspaceId != displayed.WorkspaceId
            || Coordinator.State.ContentRevision != displayed.WorkspaceRevision))
        { _snapshot = null; _session = null; _transaction = null; }
        if (_lane == Sr5TableWizardLane.BeforeRun && _beforeRunIsCurrent is { } current && !current())
            ClearBeforeRunConditionMonitor();
        _body.Clear();
        _body.Add(NativeTheme.Eyebrow(Text(_lane == Sr5TableWizardLane.BeforeRun
            ? "SR5 Career" : "SR5 Career · table-safe actions")));
        _body.Add(NativeTheme.Title(
            _lane == Sr5TableWizardLane.BeforeRun
                ? Text("Before the run")
                : Text("Live / playtime")));
        if (_runnerSaveOutcome is { } saveOutcome
            && IsCurrentAppearanceGeneration(_runnerSaveAppearance)
            && (_runnerSaveVerifiedContext is null
                || SaveRunnerContextMatches(_runnerSaveVerifiedContext, saved: true)))
            AddStatus(Text(saveOutcome), "sr5-table-runner-save-outcome", NativeTheme.Muted);
        if (_savingRunner)
        {
            _openingProgress.IsRunning = true;
            SemanticProperties.SetDescription(_openingProgress, Text("Saving runner…"));
            _body.Add(_openingProgress);
            AddStatus(Text("Saving runner…"), "sr5-table-runner-saving", NativeTheme.Muted);
            return;
        }
        if (_loading)
        {
            string loadingStatus = Text(_lane == Sr5TableWizardLane.BeforeRun
                ? "Loading your table actions…" : "Loading exact table authority…");
            _openingProgress.IsRunning = true;
            SemanticProperties.SetDescription(_openingProgress, loadingStatus);
            _body.Add(_openingProgress);
            AddStatus(loadingStatus, "sr5-table-wizard-loading", NativeTheme.Muted);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            PublishApi36ProofState("loading", settled: false);
#endif
            return;
        }
        VerticalStackLayout technicalDetails = new() { Spacing = 8 };
        if (_lane == Sr5TableWizardLane.BeforeRun)
        {
            Sr5BeforeRunGearFrame? gearFrame = GetAdmittedBeforeRunGearFrame();
            CareerSocialEntry? purchaseEntry = GetAdmittedBeforeRunPurchaseEntry();
            AddBeforeRunPurchaseRoute(purchaseEntry);
            AddBeforeRunGearRoute(gearFrame);
            AddBeforeRunConditionMonitor();
            AddNaturalRecoveryRoute();
            AddBeforeRunContactsRoute();
            AddRunContactSelectionRoute();
            AddCapabilityScope(technicalDetails, Sr5CareerRunCapabilityCatalog.BeforeRunWithGear(
                gearFrame is { Blocker: null, Retained: null, Catalog: { } catalog }
                && catalog.Nodes.Any(node => node.CanChangeEquip),
                loadoutsAdmitted: _beforeRunJournalReadable && _beforeRunIsCurrent?.Invoke() == true
                    && _transaction?.Phase is not (Sr5TableWizardTransactionPhase.Applying or Sr5TableWizardTransactionPhase.Applied)
                    && (_session is not null || _transaction is null)
                    && _beforeRunGear is { Blocker: null, Retained: null, Catalog.Loadouts: not null },
                sustainedSpellsAdmitted: _beforeRunJournalReadable && _beforeRunIsCurrent?.Invoke() == true
                    && _transaction?.Phase is not (Sr5TableWizardTransactionPhase.Applying or Sr5TableWizardTransactionPhase.Applied)
                    && (_session is not null || _transaction is null)
                    && _beforeRunSustainedSpells is { Blocker: null, Retained: null, Catalog.Preparation.Options.Count: > 0 },
                gearReviewAdmitted: gearFrame is not null,
                preparationPurchasesAdmitted: purchaseEntry is not null,
                runContactsAdmitted: _beforeRunJournalReadable && _beforeRunIsCurrent?.Invoke() == true
                    && _transaction is null && _beforeRunContacts is { Snapshot: not null, Pending: null }));
        }
        if (_snapshot is null || _session is null)
        {
            bool saveRequired = Coordinator.State.IsDirty
                                || Coordinator.State.ContentRevision
                                != Coordinator.State.SavedRevision;
            AddStatus(
                saveRequired
                    ? Text("Save this runner before opening a table action. No review or resumable transaction was opened.")
                    : _lane == Sr5TableWizardLane.BeforeRun && _beforeRunGear is not null
                        && _beforeRunJournalReadable && _transaction is null
                        ? Text("Edge preparation is unavailable for this runner. You can still review your owned gear.")
                        : Text("These table actions could not be loaded. Try again."),
                saveRequired
                    ? "sr5-table-wizard-save-required"
                    : "sr5-table-wizard-unavailable",
                NativeTheme.Danger);
            if (saveRequired) AddSaveRunnerAction();
            Button retry = NativeTheme.SecondaryButton(Text("Retry"));
            retry.AutomationId = "sr5-table-wizard-retry";
            long retryAppearance = CaptureAppearanceGeneration();
            retry.Clicked += async (_, _) =>
            {
                if (!_savingRunner && !_loading && _body.Children.Contains(retry)
                    && IsCurrentAppearanceGeneration(retryAppearance))
                    await RunAsync(ReloadAsync);
            };
            _body.Add(retry);
            AddTechnicalDetails();
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            PublishApi36ProofState("unavailable", settled: true);
#endif
            return;
        }
        Sr5TableWizardState state = _session.State;
        if (!MatchesCurrent(state.Snapshot))
        {
            _transaction = null;
            AddStatus(
                Text("The saved runner changed. Return to Career and reopen this table wizard."),
                "sr5-table-wizard-stale",
                NativeTheme.Danger);
            AddTechnicalDetails();
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            PublishApi36ProofState("stale", settled: true);
#endif
            return;
        }

        Label binding = NativeTheme.Body(
            Format(
                "Workspace {0} · revision {1} · snapshot {2}",
                state.Snapshot.WorkspaceId.Value,
                state.Snapshot.WorkspaceRevision,
                ShortDigest(state.Snapshot.SnapshotDigest)),
            NativeTheme.Muted);
        binding.AutomationId = "sr5-table-wizard-binding";
        (_lane == Sr5TableWizardLane.BeforeRun ? technicalDetails : _body).Add(NativeTheme.Card(binding));

        if (!string.IsNullOrWhiteSpace(_notice))
        {
            AddStatus(
                NoticeMessage(_notice),
                "sr5-table-wizard-checkpoint-notice",
                NativeTheme.Muted);
        }

        if (_transaction is { Phase: Sr5TableWizardTransactionPhase.Applied } completed)
        {
            if (completed.Receipt is { } receipt) AddReceipt(receipt);
            else if (completed.CommittedReceipt is { } committed) AddCommittedReceipt(committed);
            AddTechnicalDetails();
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            PublishApi36ProofState("receipt-ready", settled: true);
#endif
            return;
        }
        if (_transaction is { Phase: Sr5TableWizardTransactionPhase.Applying })
        {
            AddStatus(
                Text("The prior confirmation is unresolved. Reopen the runner to recover its saved receipt before confirming another action."),
                "sr5-table-wizard-applying-conflict",
                NativeTheme.Danger);
            AddTechnicalDetails();
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            PublishApi36ProofState("conflict", settled: true);
#endif
            return;
        }
        if (_transaction is { Phase: Sr5TableWizardTransactionPhase.Reviewed } reviewed
            && state.Resume.Restored
            && state.SelectedAction is not null)
        {
            _body.Add(NativeTheme.NavigationRow(
                Text("Resume reviewed action"),
                ActionDetail(reviewed.Quote),
                () => Navigation.PushAsync(new Sr5TableWizardReviewPage(
                    Coordinator,
                    _session,
                    _transactionStore,
                    reviewed)),
                automationId: "sr5-table-wizard-resume-review"));
        }

        Sr5TableWizardActionState[] edgeActions = state.Snapshot.Actions
            .Where(static action => action.Identity.Kind is
                Sr5TableWizardActionKind.SpendEdge or Sr5TableWizardActionKind.RegainEdge)
            .ToArray();
        if (edgeActions.Length > 0)
        {
            _body.Add(NativeTheme.Eyebrow(Text("Edge")));
            foreach (Sr5TableWizardActionState action in edgeActions)
                AddAction(action);
        }

        Sr5TableWizardActionState[] weaponActions = state.Snapshot.Actions
            .Where(static action => action.Identity.Kind == Sr5TableWizardActionKind.FireWeapon)
            .ToArray();
        if (weaponActions.Length > 0)
        {
            _body.Add(NativeTheme.Eyebrow(Text("Direct Career Weapons")));
            foreach (IGrouping<Guid, Sr5TableWizardActionState> weapon in weaponActions
                         .GroupBy(static action => action.Identity.WeaponId))
            {
                _body.Add(NativeTheme.FieldLabel(weapon.First().DisplayName));
                foreach (Sr5TableWizardActionState action in weapon)
                    AddAction(action);
            }
        }

        bool hasDamageActions = false;
        if (_lane == Sr5TableWizardLane.Playtime
            && Coordinator.State.ActiveConditionMonitor is { CareerEditable: true } conditionMonitor)
        {
            ConditionMonitorTrackState[] damageTracks = conditionMonitor.Tracks
                .Where(track => track is not null
                                && Sr5PlaytimeDamageIntegrity.IsSupportedTrack(track.Track)
                                && !track.ActsAsAlternateTrack
                                && track.EditableMaximum > 0
                                && track.Filled >= 0
                                && track.Filled <= track.EditableMaximum)
                .GroupBy(static track => track.Track)
                .Where(static group => group.Count() == 1)
                .Select(static group => group.Single())
                .OrderBy(static track => track.Track)
                .ToArray();
            if (damageTracks.Length > 0)
            {
                hasDamageActions = true;
                _body.Add(NativeTheme.Eyebrow(Text("Condition tracks")));
                foreach (ConditionMonitorTrackState track in damageTracks)
                {
                    string token = Sr5PlaytimeDamageWizardPage.Token(track.Track);
                    _body.Add(NativeTheme.NavigationRow(
                        Format("Set {0} damage", track.Label),
                        Format("Exact saved boxes {0} / {1} · review and receipt required",
                            track.Filled,
                            track.EditableMaximum),
                        () => Navigation.PushAsync(new Sr5PlaytimeDamageWizardPage(
                            Coordinator,
                            track.Track,
                            state.Snapshot.WorkspaceId)),
                        automationId: $"sr5-table-playtime-damage-{token}"));
                }
            }
        }

        if (state.Snapshot.Actions.Count == 0 && !hasDamageActions
            && !(_lane == Sr5TableWizardLane.BeforeRun && _beforeRunGear is not null
                 && _beforeRunJournalReadable && _beforeRunIsCurrent?.Invoke() == true))
        {
            AddStatus(
                Text("No exact table-safe action is available for this runner state."),
                "sr5-table-wizard-no-actions",
                NativeTheme.Danger);
        }

        Label boundary = NativeTheme.Body(
            Text("Edge reviews here save a draft and recheck the saved runner before confirmation. Owned gear, loadouts, contacts, natural recovery and sustained spells use their own Core review and confirmation."),
            NativeTheme.Muted);
        boundary.AutomationId = "sr5-table-wizard-boundary";
        (_lane == Sr5TableWizardLane.BeforeRun ? technicalDetails : _body).Add(NativeTheme.Card(boundary));
        AddTechnicalDetails();
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        PublishApi36ProofState(
            _transaction is { Phase: Sr5TableWizardTransactionPhase.Reviewed }
            && state.Resume.Restored
                ? "resume-ready"
                : "ready",
            settled: true);
#endif

        void AddTechnicalDetails()
        {
            if (technicalDetails.Children.Count == 0) return;
            long version = Volatile.Read(ref _loadVersion);
            Sr5TableWizardSession? session = _session;
            CareerSocialEntry? entry = _beforeRunEntry;
            var owner = Coordinator.State.DisplayOwnerContext;
            CareerSocialEntry? disclosureEntry = entry ?? Coordinator.CaptureBeforeRunEntry();
            _body.Add(NativeTheme.TechnicalDetails(technicalDetails, "sr5-table-wizard-details",
                () => !_loading && version == Volatile.Read(ref _loadVersion)
                    && ReferenceEquals(_session, session) && ReferenceEquals(_beforeRunEntry, entry)
                    && Coordinator.IsCareerNavigationOwnerCurrent(owner)
                    && (disclosureEntry is null || Coordinator.IsBeforeRunEntryCurrent(disclosureEntry))
                    && Navigation.ModalStack.Count == 0
                    && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)));
        }
    }

#if CHUMMER_API36_PROOF_INSTRUMENTATION
    private void PublishApi36ProofState(string stage, bool settled)
        => Api36ProofStatePublisher.TryPublishTableWizard(
            this,
            Coordinator,
            PhoneShellRoutes.Runner,
            _lane,
            stage,
            settled,
            _checkpointReadStatus,
            _session,
            _transaction,
            statusCode: null);
#endif

    private void AddAction(Sr5TableWizardActionState action)
    {
        string title = action.Identity.Kind switch
        {
            Sr5TableWizardActionKind.SpendEdge => Text("Spend 1 Edge"),
            Sr5TableWizardActionKind.RegainEdge => Text("Regain 1 Edge"),
            Sr5TableWizardActionKind.FireWeapon when action.Identity.FireMode is { } mode
                => Format("Fire · {0}", ModeLabel(mode)),
            _ => throw new InvalidOperationException("Unknown SR5 table action identity.")
        };
        _body.Add(NativeTheme.NavigationRow(
            title,
            ActionDetail(action),
            () => RunWithConditionalRefreshAsync(() => QuoteAsync(action.Identity)),
            automationId: "sr5-table-action-" + action.Identity.ActionDigest[7..19]));
    }

    private async Task<bool> QuoteAsync(Sr5TableWizardActionIdentity identity)
    {
        if (_session is null
            || !MatchesCurrent(_session.State.Snapshot)
            || !_session.TrySelect(identity))
        {
            await DisplayAlertAsync(
                Text("Table authority changed"),
                Text("Return to Career and load the current runner revision."),
                Text("OK"));
            return true;
        }
        await Navigation.PushAsync(new Sr5TableWizardQuotePage(
            Coordinator,
            _session,
            _transactionStore));
        // The quote page owns the next visual and proof state. Refreshing this
        // disappeared lane page after PushAsync would republish its stale
        // `ready` state over the quote page's `quote-ready` authority.
        return false;
    }

    private void AddSaveRunnerAction()
    {
        // Bind the visible action, not whichever runner happens to be selected
        // when an old/detached control is clicked.
        CharacterOverviewState captured = Coordinator.State;
        long appearance = CaptureAppearanceGeneration();
        long version = Volatile.Read(ref _loadVersion);
        Button save = NativeTheme.PrimaryButton(Text("Save runner and reload"));
        save.AutomationId = "sr5-table-save-runner";
        save.IsEnabled = CanSaveRunner(captured);
        _saveRunnerButton = save;
        save.Clicked += async (_, _) =>
        {
            if (!ReferenceEquals(_saveRunnerButton, save) || !_body.Children.Contains(save)
                || !IsCurrentAppearanceGeneration(appearance) || version != Volatile.Read(ref _loadVersion)
                || !CanSaveRunner(captured)) return;
            await RunAsync(() => SaveRunnerAndReloadAsync(captured, appearance, version));
        };
        _body.Add(save);
        if (!save.IsEnabled)
            AddStatus(Text(_runnerSaveAttempted
                ? "Save could not be verified here. Return to the runner to review or recover the save before trying again."
                : "Return to the runner to resolve its pending operation or changed account before saving."),
                "sr5-table-runner-save-blocked", NativeTheme.Muted);
    }

    private bool SaveRunnerContextMatches(CharacterOverviewState captured, bool saved)
    {
        CharacterOverviewState current = Coordinator.State;
        return captured.DisplayOwnerContext is { IsValid: true } owner
            && captured.Session.OwnerContext == owner
            && current.DisplayOwnerContext == owner && current.Session.OwnerContext == owner
            && captured.WorkspaceId is not null && current.WorkspaceId == captured.WorkspaceId
            && captured.Session.ActiveWorkspaceId == captured.WorkspaceId
            && current.Session.ActiveWorkspaceId == captured.WorkspaceId
            && captured.ContentRevision > 0 && current.ContentRevision == captured.ContentRevision
            && captured.SavedRevision >= 0 && captured.SavedRevision <= captured.ContentRevision
            && current.Error is null && current.ConflictState is null && !Coordinator.IsBusy
            && (saved
                ? !current.IsDirty && current.SavedRevision == captured.ContentRevision
                    && Coordinator.HasDurableSaveNotice
                : current.SavedRevision == captured.SavedRevision && current.IsDirty == captured.IsDirty);
    }

    private bool CanSaveRunner(CharacterOverviewState captured)
        => !_savingRunner && !_loading && !_runnerSaveAttempted
            && captured.Profile?.Created == true
            && Sr5CareerWizardCatalog.IsSr5CareerRunner(true, captured.Rules?.GameEdition)
            && (captured.IsDirty || captured.ContentRevision != captured.SavedRevision)
            && SaveRunnerContextMatches(captured, saved: false)
            // A toolbar save must not overwrite an unresolved table transaction.
            // Retain every checkpoint and send its recovery through the existing route.
            && HasNoPendingTableTransaction();

    private bool HasNoPendingTableTransaction()
        => _transactionStore.TryRead(out var pending) == Sr5TableWizardCheckpointReadStatus.Empty
            && pending is null;

    private async Task SaveRunnerAndReloadAsync(CharacterOverviewState captured, long appearance, long version)
    {
        bool CurrentAppearance() => IsCurrentAppearanceGeneration(appearance)
            && version == Volatile.Read(ref _loadVersion);
        if (!CurrentAppearance() || !CanSaveRunner(captured)) return;
        _runnerSaveAttempted = true;
        _savingRunner = true;
        _runnerSaveAppearance = appearance;
        _runnerSaveOutcome = null;
        _runnerSaveVerifiedContext = null;
        Refresh();
        try
        {
            if (!CurrentAppearance() || !SaveRunnerContextMatches(captured, saved: false)
                || !HasNoPendingTableTransaction()) return;
            // Exactly the normal toolbar workflow: local owner-bound persistence,
            // its existing roaming/recovery fences, and its durable-save receipt.
            // Do not cancel or replay a dispatched save when this page disappears.
            await Coordinator.SaveAsync();
            if (!CurrentAppearance()) return;
            if (!SaveRunnerContextMatches(captured, saved: true))
            {
                _runnerSaveOutcome = "Save could not be verified here. Return to the runner to review or recover the save before trying again.";
                return;
            }
            _runnerSaveOutcome = "Runner saved on this device.";
            _runnerSaveVerifiedContext = captured;
            _savingRunner = false;
            await ReloadAsync();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (CurrentAppearance())
            {
                _runnerSaveVerifiedContext = null;
                _runnerSaveOutcome = "Save could not be verified here. Return to the runner to review or recover the save before trying again.";
            }
        }
        finally
        {
            _savingRunner = false;
            if (IsCurrentAppearanceGeneration(appearance)) Refresh();
        }
    }

    private async Task ReloadAsync()
    {
        _loadLifetime?.Cancel();
        _loadLifetime?.Dispose();
        _loadLifetime = new CancellationTokenSource();
        await LoadLatestAsync(_loadLifetime.Token, initializeCoordinator: true);
    }

    private async Task LoadLatestAsync(
        CancellationToken cancellationToken,
        bool initializeCoordinator)
    {
        long version = Interlocked.Increment(ref _loadVersion);
        CareerSocialEntry? beforeRunEntry = _lane == Sr5TableWizardLane.BeforeRun
            ? Coordinator.CaptureBeforeRunEntry() : null;
        ClearBeforeRunConditionMonitor();
        _loading = true;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        _checkpointReadStatus = Sr5TableWizardCheckpointReadStatus.Empty;
#endif
        _notice = null;
        Refresh();
        try
        {
            // This method owns MAUI view state in its finally block. Preserve the UI
            // synchronization context so Refresh never mutates the visual tree from a
            // thread-pool continuation.
            if (initializeCoordinator)
            {
                await Coordinator.InitializeAsync();
            }

            var recoveryContext = Coordinator.State;
            bool IsCurrent()
            {
                if (!cancellationToken.IsCancellationRequested
                    && version == Volatile.Read(ref _loadVersion)
                    && Coordinator.IsWizardRecoveryContextCurrent(recoveryContext)
                    && (beforeRunEntry is null || Coordinator.IsBeforeRunEntryCurrent(beforeRunEntry))) return true;
                if (version == Volatile.Read(ref _loadVersion))
                { _snapshot = null; _session = null; _transaction = null; }
                return false;
            }
            bool HasCurrentBeforeRunNavigation() => beforeRunEntry is not null
                && ReferenceEquals(_beforeRunEntry, beforeRunEntry)
                && !cancellationToken.IsCancellationRequested && version == Volatile.Read(ref _loadVersion)
                && Coordinator.IsBeforeRunEntryCurrent(beforeRunEntry);
            async Task<Sr5TableWizardSnapshot?> ReadOpeningAsync(CancellationToken token)
            {
                if (_lane == Sr5TableWizardLane.BeforeRun)
                {
                    await LoadBeforeRunConditionMonitorAsync(beforeRunEntry, version, token);
                    if (token.IsCancellationRequested || !IsCurrent()) return null;
                }
                return await _authority.LoadAsync(_lane, token);
            }
            Sr5TableWizardSnapshot? snapshot;
            try
            {
                snapshot = await Coordinator.ObserveTableWizardOpeningAsync(
                    _lane, ReadOpeningAsync, cancellationToken);
            }
            catch (InvalidOperationException) when (HasCurrentBeforeRunNavigation())
            {
                // A failed shared display read cannot supply wounds or Edge. The navigation
                // bindings contain only the current runner and owner. Each gear destination
                // loads its own Core state, after the pending table operation is checked below.
                _beforeRunConditionMonitor = null;
                snapshot = null;
            }
            // The Core contact read acquires its own owner/record leases. Do not
            // nest it inside the display observation used by the legacy probes.
            if (beforeRunEntry is not null && Coordinator.SupportsRunContactSelection
                && Coordinator.IsBeforeRunEntryCurrent(beforeRunEntry))
            {
                try
                {
                    var contacts = await Coordinator.LoadRunContactsAsync(beforeRunEntry, cancellationToken);
                    if (version == Volatile.Read(ref _loadVersion) && Coordinator.IsBeforeRunEntryCurrent(beforeRunEntry))
                        _beforeRunContacts = contacts;
                }
                catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException) { }
            }
            if (!IsCurrent())
            {
                // A failed section can set the presenter's Error while the saved runner is
                // still current. Only the independent navigation may survive that error.
                if (snapshot is not null || !HasCurrentBeforeRunNavigation()) return;
                _beforeRunConditionMonitor = null;
            }
            Sr5TableWizardCheckpointReadStatus transactionStatus =
                _transactionStore.TryRead(out Sr5TableWizardTransactionJournal? transaction);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            _checkpointReadStatus = transactionStatus;
#endif
            if (transactionStatus == Sr5TableWizardCheckpointReadStatus.Unavailable)
            {
                _snapshot = null;
                _session = null;
                return;
            }
            if (transactionStatus == Sr5TableWizardCheckpointReadStatus.Invalid)
                _notice = Sr5TableWizardCheckpointInvalidationReasons.InvalidCheckpoint;
            _beforeRunJournalReadable = transactionStatus is Sr5TableWizardCheckpointReadStatus.Empty
                or Sr5TableWizardCheckpointReadStatus.Ready;
            if (snapshot is null)
            {
                _snapshot = null;
                _session = null;
                // Keep pending Edge state visible to the independent gear admission.
                // Missing Edge data must not erase or bypass an unresolved operation.
                _transaction = transaction;
                return;
            }

            var recoveryOwner = Coordinator.State.DisplayOwnerContext;
            bool RecoveryObservationCurrent() => recoveryOwner == Coordinator.State.DisplayOwnerContext
                && Coordinator.State.WorkspaceId == snapshot.WorkspaceId
                && Coordinator.State.ContentRevision == snapshot.WorkspaceRevision;
            if (transaction is { CoreRequest: not null }
                && (string.IsNullOrWhiteSpace(transaction.CoreOwnerId)
                    || transaction.CoreOwnerId != Coordinator.State.DisplayOwnerContext?.Owner.NormalizedValue))
            {
                _snapshot = null; _session = null; _transaction = transaction;
                _notice = "Reopen this table operation under its original account owner.";
                return;
            }
            if (transaction is { Phase: Sr5TableWizardTransactionPhase.Applied, CoreRequest: { } completedRequest })
            {
                var receipt = await Coordinator.LookupWizardMutationAsync(completedRequest,cancellationToken,transaction.CoreOwnerId);
                if (cancellationToken.IsCancellationRequested || version != Volatile.Read(ref _loadVersion)) return;
                if (!IsCurrent()) return;
                if (!RecoveryObservationCurrent())
                {
                    _snapshot = null; _session = null; _transaction = transaction;
                    _notice = "The owner or runner changed during receipt recovery. Reopen the original operation.";
                    return;
                }
                if (!receipt.Applied && (transaction.CommittedReceipt is not null || receipt.Outcome != WorkspaceWizardOutcome.Legacy)
                    || transaction.CommittedReceipt is { } committed && receipt.Receipt?.ReceiptDigest != committed.ReceiptDigest)
                {
                    _snapshot = null; _session = null; _transaction = transaction;
                    _notice = "The saved table receipt could not be verified for the current owner and runner.";
                    return;
                }
            }
            if (transaction is { Phase: Sr5TableWizardTransactionPhase.Applying })
            {
                Sr5TableWizardRecoveryObservation observation =
                    Sr5TableWizardTypedTransactionPresenter.Observe(transaction, snapshot, out _);
                // Original-looking state is not proof that an interrupted commit
                // never reached publication. Recover by identity without resending.
                WorkspaceWizardResult? durable = transaction.CoreRequest is { } pending
                    ? await Coordinator.LookupWizardMutationAsync(pending, cancellationToken,transaction.CoreOwnerId) : null;
                if (cancellationToken.IsCancellationRequested || version != Volatile.Read(ref _loadVersion)) return;
                if (!IsCurrent()) return;
                if (!RecoveryObservationCurrent())
                {
                    _snapshot = null; _session = null; _transaction = transaction;
                    _notice = "The owner or runner changed during receipt recovery. Reopen the original operation.";
                    return;
                }
                Sr5TableWizardTransactionJournal? applied;
                if (durable?.Applied == true
                    && _transactionStore.TryRecoverCommitted(transaction, snapshot, durable,
                        transaction.CoreOwnerId, out applied)
                    || observation == Sr5TableWizardRecoveryObservation.Applied
                         && (transaction.CoreRequest is null || durable?.Outcome == WorkspaceWizardOutcome.Legacy)
                         && _transactionStore.TryComplete(transaction, snapshot, out applied))
                {
                    transaction = applied;
                    _notice = "table-wizard-receipt-recovered";
                }
            }

            var session = new Sr5TableWizardSession();
            Sr5TableWizardState state = session.Bind(
                snapshot,
                transaction is { Phase: Sr5TableWizardTransactionPhase.Reviewed }
                    ? transaction.Review
                    : null);
            if (transaction is { Phase: Sr5TableWizardTransactionPhase.Reviewed }
                && !state.Resume.Restored)
            {
                if (_transactionStore.TryDiscardReview(transaction))
                    transaction = null;
                _notice = state.Resume.InvalidationReason
                          ?? Sr5TableWizardCheckpointInvalidationReasons.InvalidCheckpoint;
            }
            else if (state.Resume.Restored)
            {
                _notice = "table-wizard-checkpoint-restored";
            }
            _snapshot = snapshot;
            _snapshotOwner = recoveryContext.DisplayOwnerContext;
            _session = session;
            _transaction = transaction;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Leaving the page cancels read-only authority composition.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (version == Volatile.Read(ref _loadVersion))
            {
                _snapshot = null;
                _session = null;
                _transaction = null;
            }
        }
        finally
        {
            if (version == Volatile.Read(ref _loadVersion))
            {
                _loading = false;
                Refresh();
            }
        }
    }

    private void ClearBeforeRunConditionMonitor()
    {
        _beforeRunConditionMonitor = null;
        _beforeRunIsCurrent = null;
        _beforeRunEntry = null;
        _beforeRunGear = null;
        _beforeRunSustainedSpells = null;
        _beforeRunContacts = null;
        _beforeRunJournalReadable = false;
    }

    private async Task LoadBeforeRunConditionMonitorAsync(CareerSocialEntry? entry, long version, CancellationToken token)
    {
        if (entry is null) return;
        bool IsCurrent() => !token.IsCancellationRequested
            && version == Volatile.Read(ref _loadVersion)
            && Coordinator.IsBeforeRunEntryCurrent(entry);
        if (!IsCurrent()) return;
        CharacterConditionMonitorSection? monitor = null;
        try
        {
            monitor = await Coordinator.LoadBeforeRunConditionMonitorAsync(entry, IsCurrent, token);
        }
        catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
        {
            // A failed read displays unavailable; it grants no condition-edit authority.
        }
        if (!IsCurrent()) return;
        // These are navigation bindings, not catalog or mutation authority.
        // Each destination reads its durable journal and current Core catalog on
        // appearance. Loading them here duplicated those expensive reads and
        // delayed unrelated Before Run actions.
        Sr5BeforeRunGearFrame? gear = Coordinator.SupportsBeforeRunGearEntry
            ? new(entry.Owner, entry.Runner, null, null, null) : null;
        Sr5BeforeRunSustainedSpellFrame? sustained = Coordinator.SupportsBeforeRunSustainedSpells
            ? new(entry.Owner, entry.Runner, null, null, null) : null;
        if (!IsCurrent()) return;
        _beforeRunSustainedSpells = sustained;
        _beforeRunConditionMonitor = monitor;
        _beforeRunIsCurrent = IsCurrent;
        _beforeRunEntry = entry;
        _beforeRunGear = gear;
    }

    private Sr5BeforeRunGearFrame? GetAdmittedBeforeRunGearFrame()
        => !_loading
            && _beforeRunEntry is { } entry
            && _beforeRunJournalReadable && _beforeRunIsCurrent?.Invoke() == true
            && _transaction?.Phase is not (Sr5TableWizardTransactionPhase.Applying or Sr5TableWizardTransactionPhase.Applied)
            && (_session is not null || _transaction is null)
            && Coordinator.IsBeforeRunEntryCurrent(entry)
            && _beforeRunGear is { } gear && Coordinator.IsBeforeRunGearCurrent(gear)
                ? gear : null;

    private CareerSocialEntry? GetAdmittedBeforeRunPurchaseEntry()
        => !_loading && !_savingRunner
            && _beforeRunEntry is { } entry
            && _beforeRunJournalReadable && _beforeRunIsCurrent?.Invoke() == true
            && _transaction is null && HasNoPendingTableTransaction()
            && Coordinator.IsBeforeRunEntryCurrent(entry)
            && Coordinator.IsCareerSocialEntryCurrent(entry)
            && Coordinator.CanEnterCareerGearPurchase
                ? entry : null;

    private void AddBeforeRunPurchaseRoute(CareerSocialEntry? entry)
    {
        if (entry is null) return;
        long appearance = CaptureAppearanceGeneration();
        long version = Volatile.Read(ref _loadVersion);
        bool Current() => IsCurrentAppearanceGeneration(appearance)
            && version == Volatile.Read(ref _loadVersion)
            && ReferenceEquals(GetAdmittedBeforeRunPurchaseEntry(), entry)
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
        _body.Add(NativeTheme.NavigationRow(
            Text("Buy gear"), Text("Choose gear, review its cost, and confirm a purchase."),
            () => Current() ? RunWithConditionalRefreshAsync(async () =>
            {
                if (!Current()) return true;
                // This is the shipping Career shop, including its bound Core catalog,
                // quote, confirmation and uncertain-write recovery. No owned-gear
                // catalog is required to enter it. Appearance reloads Before Run
                // from the saved runner when the shop returns, including after amends.
                await Navigation.PushAsync(new CareerGearPurchasePage(Coordinator, entry));
                return false;
            }) : Task.CompletedTask,
            automationId: "sr5-before-run-purchase-gear"));
    }

    private void AddBeforeRunGearRoute(Sr5BeforeRunGearFrame? gearFrame)
    {
        if (_beforeRunEntry is not { } entry || !_beforeRunJournalReadable
            || _transaction?.Phase is Sr5TableWizardTransactionPhase.Applying
                or Sr5TableWizardTransactionPhase.Applied
            || (_session is null && _transaction is not null)) return;
        Sr5TableWizardSession? session = _session;
        long version = Volatile.Read(ref _loadVersion);
        bool Current() => !_loading && version == Volatile.Read(ref _loadVersion)
            && ReferenceEquals(_session, session) && ReferenceEquals(_beforeRunEntry, entry)
            && _beforeRunJournalReadable && _beforeRunIsCurrent?.Invoke() == true
            && _transaction?.Phase is not (Sr5TableWizardTransactionPhase.Applying
                or Sr5TableWizardTransactionPhase.Applied)
            && Coordinator.IsBeforeRunEntryCurrent(entry)
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

        if (gearFrame is { } gear)
            _body.Add(NativeTheme.NavigationRow(
                Text("Owned gear"), Text("Review equipped gear or check a previous change. Nuyen and Karma stay the same."),
                () => Coordinator.IsBeforeRunGearCurrent(gear)
                    ? OpenAsync(() => new Sr5BeforeRunGearPage(Coordinator, gear)) : Task.CompletedTask,
                automationId: "sr5-before-run-owned-gear"));
        else
            AddStatus(Text("Gear cannot be loaded for this runner."),
                "sr5-before-run-owned-gear-unavailable", NativeTheme.Muted);

        if (_beforeRunGear is { } armorFrame)
            _body.Add(NativeTheme.NavigationRow(Text("Armor"),
                Text("Choose worn armor and review the change before saving."),
                () => Coordinator.IsBeforeRunGearCurrent(armorFrame)
                    ? OpenAsync(() => new Sr5BeforeRunGearPage(Coordinator, armorFrame, showArmor: true))
                    : Task.CompletedTask, automationId: "sr5-before-run-armor"));

        Label cyberwareStatus = NativeTheme.Body(Text("Loading owned cyberware…"), NativeTheme.Muted);
        cyberwareStatus.AutomationId = "sr5-before-run-cyberware-status";
        cyberwareStatus.IsVisible = false;
        _body.Add(NativeTheme.NavigationRow(Text("Modular cyberlimbs"),
            Text("Choose an owned cyberlimb to attach, detach or replace at a connector."),
            () => RunWithConditionalRefreshAsync(async () =>
            {
                if (!Current()) return false;
                cyberwareStatus.Text = Text("Loading owned cyberware…");
                cyberwareStatus.IsVisible = true;
                const string cyberwareTab = "tab-cyberware";
                await Coordinator.SelectTabAsync(cyberwareTab);
                if (!Current()) return false;
                if (Coordinator.State.ActiveCollectionEditor?.Kind != WorkspaceCollectionKind.Cyberware)
                {
                    cyberwareStatus.IsVisible = false;
                    await DisplayAlertAsync(Text("Owned cyberware"), Text("Owned cyberware could not be loaded. Tap Modular cyberlimbs to try again."), Text("OK"));
                    return false;
                }
                await Navigation.PushAsync(new BuildSectionPage(Coordinator, cyberwareTab, Text("Owned cyberware")));
                return false;
            }), automationId: "sr5-before-run-modular-cyberlimbs"));
        _body.Add(cyberwareStatus);

        if (_beforeRunGear is { } loadoutFrame)
            _body.Add(NativeTheme.NavigationRow(Text("Loadout presets"),
                Text("Save, rename, delete or review a preset against current inventory. Check an earlier operation here."),
                () => Coordinator.IsBeforeRunGearCurrent(loadoutFrame)
                    ? OpenAsync(() => new Sr5BeforeRunLoadoutsPage(Coordinator, loadoutFrame)) : Task.CompletedTask,
                automationId: "sr5-before-run-loadouts"));

        if (_beforeRunGear is { } swapFrame)
            _body.Add(NativeTheme.NavigationRow(Text("Mounted weapon swap"),
                Text("Exchange two already-owned weapons between a mount and your inventory."),
                () => Coordinator.IsBeforeRunGearCurrent(swapFrame)
                    ? OpenAsync(() => new Sr5BeforeRunWeaponSwapPage(Coordinator, swapFrame)) : Task.CompletedTask,
                automationId: "sr5-before-run-weapon-swap"));

        if (_beforeRunGear is { } autosoftFrame)
            _body.Add(NativeTheme.NavigationRow(Text("Drone autosoft"),
                Text("Assign, return or swap an owned autosoft. Targeting uses a matching installed weapon."),
                () => Coordinator.IsBeforeRunGearCurrent(autosoftFrame)
                    ? OpenAsync(() => new Sr5BeforeRunAutosoftPage(Coordinator, autosoftFrame)) : Task.CompletedTask,
                automationId: "sr5-before-run-drone-autosoft"));

        if (_beforeRunSustainedSpells is { } sustained)
            _body.Add(NativeTheme.NavigationRow(Text("Sustained spells"),
                Text("Track a spell you are already sustaining, or check a previous registration."),
                () => Coordinator.IsBeforeRunSustainedSpellCurrent(sustained)
                    ? OpenAsync(() => new Sr5BeforeRunSustainedSpellsPage(Coordinator, sustained)) : Task.CompletedTask,
                automationId: "sr5-before-run-sustained-spells"));
        else
            AddStatus(Text("Sustained spell registration cannot be loaded for this runner."),
                "sr5-before-run-sustained-spells-unavailable", NativeTheme.Muted);

        Task OpenAsync(Func<Page> createPage)
            => Current() ? RunWithConditionalRefreshAsync(async () =>
            {
                if (!Current()) return true;
                Page destination = createPage();
                await Navigation.PushAsync(destination);
                // The first appearance can run before PushAsync publishes its stack.
                // Each destination joins its own read and rejects stale completions.
                switch (destination)
                {
                    case Sr5BeforeRunAutosoftPage autosoftPage:
                        await autosoftPage.CompleteInitialNavigationAsync(); break;
                    case Sr5BeforeRunWeaponSwapPage swapPage:
                        await swapPage.CompleteInitialNavigationAsync();
                        break;
                    case Sr5BeforeRunGearPage gearPage:
                        await gearPage.CompleteInitialNavigationAsync(); break;
                    case Sr5BeforeRunLoadoutsPage loadoutsPage:
                        await loadoutsPage.CompleteInitialNavigationAsync(); break;
                    case Sr5BeforeRunSustainedSpellsPage sustainedPage:
                        await sustainedPage.CompleteInitialNavigationAsync(); break;
                }
                // Destination owns its refresh and any typed confirmations.
                return false;
            }) : Task.CompletedTask;
    }

    private void AddRunContactSelectionRoute()
    {
        if (_beforeRunEntry is not { } entry || !Coordinator.SupportsRunContactSelection) return;
        if (_beforeRunContacts is { RequiresSavedRules: true })
        {
            if (Coordinator.IsRunContactsCurrent(entry))
                AddStatus(Sr5BeforeRunContactsPage.SavedRulesNotice, "sr5-before-run-contact-selection-rules", NativeTheme.Muted);
            return;
        }
        long version = _loadVersion;
        long appearance = CaptureAppearanceGeneration();
        bool Current() => !_loading && version == _loadVersion && IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(_beforeRunEntry, entry) && _beforeRunJournalReadable
            && _transaction?.Phase is not (Sr5TableWizardTransactionPhase.Applying or Sr5TableWizardTransactionPhase.Applied)
            && (_session is not null || _transaction is null) && _beforeRunContacts is { RequiresSavedRules: false }
            && Coordinator.IsRunContactsCurrent(entry) && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
        var row = NativeTheme.NavigationRow(Text("Contact selection for this run"),
            Text("Choose contacts for this run, review the complete selection, and confirm the plan."),
            () => Current() ? RunWithConditionalRefreshAsync(async () =>
            {
                if (!Current()) return false;
                var page = new Sr5BeforeRunContactsPage(Coordinator, entry);
                await Navigation.PushAsync(page);
                await page.CompleteInitialNavigationAsync();
                return false;
            }) : Task.CompletedTask, enabled: Current(), automationId: "sr5-before-run-contact-selection-entry");
        _body.Add(row);
        if (_beforeRunContacts is null)
            _body.Add(NativeTheme.Body(Text("Contact selection could not be loaded. Reload the saved runner.")));
    }

    private void AddBeforeRunContactsRoute()
    {
        if (_beforeRunEntry is not { } entry || !_beforeRunJournalReadable
            || _transaction?.Phase is Sr5TableWizardTransactionPhase.Applying
                or Sr5TableWizardTransactionPhase.Applied
            || (_session is null && _transaction is not null)
            || !Coordinator.IsCareerSocialEntryCurrent(entry)) return;
        long version = Volatile.Read(ref _loadVersion);
        long appearance = CaptureAppearanceGeneration();
        Sr5TableWizardSession? session = _session;
        bool Current() => !_loading && version == Volatile.Read(ref _loadVersion)
            && IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(_session, session) && ReferenceEquals(_beforeRunEntry, entry)
            && _beforeRunJournalReadable && _beforeRunIsCurrent?.Invoke() == true
            && _transaction?.Phase is not (Sr5TableWizardTransactionPhase.Applying
                or Sr5TableWizardTransactionPhase.Applied)
            && (_session is not null || _transaction is null)
            && Coordinator.IsBeforeRunEntryCurrent(entry)
            && Coordinator.IsCareerSocialEntryCurrent(entry)
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

        _body.Add(NativeTheme.NavigationRow(Text("Contacts"),
            Text("Review contact details and record changes agreed at your table. Review and confirm before saving."),
            () => Current() ? RunWithConditionalRefreshAsync(async () =>
            {
                if (!Current()) return false;
                // Reuse Contacts' Core quote, durable intent and recovery. Navigation
                // grants no contact mutation, expense or GM decision authority.
                var contacts = new CareerContactsPage(Coordinator, entry);
                await Navigation.PushAsync(contacts);
                await contacts.CompleteInitialNavigationAsync();
                return false;
            }) : Task.CompletedTask,
            automationId: "sr5-before-run-contacts"));
    }

    private void AddNaturalRecoveryRoute()
    {
        var entry = _beforeRunEntry;
        long version = Volatile.Read(ref _loadVersion);
        long appearance = CaptureAppearanceGeneration();
        bool Current() => entry is not null && !_loading && version == Volatile.Read(ref _loadVersion)
            && IsCurrentAppearanceGeneration(appearance) && ReferenceEquals(_beforeRunEntry, entry)
            && _beforeRunJournalReadable && _beforeRunIsCurrent?.Invoke() == true
            && _transaction?.Phase is not (Sr5TableWizardTransactionPhase.Applying or Sr5TableWizardTransactionPhase.Applied)
            && Coordinator.IsNaturalRecoveryEntryCurrent(entry)
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
        var recovery = NativeTheme.SecondaryButton(Text("Natural recovery · Downtime"));
        recovery.AutomationId = "sr5-before-run-natural-recovery";
        recovery.IsEnabled = entry is not null && _beforeRunJournalReadable && _beforeRunIsCurrent?.Invoke() == true
                && _transaction?.Phase is not (Sr5TableWizardTransactionPhase.Applying or Sr5TableWizardTransactionPhase.Applied)
                && Coordinator.IsNaturalRecoveryEntryCurrent(entry);
        recovery.Clicked += async (_, _) =>
        {
            if (!recovery.IsEnabled || !Current()) return;
            recovery.IsEnabled = false;
            try { await Navigation.PushAsync(new Sr5NaturalRecoveryPage(Coordinator)); }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            { if (Current()) { _notice = "Recovery could not be opened. Saved wounds are unchanged."; Refresh(); } }
        };
        _body.Add(recovery);
    }

    private void AddBeforeRunConditionMonitor()
    {
        _body.Add(NativeTheme.FieldLabel(Text("Saved wounds and condition tracks")));
        if (_beforeRunConditionMonitor is not { Created: true } monitor)
        {
            AddStatus(Text("Saved condition tracks are unavailable. No healthy state is assumed."),
                "sr5-before-run-conditions-unavailable", NativeTheme.Muted);
            return;
        }

        // Core supplies current tracks and saved damage. Display admission does
        // not grant damage-edit authority or imply a healing estimate.
        string physical = Text(monitor.PhysicalActsAsCore ? "Core" : "Physical");
        if (monitor.PhysicalTrack > 0 && monitor.PhysicalFilled >= 0 && monitor.PhysicalOverflow >= 0)
            AddStatus(Format("{0} · saved filled boxes: {1} · track size: {2} · overflow capacity: {3}",
                physical, monitor.PhysicalFilled, monitor.PhysicalTrack, monitor.PhysicalOverflow),
                "sr5-before-run-condition-physical", NativeTheme.Text);
        else
            AddStatus(Format("Saved {0} track unavailable: invalid track size, filled boxes, or overflow.", physical),
                "sr5-before-run-condition-physical-unavailable", NativeTheme.Muted);

        string stun = Text(monitor.StunActsAsMatrix ? "Matrix" : "Stun");
        if (monitor.StunTrack > 0 && monitor.StunFilled >= 0 && monitor.StunFilled <= monitor.StunTrack)
            AddStatus(Format("{0} · saved filled boxes: {1} · track size: {2}",
                stun, monitor.StunFilled, monitor.StunTrack),
                "sr5-before-run-condition-stun", NativeTheme.Text);
        else
            AddStatus(Format("Saved {0} track unavailable: invalid track size or filled boxes.", stun),
                "sr5-before-run-condition-stun-unavailable", NativeTheme.Muted);
    }

    private bool MatchesCurrent(Sr5TableWizardSnapshot snapshot)
        => Coordinator.State.Profile?.Created == true
           && Sr5CareerWizardCatalog.IsSr5CareerRunner(
               true,
               Coordinator.State.Rules?.GameEdition)
           && Coordinator.State.WorkspaceId == snapshot.WorkspaceId
           && Coordinator.State.ContentRevision == snapshot.WorkspaceRevision
           && Coordinator.State.SavedRevision == snapshot.WorkspaceRevision
           && !Coordinator.State.IsDirty;

    private void AddStatus(string text, string automationId, Color color)
    {
        Label label = NativeTheme.Body(text, color);
        label.AutomationId = automationId;
        _body.Add(NativeTheme.Card(label));
    }

    private void AddCapabilityScope(VerticalStackLayout technicalDetails, IReadOnlyList<Sr5CareerRunCapability> capabilities)
    {
        VerticalStackLayout card = new() { Spacing = 5 };
        card.Add(NativeTheme.Eyebrow(Text("Supported actions")));
        foreach (Sr5CareerRunCapability capability in capabilities)
        {
            Sr5CareerRunCapabilityStatus effectiveStatus = capability.Id switch
            {
                "before-run-edge" when _session is null || _snapshot is null
                    || !MatchesCurrent(_session.State.Snapshot)
                    || _transaction?.Phase is Sr5TableWizardTransactionPhase.Applying or Sr5TableWizardTransactionPhase.Applied
                    || !_session.State.Snapshot.Actions.Any(action => action.Identity.Kind is
                        Sr5TableWizardActionKind.SpendEdge or Sr5TableWizardActionKind.RegainEdge)
                    => Sr5CareerRunCapabilityStatus.Unavailable,
                "before-run-wounds" when _beforeRunConditionMonitor is not { Created: true }
                    => Sr5CareerRunCapabilityStatus.Unavailable,
                "before-run-natural-recovery" when _beforeRunEntry is not { } entry
                    || !_beforeRunJournalReadable || _beforeRunIsCurrent?.Invoke() != true
                    || _transaction?.Phase is Sr5TableWizardTransactionPhase.Applying or Sr5TableWizardTransactionPhase.Applied
                    || !Coordinator.IsNaturalRecoveryEntryCurrent(entry)
                    => Sr5CareerRunCapabilityStatus.Unavailable,
                _ => capability.Status
            };
            // Navigation frames deliberately defer the catalog read to the destination.
            // Describe that pending check without declaring mutation eligibility here.
            string? deferredCheck = capability.Id switch
            {
                "before-run-loadout" when _beforeRunGear is { Catalog: null, Blocker: null, Retained: null }
                    => Text("Check in Loadout presets"),
                "before-run-sustained-spells" when _beforeRunSustainedSpells is { Catalog: null, Blocker: null, Retained: null }
                    => Text("Check in Sustained spells"),
                _ => null
            };
            string status = deferredCheck ?? (effectiveStatus switch
            {
                Sr5CareerRunCapabilityStatus.Available => Text("available"),
                Sr5CareerRunCapabilityStatus.ReadOnly => Text("read-only"),
                Sr5CareerRunCapabilityStatus.Unavailable => Text("unavailable"),
                _ => throw new ArgumentOutOfRangeException()
            });
            string authority = capability.Id switch
            {
                "before-run-contacts" when _beforeRunContacts is { RequiresSavedRules: true } => Sr5BeforeRunContactsPage.SavedRulesNotice,
                _ when deferredCheck is not null => Text("Core checks supported changes when you open this route. Opening it makes no change."),
                _ => capability.Authority
            };
            Label row = NativeTheme.Body(
                Format("{0} · {1} · {2}", capability.Label, status, authority),
                deferredCheck is null && effectiveStatus == Sr5CareerRunCapabilityStatus.Unavailable
                    ? NativeTheme.Danger
                    : NativeTheme.Muted);
            row.AutomationId = "sr5-table-capability-" + capability.Id;
            card.Add(row);
        }
        View border = NativeTheme.Card(card);
        border.AutomationId = "sr5-table-capability-scope";
        technicalDetails.Add(border);
    }

    private void AddCommittedReceipt(WorkspaceWizardReceipt receipt)
    {
        VerticalStackLayout card = new() { Spacing = 8 };
        card.Add(NativeTheme.Eyebrow(Text("Verified receipt")));
        card.Add(NativeTheme.Body(Text(_snapshot!.WorkspaceRevision > receipt.CommittedRevision
            ? "Earlier table action saved. Your runner has later saved changes; this receipt describes the earlier action."
            : "Table action saved. This receipt confirms the saved operation.")));
        AddReceiptAcknowledgement(card);
    }

    private void AddReceipt(Sr5TableWizardTransactionReceipt receipt)
    {
        VerticalStackLayout card = new() { Spacing = 8 };
        card.Add(NativeTheme.Eyebrow(Text("Verified receipt")));
        card.Add(NativeTheme.Body(Format(
            "{0} · revision {1} → {2}",
            receipt.ActionId,
            receipt.ExpectedWorkspaceRevision,
            receipt.AppliedWorkspaceRevision)));
        Label digest = NativeTheme.Body(
            Format("Receipt {0}", ShortDigest(receipt.ReceiptDigest)),
            NativeTheme.Muted);
        digest.AutomationId = "sr5-table-wizard-receipt-digest";
        card.Add(digest);
        if (_snapshot!.WorkspaceRevision > receipt.AppliedWorkspaceRevision)
            card.Add(NativeTheme.Body(Text("Earlier table action saved. Your runner has later saved changes; this receipt describes the earlier action.")));
        AddReceiptAcknowledgement(card);
    }

    private void AddReceiptAcknowledgement(VerticalStackLayout card)
    {
        Button acknowledge = NativeTheme.PrimaryButton(Text("Acknowledge receipt"));
        acknowledge.AutomationId = "sr5-table-wizard-receipt-acknowledge";
        acknowledge.Clicked += (_, _) =>
        {
            if (_transaction is { } current
                && _snapshot is { } displayed && Coordinator.State.DisplayOwnerContext == _snapshotOwner
                && Coordinator.State.WorkspaceId == displayed.WorkspaceId
                && Coordinator.State.ContentRevision == displayed.WorkspaceRevision
                && _transactionStore.TryClearApplied(current))
            {
                _transaction = null;
                _notice = null;
                Refresh();
            }
        };
        card.Add(acknowledge);
        View border = NativeTheme.Card(card);
        border.AutomationId = "sr5-table-wizard-receipt";
        _body.Add(border);
    }

    private static string ActionDetail(Sr5TableWizardActionState action)
        => action.Identity.Kind switch
        {
            Sr5TableWizardActionKind.SpendEdge or Sr5TableWizardActionKind.RegainEdge =>
                Format(
                    "Edge used {0} → {1}",
                    action.EdgeUsedBefore,
                    action.EdgeUsedAfter),
            Sr5TableWizardActionKind.FireWeapon when action.WeaponPlan is { } plan =>
                Format(
                    "{0} rounds · ammo {1} → {2}{3}",
                    plan.RoundsConsumed,
                    checked(plan.NewAmmoRemaining + plan.RoundsConsumed),
                    plan.NewAmmoRemaining,
                    plan.RequiresPartialConfirmation ? Text(" · shortened burst") : string.Empty),
            _ => throw new InvalidOperationException("Unknown SR5 table action detail.")
        };

    private static string NoticeMessage(string notice)
        => notice switch
        {
            "table-wizard-checkpoint-restored" =>
                Text("The exact reviewed action was restored. Confirm it again before saving."),
            "table-wizard-applying-not-observed" =>
                Text("The previous confirmation did not change the runner. Its exact quote returned to review."),
            "table-wizard-receipt-recovered" =>
                Text("The previous confirmation was observed after restart and its exact receipt was recovered."),
            Sr5TableWizardCheckpointInvalidationReasons.WorkspaceRevisionChanged =>
                Text("The runner revision changed, so the saved table review was discarded."),
            Sr5TableWizardCheckpointInvalidationReasons.SnapshotChanged =>
                Text("Edge, ammunition, modes, or table authority changed; the saved review was discarded."),
            Sr5TableWizardCheckpointInvalidationReasons.ActionUnavailable =>
                Text("The reviewed table action is no longer available and was discarded."),
            Sr5TableWizardCheckpointInvalidationReasons.LaneChanged =>
                Text("The saved review belonged to another table lane and was discarded."),
            Sr5TableWizardCheckpointInvalidationReasons.WorkspaceChanged =>
                Text("The saved review belonged to another runner and was discarded."),
            _ => Text("An invalid table review draft was discarded.")
        };

    internal static string ModeLabel(CharacterWeaponFireMode mode)
        => mode switch
        {
            CharacterWeaponFireMode.SingleShot => Text("Single Shot"),
            CharacterWeaponFireMode.ShortBurst => Text("Short Burst"),
            CharacterWeaponFireMode.LongBurst => Text("Long Burst"),
            CharacterWeaponFireMode.FullBurst => Text("Full Burst"),
            CharacterWeaponFireMode.SuppressiveFire => Text("Suppressive Fire"),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
        };

    internal static string ShortDigest(string value)
        => value.Length <= 19 ? value : value[..19] + "…";
}

public sealed class Sr5TableWizardQuotePage : NativePageBase
{
    private readonly Sr5TableWizardSession _session;
    private readonly Sr5TableWizardState _quotedState;
    private readonly long _quoteActivation;
    private readonly Chummer.Application.Owners.OwnerContextStamp? _quoteOwner;
    private readonly Sr5TableWizardTransactionStore _transactionStore;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };

    public Sr5TableWizardQuotePage(
        RunnerSessionCoordinator coordinator,
        Sr5TableWizardSession session,
        Sr5TableWizardTransactionStore transactionStore) : base(coordinator)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _transactionStore = transactionStore ?? throw new ArgumentNullException(nameof(transactionStore));
        _quotedState = _session.State;
        _quoteOwner = coordinator.State.DisplayOwnerContext;
        _quoteActivation = coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
        if (_quotedState.SelectedAction is null)
            throw new ArgumentException("Quote requires an exact selected table action.", nameof(session));
        Title = Text("Exact table quote");
        AutomationId = "sr5-table-wizard-quote";
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        _body.Clear();
        if (!IsOriginalQuote())
        {
            _body.Add(NativeTheme.Body(Text("Reopen Playtime and request a current quote.")));
            return;
        }
        Sr5TableWizardActionState quote = _quotedState.SelectedAction!;
        _body.Add(NativeTheme.Eyebrow(Text("Configure → quote")));
        _body.Add(NativeTheme.Title(Sr5TableWizardReviewPage.TitleFor(quote)));
        _body.Add(NativeTheme.Card(NativeTheme.Body(
            Sr5TableWizardReviewPage.ReviewDetail(quote))));

        VerticalStackLayout facts = new() { Spacing = 6 };
        facts.Add(NativeTheme.FieldLabel(Text("Exact authority facts")));
        facts.Add(NativeTheme.Body(quote.Identity.Kind switch
        {
            Sr5TableWizardActionKind.SpendEdge =>
                Text("Resource cost: 1 point of current Edge use. Karma: 0. Nuyen: 0."),
            Sr5TableWizardActionKind.RegainEdge =>
                Text("Resource change: restore 1 used Edge. Karma: 0. Nuyen: 0."),
            Sr5TableWizardActionKind.FireWeapon when quote.WeaponPlan is { } plan =>
                Format("Resource cost: {0} rounds from the bound active clip. Karma: 0. Nuyen: 0.", plan.RoundsConsumed),
            _ => throw new InvalidOperationException("Unknown typed table quote.")
        }));
        facts.Add(NativeTheme.Body(
            Text("Prerequisites: the exact saved runner revision and this listed typed action must remain available."),
            NativeTheme.Muted));
        facts.Add(NativeTheme.Body(
            Text("Elapsed in-game time: not supplied by this typed table leaf; no duration is invented."),
            NativeTheme.Muted));
        View quoteCard = NativeTheme.Card(facts);
        quoteCard.AutomationId = "sr5-table-wizard-quote-facts";
        _body.Add(quoteCard);

        Button review = NativeTheme.PrimaryButton(Text("Review exact diff"));
        review.AutomationId = "sr5-table-wizard-open-review";
        long appearance = CaptureAppearanceGeneration();
        review.Clicked += async (_, _) =>
        {
            // Saving a review replaces the previous draft, even before Confirm.
            if (IsCurrentAppearanceGeneration(appearance) && _body.Children.Contains(review) && IsQuoteOnTop())
                await RunWithConditionalRefreshAsync(OpenReviewAsync);
        };
        _body.Add(review);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        Api36ProofStatePublisher.TryPublishTableWizard(
            this,
            Coordinator,
            PhoneShellRoutes.Runner,
            _session.State.Snapshot.Lane,
            "quote-ready",
            settled: true,
            checkpointReadStatus: Sr5TableWizardCheckpointReadStatus.Empty,
            session: _session,
            transaction: null,
            statusCode: null);
#endif
    }

    private bool IsQuoteOnTop() => Navigation.ModalStack.Count == 0
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private bool IsOriginalQuote()
    {
        CharacterOverviewState runner = Coordinator.State;
        Sr5TableWizardSnapshot snapshot = _quotedState.Snapshot;
        return ReferenceEquals(_session.State, _quotedState)
            && Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == _quoteActivation
            && runner.DisplayOwnerContext == _quoteOwner && runner.Session.OwnerContext == _quoteOwner
            && runner.Session.ActiveWorkspaceId == snapshot.WorkspaceId && runner.WorkspaceId == snapshot.WorkspaceId
            && runner.ContentRevision == snapshot.WorkspaceRevision && runner.SavedRevision == snapshot.WorkspaceRevision
            && !runner.IsDirty;
    }

    private async Task<bool> OpenReviewAsync()
    {
        if (!IsQuoteOnTop()) return false;
        if (!IsOriginalQuote())
        {
            await DisplayAlertAsync(
                Text("Runner changed"),
                Text("Reopen Playtime and request a current quote."),
                Text("OK"));
            return true;
        }
        if (!_transactionStore.TryWriteReview(
                _session,
                Guid.NewGuid(),
                Guid.NewGuid(),
                out Sr5TableWizardTransactionJournal? review, _quoteOwner?.Owner.NormalizedValue))
        {
            await DisplayAlertAsync(
                Text("Review unavailable"),
                Text("The exact quote was not opened because its durable review could not be saved and verified."),
                Text("OK"));
            return true;
        }
        await Navigation.PushAsync(new Sr5TableWizardReviewPage(
            Coordinator,
            _session,
            _transactionStore,
            review!));
        // The review page owns the next visual and proof state. Rebuilding this
        // disappeared quote page after PushAsync would publish `quote-ready`
        // over the review page's `review-ready` authority.
        return false;
    }
}

public sealed class Sr5TableWizardReviewPage : NativePageBase
{
    private readonly Sr5TableWizardSession _session;
    private readonly long _reviewActivation;
    private readonly Chummer.Application.Owners.OwnerContextStamp? _reviewOwner;
    private readonly Sr5TableWizardTransactionStore _transactionStore;
    private Sr5TableWizardTransactionJournal _transaction;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private readonly Button _confirm;
    private readonly Label _savingStatus = NativeTheme.Body(Text("Saving runner…"), NativeTheme.Muted);
    private bool _confirmationAttempted;
    private long _savingAppearance;

    public Sr5TableWizardReviewPage(
        RunnerSessionCoordinator coordinator,
        Sr5TableWizardSession session,
        Sr5TableWizardTransactionStore transactionStore,
        Sr5TableWizardTransactionJournal transaction) : base(coordinator)
    {
        _reviewOwner = coordinator.State.DisplayOwnerContext;
        _reviewActivation = coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _transactionStore = transactionStore ?? throw new ArgumentNullException(nameof(transactionStore));
        _transaction = transaction ?? throw new ArgumentNullException(nameof(transaction));
        if (_session.State.SelectedAction is null
            || !_transaction.IsExact()
            || _transaction.Phase != Sr5TableWizardTransactionPhase.Reviewed
            || _transaction.Quote != _session.State.SelectedAction)
            throw new ArgumentException("Review requires an exact selected table action.", nameof(session));
        Title = Text("Review table action");
        AutomationId = _session.State.Snapshot.Lane == Sr5TableWizardLane.BeforeRun
            ? Sr5CareerWizardRoutes.BeforeRunReview
            : Sr5CareerWizardRoutes.PlaytimeReview;
        _confirm = NativeTheme.PrimaryButton(Text("Confirm and save exact action"));
        _confirm.AutomationId = "sr5-table-wizard-confirm";
        _confirm.Clicked += async (_, _) =>
        {
            if (IsReviewOnTop()) await RunWithConditionalRefreshAsync(ConfirmAsync);
        };
        _savingStatus.AutomationId = "sr5-table-wizard-saving";
        _savingStatus.IsVisible = false;
        Content = new ScrollView { Content = _body };
    }

    protected override void OnDisappearing()
    {
        _savingAppearance = 0;
        _savingStatus.IsVisible = false;
        _confirm.IsEnabled = false;
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        _body.Clear();
        Sr5TableWizardState state = _session.State;
        Sr5TableWizardActionState selected = state.SelectedAction
            ?? throw new InvalidOperationException("The reviewed table action disappeared.");
        bool current = MatchesCurrent(state.Snapshot) && _reviewOwner == Coordinator.State.DisplayOwnerContext
            && Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == _reviewActivation;

        _body.Add(NativeTheme.Eyebrow(Text("Digest-bound review")));
        _body.Add(NativeTheme.Title(TitleFor(selected)));
        if (selected.Identity.Kind == Sr5TableWizardActionKind.FireWeapon)
            _body.Add(NativeTheme.FieldLabel(selected.DisplayName));
        _body.Add(NativeTheme.Card(NativeTheme.Body(ReviewDetail(selected))));
        Label identity = NativeTheme.Body(
            Format(
                "Action {0} · target {1} · review {2}",
                selected.Identity.ActionId,
                Sr5TableWizardPage.ShortDigest(selected.Identity.TargetRevision),
                Sr5TableWizardPage.ShortDigest(selected.Identity.ActionDigest)),
            NativeTheme.Muted);
        identity.AutomationId = "sr5-table-wizard-review-identity";
        _body.Add(NativeTheme.Card(identity));

        if (!current)
        {
            Label stale = NativeTheme.Body(
                Text("The runner changed after review. This action cannot be saved."),
                NativeTheme.Danger);
            stale.AutomationId = "sr5-table-wizard-review-stale";
            _body.Add(NativeTheme.Card(stale));
        }
        bool saving = IsCurrentAppearanceGeneration(_savingAppearance)
            && _reviewOwner == Coordinator.State.DisplayOwnerContext;
        _savingStatus.IsVisible = saving;
        _body.Add(_savingStatus);
        _confirm.IsEnabled = current && state.CanConfirm && !_confirmationAttempted
            && _transaction.Phase == Sr5TableWizardTransactionPhase.Reviewed;
        _body.Add(_confirm);
        _body.Add(NativeTheme.Body(
            Text("Confirming does not use a generic editor. It sends the exact typed request through the existing revision-checked save boundary."),
            NativeTheme.Muted));
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        PublishApi36ProofState(!current ? "stale" : _confirmationAttempted
            ? _transaction.Phase == Sr5TableWizardTransactionPhase.Applied ? "applied" : "applying"
            : "review-ready", settled: !saving);
#endif
    }

    // Navigation can cover this review before MAUI delivers OnDisappearing.
    private bool IsReviewOnTop() => Navigation.ModalStack.Count == 0
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private async Task<bool> ConfirmAsync()
    {
        // A failed admission readback can still have persisted Applying. This page
        // must never reuse that review, even after disappearance and reappearance.
        if (_confirmationAttempted) return false;
        long appearance = CaptureAppearanceGeneration();
        RunnerSessionCoordinator coordinator = Coordinator;
        CharacterOverviewState issuingRunner = coordinator.State;
        Sr5TableWizardSession session = _session;
        Sr5TableWizardState state = session.State;
        Sr5TableWizardTransactionStore store = _transactionStore;
        Sr5TableWizardTransactionJournal reviewed = _transaction;
        Sr5TableWizardTransactionJournal journal = reviewed;

        bool Current() => IsCurrentAppearanceGeneration(appearance) && IsReviewOnTop()
            && ReferenceEquals(Coordinator, coordinator)
            && coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == _reviewActivation
            && _reviewOwner == issuingRunner.DisplayOwnerContext
            && issuingRunner.Session.OwnerContext == _reviewOwner
            && issuingRunner.Session.ActiveWorkspaceId == state.Snapshot.WorkspaceId
            && coordinator.State.DisplayOwnerContext == _reviewOwner
            && coordinator.State.Session.OwnerContext == issuingRunner.Session.OwnerContext
            && coordinator.State.Session.ActiveWorkspaceId == issuingRunner.Session.ActiveWorkspaceId
            && coordinator.State.WorkspaceId == state.Snapshot.WorkspaceId
            && ReferenceEquals(_session, session) && ReferenceEquals(session.State, state)
            && ReferenceEquals(_transaction, journal)
            && journal.TransactionId == reviewed.TransactionId
            && journal.CoreRequest == reviewed.CoreRequest
            && (reviewed.CoreRequest is null || reviewed.CoreOwnerId == _reviewOwner?.Owner.NormalizedValue);

        bool ReadyToDispatch() => Current() && MatchesCurrent(state.Snapshot)
            && Equals(coordinator.State.Session, issuingRunner.Session);

        if (!Current()) return false;
        Sr5TableWizardActionState selected = state.SelectedAction
            ?? throw new InvalidOperationException("Choose an exact table action first.");
        if (!ReadyToDispatch() || !state.CanConfirm
            || reviewed.Phase != Sr5TableWizardTransactionPhase.Reviewed || reviewed.Quote != selected)
        {
            await DisplayAlertAsync(
                Text("Runner changed"),
                Text("Reopen the table wizard and review the current runner revision."),
                Text("OK"));
            return Current();
        }

        Sr5TableWizardTransactionJournal? undispatched = null;
        _confirmationAttempted = true;
        _confirm.IsEnabled = false;
        _savingAppearance = appearance;
        _savingStatus.IsVisible = true;
        try
        {
            // Capture the exact typed request on the UI thread, before any wait.
            CareerWeaponFireRequest? weaponRequest = selected.Identity.Kind == Sr5TableWizardActionKind.FireWeapon
                ? session.CreateWeaponRequest(confirmed: true) : null;
            CareerEdgeUseEditRequest? edgeRequest = weaponRequest is null
                ? session.CreateEdgeRequest(confirmed: true) : null;
            if (reviewed.CoreRequest is { } reviewedRequest
                && Sr5TableWizardTypedTransactionPresenter.CreateReview(session, reviewed.OwnerId,
                    reviewed.TransactionId, reviewed.Version, reviewed.CoreOwnerId).CoreRequest != reviewedRequest)
            {
                await DisplayAlertAsync(Text("Runner changed"),
                    Text("Reopen the table wizard and review the current action."), Text("OK"));
                return Current();
            }
            await Task.Yield();
            if (!ReadyToDispatch()) return false;

            var admission = await Task.Run(() =>
            {
                bool admitted = store.TryBeginApplying(reviewed, out var claimedJournal);
                return (Admitted: admitted, Journal: claimedJournal);
            });
            if (admission.Admitted)
                undispatched = admission.Journal;
            // Retain even an unverified Applying write for the original operation.
            // This changes no controls and never replaces another journal.
            if (admission.Journal is { } claimed && ReferenceEquals(_transaction, reviewed))
                _transaction = journal = claimed;
            if (!ReadyToDispatch()) return false;
            if (!admission.Admitted || admission.Journal is null)
            {
                await DisplayAlertAsync(
                    Text("Confirmation already claimed"),
                    Text("This exact review is stale, already applying, or already has a receipt. Reopen Playtime to recover it."),
                    Text("OK"));
                return Current();
            }
            Sr5TableWizardTransactionJournal applying = admission.Journal;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            PublishApi36ProofState("applying", settled: false);
#endif
            // No await separates the final appearance/owner/session/revision check
            // from dispatch. The pool only receives the captured store and journal.
            if (!ReadyToDispatch()) return false;
            coordinator.ResetWizardMutationObservation();
            // The coordinator owns all outcomes once invoked, even if it throws.
            undispatched = null;
            if (weaponRequest is not null)
                await coordinator.ApplyCareerWeaponFireAsync(weaponRequest);
            else
                await coordinator.ApplyCareerEdgeUseEditAsync(edgeRequest!);

            if (!Current()) return false;
            if (coordinator.LastWizardMutationResult is { Outcome: WorkspaceWizardOutcome.Rejected }
                || !coordinator.WizardMutationDispatched && coordinator.State.Error is not null)
            {
                // Admission is already durable or uncertain. Rejection must not
                // reopen this journal for another confirmation of the same request.
                await DisplayAlertAsync(Text("Action not applied"),
                    Text("Keep this operation for read-only receipt recovery before another confirmation."), Text("OK"));
                return Current();
            }

            Sr5TableWizardSnapshot? observed = null;
            if (coordinator.State.Error is null
                && coordinator.State.ContentRevision == state.Snapshot.WorkspaceRevision + 1)
            {
                observed = await new RunnerSessionSr5TableWizardPhoneAuthority(coordinator)
                    .LoadAsync(state.Snapshot.Lane, CancellationToken.None);
            }
            if (!Current()) return false;
            WorkspaceWizardResult? durable = applying.CoreRequest is { } pending
                && applying.CoreOwnerId == _reviewOwner?.Owner.NormalizedValue
                ? await coordinator.LookupWizardMutationAsync(pending, CancellationToken.None, applying.CoreOwnerId) : null;
            if (!Current()) return false;
            if (applying.CoreRequest is not null && durable?.Applied != true && durable?.Outcome != WorkspaceWizardOutcome.Legacy
                || observed is null || !MatchesCurrent(observed))
            {
                await DisplayAlertAsync(
                    Text("Save not verified"),
                    Text("The save result has not been verified. Keep this review and reopen the runner to recover it."),
                    Text("OK"));
                return Current();
            }

            // Receipt persistence can block on the same backend as admission.
            Sr5TableWizardSnapshot verified = observed;
            var completion = await Task.Run(() =>
            {
                bool completed = store.TryComplete(applying, verified, out var applied);
                return (Completed: completed, Journal: applied);
            });
            if (!Current() || !MatchesCurrent(verified)) return false;
            if (!completion.Completed || completion.Journal is null)
            {
                await DisplayAlertAsync(
                    Text("Save not verified"),
                    Text("The save result has not been verified. Keep this review and reopen the runner to recover it."),
                    Text("OK"));
                return Current();
            }

            _transaction = journal = completion.Journal;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            PublishApi36ProofState("applied", settled: true);
#endif
            await DisplayAlertAsync(
                Text("Table action saved"),
                Format(
                    "Verified runner revision {0}. Receipt {1}.",
                    journal.Receipt!.AppliedWorkspaceRevision,
                    Sr5TableWizardPage.ShortDigest(journal.Receipt.ReceiptDigest)),
                Text("OK"));
            if (!Current() || !MatchesCurrent(verified)) return false;
            await ReturnToOwningLaneAsync();
            // The lane owns final receipt rendering; this review has disappeared.
            return false;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!Current()) return false;
            // Neither an exception nor the coordinator's mutable dispatch flag
            // proves that a claimed journal is safe to return to Reviewed.
            await DisplayAlertAsync(Text("Action not verified"),
                Text("Keep this operation for read-only receipt recovery before another confirmation."), Text("OK"));
            return Current();
        }
        finally
        {
            if (undispatched is { } originalClaim)
            {
                // A verified claim outlived its review before dispatch. Compare
                // the entire versioned journal under the store lock. Never retry
                // an uncertain write or release another operation's claim.
                await Task.Run(() => store.TryReturnToReview(originalClaim, out _));
            }
            if (_savingAppearance == appearance)
            {
                _savingAppearance = 0;
                _savingStatus.IsVisible = false;
            }
        }
    }

    private async Task ReturnToOwningLaneAsync()
    {
        INavigation navigation = Navigation;
        Page[] navigationStack = navigation.NavigationStack.ToArray();
        string expectedLaneRoute = _session.State.Snapshot.Lane == Sr5TableWizardLane.BeforeRun
            ? Sr5CareerWizardRoutes.BeforeRun
            : Sr5CareerWizardRoutes.Playtime;
        bool IsOwningLane(Page page)
            => page is Sr5TableWizardPage lanePage
               && lanePage.Lane == _session.State.Snapshot.Lane
               && string.Equals(
                   lanePage.AutomationId,
                   expectedLaneRoute,
                   StringComparison.Ordinal);

        int quoteCount = navigationStack.Count(static page =>
            page is Sr5TableWizardQuotePage);
        if (navigationStack.Length < 2
            || !ReferenceEquals(navigationStack[^1], this)
            || navigationStack.Count(IsOwningLane) != 1
            || quoteCount > 1)
        {
            throw new InvalidOperationException(
                "The saved table action could not return through an exact unique lane stack.");
        }

        if (navigationStack[^2] is Sr5TableWizardQuotePage quotePage)
        {
            if (quoteCount != 1
                || navigationStack.Length < 3
                || !IsOwningLane(navigationStack[^3]))
            {
                throw new InvalidOperationException(
                    "The saved table action could not return through its exact quote and lane.");
            }
            navigation.RemovePage(quotePage);
        }
        else if (quoteCount != 0 || !IsOwningLane(navigationStack[^2]))
        {
            throw new InvalidOperationException(
                "The saved table action could not return to its exact resumed lane.");
        }

        Page[] preparedStack = navigation.NavigationStack.ToArray();
        if (preparedStack.Length < 2
            || !ReferenceEquals(preparedStack[^1], this)
            || !IsOwningLane(preparedStack[^2])
            || preparedStack.Any(static page => page is Sr5TableWizardQuotePage))
        {
            throw new InvalidOperationException(
                "The saved table action return stack changed before navigation completed.");
        }

        await navigation.PopAsync();
    }

    private bool MatchesCurrent(Sr5TableWizardSnapshot snapshot)
        => Coordinator.State.Profile?.Created == true
           && Sr5CareerWizardCatalog.IsSr5CareerRunner(
               true,
               Coordinator.State.Rules?.GameEdition)
           && Coordinator.State.WorkspaceId == snapshot.WorkspaceId
           && Coordinator.State.ContentRevision == snapshot.WorkspaceRevision
           && Coordinator.State.SavedRevision == snapshot.WorkspaceRevision
           && !Coordinator.State.IsDirty;

#if CHUMMER_API36_PROOF_INSTRUMENTATION
    private void PublishApi36ProofState(string stage, bool settled)
        => Api36ProofStatePublisher.TryPublishTableWizard(
            this,
            Coordinator,
            PhoneShellRoutes.Runner,
            _session.State.Snapshot.Lane,
            stage,
            settled,
            Sr5TableWizardCheckpointReadStatus.Ready,
            _session,
            _transaction,
            statusCode: null);
#endif

    internal static string TitleFor(Sr5TableWizardActionState action)
        => action.Identity.Kind switch
        {
            Sr5TableWizardActionKind.SpendEdge => Text("Spend 1 Edge"),
            Sr5TableWizardActionKind.RegainEdge => Text("Regain 1 Edge"),
            Sr5TableWizardActionKind.FireWeapon when action.Identity.FireMode is { } mode
                => Format("Fire · {0}", Sr5TableWizardPage.ModeLabel(mode)),
            _ => throw new InvalidOperationException("Unknown reviewed table action.")
        };

    internal static string ReviewDetail(Sr5TableWizardActionState action)
        => action.Identity.Kind switch
        {
            Sr5TableWizardActionKind.SpendEdge or Sr5TableWizardActionKind.RegainEdge =>
                Format(
                    "Saved EdgeUsed changes by exactly one: {0} → {1}.",
                    action.EdgeUsedBefore,
                    action.EdgeUsedAfter),
            Sr5TableWizardActionKind.FireWeapon when action.WeaponPlan is { } plan =>
                Format(
                    "Consume {0} rounds from active clip {1}. Ammunition changes {2} → {3}.{4}",
                    plan.RoundsConsumed,
                    action.Identity.AmmoSlot,
                    checked(plan.NewAmmoRemaining + plan.RoundsConsumed),
                    plan.NewAmmoRemaining,
                    plan.RequiresPartialConfirmation
                        ? Text(" This confirms Chummer5's shortened burst using all remaining rounds.")
                        : string.Empty),
            _ => throw new InvalidOperationException("Unknown reviewed table action detail.")
        };
}

internal sealed class PreferencesSr5TableWizardCheckpointBackend :
    ISr5TableWizardCheckpointBackend
{
    private readonly string _storageKey;

    public PreferencesSr5TableWizardCheckpointBackend(Sr5TableWizardLane lane)
    {
        _storageKey = lane switch
        {
            Sr5TableWizardLane.BeforeRun =>
                "chummer.android.sr5-before-run.review.v1",
            Sr5TableWizardLane.Playtime =>
                "chummer.android.sr5-playtime.review.v1",
            _ => throw new ArgumentOutOfRangeException(nameof(lane))
        };
    }

    public string Read() => Preferences.Default.Get(_storageKey, string.Empty);
    public void Write(string payload) => Preferences.Default.Set(_storageKey, payload);
    public void Remove() => Preferences.Default.Remove(_storageKey);
}
