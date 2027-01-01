using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Application.Session;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Session;
using Chummer.Infrastructure.Files;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Entry: --local-play-armed-native <content-root>
    // One fresh synthetic native bootstrap -> stock Complete -> saved Apply ->
    // Play journey. The shared planner and Review/Apply each retain their existing
    // eight-minute budgets. No imported runner, forged receipt, replay or child
    // process is used; elapsed stages are diagnostics, not a performance claim.
    public static Task RunLocalNativeArmedPlayAsync(string contentRoot)
        => RunLocalArmedPlayAsync(contentRoot, useReviewedApply: false);

    // Entry: --local-play-armed-reviewed <content-root>
    // A separate fresh fixture uses Core's split Review and its one-use reviewed
    // Apply capability. Keep the original cold Review/Apply journey available.
    public static Task RunLocalReviewedArmedPlayAsync(string contentRoot)
        => RunLocalArmedPlayAsync(contentRoot, useReviewedApply: true);

    // Independent of the completed-preview path. Stop a live equipped read
    // using the actual busy control, then leave another held Fire read via Back.
    public static Task RunLocalArmedCancelPreviewAsync(string contentRoot)
        => RunLocalArmedPlayAsync(contentRoot, useReviewedApply: true, cancelDuringPreview: true);

    private static async Task RunLocalArmedPlayAsync(string contentRoot, bool useReviewedApply,
        bool cancelDuringPreview = false)
    {
        VerifyArmedPlayDiagnosticCodes();
        await VerifyArmedPlayJoinedCloseAsync();
        var ui = new IssuedPageUiContext();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        void Progress(string stage) => Console.WriteLine("INFO armed-play stage=" + stage
            + " elapsed_ms=" + clock.ElapsedMilliseconds + " async_void_starts=" + ui.AsyncVoidStarts);
        LoadedDroneApplication? application = null;
        ActualAccountFixture? account = null;
        NativeRewardRuntime? runtime = null;
        Sr5LocalPlayPanel? panel = null;
        await RunArmedPlaySafelyAsync(() => RunArmedPlayJoinedAsync(ui, async () =>
        {
            application = new LoadedDroneApplication();
            ProductionApplicationResources.Apply(Application.Current!);
            VerifyArmedPlayPoolExpectations();
            account = new ActualAccountFixture();
            var recoveryOwners = new ArmedPlayRecoveryOwnerProbe(account.Owner);
            runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                durablePlay: true, beforeRunGear: true, runContacts: true, localRosterMetadata: true,
                creationCompletion: true, creationFinalization: true, productionCreationOverview: true,
                accountService: account.Account, linkedOwners: account.Owner,
                realNaturalRecovery: true, damageJournalAccessorDecorator: _ => recoveryOwners);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
            Require(runtime.Client is Chummer.Presentation.IOwnerBoundWorkspaceWeaponsDisplayClient { SupportsCurrentWeaponsDisplay: true },
                "The production-mode test requires current weapons display support.");
            Progress(useReviewedApply ? "reviewed-stock-start" : "native-stock-start");
            await RunCompletionAmmunition8547Async(contentRoot, runtime, account.Owner,
                verifyCareer: false, verifyApply: true, verifyPlay: async savedWeapon =>
            {
                Progress(useReviewedApply ? "reviewed-stock-saved" : "native-stock-saved");
                Progress("workspace-switch-start");
                await runtime.Coordinator.SwitchWorkspaceAsync(
                    runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                Progress("workspace-switch-returned");
                Require(runtime.Coordinator.State.Profile?.Created == true
                    && !runtime.Coordinator.State.IsDirty
                    && runtime.Coordinator.State.ContentRevision == runtime.Coordinator.State.SavedRevision,
                    "SETUP: armed Play requires a clean saved synthetic Career runner.");

                await VerifyArmedPlayOpeningTransitionsAsync(runtime);
                var page = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.Playtime);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                object? Field(object value, string name) => value.GetType().GetField(name, flags)!.GetValue(value);
                panel = (Sr5LocalPlayPanel)Field(page, "_durablePlay")!;
                var playBody = (VerticalStackLayout)Field(page, "_body")!;
                var openingStages = new List<Sr5LocalPlayLoadStage>();
                bool sawValidatedOpening = false;
                EventHandler<ElementEventArgs> observeOpening = (_, _) =>
                {
                    if (sawValidatedOpening || Field(panel, "_openingPlay") is not false
                        || Field(panel, "_presenter") is not Sr5LocalPlayPresenter openingPresenter
                        || openingPresenter.Screen.Frame is not { } opening) return;
                    var overview = IssuedElements(playBody).SingleOrDefault(e => e.AutomationId == "sr5-local-play-overview");
                    if (overview is null) return;
                    sawValidatedOpening = true;
                    Require(Field(panel, "_recoveryReady") is true && Field(panel, "_recoveryBlock") is null
                        && Field(panel, "_openingPlay") is false && Field(panel, "_quickWeapons") is null
                        && Field(panel, "_equipmentLifetime") is null
                        && ((Task)Field(panel, "_equipmentRead")!).IsCompleted,
                        "First interactive overview must follow recovery admission without starting equipment.");
                    var elements = IssuedElements(overview).ToArray();
                    Require(elements.OfType<Button>().Single(e => e.AutomationId == "sr5-local-play-equipment-load").IsEnabled
                        && elements.Any(e => e.AutomationId == "sr5-local-play-overview-ammo-unavailable")
                        && !elements.Any(e => e.AutomationId == "sr5-local-play-overview-no-ammo"
                            || e.AutomationId?.StartsWith("sr5-local-play-overview-ammo-", StringComparison.Ordinal) == true
                                && e.AutomationId != "sr5-local-play-overview-ammo-unavailable"),
                        "Unrequested equipment must disclose the one-click action without inventing ammunition totals.");
                    foreach (string id in new[] { "physical", "stun", "edge" })
                    {
                        var tracker = opening.Snapshot.Trackers.Single(t => t.Definition.TrackerId == id);
                        Require(elements.OfType<Label>().Single(l => l.AutomationId == "sr5-local-play-overview-" + id).Text
                            == Sr5LocalPlayPanel.TrackerText(tracker, opening.Snapshot.Play!.Condition5412?.Current),
                            "The first overview must retain validated Core wounds and Edge.");
                    }
                    Require(openingStages.LastOrDefault() == Sr5LocalPlayLoadStage.Actions,
                        "Opening progress must reach Actions before the interactive overview.");
                };
                playBody.ChildAdded += observeOpening;
                Progress("play-appearance-start");
                bool appeared;
                try
                {
                    appeared = await panel.AppearAsync(CancellationToken.None, stage =>
                    {
                        openingStages.Add(stage);
                        Progress("play-opening-" + stage);
                    }, offerEarlyEdgeReview: false);
                }
                finally { playBody.ChildAdded -= observeOpening; }
                Progress("play-appearance-returned");
                Require(appeared, "SETUP: real native Play admission failed.");
                Require(sawValidatedOpening && openingStages.FirstOrDefault() == Sr5LocalPlayLoadStage.PendingRequests
                    && openingStages.Contains(Sr5LocalPlayLoadStage.RuntimeValidation),
                    "Real first Play must display safe opening progress, recovery validation and interactive controls.");
                var presenter = (Sr5LocalPlayPresenter?)Field(panel, "_presenter")
                    ?? throw new InvalidOperationException("SETUP: real local Play presenter is missing.");
                Console.WriteLine("INFO armed-play stage=projection; " + ArmedPlayRefusal(presenter));
                Progress("play-frame-check-start");
                var frame = presenter.Screen.Frame
                    ?? throw new InvalidOperationException("SETUP: Core did not return a local Play frame. "
                        + ArmedPlayRefusal(presenter));
                var owner = account.Owner.Capture();
                Require(presenter.IsCurrent(frame) && frame.Context.Owner == owner
                    && frame.Snapshot.BaseCharacterVersion.RulesetId == "sr5"
                    && frame.Context.CleanSaved && presenter.Screen.Pending is null,
                    "SETUP: armed projection must retain current SR5 owner and saved-runner admission.");
                var play = frame.Snapshot.Play
                    ?? throw new InvalidOperationException("SETUP: Core did not return Play state.");
                Progress("play-frame-check-returned");
                Progress("play-page-capture-start");
                Require(page.Content is ScrollView scroll && ReferenceEquals(scroll.Content, playBody)
                    && IssuedElements(page).Contains(playBody),
                    "The issued page must expose the same body that received the validated Play overview.");
                Progress("play-page-capture-returned");
                Progress("play-equipment-unrequested-check-start");
                Require(Field(panel, "_quickWeapons") is null && Field(panel, "_quickWeaponsContext") is null
                    && Field(panel, "_equipmentLifetime") is null && ((Task)Field(panel, "_equipmentRead")!).IsCompleted,
                    "Completing appearance must never start an automatic equipment read.");
                var unprovedFire = frame.Actions.Where(a => a.EventType == SessionPlayEventTypes.WeaponFire)
                    .Select(a => "sr5-local-play-" + a.Id).ToHashSet();
                Require(!IssuedElements(page).OfType<Button>().Any(b => b.AutomationId is not null
                    && unprovedFire.Contains(b.AutomationId)), "Unrequested equipment must not expose compact Fire.");
                Progress("play-equipment-unrequested-check-returned");
                Progress("play-pools-check-start");
                var openingFavorites = ((Sr5QuickActionStore)Field(panel, "_quickFavorites")!).Read(frame.Context);
                Require(!openingFavorites.PrimaryPinned && !openingFavorites.PerceptionPinned,
                    "SETUP: opening pool checks require the same fresh, unpinned fixture preferences.");
                var poolControls = VerifyArmedPlayOverviewPools(page, frame, Progress);
                Progress("play-edge-controls-check-start");
                foreach (var edge in frame.Actions.Where(a => (a.EventType is SessionEventTypes.ResourceSpend
                    or SessionEventTypes.ResourceRestore) && a.Payload.TryGetValue("trackerId", out var tracker)
                        && tracker.StringValue == "edge").Take(2))
                    Require(IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "sr5-local-play-" + edge.Id).IsEnabled,
                        "Validated Edge controls must be enabled without waiting for equipment.");
                Progress("play-edge-controls-check-returned");
                Progress("play-equipment-baseline-start");
                string equipmentBefore = ArmedPlayPersistence(runtime, owner);
                var equipmentFiles = CompletionFiles(runtime);
                Progress("play-equipment-baseline-returned");
                // Exercise the first real button before the synthetic refresh deliberately
                // invalidates this exact opening. No injected producer on this path.
                await ReadArmedPlayEquipmentAsync(page, panel, ui, recoveryOwners, Progress);
                Progress("play-pools-stale-check-start");
                foreach (var (pool, detail) in poolControls)
                {
                    ((IButtonController)pool).SendClicked();
                    Require(!detail.IsVisible, "A retired skill-pool tap must not reopen its stale detail.");
                }
                Progress("play-pools-stale-check-returned");
                Require(ArmedPlayPersistence(runtime, owner) == equipmentBefore,
                    "Explicit equipment observation must preserve exact saved bytes and ledger operations.");
                AssertCompletionFilesUnchanged(runtime, equipmentFiles);
                var equipment = (CharacterWeaponsSection?)Field(panel, "_quickWeapons")
                    ?? throw new InvalidOperationException("SETUP: real equipped-weapon read failed.");
                Require(Equals(Field(panel, "_quickWeaponsContext"), frame.Context),
                    "The native equipment read lost its admitted owner/runner context.");
                var owned = equipment.Weapons.Where(w => Guid.TryParse(w.Guid, out var id) && id != Guid.Empty)
                    .GroupBy(w => Guid.Parse(w.Guid)).ToDictionary(g => g.Key, g => g.Single());
                var equipped = play.Weapons.Where(w => owned.TryGetValue(w.Identity.WeaponId, out var item)
                    && item.Equipped).ToArray();
                // Compare with the real saved-stock Core read from Apply, never
                // with a fixture clip count or an assumed magazine capacity.
                Require(owned.Count == 1 && play.Weapons.Count == 1 && equipped.Length == 1
                    && equipped[0].Identity == savedWeapon.Identity
                    && equipped[0].AmmoRemaining == savedWeapon.AmmoRemaining && savedWeapon.AmmoRemaining > 0,
                    "SETUP: equipped Play ammunition must equal the positive saved Core load. "
                        + ArmedPlayRefusal(presenter));
                var favorites = ((Sr5QuickActionStore)Field(panel, "_quickFavorites")!).Read(frame.Context);
                Require(!favorites.PrimaryPinned && !favorites.PerceptionPinned,
                    "SETUP: use fresh fixture preferences so the compact equipped action is exercised.");
                var expectedAmmo = equipped.OrderBy(w => w.Identity.WeaponId == favorites.PrimaryWeaponId ? 0 : 1)
                    .Take(3).ToArray();

                void CheckOverview()
                {
                    var overview = IssuedElements(page).Single(e => e.AutomationId == "sr5-local-play-overview");
                    var labels = IssuedElements(overview).OfType<Label>().Where(e => e.AutomationId?.StartsWith(
                        "sr5-local-play-overview-ammo-", StringComparison.Ordinal) == true).ToArray();
                    Require(labels.Length == expectedAmmo.Length && labels.All(l => l.IsVisible)
                        && labels.Select(l => l.Text).SequenceEqual(expectedAmmo.Select(w =>
                            Sr5LocalPlayDisplayText.Loaded(w.DisplayName, w.AmmoRemaining))),
                        "Compact ammunition labels must show Core totals for equipped weapons only.");
                    Require(!IssuedElements(page).Any(e => e.AutomationId is "sr5-local-play-overview-no-ammo"
                        or "sr5-local-play-note"), "Armed compact Play must retain its bounded opening view.");
                }

                CheckOverview();
                var fireActions = frame.Actions.Where(a => a.EventType == SessionPlayEventTypes.WeaponFire)
                    .ToDictionary(a => "sr5-local-play-" + a.Id);
                // Compact actions are siblings of the overview card in the
                // real panel, not children of its ammunition label layout.
                var fireButton = IssuedElements(page).OfType<Button>()
                    .Single(b => b.AutomationId is not null && fireActions.ContainsKey(b.AutomationId));
                var action = fireActions[fireButton.AutomationId!];
                var weaponId = Guid.Parse(action.Payload["weaponId"].StringValue!);
                var selected = expectedAmmo.Single(w => w.Identity.WeaponId == weaponId);
                Require(fireButton.IsEnabled && selected.AmmoRemaining > 0,
                    "The compact review action must target a loaded equipped weapon from Core.");

                string State() => JsonSerializer.Serialize(new
                {
                    Context = presenter.Screen.Frame?.Context,
                    Snapshot = presenter.Screen.Frame?.Snapshot,
                    Persistence = ArmedPlayPersistence(runtime, owner)
                });
                string before = State();
                string originalWorkspace = runtime.Coordinator.State.WorkspaceId!.Value.Value;
                string persistenceBefore = ArmedPlayPersistence(runtime, owner, originalWorkspace);
                var filesBefore = CompletionFiles(runtime);
                Progress("ammunition-admission-cancel-start");
                foreach (bool cancelInPanel in new[] { false, true })
                    await VerifyAmmunitionWorkspaceAdmissionDepartureAsync(runtime, frame.Context, recoveryOwners, ui,
                        token => presenter.PreviewAmmunitionFire5706Async(frame, action, token), cancelInPanel);
                Require(State() == before, "Canceled ammunition admission changed the armed Play frame or persistence.");
                AssertCompletionFilesUnchanged(runtime, filesBefore);
                Progress("ammunition-admission-cancel-returned");
                bool ShowsSavedInjuries() => IssuedElements(page)
                    .Any(e => e.AutomationId == "sr5-table-playtime-injuries");
                Require(ShowsSavedInjuries(), "SETUP: ordinary Play must show the saved injuries panel.");
                Progress("ammunition-review-click-start");
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                var reviewClick = ui.BeginAsyncVoid(() => ((IButtonController)fireButton).SendClicked());
                Progress("ammunition-review-click-dispatched");
                if (cancelDuringPreview)
                {
                    var budget = TimeSpan.FromSeconds(30);
                    while (!presenter.IsBusy)
                    {
                        Require(!reviewClick.IsCompleted && elapsed.Elapsed < budget,
                            "SETUP: live ammunition preview did not start within the existing callback budget.");
                        await Task.Delay(10);
                    }
                    Progress("ammunition-review-active");
                    // Let the dispatched read reach its historical validation.
                    // Never query the owner's state while that read owns the lease.
                    await Task.Delay(TimeSpan.FromSeconds(5));
                    Require(!reviewClick.IsCompleted && presenter.IsBusy && elapsed.Elapsed < budget,
                        "SETUP: review was not in flight at the cancellation point.");
                    var stop = IssuedElements(page).OfType<Button>()
                        .Single(b => b.AutomationId == "sr5-local-play-ammo-cancel-preview");
                    Require(stop.IsEnabled && !IssuedElements(page).Any(e => e.AutomationId == "sr5-local-play-ammo-confirm"),
                        "A pending preview must offer cancellation without confirmation.");
                    var lifetime = (CancellationTokenSource)ArmedPanelField(panel, "_ammunitionPreviewLifetime")!;
                    var readToken = lifetime.Token;
                    ((IButtonController)stop).SendClicked();
                    Progress("ammunition-review-stop");
                    Require(readToken.IsCancellationRequested && !stop.IsEnabled,
                        "The current action must retire on cancellation.");
                    var remaining = budget - elapsed.Elapsed;
                    await JoinIssuedPageAsync(reviewClick.WaitAsync(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero));
                    Progress("ammunition-review-joined");
                    Require(elapsed.Elapsed < budget && !presenter.IsBusy && presenter.IsCurrent(frame)
                        && ArmedPanelField(panel, "_ammunitionPreviewLifetime") is null
                        && ArmedPanelField(panel, "_panelActionFinished") is null
                        && presenter.Screen is { Pending: null, CommittedActionSnapshot: null, AmmunitionReview5706: null }
                        && State() == before && account.Requests == 0,
                        "Stopping a live preview must restore the same runner, saved bytes and ledger without dispatch.");
                    AssertCompletionFilesUnchanged(runtime, filesBefore);
                    CheckOverview();
                    Require(IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == fireButton.AutomationId).IsEnabled
                        && !IssuedElements(page).Any(e => e.AutomationId is "sr5-local-play-ammo-confirm"
                            or "sr5-local-play-ammo-cancel-preview"),
                        "Stopping a preview must return to the same usable equipped action.");
                    Console.WriteLine("PASS armed-play code=live-preview-stopped-unchanged; managed-maui-only");
                    await VerifyArmedPlayFireBackReentryAsync(runtime, page, panel, presenter, frame,
                        fireButton.AutomationId!, recoveryOwners, ui, Progress);
                    CheckOverview();
                    Require(account.Requests == 0, "Back and re-entry must not make account provider requests.");
                    panel.Disappear();
                    return;
                }
                await JoinIssuedPageAsync(reviewClick);
                Progress("ammunition-review-returned");
                Require(!ShowsSavedInjuries(), "An ammunition decision must not start a competing injuries read.");
                panel.Render();
                Require(!ShowsSavedInjuries(), "Repainting the same review must still defer saved injuries.");
                Console.WriteLine("INFO armed-play stage=review; " + ArmedPlayRefusal(presenter));
                var review = presenter.Screen.AmmunitionReview5706
                    ?? throw new InvalidOperationException("Compact fire tap did not open the existing ammunition review: "
                        + ArmedPlayRefusal(presenter));
                var requested = review.Request.Events.Single();
                Require(requested.EventType == SessionPlayEventTypes.WeaponFire
                    && Guid.Parse(requested.Payload["weaponId"].StringValue!) == weaponId
                    && review.Before.Weapons.Single(w => w.WeaponId == weaponId).LoadedRounds == selected.AmmoRemaining,
                    "Compact fire must use the existing Core review for the displayed equipped weapon.");
                Require(presenter.Screen.Pending is null && presenter.Screen.CommittedActionSnapshot is null
                    && State() == before,
                    "Opening ammunition review must not spend rounds, append operations or change saved bytes.");
                AssertCompletionFilesUnchanged(runtime, filesBefore);
                Require(IssuedElements(page).OfType<Button>()
                    .Single(b => b.AutomationId == "sr5-local-play-ammo-confirm").IsEnabled,
                    "The existing reviewed-ammunition confirmation must remain available.");
                var cancel = IssuedElements(page).OfType<Button>()
                    .Single(b => b.AutomationId == "sr5-local-play-ammo-cancel");
                Require(cancel.IsEnabled, "The existing ammunition review must remain cancellable.");
                Progress("ammunition-cancel-click-start");
                var cancelClick = ui.BeginAsyncVoid(() => ((IButtonController)cancel).SendClicked());
                Progress("ammunition-cancel-click-dispatched");
                await JoinIssuedPageAsync(cancelClick);
                Progress("ammunition-cancel-returned");
                Require(ShowsSavedInjuries(), "Cancel must restore saved injuries with the normal Play actions.");
                Require(presenter.Screen.AmmunitionReview5706 is null && presenter.Screen.Pending is null
                    && presenter.Screen.CommittedActionSnapshot is null && presenter.IsCurrent(frame)
                    && State() == before,
                    "Cancel must return to the same admitted armed state, ledger and exact saved workspace bytes.");
                AssertCompletionFilesUnchanged(runtime, filesBefore);
                CheckOverview();
                Require(IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == fireButton.AutomationId).IsEnabled
                    && !IssuedElements(page).Any(e => e.AutomationId == "sr5-local-play-ammo-confirm"),
                    "Cancel must restore the compact equipped action and close its review.");
                Console.WriteLine(useReviewedApply
                    ? "PASS armed-play code=reviewed-stock-review-cancel-unchanged; managed-maui-only"
                    : "PASS armed-play code=native-stock-review-cancel-unchanged; managed-maui-only");
                VerifyArmedPlayStowedFilter(frame, equipment);
                Require(State() == before, "The isolated stowed filter regression changed live Play state.");
                AssertCompletionFilesUnchanged(runtime, filesBefore);
                await VerifyArmedPlayEquipmentRefusalAsync(page, panel, presenter, frame, ui, recoveryOwners, Progress);
                await VerifyEquipmentRefreshDuringRecoveryAsync(page, panel, runtime.Coordinator,
                    presenter, frame, ui, recoveryOwners, Progress);
                Require(State() == before, "Refusal and refresh probes changed the saved runner or Play ledger.");
                AssertCompletionFilesUnchanged(runtime, filesBefore);
                await VerifyArmedPlayEquipmentTransitionsAsync(page, panel, runtime, account, recoveryOwners, ui, Progress);
                panel.Disappear();
                await VerifyArmedPlayEarlyCallbackJoinAsync(runtime, account, recoveryOwners, ui);
                Require(ArmedPlayPersistence(runtime, owner, originalWorkspace) == persistenceBefore,
                    "Opening cancellation and owner changes must preserve the original saved Play state.");
                AssertCompletionFilesUnchanged(runtime, filesBefore);
            }, useReviewedApply: useReviewedApply);
            Require(account.Requests == 0, "Synthetic armed Play must not make account provider requests.");
            Progress("complete");
        }, () => panel?.Disappear(), async () =>
        {
            if (runtime is not null) await runtime.DisposeAsync();
            account?.Dispose();
            application?.Dispose();
        }, Progress));
    }

    private static object? ArmedPanelField(Sr5LocalPlayPanel panel, string name)
        => typeof(Sr5LocalPlayPanel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel);

    private static async Task VerifyArmedPlayFireBackReentryAsync(NativeRewardRuntime runtime,
        Sr5TableWizardPage page, Sr5LocalPlayPanel panel, Sr5LocalPlayPresenter presenter,
        Sr5LocalPlayFrame frame, string fireId,
        ArmedPlayRecoveryOwnerProbe owners, IssuedPageUiContext ui, Action<string> progress)
    {
        // The panel has already been admitted. Replacing an active Window's Page
        // invokes OnAppearing again, racing this Fire with a second Play read.
        // Attach the real alert transport without activating a second appearance.
        var window = new Window(page);
        using var alerts = new IssuedPageAlerts(page, window, confirm: args => args.SetResult(false));
        await alerts.PreflightAsync();
        Require(ReferenceEquals(ArmedPanelField(panel, "_presenter"), presenter)
            && presenter.IsCurrent(frame) && !presenter.IsBusy
            && ArmedPanelField(panel, "_openingPlay") is false,
            "Attaching the alert transport must preserve the admitted Fire frame.");
        progress("fire-back-alert-ready");
        string before = ArmedPlayPersistence(runtime, frame.Context.Owner, frame.Context.CharacterId);
        string ammunitionBefore = JsonSerializer.Serialize(frame.Snapshot.Play?.Ammunition);
        var filesBefore = CompletionFiles(runtime);
        var fire = IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == fireId);
        // Opening and re-entry require the coordinator's concrete in-process
        // client for the single-use equipment observation. Intercept only this
        // presenter's next preview, after its real equipment read has joined.
        var session = typeof(Sr5LocalPlayPresenter).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(f => f.FieldType == typeof(ISessionClient));
        var original = (ISessionClient)session.GetValue(presenter)!;
        var delayed = DispatchProxy.Create<ISessionClient, ArmedPlayFireReadObservation>();
        var read = (ArmedPlayFireReadObservation)delayed;
        read.Inner = original;
        Require(fire.IsEnabled && read.Calls == 0,
            "SETUP: Back regression requires the current equipped Fire control without an earlier dispatch.");
        Task? click = null;
        Task<bool>? replacement = null;
        bool completed = false;
        try
        {
            session.SetValue(presenter, delayed);
            progress("fire-back-read-start");
            click = ui.BeginAsyncVoid(() => ((IButtonController)fire).SendClicked());
            await JoinIssuedPageAsync(read.Held.Task);
            progress("fire-back-equipment-read-held");
            var lifetime = (CancellationTokenSource)ArmedPanelField(panel, "_ammunitionPreviewLifetime")!;
            var token = lifetime.Token;
            var finished = (TaskCompletionSource)ArmedPanelField(panel, "_panelActionFinished")!;
            Require(token.CanBeCanceled && !token.IsCancellationRequested
                && read.Token.CanBeCanceled && !read.Token.IsCancellationRequested
                && presenter.IsBusy && !click.IsCompleted && !finished.Task.IsCompleted
                && ArmedPanelField(panel, "_working") is true
                && read.Calls == 1
                && presenter.Screen is { Pending: null, CommittedActionSnapshot: null, AmmunitionReview5706: null }
                && IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "sr5-local-play-ammo-cancel-preview").IsEnabled
                && !IssuedElements(page).Any(e => e.AutomationId == "sr5-local-play-ammo-confirm"),
                "The actual Fire preview must own a cancellable, held session read before confirmation or publication.");

            // Default Back navigation leaves through the shipping page's
            // OnDisappearing; use the same panel admission as this fixture.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Require(!(bool)typeof(Sr5TableWizardPage).GetMethod("OnBackButtonPressed", flags)!.Invoke(page, null)!,
                "A held Fire preview must leave default Back navigation available.");
            typeof(Sr5TableWizardPage).GetMethod("OnDisappearing", flags)!.Invoke(page, null);
            Require(token.IsCancellationRequested && read.Token.IsCancellationRequested
                && !click.IsCompleted && !finished.Task.IsCompleted && !read.Delivered
                && ArmedPanelField(panel, "_visible") is false
                && ArmedPanelField(panel, "_equipmentPreview") is null,
                "Back must cancel the Fire scope without claiming its held result has joined.");

            replacement = panel.AppearAsync(CancellationToken.None, offerEarlyEdgeReview: false);
            Require(!replacement.IsCompleted && ArmedPanelField(panel, "_presenter") is null
                && ArmedPanelField(panel, "_admission") is null && ArmedPanelField(panel, "_openingPlay") is true
                && ReferenceEquals(finished, ArmedPanelField(panel, "_panelActionFinished"))
                && ReferenceEquals(lifetime, ArmedPanelField(panel, "_ammunitionPreviewLifetime"))
                && !IssuedElements(page).OfType<Button>().Any(),
                "Re-entry must detach the old presenter and controls while joining the canceled Fire attempt.");
            Require(alerts.Titles.Count == 0 && read.Calls == 1
                && ArmedPlayPersistence(runtime, frame.Context.Owner, frame.Context.CharacterId) == before,
                "A held, departed Fire read must not confirm, create a journal or write runner state.");
            AssertCompletionFilesUnchanged(runtime, filesBefore);

            progress("fire-back-late-delivery");
            read.Resume.TrySetResult();
            await JoinIssuedPageAsync(click);
            Require(await replacement, "SETUP: real Play re-admission after Back failed.");
            var fresh = (Sr5LocalPlayPresenter)ArmedPanelField(panel, "_presenter")!;
            var reopened = fresh.Screen.Frame
                ?? throw new InvalidOperationException("Re-entered Play did not return a real frame.");
            Require(read.Delivered && finished.Task.IsCompletedSuccessfully && !presenter.IsBusy
                && !presenter.IsCurrent(frame) && !ReferenceEquals(fresh, presenter)
                && presenter.Screen is { Pending: null, CommittedActionSnapshot: null, AmmunitionReview5706: null }
                && fresh.IsCurrent(reopened) && reopened.Context.Owner == frame.Context.Owner
                && reopened.Context.CharacterId == frame.Context.CharacterId
                && reopened.Context.Appearance != frame.Context.Appearance
                && fresh.Screen is { Pending: null, CommittedActionSnapshot: null, AmmunitionReview5706: null }
                && ArmedPanelField(panel, "_working") is false
                && ArmedPanelField(panel, "_panelActionFinished") is null
                && ArmedPanelField(panel, "_ammunitionPreviewLifetime") is null
                && ArmedPanelField(panel, "_quickWeapons") is null
                && ArmedPanelField(panel, "_quickWeaponsContext") is null
                && JsonSerializer.Serialize(reopened.Snapshot.Play?.Ammunition) == ammunitionBefore,
                "Late Fire completion must retire busy/preview custody without publishing into either presenter or changing ammunition.");
            bool HasOldPreview() => IssuedElements(page).Any(e => e.AutomationId is "sr5-local-play-ammo-confirm"
                or "sr5-local-play-ammo-cancel-preview" or "sr5-local-play-progress"
                || e.AutomationId?.StartsWith("sr5-local-play-ammo-reviewed-", StringComparison.Ordinal) == true);
            Require(!HasOldPreview() && ArmedEquipmentButton(page).IsEnabled,
                "Re-entered Play must expose a usable fresh overview without old progress, review or confirmation.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SendRetainedPlayClick(fire)));
            Require(read.Calls == 1 && ReferenceEquals(fresh.Screen.Frame, reopened) && !HasOldPreview(),
                "A delivered old Fire callback must not read again or publish into the re-entered panel.");
            await ReadArmedPlayEquipmentAsync(page, panel, ui, owners, progress);
            Require(IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == fireId).IsEnabled
                && !HasOldPreview() && alerts.Titles.Count == 0
                && read.Calls == 1
                && ArmedPlayPersistence(runtime, frame.Context.Owner, frame.Context.CharacterId) == before,
                "Back, late delivery and re-entry must restore equipped Fire without confirmation, journal creation or writes.");
            AssertCompletionFilesUnchanged(runtime, filesBefore);
            completed = true;
            Console.WriteLine("PASS armed-play code=fire-preview-back-reentry-late-unchanged; managed-maui-only");
        }
        finally
        {
            if (!completed) panel.Disappear();
            read.Resume.TrySetResult();
            try { if (click is not null) await JoinIssuedPageAsync(click); }
            finally
            {
                try { if (replacement is not null) await replacement; }
                finally
                {
                    try { await ui.DrainDispatchedAsyncVoidAsync(); }
                    finally { session.SetValue(presenter, original); }
                }
            }
        }
    }

    private static Button ArmedEquipmentButton(Element root)
        => IssuedElements(root).OfType<Button>().Single(b => b.AutomationId == "sr5-local-play-equipment-load");

    private static void SendRetainedPlayClick(Button button)
    {
        // Deliver the callback even if its old view disabled the control.
        button.IsEnabled = true;
        ((IButtonController)button).SendClicked();
    }

    private const string ArmedPlayPoolPrefix = "sr5-local-play-overview-pool-";
    private static string ArmedPlayPoolsUnavailableText => PhoneStrings.Get(
        "PlayPanel.Current skill pools are unavailable.", Sr5CareerFlowStrings.Text("Current skill pools are unavailable."));

    private static bool ArmedPlayPoolPresentationMatches(Element overview, IReadOnlyList<string> expected)
    {
        var elements = IssuedElements(overview).ToArray();
        var pools = elements.OfType<Button>().Where(b => b.AutomationId?.StartsWith(
            ArmedPlayPoolPrefix, StringComparison.Ordinal) == true).ToArray();
        var details = elements.OfType<Label>().Where(l => l.AutomationId?.StartsWith(
            ArmedPlayPoolPrefix, StringComparison.Ordinal) == true).ToArray();
        var unavailable = elements.OfType<Label>().Where(l => l.Text == ArmedPlayPoolsUnavailableText).ToArray();
        var ids = Enumerable.Range(0, expected.Count).Select(i => ArmedPlayPoolPrefix + i).ToArray();
        return expected.Count <= 4 && pools.Length == expected.Count && details.Length == expected.Count
            && pools.Select(p => p.AutomationId).SequenceEqual(ids)
            && pools.Select(p => p.Text).SequenceEqual(expected)
            && pools.All(p => p.IsVisible && p.IsEnabled && p.MinimumHeightRequest >= 48)
            && details.Select(d => d.AutomationId).SequenceEqual(ids.Select(id => id + "-detail"))
            && details.All(d => !d.IsVisible && !string.IsNullOrWhiteSpace(d.Text))
            && (expected.Count == 0 ? unavailable.Length == 1 && unavailable[0].IsVisible : unavailable.Length == 0);
    }

    private static (Button Pool, Label Detail)[] VerifyArmedPlayOverviewPools(Element root,
        Sr5LocalPlayFrame frame, Action<string> Progress)
    {
        // The stock completion fixture seeds a native language, not the explicit
        // Perception allocation used by hot reentry. A saved equipped gun alone
        // does not guarantee a usable skill pool. Fresh preferences are checked
        // by the caller, so no pinned Perception pool is excluded here.
        var derived = frame.Snapshot.Play!.Derived;
        var expected = derived.Skills.Where(s => derived.UnavailableReason is null
                && s.UnavailableReason is null && s.DicePool is not null)
            .Take(4).Select(s => Sr5LocalPlayDisplayText.SkillPool(s, null)).ToArray();
        Progress(expected.Length == 0 ? "play-pools-unavailable-expected" : "play-pools-available-expected");
        var overview = IssuedElements(root).Single(e => e.AutomationId == "sr5-local-play-overview");
        Require(ArmedPlayPoolPresentationMatches(overview, expected),
            "The overview must expose every bounded usable Core pool, or explicitly disclose that none is available.");
        var controls = IssuedElements(overview).OfType<Button>().Where(b => b.AutomationId?.StartsWith(
            ArmedPlayPoolPrefix, StringComparison.Ordinal) == true).Select(pool => (Pool: pool,
                Detail: IssuedElements(overview).OfType<Label>().Single(l => l.AutomationId == pool.AutomationId + "-detail")))
            .ToArray();
        foreach (var (pool, detail) in controls)
        {
            ((IButtonController)pool).SendClicked();
            Require(detail.IsVisible && pool.IsEnabled, "Validated skill details must work before equipment is requested.");
            ((IButtonController)pool).SendClicked();
            Require(!detail.IsVisible, "Validated skill details must remain interactive before equipment.");
        }
        Progress(expected.Length == 0 ? "play-pools-unavailable-verified" : "play-pools-interactive-verified");
        return controls;
    }

    // Detached presentation-oracle regressions: these controls never enter the
    // real page or change a Core projection, preference, runner or saved receipt.
    private static void VerifyArmedPlayPoolExpectations()
    {
        var overview = new VerticalStackLayout();
        Require(!ArmedPlayPoolPresentationMatches(overview, []),
            "An empty overview must not pass as an explicit unavailable skill state.");
        var unavailable = new Label { Text = ArmedPlayPoolsUnavailableText, IsVisible = true };
        overview.Add(unavailable);
        Require(ArmedPlayPoolPresentationMatches(overview, [])
            && !ArmedPlayPoolPresentationMatches(overview, ["Synthetic pool"]),
            "Unavailable UI is valid only when Core supplies no usable unpinned pools.");
        unavailable.IsVisible = false;
        Require(!ArmedPlayPoolPresentationMatches(overview, []),
            "A hidden unavailable disclosure must not satisfy the overview.");
        unavailable.IsVisible = true;
        overview.Add(new Label { Text = ArmedPlayPoolsUnavailableText });
        Require(!ArmedPlayPoolPresentationMatches(overview, []),
            "Duplicate unavailable disclosures must not conceal an incorrect overview capture.");
        overview.Clear();
        var pool = new Button { AutomationId = ArmedPlayPoolPrefix + "0", Text = "Synthetic pool",
            MinimumHeightRequest = 48, IsEnabled = true, IsVisible = true };
        overview.Add(pool);
        Require(!ArmedPlayPoolPresentationMatches(overview, ["Synthetic pool"]),
            "An available pool must retain its inline source detail.");
        var detail = new Label { AutomationId = pool.AutomationId + "-detail", Text = "Synthetic source", IsVisible = false };
        overview.Add(detail);
        Require(ArmedPlayPoolPresentationMatches(overview, ["Synthetic pool"])
            && !ArmedPlayPoolPresentationMatches(overview, [])
            && !ArmedPlayPoolPresentationMatches(overview, ["Different Core pool"])
            && !ArmedPlayPoolPresentationMatches(overview, ["Synthetic pool", "Missing Core pool"]),
            "Available controls must match Core totals and count without accepting missing or invented pools.");
        pool.IsEnabled = false;
        Require(!ArmedPlayPoolPresentationMatches(overview, ["Synthetic pool"]),
            "An available pool must remain enabled for source review.");
        pool.IsEnabled = true;
        detail.IsVisible = true;
        Require(!ArmedPlayPoolPresentationMatches(overview, ["Synthetic pool"]),
            "Pool details must start collapsed before the actual interaction checks.");
        detail.IsVisible = false;
        overview.Add(unavailable);
        Require(!ArmedPlayPoolPresentationMatches(overview, ["Synthetic pool"]),
            "Usable pools must not coexist with a false unavailable disclosure.");
    }

    private static async Task JoinArmedEquipmentAsync(Task task, System.Diagnostics.Stopwatch clock)
    {
        // All gates and the final callback share the existing 30-second action
        // budget. Observing another stage must not reset that latency allowance.
        var remaining = TimeSpan.FromSeconds(30) - clock.Elapsed;
        try { await task.WaitAsync(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero); }
        catch (TimeoutException error)
        { throw new IssuedPageUnjoinedException("Explicit equipment callback did not join; stop this run.", error); }
    }

    private static async Task VerifyEquipmentRefreshDuringRecoveryAsync(Element root, Sr5LocalPlayPanel panel,
        RunnerSessionCoordinator coordinator, Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame,
        IssuedPageUiContext ui, ArmedPlayRecoveryOwnerProbe owners, Action<string> progress)
    {
        // Keep the actual owner, revision, frame and renderer. Retire only the
        // workspace observation after a successful read while recovery is paused.
        Require(panel.ReadEquipmentForTest is null, "SETUP: equipment probe already installed.");
        var recovery = new ArmedPlayRecoveryReadGate();
        int reads = 0;
        Func<bool>? stillCurrent = null;
        CancellationToken readToken = default;
        panel.ReadEquipmentForTest = (context, current, token) =>
        {
            reads++;
            stillCurrent = current;
            readToken = token;
            owners.PauseNextRead(recovery);
            return Task.FromResult<CharacterWeaponsSection?>(new CharacterWeaponsSection(0, []));
        };
        try
        {
            progress("equipment-refresh-start");
            var button = ArmedEquipmentButton(root);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var click = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            await JoinArmedEquipmentAsync(recovery.Entered.Task, clock);
            Require(reads == 1 && stillCurrent?.Invoke() == true && !click.IsCompleted
                && ArmedPanelField(panel, "_quickWeapons") is null,
                "SETUP: successful equipment must be pending in recovery.");
            var render = ArmedPanelField(panel, "_renderGeneration");
            // Isolate the invalidation performed by OnPresenterStateChanged
            // without re-rendering the page or switching to a new character.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(RunnerSessionCoordinator).GetMethod("InvalidateWorkspaceObservation", flags)!
                .Invoke(coordinator, null);
            Require(!readToken.IsCancellationRequested && ReferenceEquals(presenter.Screen.Frame, frame)
                && presenter.IsCurrent(frame) && coordinator.CaptureLocalPlayContext(frame.Context.Appearance) == frame.Context
                && Equals(render, ArmedPanelField(panel, "_renderGeneration")) && stillCurrent?.Invoke() == false,
                "The equipment result must retire on refresh even when the visible frame is unchanged.");
            recovery.Resume.TrySetResult();
            await JoinArmedEquipmentAsync(click, clock);
            Require(reads == 1 && ArmedPanelField(panel, "_equipmentLifetime") is null
                && ArmedPanelField(panel, "_quickWeapons") is null && ArmedPanelField(panel, "_quickWeaponsContext") is null
                && ArmedEquipmentButton(root).IsEnabled,
                "Recovery must discard stale equipment and allow a fresh explicit read.");
            progress("equipment-refresh-discarded");

            var empty = new CharacterWeaponsSection(0, []);
            panel.ReadEquipmentForTest = (_, _, _) =>
            {
                reads++;
                return Task.FromResult<CharacterWeaponsSection?>(empty);
            };
            progress("equipment-repaint-start");
            var reload = ArmedEquipmentButton(root);
            clock.Restart();
            await JoinArmedEquipmentAsync(ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked()), clock);
            Require(reads == 2 && ReferenceEquals(ArmedPanelField(panel, "_quickWeapons"), empty)
                && IssuedElements(root).Any(e => e.AutomationId == "sr5-local-play-overview-no-ammo"),
                "SETUP: successful empty equipment must be displayed before the refresh.");
            panel.Render();
            Require(ReferenceEquals(ArmedPanelField(panel, "_quickWeapons"), empty),
                "A repaint without a refresh must retain the successful read.");
            typeof(RunnerSessionCoordinator).GetMethod("InvalidateWorkspaceObservation", flags)!
                .Invoke(coordinator, null);
            panel.Render();
            Require(ReferenceEquals(presenter.Screen.Frame, frame) && presenter.IsCurrent(frame)
                && reads == 2 && ArmedPanelField(panel, "_quickWeapons") is null
                && ArmedPanelField(panel, "_quickWeaponsContext") is null
                && !IssuedElements(root).Any(e => e.AutomationId == "sr5-local-play-overview-no-ammo")
                && IssuedElements(root).Any(e => e.AutomationId == "sr5-local-play-overview-ammo-unavailable")
                && ArmedEquipmentButton(root).IsEnabled,
                "The refreshed frame must retire even a successful read and leave a new explicit load available.");
            progress("equipment-repaint-discarded");
        }
        finally
        {
            panel.ReadEquipmentForTest = null;
            owners.ClearPause(recovery);
            recovery.Resume.TrySetResult();
        }
    }

    private static async Task ReadArmedPlayEquipmentAsync(Element root, Sr5LocalPlayPanel panel,
        IssuedPageUiContext ui, ArmedPlayRecoveryOwnerProbe owners, Action<string> progress)
    {
        Require(panel.ReadEquipmentForTest is null && ArmedPanelField(panel, "_openingEquipment") is not null,
            "The live Play frame must own an unused opening observation before the first equipment tap.");
        var recovery = new ArmedPlayRecoveryReadGate();
        var button = ArmedEquipmentButton(root);
        int reads = owners.Reads;
        // Only the damage journal is decorated. Let the real controller take the
        // opening observation and complete the weapons request before this gate.
        owners.PauseNextRead(recovery);
        try
        {
            progress("equipment-click-start");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var click = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            var read = (Task)ArmedPanelField(panel, "_equipmentRead")!;
            Require(!click.IsCompleted && !read.IsCompleted && !recovery.Entered.Task.IsCompleted
                && ArmedPanelField(panel, "_working") is true
                && IssuedElements(root).OfType<Label>().Single(l => l.AutomationId == "sr5-local-play-progress")
                    .Text.Contains("equipped weapons", StringComparison.OrdinalIgnoreCase),
                "Only an explicit equipment tap may start its joined read and visible progress.");
            var starts = ui.AsyncVoidStarts;
            ui.AttachAsyncVoid(click, () => SendRetainedPlayClick(button));
            Require(ui.AsyncVoidStarts == starts + 1
                && ReferenceEquals(read, ArmedPanelField(panel, "_equipmentRead")),
                "Retained duplicate taps must coalesce into the actual equipment task.");
            progress("equipment-read-entered");
            await JoinArmedEquipmentAsync(recovery.Entered.Task, clock);
            progress("equipment-recovery-entered");
            Require(owners.Reads == reads + 1 && ArmedPanelField(panel, "_openingEquipment") is null
                && panel.ReadEquipmentForTest is null,
                "The first explicit tap must consume the opening exactly once before recovery.");
            Require(!click.IsCompleted && !read.IsCompleted && ArmedPanelField(panel, "_quickWeapons") is null
                && ArmedPanelField(panel, "_quickWeaponsContext") is null,
                "Even successful equipment must remain unpublished until post-read recovery joins.");
            progress("equipment-recovery-release");
            recovery.Resume.TrySetResult();
            await JoinArmedEquipmentAsync(click, clock);
            Require(read.IsCompleted && ArmedPanelField(panel, "_equipmentLifetime") is null
                && ArmedPanelField(panel, "_panelActionFinished") is null
                && ((Task)ArmedPanelField(panel, "_equipmentRead")!).IsCompleted
                && ArmedPanelField(panel, "_quickWeapons") is CharacterWeaponsSection { Weapons.Count: > 0 },
                "The explicit handler must join the real equipment producer and recovery before publishing equipped weapons.");
            progress("equipment-callback-joined");
            progress("equipment-click-returned");
        }
        finally
        {
            owners.ClearPause(recovery);
            recovery.Resume.TrySetResult();
        }
    }

    private static async Task VerifyArmedPlayEquipmentRefusalAsync(Element root, Sr5LocalPlayPanel panel,
        Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame, IssuedPageUiContext ui,
        ArmedPlayRecoveryOwnerProbe owners, Action<string> Progress)
    {
        Require(panel.ReadEquipmentForTest is null, "SETUP: equipment probe already installed.");
        var probe = new ArmedPlayEquipmentReadProbe();
        panel.ReadEquipmentForTest = probe.ReadAsync;
        try
        {
            var fenceClock = System.Diagnostics.Stopwatch.StartNew();
            Progress("equipment-stale-controls-start");
            var retired = ArmedEquipmentButton(root);
            panel.Render();
            int reads = owners.Reads;
            var starts = ui.AsyncVoidStarts;
            await JoinArmedEquipmentAsync(ui.BeginAsyncVoid(() => SendRetainedPlayClick(retired)), fenceClock);
            // A different frame object with the same context must not borrow this view.
            var makeButton = typeof(Sr5LocalPlayPanel).GetMethod("EquipmentOverviewButton",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var wrongFrame = (Button)makeButton.Invoke(panel, [presenter, frame with { }])!;
            await JoinArmedEquipmentAsync(ui.BeginAsyncVoid(() => SendRetainedPlayClick(wrongFrame)), fenceClock);
            Require(ui.AsyncVoidStarts == starts + 2 && probe.Reads == 0
                && owners.Reads == reads && ArmedPanelField(panel, "_equipmentLifetime") is null,
                "Retired renders and equal-context replacement frames must refuse equipment without starting a read.");
            Progress("equipment-stale-controls-returned");
            Progress("equipment-competing-controls-start");
            foreach (string fieldName in new[] { "_armorResistanceLifetime", "_quickRollRead" })
            {
                using var unrelated = new CancellationTokenSource();
                var field = typeof(Sr5LocalPlayPanel).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!;
                Require(field.GetValue(panel) is null, "SETUP: unrelated observation is already active.");
                field.SetValue(panel, unrelated);
                try
                {
                    var button = ArmedEquipmentButton(root);
                    starts = ui.AsyncVoidStarts;
                    await JoinArmedEquipmentAsync(ui.BeginAsyncVoid(() => SendRetainedPlayClick(button)), fenceClock);
                    Require(ui.AsyncVoidStarts == starts + 1 && probe.Reads == 0
                        && !unrelated.IsCancellationRequested && owners.Reads == reads
                        && ArmedPanelField(panel, "_equipmentLifetime") is null,
                        "Equipment must refuse a competing observation without canceling it.");
                }
                finally { field.SetValue(panel, null); }
            }
            Progress("equipment-competing-controls-returned");

            foreach (bool retireDuringRead in new[] { true, false })
            {
                string stage = retireDuringRead ? "equipment-retired-failure" : "equipment-current-failure";
                Progress(stage + "-start");
                // Refuse at the equipment invocation, before any real equipment prework.
                probe = new ArmedPlayEquipmentReadProbe();
                panel.ReadEquipmentForTest = probe.ReadAsync;
                var button = ArmedEquipmentButton(root);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var click = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                await JoinArmedEquipmentAsync(probe.Entered.Task, clock);
                Progress(stage + "-entered");
                var read = (Task)ArmedPanelField(panel, "_equipmentRead")!;
                var finished = (TaskCompletionSource)ArmedPanelField(panel, "_panelActionFinished")!;
                Require(probe.Reads == 1 && probe.Context == frame.Context && probe.IsCurrent!()
                    && probe.Token.CanBeCanceled && !probe.Token.IsCancellationRequested
                    && !probe.Producer.IsCompleted && !read.IsCompleted && !click.IsCompleted
                    && owners.Reads == reads, "The synthetic refusal must pause before real equipment or recovery work.");
                starts = ui.AsyncVoidStarts;
                ui.AttachAsyncVoid(click, () => SendRetainedPlayClick(button));
                Require(ui.AsyncVoidStarts == starts + 1 && probe.Reads == 1
                    && ReferenceEquals(read, ArmedPanelField(panel, "_equipmentRead")),
                    "Retained duplicate taps must coalesce into the actual equipment task.");
                if (retireDuringRead)
                {
                    panel.Render();
                    Require(!probe.IsCurrent!(), "A newer render must retire the equipment callback's view.");
                }
                var generation = ArmedPanelField(panel, "_renderGeneration");
                Progress(stage + "-release");
                probe.Resume.TrySetResult();
                await JoinArmedEquipmentAsync(click, clock);
                Progress(stage + "-joined");
                Require(probe.Producer.IsFaulted && read.IsCompletedSuccessfully && finished.Task.IsCompletedSuccessfully
                    && ArmedPanelField(panel, "_panelActionFinished") is null
                    && ArmedPanelField(panel, "_equipmentLifetime") is null
                    && ((Task)ArmedPanelField(panel, "_equipmentRead")!).IsCompleted,
                    "The refusal must join its actual producer and retire the callback and read lifetimes.");
                Require(ArmedPanelField(panel, "_quickWeapons") is null,
                    "A failed equipment observation must never publish weapon or ammunition authority.");
                if (retireDuringRead)
                {
                    Require(!Equals(generation, ArmedPanelField(panel, "_renderGeneration"))
                        && ArmedPanelField(panel, "_quickWeaponsContext") is null
                        && owners.Reads == reads && probe.Reads == 1
                        && !IssuedElements(root).Any(e => e.AutomationId == "sr5-local-play-progress")
                        && ArmedEquipmentButton(root).IsEnabled,
                        "A busy repaint must discard late equipment and restore Load without another read or a manual refresh.");
                }
                else
                {
                    Require(owners.Reads > reads && Equals(ArmedPanelField(panel, "_quickWeaponsContext"), frame.Context)
                        && ArmedEquipmentButton(root).IsEnabled
                        && IssuedElements(root).OfType<Label>().Single(l =>
                            l.AutomationId == "sr5-local-play-overview-ammo-unavailable").Text
                                .Contains("try again", StringComparison.OrdinalIgnoreCase)
                        && !IssuedElements(root).Any(e => e.AutomationId == "sr5-local-play-overview-no-ammo"),
                        "Unavailable equipment must disclose failure and an explicit next action, never an empty inventory.");
                }
                Progress(stage + "-returned");
            }
        }
        finally
        {
            panel.ReadEquipmentForTest = null;
            probe.Resume.TrySetResult();
            // The enclosing joined-close harness still drains the original UI callback on failure.
        }
    }

    private static async Task VerifyArmedPlayEquipmentTransitionsAsync(Element root, Sr5LocalPlayPanel panel,
        NativeRewardRuntime runtime, ActualAccountFixture account, ArmedPlayRecoveryOwnerProbe owners,
        IssuedPageUiContext ui, Action<string> progress)
    {
        foreach (bool duringRecovery in new[] { false, true })
        {
            Require(panel.ReadEquipmentForTest is null, "SETUP: equipment probe already installed.");
            if (duringRecovery)
            {
                // A fresh real admission is setup, outside the synthetic action's 30-second budget.
                progress("equipment-recovery-reappearance-start");
                Require(await panel.AppearAsync(CancellationToken.None, offerEarlyEdgeReview: false),
                    "SETUP: post-read departure requires real Play re-admission.");
                progress("equipment-recovery-reappearance-returned");
            }
            var coordinator = runtime.Coordinator;
            var prior = coordinator.State;
            Require(prior.WorkspaceId == runtime.Id && prior.DisplayOwnerContext == account.Owner.Capture(),
                "SETUP: equipment transition requires the current saved Play selection.");
            string stage = duringRecovery ? "equipment-recovery-departure" : "equipment-producer-departure";
            var probe = new ArmedPlayEquipmentReadProbe();
            var recovery = new ArmedPlayRecoveryReadGate();
            using var replacementLifetime = new CancellationTokenSource();
            Task<bool>? replacement = null;
            panel.ReadEquipmentForTest = probe.ReadAsync;
            try
            {
                progress(stage + "-start");
                var button = ArmedEquipmentButton(root);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                int beforeRead = owners.Reads;
                var click = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                await JoinArmedEquipmentAsync(probe.Entered.Task, clock);
                progress(stage + "-producer-entered");
                var read = (Task)ArmedPanelField(panel, "_equipmentRead")!;
                var lifetime = (CancellationTokenSource)ArmedPanelField(panel, "_equipmentLifetime")!;
                var finished = (TaskCompletionSource)ArmedPanelField(panel, "_panelActionFinished")!;
                Require(probe.Reads == 1 && owners.Reads == beforeRead && !probe.Producer.IsCompleted
                    && probe.Token == lifetime.Token && probe.Token.CanBeCanceled && probe.IsCurrent!(),
                    "The cancellation probe must own the actual equipment invocation before any real equipment prework.");
                var owner = account.Owner.Capture();
                if (duringRecovery)
                {
                    owners.PauseNextRead(recovery);
                    progress(stage + "-producer-release");
                    probe.Resume.TrySetResult();
                    await JoinArmedEquipmentAsync(recovery.Entered.Task, clock);
                    progress(stage + "-recovery-entered");
                    Require(probe.Producer.IsFaulted && recovery.Owner == owner && owners.Reads == beforeRead + 1
                        && !read.IsCompleted && !click.IsCompleted && !finished.Task.IsCompleted
                        && ArmedPanelField(panel, "_quickWeapons") is null
                        && ArmedPanelField(panel, "_quickWeaponsContext") is null,
                        "A refused observation must join real post-read recovery before publishing even unavailability.");
                }
                Require(account.Owner.TryAcquire(owner, out var ownerChangeLease),
                    "SETUP: equipment owner change requires the credential commit gate.");
                using (ownerChangeLease)
                {
                    account.Account.OwnerAuthority.Invalidate();
                    account.Account.OwnerAuthority.PublishLocal();
                }
                Require(account.Owner.Capture() != owner, "SETUP: equipment owner generation did not change.");
                panel.Disappear();
                Require(lifetime.IsCancellationRequested && probe.Token.IsCancellationRequested
                    && !probe.IsCurrent!() && !read.IsCompleted && !click.IsCompleted && !finished.Task.IsCompleted
                    && (duringRecovery || !probe.Producer.IsCompleted),
                    "Departure must cancel equipment without claiming the actual producer has joined.");
                int reads = owners.Reads;
                var starts = ui.AsyncVoidStarts;
                ui.AttachAsyncVoid(click, () => SendRetainedPlayClick(button));
                Require(ui.AsyncVoidStarts == starts + 1 && probe.Reads == 1 && owners.Reads == reads
                    && ReferenceEquals(read, ArmedPanelField(panel, "_equipmentRead")),
                    "A delivered hidden-view callback must refuse another equipment invocation.");
                var stages = new List<Sr5LocalPlayLoadStage>();
                replacement = panel.AppearAsync(replacementLifetime.Token, stages.Add, offerEarlyEdgeReview: false);
                Require(!replacement.IsCompleted && ArmedPanelField(panel, "_presenter") is null
                    && ReferenceEquals(read, ArmedPanelField(panel, "_equipmentRead")),
                    "Owner changes and reappearance must wait for the canceled equipment producer before admission.");
                replacementLifetime.Cancel();
                var generation = ArmedPanelField(panel, "_renderGeneration");
                progress(stage + (duringRecovery ? "-recovery-release" : "-producer-release"));
                probe.Resume.TrySetResult();
                recovery.Resume.TrySetResult();
                await JoinArmedEquipmentAsync(click, clock);
                bool canceled = false;
                try { await JoinArmedEquipmentAsync(replacement, clock); }
                catch (OperationCanceledException) { canceled = true; }
                Require(canceled && read.IsCompleted && owners.Reads == reads
                    && probe.Producer.IsFaulted && finished.Task.IsCompletedSuccessfully
                    && ArmedPanelField(panel, "_panelActionFinished") is null
                    && ((Task)ArmedPanelField(panel, "_equipmentRead")!).IsCompleted
                    && ArmedPanelField(panel, "_equipmentLifetime") is null
                    && Equals(generation, ArmedPanelField(panel, "_renderGeneration"))
                    && ArmedPanelField(panel, "_quickWeapons") is null && ArmedPanelField(panel, "_quickWeaponsContext") is null
                    && stages.SequenceEqual(new[] { Sr5LocalPlayLoadStage.PendingRequests })
                    && !IssuedElements(root).OfType<Button>().Any(),
                    "Canceled equipment must join without publishing old-owner values, starting reentry reads or restoring controls.");
                progress(stage + "-joined");
            }
            finally
            {
                panel.Disappear();
                replacementLifetime.Cancel();
                panel.ReadEquipmentForTest = null;
                owners.ClearPause(recovery);
                probe.Resume.TrySetResult();
                recovery.Resume.TrySetResult();
                if (replacement is not null)
                {
                    try { await replacement; } catch (OperationCanceledException) { }
                }
            }

            // The producer and post-read cases each retire the admitted owner.
            // Reopen the same saved runner before the next independent probe.
            var fresh = account.Owner.Capture();
            Require(prior.DisplayOwnerContext != fresh && coordinator.State.WorkspaceId is null
                && coordinator.CaptureLocalPlayContext(0) is null,
                "A new local generation must not inherit the retired Play selection.");
            progress(stage + "-owner-initialize");
            Require(await InitializeFreshWorkspaceOwnerAsync(coordinator),
                "SETUP: fresh local workspace owner initialization failed.");
            progress(stage + "-owner-reopen");
            await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var reopened = coordinator.CaptureLocalPlayContext(0);
            Require(reopened is { CleanSaved: true } && reopened.Owner == fresh
                && reopened.CharacterId == runtime.Id.Value && reopened.Revision == prior.ContentRevision,
                "SETUP: the original saved revision must reopen under the new local generation.");
            progress(stage + "-owner-ready");
        }
        Console.WriteLine("PASS armed-play code=explicit-equipment-owner-cancel-reappearance-join; managed-maui-only");
        Console.WriteLine("PASS armed-play code=equipment-post-read-recovery-back-join; managed-maui-only");
    }

    private static async Task RunArmedPlayJoinedAsync(IssuedPageUiContext ui, Func<Task> run,
        Action cancel, Func<Task> release, Action<string> progress, TimeSpan? cleanupBudget = null)
    {
        Exception? failure = null;
        bool joined = false;
        try
        {
            await ui.RunAsync(async () =>
            {
                try { await run(); }
                catch (Exception error) { failure = error; progress("action-failed"); }

                // This is cleanup only. A failed 30s JoinIssuedPageAsync stays
                // failed even if departure lets the original click finish here.
                // Do not cancel the drain itself: a wait timeout is not a join.
                Task<Exception?> close = CloseAsync();
                try
                {
                    Exception? closeFailure = await close.WaitAsync(cleanupBudget ?? TimeSpan.FromSeconds(5));
                    joined = true;
                    failure ??= closeFailure;
                    progress(closeFailure is null ? "cleanup-joined" : "cleanup-joined-with-failure");
                }
                catch (Exception error) { failure ??= error; progress("cleanup-unjoined"); }

                // Keep the fixture and its stores alive if work still owns them.
                if (joined)
                {
                    joined = false;
                    // Bound reporting, including fixture teardown itself. The
                    // producer keeps the live pump and observes late failures;
                    // timing out this wait never cancels or repeats release.
                    var releasing = ReleaseAsync();
                    try
                    {
                        var released = await releasing
                            .WaitAsync(cleanupBudget ?? TimeSpan.FromSeconds(5));
                        joined = released.Joined;
                        failure ??= released.Failure;
                    }
                    catch (Exception error) { failure ??= error; progress("fixture-release-unjoined"); }
                }
            });
        }
        catch (Exception error) { failure ??= error; }
        if (joined)
        {
            try { ui.Dispose(); }
            catch (Exception error) { failure ??= error; }
        }
        else progress("ui-pump-retained");
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();

        async Task<(bool Joined, Exception? Failure)> ReleaseAsync()
        {
            try { await release(); }
            catch (Exception error)
            {
                progress("fixture-release-failed");
                return (false, error); // A failed teardown does not prove quiescence either.
            }
            Exception? releaseFailure = await CloseAsync(depart: false);
            progress(releaseFailure is null ? "fixture-release-joined" : "fixture-release-joined-with-failure");
            return (true, releaseFailure);
        }

        async Task<Exception?> CloseAsync(bool depart = true)
        {
            try
            {
                // These shared drains join their actual producers before
                // reporting health failures. Attempt every phase after a fault.
                await JoinColdPageLifetimePhasesAsync(
                    () =>
                    {
                        if (depart)
                        {
                            progress("cleanup-cancel-start");
                            cancel();
                            progress("cleanup-cancel-returned");
                        }
                        return Task.CompletedTask;
                    }, ui.DrainDispatchedAsyncVoidAsync, ui.DrainTimersAsync, ui.DrainDispatchedAsyncVoidAsync);
                return null;
            }
            // Observe even a late failure after the bounded wait expires;
            // neither cancellation nor a completed callback Task proves idle.
            catch (Exception error) { return error; }
        }
    }

    public static async Task RunAmmunitionPreviewDepartureAsync()
    {
        await VerifyArmedPlayPreviewDepartureAsync();
        await VerifyAmmunitionPreviewDrainAsync(cancelInPanel: false);
        await VerifyAmmunitionPreviewDrainAsync(cancelInPanel: true);
        Console.WriteLine("PASS ammunition preview progress, pre-admission damage-drain and preview-lifetime cancellation, joined cleanup");
        Console.WriteLine("PASS ammunition preview visible cancellation, stale controls and busy repaint");
    }

    private static async Task VerifyAmmunitionPreviewDrainAsync(bool cancelInPanel)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var application = new LoadedDroneApplication();
            ProductionApplicationResources.Apply(Application.Current!);
            var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            int drains = 0, requests = 0, confirmations = 0;
            var body = new VerticalStackLayout();
            var panel = new Sr5LocalPlayPanel(null!, body, (_, _) =>
            {
                confirmations++;
                return Task.FromResult(false);
            }, waitForSavedDamageRead: token =>
            {
                drains++;
                entered.TrySetResult(token);
                return held.Task;
            });
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var type = typeof(Sr5LocalPlayPanel);
            var context = new Sr5LocalPlayContext(
                new OwnerContextStamp(new OwnerScope("ammo-preview"), "local-test", 1), "test", 1, "runtime", 1, 0, true);
            type.GetField("_admission", flags)!.SetValue(panel, context);
            type.GetField("_visible", flags)!.SetValue(panel, true);
            type.GetField("_recoveryReady", flags)!.SetValue(panel, true);
            Func<CancellationToken, Task> preview = _ => { requests++; return Task.CompletedTask; };
            type.GetMethod("AmmunitionPreviewButton", flags)!.Invoke(panel,
                ["Review ammunition transfer", "sr5-local-play-ammo-review", preview]);
            var button = body.Children.OfType<Button>().Single();
            void Click() => ((IButtonController)button).SendClicked();
            Task? pending = null;
            try
            {
                pending = ui.BeginAsyncVoid(Click);
                await JoinIssuedPageAsync(entered.Task);
                var token = await entered.Task;
                Require(token.CanBeCanceled && !token.IsCancellationRequested && !pending.IsCompleted,
                    "The read must be cancellable before acquiring the runner.");
                Require(!button.IsEnabled && body.Children.OfType<ActivityIndicator>().Any(x => x.IsRunning)
                    && body.Children.OfType<Label>().Single(x => x.AutomationId == "sr5-local-play-progress").Text
                        == Sr5CareerFlowStrings.Text("Checking ammunition… Nothing has been applied."),
                    "The button must retire while the current panel explains the ammunition check.");
                // Force delivery from the retired control to exercise the handler
                // even on platforms which suppress clicks on disabled buttons.
                button.IsEnabled = true;
                _ = ui.AttachAsyncVoid(pending, Click);
                if (cancelInPanel)
                {
                    Button Cancel() => body.Children.OfType<Button>()
                        .Single(x => x.AutomationId == "sr5-local-play-ammo-cancel-preview");
                    var retired = Cancel();
                    panel.Render();
                    ((IButtonController)retired).SendClicked();
                    var cancel = Cancel();
                    Require(!token.IsCancellationRequested && cancel.IsEnabled && !ReferenceEquals(retired, cancel),
                        "An old Cancel button must not affect the current review.");
                    ((IButtonController)cancel).SendClicked();
                    Require(token.IsCancellationRequested && !cancel.IsEnabled && !pending.IsCompleted,
                        "Cancel must signal the active read and retain custody until it joins.");
                    panel.Render();
                    Require(!body.Children.OfType<Button>().Any(x => x.IsEnabled)
                        && body.Children.OfType<Label>().Single(x => x.AutomationId == "sr5-local-play-progress").Text
                            == Sr5CareerFlowStrings.Text("Cancelling the review…"),
                        "Repainting during cancellation must preserve progress without offering another action.");
                }
                panel.Disappear();
                Require(token.IsCancellationRequested && !pending.IsCompleted && drains == 1,
                    "Back must cancel a single read and keep its outstanding drain joined.");
            }
            finally
            {
                panel.Disappear();
                held.TrySetResult();
                try { if (pending is not null) await JoinIssuedPageAsync(pending); }
                finally { await ui.DrainDispatchedAsyncVoidAsync(); }
            }
            Require(requests == 0 && confirmations == 0 && drains == 1
                && type.GetField("_panelActionFinished", flags)!.GetValue(panel) is null
                && type.GetField("_ammunitionPreviewLifetime", flags)!.GetValue(panel) is null,
                "A departing preview must drain without submitting or prompting.");
        });
    }

    private static async Task VerifyAmmunitionWorkspaceAdmissionDepartureAsync(NativeRewardRuntime runtime,
        Sr5LocalPlayContext context, ArmedPlayRecoveryOwnerProbe owners, IssuedPageUiContext ui,
        Func<CancellationToken, Task> preview, bool cancelInPanel)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var activation = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
            .GetField("_workspaceActivationGate", flags)!.GetValue(runtime.Coordinator)!;
        // Inspect the managed semaphore's queue so Back occurs after actual
        // workspace admission starts waiting, including the off-thread Capture.
        var asyncHead = typeof(SemaphoreSlim).GetField("m_asyncHead", flags)
            ?? typeof(SemaphoreSlim).GetField("_asyncHead", flags)
            ?? throw new InvalidOperationException("SETUP: workspace semaphore waiter observation is unavailable.");
        var body = new VerticalStackLayout();
        int requests = 0, confirmations = 0, holderDispatches = 0;
        var panel = new Sr5LocalPlayPanel(runtime.Coordinator, body, (_, _) =>
        {
            confirmations++;
            return Task.FromResult(false);
        });
        var type = typeof(Sr5LocalPlayPanel);
        type.GetField("_appearance", flags)!.SetValue(panel, context.Appearance);
        type.GetField("_admission", flags)!.SetValue(panel, context);
        type.GetField("_visible", flags)!.SetValue(panel, true);
        type.GetField("_recoveryReady", flags)!.SetValue(panel, true);
        Func<CancellationToken, Task> dispatch = token => { requests++; return preview(token); };
        type.GetMethod("AmmunitionPreviewButton", flags)!.Invoke(panel,
            ["Review ammunition", "sr5-local-play-ammo-review", dispatch]);
        var button = body.Children.OfType<Button>().Single();
        string before = ArmedPlayPersistence(runtime, context.Owner, context.CharacterId);
        var filesBefore = CompletionFiles(runtime);
        var recovery = new ArmedPlayRecoveryReadGate();
        using var holderLifetime = new CancellationTokenSource();
        Task<string?>? holding = null;
        Task? pending = null;
        try
        {
            owners.PauseNextRead(recovery);
            holding = runtime.Coordinator.RunLocalPlayMutationAsync(context,
                () => !holderLifetime.IsCancellationRequested,
                () => { holderDispatches++; return Task.CompletedTask; }, holderLifetime.Token);
            await JoinIssuedPageAsync(recovery.Entered.Task);
            Require(recovery.Owner == context.Owner && !holding.IsCompleted && activation.CurrentCount == 0
                && asyncHead.GetValue(activation) is null,
                "SETUP: the real recovery read must hold an otherwise uncontended workspace gate.");
            int reads = owners.Reads;
            pending = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (asyncHead.GetValue(activation) is null)
            {
                Require(!pending.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(30),
                    "SETUP: ammunition preview did not queue at the workspace gate within the callback budget.");
                await Task.Delay(1);
            }
            var lifetime = (CancellationTokenSource?)ArmedPanelField(panel, "_ammunitionPreviewLifetime");
            Require(lifetime is { IsCancellationRequested: false } && !pending.IsCompleted
                && requests == 0 && owners.Reads == reads,
                "The ammunition preview must wait at workspace admission before recovery or dispatch.");
            var token = lifetime!.Token;
            if (cancelInPanel)
            {
                var cancel = body.Children.OfType<Button>().Single(x => x.AutomationId == "sr5-local-play-ammo-cancel-preview");
                ((IButtonController)cancel).SendClicked();
            }
            else panel.Disappear();
            // Joining before releasing the holder proves cancellation reached
            // WaitAsync; a non-cancellable admission would remain blocked here.
            var remaining = TimeSpan.FromSeconds(30) - clock.Elapsed;
            await JoinIssuedPageAsync(pending.WaitAsync(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero));
            Require(token.IsCancellationRequested && !holding.IsCompleted && !recovery.Resume.Task.IsCompleted
                && requests == 0 && confirmations == 0 && owners.Reads == reads
                && ArmedPanelField(panel, "_panelActionFinished") is null
                && ArmedPanelField(panel, "_ammunitionPreviewLifetime") is null,
                "Cancelling queued workspace admission must not trigger recovery, dispatch or a prompt.");
            if (cancelInPanel)
                Require(ArmedPanelField(panel, "_visible") is true && ArmedPanelField(panel, "_working") is false
                    && ArmedPanelField(panel, "_notice") is null
                    && !body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-local-play-progress"),
                    "On-screen cancellation must restore the visible panel without a spurious recovery warning.");
        }
        finally
        {
            panel.Disappear();
            holderLifetime.Cancel();
            owners.ClearPause(recovery);
            recovery.Resume.TrySetResult();
            try
            {
                if (holding is not null)
                    try { await JoinIssuedPageAsync(holding); }
                    catch (OperationCanceledException) when (holderLifetime.IsCancellationRequested) { }
            }
            finally
            {
                try { if (pending is not null) await JoinIssuedPageAsync(pending); }
                finally { await ui.DrainDispatchedAsyncVoidAsync(); }
            }
        }
        Require(requests == 0 && confirmations == 0 && holderDispatches == 0
            && activation.CurrentCount == 1 && asyncHead.GetValue(activation) is null
            && ArmedPlayPersistence(runtime, context.Owner, context.CharacterId) == before,
            "Departed admission and holder cleanup must preserve saved bytes and ledger operations without dispatch.");
        AssertCompletionFilesUnchanged(runtime, filesBefore);
        Console.WriteLine(cancelInPanel
            ? "PASS armed-play code=ammunition-workspace-admission-panel-cancel-unchanged; managed-maui-only"
            : "PASS armed-play code=ammunition-workspace-admission-back-cancel-unchanged; managed-maui-only");
    }

    private static async Task VerifyArmedPlayPreviewDepartureAsync()
    {
        // Use the real panel's departure and preview lifetimes without dispatching
        // a mutation or requiring a saved runner.
        var panel = new Sr5LocalPlayPanel(null!, new VerticalStackLayout(), (_, _) => Task.FromResult(false));
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var panelType = typeof(Sr5LocalPlayPanel);
        panelType.GetField("_visible", flags)!.SetValue(panel, true);
        var run = panelType.GetMethod("RunAmmunitionPreviewAsync", flags)!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken observed = default;
        int reads = 0;
        Task Preview(CancellationToken token)
        {
            reads++;
            observed = token;
            return release.Task;
        }
        Task Start() => (Task)run.Invoke(panel, new object[] { (Func<CancellationToken, Task>)Preview })!;
        Task? pending = null;
        try
        {
            pending = Start();
            Require(observed.CanBeCanceled && !observed.IsCancellationRequested && !pending.IsCompleted,
                "The pending ammunition read must have an active cancellation token.");
            Require(Start().IsCompletedSuccessfully && reads == 1, "A second tap must not start another read.");
            panel.Disappear();
            Require(observed.IsCancellationRequested && !pending.IsCompleted
                && panelType.GetField("_ammunitionPreviewLifetime", flags)!.GetValue(panel) is not null,
                "Back must cancel the preview and keep the original read attached until it joins.");
        }
        finally
        {
            panel.Disappear();
            release.TrySetResult();
            if (pending is not null) await pending;
        }
        Require(panelType.GetField("_ammunitionPreviewLifetime", flags)!.GetValue(panel) is null && Start().IsCompletedSuccessfully && reads == 1,
            "The departed panel must release its preview and refuse new reads.");
    }


    private static async Task VerifyArmedPlayJoinedCloseAsync()
    {
        await VerifyArmedPlayPreviewDepartureAsync();
        // A successful close and a late join after an injected action timeout
        // use the same real pump. No Core action or saved fixture is involved.
        foreach (bool timedOut in new[] { false, true })
        {
            var ui = new IssuedPageUiContext();
            using var cancellation = new CancellationTokenSource();
            var original = new IssuedPageUnjoinedException("Injected action timeout.", new TimeoutException());
            bool callbackJoined = false, released = false;
            Task? callback = null;
            Exception? observed = null;
            try
            {
                await RunArmedPlayJoinedAsync(ui, async () =>
                {
                    callback = ui.BeginAsyncVoid(async () =>
                    {
                        try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellation.Token); }
                        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                        callbackJoined = true;
                    });
                    if (timedOut) throw original;
                    cancellation.Cancel();
                    await JoinIssuedPageAsync(callback);
                }, cancellation.Cancel, () =>
                {
                    Require(callbackJoined && callback!.IsCompleted,
                        "Armed Play must join the actual callback before releasing its fixture.");
                    released = true;
                    return Task.CompletedTask;
                }, _ => { });
            }
            catch (Exception error) { observed = error; }
            Require(released && (timedOut ? ReferenceEquals(observed, original) : observed is null),
                "Cleanup must preserve the action timeout even when cancellation subsequently joins.");
        }

        var failedUi = new IssuedPageUiContext();
        var actionFailure = new IOException("Injected action failure.");
        var fail = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishAttached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool attachedJoined = false, releaseAttempted = false;
        Exception? retained = null;
        try
        {
            await RunArmedPlayJoinedAsync(failedUi, async () =>
                {
                    Task faulted = failedUi.BeginAsyncVoid(async () =>
                    {
                        await fail.Task;
                        throw actionFailure;
                    });
                    _ = failedUi.AttachAsyncVoid(faulted, async () =>
                    {
                        await finishAttached.Task;
                        attachedJoined = true;
                    });
                    fail.SetResult();
                    await JoinIssuedPageAsync(faulted);
                }, () =>
                {
                    finishAttached.SetResult();
                    throw new InvalidOperationException("Injected departure failure.");
                }, () =>
                {
                    Require(attachedJoined, "A faulted callback Task must not bypass an attached operation's join.");
                    releaseAttempted = true;
                    throw new InvalidOperationException("Injected release failure.");
                }, _ => { });
        }
        catch (Exception error) { retained = error; }
        // The release-failure case deliberately retains its pump. Its detached
        // callbacks have joined, so the regression can now dispose it explicitly.
        try { failedUi.Dispose(); }
        catch (Exception error)
        {
            Require(ReferenceEquals(error, actionFailure), "Synthetic pump disposal lost the callback failure.");
        }
        Require(releaseAttempted && ReferenceEquals(retained, actionFailure),
            "Later departure or fixture failures must not replace the original action failure.");

        var liveUi = new IssuedPageUiContext();
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = new IssuedPageUnjoinedException("Injected unjoined action.", new TimeoutException());
        using var canceled = new CancellationTokenSource();
        Task? pending = null;
        bool liveReleased = false;
        retained = null;
        try
        {
            try
            {
                await RunArmedPlayJoinedAsync(liveUi, () =>
                {
                    pending = liveUi.BeginAsyncVoid(async () => await finish.Task);
                    throw timeout;
                }, canceled.Cancel, () => { liveReleased = true; return Task.CompletedTask; }, _ => { },
                    cleanupBudget: TimeSpan.Zero);
            }
            catch (Exception error) { retained = error; }
            Require(ReferenceEquals(retained, timeout) && canceled.IsCancellationRequested
                && pending is { IsCompleted: false } && !liveReleased,
                "A canceled lifetime must not fake a join, release a live fixture or mask its timeout.");
        }
        finally
        {
            // Release only this detached regression barrier, never replay a
            // product click. This also proves the retained pump still accepts work.
            await liveUi.RunAsync(async () =>
            {
                finish.TrySetResult();
                await JoinIssuedPageAsync(liveUi.DrainDispatchedAsyncVoidAsync());
            });
            liveUi.Dispose();
        }
        await VerifyArmedPlayGatedReleaseAsync();
        Console.WriteLine("PASS armed-play code=joined-close-failure-preservation; managed-maui-only");
    }

    private static async Task VerifyArmedPlayGatedReleaseAsync()
    {
        foreach (bool actionFailed in new[] { false, true })
        {
            var ui = new IssuedPageUiContext();
            var releaseStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var finishRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var original = new IssuedPageUnjoinedException("Injected action timeout before release.", new TimeoutException());
            var lateFailure = new IOException("Injected late release failure.");
            var progress = new List<string>();
            int releases = 0;
            bool releaseJoined = false;
            Task reporting = RunArmedPlayJoinedAsync(ui,
                () => actionFailed ? Task.FromException(original) : Task.CompletedTask,
                () => { }, async () =>
                {
                    releases++;
                    releaseStarted.TrySetResult();
                    await finishRelease.Task;
                    // This continuation needs the retained UI pump even after
                    // the bounded reporting wait has already failed.
                    await Task.Yield();
                    releaseJoined = true;
                    if (actionFailed) throw lateFailure;
                }, stage =>
                {
                    progress.Add(stage);
                    if (stage is "fixture-release-joined" or "fixture-release-failed")
                        releaseObserved.TrySetResult();
                }, cleanupBudget: TimeSpan.FromSeconds(1));
            try
            {
                await releaseStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Exception? observed = null;
                try { await reporting.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (Exception error) { observed = error; }
                Require(reporting.IsCompleted && !releaseJoined && releases == 1
                    && progress.Contains("fixture-release-unjoined") && progress.Contains("ui-pump-retained")
                    && (actionFailed ? ReferenceEquals(observed, original) : observed is TimeoutException),
                    "A gated release must report within budget, preserve the original failure and retain its pump.");
                await ui.RunAsync(() =>
                {
                    Require(!releaseJoined && releases == 1, "A release timeout must not cancel or replay teardown.");
                    return Task.CompletedTask;
                });
            }
            finally
            {
                // Open only the synthetic teardown gate. Join its real producer
                // and final drain before disposing the pump retained by reporting.
                finishRelease.TrySetResult();
                await releaseObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));
                try { await reporting; }
                catch (Exception error) when (ReferenceEquals(error, original) || error is TimeoutException) { }
                await ui.RunAsync(ui.DrainDispatchedAsyncVoidAsync);
                ui.Dispose();
            }
            Require(releaseJoined && releases == 1
                && progress.Contains(actionFailed ? "fixture-release-failed" : "fixture-release-joined"),
                "Late teardown must join once and observe its failure without replacing the reported action failure.");
        }
    }

    private static async Task VerifyArmedPlayOpeningTransitionsAsync(NativeRewardRuntime runtime)
    {
        // Hold only task completion, never fabricate a Core frame or success.
        // Cancellation must join these producers before the fixture can close.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object? Field(Sr5LocalPlayPanel panel, string name) => typeof(Sr5LocalPlayPanel).GetField(name, flags)!.GetValue(panel);
        void Set(Sr5LocalPlayPanel panel, string name, object value) => typeof(Sr5LocalPlayPanel).GetField(name, flags)!.SetValue(panel, value);
        var firstDrain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondDrain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var equipmentDrain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var body = new VerticalStackLayout();
        var pageStatus = new Label { AutomationId = "sr5-table-opening-status", Text = "Opening" };
        var pageProgress = new ActivityIndicator { AutomationId = "sr5-table-opening-progress", IsRunning = true };
        body.Add(new Button { Text = "Retired action" });
        body.Add(pageStatus);
        body.Add(pageProgress);
        int drains = 0;
        CancellationToken firstToken = default;
        var stages = new List<(int Appearance, Sr5LocalPlayLoadStage Stage)>();
        var panel = new Sr5LocalPlayPanel(runtime.Coordinator, body, (_, _) => Task.FromResult(false),
            waitForSavedDamageRead: token =>
            {
                drains++;
                if (drains == 1) { firstToken = token; return firstDrain.Task; }
                if (drains == 2) return secondDrain.Task;
                throw new InvalidOperationException("Opening continued past a canceled equipment join.");
            });
        using var secondLifetime = new CancellationTokenSource();
        using var equipmentLifetime = new CancellationTokenSource();
        var appearances = new List<Task<bool>>();
        try
        {
            var first = panel.AppearAsync(CancellationToken.None, stage => stages.Add((1, stage)), offerEarlyEdgeReview: false);
            appearances.Add(first);
            Require(!first.IsCompleted && drains == 1 && Field(panel, "_presenter") is null
                && body.Children.Contains(pageStatus) && body.Children.Contains(pageProgress)
                && !IssuedElements(body).Any(e => e is Button or Entry or Picker)
                && stages.SequenceEqual(new[] { (1, Sr5LocalPlayLoadStage.PendingRequests) }),
                "Safe opening must replace retired controls and retain page progress before the injury drain.");

            var second = panel.AppearAsync(secondLifetime.Token, stage => stages.Add((2, stage)), offerEarlyEdgeReview: false);
            appearances.Add(second);
            var currentLifetime = Field(panel, "_appearanceLifetime");
            string currentStatus = pageStatus.Text;
            Set(panel, "_note", "Replacement appearance input");
            Set(panel, "_notice", "Replacement appearance status");
            Require(firstToken.IsCancellationRequested && !second.IsCompleted && drains == 2,
                "Replacement appearance must cancel the prior drain without treating cancellation as completion.");
            firstDrain.SetResult();
            await Canceled(first);
            Require(ReferenceEquals(Field(panel, "_appearanceLifetime"), currentLifetime)
                && Field(panel, "_openingPlay") is true && body.Children.Contains(pageStatus)
                && pageStatus.Text == currentStatus && Equals(Field(panel, "_note"), "Replacement appearance input")
                && Equals(Field(panel, "_notice"), "Replacement appearance status")
                && stages.SequenceEqual(new[] { (1, Sr5LocalPlayLoadStage.PendingRequests), (2, Sr5LocalPlayLoadStage.PendingRequests) }),
                "A canceled appearance's late completion must not retire current progress, input or status.");

            secondLifetime.Cancel();
            secondDrain.SetResult();
            await Canceled(second);
            Set(panel, "_equipmentRead", equipmentDrain.Task);
            Set(panel, "_equipmentLifetime", equipmentLifetime);
            var third = panel.AppearAsync(CancellationToken.None, stage => stages.Add((3, stage)), offerEarlyEdgeReview: false);
            appearances.Add(third);
            Require(equipmentLifetime.IsCancellationRequested && !third.IsCompleted && drains == 2
                && Field(panel, "_presenter") is null && !IssuedElements(body).OfType<Button>().Any(),
                "A canceled equipment producer must join before a replacement presenter or injury read starts.");
            int beforeDeparture = stages.Count;
            panel.Disappear();
            Require(!third.IsCompleted, "Departure must not mistake equipment cancellation for a joined appearance.");
            equipmentDrain.SetResult();
            await Canceled(third);
            Require(drains == 2 && stages.Count == beforeDeparture && Field(panel, "_presenter") is null,
                "A stale equipment completion must not publish progress or start further requests.");
        }
        finally
        {
            panel.Disappear();
            secondLifetime.Cancel();
            firstDrain.TrySetResult();
            secondDrain.TrySetResult();
            equipmentDrain.TrySetResult();
            foreach (var appearance in appearances)
            {
                try { await appearance; }
                catch (OperationCanceledException) { }
            }
        }
        static async Task Canceled(Task<bool> appearance)
        {
            try { await appearance; }
            catch (OperationCanceledException) { return; }
            throw new InvalidOperationException("A superseded appearance must observe cancellation.");
        }
    }

    private static async Task VerifyArmedPlayEarlyCallbackJoinAsync(NativeRewardRuntime runtime,
        ActualAccountFixture account, ArmedPlayRecoveryOwnerProbe owners, IssuedPageUiContext ui)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object? Field(Sr5LocalPlayPanel panel, string name)
            => typeof(Sr5LocalPlayPanel).GetField(name, flags)!.GetValue(panel);
        foreach (bool changeOwner in new[] { false, true })
        {
            var gate = new ArmedPlayRecoveryReadGate();
            var body = new VerticalStackLayout();
            int drains = 0;
            var stages = new List<Sr5LocalPlayLoadStage>();
            var panel = new Sr5LocalPlayPanel(runtime.Coordinator, body, (_, _) => Task.FromResult(false),
                waitForSavedDamageRead: _ => { drains++; return Task.CompletedTask; });
            using var firstLifetime = new CancellationTokenSource();
            using var replacementLifetime = new CancellationTokenSource();
            var appearances = new List<Task<bool>>();
            bool armed = false;
            var owner = account.Owner.Capture();
            try
            {
                var first = panel.AppearAsync(firstLifetime.Token, stage =>
                {
                    stages.Add(stage);
                    if (!armed && stage == Sr5LocalPlayLoadStage.RuntimeValidation
                        && Field(panel, "_openingEarlyEdgeReview") is Task { IsCompleted: false })
                    {
                        owners.PauseNextRead(gate);
                        armed = true;
                    }
                }, openAllActions: true, offerEarlyEdgeReview: true);
                appearances.Add(first);
                await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                Console.WriteLine(changeOwner
                    ? "INFO armed-play early-recovery=owner-paused"
                    : "INFO armed-play early-recovery=cancel-paused");
                var callback = (Task)Field(panel, "_openingEarlyEdgeReview")!;
                Require(armed && gate.Owner == owner && !first.IsCompleted && !callback.IsCompleted
                    && drains == 1 && Field(panel, "_recoveryReady") is false,
                    "Enabled early review must own its real recovery callback before publishing admission.");
                if (changeOwner)
                {
                    // This fixture has no provider traffic. A new local owner
                    // generation must invalidate the original read admission.
                    Require(account.Owner.TryAcquire(owner, out var ownerChangeLease),
                        "SETUP: synthetic owner change requires the credential commit gate.");
                    using (ownerChangeLease)
                    {
                        account.Account.OwnerAuthority.Invalidate();
                        account.Account.OwnerAuthority.PublishLocal();
                    }
                    Require(account.Owner.Capture() != owner, "SETUP: synthetic owner generation did not change.");
                }
                firstLifetime.Cancel();
                var replacement = panel.AppearAsync(replacementLifetime.Token, stages.Add,
                    openAllActions: true, offerEarlyEdgeReview: true);
                appearances.Add(replacement);
                object? replacementOwner = Field(panel, "_appearanceLifetime");
                int reads = owners.Reads;
                // The dispatched recovery is deliberately held open here.
                // RunAsync checks for an idle pump on return, which is only
                // valid after releasing the gate and joining the callback.
                Require(ReferenceEquals(SynchronizationContext.Current, ui),
                    "SETUP: early recovery reentry must run on the managed UI pump.");
                await Task.Yield();
                Require(!first.IsCompleted && !replacement.IsCompleted && !callback.IsCompleted
                    && ReferenceEquals(Field(panel, "_appearanceLifetime"), replacementOwner)
                    && ReferenceEquals(Field(panel, "_openingEarlyEdgeReview"), callback)
                    && drains == 1 && owners.Reads == reads && Field(panel, "_presenter") is null
                    && Field(panel, "_openingPlay") is true && Field(panel, "_recoveryReady") is false,
                    "Cancellation and owner changes must join early recovery before returning or draining reentry.");
                Console.WriteLine(changeOwner
                    ? "INFO armed-play early-recovery=owner-reentry-waiting"
                    : "INFO armed-play early-recovery=cancel-reentry-waiting");
                int beforeRelease = stages.Count;
                replacementLifetime.Cancel();
                gate.Resume.TrySetResult();
                foreach (var appearance in appearances)
                {
                    bool canceled = false;
                    try { await appearance; }
                    catch (OperationCanceledException) { canceled = true; }
                    Require(canceled, "A canceled early-review appearance must retain its cancellation result.");
                }
                Require(callback.IsCompleted && drains == 1 && owners.Reads == reads
                    && stages.Count == beforeRelease && Field(panel, "_appearanceLifetime") is null
                    && Field(panel, "_presenter") is null && Field(panel, "_recoveryReady") is false
                    && !IssuedElements(body).Any(e => e is Button or Entry or Picker),
                    "Late recovery must not replay reads, publish controls or retire a replacement's state.");
            }
            finally
            {
                panel.Disappear();
                firstLifetime.Cancel();
                replacementLifetime.Cancel();
                owners.ClearPause(gate);
                gate.Resume.TrySetResult();
                foreach (var appearance in appearances)
                {
                    try { await appearance; }
                    catch (OperationCanceledException) { }
                }
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            Console.WriteLine(changeOwner
                ? "INFO armed-play early-recovery=owner-joined"
                : "INFO armed-play early-recovery=cancel-joined");
        }
        Console.WriteLine("PASS armed-play code=early-recovery-cancel-owner-join; managed-maui-only");
    }

    private sealed class ArmedPlayEquipmentReadProbe
    {
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Reads { get; private set; }
        public Sr5LocalPlayContext? Context { get; private set; }
        public Func<bool>? IsCurrent { get; private set; }
        public CancellationToken Token { get; private set; }
        public Task<CharacterWeaponsSection?> Producer { get; private set; } = null!;

        public Task<CharacterWeaponsSection?> ReadAsync(Sr5LocalPlayContext context, Func<bool> isCurrent, CancellationToken token)
        {
            Reads++;
            Context = context;
            IsCurrent = isCurrent;
            Token = token;
            return Producer = RefuseAsync();
        }

        private async Task<CharacterWeaponsSection?> RefuseAsync()
        {
            Entered.TrySetResult();
            // Deliberately ignore cancellation until released. Never fabricate equipment or success.
            await Resume.Task;
            throw new IOException("Synthetic equipment unavailable.");
        }
    }

    private sealed class ArmedPlayRecoveryReadGate
    {
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public OwnerContextStamp? Owner;
    }

    private sealed class ArmedPlayRecoveryOwnerProbe(IOwnerContextLeaseAccessor actual) : IOwnerContextLeaseAccessor
    {
        private ArmedPlayRecoveryReadGate? _nextRead;
        private int _reads;
        public int Reads => Volatile.Read(ref _reads);
        public OwnerScope Current => actual.Current;
        public OwnerContextStamp Capture() => actual.Capture();
        public void PauseNextRead(ArmedPlayRecoveryReadGate gate)
            => Require(Interlocked.CompareExchange(ref _nextRead, gate, null) is null,
                "SETUP: recovery read already has a gate.");
        public void ClearPause(ArmedPlayRecoveryReadGate gate)
            => Interlocked.CompareExchange(ref _nextRead, null, gate);
        public bool TryAcquire(OwnerContextStamp expected,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IOwnerContextLease? lease)
        {
            Interlocked.Increment(ref _reads);
            if (Interlocked.Exchange(ref _nextRead, null) is { } gate)
            {
                gate.Owner = expected;
                gate.Entered.TrySetResult();
                // Pause only the synthetic recovery worker before its real
                // owner lease. Never manufacture an admission or replay a read.
                gate.Resume.Task.GetAwaiter().GetResult();
            }
            return actual.TryAcquire(expected, out lease);
        }
    }

    // Independent presentation-only regression: the native stock fixture owns
    // one equipped gun. These detached inventory variants are never installed
    // in the runtime, sent to Core, or used to admit an ammunition review.
    private static void VerifyArmedPlayStowedFilter(Sr5LocalPlayFrame frame, CharacterWeaponsSection equipment)
    {
        var weapon = equipment.Weapons.Single();
        Guid id = Guid.Parse(weapon.Guid);
        var stowed = new CharacterWeaponsSection(1, [weapon with { Equipped = false }]);
        var source = new Sr5QuickActionsSource(frame, stowed);
        Require(weapon.Equipped && source.EquippedWeapons.Count == 0
            && source.EquippedAmmunition(id).Count == 0 && source.EquippedAmmunition(null).Count == 0,
            "Stowed inventory must not expose ammunition even when selected as primary.");
        Require(new Sr5QuickActionsSource(frame, null).EquippedAmmunition(id).Count == 0
            && new Sr5QuickActionsSource(frame, new(2, [weapon, weapon with { Equipped = false }]))
                .EquippedAmmunition(id).Count == 0,
            "Missing equipment or duplicate inventory identity must not expose ammunition.");
        Require(new Sr5QuickActionsSource(frame, equipment).EquippedAmmunition(id).Single().Identity.WeaponId == id
            && equipment.Weapons.Single().Equipped,
            "Detached stowed filter cases must preserve the real equipped observation.");
        Console.WriteLine("PASS armed-play code=stowed-missing-duplicate-filter; presentation-only");
    }

    // Entry: --local-play-armed-import-refusal <content-root> <synthetic-before-run-play.chum5>
    // Use only the synthetic import. A file cannot prove native finalization.
    public static async Task RunArmedPlayImportRefusalAsync(string contentRoot, string syntheticRunnerXml)
    {
        VerifyArmedPlayDiagnosticCodes();
        using var ui = new IssuedPageUiContext();
        await RunArmedPlaySafelyAsync(() => ui.RunAsync(async () =>
        {
            using var application = new LoadedDroneApplication();
            ProductionApplicationResources.Apply(Application.Current!);
            using var account = new ActualAccountFixture();
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                durablePlay: true, beforeRunGear: true,
                accountService: account.Account, linkedOwners: account.Owner);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
            await runtime.LoadRunnerAsync(syntheticRunnerXml);
            await runtime.Coordinator.SwitchWorkspaceAsync(
                runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            Require(runtime.Coordinator.State.Profile?.Created == true && !runtime.Coordinator.State.IsDirty
                && runtime.Coordinator.State.ContentRevision == runtime.Coordinator.State.SavedRevision,
                "SETUP: import refusal requires a clean saved synthetic Career import.");
            var owner = account.Owner.Capture();
            string before = ArmedPlayPersistence(runtime, owner);
            var page = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.Playtime);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var panel = (Sr5LocalPlayPanel)typeof(Sr5TableWizardPage).GetField("_durablePlay", flags)!.GetValue(page)!;
            try
            {
                await panel.AppearAsync(CancellationToken.None, offerEarlyEdgeReview: false);
                var presenter = (Sr5LocalPlayPresenter?)typeof(Sr5LocalPlayPanel).GetField("_presenter", flags)!.GetValue(panel)
                    ?? throw new InvalidOperationException("SETUP: import refusal presenter unavailable.");
                Console.WriteLine("INFO armed-play stage=import-refusal; " + ArmedPlayRefusal(presenter));
                Require(presenter.Screen.ProjectionFailure is { Kind: Sr5LocalPlayProjectionFailureKind.Conflict,
                        Code: "session-initial-native-finalization-required" }
                    && presenter.Screen.Frame is null && presenter.Screen.Pending is null
                    && presenter.Screen.AmmunitionReview5706 is null && presenter.Screen.CommittedActionSnapshot is null,
                    "Synthetic import must fail the native finalization guard. " + ArmedPlayRefusal(presenter));
                Require(account.Owner.Capture() == owner && ArmedPlayPersistence(runtime, owner) == before
                    && account.Requests == 0,
                    "Import refusal must preserve saved workspace bytes and ledger operations without provider requests.");
                Console.WriteLine("PASS armed-play code=session-initial-native-finalization-required; synthetic-import-refused");
            }
            finally { panel.Disappear(); }
        }));
    }

    private static async Task RunArmedPlaySafelyAsync(Func<Task> run)
    {
        try { await run(); }
        catch (Exception error)
        {
            // Shared fixture helpers can include source or receipt bodies in a
            // failure. Preserve failure, but never forward that message or inner
            // exception through this entry. Stages/Core codes are logged above.
            string code = error switch
            {
                IssuedPageUnjoinedException => "page-callback-unjoined",
                OperationCanceledException => "canceled",
                TimeoutException => "timeout",
                TargetParameterCountException => "fixture-parameter-count",
                MissingMethodException => "fixture-signature",
                TargetInvocationException => "fixture-invocation",
                NullReferenceException => "fixture-reference",
                InvalidOperationException when error.Message.StartsWith("Fresh live original read outside planning failed", StringComparison.Ordinal) => "original-read-changed",
                InvalidOperationException when error.Message.StartsWith("Completion changed saved files", StringComparison.Ordinal) => "planning-files-changed",
                InvalidOperationException when error.Message.StartsWith("Planning observation or owner lease", StringComparison.Ordinal) => "planning-lease",
                InvalidOperationException when error.Message.StartsWith("No service for type", StringComparison.Ordinal) => "fixture-service-missing",
                InvalidOperationException when error.Message.StartsWith("SETUP", StringComparison.Ordinal) => "fixture-prerequisite",
                InvalidOperationException => "fixture-state-or-assertion",
                _ => "setup-or-assertion-failed"
            };
            throw new InvalidOperationException("armed-play code=" + code);
        }
    }

    private static string ArmedPlayPersistence(NativeRewardRuntime runtime, OwnerContextStamp owner, string? originalWorkspace = null)
    {
        string workspace = originalWorkspace ?? runtime.Coordinator.State.WorkspaceId!.Value.Value;
        var ledger = runtime.Services.GetRequiredService<FileSessionLedgerStore>();
        return JsonSerializer.Serialize(new
        {
            Operations = ledger.Inspect(owner.Owner, workspace, r => r?.ReadOperations().ToArray() ?? []),
            WorkspaceBytes = Directory.EnumerateFiles(Path.Combine(runtime.StateDirectory, "workspaces"),
                "*.json", SearchOption.AllDirectories).Order().ToDictionary(
                    p => Path.GetRelativePath(runtime.StateDirectory, p),
                    p => Convert.ToHexString(File.ReadAllBytes(p)))
        });
    }

    // Only structured Core codes cross this diagnostic boundary. Never print a
    // screen message, exception, runner XML, owner, path or request/receipt body.
    private static string ArmedPlayDiagnosticCode(string? code) =>
        code is { Length: > 0 and <= 96 } && code[0] is >= 'a' and <= 'z'
            && code.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
            && !Guid.TryParse(code, out _)
            ? code : "unavailable";

    private static string ArmedPlayRefusal(Sr5LocalPlayPresenter presenter)
    {
        var load = presenter.Screen.LoadFailure;
        string code = load is null ? "none" : $"{load.Stage}/{load.Error}";
        string projection = ArmedPlayDiagnosticCode(presenter.Screen.ProjectionFailure?.Code);
        string diagnostics = string.Join(",", (presenter.Screen.Frame?.Snapshot.Play?.Diagnostics ?? [])
            .Select(d => ArmedPlayDiagnosticCode(d.Code)).Distinct().Order().Take(12));
        return $"load-code={code}; projection-code={projection}; capability-codes=[{diagnostics}].";
    }

    private static void VerifyArmedPlayDiagnosticCodes()
    {
        const string counters = "session-initial-condition-counters-missing";
        Require(ArmedPlayDiagnosticCode(counters) == counters
            && ArmedPlayDiagnosticCode("session-initial-native-finalization-required") == "session-initial-native-finalization-required"
            && ArmedPlayDiagnosticCode("weapon-clip-unavailable") == "weapon-clip-unavailable",
            "Structured initial-condition and ammunition refusal codes must remain actionable.");
        foreach (string? unsafeCode in new string?[]
            { null, "", "/private/runner.chum5", "owner@example.invalid", "runner\nsecret", "<character/>",
                "6a20a001-9b26-4d27-8a20-000000000001", "aa20a001-9b26-4d27-8a20-000000000001",
                new string('a', 97) })
            Require(ArmedPlayDiagnosticCode(unsafeCode) == "unavailable",
                "Armed Play diagnostics must omit missing, unbounded and non-code values.");
    }
}

