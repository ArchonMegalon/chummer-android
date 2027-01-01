using Chummer.Android.Platform;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Desktop.Runtime;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Infrastructure.Xml;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;
using Chummer.Run.Contracts.Completion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    private const string HostedColdPageReplacementSubject = "cold-page-other-private-subject";
    private const string HostedColdPageReplacementGrant = "cold-page-other-private-grant";

    private sealed record HostedDraftPageObservation(
        int PreferenceReads, int OpenCalls, int RoundCalls, int QualityReviewCalls, int QualityConfirmCalls,
        int DraftReviewCalls, int DraftApplyCalls, int CareerApplyCalls, int CashCalls,
        IReadOnlyList<string> ConfirmedQualityOptionIds);

    internal static async Task RunCreationCompletionHostedDraftReopenAsync(string contentRoot)
    {
        // Keep acceptance of a new hosted suggestion covered independently of
        // the player's choice to exclude that suggestion from the saved draft.
        await RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false);
        await RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: true);
        await RunHostedCampaignRefusalAsync(contentRoot);
        await RunPreviewCustodyRecoveryAsync(contentRoot);
    }

    private enum HostedPreviewStopCleanupCase { Current, Departed, EmptyBeforeDispatch }

    private enum HostedPreviewFileCheckpoint
    {
        Recovery, DelayedReadSelectionAba, ReopenedAfterDelayedReadSelectionAba,
        QueuedCancelSelectionAba, ReopenedAfterQueuedCancelSelectionAba, OtherWorkspace, OtherOwner
    }

    private enum HostedPreviewFileArea
    {
        WorkspaceALocal, WorkspaceAScoped, WorkspaceBLocal, WorkspaceBScoped,
        WorkspaceStoreUnclassified, OriginCustody, CompletionExpectation, ContinuationRemoteSeen, Unclassified
    }

    private enum HostedPreviewJsonCheckpoint
    {
        BeforeIsolationShellInitialization, AfterIsolationShellInitialization,
        AfterDelayedReadSwitchToB, AfterDelayedReadSwitchBackToA
    }

    internal static Task RunAttachedProposalStatusRecoveryAsync(string contentRoot)
        => RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false,
            checkAttachedProposalValidationRecovery: true);

    internal static Task RunHostedColdPageStatusRecoveryAsync(string contentRoot)
        => RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false,
            checkColdPageRestart: true);

    internal static Task RunHostedColdPageUnavailableAsync(string contentRoot)
        => RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false,
            checkColdPageRestart: true, checkColdPageUnavailable: true);

    // Opt-in: keep the costly account-transition case independent of valid-outage recovery.
    internal static Task RunHostedColdPageOwnerChangeAsync(string contentRoot)
        => RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false,
            checkColdPageRestart: true, checkColdPageUnavailable: true, checkColdPageOwnerChange: true);

    private static void CheckSuggestionSession()
    {
        var session = new CompletionSuggestionSession();
        var display = CharacterOverviewState.Empty;
        var empty = new CompletionSuggestionSession.Observation(display, 1,
            RunnerSessionCoordinator.CompletionAiCustodyState.Empty, false);
        var original = new CompletionSuggestionSession.Observation(display, 1,
            RunnerSessionCoordinator.CompletionAiCustodyState.Retained, true);
        using var lifetime = new CancellationTokenSource();
        var late = session.BeginRead();
        Require(session.StartSend(lifetime.Token) is null && session.Publish(session.BeginRead(), original)
            && !session.Publish(late, empty) && session.HasOriginal && !session.CanSend,
            "An old empty read must never authorize a Send over a newer retained request.");
        foreach (var state in new[] { RunnerSessionCoordinator.CompletionAiCustodyState.Unavailable,
                     RunnerSessionCoordinator.CompletionAiCustodyState.Capacity })
        {
            Require(session.Publish(session.BeginRead(), new(display, 1, state, true))
                && !session.CanSend && !session.HasOriginal && session.Observed?.ConfirmedQuality == false,
                "Unreadable or full request history cannot authorize Send or imply an original.");
        }

        Require(session.Publish(session.BeginRead(), empty), "Setup needs empty custody.");
        var send = session.StartSend(lifetime.Token) ?? throw new InvalidOperationException("Send did not start.");
        Require(session.StartSend(lifetime.Token) is null && session.StartRecovery() && !session.StartRecovery(),
            "Duplicate gestures must not start a second Send or Stop.");
        send.Cancel();
        Require(send.Token.IsCancellationRequested && ReferenceEquals(send, session.Pending),
            "Stop must retain its exact canceled Send while the original is being checked.");
        var stop = session.BeginRead();
        session.EndSend(send);
        Require(session.Publish(stop, empty) && session.StartSend(lifetime.Token) is null,
            "Send cleanup cannot enable another request during Stop.");
        session.EndRecovery();
        var next = session.StartSend(lifetime.Token) ?? throw new InvalidOperationException("New Send did not start.");
        lifetime.Cancel();
        Require(next.Token.IsCancellationRequested && !ReferenceEquals(next.Attempt, send.Attempt),
            "A new gesture needs its own attempt linked to the current page.");
        session.EndSend(next);
        var retired = session.BeginRead();
        session.ForgetObservation();
        Require(!session.Publish(retired, empty) && !session.CanSend,
            "A late read from a retired page cannot reopen Send.");
        Console.WriteLine("PASS Starter suggestions session isolation.");
    }

    internal static async Task RunPreviewCustodyRecoveryAsync(string contentRoot)
    {
        await RunAttachedProposalStatusRecoveryAsync(contentRoot);
        await RunStarterPlanEditsAsync(contentRoot);
        await RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false,
            checkPreviewCustodyRecovery: true);
        foreach (var stopCleanupCase in new[] { HostedPreviewStopCleanupCase.Current, HostedPreviewStopCleanupCase.Departed })
            await RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false,
                checkPreviewCustodyRecovery: true, stopCleanupCase: stopCleanupCase);
        await RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false,
            checkPreviewCustodyRecovery: true, stopCleanupCase: HostedPreviewStopCleanupCase.EmptyBeforeDispatch);
        await RunHostedColdPageStatusRecoveryAsync(contentRoot);
        await RunHostedColdPageUnavailableAsync(contentRoot);
    }

    internal static async Task RunHostedCampaignRefusalAsync(string contentRoot)
    {
        await RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false,
            reviewCashAfterCampaignRefusal: true);
        await RunHostedCampaignExpiryAsync(contentRoot);
    }

    internal static Task RunHostedCampaignExpiryAsync(string contentRoot)
        => RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false,
            reviewCashAfterCampaignRefusal: true, expireCampaignReviewAdmission: true);

    // Opt-in: alternative Core reviews must not change the older journeys' counts or deadlines.
    internal static Task RunStarterPlanEditsAsync(string contentRoot)
        => RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false,
            checkSelectedDraftReviewRejection: true);

    internal static Task RunStarterPlanComparisonAsync(string contentRoot)
        => RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false,
            checkStarterPlanComparison: true);

    private static async Task RunCreationCompletionHostedDraftSelectionAsync(string contentRoot, bool deselectOptionalQuality,
        bool reviewCashAfterCampaignRefusal = false, bool checkPreviewCustodyRecovery = false,
        HostedPreviewStopCleanupCase? stopCleanupCase = null, bool checkAttachedProposalValidationRecovery = false,
        bool checkSelectedDraftReviewRejection = false, bool expireCampaignReviewAdmission = false,
        bool checkColdPageRestart = false, bool checkColdPageUnavailable = false, bool checkColdPageOwnerChange = false,
        bool checkRiggerPreferences = false,
        RiggerPreferenceContinuationCase riggerContinuation = RiggerPreferenceContinuationCase.RenewedSession,
        bool? trollAlbinism = null, bool checkStarterPlanComparison = false)
    {
        using var ui = new IssuedPageUiContext();

        // The simulated peer and reopening the saved draft both run full Core
        // reviews. Join each once without extending the client's deadline.
        Task? pending = null;
        async Task JoinHostedReviewAsync(Task callback)
        {
            Require(pending is null, "A previous hosted action has not settled.");
            pending = callback;
            try { await callback.WaitAsync(TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds)); }
            catch (TimeoutException error)
            {
                throw new IssuedPageUnjoinedException("The hosted action did not finish in the allowed time.", error);
            }
            finally { if (callback.IsCompleted) pending = null; }
        }

        // Real Shell navigation may already have delivered OnAppearing. A second
        // delivery cancels the first load and starts another owner-bound read.
        async Task JoinAppearanceAsync(NativePageBase page, long previous)
        {
            await JoinHostedReviewAsync(ui.DrainDispatchedAsyncVoidAsync());
            if (IssuedPageField<long>(page, "_appearanceGeneration") == previous)
                await JoinHostedReviewAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await JoinHostedReviewAsync(ui.DrainDispatchedAsyncVoidAsync());
            if (page is BuildPage) await JoinHostedReviewAsync(page.JoinPageWorkAsync());
            Require(ReferenceEquals(Shell.Current?.CurrentPage, page)
                && IssuedPageField<long>(page, "_appearanceGeneration") == previous + 1
                && IssuedPageField<int>(page, "_subscribed") == 1
                && IssuedPageField<int>(page, "_appearanceRefreshActive") == 0,
                $"Expected one completed appearance for {page.GetType().Name}.");
        }

        static void Depart(NativePageBase page)
        {
            if (IssuedPageField<int>(page, "_subscribed") == 1)
                IssuedPageLifecycle(page, "OnDisappearing");
        }

        Task ClickHostedAsync(Button button)
        {
            Require(button.IsEnabled, "The hosted action is unavailable.");
            return JoinHostedReviewAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
        }

        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var previousCulture = CultureInfo.CurrentUICulture;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            try
            {
                // Only the HTTP peer and its suggestions are synthetic. Export the
                // linked runner with its actual retained rule environment.
                ContinuationAccountFixture? accountFixture = null;
                bool denyCampaign = false;
                int deniedCampaignReads = 0;
                int campaignReads = 0;
                using var fixture = new ContinuationAccountFixture(() =>
                    new AndroidNativeCampaignHttpTransport(new Native1154SignedHandler(accountFixture!, (request, _) =>
                    {
                        Require(CompletionNativeCampaignProtocol.ValidResultRequest(request), "Unexpected campaign protocol.");
                        campaignReads++;
                        if (denyCampaign)
                        {
                            deniedCampaignReads++;
                            return Native564Json(Native551Response(request) with
                            {
                                Schema = CompletionNativeCampaignProtocol.ResultSchema,
                                State = CompletionNativeCampaignState.Denied,
                                Failure = CompletionNativeCampaignFailure.Denied,
                                AuthorityTransitionDigest = null
                            });
                        }
                        return Native564Json(Native551Response(request) with { Schema = CompletionNativeCampaignProtocol.ResultSchema });
                    })), productionDeadlines: true) { EnableStarterAi = true };
                accountFixture = fixture;
                await fixture.LinkAsync(checkColdPageRestart ? "cold-page-private-subject" : "subject", "hosted-draft-qualities");
                WorkspaceRuleEnvironmentClient? ruleEnvironments = null;
                CompletionServiceProbe? service = null;
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: fixture.Owner,
                    accountService: fixture.Account, retainedRuleSources: true, creationCompletion: true, creationFinalization: true,
                    productionCreationOverview: true, creationPrerequisite: true, creationAttributes: true, creationSkills: true,
                    completionServiceDecorator: inner => service = reviewCashAfterCampaignRefusal
                        ? new HostedCampaignServiceProbe(inner, ui) : new CompletionServiceProbe(inner, ui),
                    ruleEnvironmentsFactory: services => ruleEnvironments = new WorkspaceRuleEnvironmentClient(
                        services.GetRequiredService<IWorkspaceStore>(), services.GetRequiredService<IOwnerContextAccessor>(),
                        services.GetRequiredService<ICharacterSourceDataResolver>(), services.GetRequiredService<ICharacterFileQueries>()));
                // Complete startup before seeding the linked runner. Otherwise the
                // first page appearance reloads the presenter during this journey.
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                if (checkColdPageOwnerChange)
                    await PreconditionHostedColdPageOwnerSettingsAsync(runtime, fixture);
                var starter = trollAlbinism is { } albinism ? PrepareTrollStarterBuild(runtime, albinism) : null;
                // Only comparison starts before allocations, so leaving Qualities unchanged
                // still leaves actual suggested Attributes/Skills to compare and apply.
                var ready = starter?.Stored ?? PrepareActualFinalizationReadyContext(runtime,
                    stopBeforeAttributes: checkStarterPlanComparison);
                CloneFinalizationRecordFixture(runtime, fixture.Owner.Capture().Owner, ready);
                CharacterWorkspaceId? riggerOtherWorkspace = null;
                // Both switches use the shell's real roster, which is loaded once on initialization.
                if (checkRiggerPreferences && riggerContinuation is RiggerPreferenceContinuationCase.RunnerRoundTrip
                    or RiggerPreferenceContinuationCase.ChangedRunner)
                {
                    var originalId = runtime.Id;
                    try
                    {
                        var other = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true,
                            fixtureAlias: "Rigger pending-settings other runner");
                        Require(other.Id != ready.Id, "SETUP: Rigger round trip needs a distinct runner.");
                        CloneFinalizationRecordFixture(runtime, fixture.Owner.Capture().Owner, other);
                        riggerOtherWorkspace = other.Id;
                    }
                    finally { runtime.Id = originalId; }
                }
                await runtime.Shell.InitializeAsync(default);
                await runtime.Presenter.InitializeAsync(default);
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                var coordinator = runtime.Coordinator;
                var owners = fixture.Owner;
                var owner = owners.Capture();
                if (riggerOtherWorkspace is { } second)
                {
                    // Visit both runners before taking the unchanged-file snapshot. First selection
                    // initializes per-runner leases and shell tab preferences. The suspended request
                    // must not change any of those files, even when returning to the first runner.
                    var records = RunnerRecords();
                    Require(records.Count >= 2, "SETUP: both Rigger runners must have persisted records.");
                    foreach (var target in new[] { second, runtime.Id })
                    {
                        await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces
                            .Single(row => row.Id == target));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        var currentRecords = RunnerRecords();
                        Require(owners.Capture() == owner && coordinator.State.WorkspaceId == target
                            && coordinator.State.Session.ActiveWorkspaceId == target
                            && currentRecords.Count == records.Count && records.All(pair =>
                                currentRecords.TryGetValue(pair.Key, out var digest) && digest == pair.Value),
                            "SETUP: initial selection must preserve both saved Rigger runners.");
                    }

                    Dictionary<string, string> RunnerRecords() => CompletionFiles(runtime)
                        .Where(pair => Path.GetFileName(Path.GetDirectoryName(pair.Key)) == "workspaces"
                            && pair.Key.EndsWith(".json", StringComparison.Ordinal))
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
                }
                using (var bundle = await ruleEnvironments!.ExportAsync(owner, runtime.Id, default))
                {
                    var current = new WorkspaceContinuationExportService(runtime.Services.GetRequiredService<IWorkspaceStore>(), owners)
                        .Export(owner, runtime.Id);
                    Require(current.Success && current.Value?.SnapshotDigest == bundle.Continuation.SnapshotDigest,
                        "SETUP: synchronized sources must match the linked runner.");
                    var row = JsonSerializer.SerializeToNode(
                        WorkspaceRoamingRuleEnvironmentSnapshot.From(bundle.Continuation, bundle.Transfer), RoundTestJson)!.AsObject();
                    row["remoteRevision"] = 1;
                    row["serverToken"] = new string('b', 64);
                    fixture.ListRows = new JsonArray(row);
                }
                var loaded = await coordinator.LoadCreationCompletionPolicyInputsAsync();
                Require(loaded.Value is { RuleSourceExecutionSchema: CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4,
                        SourcebookSelection: not null }, "SETUP: retained rule inputs required: " + string.Join(",", loaded.Blockers));
                if (starter is not null) AssertTrollStarterInputs(starter, loaded.Value!, "before Send");
                var peer = InstallNativeQualityPeer(fixture, runtime, loaded.Value!, suggestNewQuality: true,
                    onPrepared: prepared =>
                    {
                        if (starter is not null) AssertTrollStarterPrepared(starter, prepared);
                    },
                    keepAnotherQuality: deselectOptionalQuality);
                HostedDraftPageObservation Observe()
                {
                    return new(fixture.StarterAiPreferenceReads, peer.OpenCalls, peer.RoundCalls, peer.Reviews, peer.QualityConfirmCalls,
                        service!.DraftReviewCalls, service.DraftApplyCalls, service.ApplyCalls, service.CashCalls,
                        peer.ConfirmedQualityOptionIds.ToArray());
                }
                Require(fixture.GrantStatusReads > 0 && fixture.Account.Snapshot.IsLinked && coordinator.Account.IsLinked
                    && owner.IsValid && !owner.Owner.IsLocalSingleUser
                    && coordinator.State.DisplayOwnerContext == owner
                    && coordinator.State.Session.OwnerContext == owner
                    && coordinator.State.WorkspaceId is not null && coordinator.State.Profile?.Created == false,
                    $"SETUP: hosted draft needs a linked Creation runner (checks={fixture.GrantStatusReads}, " +
                    $"status={coordinator.Account.Status}, epoch={coordinator.State.DisplayOwnerContext == owner}, " +
                    $"session={coordinator.State.Session.OwnerContext == owner}, created={coordinator.State.Profile?.Created}).");
                var workspace = coordinator.State.WorkspaceId!.Value;
                var before = ReadSaved();
                Require(before.ContentRevision == before.SavedRevision,
                    "SETUP: hosted draft regression requires a saved runner.");
                var initial = Observe();
                Require(initial.OpenCalls == 0 && initial.RoundCalls == 0 && initial.QualityReviewCalls == 0 && initial.QualityConfirmCalls == 0
                    && initial.DraftReviewCalls == 0 && initial.DraftApplyCalls == 0
                    && initial.CareerApplyCalls == 0 && initial.CashCalls == 0 && initial.ConfirmedQualityOptionIds.Count == 0
                    && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                    "SETUP: the synthetic peer/runtime already contains a completion operation.");
                var files = CompletionFiles(runtime);
                var root = new BuildPage(coordinator);
                var scroll = (IScrollViewController)(ScrollView)root.Content!;
                scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                var shell = new Shell();
                shell.Items.Add(new ShellContent { Content = root });
                window.Page = shell;
                await JoinAppearanceAsync(root, 0);
                await ClickHostedAsync(RequireStarterEntry());
                var page = (CreationCompletionPage)root.Navigation.NavigationStack.Last();
                Depart(root);
                long departed = IssuedPageField<long>(root, "_appearanceGeneration");
                CharacterOverviewState? approvedPreviewDisplay = null;
                bool acceptRiggerConsent = false;
                var roster = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                    .GetField("_linkedAccountReadGate", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(coordinator)!;
                using var alerts = new IssuedPageAlerts(page, window, confirmation =>
                {
                    Require(confirmation.Title == CreationCompletionPage.Copy("Ai.ConsentTitle", "Send this Finish request?"),
                        "The hosted draft regression received an unexpected confirmation.");
                    if (checkPreviewCustodyRecovery && stopCleanupCase is null)
                        approvedPreviewDisplay = coordinator.State;
                    if (checkRiggerPreferences)
                        Require(roster.CurrentCount == 1, "The roster must be free while consent is on screen.");
                    confirmation.SetResult(!checkRiggerPreferences || acceptRiggerConsent);
                });
                await alerts.PreflightAsync();
                await JoinAppearanceAsync(page, 0);
                var archetype = CompletionPageControl<Picker>(page, "creation-completion-archetype");
                archetype.SelectedIndex = archetype.ItemsSource.Cast<string>().ToList().IndexOf(
                    checkRiggerPreferences ? CreationCompletionPage.Copy("Archetype.Rigger", "Rigger")
                        : starter is not null ? CreationCompletionPage.Copy("Archetype.Samurai", "Street samurai")
                        : CreationCompletionPage.Copy("Archetype.General", "General survivor"));
                if (starter is not null) SelectTrollStarterPrimarySkill(page, starter, loaded.Value!);
                // Leave the native-language picker alone. The hosted request must
                // work without a mandatory manual language choice.
                var request = CompletionPageControl<Button>(page, "creation-completion-ai-request");
                Require(request.IsEnabled, "The current hosted request is unavailable before any manual language choice.");
                if (checkRiggerPreferences)
                {
                    int beforeReview = alerts.Messages.Count; // The alert transport records its own preflight.
                    await ClickHostedAsync(request);
                    const string prefix = "creation-completion-vehicle-";
                    T Field<T>(string id) where T : VisualElement => CompletionPageControl<T>(page, prefix + id);
                    var accept = Field<Button>("continue");
                    void ExpectHint(string key)
                    {
                        Require(!accept.IsEnabled && Field<Label>("validation").Text ==
                            CreationAllocationStrings.Get("Completion.VehiclePreference." + key, "missing"),
                            "Expected a disabled review with the field-specific hint " + key);
                    }
                    ExpectHint("NeedTransport");
                    Field<Picker>("transport").SelectedIndex = 1;
                    ExpectHint("NeedDrone");
                    Field<Picker>("drones").SelectedIndex = 1;
                    var seats = Field<Entry>("seats");
                    var pilot = Field<Entry>("pilot");
                    seats.Text = "";
                    ExpectHint("InvalidSeats");
                    seats.Text = "101";
                    ExpectHint("InvalidSeats");
                    // A change while the field is detached must do nothing.
                    // The next live edit must re-read every attached value.
                    var field = (VerticalStackLayout)seats.Parent!;
                    int seatIndex = field.Children.IndexOf(seats);
                    field.Children.RemoveAt(seatIndex);
                    seats.Text = "3";
                    ExpectHint("InvalidSeats");
                    field.Children.Insert(seatIndex, seats);
                    pilot.Text = "13";
                    ExpectHint("InvalidPilot");
                    pilot.Text = "1";
                    Field<Switch>("purchases").IsToggled = true;
                    Require(accept.IsEnabled && ReferenceEquals(accept, Field<Button>("continue")),
                        "Three seats and drone Pilot 1 should enable a Rigger review.");

                    int reads = fixture.StarterAiPreferenceReads;
                    var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    fixture.BeforeHttpResponse = () =>
                    {
                        if (fixture.StarterAiPreferenceReads == reads) return Task.CompletedTask;
                        checking.TrySetResult();
                        return release.Task;
                    };
                    Require(await roster.WaitAsync(TimeSpan.FromSeconds(10)), "SETUP: the roster gate is busy.");
                    Task tap;
                    try
                    {
                        tap = ClickHostedAsync(accept);
                        await Task.Yield();
                        Require(!tap.IsCompleted && fixture.StarterAiPreferenceReads == reads && peer.OpenCalls == 0
                            && alerts.Titles.Count == 0
                            && CompletionPageControl<ActivityIndicator>(page, "creation-completion-read-progress").IsRunning,
                            "Rigger preflight must wait visibly for the online roster without a competing account call.");
                    }
                    finally { roster.Release(); }
                    try
                    {
                        await checking.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Require(roster.CurrentCount == 0,
                            "A roster refresh starting during the signed preference read must wait.");
                        using (var rosterCancellation = new CancellationTokenSource())
                        {
                            var refresh = coordinator.RefreshOnlineRunnersAsync(rosterCancellation.Token);
                            Require(!refresh.IsCompleted, "A later roster refresh must queue without rejecting the action.");
                            rosterCancellation.Cancel();
                            try { await refresh; }
                            catch (OperationCanceledException) when (rosterCancellation.IsCancellationRequested) { }
                            Require(refresh.IsCanceled && roster.CurrentCount == 0,
                                "Cancelling the waiting roster must not release the active preference check.");
                        }
                        Require(!tap.IsCompleted && alerts.Titles.Count == 0 && peer.OpenCalls == 0
                            && CompletionPageControl<ActivityIndicator>(page, "creation-completion-read-progress").IsRunning
                            && CompletionPageControl<Label>(page, "creation-completion-read-status").Text ==
                                CreationAllocationStrings.Get("Completion.Progress.CheckingPreference", "missing")
                            && !MinimalVisible(page).Any(row => row.AutomationId is "creation-completion-vehicle-continue"
                                or "creation-completion-ai-request" or "creation-completion-stage-count"),
                            "The settings check must show progress with no second submission or false stage count.");
                        ((IButtonController)accept).SendClicked();
                    }
                    finally
                    {
                        fixture.BeforeHttpResponse = null;
                        release.TrySetResult();
                        await tap;
                    }
                    Require(roster.CurrentCount == 1, "The signed read must release its slot even when consent is declined.");
                    Require(fixture.StarterAiPreferenceReads == reads + 1 && alerts.Titles.Count == 1
                        && alerts.Messages.Count == beforeReview + 1
                        && alerts.Messages[beforeReview].Contains("Minimum seats: 3", StringComparison.Ordinal)
                        && alerts.Messages[beforeReview].Contains("Minimum drone Pilot: 1", StringComparison.Ordinal)
                        && alerts.Messages[beforeReview].Contains("Allow vehicle and drone purchase suggestions: Yes", StringComparison.Ordinal)
                        && peer.OpenCalls == 0 && peer.RoundCalls == 0
                        && !MinimalVisible(page).Any(row => row.AutomationId == "creation-completion-read-busy")
                        && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                        "One settings read and one cancelled consent must leave no request or pending operation.");
                    var restored = Field<Button>("continue");
                    Require(!ReferenceEquals(accept, restored) && restored.IsEnabled
                        && Field<Picker>("transport").SelectedIndex == 1 && Field<Picker>("drones").SelectedIndex == 1
                        && Field<Entry>("seats").Text == "3" && Field<Entry>("pilot").Text == "1"
                        && Field<Switch>("purchases").IsToggled,
                        "Declining Send must restore the editable Rigger preferences on this runner only.");
                    ((IButtonController)accept).SendClicked();
                    Require(fixture.StarterAiPreferenceReads == reads + 1, "A detached review started a settings check.");
                    Field<Entry>("seats").Text = "4";
                    await ClickHostedAsync(restored);
                    Require(fixture.StarterAiPreferenceReads == reads + 2 && alerts.Titles.Count == 2
                        && alerts.Messages.Last().Contains("Minimum seats: 4", StringComparison.Ordinal)
                        && peer.OpenCalls == 0 && peer.RoundCalls == 0,
                        "An edited form must request new consent without reusing the declined request.");
                    await ClickHostedAsync(Field<Button>("cancel"));
                    Require(!MinimalVisible(page).Any(row => row.AutomationId == prefix + "continue")
                        && CompletionPageControl<Button>(page, "creation-completion-ai-request").IsEnabled,
                        "Explicit Cancel must drop the form and return to manual choices.");
                    Console.WriteLine("PASS Rigger 3 seats, Pilot 1, purchases allowed, consent declined without dispatch.");
                    try
                    {
                        // Use one alert handler throughout. The preference retry case declines the new consent too.
                        acceptRiggerConsent = riggerContinuation != RiggerPreferenceContinuationCase.PreferenceReadRetryDeclined;
                        if (riggerContinuation == RiggerPreferenceContinuationCase.RealRefreshWhileEditing)
                            await CheckRiggerRealRefreshWhileEditingAsync(ui, runtime, fixture, peer, service!, page,
                                root, window, alerts, before, files, ClickHostedAsync);
                        else if (riggerContinuation is RiggerPreferenceContinuationCase.ReloadedProfileConsent
                            or RiggerPreferenceContinuationCase.RunnerRoundTrip)
                            await CheckRiggerStalePreferenceContinuationAsync(ui, runtime, fixture, peer, service!, page,
                                window, before, files, riggerContinuation, riggerOtherWorkspace, ClickHostedAsync);
                        else
                            await CheckRiggerPreferenceContinuationAsync(ui, runtime, fixture, peer, service!, page,
                                alerts, before, files, riggerContinuation, riggerOtherWorkspace, ClickHostedAsync);
                    }
                    finally
                    {
                        Depart(page);
                        Depart(root);
                        await JoinHostedReviewAsync(ui.DrainDispatchedAsyncVoidAsync());
                        var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                            .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .GetValue(coordinator)!;
                        Require(await gate.WaitAsync(TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds)),
                            "Rigger continuation cleanup did not join the last owner-bound read.");
                        gate.Release();
                    }
                    return;
                }
                if (checkPreviewCustodyRecovery || checkAttachedProposalValidationRecovery || checkSelectedDraftReviewRejection
                    || checkColdPageRestart)
                {
                    try
                    {
                        if (checkColdPageRestart)
                            await CheckHostedColdPageRestartAsync(contentRoot, ui, runtime, fixture, peer, service!, root, page,
                                request, alerts, before, files, loaded.Value!.SnapshotDigest, window,
                                JoinAppearanceAsync, ClickHostedAsync, () => campaignReads,
                                checkColdPageUnavailable, checkColdPageOwnerChange);
                        else if (checkSelectedDraftReviewRejection)
                        {
                            var rejectionService = service!;
                            await ClickHostedAsync(request);
                            var quality = DraftPageField<CompletionQualityChoiceDraft>(page, "_qualityDraft");
                            var confirm = CompletionPageControl<Button>(page, "completion-quality-confirm");
                            Require(quality.CanConfirm && confirm.IsEnabled && peer.OpenCalls == 1 && peer.RoundCalls == 2
                                && alerts.Titles.Count == 1,
                                "SETUP: selected-review rejection needs one consented hosted request and a confirmable quality bundle.");
                            await ClickHostedAsync(confirm);
                            var selectedProposal = DraftPageField<CompletionAssistantProposal>(page, "_proposal");
                            var selectedDraft = DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview");
                            var retainedApply = CompletionPageControl<Button>(page, "creation-completion-apply-draft");
                            var retained = runtime.CompletionCustody.ReadActiveRounds().Single();
                            Require(coordinator.IsCreationCompletionProposalCurrent(selectedProposal)
                                && coordinator.IsCreationCompletionDraftReviewCurrent(selectedDraft) && retainedApply.IsEnabled
                                && peer.QualityConfirmCalls == 1 && rejectionService.DraftReviewCalls == 1
                                && retained.SameOwner(owner) && retained.CanRead(owner) && retained.Workspace == before.Id.Value
                                && retained.InputsDigest == loaded.Value!.SnapshotDigest && retained.LastCommand.Round == 2
                                && retained.Quality is { PendingCommand: null },
                                "SETUP: suggestions must first pass actual Core draft review with the settled original request retained.");
                            string retainedIdentity = JsonSerializer.Serialize(retained, RoundTestJson);
                            long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
                            long selection = coordinator.SaveFeedbackContext.Selection;
                            var beforeEdit = Observe();
                            var otherWork = (rejectionService.ReviewCalls, rejectionService.CampaignApplyPreparations,
                                rejectionService.DraftLookupCalls);
                            int preparations = rejectionService.CampaignDraftPreparations, returnedReviews = 0;
                            int deniedReads = deniedCampaignReads;
                            var includedQualities = CompletionPageControl<CheckBox>(page, "creation-completion-apply-qualities");
                            Require(includedQualities.IsChecked && includedQualities.IsEnabled,
                                "SETUP: the live draft must include the newly suggested Qualities group.");
                            includedQualities.IsChecked = false;
                            var reviewSelected = CompletionPageControl<Button>(page, "creation-completion-review-selected");
                            var pendingBody = DraftPageField<VerticalStackLayout>(page, "_body");
                            Require(pendingBody.Children.Count >= 2 && pendingBody.Children[0] is Label pageTitle
                                && pageTitle.Text == page.Title && pendingBody.Children[1] is VerticalStackLayout
                                { AutomationId: "creation-completion-rook" } pendingRook
                                && pendingRook.Children.Count == 2 && pendingRook.Children[0] is Grid pendingHeader
                                && pendingHeader.Children.FirstOrDefault() is Label { AutomationId: "creation-completion-rook-heading" } pendingHeading
                                && SemanticProperties.GetHeadingLevel(pendingHeading) == Microsoft.Maui.SemanticHeadingLevel.Level2
                                && pendingRook.Children[1] is Label { AutomationId: "creation-completion-rook-pending", Text.Length: > 0 }
                                && !MinimalVisible(page).Any(view => view.AutomationId is "creation-completion-rook-budget" or "creation-completion-rook-reason"),
                                "Manual edits must keep Why this plan first and hide the previous reasons and costs until review.");
                            Require(reviewSelected.IsEnabled
                                && reviewSelected.Text == CreationCompletionPage.Copy("Draft.ReviewSelected", "Review selected changes")
                                && DraftPageField<object>(page, "_excludedGroups") is StarterGroup.Qualities
                                && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null
                                && !coordinator.IsCreationCompletionDraftReviewCurrent(selectedDraft)
                                && (Observe() with { ConfirmedQualityOptionIds = beforeEdit.ConfirmedQualityOptionIds }) == beforeEdit,
                                "Changing the included draft group must retire its review without sending or saving work.");
                            // Return the existing real campaign rejection from Core;
                            // do not throw or plant a failed review into the page.
                            rejectionService.BeforeCampaignDraftReview = () => denyCampaign = true;
                            rejectionService.AfterCampaignDraftReview = () => returnedReviews++;
                            await ClickHostedAsync(reviewSelected);
                            var status = CompletionPageControl<Button>(page, "creation-completion-ai-status");
                            Require(status.IsEnabled && returnedReviews == 1 && deniedCampaignReads > deniedReads
                                && rejectionService.CampaignDraftPreparations == preparations + 1
                                && DraftPageField<IReadOnlyList<string>>(page, "_blockers")
                                    .Contains(CharacterCreationCampaignExecutionContext.Blocker, StringComparer.Ordinal),
                                "Review selected changes must return a campaign rejection and leave actual original-request status enabled.");
                            // Gestures retained from before the group edit cannot
                            // send again, reconfirm qualities or apply the old draft.
                            ((IButtonController)request).SendClicked();
                            ((IButtonController)confirm).SendClicked();
                            ((IButtonController)retainedApply).SendClicked();
                            await JoinHostedReviewAsync(ui.DrainDispatchedAsyncVoidAsync());
                            var visible = MinimalVisible(page).ToArray();
                            Require(visible.OfType<Button>().SingleOrDefault(button => button.AutomationId == "creation-completion-ai-status")
                                    is { IsEnabled: true } currentStatus
                                && currentStatus.Text == CreationCompletionPage.Copy("Ai.Status", "Check original AI request")
                                && ReferenceEquals(Shell.Current?.CurrentPage, page)
                                && IssuedPageField<long>(page, "_appearanceGeneration") == appearance
                                && coordinator.SaveFeedbackContext.Selection == selection && owners.Capture() == owner
                                && coordinator.State.WorkspaceId == before.Id && coordinator.State.Profile?.Created == false
                                && coordinator.State.ContentRevision == before.ContentRevision
                                && coordinator.State.SavedRevision == before.SavedRevision
                                && ReferenceEquals(DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal"), selectedProposal)
                                && ReferenceEquals(DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposalNeedingStatus"), selectedProposal)
                                && coordinator.IsCreationCompletionProposalCurrent(selectedProposal)
                                && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null
                                && DraftPageFieldOrNull<CharacterCreationCompletionApplyReview>(page, "_review") is null
                                && DraftPageField<CharacterCreationStartingNuyenSource[]>(page, "_cashSources").Length == 0
                                && DraftPageFieldOrNull<string>(page, "_cashDigest") is null
                                && DraftPageField<object>(page, "_busy") is false
                                && !visible.Any(control => control.AutomationId is "creation-completion-ai-request"
                                    or "creation-completion-ai-resume" or "creation-completion-apply-draft"
                                    or "creation-completion-draft-apply" or "creation-completion-apply"
                                    or "completion-quality-confirm" or "completion-quality-review")
                                && (Observe() with { ConfirmedQualityOptionIds = beforeEdit.ConfirmedQualityOptionIds }) == beforeEdit
                                && (rejectionService.ReviewCalls, rejectionService.CampaignApplyPreparations,
                                    rejectionService.DraftLookupCalls) == otherWork
                                && rejectionService.CampaignDraftPreparations == preparations + 1 && returnedReviews == 1
                                && alerts.Titles.Count == 1
                                && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _) && !coordinator.HasColdCompletionCustody()
                                && runtime.CompletionCustody.ReadActiveRounds() is [var current]
                                && JsonSerializer.Serialize(current, RoundTestJson) == retainedIdentity,
                                "Returned selected-review rejection lost same-page status, exposed new Send/unsafe Apply, or replayed/mutated work.");
                            AssertCompletionFilesUnchanged(runtime, files);
                            MinimalRequireNoMachineValues(page);
                            ui.AssertHealthy();
                            Console.WriteLine("PASS selected draft review rejection retains same-page original-only status without replay or mutation.");
                        }
                        else if (checkAttachedProposalValidationRecovery)
                            await CheckHostedAttachedProposalValidationRecoveryAsync(ui, runtime, fixture, peer, service!, page,
                                request, alerts, before, files, loaded.Value!.SnapshotDigest, () => campaignReads, ClickHostedAsync);
                        else
                            await CheckHostedPreviewCustodyHydrationAsync(contentRoot, ui, runtime, fixture, peer, service!, page,
                                request, alerts, before, files, loaded.Value!.SnapshotDigest, () => approvedPreviewDisplay, stopCleanupCase);
                    }
                    finally
                    {
                        if (checkSelectedDraftReviewRejection)
                        {
                            service!.BeforeCampaignDraftReview = null;
                            service.AfterCampaignDraftReview = null;
                            denyCampaign = false;
                        }
                        Depart(page);
                        Depart(root);
                        await JoinHostedReviewAsync(ui.DrainDispatchedAsyncVoidAsync());
                        var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                            .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .GetValue(coordinator)!;
                        Require(await gate.WaitAsync(TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds)),
                            "Preview custody cleanup did not join the last owner-bound read.");
                        gate.Release();
                    }
                    return;
                }
                await ClickHostedAsync(request);
                if (starter is not null)
                {
                    Require(alerts.Messages.Last().Contains("Street samurai", StringComparison.Ordinal)
                        && alerts.Messages.Last().Contains("Blades", StringComparison.Ordinal),
                        "Troll Starter consent lost the selected role or primary Blades.");
                    Require(DraftPageFieldOrNull<CompletionQualityChoiceDraft>(page, "_qualityDraft") is not null,
                        TrollStarterFailure(page, peer, service!, "Send -> hosted quality review"));
                }
                Require(alerts.Titles.Count == 1 && alerts.Titles[0]
                        == CreationCompletionPage.Copy("Ai.ConsentTitle", "Send this Finish request?"),
                    "The actual hosted request did not obtain exactly one explicit processing consent.");
                var sent = Observe();
                Require(sent.PreferenceReads > initial.PreferenceReads && sent.OpenCalls == 1 && sent.RoundCalls > 0
                    && sent.QualityReviewCalls == 0 && sent.QualityConfirmCalls == 0 && sent.DraftApplyCalls == 0 && sent.CareerApplyCalls == 0,
                    "SETUP: the signed peer must allow AI and serve the current synchronized-source hosted request.");
                var qualityDraft = DraftPageField<CompletionQualityChoiceDraft>(page, "_qualityDraft");
                var expected = qualityDraft.Selection.SelectedOptionIds.Order(StringComparer.Ordinal).ToArray();
                if (starter is not null)
                {
                    var originalIntent = runtime.CompletionCustody.ReadActiveRounds().Single().Original.Open?.Intent;
                    Require(sent.OpenCalls == 1 && sent.RoundCalls == 2
                        && originalIntent is not null && originalIntent.ArchetypeId == CompletionAssistantRules.StreetSamurai
                        && originalIntent.RolePriority is { Kind: CompletionRolePriorityKind.PrimarySkill } priority
                        && priority.SourceSkillId == starter.BladesId
                        && starter.QualityOptionIds.All(expected.Contains)
                        && qualityDraft.Selection.RemovedOriginalOptionIds.Count == 0
                        && qualityDraft.Selection.AcceptedNegativeOptionIds.Count == 0,
                        "Troll Starter lost its transmitted role/focus, duplicated generation, removed authored qualities or invented negative consent.");
                }
                Require(expected.Length is > 0 and <= 32
                    && expected.Distinct(StringComparer.Ordinal).Count() == expected.Length
                    && qualityDraft.Snapshot.Options.Any(option => !option.Original && expected.Contains(option.Id))
                    && qualityDraft.CanConfirm,
                    "SETUP: the real quote must admit a bounded, nonempty bundle containing a new suggested quality.");
                const string choicePrefix = "completion-quality-choice-";
                var checkedIds = MinimalVisible(page).OfType<CheckBox>()
                    .Where(box => box.IsChecked && box.AutomationId?.StartsWith(choicePrefix, StringComparison.Ordinal) == true)
                    .Select(box => box.AutomationId![choicePrefix.Length..]).Order(StringComparer.Ordinal).ToArray();
                Require(checkedIds.SequenceEqual(expected),
                    "The current quality editor did not visibly check every proposed quality exactly once.");
                var previousCheck = CompletionPageControl<CheckBox>(page, choicePrefix + expected[0]);
                var filter = CompletionPageControl<Entry>(page, "completion-quality-search");
                filter.Text = "No matching quality in this fixture";
                Require(!MinimalVisible(page).Contains(previousCheck), "SETUP: filtering must remove the old quality card.");
                previousCheck.IsChecked = false;
                filter.Text = string.Empty;
                var currentCheck = CompletionPageControl<CheckBox>(page, choicePrefix + expected[0]);
                Require(!ReferenceEquals(previousCheck, currentCheck) && currentCheck.IsChecked && qualityDraft.CanConfirm
                    && qualityDraft.Selection.SelectedOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected),
                    "A detached card changed the reviewed hosted selection after filtering.");
                string? excludedQualityId = null;
                if (deselectOptionalQuality)
                {
                    var optional = qualityDraft.Snapshot.Options
                        .Where(option => !option.Original && option.Selectable && option.Type == "Positive"
                            && expected.Contains(option.Id) && loaded.Value!.Lifestyles.Qualities.Authority.Options.Any(source =>
                                source.OptionId == option.Id && source.IsSelectable && source.EligibilityIsExact
                                && source.CountsAgainstKarma && !source.IsFreeOrGranted && source.KarmaCost > 0))
                        .OrderBy(option => option.Id, StringComparer.Ordinal).FirstOrDefault();
                    Require(optional is not null && expected.Length > 1,
                        "SETUP: live deselection needs an optional positive suggestion and at least one quality to keep; grants cannot be removed.");
                    excludedQualityId = optional!.Id;
                    var previousSnapshot = qualityDraft.Snapshot;
                    var previousQuote = previousSnapshot.Status.Quote!;
                    var liveCheck = CompletionPageControl<CheckBox>(page, choicePrefix + excludedQualityId);
                    Require(liveCheck.IsEnabled && liveCheck.IsChecked && MinimalVisible(page).Contains(liveCheck),
                        "The removable suggestion is not a checked, enabled control on the current page.");
                    liveCheck.IsChecked = false;
                    expected = expected.Where(id => id != excludedQualityId).ToArray();
                    Require(qualityDraft.Selection.SelectedOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected)
                        && !qualityDraft.CanConfirm && !CompletionPageControl<Button>(page, "completion-quality-confirm").IsEnabled,
                        "Live deselection did not change the selection and invalidate confirmation of the old quote.");
                    var edited = Observe();
                    Require((edited with { ConfirmedQualityOptionIds = sent.ConfirmedQualityOptionIds }) == sent,
                        "Editing a quality submitted hosted work or wrote the character before cost review.");
                    AssertCompletionFilesUnchanged(runtime, files);
                    await ClickHostedAsync(CompletionPageControl<Button>(page, "completion-quality-review"));
                    var refreshed = DraftPageField<CompletionQualityChoiceDraft>(page, "_qualityDraft");
                    var quote = refreshed.Snapshot.Status.Quote;
                    Require(!ReferenceEquals(qualityDraft, refreshed) && refreshed.Snapshot.Identity != previousSnapshot.Identity
                        && refreshed.Snapshot.Status.Revision == previousSnapshot.Status.Revision + 1
                        && refreshed.Snapshot.Status.State == "awaiting-confirmation"
                        && coordinator.IsCreationCompletionQualityCurrent(refreshed.Snapshot.Identity)
                        && quote is { CanConfirm: true } && quote.ReviewDigest != previousQuote.ReviewDigest
                        && quote.InputsSnapshotDigest == refreshed.Selection.InputsSnapshotDigest
                        && quote.CandidateDigest == refreshed.Selection.CandidateDigest
                        && quote.SelectionDigest == CharacterCreationFinalizationDigest.Compute(refreshed.Selection)
                        && refreshed.Snapshot.Status.Selection!.SelectedOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected)
                        && refreshed.Selection.SelectedOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected)
                        && !refreshed.Selection.SelectedOptionIds.Contains(excludedQualityId) && refreshed.CanConfirm,
                        "Live deselection did not receive a fresh, exact, confirmable quote for only the kept qualities.");
                    var reviewed = Observe();
                    Require((reviewed with { QualityReviewCalls = sent.QualityReviewCalls,
                            ConfirmedQualityOptionIds = sent.ConfirmedQualityOptionIds }) == sent
                        && reviewed.QualityReviewCalls == 1 && alerts.Titles.Count == 1,
                        "Cost review repeated consent, hosted generation, confirmation, or a character write.");
                    var keptChecks = MinimalVisible(page).OfType<CheckBox>()
                        .Where(box => box.IsChecked && box.AutomationId?.StartsWith(choicePrefix, StringComparison.Ordinal) == true)
                        .Select(box => box.AutomationId![choicePrefix.Length..]).Order(StringComparer.Ordinal).ToArray();
                    Require(keptChecks.SequenceEqual(expected)
                        && CompletionPageControl<Button>(page, "completion-quality-confirm").IsEnabled,
                        "The refreshed quality editor did not visibly retain exactly the kept picks and enable confirmation.");
                }
                MinimalRequireNoMachineValues(page);
                AssertCompletionFilesUnchanged(runtime, files);
                int deniedReadsAtDraftReturn = -1, qualityReadsAtDraftReturn = -1;
                if (reviewCashAfterCampaignRefusal)
                {
                    // Deny the real Core draft phase, after the hosted proposal
                    // has been admitted. Keep every other authority check real.
                    service!.BeforeCampaignDraftReview = () => denyCampaign = true;
                    service.AfterCampaignDraftReview = () =>
                    {
                        deniedReadsAtDraftReturn = deniedCampaignReads;
                        qualityReadsAtDraftReturn = peer.ConfirmedQualityReads;
                    };
                }
                await ClickHostedAsync(CompletionPageControl<Button>(page, "completion-quality-confirm"));
                if (starter is not null)
                    Require(DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is not null,
                        TrollStarterFailure(page, peer, service!, "confirmed qualities -> Core draft review"));
                if (reviewCashAfterCampaignRefusal)
                {
                    try
                    {
                        void AssertScopeGuidance()
                        {
                            string scope = CreationCompletionPage.Copy("Scope", string.Empty);
                            Require(scope.Contains("Points or money may remain unspent", StringComparison.Ordinal)
                                && scope.Contains("some equipment and magic choices need manual review", StringComparison.Ordinal)
                                && scope.Contains("Only Apply changes your character.", StringComparison.Ordinal)
                                && MinimalVisible(page).OfType<Label>().Count(label => label.Text == scope) == 1,
                                "The current Starter preview must explain unspent resources, manual review and Apply-only changes.");
                        }

                        void AssertCoreMetric(string key, string fallback, decimal? amount)
                        {
                            string caption = CreationCompletionPage.Copy(key, fallback);
                            string expectedAmount = amount?.ToString("0.##", CultureInfo.CurrentCulture) ?? "—";
                            var metrics = MinimalVisible(page).OfType<Grid>().Where(grid => grid.Children.OfType<Label>()
                                .Any(label => Grid.GetColumn(label) == 0 && label.Text == caption)).ToArray();
                            Require(metrics.Length == 1 && metrics[0].Children.OfType<Label>()
                                    .Any(label => Grid.GetColumn(label) == 1 && label.Text == expectedAmount),
                                $"The visible {caption} must match current Core review: {expectedAmount}.");
                            Console.WriteLine($"Core {caption}: {expectedAmount}");
                            if (amount is null)
                                Console.WriteLine($"FIXTURE LIMIT: Core did not supply {caption}; only unavailable display was verified.");
                        }

                        void AssertRefusedDraft(int preparations)
                        {
                            Require(service!.CampaignDraftPreparations == preparations && service.DraftReviewCalls == 0
                                && deniedReadsAtDraftReturn > 0 && deniedCampaignReads == deniedReadsAtDraftReturn
                                && peer.ConfirmedQualityReads == qualityReadsAtDraftReturn && service.CashCalls == 0
                                && DraftPageField<IReadOnlyList<string>>(page, "_blockers")
                                    .Contains(CharacterCreationCampaignExecutionContext.Blocker, StringComparer.Ordinal)
                                && DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal") is { } retainedProposal
                                && coordinator.IsCreationCompletionProposalCurrent(retainedProposal)
                                && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null
                                && DraftPageField<CharacterCreationStartingNuyenSource[]>(page, "_cashSources").Length == 0
                                && DraftPageFieldOrNull<string>(page, "_cashDigest") is null,
                                "Campaign refusal must stop before any follow-on cash read or admission and retire cash terms.");
                            Require(!MinimalVisible(page).Any(control => control.AutomationId is
                                "creation-completion-cash-roll" or "creation-completion-review" or "creation-completion-apply-draft"),
                                "Campaign-refused suggestions exposed cash review or Apply controls.");
                            AssertCompletionFilesUnchanged(runtime, files);
                        }

                        AssertRefusedDraft(1);
                        // Admit the next operation first. The same preparation hook
                        // then denies its Core phase, so the draft handler also
                        // has to stop without falling back to another cash read.
                        int firstDeniedReads = deniedCampaignReads;
                        denyCampaign = false;
                        await ClickHostedAsync(CompletionPageControl<Button>(page, "creation-completion-review-draft"));
                        AssertRefusedDraft(2);
                        Require(deniedCampaignReads > firstDeniedReads, "The second draft must observe a new refusal.");

                        // Recover through the current real action. This obtains
                        // a fresh issued draft without replaying the hosted work.
                        denyCampaign = false;
                        service.BeforeCampaignDraftReview = null;
                        service.AfterCampaignDraftReview = null;
                        var beforeRefresh = Observe();
                        await ClickHostedAsync(CompletionPageControl<Button>(page, "creation-completion-review-draft"));
                        var freshDraft = DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview");
                        var source = coordinator.GetCreationCompletionDraftStartingCash(freshDraft)
                            ?? throw new InvalidOperationException("Fresh current draft did not issue starting-cash terms.");
                        Require(coordinator.IsCreationCompletionDraftReviewCurrent(freshDraft)
                            && service.CampaignDraftPreparations == 3 && service.DraftReviewCalls == 1
                            && service.CashCalls == 0 && deniedCampaignReads == deniedReadsAtDraftReturn,
                            "Fresh current draft must supply cash without another direct starting-cash read.");
                        // Compare with the independently issued Core draft, without
                        // assuming optional Karma or cash must all be spent.
                        var balances = freshDraft.Review.Balances;
                        AssertScopeGuidance();
                        AssertCoreMetric("KarmaBefore", "Creation Karma remaining", balances.RemainingCreationKarma);
                        AssertCoreMetric("NuyenBefore", "Creation nuyen remaining", balances.RemainingNuyen);
                        AssertCompletionFilesUnchanged(runtime, files);
                        var displayed = DraftPageField<CharacterCreationStartingNuyenSource[]>(page, "_cashSources");
                        Require(displayed.Length == 1 && DraftPageFieldOrNull<string>(page, "_cashDigest") == source.AuthorityDigest
                            && CharacterCreationFinalizationDigest.Compute(displayed[0]) == CharacterCreationFinalizationDigest.Compute(source)
                            && MinimalVisible(page).OfType<Label>().Any(label => label.Text ==
                                CreationKarmaCopy.StartingCash(source.Name, source.Dice, source.Multiplier)),
                            "Fresh draft cash controls must display and select the exact independently issued source.");
                        var roll = CompletionPageControl<Entry>(page, "creation-completion-cash-roll");
                        Require(string.IsNullOrEmpty(roll.Text)
                            && !CompletionPageControl<Button>(page, "creation-completion-review").IsEnabled,
                            "Fresh draft cash must require the player's explicit roll.");
                        int dice = source.Dice * 3;
                        var cashProposal = DraftPageField<CompletionAssistantProposal>(page, "_proposal");
                        var reviewCash = CompletionPageControl<Button>(page, "creation-completion-review");
                        Require(coordinator.IsCreationCompletionProposalCurrent(cashProposal),
                            "The fresh cash terms must belong to a current proposal.");
                        roll.Text = source.Dice.ToString(CultureInfo.InvariantCulture);
                        Require(reviewCash.IsEnabled, "An initial roll must enable Review.");
                        roll.Text = string.Empty;
                        Require(!reviewCash.IsEnabled && coordinator.IsCreationCompletionDraftReviewCurrent(freshDraft),
                            "Clearing a roll must disable Review and preserve the issued draft.");
                        roll.Text = dice.ToString(CultureInfo.InvariantCulture);
                        Require(reviewCash.IsEnabled && coordinator.IsCreationCompletionProposalCurrent(cashProposal)
                            && coordinator.IsCreationCompletionDraftReviewCurrent(freshDraft)
                            && service is HostedCampaignServiceProbe { CampaignReviewPreparations: 0, ReviewCalls: 0 },
                            "Correcting the roll must retain the hosted proposal until explicit Review.");
                        if (expireCampaignReviewAdmission)
                        {
                            var beforeExpiry = Observe();
                            int originalStatusReads = peer.ConfirmedQualityReads, statusReads = peer.QualityReads;
                            int nativeReads = campaignReads, expiredAdmissions = 0;
                            string retainedCustody = JsonSerializer.Serialize(runtime.CompletionCustody.ReadActiveRounds(), RoundTestJson);
                            var previousBeforeRelease = fixture.Keys.BeforeRelease;
                            // Inject the existing typed expiry at the signing seam only after
                            // the original confirmed status succeeds. This tests propagation,
                            // not elapsed time, and never waits for the real admission deadline.
                            fixture.Keys.BeforeRelease = async () =>
                            {
                                if (previousBeforeRelease is not null) await previousBeforeRelease();
                                if (peer.ConfirmedQualityReads == originalStatusReads) return;
                                Require(peer.ConfirmedQualityReads == originalStatusReads + 1,
                                    "Admission expiry must follow exactly one original confirmed-status read.");
                                expiredAdmissions++;
                                throw new AndroidAccountLinkService.NativeCampaignCurrentException(
                                    AndroidAccountLinkService.NativeCampaignCurrentFailure.Expired);
                            };
                            try { await ClickHostedAsync(reviewCash); }
                            finally { fixture.Keys.BeforeRelease = previousBeforeRelease; }
                            var afterExpiry = Observe();
                            Require(expiredAdmissions == 1 && peer.ConfirmedQualityReads == originalStatusReads + 1
                                && peer.QualityReads == statusReads + 1 && campaignReads == nativeReads
                                && DraftPageField<IReadOnlyList<string>>(page, "_blockers")
                                    .SequenceEqual(new[] { "completion.android.campaign-expired" }, StringComparer.Ordinal)
                                && DraftPageFieldOrNull<CharacterCreationCompletionApplyReview>(page, "_review") is null
                                && ReferenceEquals(DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposalNeedingStatus"), cashProposal),
                                "Review admission expiry after successful original status must retain the exact expiry blocker.");
                            Require((afterExpiry with { ConfirmedQualityOptionIds = beforeExpiry.ConfirmedQualityOptionIds }) == beforeExpiry
                                && afterExpiry.ConfirmedQualityOptionIds.SequenceEqual(beforeExpiry.ConfirmedQualityOptionIds)
                                && service is HostedCampaignServiceProbe { CampaignReviewPreparations: 0, ReviewCalls: 0 }
                                && service.CampaignDraftPreparations == 3 && service.CampaignApplyPreparations == 0
                                && service.CashCalls == 0 && service.DraftLookupCalls == 0 && alerts.Titles.Count == 1
                                && coordinator.State.Profile?.Created == false
                                && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _) && !coordinator.HasColdCompletionCustody()
                                && JsonSerializer.Serialize(runtime.CompletionCustody.ReadActiveRounds(), RoundTestJson) == retainedCustody,
                                "Expired Review admission must not read cash, replay, apply, or change creation custody.");
                            Require(!MinimalVisible(page).Any(control => control.AutomationId is
                                    "creation-completion-ai-request" or "creation-completion-ai-resume"
                                    or "creation-completion-apply-draft" or "creation-completion-draft-apply"
                                    or "creation-completion-apply"),
                                "Expired Review admission exposed a new request or an Apply action.");
                            AssertCompletionFilesUnchanged(runtime, files);
                            MinimalRequireNoMachineValues(page);
                            ui.AssertHealthy();
                            Console.WriteLine("PASS hosted Review admission expiry after original status preserves the exact blocker, files and custody without cash or replay");
                            return;
                        }
                        await ClickHostedAsync(reviewCash);
                        var reviewed = DraftPageField<CharacterCreationCompletionApplyReview>(page, "_review");
                        var afterReview = Observe();
                        Require(coordinator.IsCreationCompletionReviewCurrent(reviewed)
                            && service is HostedCampaignServiceProbe { CampaignReviewPreparations: 1, ReviewCalls: 1 }
                            && service.LastStartingCashChoice == new CharacterCreationStartingCashChoice(source.AuthorityDigest, dice)
                            && CharacterCreationFinalizationDigest.Compute(service.LastReviewProposal)
                                == CharacterCreationFinalizationDigest.Compute(freshDraft.Review.Request)
                            && service.CashCalls == 0 && afterReview.OpenCalls == beforeRefresh.OpenCalls
                            && afterReview.RoundCalls == beforeRefresh.RoundCalls
                            && afterReview.QualityReviewCalls == beforeRefresh.QualityReviewCalls
                            && afterReview.QualityConfirmCalls == beforeRefresh.QualityConfirmCalls
                            && afterReview.PreferenceReads == beforeRefresh.PreferenceReads && alerts.Titles.Count == 1
                            && service.ApplyCalls == 0 && service.DraftApplyCalls == 0
                            && service.CampaignApplyPreparations == 0 && coordinator.State.Profile?.Created == false
                            && !MinimalVisible(page).Any(control => control.AutomationId == "creation-completion-ai-request")
                            && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                            "Current Review controls must submit the exact issued cash source without replay or saving.");
                        AssertScopeGuidance();
                        var projection = reviewed.Projection;
                        AssertCoreMetric("KarmaAfter", "Career Karma", projection.KarmaRemaining);
                        AssertCoreMetric("NuyenAfter", "Career nuyen", projection.NuyenRemaining);
                        // Core distinguishes money carried from Creation from the
                        // balance after starting cash. Do not hide losses with cash.
                        (string Id, string Key, string Fallback, decimal Amount)[] resourceLosses =
                        [
                            ("karma", "Loss.Karma", "Creation Karma", projection.KarmaBeforeCarryover - projection.KarmaRemaining),
                            ("nuyen", "Loss.Nuyen", "Creation nuyen", projection.NuyenBeforeCarryover - projection.CarriedNuyen)
                        ];
                        foreach (var loss in resourceLosses)
                        {
                            var labels = MinimalVisible(page).OfType<Label>()
                                .Where(label => label.AutomationId == "creation-completion-loss-" + loss.Id).ToArray();
                            Require(loss.Amount > 0
                                    ? labels.Length == 1 && labels[0].Text == CreationCompletionPage.Copy(loss.Key, loss.Fallback)
                                        + ": " + loss.Amount.ToString("0.##", CultureInfo.CurrentCulture)
                                    : labels.Length == 0,
                                $"Visible {loss.Id} loss must match Core carryover, independently of starting cash.");
                            Console.WriteLine($"Core {loss.Id} carryover loss: {loss.Amount.ToString(CultureInfo.CurrentCulture)}");
                        }
                        AssertCompletionFilesUnchanged(runtime, files);
                        ui.AssertHealthy();
                        Console.WriteLine("PASS hosted campaign refusal stops cash; fresh draft cash reaches current Core Review without a direct cash read");
                    }
                    finally
                    {
                        Depart(page);
                        Depart(root);
                        if (pending is not null) await JoinIssuedPageAsync(pending);
                        await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
                        var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                            .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
                        Require(await gate.WaitAsync(TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds)),
                            "Creation dashboard did not finish its last cash-regression read after leaving.");
                        gate.Release();
                    }
                    return;
                }
                var proposal = DraftPageField<CompletionAssistantProposal>(page, "_proposal");
                Require(service!.CampaignDraftPreparations == 1 && service.DraftReviewCalls == 1,
                    $"Hosted review stopped after {service.CampaignDraftPreparations} prepares and {service.DraftReviewCalls} completions. "
                    + string.Join(",", DraftPageField<IReadOnlyList<string>>(page, "_blockers")));
                var draft = DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview");
                if (starter is not null) AssertTrollStarterReview(starter, page, proposal, draft);
                var confirmed = Observe();
                int confirmedReads = peer.ConfirmedQualityReads;
                Require(confirmedReads >= 3,
                    "The proposal and both draft phases must recheck the confirmed quality selection.");
                Require(confirmed.OpenCalls == sent.OpenCalls && confirmed.RoundCalls == sent.RoundCalls
                    && confirmed.QualityReviewCalls == (deselectOptionalQuality ? 1 : 0)
                    && confirmed.QualityConfirmCalls == 1 && confirmed.DraftReviewCalls == 1
                    && confirmed.DraftApplyCalls == 0 && confirmed.CareerApplyCalls == 0 && confirmed.CashCalls == 0
                    && confirmed.ConfirmedQualityOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected)
                    && proposal.Request.QualityOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected)
                    && proposal.Evaluation.Value?.Selections.QualityOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected) == true
                    && coordinator.IsCreationCompletionProposalCurrent(proposal)
                    && coordinator.IsCreationCompletionDraftReviewCurrent(draft),
                    "Confirmed hosted qualities did not reach the exact, independently issued Core draft review.");
                if (excludedQualityId is not null)
                    Require(!proposal.Request.QualityOptionIds.Contains(excludedQualityId)
                        && !proposal.Evaluation.Value!.Selections.QualityOptionIds.Contains(excludedQualityId)
                        && draft.Review.UpstreamBudget?.Qualities.Qualities.Selections.Select(option => option.OptionId)
                            .Order(StringComparer.Ordinal).SequenceEqual(expected) == true,
                        "The excluded quality survived in the preview or the independently issued draft review.");
                var confirmedOptions = expected;
                int draftPreparations = 1;
                if (checkStarterPlanComparison)
                {
                    try
                    {
                        await CheckStarterPlanComparisonAsync(runtime, page, proposal, draft, loaded.Value!,
                            peer, service, files, Observe, ClickHostedAsync,
                            button =>
                            {
                                ((IButtonController)button).SendClicked();
                                return JoinHostedReviewAsync(ui.DrainDispatchedAsyncVoidAsync());
                            });
                        // Complete the standard save and reopen checks with the retained qualities.
                        // The server's original confirmed choices must remain unchanged.
                        draft = DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview");
                        expected = draft.Review.Request.Selections.QualityOptionIds.Order(StringComparer.Ordinal).ToArray();
                        Require(!expected.SequenceEqual(confirmedOptions), "The alternate must differ from the full proposal.");
                        draftPreparations = service.CampaignDraftPreparations;
                        confirmedReads = peer.ConfirmedQualityReads;
                    }
                    catch
                    {
                        Depart(page);
                        Depart(root);
                        if (pending is not null) await JoinIssuedPageAsync(pending);
                        await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
                        var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                            .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .GetValue(coordinator)!;
                        Require(await gate.WaitAsync(TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds)),
                            "Starter comparison cleanup did not join the last owner-bound read.");
                        gate.Release();
                        throw;
                    }
                }
                Require((await coordinator.ApplyCreationCompletionDraftAsync(draft with { }, "hosted-draft-unissued-clone", true))
                        .Value is null && service.CampaignApplyPreparations == 0 && Observe().DraftApplyCalls == 0,
                    "A copied draft review bypassed issued-review admission.");
                AssertCompletionFilesUnchanged(runtime, files);
                var apply = CompletionPageControl<Button>(page, "creation-completion-apply-draft");
                Require(apply.IsEnabled, "The reviewed hosted quality bundle has no admitted Apply action.");
                await ClickHostedAsync(apply);
                Require(service.CampaignApplyPreparations == 1 && service.DraftApplyCalls == 1,
                    $"Hosted save stopped after {service.CampaignApplyPreparations} prepares and {service.DraftApplyCalls} submissions. "
                    + string.Join(",", DraftPageField<IReadOnlyList<string>>(page, "_blockers")));
                Require(peer.ConfirmedQualityReads > confirmedReads,
                    "Apply did not recheck the hosted quality selection.");
                var applied = DraftPageField<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>>(
                    page, "_draftCompletion");
                Require(applied is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null },
                    "The actual hosted draft Apply did not return a confirmed Core receipt.");
                var receipt = applied.Value!;
                Require(receipt.ReceiptDigest == CharacterCreationCompletionDraftRules.ReceiptDigest(receipt)
                    && coordinator.IsCreationCompletionDraftReceiptCurrent(receipt)
                    && !coordinator.IsCreationCompletionProposalCurrent(proposal)
                    && root.Navigation.NavigationStack.Count == 1 && alerts.Titles.Count == 1,
                    "Draft Apply failed to return to Creation, reused its proposal, or asked for Career loss consent.");
                Depart(page);
                await JoinAppearanceAsync(root, departed);
                Require(!coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                    && !coordinator.HasColdCompletionCustody(),
                    "A confirmed hosted draft still showed as pending after returning to Creation.");
                RequireStarterEntry();
                var cold = ReadSaved();
                Require(cold.ContentRevision == before.ContentRevision + 1 && cold.SavedRevision == cold.ContentRevision
                    && cold.Document.Content == before.Document.Content && coordinator.State.Profile?.Created == false
                    && owners.Capture() == owner,
                    "The linked draft was not saved as exactly one editable Creation revision under the original owner.");
                var reopened = await coordinator.LoadCreationCompletionInputsAsync();
                if (starter is not null)
                {
                    Require(reopened.Value is not null, "Troll Starter reload failed: " + string.Join(",", reopened.Blockers));
                    AssertTrollStarterInputs(starter, reopened.Value!, "after Apply/reload");
                }
                var savedIds = reopened.Value?.Skills.CompositeBaseline?.Selections.QualityOptionIds;
                Require(savedIds is not null && savedIds.Order(StringComparer.Ordinal).SequenceEqual(expected),
                    "The persisted draft lost or changed checked hosted qualities after Apply.");
                if (excludedQualityId is not null)
                    Require(cold.Document.AuxiliaryState.CharacterCreationCompletionDrafts is not null
                        && !savedIds!.Contains(excludedQualityId),
                        "The saved composite draft retained the excluded quality.");
                // The returning Creation dashboard can already be reading prerequisites.
                // Enter the same owner-bound queue as the Qualities page.
                var display = coordinator.State;
                Console.WriteLine("Hosted draft saved once. Checking the Qualities editor.");
                var loadedQualities = await coordinator.LoadCreationQualitiesForDisplayAsync(
                    display, CancellationToken.None);
                Require(loadedQualities.Value is not null && coordinator.IsCreationCatalogDisplayCurrent(display),
                    $"The reopened Qualities editor was unavailable ({loadedQualities.Outcome}, "
                    + string.Join(",", loadedQualities.Blockers) + ").");
                var qualities = loadedQualities.Value!;
                var editor = new CreationQualitiesPhoneDraft();
                Require(editor.Bind(qualities, display)
                    && editor.SelectedOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected)
                    && CreationQualitiesPhoneAuthority.ProjectEditor(qualities, display)
                        .SelectedOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected),
                    "The reopened Qualities editor did not select the exact saved hosted qualities.");
                var persisted = CompletionFiles(runtime);
                var savedCalls = Observe();
                Require(savedCalls.DraftApplyCalls == 1 && savedCalls.CareerApplyCalls == 0
                    && savedCalls.OpenCalls == confirmed.OpenCalls && savedCalls.RoundCalls == confirmed.RoundCalls
                    && savedCalls.QualityReviewCalls == confirmed.QualityReviewCalls
                    && savedCalls.QualityConfirmCalls == confirmed.QualityConfirmCalls,
                    "Apply repeated a hosted request, quality confirmation, or character mutation.");
                CreationCompletionPage? savedPage = null;
                try
                {
                    IssuedPageLifecycle(root, "Refresh");
                    await JoinHostedReviewAsync(ui.DrainDispatchedAsyncVoidAsync());
                    Console.WriteLine("Saved selections matched the editor. Reopening Starter Suggestions.");
                    await ClickHostedAsync(RequireStarterEntry());
                    savedPage = root.Navigation.NavigationStack.Last() as CreationCompletionPage
                        ?? throw new InvalidOperationException("The saved Starter Suggestions route did not open.");
                    Depart(root);
                    Console.WriteLine("Joined saved navigation. Checking the page appearance.");
                    await JoinAppearanceAsync(savedPage, 0);
                    Console.WriteLine("Saved page loaded. Checking the displayed qualities.");
                    const string savedPrefix = "creation-completion-saved-quality:";
                    var labels = MinimalVisible(savedPage).OfType<Label>()
                        .Where(label => label.AutomationId?.StartsWith(savedPrefix, StringComparison.Ordinal) == true).ToArray();
                    Require(labels.Select(label => label.AutomationId![savedPrefix.Length..]).Order(StringComparer.Ordinal)
                            .SequenceEqual(expected),
                        "The reopened Starter suggestions page did not show every saved hosted quality exactly once.");
                    if (excludedQualityId is not null)
                        Require(!editor.SelectedOptionIds.Contains(excludedQualityId)
                            && labels.All(label => label.AutomationId != savedPrefix + excludedQualityId),
                            "The reopened Qualities editor or Starter suggestions page restored the excluded quality.");
                    foreach (var label in labels)
                    {
                        var option = reopened.Value!.Lifestyles.Qualities.Authority.Options
                            .Single(option => option.OptionId == label.AutomationId![savedPrefix.Length..]);
                        Require(label.Text == string.Format(CultureInfo.CurrentCulture,
                                CreationCompletionPage.Copy("Draft.SavedQuality", "{0} · Rating {1}"), option.Name, option.Rating),
                            "The reopened hosted quality lost its accepted name or rating.");
                    }
                    Require(!MinimalVisible(savedPage).OfType<Label>().Any(label => label.TextColor == NativeTheme.Danger),
                        "Reopening the saved hosted draft displayed an error.");
                    MinimalRequireNoMachineValues(savedPage);
                    // A stale gesture from the departed proposal must not repeat Apply.
                    ((IButtonController)apply).SendClicked();
                    if (starter is not null) ((IButtonController)request).SendClicked();
                    await JoinHostedReviewAsync(ui.DrainDispatchedAsyncVoidAsync());
                    Console.WriteLine("Saved page matched. Checking the persisted draft again.");
                    var reread = await coordinator.LoadCreationCompletionInputsAsync();
                    if (starter is not null)
                    {
                        Require(reread.Value is not null, "Troll Starter second reload failed: " + string.Join(",", reread.Blockers));
                        AssertTrollStarterInputs(starter, reread.Value!, "after reopened page/stale Apply");
                    }
                    Require(reread.Value?.Skills.CompositeBaseline?.Selections.QualityOptionIds
                            .Order(StringComparer.Ordinal).SequenceEqual(expected) == true,
                        "The second persisted draft read changed the accepted hosted quality IDs.");
                    var finalCalls = Observe();
                    Require((finalCalls with { ConfirmedQualityOptionIds = savedCalls.ConfirmedQualityOptionIds }) == savedCalls
                        && service.CampaignDraftPreparations == draftPreparations && service.CampaignApplyPreparations == 1
                        && finalCalls.ConfirmedQualityOptionIds.Order(StringComparer.Ordinal).SequenceEqual(confirmedOptions)
                        && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                        "Reopening or a stale Apply repeated work or left unresolved completion custody.");
                    AssertCompletionFilesUnchanged(runtime, persisted);
                    ui.AssertHealthy();
                    Console.WriteLine("PASS hosted request, " + (checkStarterPlanComparison ? "selected alternative" :
                        deselectOptionalQuality ? "live quality deselection" : "all proposed qualities")
                        + ", one draft Apply and persisted reopen; count=" + expected.Length);
                }
                catch (Exception failure)
                {
                    // Preserve the first failure if a slow reader also fails to drain at disposal.
                    Console.Error.WriteLine($"Saved quality verification failed: {failure.GetType().Name}");
                    Console.Error.WriteLine(failure.StackTrace);
                    throw;
                }
                finally
                {
                    // End the page lifetime before disposing its owner. A timed-out UI
                    // callback still owns the pump's single completion slot until it exits.
                    if ((savedPage ?? root.Navigation.NavigationStack.LastOrDefault() as CreationCompletionPage) is { } active)
                        Depart(active);
                    Depart(root);
                    if (pending is not null) await JoinIssuedPageAsync(pending);
                    await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
                    // Cancelled projection workers are not async-void callbacks. Join the
                    // last real reader before the fixture disposes its presenter and files.
                    var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                        .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .GetValue(coordinator)!;
                    Require(await gate.WaitAsync(TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds)),
                        "Creation dashboard did not finish its last read after leaving.");
                    gate.Release();
                }

                Button RequireStarterEntry()
                {
                    var visible = MinimalVisible(root).OfType<Button>().ToArray();
                    var entries = visible.Where(x => x.AutomationId == "creation-completion-open").ToArray();
                    bool pendingSave = coordinator.TryGetPendingCreationCompletion(out _, out _, out _);
                    bool recovery = visible.Any(x => x.AutomationId is "creation-completion-pending-open"
                        or "creation-completion-cold-open");
                    string state = $"entries={entries.Length}, pending={pendingSave}, recovery={recovery}, "
                        + $"linked={coordinator.Account.IsLinked}, wizard={coordinator.State.CreationWizard is not null}";
                    Console.WriteLine("Returning Creation dashboard: " + state);
                    Require(!pendingSave && !recovery && entries.Length == 1 && entries[0].IsEnabled,
                        "Expected one usable visible Starter suggestions action for the saved Creation draft. " + state);
                    return entries[0];
                }

                WorkspaceStoredDocument ReadSaved()
                {
                    // Reopen with the same retained sources and private trust domain as NativeRewardRuntime.
                    var fresh = FileWorkspaceStore.CreateWithRetainedRuleSources(
                        runtime.StateDirectory, runtime.Services.GetRequiredService<ICharacterFileQueries>(),
                        new FileWorkspaceStore.OriginTrustDomain(Path.Combine(runtime.StateDirectory, "app-no-backup", "workspace-origin-custody")));
                    var read = fresh.Get(owner.Owner, workspace);
                    Require(read.Success && read.Value is not null,
                        $"Fresh owner-bound Core store could not read the saved draft ({read.Outcome}, {read.Error}).");
                    return read.Value!;
                }

            }
            finally
            {
                window.Page = null;
                Application.Current = previousApp;
                CultureInfo.CurrentUICulture = previousCulture;
            }
        });
    }

    private static async Task CheckStarterPlanComparisonAsync(NativeRewardRuntime runtime,
        CreationCompletionPage page, CompletionAssistantProposal proposal, CharacterCreationCompletionDraftReview full,
        CharacterCreationCompletionReviewInputs inputs, NativeQualityPeerCounters peer, CompletionServiceProbe service,
        IReadOnlyDictionary<string, string> files, Func<HostedDraftPageObservation> observe,
        Func<Button, Task> clickAsync, Func<Button, Task> dispatchAsync)
    {
        var coordinator = runtime.Coordinator;
        var groups = new[]
        {
            (Group: StarterGroup.Qualities, Key: "qualities"),
            (Group: StarterGroup.Attributes, Key: "attributes"),
            (Group: StarterGroup.Spells, Key: "spells"),
            (Group: StarterGroup.Skills, Key: "skills")
        };
        var changed = coordinator.ChangedStarterGroups(proposal);
        Require(changed.HasFlag(StarterGroup.Qualities) && groups.Count(row => changed.HasFlag(row.Group)) >= 2,
            "SETUP: comparison needs changed Qualities and another changed group; observed " + changed + ".");
        var retained = runtime.CompletionCustody.ReadActiveRounds().Single();
        Require(retained.Quality is { PendingCommand: null } && retained.LastCommand.Round == 2
            && retained.InputsDigest == inputs.SnapshotDigest && coordinator.IsCreationCompletionProposalCurrent(proposal)
            && coordinator.IsCreationCompletionDraftReviewCurrent(full),
            "SETUP: comparison requires a settled original request and its current source-bound Core review.");
        var originalRequest = full.Review.Request;
        var initial = observe();
        var initialOther = (service.ReviewCalls, service.CashCalls, service.CampaignApplyPreparations, service.DraftLookupCalls);
        var confirmedIds = peer.ConfirmedQualityOptionIds.ToArray();
        string fullReason = Reasons();
        var verified = new Dictionary<StarterGroup, CharacterCreationCompletionDraftReview> { [StarterGroup.None] = full };
        RequireSelected(StarterGroup.None, originalRequest);
        var staleApply = CompletionPageControl<Button>(page, "creation-completion-apply-draft");
        var compare = CompletionPageControl<Button>(page, "creation-completion-compare-plans");
        Require(compare.IsEnabled, "A settled successful draft must offer Compare starter plans.");

        // Establish valid alternatives with real Core, independently of what the UI offers.
        // These are read-only status/review calls; none generates another hosted suggestion.
        var valid = new Dictionary<StarterGroup, CharacterCreationCompletionReviewRequest>();
        var rejected = new List<string>();
        foreach (var row in groups.Where(row => changed.HasFlag(row.Group)).Take(2))
        {
            int beforePrepare = service.CampaignDraftPreparations;
            var result = await coordinator.ReviewSelectedDraftAsync(proposal, row.Group, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds));
            if (result is not { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } reviewed, Blockers.Count: 0 })
            {
                string denial = row.Key + " " + result.Outcome + " / " + string.Join(",", result.Blockers);
                // This fixture has no native language until the proposal supplies one.
                // Only admit this specific refusal and its downstream findings.
                Require(result.Outcome == CharacterCreationFoundationOutcomes.Invalid
                    || row.Group == StarterGroup.Skills && valid.ContainsKey(StarterGroup.Qualities)
                    && result is { Outcome: CharacterCreationFoundationOutcomes.Blocked, Value: null, Blockers.Count: > 0 }
                    && service.CampaignDraftPreparations > beforePrepare
                    && result.Blockers.Contains(CharacterCreationSkillsBlockers.NativeLanguageRequired)
                    && result.Blockers.All(code => code == CharacterCreationSkillsBlockers.NativeLanguageRequired
                        || code is "creation-effective-policy-coverage-unavailable" or "creation-essence-source-validation1222")
                    && coordinator.IsCreationCompletionDraftReviewCurrent(full),
                    "Authority unavailable during independent " + denial);
                Console.WriteLine("Excluded comparison candidate " + denial);
                rejected.Add(denial);
                continue;
            }
            var selections = originalRequest.Selections;
            var baseline = inputs.CompositeBaseline?.Selections;
            selections = row.Group switch
            {
                StarterGroup.Qualities => selections with
                { QualityOptionIds = baseline?.QualityOptionIds ?? inputs.Lifestyles.Qualities.SelectedOptionIds },
                StarterGroup.Attributes => selections with
                { AttributeAllocations = inputs.Skills.Attributes.Attributes.Select(attribute =>
                    new CharacterCreationAttributeAllocation(attribute.AttributeId, attribute.PriorityPointsSpent, attribute.KarmaLevels)).ToArray() },
                StarterGroup.Skills => selections with
                {
                    SkillAllocations = inputs.Skills.Allocations, GroupAllocations = inputs.Skills.GroupAllocations,
                    SkillKarmaPurchases = baseline?.SkillKarmaPurchases ?? (inputs.Skills.KarmaPurchasePolicy is null ? null : [])
                },
                StarterGroup.Spells => selections with
                { MagicSelections = selections.MagicSelections with { Spells = (baseline?.MagicSelections ?? inputs.Magic.Selections).Spells } },
                _ => throw new InvalidOperationException("Unknown comparison group.")
            };
            var expected = originalRequest with { Selections = selections };
            Require(coordinator.IsCreationCompletionDraftReviewCurrent(reviewed)
                && CharacterCreationFinalizationDigest.Compute(reviewed.Review.Request) == CharacterCreationFinalizationDigest.Compute(expected),
                "Core alternate did not preserve the source values for " + row.Key + " and every other full-plan selection.");
            valid.Add(row.Group, expected);
            verified.Add(row.Group, reviewed);
            coordinator.RetireUnappliedDraftReview(reviewed);
        }
        Require(valid.ContainsKey(StarterGroup.Qualities),
            "SETUP: leaving the changed qualities at their source values must produce a successful altered Core review. "
                + string.Join("; ", rejected));
        RequireNoWritesOrPaidReplay();
        int reviews = service.DraftReviewCalls, preparations = service.CampaignDraftPreparations;
        int statusReads = peer.ConfirmedQualityReads;
        // Observe the actual loading render before the first review can return.
        // The spinner is in the footer and must not replace the original explanation.
        var footer = DraftPageField<VerticalStackLayout>(page, "_footer");
        string? busyReason = null;
        void ObserveProgress(object? sender, ElementEventArgs args)
        {
            if (args.Element is Grid { AutomationId: "creation-completion-read-busy" })
                busyReason = Reasons();
        }
        footer.ChildAdded += ObserveProgress;
        try { await clickAsync(compare); }
        finally { footer.ChildAdded -= ObserveProgress; }
        Require(busyReason == fullReason, "Compare must retain the current explanation above the busy footer.");
        Require(service.DraftReviewCalls > reviews && service.CampaignDraftPreparations > preparations
            && peer.ConfirmedQualityReads > statusReads,
            "Compare must prepare alternatives through current original-request status and real Core review.");
        var plans = MinimalVisible(page).OfType<Button>()
            .Where(button => button.AutomationId?.StartsWith("creation-completion-plan-", StringComparison.Ordinal) == true).ToArray();
        var expectedIds = groups.Where(row => valid.ContainsKey(row.Group))
            .Select(row => "creation-completion-plan-" + row.Key).Append("creation-completion-plan-full")
            .Order(StringComparer.Ordinal).ToArray();
        Require(plans.Select(button => button.AutomationId!).Order(StringComparer.Ordinal).SequenceEqual(expectedIds),
            "Compare must offer exactly one original and one button per Core-valid alternate, with no invalid or duplicate group.");
        RequireSelected(StarterGroup.None, originalRequest);
        Require(Reasons() == fullReason, "Preparing comparisons changed the selected full-plan explanation.");
        RequirePlanButtons("full");
        var preparedCounts = (service.CampaignDraftPreparations, service.DraftReviewCalls, peer.ConfirmedQualityReads);
        await AssertStaleAsync(compare);
        await AssertStaleAsync(staleApply);

        foreach (var row in groups.Where(row => valid.ContainsKey(row.Group)))
        {
            var alternate = CompletionPageControl<Button>(page, "creation-completion-plan-" + row.Key);
            var detachedFull = CompletionPageControl<Button>(page, "creation-completion-plan-full");
            await dispatchAsync(alternate);
            RequireSelected(row.Group, valid[row.Group]);
            Require(Reasons() != fullReason, "Selecting " + row.Key + " did not change the top explanation.");
            RequirePlanButtons(row.Key);
            await AssertStaleAsync(detachedFull);
            await dispatchAsync(CompletionPageControl<Button>(page, "creation-completion-plan-full"));
            RequireSelected(StarterGroup.None, originalRequest);
            Require(Reasons() == fullReason, "Returning to the original plan did not restore its explanation.");
            RequirePlanButtons("full");
            await AssertStaleAsync(alternate);
        }
        await dispatchAsync(CompletionPageControl<Button>(page, "creation-completion-plan-qualities"));
        RequireSelected(StarterGroup.Qualities, valid[StarterGroup.Qualities]);
        Require((service.CampaignDraftPreparations, service.DraftReviewCalls, peer.ConfirmedQualityReads) == preparedCounts,
            "Selecting already prepared plans repeated status or Core preparation.");
        RequireNoWritesOrPaidReplay();
        Console.WriteLine($"PASS Starter plan comparison: original + {valid.Count} source-consistent Core alternatives; stale controls inert; no paid replay or Apply.");

        string Reasons()
        {
            var body = DraftPageField<VerticalStackLayout>(page, "_body");
            Require(body.Children.Count >= 2 && body.Children[0] is Label title && title.Text == page.Title
                && body.Children[1] is VerticalStackLayout { AutomationId: "creation-completion-rook" } summary
                && summary.Children.FirstOrDefault() is Grid header
                && header.Children.FirstOrDefault() is Label { AutomationId: "creation-completion-rook-heading" } planHeading
                && SemanticProperties.GetHeadingLevel(planHeading) == Microsoft.Maui.SemanticHeadingLevel.Level2,
                "Why this plan? must be the first section below the page title.");
            var labels = MinimalVisible(page).OfType<Label>().ToArray();
            Require(labels.Count(label => label.AutomationId == "creation-completion-rook-heading" && label.Text == "Why this plan?") == 1,
                "The current draft must show one English Why this plan? heading.");
            var reasons = labels.Where(label => label.AutomationId == "creation-completion-rook-reason").ToArray();
            Require(reasons.Length > 0 && reasons.All(label => !string.IsNullOrWhiteSpace(label.Text)),
                "The current draft must show at least one nonempty top reason.");
            return string.Join("\n", reasons.Select(label => label.Text));
        }

        void RequirePlanButtons(string selected)
        {
            var buttons = MinimalVisible(page).OfType<Button>()
                .Where(button => button.AutomationId?.StartsWith("creation-completion-plan-", StringComparison.Ordinal) == true).ToArray();
            Require(buttons.Select(button => button.AutomationId!).Order(StringComparer.Ordinal).SequenceEqual(expectedIds)
                && buttons.All(button => button.IsEnabled == (button.AutomationId != "creation-completion-plan-" + selected)),
                "Exactly the selected prepared plan must be disabled; all alternatives must remain available.");
        }

        void RequireSelected(StarterGroup excluded, CharacterCreationCompletionReviewRequest expected)
        {
            var selected = DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview");
            var reference = verified[excluded];
            Require(DraftPageField<object>(page, "_excludedGroups") is StarterGroup actual && actual == excluded
                && coordinator.IsCreationCompletionDraftReviewCurrent(selected),
                $"The selected {excluded} plan was not the current, issued review.");
            // Core includes the selected witness in AuthorityDigest. Compare that
            // value with the independent review for this plan, while still checking
            // every workspace field against the original runner.
            Require(selected.Binding == reference.Binding
                && (selected.Binding with { AuthorityDigest = full.Binding.AuthorityDigest }) == full.Binding
                && selected.SelectedWitnessDigest == reference.SelectedWitnessDigest
                && selected.OwnerScopeDigest == full.OwnerScopeDigest && selected.OwnerStampDigest == full.OwnerStampDigest
                && selected.Review.Request.InputsSnapshotDigest == inputs.SnapshotDigest,
                $"The {excluded} plan changed workspace, owner or independently reviewed witness.");
            Require(CharacterCreationFinalizationDigest.Compute(selected.Review.Request) == CharacterCreationFinalizationDigest.Compute(expected)
                && selected.Review.ReviewDigest == reference.Review.ReviewDigest
                && (selected.Review.ReviewDigest == full.Review.ReviewDigest) == (excluded == StarterGroup.None)
                && selected.Review.ReviewDigest == CharacterCreationCompletionReviewRules.ComputeReviewDigest(selected.Review)
                && selected.DraftReviewDigest == CharacterCreationCompletionDraftReviewRules.ComputeDigest(selected),
                $"The {excluded} plan changed its verified request, review or an unrelated selection.");
            foreach (var row in groups.Where(row => changed.HasFlag(row.Group)))
                Require(CompletionPageControl<CheckBox>(page, "creation-completion-apply-" + row.Key).IsChecked == (row.Group != excluded),
                    "Plan selection did not update the corresponding " + row.Key + " checkbox.");
            Require(CompletionPageControl<Button>(page, "creation-completion-apply-draft").IsEnabled
                && !MinimalVisible(page).OfType<Button>().Any(button => button.AutomationId == "creation-completion-apply"
                    || excluded != StarterGroup.None && button.AutomationId == "creation-completion-review")
                && DraftPageFieldOrNull<CharacterCreationCompletionApplyReview>(page, "_review") is null,
                "Comparison must preserve Apply draft without a Career finalization shortcut.");
            RequireNoWritesOrPaidReplay();
        }

        async Task AssertStaleAsync(Button button)
        {
            Require(!MinimalVisible(page).Contains(button), "SETUP: stale dispatch needs a detached control.");
            var selected = DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview");
            var excluded = DraftPageField<object>(page, "_excludedGroups");
            string reason = Reasons();
            var counts = (service.CampaignDraftPreparations, service.DraftReviewCalls, peer.ConfirmedQualityReads);
            await dispatchAsync(button); // Deliberately bypass IsEnabled, as a queued native event can.
            Require(ReferenceEquals(selected, DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview"))
                && excluded.Equals(DraftPageField<object>(page, "_excludedGroups")) && Reasons() == reason
                && (service.CampaignDraftPreparations, service.DraftReviewCalls, peer.ConfirmedQualityReads) == counts,
                "A detached comparison/plan/Apply control changed selection or dispatched new review work.");
            RequireNoWritesOrPaidReplay();
        }

        void RequireNoWritesOrPaidReplay()
        {
            var current = observe();
            Require(current.OpenCalls == initial.OpenCalls && current.RoundCalls == initial.RoundCalls
                && current.QualityReviewCalls == initial.QualityReviewCalls && current.QualityConfirmCalls == initial.QualityConfirmCalls
                && current.DraftApplyCalls == 0 && current.CareerApplyCalls == 0 && current.CashCalls == initial.CashCalls
                && (service.ReviewCalls, service.CashCalls, service.CampaignApplyPreparations, service.DraftLookupCalls) == initialOther
                && peer.ConfirmedQualityOptionIds.SequenceEqual(confirmedIds)
                && coordinator.State.Profile?.Created == false
                && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                "Comparison replayed paid/quality work, changed confirmed choices, or started draft/Career Apply.");
            AssertCompletionFilesUnchanged(runtime, files);
        }
    }

    private static async Task PreconditionHostedColdPageOwnerSettingsAsync(
        NativeRewardRuntime runtime, ContinuationAccountFixture fixture)
    {
        // First initialization creates each owner's settings through the real
        // Shell/presenter path. Visit B and return to A before seeding any runner,
        // installing the suggestion peer or capturing the unchanged-file baseline.
        // Validate B's only new file independently before admitting its settings
        // to the baseline covered by every later byte comparison.
        var timeout = TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds);
        var originalOwner = fixture.Owner.Capture();
        Require(originalOwner.IsValid && !originalOwner.Owner.IsLocalSingleUser,
            "SETUP: settings preconditioning requires the original linked owner.");
        await JoinEmptyOwnerAsync(originalOwner);
        string? emptyActiveTabId = runtime.Shell.State.ActiveTabId;
        Require(emptyActiveTabId == "tab-info",
            "SETUP: the validated empty shell must select the default Info tab.");
        var expectedEmptySettings = new JsonObject { ["activeTabId"] = emptyActiveTabId };
        var filesBeforeReplacement = CapturePreconditionFiles();
        await fixture.LinkAsync(HostedColdPageReplacementSubject, HostedColdPageReplacementGrant).WaitAsync(timeout);
        var replacementOwner = fixture.Owner.Capture();
        Require(replacementOwner.IsValid && !replacementOwner.Owner.IsLocalSingleUser
            && replacementOwner.Owner != originalOwner.Owner
            && replacementOwner.AuthorityInstanceId == originalOwner.AuthorityInstanceId
            && replacementOwner.TransitionRevision > originalOwner.TransitionRevision,
            "SETUP: settings preconditioning did not enter the replacement owner.");
        await JoinEmptyOwnerAsync(replacementOwner);
        // Settings use ResolveOwnerDirectory, not the hashed workspace partition.
        string replacementOwnerDirectory = (string)typeof(FileSettingsStore).Assembly
            .GetType("Chummer.Infrastructure.Files.OwnerScopedStatePath", throwOnError: true)!
            .GetMethod("ResolveOwnerDirectory", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, [runtime.StateDirectory, replacementOwner.Owner])!;
        string replacementSettingsPath = Path.GetRelativePath(runtime.StateDirectory,
            Path.Combine(replacementOwnerDirectory, "settings", "global-settings.json"));
        var filesWithReplacementSettings = CapturePreconditionFiles();
        Require(!filesBeforeReplacement.ContainsKey(replacementSettingsPath)
            && filesWithReplacementSettings.Count == filesBeforeReplacement.Count + 1
            && filesWithReplacementSettings.ContainsKey(replacementSettingsPath)
            && filesBeforeReplacement.All(pair => filesWithReplacementSettings.TryGetValue(pair.Key, out string? digest)
                && digest == pair.Value),
            "SETUP: entering the replacement empty owner must only add its own global settings file.");
        JsonNode? replacementSettings;
        try
        {
            replacementSettings = JsonNode.Parse(File.ReadAllText(Path.Combine(runtime.StateDirectory, replacementSettingsPath)));
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("SETUP: replacement empty-owner settings must be valid JSON.");
        }
        Require(runtime.Shell.State.ActiveTabId == emptyActiveTabId
            && JsonNode.DeepEquals(replacementSettings, expectedEmptySettings),
            "SETUP: replacement settings must contain only the empty shell's active tab, with no runner, tab map, preferences or foreign fields.");
        await fixture.LinkAsync("cold-page-private-subject", "hosted-draft-qualities").WaitAsync(timeout);
        var returnedOwner = fixture.Owner.Capture();
        Require(returnedOwner.IsValid && returnedOwner.Owner == originalOwner.Owner
            && returnedOwner.AuthorityInstanceId == originalOwner.AuthorityInstanceId
            && returnedOwner.TransitionRevision > replacementOwner.TransitionRevision,
            "SETUP: settings preconditioning did not restore the original owner in a fresh epoch.");
        await JoinEmptyOwnerAsync(returnedOwner);
        var returnedFiles = CapturePreconditionFiles();
        Require(returnedFiles.Count == filesWithReplacementSettings.Count
            && filesWithReplacementSettings.All(pair => returnedFiles.TryGetValue(pair.Key, out string? digest)
                && digest == pair.Value),
            "SETUP: returning to the original empty owner must preserve every preconditioned file.");

        Dictionary<string, string> CapturePreconditionFiles()
            // No custody or lock-file exclusions during this request-free setup.
            => Directory.EnumerateFiles(runtime.StateDirectory, "*", SearchOption.AllDirectories)
                .ToDictionary(path => Path.GetRelativePath(runtime.StateDirectory, path),
                    path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);

        async Task JoinEmptyOwnerAsync(OwnerContextStamp expectedOwner)
        {
            using var deadline = new CancellationTokenSource(timeout);
            while (NativeAccountInitializationField<int>(runtime, "_workspaceOwnerInitializationScheduled") != 0
                || NativeAccountInitializationField<int>(runtime, "_workspaceOwnerInitializationRequested") != 0)
                await Task.Delay(TimeSpan.FromMilliseconds(10), deadline.Token);

            // Completion of the background task alone can hide a startup failure.
            // Both the raw presenter and public display must be healthy empty Home.
            var shell = runtime.Shell.State;
            var presenter = runtime.Presenter.State;
            var display = runtime.Coordinator.State;
            var route = runtime.Coordinator.CaptureInitialPhoneRouteReadiness();
            Require(fixture.Owner.Capture() == expectedOwner
                && route.Kind == PhoneInitialRouteReadinessKind.Ready && route.Owner == expectedOwner
                && route.WorkspaceId is null && !route.HasProfile
                && !NativeAccountInitializationField<bool>(runtime, "_workspaceOwnerInitializationPending")
                && shell.OwnerContext == expectedOwner && shell.ActiveWorkspaceId is null
                && presenter.Session.OwnerContext == expectedOwner && presenter.Session.ActiveWorkspaceId is null
                && display.Session.OwnerContext == expectedOwner && display.Session.ActiveWorkspaceId is null
                && presenter.DisplayOwnerContext is null && display.DisplayOwnerContext is null
                && presenter.WorkspaceId is null && presenter.Profile is null
                && display.WorkspaceId is null && display.Profile is null
                && shell.OpenWorkspaces.Count == 0 && presenter.OpenWorkspaces.Count == 0
                && display.OpenWorkspaces.Count == 0 && runtime.Coordinator.OnlineCharacters.Count == 0
                && shell.Error is null && presenter.Error is null
                && fixture.ListRows.Count == 0 && fixture.ListResponse is null && fixture.LastWrite is null
                && fixture.CompletionRequests == 0 && runtime.CompletionCustody.ReadActiveRounds().Length == 0
                && !runtime.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                "SETUP: owner settings preconditioning must finish with empty rosters and no runner, write or completion request.");
        }
    }

    private static async Task CheckHostedColdPageRestartAsync(string contentRoot, IssuedPageUiContext ui,
        NativeRewardRuntime runtime, ContinuationAccountFixture fixture, NativeQualityPeerCounters peer,
        CompletionServiceProbe service, BuildPage oldRoot, CreationCompletionPage page, Button request, IssuedPageAlerts alerts,
        WorkspaceStoredDocument saved, IReadOnlyDictionary<string, string> files, string expectedInputsDigest, Window window,
        Func<NativePageBase, long, Task> joinAppearanceAsync, Func<Button, Task> clickAsync, Func<int> campaignReads,
        bool validUnavailable, bool changeOwnerDuringRecovery)
    {
        var owner = fixture.Owner.Capture();
        var timeout = TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds);
        var respond = fixture.CompletionResponse!;
        var commands = new List<(string Path, CompletionRoundRequest Command, JsonObject Body)>();
        CompletionRoundRequest? lostCommand = null;
        bool peerRestored = false;
        const string privatePayload = "synthetic-cold-restart-private-payload";
        const string unavailableCode = "completion.round.primary-observation-unavailable";
        const string unavailableTraceId = "1234567890abcdef1234567890abcdef";
        string? unavailableResponse = null;
        if (validUnavailable)
        {
            // The Android parser accepts exactly these recovery fields. This is
            // Rejected/ServerRejected with reconciliation, not InvalidResponse.
            unavailableResponse = JsonSerializer.Serialize(new
            {
                code = unavailableCode, recoverOriginalIdentity = true, traceId = unavailableTraceId
            });
            using var error = JsonDocument.Parse(unavailableResponse);
            Require(typeof(AndroidAccountLinkService)
                    .GetMethod("ValidCompletionErrorMetadata", BindingFlags.Static | BindingFlags.NonPublic)!
                    .Invoke(null, new object[] { error.RootElement, unavailableCode }) is true,
                "SETUP: unavailable recovery must use the Android parser's accepted error envelope.");
        }
        Require(!MinimalVisible(page).Any(control => control.AutomationId == "creation-completion-ai-status")
            && runtime.CompletionCustody.ReadActiveRounds().Length == 0 && fixture.CompletionRequests == 0,
            "SETUP: original-request status must be absent before any unresolved Send.");
        fixture.CompletionResponse = (path, body) =>
        {
            var command = body.Deserialize<CompletionRoundRequest>(RoundTestJson)!;
            commands.Add((path, command, (JsonObject)body.DeepClone()));
            if (lostCommand is not null)
            {
                var read = lostCommand with { Open = null, Round = null, ExpectedVersion = null, Quality = null };
                Require(JsonNode.DeepEquals(body, JsonSerializer.SerializeToNode(read, RoundTestJson))
                    && (path == RoundRoute + "/operations/" + CompletionHostedIdentity.OperationId(lostCommand)
                        || path == RoundRoute + "/status"),
                    "Cold-page recovery changed the original identity, disclosed a payload or dispatched a mutation.");
                if (!path.EndsWith("/status", StringComparison.Ordinal)) return new(System.Net.HttpStatusCode.NotFound);
                return peerRestored ? respond(path, body)
                    : CompletionRaw(unavailableResponse ?? ("{\"code\":\"completion.round.unavailable\",\"detail\":\"" + privatePayload
                        + "\",\"account\":\"hosted-draft-qualities\"}"), System.Net.HttpStatusCode.ServiceUnavailable);
            }
            var response = respond(path, body);
            if (path == RoundRoute + "/round" && command.Round == 2)
            {
                // The signed synthetic peer processed the actual consented command;
                // lose its reply before the page can adopt any suggestions.
                lostCommand = command;
                response.Dispose();
                throw new System.Net.Http.HttpRequestException(privatePayload);
            }
            return response;
        };
        try
        {
            await clickAsync(request);
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            var retained = runtime.CompletionCustody.ReadActiveRounds().Single();
            string identity = JsonSerializer.Serialize(retained, RoundTestJson);
            int originalPreparations = service.CampaignDraftPreparations;
            Require(lostCommand is not null && commands.Count == 3 && fixture.CompletionRequests == 3
                && peer.OpenCalls == 1 && peer.RoundCalls == 2
                && retained.SameOwner(owner) && retained.CanRead(owner) && retained.Workspace == saved.Id.Value
                && retained.InputsDigest == expectedInputsDigest && retained.LastCommand.Round == 2
                && JsonSerializer.Serialize(retained.LastCommand, RoundTestJson) == JsonSerializer.Serialize(lostCommand, RoundTestJson)
                && alerts.Titles.SequenceEqual(new[] { CreationCompletionPage.Copy("Ai.ConsentTitle", "Send this Finish request?") }),
                "SETUP: cold-page recovery requires one consented Send with its exact dispatched original retained after reply loss.");
            Button oldStatus = RequireRecovery(runtime, page, service, alerts, owner);
            string directory = Path.Combine(runtime.StateDirectory, "completion-private");
            string envelope = Path.Combine(directory, CreationCompletionCustodyJournal.FileName);
            string marker = directory + CreationCompletionCustodyJournal.ExpectedSuffix;
            byte[] envelopeBytes = File.ReadAllBytes(envelope), markerBytes = File.ReadAllBytes(marker);
            Require(ReferenceEquals(await page.Navigation.PopAsync(false), page), "The lost-reply page did not close.");
            Depart(page);
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Depart(oldRoot);
            window.Page = null;
            ((IButtonController)oldStatus).SendClicked();
            ((IButtonController)request).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(commands.Count == 3 && fixture.CompletionRequests == 3 && alerts.Titles.Count == 1,
                "Closing the lost-reply page dispatched recovery or replayed Send/consent.");

            CompletionServiceProbe? coldService = null;
            // Reinitialize a fresh account service from the retained synthetic stores,
            // then reconstruct the runtime without injecting page, proposal or custody objects.
            var (coldAccount, coldOwners) = await fixture.CreateFreshAccountAsync().WaitAsync(timeout);
            var coldOwner = coldOwners.Capture();
            Require(!ReferenceEquals(coldAccount, fixture.Account) && !ReferenceEquals(coldOwners, fixture.Owner)
                && coldOwner.Owner == owner.Owner && coldOwner.AuthorityInstanceId != owner.AuthorityInstanceId
                && retained.SameOwner(coldOwner) && retained.CanRead(coldOwner),
                "SETUP: fresh account authority did not retain the same owner's exact original read permission.");
            await using var cold = new NativeRewardRuntime(contentRoot, linkedOwners: coldOwners,
                accountService: coldAccount, retainedStateDirectory: runtime.StateDirectory,
                retainedRuleSources: true, creationCompletion: true, creationFinalization: true,
                productionCreationOverview: true, creationPrerequisite: true, creationAttributes: true, creationSkills: true,
                completionServiceDecorator: inner => coldService = new CompletionServiceProbe(inner, ui),
                // The linked roster contains a rule-environment pointer. Recreate
                // the client over this runtime's stores and fresh owner authority.
                ruleEnvironmentsFactory: services => new WorkspaceRuleEnvironmentClient(
                    services.GetRequiredService<IWorkspaceStore>(), services.GetRequiredService<IOwnerContextAccessor>(),
                    services.GetRequiredService<ICharacterSourceDataResolver>(), services.GetRequiredService<ICharacterFileQueries>()));
            cold.Id = saved.Id;
            await cold.Coordinator.InitializeAsync();
            await AccountStartupTask(cold.Coordinator).WaitAsync(timeout);
            await cold.Shell.InitializeAsync(default);
            await cold.Presenter.InitializeAsync(default);
            await cold.Presenter.LoadAsync(saved.Id, default);
            Require(!ReferenceEquals(cold.Coordinator, runtime.Coordinator)
                && !ReferenceEquals(cold.CompletionCustody, runtime.CompletionCustody)
                && !ReferenceEquals(cold.Presenter, runtime.Presenter) && coldOwners.Capture() == coldOwner,
                "SETUP: cold-page recovery reused the original runtime graph.");
            var root = new BuildPage(cold.Coordinator);
            var scroll = (IScrollViewController)(ScrollView)root.Content!;
            scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
            var shell = new Shell();
            shell.Items.Add(new ShellContent { Content = root });
            CreationCompletionPage? fresh = null;
            try
            {
                window.Page = shell;
                await joinAppearanceAsync(root, 0);
                await clickAsync(CompletionPageControl<Button>(root, "creation-completion-open"));
                fresh = (CreationCompletionPage)root.Navigation.NavigationStack.Last();
                Depart(root);
                using var freshAlerts = new IssuedPageAlerts(fresh, window, confirmation => confirmation.SetResult(false));
                await freshAlerts.PreflightAsync();
                await joinAppearanceAsync(fresh, 0);
                Button status = RequireRecovery(cold, fresh, coldService!, freshAlerts, coldOwner);
                Require(!ReferenceEquals(fresh, page) && !ReferenceEquals(status, oldStatus)
                    && commands.Count == 3 && fixture.CompletionRequests == 3 && freshAlerts.Titles.Count == 0,
                    "Opening the reconstructed page dispatched work, reused a control or requested fresh consent.");
                await clickAsync(status);
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                var reads = commands.Skip(3).ToArray();
                string expectedRead = JsonSerializer.Serialize(retained.LastCommand with
                    { Open = null, Round = null, ExpectedVersion = null, Quality = null }, RoundTestJson);
                Require(reads.Length == 2 && fixture.CompletionRequests == 5
                    && reads[0].Path == RoundRoute + "/operations/" + CompletionHostedIdentity.OperationId(retained.LastCommand)
                    && reads[1].Path == RoundRoute + "/status"
                    && reads.All(read => JsonSerializer.Serialize(read.Command, RoundTestJson) == expectedRead
                        && JsonNode.DeepEquals(read.Body, JsonNode.Parse(expectedRead)))
                    && freshAlerts.Titles.Count == 0 && alerts.Titles.Count == 1
                    && envelopeBytes.SequenceEqual(File.ReadAllBytes(envelope))
                    && markerBytes.SequenceEqual(File.ReadAllBytes(marker)),
                    "Fresh-page status did not exclusively read the exact original or changed its durable custody.");
                RequireRecovery(cold, fresh, coldService!, freshAlerts, coldOwner);
                ui.AssertHealthy();
                Console.WriteLine("PASS hosted cold-page " + (validUnavailable ? "valid unavailable" : "original")
                    + " status: consented Send lost reply, page closed, runtime reconstructed, fresh page opens without dispatch; explicit exact-original reads retain unresolved custody, no resend/Review/Apply/save/revision/Created change or account/payload disclosure");
                if (changeOwnerDuringRecovery)
                {
                    Button retryStatus = RequireRecovery(cold, fresh, coldService!, freshAlerts, coldOwner);
                    Require(!ReferenceEquals(retryStatus, status) && !ReferenceEquals(retryStatus, oldStatus),
                        "SETUP: delayed recovery needs a fresh original-status control.");
                    var statusHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var releaseStatus = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var statusResponse = fixture.CompletionResponse!;
                    var recoveryDisplay = fresh.Suggestions.Observed!.Display;
                    var recoveryMessages = freshAlerts.Messages.ToArray();
                    long appearance = IssuedPageField<long>(fresh, "_appearanceGeneration");
                    int qualityReads = peer.QualityReads, preferenceReads = fixture.StarterAiPreferenceReads;
                    int heldResponses = 0;
                    CompletionRoundResponse? lateResponse = null;
                    Task? pendingStatus = null;
                    var originalOwnerRows = fixture.ListRows;
                    Require(originalOwnerRows.Count == 1 && fixture.ListResponse is null,
                        "SETUP: the original account must own the single fixture roster row.");
                    const string otherSubject = HostedColdPageReplacementSubject;
                    const string otherGrant = HostedColdPageReplacementGrant;
                    peerRestored = true;
                    fixture.CompletionResponse = (path, body) =>
                    {
                        System.Net.Http.HttpResponseMessage? response = null;
                        try
                        {
                            // Authorization runs in the fixture before this hook. The
                            // status peer then performs the real, potentially costly quote.
                            bool isStatus = path == RoundRoute + "/status";
                            response = statusResponse(path, body);
                            if (isStatus)
                            {
                                string json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                                lateResponse = JsonSerializer.Deserialize<CompletionRoundResponse>(json, RoundTestJson);
                                Require(response.StatusCode == System.Net.HttpStatusCode.OK
                                    && lateResponse is { QualityBundle.State: "awaiting-confirmation", QualityBundle.Quote.CanConfirm: true }
                                    && AndroidAccountLinkService.ValidCompletionQualityObservation(lateResponse, retained.LastCommand)
                                    && ++heldResponses == 1,
                                    "SETUP: hold exactly one valid, confirmable original Quality response from the existing peer.");
                                response.Content.Dispose();
                                response.Content = new RunnerGrantsWaitContent(async () =>
                                {
                                    statusHeld.TrySetResult();
                                    await releaseStatus.Task.WaitAsync(timeout);
                                }, json);
                            }
                            return response;
                        }
                        catch (Exception error)
                        {
                            // Recovery deliberately converts transport/setup exceptions
                            // to blockers. Preserve the test failure before that boundary.
                            statusHeld.TrySetException(error);
                            response?.Dispose();
                            throw;
                        }
                    };
                    OwnerContextStamp replacementOwner;
                    int campaignReadsAtRelease;
                    Exception? setupFailure = null;
                    Grid? checkingProgress = null;
                    ActivityIndicator? checkingSpinner = null;
                    try
                    {
                        pendingStatus = ui.BeginAsyncVoid(() => ((IButtonController)retryStatus).SendClicked());
                        await Task.WhenAny(statusHeld.Task, pendingStatus).WaitAsync(timeout);
                        // Observe hook failures first, even if recovery has already
                        // swallowed them and completed the page callback successfully.
                        if (statusHeld.Task.IsCompleted) await statusHeld.Task;
                        if (pendingStatus.IsCompleted)
                        {
                            await pendingStatus;
                            throw new InvalidOperationException("SETUP: original-status callback completed before its response could remain held.");
                        }
                        Require(statusHeld.Task.IsCompletedSuccessfully,
                            "SETUP: original-status response was not held.");
                        Require(!pendingStatus.IsCompleted && fresh.Suggestions.Recovering
                            && commands.Count == 7 && fixture.CompletionRequests == 7 && peer.QualityReads == qualityReads + 1
                            && coldOwners.Capture() == coldOwner && lateResponse is not null,
                            "SETUP: the original status request must already be in flight before changing accounts.");
                        checkingProgress = CompletionPageControl<Grid>(fresh, "creation-completion-read-busy");
                        checkingSpinner = CompletionPageControl<ActivityIndicator>(fresh, "creation-completion-read-progress");
                        var checkingStatus = CompletionPageControl<Label>(fresh, "creation-completion-read-status");
                        var checkingCount = checkingProgress.Children.OfType<Label>()
                            .Single(control => control.AutomationId == "creation-completion-stage-count");
                        var checkingBar = checkingProgress.Children.OfType<ProgressBar>()
                            .Single(control => control.AutomationId == "creation-completion-stage-progress");
                        Require(CompletionPageControl<Button>(fresh, "creation-completion-stop-waiting").IsEnabled
                            && !MinimalVisible(fresh).Any(control => control.AutomationId is "creation-completion-cancel"
                                or "creation-completion-ai-cancel"),
                            "A pending status read must offer local exit without discarding or canceling the original.");
                        Require(checkingSpinner.IsRunning
                            && checkingStatus.Text == CreationCompletionPage.Copy("Ai.CheckingOriginal",
                                "Checking the original request and reviewing its suggestions. This may take a while…"),
                            "The held original check must visibly spin and explain the pending original request.");
                        Require(!checkingCount.IsVisible && string.IsNullOrEmpty(checkingCount.Text) && !checkingBar.IsVisible
                            && !MinimalVisible(fresh).Any(control => control.AutomationId is
                                "creation-completion-stage-count" or "creation-completion-stage-progress"),
                            "The held original check exposed round counts or determinate progress.");
                        RequireNoCompetingRecoveryUi();
                        campaignReadsAtRelease = campaignReads();

                        // Both account services share only the synthetic retained credential
                        // stores. Rehydrate the cold service through its real account boundary
                        // while the response body (and workspace activation gate) remain held.
                        // LinkAsync changes the account but does not partition ListRows.
                        // Replace the synthetic server roster before either runtime can read as B.
                        fixture.ListRows = new JsonArray();
                        await fixture.LinkAsync(otherSubject, otherGrant).WaitAsync(timeout);
                        await JoinOwnerDisplayAsync(runtime, fixture.Owner.Capture(), "replacement-original-display", statusMustRemainHeld: true);
                        await coldAccount.InitializeAsync().WaitAsync(timeout);
                        replacementOwner = coldOwners.Capture();
                        var hiddenDisplay = cold.Coordinator.State;
                        Require(replacementOwner.IsValid && !replacementOwner.Owner.IsLocalSingleUser
                            && replacementOwner.Owner != coldOwner.Owner && replacementOwner != coldOwner
                            && replacementOwner.AuthorityInstanceId == coldOwner.AuthorityInstanceId
                            && replacementOwner.TransitionRevision > coldOwner.TransitionRevision
                            && fixture.Owner.Capture().Owner == replacementOwner.Owner
                            && !pendingStatus.IsCompleted && !releaseStatus.Task.IsCompleted
                            // The presenter retains the old display while recovery owns
                            // the activation gate; the public coordinator must hide it.
                            && cold.Presenter.State.DisplayOwnerContext == coldOwner
                            && cold.Presenter.State.Session.OwnerContext == coldOwner
                            && hiddenDisplay.DisplayOwnerContext != coldOwner && hiddenDisplay.Session.OwnerContext != coldOwner
                            && hiddenDisplay.WorkspaceId is null && hiddenDisplay.Profile is null
                            && !cold.Coordinator.IsCreationCompletionRecoveryOwnerCurrent(recoveryDisplay)
                            && IssuedPageField<long>(fresh, "_appearanceGeneration") == appearance
                            && ReferenceEquals(Shell.Current?.CurrentPage, fresh),
                            "SETUP: replacement account authority must precede the late response, with the old page still present.");
                    }
                    catch (Exception error)
                    {
                        setupFailure = error;
                        throw;
                    }
                    finally
                    {
                        releaseStatus.TrySetResult();
                        try
                        {
                            if (pendingStatus is not null)
                                await pendingStatus.WaitAsync(timeout);
                        }
                        catch (Exception error) when (setupFailure is not null)
                        {
                            throw new AggregateException("Cold-page owner setup and callback cleanup both failed.", setupFailure, error);
                        }
                        finally { fixture.CompletionResponse = statusResponse; }
                    }
                    await JoinOwnerDisplayAsync(cold, replacementOwner, "replacement-cold-display");
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                    // An empty Home has no runner to authorize a read. Send must
                    // remain fenced even though B has no access to A's request.
                    var replacementCustody = await cold.Coordinator.ReadCreationCompletionAiCustodyAsync().WaitAsync(timeout);
                    bool sendBlocked = await cold.Coordinator.HasCreationCompletionAiCustodyAsync().WaitAsync(timeout);
                    Require(coldOwners.Capture() == replacementOwner
                        && cold.Coordinator.State.Session.OwnerContext == replacementOwner
                        && cold.Coordinator.State.DisplayOwnerContext is null
                        && cold.Coordinator.State.WorkspaceId is null && cold.Coordinator.State.Profile is null
                        && replacementCustody == RunnerSessionCoordinator.CompletionAiCustodyState.Unavailable
                        && sendBlocked, "An empty replacement Home did not keep Send blocked.");
                    Require(!retained.SameOwner(replacementOwner) && !retained.CanRead(replacementOwner),
                        "The replacement account could read the original account's private request.");
                    RequireLateRecoveryRejected();
                    await ClickStaleControlsAsync();

                    // Returning to A must not revive the late response or any old approval.
                    fixture.ListRows = originalOwnerRows;
                    await fixture.LinkAsync("cold-page-private-subject", "hosted-draft-qualities").WaitAsync(timeout);
                    await JoinOwnerDisplayAsync(runtime, fixture.Owner.Capture(), "return-original-display");
                    await coldAccount.InitializeAsync().WaitAsync(timeout);
                    var returnedOwner = coldOwners.Capture();
                    await JoinOwnerDisplayAsync(cold, returnedOwner, "return-cold-display");
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                    Require(returnedOwner.Owner == coldOwner.Owner && returnedOwner != coldOwner
                        && returnedOwner.AuthorityInstanceId == coldOwner.AuthorityInstanceId
                        && returnedOwner.TransitionRevision > replacementOwner.TransitionRevision
                        && retained.SameOwner(returnedOwner) && retained.CanRead(returnedOwner)
                        && !cold.Coordinator.IsCreationCompletionRecoveryOwnerCurrent(recoveryDisplay),
                        "Returning to the original account revived its obsolete page authority or lost readable original custody.");
                    RequireLateRecoveryRejected();
                    await ClickStaleControlsAsync();
                    ui.AssertHealthy();
                    Console.WriteLine("PASS hosted cold-page in-flight owner change: valid original Quality response is rejected after account replacement; returning to the original account cannot revive private Quality, approval or dispatch, and original custody remains byte-for-byte protected");

                    async Task ClickStaleControlsAsync()
                    {
                        foreach (var control in new[] { oldStatus, status, retryStatus, request })
                            ((IButtonController)control).SendClicked();
                        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                        RequireLateRecoveryRejected();
                    }

                    void RequireLateRecoveryRejected()
                    {
                        Require(checkingProgress is { IsVisible: false } && checkingSpinner is { IsRunning: false }
                            && !MinimalVisible(fresh).Any(control => control.AutomationId is
                                "creation-completion-read-busy" or "creation-completion-read-progress" or "creation-completion-read-status"
                                or "creation-completion-stage-count" or "creation-completion-stage-progress"),
                            "The retired original check left its spinner running or progress visible.");
                        RequireNoCompetingRecoveryUi();
                        var recoveredReads = commands.Skip(5).ToArray();
                        Require(heldResponses == 1 && recoveredReads.Length == 2 && fixture.CompletionRequests == 7
                            && recoveredReads[0].Path == reads[0].Path && recoveredReads[1].Path == reads[1].Path
                            && recoveredReads.All(read => JsonSerializer.Serialize(read.Command, RoundTestJson) == expectedRead
                                && JsonNode.DeepEquals(read.Body, JsonNode.Parse(expectedRead)))
                            && peer.OpenCalls == 1 && peer.RoundCalls == 2 && peer.QualityReads == qualityReads + 1
                            && peer.Reviews == 0 && peer.QualityConfirmCalls == 0 && peer.ConfirmedQualityReads == 0
                            && peer.ConfirmedQualityOptionIds.Count == 0 && fixture.StarterAiPreferenceReads == preferenceReads
                            && campaignReads() == campaignReadsAtRelease
                            && freshAlerts.Titles.Count == 0 && freshAlerts.Messages.SequenceEqual(recoveryMessages) && alerts.Titles.Count == 1
                            && fixture.LastWrite is null
                            && fixture.BusinessPaths.All(path => path == "/api/v2/install-linking/continuation/workspaces/list")
                            && new[] { service, coldService! }.All(observed => observed.DraftReviewCalls == 0 && observed.ReviewCalls == 0
                                && observed.DraftApplyCalls == 0 && observed.ApplyCalls == 0 && observed.CashCalls == 0
                                && observed.DraftLookupCalls == 0 && observed.CampaignApplyPreparations == 0)
                            && service.CampaignDraftPreparations == originalPreparations && coldService!.CampaignDraftPreparations == 0,
                            "Late original recovery or stale callbacks requested consent, approved Quality, dispatched more work or wrote for either account.");
                        Require(cold.Coordinator.CreationCompletionQualitySnapshot() is null
                            && !cold.Coordinator.IsCreationCompletionQualityCurrent(CharacterCreationFinalizationDigest.Compute(retained))
                            && !cold.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                            && !cold.Coordinator.HasColdCompletionCustody()
                            && DraftPageField<object>(fresh, "_busy") is false
                            && fresh.Suggestions.Pending is null
                            && !fresh.Suggestions.Recovering
                            && DraftPageFieldOrNull<CompletionQualityChoiceDraft>(fresh, "_qualityDraft") is null
                            && DraftPageFieldOrNull<CompletionAssistantProposal>(fresh, "_proposal") is null
                            && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(fresh, "_draftReview") is null
                            && DraftPageFieldOrNull<CharacterCreationCompletionApplyReview>(fresh, "_review") is null
                            && !MinimalVisible(fresh).Any(control => control.AutomationId?.StartsWith("completion-quality-", StringComparison.Ordinal) == true
                                || control.AutomationId is "creation-completion-open" or "creation-completion-ai-request"
                                    or "creation-completion-ai-status" or "creation-completion-ai-resume" or "creation-completion-preview"
                                    or "creation-completion-review" or "creation-completion-review-selected" or "creation-completion-review-draft"
                                    or "creation-completion-apply-draft" or "creation-completion-draft-apply"
                                    or "creation-completion-cold-open" or "creation-completion-apply"),
                            "A late response exposed private Quality or an incomplete-creation/new-request action after the account change.");
                        Require(cold.CompletionCustody.ReadActiveRounds() is [var current]
                            && JsonSerializer.Serialize(current, RoundTestJson) == identity
                            && envelopeBytes.SequenceEqual(File.ReadAllBytes(envelope))
                            && markerBytes.SequenceEqual(File.ReadAllBytes(marker)),
                            "An account change or late response modified, retired or replaced the protected original request.");
                        RequirePrivatePresentation(fresh, freshAlerts);
                        string text = MinimalVisibleText(fresh) + string.Join("\n", freshAlerts.Titles.Concat(freshAlerts.Messages));
                        Require(!new[] { otherSubject, otherGrant, replacementOwner.Owner.Value }
                                .Concat(lateResponse!.QualityBundle!.Selection!.SelectedOptionIds)
                                .Any(value => text.Contains(value, StringComparison.Ordinal)),
                            "Late original recovery disclosed replacement-account or private Quality identifiers.");
                        AssertCompletionFilesUnchanged(cold, files);
                    }

                    void RequireNoCompetingRecoveryUi()
                    {
                        var visible = MinimalVisible(fresh).ToArray();
                        Require(!visible.Any(control => control.AutomationId?.StartsWith("completion-quality-", StringComparison.Ordinal) == true
                                || control.AutomationId is "creation-completion-ai-request" or "creation-completion-ai-status"
                                    or "creation-completion-ai-resume" or "creation-completion-ai-cancel"
                                    or "creation-completion-ai-discard-settled" or "creation-completion-cold-open")
                            && !visible.OfType<Label>().Any(label => label.Text == CreationCompletionPage.Copy("Quality.Title", "Review qualities")
                                || label.Text == CreationCompletionPage.Copy("Quality.Pending",
                                    "Your last choice is awaiting confirmation. Check its status before making another choice.")
                                || label.Text == CreationCompletionPage.Copy("Quality.Expired",
                                    "This quality review has expired. Check the original request before making another choice. Your character has not changed.")),
                            "The original check exposed obsolete Quality prompts or a competing recovery/new-request action.");
                    }

                    async Task JoinOwnerDisplayAsync(NativeRewardRuntime graph, OwnerContextStamp expectedOwner, string stage,
                        bool statusMustRemainHeld = false)
                    {
                        using var deadline = new CancellationTokenSource(timeout);
                        try
                        {
                            // Changed precedes worker completion and can omit failure.
                            // Join coalesced initialization, as the account runtime tests
                            // do, without reading owner-bound State inside a notification.
                            while (NativeAccountInitializationField<int>(graph, "_workspaceOwnerInitializationScheduled") != 0
                                || NativeAccountInitializationField<int>(graph, "_workspaceOwnerInitializationRequested") != 0)
                            {
                                if (statusMustRemainHeld && pendingStatus!.IsCompleted)
                                {
                                    await pendingStatus;
                                    throw new InvalidOperationException("SETUP: original status completed while the replacement display was still pending.");
                                }
                                await Task.Delay(TimeSpan.FromMilliseconds(10), deadline.Token);
                            }
                        }
                        catch (OperationCanceledException error) when (deadline.IsCancellationRequested)
                        {
                            throw new TimeoutException("Cold-page owner display initialization did not finish: " + stage, error);
                        }
                        // Worker completion can hide an initialization failure. Compare
                        // the raw presenter with the owner-filtered public display using
                        // booleans only; never log owner stamps, payloads or error text.
                        var shellState = graph.Shell.State;
                        var presenterState = graph.Presenter.State;
                        var displayState = graph.Coordinator.State;
                        var route = graph.Coordinator.CaptureInitialPhoneRouteReadiness();
                        bool ready = route.Kind == PhoneInitialRouteReadinessKind.Ready && route.Owner == expectedOwner;
                        // The replacement account has no runner. Home can omit the display
                        // stamp only when no workspace or profile survives in either view.
                        bool emptyHome = stage is ("replacement-original-display" or "replacement-cold-display")
                            && route.WorkspaceId is null && !route.HasProfile
                            && shellState.ActiveWorkspaceId is null
                            && presenterState.WorkspaceId is null && presenterState.Profile is null
                            && presenterState.Session.ActiveWorkspaceId is null
                            && presenterState.DisplayOwnerContext is null
                            && displayState.WorkspaceId is null && displayState.Profile is null
                            && displayState.Session.ActiveWorkspaceId is null
                            && displayState.DisplayOwnerContext is null;
                        bool loaded = route.WorkspaceId is not null && route.HasProfile
                            && shellState.ActiveWorkspaceId == route.WorkspaceId
                            && presenterState.WorkspaceId == route.WorkspaceId && presenterState.Profile is not null
                            && presenterState.Session.ActiveWorkspaceId == route.WorkspaceId
                            && presenterState.DisplayOwnerContext == expectedOwner
                            && displayState.WorkspaceId == route.WorkspaceId && displayState.Profile is not null
                            && displayState.Session.ActiveWorkspaceId == route.WorkspaceId
                            && displayState.DisplayOwnerContext == expectedOwner;
                        if (stage is "replacement-original-display" or "replacement-cold-display")
                            Require(fixture.ListRows.Count == 0 && emptyHome
                                && shellState.OpenWorkspaces.Count == 0 && presenterState.OpenWorkspaces.Count == 0
                                && displayState.OpenWorkspaces.Count == 0 && graph.Coordinator.OnlineCharacters.Count == 0,
                                "The replacement account must have an empty fixture, local and online roster, with no original-owner runner displayed.");
                        Require(ready && (emptyHome || loaded)
                            && shellState.OwnerContext == expectedOwner && presenterState.Session.OwnerContext == expectedOwner
                            && displayState.Session.OwnerContext == expectedOwner
                            && (!statusMustRemainHeld || (pendingStatus is { IsCompleted: false } && !releaseStatus.Task.IsCompleted))
                            && !NativeAccountInitializationField<bool>(graph, "_workspaceOwnerInitializationPending")
                            && graph.Presenter.State.Error is null && graph.Shell.State.Error is null,
                            "Owner initialization settled without the expected healthy display: " + stage);
                    }
                }
                else if (validUnavailable)
                {
                    // The peer processed round two before losing its reply. Restore
                    // only its real status response; a fresh page action must read it.
                    Button retryStatus = RequireRecovery(cold, fresh, coldService!, freshAlerts, coldOwner);
                    Require(!ReferenceEquals(retryStatus, status) && !ReferenceEquals(retryStatus, oldStatus),
                        "Unavailable recovery reused an earlier status control instead of offering a fresh check.");
                    int qualityReads = peer.QualityReads, preferenceReads = fixture.StarterAiPreferenceReads;
                    peerRestored = true;
                    await clickAsync(retryStatus);
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                    var recoveredReads = commands.Skip(5).ToArray();
                    Require(recoveredReads.Length == 2 && fixture.CompletionRequests == 7
                        && recoveredReads[0].Path == reads[0].Path && recoveredReads[1].Path == reads[1].Path
                        && recoveredReads.All(read => JsonSerializer.Serialize(read.Command, RoundTestJson) == expectedRead
                            && JsonNode.DeepEquals(read.Body, JsonNode.Parse(expectedRead)))
                        && peer.QualityReads == qualityReads + 1 && peer.OpenCalls == 1 && peer.RoundCalls == 2
                        && peer.Reviews == 0 && peer.QualityConfirmCalls == 0
                        && fixture.StarterAiPreferenceReads == preferenceReads
                        && freshAlerts.Titles.Count == 0 && alerts.Titles.Count == 1
                        && fixture.LastWrite is null
                        && fixture.BusinessPaths.All(path => path == "/api/v2/install-linking/continuation/workspaces/list"),
                        "Restored status did not exclusively read the original or replayed Send, consent or a write.");
                    var recovered = cold.CompletionCustody.ReadActiveRounds().Single();
                    var snapshot = cold.Coordinator.CreationCompletionQualitySnapshot();
                    if (snapshot is null || !cold.Coordinator.IsCreationCompletionQualityCurrent(snapshot.Identity))
                    {
                        var blockers = DraftPageField<IReadOnlyList<string>>(fresh, "_blockers");
                        throw new InvalidOperationException("The restored request has no current Quality snapshot."
                            + $" sourceSyncRequired={blockers.Contains("completion.android.source-sync-required")}"
                            + $" stale={blockers.Contains("completion.ooda.stale")}"
                            + $" checkOriginal={blockers.Contains("completion.android.original-recovery-required")}"
                            + $" unavailable={blockers.Contains("completion.android.selection-unavailable")}");
                    }
                    var quality = DraftPageField<CompletionQualityChoiceDraft>(fresh, "_qualityDraft");
                    var visible = MinimalVisible(fresh).ToArray();
                    var state = cold.Coordinator.State;
                    Require(recovered.SameOwner(coldOwner) && recovered.CanRead(coldOwner)
                        && recovered.Workspace == retained.Workspace && recovered.InputsDigest == retained.InputsDigest
                        && recovered.ScopeDigest == retained.ScopeDigest
                        && recovered.ContentRevision == retained.ContentRevision && recovered.SavedRevision == retained.SavedRevision
                        && JsonSerializer.Serialize(recovered.Original, RoundTestJson) == JsonSerializer.Serialize(retained.Original, RoundTestJson)
                        && JsonSerializer.Serialize(recovered.LastCommand, RoundTestJson) == JsonSerializer.Serialize(retained.LastCommand, RoundTestJson)
                        && CompletionHostedIdentity.OperationId(recovered.LastCommand) == CompletionHostedIdentity.OperationId(retained.LastCommand)
                        && recovered.Quality is { Confirmed: false, PendingCommand: null }
                        && quality.Snapshot is { PendingCommand: false, Status.State: "awaiting-confirmation", Status.Quote.CanConfirm: true }
                        && quality.Snapshot.Identity == CharacterCreationFinalizationDigest.Compute(recovered)
                        && cold.Coordinator.IsCreationCompletionQualityCurrent(quality.Snapshot.Identity)
                        && quality.CanConfirm && CompletionPageControl<Button>(fresh, "completion-quality-confirm").IsEnabled
                        && !visible.Any(control => control.AutomationId is "creation-completion-open" or "creation-completion-ai-request"
                            or "creation-completion-ai-resume" or "creation-completion-preview" or "creation-completion-review"
                            or "creation-completion-review-selected" or "creation-completion-review-draft"
                            or "creation-completion-apply-draft" or "creation-completion-draft-apply"
                            or "completion-quality-continue" or "creation-completion-cold-open" or "creation-completion-apply")
                        && DraftPageField<object>(fresh, "_busy") is false && fresh.Suggestions.Pending is null
                        && DraftPageFieldOrNull<CompletionAssistantProposal>(fresh, "_proposal") is null
                        && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(fresh, "_draftReview") is null
                        && DraftPageFieldOrNull<CharacterCreationCompletionApplyReview>(fresh, "_review") is null
                        && !cold.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                        && !cold.Coordinator.HasColdCompletionCustody() && fixture.Owner.Capture() == owner
                        && state.DisplayOwnerContext == coldOwner && state.Session.OwnerContext == coldOwner
                        && state.WorkspaceId == saved.Id && state.Session.ActiveWorkspaceId == saved.Id
                        && state.ContentRevision == saved.ContentRevision && state.SavedRevision == saved.SavedRevision
                        && state.Profile?.Created == false
                        && new[] { service, coldService! }.All(observed => observed.DraftReviewCalls == 0 && observed.ReviewCalls == 0
                            && observed.DraftApplyCalls == 0 && observed.ApplyCalls == 0 && observed.CashCalls == 0
                            && observed.DraftLookupCalls == 0 && observed.CampaignApplyPreparations == 0)
                        && service.CampaignDraftPreparations == originalPreparations,
                        "Restored original status did not open its current unconfirmed Quality review without creation changes.");
                    RequirePrivatePresentation(fresh, freshAlerts);
                    AssertCompletionFilesUnchanged(cold, files);
                    ui.AssertHealthy();
                    Console.WriteLine("PASS hosted cold-page valid unavailable recovery: a fresh explicit original-status check restores the same operation's Quality review without resend, save, creation or private-message disclosure");
                }
            }
            finally
            {
                if (fresh is not null) Depart(fresh);
                Depart(root);
                window.Page = null;
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            }

            Button RequireRecovery(NativeRewardRuntime graph, CreationCompletionPage currentPage,
                CompletionServiceProbe probe, IssuedPageAlerts currentAlerts, OwnerContextStamp expectedOwner)
            {
                var visible = MinimalVisible(currentPage).ToArray();
                var status = visible.OfType<Button>().SingleOrDefault(control => control.AutomationId == "creation-completion-ai-status");
                var state = graph.Coordinator.State;
                Require(status is { IsEnabled: true }
                    && status.Text == CreationCompletionPage.Copy("Ai.Status", "Check original AI request")
                    && !visible.Any(control => control.AutomationId is "creation-completion-open" or "creation-completion-ai-request"
                        or "creation-completion-ai-resume" or "creation-completion-preview" or "creation-completion-review"
                        or "creation-completion-review-selected" or "creation-completion-review-draft"
                        or "creation-completion-apply-draft" or "creation-completion-draft-apply"
                        or "completion-quality-continue" or "creation-completion-cold-open"
                        or "creation-completion-apply" or "completion-quality-confirm")
                    && DraftPageField<object>(currentPage, "_busy") is false
                    && currentPage.Suggestions.Pending is null
                    && DraftPageFieldOrNull<CompletionAssistantProposal>(currentPage, "_proposal") is null
                    && DraftPageFieldOrNull<CompletionQualityChoiceDraft>(currentPage, "_qualityDraft") is null
                    && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(currentPage, "_draftReview") is null
                    && DraftPageFieldOrNull<CharacterCreationCompletionApplyReview>(currentPage, "_review") is null
                    && graph.CompletionCustody.ReadActiveRounds() is [var current]
                    && JsonSerializer.Serialize(current, RoundTestJson) == identity
                    && current.SameOwner(expectedOwner) && current.CanRead(expectedOwner)
                    && !graph.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                    && !graph.Coordinator.HasColdCompletionCustody()
                    && fixture.Owner.Capture() == owner
                    && state.DisplayOwnerContext == expectedOwner && state.Session.OwnerContext == expectedOwner
                    && state.WorkspaceId == saved.Id && state.Session.ActiveWorkspaceId == saved.Id
                    && state.ContentRevision == saved.ContentRevision && state.SavedRevision == saved.SavedRevision
                    && state.Profile?.Created == false && peer.OpenCalls == 1 && peer.RoundCalls == 2
                    && peer.Reviews == 0 && peer.QualityConfirmCalls == 0
                    && new[] { service, probe }.All(observed => observed.DraftReviewCalls == 0 && observed.ReviewCalls == 0
                        && observed.DraftApplyCalls == 0 && observed.ApplyCalls == 0 && observed.CashCalls == 0
                        && observed.DraftLookupCalls == 0 && observed.CampaignApplyPreparations == 0)
                    && service.CampaignDraftPreparations == originalPreparations
                    && (ReferenceEquals(probe, service) || probe.CampaignDraftPreparations == 0),
                    "Lost-reply recovery lost unresolved original-only status or admitted proposal, save or creation changes.");
                RequirePrivatePresentation(currentPage, currentAlerts);
                AssertCompletionFilesUnchanged(graph, files);
                return status!;
            }

            void RequirePrivatePresentation(CreationCompletionPage currentPage, IssuedPageAlerts currentAlerts)
            {
                string text = MinimalVisibleText(currentPage) + string.Join("\n", currentAlerts.Titles.Concat(currentAlerts.Messages));
                Require(!new[] { privatePayload, "cold-page-private-subject", "hosted-draft-qualities", "continuation-test-token", owner.Owner.Value,
                        saved.Id.Value, retained.InputsDigest, retained.Original.OpenId,
                        CompletionHostedIdentity.OperationId(retained.LastCommand), JsonSerializer.Serialize(retained.Original, RoundTestJson) }
                    .Any(value => text.Contains(value, StringComparison.Ordinal)),
                    "Original-request recovery disclosed account, request identity or private payload details.");
                if (validUnavailable)
                    Require(!text.Contains(unavailableTraceId, StringComparison.Ordinal)
                        && !text.Contains(unavailableCode, StringComparison.Ordinal),
                        "Unavailable recovery disclosed the private trace or transport error code.");
                MinimalRequireNoMachineValues(currentPage);
            }
        }
        finally { fixture.CompletionResponse = respond; }

        static void Depart(NativePageBase current)
        {
            if (IssuedPageField<int>(current, "_subscribed") == 1) IssuedPageLifecycle(current, "OnDisappearing");
        }
    }

    private static async Task CheckHostedAttachedProposalValidationRecoveryAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, ContinuationAccountFixture fixture, NativeQualityPeerCounters peer,
        CompletionServiceProbe service, CreationCompletionPage page, Button request, IssuedPageAlerts alerts,
        WorkspaceStoredDocument saved, IReadOnlyDictionary<string, string> files, string expectedInputsDigest,
        Func<int> campaignReads, Func<Button, Task> clickAsync)
    {
        var coordinator = runtime.Coordinator;
        var owner = fixture.Owner.Capture();
        long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
        long selection = coordinator.SaveFeedbackContext.Selection;
        var respond = fixture.CompletionResponse!;
        var commands = new List<(string Path, CompletionRoundRequest Command)>();
        bool recoveryOnly = false;
        int injectedFailures = 0;
        CompletionAssistantProposal? attached = null;
        string? identityAtFailure = null;
        fixture.CompletionResponse = (path, body) =>
        {
            commands.Add((path, body.Deserialize<CompletionRoundRequest>(RoundTestJson)!));
            if (recoveryOnly)
                return CompletionRaw("{\"code\":\"completion.round.unavailable\"}",
                    System.Net.HttpStatusCode.ServiceUnavailable);
            return respond(path, body);
        };
        try
        {
            await clickAsync(request);
            var original = runtime.CompletionCustody.ReadActiveRounds().Single();
            string originalRequest = JsonSerializer.Serialize(original.Original, RoundTestJson);
            string originalCommand = JsonSerializer.Serialize(original.LastCommand, RoundTestJson);
            var quality = DraftPageField<CompletionQualityChoiceDraft>(page, "_qualityDraft");
            var confirm = CompletionPageControl<Button>(page, "completion-quality-confirm");
            Require(peer.OpenCalls == 1 && peer.RoundCalls == 2 && peer.QualityConfirmCalls == 0
                && original.SameOwner(owner) && original.CanRead(owner) && original.Workspace == saved.Id.Value
                && original.InputsDigest == expectedInputsDigest && original.LastCommand.Round == 2
                && quality.CanConfirm && confirm.IsEnabled && alerts.Titles.Count == 1
                && alerts.Titles[0] == CreationCompletionPage.Copy("Ai.ConsentTitle", "Send this Finish request?"),
                "SETUP: validation recovery requires one consented Send with actual original custody and a confirmable quote.");
            var initialReviews = (service.DraftReviewCalls, service.ReviewCalls, service.CashCalls);
            int initialPreparations = service.CampaignDraftPreparations;
            // This peer requires one human Quality confirmation before attaching
            // its proposal. Fail the first real draft validation after attachment;
            // never plant a proposal/custody field or send/confirm a second time.
            service.BeforeCampaignDraftReview = () =>
            {
                attached = DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal");
                var retained = runtime.CompletionCustody.ReadActiveRounds().Single();
                Require(attached is not null && coordinator.IsCreationCompletionProposalCurrent(attached)
                    && retained.SameOwner(owner) && retained.CanRead(owner) && retained.Workspace == saved.Id.Value
                    && JsonSerializer.Serialize(retained.Original, RoundTestJson) == originalRequest
                    && JsonSerializer.Serialize(retained.LastCommand, RoundTestJson) == originalCommand
                    && retained.Quality is { PendingCommand: null },
                    "SETUP: the injected exception must follow actual proposal attachment with the original settled command.");
                identityAtFailure = JsonSerializer.Serialize(retained, RoundTestJson);
                injectedFailures++;
                throw new IOException("Synthetic attached-proposal draft validation failure.");
            };
            await clickAsync(confirm);
            Require(injectedFailures == 1 && attached is not null && identityAtFailure is not null
                && service.CampaignDraftPreparations == initialPreparations + 1
                && (service.DraftReviewCalls, service.ReviewCalls, service.CashCalls) == initialReviews
                && peer.QualityConfirmCalls == 1
                && peer.ConfirmedQualityOptionIds.Order(StringComparer.Ordinal)
                    .SequenceEqual(quality.Selection.SelectedOptionIds.Order(StringComparer.Ordinal)),
                "The fixture did not throw from the first attached proposal's actual draft validation.");
            var settledCounts = Counts();
            int beforeStaleGestures = commands.Count;
            Button status = RequireRecovery("after attached-proposal validation exception");
            // Retained native controls must not reopen consent or repeat either
            // the paid Send or the already committed Quality confirmation.
            ((IButtonController)request).SendClicked();
            ((IButtonController)confirm).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(commands.Count == beforeStaleGestures && Counts() == settledCounts && injectedFailures == 1,
                "Detached Send/confirmation replayed work after proposal validation failed.");
            RequireRecovery("after detached Send/Quality confirmation clicks");

            recoveryOnly = true;
            int beforeStatus = commands.Count;
            await clickAsync(status);
            var reads = commands.Skip(beforeStatus).ToArray();
            string expectedRead = JsonSerializer.Serialize(original.LastCommand with
                { Open = null, Round = null, ExpectedVersion = null, Quality = null }, RoundTestJson);
            Require(reads.Length == 1 && reads[0].Path == RoundRoute + "/quality-status"
                && JsonSerializer.Serialize(reads[0].Command, RoundTestJson) == expectedRead
                && Counts() == settledCounts && injectedFailures == 1,
                "Same-page status must read only the original confirmed operation without new permission, validation or commit.");
            RequireRecovery("after original status read");
            ui.AssertHealthy();
            Console.WriteLine("PASS attached-proposal validation exception retains same-page original-only status recovery.");
        }
        finally
        {
            service.BeforeCampaignDraftReview = null;
            fixture.CompletionResponse = respond;
        }

        (int Open, int Paid, int QualityReview, int QualityConfirm, int DraftPrepare, int DraftReview,
            int Cash, int CareerReview, int DraftApply, int CareerApply, int DraftLookup, int Permission, int Preference) Counts()
            => (peer.OpenCalls, peer.RoundCalls, peer.Reviews, peer.QualityConfirmCalls,
                service.CampaignDraftPreparations, service.DraftReviewCalls, service.CashCalls, service.ReviewCalls,
                service.DraftApplyCalls, service.ApplyCalls, service.DraftLookupCalls, campaignReads(), fixture.StarterAiPreferenceReads);

        Button RequireRecovery(string checkpoint)
        {
            void Check(bool condition, string message) =>
                Require(condition, $"Attached-proposal validation recovery ({checkpoint}): {message}");

            var visible = MinimalVisible(page).ToArray();
            var statusButtons = visible.OfType<Button>()
                .Where(button => button.AutomationId == "creation-completion-ai-status").ToArray();
            Check(statusButtons.Length == 1,
                $"Expected exactly one visible original-status button (found {statusButtons.Length}).");
            var status = statusButtons[0];
            Check(status.IsEnabled, "The original-status button is disabled.");
            Check(status.Text == CreationCompletionPage.Copy("Ai.Status", "Check original AI request"),
                "The original-status button has the wrong label.");
            Check(ReferenceEquals(Shell.Current?.CurrentPage, page), "The original page is no longer current.");
            Check(IssuedPageField<long>(page, "_appearanceGeneration") == appearance,
                "The page appearance generation changed.");
            Check(coordinator.SaveFeedbackContext.Selection == selection, "The workspace selection changed.");
            Check(fixture.Owner.Capture() == owner, "The owner context changed.");
            Check(coordinator.State.WorkspaceId == saved.Id, "The workspace identity changed.");
            Check(coordinator.State.Profile?.Created == false, "The runner is no longer an unfinished creation.");
            Check(coordinator.State.ContentRevision == saved.ContentRevision, "The content revision changed.");
            Check(coordinator.State.SavedRevision == saved.SavedRevision, "The saved revision changed.");
            Check(DraftPageField<object>(page, "_busy") is false, "The page is still busy.");
            Check(page.Suggestions.Pending is null, "The AI request is still running.");
            Check(DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null,
                "A draft review remains available.");
            Check(DraftPageFieldOrNull<CharacterCreationCompletionApplyReview>(page, "_review") is null,
                "An Apply review remains available.");
            Check(DraftPageField<CharacterCreationStartingNuyenSource[]>(page, "_cashSources").Length == 0,
                "Starting cash sources remain available.");
            Check(DraftPageFieldOrNull<string>(page, "_cashDigest") is null, "A starting cash digest remains available.");
            foreach (string hiddenId in new[] { "creation-completion-ai-request", "creation-completion-ai-resume",
                "creation-completion-apply-draft", "creation-completion-draft-apply", "creation-completion-apply",
                "completion-quality-confirm", "completion-quality-review" })
                Check(!visible.Any(element => element.AutomationId == hiddenId), $"A work control is visible: {hiddenId}.");
            Check(alerts.Titles.Count == 1, "The consent alert count changed.");
            Check(service.DraftApplyCalls == 0, "Draft Apply work was issued.");
            Check(service.ApplyCalls == 0, "Career Apply work was issued.");
            Check(!coordinator.TryGetPendingCreationCompletion(out _, out _, out _), "A pending completion is available.");
            Check(!coordinator.HasColdCompletionCustody(), "Cold completion custody is available.");
            Check(runtime.CompletionCustody.ReadActiveRounds() is [var current]
                && JsonSerializer.Serialize(current, RoundTestJson) == identityAtFailure,
                "The original custody changed.");
            AssertCompletionFilesUnchanged(runtime, files);
            MinimalRequireNoMachineValues(page);
            return status;
        }
    }

    private static async Task CheckHostedPreviewCustodyHydrationAsync(string contentRoot, IssuedPageUiContext ui,
        NativeRewardRuntime runtime, ContinuationAccountFixture fixture, NativeQualityPeerCounters peer,
        CompletionServiceProbe service, CreationCompletionPage page, Button request, IssuedPageAlerts alerts,
        WorkspaceStoredDocument saved, IReadOnlyDictionary<string, string> files, string expectedRequestInputsDigest,
        Func<CharacterOverviewState?> approvedPreviewDisplay,
        HostedPreviewStopCleanupCase? stopCleanupCase = null)
    {
        var coordinator = runtime.Coordinator;
        var owner = fixture.Owner.Capture();
        var original = coordinator.State;
        var originalInputs = DraftPageField<CharacterCreationCompletionReviewInputs>(page, "_inputs");
        var initialReviews = (service.DraftReviewCalls, service.ReviewCalls, service.CashCalls);
        long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
        long selection = coordinator.SaveFeedbackContext.Selection;
        var timeout = TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds);
        var replyHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseReply = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sendContext = new HostedPreviewAwaitContext(ui, hold: false);
        var commands = new List<(string Path, CompletionRoundRequest Command)>();
        var respond = fixture.CompletionResponse!;
        CharacterWorkspaceId? secondFixtureWorkspace = null;
        Task? pending = null;
        Require(CreationCompletionPage.Supports(original) && original.Profile?.Created == false
            && original.CreationWizard?.BuildMethod == CharacterCreationBuildMethods.Priority
            && original.WorkspaceId == saved.Id && original.Session.ActiveWorkspaceId == saved.Id
            && original.DisplayOwnerContext == owner && original.Session.OwnerContext == owner
            && original.ContentRevision == saved.ContentRevision && original.SavedRevision == saved.SavedRevision
            && (long)DraftPageField<object>(page, "_completionSelectionGeneration") == selection
            && coordinator.IsCreationCompletionInputsCurrent(originalInputs),
            "SETUP: Preview custody requires the actual current linked/saved unfinished Priority page.");

        fixture.CompletionResponse = (path, body) =>
        {
            var command = body.Deserialize<CompletionRoundRequest>(RoundTestJson)!;
            commands.Add((path, command));
            // Deliberately uncertain, read-only recovery. An unavailable status
            // must retain the original paid fence rather than retry Open/Run.
            if (path.Contains("/operations/", StringComparison.Ordinal))
                return new(System.Net.HttpStatusCode.NotFound);
            if (path.EndsWith("/status", StringComparison.Ordinal))
                return CompletionRaw("{\"code\":\"completion.round.unavailable\"}",
                    System.Net.HttpStatusCode.ServiceUnavailable);
            if (path.EndsWith("/cancel", StringComparison.Ordinal))
                return CompletionRaw("{\"code\":\"completion.round.unavailable\"}",
                    System.Net.HttpStatusCode.ServiceUnavailable);
            var response = respond(path, body);
            if (path.EndsWith("/round", StringComparison.Ordinal) && command.Round == 2)
            {
                string json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                response.Content.Dispose();
                response.Content = new RunnerGrantsWaitContent(async () =>
                {
                    replyHeld.TrySetResult();
                    await releaseReply.Task.WaitAsync(timeout);
                }, json);
            }
            return response;
        };

        try
        {
            if (stopCleanupCase == HostedPreviewStopCleanupCase.EmptyBeforeDispatch)
            {
                await CheckStopBeforeDispatchAsync();
                return;
            }
            pending = ui.BeginAsyncVoid(() =>
            {
                var previous = SynchronizationContext.Current;
                if (stopCleanupCase is not null) SynchronizationContext.SetSynchronizationContext(sendContext);
                try { ((IButtonController)request).SendClicked(); }
                finally { SynchronizationContext.SetSynchronizationContext(previous); }
            });
            await replyHeld.Task.WaitAsync(timeout);
            // BuildAiAsync replaces display inputs with policy inputs before consent.
            // Bind both the actual request and custody to the fixture's independent
            // policy read, never to the pre-click display digest or custody itself.
            var requestInputs = DraftPageField<CharacterCreationCompletionReviewInputs>(page, "_inputs");
            var retained = runtime.CompletionCustody.ReadActiveRounds().Single();
            string identity = JsonSerializer.Serialize(retained, RoundTestJson);
            string consentTitle = CreationCompletionPage.Copy("Ai.ConsentTitle", "Send this Finish request?");
            bool firstAlertIsConsentTitle = alerts.Titles.Count > 0 && alerts.Titles[0] == consentTitle;
            Require(!pending.IsCompleted && peer.OpenCalls == 1 && peer.RoundCalls == 2
                && retained.SameOwner(owner) && retained.CanRead(owner) && retained.Workspace == saved.Id.Value
                && coordinator.IsCreationCompletionInputsCurrent(requestInputs)
                && requestInputs.SnapshotDigest == expectedRequestInputsDigest
                && retained.InputsDigest == expectedRequestInputsDigest && retained.LastCommand.Round == 2
                && alerts.Titles.Count == 1
                && alerts.Titles[0] == CreationCompletionPage.Copy("Ai.ConsentTitle", "Send this Finish request?"),
                "SETUP: one explicitly consented original request must be durable before its held reply. "
                + $"(pendingCompleted={pending.IsCompleted}, openCalls={peer.OpenCalls}, roundCalls={peer.RoundCalls}, "
                + $"sameOwner={retained.SameOwner(owner)}, canRead={retained.CanRead(owner)}, "
                + $"workspaceMatches={retained.Workspace == saved.Id.Value}, "
                + $"inputsDigestMatches={retained.InputsDigest == expectedRequestInputsDigest}, "
                + $"requestInputsMatch={requestInputs.SnapshotDigest == expectedRequestInputsDigest}, "
                + $"requestInputsCurrent={coordinator.IsCreationCompletionInputsCurrent(requestInputs)}, "
                + $"retainedRoundIsTwo={retained.LastCommand.Round == 2}, alertsCount={alerts.Titles.Count}, "
                + $"firstAlertIsConsentTitle={firstAlertIsConsentTitle}, "
                + $"consentTitleCount={alerts.Titles.Count(title => title == consentTitle)}).");
            if (stopCleanupCase is { } stopCase)
            {
                await CheckStopCleanupAsync(stopCase);
                return;
            }
            // Observe the actual consent and roster-driven session projections.
            // Session identity may change; the approved profile authority may not.
            var approved = approvedPreviewDisplay();
            var dispatched = coordinator.State;
            Require(approved is not null && !ReferenceEquals(dispatched.Session, approved.Session)
                && ReferenceEquals(dispatched.Profile, approved.Profile)
                && coordinator.IsCreationFinalizationDisplayCurrent(approved)
                && coordinator.IsCreationCompletionInputsCurrent(requestInputs)
                && fixture.Owner.Capture() == owner && coordinator.SaveFeedbackContext.Selection == selection
                && approved.DisplayOwnerContext == owner && approved.Session.OwnerContext == owner
                && dispatched.DisplayOwnerContext == owner && dispatched.Session.OwnerContext == owner
                && approved.WorkspaceId == saved.Id && approved.Session.ActiveWorkspaceId == saved.Id
                && dispatched.WorkspaceId == saved.Id && dispatched.Session.ActiveWorkspaceId == saved.Id
                && approved.ContentRevision == saved.ContentRevision && approved.SavedRevision == saved.SavedRevision
                && dispatched.ContentRevision == saved.ContentRevision && dispatched.SavedRevision == saved.SavedRevision
                && approved.Profile?.Created == false && dispatched.Profile?.Created == false
                && commands.Count == 3 && peer.OpenCalls == 1 && peer.RoundCalls == 2 && alerts.Titles.Count == 1,
                "Same-runner session reprojection after consent lost stable profile authority or repeated the original dispatch.");
            Console.WriteLine("PASS hosted Preview consent: reprojected same-runner session, stable profile authority, single original request");
            await HydrateSameSavedAsync(original);
            Require(!pending.IsCompleted
                && IssuedPageField<long>(page, "_appearanceGeneration") == appearance
                && !coordinator.IsCreationFinalizationDisplayCurrent(original)
                && !coordinator.IsCreationCompletionInputsCurrent(originalInputs)
                && !coordinator.IsCreationCompletionInputsCurrent(requestInputs),
                "Real same-saved hydration did not retire the in-flight Preview authority in the same appearance.");
            releaseReply.TrySetResult();
            await JoinPendingAsync();
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Button firstStatus = RequireRecovery("after held reply");
            RequireOriginalIdentity();

            // Force the custody read to suspend on its journal monitor before
            // holding its continuation. The synchronous cold-custody read is
            // reentrant on this UI thread; the Task.Run read cannot finish here.
            IssuedPageLifecycle(page, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            var reopening = coordinator.State;
            var awaitContext = new HostedPreviewAwaitContext(ui);
            var custodyReadGate = typeof(CreationCompletionCustodyJournal)
                .GetField("Gate", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            long recoveryRead = page.Suggestions.ReadVersion;
            try
            {
                lock (custodyReadGate)
                {
                    pending = ui.BeginAsyncVoid(() =>
                    {
                        var previous = SynchronizationContext.Current;
                        SynchronizationContext.SetSynchronizationContext(awaitContext);
                        try { IssuedPageLifecycle(page, "OnAppearing"); }
                        finally { SynchronizationContext.SetSynchronizationContext(previous); }
                    });
                    Require(!pending.IsCompleted && !awaitContext.Posted.IsCompleted
                        && page.Suggestions.ReadVersion == recoveryRead + 1
                        && page.Suggestions.Observed is null
                        && page.LoadObservations.Count == 0
                        && ReferenceEquals(DraftPageField<CharacterOverviewState>(page, "_display"), reopening)
                        && DraftPageFieldOrNull<CharacterCreationCompletionReviewInputs>(page, "_inputs") is null,
                        "SETUP: the journal monitor must suspend the specific custody read before any continuation or input read.");
                }
                await awaitContext.Posted.WaitAsync(timeout);
                Require(!pending.IsCompleted && page.LoadObservations.Count == 0
                    && ReferenceEquals(DraftPageField<CharacterOverviewState>(page, "_display"), reopening)
                    && DraftPageFieldOrNull<CharacterCreationCompletionReviewInputs>(page, "_inputs") is null,
                    "SETUP: reopening must wait at the real custody await before reading replacement inputs.");
                await HydrateSameSavedAsync(reopening);
                Require(!pending.IsCompleted && !coordinator.IsCreationFinalizationDisplayCurrent(reopening),
                    "Same-saved hydration did not retire the display across the reopening custody await.");
            }
            finally
            {
                awaitContext.Release();
                await JoinPendingAsync();
            }
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Button status = RequireRecovery("after reopening hydration");
            Require(IssuedPageField<long>(page, "_appearanceGeneration") == appearance + 2
                && coordinator.SaveFeedbackContext.Selection == selection
                && (long)DraftPageField<object>(page, "_completionSelectionGeneration") == selection
                && !coordinator.IsCreationCompletionInputsCurrent(originalInputs)
                && !ReferenceEquals(firstStatus, status),
                "Reopening reused a departed control or revived the original Preview inputs.");
            RequireOriginalIdentity();
            Require(commands.Count == 3, "Hydration dispatched an unsolicited original-operation read or mutation.");
            ((IButtonController)firstStatus).SendClicked();
            ((IButtonController)request).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(commands.Count == 3 && alerts.Titles.Count == 1,
                "A departed appearance's retained callback dispatched or requested fresh consent.");
            status = await CheckQueuedStatusGuardAsync(status);
            int beforeStatus = commands.Count;
            pending = ui.BeginAsyncVoid(() => ((IButtonController)status).SendClicked());
            await JoinPendingAsync();
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Button retainedStatus = RequireRecovery("after unavailable original status");
            var reads = commands.Skip(beforeStatus).ToArray();
            string expectedRead = JsonSerializer.Serialize(retained.LastCommand with
                { Open = null, Round = null, ExpectedVersion = null, Quality = null }, RoundTestJson);
            Require(reads.Length == 2
                && reads[0].Path == RoundRoute + "/operations/" + CompletionHostedIdentity.OperationId(retained.LastCommand)
                && reads[1].Path == RoundRoute + "/status"
                && reads.All(read => JsonSerializer.Serialize(read.Command, RoundTestJson) == expectedRead),
                "Check original AI request changed identity, dispatched a mutation or skipped the original operation lookup.");
            RequireOriginalIdentity();

            await CheckStorageRestartAsync();

            // Create a second unfinished runner through the existing real Core
            // fixture, then use native workspace switching to replace the session.
            var originalId = runtime.Id;
            WorkspaceStoredDocument other;
            try
            {
                other = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true,
                    fixtureAlias: "Preview custody other runner");
                Require(other.Id != saved.Id, "SETUP: Preview custody isolation requires two distinct fixture workspaces.");
                CloneFinalizationRecordFixture(runtime, owner.Owner, other);
                secondFixtureWorkspace = other.Id;
            }
            finally { runtime.Id = originalId; }
            var extendedFiles = CompletionFiles(runtime);
            Require(files.All(pair => extendedFiles.TryGetValue(pair.Key, out string? digest) && digest == pair.Value),
                "Constructing the second Core fixture changed the original saved files.");
            files = extendedFiles;
            var jsonBaseline = SnapshotPreviewJson();
            ReportPreviewJson(HostedPreviewJsonCheckpoint.BeforeIsolationShellInitialization);
            await runtime.Shell.InitializeAsync(default);
            ReportPreviewJson(HostedPreviewJsonCheckpoint.AfterIsolationShellInitialization);
            await runtime.Presenter.InitializeAsync(default);
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            retainedStatus = await ReopenOriginalRecoveryAsync("before the delayed original-request read");

            // Queue a real switch while the original status body is held. The
            // activation gate serializes that switch after the read; hold the
            // page continuation separately so A -> B -> A precedes adoption.
            var statusHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseStatus = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var statusContext = new HostedPreviewAwaitContext(ui, hold: false);
            var statusResponse = fixture.CompletionResponse!;
            var statusDisplay = DraftPageField<CharacterOverviewState>(page, "_display");
            var statusBlockers = DraftPageField<IReadOnlyList<string>>(page, "_blockers");
            Require(page.Suggestions.Observed is { } observedBeforeSwitch && ReferenceEquals(observedBeforeSwitch.Display, statusDisplay)
                && page.Suggestions.HasOriginal, "Setup requires the original on this exact display.");
            long statusAppearance = IssuedPageField<long>(page, "_appearanceGeneration");
            long statusRecoveryRead;
            int beforeAbaRead = commands.Count;
            Task? switchAway = null;
            Require(statusBlockers.Count == 0
                && (long)DraftPageField<object>(page, "_completionSelectionGeneration") == selection,
                "SETUP: a fresh original-runner appearance must clear the earlier unavailable-status blockers without changing selection.");
            fixture.CompletionResponse = (path, body) =>
            {
                var response = statusResponse(path, body);
                if (path.EndsWith("/status", StringComparison.Ordinal))
                {
                    string json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    response.Content.Dispose();
                    response.Content = new RunnerGrantsWaitContent(async () =>
                    {
                        statusHeld.TrySetResult();
                        await releaseStatus.Task.WaitAsync(timeout);
                    }, json);
                }
                return response;
            };
            try
            {
                pending = ui.BeginAsyncVoid(() =>
                {
                    var previous = SynchronizationContext.Current;
                    SynchronizationContext.SetSynchronizationContext(statusContext);
                    try { ((IButtonController)retainedStatus).SendClicked(); }
                    finally { SynchronizationContext.SetSynchronizationContext(previous); }
                });
                await statusHeld.Task.WaitAsync(timeout);
                statusRecoveryRead = page.Suggestions.ReadVersion;
                long statusInputVersion = (long)DraftPageField<object>(page, "_inputVersion");
                Require(!pending.IsCompleted && !statusContext.Posted.IsCompleted
                    && page.Suggestions.Recovering
                    && commands.Count == beforeAbaRead + 2,
                    "SETUP: the real original-operation/status read must suspend before its page continuation.");
                switchAway = coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(row => row.Id == other.Id));
                Require(!switchAway.IsCompleted, "SETUP: the in-flight original read must own the workspace activation gate.");
                // Preflight custody/quality awaits must finish before holding the
                // page continuation that follows this HTTP read.
                statusContext.HoldNextPost();
                releaseStatus.TrySetResult();
                await statusContext.Posted.WaitAsync(timeout);
                await switchAway.WaitAsync(timeout);
                switchAway = null;
                ReportPreviewJson(HostedPreviewJsonCheckpoint.AfterDelayedReadSwitchToB);
                long otherSelection = coordinator.SaveFeedbackContext.Selection;
                Require(coordinator.State.WorkspaceId == other.Id && otherSelection > selection
                    && !await coordinator.HasCreationCompletionAiCustodyAsync(),
                    "The actual A-to-B switch exposed A's original request to B.");
                await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(row => row.Id == saved.Id));
                ReportPreviewJson(HostedPreviewJsonCheckpoint.AfterDelayedReadSwitchBackToA);
                Require(!pending.IsCompleted && coordinator.SaveFeedbackContext.Selection > otherSelection
                    && (long)DraftPageField<object>(page, "_completionSelectionGeneration") == selection
                    && IssuedPageField<long>(page, "_appearanceGeneration") == statusAppearance
                    && (long)DraftPageField<object>(page, "_inputVersion") == statusInputVersion
                    && ReferenceEquals(DraftPageField<CharacterOverviewState>(page, "_display"), statusDisplay)
                    && ReferenceEquals(Shell.Current?.CurrentPage, page)
                    && !DraftPageField<CancellationTokenSource>(page, "_reads").IsCancellationRequested
                    && DraftPageField<object>(page, "_leaving") is false
                    && DraftPageField<object>(page, "_applyStarted") is false && coordinator.Account.IsLinked
                    && fixture.Owner.Capture() == owner && coordinator.State.WorkspaceId == saved.Id
                    && coordinator.State.Session.ActiveWorkspaceId == saved.Id
                    && coordinator.State.ContentRevision == saved.ContentRevision
                    && coordinator.State.SavedRevision == saved.SavedRevision && coordinator.State.Profile?.Created == false
                    && coordinator.IsCreationCompletionRecoveryOwnerCurrent(statusDisplay)
                    && await coordinator.HasCreationCompletionAiCustodyAsync(),
                    "SETUP: A-to-B-to-A must change only selection authority for the still-pending page recovery scope.");
            }
            finally
            {
                releaseStatus.TrySetResult();
                statusContext.Release();
                try
                {
                    await JoinPendingAsync();
                    if (switchAway is not null) await switchAway.WaitAsync(timeout);
                }
                finally { fixture.CompletionResponse = statusResponse; }
            }
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(ReferenceEquals(DraftPageField<object>(page, "_blockers"), statusBlockers)
                && page.Suggestions.Observed is null && !page.Suggestions.CanSend
                && page.Suggestions.ReadVersion == statusRecoveryRead
                && DraftPageField<object>(page, "_busy") is false
                && !page.Suggestions.Recovering
                && DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal") is null
                && DraftPageFieldOrNull<CompletionQualityChoiceDraft>(page, "_qualityDraft") is null
                && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null
                && DraftPageFieldOrNull<CharacterCreationCompletionApplyReview>(page, "_review") is null,
                "A-to-B-to-A adopted stale original-read blockers, recovery authority or proposal data.");
            RequireNoRecoveryControls();
            int preferenceReads = fixture.StarterAiPreferenceReads;
            ((IButtonController)retainedStatus).SendClicked();
            ((IButtonController)request).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            var abaReads = commands.Skip(beforeAbaRead).ToArray();
            Require(abaReads.Length == 2
                && abaReads[0].Path == RoundRoute + "/operations/" + CompletionHostedIdentity.OperationId(retained.LastCommand)
                && abaReads[1].Path == RoundRoute + "/status"
                && abaReads.All(read => JsonSerializer.Serialize(read.Command, RoundTestJson) == expectedRead)
                && fixture.StarterAiPreferenceReads == preferenceReads && alerts.Titles.Count == 1,
                "A-to-B-to-A replayed an original read, changed its identity or started a new Send/consent.");
            RequireOriginalIdentity(HostedPreviewFileCheckpoint.DelayedReadSelectionAba);

            // A fresh appearance may recover A's unchanged original; the stale
            // continuation must neither retire it nor rebind the departed scope.
            retainedStatus = await ReopenOriginalRecoveryAsync("after returning to the original runner following A-to-B-to-A");
            Require((long)DraftPageField<object>(page, "_completionSelectionGeneration") == coordinator.SaveFeedbackContext.Selection
                && commands.Count == beforeAbaRead + 2,
                "Fresh original-runner recovery reused stale selection authority or sent an unsolicited request.");
            RequireOriginalIdentity(HostedPreviewFileCheckpoint.ReopenedAfterDelayedReadSelectionAba);

            await CheckQueuedCancellationSelectionAbaAsync();
            retainedStatus = await ReopenOriginalRecoveryAsync("after queued cancellation crossed A-to-B-to-A");
            RequireOriginalIdentity(HostedPreviewFileCheckpoint.ReopenedAfterQueuedCancelSelectionAba);

            int beforeRunnerSwitch = commands.Count;
            await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(row => row.Id == other.Id));
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(fixture.Owner.Capture() == owner && coordinator.State.DisplayOwnerContext == owner
                && coordinator.State.Session.OwnerContext == owner && coordinator.State.WorkspaceId == other.Id
                && coordinator.State.Session.ActiveWorkspaceId == other.Id
                && !ReferenceEquals(coordinator.State.Session, original.Session)
                && !await coordinator.HasCreationCompletionAiCustodyAsync(),
                "The actual runner/session switch did not refuse the first runner's custody.");
            RequireNoRecoveryControls();
            ((IButtonController)retainedStatus).SendClicked();
            ((IButtonController)request).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(commands.Count == beforeRunnerSwitch,
                "An original-runner callback dispatched in the replacement session.");
            RequireOriginalIdentity(HostedPreviewFileCheckpoint.OtherWorkspace);

            // A real linked-account transition must not expose the first
            // account's custody or let retained page callbacks query it.
            int beforeSwitch = commands.Count;
            await fixture.LinkAsync("preview-custody-other-subject", "preview-custody-other-grant").WaitAsync(timeout);
            await runtime.Shell.InitializeAsync(default);
            await runtime.Presenter.InitializeAsync(default);
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(fixture.Owner.Capture() != owner
                && coordinator.State.DisplayOwnerContext == fixture.Owner.Capture()
                && coordinator.State.Session.OwnerContext == fixture.Owner.Capture()
                && !await coordinator.HasCreationCompletionAiCustodyAsync(),
                "The replacement account received the original account's custody.");
            RequireNoRecoveryControls();
            ((IButtonController)firstStatus).SendClicked();
            ((IButtonController)status).SendClicked();
            ((IButtonController)retainedStatus).SendClicked();
            ((IButtonController)request).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(commands.Count == beforeSwitch,
                "A departed or original-account callback dispatched after the real account switch.");
            RequireOriginalIdentity(HostedPreviewFileCheckpoint.OtherOwner);
            ui.AssertHealthy();
            Console.WriteLine("PASS hosted Preview custody: held reply hydration, reopening hydration, sticky storage fault/restart, original-only uncertain status, delayed-read/queued-cancel selection ABA and runner/session/account refusal");

            async Task<Button> CheckQueuedStatusGuardAsync(Button queuedStatus)
            {
                var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                    .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
                var queuedDisplay = coordinator.State;
                long queuedSelection = coordinator.SaveFeedbackContext.Selection;
                long queuedAppearance = IssuedPageField<long>(page, "_appearanceGeneration");
                long queuedInputVersion = (long)DraftPageField<object>(page, "_inputVersion");
                var readToken = DraftPageField<CancellationTokenSource>(page, "_reads").Token;
                var blockers = DraftPageField<IReadOnlyList<string>>(page, "_blockers");
                Require(page.Suggestions.Observed is { } beforeDeparture && ReferenceEquals(beforeDeparture.Display, DraftPageField<CharacterOverviewState>(page, "_display"))
                    && page.Suggestions.HasOriginal, "Setup requires the original on this exact display.");
                long recoveryRead = page.Suggestions.ReadVersion;
                int beforeRead = commands.Count;
                int preferenceReads = fixture.StarterAiPreferenceReads;
                int guardChecks = 0;
                Task<CharacterCreationFoundationResult<CompletionAssistantProposal>>? recovery = null;
                bool Current()
                {
                    Interlocked.Increment(ref guardChecks);
                    return !readToken.IsCancellationRequested
                        && (long)DraftPageField<object>(page, "_inputVersion") == queuedInputVersion
                        && coordinator.SaveFeedbackContext.Selection == queuedSelection;
                }

                Require(await gate.WaitAsync(timeout), "SETUP: queued status could not acquire the activation gate.");
                try
                {
                    // Use the real page lifetime/generation guard, but leave the
                    // coordinator token uncanceled so only that guard can refuse
                    // this queued read after the same runner's page departs.
                    recovery = coordinator.RecoverCreationCompletionAiAsync(cancel: false,
                        ct: CancellationToken.None, recoveryCurrent: Current);
                    Require(!recovery.IsCompleted && Volatile.Read(ref guardChecks) == 1
                        && !readToken.IsCancellationRequested && commands.Count == beforeRead,
                        "SETUP: current original status must wait behind the held gate after checking its page guard.");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                    Require(!recovery.IsCompleted && Volatile.Read(ref guardChecks) == 1
                        && readToken.IsCancellationRequested
                        && (long)DraftPageField<object>(page, "_inputVersion") > queuedInputVersion
                        && IssuedPageField<long>(page, "_appearanceGeneration") == queuedAppearance + 1
                        && ReferenceEquals(coordinator.State, queuedDisplay)
                        && coordinator.SaveFeedbackContext.Selection == queuedSelection
                        && fixture.Owner.Capture() == owner && coordinator.Account.IsLinked
                        && queuedDisplay.DisplayOwnerContext == owner && queuedDisplay.Session.OwnerContext == owner
                        && queuedDisplay.WorkspaceId == saved.Id && queuedDisplay.Session.ActiveWorkspaceId == saved.Id
                        && queuedDisplay.Profile?.Created == false
                        && queuedDisplay.ContentRevision == saved.ContentRevision && queuedDisplay.SavedRevision == saved.SavedRevision
                        && commands.Count == beforeRead && fixture.StarterAiPreferenceReads == preferenceReads
                        && alerts.Titles.Count == 1,
                        "Queued same-runner status dispatched before the gate opened, or retirement changed runner authority.");
                    RequireUnadopted();
                    RequireOriginalIdentity();
                }
                finally
                {
                    gate.Release();
                    if (recovery is not null) await recovery.WaitAsync(timeout);
                }
                var result = await recovery!.WaitAsync(timeout);
                Require(result.Outcome == CharacterCreationFoundationOutcomes.Blocked && result.Value is null
                    && result.Blockers.Contains("completion.ooda.stale", StringComparer.Ordinal)
                    && Volatile.Read(ref guardChecks) >= 2 && ReferenceEquals(coordinator.State, queuedDisplay)
                    && coordinator.SaveFeedbackContext.Selection == queuedSelection
                    && commands.Count == beforeRead && fixture.StarterAiPreferenceReads == preferenceReads
                    && alerts.Titles.Count == 1,
                    "Queued original status ignored its retired page guard after acquiring the gate.");
                RequireUnadopted();
                RequireOriginalIdentity();

                pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await JoinPendingAsync();
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                var currentStatus = RequireRecovery("after refusing queued same-runner status");
                ((IButtonController)queuedStatus).SendClicked();
                ((IButtonController)request).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                Require(!ReferenceEquals(currentStatus, queuedStatus)
                    && coordinator.SaveFeedbackContext.Selection == queuedSelection
                    && commands.Count == beforeRead && fixture.StarterAiPreferenceReads == preferenceReads
                    && alerts.Titles.Count == 1,
                    "Fresh same-runner recovery replayed the retired status callback or requested new consent.");
                RequireOriginalIdentity();
                Console.WriteLine("PASS hosted Preview queued status: retired same-runner page guard, held-gate refusal, no dispatch or adoption");
                return currentStatus;

                void RequireUnadopted() => Require(
                    ReferenceEquals(DraftPageField<IReadOnlyList<string>>(page, "_blockers"), blockers)
                    && page.Suggestions.Observed is null && !page.Suggestions.CanSend
                    && page.Suggestions.ReadVersion == recoveryRead
                    && DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal") is null
                    && DraftPageFieldOrNull<CompletionQualityChoiceDraft>(page, "_qualityDraft") is null
                    && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null
                    && DraftPageFieldOrNull<CharacterCreationCompletionApplyReview>(page, "_review") is null
                    && !coordinator.CanDiscardRecoveredCreationCompletionAi(),
                    "Queued stale status adopted blockers, recovery authority, proposal data or settlement.");
            }

            async Task CheckStorageRestartAsync()
            {
                string directory = Path.Combine(runtime.StateDirectory, "completion-private");
                string heldDirectory = directory + ".preview-test-held";
                string envelope = Path.Combine(directory, CreationCompletionCustodyJournal.FileName);
                string marker = directory + CreationCompletionCustodyJournal.ExpectedSuffix;
                byte[] originalEnvelope = File.ReadAllBytes(envelope);
                byte[] originalMarker = File.ReadAllBytes(marker);
                int beforeFault = commands.Count;
                var probes = new List<CompletionServiceProbe>();
                CreationCompletionCustodyJournal faulted;
                RunnerSessionCoordinator failedCoordinator;

                // This separate graph uses the actual retained original. Moving only
                // temporary fixture storage makes its next read fail without editing
                // the envelope, expectation marker or any journal/page fields.
                await using (var failed = CreateGraph())
                {
                    await HydrateAsync(failed);
                    faulted = failed.CompletionCustody;
                    failedCoordinator = failed.Coordinator;
                    Require(faulted.IsAvailable && ExactOriginal(faulted),
                        "SETUP: storage-failure graph did not read the actual retained original.");
                    Directory.Move(directory, heldDirectory);
                    try
                    {
                        Require(await failed.Coordinator.ReadCreationCompletionAiCustodyAsync()
                                == RunnerSessionCoordinator.CompletionAiCustodyState.Unavailable
                            && !faulted.IsAvailable && !Directory.Exists(directory)
                            && originalEnvelope.SequenceEqual(File.ReadAllBytes(
                                Path.Combine(heldDirectory, CreationCompletionCustodyJournal.FileName)))
                            && originalMarker.SequenceEqual(File.ReadAllBytes(marker)),
                            "An unreadable custody directory became empty, available or changed private evidence.");
                    }
                    finally { Directory.Move(heldDirectory, directory); }

                    // The page checks cold completion before active AI history at this
                    // boundary. Assert conservative refusal through the real coordinator;
                    // restoring access never repairs this failed journal instance.
                    RequireStickyFault();
                    Require(await failed.Coordinator.ReadCreationCompletionAiCustodyAsync()
                            == RunnerSessionCoordinator.CompletionAiCustodyState.Unavailable
                        && await failed.Coordinator.HasCreationCompletionAiCustodyAsync()
                        && failed.Coordinator.HasColdCompletionCustody()
                        && await failed.Coordinator.RecoverColdCompletionAsync() is null,
                        "Local recheck revived failed custody or admitted an empty-history Send.");
                    foreach (bool cancel in new[] { false, true })
                    {
                        var result = await failed.Coordinator.RecoverCreationCompletionAiAsync(cancel);
                        Require(result.Outcome == CharacterCreationFoundationOutcomes.Blocked && result.Value is null,
                            "Local recheck authorized original status/cancellation through the failed journal.");
                    }
                    var resumed = await failed.Coordinator.RecoverCreationCompletionAiAsync(
                        cancel: false, resumeInterrupted: true);
                    Require(resumed.Value is null && !failed.Coordinator.CanResumeCreationCompletionAi()
                        && !failed.Coordinator.CanDiscardRecoveredCreationCompletionAi()
                        && !await failed.Coordinator.DiscardRecoveredCreationCompletionAiAsync(() => true),
                        "Failed local custody granted resume or discard authority.");
                    await RefuseNewSendAsync(failed);
                    RequireStickyFault();
                    Require(commands.Count == beforeFault,
                        "Failed custody dispatched a provider read, cancellation or new operation after local recheck.");
                    RequireEvidence();
                }

                // Dispose the failed graph before constructing a new journal/coordinator.
                // Only the existing bytes and linked owner's authority cross this boundary.
                await using (var restarted = CreateGraph())
                {
                    await HydrateAsync(restarted);
                    Require(!ReferenceEquals(restarted.CompletionCustody, faulted)
                        && !ReferenceEquals(restarted.Coordinator, failedCoordinator)
                        && restarted.CompletionCustody.IsAvailable && ExactOriginal(restarted.CompletionCustody)
                        && retained.CanRead(fixture.Owner.Capture())
                        && await restarted.Coordinator.ReadCreationCompletionAiCustodyAsync()
                            == RunnerSessionCoordinator.CompletionAiCustodyState.Retained
                        && !restarted.Coordinator.HasColdCompletionCustody()
                        && await restarted.Coordinator.RecoverColdCompletionAsync() is null
                        && commands.Count == beforeFault,
                        "Fresh graph did not admit only the original linked owner's retained AI request.");
                    int beforeRead = commands.Count;
                    var result = await restarted.Coordinator.RecoverCreationCompletionAiAsync(cancel: false);
                    Require(result.Outcome == CharacterCreationFoundationOutcomes.Blocked && result.Value is null,
                        "Unavailable original status reconstructed a proposal after restart.");
                    await RefuseNewSendAsync(restarted);
                    var reads = commands.Skip(beforeRead).ToArray();
                    string expectedRead = JsonSerializer.Serialize(retained.LastCommand with
                        { Open = null, Round = null, ExpectedVersion = null, Quality = null }, RoundTestJson);
                    Require(reads.Length == 4 && reads.Select(read => read.Path).SequenceEqual(new[]
                        {
                            RoundRoute + "/operations/" + CompletionHostedIdentity.OperationId(retained.LastCommand),
                            RoundRoute + "/status",
                            RoundRoute + "/operations/" + CompletionHostedIdentity.OperationId(retained.LastCommand),
                            RoundRoute + "/status"
                        })
                        && reads.All(read => JsonSerializer.Serialize(read.Command, RoundTestJson) == expectedRead)
                        && !restarted.Coordinator.CanDiscardRecoveredCreationCompletionAi()
                        && !await restarted.Coordinator.DiscardRecoveredCreationCompletionAiAsync(() => true)
                        && ExactOriginal(restarted.CompletionCustody),
                        "Restart changed original identity, replayed provider work or released the paid fence.");
                    RequireStickyFault();
                    RequireEvidence();
                }
                Require(probes.All(probe => probe.DraftReviewCalls == 0 && probe.ReviewCalls == 0
                        && probe.DraftApplyCalls == 0 && probe.ApplyCalls == 0 && probe.CashCalls == 0),
                    "Storage recheck/restart obtained proposal, save or starting-cash authority.");
                RequireOriginalIdentity();

                NativeRewardRuntime CreateGraph() => new(contentRoot, linkedOwners: fixture.Owner,
                    accountService: fixture.Account, retainedStateDirectory: runtime.StateDirectory,
                    retainedRuleSources: true, creationCompletion: true, creationFinalization: true,
                    productionCreationOverview: true, creationPrerequisite: true, creationAttributes: true, creationSkills: true,
                    completionServiceDecorator: inner =>
                    {
                        var probe = new CompletionServiceProbe(inner, ui);
                        probes.Add(probe);
                        return probe;
                    });

                async Task HydrateAsync(NativeRewardRuntime graph)
                {
                    graph.Id = saved.Id;
                    await graph.Coordinator.InitializeAsync();
                    await AccountStartupTask(graph.Coordinator).WaitAsync(timeout);
                    await graph.Shell.InitializeAsync(default);
                    await graph.Presenter.InitializeAsync(default);
                    await graph.Presenter.LoadAsync(saved.Id, default);
                    var state = graph.Coordinator.State;
                    Require(fixture.Owner.Capture() == owner && state.DisplayOwnerContext == owner
                        && state.Session.OwnerContext == owner && graph.Shell.State.OwnerContext == owner
                        && state.WorkspaceId == saved.Id && state.Session.ActiveWorkspaceId == saved.Id
                        && state.Profile?.Created == false && state.ContentRevision == saved.ContentRevision
                        && state.SavedRevision == saved.SavedRevision
                        && !graph.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                        "SETUP: custody restart did not hydrate the actual unfinished runner for its linked owner.");
                }

                async Task RefuseNewSendAsync(NativeRewardRuntime graph)
                {
                    var loaded = await graph.Coordinator.LoadCreationCompletionPolicyInputsAsync();
                    Require(loaded.Value is { } && graph.Coordinator.IsCreationCompletionInputsCurrent(loaded.Value),
                        "SETUP: storage refusal must exercise fresh real inputs, not stale-input rejection.");
                    var result = await graph.Coordinator.BuildCreationCompletionAiProposalAsync(loaded.Value!,
                        CompletionIntent(owner, loaded.Value!), externalProcessingConsent: true, isCurrentPage: () => true);
                    Require(result.Outcome == CharacterCreationFoundationOutcomes.Blocked && result.Value is null
                        && result.Blockers.Contains("completion.android.original-recovery-required")
                        && !graph.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                        "Local recheck/restart admitted a new request or proposal over uncertain original custody.");
                }

                bool ExactOriginal(CreationCompletionCustodyJournal journal)
                    => journal.Read().Length == 0 && journal.ReadActiveRounds() is [var row]
                        && JsonSerializer.Serialize(row, RoundTestJson) == identity;

                void RequireStickyFault()
                {
                    bool refused = false;
                    try { _ = faulted.ReadActiveRounds(); }
                    catch (IOException) { refused = true; }
                    Require(refused && !faulted.IsAvailable,
                        "Restored storage or a fresh graph reset the failed journal's sticky fault.");
                }

                void RequireEvidence()
                    => Require(originalEnvelope.SequenceEqual(File.ReadAllBytes(envelope))
                        && originalMarker.SequenceEqual(File.ReadAllBytes(marker)),
                        "Storage failure/restart changed the original custody envelope or expectation marker.");
            }

            async Task CheckQueuedCancellationSelectionAbaAsync()
            {
                var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                    .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
                long queuedSelection = coordinator.SaveFeedbackContext.Selection;
                long queuedAppearance = IssuedPageField<long>(page, "_appearanceGeneration");
                int beforeCancel = commands.Count;
                int preferenceReadsBeforeCancel = fixture.StarterAiPreferenceReads;
                var queuedDisplay = coordinator.State;
                var away = coordinator.State.OpenWorkspaces.Single(row => row.Id == other.Id);
                var back = coordinator.State.OpenWorkspaces.Single(row => row.Id == saved.Id);
                Task? switchAway = null, switchBack = null;
                Task<CharacterCreationFoundationResult<CompletionAssistantProposal>>? cancellation = null;
                Require(queuedDisplay.WorkspaceId == saved.Id && queuedDisplay.Session.ActiveWorkspaceId == saved.Id
                    && (long)DraftPageField<object>(page, "_completionSelectionGeneration") == queuedSelection,
                    "SETUP: queued cancellation must capture the current original runner's selection.");
                Require(await gate.WaitAsync(timeout), "SETUP: queued cancellation could not acquire the activation gate.");
                try
                {
                    // Both real switches enqueue synchronously at the held gate.
                    // Recovery captures A at entry, before its worker can acquire
                    // the gate after those switches. No page-field rewrite or delay.
                    switchAway = coordinator.SwitchWorkspaceAsync(away);
                    switchBack = coordinator.SwitchWorkspaceAsync(back);
                    cancellation = coordinator.RecoverCreationCompletionAiAsync(cancel: true);
                    Require(!switchAway.IsCompleted && !switchBack.IsCompleted && !cancellation.IsCompleted
                        && coordinator.SaveFeedbackContext.Selection == queuedSelection
                        && ReferenceEquals(coordinator.State, queuedDisplay) && commands.Count == beforeCancel,
                        "SETUP: both switches and original cancellation must wait behind the activation gate.");
                }
                finally
                {
                    gate.Release();
                    await Task.WhenAll(new[] { switchAway, switchBack, cancellation }.OfType<Task>()).WaitAsync(timeout);
                }
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                var canceled = await cancellation!.WaitAsync(timeout);
                Require(canceled.Value is null && canceled.Blockers.Contains("completion.ooda.stale", StringComparer.Ordinal)
                    && coordinator.SaveFeedbackContext.Selection > queuedSelection + 1
                    && (long)DraftPageField<object>(page, "_completionSelectionGeneration") == queuedSelection
                    && IssuedPageField<long>(page, "_appearanceGeneration") == queuedAppearance
                    && ReferenceEquals(Shell.Current?.CurrentPage, page)
                    && !DraftPageField<CancellationTokenSource>(page, "_reads").IsCancellationRequested
                    && fixture.Owner.Capture() == owner && coordinator.Account.IsLinked
                    && coordinator.State.WorkspaceId == saved.Id && coordinator.State.Session.ActiveWorkspaceId == saved.Id
                    && coordinator.State.DisplayOwnerContext == owner && coordinator.State.Session.OwnerContext == owner
                    && coordinator.IsCreationCompletionRecoveryOwnerCurrent(queuedDisplay)
                    && coordinator.State.ContentRevision == saved.ContentRevision && coordinator.State.SavedRevision == saved.SavedRevision
                    && coordinator.State.Profile?.Created == false && await coordinator.HasCreationCompletionAiCustodyAsync()
                    && commands.Count == beforeCancel && fixture.StarterAiPreferenceReads == preferenceReadsBeforeCancel
                    && alerts.Titles.Count == 1,
                    "Queued A-to-B-to-A cancellation dispatched despite its retired selection, or changed original custody/creation.");
                RequireNoRecoveryControls();
                ((IButtonController)retainedStatus).SendClicked();
                ((IButtonController)request).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                Require(commands.Count == beforeCancel && fixture.StarterAiPreferenceReads == preferenceReadsBeforeCancel
                    && alerts.Titles.Count == 1,
                    "Queued cancellation's retired page callback replayed work or requested new consent.");
                RequireOriginalIdentity(HostedPreviewFileCheckpoint.QueuedCancelSelectionAba);
            }

            async Task CheckStopCleanupAsync(HostedPreviewStopCleanupCase cleanupCase)
            {
                var stop = CompletionPageControl<Button>(page, "creation-completion-ai-cancel");
                var stopContext = new HostedPreviewAwaitContext(ui);
                var sendToken = page.Suggestions.Pending!.Token;
                var stopCustodyReadGate = typeof(CreationCompletionCustodyJournal)
                    .GetField("Gate", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                long stopRecoveryRead = page.Suggestions.ReadVersion;
                long stopInputVersion = (long)DraftPageField<object>(page, "_inputVersion");
                int beforeStop = commands.Count;
                int stopPreferenceReads = fixture.StarterAiPreferenceReads;
                long cleanupRecoveryRead = 0;
                bool cleanupChecked = true, sendCompletedBeforeStop = false;
                Require(beforeStop == 3 && stop.IsEnabled, "SETUP: Stop needs the single original held Send.");
                try
                {
                    // Stop cancels Send synchronously. Suspend its real custody read
                    // before releasing the HTTP body, then hold only Stop's continuation.
                    lock (stopCustodyReadGate)
                    {
                        var previous = SynchronizationContext.Current;
                        SynchronizationContext.SetSynchronizationContext(stopContext);
                        try { ((IButtonController)stop).SendClicked(); }
                        finally { SynchronizationContext.SetSynchronizationContext(previous); }
                        Require(pending is { IsCompleted: false } && !stopContext.Posted.IsCompleted
                            && sendToken.IsCancellationRequested && page.Suggestions.Recovering
                            && page.Suggestions.ReadVersion == stopRecoveryRead + 1
                            && page.Suggestions.Observed is null,
                            "SETUP: explicit Stop must cancel Send and suspend at its own custody read.");
                    }
                    await stopContext.Posted.WaitAsync(timeout);
                    Require(commands.Count == beforeStop && !stopContext.Completed.IsCompleted
                        && !sendContext.Completed.IsCompleted,
                        "Stop dispatched before its custody continuation was admitted.");
                    ((IButtonController)stop).SendClicked();
                    ((IButtonController)request).SendClicked();
                    sendContext.HoldNextPost();
                    releaseReply.TrySetResult();
                    await sendContext.Posted.WaitAsync(timeout);
                    bool cleanupReadStarted;
                    lock (stopCustodyReadGate)
                    {
                        // Resume the page's held Send result on the UI thread. If
                        // cleanup starts a competing read, its await must suspend here.
                        sendContext.ResumeAndHoldNext();
                        cleanupReadStarted = page.Suggestions.ReadVersion != stopRecoveryRead + 1;
                    }
                    if (cleanupReadStarted)
                        await sendContext.Posted.WaitAsync(timeout);
                    else
                    {
                        sendContext.Release();
                        await sendContext.Completed.WaitAsync(timeout);
                    }
                    cleanupRecoveryRead = page.Suggestions.ReadVersion;
                    cleanupChecked = page.Suggestions.Observed is not null;
                    sendCompletedBeforeStop = sendContext.Completed.IsCompleted;
                    Require(pending is { IsCompleted: false } && !stopContext.Completed.IsCompleted
                        && page.Suggestions.Recovering
                        && DraftPageField<object>(page, "_busy") is true
                        && (long)DraftPageField<object>(page, "_inputVersion") == stopInputVersion + 1
                        && IssuedPageField<long>(page, "_appearanceGeneration") == appearance
                        && ReferenceEquals(DraftPageField<CharacterOverviewState>(page, "_display"), original)
                        && coordinator.SaveFeedbackContext.Selection == selection && fixture.Owner.Capture() == owner
                        && coordinator.IsCreationCompletionRecoveryOwnerCurrent(original)
                        && commands.Count == beforeStop && alerts.Titles.Count == 1,
                        "The held cleanup schedule retired Stop's still-current pending authority.");
                    RequireOriginalIdentity();
                    if (cleanupCase == HostedPreviewStopCleanupCase.Departed)
                        IssuedPageLifecycle(page, "OnDisappearing");
                    // A competing cleanup continuation stays held until Stop has
                    // finished, reproducing the lost-cancellation ordering.
                    stopContext.Release();
                    await stopContext.Completed.WaitAsync(timeout);
                }
                finally
                {
                    releaseReply.TrySetResult();
                    stopContext.Release();
                    sendContext.Release();
                    await JoinPendingAsync();
                }
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                bool current = cleanupCase == HostedPreviewStopCleanupCase.Current;
                var cancellation = commands.Skip(beforeStop).ToArray();
                string expectedCancel = JsonSerializer.Serialize(retained.LastCommand with
                    { Open = null, Round = null, ExpectedVersion = null, Quality = null }, RoundTestJson);
                Require(cancellation.Length == (current ? 1 : 0)
                    && cancellation.All(command => command.Path == RoundRoute + "/cancel"
                        && JsonSerializer.Serialize(command.Command, RoundTestJson) == expectedCancel)
                    && sendCompletedBeforeStop && !cleanupChecked && cleanupRecoveryRead == stopRecoveryRead + 1
                    && page.Suggestions.ReadVersion == stopRecoveryRead + (current ? 2 : 1)
                    && !page.Suggestions.Recovering
                    && page.Suggestions.Pending is null
                    && DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal") is null
                    && DraftPageFieldOrNull<CompletionQualityChoiceDraft>(page, "_qualityDraft") is null
                    && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null
                    && DraftPageFieldOrNull<CharacterCreationCompletionApplyReview>(page, "_review") is null
                    && ReferenceEquals(DraftPageField<CharacterCreationCompletionReviewInputs>(page, "_inputs"), requestInputs)
                    && (long)DraftPageField<object>(page, "_completionSelectionGeneration") == selection
                    && coordinator.SaveFeedbackContext.Selection == selection && fixture.Owner.Capture() == owner
                    && coordinator.State.Profile?.Created == false && coordinator.State.WorkspaceId == saved.Id
                    && coordinator.State.ContentRevision == saved.ContentRevision && coordinator.State.SavedRevision == saved.SavedRevision
                    && fixture.StarterAiPreferenceReads == stopPreferenceReads && alerts.Titles.Count == 1,
                    "Competing Stop/cleanup lost or repeated cancellation, replayed Send, or adopted proposal/creation data.");
                if (current)
                {
                    RequireRecovery("after competing Stop/Send cleanup and an unavailable cancellation reply");
                    Require(!coordinator.CanDiscardRecoveredCreationCompletionAi()
                        && !MinimalVisible(page).Any(element => element.AutomationId == "creation-completion-ai-discard-settled")
                        && IssuedPageField<long>(page, "_appearanceGeneration") == appearance
                        && (long)DraftPageField<object>(page, "_inputVersion") == stopInputVersion + 1,
                        "An unacknowledged cancellation dismissed the unresolved original or changed page authority.");
                }
                else
                    Require(IssuedPageField<long>(page, "_appearanceGeneration") == appearance + 1
                        && (long)DraftPageField<object>(page, "_inputVersion") == stopInputVersion + 2
                        && DraftPageField<object>(page, "_visible") is false
                        && DraftPageFieldOrNull<CancellationTokenSource>(page, "_reads") is null,
                        "A departed Stop continuation restored its retired page lifetime.");
                ((IButtonController)stop).SendClicked();
                ((IButtonController)request).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                Require(commands.Count == beforeStop + cancellation.Length
                    && fixture.StarterAiPreferenceReads == stopPreferenceReads && alerts.Titles.Count == 1,
                    "A retained Stop/Send callback retried cancellation or requested another Send/consent.");
                RequireOriginalIdentity();
                ui.AssertHealthy();
                Console.WriteLine($"PASS hosted Preview Stop/cleanup: {cleanupCase}, original-only conditional cancellation, no replay");
            }

            Dictionary<string, (bool MatchesExpected, JsonObject? Root)> SnapshotPreviewJson()
            {
                // Read only the already tracked synthetic fixture files, without taking
                // a workspace-store lease. Never print data or exception messages.
                var snapshot = new Dictionary<string, (bool, JsonObject?)>(StringComparer.Ordinal);
                foreach (var file in files.Where(pair => FileCategory(pair.Key) == "json"))
                {
                    bool matchesExpected = false;
                    JsonObject? root = null;
                    try
                    {
                        byte[] bytes = File.ReadAllBytes(Path.Combine(runtime.StateDirectory, file.Key));
                        matchesExpected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) == file.Value;
                        root = JsonNode.Parse(bytes) as JsonObject;
                        MaterializeJson(root);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
                    {
                        root = null;
                    }
                    snapshot.Add(file.Key, (matchesExpected, root));
                }
                return snapshot;
            }

            static void MaterializeJson(JsonNode? node)
            {
                // Force lazy objects/arrays now, so nested duplicate properties also
                // become an unclassified snapshot instead of interrupting assertions.
                if (node is JsonObject obj)
                    foreach (var field in obj) MaterializeJson(field.Value);
                else if (node is JsonArray array)
                    foreach (var value in array) MaterializeJson(value);
            }

            void ReportPreviewJson(HostedPreviewJsonCheckpoint checkpoint)
            {
                var actual = SnapshotPreviewJson();
                // Only these literal labels and paths may reach the diagnostic output.
                // Missing fields are counted separately; unknown fields remain unknown.
                (string Label, string[] Path)[] fields =
                [
                    ("workspaceIdentity", ["id"]), ("contentRevision", ["contentRevision"]),
                    ("savedRevision", ["savedRevision"]), ("document", ["document"]),
                    ("content", ["content"]), ("auxiliaryState", ["auxiliaryState"]),
                    ("auxiliaryStateDigest", ["auxiliaryStateDigest"]),
                    ("documentContent", ["document", "content"]),
                    ("documentAuxiliaryState", ["document", "auxiliaryState"]),
                    ("documentAuxiliaryStateDigest", ["document", "auxiliaryStateDigest"])
                ];
                foreach (var area in Enum.GetValues<HostedPreviewFileArea>())
                {
                    var tracked = jsonBaseline.Keys.Where(path => FileArea(path) == area).ToArray();
                    if (tracked.Length == 0) continue;
                    var pairs = tracked.Where(path => jsonBaseline[path].MatchesExpected
                            && jsonBaseline[path].Root is not null && actual[path].Root is not null)
                        .Select(path => (Before: jsonBaseline[path].Root!, After: actual[path].Root!)).ToArray();
                    int unknownRootChanges = pairs.Sum(pair => UnclassifiedChanges(pair.Before, pair.After,
                        fields.Select(field => field.Path[0])));
                    var documents = pairs.Select(pair => (Before: FindField(pair.Before, ["document"]),
                            After: FindField(pair.After, ["document"])))
                        .Where(pair => pair.Before.Classified && pair.After.Classified
                            && pair.Before.Value is JsonObject && pair.After.Value is JsonObject).ToArray();
                    int unknownDocumentChanges = documents.Sum(pair => UnclassifiedChanges(
                        (JsonObject)pair.Before.Value!, (JsonObject)pair.After.Value!,
                        fields.Where(field => field.Path.Length == 2).Select(field => field.Path[1])));
                    Console.WriteLine($"DIAG hosted Preview JSON fields: checkpoint={checkpoint}; area={area}; "
                        + $"tracked={tracked.Length}; baselineMatchesExpected={tracked.Count(path => jsonBaseline[path].MatchesExpected)}; "
                        + $"currentMatchesExpected={tracked.Count(path => actual[path].MatchesExpected)}; comparableObjects={pairs.Length}; "
                        + $"jsonEqual={pairs.Count(pair => JsonNode.DeepEquals(pair.Before, pair.After))}; "
                        + $"rootFieldNamesEqual={pairs.Count(pair => pair.Before.Select(field => field.Key).ToHashSet(StringComparer.Ordinal)
                            .SetEquals(pair.After.Select(field => field.Key)))}; "
                        + string.Join("; ", fields.Select(field => DescribeField(field.Label, field.Path)))
                        + $"; unclassifiedRootFieldsChanged={unknownRootChanges}; comparableDocuments={documents.Length}; "
                        + $"unclassifiedDocumentFieldsChanged={unknownDocumentChanges}");

                    string DescribeField(string label, string[] path)
                    {
                        var values = pairs.Select(pair => (Before: FindField(pair.Before, path), After: FindField(pair.After, path)))
                            .Where(pair => pair.Before.Classified && pair.After.Classified).ToArray();
                        int equal = values.Count(pair => pair.Before.Present == pair.After.Present
                            && JsonNode.DeepEquals(pair.Before.Value, pair.After.Value));
                        return $"{label}(beforePresent={values.Count(pair => pair.Before.Present)}, "
                            + $"afterPresent={values.Count(pair => pair.After.Present)}, equal={equal}, "
                            + $"changed={values.Length - equal}, unclassified={tracked.Length - values.Length})";
                    }
                }
            }

            static (bool Classified, bool Present, JsonNode? Value) FindField(JsonObject root, string[] path)
            {
                JsonNode? value = root;
                foreach (string part in path)
                {
                    if (value is not JsonObject node) return (false, false, null);
                    var matches = node.Where(field => string.Equals(field.Key, part, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (matches.Length == 0) return (true, false, null);
                    if (matches.Length != 1) return (false, false, null);
                    value = matches[0].Value;
                }
                return (true, true, value);
            }

            static int UnclassifiedChanges(JsonObject before, JsonObject after, IEnumerable<string> knownFields)
            {
                var known = knownFields.ToHashSet(StringComparer.OrdinalIgnoreCase);
                // Dynamic names are used only for in-memory comparison, never output.
                return before.Select(field => field.Key).Concat(after.Select(field => field.Key))
                    .Distinct(StringComparer.Ordinal).Where(name => !known.Contains(name))
                    .Count(name => !before.TryGetPropertyValue(name, out var left)
                        || !after.TryGetPropertyValue(name, out var right) || !JsonNode.DeepEquals(left, right));
            }

            static string FileCategory(string path) => path.EndsWith(".lock", StringComparison.Ordinal) ? "lock"
                : path.EndsWith(".json", StringComparison.Ordinal) ? "json" : "other";

            HostedPreviewFileArea FileArea(string path)
            {
                string name = Path.GetFileName(path);
                bool workspaceDirectory = Path.GetFileName(Path.GetDirectoryName(path)) == "workspaces";
                bool WorkspaceArtifact(CharacterWorkspaceId id) => workspaceDirectory
                    && (name == id.Value + ".json" || name == id.Value + ".json.lock");
                bool local = path == Path.Combine("workspaces", name);
                if (WorkspaceArtifact(saved.Id))
                    return local ? HostedPreviewFileArea.WorkspaceALocal : HostedPreviewFileArea.WorkspaceAScoped;
                if (secondFixtureWorkspace is { } second && WorkspaceArtifact(second))
                    return local ? HostedPreviewFileArea.WorkspaceBLocal : HostedPreviewFileArea.WorkspaceBScoped;
                if (path == "completion-private" + CreationCompletionCustodyJournal.ExpectedSuffix)
                    return HostedPreviewFileArea.CompletionExpectation;
                if (path.StartsWith(Path.Combine("app-no-backup", "workspace-origin-custody")
                        + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    return HostedPreviewFileArea.OriginCustody;
                if (path.StartsWith("continuation-remote-seen-v1" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    return HostedPreviewFileArea.ContinuationRemoteSeen;
                if (path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains("workspaces"))
                    return HostedPreviewFileArea.WorkspaceStoreUnclassified;
                // Do not guess that an unknown JSON file is a selection pointer
                // or registry, or that its mutation is harmless. Equality above
                // still includes every file and every byte in these categories.
                return HostedPreviewFileArea.Unclassified;
            }

            void RequireOriginalIdentity(HostedPreviewFileCheckpoint checkpoint = HostedPreviewFileCheckpoint.Recovery)
            {
                Require(runtime.CompletionCustody.ReadActiveRounds() is [var current]
                    && JsonSerializer.Serialize(current, RoundTestJson) == identity
                    && peer.OpenCalls == 1 && peer.RoundCalls == 2 && peer.Reviews == 0 && peer.QualityConfirmCalls == 0
                    && (service.DraftReviewCalls, service.ReviewCalls, service.CashCalls) == initialReviews
                    && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                    && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                    && !coordinator.HasColdCompletionCustody(),
                    "Hydration/recovery changed the original identity, replayed work or created Apply custody.");
                var actualFiles = CompletionFiles(runtime);
                bool filesUnchanged = actualFiles.Count == files.Count && files.All(pair =>
                    actualFiles.TryGetValue(pair.Key, out string? digest) && digest == pair.Value);
                Require(filesUnchanged, filesUnchanged ? string.Empty :
                    "Completion changed saved files during a read, rejected action or receipt-only recovery. "
                    + $"Checkpoint={checkpoint}. SHA-256 comparison counts: "
                    + string.Join("; ", new[] { "json", "lock", "other" }.Select(category => DescribeFileCounts(category)))
                    + "; storage classes: " + DescribeStorageCounts());

                string DescribeFileCounts(string category, HostedPreviewFileArea? area = null)
                {
                    // Report only fixed categories and counts from the same hashed snapshot
                    // that failed. Never expose names, paths, digests or file contents.
                    bool InCategory(string path) => FileCategory(path) == category
                        && (area is null || FileArea(path) == area);
                    var expected = files.Where(pair => InCategory(pair.Key)).ToArray();
                    var actual = actualFiles.Where(pair => InCategory(pair.Key)).ToArray();
                    int added = actual.Count(pair => !files.ContainsKey(pair.Key));
                    int removed = expected.Count(pair => !actualFiles.ContainsKey(pair.Key));
                    int changed = expected.Count(pair => actualFiles.TryGetValue(pair.Key, out string? digest)
                        && digest != pair.Value);
                    return (area is null ? string.Empty : $"{area}.")
                        + $"{category}(expected={expected.Length}, actual={actual.Length}, "
                        + $"added={added}, removed={removed}, changed={changed})";
                }

                string DescribeStorageCounts()
                {
                    // This is a classification of the existing snapshot, not another
                    // store read, selection, request or permission to accept a delta.
                    var classes = files.Keys.Concat(actualFiles.Keys)
                        .Select(path => (Area: FileArea(path), Category: FileCategory(path)))
                        .Distinct().OrderBy(value => value.Area).ThenBy(value => value.Category, StringComparer.Ordinal);
                    return string.Join("; ", classes.Select(value => DescribeFileCounts(value.Category, value.Area)));
                }
            }
        }
        finally
        {
            releaseReply.TrySetResult();
            try { await JoinPendingAsync(); }
            finally { fixture.CompletionResponse = respond; }
        }

        async Task JoinPendingAsync()
        {
            if (pending is null) return;
            await pending.WaitAsync(timeout);
            pending = null;
        }

        async Task CheckStopBeforeDispatchAsync()
        {
            var custodyReadGate = typeof(CreationCompletionCustodyJournal)
                .GetField("Gate", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var rosterHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseRoster = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var listResponse = fixture.ListResponse;
            var stopContext = new HostedPreviewAwaitContext(ui);
            Button? stop = null;
            CharacterCreationCompletionReviewInputs? earlyRequestInputs = null;
            RunnerSessionCoordinator.CompletionAiAttempt? stoppedAttempt = null;
            int preferenceReadsAtStop = 0;
            // Policy loading needs the workspace gate before consent or _aiRunning.
            // Hold the real roster response instead: Send reaches it after consent,
            // under the gate, but before BeginRound or any completion command.
            // Stop sees Empty while that original Send is still running. It does not
            // force the final-current-check -> BeginRound race: that synchronous
            // interval has no controllable await in the real journal/coordinator.
            try
            {
                fixture.ListResponse = () =>
                {
                    var response = listResponse?.Invoke() ?? ContinuationJsonResponse(new JsonObject
                        { ["snapshots"] = fixture.ListRows.DeepClone() });
                    string json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    response.Content.Dispose();
                    response.Content = new RunnerGrantsWaitContent(async () =>
                    {
                        rosterHeld.TrySetResult();
                        await releaseRoster.Task.WaitAsync(timeout);
                    }, json);
                    return response;
                };
                pending = ui.BeginAsyncVoid(() =>
                {
                    var previous = SynchronizationContext.Current;
                    SynchronizationContext.SetSynchronizationContext(sendContext);
                    try { ((IButtonController)request).SendClicked(); }
                    finally { SynchronizationContext.SetSynchronizationContext(previous); }
                });
                await rosterHeld.Task.WaitAsync(timeout);
                earlyRequestInputs = DraftPageField<CharacterCreationCompletionReviewInputs>(page, "_inputs");
                stoppedAttempt = page.Suggestions.Pending!.Attempt;
                stop = CompletionPageControl<Button>(page, "creation-completion-ai-cancel");
                var sendToken = page.Suggestions.Pending!.Token;
                long recoveryRead = page.Suggestions.ReadVersion;
                preferenceReadsAtStop = fixture.StarterAiPreferenceReads;
                Require(!pending.IsCompleted && stop.IsEnabled && !sendToken.IsCancellationRequested
                    && stoppedAttempt is not null
                    && page.Suggestions.Pending is not null
                    && coordinator.IsCreationCompletionInputsCurrent(earlyRequestInputs)
                    && earlyRequestInputs.SnapshotDigest == expectedRequestInputsDigest
                    && runtime.CompletionCustody.ReadActiveRounds().Length == 0 && commands.Count == 0
                    && alerts.Titles.Count == 1,
                    "SETUP: the consented Send must still be running before durable admission or any hosted command.");
                sendContext.HoldNextPost();
                lock (custodyReadGate)
                {
                    var previous = SynchronizationContext.Current;
                    SynchronizationContext.SetSynchronizationContext(stopContext);
                    try { ((IButtonController)stop).SendClicked(); }
                    finally { SynchronizationContext.SetSynchronizationContext(previous); }
                    Require(sendToken.IsCancellationRequested && !stopContext.Posted.IsCompleted
                        && page.Suggestions.Recovering
                        && page.Suggestions.ReadVersion == recoveryRead + 1,
                        "SETUP: early Stop must cancel Send and suspend its own real custody read.");
                }
                await stopContext.Posted.WaitAsync(timeout);
                releaseRoster.TrySetResult();
                await sendContext.Posted.WaitAsync(timeout);
                Require(!stopContext.Completed.IsCompleted && !sendContext.Completed.IsCompleted
                    && page.Suggestions.Pending is not null
                    && runtime.CompletionCustody.ReadActiveRounds().Length == 0 && commands.Count == 0
                    && !MinimalVisible(page).Any(element => element.AutomationId is "creation-completion-ai-request"
                        or "creation-completion-ai-resume" or "creation-completion-draft-apply" or "creation-completion-apply"),
                    "Empty custody exposed a new request or proposal while Stop and the original Send were pending.");
                ((IButtonController)stop).SendClicked();
                ((IButtonController)request).SendClicked();
                // Finish canceled Send first, preserving Stop's pending Empty read.
                sendContext.Release();
                await sendContext.Completed.WaitAsync(timeout);
                Require(!stopContext.Completed.IsCompleted && page.Suggestions.Recovering
                    && page.Suggestions.Observed is null
                    && page.Suggestions.ReadVersion == recoveryRead + 1,
                    "Canceled Send cleanup superseded Stop's pending Empty observation.");
                stopContext.Release();
                await stopContext.Completed.WaitAsync(timeout);
            }
            finally
            {
                releaseRoster.TrySetResult();
                sendContext.Release();
                stopContext.Release();
                try { await JoinPendingAsync(); }
                finally { fixture.ListResponse = listResponse; }
            }
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(commands.Count == 0 && peer.OpenCalls == 0 && peer.RoundCalls == 0
                && peer.Reviews == 0 && peer.QualityConfirmCalls == 0
                && runtime.CompletionCustody.ReadActiveRounds().Length == 0
                && page.Suggestions.Observed?.State
                    == RunnerSessionCoordinator.CompletionAiCustodyState.Empty
                && page.Suggestions.Observed is not null
                && !page.Suggestions.Recovering && page.Suggestions.Pending is null
                && DraftPageField<object>(page, "_busy") is false
                && DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal") is null
                && DraftPageFieldOrNull<CompletionQualityChoiceDraft>(page, "_qualityDraft") is null
                && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null
                && DraftPageFieldOrNull<CharacterCreationCompletionApplyReview>(page, "_review") is null
                && (service.DraftReviewCalls, service.ReviewCalls, service.CashCalls) == initialReviews
                && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _) && !coordinator.HasColdCompletionCustody()
                && IssuedPageField<long>(page, "_appearanceGeneration") == appearance
                && (long)DraftPageField<object>(page, "_completionSelectionGeneration") == selection
                && coordinator.SaveFeedbackContext.Selection == selection && fixture.Owner.Capture() == owner
                && ReferenceEquals(DraftPageField<CharacterCreationCompletionReviewInputs>(page, "_inputs"), earlyRequestInputs)
                && coordinator.State.Profile?.Created == false && coordinator.State.WorkspaceId == saved.Id
                && coordinator.State.ContentRevision == saved.ContentRevision && coordinator.State.SavedRevision == saved.SavedRevision,
                "Stop before durable admission invented cancellation/custody, replayed Send, or adopted proposal/creation data.");
            ((IButtonController)stop!).SendClicked();
            ((IButtonController)request).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(commands.Count == 0 && fixture.StarterAiPreferenceReads == preferenceReadsAtStop && alerts.Titles.Count == 1,
                "Retained early Stop/Send callbacks dispatched or requested another consent.");
            AssertCompletionFilesUnchanged(runtime, files);
            ui.AssertHealthy();
            Console.WriteLine("PASS hosted Preview Stop before admission: Empty custody, no dispatch/cancellation, no replay");
            await CheckDelayedStopForPreviousAttemptAsync(stoppedAttempt!, stop!);
        }

        async Task CheckDelayedStopForPreviousAttemptAsync(RunnerSessionCoordinator.CompletionAiAttempt stoppedAttempt,
            Button stoppedControl)
        {
            var nextRequest = CompletionPageControl<Button>(page, "creation-completion-ai-request");
            Require(nextRequest.IsEnabled && !ReferenceEquals(nextRequest, request)
                && page.Suggestions.Pending is null
                && runtime.CompletionCustody.ReadActiveRounds().Length == 0 && commands.Count == 0,
                "SETUP: only an explicit fresh Send may follow the fully joined pre-admission Stop.");
            Task<CharacterCreationFoundationResult<CompletionAssistantProposal>>? delayedStop = null;
            pending = ui.BeginAsyncVoid(() => ((IButtonController)nextRequest).SendClicked());
            try
            {
                await replyHeld.Task.WaitAsync(timeout);
                var nextAttempt = page.Suggestions.Pending!.Attempt;
                var nextInputs = DraftPageField<CharacterCreationCompletionReviewInputs>(page, "_inputs");
                var newer = runtime.CompletionCustody.ReadActiveRounds().Single();
                string newerIdentity = JsonSerializer.Serialize(newer, RoundTestJson);
                int beforeStop = commands.Count;
                int preferenceReads = fixture.StarterAiPreferenceReads;
                var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                    .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
                Require(pending is { IsCompleted: false } && gate.CurrentCount == 0 && beforeStop == 3
                    && nextAttempt.OpenId != stoppedAttempt.OpenId && newer.Original.OpenId == nextAttempt.OpenId
                    && newer.LastCommand.OpenId == nextAttempt.OpenId && newer.LastCommand.Round == 2
                    && commands.All(command => command.Command.OpenId == nextAttempt.OpenId)
                    && newer.SameOwner(owner) && newer.CanRead(owner) && newer.Workspace == saved.Id.Value
                    && newer.ContentRevision == saved.ContentRevision && newer.SavedRevision == saved.SavedRevision
                    && nextInputs.SnapshotDigest == expectedRequestInputsDigest
                    && newer.InputsDigest == expectedRequestInputsDigest && coordinator.IsCreationCompletionInputsCurrent(nextInputs)
                    && alerts.Titles.Count == 2 && alerts.Titles.All(title => title
                        == CreationCompletionPage.Copy("Ai.ConsentTitle", "Send this Finish request?")),
                    "SETUP: the same unfinished runner needs a genuinely newer consented OpenId held inside the workspace gate.");
                RequireNewerIdentity();

                // Replay the real earlier Stop at the coordinator boundary. Its
                // attempt predates this Send; the held reply delays its gate entry.
                // Keep owner, workspace, revisions and selection current so only
                // the OpenId mismatch can refuse this cancellation.
                delayedStop = coordinator.RecoverCreationCompletionAiAsync(cancel: true, cancelAttempt: stoppedAttempt);
                Require(!delayedStop.IsCompleted && pending is { IsCompleted: false } && gate.CurrentCount == 0
                    && commands.Count == beforeStop
                    && !MinimalVisible(page).Any(element => element.AutomationId is "creation-completion-ai-request"
                        or "creation-completion-ai-resume" or "creation-completion-draft-apply" or "creation-completion-apply"),
                    "SETUP: the old Stop must wait behind the newer Send without dispatching cancellation.");
                releaseReply.TrySetResult();
                await JoinPendingAsync();
                var refused = await delayedStop.WaitAsync(timeout);
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                Require(refused.Value is null && refused.Blockers.Contains("completion.ooda.stale", StringComparer.Ordinal),
                    "A delayed Stop with the old attempt was not refused for the newer OpenId.");
                RequireNewerIdentity();
                RequireRecovery("after refusing the old attempt's delayed Stop", expectedConsentCount: 2);

                var repeated = await coordinator.RecoverCreationCompletionAiAsync(cancel: true, cancelAttempt: stoppedAttempt)
                    .WaitAsync(timeout);
                ((IButtonController)stoppedControl).SendClicked();
                ((IButtonController)request).SendClicked();
                ((IButtonController)nextRequest).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                Require(repeated.Value is null && repeated.Blockers.Contains("completion.ooda.stale", StringComparer.Ordinal)
                    && DraftPageFieldOrNull<CompletionQualityChoiceDraft>(page, "_qualityDraft") is null
                    && !coordinator.CanDiscardRecoveredCreationCompletionAi(),
                    "Repeating the old Stop or retained controls restored proposal work or dismissed newer custody.");
                RequireNewerIdentity();
                RequireRecovery("after repeating the old Stop and retained Send controls", expectedConsentCount: 2);
                ui.AssertHealthy();
                Console.WriteLine("PASS hosted Preview delayed Stop: old attempt refused, newer OpenId retained, no peer cancel or replay");

                void RequireNewerIdentity()
                {
                    Require(runtime.CompletionCustody.ReadActiveRounds() is [var current]
                        && JsonSerializer.Serialize(current, RoundTestJson) == newerIdentity
                        && commands.Count == beforeStop && !commands.Any(command => command.Path.EndsWith("/cancel", StringComparison.Ordinal))
                        && peer.OpenCalls == 1 && peer.RoundCalls == 2 && peer.Reviews == 0 && peer.QualityConfirmCalls == 0
                        && (service.DraftReviewCalls, service.ReviewCalls, service.CashCalls) == initialReviews
                        && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                        && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _) && !coordinator.HasColdCompletionCustody()
                        && fixture.StarterAiPreferenceReads == preferenceReads && alerts.Titles.Count == 2
                        && fixture.Owner.Capture() == owner && coordinator.Account.IsLinked
                        && coordinator.State.DisplayOwnerContext == owner && coordinator.State.Session.OwnerContext == owner
                        && coordinator.State.WorkspaceId == saved.Id && coordinator.State.Session.ActiveWorkspaceId == saved.Id
                        && coordinator.State.ContentRevision == saved.ContentRevision && coordinator.State.SavedRevision == saved.SavedRevision
                        && coordinator.State.Profile?.Created == false && coordinator.IsCreationCompletionRecoveryOwnerCurrent(original)
                        && coordinator.IsCreationCompletionInputsCurrent(nextInputs)
                        && coordinator.SaveFeedbackContext.Selection == selection
                        && (long)DraftPageField<object>(page, "_completionSelectionGeneration") == selection
                        && IssuedPageField<long>(page, "_appearanceGeneration") == appearance,
                        "Old-attempt Stop canceled/replaced newer custody, replayed work, or changed the current unfinished runner.");
                    AssertCompletionFilesUnchanged(runtime, files);
                }
            }
            finally
            {
                releaseReply.TrySetResult();
                try { await JoinPendingAsync(); }
                finally { if (delayedStop is not null) await delayedStop.WaitAsync(timeout); }
            }
        }

        async Task<Button> ReopenOriginalRecoveryAsync(string stage)
        {
            IssuedPageLifecycle(page, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await JoinPendingAsync();
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            return RequireRecovery(stage);
        }

        async Task HydrateSameSavedAsync(CharacterOverviewState previous)
        {
            // The concrete presenter reprojects the profile and may renew Session.
            // Stable owner/workspace/selection distinguish hydration from a switch.
            await runtime.Presenter.LoadAsync(saved.Id, default);
            var current = coordinator.State;
            Require(fixture.Owner.Capture() == owner && current.DisplayOwnerContext == owner
                && current.Session.OwnerContext == owner && runtime.Shell.State.OwnerContext == owner
                && current.WorkspaceId == saved.Id && current.Session.ActiveWorkspaceId == saved.Id
                && coordinator.SaveFeedbackContext.Selection == selection
                && (long)DraftPageField<object>(page, "_completionSelectionGeneration") == selection
                && current.ContentRevision == saved.ContentRevision && current.SavedRevision == saved.SavedRevision
                && SameCompletionDisplayRecord(current, previous)
                && current.ActiveTabId == previous.ActiveTabId && current.ActiveActionId == previous.ActiveActionId
                && current.ActiveSectionId == previous.ActiveSectionId
                && current.Profile?.Created == false && !ReferenceEquals(current.Profile, previous.Profile)
                && current.Error is null && !current.IsBusy && current.ConflictState is null,
                "Actual profile hydration did not refresh the profile with stable owner, runner, revisions, selection and Creation state.");
            AssertCompletionFilesUnchanged(runtime, files);
        }

        Button RequireRecovery(string stage, int expectedConsentCount = 1)
        {
            var visible = MinimalVisible(page).ToArray();
            var status = visible.OfType<Button>().SingleOrDefault(button => button.AutomationId == "creation-completion-ai-status");
            Require(status is { IsEnabled: true }
                && status.Text == CreationCompletionPage.Copy("Ai.Status", "Check original AI request")
                && DraftPageField<object>(page, "_busy") is false && page.Suggestions.Pending is null
                && DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal") is null
                && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null
                && DraftPageFieldOrNull<CharacterCreationCompletionApplyReview>(page, "_review") is null
                && !visible.Any(element => element.AutomationId is "creation-completion-ai-request"
                    or "creation-completion-ai-resume" or "creation-completion-draft-apply" or "creation-completion-apply")
                && alerts.Titles.Count == expectedConsentCount,
                "Preview lost original-only recovery or admitted stale/new proposal work " + stage + ".");
            return status!;
        }

        void RequireNoRecoveryControls() => Require(!MinimalVisible(page).Any(element => element.AutomationId is
            "creation-completion-ai-status" or "creation-completion-ai-request" or "creation-completion-ai-resume"
            or "creation-completion-draft-apply" or "creation-completion-apply"),
            "A replacement owner, session or runner received original recovery or proposal controls.");
    }

    // Hold a continuation after the journal monitor or HTTP body suspends its
    // read, without setting page or custody state. HTTP recovery arms after preflight.
    private sealed class HostedPreviewAwaitContext(IssuedPageUiContext ui, bool hold = true) : SynchronizationContext
    {
        private readonly object _gate = new();
        private TaskCompletionSource _posted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _operations;
        private bool _hold = hold;
        private Action? _pending;
        internal Task Posted => _posted.Task;
        internal Task Completed => _completed.Task;
        internal Action? AfterCallback { get; set; }
        public override void OperationStarted() { Interlocked.Increment(ref _operations); ui.OperationStarted(); }
        public override void OperationCompleted()
        {
            ui.OperationCompleted();
            if (Interlocked.Decrement(ref _operations) == 0) _completed.TrySetResult();
        }
        public override void Post(SendOrPostCallback callback, object? state)
        {
            lock (_gate)
            {
                if (_hold && _pending is null)
                {
                    _pending = () => Resume(callback, state);
                    _posted.TrySetResult();
                    return;
                }
            }
            Forward(callback, state);
        }
        internal void HoldNextPost()
        {
            lock (_gate) { _hold = true; }
        }
        internal void Release()
        {
            Action? pending;
            lock (_gate) { _hold = false; pending = _pending; _pending = null; }
            if (pending is not null) ui.Post(_ => pending(), null);
        }
        internal void ResumeAndHoldNext()
        {
            Require(ReferenceEquals(Current, ui), "SETUP: resume the held continuation on the managed UI pump.");
            Action? pending;
            lock (_gate)
            {
                pending = _pending; _pending = null; _hold = true;
                _posted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            Require(pending is not null, "SETUP: no held continuation to resume.");
            pending!();
        }
        private void Forward(SendOrPostCallback callback, object? state) => ui.Post(_ => Resume(callback, state), null);
        private void Resume(SendOrPostCallback callback, object? state)
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try { callback(state); AfterCallback?.Invoke(); }
            finally { SetSynchronizationContext(previous); }
        }
    }

    // Reopen an actual saved conversion through current Core and dashboard entry policy.
    internal static async Task CheckSavedResourcesDashboardRecordAsync(string contentRoot, string fixtureDirectory,
        string observedRecord, string output)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            Require(!File.Exists(output) && !Directory.Exists(output), "Fresh cold-check receipt required.");
            using var manifest = System.Text.Json.JsonDocument.Parse(
                File.ReadAllBytes(Path.Combine(fixtureDirectory, "RESULT.json")));
            var expected = manifest.RootElement;
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                creationCompletion: true, creationFinalization: true, creationPrerequisite: true,
                creationAttributes: true, creationSkills: true, productionCreationOverview: true);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            runtime.Id = new CharacterWorkspaceId(expected.GetProperty("workspaceId").GetString()!);
            byte[] observed = File.ReadAllBytes(observedRecord);
            Require(observed.Length is > 0 and <= 16777216, "Unbounded native record.");
            string target = Path.Combine(runtime.StateDirectory, "workspaces", runtime.Id.Value + ".json");
            Require(!File.Exists(target), "Observed fixture ID collides with harness workspace.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllBytesAsync(target, observed);
            var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            await HydrateFinalizationOwnerAsync(runtime, owners, stored);
            var state = runtime.Services.GetRequiredService<ICharacterCreationResourcesService>().Load(new(runtime.Id)).Value!;
            var completion = await runtime.Coordinator.LoadCreationCompletionInputsAsync();
            int karma = expected.GetProperty("selectedOption").GetProperty("KarmaInvestment").GetInt32();
            string option = expected.GetProperty("selectedOption").GetProperty("OptionId").GetString()!;
            Require(state.PendingDraft?.SelectedOptionId == option && state.Budget.KarmaInvestment == karma
                && completion.Value?.Skills.CompositeBaseline?.Selections.TotalKarmaInvestment == karma,
                "Fresh Core did not recover both Resources and retained composite selections.");
            Require(System.Text.Json.JsonSerializer.Serialize(state.Budget) ==
                System.Text.Json.JsonSerializer.Serialize(expected.GetProperty("corePreview").GetProperty("BudgetAfter")),
                "Native/cold Core budget differs from exact fixture preview.");
            Require(stored.ContentRevision == expected.GetProperty("contentRevision").GetInt64() + 1
                && stored.SavedRevision == stored.ContentRevision
                && (stored.Document.AuxiliaryState.CharacterCreationResourcesReceipts?.Count ?? 0) ==
                    expected.GetProperty("resourcesReceiptCount").GetInt32() + 1,
                "Native conversion did not have one exact durable revision and receipt.");
            var overview = runtime.Coordinator.State;
            var presenter = new CharacterCreationResourcesInteractionPresenter(
                runtime.Services.GetRequiredService<ICharacterCreationResourcesService>(),
                runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>());
            var typed = presenter.Load(overview);
            var stage = overview.CreationWizard!.Steps.Single(row =>
                row.StepId == CharacterCreationWizardStepIds.Resources);
            bool typedReady = BuildPageUiProjection.HasExactTypedResourcesAuthority(typed, overview);
            bool canOpen = BuildPageUiProjection.CanOpenExactTypedCreationStage(
                stage, CharacterCreationWizardStepIds.Resources, typedReady);
            await File.WriteAllTextAsync(output, System.Text.Json.JsonSerializer.Serialize(new
            {
                status = "SAVED_RESOURCES_RECORD_AND_ROUTE_OBSERVED",
                stage, typedReady, canOpen, coreCanEdit = state.CanEdit, coreBlockers = state.Blockers,
                observedRecordSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(observed)).ToLowerInvariant(),
                fixtureResultSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    File.ReadAllBytes(Path.Combine(fixtureDirectory, "RESULT.json")))).ToLowerInvariant(),
                state.Binding, state.Budget, state.PendingDraft, karma, nativeAccepted = false
            }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n");
            Require(typedReady, "Captured saved record did not produce exact typed Resources authority.");
            Require(canOpen, "SAVED_RESOURCES_REOPEN_ROUTE_DISABLED: " + string.Join(",", stage.Blockers));
            Require(File.ReadAllBytes(target).SequenceEqual(observed), "Dashboard entry evaluation changed the saved record.");
            Console.WriteLine("PASS captured saved Resources record can reopen through current dashboard projection");
        });
    }

    internal static Task RunCompositeResourcesSaveAsync(string contentRoot)
        => RunCreationCompletionDraftPageAsync(contentRoot, "draft-resources-save");

    private static async Task RunCreationCompletionDraftPageAsync(string contentRoot, string scenario)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var culture = CultureInfo.CurrentUICulture;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(scenario switch
            {
                "draft-de" => "de-AT", "draft-es" => "es-ES", _ => "en-GB"
            });
            var owners = new ControlledLinkedOwner();
            CompletionServiceProbe? service = null;
            DraftReopenReaderProbe? reader = null;
            var account = CreationPageAccount.For(AndroidAccountLinkStatus.Linked);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                accountService: account,
                creationCompletion: true, creationFinalization: true, creationPrerequisite: true,
                creationAttributes: true, creationSkills: true, productionCreationOverview: true,
                completionReaderDecorator: actual => reader = new(actual),
                completionServiceDecorator: actual =>
                {
                    service = new(actual, ui)
                    {
                        ThrowAfterDraftApply = scenario is "draft-lost-reply" or "draft-page-recovery"
                            or "draft-retention-recovery" or "draft-retention-owner",
                        DraftLookupUnavailable = scenario is "draft-lost-reply" or "draft-page-recovery"
                            or "draft-retention-recovery" or "draft-retention-owner",
                        TamperDraftReceipt = scenario == "draft-tampered-receipt"
                    };
                    return scenario == "draft-cash-unavailable" ? new ThrowingCompletionCashService(service) : service;
                });
            try
            {
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
                await HydrateFinalizationOwnerAsync(runtime, owners, before);
                var coordinator = runtime.Coordinator;
                var files = CompletionFiles(runtime);
                var root = new BuildPage(coordinator);
                var scroll = (IScrollViewController)(ScrollView)root.Content!;
                scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                var shell = new Shell();
                shell.Items.Add(new ShellContent { Content = root });
                window.Page = shell;
                await ui.DrainDispatchedAsyncVoidAsync();
                IssuedPageLifecycle(root, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();
                await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(root, "creation-completion-open"));
                var page = (CreationCompletionPage)root.Navigation.NavigationStack.Last();
                IssuedPageLifecycle(root, "OnDisappearing");
                using var alerts = new IssuedPageAlerts(page, window, confirmation => confirmation.SetResult(true));
                await alerts.PreflightAsync();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                var archetype = CompletionPageControl<Picker>(page, "creation-completion-archetype");
                archetype.SelectedIndex = archetype.ItemsSource.Cast<string>().ToList().IndexOf(
                    CreationCompletionPage.Copy("Archetype.General", "General survivor"));
                var language = MinimalVisible(page).OfType<Picker>()
                    .SingleOrDefault(x => x.AutomationId == "creation-completion-native-language");
                if (language is not null) language.SelectedIndex = 0;
                await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-preview"));
                var proposal = DraftPageField<CompletionAssistantProposal>(page, "_proposal");
                var draft = DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview");
                Require(service!.DraftReviewCalls == 1 && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                    && coordinator.IsCreationCompletionDraftReviewCurrent(draft),
                    "The real Preview handler must obtain an independent cash-free review without saving.");
                Require((await coordinator.ApplyCreationCompletionDraftAsync(draft with { }, "unissued-clone", true)).Value is null
                    && service.DraftApplyCalls == 0, "A copied review bypassed the actual issued-review registry.");
                AssertCompletionFilesUnchanged(runtime, files);
                MinimalRequireNoMachineValues(page);

                CharacterCreationCompletionApplyReview? career = null;
                if (scenario != "draft-cash-unavailable")
                {
                    var source = (await coordinator.LoadCreationCompletionStartingCashAsync(proposal)).Value!;
                    CompletionPageControl<Entry>(page, "creation-completion-cash-roll").Text =
                        (source.Dice * 3).ToString(CultureInfo.InvariantCulture); // Synthetic explicit player input.
                    await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-review"));
                    career = DraftPageField<CharacterCreationCompletionApplyReview>(page, "_review");
                    AssertCompletionAvailableActionLabels(page);
                }
                else
                {
                    Require(service.ReviewCalls == 0
                        && !MinimalVisible(page).Any(x => x.AutomationId == "creation-completion-cash-roll"),
                        "Draft admission depended on successful Career cash setup.");
                }
                if (scenario == "draft-cash-unavailable")
                {
                    // Simulate losing the page's initial review while the original proposal remains valid.
                    // The real Core reviewer must reissue the review before the player can save it.
                    typeof(CreationCompletionPage).GetField("_draftReview", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, null);
                    typeof(CreationCompletionPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                    var recheck = CompletionPageControl<Button>(page, "creation-completion-review-draft");
                    Require(recheck.IsEnabled && recheck.Parent is VerticalStackLayout actions && ReferenceEquals(actions.Children[0], recheck),
                        "A transiently unavailable draft review left the player with only Discard.");
                    await ClickCompletionControlAsync(ui, recheck);
                    draft = DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview");
                    Require(service.DraftReviewCalls == 2 && service.DraftApplyCalls == 0 && coordinator.IsCreationCompletionDraftReviewCurrent(draft),
                        "Checking suggestions must freshly review the exact proposal without saving it.");
                }
                var apply = CompletionPageControl<Button>(page, "creation-completion-apply-draft");
                Require(apply.Parent is VerticalStackLayout footer && ReferenceEquals(footer.Children[0], apply) && apply.IsEnabled,
                    "The reviewed starter suggestions must offer Apply as the first footer action.");
                Require(apply.IsEnabled, "The editable-draft action is a placeholder instead of an admitted handler.");
                AssertCompletionFilesUnchanged(runtime, files);

                if (scenario == "draft-retention-capacity")
                {
                    // Synthetic unresolved custody fills the real admission seam;
                    // the attempted save below uses the actual issued UI/Core review.
                    object[] retained = SeedUnresolvedCompletionCustody(coordinator, draft, career!,
                        RunnerSessionCoordinator.PendingCreationCompletionCapacity);
                    await ClickCompletionControlAsync(ui, apply);
                    var refused = DraftPageField<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>>(
                        page, "_draftCompletion");
                    var careerRefused = await coordinator.ApplyCreationCompletionAsync(career!, "capacity-career", true);
                    Require(refused.Value is null && careerRefused.Value is null
                        && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                        && coordinator.IsCreationCompletionDraftReviewCurrent(draft)
                        && coordinator.IsCreationCompletionReviewCurrent(career!)
                        && coordinator.IsCreationCompletionProposalCurrent(proposal),
                        "Saturation dispatched or consumed a new draft/Career proposal.");
                    Require(SameCompletionCustody(retained, CompletionCustody(coordinator)),
                        "Saturation evicted or replaced unresolved operation identities.");
                    AssertCompletionFilesUnchanged(runtime, files);
                    return;
                }
                object[] seeded = scenario == "draft-retention-recovery"
                    ? SeedUnresolvedCompletionCustody(coordinator, draft, career!,
                        RunnerSessionCoordinator.PendingCreationCompletionCapacity - 1) : [];

                if (scenario == "draft-discard")
                {
                    await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-cancel"));
                    ((IButtonController)apply).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(root.Navigation.NavigationStack.Count == 1
                        && !coordinator.IsCreationCompletionProposalCurrent(proposal)
                        && !coordinator.IsCreationCompletionDraftReviewCurrent(draft)
                        && (await coordinator.ApplyCreationCompletionDraftAsync(draft, "discarded-draft", true)).Value is null,
                        "Discard retained usable draft authority or failed to return to Creation.");
                    Require(service.DraftApplyCalls == 0 && service.ApplyCalls == 0, "Discard wrote the runner.");
                    AssertCompletionFilesUnchanged(runtime, files);
                    return;
                }

                if (scenario is "draft-discard-return-owner" or "draft-discard-return-aba")
                {
                    var cancel = CompletionPageControl<Button>(page, "creation-completion-cancel");
                    var originalOwner = owners.Capture();
                    var originalDisplay = coordinator.State;
                    var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                        .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
                    int interleavings = 0;
                    Task dispatched;
                    await gate.WaitAsync();
                    try
                    {
                        dispatched = ui.BeginAsyncVoid(() => ((IButtonController)cancel).SendClicked());
                        Require(!dispatched.IsCompleted, "SETUP: discard did not await the real workspace gate.");
                        ui.BeforeNextPostedCallback(() =>
                        {
                            // Run after real retirement, before the page resumes its await.
                            // No authority/receipt is forged and no timing delay is used.
                            Require(!coordinator.IsCreationCompletionProposalCurrent(proposal)
                                && coordinator.CanReturnFromCreationCompletion(originalDisplay),
                                "SETUP: owner interleaving did not follow successful original-owner retirement.");
                            owners.Set(ContactsOwnerB);
                            if (scenario == "draft-discard-return-aba") owners.Set(originalOwner.Owner);
                            Require(owners.Capture() != originalOwner, "SETUP: owner transition stamp did not change.");
                            interleavings++;
                        });
                    }
                    finally { gate.Release(); }
                    await JoinIssuedPageAsync(dispatched);
                    Require(interleavings == 1 && root.Navigation.NavigationStack.Count == 2
                        && ReferenceEquals(page, root.Navigation.NavigationStack.Last())
                        && ReferenceEquals(proposal, DraftPageField<CompletionAssistantProposal>(page, "_proposal"))
                        && ReferenceEquals(draft, DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview"))
                        && !cancel.IsEnabled,
                        "Discard resumed an obsolete owner page, replaced its state or navigated away.");
                    ((IButtonController)apply).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(service.DraftApplyCalls == 0 && service.ApplyCalls == 0,
                        "A stale post-discard action wrote the runner.");
                    AssertCompletionFilesUnchanged(runtime, files);
                    return;
                }

                if (scenario is "draft-owner-aba" or "draft-departed" or "draft-queued-page" or "draft-queued-owner")
                {
                    SemaphoreSlim? gate = null;
                    Task? dispatched = null;
                    if (scenario.StartsWith("draft-queued-", StringComparison.Ordinal))
                    {
                        gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                            .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
                        await gate.WaitAsync();
                        dispatched = ui.BeginAsyncVoid(() => ((IButtonController)apply).SendClicked());
                    }
                    try
                    {
                        if (scenario is "draft-owner-aba" or "draft-queued-owner")
                        {
                            var original = owners.Capture();
                            owners.Set(ContactsOwnerB);
                            owners.Set(original.Owner);
                            Require(owners.Capture() != original, "SETUP: owner ABA did not change its transition stamp.");
                        }
                        else IssuedPageLifecycle(page, "OnDisappearing");
                        if (dispatched is null)
                            await ClickCompletionControlAsync(ui, apply);
                    }
                    finally { gate?.Release(); }
                    if (dispatched is not null) await JoinIssuedPageAsync(dispatched);
                    Require(service.DraftApplyCalls == 0 && service.ApplyCalls == 0, "A stale page or owner wrote after queuing.");
                    AssertCompletionFilesUnchanged(runtime, files);
                    return;
                }

                if (scenario == "draft-career-consumes")
                {
                    await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-apply"));
                    Require(service.ApplyCalls == 1 && coordinator.State.Profile?.Created == true,
                        "The existing Career route did not finalize exactly once.");
                    var old = await coordinator.ApplyCreationCompletionDraftAsync(draft,
                        service.LastApplyRequest!.IdempotencyKey, true);
                    Require(old.Value is null && service.DraftApplyCalls == 0
                        && !coordinator.IsCreationCompletionProposalCurrent(proposal),
                        "A Career-consumed proposal switched to editable draft.");
                    return;
                }

                if (scenario == "draft-reload-fault") service.AfterDraftApply = () => reader!.FailReads = true;
                if (scenario == "draft-navigation-fault")
                {
                    var proxy = page.Navigation;
                    var inner = proxy.GetType().GetProperty("Inner", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                        ?? throw new InvalidOperationException("SETUP: actual MAUI navigation proxy has no Inner seam.");
                    var original = (INavigation)inner.GetValue(proxy)!;
                    inner.SetValue(proxy, new FailDraftReturnOnce(original));
                }
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() =>
                {
                    ((IButtonController)apply).SendClicked();
                    ((IButtonController)apply).SendClicked(); // Retained control; must never dispatch twice.
                }));
                Require(service.DraftApplyCalls == 1 && service.ApplyCalls == 0,
                    "Repeated draft taps dispatched more than one save or entered Career.");
                Require(!coordinator.IsCreationCompletionProposalCurrent(proposal)
                    && !coordinator.IsCreationCompletionDraftReviewCurrent(draft)
                    && (career is null || !coordinator.IsCreationCompletionReviewCurrent(career)),
                    "A dispatched draft left either old review mode active.");
                if (career is not null)
                {
                    var switched = await coordinator.ApplyCreationCompletionAsync(career, service.LastDraftCommand!.IdempotencyKey, true);
                    Require(switched.Value is null && service.ApplyCalls == 0, "The consumed draft proposal switched to Career.");
                }
                var crossKey = await coordinator.ApplyCreationCompletionDraftAsync(draft, "different-draft-key", true);
                Require(crossKey.Value is null && service.DraftApplyCalls == 1, "Recovery accepted a new command key.");

                if (scenario == "draft-retention-owner")
                {
                    var originalOwner = owners.Capture();
                    object[] custody = CompletionCustody(coordinator);
                    Require(custody.Length == 1
                        && coordinator.TryGetPendingCreationCompletion(out var pending, out _, out var key)
                        && ReferenceEquals(pending, draft) && key == service.LastDraftCommand!.IdempotencyKey,
                        "The real unknown draft lost its original custody.");
                    int lookups = service.DraftLookupCalls;
                    owners.Set(ContactsOwnerB);
                    Require(!coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                        && coordinator.RetainedDraftCompletion(draft) is null,
                        "Another owner could display the pending draft.");
                    await coordinator.ApplyCreationCompletionDraftAsync(draft, service.LastDraftCommand!.IdempotencyKey, true);
                    coordinator.CompleteCreationCompletionNavigation(draft);
                    owners.Set(originalOwner.Owner);
                    Require(owners.Capture() != originalOwner
                        && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                        && coordinator.RetainedDraftCompletion(draft) is null,
                        "An A-to-B-to-A transition rebound the original pending stamp.");
                    await coordinator.ApplyCreationCompletionDraftAsync(draft, service.LastDraftCommand.IdempotencyKey, true);
                    coordinator.CompleteCreationCompletionNavigation(draft);
                    Require(service.DraftApplyCalls == 1 && service.DraftLookupCalls == lookups
                        && SameCompletionCustody(custody, CompletionCustody(coordinator)),
                        "Stale-owner recovery looked up, redispatched or retired the original operation.");
                    return;
                }

                if (scenario is "draft-lost-reply" or "draft-page-recovery" or "draft-retention-recovery")
                {
                    var unknown = DraftPageField<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>>(page, "_draftCompletion");
                    Require(unknown.Outcome == "outcome-unknown" && unknown.Value is null,
                        "An unavailable lookup was represented as a confirmed save.");
                    Require(service.LastDraftLookup?.IdempotencyKey == service.LastDraftCommand!.IdempotencyKey
                        && service.LastDraftLookup.CommandDigest == CharacterCreationCompletionDraftRules.CommandDigest(service.LastDraftCommand),
                        "Lost acknowledgement recovery changed its exact key or command identity.");
                    if (scenario == "draft-page-recovery")
                    {
                        IssuedPageLifecycle(page, "OnDisappearing");
                        ((CreationPageAccount)(object)account).Status = AndroidAccountLinkStatus.Unlinked;
                        await root.Navigation.PopAsync(false);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        IssuedPageLifecycle(root, "Refresh");
                        Require(!MinimalVisible(root).Any(x => x.AutomationId == "creation-completion-open"),
                            "A pending save exposed new suggestions on an unlinked device.");
                        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(root, "creation-completion-pending-open"));
                        page = (CreationCompletionPage)root.Navigation.NavigationStack.Last();
                        IssuedPageLifecycle(root, "OnDisappearing");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                        Require(ReferenceEquals(draft, DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview")),
                            "Page replacement regenerated a pending operation instead of retaining the issued review.");
                    }
                    if (scenario == "draft-retention-recovery")
                    {
                        object[] full = CompletionCustody(coordinator);
                        Require(full.Length == RunnerSessionCoordinator.PendingCreationCompletionCapacity
                            && SameCompletionCustody(seeded, full.Take(seeded.Length).ToArray())
                            && coordinator.TryGetPendingCreationCompletion(out var pending, out _, out var key)
                            && ReferenceEquals(pending, draft) && key == service.LastDraftCommand!.IdempotencyKey,
                            "The last slot displaced unresolved custody or changed its exact pending identity.");
                        coordinator.CompleteCreationCompletionNavigation(draft);
                        Require(SameCompletionCustody(full, CompletionCustody(coordinator)),
                            "An unknown operation was retired to make capacity.");
                    }
                    service.DraftLookupUnavailable = false;
                    await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-check-result"));
                }

                var result = DraftPageField<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>>(page, "_draftCompletion");
                Require(result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null },
                    "Actual draft Apply/Lookup did not retain a confirmed Core receipt.");
                var receipt = result.Value!;
                Require(receipt.CommandDigest == CharacterCreationCompletionDraftRules.CommandDigest(service.LastDraftCommand!)
                    && receipt.ReceiptDigest == CharacterCreationCompletionDraftRules.ReceiptDigest(receipt),
                    "The handler accepted a mismatched draft receipt.");
                // Read through a fresh Core store. No in-memory service stub stands in for durability.
                var coldStore = new FileWorkspaceStore(runtime.StateDirectory);
                var coldOwner = owners.Current;
                // Core reserves the owner overload for non-local scopes.
                var coldRead = coldOwner.IsLocalSingleUser
                    ? coldStore.Get(runtime.Id) : coldStore.Get(coldOwner, runtime.Id);
                Require(coldRead.Success && coldRead.Value is not null,
                    $"Fresh Core draft read failed: {coldRead.Outcome}.");
                var cold = coldRead.Value!;
                Require(cold.ContentRevision == before.ContentRevision + 1 && cold.SavedRevision == cold.ContentRevision
                    && cold.Document.Content == before.Document.Content
                    && coordinator.State.Profile?.Created == false,
                    "The actual editable draft did not save one Creation revision.");
                if (scenario == "draft-reopen-edit-finish")
                {
                    var expected = proposal.Request.QualityOptionIds.Order(StringComparer.Ordinal).ToArray();
                    Require(expected.Length > 0, "Test setup proposed no qualities before Apply.");
                    var reopened = await coordinator.LoadCreationCompletionInputsAsync();
                    var savedIds = reopened.Value?.Skills.CompositeBaseline?.Selections.QualityOptionIds;
                    Require(savedIds is not null && savedIds.Order(StringComparer.Ordinal).SequenceEqual(expected),
                        "The saved character does not contain every reviewed quality after Apply.");
                    var freshQualities = coordinator.LoadCreationQualities().Value!;
                    var editorOnReturn = CreationQualitiesPhoneAuthority.ProjectEditor(freshQualities, coordinator.State);
                    var onReturn = new CreationQualitiesPhoneDraft();
                    Require(onReturn.Bind(freshQualities, coordinator.State)
                        && onReturn.SelectedOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected)
                        && editorOnReturn.SelectedOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected),
                        "The reopened Qualities page did not select the exact reviewed qualities.");
                    var choices = freshQualities.Preview.Selections;
                    var summary = BuildPage.QualitiesStageDetail(freshQualities);
                    Require(choices.Count == expected.Length && choices.Take(2).All(choice =>
                            summary.Contains(QualityCatalogStrings.Name(choice.SourceId, choice.Name), StringComparison.Ordinal))
                        && (choices.Count <= 2 || summary.EndsWith($"+{choices.Count - 2}", StringComparison.Ordinal)),
                        "The Creation overview lost the applied quality names or count.");
                    var spent = new CharacterCreationQualitiesBudget(25, 25, 0, false, []);
                    var exhausted = freshQualities.Preview with
                    {
                        PositiveQualityBudget = spent, NegativeQualityBudget = spent, KarmaRemaining = 0,
                        MetagenicPositiveKarma = 0, MetagenicNegativeKarma = 0
                    };
                    Require(CreationQualitiesPage.BudgetCard(exhausted) is null,
                        "The quality editor left an empty or fully spent budget card.");
                    var partial = CreationQualitiesPage.BudgetCard(exhausted with
                    {
                        NegativeQualityBudget = spent with { Used = 24, Remaining = 1 }
                    });
                    Require(partial?.Content is VerticalStackLayout rows && rows.Children.Count == 1
                        && rows.Children[0] is Grid { AutomationId: "creation-qualities-budget-negative" },
                        "The quality editor should show only the remaining budget.");
                    var blocked = CreationQualitiesPage.BudgetCard(exhausted with
                    {
                        PositiveQualityBudget = spent with { Blockers = ["blocked"] }, KarmaRemaining = -1
                    });
                    Require(blocked?.Content is VerticalStackLayout warnings && warnings.Children.Count == 2,
                        "A blocking budget or Karma deficit disappeared.");
                    // Return through the real Creation entry and read the accepted draft
                    // without preparing a new suggestion or attempting another save.
                    var persisted = CompletionFiles(runtime);
                    int reviewCount = service.DraftReviewCalls;
                    IssuedPageLifecycle(root, "Refresh");
                    await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(root, "creation-completion-open"));
                    var savedPage = (CreationCompletionPage)root.Navigation.NavigationStack.Last();
                    IssuedPageLifecycle(root, "OnDisappearing");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(savedPage, "OnAppearing")));
                    const string qualityPrefix = "creation-completion-saved-quality:";
                    var labels = MinimalVisible(savedPage).OfType<Label>()
                        .Where(x => x.AutomationId?.StartsWith(qualityPrefix, StringComparison.Ordinal) == true).ToArray();
                    Require(labels.Select(x => x.AutomationId![qualityPrefix.Length..]).Order(StringComparer.Ordinal)
                            .SequenceEqual(expected),
                        "The saved Starter suggestions page did not show every accepted quality exactly once.");
                    foreach (var label in labels)
                    {
                        var id = label.AutomationId![qualityPrefix.Length..];
                        var option = reopened.Value!.Lifestyles.Qualities.Authority.Options.Single(x => x.OptionId == id);
                        Require(label.Text == string.Format(CultureInfo.CurrentCulture,
                                CreationCompletionPage.Copy("Draft.SavedQuality", "{0} · Rating {1}"), option.Name, option.Rating),
                            "A saved quality lost its reviewed name or rating on return.");
                    }
                    Require(!MinimalVisible(savedPage).OfType<Label>().Any(x => x.TextColor == NativeTheme.Danger)
                        && service.DraftReviewCalls == reviewCount && service.DraftApplyCalls == 1,
                        "Reopening an accepted draft displayed an error or repeated the original review or save.");
                    IssuedPageLifecycle(savedPage, "OnDisappearing");
                    await root.Navigation.PopAsync(false);
                    await ui.DrainDispatchedAsyncVoidAsync();
                    AssertCompletionFilesUnchanged(runtime, persisted);
                    Console.WriteLine("PASS exact quality IDs on saved runner and Qualities editor after Apply, count=" + expected.Length);
                }
                var savedFiles = CompletionFiles(runtime);
                if (scenario is "draft-navigation-fault" or "draft-reload-fault")
                {
                    Require(ReferenceEquals(root.Navigation.NavigationStack.Last(), page)
                        && MinimalVisible(page).Any(x => x.AutomationId == "creation-completion-continue-draft"),
                        "A failed post-save step erased the confirmed receipt or offered a new Apply.");
                    Require(coordinator.TryGetPendingCreationCompletion(out var pending, out _, out var key)
                        && ReferenceEquals(pending, draft) && key == service.LastDraftCommand!.IdempotencyKey
                        && coordinator.RetainedDraftCompletion(draft)?.Value?.ReceiptDigest == receipt.ReceiptDigest,
                        "Failed draft reload/navigation did not preserve the original confirmed custody.");
                    reader!.FailReads = false;
                    await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-continue-draft"));
                    Require(DraftPageField<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>>(
                        page, "_draftCompletion").Value?.ReceiptDigest == receipt.ReceiptDigest,
                        "Reopening changed the confirmed receipt.");
                    AssertCompletionFilesUnchanged(runtime, savedFiles);
                }
                Require(root.Navigation.NavigationStack.Count == 1 && service.DraftApplyCalls == 1
                    && coordinator.IsCreationCompletionDraftReceiptCurrent(receipt) && alerts.Titles.Count == 0,
                    "Draft save failed to reopen Creation, repeated Apply, or requested Career loss consent.");

                Require(SameCompletionCustody(seeded, CompletionCustody(coordinator))
                    && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                    "A successful draft exit leaked custody or evicted another unresolved operation.");
                if (scenario == "draft-retention-recovery")
                    Require(service.LastDraftLookup?.IdempotencyKey == service.LastDraftCommand!.IdempotencyKey
                        && service.LastDraftLookup.CommandDigest == CharacterCreationCompletionDraftRules.CommandDigest(service.LastDraftCommand),
                        "Full-capacity recovery changed the original lookup identity.");

                if (scenario is "draft-reopen-edit-finish" or "draft-resources-save")
                {
                    var authority = coordinator.LoadCreationAttributes().Value!;
                    var editor = new CreationAttributesPhoneDraft();
                    editor.Bind(authority, coordinator.State);
                    var chosen = editor.Allocations(authority).First(row => row.PriorityPoints > 0);
                    var changed = editor.ChangedAllocations(authority, chosen.AttributeId, -1, 0)!;
                    var preview = coordinator.PreviewCreationAttributes(authority.Binding, changed,
                        editor.PlayerChosenIdsForChoice(chosen.AttributeId)).Value!;
                    var edited = await coordinator.ConfirmCreationAttributesAsync(preview, changed);
                    Require(edited.Receipt is not null && edited.RefreshedState is not null,
                        "A saved composite Creation draft could not be manually edited through the real native handler.");
                    if (scenario == "draft-resources-save")
                    {
                        await AssertCompositeResourcesConversionAsync(ui, runtime, root, window);
                        return;
                    }
                    var editFiles = CompletionFiles(runtime);
                    Require((await coordinator.ApplyCreationCompletionDraftAsync(draft, service.LastDraftCommand!.IdempotencyKey, true))
                        .Value?.ReceiptDigest == receipt.ReceiptDigest && service.DraftApplyCalls == 1,
                        "Later editing resaved the consumed draft.");
                    AssertCompletionFilesUnchanged(runtime, editFiles);
                    var fresh = await coordinator.LoadCreationCompletionInputsAsync();
                    Require(fresh.Value is not null && fresh.Value.Skills.Binding.ContentRevision > receipt.ContentRevision,
                        "Fresh Finish could not read the manually edited saved draft.");
                    var next = await coordinator.BuildCreationCompletionProposalAsync(fresh.Value!,
                        CompletionIntent(owners.Capture(), fresh.Value!));
                    Require(next.Value is not null && coordinator.IsCreationCompletionProposalCurrent(next.Value),
                        "Fresh Finish could not issue a new proposal after the saved draft was edited.");
                    var retained = fresh.Value!.Skills.CompositeBaseline!.Selections;
                    var reviewedIds = proposal.Request.QualityOptionIds.Order(StringComparer.Ordinal).ToArray();
                    var retainedIds = retained.QualityOptionIds.Order(StringComparer.Ordinal).ToArray();
                    var proposedIds = next.Value!.Request.QualityOptionIds;
                    var retainedContacts = retained.Contacts.Count(before => next.Value!.Request.Contacts.Any(after =>
                        System.Text.Json.JsonSerializer.Serialize(before) == System.Text.Json.JsonSerializer.Serialize(after)));
                    Require(retainedIds.SequenceEqual(reviewedIds),
                        $"Attribute edit changed the {reviewedIds.Length} reviewed qualities to {retainedIds.Length}.");
                    Require(retainedIds.All(id => proposedIds.Contains(id)),
                        $"Fresh Finish dropped {retainedIds.Count(id => !proposedIds.Contains(id))} of {retainedIds.Length} qualities. Kept {retainedContacts} of {retained.Contacts.Count()} contact records.");
                    Require(retainedContacts == retained.Contacts.Count(),
                        $"Fresh Finish retained the qualities but matched only {retainedContacts} of {retained.Contacts.Count()} contacts.");
                    Require(next.Value!.Evaluation.Value is not null,
                        $"Fresh Finish proposal has no evaluated plan: {next.Outcome}; blockers="
                        + string.Join(",", next.Blockers.Concat(next.Value.Evaluation.Blockers).Take(8))
                        + "; remaining=" + string.Join(",", next.Value.RemainingTasks.Take(8)));
                    Require(CharacterCreationCompletionPreservationRules.Check(fresh.Value,
                            next.Value.Evaluation.Value!.Selections).Count == 0,
                        "Fresh Finish lost applied selections while planning the new purchase basket.");
                    var cashResult = await coordinator.LoadCreationCompletionStartingCashAsync(next.Value!);
                    Require(cashResult is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null },
                        $"Fresh Finish starting cash unavailable: {cashResult.Outcome}; blockers="
                        + string.Join(",", cashResult.Blockers.Take(8)));
                    var cash = cashResult.Value!;
                    var reviewed = await coordinator.ReviewCreationCompletionAsync(next.Value!, new(cash.AuthorityDigest, cash.Dice * 3));
                    Require(reviewed.Value is not null, "Fresh Finish could not review Career after a draft edit.");
                    var finished = await coordinator.ApplyCreationCompletionAsync(reviewed.Value!, "fresh-finish-after-draft", true);
                    Require(finished.Value is not null && coordinator.State.Profile?.Created == true
                        && service.ApplyCalls == 1 && service.DraftApplyCalls == 1,
                        "A fresh proposal on the edited draft could not finalize normally.");
                }
                ui.AssertHealthy();
                Console.WriteLine("PASS actual native/Core three-action scenario: " + scenario);
            }
            finally
            {
                window.Page = null;
                Application.Current = previousApp;
                CultureInfo.CurrentUICulture = culture;
            }
        });
    }

    private static object[] CompletionCustody(RunnerSessionCoordinator coordinator)
        => ((System.Collections.IEnumerable)typeof(RunnerSessionCoordinator)
            .GetField("_completionPending", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(coordinator)!)
            .Cast<object>().ToArray();

    private static bool SameCompletionCustody(object[] expected, object[] actual)
        => expected.Length == actual.Length && expected.Zip(actual).All(pair => ReferenceEquals(pair.First, pair.Second));

    private static object[] SeedUnresolvedCompletionCustody(RunnerSessionCoordinator coordinator,
        CharacterCreationCompletionDraftReview draft, CharacterCreationCompletionApplyReview career, int count)
    {
        // Setup only: distinct abandoned workspace/transition identities, no fake
        // receipt or Core result. Production admission and real dispatch are exercised.
        var retain = typeof(RunnerSessionCoordinator).GetMethod(
            "RetainCompletionOperation", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Type mode = retain.GetParameters()[1].ParameterType;
        var original = coordinator.State;
        for (int index = 0; index < count; index++)
        {
            var owner = new OwnerContextStamp(original.DisplayOwnerContext!.Value.Owner,
                "completion-retention-test", index);
            var workspace = new CharacterWorkspaceId("completion-retained-workspace-" + index);
            var display = original with
            {
                WorkspaceId = workspace,
                DisplayOwnerContext = owner,
                Session = original.Session with { OwnerContext = owner, ActiveWorkspaceId = workspace }
            };
            bool draftMode = index % 2 == 0;
            object review = draftMode ? draft with { } : career with { };
            Require((bool)retain.Invoke(coordinator,
                [display, Enum.Parse(mode, draftMode ? "Draft" : "Career"), review, "retained-key-" + index])!,
                "SETUP: capacity was exhausted before the configured bound.");
            coordinator.CompleteCreationCompletionNavigation(review);
        }
        object[] retained = CompletionCustody(coordinator);
        Require(retained.Length == count, "Unresolved custody was silently retired.");
        return retained;
    }

    private static T DraftPageField<T>(CreationCompletionPage page, string name) where T : class
        => DraftPageFieldOrNull<T>(page, name)
            ?? throw new InvalidOperationException("Missing actual page state: " + name);

    private static T? DraftPageFieldOrNull<T>(CreationCompletionPage page, string name) where T : class
        => (T?)typeof(CreationCompletionPage).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(page);

    private sealed class DraftReopenReaderProbe(IOwnerBoundCharacterCreationCompletionReader actual)
        : IOwnerBoundCharacterCreationCompletionReader
    {
        public volatile bool FailReads;
        public CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs> LoadCompletionInputs(
            OwnerContextStamp owner, CharacterCreationSkillsLoadRequest request, CancellationToken cancellationToken = default)
            => actual.LoadCompletionInputs(owner, request, cancellationToken);
        public CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs> LoadCompletionInputsWithLoadout(
            OwnerContextStamp owner, CharacterCreationSkillsLoadRequest request, CancellationToken cancellationToken = default)
        {
            if (FailReads) throw new IOException("Synthetic post-save draft reopen failure.");
            return actual.LoadCompletionInputsWithLoadout(owner, request, cancellationToken);
        }
    }

    private sealed class FailDraftReturnOnce(INavigation inner) : INavigation
    {
        private bool _fail = true;
        public IReadOnlyList<Page> NavigationStack => inner.NavigationStack;
        public IReadOnlyList<Page> ModalStack => inner.ModalStack;
        public void InsertPageBefore(Page page, Page before) => inner.InsertPageBefore(page, before);
        public void RemovePage(Page page) => inner.RemovePage(page);
        public Task PushAsync(Page page) => inner.PushAsync(page);
        public Task PushAsync(Page page, bool animated) => inner.PushAsync(page, animated);
        public Task<Page> PopAsync() => inner.PopAsync();
        public Task<Page> PopAsync(bool animated) => inner.PopAsync(animated);
        public Task PushModalAsync(Page page) => inner.PushModalAsync(page);
        public Task PushModalAsync(Page page, bool animated) => inner.PushModalAsync(page, animated);
        public Task<Page> PopModalAsync() => inner.PopModalAsync();
        public Task<Page> PopModalAsync(bool animated) => inner.PopModalAsync(animated);
        public Task PopToRootAsync() => PopToRootAsync(true);
        public Task PopToRootAsync(bool animated)
        {
            if (_fail) { _fail = false; throw new IOException("Synthetic saved-draft navigation failure."); }
            return inner.PopToRootAsync(animated);
        }
    }
    private static async Task AssertCompositeResourcesConversionAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, BuildPage root, Window window)
    {
        var coordinator = runtime.Coordinator;
        var original = coordinator.State;
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var before = store.Get(runtime.Id).Value!;
        var beforeFiles = CompletionFiles(runtime);
        Require(before.Document.AuxiliaryState.CharacterCreationCompletionDrafts is not null,
            "SETUP: Resources regression must edit an actually saved composite draft.");
        var actual = new CharacterCreationResourcesInteractionPresenter(
            runtime.Services.GetRequiredService<ICharacterCreationResourcesService>(),
            runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>());
        var state = actual.Load(original).State
            ?? throw new InvalidOperationException("Saved composite Resources authority unavailable.");
        var option = state.Options.FirstOrDefault(row => row.IsEnabled && row.KarmaInvestment > 0
            && row.KarmaInvestment != state.Budget.KarmaInvestment)
            ?? throw new InvalidOperationException("SETUP: no different affordable nonzero conversion.");
        var core = runtime.Services.GetRequiredService<ICharacterCreationResourcesService>()
            .Preview(new(state.Binding, option.OptionId));
        Require(core.Outcome == CharacterCreationResourcesOutcomes.Available
            && core.Value is { CanConfirm: true } corePreview
            && CharacterCreationResourcesRules.IsCanonicalDigest(corePreview.CompositeReviewDigest),
            "SETUP: Core must issue an exact confirmable composite conversion.");
        var prepared = actual.Prepare(original, option.OptionId).PreparedPreview
            ?? throw new InvalidOperationException("Presentation lost the Core composite preview.");
        Require(prepared.CompositeReviewDigest == core.Value!.CompositeReviewDigest
            && CreationResourcesPhoneAuthority.PreparedMatches(prepared, state, original),
            "Android discarded the composite review binding and rejected Core's valid conversion.");
        Require(!CreationResourcesPhoneAuthority.PreparedMatches(prepared with { CompositeReviewDigest = null }, state, original)
            && !CreationResourcesPhoneAuthority.PreparedMatches(prepared with
                { CompositeReviewDigest = "sha256:" + new string('0', 64) }, state, original),
            "Missing or altered composite review binding was accepted by Android.");
        AssertCompletionFilesUnchanged(runtime, beforeFiles);

        var gear = new CharacterCreationGearInteractionPresenter(
            runtime.Services.GetRequiredService<ICharacterCreationGearService>(),
            runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationGearService>());
        var editor = new CreationResourcesPage(coordinator, actual, runtime.Presenter, gear);
        await root.Navigation.PushAsync(editor, false);
        using var editorAlerts = new IssuedPageAlerts(editor, window);
        await editorAlerts.PreflightAsync();
        await ui.DrainDispatchedAsyncVoidAsync();
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(editor, "OnAppearing")));
        var slider = MinimalVisible(editor).OfType<Slider>().Single(row =>
            row.AutomationId == "creation-resources-karma-slider");
        slider.Value = option.KarmaInvestment;
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(slider.Value == option.KarmaInvestment, "The selected conversion does not match the Core option.");
        AssertCompletionFilesUnchanged(runtime, beforeFiles);
        var choose = MinimalVisible(editor).OfType<Button>().Single(row =>
            row.AutomationId == "creation-resources-option-karma-" + option.KarmaInvestment);
        Require(choose.IsEnabled, "The real Resources route disabled an affordable conversion.");
        await ClickCompletionControlAsync(ui, choose);
        var review = root.Navigation.NavigationStack.Last() as CreationResourcesPreviewPage
            ?? throw new InvalidOperationException("Selecting valid Resources never opened its review page.");
        IssuedPageLifecycle(editor, "OnDisappearing");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(review, "OnAppearing")));
        var confirm = MinimalVisible(review).OfType<Button>().Single(row => row.AutomationId == "creation-resources-confirm");
        Require(confirm.IsEnabled, "The exact Core composite preview cannot be saved on Android.");
        var confirmStarted = System.Diagnostics.Stopwatch.StartNew();
        await ClickCompletionControlAsync(ui, confirm);
        Console.WriteLine("RESOURCES_CONFIRM_HANDLER_MS " + confirmStarted.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));
        var after = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
        var saved = after.Document.AuxiliaryState.CharacterCreationResourcesDraft;
        Require(after.ContentRevision == before.ContentRevision + 1 && after.SavedRevision == after.ContentRevision
            && after.Document.Content == before.Document.Content && saved is not null
            && saved.SelectedOptionId == option.OptionId && saved.KarmaInvestment == option.KarmaInvestment
            && saved.Budget.TotalStartingNuyen == option.TotalStartingNuyen
            && after.Document.AuxiliaryState.CharacterCreationResourcesReceipts?.Count
                == (before.Document.AuxiliaryState.CharacterCreationResourcesReceipts?.Count ?? 0) + 1,
            "The actual Resources handler did not checkpoint exactly the chosen nonzero conversion.");
        Require(ReferenceEquals(root.Navigation.NavigationStack.Last(), review)
            && MinimalVisible(review).OfType<Border>().Any(row => row.AutomationId == "creation-resources-confirm-receipt"),
            "The actual Resources save did not acknowledge its durable receipt before loading Gear.");
        var next = MinimalVisible(review).OfType<Button>().Single(row => row.AutomationId == "creation-resources-continue-next");
        Require(next.IsEnabled, "The saved Resources receipt has no explicit Continue action.");
        // Back after the saved receipt must refresh the actual newer
        // workspace, not leave the original Resources page on its old revision.
        await root.Navigation.PopAsync(animated: false);
        // Pop dispatches the real page lifecycle. Join it instead of injecting
        // another appearance while that asynchronous refresh is still running.
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(ReferenceEquals(root.Navigation.NavigationStack.Last(), editor),
            "Back after the saved receipt did not return to Resources.");
        Require(coordinator.State.ContentRevision == after.ContentRevision
            && coordinator.State.SavedRevision == after.SavedRevision,
            "Back after Save retained the pre-commit overview revision.");
        var savedNext = MinimalVisible(editor).OfType<Button>().Single(row => row.AutomationId == "creation-resources-open-gear");
        Require(savedNext.IsEnabled, "The reopened saved budget lost its next-step route.");
        await ClickCompletionControlAsync(ui, savedNext);
        Require(root.Navigation.NavigationStack.Last() is CreationGearPage,
            "Explicit Continue did not perform the fresh-authority reads and open Gear.");
        var files = CompletionFiles(runtime);
        ((IButtonController)confirm).SendClicked();
        await ui.DrainDispatchedAsyncVoidAsync();
        var stale = await coordinator.ConfirmCreationResourcesPurchaseAsync(actual, original, prepared);
        Require(stale.Receipt is null, "The consumed original Resources display dispatched another save.");
        AssertCompletionFilesUnchanged(runtime, files);

        var reopened = new CharacterCreationResourcesService(new FileWorkspaceStore(runtime.StateDirectory),
            runtime.Services.GetRequiredService<ICharacterSourceDataResolver>(),
            runtime.Services.GetRequiredService<ICharacterFileQueries>()).Load(new(runtime.Id));
        Require(reopened.Value is { PendingDraft: { } restored }
            && restored.SelectedOptionId == option.OptionId && restored.KarmaInvestment == option.KarmaInvestment
            && reopened.Value.Budget.TotalStartingNuyen == option.TotalStartingNuyen,
            "A fresh file-backed Core service lost the composite conversion.");
        var completion = await coordinator.LoadCreationCompletionInputsAsync();
        Require(completion.Value?.Skills.CompositeBaseline?.Selections.TotalKarmaInvestment == option.KarmaInvestment,
            "The conversion receipt did not atomically update the retained completion selections.");
        Require(editorAlerts.Titles.Count == 0, "A valid Resources selection showed a failure alert.");
        Console.WriteLine("PASS actual composite Resources nonzero review/save/reopen and stale-submit refusal");
    }

}

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCreationDashboardSaveContentionAsync(string contentRoot)
    {
        await VerifyScheduledReadPauseAsync();
        foreach (string scenario in new[] { "normal", "owner-aba", "page-leave", "refresh-during-save",
                     "other-page-reader", "other-page-owner-aba", "other-page-page-leave" })
            await RunCreationDashboardSaveContentionCaseAsync(contentRoot, scenario);
    }

    private static async Task VerifyScheduledReadPauseAsync()
    {
        var account = new AndroidAccountLinkService(null!, null!, null!, null!);
        var owners = new AndroidAccountOwnerContextAccessor(account);
        var credentials = (SemaphoreSlim)typeof(AndroidAccountLinkService)
            .GetField("_credentialCommitGate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(account)!;
        credentials.Wait();
        try { account.OwnerAuthority.PublishLocal(); }
        finally { credentials.Release(); }
        var owner = owners.Capture();
        int NestedRead() => owners.RunScheduledRead(owner, () => owners.RunScheduledRead(owner, () =>
        {
            Require(owners.TryAcquire(owner, out var lease), "Nested scheduled read lost original owner admission.");
            using (lease) return 17;
        }, default), default);
        Require(await Task.Run(NestedRead).WaitAsync(TimeSpan.FromSeconds(5)) == 17,
            "Nested scheduled reads did not complete.");
        using var canceled = new CancellationTokenSource();
        int ran = 0;
        using (var pause = await owners.PauseScheduledReadsAsync(default))
        {
            Task queued = Task.Run(() => owners.RunScheduledRead(owner,
                () => Interlocked.Increment(ref ran), canceled.Token));
            await Task.Delay(50);
            Require(!queued.IsCompleted && Volatile.Read(ref ran) == 0,
                "A new scheduled reader entered while Save paused reads.");
            canceled.Cancel();
            try
            {
                await queued.WaitAsync(TimeSpan.FromSeconds(5));
                throw new InvalidOperationException("Canceled scheduled read was allowed to run.");
            }
            catch (OperationCanceledException) { }
            Require(Volatile.Read(ref ran) == 0, "Canceled queued reader executed.");
            Require(owners.TryAcquire(owner, out var lease), "Read pause replaced or weakened Core owner admission.");
            lease.Dispose();
        }
        Require(await Task.Run(NestedRead).WaitAsync(TimeSpan.FromSeconds(5)) == 17,
            "Releasing the Save pause did not restore scheduled reads.");
        Console.WriteLine("PASS scheduled-read pause preserves nested reads, cancellation and Core owner admission");
    }

    private static async Task RunCreationDashboardSaveContentionCaseAsync(string contentRoot, string scenario)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            // Exactly the production Android owner admission, with synthetic
            // local identity and no credential/network dependencies invoked.
            var account = new AndroidAccountLinkService(null!, null!, null!, null!);
            var owners = new AndroidAccountOwnerContextAccessor(account);
            var credentialGate = (SemaphoreSlim)typeof(AndroidAccountLinkService)
                .GetField("_credentialCommitGate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(account)!;
            credentialGate.Wait();
            try { account.OwnerAuthority.PublishLocal(); }
            finally { credentialGate.Release(); }
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                creationPrerequisite: true, creationAttributes: true, creationSkills: true,
                creationFinalization: true, productionCreationOverview: true);
            using var release = new ManualResetEventSlim();
            Task? otherReader = null;
            try
            {
                var coordinator = runtime.Coordinator;
                await coordinator.InitializeAsync();
                await AccountStartupTask(coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                var ready = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
                await runtime.Shell.InitializeAsync(default);
                await runtime.Presenter.InitializeAsync(default);
                await runtime.Presenter.LoadAsync(ready.Id, default);
                Require(coordinator.State.DisplayOwnerContext == owners.Capture()
                    && coordinator.State.Session.OwnerContext == owners.Capture()
                    && coordinator.State.WorkspaceId == ready.Id && coordinator.State.Error is null,
                    "Android owner fixture was not loaded correctly.");
                var root = new BuildPage(coordinator);
                var scroll = (IScrollViewController)(ScrollView)root.Content!;
                scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                var shell = new Shell();
                shell.Items.Add(new ShellContent { Content = root });
                window.Page = shell;
                await ui.DrainDispatchedAsyncVoidAsync();
                IssuedPageLifecycle(root, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();
                var projectionField = typeof(BuildPage).GetField("_creationProjection", BindingFlags.NonPublic | BindingFlags.Instance)!;
                for (int wait = 0; wait < 1000 && (projectionField.GetValue(root) as CreationDashboardAuthorityProjection)?.Progress.HasLoading != false; wait++)
                    await Task.Delay(20);
                Require((projectionField.GetValue(root) as CreationDashboardAuthorityProjection)?.Progress.HasLoading == false,
                    "Dashboard setup did not finish its initial projections.");
                var original = coordinator.State;
                var owner = owners.Capture();
                var loaded = await Task.Run(() => owners.RunScheduledRead(owner,
                    () => coordinator.LoadCreationPrerequisiteInBackground(original), default));
                Require(CreationDashboardProjectionBinding.TryCreate(original, original.CreationWizard!, out var binding)
                    && binding is not null, "Current dashboard binding missing.");
                var queue = (LatestBackgroundProjectionQueue<CreationDashboardProjectionBinding, CreationPrerequisitePhoneLoad>)
                    typeof(BuildPage).GetField("_creationPrerequisiteQueue", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(root)!;
                queue.Cancel();
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                CreationPrerequisitePhoneLoad ReadWhileHoldingOwner(CancellationToken ct) => owners.RunScheduledRead(owner, () =>
                {
                    Require(owners.TryAcquire(owner, out var lease), "Background reader did not acquire the real Android owner.");
                    using (lease)
                    {
                        entered.TrySetResult();
                        Require(release.Wait(TimeSpan.FromSeconds(15)), "Held reader was not released.");
                    }
                    if (scenario is "owner-aba" or "other-page-owner-aba")
                    {
                        credentialGate.Wait();
                        try
                        {
                            account.OwnerAuthority.PublishLinked("fixture-install", "fixture-grant", "fixture-owner", DateTimeOffset.UtcNow.AddHours(1));
                            account.OwnerAuthority.PublishLocal();
                        }
                        finally { credentialGate.Release(); }
                    }
                    return loaded;
                }, ct);
                // Model an in-flight scheduled read owned by a departed child
                // page. It shares Android admission but is not a BuildPage queue.
                if (scenario.StartsWith("other-page-", StringComparison.Ordinal))
                    otherReader = Task.Run(() => ReadWhileHoldingOwner(default));
                else
                    Require(queue.TryRequest(binding!, (_, ct) => ReadWhileHoldingOwner(ct), out _),
                        "Background read was not scheduled.");
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var save = root.ToolbarItems.Single(item => item.AutomationId == "build-save-runner");
                Require(save.IsEnabled, "Main Save was unavailable before the gesture.");
                var beforeSaveFiles = CompletionFiles(runtime);
                Require(!coordinator.HasDurableSaveNotice, "Setup unexpectedly had a Save acknowledgement.");
                Task pending = ui.BeginAsyncVoid(() => save.Command.Execute(null));
                try
                {
                    await Task.Delay(250);
                    Require(!pending.IsCompleted && !save.IsEnabled && coordinator.State.Error is null,
                        "Save attempted mutation admission before the scheduled reader released its owner lease. Error=" + coordinator.State.Error);
                    var heartbeat = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    ui.Post(_ => heartbeat.SetResult(), null);
                    await heartbeat.Task.WaitAsync(TimeSpan.FromSeconds(2));
                    save.Command.Execute(null);
                    Require(!pending.IsCompleted, "Duplicate Save replaced the pending gesture.");
                    if (scenario == "refresh-during-save")
                    {
                        // Reproduce a queued native completion arriving after
                        // Save has joined its original readers. It must not
                        // restart dashboard reads or re-enable duplicate Save.
                        typeof(BuildPage).GetMethod("RequestCreationAuthorityRefresh",
                            BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(root, null);
                        await Task.Delay(250);
                        Require(projectionField.GetValue(root) is null && !save.IsEnabled,
                            "Queued refresh restarted readers while Save was awaiting owner admission.");
                    }
                    if (scenario is "page-leave" or "other-page-page-leave") IssuedPageLifecycle(root, "OnDisappearing");
                }
                finally { release.Set(); }
                await pending.WaitAsync(TimeSpan.FromSeconds(30));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(coordinator.State.Error is null, "Save failed during Android dashboard read contention: " + coordinator.State.Error);
                if (scenario is "normal" or "refresh-during-save" or "other-page-reader")
                {
                    Require(coordinator.HasDurableSaveNotice && coordinator.State.ContentRevision == coordinator.State.SavedRevision,
                        "Joined Save did not acknowledge durable storage.");
                }
                else
                {
                    Require(!coordinator.HasDurableSaveNotice, "Departed or changed-owner gesture was saved.");
                    AssertCompletionFilesUnchanged(runtime, beforeSaveFiles);
                }
                Console.WriteLine("PASS main Save joins dashboard reads with real Android owner admission: " + scenario);
            }
            finally
            {
                release.Set();
                if (otherReader is not null) await otherReader.WaitAsync(TimeSpan.FromSeconds(10));
                window.Page = null;
                Application.Current = previousApp;
            }
        });
    }
}
