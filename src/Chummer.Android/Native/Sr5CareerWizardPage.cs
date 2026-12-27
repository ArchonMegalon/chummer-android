using Chummer.Presentation.Overview;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;

namespace Chummer.Android.Native;

/// <summary>
/// Native phone renderer for the renderer-neutral Presentation Career chooser. This page owns
/// only action-family navigation; each destination keeps its existing typed authority boundary.
/// </summary>
public sealed class Sr5CareerWizardPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    // This is a runner selection, not a source/quote/eligibility snapshot.
    private CareerSocialEntry? _navigation;
    private CancellationTokenSource? _loadLifetime;
    private string? _afterRunEntryBlocker;
    private long _loadVersion;
    private bool _loading;
    private bool _preparingAfterRun;

    public Sr5CareerWizardPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = WizardStrings.Get("Career.PageTitle", "SR5 Career");
        AutomationId = Sr5CareerWizardRoutes.Hub;
        Content = new ScrollView { Content = _body };
    }

    protected override async Task PrepareForAppearanceRefreshAsync(
        CancellationToken cancellationToken)
    {
        _loadLifetime?.Cancel();
        _loadLifetime?.Dispose();
        _loadLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _preparingAfterRun = false;
        await LoadLatestAsync(_loadLifetime.Token);
        cancellationToken.ThrowIfCancellationRequested();
    }

    protected override void OnDisappearing()
    {
        _loadLifetime?.Cancel();
        _loadLifetime?.Dispose();
        _loadLifetime = null;
        Interlocked.Increment(ref _loadVersion);
        _loading = false;
        _preparingAfterRun = false;
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        if (_navigation is not null && !Coordinator.IsSr5CareerWizardNavigationCurrent(_navigation))
        {
            _navigation = null;
            ScheduleReload();
        }

        _body.Clear();
        _body.Add(NativeTheme.Eyebrow(WizardStrings.Get("Career.Eyebrow", "Shadowrun Fifth Edition")));
        _body.Add(NativeTheme.Title(WizardStrings.Get("Career.Heading", "Career")));

        if (!Sr5CareerWizardCatalog.IsSr5CareerRunner(
                Coordinator.State.Profile?.Created == true,
                Coordinator.State.Rules?.GameEdition))
        {
            AddStatus(
                WizardStrings.Get(
                    "Career.RequiresRunner",
                    "Finish creating an SR5 runner to open Career."),
                "sr5-career-wizard-edition-blocker",
                NativeTheme.Danger);
            return;
        }

        if (_loading)
        {
            AddStatus(
                WizardStrings.Get(
                    "Career.Loading",
                    "Loading available Career actions…"),
                "sr5-career-wizard-loading",
                NativeTheme.Muted);
            return;
        }

        if (_navigation is not { } entry || !Coordinator.IsSr5CareerWizardNavigationCurrent(entry))
        {
            if (PreferencesSr5CareerCheckpointOwnerAuthority.IsUnavailable)
            {
                AddStatus(WizardStrings.CareerStorageUnavailable,
                    "sr5-career-wizard-storage-unavailable", NativeTheme.Danger);
                return;
            }
            AddStatus(WizardStrings.Get("Career.NavigationUnavailable",
                "Open an SR5 runner and resolve any conflict to open Career."),
                "sr5-career-wizard-unavailable", NativeTheme.Danger);
            Button retry = NativeTheme.SecondaryButton(WizardStrings.Get("Common.Retry", "Retry"));
            retry.AutomationId = "sr5-career-wizard-retry";
            retry.Clicked += async (_, _) => await ReloadAsync();
            _body.Add(retry);
            return;
        }

        long appearance = CaptureAppearanceGeneration();
        bool Current() => IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(_navigation, entry) && Coordinator.IsSr5CareerWizardNavigationCurrent(entry)
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
        void AddFamily(Sr5CareerWizardPhoneFamilyDefinition family)
        {
            string familyDetail = WizardStrings.CareerFamilyDetail(family.FamilyId, family.Detail);
            if (Sr5CareerWizardPhoneCatalog.Actions.Any(action =>
                    action.FamilyId == family.FamilyId && !CurrentPhoneWizardScope.CoversCareerAction(action.ActionId)))
                familyDetail = CurrentPhoneWizardScope.ContainsExperimentalRoutes(familyDetail);
            _body.Add(NativeTheme.NavigationRow(
                WizardStrings.CareerFamilyTitle(family.FamilyId, family.Title),
                familyDetail,
                () => Current() ? Navigation.PushAsync(new Sr5CareerActionFamilyPage(
                    Coordinator, entry, family.FamilyId)) : Task.CompletedTask,
                automationId: family.RouteId));
        }

        // Keep the run sequence together even when the runner has many specialist actions.
        AddFamily(Sr5CareerWizardPhoneCatalog.RequireFamily(Sr5CareerWizardFamilyIds.Table));
        string? afterRunProgress = _preparingAfterRun ? WizardStrings.Get("Career.PreparingAction",
            "Loading current choices and checking sources… You can go back to cancel.") : null;
        if (afterRunProgress is not null)
        {
            _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "sr5-career-after-run-loading" });
            AddStatus(afterRunProgress, "sr5-career-after-run-progress", NativeTheme.Muted);
        }
        RunnerSessionSr5AfterRunSettlementPresenter afterRunPresenter = new(Coordinator);
        bool canOpenAfterRun = Sr5AfterRunSettlementEntryGuard.TryValidate(
            afterRunPresenter.Binding,
            out string afterRunBlocker);
        var reload = SavedRunnerReloadRow(Coordinator, Current, RunAsync,
            _loadLifetime?.Token ?? new CancellationToken(canceled: true));
        if (reload is not null)
        {
            canOpenAfterRun = false;
            _body.Add(reload);
        }
        _afterRunEntryBlocker = canOpenAfterRun ? null : afterRunBlocker;
        _body.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("After the run"),
            afterRunProgress ?? PhoneStrings.Get("AfterRunEntryDetail", "Record rewards or settle the run. Resolve any pending changes first."),
            () => !_preparingAfterRun && Current() ? RunAsync(() => OpenAfterRunSettlementAsync(Current)) : Task.CompletedTask,
            enabled: canOpenAfterRun && !_preparingAfterRun,
            automationId: "sr5-career-action-after-run"));
        if (reload is null && !string.IsNullOrWhiteSpace(_afterRunEntryBlocker))
        {
            Label blocker = NativeTheme.Body(
                _afterRunEntryBlocker,
                NativeTheme.Danger);
            blocker.AutomationId = "sr5-career-after-run-unavailable";
            _body.Add(NativeTheme.Card(blocker));
        }

        foreach (var family in Sr5CareerWizardPhoneCatalog.Families)
        {
            if (family.FamilyId != Sr5CareerWizardFamilyIds.Table)
                AddFamily(family);
        }

        _body.Add(NativeTheme.NavigationRow(
            PhoneStrings.Get("AfterRunGovernedEntryTitle", "Recorded run result"),
            afterRunProgress ?? PhoneStrings.Get("AfterRunGovernedEntryDetail", "Advanced: review an existing run proposal or enter its exact recorded IDs and approvals. Pending transactions take priority; this does not grant rewards again."),
            () => !_preparingAfterRun && Current() ? RunAsync(() => OpenAfterRunSettlementAsync(Current, requestGovernedProposal: true)) : Task.CompletedTask,
            enabled: canOpenAfterRun && !_preparingAfterRun,
            automationId: "sr5-career-action-after-run-governed"));

        _body.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("Training purchases"),
            Sr5CareerFlowStrings.Text("View past attribute training purchases without changing your runner."),
            () => Current() ? Navigation.PushAsync(new Sr5TrainingPurchasesPage(Coordinator)) : Task.CompletedTask,
            automationId: "sr5-career-training-purchases"));
        _body.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("Recent runner changes"),
            Sr5CareerFlowStrings.Text(entry.Runner.CanReloadSavedSr5()
                ? "Read recorded changes from this device's saved runner."
                : "Save this SR5 runner to view recorded changes."),
            () => Current()
                ? Navigation.PushAsync(new Sr5RunnerHistoryPage(Coordinator, entry))
                : Task.CompletedTask,
            enabled: entry.Runner.CanReloadSavedSr5(),
            automationId: "sr5-career-runner-history"));

        // Magic's own page reads pending recovery before its source catalog. Do
        // not load a complete magic catalog just to decide whether to show a row.
        _body.Add(NativeTheme.NavigationRow(
            WizardStrings.Get("Career.MagicNavigation", "Magic and Resonance"),
            WizardStrings.Get("Career.MagicNavigationDetail", "Check available powers, initiation or submersion."),
            () => Current() ? Navigation.PushAsync(new CareerMagicPage(Coordinator)) : Task.CompletedTask,
            automationId: "sr5-career-family-magic"));
        bool canOpenCommerce = Coordinator.CanEnterCareerCommerce;
        CareerSocialEntry? recoveryEntry = Coordinator.CaptureNaturalRecoveryEntry();
        if (recoveryEntry is not null) AddNaturalRecoveryEntry(entry, recoveryEntry);
        CareerSocialEntry? socialEntry = Coordinator.CaptureCareerSocialEntry();
        if (socialEntry is not null) AddSocialEntries(entry, socialEntry);

        _body.Add(NativeTheme.Eyebrow(
            WizardStrings.Get("Career.Commerce", "Commerce")));
        View commerceRoute = NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("Gear and implants"),
            CurrentPhoneWizardScope.MarkExperimental(
                WizardStrings.Get("Career.CommerceDetail", "Browse implants and custom drugs, then review costs and effects.")),
            () => Current() ? Navigation.PushAsync(new Sr5CareerCommerceHubPage(Coordinator)) : Task.CompletedTask,
            enabled: canOpenCommerce,
            automationId: Sr5CareerRunCapabilityCatalog.CyberwareCommerceRoute);
        _body.Add(commerceRoute);
        if (!canOpenCommerce)
        {
            Label commerceBlocker = NativeTheme.Body(
                WizardStrings.Get("Career.CommerceUnavailable", "Purchases are not currently available for this runner."),
                NativeTheme.Danger);
            commerceBlocker.AutomationId = "sr5-career-commerce-blocker";
            _body.Add(NativeTheme.Card(commerceBlocker));
        }

        // This chooser changes navigation only; the selected flow still owns
        // review, confirmation, persistence, recovery and exact receipts.
        Label boundary = NativeTheme.Body(
            WizardStrings.Get(
                "Career.NavigationBoundary",
                "Opening an action does not spend Karma or money. Review changes before confirming."),
            NativeTheme.Muted);
        boundary.AutomationId = "sr5-career-wizard-navigation-boundary";
        _body.Add(NativeTheme.Card(boundary));
    }

    private void AddNaturalRecoveryEntry(CareerSocialEntry navigation, CareerSocialEntry entry)
    {
        long appearance = CaptureAppearanceGeneration();
        long version = Volatile.Read(ref _loadVersion);
        bool Current() => !_loading && version == Volatile.Read(ref _loadVersion)
            && IsCurrentAppearanceGeneration(appearance) && ReferenceEquals(_navigation, navigation)
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && Coordinator.IsSr5CareerWizardNavigationCurrent(navigation)
            && Coordinator.IsNaturalRecoveryEntryCurrent(entry);

        _body.Add(NativeTheme.NavigationRow("Natural recovery · After Run / Downtime",
            "Review live wounds, save condition explicitly, and plan recovery using saved campaign time.",
            () => Current() ? RunAsync(() => Current()
                ? Navigation.PushAsync(new Sr5NaturalRecoveryPage(Coordinator)) : Task.CompletedTask) : Task.CompletedTask,
            automationId: "sr5-career-natural-recovery"));
    }

    private void AddSocialEntries(CareerSocialEntry navigation, CareerSocialEntry entry)
    {
        long appearance = CaptureAppearanceGeneration();
        long version = Volatile.Read(ref _loadVersion);
        bool Current() => !_loading && version == Volatile.Read(ref _loadVersion)
            && IsCurrentAppearanceGeneration(appearance) && ReferenceEquals(_navigation, navigation)
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && Coordinator.IsSr5CareerWizardNavigationCurrent(navigation)
            && Coordinator.IsCareerSocialEntryCurrent(entry);

        var martialArts = Sr5CareerWizardPhoneCatalog.MartialArts;
        _body.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text(martialArts.Title), Sr5CareerFlowStrings.Text(martialArts.Detail),
            () => Current() ? RunAsync(() => Current()
                ? Navigation.PushAsync(new CareerMartialAcquisitionPage(Coordinator, entry)) : Task.CompletedTask) : Task.CompletedTask,
            automationId: martialArts.AutomationId));
        if (Coordinator.SupportsCareerReputationEntry)
            _body.Add(NativeTheme.NavigationRow(
                PhoneStrings.Get("ReputationWizardTitle", "Career · Reputation"),
                PhoneStrings.Get("CareerReputationEntryDetail", "Review reputation changes and saved reputation history."),
                () => Current() ? RunAsync(() => OpenReputationAsync(entry, Current)) : Task.CompletedTask,
                automationId: "sr5-career-family-reputation"));
        _body.Add(NativeTheme.NavigationRow(
            PhoneStrings.Get("CareerLifestylesTitle", "Career · Lifestyles"),
            Coordinator.CareerLifestylesEntryDetail,
            () => Current() ? RunAsync(() => Current()
                ? Navigation.PushAsync(new CareerLifestylesPage(Coordinator, entry)) : Task.CompletedTask)
                : Task.CompletedTask,
            automationId: "sr5-career-family-lifestyles"));
        _body.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("Career · Spirits and sprites"),
            Sr5CareerFlowStrings.Text("Review Fetter, Sprite Pet, or Unfetter for an owned entity."),
            () => Current() ? RunAsync(() => Current()
                ? Navigation.PushAsync(new CareerSpiritFetteringPage(Coordinator, entry)) : Task.CompletedTask) : Task.CompletedTask,
            automationId: "sr5-career-family-spirit-fettering"));
        _body.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("Career · Convert to Free Sprite"),
            Sr5CareerFlowStrings.Text("Review converting this Sprite to a Free Sprite."),
            () => Current() ? RunAsync(() => Current()
                ? Navigation.PushAsync(new FreeSpriteConversionPage(Coordinator, entry)) : Task.CompletedTask) : Task.CompletedTask,
            automationId: "sr5-career-family-free-sprite-conversion"));
        _body.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("Career · Focus bonding"),
            Sr5CareerFlowStrings.Text("Review bonding or unbonding an owned focus."),
            () => Current() ? RunAsync(() => Current()
                ? Navigation.PushAsync(new CareerFocusBondingPage(Coordinator, entry)) : Task.CompletedTask) : Task.CompletedTask,
            automationId: "sr5-career-family-focus-bonding"));
        _body.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("Career · Learn spells"),
            Sr5CareerFlowStrings.Text("Review spell learning and recover pending results."),
            () => Current() ? RunAsync(async () =>
            {
                if (!Current()) return;
                var destination = new CareerSpellLearningPage(Coordinator, entry);
                await Navigation.PushAsync(destination);
                await destination.CompleteInitialNavigationAsync();
            }) : Task.CompletedTask,
            automationId: "sr5-career-family-spell-learning"));
        _body.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("Career · Learn complex forms"),
            Sr5CareerFlowStrings.Text("Review available complex forms and their Karma cost."),
            () => Current() ? RunAsync(async () =>
            {
                if (!Current()) return;
                var destination = new CareerComplexFormLearningPage(Coordinator, entry);
                await Navigation.PushAsync(destination);
                await destination.CompleteInitialNavigationAsync();
            }) : Task.CompletedTask,
            automationId: "sr5-career-family-complex-form-learning"));
        _body.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("Career · Installed implants"),
            Sr5CareerFlowStrings.Text("Review selling or changing the grade of installed implants."),
            () => Current() ? RunAsync(async () =>
            {
                if (!Current()) return;
                var destination = new CareerImplantCommercePage(Coordinator, entry);
                await Navigation.PushAsync(destination);
                await destination.CompleteInitialNavigationAsync();
            }) : Task.CompletedTask,
            automationId: "sr5-career-family-implant-commerce"));
        _body.Add(NativeTheme.NavigationRow(
            PhoneStrings.Get("CareerContactsTitle", "Career · Contacts"),
            Sr5CareerFlowStrings.Text("View saved contacts. Add, edit or remove supported contacts."),
            () => Current() ? RunAsync(async () =>
            {
                if (!Current()) return;
                var destination = new CareerContactsPage(Coordinator, entry);
                await Navigation.PushAsync(destination);
                await destination.CompleteInitialNavigationAsync();
            })
                : Task.CompletedTask,
            automationId: "sr5-career-family-contacts"));
    }

    private async Task OpenReputationAsync(CareerSocialEntry entry, Func<bool> currentPage)
    {
        if (!currentPage() || _loadLifetime is not { IsCancellationRequested: false } lifetime) return;
        var token = lifetime.Token;
        var model = await Coordinator.PrepareCareerReputationEntryAsync(token);
        token.ThrowIfCancellationRequested();
        if (!currentPage()) return;
        var destination = new Sr5CareerReputationWizardPage(Coordinator, model,
            entryStillCurrent: () => Coordinator.IsCareerSocialEntryCurrent(entry));
        destination.RequireCurrentEntry(token);
        await Navigation.PushAsync(destination);
    }

    // A failed refresh can outlive the reward page. Keep settlement and
    // new rewards disabled until the saved runner is clean again.
    internal static View? SavedRunnerReloadRow(RunnerSessionCoordinator coordinator,
        Func<bool> current, Func<Func<Task>, Task> run, CancellationToken token)
    {
        if (coordinator.CaptureAfterRunReload() is not { } entry) return null;

        return NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text("Reload saved runner"),
            Sr5CareerFlowStrings.Text("Reload to check the last run. This won’t add rewards."),
            () => !token.IsCancellationRequested && current()
                && coordinator.CaptureAfterRunReload() == entry
                ? run(() => coordinator.ReloadAfterRunRewardWorkspaceAsync(entry.Runner, token, entry))
                : Task.CompletedTask,
            automationId: "sr5-after-run-reload-saved");
    }

    private async Task OpenAfterRunSettlementAsync(Func<bool> current, bool requestGovernedProposal = false)
    {
        if (!current() || _preparingAfterRun || _loadLifetime is not { IsCancellationRequested: false } lifetime) return;
        CancellationToken token = lifetime.Token;
        long version = Volatile.Read(ref _loadVersion);
        long appearance = CaptureAppearanceGeneration();
        bool Current() => !token.IsCancellationRequested && ReferenceEquals(_loadLifetime, lifetime)
            && version == Volatile.Read(ref _loadVersion) && current();
        void RequireCurrent()
        {
            if (!Current()) throw new OperationCanceledException(token);
        }
        RunnerSessionSr5AfterRunSettlementPresenter presenter = new(Coordinator);
        if (!Sr5AfterRunSettlementEntryGuard.TryValidate(
                presenter.Binding,
                out string blocker))
        {
            _afterRunEntryBlocker = blocker;
            return;
        }

        Sr5AfterRunSettlementCoordinator authority = new(
            presenter,
            new PreferencesSr5CareerCheckpointOwnerAuthority());
        _preparingAfterRun = true;
        try
        {
            Refresh();
            await Task.Yield(); // Paint feedback before catalog and recovery reads.
            RequireCurrent();
            Sr5AfterRunSettlementEditorState editor;
            try
            {
                editor = await authority.PrepareAsync(token);
            }
            catch (InvalidOperationException)
            {
                RequireCurrent();
                if (Sr5AfterRunSettlementEntryGuard.TryValidate(presenter.Binding, out blocker))
                    throw;
                _afterRunEntryBlocker = blocker;
                return;
            }

            RequireCurrent();
            _afterRunEntryBlocker = null;
            Page destination = await Sr5AfterRunSettlementWizardPage
                .CreateEntryDestinationAsync(Coordinator, editor, token,
                    requestGovernedProposal: requestGovernedProposal);
            RequireCurrent();
            await Navigation.PushAsync(destination);
        }
        catch (Exception) when (!Current())
        {
            // A covered page or changed selection can be stale without a new
            // appearance. Do not let RunAsync show its late error or dialog.
            throw new OperationCanceledException(token);
        }
        finally
        {
            if (ReferenceEquals(_loadLifetime, lifetime) && version == Volatile.Read(ref _loadVersion))
            {
                _preparingAfterRun = false;
                if (IsCurrentAppearanceGeneration(appearance)
                    && Navigation.ModalStack.Count == 0
                    && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                    Refresh();
            }
        }
    }

    internal static string LaneToken(Sr5CareerWizardLane lane)
        => lane switch
        {
            Sr5CareerWizardLane.Advancement => "advancement",
            Sr5CareerWizardLane.BeforeRun => "before-run",
            Sr5CareerWizardLane.LiveRun => "live-run",
            Sr5CareerWizardLane.AfterRun => "after-run",
            Sr5CareerWizardLane.Downtime => "downtime",
            Sr5CareerWizardLane.Corrections => "corrections",
            _ => throw new ArgumentOutOfRangeException(nameof(lane))
        };

    private void ScheduleReload()
    {
        if (_loading || _loadLifetime is null || _loadLifetime.IsCancellationRequested)
            return;
        _loading = true;
        CancellationToken token = _loadLifetime.Token;
        Dispatcher.Dispatch(async () => await LoadLatestAsync(token));
    }

    private async Task ReloadAsync()
    {
        _loadLifetime?.Cancel();
        _loadLifetime?.Dispose();
        _loadLifetime = new CancellationTokenSource();
        await Coordinator.InitializeAsync();
        await LoadLatestAsync(_loadLifetime.Token);
    }

    private async Task LoadLatestAsync(CancellationToken cancellationToken)
    {
        // Existing opt-in numeric sidecar only: no identity, payload or exception fields.
        using var attempt = RecoveryPhaseMeasurement.BeginAttempt();
        using var timing = RecoveryPhaseMeasurement.Begin(RecoveryPhase.CareerLoad);
        await LoadLatestMeasuredAsync(cancellationToken);
        timing?.Returned(); // Method returned, not a ready/accepted Career result.
    }

    private Task LoadLatestMeasuredAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _loadVersion);
        // No current-source read or typed prepare is needed to display routes.
        // In particular this must not emit FirstProof/Quality/Admission success.
        // Those phases belong to the selected action's fresh preparation.
        _navigation = Coordinator.CaptureSr5CareerWizardNavigation();
        _loading = false;
        _preparingAfterRun = false;
        using var refreshTiming = RecoveryPhaseMeasurement.Begin(RecoveryPhase.CareerRefresh);
        Refresh();
        refreshTiming?.Returned();
        return Task.CompletedTask;
    }

    private void AddStatus(string text, string automationId, Color color)
    {
        Label label = NativeTheme.Body(text, color);
        label.AutomationId = automationId;
        _body.Add(NativeTheme.Card(label));
    }
}