// DispatchProxy needs a public base. This observer is installed on the old
// presenter only and permits exactly one real Fire preview, never a write.
public class ArmedPlayFireReadObservation : DispatchProxy, IEquipmentAmmunitionPreviewClient
{
    public ISessionClient Inner = null!;
    public readonly TaskCompletionSource Held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public CancellationToken Token;
    public bool Delivered;
    public int Calls;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var error = new InvalidOperationException("The second Fire must use the current equipment display.");
        Held.TrySetException(error);
        throw error;
    }

    public async Task<SessionApiResult<SessionPlayAmmunitionReview5701>> PreviewEquipmentAmmunitionAsync(
        OwnerContextStamp owner, string id, SessionPatchRequest request, WorkspaceAmmunitionPreviewRead preview,
        CancellationToken token)
    {
        SessionApiResult<SessionPlayAmmunitionReview5701> result;
        try
        {
            if (Interlocked.Increment(ref Calls) != 1 || Inner is not IEquipmentAmmunitionPreviewClient local
                || request.Events is not [{ EventType: SessionPlayEventTypes.WeaponFire }])
                throw new InvalidOperationException("Unexpected dispatch during held Fire preview.");
            Token = token;
            result = await local.PreviewEquipmentAmmunitionAsync(owner, id, request, preview, token);
            if (result.Failure is not null || result.NotImplemented is not null || result.Payload is not { } review
                || review.Request.OperationId != request.OperationId || review.Request.OverlayId != request.OverlayId
                || review.Request.BaseCharacterVersion != request.BaseCharacterVersion
                || review.Request.Events.Single().EventId != request.Events.Single().EventId)
                throw new InvalidOperationException("SETUP: Fire requires a successful matching ammunition review.");
        }
        catch (Exception error) { Held.TrySetException(error); throw; }
        // The real read and its lease have finished. Hold its unmodified success
        // past Back, ignoring cancellation only at this delivery barrier.
        Held.TrySetResult();
        await Resume.Task;
        Delivered = true;
        return result;
    }
}
