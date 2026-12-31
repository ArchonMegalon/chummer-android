using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Application.Session;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Run in the existing managed native interaction fixture, in a fresh private
    // process/state directory. All successful results come from local Core.
    public static async Task RunLocalPlayHotReentryAsync(string contentRoot, string output, bool restoredFixture = false)
    {
        Require(restoredFixture == Directory.Exists(Path.Combine(output, "state")),
            "Use fresh private state, or an explicitly copied retained fixture.");
        Directory.CreateDirectory(output);
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            void Progress(string message) => File.AppendAllText(Path.Combine(output, "progress.log"),
                DateTimeOffset.UtcNow.ToString("O") + " " + message + Environment.NewLine);
            using var application = new LoadedDroneApplication();
            ProductionApplicationResources.Apply(Application.Current!);
            using var account = new ActualAccountFixture();
            var client = DispatchProxy.Create<ISessionClient, RestartPlaySessionObserver>();
            var session = (RestartPlaySessionObserver)client;
            var delayedClient = DispatchProxy.Create<ISessionClient, HotReentryProjectionObservation>();
            var projectionObservation = (HotReentryProjectionObservation)delayedClient;
            projectionObservation.Inner = client;
            projectionObservation.Owner = account.Owner;
            int projections = 0;
            session.BeforeProjection = () => { Interlocked.Increment(ref projections); return Task.CompletedTask; };
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                retainedStateDirectory: Path.Combine(output, "state"), durablePlay: true, beforeRunGear: true,
                runContacts: true, localRosterMetadata: true,
                creationFinalization: true, accountService: account.Account, linkedOwners: account.Owner,
                preferenceStore: new RestartPlayPreferences(Path.Combine(output, "preferences.json")),
                localPlayClientDecorator: inner => { session.Inner = inner; return delayedClient; });
            Require(session.Inner.SupportsDurableLocalPlay && client.SupportsDurableLocalPlay && delayedClient.SupportsDurableLocalPlay,
                "Both the real session client and its projection observer must support durable local Play.");
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
            if (!restoredFixture)
            {
                PrepareActualFinalizationReadyContext(runtime, includePerception: true);
                await runtime.Shell.InitializeAsync(default);
                await runtime.Presenter.InitializeAsync(default);
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                var ready = runtime.Coordinator.LoadCreationFinalization().Value!;
                var review = await runtime.Coordinator.ReviewCreationFinalizationAsync(ready.Binding, FinalizationFixtureCash(ready));
                Require(review.Value is { CanConfirm: true }, "Fixture finalization review failed.");
                var finalized = await runtime.Coordinator.ConfirmCreationFinalizationAsync(review.Value!, "hot-reentry-fixture");
                Require(finalized.Outcome == CharacterCreationFinalizationOutcomes.Applied, "Fixture finalization failed.");
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            }
            Require(runtime.Coordinator.State.Profile?.Created == true && !runtime.Coordinator.State.IsDirty
                && runtime.Coordinator.State.ContentRevision == runtime.Coordinator.State.SavedRevision,
                "Fixture did not restore a clean saved Career runner.");
            var owner = account.Owner.Capture();
            string workspace = runtime.Coordinator.State.WorkspaceId!.Value.Value;
            var ledger = runtime.Services.GetRequiredService<FileSessionLedgerStore>();
            string Ledger() => JsonSerializer.Serialize(ledger.Inspect(owner.Owner, workspace,
                reader => reader?.ReadOperations().ToArray() ?? []));
            string ledgerBefore = Ledger();
            var store = (FileWorkspaceStore)runtime.Services.GetRequiredService<Chummer.Application.Workspaces.IWorkspaceStore>();
            string SavedWithSources() => store.WithCurrentRuleEnvironment(account.Owner, owner, new(workspace),
                (document, _) => document.Document.Content);
            string savedBefore = restoredFixture ? SavedWithSources() : store.Get(new(workspace)).Value!.Document.Content;
            string WorkspaceBytes() => string.Join("\n", Directory.EnumerateFiles(
                Path.Combine(runtime.StateDirectory, "workspaces"), "*.json").Order().Select(File.ReadAllText));
            Dictionary<string, byte[]> OpeningWorkspaceFiles() => Directory.EnumerateFiles(
                Path.Combine(runtime.StateDirectory, "workspaces"), "*.json", SearchOption.TopDirectoryOnly)
                .ToDictionary(path => Path.GetFileName(path), File.ReadAllBytes, StringComparer.Ordinal);

            // Delay the return of a real display observation while holding the
            // real Android owner lease. The result is never synthesized, and
            // the delay deliberately ignores page cancellation, like a running
            // synchronous Core read. Only this fixture's coordinator is wrapped.
            var display = DispatchProxy.Create<IHotReentryDisplayClient, HotReentryObservation>();
            var observation = (HotReentryObservation)display;
            observation.Inner = runtime.Client;
            observation.Owner = account.Owner;
            Require(runtime.Client is IOwnerBoundWorkspaceDisplayObservationClient { SupportsNestedDisplayObservations: true },
                "The fixture requires real nested display observations.");
            Require(display is IOwnerBoundWorkspaceDisplayObservationClient { SupportsNestedDisplayObservations: true },
                "The installed display observer must retain the real client's nested observation capability.");
            Require(runtime.Client is IOwnerBoundWorkspaceWeaponsDisplayClient { SupportsCurrentWeaponsDisplay: true }
                && runtime.Client is IOwnerBoundWorkspaceWeaponsSnapshotDisplayClient { SupportsCurrentWeaponsSnapshot: false }
                && display.SupportsCurrentWeaponsDisplay && !display.SupportsCurrentWeaponsSnapshot,
                "The observer must preserve weapons display without enabling paired reads outside their scope.");
            typeof(RunnerSessionCoordinator).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(runtime.Coordinator, display);
            using var first = new HotReentryReadDelay();

            var root = new BuildPage(runtime.Coordinator);
            var navigation = new NavigationPage(root);
            application.Window.Page = navigation;
            var alerts = new List<IssuedPageAlerts>();
            var attached = new HashSet<Page>();
            void Attach(Page page)
            {
                if (!attached.Add(page)) return;
                foreach (var scroll in IssuedElements(page).OfType<ScrollView>())
                    scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                alerts.Add(new IssuedPageAlerts(page, application.Window));
            }
            Attach(root);
            navigation.Pushed += (_, args) => Attach(args.Page);
            async Task Click(Page page, string id)
            {
                var button = IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == id);
                Require(button.IsEnabled && button.IsVisible, "Navigation control unavailable: " + id);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            await ui.DrainDispatchedAsyncVoidAsync();
            await Click(root, "build-sr5-career-wizard");
            var career = navigation.CurrentPage;
            var route = Sr5CareerWizardPhoneCatalog.Actions.Single(a => a.ActionId == Sr5CareerWizardActionIds.Playtime);
            var family = Sr5CareerWizardPhoneCatalog.Families.Single(f => f.FamilyId == route.FamilyId);
            await Click(career, family.RouteId);
            var playFamily = (Sr5CareerActionFamilyPage)navigation.CurrentPage;
            observation.Next = first;
            await Click(navigation.CurrentPage, route.AutomationId);
            var play = (Sr5TableWizardPage)navigation.CurrentPage;
            object? Field(object value, string name) => value.GetType()
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(value);
            var panel = (Sr5LocalPlayPanel)Field(play, "_durablePlay")!;
            var injuries = (Sr5AfterRunInjuriesView)Field(play, "_playDamageEntry")!;
            Sr5LocalPlayPresenter Presenter() => (Sr5LocalPlayPresenter)Field(panel, "_presenter")!;
            bool CurrentFrame() => Presenter().Screen.Frame is { } frame && Presenter().IsCurrent(frame)
                && Presenter().Screen.LoadFailure is null;
            async Task Until(Func<bool> condition)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                while (!condition()) await Task.Delay(20, timeout.Token);
            }
            void Leave() => IssuedPageLifecycle(play, "OnDisappearing");
            Task Return() => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(play, "OnAppearing")));
            try
            {
                await first.Held.Task.WaitAsync(TimeSpan.FromSeconds(30));
                // A fresh unpinned runner opens the Edge card before the full
                // presenter exists. Exercise that real route as well as a
                // retained ledger that already requires full Play admission.
                bool EdgeCard() => Field(panel, "_initialEdgeReview") is not null
                    && Field(panel, "_presenter") is null
                    && IssuedElements(play).OfType<Button>().Any(b =>
                        b.AutomationId == "sr5-local-play-open-all-actions" && b.IsVisible);
                bool initialEdge = EdgeCard();
                int initialProjections = initialEdge ? 0 : 1;
                Require(projections == initialProjections && (initialEdge
                    || Field(panel, "_presenter") is not null && CurrentFrame()),
                    "First entry must show either the saved Edge card or one current projection.");
                Progress("first entry, Edge card=" + initialEdge + ", projections=" + projections);
                Require(!account.Owner.TryAcquire(owner, out _), "Fixture did not hold the real credential lease.");
                Progress("First saved-injury observation owns credential lease");
                // A fresh view has no local read task, but shares the same
                // coordinator and must still wait for the old page's observer.
                var replacementView = new Sr5AfterRunInjuriesView(runtime.Coordinator,
                    () => false, action => action(), _ => Task.CompletedTask, playtimeEntry: true);
                var replacementDrain = replacementView.WaitForReadToDrainAsync(default);
                Require(!replacementDrain.IsCompleted, "A new view forgot the previous view's active observation.");

                Leave();
                var hotReturn = Return();
                await Until(() => (bool)Field(panel, "_openingPlay")!);
                Progress("hot return is opening; projections=" + projections);
                Require(!hotReturn.IsCompleted && projections == initialProjections && !panel.CanRefreshSavedDamage
                    && IssuedElements(play).Any(e => e.AutomationId == "sr5-table-opening-status"),
                    "Quick return must wait with opening feedback before session dispatch.");
                Require(!IssuedElements(play).Any(e => e.AutomationId == "sr5-local-play-overview"
                    || e.AutomationId == "sr5-local-play-all-actions"),
                    "Opening published working Play controls before current ownership was admitted.");
                using var canceledLifetime = new CancellationTokenSource();
                var canceledWait = replacementView.WaitForReadToDrainAsync(canceledLifetime.Token);
                canceledLifetime.Cancel();
                bool canceled = false;
                try { await canceledWait.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (OperationCanceledException) when (canceledLifetime.IsCancellationRequested) { canceled = true; }
                Require(canceled && !first.Release.IsSet && !hotReturn.IsCompleted && projections == initialProjections,
                    "Canceling one waiter released the reader or admitted the current appearance.");
                session.BeforeProjection = () =>
                {
                    Require(Field(injuries, "_monitor") is null, "Canceled old injury result was published.");
                    Interlocked.Increment(ref projections);
                    return Task.CompletedTask;
                };
                first.Release.Set();
                first.Deliver.TrySetResult();
                Progress("released saved-injury observation; joining hot appearance");
                await replacementDrain.WaitAsync(TimeSpan.FromSeconds(5));
                await hotReturn.WaitAsync(TimeSpan.FromSeconds(45));
                await Until(() => !(bool)Field(injuries, "_loading")!);
                if (initialEdge)
                {
                    Require(EdgeCard() && projections == 0 && observation.ConditionReads == 2
                        && Field(injuries, "_monitor") is not null,
                        "Same-owner return must reload the Edge card and one fresh injury read.");
                    session.BeforeProjection = () => { Interlocked.Increment(ref projections); return Task.CompletedTask; };
                    using var openingProjection = new HotReentryReadDelay();
                    projectionObservation.Next = openingProjection;
                    string openingLedger = Ledger();
                    string openingWorkspace = WorkspaceBytes();
                    var openingWorkspaceFiles = OpeningWorkspaceFiles();
                    var continuation = (IWorkspaceContinuationReadCapability)store;
                    var openingTarget = continuation.ReadContinuationStorageTarget(owner.Owner, new(workspace));
                    Require(openingTarget.Success && openingTarget.Value is not null,
                        "Opening Play requires the actual local storage target.");
                    var beforeTarget = openingTarget.Value!;
                    var openAll = IssuedElements(play).OfType<Button>()
                        .Single(b => b.AutomationId == "sr5-local-play-open-all-actions");
                    Require(openAll.IsEnabled && openAll.IsVisible, "Open all Play actions must be available.");
                    var openingActions = ui.BeginAsyncVoid(() => ((IButtonController)openAll).SendClicked());
                    try
                    {
                        await openingProjection.Held.Task.WaitAsync(TimeSpan.FromSeconds(30));
                        Require(!openingProjection.Release.IsSet && !openingActions.IsCompleted && projections == 1,
                            "Open all Play actions must hold exactly one real projection.");
                        Require(IssuedElements(play).OfType<Label>().Any(label =>
                            (label.AutomationId is "sr5-table-opening-status" or "sr5-local-play-progress")
                            && label.IsVisible && label.Text?.StartsWith(
                                Sr5CareerFlowStrings.Text("Reading runner rules…"), StringComparison.Ordinal) == true)
                            && IssuedElements(play).OfType<Button>().Any(button =>
                                button.AutomationId == "sr5-local-play-early-edge-review" && button.IsVisible && button.IsEnabled),
                            "The held projection must show Reading runner rules progress with early Edge review available.");
                    }
                    finally
                    {
                        projectionObservation.Next = null;
                        openingProjection.Release.Set();
                        openingProjection.Deliver.TrySetResult();
                        await JoinIssuedPageAsync(openingActions);
                        await ui.DrainDispatchedAsyncVoidAsync();
                    }
                    await Until(() => !(bool)Field(injuries, "_loading")!);
                    int openingRequestCount = session.Requests.Count;
                    string openingLedgerAfter = Ledger();
                    string openingWorkspaceAfter = WorkspaceBytes();
                    var openingWorkspaceFilesAfter = OpeningWorkspaceFiles();
                    var openedTarget = continuation.ReadContinuationStorageTarget(owner.Owner, new(workspace));
                    Require(openedTarget.Success && openedTarget.Value is not null
                        && account.Owner.Capture() == owner,
                        "Opening Play lost its owner or local storage target.");
                    var afterTarget = openedTarget.Value!;
                    bool noOpeningRequests = openingRequestCount == 0;
                    bool openingLedgerUnchanged = openingLedgerAfter == openingLedger;
                    bool openingWorkspaceTextUnchanged = openingWorkspaceAfter == openingWorkspace;
                    var openingFileChanges = CompareOpeningWorkspaceFiles(openingWorkspaceFiles, openingWorkspaceFilesAfter);
                    bool openingFileNamesUnchanged = openingFileChanges.Added == 0 && openingFileChanges.Removed == 0;
                    bool openingFileBytesUnchanged = openingFileChanges.Changed == 0;
                    bool initialCapture = false;
                    if (!restoredFixture && openingFileNamesUnchanged && openingFileChanges.Changed == 1
                        && beforeTarget.OwnerId == owner.Owner.NormalizedValue
                        && beforeTarget.WorkspaceId == new CharacterWorkspaceId(workspace)
                        && continuation.IsLocalCaptureSuccessor(owner.Owner, beforeTarget, afterTarget))
                    {
                        var changedFile = openingWorkspaceFiles.Single(file =>
                            !file.Value.AsSpan().SequenceEqual(openingWorkspaceFilesAfter[file.Key]));
                        initialCapture = IsInitialPlayCaptureDelta(changedFile.Value, openingWorkspaceFilesAfter[changedFile.Key],
                            beforeTarget, afterTarget);
                        if (initialCapture)
                            VerifyInitialPlayCaptureDeltaGuards(changedFile.Value, openingWorkspaceFilesAfter[changedFile.Key],
                                beforeTarget, afterTarget);
                    }
                    long openingLedgerLengthDelta = (long)openingLedgerAfter.Length - openingLedger.Length;
                    long openingWorkspaceTextLengthDelta = (long)openingWorkspaceAfter.Length - openingWorkspace.Length;
                    string openingFileDiagnostic = $"added={openingFileChanges.Added}, removed={openingFileChanges.Removed}, "
                        + $"changed={openingFileChanges.Changed}, byteLengthDelta={openingFileChanges.LengthDelta}";
                    Require(noOpeningRequests,
                        "Opening all Play actions issued a patch request.");
                    Require(openingLedgerUnchanged,
                        $"Open all Play actions changed ledger serialization (lengthDelta={openingLedgerLengthDelta}).");
                    Require(openingWorkspaceTextUnchanged || initialCapture,
                        $"Open all Play actions changed WorkspaceBytes text (lengthDelta={openingWorkspaceTextLengthDelta}, {openingFileDiagnostic}).");
                    Require(openingFileNamesUnchanged,
                        $"Open all Play actions changed the top-level workspace JSON filename set ({openingFileDiagnostic}).");
                    Require(openingFileBytesUnchanged || initialCapture,
                        $"Open all Play actions changed underlying workspace JSON bytes ({openingFileDiagnostic}).");
                    Progress(initialCapture
                        ? "Opening Play: one authenticated initial source capture; exact record delta checked"
                        : "Opening Play: workspace bytes unchanged");
                }
                Require(CurrentFrame() && projections == initialProjections + 1 && account.Owner.Capture() == owner,
                    "Same-owner return did not load exactly one current projection after draining.");
                Require(Field(injuries, "_monitor") is not null
                    && IssuedElements(play).Any(e => e.AutomationId == "sr5-after-run-injuries-physical"),
                    "Fresh current saved injuries did not render after returning.");
                Progress("quick return: canceled waiter retires independently; return renders current frame and injuries");
                Require(await account.Owner.RunReadAsync(owner, SavedWithSources, default) == savedBefore,
                    "First entry or hot return changed saved character bytes.");

                // Inline details and the compact/expanded switch use synchronous
                // handlers. Navigation above must still enter an async page callback.
                async Task TapInline(string id)
                {
                    var button = IssuedElements(play).OfType<Button>().Single(b => b.AutomationId == id);
                    Require(button.IsEnabled && button.IsVisible, "Inline control unavailable: " + id);
                    ((IButtonController)button).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                if (initialEdge)
                {
                    Require(IssuedElements(play).Any(e => e.AutomationId == "sr5-local-play-note"),
                        "The explicit Open all Play actions command must expand Play.");
                    await TapInline("sr5-local-play-all-actions");
                }

                // Exercise the real managed panel after admission. Reviewing a
                // source pool and expanding controls must remain read-only.
                var compactFrame = Presenter().Screen.Frame!;
                string compactLedger = Ledger();
                string compactWorkspace = WorkspaceBytes();
                Require(IssuedElements(play).Count(e => e.AutomationId == "sr5-local-play-overview") == 1
                    && !IssuedElements(play).Any(e => e.AutomationId == "sr5-local-play-note"),
                    "Current Play must open with one compact overview and retain notes behind expansion.");
                foreach (var action in compactFrame.Actions.Where(a => a.Id is "edge-spend" or "edge-restore"))
                    Require(IssuedElements(play).OfType<Button>().Count(b => b.AutomationId == "sr5-local-play-" + action.Id) == 1,
                        "Compact Play lost an existing Edge action or duplicated its control: " + action.Id);
                foreach (string id in new[] { "physical", "stun", "edge" })
                {
                    var tracker = compactFrame.Snapshot.Trackers.Single(t => t.Definition.TrackerId == id);
                    var label = IssuedElements(play).OfType<Label>()
                        .Single(e => e.AutomationId == "sr5-local-play-overview-" + id);
                    Require(label.IsVisible && label.Text == Sr5LocalPlayPanel.TrackerText(tracker,
                        compactFrame.Snapshot.Play!.Condition5412?.Current),
                        "Compact Play did not preserve the current tracker and physical/overflow split: " + id);
                }
                Require(compactFrame.Snapshot.Play!.Weapons.Count == 0
                    && Field(panel, "_quickWeapons") is null
                    && Field(panel, "_quickWeaponsContext") is null
                    && Field(panel, "_equipmentLifetime") is null && ((Task)Field(panel, "_equipmentRead")!).IsCompleted
                    && IssuedElements(play).OfType<Label>().Single(e =>
                        e.AutomationId == "sr5-local-play-overview-ammo-unavailable").IsVisible
                    && !IssuedElements(play).Any(e => e.AutomationId == "sr5-local-play-overview-no-ammo"
                        || e.AutomationId?.StartsWith("sr5-local-play-overview-ammo-", StringComparison.Ordinal) == true
                            && e.AutomationId != "sr5-local-play-overview-ammo-unavailable"),
                    "Unrequested equipment must remain unavailable without inventing an empty inventory or ammunition totals.");
                Require(observation.SnapshotReads == 0, "Opening Play must not request the optional equipment snapshot.");
                await Click(play, "sr5-local-play-equipment-load");
                Require(observation.SnapshotReads == 1 && observation.ScopedSnapshotReads == 1
                    && !display.SupportsCurrentWeaponsSnapshot,
                    "The explicit load must request one owner-bound snapshot and retire its observation.");
                Require(ReferenceEquals(Presenter().Screen.Frame, compactFrame) && Presenter().IsCurrent(compactFrame)
                    && Field(panel, "_quickWeapons") is CharacterWeaponsSection { Weapons.Count: 0 }
                    && Equals(Field(panel, "_quickWeaponsContext"), compactFrame.Context)
                    && Field(panel, "_equipmentLifetime") is null && ((Task)Field(panel, "_equipmentRead")!).IsCompleted
                    && IssuedElements(play).Count(e => e.AutomationId == "sr5-local-play-overview-no-ammo") == 1
                    && !IssuedElements(play).Any(e => e.AutomationId?.StartsWith(
                        "sr5-local-play-overview-ammo-", StringComparison.Ordinal) == true)
                    && Ledger() == compactLedger && WorkspaceBytes() == compactWorkspace,
                    "The explicit equipment read must join with a current empty inventory, no ammunition totals and unchanged saved bytes/ledger.");
                var pools = IssuedElements(play).OfType<Button>()
                    .Where(e => e.AutomationId?.StartsWith("sr5-local-play-overview-pool-", StringComparison.Ordinal) == true).ToArray();
                Require(pools.Length is > 0 and <= 4 && pools.All(p => p.MinimumHeightRequest >= 48),
                    "The real fixture must expose a bounded set of usable pool review targets.");
                var poolFacts = compactFrame.Snapshot.Play.Derived.Skills
                    .Where(s => compactFrame.Snapshot.Play.Derived.UnavailableReason is null
                        && s.UnavailableReason is null && s.DicePool is not null).ToArray();
                Require(pools.All(p => poolFacts.Any(s => p.Text == Sr5LocalPlayDisplayText.SkillPool(s, null))),
                    "Compact pool totals were not supplied by the admitted Core projection.");
                var firstDetail = IssuedElements(play).OfType<Label>()
                    .Single(e => e.AutomationId == pools[0].AutomationId + "-detail");
                Require(!firstDetail.IsVisible, "A pool breakdown expanded before a tap.");
                await TapInline(pools[0].AutomationId!);
                Require(firstDetail.IsVisible && firstDetail.Text.Contains("\n\n", StringComparison.Ordinal),
                    "Tapping the actual pool did not reveal inline source detail.");
                var firstFact = poolFacts.First(s => pools[0].Text == Sr5LocalPlayDisplayText.SkillPool(s, null));
                var attributes = compactFrame.Snapshot.Play.Derived.Attributes
                    .Where(a => a.Name == firstFact.Attribute).ToArray();
                Require(firstDetail.Text.Contains(Sr5QuickActionsText.Format(
                    "Effective skill rating: {0}; attribute {1}: {2}.",
                    firstFact.EffectiveRating?.ToString() ?? Sr5QuickActionsText.Text("Unavailable"), firstFact.Attribute,
                    attributes.Length == 1 ? attributes[0].Total.ToString() : Sr5QuickActionsText.Text("Unavailable")), StringComparison.Ordinal)
                    && firstDetail.Text.Contains(PhoneStrings.Get(
                        "PlayPanel.Specialization applicability and amendment contributions are not itemized for this pool.",
                        "Specialization applicability and amendment contributions are not itemized for this pool."), StringComparison.Ordinal),
                    "Pool review lost typed source terms or implied unavailable attribution.");
                if (pools.Length > 1)
                {
                    await TapInline(pools[1].AutomationId!);
                    Require(!firstDetail.IsVisible, "Opening another pool left an unbounded set of breakdowns expanded.");
                    await TapInline(pools[1].AutomationId!);
                }
                else await TapInline(pools[0].AutomationId!);
                var stalePool = pools[0];
                await TapInline("sr5-local-play-all-actions");
                Require(IssuedElements(play).Any(e => e.AutomationId == "sr5-local-play-note")
                    && IssuedElements(play).OfType<Button>().Any(e => e.AutomationId == "sr5-quick-perception-pin"),
                    "Expanding Play lost existing actions or favorite controls.");
                var scopedIds = IssuedElements(play).Where(e => e.AutomationId?.StartsWith("sr5-local-play-", StringComparison.Ordinal) == true
                    || e.AutomationId?.StartsWith("sr5-quick-", StringComparison.Ordinal) == true).Select(e => e.AutomationId).ToArray();
                Require(scopedIds.Distinct(StringComparer.Ordinal).Count() == scopedIds.Length,
                    "Expanded Play duplicated an action or automation identity.");
                ((IButtonController)stalePool).SendClicked();
                Require(!firstDetail.IsVisible, "A retired pool control changed its stale view.");
                var staleExpansion = IssuedElements(play).OfType<Button>()
                    .Single(e => e.AutomationId == "sr5-local-play-all-actions");
                await TapInline("sr5-local-play-all-actions");
                ((IButtonController)staleExpansion).SendClicked();
                Require(!IssuedElements(play).Any(e => e.AutomationId == "sr5-local-play-note")
                    && ReferenceEquals(Presenter().Screen.Frame, compactFrame)
                    && Ledger() == compactLedger && WorkspaceBytes() == compactWorkspace,
                    "Read-only working Play interaction changed source data or admitted a retired expansion control.");
                Progress("working Play: bounded current trackers/ammo/pools, inline source review, expansion and stale controls");

                // Same runner, revision and epoch. Reload still replaces the frame,
                // so the previous explicit empty equipment result must disappear.
                int beforeManualReload = projections;
                var beforeReloadEpoch = Field(panel, "_quickObservationEpoch");
                await Click(play, "sr5-local-play-reload");
                await Until(() => !(bool)Field(injuries, "_loading")!);
                Require(projections == beforeManualReload + 1 && CurrentFrame()
                    && Presenter().Screen.Frame is { } refreshedFrame && !ReferenceEquals(refreshedFrame, compactFrame)
                    && refreshedFrame.Context == compactFrame.Context
                    && Equals(beforeReloadEpoch, runtime.Coordinator.EquipmentWorkspaceEpoch)
                    && observation.SnapshotReads == 1 && Field(panel, "_quickWeapons") is null
                    && Field(panel, "_quickWeaponsContext") is null && Field(panel, "_quickObservationEpoch") is null
                    && IssuedElements(play).OfType<Label>().Single(e =>
                        e.AutomationId == "sr5-local-play-overview-ammo-unavailable").IsVisible
                    && !IssuedElements(play).Any(e => e.AutomationId == "sr5-local-play-overview-no-ammo")
                    && Ledger() == compactLedger && WorkspaceBytes() == compactWorkspace,
                    "Reload retained retired equipment, read it without a tap, or changed saved data.");
                Progress("manual reload retires equipment on the same runner without an extra equipment read");

                // Use the real favorite control, then hold full projection at
                // its client boundary. The opening must already contain one
                // completed, read-only observation, never a competing reader.
                // Pinning is a synchronous preference edit.
                async Task TogglePerceptionPin(bool expected)
                {
                    var pin = IssuedElements(play).OfType<Button>().Single(b => b.AutomationId == "sr5-quick-perception-pin");
                    Require(pin.IsVisible && pin.IsEnabled && ReferenceEquals(navigation.CurrentPage, play)
                        && ReferenceEquals(play.GetParentWindow(), application.Window), "Perception pin is unavailable.");
                    ((IButtonController)pin).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(IssuedElements(play).OfType<Button>().Any(b => b.AutomationId == "sr5-quick-perception-why"
                        && b.IsVisible && b.IsEnabled) == expected, "The favorite must follow the pin selection.");
                }
                await TogglePerceptionPin(true);
                var favoriteStore = (Sr5QuickActionStore)Field(panel, "_quickFavorites")!;
                var pinnedFavorite = favoriteStore.Read(Presenter().Screen.Frame!.Context);
                await TapInline("sr5-local-play-all-actions");
                await TapInline("sr5-local-play-all-actions");
                Require(favoriteStore.Read(Presenter().Screen.Frame!.Context) == pinnedFavorite
                    && IssuedElements(play).OfType<Button>().Count(b => b.AutomationId == "sr5-quick-perception-why") == 1
                    && IssuedElements(play).OfType<Button>().Count(b => b.AutomationId == "sr5-quick-perception-roll") == 1,
                    "Expanding and collapsing Play lost or duplicated the pinned favorite's existing actions.");
                int readsBeforePinned = observation.ConditionReads;
                int observationsBeforePinned = observation.OpeningObservations;
                object? openingMonitor = null;
                var checkedPreview = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                session.BeforeProjection = async () =>
                {
                    Interlocked.Increment(ref projections);
                    Require(play.Dispatcher.Dispatch(async () =>
                    {
                        try
                        {
                            openingMonitor = Field(injuries, "_monitor");
                            Require(panel.CanDisplayOpeningSavedDamage && !panel.CanRefreshSavedDamage
                                && !panel.CanReviewSavedDamage && openingMonitor is not null
                                && !(bool)Field(injuries, "_loading")!,
                                observation.OpeningFailure ?? "Pinned opening reached projection before its completed injury observation.");
                            Require(observation.ConditionReads == readsBeforePinned + 1,
                                "Pinned opening duplicated the condition observation.");
                            Require(observation.OpeningObservations == observationsBeforePinned + 1
                                && observation.ActiveOpenings == 0
                                && observation.OpeningReads.SequenceEqual(new[]
                                    {
                                        "workspace", // Opening eligibility.
                                        "condition",
                                        // ReadWorkspaceAuthorityAsync compares two live snapshots
                                        // on each side of the condition section.
                                        "workspace", "workspace", "section", "workspace", "workspace",
                                        "workspace" // Eligibility must still match.
                                    }),
                                "The opening must retain every serial live read inside one retired outer observation.");
                            Require(injuries.Children.OfType<Label>().Count(label => label.AutomationId is
                                    "sr5-after-run-injuries-physical" or "sr5-after-run-injuries-stun") == 2
                                && !injuries.Children.OfType<Button>().Any(),
                                "Opening injuries must show both saved tracks with no correction, recovery or retry inputs.");
                            Require(account.Owner.TryAcquire(owner, out var previewLease),
                                "Opening observation retained its lease into full projection.");
                            previewLease!.Dispose();
                            injuries.Refresh();
                            panel.Render();
                            Require(ReferenceEquals(openingMonitor, Field(injuries, "_monitor"))
                                && observation.ConditionReads == readsBeforePinned + 1,
                                "An opening repaint replaced the observation or started a competing read.");
                            using var releaseLease = new ManualResetEventSlim();
                            var heldLease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                            var leasedRead = account.Owner.RunReadAsync(owner, () =>
                            {
                                Require(account.Owner.TryAcquire(owner, out var lease), "Projection fixture lease unavailable.");
                                using (lease)
                                {
                                    heldLease.TrySetResult();
                                    Require(releaseLease.Wait(TimeSpan.FromSeconds(5)),
                                        "Opening repaint or clock waited for the live projection lease.");
                                }
                                return true;
                            }, default);
                            try
                            {
                                await heldLease.Task.WaitAsync(TimeSpan.FromSeconds(5));
                                Require(panel.CanDisplayOpeningSavedDamage, "Projection lease hid the current preview.");
                                injuries.Refresh();
                                panel.Render();
                                if (Field(play, "_openingFeedback") is { } feedback)
                                    feedback.GetType().GetMethod("Tick", BindingFlags.Instance | BindingFlags.NonPublic)!
                                        .Invoke(feedback, [null, EventArgs.Empty]);
                                Require(ReferenceEquals(openingMonitor, Field(injuries, "_monitor"))
                                    && observation.ConditionReads == readsBeforePinned + 1,
                                    "Projection-time repaint changed the saved observation.");
                            }
                            finally { releaseLease.Set(); await leasedRead; }
                            checkedPreview.TrySetResult();
                        }
                        catch (Exception error) { checkedPreview.TrySetException(error); }
                    }), "Pinned preview assertion could not reach the UI dispatcher.");
                    await checkedPreview.Task.WaitAsync(TimeSpan.FromSeconds(10));
                };
                Leave();
                Require(Field(injuries, "_monitor") is null && injuries.Children.Count == 0,
                    "Back retained saved injuries or their old controls.");
                await Return().WaitAsync(TimeSpan.FromSeconds(45));
                await Until(() => !(bool)Field(injuries, "_loading")!);
                // Presenter failures are represented on Screen. Keep the original assertion from
                // the callback so a failed preview cannot be mistaken for a second read.
                Require(checkedPreview.Task.IsCompleted, "Pinned return never reached the full projection callback.");
                await checkedPreview.Task;
                Progress($"Pinned return current={CurrentFrame()}, retained={ReferenceEquals(openingMonitor, Field(injuries, "_monitor"))}, reads={observation.ConditionReads - readsBeforePinned}");
                Require(CurrentFrame() && ReferenceEquals(openingMonitor, Field(injuries, "_monitor"))
                    && observation.ConditionReads == readsBeforePinned + 1,
                    "Current full Play did not reuse its one fenced opening observation.");
                Require(IssuedElements(play).OfType<Button>().Any(button => button.AutomationId == "sr5-quick-perception-why"
                        && button.IsEnabled) && panel.CanReviewSavedDamage,
                    "Pinned quick actions or the ordinary injury gates were lost after projection.");

                var host = (ISr5QuickDiceHost)play;
                var tableContent = play.Content;
                int readsBeforeDice = observation.ConditionReads;
                var dice = new Label { Text = "7 dice" };
                Require(host.TryShowDiceResult(dice, () => host.HideDiceResult(dice, true))
                    && ReferenceEquals(dice, play.Content)
                    && !host.TryShowDiceResult(new Label(), () => { }), "Table did not own exactly one result.");
                Require((bool)play.GetType().GetMethod("OnBackButtonPressed", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(play, null)! && ReferenceEquals(play.Content, tableContent) && CurrentFrame()
                    && observation.ConditionReads == readsBeforeDice && ReferenceEquals(openingMonitor, Field(injuries, "_monitor")),
                    "Closing dice lost the table or restarted runner admission.");

                // Unsupported clients keep the existing three-read path. A
                // declined or failed outer scope must retire even a successful
                // inner display before ordinary full Play admission proceeds.
                async Task CheckOpeningScopeAsync(bool nested = true, bool skip = false,
                    bool decline = false, bool fail = false)
                {
                    observation.Nested = nested;
                    observation.SkipOpening = skip;
                    observation.DeclineOpening = decline;
                    observation.FailOpening = fail;
                    Require(((IOwnerBoundWorkspaceDisplayObservationClient)display).SupportsNestedDisplayObservations == nested,
                        "The coordinator must see the installed observer's actual nested observation capability.");
                    int reads = observation.ConditionReads;
                    int scopes = observation.OpeningObservations;
                    bool previewExpected = !skip && !decline && !fail;
                    var checkedScope = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    session.BeforeProjection = () =>
                    {
                        Interlocked.Increment(ref projections);
                        Require(play.Dispatcher.Dispatch(() =>
                        {
                            try
                            {
                                Require(panel.CanDisplayOpeningSavedDamage == previewExpected
                                    && (Field(injuries, "_monitor") is not null) == previewExpected,
                                    "The outer observation's outcome did not retire or retain its own preview.");
                                Require(observation.OpeningObservations == scopes + (nested ? 1 : 0)
                                    && observation.ActiveOpenings == 0
                                    && observation.ConditionReads == reads + (skip ? 0 : 1),
                                    "Opening fallback changed the read count or leaked a display observation into Play.");
                                checkedScope.TrySetResult();
                            }
                            catch (Exception error) { checkedScope.TrySetException(error); }
                        }), "Opening-scope assertion could not reach the UI dispatcher.");
                        return checkedScope.Task;
                    };
                    try
                    {
                        Leave();
                        await Return().WaitAsync(TimeSpan.FromSeconds(45));
                        Require(checkedScope.Task.IsCompleted, "Opening-scope fallback blocked full projection.");
                        await checkedScope.Task;
                        await Until(() => !(bool)Field(injuries, "_loading")!);
                        Require(CurrentFrame() && Field(injuries, "_monitor") is not null
                            && observation.ConditionReads == reads + (previewExpected || skip ? 1 : 2),
                            "Full Play did not retain the accepted preview or perform its ordinary fallback read.");
                    }
                    finally
                    {
                        observation.Nested = true;
                        observation.SkipOpening = observation.DeclineOpening = observation.FailOpening = false;
                    }
                }
                Progress("Opening with a client without nested display observations");
                await CheckOpeningScopeAsync(nested: false);
                await CheckOpeningScopeAsync(skip: true);
                await CheckOpeningScopeAsync(decline: true);
                await CheckOpeningScopeAsync(fail: true);

                // Hold the real outer callback after its nested condition read
                // has drained. A canceled appearance must not admit a replacement
                // until this scope retires, or clear the replacement's preview.
                Progress("Fallback observations finished. Starting overlapping appearances.");
                var outerHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseOuter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                observation.AfterOpeningRead = async () =>
                {
                    outerHeld.TrySetResult();
                    await releaseOuter.Task.WaitAsync(TimeSpan.FromSeconds(30));
                };
                int projectionsBeforeOuter = projections;
                int readsBeforeOuter = observation.ConditionReads;
                var checkedReplacement = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                session.BeforeProjection = () =>
                {
                    Interlocked.Increment(ref projections);
                    Require(play.Dispatcher.Dispatch(() =>
                    {
                        try
                        {
                            Require(panel.CanDisplayOpeningSavedDamage && Field(injuries, "_monitor") is not null
                                && observation.ActiveOpenings == 0 && observation.ConditionReads == readsBeforeOuter + 2,
                                "Late outer completion cleared or replaced the new appearance's preview.");
                            checkedReplacement.TrySetResult();
                        }
                        catch (Exception error) { checkedReplacement.TrySetException(error); }
                    }), "Replacement-preview assertion could not reach the UI dispatcher.");
                    return checkedReplacement.Task;
                };
                Leave();
                var lateOpening = Return();
                try
                {
                    await outerHeld.Task.WaitAsync(TimeSpan.FromSeconds(30));
                    Require(!(bool)Field(injuries, "_loading")! && Field(injuries, "_monitor") is not null,
                        "The outer-delay fixture did not complete its real nested injury read.");
                    var outerDrain = injuries.WaitForReadToDrainAsync(default);
                    Require(!outerDrain.IsCompleted, "The drain forgot the still-active outer observation.");
                    Leave();
                    // BeginAsyncVoid owns one join for all outstanding async-void
                    // callbacks. Dispatch the replacement on the same pump while
                    // the canceled appearance still owns its observation.
                    int starts = ui.AsyncVoidStarts;
                    IssuedPageLifecycle(play, "OnAppearing");
                    Require(ui.AsyncVoidStarts > starts, "Replacement appearance did not start.");
                    await Until(() => (bool)Field(panel, "_openingPlay")!);
                    Require(!lateOpening.IsCompleted && projections == projectionsBeforeOuter
                        && Field(injuries, "_monitor") is null,
                        "A new appearance crossed the canceled outer observation or retained its tracks.");
                    using var canceledOuterWait = new CancellationTokenSource();
                    var wait = injuries.WaitForReadToDrainAsync(canceledOuterWait.Token);
                    canceledOuterWait.Cancel();
                    bool canceledOuter = false;
                    try { await wait; }
                    catch (OperationCanceledException) when (canceledOuterWait.IsCancellationRequested) { canceledOuter = true; }
                    Require(canceledOuter && !outerDrain.IsCompleted && !lateOpening.IsCompleted,
                        "Canceling an outer-observation waiter retired the actual observation.");
                    releaseOuter.TrySetResult();
                    await outerDrain.WaitAsync(TimeSpan.FromSeconds(5));
                    await lateOpening.WaitAsync(TimeSpan.FromSeconds(45));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(checkedReplacement.Task.IsCompleted, "Replacement never reached full projection.");
                    await checkedReplacement.Task;
                    Require(CurrentFrame() && projections == projectionsBeforeOuter + 1
                        && Field(injuries, "_monitor") is not null,
                        "Late outer completion changed the replacement's final frame or injuries.");
                }
                finally { releaseOuter.TrySetResult(); observation.AfterOpeningRead = null; }

                Progress("Replacement appearance joined.");
                // Fault injection affects preview inspection only; full Play
                // keeps its real Core store and original recovery behavior.
                var storeField = typeof(RunnerSessionCoordinator).GetField("_rccPlayStore", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var previewStore = new HotReentryPreviewJournal((ISessionPlayStore)storeField.GetValue(runtime.Coordinator)!);
                var previewContext = runtime.Coordinator.CaptureLocalPlayContext(panel.AdmissionGeneration)!;
                var originalOrigin = ledger.Inspect(owner.Owner, workspace, reader => reader!.ReadOrigin())!;
                Require(originalOrigin is not null, "The full projection must have created an origin for the pinned regression.");
                storeField.SetValue(runtime.Coordinator, previewStore);
                try
                {
                    async Task CheckPreviewAsync(bool eligible, int workspaceReads, int inspections, string failure,
                        CancellationToken token = default)
                    {
                        int beforeWorkspace = observation.WorkspaceReads;
                        int beforeInspection = previewStore.Inspections;
                        var result = await runtime.Coordinator.ReadOpeningSavedDamageEligibilityAsync(previewContext, token);
                        Require((result is not null) == eligible
                            && observation.WorkspaceReads == beforeWorkspace + workspaceReads
                            && previewStore.Inspections == beforeInspection + inspections, failure);
                    }
                    // Damage a separate synthetic journal only. Neither display
                    // shortcut may recover, repair or ignore an unreadable intent.
                    var journalField = typeof(RunnerSessionCoordinator).GetField("_localPlayJournal",
                        BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var actualJournal = journalField.GetValue(runtime.Coordinator);
                    Require(actualJournal is Sr5LocalPlayJournal, "The fixture needs real pending-request storage.");
                    var isolatedRoot = Path.Combine(output, "isolated-damaged-play-" + Guid.NewGuid().ToString("N"));
                    var isolatedJournal = new Sr5LocalPlayJournal(isolatedRoot);
                    var snap = compactFrame.Snapshot;
                    var actor = owner.Owner.NormalizedValue;
                    var note = new SessionPatchRequest(snap.OverlayId, snap.BaseCharacterVersion,
                        [new("fixture-note", snap.OverlayId, snap.BaseCharacterVersion, "fixture", actor, 1,
                            SessionEventTypes.NoteAppend, new Dictionary<string, Chummer.Contracts.Rulesets.RulesetCapabilityValue>(),
                            DateTimeOffset.UnixEpoch)]) { OperationId = Guid.NewGuid().ToString("N") };
                    var corruptIntent = isolatedJournal.Prepare(actor, workspace, note);
                    var file = Directory.GetFiles(isolatedRoot, "*.intent.json", SearchOption.AllDirectories).Single();
                    var damaged = JsonSerializer.SerializeToUtf8Bytes(corruptIntent with { RequestSha256 = "damaged" });
                    File.WriteAllBytes(file, damaged);
                    int recoveries = session.Recoveries.Count;
                    journalField.SetValue(runtime.Coordinator, isolatedJournal);
                    try
                    {
                        await CheckPreviewAsync(false, 0, 0, "A damaged intent admitted a saved-injury preview.");
                        Require(await runtime.Coordinator.ReadInitialPlayEdgeAsync(previewContext, default) is null,
                            "A damaged intent admitted the compact Edge card.");
                        Require(damaged.SequenceEqual(File.ReadAllBytes(file)) && session.Recoveries.Count == recoveries
                            && Directory.GetFiles(isolatedRoot, "*.result.json", SearchOption.AllDirectories).Length == 0,
                            "Preview changed or attempted to settle a damaged intent.");
                    }
                    finally { journalField.SetValue(runtime.Coordinator, actualJournal); }
                    await CheckPreviewAsync(true, 1, 2,
                        "An absent origin must allow the real saved-workspace preview without creating an origin.");
                    previewStore.Origin = originalOrigin;
                    await CheckPreviewAsync(true, 1, 2,
                        "An exact unused origin must retain the real workspace read and final journal inspection.");
                    var binding = originalOrigin.Authority.Binding;
                    var priorVersion = binding.Version with
                    {
                        VersionId = (previewContext.Revision - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    };
                    foreach (var mismatch in new[]
                    {
                        binding with { OwnerId = "another-owner" },
                        binding with { Version = binding.Version with { CharacterId = "another-runner" } },
                        binding with { Version = priorVersion },
                        binding with { Version = binding.Version with { RulesetId = "sr6" } },
                        binding with { Version = binding.Version with { RuntimeFingerprint = "another-runtime" } }
                    })
                    {
                        previewStore.Origin = originalOrigin with { Authority = originalOrigin.Authority with { Binding = mismatch } };
                        await CheckPreviewAsync(false, 0, 1,
                            "A known mismatched origin must be rejected before the full workspace read.");
                    }
                    previewStore.Origin = originalOrigin with { Authority = originalOrigin.Authority with { Binding = null! } };
                    await CheckPreviewAsync(false, 0, 1,
                        "An unbound origin must be rejected before the full workspace read.");
                    var digestMismatch = originalOrigin with
                    {
                        Authority = originalOrigin.Authority with { Binding = binding with { SourceDigest = new string('0', 64) } }
                    };
                    previewStore.Origin = digestMismatch;
                    await CheckPreviewAsync(false, 1, 2,
                        "Matching version metadata must still compare the exact live saved-source digest.");
                    previewStore.Origin = originalOrigin;
                    var intent = new SessionPlayOperation("preview-history", new string('a', 64), "apply",
                        originalOrigin.OverlayId, binding.Version, [], null, DateTimeOffset.UtcNow);
                    foreach (var result in new SessionPlayOperationResult?[]
                    {
                        null,
                        new(intent.OperationId, intent.PayloadDigest, null, null,
                            SessionPlayFailures.Unavailable("unknown-outcome"), DateTimeOffset.UtcNow),
                        new(intent.OperationId, intent.PayloadDigest, Presenter().Screen.Frame!.Snapshot,
                            null, null, DateTimeOffset.UtcNow)
                    })
                    {
                        previewStore.Operations = [new(1, intent, result)];
                        await CheckPreviewAsync(false, 0, 1,
                            "Pending, uncertain or committed history must be rejected before the full workspace read.");
                    }
                    previewStore.Operations = [];
                    foreach (string history in new[] { "condition", "recovery", "calendar", "focus" })
                    {
                        previewStore.OtherHistory = history;
                        await CheckPreviewAsync(false, 0, 1,
                            "Every journal history category must reject the preview before the full workspace read.");
                    }
                    previewStore.OtherHistory = null;
                    // History can appear after the cheap check. It must still
                    // be rejected by the complete inspection after the workspace.
                    foreach (string history in new[] { "operation", "condition", "recovery", "calendar", "focus", "origin", "digest" })
                    {
                        int finalInspection = previewStore.Inspections + 2;
                        previewStore.BeforeInspect = inspection =>
                        {
                            if (inspection != finalInspection) return;
                            if (history == "operation") previewStore.Operations = [new(1, intent, null)];
                            else if (history == "origin") previewStore.Origin = originalOrigin with
                            {
                                Authority = originalOrigin.Authority with { Binding = binding with { Version = priorVersion } }
                            };
                            else if (history == "digest") previewStore.Origin = digestMismatch;
                            else previewStore.OtherHistory = history;
                        };
                        try
                        {
                            await CheckPreviewAsync(false, 1, 2,
                                "The early check must not replace the complete final journal and source fences.");
                        }
                        finally
                        {
                            previewStore.BeforeInspect = null;
                            previewStore.Operations = [];
                            previewStore.OtherHistory = null;
                            previewStore.Origin = originalOrigin;
                        }
                    }
                    using (var canceledPreview = new CancellationTokenSource())
                    {
                        canceledPreview.Cancel();
                        await CheckPreviewAsync(false, 0, 0,
                            "Canceled optional eligibility must not inspect the journal or load a workspace.", canceledPreview.Token);
                    }
                    using (var waitingPreview = new CancellationTokenSource())
                    {
                        Require(account.Owner.TryAcquire(owner, out var heldOwner) && heldOwner is not null,
                            "The cancellation fixture could not hold the current owner lease.");
                        using (heldOwner)
                        {
                            int beforeWorkspace = observation.WorkspaceReads;
                            int beforeInspection = previewStore.Inspections;
                            var waiting = runtime.Coordinator.ReadOpeningSavedDamageEligibilityAsync(previewContext, waitingPreview.Token);
                            Require(!waiting.IsCompleted, "Optional eligibility did not wait for the owner lease.");
                            waitingPreview.Cancel();
                            bool declined = false;
                            try { declined = await waiting.WaitAsync(TimeSpan.FromSeconds(5)) is null; }
                            catch (OperationCanceledException) when (waitingPreview.IsCancellationRequested) { declined = true; }
                            Require(declined && observation.WorkspaceReads == beforeWorkspace
                                && previewStore.Inspections == beforeInspection,
                                "Cancellation must retire a waiting owner-bound read without journal or workspace access.");
                        }
                    }
                    await CheckPreviewAsync(true, 1, 2,
                        "An earlier rejection must not cache eligibility or suppress a new exact preview.");
                    previewStore.Unavailable = true;
                    await CheckPreviewAsync(false, 0, 1,
                        "Unavailable journal inspection must decline the optional preview before reading the workspace.");
                    int beforeUnavailable = observation.ConditionReads;
                    var checkedUnavailable = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    session.BeforeProjection = () =>
                    {
                        Interlocked.Increment(ref projections);
                        Require(play.Dispatcher.Dispatch(() =>
                        {
                            try
                            {
                                Require(!panel.CanDisplayOpeningSavedDamage && Field(injuries, "_monitor") is null
                                    && observation.ConditionReads == beforeUnavailable,
                                    "Unavailable journal inspection still started the optional preview.");
                                checkedUnavailable.TrySetResult();
                            }
                            catch (Exception error) { checkedUnavailable.TrySetException(error); }
                        }), "Unavailable-preview assertion could not reach the UI dispatcher.");
                        return checkedUnavailable.Task;
                    };
                    Leave();
                    await Return().WaitAsync(TimeSpan.FromSeconds(45));
                    Require(checkedUnavailable.Task.IsCompleted, "Unavailable inspection blocked full projection.");
                    await checkedUnavailable.Task;
                    await Until(() => !(bool)Field(injuries, "_loading")!);
                    Require(CurrentFrame() && observation.ConditionReads == beforeUnavailable + 1,
                        "Unavailable preview inspection changed ordinary full Play admission or its injury read.");
                    Require(previewStore.Writes == 0, "The preview attempted to write or recover the session journal.");
                }
                finally { storeField.SetValue(runtime.Coordinator, previewStore.Inner); }

                // Successful values still come from Core. Only mutation custody
                // is isolated here, so no production journal or command is made.
                var previewMutations = Sr5CareerMutationOwnerStore.CreateIsolated();
                using var previewLifetime = new CancellationTokenSource();
                var preview = new Sr5AfterRunInjuriesView(runtime.Coordinator,
                    () => false, action => action(), _ => Task.CompletedTask,
                    mutations: previewMutations, pageLifetime: () => previewLifetime.Token,
                    playtimeEntry: true, playAdmission: () => 1, canRefresh: () => false,
                    openingObservation: () => !previewLifetime.IsCancellationRequested);
                Require(await preview.LoadOpeningAsync(previewLifetime.Token)
                        && Field(preview, "_monitor") is not null,
                    "The isolated opening observation did not read current Core tracks.");
                int readsBeforePending = observation.ConditionReads;
                Require(await preview.LoadOpeningAsync(previewLifetime.Token)
                        && observation.ConditionReads == readsBeforePending,
                    "Repeated opening callbacks duplicated the same current observation.");
                var entry = runtime.Coordinator.CaptureCareerSocialEntry()!;
                var pendingPreview = new Sr5CareerMutationOwner(1, Sr5CareerMutationDomains.PlaytimeDamage,
                    workspace, entry.Runner.OwnerId, Guid.NewGuid(), 2, entry.Runner.ContentRevision, new string('a', 64));
                Require(previewMutations.TryBegin(pendingPreview, () => new(true, false, string.Empty), out _),
                    "The isolated pending-custody fixture could not begin.");
                preview.ReconcileOpeningObservation();
                Require(Field(preview, "_monitor") is null && preview.Children.Count == 0
                        && !await preview.LoadOpeningAsync(previewLifetime.Token)
                        && observation.ConditionReads == readsBeforePending,
                    "Pending custody retained cached tracks or started another opening read.");
                Require(previewMutations.TryComplete(pendingPreview, () => (true, string.Empty), out _),
                    "The isolated custody fixture could not retire.");
                previewLifetime.Cancel();
                preview.Refresh();
                Require(!await preview.LoadOpeningAsync(previewLifetime.Token) && preview.Children.Count == 0
                        && observation.ConditionReads == readsBeforePending,
                    "A canceled opening displayed cached tracks or issued a read.");
                // Hold a real projection result and the real owner lease. The
                // synchronous refresh/Back calls must return before either gate
                // opens. Completion gates, not sleeps, order these regressions.
                async Task VerifyHeldProjectionAsync(bool opening, bool leaveAndReturn, bool reselect = false)
                {
                    using var held = new HotReentryReadDelay();
                    projectionObservation.Next = held;
                    session.BeforeProjection = () => { Interlocked.Increment(ref projections); return Task.CompletedTask; };
                    int beforeProjections = projections;
                    string beforeLedger = Ledger();
                    string beforeWorkspace = WorkspaceBytes();
                    Task pending;
                    Button? retainedReload = null;
                    Button? retainedOpeningBack = null;
                    if (opening)
                    {
                        Leave();
                        pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(play, "OnAppearing"));
                    }
                    else
                    {
                        var reload = IssuedElements(play).OfType<Button>().Single(b => b.AutomationId == "sr5-local-play-reload");
                        retainedReload = reload;
                        pending = ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked());
                    }
                    try
                    {
                        await held.Held.Task.WaitAsync(TimeSpan.FromSeconds(30));
                        var retiredPresenter = Presenter();
                        var readToken = projectionObservation.Token;
                        Require(readToken.CanBeCanceled && !readToken.IsCancellationRequested && !pending.IsCompleted,
                            "Opening and manual reload must pass a live cancellable token to the real projection.");
                        var feedback = Field(play, "_openingFeedback");
                        typeof(Sr5TableWizardPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(play, null);
                        panel.Render();
                        Require(!held.Release.IsSet && !pending.IsCompleted && projections == beforeProjections + 1
                            && !panel.CanRefreshSavedDamage
                            && !IssuedElements(play).Any(e => e.AutomationId == "sr5-local-play-overview")
                            && IssuedElements(play).Any(e => e.AutomationId is "sr5-table-opening-status" or "sr5-local-play-progress"),
                            "A busy refresh must return with progress before the owner lease is released, without admitting controls or another read.");
                        if (opening)
                            Require(feedback is not null && ReferenceEquals(feedback, Field(play, "_openingFeedback")),
                                "A delayed opening refresh retired elapsed feedback.");
                        if (retainedReload is { } duplicateReload)
                        {
                            Require(!duplicateReload.IsEnabled, "An active reload must disable its original button.");
                            _ = ui.AttachAsyncVoid(pending, () => SendRetainedPlayClick(duplicateReload));
                            Require(!pending.IsCompleted && projections == beforeProjections + 1,
                                "A retained reload callback must not start a second projection.");
                        }
                        if (leaveAndReturn)
                        {
                            if (opening)
                            {
                                retainedOpeningBack = IssuedElements(play).OfType<Button>()
                                    .Single(b => b.AutomationId == "sr5-table-opening-back");
                                Require(retainedOpeningBack.IsEnabled && retainedOpeningBack.IsVisible,
                                    "Opening Back must be available while the first projection is held.");
                                _ = ui.AttachAsyncVoid(pending, () => ((IButtonController)retainedOpeningBack).SendClicked());
                                await Until(() => ReferenceEquals(navigation.CurrentPage, playFamily));
                                Require(!held.Release.IsSet && !pending.IsCompleted && projections == beforeProjections + 1,
                                    "Opening Back must return to the original action family before projection release.");
                            }
                            // The managed navigation host can require an explicit disappearance.
                            if (!opening || !readToken.IsCancellationRequested) Leave();
                            Require(readToken.IsCancellationRequested && !pending.IsCompleted,
                                "Back must cancel the read without claiming that its noncooperative producer joined.");
                            if (opening)
                                await navigation.PushAsync(play, animated: false);
                            _ = ui.AttachAsyncVoid(pending, () => IssuedPageLifecycle(play, "OnAppearing"));
                            Require(Field(panel, "_openingPlay") is true && Field(panel, "_admission") is null
                                && Field(panel, "_presenter") is null && !pending.IsCompleted
                                && projections == beforeProjections + 1 && !held.Release.IsSet,
                                "Return must show progress before capture and wait for the retired producer.");
                            if (opening)
                            {
                                _ = ui.AttachAsyncVoid(pending, () => SendRetainedPlayClick(retainedOpeningBack!));
                                await Task.Yield();
                                Require(ReferenceEquals(navigation.CurrentPage, play) && !held.Release.IsSet
                                    && !pending.IsCompleted && projections == beforeProjections + 1,
                                    "A retained opening Back must not pop the next appearance or start another projection.");
                                // Cancel the successor too. Its completion must
                                // retain the original producer in the drain chain.
                                Leave();
                                _ = ui.AttachAsyncVoid(pending, () => IssuedPageLifecycle(play, "OnAppearing"));
                                Require(Field(panel, "_openingPlay") is true && Field(panel, "_admission") is null
                                    && Field(panel, "_presenter") is null && !pending.IsCompleted
                                    && projections == beforeProjections + 1,
                                    "A third appearance must still join the original noncooperative projection.");
                            }
                        }
                        held.Release.Set();
                        await held.LeaseReleased.Task.WaitAsync(TimeSpan.FromSeconds(5));
                        Require(!pending.IsCompleted && projections == beforeProjections + 1,
                            "Releasing the lease must not substitute for joining the late result.");
                        if (leaveAndReturn)
                            Require(Field(panel, "_admission") is null && Field(panel, "_presenter") is null,
                                "A late-result wait must not capture or replace the retired presenter early.");
                        if (reselect)
                        {
                            Require(leaveAndReturn && panel.IsOpeningViewCurrent(),
                                "Waiting Play view did not retain the original selection.");
                            // Exercise the real selection generation even when owner,
                            // workspace ID and revision match again on return.
                            typeof(RunnerSessionCoordinator).GetMethod("AdvanceAfterRunRewardSelection",
                                BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(runtime.Coordinator, null);
                            Require(account.Owner.Capture() == owner && !panel.IsOpeningViewCurrent(),
                                "A same-account reselection kept the previous loading view current.");
                        }
                        held.Deliver.TrySetResult();
                        await JoinIssuedPageAsync(pending);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        if (reselect)
                        {
                            Require(projections == beforeProjections + 1 && Field(panel, "_admission") is null
                                && Field(panel, "_presenter") is null && session.Requests.Count == 0
                                && Ledger() == beforeLedger && WorkspaceBytes() == beforeWorkspace,
                                "A late opening crossed a runner selection or replayed work.");
                            Leave();
                            await Return();
                            await ui.DrainDispatchedAsyncVoidAsync();
                        }
                        Require(CurrentFrame() && projections == beforeProjections + (leaveAndReturn ? 2 : 1)
                            && (leaveAndReturn ? !ReferenceEquals(Presenter(), retiredPresenter) : ReferenceEquals(Presenter(), retiredPresenter))
                            && !IssuedElements(play).Any(e => e.AutomationId is "sr5-table-opening-status" or "sr5-local-play-progress")
                            && session.Requests.Count == 0 && Ledger() == beforeLedger && WorkspaceBytes() == beforeWorkspace,
                            "A joined read must restore one current frame, suppress the retired result and preserve saved bytes without replay.");
                        if (opening)
                            Require(!IssuedElements(play).Any(e => e.AutomationId == "sr5-table-opening-back"),
                                "Opening Back must be gone after full Play admission.");
                    }
                    finally
                    {
                        projectionObservation.Next = null;
                        held.Release.Set();
                        held.Deliver.TrySetResult();
                        await JoinIssuedPageAsync(pending);
                        await ui.DrainDispatchedAsyncVoidAsync();
                    }
                }
                await VerifyHeldProjectionAsync(opening: false, leaveAndReturn: false);
                await VerifyHeldProjectionAsync(opening: false, leaveAndReturn: true);
                await VerifyHeldProjectionAsync(opening: true, leaveAndReturn: true);
                await VerifyHeldProjectionAsync(opening: true, leaveAndReturn: true, reselect: true);
                Progress("busy refresh, cancellable reload and late opening/reload results joined without replay");
                // Reselecting the same runner advances the activation generation.
                // The old injuries view stays bound to its original selection.
                var retiredInjuries = injuries;
                int readsBeforeReselection = observation.ConditionReads;
                var retiredLifetime = (CancellationToken)Field(play, "_playDamageLifetime")!;
                Require(!retiredLifetime.IsCancellationRequested && !(bool)Field(retiredInjuries, "_loading")!,
                    "The stale view must be idle and visible for the selection check.");
                await retiredInjuries.LoadAsync(retiredLifetime).WaitAsync(TimeSpan.FromSeconds(30));
                Require(observation.ConditionReads == readsBeforeReselection
                    && Field(retiredInjuries, "_entry") is null && Field(retiredInjuries, "_monitor") is null,
                    "An old injuries view read or exposed a different runner selection.");

                // Open a new Play page through the same family route. A normal
                // appearance alone cannot rebind the retired injuries view.
                Require(ReferenceEquals(await navigation.PopAsync(false), play), "Play was not the active page.");
                await ui.DrainDispatchedAsyncVoidAsync();
                // The old action family intentionally refuses a new activation too.
                // Return to the runner and issue a new Career navigation entry.
                Require(navigation.CurrentPage is Sr5CareerActionFamilyPage
                    && !IssuedElements(navigation.CurrentPage).OfType<Button>().Any(b =>
                        b.AutomationId == route.AutomationId && b.IsVisible && b.IsEnabled),
                    "A retired action family still offered Play for the new selection.");
                await navigation.PopAsync(false);
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(ReferenceEquals(navigation.CurrentPage, career), "Expected the original Career page.");
                await navigation.PopAsync(false);
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(ReferenceEquals(navigation.CurrentPage, root), "Expected the active runner.");
                await Click(root, "build-sr5-career-wizard");
                await Click(navigation.CurrentPage, family.RouteId);
                await Click(navigation.CurrentPage, route.AutomationId);
                play = (Sr5TableWizardPage)navigation.CurrentPage;
                panel = (Sr5LocalPlayPanel)Field(play, "_durablePlay")!;
                injuries = (Sr5AfterRunInjuriesView)Field(play, "_playDamageEntry")!;
                Require(!ReferenceEquals(injuries, retiredInjuries) && CurrentFrame()
                    && observation.ConditionReads == readsBeforeReselection + 1
                    && Field(injuries, "_monitor") is not null && panel.CanReviewSavedDamage,
                    "Fresh Play did not read the reselected runner's saved injuries exactly once.");
                Progress("Retired injuries refused reselection and fresh Play restored the current monitor");
                await TogglePerceptionPin(false); // Restore the ordinary hot-return case below.
                Require(await account.Owner.RunReadAsync(owner, SavedWithSources, default) == savedBefore,
                    "The read-only pinned preview changed saved runner bytes.");
                int projectionsBeforeOwnerChange = projections;
                string workspaceBeforeOwnerChange = WorkspaceBytes();

                session.BeforeProjection = () => { Interlocked.Increment(ref projections); return Task.CompletedTask; };
                using var changed = new HotReentryReadDelay();
                observation.Next = changed;
                var oldRead = injuries.LoadAsync((CancellationToken)Field(play, "_playDamageLifetime")!);
                try
                {
                    await changed.Held.Task.WaitAsync(TimeSpan.FromSeconds(30));
                    var oldPresenter = Presenter();
                    var oldFrame = oldPresenter.Screen.Frame!;
                    Leave();
                    var changedReturn = Return();
                    await Until(() => (bool)Field(panel, "_openingPlay")!);
                    changed.Release.Set();
                    await changed.LeaseReleased.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    // This is the actual Android account writer, not a forged stamp.
                    await account.LinkAsync("hot-reentry-owner-b", "hot-reentry-grant-b");
                    changed.Deliver.TrySetResult();
                    await oldRead.WaitAsync(TimeSpan.FromSeconds(10));
                    await changedReturn.WaitAsync(TimeSpan.FromSeconds(30));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(account.Owner.Capture() != owner && !oldPresenter.IsCurrent(oldFrame)
                        && Field(injuries, "_monitor") is null && projections == projectionsBeforeOwnerChange,
                        "Changed owner accepted an old injury result or dispatched the waiting projection.");
                    bool leased = account.Owner.TryAcquire(owner, out var staleLease);
                    staleLease?.Dispose();
                    Require(!leased, "Old owner still acquired the actual credential lease.");
                    bool rejected = false;
                    try { await session.Inner.GetLocalCharacterProjectionAsync(owner, workspace, default); }
                    catch (InvalidOperationException) { rejected = true; }
                    Require(rejected, "Real session client accepted a changed-owner projection.");
                    Require(!IssuedElements(play).Any(e => e.AutomationId == "sr5-after-run-injuries-physical"),
                        "Changed-owner page retained the old injury labels.");
                }
                finally { changed.Release.Set(); changed.Deliver.TrySetResult(); }
                Require(session.Requests.Count == 0 && Ledger() == ledgerBefore && WorkspaceBytes() == workspaceBeforeOwnerChange,
                    "Read-only reentry sent a mutation or changed saved runner/session bytes.");
                Require(alerts.All(a => a.Messages.Count == 0), "A page reported an unexpected failure.");
                File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(new
                { passed = true, projections, mutations = session.Requests.Count, firstEntry = true,
                    quickReturn = true, crossViewDrain = true, canceledWait = true, changedOwnerSuppressed = true,
                    busyRefreshResponsive = true, manualReloadCanceled = true, manualReloadRetiresEquipment = true, lateProjectionJoined = true, reselectedRunnerSuppressed = true,
                    retiredInjuriesSuppressed = true, freshInjuriesAdmitted = true,
                    pinnedPreviewBeforeProjection = true, singleObservation = true, readOnlyOpening = true,
                    boundedOpeningScope = true, unsupportedNestedFallback = true, declinedOuterSuppressed = true,
                    failedOuterSuppressed = true, canceledOuterDrained = true, lateOuterSuppressed = true,
                    projectionLeaseRepaint = true, conflictingHistorySuppressed = true, unavailableInspectionFallback = true,
                    pendingPreviewSuppressed = true, canceledPreviewSuppressed = true,
                    savedRunnerUnchanged = true, ledgerUnchanged = true, nativeDeviceTests = 0 }));
                Progress("PASS: changed-owner stale suppression; zero mutations; saved runner and ledger unchanged");
            }
            catch (Exception error)
            {
                Progress(error.ToString());
                throw;
            }
            finally
            {
                first.Release.Set(); first.Deliver.TrySetResult(); Leave();
                foreach (var alert in alerts) alert.Dispose();
            }
        });
    }

    // This checks the record delta only. The caller must independently obtain Core's
    // live, owner-scoped IsLocalCaptureSuccessor proof for these exact observations.
    private static bool IsInitialPlayCaptureDelta(byte[] beforeBytes, byte[] afterBytes,
        WorkspaceContinuationRestoreTarget before, WorkspaceContinuationRestoreTarget after)
    {
        if (!before.Exists || !after.Exists || before.OwnerId != after.OwnerId
            || before.WorkspaceId != after.WorkspaceId || before.SlotGeneration != after.SlotGeneration
            || before.IncarnationId == after.IncarnationId || before.ContentRevision <= 0
            || before.ContentRevision != before.SavedRevision || before.ContentRevision != after.ContentRevision
            || before.SavedRevision != after.SavedRevision) return false;
        try
        {
            var expected = JsonNode.Parse(beforeBytes)!.AsObject();
            var actual = JsonNode.Parse(afterBytes)!.AsObject();
            // The fresh fixture starts as an ordinary local save. An existing retained
            // manifest, imported history, or any other transition must remain byte-identical.
            var history = expected["LocalHistory"]!.AsObject();
            if (expected["RecordSchemaVersion"]?.GetValue<int>() != 4
                || expected.ContainsKey("RetainedRuleSources")
                || expected["Envelope"]?["RulesetId"]?.GetValue<string>() != "sr5"
                || expected["ContentRevision"]?.GetValue<long>() != before.ContentRevision
                || expected["SavedRevision"]?.GetValue<long>() != before.SavedRevision
                || history["IncarnationId"]?.GetValue<string>() != before.IncarnationId
                || history["ImportedThroughRevision"]?.GetValue<long>() != 0
                || history["ImportedSnapshotDigest"] is not null || history["LastRestore"] is not null
                || history["LocalAdoption"] is not null) return false;
            var finalized = expected["AuxiliaryState"]?["CharacterCreationFinalizationReceipts"]?.AsArray();
            if (finalized is not { Count: 1 }
                || finalized[0]?["Receipt"]?["CharacterCreated"]?.GetValue<bool>() != true
                || finalized[0]?["Receipt"]?["WorkspaceId"]?.Deserialize<CharacterWorkspaceId>() != before.WorkspaceId)
                return false;

            var manifest = actual["RetainedRuleSources"]!.AsObject();
            var receipt = manifest["RestoreReceipts"]![0]!.Deserialize<WorkspaceContinuationRestoreReceipt>()!;
            var environment = manifest["CurrentEnvironment"]!.Deserialize<WorkspaceCurrentRuleEnvironmentBinding>()!;
            var binding = manifest["ActivatedClosureBinding"]!.Deserialize<WorkspacePrivateRuleSourceClosureBinding>()!;
            var reference = manifest["References"]![0]!.Deserialize<CharacterCreationRetainedRuleSourceReference>()!;
            var proof = manifest["RestoreEvidence"]![0]!["LocalCaptureDigest"]?.GetValue<string>();
            if (receipt.IncarnationId != after.IncarnationId || receipt.ContentRevision != before.ContentRevision
                || receipt.SavedRevision != before.SavedRevision || receipt.SnapshotDigest != before.SnapshotDigest
                || environment.OwnerId != before.OwnerId || environment.WorkspaceId != before.WorkspaceId
                || environment.ContentRevision != before.ContentRevision || environment.SavedRevision != before.SavedRevision
                || string.IsNullOrEmpty(environment.ExecutionProfile) || string.IsNullOrEmpty(environment.ExecutionProfileFingerprint)
                || binding.OwnerId != before.OwnerId || binding.WorkspaceId != before.WorkspaceId
                || binding.ContentRevision != before.ContentRevision || binding.SavedRevision != before.SavedRevision
                || binding.Schema != WorkspacePrivateRuleSourceClosureBinding.SchemaV2 || binding.ArchiveCount != 1
                || binding.CampaignCount != 0 || binding.ArchiveBytes != reference.ByteLength
                || binding.ClosureDigest != receipt.SourceDigest || binding.ContinuationDigest != receipt.SnapshotDigest
                || reference.SchemaVersion != 1 || reference.IncarnationId != after.IncarnationId
                || reference.WorkspaceId != before.WorkspaceId.Value || string.IsNullOrEmpty(reference.OwnerBinding)
                || reference.ByteLength <= 0 || reference.CaptureDigest != environment.CaptureDigest
                || string.IsNullOrWhiteSpace(proof)) return false;

            // Core proves the actual owner binding and local capture digest under the store lease.
            // Reconstruct only this fixture's single-reference, single-receipt manifest.
            expected["RecordSchemaVersion"] = 5;
            expected["RetainedRuleSources"] = JsonSerializer.SerializeToNode(new
            {
                SchemaVersion = 1, before.OwnerId, WorkspaceId = before.WorkspaceId.Value, after.IncarnationId,
                References = new[] { reference }, Uses = Array.Empty<object>(),
                CurrentEnvironment = environment, ActivatedClosureBinding = binding,
                RestoreReceipts = new[] { receipt },
                RestoreEvidence = new[] { new { Kind = "chummer.private-closure-restore/v1",
                    Receipt = receipt, LocalCaptureDigest = proof } }
            });
            history["IncarnationId"] = after.IncarnationId;
            history["ImportedThroughRevision"] = before.ContentRevision;
            history["ImportedSnapshotDigest"] = receipt.SnapshotDigest;
            history["LastRestore"] = JsonSerializer.SerializeToNode(receipt);
            // No other top-level, document, auxiliary, history or manifest field is exempt.
            return JsonNode.DeepEquals(expected, actual);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException
            or ArgumentException or NullReferenceException or FormatException or OverflowException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    private static void VerifyInitialPlayCaptureDeltaGuards(byte[] beforeBytes, byte[] afterBytes,
        WorkspaceContinuationRestoreTarget before, WorkspaceContinuationRestoreTarget after)
    {
        void Reject(Action<JsonObject> change)
        {
            var altered = JsonNode.Parse(afterBytes)!.AsObject();
            change(altered);
            Require(!IsInitialPlayCaptureDelta(beforeBytes, JsonSerializer.SerializeToUtf8Bytes(altered), before, after),
                "Initial Play capture guard accepted an unrelated or malformed delta.");
        }
        // Exercise the guard against the actual admitted record, without changing storage.
        foreach (var name in JsonNode.Parse(afterBytes)!.AsObject().Select(field => field.Key))
            Reject(record => record[name] = new JsonObject { ["unexpected"] = true });
        Reject(record => record["unexpected"] = true);
        Reject(record => record["LocalHistory"]!["unexpected"] = true);
        Reject(record => record["LocalHistory"]!["LastRestore"]!["SnapshotDigest"] = "unexpected");
        Reject(record => record["RetainedRuleSources"]!["unexpected"] = true);
        Reject(record => record["RetainedRuleSources"]!["CurrentEnvironment"]!["unexpected"] = true);
        Reject(record => record["RetainedRuleSources"]!["ActivatedClosureBinding"]!["unexpected"] = true);
        Reject(record => record["RetainedRuleSources"]!["References"]![0]!["ByteLength"] = -1);
        Reject(record => record["RetainedRuleSources"]!["RestoreEvidence"]![0]!["Kind"] = "unexpected");
        Reject(record => record["RetainedRuleSources"]!["RestoreReceipts"]!.AsArray().Add(
            record["RetainedRuleSources"]!["RestoreReceipts"]![0]!.DeepClone()));
        Require(!IsInitialPlayCaptureDelta(beforeBytes, afterBytes, before, after with { OwnerId = "unexpected" })
            && !IsInitialPlayCaptureDelta(beforeBytes, afterBytes, before, after with { WorkspaceId = new("unexpected") })
            && !IsInitialPlayCaptureDelta(beforeBytes, afterBytes, before, after with { SlotGeneration = "unexpected" })
            && !IsInitialPlayCaptureDelta(beforeBytes, afterBytes, before, after with { IncarnationId = before.IncarnationId })
            && !IsInitialPlayCaptureDelta(beforeBytes, afterBytes, before, after with { ContentRevision = after.ContentRevision + 1 })
            && !IsInitialPlayCaptureDelta(afterBytes, afterBytes, after, after),
            "Initial Play capture guard accepted another identity, revision or repeated capture.");
    }

    private static (int Added, int Removed, int Changed, long LengthDelta) CompareOpeningWorkspaceFiles(
        IReadOnlyDictionary<string, byte[]> before, IReadOnlyDictionary<string, byte[]> after)
    {
        int added = after.Keys.Count(name => !before.ContainsKey(name));
        int removed = before.Keys.Count(name => !after.ContainsKey(name));
        int changed = before.Count(file => after.TryGetValue(file.Key, out var bytes)
            && !file.Value.AsSpan().SequenceEqual(bytes));
        long lengthDelta = after.Values.Sum(bytes => (long)bytes.Length) - before.Values.Sum(bytes => (long)bytes.Length);
        return (added, removed, changed, lengthDelta);
    }
}

internal sealed class HotReentryPreviewJournal(ISessionPlayStore inner) : ISessionPlayStore
{
    internal readonly ISessionPlayStore Inner = inner;
    internal SessionPlayOrigin? Origin;
    internal IReadOnlyList<SessionPlayStoredOperation> Operations = [];
    internal string? OtherHistory;
    internal Action<int>? BeforeInspect;
    internal int Inspections;
    internal bool Unavailable;
    internal int Writes;
    public T Execute<T>(OwnerScope owner, string characterId, Func<ISessionPlayTransaction, T> action)
    {
        Interlocked.Increment(ref Writes);
        throw new InvalidOperationException("Preview inspection must never execute a journal transaction.");
    }
    public T Inspect<T>(OwnerScope owner, string characterId, Func<ISessionPlayReader?, T> action)
    {
        int inspection = Interlocked.Increment(ref Inspections);
        BeforeInspect?.Invoke(inspection);
        if (Unavailable) throw new SessionPlayException(SessionPlayFailures.Unavailable("read-only-inspection-unavailable"));
        return Inner.Inspect(owner, characterId, reader => action(new PreviewReader(this, reader!)));
    }
    private sealed class PreviewReader(HotReentryPreviewJournal fixture, ISessionPlayReader original) : ISessionPlayReader
    {
        public SessionPlayOrigin? ReadOrigin() => fixture.Origin;
        public IReadOnlyList<SessionPlayStoredOperation> ReadOperations() => fixture.Operations;
        public IReadOnlyList<SessionConditionTransferStored> ReadConditionTransfers() =>
            fixture.OtherHistory == "condition" ? [default!] : original.ReadConditionTransfers();
        public IReadOnlyList<SessionNaturalRecoveryStored> ReadNaturalRecoveries() =>
            fixture.OtherHistory == "recovery" ? [default!] : original.ReadNaturalRecoveries();
        public IReadOnlyList<SessionCalendarContinuation> ReadCalendarContinuations() =>
            fixture.OtherHistory == "calendar" ? [default!] : original.ReadCalendarContinuations();
        public IReadOnlyList<SessionFocusContinuationStored7490> ReadFocusContinuations7490() =>
            fixture.OtherHistory == "focus" ? [default!] : original.ReadFocusContinuations7490();
    }
}

// Delay only delivery of a genuine Core result, including after cancellation.
// No frame, owner, successful response or mutation is synthesized by this proxy.
public class HotReentryProjectionObservation : DispatchProxy
{
    public ISessionClient Inner = null!;
    public AndroidAccountOwnerContextAccessor Owner = null!;
    public HotReentryReadDelay? Next;
    public CancellationToken Token;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var result = method!.Invoke(Inner, args);
        if (method.Name != "GetLocalCharacterProjectionAsync" || Interlocked.Exchange(ref Next, null) is not { } delay)
            return result;
        Token = args!.OfType<CancellationToken>().Single();
        return DelayAsync((Task<SessionApiResult<SessionDashboardProjection>>)result!, (OwnerContextStamp)args[0]!, delay);
    }

    private async Task<SessionApiResult<SessionDashboardProjection>> DelayAsync(
        Task<SessionApiResult<SessionDashboardProjection>> read, OwnerContextStamp owner, HotReentryReadDelay delay)
    {
        var result = await read;
        await Owner.RunReadAsync(owner, () =>
        {
            if (!Owner.TryAcquire(owner, out var lease)) throw new InvalidOperationException("Fixture owner lease unavailable.");
            using (lease)
            {
                delay.Held.TrySetResult();
                if (!delay.Release.Wait(TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("Busy refresh or Back waited for the live projection lease.");
            }
            return true;
        }, default);
        delay.LeaseReleased.TrySetResult();
        await delay.Deliver.Task.WaitAsync(TimeSpan.FromSeconds(30));
        return result;
    }
}

public sealed class HotReentryReadDelay : IDisposable
{
    public readonly ManualResetEventSlim Release = new();
    public readonly TaskCompletionSource Held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource LeaseReleased = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Deliver = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Dispose() { Release.Set(); Deliver.TrySetResult(); }
}

// DispatchProxy exposes only its selected interfaces. Keep the optional inventory
// routes visible so this journey exercises the same read as the installed app.
public interface IHotReentryDisplayClient : IAfterRunCalendarProjectionClient,
    IOwnerBoundWorkspaceWeaponsDisplayClient, IOwnerBoundWorkspaceWeaponsSnapshotDisplayClient { }

public class HotReentryObservation : DispatchProxy
{
    public IChummerClient Inner = null!;
    public AndroidAccountOwnerContextAccessor Owner = null!;
    public HotReentryReadDelay? Next;
    public int SnapshotReads;
    public int ScopedSnapshotReads;
    public int ConditionReads;
    public int WorkspaceReads;
    public bool Nested = true;
    public bool SkipOpening;
    public bool DeclineOpening;
    public bool FailOpening;
    public Func<Task>? AfterOpeningRead;
    public int OpeningObservations;
    public int ActiveOpenings;
    public readonly List<string> OpeningReads = [];
    public string? OpeningFailure;
    private readonly AsyncLocal<(OwnerContextStamp Owner, CharacterWorkspaceId Workspace, SynchronizationContext? DispatchContext)?> _opening = new();
    private readonly AsyncLocal<bool> _condition = new();
    private bool CanObserveNestedReads => Nested && Inner is IOwnerBoundWorkspaceDisplayObservationClient { SupportsNestedDisplayObservations: true };

    // IAfterRunCalendarProjectionClient already inherits the display interface.
    // DispatchProxy must generate that implementation and route it through Invoke.
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(IOwnerBoundWorkspaceWeaponsSnapshotDisplayClient.GetCurrentWeaponsSnapshotAsync))
        {
            Interlocked.Increment(ref SnapshotReads);
            if (Inner is IOwnerBoundWorkspaceWeaponsSnapshotDisplayClient { SupportsCurrentWeaponsSnapshot: true })
                Interlocked.Increment(ref ScopedSnapshotReads);
        }
        if (method.Name == "GetWorkspaceAsync") Interlocked.Increment(ref WorkspaceReads);
        if (method!.Name == "get_SupportsNestedDisplayObservations")
            return CanObserveNestedReads;
        if (method.Name == "ObserveWorkspaceDisplayAsync" && method.GetGenericArguments().Single() == typeof(bool))
            return ObserveOpeningAsync(method, args!);
        if (_opening.Value is { } opening && method.Name is "GetWorkspaceAsync" or "GetSectionAsync" or "ObserveWorkspaceDisplayAsync")
        {
            if (args![0] is not OwnerContextStamp owner || owner != opening.Owner
                || args[1] is not CharacterWorkspaceId workspace || workspace != opening.Workspace)
                throw new InvalidOperationException(OpeningFailure = "Opening display read escaped its owner or workspace.");
            // The UI's opening callback must return to its dispatcher while
            // retaining this scope. The provider's nested data callback may
            // itself run off-thread; it must retain the same owner/workspace.
            if (!_condition.Value && SynchronizationContext.Current != opening.DispatchContext)
                throw new InvalidOperationException(OpeningFailure = OpeningReads.Count == 0
                    ? "Opening callback lost the caller's dispatch context."
                    : "Opening display reads lost the caller's dispatch context.");
            OpeningReads.Add(method.Name == "GetWorkspaceAsync" ? "workspace"
                : method.Name == "GetSectionAsync" ? "section" : "condition");
        }
        if (method!.Name == "ObserveWorkspaceDisplayAsync"
            && method.GetGenericArguments().Single() == typeof(CharacterConditionMonitorSection))
        {
            Interlocked.Increment(ref ConditionReads);
            var read = (Func<CancellationToken, Task<CharacterConditionMonitorSection?>>)args![2]!;
            args = (object?[])args.Clone();
            args[2] = (Func<CancellationToken, Task<CharacterConditionMonitorSection?>>)(async token =>
            {
                bool previous = _condition.Value;
                _condition.Value = true;
                try { return await read(token); }
                finally { _condition.Value = previous; }
            });
        }
        object? result;
        try { result = method!.Invoke(Inner, args); }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
        if (method!.Name != "ObserveWorkspaceDisplayAsync"
            || method.GetGenericArguments().Single() != typeof(CharacterConditionMonitorSection)
            || Interlocked.Exchange(ref Next, null) is not { } delay)
            return result;
        return typeof(HotReentryObservation).GetMethod(nameof(DelayAsync), BindingFlags.Instance | BindingFlags.NonPublic)!
            .MakeGenericMethod(method.GetGenericArguments()).Invoke(this, [result, args![0], delay]);
    }
    private async Task<bool> ObserveOpeningAsync(MethodInfo method, object?[] args)
    {
        ++OpeningObservations;
        OpeningFailure = null;
        OpeningReads.Clear();
        if (SkipOpening) return false;
        if (!CanObserveNestedReads)
            throw new InvalidOperationException("The installed observer cannot open a nested display observation.");
        ++ActiveOpenings;
        var afterRead = Interlocked.Exchange(ref AfterOpeningRead, null);
        var context = SynchronizationContext.Current;
        var read = (Func<CancellationToken, Task<bool>>)args[2]!;
        var forwarded = (object?[])args.Clone();
        forwarded[2] = (Func<CancellationToken, Task<bool>>)(token => Task.Run(async () =>
        {
            // The contract carries an observation, not a UI dispatcher. Start
            // off-thread inside the real observation and require the host to
            // preserve that execution context when it returns to the UI.
            _opening.Value = ((OwnerContextStamp)args[0]!, (CharacterWorkspaceId)args[1]!, context);
            try
            {
                bool result = await read(token);
                if (afterRead is not null) await afterRead();
                return result;
            }
            finally
            {
                _opening.Value = null;
            }
        }, token));
        try
        {
            var readTask = (Task<bool>)method.Invoke(Inner, forwarded)!;
            bool result = await readTask;
            if (FailOpening) throw new IOException("Fixture outer observation failed after its successful callback.");
            return !DeclineOpening && result;
        }
        catch (Exception error)
        {
            OpeningFailure = (error is TargetInvocationException { InnerException: { } inner } ? inner : error).ToString();
            throw;
        }
        finally { --ActiveOpenings; }
    }
    private async Task<T> DelayAsync<T>(Task<T> read, OwnerContextStamp owner, HotReentryReadDelay delay)
    {
        T result = await read;
        await Owner.RunReadAsync(owner, () =>
        {
            if (!Owner.TryAcquire(owner, out var lease)) throw new InvalidOperationException("Fixture owner lease unavailable.");
            using (lease)
            {
                delay.Held.TrySetResult();
                if (!delay.Release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Fixture read was not released.");
            }
            return true;
        }, default);
        delay.LeaseReleased.TrySetResult();
        await delay.Deliver.Task.WaitAsync(TimeSpan.FromSeconds(30));
        return result;
    }
}