public sealed class Sr5CareerActionFamilyPage : NativePageBase
{
    private Sr5CareerWizardDesktopSession _session = null!;
    private CareerSocialEntry? _navigation;
    private bool _preparingAction;
    private readonly Sr5CareerWizardPhoneCheckpointStore _checkpointStore = null!;
    private readonly string _familyId;
    private readonly string _workspaceId;
    private readonly OwnerContextStamp? _ownerContext;
    private CancellationTokenSource? _loadLifetime;
    private long _loadVersion;
    private bool _loading;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };

    public Sr5CareerActionFamilyPage(
        RunnerSessionCoordinator coordinator,
        Sr5CareerWizardDesktopSession session,
        Sr5CareerWizardPhoneCheckpointStore checkpointStore,
        string familyId,
        OwnerContextStamp? ownerContext) : base(coordinator)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _checkpointStore = checkpointStore ?? throw new ArgumentNullException(nameof(checkpointStore));
        _familyId = Sr5CareerWizardPhoneCatalog.RequireFamily(familyId).FamilyId;
        _workspaceId = session.State.Snapshot.Binding.WorkspaceId;
        _ownerContext = ownerContext;
        Sr5CareerWizardPhoneFamilyDefinition definition =
            Sr5CareerWizardPhoneCatalog.RequireFamily(_familyId);
        Title = WizardStrings.CareerFamilyTitle(definition.FamilyId, definition.Title);
        AutomationId = definition.RouteId;
        Content = new ScrollView { Content = _body };
    }

    internal Sr5CareerActionFamilyPage(RunnerSessionCoordinator coordinator,
        CareerSocialEntry entry, string familyId) : base(coordinator)
    {
        _navigation = entry;
        _familyId = Sr5CareerWizardPhoneCatalog.RequireFamily(familyId).FamilyId;
        _workspaceId = entry.Runner.WorkspaceId.Value;
        _ownerContext = entry.Owner;
        var definition = Sr5CareerWizardPhoneCatalog.RequireFamily(_familyId);
        Title = WizardStrings.CareerFamilyTitle(definition.FamilyId, definition.Title);
        AutomationId = definition.RouteId;
        Content = new ScrollView { Content = _body };
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _loadLifetime?.Cancel();
        _loadLifetime?.Dispose();
        _loadLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_navigation is { } original)
        {
            // Return from a saved action may update the revision, but never
            // adopt a different owner generation, runner or activation.
            var current = Coordinator.CaptureSr5CareerWizardNavigation();
            if (current is not null && current.Owner == original.Owner
                && current.Runner.SameSelection(original.Runner)) _navigation = current;
            Refresh();
        }
        else
        await LoadCurrentActionsAsync(_loadLifetime.Token);
        cancellationToken.ThrowIfCancellationRequested();
    }

    protected override void OnDisappearing()
    {
        _loadLifetime?.Cancel();
        _loadLifetime?.Dispose();
        _loadLifetime = null;
        Interlocked.Increment(ref _loadVersion);
        _loading = false;
        _preparingAction = false;
        base.OnDisappearing();
    }

    private bool IsOriginalRunnerCurrent()
        => Coordinator.IsCareerNavigationOwnerCurrent(_ownerContext)
           && string.Equals(Coordinator.State.WorkspaceId?.Value, _workspaceId, StringComparison.Ordinal);

    private async Task LoadCurrentActionsAsync(CancellationToken cancellationToken, bool forceReload = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long version = Interlocked.Increment(ref _loadVersion);
        // An unchanged appearance reuses the admitted projection. Explicit retry
        // and changed revisions read authority again, never replay a child action.
        if (!IsOriginalRunnerCurrent()
            || (!forceReload && MatchesCurrentRunner(_session.State.Snapshot.Binding)))
        {
            _loading = false;
            return;
        }
        _loading = true;
        Refresh();
        try
        {
            var loaded = await new RunnerSessionSr5CareerWizardPhoneAuthority(Coordinator)
                .LoadAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested || version != Volatile.Read(ref _loadVersion)
                || !IsOriginalRunnerCurrent() || !loaded.IsReady || loaded.Snapshot is not { } snapshot
                || !MatchesCurrentRunner(snapshot.Binding))
                return;
            // Do not mutate the session retained by the parent or resurrect an
            // old selection. Each destination still obtains its own fresh quote.
            var current = new Sr5CareerWizardDesktopSession();
            current.Bind(snapshot);
            _checkpointStore.Clear();
            _session = current;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Leave the stale projection non-actionable and offer an explicit
            // read-only retry. Never expose raw exceptions or retry a mutation.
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

    protected override void Refresh()
    {
        if (_navigation is not null)
        {
            RefreshNavigation();
            return;
        }
        _body.Clear();
        Sr5CareerWizardPhoneFamilyDefinition definition =
            Sr5CareerWizardPhoneCatalog.RequireFamily(_familyId);
        _body.Add(NativeTheme.Eyebrow(WizardStrings.Get("Career.PageTitle", "SR5 Career")));
        _body.Add(NativeTheme.Title(
            WizardStrings.CareerFamilyTitle(definition.FamilyId, definition.Title)));
        _body.Add(NativeTheme.Body(
            WizardStrings.CareerFamilyDetail(definition.FamilyId, definition.Detail),
            NativeTheme.Muted));

        if (_loading)
        {
            _body.Add(NativeTheme.WithColors(new ActivityIndicator { IsRunning = true, Color = NativeTheme.Muted }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty));
            Label loading = NativeTheme.Body(WizardStrings.Get("Career.Loading", "Loading available Career actions…"));
            loading.AutomationId = "sr5-career-family-loading";
            _body.Add(loading);
            return;
        }

        Sr5CareerWizardDesktopSession session = _session;
        Sr5CareerWizardDesktopState state = session.State;
        if (!MatchesCurrentRunner(state.Snapshot.Binding))
        {
            _checkpointStore.Clear();
            Label blocker = NativeTheme.Body(
                IsOriginalRunnerCurrent() ? WizardStrings.Get(
                    "Career.FamilyStale",
                    "The runner changed. Refresh the available actions to continue.")
                    : WizardStrings.Get("Career.FamilyChanged", "The runner or account changed. Open Career again."),
                NativeTheme.Danger);
            blocker.AutomationId = "sr5-career-family-stale";
            _body.Add(NativeTheme.Card(blocker));
            if (IsOriginalRunnerCurrent())
            {
                Button retry = NativeTheme.SecondaryButton(WizardStrings.Get("Common.Retry", "Retry"));
                retry.AutomationId = "sr5-career-family-retry";
                retry.Clicked += async (_, _) => await RunAsync(async () =>
                {
                    if (_loadLifetime is { IsCancellationRequested: false } lifetime)
                        await LoadCurrentActionsAsync(lifetime.Token);
                });
                _body.Add(retry);
            }
            return;
        }

        Sr5CareerWizardFamilyState family = state.Snapshot.Families.Single(value =>
            string.Equals(value.FamilyId, _familyId, StringComparison.Ordinal));
        long appearance = CaptureAppearanceGeneration();
        bool CurrentActionPage() => !_loading
            && IsCurrentAppearanceGeneration(appearance)
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && ReferenceEquals(_session, session)
            && MatchesCurrentRunner(session.State.Snapshot.Binding);
        foreach (Sr5CareerWizardActionState action in family.Actions)
        {
            Sr5CareerWizardPhoneActionDefinition route =
                Sr5CareerWizardPhoneCatalog.RequireAction(action.ActionId);
            string selected = string.Equals(
                state.SelectedActionId,
                action.ActionId,
                StringComparison.Ordinal)
                ? WizardStrings.Get("Career.Selected", "Selected · ")
                : string.Empty;
            string detail = action.CanOpen
                ? selected + (route.ActionId == Sr5CareerWizardActionIds.BeforeRun
                    ? Sr5CareerFlowStrings.Text(route.Detail)
                    : WizardStrings.CareerActionDetail(route.ActionId, route.Detail))
                : WizardStrings.Get(
                    "Career.Blocker.AuthorityUnavailable",
                    "Career actions are unavailable for this runner.");
            if (!CurrentPhoneWizardScope.CoversCareerAction(action.ActionId))
                detail = CurrentPhoneWizardScope.MarkExperimental(detail);
            _body.Add(NativeTheme.NavigationRow(
                WizardStrings.CareerActionTitle(route.ActionId, route.Title),
                detail,
                () => action.CanOpen && CurrentActionPage()
                    ? RunAsync(() => OpenActionAsync(session, action.ActionId, CurrentActionPage))
                    : Task.CompletedTask,
                enabled: action.CanOpen,
                automationId: route.AutomationId));
        }

        if (family.Actions.Any(static action => !action.CanOpen))
        {
            Button retry = NativeTheme.SecondaryButton(WizardStrings.Get("Common.Retry", "Retry"));
            retry.AutomationId = "sr5-career-family-retry";
            retry.Clicked += async (_, _) => await RunAsync(async () =>
            {
                if (CurrentActionPage() && _loadLifetime is { IsCancellationRequested: false } lifetime)
                    await LoadCurrentActionsAsync(lifetime.Token, forceReload: true);
            });
            _body.Add(retry);
        }

        Label boundary = NativeTheme.Body(
            WizardStrings.Get(
                "Career.FamilyBoundary",
                "Selecting a row writes only a digest-bound navigation checkpoint. The destination "
                + "must load and validate its own typed authority again."),
            NativeTheme.Muted);
        boundary.AutomationId = "sr5-career-family-navigation-boundary";
        _body.Add(NativeTheme.TechnicalDetails(boundary, "sr5-career-family-details",
            () => ReferenceEquals(_session, session) && MatchesCurrentRunner(state.Snapshot.Binding)));
    }

    private void RefreshNavigation()
    {
        _body.Clear();
        var definition = Sr5CareerWizardPhoneCatalog.RequireFamily(_familyId);
        _body.Add(NativeTheme.Title(WizardStrings.CareerFamilyTitle(definition.FamilyId, definition.Title)));
        var entry = _navigation!;
        if (!Coordinator.IsSr5CareerWizardNavigationCurrent(entry))
        {
            var stale = NativeTheme.Body(WizardStrings.Get("Career.FamilyChanged", "The runner or account changed. Open Career again."), NativeTheme.Danger);
            stale.AutomationId = "sr5-career-family-stale";
            _body.Add(stale);
            return;
        }
        if (_preparingAction)
        {
            _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "sr5-career-action-loading" });
            _body.Add(NativeTheme.Body(WizardStrings.Get("Career.PreparingAction",
                "Loading current choices and checking sources… You can go back to cancel."), NativeTheme.Muted));
        }
        else _body.Add(NativeTheme.Body(WizardStrings.Get("Career.LazyNavigation",
            "Choose an action. Availability, choices and costs are checked when you open it."), NativeTheme.Muted));
        long appearance = CaptureAppearanceGeneration();
        long version = Volatile.Read(ref _loadVersion);
        bool Current() => IsCurrentAppearanceGeneration(appearance) && version == Volatile.Read(ref _loadVersion)
            && ReferenceEquals(_navigation, entry) && Coordinator.IsSr5CareerWizardNavigationCurrent(entry)
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
        foreach (var route in Sr5CareerWizardPhoneCatalog.Actions.Where(action => action.FamilyId == _familyId))
        {
            string detail = WizardStrings.CareerActionDetail(route.ActionId, route.Detail);
            if (!CurrentPhoneWizardScope.CoversCareerAction(route.ActionId))
                detail = CurrentPhoneWizardScope.MarkExperimental(detail);
            _body.Add(NativeTheme.NavigationRow(WizardStrings.CareerActionTitle(route.ActionId, route.Title),
                detail, () => !_preparingAction && Current()
                    ? RunAsync(() => OpenPreparedDestinationAsync(route.ActionId, entry, Current)) : Task.CompletedTask,
                enabled: !_preparingAction, automationId: route.AutomationId));
        }
    }

    private async Task OpenActionAsync(
        Sr5CareerWizardDesktopSession displayedSession, string actionId, Func<bool> currentPage)
    {
        // A retained row cannot write a checkpoint or enter an editor after navigation.
        if (!currentPage()) return;
        if (!ReferenceEquals(_session, displayedSession)
            || !MatchesCurrentRunner(_session.State.Snapshot.Binding)
            || !_session.TrySelectAction(actionId))
        {
            _checkpointStore.Clear();
            await DisplayAlertAsync(
                WizardStrings.Get("Career.Alert.AuthorityChangedTitle", "Career authority changed"),
                WizardStrings.Get(
                    "Career.Alert.AuthorityChangedMessage",
                    "Return to the Career wizard and load the current runner revision."),
                WizardStrings.Get("Common.OK", "OK"));
            return;
        }
        if (!_checkpointStore.TryWrite(_session))
        {
            await DisplayAlertAsync(
                WizardStrings.Get("Career.Alert.CheckpointTitle", "Navigation checkpoint unavailable"),
                WizardStrings.Get(
                    "Career.Alert.CheckpointMessage",
                    "The typed Career route was not opened because its navigation checkpoint could not be saved and verified."),
                WizardStrings.Get("Common.OK", "OK"));
            return;
        }

        if (Coordinator.CaptureSr5CareerWizardNavigation() is { } entry)
            await OpenPreparedDestinationAsync(actionId, entry, currentPage);
    }

    private async Task OpenPreparedDestinationAsync(string actionId, CareerSocialEntry entry, Func<bool> currentPage)
    {
        if (!currentPage() || _preparingAction || _loadLifetime is not { IsCancellationRequested: false } lifetime) return;
        CancellationToken token = lifetime.Token;
        long version = Volatile.Read(ref _loadVersion);
        _preparingAction = true;
        Refresh();
        try
        {
            await Task.Yield(); // Paint feedback before starting authoritative work.
            if (!currentPage() || token.IsCancellationRequested) return;
            // These existing pages own their initial typed load and recovery.
            // Opening them carries no prepared result and needs no chooser proof.
            Page? selfLoading = actionId switch
            {
                Sr5CareerWizardActionIds.LearnSpecialization => new Sr5CareerSpecializationWizardPage(Coordinator),
                Sr5CareerWizardActionIds.BeforeRun => new Sr5TableWizardPage(Coordinator, Sr5TableWizardLane.BeforeRun),
                Sr5CareerWizardActionIds.Playtime => new Sr5TableWizardPage(Coordinator, Sr5TableWizardLane.Playtime),
                Sr5CareerWizardActionIds.ManageCalendarEntry => new Sr5DowntimeCalendarWizardPage(Coordinator),
                _ => null
            };
            if (selfLoading is not null)
            {
                await Navigation.PushAsync(selfLoading);
                return;
            }
            using var attempt = RecoveryPhaseMeasurement.BeginAttempt();
            using var authorityTiming = RecoveryPhaseMeasurement.Begin(RecoveryPhase.CareerAuthority);
            var authority = new RunnerSessionSr5CareerWizardPhoneAuthority(Coordinator);
            var destination = await authority.PrepareSelectedAsync(actionId, entry,
                prepareToken => PrepareDestinationAsync(actionId, prepareToken), currentPage, token);
            authorityTiming?.Returned(); // A returned prepare is not a successful action/commit.
            token.ThrowIfCancellationRequested();
            if (!currentPage()) return;
            if (destination is not null)
                await Navigation.PushAsync(destination());
            else
                await DisplayAlertAsync(WizardStrings.Get("Career.ActionUnavailable", "Action unavailable"),
                    WizardStrings.Get("Career.ActionUnavailableDetail",
                        "No current choices are available, or the runner or sources changed. Open the action again to check."),
                    WizardStrings.Get("Common.OK", "OK"));
        }
        finally
        {
            if (version == Volatile.Read(ref _loadVersion))
            {
                _preparingAction = false;
                Refresh();
            }
        }
    }

    private Task<Func<Page>?> PrepareDestinationAsync(string actionId, CancellationToken token)
        => actionId switch
        {
            Sr5CareerWizardActionIds.AdjustKarma => PrepareManualKarmaAsync(token),
            Sr5CareerWizardActionIds.AdjustNuyen => PrepareManualNuyenAsync(token),
            Sr5CareerWizardActionIds.EditKarmaExpense => PrepareKarmaExpensesAsync(token),
            Sr5CareerWizardActionIds.EditNuyenExpense => PrepareNuyenExpensesAsync(token),
            Sr5CareerWizardActionIds.AdvanceAttribute => PrepareAttributeWizardAsync(token),
            Sr5CareerWizardActionIds.AdvanceActiveSkill => PrepareActiveSkillWizardAsync(token),
            Sr5CareerWizardActionIds.AdvanceKnowledgeSkill => PrepareKnowledgeSkillWizardAsync(token),
            Sr5CareerWizardActionIds.AdvanceSkillGroup => PrepareSkillGroupWizardAsync(token),
            Sr5CareerWizardActionIds.ChangeQuality => PrepareQualityWizardAsync(token),
            _ => throw new InvalidOperationException("Unknown SR5 Career destination.")
        };

    private bool MatchesCurrentRunner(Sr5CareerWizardBinding binding)
        => IsOriginalRunnerCurrent()
           && Coordinator.State.Profile?.Created == true
           && Sr5CareerWizardCatalog.IsSr5CareerRunner(true, Coordinator.State.Rules?.GameEdition)
           && Coordinator.State.WorkspaceId is { } workspaceId
           && string.Equals(binding.WorkspaceId, workspaceId.Value, StringComparison.Ordinal)
           && binding.WorkspaceRevision == Coordinator.State.ContentRevision
           && binding.SavedRevision == Coordinator.State.SavedRevision;

    private async Task<Func<Page>?> PrepareActiveSkillWizardAsync(CancellationToken token)
    {
        Sr5CareerActiveSkillCoordinator authority = new(new RunnerSessionSr5CareerActiveSkillPresenter(Coordinator),
            new PreferencesSr5CareerCheckpointOwnerAuthority());
        var editor = await authority.PrepareAsync(token);
        return editor is null ? null : () => new Sr5CareerActiveSkillWizardPage(Coordinator, editor);
    }

    private async Task<Func<Page>?> PrepareAttributeWizardAsync(CancellationToken token)
    {
        Sr5CareerAttributeCoordinator authority = new(new RunnerSessionSr5CareerAttributePresenter(Coordinator),
            new PreferencesSr5CareerCheckpointOwnerAuthority());
        var editor = await authority.PrepareAsync(token);
        return editor is null ? null : () => new Sr5CareerAttributeWizardPage(Coordinator, editor);
    }

    private async Task<Func<Page>?> PrepareQualityWizardAsync(CancellationToken token)
    {
        RunnerSessionSr5CareerQualityPresenter quality = new(Coordinator);
        var editor = await new Sr5CareerQualityCoordinator(quality, quality).PrepareAsync(token);
        return editor is null ? null : () => new Sr5CareerQualityWizardPage(Coordinator, editor);
    }

    private async Task<Func<Page>?> PrepareKnowledgeSkillWizardAsync(CancellationToken token)
    {
        Sr5CareerKnowledgeSkillCoordinator authority = new(new RunnerSessionSr5CareerKnowledgeSkillPresenter(Coordinator),
            new PreferencesSr5CareerCheckpointOwnerAuthority());
        var editor = await authority.PrepareAsync(token);
        return editor is null ? null : () => new Sr5CareerKnowledgeSkillWizardPage(Coordinator, editor);
    }

    private async Task<Func<Page>?> PrepareSkillGroupWizardAsync(CancellationToken token)
    {
        Sr5CareerSkillGroupCoordinator authority = new(new RunnerSessionSr5CareerSkillGroupPresenter(Coordinator),
            new PreferencesSr5CareerCheckpointOwnerAuthority());
        var editor = await authority.PrepareAsync(token);
        return editor is null ? null : () => new Sr5CareerSkillGroupWizardPage(Coordinator, editor);
    }

    private async Task<Func<Page>?> PrepareManualKarmaAsync(CancellationToken token)
    {
        var editor = await Coordinator.PrepareCareerManualKarmaEditAsync(token);
        return editor is null ? null : () => new CareerManualKarmaPage(Coordinator, editor);
    }

    private async Task<Func<Page>?> PrepareManualNuyenAsync(CancellationToken token)
    {
        var editor = await Coordinator.PrepareCareerManualNuyenEditAsync(token);
        return editor is null ? null : () => new CareerManualNuyenPage(Coordinator, editor);
    }

    private async Task<Func<Page>?> PrepareKarmaExpensesAsync(CancellationToken token)
    {
        var editor = await Coordinator.PrepareCareerKarmaExpenseEditAsync(token);
        return editor is null || !IsOriginalRunnerCurrent() ? null : () => new CareerKarmaExpensePage(Coordinator, editor, _ownerContext);
    }

    private async Task<Func<Page>?> PrepareNuyenExpensesAsync(CancellationToken token)
    {
        var editor = await Coordinator.PrepareCareerNuyenExpenseEditAsync(token);
        return editor is null || !IsOriginalRunnerCurrent() ? null : () => new CareerNuyenExpensePage(Coordinator, editor, _ownerContext);
    }
}
