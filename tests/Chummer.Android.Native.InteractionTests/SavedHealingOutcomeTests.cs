using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Session;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Contracts.Trackers;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

internal static partial class AfterRunAuthorityHarness
{
    // Synthetic, private state only. The controller supplies contentRoot and invokes this explicitly.
    public static async Task RunFirstSavedRestAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var culture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            string stage = "setup";
            void Progress(string next)
            {
                stage = next;
                Console.WriteLine($"FIRST_SAVED_REST stage={stage}");
            }
            void Check(bool success, string message) => Require(success, $"FIRST_SAVED_REST stage={stage}: {message}");
            try
            {
                Progress("create-private-runtime");
                using var account = new ActualAccountFixture(); // Synthetic account transport; no provider calls.
                await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                    durablePlay: true, creationFinalization: true, accountService: account.Account,
                    linkedOwners: account.Owner, realNaturalRecovery: true);
                await PrepareFirstSavedRestAsync(runtime, account, Check, Progress);
                var coordinator = runtime.Coordinator;
                var owner = account.Owner.Capture();
                var ledger = runtime.Services.GetRequiredService<FileSessionLedgerStore>();

                Progress("load-first-rest");
                var entry = coordinator.CaptureNaturalRecoveryEntry()
                    ?? throw new InvalidOperationException("FIRST_SAVED_REST: saved recovery entry unavailable.");
                var screen = await coordinator.LoadNaturalRecoveryAsync(entry, () => true, CancellationToken.None);
                Check(screen is { Pending: null, TransferPending: null, Session: { HasJournal: true, Blocker: null, NeedsTransfer: false } }
                    && screen.State.UnavailableReason is null && screen.State.Calendar.Count == 1
                    && screen.State.Activities.Count == 0, "First recovery screen was rejected or already has recovery work.");
                var damage = screen!.Session!.Canonical;
                Check(damage is { Physical: 3, Stun: 2 } && screen.Session.Live == damage,
                    "Saved and live injuries must agree before reservation.");
                var stun = screen.State.Tracks.Single(t => t.Track == CharacterSr5HealingTrack.Stun);
                Check(stun.Quote.CanPlan && stun.Quote.DamageBoxesBefore == 2 && stun.Quote.DicePool == 7,
                    "Core did not admit the injured Body 4 / Willpower 3 Stun quote.");
                Check(ledger.Inspect(owner.Owner, runtime.Id.Value, r => r!.ReadNaturalRecoveries().Count) == 0,
                    "This must be the first recovery operation.");
                var coldWorkspace = FileWorkspaceStore.CreateWithRetainedRuleSources(
                    runtime.StateDirectory, runtime.Services.GetRequiredService<ICharacterFileQueries>(),
                    new FileWorkspaceStore.OriginTrustDomain(Path.Combine(runtime.StateDirectory, "app-no-backup", "workspace-origin-custody")));
                Task<string> SavedDocumentAsync() => account.Owner.RunReadAsync(owner, () =>
                    coldWorkspace.WithCurrentRuleEnvironment(account.Owner, owner, runtime.Id, (saved, _) =>
                    {
                        Check(saved.ContentRevision == saved.SavedRevision
                            && saved.SavedRevision == entry.Runner.SavedRevision,
                            "The reservation must preserve the revision of the saved sheet.");
                        return JsonSerializer.Serialize(saved.Document.State);
                    }), default);
                string RecoveryRows() => JsonSerializer.Serialize(new FileSessionLedgerStore(runtime.StateDirectory)
                    .Inspect(owner.Owner, runtime.Id.Value, r => r!.ReadNaturalRecoveries()));
                var journal = new Sr5NaturalRecoveryJournal(Path.Combine(runtime.StateDirectory, "natural-recovery"));
                string beforeReview = await SavedDocumentAsync();
                string rowsBeforeReview = RecoveryRows();
                var starts = screen.State.Calendar.Single().Start;
                var request = new Sr5RecoveryRequest(runtime.Id, Guid.NewGuid(), Guid.NewGuid(),
                    Sr5RecoveryAction.Reserve, CharacterSr5HealingTrack.Stun, starts, starts);

                Progress("review-reserve-stun");
                var review = await coordinator.PreviewNaturalRecoveryAsync(screen, request, () => true, CancellationToken.None);
                Check(review is { SessionReview: not null } && !review.Review.Command.ExplicitlyConfirmed
                    && review.Review.Command.Request == request, "Real session reservation review was rejected.");
                Check(await SavedDocumentAsync() == beforeReview && RecoveryRows() == rowsBeforeReview
                    && journal.Read(owner, runtime.Id) is null && journal.ReadTransfer(owner, runtime.Id) is null,
                    "Review wrote a reservation or pending request before explicit confirmation.");

                Progress("confirm-reserve-stun-once");
                // Deliberately no cancellation, retry, interruption, proxy or manual journal repair.
                var resolution = await coordinator.ConfirmNaturalRecoveryAsync(review!, () => true, CancellationToken.None,
                    step => Progress("confirm-" + step));
                Check(resolution is { Pending: false }
                    && resolution.Result.Outcome is Sr5RecoveryOutcome.Applied or Sr5RecoveryOutcome.Recovered
                    && resolution.Result.Operation is not null,
                    $"Confirmation did not resolve: outcome={resolution?.Result.Outcome}, pending={resolution?.Pending}.");
                var operation = resolution!.Result.Operation!;
                var command = review!.Review.Command with { ExplicitlyConfirmed = true };
                Check(operation.Command == command
                    && operation.CommandDigest == CharacterSr5NaturalRecoveryTransaction.Digest(command)
                    && CharacterSr5NaturalRecoveryTransaction.ValidActivity(operation.Activity)
                    && operation.Activity.Phase == Sr5RecoveryPhase.Reserved
                    && operation.Activity.Quote.ActivityId == request.ActivityId
                    && operation.Activity.Quote.Track == CharacterSr5HealingTrack.Stun
                    && operation.Activity.Quote.DamageBoxesBefore == 2 && operation.Activity.Roll is null,
                    "Saved operation does not prove this exact reservation.");

                Progress("verify-saved-reservation");
                Check(journal.Read(owner, runtime.Id) is null && journal.ReadTransfer(owner, runtime.Id) is null,
                    "Native pending recovery survived successful confirmation.");
                var fresh = coordinator.CaptureNaturalRecoveryEntry();
                // Reserving time appends to auxiliary history. Only completing
                // or canceling a rest advances the character content revision.
                Check(fresh is not null && fresh.Runner.SavedRevision == entry.Runner.SavedRevision
                    && operation.RecordedRevision == entry.Runner.SavedRevision,
                    "Reservation unexpectedly changed the saved runner revision.");
                var reloaded = await coordinator.LoadNaturalRecoveryAsync(fresh!, () => true, CancellationToken.None);
                Check(reloaded is { Pending: null, TransferPending: null, Session: { HasJournal: true, Blocker: null, NeedsTransfer: false } }
                    && reloaded.Session.Live == damage && reloaded.Session.Canonical == damage
                    && reloaded.Session.CanonicalRevision == fresh!.Runner.SavedRevision
                    && reloaded.State.Activities.Count == 1
                    && SessionPlayEncoding.Digest(reloaded.State.Activities.Single()) == SessionPlayEncoding.Digest(operation.Activity),
                    "Saved reservation did not reload with unchanged damage and no pending request.");
                Check(new FileSessionLedgerStore(runtime.StateDirectory).Inspect(owner.Owner, runtime.Id.Value,
                    r => r!.ReadNaturalRecoveries().Count) == 1, "Expected exactly one durable recovery operation.");

                Progress("lookup-saved-receipt");
                string savedBeforeLookup = await SavedDocumentAsync();
                Check(savedBeforeLookup != beforeReview, "Reservation was absent from the saved auxiliary history.");
                string rowsBeforeLookup = RecoveryRows();
                var bridge = runtime.Services.GetRequiredService<ISr5SessionRecoveryBridge>();
                Check(bridge is Sr5SessionRecoveryBridge, "Recovery must use the production bridge.");
                var recovered = await Task.Run(() =>
                {
                    var owners = (IOwnerContextLeaseAccessor)account.Owner;
                    if (!owners.TryAcquire(owner, out var lease))
                        throw new InvalidOperationException("FIRST_SAVED_REST: original owner lease unavailable.");
                    using (lease) return bridge.Recover(owner, lease!, runtime.Id.Value, request.OperationId);
                });
                Check(recovered.Failure is null && recovered.Payload is { } receipt
                    && receipt.Intent.Command == command && receipt.Condition == damage
                    && SessionPlayEncoding.Digest(receipt.Intent.Review) == SessionPlayEncoding.Digest(review.SessionReview)
                    && SessionPlayEncoding.Digest(receipt.Operation) == SessionPlayEncoding.Digest(operation),
                    "Original-operation lookup did not recover the exact saved receipt.");
                Check(await SavedDocumentAsync() == savedBeforeLookup && RecoveryRows() == rowsBeforeLookup
                    && journal.Read(owner, runtime.Id) is null, "Receipt lookup changed the saved reservation or requeued it.");

                Progress("cancel-start-after-pending-write");
                var startRequest = request with { OperationId = Guid.NewGuid(), Action = Sr5RecoveryAction.Start };
                var startReview = await coordinator.PreviewNaturalRecoveryAsync(reloaded!, startRequest, () => true, default);
                Check(startReview is { SessionReview: not null }, "The first saved reservation could not be reviewed for Start.");
                var journalField = typeof(RunnerSessionCoordinator).GetField("_naturalRecoveryJournal", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var bridgeField = typeof(RunnerSessionCoordinator).GetField("_sessionRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var originalJournal = journalField.GetValue(coordinator);
                var originalBridge = bridgeField.GetValue(coordinator);
                var observedBridge = DispatchProxy.Create<ISr5SessionRecoveryBridge, CommittedHealingResponseLossProbe>();
                var observer = (CommittedHealingResponseLossProbe)(object)observedBridge;
                observer.Inner = (ISr5SessionRecoveryBridge)originalBridge!;
                observer.ReturnReceipt = true;
                string journalDirectory = Path.Combine(runtime.StateDirectory, "natural-recovery");
                var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var releaseCreate = new ManualResetEventSlim();
                using var cancellation = new CancellationTokenSource();
                bool pageCurrent = true;
                int paused = 0;
                var pausingJournal = new Sr5NaturalRecoveryJournal(journalDirectory, path =>
                {
                    Chummer.Android.Platform.AndroidPrivateFileDurability.SyncDirectory(path);
                    if (path != journalDirectory || Interlocked.Exchange(ref paused, 1) != 0) return;
                    // Create has moved the real pending file, but has not returned.
                    published.TrySetResult();
                    if (!releaseCreate.Wait(TimeSpan.FromSeconds(15)))
                        throw new TimeoutException("The canceled Start did not release journal publication.");
                });
                Task<NativeRecoveryResolution?>? confirming = null;
                try
                {
                    journalField.SetValue(coordinator, pausingJournal);
                    bridgeField.SetValue(coordinator, observedBridge);
                    confirming = coordinator.ConfirmNaturalRecoveryAsync(startReview!, () => Volatile.Read(ref pageCurrent), cancellation.Token);
                    try
                    {
                        await published.Task.WaitAsync(TimeSpan.FromSeconds(15));
                        Check(journal.Read(owner, runtime.Id)?.Command.Request == startRequest && observer.Submits == 0,
                            "The pause must occur after pending publication and before Execute.");
                        Volatile.Write(ref pageCurrent, false);
                        cancellation.Cancel(); // The same lifetime guards invalidated by Back.
                    }
                    finally { releaseCreate.Set(); }
                    var canceled = await confirming.WaitAsync(TimeSpan.FromSeconds(15));
                    Check(canceled is { Pending: false, Result.Outcome: Sr5RecoveryOutcome.Unknown }
                        && journal.Read(owner, runtime.Id) is null && observer.Submits == 0 && observer.Recoveries == 0,
                        "Canceled, undispatched Start must clear only its own pending file without executing or looking up an operation.");
                    Check(await SavedDocumentAsync() == savedBeforeLookup && RecoveryRows() == rowsBeforeLookup,
                        "Cancellation before dispatch changed the saved reservation.");
                }
                finally
                {
                    releaseCreate.Set();
                    try { if (confirming is not null) await confirming.WaitAsync(TimeSpan.FromSeconds(15)); }
                    finally
                    {
                        journalField.SetValue(coordinator, originalJournal);
                        bridgeField.SetValue(coordinator, originalBridge);
                    }
                }

                Progress("reopen-start-after-cancellation");
                var reopenedEntry = coordinator.CaptureNaturalRecoveryEntry();
                Check(reopenedEntry is not null, "Back left the saved runner unavailable.");
                var reopened = await coordinator.LoadNaturalRecoveryAsync(reopenedEntry!, () => true, default);
                Check(reopened is { Pending: null, TransferPending: null }, "Back left the runner blocked by an undispatched Start.");
                var nextRequest = startRequest with { OperationId = Guid.NewGuid() };
                var nextReview = await coordinator.PreviewNaturalRecoveryAsync(reopened!, nextRequest, () => true, default);
                Check(nextReview is { SessionReview: not null } && nextReview.Review.Command.Request == nextRequest,
                    "Reopening must allow a new explicit review without replaying the canceled Start.");
                var competingReview = await coordinator.PreviewNaturalRecoveryAsync(reopened!, nextRequest with { OperationId = Guid.NewGuid() }, () => true, default);
                Check(competingReview is { SessionReview: not null }, "The preexisting-pending control needs an issued review.");
                Check(await coordinator.ConfirmNaturalRecoveryAsync(startReview!, () => true, default) is null
                    && observer.Submits == 0 && journal.Read(owner, runtime.Id) is null,
                    "The canceled review remained reusable.");

                Progress("retain-start-after-dispatch-response-loss");
                observer.ReturnReceipt = false;
                try
                {
                    bridgeField.SetValue(coordinator, observedBridge);
                    var uncertain = await coordinator.ConfirmNaturalRecoveryAsync(nextReview!, () => true, default);
                    var retained = journal.Read(owner, runtime.Id);
                    Check(uncertain is { Pending: true } && observer.Submits == 1 && observer.Recoveries == 1
                        && observer.Committed is not null && retained?.Command.Request == nextRequest,
                        "An Execute response loss must retain the exact original for checking.");
                    var pendingScreen = await coordinator.LoadNaturalRecoveryAsync(coordinator.CaptureNaturalRecoveryEntry()!, () => true, default);
                    Check(pendingScreen?.Pending is { } original && retained!.SameOriginal(original),
                        "Reopening dropped the uncertain dispatched original.");
                    var checkedOriginal = await coordinator.RecoverNaturalRecoveryAsync(pendingScreen!, () => true, default);
                    Check(checkedOriginal is { Pending: true } && observer.Submits == 1 && observer.Recoveries == 2
                        && retained!.SameOriginal(journal.Read(owner, runtime.Id)),
                        "Checking an uncertain Start cleared or replayed it.");
                    Check(await coordinator.PreviewNaturalRecoveryAsync(pendingScreen!, nextRequest with { OperationId = Guid.NewGuid() }, () => true, default) is null,
                        "An uncertain dispatched Start admitted a replacement review.");
                    bool rejected = false;
                    try { await coordinator.ConfirmNaturalRecoveryAsync(competingReview!, () => true, default); }
                    catch (InvalidOperationException) { rejected = true; }
                    Check(rejected && observer.Submits == 1 && observer.Recoveries == 2
                        && retained!.SameOriginal(journal.Read(owner, runtime.Id)),
                        "A previously issued review cleared or dispatched over a preexisting uncertain original.");
                }
                finally { bridgeField.SetValue(coordinator, originalBridge); }
                ui.AssertHealthy();
                Progress("passed");
            }
            catch (Exception error)
            {
                Console.WriteLine($"FIRST_SAVED_REST stage={stage} failed={error.GetType().Name}");
                throw;
            }
            finally { CultureInfo.CurrentUICulture = culture; }
        });
    }

    // Managed MAUI route (--first-saved-rest-page). Native acceptance is separate.
    // Core supplies the roll: this fixture has no injected entropy source. Never reroll for coverage.
    public static Task RunFirstSavedRestPageRouteAsync(string contentRoot)
        => RunFirstSavedRestPageRouteAsync(contentRoot, restartBeforeFirstReservation: false);

    // Managed MAUI route (--first-saved-rest-after-restart-page): one Reserve, no Start or roll.
    public static Task RunFirstSavedRestAfterRestartPageRouteAsync(string contentRoot)
        => RunFirstSavedRestPageRouteAsync(contentRoot, restartBeforeFirstReservation: true);

    // Separate acceptance path: one held live session, three direct acknowledgements, no original-result lookup.
    public static Task RunDirectLiveRestPageChainAsync(string contentRoot)
        => RunFirstSavedRestPageRouteAsync(contentRoot, restartBeforeFirstReservation: false, directLiveChain: true);

    private static async Task RunFirstSavedRestPageRouteAsync(string contentRoot, bool restartBeforeFirstReservation,
        bool directLiveChain = false)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var culture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            string directory = Directory.CreateTempSubdirectory("chummer-first-rest-page-").FullName;
            string marker = directLiveChain ? "DIRECT_LIVE_REST_PAGE_CHAIN"
                : restartBeforeFirstReservation ? "FIRST_SAVED_REST_AFTER_RESTART_PAGE" : "FIRST_SAVED_REST_PAGE";
            int expectedPhysical = restartBeforeFirstReservation || directLiveChain ? 0 : 3;
            string stage = "setup";
            string directCounts = "";
            void Progress(string next)
            {
                stage = next;
                Console.WriteLine($"{marker} stage={stage}");
            }
            void Check(bool success, string message) => Require(success, $"{marker} stage={stage}: {message}");
            try
            {
                using var account = new ActualAccountFixture();
                // Local, unlinked account. Even the synthetic transport must remain unused.
                account.BeforeStatus = _ => throw new HttpRequestException("Offline recovery fixture");
                account.BeforePoll = _ => throw new HttpRequestException("Offline recovery fixture");
                NativeRewardRuntime CreateRuntime() => new(contentRoot, retainedRuleSources: true,
                    durablePlay: true, creationFinalization: true, accountService: account.Account,
                    linkedOwners: account.Owner, realNaturalRecovery: true, retainedStateDirectory: directory,
                    preferenceStore: new RestartPlayPreferences(Path.Combine(directory, "preferences.json")));

                async Task<SavedRestPageSnapshot> SavedAsync(NativeRewardRuntime runtime)
                {
                    var owner = account.Owner.Capture();
                    var workspace = FileWorkspaceStore.CreateWithRetainedRuleSources(directory,
                        runtime.Services.GetRequiredService<ICharacterFileQueries>(),
                        new FileWorkspaceStore.OriginTrustDomain(Path.Combine(directory, "app-no-backup", "workspace-origin-custody")));
                    return await account.Owner.RunReadAsync(owner, () =>
                        workspace.WithCurrentRuleEnvironment(account.Owner, owner, runtime.Id, (saved, _) =>
                        {
                            Check(saved.ContentRevision == saved.SavedRevision, "The actual saved runner is dirty.");
                            var monitor = CharacterCurrentConditionMonitorQuery.Project(saved, runtime.SourceResolver);
                            Check(monitor is not null, "Core could not project damage from the actual saved document.");
                            var rows = new FileSessionLedgerStore(directory).Inspect(owner.Owner, runtime.Id.Value,
                                reader => reader!.ReadNaturalRecoveries());
                            var journal = new Sr5NaturalRecoveryJournal(Path.Combine(directory, "natural-recovery"));
                            Check(journal.Read(owner, runtime.Id) is null && journal.ReadTransfer(owner, runtime.Id) is null,
                                "An action is unconfirmed; stop without retrying it.");
                            Check(!account.Account.Snapshot.IsLinked && account.Requests == 0,
                                "The offline route accessed account transport.");
                            var latest = rows.OrderByDescending(row => row.Ordinal).FirstOrDefault()?.Receipt?.Operation.Activity;
                            return new SavedRestPageSnapshot(JsonSerializer.Serialize(saved.Document.State), saved.SavedRevision,
                                monitor!.PhysicalFilled, monitor.StunFilled, JsonSerializer.Serialize(rows), rows.Count,
                                latest is null ? null : SessionPlayEncoding.Digest(latest));
                        }), default);
                }

                async Task<NativeRecoveryScreen> ReadAsync(NativeRewardRuntime runtime)
                {
                    var entry = runtime.Coordinator.CaptureNaturalRecoveryEntry();
                    Check(entry is not null, "The saved recovery entry is unavailable.");
                    var screen = await runtime.Coordinator.LoadNaturalRecoveryAsync(entry!, () => true, default);
                    Check(screen is { Pending: null, TransferPending: null,
                        Session: { HasJournal: true, Blocker: null, NeedsTransfer: false } }
                        && screen.State.UnavailableReason is null && screen.State.Calendar.Count == 1,
                        "Recovery is unavailable or unconfirmed; no operation will be retried.");
                    var saved = await SavedAsync(runtime);
                    Check(screen!.Session!.Canonical is { } damage && damage.Physical == expectedPhysical && damage.Stun == saved.Stun
                        && screen.Session.Live == damage && screen.Session.CanonicalRevision == saved.Revision
                        && saved.Physical == expectedPhysical, "Live recovery and the actual saved damage disagree.");
                    if (screen.State.Activities.Count == 1)
                        Check(saved.LatestActivityDigest == SessionPlayEncoding.Digest(screen.State.Activities.Single()),
                            "The active recovery differs from the latest saved session receipt.");
                    return screen;
                }

                static bool Visible(Element element)
                {
                    for (Element? current = element; current is not null; current = current.Parent)
                        if (current is VisualElement { IsVisible: false }) return false;
                    return true;
                }
                Button[] Buttons(Sr5NaturalRecoveryPage page) => IssuedElements(page).OfType<Button>()
                    .Where(b => b.IsEnabled && Visible(b)).ToArray();
                string Copy(Sr5NaturalRecoveryPage page) => string.Join("\n", IssuedElements(page)
                    .OfType<Label>().Where(Visible).Select(l => l.Text));
                async Task TapAsync(Sr5NaturalRecoveryPage page, string buttonId)
                {
                    var button = Buttons(page).Single(b => b.AutomationId == buttonId);
                    // The first durable commit on a real retained runner can exceed the
                    // normal 30s UI wait. Observe that delay and join the same click.
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var callback = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                    if (buttonId == "sr5-healing-confirm")
                    {
                        using var timer = new CancellationTokenSource();
                        var warning = Task.Delay(TimeSpan.FromSeconds(30), timer.Token);
                        if (await Task.WhenAny(callback, warning) == warning && !callback.IsCompleted)
                            Console.WriteLine($"{marker} stage={stage} confirmationPendingMs={clock.ElapsedMilliseconds}");
                        timer.Cancel();
                        await callback.WaitAsync(TimeSpan.FromSeconds(60));
                        Console.WriteLine($"{marker} stage={stage} confirmationMs={clock.ElapsedMilliseconds}");
                    }
                    else
                        await JoinIssuedPageAsync(callback);
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                async Task<(Sr5NaturalRecoveryPage Page, NavigationPage Navigation)> OpenAsync(NativeRewardRuntime runtime)
                {
                    var before = await SavedAsync(runtime);
                    var page = new Sr5NaturalRecoveryPage(runtime.Coordinator);
                    var navigation = new NavigationPage(page);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Check(await SavedAsync(runtime) == before, "Opening recovery changed a saved result or healed damage.");
                    return (page, navigation);
                }
                async Task<Sr5RecoveryActivity> ActivityAsync(NativeRewardRuntime runtime, Sr5RecoveryPhase phase)
                {
                    var screen = await ReadAsync(runtime);
                    Check(screen.State.Activities.Count == 1, "Expected one activity, without a duplicate rest or result.");
                    var activity = screen.State.Activities.Single();
                    Check(CharacterSr5NaturalRecoveryTransaction.ValidActivity(activity) && activity.Phase == phase
                        && activity.Quote.Track == CharacterSr5HealingTrack.Stun
                        && activity.Quote.DamageBoxesBefore == 2 && activity.Quote.DicePool == 7,
                        $"The saved activity is not the expected {phase} Stun recovery.");
                    var outcome = await runtime.Coordinator.LoadSavedNaturalRecoveryOutcomeAsync(screen.Entry, () => true, default);
                    // The outcome API exposes only terminal results. Active rest is read from the ledger above.
                    if (phase == Sr5RecoveryPhase.Completed)
                        Check(outcome is not null && SessionPlayEncoding.Digest(outcome) == SessionPlayEncoding.Digest(activity),
                            "The completed outcome disagrees with recovery history.");
                    else
                        Check(outcome is null, "A pending rest was exposed as a final recovery outcome.");
                    return activity;
                }
                void CheckStartJournalRoundTrip(NativeRecoveryReview issued, CharacterWorkspaceId workspace)
                {
                    var owner = account.Owner.Capture();
                    var command = issued.Review.Command with { ExplicitlyConfirmed = true };
                    var pending = new Sr5NaturalRecoveryPending(command,
                        CharacterSr5NaturalRecoveryTransaction.Digest(command), owner.Owner.IsLocalSingleUser)
                    { OriginalReview = issued.Review, SessionReview = issued.SessionReview };
                    Check(issued.Screen.Entry.Owner == owner && command.Request.Action == Sr5RecoveryAction.Start
                        && issued.SessionReview is not null && pending.IsValid && pending.Matches(owner, workspace),
                        "The actual Start review did not supply a complete, valid owner-bound pending request.");

                    // Copy only the already-issued authority; never dispatch it or touch the runtime journal.
                    string probeDirectory = Path.Combine(directory, "start-review-journal-probe");
                    new Sr5NaturalRecoveryJournal(probeDirectory).Create(pending);
                    string path = Directory.GetFiles(probeDirectory).Single();
                    byte[] originalBytes = File.ReadAllBytes(path);
                    var reopened = new Sr5NaturalRecoveryJournal(probeDirectory);
                    var restored = reopened.Read(owner, workspace);
                    Check(restored is { IsValid: true, OriginalReview: not null, SessionReview: not null }
                        && pending.SameOriginal(restored) && restored.CommandDigest == pending.CommandDigest
                        && restored.Command.OwnerId == owner.Owner.NormalizedValue
                        && restored.Command.Request.WorkspaceId == workspace && restored.Matches(owner, workspace),
                        "A fresh journal did not restore the full original Start review, session review and digest.");
                    var otherOwner = new OwnerContextStamp(ContactsOwnerB, Guid.NewGuid().ToString("N"), 1);
                    var otherWorkspace = new CharacterWorkspaceId(Guid.NewGuid().ToString("D"));
                    Check(!restored!.Matches(otherOwner, workspace) && !restored.Matches(owner, otherWorkspace)
                        && reopened.Read(otherOwner, workspace) is null && reopened.Read(owner, otherWorkspace) is null,
                        "The retained Start request crossed its owner or workspace binding.");
                    Check(File.ReadAllBytes(path).SequenceEqual(originalBytes),
                        "Reading the saved Start request changed its original bytes.");

                    // A damaged saved copy must fail closed and remain available for diagnosis.
                    byte[] truncatedBytes = originalBytes[..^1];
                    File.WriteAllBytes(path, truncatedBytes);
                    bool rejected = false;
                    try { reopened.Read(owner, workspace); }
                    catch (JsonException) { rejected = true; }
                    Check(rejected && File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(truncatedBytes)
                        && Directory.GetFiles(probeDirectory).Length == 1,
                        "A truncated Start request was accepted, removed or rewritten instead of being retained.");
                }
                async Task<Sr5RecoveryActivity> ReviewAndConfirmAsync(NativeRewardRuntime runtime,
                    Sr5NaturalRecoveryPage page, string buttonId, string reviewCopy, Sr5RecoveryPhase phase, int stun, long revision)
                {
                    var before = await SavedAsync(runtime);
                    await TapAsync(page, buttonId);
                    Check(Buttons(page).Any(b => b.AutomationId == "sr5-healing-confirm")
                        && Copy(page).Contains(reviewCopy, StringComparison.Ordinal), "The page did not issue the explicit action review.");
                    if (buttonId == "sr5-healing-start")
                    {
                        var issued = typeof(Sr5NaturalRecoveryPage).GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .GetValue(page) as NativeRecoveryReview;
                        Check(issued is not null, "The page lost its actual issued Start review.");
                        CheckStartJournalRoundTrip(issued!, runtime.Id);
                    }
                    Check(await SavedAsync(runtime) == before, "Review changed saved damage, recovery history or the operation count.");
                    // A ledger-only action must leave the saved character selected. A full
                    // overview refresh after the calendar edit used to lose this runner.
                    int overviewBusy = 0;
                    EventHandler observeOverview = (_, _) =>
                    {
                        if (runtime.Presenter.State.IsBusy) Interlocked.Exchange(ref overviewBusy, 1);
                    };
                    runtime.Presenter.StateChanged += observeOverview;
                    try { await TapAsync(page, "sr5-healing-confirm"); }
                    finally { runtime.Presenter.StateChanged -= observeOverview; }
                    if (phase is Sr5RecoveryPhase.Reserved or Sr5RecoveryPhase.Started or Sr5RecoveryPhase.Rolled)
                        Check(Volatile.Read(ref overviewBusy) == 0 && runtime.Coordinator.State.WorkspaceId == runtime.Id
                            && runtime.Coordinator.State.SavedRevision == before.Revision,
                            "A recovery history update reloaded the overview or changed the selected runner.");
                    var saved = await SavedAsync(runtime);
                    Check(saved.OperationCount == before.OperationCount + 1 && saved.Physical == 3
                        && saved.Stun == stun && saved.Revision == revision,
                        "Confirmation did not persist exactly one operation with the authorized damage and revision.");
                    var activity = await ActivityAsync(runtime, phase);
                    Check(!Buttons(page).Any(b => b.AutomationId is "sr5-healing-confirm" or "sr5-healing-recover"),
                        "The page still presents an unconfirmed action after saved readback.");
                    return activity;
                }
                async Task ReopenAsync(NativeRewardRuntime runtime, CharacterWorkspaceId workspaceId, SavedRestPageSnapshot expected)
                {
                    await runtime.Coordinator.InitializeAsync();
                    await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
                    var state = runtime.Coordinator.State;
                    Check(state.WorkspaceId == workspaceId && state.Profile?.Created == true && state.Rules?.GameEdition == "SR5"
                        && !state.IsDirty && !state.IsBusy && state.ContentRevision == expected.Revision
                        && state.SavedRevision == expected.Revision, "Normal offline startup did not restore the saved runner.");
                    runtime.Id = workspaceId; // Test handle only; startup selected the runner from persisted preferences.
                    Check(await SavedAsync(runtime) == expected, "Fresh runtime startup changed the saved recovery or damage.");
                }

                if (directLiveChain)
                {
                    var reviewField = typeof(Sr5NaturalRecoveryPage).GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var outcomeField = typeof(Sr5NaturalRecoveryPage).GetField("_savedOutcome", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var screenField = typeof(Sr5NaturalRecoveryPage).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var bridgeField = typeof(RunnerSessionCoordinator).GetField("_sessionRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var journal = new Sr5NaturalRecoveryJournal(Path.Combine(directory, "natural-recovery"));
                    var issuedReviews = new List<NativeRecoveryReview>();
                    var accepted = new List<SessionNaturalRecoveryReceipt>();
                    CharacterWorkspaceId liveId;
                    SavedRestPageSnapshot directSaved;
                    Sr5RecoveryActivity directRoll;

                    SessionNaturalRecoveryStored[] Rows(NativeRewardRuntime runtime) => new FileSessionLedgerStore(directory)
                        .Inspect(account.Owner.Capture().Owner, runtime.Id.Value,
                            reader => reader!.ReadNaturalRecoveries().OrderBy(row => row.Ordinal).ToArray());
                    void CheckOriginalRows(NativeRewardRuntime runtime)
                    {
                        var rows = Rows(runtime);
                        Check(rows.Length == accepted.Count && rows.All(row => row.Receipt is not null && row.NoEffect is null)
                            && rows.Select(row => row.Intent.Command.Request.OperationId).Distinct().Count() == accepted.Count,
                            "Expected exactly the original committed operations, without an unresolved or duplicate result.");
                        for (int i = 0; i < rows.Length; i++)
                        {
                            var command = issuedReviews[i].Review.Command with { ExplicitlyConfirmed = true };
                            Check(rows[i].Intent.Command == command && rows[i].Receipt!.Operation.Command == command
                                && SessionPlayEncoding.Digest(rows[i].Intent.Review) == SessionPlayEncoding.Digest(issuedReviews[i].SessionReview)
                                && SessionPlayEncoding.Digest(rows[i].Receipt) == SessionPlayEncoding.Digest(accepted[i]),
                                "Durable history replaced an original page command, review or directly acknowledged receipt.");
                        }
                    }
                    void SetCampaignTime(Sr5NaturalRecoveryPage page, DateTimeOffset time)
                    {
                        IssuedElements(page).OfType<DatePicker>().Single(p => p.AutomationId == "sr5-healing-date").Date = time.UtcDateTime.Date;
                        IssuedElements(page).OfType<TimePicker>().Single(p => p.AutomationId == "sr5-healing-time").Time = time.UtcDateTime.TimeOfDay;
                    }
                    void CheckRolledPage(Sr5NaturalRecoveryPage page, Sr5RecoveryActivity activity)
                    {
                        var roll = activity.Roll!;
                        Check(CharacterSr5DowntimeHealingRules.IsCoherent(roll, activity.Started)
                            && roll.DicePool == 7 && activity.Completed is null && activity.Cancelled is null,
                            "The single production roll is incoherent or already applied healing.");
                        Check(Copy(page).Contains($"Saved roll: {roll.Hits} {(roll.Hits == 1 ? "hit" : "hits")}.", StringComparison.Ordinal)
                            && Buttons(page).Any(b => b.AutomationId == "sr5-healing-complete") == (activity.Completion?.CanComplete == true)
                            && !Buttons(page).Any(b => b.AutomationId is "sr5-healing-roll" or "sr5-healing-start"
                                or "sr5-healing-plan-Stun" or "sr5-healing-confirm" or "sr5-healing-recover"),
                            "The page must display the actual saved roll and only Core-authorized continuation.");
                        if (roll.Glitch)
                            Check(activity.Completion is { CanComplete: false }
                                && Copy(page).Contains("Review the saved glitch with your GM.", StringComparison.Ordinal),
                                "A saved glitch must retain its GM review requirement.");
                        else if (roll.Hits == 0)
                            Check(activity.Completion is { BoxesHealed: 0, DamageBoxesAfter: 2 },
                                "A zero-hit result must not promise healing.");
                    }

                    Progress("prepare-direct-live-rest");
                    await using (var live = CreateRuntime())
                    {
                        await PrepareFirstSavedRestAsync(live, account, Check, Progress, includePhysicalDamage: false);
                        liveId = live.Id;
                        var owner = account.Owner.Capture();
                        var realBridge = live.Services.GetRequiredService<ISr5SessionRecoveryBridge>();
                        Check(realBridge is Sr5SessionRecoveryBridge && ReferenceEquals(bridgeField.GetValue(live.Coordinator), realBridge),
                            "Direct recovery requires the actual production bridge.");
                        // Calendar setup advanced the saved revision. Hold a fresh real Play frame at that revision
                        // throughout all three actions; never reopen Play between Reserve, Start and Roll.
                        Progress("hold-fresh-live-session");
                        var play = live.Coordinator.CreateLocalPlayPresenter(() => live.Coordinator.CaptureLocalPlayContext(1));
                        Check(play is not null, "The durable live presenter is unavailable.");
                        await play!.LoadAsync(default);
                        var frame = play.Screen.Frame;
                        Check(frame is not null && play.IsCurrent(frame) && frame.Snapshot.Play is not null
                            && play.Screen.LoadFailure is null && play.Screen.Pending is null, "A fresh live session was not admitted.");
                        var initial = await ReadAsync(live);
                        var original = await SavedAsync(live);
                        Check(original is { Physical: 0, Stun: 2, OperationCount: 0 }
                            && frame!.Snapshot.Play!.Condition5412?.Current == initial.Session!.Canonical
                            && initial.State.Activities.Count == 0
                            && initial.State.Tracks.Single(t => t.Track == CharacterSr5HealingTrack.Stun).Quote is
                                { CanPlan: true, DamageBoxesBefore: 2, DicePool: 7 },
                            "The first saved week must admit the original Body 4 / Willpower 3 Stun rest.");
                        var origin = new FileSessionLedgerStore(directory).Inspect(owner.Owner, live.Id.Value, reader => reader!.ReadOrigin());
                        Check(origin is not null && origin.Authority.Binding.Version.VersionId == original.Revision.ToString(CultureInfo.InvariantCulture),
                            "The held live origin must match the saved calendar revision.");
                        Check(new FileSessionLedgerStore(directory).Inspect(owner.Owner, live.Id.Value,
                            reader => reader!.ReadOperations().Count == 0 && reader.ReadConditionTransfers().Count == 0),
                            "The held live session must have no earlier Play operations or condition transfers.");
                        var originDigest = SessionPlayEncoding.Digest(origin);
                        var bridge = DispatchProxy.Create<ISr5SessionRecoveryBridge, DirectLiveRecoveryObserver>();
                        var observer = (DirectLiveRecoveryObserver)(object)bridge;
                        observer.Inner = (Sr5SessionRecoveryBridge)realBridge;
                        var (page, navigation) = await OpenAsync(live);
                        try
                        {
                            async Task<Sr5RecoveryActivity> ConfirmDirectAsync(Sr5RecoveryAction action, string actionStage,
                                string buttonId, string reviewCopy, Sr5RecoveryPhase phase, DateTimeOffset at)
                            {
                                Progress(actionStage + "-review");
                                Check(play.IsCurrent(frame!) && ReferenceEquals(play.Screen.Frame, frame) && account.Owner.Capture() == owner,
                                    "The held live session or owner changed between actions.");
                                var before = await SavedAsync(live);
                                // Start and Roll use the saved interval; only Reserve asks for campaign time.
                                if (action == Sr5RecoveryAction.Reserve) SetCampaignTime(page, at);
                                await TapAsync(page, buttonId);
                                var review = reviewField.GetValue(page) as NativeRecoveryReview;
                                Check(review is { SessionReview: not null } && !review.Review.Command.ExplicitlyConfirmed
                                    && review.Screen.Entry.Owner == owner && review.Review.Command.Request.Action == action
                                    && review.Review.Command.Request.WorkspaceId == live.Id && review.Review.Command.WorkspaceRevision == original.Revision
                                    && review.Review.Command.Request.Track == CharacterSr5HealingTrack.Stun
                                    && review.Review.Command.Request.OperationId != Guid.Empty && review.Review.Command.Request.ActivityId != Guid.Empty
                                    && review.SessionReview.OriginDigest == originDigest && review.SessionReview.OverlayId == origin!.OverlayId
                                    && review.SessionReview.Condition.Current == initial.Session!.Canonical
                                    && Buttons(page).Any(b => b.AutomationId == "sr5-healing-confirm")
                                    && Copy(page).Contains(reviewCopy, StringComparison.Ordinal),
                                    "The page did not issue this exact owner-bound live action review.");
                                var command = review!.Review.Command with { ExplicitlyConfirmed = true };
                                Check(!issuedReviews.Any(r => r.Review.Command.Request.OperationId == command.Request.OperationId)
                                    && (accepted.Count == 0 || command.Request.ActivityId == accepted[0].Operation.Activity.Quote.ActivityId)
                                    && command.Request.StartsAtUtc == initial.State.Calendar.Single().Start && command.Request.GameTimeUtc == at
                                    && await SavedAsync(live) == before, "Review replaced the original activity or changed saved state.");
                                issuedReviews.Add(review);
                                Progress(actionStage + "-acknowledgement");
                                // Observe only dispatch/readback. Concrete production ReviewExisting remains in use.
                                bridgeField.SetValue(live.Coordinator, bridge);
                                try { await TapAsync(page, "sr5-healing-confirm"); }
                                finally { bridgeField.SetValue(live.Coordinator, realBridge); }

                                // ReloadAsync consumes the transient attempt after a successful readback.
                                // Inspect both the confirmed outcome and the screen left by this same click.
                                var confirmed = outcomeField.GetValue(page) as Sr5RecoveryActivity;
                                var shown = screenField.GetValue(page) as NativeRecoveryScreen;
                                var pending = journal.Read(owner, live.Id);
                                var transfer = journal.ReadTransfer(owner, live.Id);
                                var rows = Rows(live);
                                directCounts = $"submits={observer.Submissions.Count} receipts={observer.Receipts.Count}"
                                    + $" acknowledgedReads={observer.Acknowledgements.Count} recoveryAttempts={observer.RecoveryAttempts}"
                                    + $" unexpectedCalls={observer.UnexpectedCalls} outcomePresent={confirmed is not null} screenPresent={shown is not null}"
                                    + $" journalPending={(pending is null ? 0 : 1)} transferPending={(transfer is null ? 0 : 1)}"
                                    + $" operations={rows.Length} rolls={rows.Count(row => row.Receipt?.Operation.Activity.Roll is not null)}";
                                Console.WriteLine($"{marker} stage={stage} {directCounts}");
                                // Fail here, before any helper reload or original lookup can turn pending into success.
                                Check(confirmed is not null && pending is null && transfer is null
                                    && shown is { Pending: null, TransferPending: null, State.UnavailableReason: null,
                                        Session: { HasJournal: true, Blocker: null, NeedsTransfer: false } }
                                    && shown.State.Activities.Count == 1
                                    && observer.RecoveryAttempts == 0 && observer.UnexpectedCalls == 0
                                    && observer.Submissions.Count == issuedReviews.Count && observer.Receipts.Count == issuedReviews.Count
                                    && observer.Acknowledgements.Count == issuedReviews.Count,
                                    "Direct acknowledgement failed; no recovery, retry or later action is permitted. " + directCounts);
                                var receipt = observer.Receipts.Last();
                                var acknowledged = observer.Acknowledgements.Last();
                                Progress(actionStage + "-verify-original");
                                Check(SessionPlayEncoding.Digest(observer.Submissions.Last()) == SessionPlayEncoding.Digest(review.SessionReview)
                                    && receipt.Intent.Command == command && receipt.Operation.Command == command
                                    && receipt.Operation.CommandDigest == CharacterSr5NaturalRecoveryTransaction.Digest(command)
                                    && receipt.Operation.RecordedRevision == original.Revision && receipt.Operation.Activity.Phase == phase
                                    && receipt.Operation.Activity.Quote.ActivityId == command.Request.ActivityId
                                    && receipt.Condition == initial.Session!.Canonical
                                    && SessionPlayEncoding.Digest(receipt.Intent.Review) == SessionPlayEncoding.Digest(review.SessionReview)
                                    && SessionPlayEncoding.Digest(confirmed!) == SessionPlayEncoding.Digest(receipt.Operation.Activity)
                                    && SessionPlayEncoding.Digest(shown!.State.Activities.Single()) == SessionPlayEncoding.Digest(receipt.Operation.Activity)
                                    && shown.Entry.Owner == owner && shown.Entry.Runner.WorkspaceId == live.Id
                                    && acknowledged.Operation == command.Request.OperationId && acknowledged.Character == live.Id.Value
                                    && acknowledged.Digest == SessionPlayEncoding.Digest(receipt),
                                    "The direct acknowledgement does not prove the exact original command, activity and damage.");
                                SessionNaturalRecoveryRules.ValidateReceipt(receipt, receipt.Intent);
                                accepted.Add(receipt);
                                Progress(actionStage + "-verify-history");
                                CheckOriginalRows(live);
                                var saved = await SavedAsync(live);
                                var activity = await ActivityAsync(live, phase);
                                Progress(actionStage + "-verify-page");
                                Check(saved.OperationCount == accepted.Count && saved.Physical == original.Physical && saved.Stun == original.Stun
                                    && saved.Revision == original.Revision && play.IsCurrent(frame!) && ReferenceEquals(play.Screen.Frame, frame)
                                    && SessionPlayEncoding.Digest(activity) == SessionPlayEncoding.Digest(receipt.Operation.Activity)
                                    && (action == Sr5RecoveryAction.Roll ? activity.Roll?.RollId == command.Request.OperationId : activity.Roll is null)
                                    && !Buttons(page).Any(b => b.AutomationId is "sr5-healing-confirm" or "sr5-healing-recover"),
                                    "Direct recovery changed pending damage, repeated a roll, or lost its held session.");
                                return activity;
                            }

                            var starts = initial.State.Calendar.Single().Start;
                            var reserved = await ConfirmDirectAsync(Sr5RecoveryAction.Reserve, "reserve", "sr5-healing-plan-Stun",
                                "No currency cost.", Sr5RecoveryPhase.Reserved, starts);
                            Check(Buttons(page).Any(b => b.AutomationId == "sr5-healing-start") && reserved.Roll is null,
                                "Direct Reserve must expose Start without rolling.");
                            var directStarted = await ConfirmDirectAsync(Sr5RecoveryAction.Start, "start", "sr5-healing-start",
                                "Starting does not heal damage.", Sr5RecoveryPhase.Started, starts);
                            Check(Buttons(page).Any(b => b.AutomationId == "sr5-healing-roll") && directStarted.Roll is null
                                && SessionPlayEncoding.Digest(directStarted.Reservation) == SessionPlayEncoding.Digest(reserved.Reservation),
                                "Direct Start must preserve the reservation and expose one Roll.");
                            directRoll = await ConfirmDirectAsync(Sr5RecoveryAction.Roll, "roll", "sr5-healing-roll",
                                "Confirm this in-game interval is finished.", Sr5RecoveryPhase.Rolled, directStarted.Reservation.Plan.CompletesAtUtc);
                            Progress("review-single-production-roll");
                            CheckRolledPage(page, directRoll);
                            directSaved = await SavedAsync(live);
                            Check(directSaved.OperationCount == 3 && Rows(live).Count(row => row.Receipt?.Operation.Activity.Roll is not null) == 1
                                && SessionPlayEncoding.Digest(directRoll.Started) == SessionPlayEncoding.Digest(directStarted.Started),
                                "The chain must retain exactly one roll for the original started interval.");
                        }
                        finally { IssuedPageLifecycle(page, "OnDisappearing"); GC.KeepAlive(navigation); GC.KeepAlive(play); }
                    }

                    Progress("cold-direct-chain-readback");
                    await using (var cold = CreateRuntime())
                    {
                        await ReopenAsync(cold, liveId, directSaved);
                        CheckOriginalRows(cold);
                        var (page, navigation) = await OpenAsync(cold);
                        try
                        {
                            var retained = await ActivityAsync(cold, Sr5RecoveryPhase.Rolled);
                            Check(SessionPlayEncoding.Digest(retained) == SessionPlayEncoding.Digest(directRoll),
                                "Cold runtime readback replaced the original activity or single roll.");
                            CheckRolledPage(page, retained);
                            Check(await SavedAsync(cold) == directSaved, "Cold readback changed saved damage or recovery history.");
                            CheckOriginalRows(cold);
                        }
                        finally { IssuedPageLifecycle(page, "OnDisappearing"); GC.KeepAlive(navigation); }
                    }
                    ui.AssertHealthy();
                    Progress("passed");
                    return;
                }

                if (restartBeforeFirstReservation)
                {
                    CharacterWorkspaceId savedId;
                    SavedRestPageSnapshot beforeReserve;
                    Progress("prepare-first-week-before-restart");
                    await using (var fresh = CreateRuntime())
                    {
                        await PrepareFirstSavedRestAsync(fresh, account, Check, Progress, includePhysicalDamage: false);
                        savedId = fresh.Id;
                        beforeReserve = await SavedAsync(fresh);
                        Check(beforeReserve is { Physical: 0, Stun: 2, OperationCount: 0 },
                            "The fresh finalized runner must have only two saved Stun boxes and no recovery history.");
                    }

                    // The first recovery page and plan are opened only after the entire runtime is disposed.
                    NativeRecoveryReview originalReview;
                    Sr5RecoveryActivity reserved;
                    SavedRestPageSnapshot reservedSave;
                    async Task CheckOriginalReservationAsync(NativeRewardRuntime runtime)
                    {
                        var before = await SavedAsync(runtime);
                        var owner = account.Owner.Capture();
                        var command = originalReview.Review.Command with { ExplicitlyConfirmed = true };
                        var bridge = runtime.Services.GetRequiredService<ISr5SessionRecoveryBridge>();
                        Check(bridge is Sr5SessionRecoveryBridge, "Original-result lookup must use the production bridge.");
                        var recovered = await Task.Run(() =>
                        {
                            var owners = (IOwnerContextLeaseAccessor)account.Owner;
                            if (!owners.TryAcquire(owner, out var lease))
                                throw new InvalidOperationException("Original reservation owner lease unavailable.");
                            using (lease) return bridge.Recover(owner, lease!, runtime.Id.Value, command.Request.OperationId);
                        });
                        Check(recovered.Failure is null && recovered.Payload is { } receipt
                            && receipt.Intent.Command == command && receipt.Operation.Command == command
                            && receipt.Operation.CommandDigest == CharacterSr5NaturalRecoveryTransaction.Digest(command)
                            && receipt.Operation.RecordedRevision == beforeReserve.Revision
                            && receipt.Condition == originalReview.Screen.Session!.Canonical
                            && SessionPlayEncoding.Digest(receipt.Intent.Review) == SessionPlayEncoding.Digest(originalReview.SessionReview)
                            && SessionPlayEncoding.Digest(receipt.Operation.Activity) == SessionPlayEncoding.Digest(reserved),
                            "Original-ID lookup did not return the exact reserved command, review, activity and unchanged damage.");
                        Check(await SavedAsync(runtime) == before,
                            "Checking the original reservation changed saved damage or history, or queued another request.");
                    }

                    Progress("restart-before-first-plan");
                    await using (var reopened = CreateRuntime())
                    {
                        await ReopenAsync(reopened, savedId, beforeReserve);
                        var initial = await ReadAsync(reopened);
                        Check(initial.State.Activities.Count == 0
                            && initial.State.Tracks.Single(t => t.Track == CharacterSr5HealingTrack.Stun).Quote is
                                { CanPlan: true, DamageBoxesBefore: 2, DicePool: 7 },
                            "The reopened first week did not admit the original Stun reservation.");
                        var (page, navigation) = await OpenAsync(reopened);
                        try
                        {
                            var starts = initial.State.Calendar.Single().Start;
                            IssuedElements(page).OfType<DatePicker>().Single(p => p.AutomationId == "sr5-healing-date").Date = starts.UtcDateTime.Date;
                            IssuedElements(page).OfType<TimePicker>().Single(p => p.AutomationId == "sr5-healing-time").Time = starts.UtcDateTime.TimeOfDay;
                            Progress("page-review-original-reserve");
                            await TapAsync(page, "sr5-healing-plan-Stun");
                            originalReview = typeof(Sr5NaturalRecoveryPage).GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!
                                .GetValue(page) as NativeRecoveryReview
                                ?? throw new InvalidOperationException("Original reservation review unavailable.");
                            var command = originalReview.Review.Command with { ExplicitlyConfirmed = true };
                            Check(originalReview.SessionReview is not null && !originalReview.Review.Command.ExplicitlyConfirmed
                                && originalReview.Screen.Entry.Owner == account.Owner.Capture()
                                && command.Request.WorkspaceId == savedId && command.WorkspaceRevision == beforeReserve.Revision
                                && command.Request.Action == Sr5RecoveryAction.Reserve && command.Request.Track == CharacterSr5HealingTrack.Stun
                                && command.Request.OperationId != Guid.Empty && command.Request.ActivityId != Guid.Empty
                                && Buttons(page).Any(b => b.AutomationId == "sr5-healing-confirm")
                                && Copy(page).Contains("No currency cost.", StringComparison.Ordinal),
                                "The visible page did not issue an explicit original Stun reservation review.");
                            Check(await SavedAsync(reopened) == beforeReserve, "Planning or review wrote recovery history or damage.");

                            Progress("page-confirm-original-reserve-once");
                            await TapAsync(page, "sr5-healing-confirm");
                            var pending = new Sr5NaturalRecoveryJournal(Path.Combine(directory, "natural-recovery"))
                                .Read(account.Owner.Capture(), savedId);
                            if (pending is not null)
                            {
                                Check(pending.IsValid && pending.Matches(account.Owner.Capture(), savedId)
                                    && pending.Command == command && pending.CommandDigest == CharacterSr5NaturalRecoveryTransaction.Digest(command)
                                    && pending.SessionReview is not null
                                    && SessionPlayEncoding.Digest(pending.SessionReview) == SessionPlayEncoding.Digest(originalReview.SessionReview)
                                    && Buttons(page).Any(b => b.AutomationId == "sr5-healing-recover" && b.Text == "Check reservation")
                                    && Buttons(page).All(b => b.AutomationId is "sr5-healing-recover" or "sr5-healing-reload" or "sr5-healing-back"),
                                    "An unconfirmed reservation lost its original identity or offered another write.");
                                Progress("page-check-original-reservation-once");
                                await TapAsync(page, "sr5-healing-recover"); // Lookup only; never confirm or send Reserve again.
                            }

                            Progress("verify-single-reservation");
                            reserved = await ActivityAsync(reopened, Sr5RecoveryPhase.Reserved);
                            reservedSave = await SavedAsync(reopened);
                            Check(reserved.Quote.ActivityId == command.Request.ActivityId && reserved.Roll is null
                                && reserved.Reservation.Plan.StartsAtUtc == starts
                                && reservedSave is { Physical: 0, Stun: 2, OperationCount: 1 }
                                && reservedSave.Revision == beforeReserve.Revision
                                && Buttons(page).Any(b => b.AutomationId == "sr5-healing-start")
                                && !Buttons(page).Any(b => b.AutomationId is "sr5-healing-confirm" or "sr5-healing-recover"
                                    or "sr5-healing-plan-Stun" or "sr5-healing-roll" or "sr5-healing-complete"),
                                "Reserve did not persist exactly one original activity with unchanged damage and the next legal action.");
                            Progress("lookup-original-reservation");
                            await CheckOriginalReservationAsync(reopened);
                        }
                        finally { IssuedPageLifecycle(page, "OnDisappearing"); GC.KeepAlive(navigation); }
                    }

                    Progress("cold-reservation-readback");
                    await using (var cold = CreateRuntime())
                    {
                        await ReopenAsync(cold, savedId, reservedSave);
                        await CheckOriginalReservationAsync(cold);
                        var (page, navigation) = await OpenAsync(cold);
                        try
                        {
                            Progress("reload-without-replay");
                            await TapAsync(page, "sr5-healing-reload");
                            var retained = await ActivityAsync(cold, Sr5RecoveryPhase.Reserved);
                            Check(await SavedAsync(cold) == reservedSave
                                && SessionPlayEncoding.Digest(retained) == SessionPlayEncoding.Digest(reserved)
                                && Buttons(page).Any(b => b.AutomationId == "sr5-healing-start")
                                && !Buttons(page).Any(b => b.AutomationId is "sr5-healing-confirm" or "sr5-healing-recover"
                                    or "sr5-healing-plan-Stun" or "sr5-healing-roll" or "sr5-healing-complete"),
                                "Cold reopen or reload replayed the reservation, changed saved Stun or replaced the original activity.");
                        }
                        finally { IssuedPageLifecycle(page, "OnDisappearing"); GC.KeepAlive(navigation); }
                    }
                    ui.AssertHealthy();
                    Progress("passed");
                    return;
                }

                CharacterWorkspaceId id;
                SavedRestPageSnapshot startedSave;
                Sr5RecoveryActivity started;
                Progress("first-week-reserve-start");
                await using (var first = CreateRuntime())
                {
                    await PrepareFirstSavedRestAsync(first, account, Check, Progress);
                    id = first.Id;
                    var initial = await ReadAsync(first);
                    Check(initial.State.Activities.Count == 0 && initial.Session!.Canonical is { Physical: 3, Stun: 2 }
                        && initial.State.Tracks.Single(t => t.Track == CharacterSr5HealingTrack.Stun).Quote.CanPlan,
                        "The first calendar week did not admit the initial Stun recovery.");
                    var original = await SavedAsync(first);
                    Check(original.OperationCount == 0, "The first rest already has an operation.");
                    var (page, navigation) = await OpenAsync(first);
                    try
                    {
                        // Use the real campaign controls, seeded by the first saved calendar week.
                        var starts = initial.State.Calendar.Single().Start;
                        IssuedElements(page).OfType<DatePicker>().Single(p => p.AutomationId == "sr5-healing-date").Date = starts.UtcDateTime.Date;
                        IssuedElements(page).OfType<TimePicker>().Single(p => p.AutomationId == "sr5-healing-time").Time = starts.UtcDateTime.TimeOfDay;
                        Progress("page-review-confirm-reserve");
                        var reserved = await ReviewAndConfirmAsync(first, page, "sr5-healing-plan-Stun", "No currency cost.",
                            Sr5RecoveryPhase.Reserved, 2, original.Revision);
                        Check(reserved.Roll is null && reserved.Reservation.Plan.StartsAtUtc == starts,
                            "Reservation rolled dice or changed the requested campaign start.");
                        Progress("page-review-confirm-start");
                        started = await ReviewAndConfirmAsync(first, page, "sr5-healing-start", "Starting does not heal damage.",
                            Sr5RecoveryPhase.Started, 2, original.Revision);
                        Check(started.Quote.ActivityId == reserved.Quote.ActivityId && started.Roll is null,
                            "Starting recovery replaced the activity or rolled prematurely.");
                        startedSave = await SavedAsync(first);
                        Check(startedSave.OperationCount == 2 && Copy(page).Contains("Time alone does not heal.", StringComparison.Ordinal),
                            "The started page lost its saved rest or no-healing guidance.");
                    }
                    finally { IssuedPageLifecycle(page, "OnDisappearing"); GC.KeepAlive(navigation); }
                }

                // Dispose each entire Core/coordinator graph before creating its successor over the same files.
                SavedRestPageSnapshot rolledSave;
                Sr5RecoveryActivity rolled;
                Progress("offline-reopen-before-roll");
                await using (var second = CreateRuntime())
                {
                    await ReopenAsync(second, id, startedSave);
                    var (page, navigation) = await OpenAsync(second);
                    try
                    {
                        Check(SessionPlayEncoding.Digest(await ActivityAsync(second, Sr5RecoveryPhase.Started)) == SessionPlayEncoding.Digest(started),
                            "Offline reopen did not retain the exact started activity.");
                        Check(Buttons(page).Any(b => b.AutomationId == "sr5-healing-roll")
                            && !Buttons(page).Any(b => b.AutomationId is "sr5-healing-start" or "sr5-healing-complete"),
                            "The reopened rest did not offer exactly its next legal action.");
                        var finish = started.Reservation.Plan.CompletesAtUtc;
                        Check(finish > started.Reservation.Plan.StartsAtUtc, "The recovery interval is empty.");
                        IssuedElements(page).OfType<DatePicker>().Single(p => p.AutomationId == "sr5-healing-date").Date = finish.UtcDateTime.Date;
                        IssuedElements(page).OfType<TimePicker>().Single(p => p.AutomationId == "sr5-healing-time").Time = finish.UtcDateTime.TimeOfDay;
                        Progress("page-confirm-interval-finished-roll-once");
                        rolled = await ReviewAndConfirmAsync(second, page, "sr5-healing-roll", "Confirm this in-game interval is finished.",
                            Sr5RecoveryPhase.Rolled, 2, startedSave.Revision);
                        Check(rolled.Quote.ActivityId == started.Quote.ActivityId && rolled.Roll is { } roll
                            && roll.CompletedAtUtc == finish && roll.Hits >= 0 && roll.Hits <= 7,
                            "The retained roll is not for this completed interval.");
                        Check(!Buttons(page).Any(b => b.AutomationId == "sr5-healing-roll"), "A saved result permits a second roll.");
                        rolledSave = await SavedAsync(second);
                        Check(rolledSave.OperationCount == 3, "The single roll produced duplicate recovery operations.");
                    }
                    finally { IssuedPageLifecycle(page, "OnDisappearing"); GC.KeepAlive(navigation); }
                }

                SavedRestPageSnapshot finalSave;
                Sr5RecoveryActivity finalActivity;
                Progress("offline-reopen-retained-result");
                await using (var third = CreateRuntime())
                {
                    await ReopenAsync(third, id, rolledSave);
                    var (page, navigation) = await OpenAsync(third);
                    try
                    {
                        var retained = await ActivityAsync(third, Sr5RecoveryPhase.Rolled);
                        Check(SessionPlayEncoding.Digest(retained) == SessionPlayEncoding.Digest(rolled)
                            && !Buttons(page).Any(b => b.AutomationId == "sr5-healing-roll"), "Reopen replaced the result or offered a reroll.");
                        bool canComplete = retained.Completion?.CanComplete == true;
                        Check(Buttons(page).Any(b => b.AutomationId == "sr5-healing-complete") == canComplete,
                            "The page's Complete action disagrees with Core's saved completion authority.");
                        string hitWord = retained.Roll!.Hits == 1 ? "hit" : "hits";
                        Check(Copy(page).Contains($"Saved roll: {retained.Roll.Hits} {hitWord}.", StringComparison.Ordinal),
                            "The reopened page hid the actual saved hit count.");
                        if (retained.Roll.Glitch)
                        {
                            Check(!canComplete && Copy(page).Contains("Review the saved glitch with your GM.", StringComparison.Ordinal),
                                "A glitch authorized healing or lost its GM resolution guidance.");
                        }
                        else if (retained.Roll.Hits == 0)
                        {
                            Check(retained.Completion is { BoxesHealed: 0, DamageBoxesAfter: 2 }, "Zero hits authorized healing.");
                        }
                        if (canComplete)
                        {
                            Progress("page-review-confirm-complete");
                            finalActivity = await ReviewAndConfirmAsync(third, page, "sr5-healing-complete", "Apply the saved roll:",
                                Sr5RecoveryPhase.Completed, retained.Completion!.DamageBoxesAfter, rolledSave.Revision + 1);
                            Check(finalActivity.Completed is { DamageBoxesBefore: 2 } completed
                                && completed.DamageBoxesAfter == retained.Completion.DamageBoxesAfter
                                && SessionPlayEncoding.Digest(finalActivity.Roll!) == SessionPlayEncoding.Digest(retained.Roll),
                                "Completion did not apply exactly the retained result.");
                        }
                        else
                        {
                            finalActivity = retained;
                            Check(await SavedAsync(third) == rolledSave, "An incomplete or blocked result changed saved damage.");
                        }
                        finalSave = await SavedAsync(third);
                        Check(finalSave.OperationCount == (canComplete ? 4 : 3) && finalSave.Physical == 3,
                            "Completion duplicated an operation or changed the other damage track.");
                        Console.WriteLine($"FIRST_SAVED_REST_PAGE result hits={retained.Roll.Hits} glitch={retained.Roll.Glitch} completed={canComplete}");
                    }
                    finally { IssuedPageLifecycle(page, "OnDisappearing"); GC.KeepAlive(navigation); }
                }

                Progress("offline-final-readback-and-reload");
                await using (var last = CreateRuntime())
                {
                    await ReopenAsync(last, id, finalSave);
                    var (page, navigation) = await OpenAsync(last);
                    try
                    {
                        Check(SessionPlayEncoding.Digest(await ActivityAsync(last, finalActivity.Phase)) == SessionPlayEncoding.Digest(finalActivity),
                            "Final offline reopen changed the accepted activity.");
                        await TapAsync(page, "sr5-healing-reload");
                        Check(await SavedAsync(last) == finalSave
                            && SessionPlayEncoding.Digest(await ActivityAsync(last, finalActivity.Phase)) == SessionPlayEncoding.Digest(finalActivity)
                            && !Buttons(page).Any(b => b.AutomationId is "sr5-healing-roll" or "sr5-healing-complete" or "sr5-healing-confirm"),
                            "Reload changed the saved result, healed again or allowed another roll/completion.");
                        if (finalActivity.Phase == Sr5RecoveryPhase.Completed)
                            Check(IssuedElements(page).OfType<Label>().Single(l => Visible(l)
                                && l.AutomationId == "sr5-healing-completed-outcome")
                                .Text?.Contains($"Recovery saved: 2 → {finalSave.Stun} damage.", StringComparison.Ordinal) == true,
                                "The final page did not show the actual saved damage outcome.");
                    }
                    finally { IssuedPageLifecycle(page, "OnDisappearing"); GC.KeepAlive(navigation); }
                }
                ui.AssertHealthy();
                Progress("passed");
            }
            catch (Exception error)
            {
                Console.WriteLine($"{marker} stage={stage} failed={error.GetType().Name}");
                if (restartBeforeFirstReservation || directLiveChain)
                    throw new InvalidOperationException($"{marker} stage={stage} failed={error.GetType().Name} {directCounts}".TrimEnd());
                throw;
            }
            finally
            {
                CultureInfo.CurrentUICulture = culture;
                Directory.Delete(directory, recursive: true);
            }
        });
    }

    private sealed record SavedRestPageSnapshot(string Document, long Revision, int Physical, int Stun,
        string RecoveryRows, int OperationCount, string? LatestActivityDigest);

    // Dispatch observer only: every admitted result comes unchanged from the real production bridge.
    // Never let an original-result recovery repair a failed direct submission in this regression.
    public class DirectLiveRecoveryObserver : DispatchProxy
    {
        internal Sr5SessionRecoveryBridge Inner { get; set; } = null!;
        internal List<SessionNaturalRecoveryReview> Submissions { get; } = [];
        internal List<SessionNaturalRecoveryReceipt> Receipts { get; } = [];
        internal List<(string Character, Guid Operation, string Digest)> Acknowledgements { get; } = [];
        internal int RecoveryAttempts { get; private set; }
        internal int UnexpectedCalls { get; private set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            switch (method?.Name)
            {
                case nameof(ISr5SessionRecoveryBridge.Execute):
                    Submissions.Add((SessionNaturalRecoveryReview)args![2]!);
                    break;
                case nameof(ISr5SessionRecoveryBridge.ReadAcknowledged):
                    Acknowledgements.Add(((string)args![2]!, (Guid)args[3]!, (string)args[4]!));
                    break;
                case nameof(ISr5SessionRecoveryBridge.Read):
                case nameof(ISr5SessionRecoveryBridge.ReadSavedOutcome):
                    break;
                case nameof(ISr5SessionRecoveryBridge.Recover):
                    RecoveryAttempts++;
                    throw new InvalidOperationException("Direct live recovery must not perform an original-result lookup.");
                default:
                    UnexpectedCalls++;
                    throw new InvalidOperationException("Unexpected bridge call during direct live confirmation.");
            }
            try
            {
                var result = method!.Invoke(Inner, args);
                if (method.Name == nameof(ISr5SessionRecoveryBridge.Execute)
                    && result is SessionApiResult<SessionNaturalRecoveryReceipt> { IsImplemented: true, Failure: null, Payload: { } receipt })
                    Receipts.Add(receipt);
                return result;
            }
            catch (TargetInvocationException error) when (error.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                throw;
            }
        }
    }

    // Shared canonical setup: keep the original first-reservation assertions and request path intact.
    private static async Task PrepareFirstSavedRestAsync(NativeRewardRuntime runtime, ActualAccountFixture account,
        Action<bool, string> Check, Action<string> Progress, bool includePhysicalDamage = true)
    {
        var coordinator = runtime.Coordinator;
        await coordinator.InitializeAsync();
        await AccountStartupTask(coordinator).WaitAsync(TimeSpan.FromSeconds(15));

        Progress("prepare-priority-body4-will3");
        // Continue the existing real finalization fixture after its prerequisites, with the
        // incident's attributes. Every draft/receipt below is issued by Core.
        PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        var attributes = runtime.Services.GetRequiredService<ICharacterCreationAttributesService>();
        var attributeState = attributes.Load(new(runtime.Id)).Value!;
        var allocations = attributeState.Attributes.Select(a => new CharacterCreationAttributeAllocation(
            a.AttributeId, a.AttributeId switch { "BOD" => 3, "WIL" => 2, _ => 0 }, 0)).ToArray();
        var attributePreview = attributes.Preview(new(attributeState.Binding, allocations)).Value!;
        Check(attributePreview.Attributes.Single(a => a.AttributeId == "BOD").Current == 4
            && attributePreview.Attributes.Single(a => a.AttributeId == "WIL").Current == 3,
            "Core did not project Body 4 and Willpower 3.");
        Check(attributes.Confirm(new(attributePreview.Binding, allocations, attributePreview.PreviewDigest, true))
            .Outcome == CharacterCreationFoundationOutcomes.Success, "Attribute confirmation failed.");

        Progress("prepare-remaining-creation");
        var skills = runtime.Services.GetRequiredService<ICharacterCreationSkillsService>();
        var skillState = skills.Load(new(runtime.Id)).Value!;
        var native = skillState.Authority.KnowledgeSkills.First(s => s.CanBeNativeLanguage);
        CharacterCreationSkillAllocation[] skillAllocations =
            [new(native.SourceSkillId, CharacterCreationSkillKinds.Knowledge, null, null, true)];
        var skillPreview = skills.Preview(new(skillState.Binding, skillAllocations, [])).Value!;
        Check(skills.Confirm(new(skillPreview.Binding, skillAllocations, [], skillPreview.PreviewDigest,
            "first-rest-skills", true)).Outcome == CharacterCreationFoundationOutcomes.Success,
            "Skill confirmation failed.");
        var qualities = runtime.Services.GetRequiredService<ICharacterCreationQualitiesService>();
        var qualityPreview = qualities.Preview(new(qualities.Load(new(runtime.Id)).Value!.Binding, [])).Value!;
        Check(qualities.Confirm(new(qualityPreview.Binding, [], qualityPreview.PreviewDigest,
            "first-rest-qualities", Guid.NewGuid(), true)).Outcome == CharacterCreationFoundationOutcomes.Success,
            "Quality confirmation failed.");
        ConfirmActualFinalizationResources(runtime);
        var gear = runtime.Services.GetRequiredService<ICharacterCreationGearService>();
        var gearPreview = gear.Preview(new(gear.Load(new(runtime.Id)).Value!.Binding, [])).Value!;
        Check(gear.Confirm(new(gearPreview.Binding, [], gearPreview.PreviewDigest, "first-rest-gear", true))
            .Outcome == CharacterCreationGearOutcomes.Applied, "Gear confirmation failed.");

        Progress("finalize-career");
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        var ready = coordinator.LoadCreationFinalization().Value!;
        var finalReview = await coordinator.ReviewCreationFinalizationAsync(ready.Binding, FinalizationFixtureCash(ready));
        Check(finalReview.Value is { CanConfirm: true }, "Finalization review failed.");
        var finalized = await coordinator.ConfirmCreationFinalizationAsync(finalReview.Value!, "first-rest-finalization");
        Check(finalized.Outcome == CharacterCreationFinalizationOutcomes.Applied, "Finalization failed.");
        await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(w => w.Id == runtime.Id));
        Check(coordinator.State.Profile?.Created == true && !coordinator.State.IsDirty
            && coordinator.State.ContentRevision == coordinator.State.SavedRevision, "Career is not clean and saved.");

        foreach (var (track, filled) in new[]
            { (WorkspaceConditionMonitorTrack.Physical, 3), (WorkspaceConditionMonitorTrack.Stun, 2) })
        {
            if (track == WorkspaceConditionMonitorTrack.Physical && !includePhysicalDamage) continue;
            Progress("save-injury-" + track);
            await OpenJournalAccountMonitorAsync(runtime);
            var original = coordinator.State;
            Check(original.ActiveConditionMonitor is { CareerEditable: true }
                && original.ActiveConditionMonitor.Tracks.Single(t => t.Track == track).Filled == 0,
                "Expected an editable, initially uninjured track.");
            var saved = await coordinator.TryApplyAndSaveBoundConditionMonitorEditAsync(
                new(track, filled), original, () => true);
            Check(saved is not null && saved.ContentRevision == original.ContentRevision + 1
                && saved.SavedRevision == saved.ContentRevision, "Core did not acknowledge the saved injury.");
        }

        Progress("open-durable-play");
        var play = coordinator.CreateLocalPlayPresenter(() => coordinator.CaptureLocalPlayContext(1))
            ?? throw new InvalidOperationException("FIRST_SAVED_REST: durable Play presenter unavailable.");
        await play.LoadAsync(CancellationToken.None);
        Check(play.Screen.Frame is { } frame && play.IsCurrent(frame) && frame.Snapshot.Play is not null
            && play.Screen.LoadFailure is null && play.Screen.Pending is null, "Real Play did not open.");
        var owner = account.Owner.Capture();
        var ledger = runtime.Services.GetRequiredService<FileSessionLedgerStore>();
        Check(ReferenceEquals(ledger, runtime.Services.GetRequiredService<ISessionPlayStore>()),
            "Play and recovery must share the durable Core store.");
        Check(ledger.Inspect(owner.Owner, runtime.Id.Value, r => r?.ReadOrigin()) is not null,
            "Opening Play did not persist its origin.");

        Progress("save-first-calendar-week");
        var calendarAuthority = new RunnerSessionSr5DowntimeCalendarAuthority(coordinator);
        var calendar = await calendarAuthority.LoadAsync();
        Check(calendar.IsReady && calendar.Editor!.Weeks.Count == 0, "First Calendar authority unavailable.");
        var calendarSession = new Sr5DowntimeCalendarDesktopSession();
        calendarSession.Bind(calendar.Binding!, calendar.Editor!);
        Check(calendarSession.TryPreviewAdd(Guid.NewGuid(), 2078, 12, out _), "First week review rejected.");
        Check(calendarSession.State.Preview is not null
            && calendarSession.TryConfirm(calendarSession.State.Preview.PreviewDigest), "First week confirmation rejected.");
        var add = calendarSession.CreateAddRequest();
        Check(add is not null && await coordinator.ApplySr5DowntimeCalendarAsync(add), "First week was not saved.");
        var savedCalendar = await calendarAuthority.LoadAsync();
        Check(savedCalendar.IsReady && savedCalendar.Editor!.Weeks.Count == 1
            && !coordinator.State.IsDirty && coordinator.State.ContentRevision == coordinator.State.SavedRevision,
            "First week failed saved readback.");
    }

    private static void CheckLocalPlayDamageSummary()
    {
        var culture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var physical = new TrackerDefinition("physical", TrackerCategories.Condition, "Physical damage", 0, 0, 10, []);
            var condition = new SessionPlayConditionState5412(PhysicalMaximum: 10, StunMaximum: 10,
                Physical: 10, Stun: 2, Overflow: 2, Body: 4, OverflowLimit: 4, Stabilized: null, Health: null);
            foreach (var (filled, overflow) in new[] { (0, 0), (2, 0), (10, 0), (10, 2), (10, 4) })
                Require(Sr5LocalPlayPanel.TrackerText(new(physical, filled),
                    condition with { Physical = filled, Overflow = overflow })
                    == $"Physical damage: {filled}/10 · Overflow {overflow}/4",
                    "Display the ordinary Play track and overflow separately without double counting.");

            foreach (var inconsistent in new[] { null, condition with { Physical = 9 },
                condition with { PhysicalMaximum = 11 }, condition with { Overflow = -1 },
                condition with { OverflowLimit = 0 } })
                Require(Sr5LocalPlayPanel.TrackerText(new(physical, 10), inconsistent) == "Physical damage: 10 / 10",
                    "Do not infer overflow from a missing or inconsistent condition.");
            Require(Sr5LocalPlayPanel.TrackerText(new(physical with { TrackerId = "stun" }, 2), condition)
                == "Stun damage: 2 / 10", "Do not change the Stun track.");
            foreach (var (language, split) in new[]
            {
                ("de-AT", "Körperlicher Schaden: 10/10 · Überzähliger Schaden 2/4"),
                ("es-MX", "Daño físico: 10/10 · Desbordamiento 2/4")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                Require(Sr5LocalPlayPanel.TrackerText(new(physical, 10), condition) == split,
                    "Localize the split Play values.");
            }
        }
        finally { CultureInfo.CurrentUICulture = culture; }
    }

    // Display observations only. The real confirmation and lookup tests below
    // own the transition to Saved. A display fixture cannot issue a write.
    private static void CheckSavedAmmunitionReceipt(Sr5NaturalRecoveryPage page, CareerSocialEntry entry,
        SessionConditionTransferReview review, Sr5RecoveryScreen state, Sr5SessionRecoveryView session)
    {
        var ammo = new SessionPlayAmmoInventory(Guid.NewGuid(), Guid.NewGuid(), "Regular", 10, 7);
        var spare = new SessionPlayAmmoInventory(Guid.NewGuid(), Guid.NewGuid(), "Spare", 12, 12);
        var gun = new SessionPlayAmmoWeapon(Guid.NewGuid(), 1, "Sidearm", [new("clip", 10)], [ammo.GearId], ammo.GearId, 3, "clip");
        var idle = gun with { WeaponId = Guid.NewGuid(), DisplayName = "Other", LoadedGearId = Guid.Empty, LoadedRounds = 0 };
        var before = new SessionPlayAmmunition("before", [spare, ammo], [gun, idle]);
        var after = new SessionPlayAmmunition("after", [ammo with { TotalRounds = 9 }, spare], [idle, gun with { LoadedRounds = 2 }]);
        var settlement = new SessionAmmunitionSettlement5712(before, after, "history", [new("shot", "digest", ["event"])]);
        var original = review with { Ammunition = settlement };
        var type = typeof(Sr5NaturalRecoveryPage);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var status = type.GetField("_transferStatus", flags)!;
        var screen = type.GetField("_screen", flags)!;
        var stage = type.GetNestedType("TransferStage", BindingFlags.NonPublic)!;
        var previousStatus = status.GetValue(page);
        var previousScreen = screen.GetValue(page);
        var culture = CultureInfo.CurrentUICulture;
        Label? Display(string phase, bool pending = false, CareerSocialEntry? issued = null)
        {
            status.SetValue(page, Activator.CreateInstance(status.FieldType, issued ?? entry, original, Enum.Parse(stage, phase)));
            screen.SetValue(page, new NativeRecoveryScreen(entry, state, null, session,
                pending ? new Sr5ConditionTransferPending(original, true) : null));
            IssuedPageLifecycle(page, "Refresh");
            return IssuedElements(page).OfType<Label>().SingleOrDefault(x => x.AutomationId == "sr5-healing-saved-ammunition");
        }
        try
        {
            var label = Display("Saved");
            Require(label is { IsVisible: true, Text: { } copy }
                && copy.StartsWith("Saved ammunition changes", StringComparison.Ordinal)
                && copy.Contains("Regular: total 10 → 9; available 7 → 7.", StringComparison.Ordinal)
                && copy.Contains("Sidearm: loaded 3 Regular → 2 Regular", StringComparison.Ordinal)
                && !copy.Contains("Spare", StringComparison.Ordinal) && !copy.Contains("Other", StringComparison.Ordinal)
                && SemanticProperties.GetDescription(label) == copy,
                "The saved receipt must match changed rows by identity and show exactly the reviewed quantities.");
            var unloaded = new SessionPlayAmmunition("empty", [spare, ammo with { AvailableRounds = 10 }],
                [idle, gun with { LoadedGearId = Guid.Empty, LoadedRounds = 0 }]);
            var reload = Sr5AmmunitionSettlementSummary5712.SavedChanges(settlement with { Before = unloaded, After = before });
            Require(reload is not null && reload.Contains("Regular: total 10 → 10; available 10 → 7.", StringComparison.Ordinal)
                && reload.Contains("Sidearm: loaded 0 empty → 3 Regular", StringComparison.Ordinal),
                "A reload moves rounds into the clip without reducing the total.");
            Require(Sr5AmmunitionSettlementSummary5712.SavedChanges(settlement with { After = before }) is null
                && Sr5AmmunitionSettlementSummary5712.Lines(settlement).Any(line => line.Contains("Spare", StringComparison.Ordinal)),
                "Unchanged quantities need no receipt, but must remain visible during review.");
            foreach (var phase in new[] { "Checking", "Saving", "Refreshing", "Unresolved", "NotDispatched" })
                Require(Display(phase) is null, "An unresolved operation cannot display a saved ammunition receipt.");
            var stale = entry with { Runner = entry.Runner with { SavedRevision = entry.Runner.SavedRevision + 1 } };
            Require(Display("Saved", issued: stale) is null, "A different runner revision must retire the old receipt.");
            Require(Display("Saved", pending: true) is null, "The retained original must override an older success.");
            foreach (var (language, heading) in new[] { ("de-AT", "Gespeicherte Munitionsänderungen"), ("es-MX", "Cambios de munición guardados") })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                Require(Display("Saved")?.Text?.StartsWith(heading, StringComparison.Ordinal) == true,
                    "Localize the saved ammunition heading.");
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
            status.SetValue(page, previousStatus);
            screen.SetValue(page, previousScreen);
            IssuedPageLifecycle(page, "Refresh");
        }
    }

    public static async Task RunSavedHealingOutcomeAsync(string contentRoot)
    {
        CheckLocalPlayDamageSummary();
        await CheckPlayResultOwnerChangeAsync();
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(() => CheckCommittedHealingAsync(contentRoot, ui, returnReceipt: true));
        await ui.RunAsync(() => CheckConditionTransferRenderAsync(contentRoot, ui));
        await ui.RunAsync(async () =>
        {
            var culture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                var bridge = DispatchProxy.Create<ISr5SessionRecoveryBridge, SavedHealingOutcomeProbe>();
                var probe = (SavedHealingOutcomeProbe)(object)bridge;
                var preferences = new SavedHealingPreferences();
                var owners = new ControlledLinkedOwner();
                await using var runtime = new NativeRewardRuntime(contentRoot, durablePlay: true,
                    sessionRecovery: bridge, preferenceStore: preferences, linkedOwners: owners);
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync(await CreateRunContactImportAsync(contentRoot, Guid.NewGuid(), Guid.NewGuid()));
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                // Keep one genuine earlier revision available for the interrupted-dismissal fixture.
                long priorSave = runtime.Coordinator.State.SavedRevision;
                await runtime.Presenter.UpdateMetadataAsync(new UpdateWorkspaceMetadata(
                    "Recovery fixture", "Recovery", "An unrelated later save"), default);
                await runtime.Coordinator.SaveAsync();
                Require(priorSave > 0 && runtime.Coordinator.State.SavedRevision > priorSave,
                    "The saved recovery fixture needs a later local revision.");
                var entry = runtime.Coordinator.CaptureNaturalRecoveryEntry() ?? throw new Exception("Healing fixture requires a saved runner.");
                probe.Entry = entry;
                var start = new DateTimeOffset(2088, 1, 5, 9, 0, 0, TimeSpan.Zero);
                var activity = Guid.NewGuid();
                var quote = new CharacterSr5HealingQuote(runtime.Id, entry.Runner.SavedRevision, 1, activity,
                    CharacterSr5HealingTrack.Stun, 3, 3, 4, 7, [], 7, 0, TimeSpan.FromHours(1), start,
                    "runtime", "source", "content", "calendar", new("SR5", "recovery", "source"), [],
                    true, CharacterSr5HealingBlocker.None, "quote");
                var plan = new CharacterSr5HealingPlan(Guid.NewGuid(), activity, runtime.Id, entry.Runner.SavedRevision,
                    1, start, start.AddHours(1), "quote", "plan");
                var saved = new Sr5RecoveryActivity(quote, new(1, plan, start, "reservation", "receipt"), Sr5RecoveryPhase.Reserved, "auxiliary");
                probe.Saved = saved;

                // This runtime can read the prior result, but has no canonical recovery planner.
                var page = new Sr5NaturalRecoveryPage(runtime.Coordinator);
                var navigation = new NavigationPage(page);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                var outcome = IssuedElements(page).OfType<Label>().SingleOrDefault(x => x.AutomationId == "sr5-healing-saved-outcome");
                Require(outcome?.Text?.Contains("3 damage", StringComparison.Ordinal) == true
                    && outcome.Text.Contains("7 dice", StringComparison.Ordinal),
                    "A saved healing receipt must stay visible after current rules fail to load.");
                var buttons = IssuedElements(page).OfType<Button>().Where(x => x.IsEnabled).ToArray();
                var reload = buttons.Single(x => x.AutomationId == "sr5-healing-reload");
                Require(!buttons.Any(x => x.AutomationId is "sr5-healing-roll" or "sr5-healing-confirm" or "sr5-healing-complete"),
                    "A read-only saved outcome cannot enable a recovery action.");
                int reads = probe.Reads;
                probe.Saved = null;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(probe.Reads > reads && !IssuedElements(page).OfType<Label>().Any(x => x.AutomationId == "sr5-healing-saved-outcome"),
                    "Reload must clear the old outcome when no current receipt is returned.");
                Require(probe.UnexpectedCalls == 0, "Reading and reloading the saved result must never dispatch a write.");

                reads = probe.Reads;
                var staleEntry = entry with { Runner = entry.Runner with
                {
                    ContentRevision = entry.Runner.ContentRevision + 1,
                    SavedRevision = entry.Runner.SavedRevision + 1
                } };
                Require(await runtime.Coordinator.LoadSavedNaturalRecoveryOutcomeAsync(staleEntry, () => true, CancellationToken.None) is null
                    && probe.Reads == reads, "A stale saved revision must be refused before reading its receipt.");
                bool current = true;
                probe.Saved = saved;
                probe.AfterRead = () => current = false;
                try
                {
                    Require(await runtime.Coordinator.LoadSavedNaturalRecoveryOutcomeAsync(entry, () => current, CancellationToken.None) is null
                        && probe.Reads == reads + 1, "A receipt read that finishes after the page becomes stale must not be published.");
                }
                finally { probe.AfterRead = null; probe.Saved = null; }

                // Render observations only. These fixtures are not coordinator-issued mutation authority.
                var state = new Sr5RecoveryScreen(runtime.Id, entry.Runner.SavedRevision, "auxiliary", "ledger", [], [], []);
                void ShowRecovery(Sr5RecoveryScreen observation, Sr5SessionRecoveryView? session = null,
                    Sr5NaturalRecoveryPending? pending = null, Sr5ConditionTransferPending? transferPending = null)
                {
                    var screenField = typeof(Sr5NaturalRecoveryPage).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)
                        ?? throw new Exception("Recovery screen field was not found.");
                    screenField.SetValue(page, new NativeRecoveryScreen(entry, observation, pending, session, transferPending));
                    IssuedPageLifecycle(page, "Refresh");
                }
                string Copy() => string.Join("\n", IssuedElements(page).OfType<Label>().Select(x => x.Text));
                Button[] EnabledButtons() => IssuedElements(page).OfType<Button>().Where(x => x.IsEnabled).ToArray();
                void RequireNoRollOrHealing() => Require(!EnabledButtons().Any(x =>
                    x.AutomationId is "sr5-healing-roll" or "sr5-healing-confirm" or "sr5-healing-complete"),
                    "A blocker or unconfirmed result must not offer another roll or apply healing.");
                Label? AmmunitionStatus() => IssuedElements(page).OfType<Label>()
                    .SingleOrDefault(x => x.AutomationId == "sr5-healing-ammunition-status");

                var wounds = new SessionPlayConditionState5412(PhysicalMaximum: 10, StunMaximum: 10,
                    Physical: 3, Stun: 2, Overflow: 0, Body: 4, OverflowLimit: 4, Stabilized: null, Health: null);
                var conscious = wounds with { Health = SessionPlayCrashHealth.Conscious };
                var matching = new Sr5SessionRecoveryView(true, conscious, conscious, CanonicalRevision: entry.Runner.SavedRevision);
                const string matched = "Play and saved wounds match.";
                ShowRecovery(state, matching);
                Require(Copy().Contains(matched + " Physical 3/10 · Stun 2/10 · Overflow 0/4", StringComparison.Ordinal)
                    && !Copy().Contains("Current live wounds:", StringComparison.Ordinal),
                    "A saved, matching condition should appear once.");
                foreach (var separate in new[]
                {
                    matching with { Live = conscious with { Stun = 3 } },
                    matching with { CanonicalRevision = null },
                    matching with { Blocker = "Waiting for a saved condition." },
                    matching with { AmmunitionCheckpointPending = true },
                    new Sr5SessionRecoveryView(true, wounds, wounds, CanonicalRevision: entry.Runner.SavedRevision)
                })
                {
                    ShowRecovery(state, separate);
                    Require(!Copy().Contains(matched, StringComparison.Ordinal)
                        && Copy().Contains("Current live wounds:", StringComparison.Ordinal)
                        && Copy().Contains("Saved wounds:", StringComparison.Ordinal),
                        "Different, uncertain or incomplete observations require a separate comparison.");
                }
                var woundOnlySession = new Sr5SessionRecoveryView(true, wounds, wounds);
                var ammunition = new SessionPlayAmmunition("empty", [], []);
                const string ammunitionUnavailable = "Recorded Play ammunition is unavailable. Reload the saved runner before reviewing expenditure.";
                foreach (var emptySession in new[] { new Sr5SessionRecoveryView(false), woundOnlySession })
                {
                    ShowRecovery(state with { Tracks = [new(quote.Track, 3, 10, quote)] }, emptySession);
                    Require(AmmunitionStatus() is null && !Copy().Contains(ammunitionUnavailable, StringComparison.Ordinal)
                        && EnabledButtons().Any(x => x.AutomationId == "sr5-healing-plan-Stun"),
                        "No Play journal or a saved wound-only session must omit unrelated ammunition guidance and preserve recovery planning.");
                }
                Require(Copy().Contains("1 in-game hour ·", StringComparison.Ordinal),
                    "A one-hour Stun interval must use the singular.");
                var physical = quote with { Track = CharacterSr5HealingTrack.Physical, Interval = TimeSpan.FromHours(24) };
                ShowRecovery(state with { Tracks = [new(physical.Track, 3, 10, physical)] }, matching);
                Require(Copy().Contains("24 in-game hours ·", StringComparison.Ordinal),
                    "Longer rest intervals must retain the full duration.");
                foreach (var incompleteSession in new Sr5SessionRecoveryView?[]
                {
                    null,
                    woundOnlySession with { LiveAmmunition = ammunition },
                    woundOnlySession with { CanonicalAmmunition = ammunition },
                    woundOnlySession with { AmmunitionCheckpointPending = true }
                })
                {
                    ShowRecovery(state, incompleteSession);
                    Require(AmmunitionStatus()?.Text == ammunitionUnavailable,
                        "An unavailable session, one-sided ammunition record or pending checkpoint without projections must retain reload guidance.");
                }
                foreach (var (checkpointPending, expected) in new[]
                {
                    (false, "No unsaved recorded Play ammunition changes. Already saved expenditure will not be deducted again."),
                    (true, "Recorded Play ammunition has changes to review and save.")
                })
                {
                    ShowRecovery(state, woundOnlySession with { LiveAmmunition = ammunition,
                        CanonicalAmmunition = ammunition, AmmunitionCheckpointPending = checkpointPending });
                    Require(AmmunitionStatus()?.Text == expected,
                        "Present ammunition records must retain their saved or changed checkpoint status.");
                }

                ShowRecovery(state, new(true, Blocker: "Saved condition authority is unavailable."));
                Require(Copy().Contains("Current live wounds: Reload saved recovery", StringComparison.Ordinal)
                    && Copy().Contains("Saved wounds: Reload saved recovery", StringComparison.Ordinal)
                    && Copy().Contains("This action is unavailable or changed. Reload the saved runner and review again.", StringComparison.Ordinal),
                    "Omitting an unrelated ammunition status must preserve missing-condition guidance and the actual Play blocker.");
                RequireNoRollOrHealing();

                const string diagnostic = "session-recovery-custody-unavailable: internal-receipt-42";
                ShowRecovery(state with { UnavailableReason = diagnostic });
                Require(!Copy().Contains(diagnostic, StringComparison.Ordinal)
                    && Copy().Contains("Review the runner's wounds, campaign weeks and SR5 rules in Windows", StringComparison.Ordinal),
                    "An unavailable recovery observation must show a useful next step instead of a diagnostic.");
                RequireNoRollOrHealing();

                ShowRecovery(state, new(true, Blocker: diagnostic));
                Require(!Copy().Contains(diagnostic, StringComparison.Ordinal)
                    && Copy().Contains("Check any unconfirmed Play result", StringComparison.Ordinal),
                    "An unknown Play blocker must keep original-result guidance without exposing its identifier.");
                RequireNoRollOrHealing();

                var transfer = JsonSerializer.Deserialize<SessionConditionTransferReview>("{}")
                    ?? throw new Exception("Play save display fixture was not read.");
                CheckSavedAmmunitionReceipt(page, entry, transfer, state, matching);
                Console.WriteLine("PASS verified ammunition receipt rendering, reload, shot, pending and stale guards.");
                foreach (var transferSession in new Sr5SessionRecoveryView?[] { null, woundOnlySession })
                {
                    ShowRecovery(state, transferSession, transferPending: new(transfer, true));
                    Require(AmmunitionStatus()?.Text?.StartsWith("Your Play save is unconfirmed.", StringComparison.Ordinal) == true
                        && !Copy().Contains("readback", StringComparison.Ordinal)
                        && EnabledButtons().Any(x => x.AutomationId == "sr5-healing-condition-recover"
                            && x.Text == "Check original Play save result"),
                        "An unconfirmed Play save must retain its status and original-result check even without ammunition or a session projection.");
                    RequireNoRollOrHealing();
                }

                ShowRecovery(state, new(true, Blocker: "Recorded Play counters: Physical 3/10; Stun 2/10. "
                    + "This Play journal began without retained saved-condition authority."));
                Require(Copy().Contains("Keep this Play session.", StringComparison.Ordinal)
                    && Copy().Contains("import a separate corrected runner", StringComparison.Ordinal)
                    && Copy().Contains("Do not record the same damage again.", StringComparison.Ordinal)
                    && !Copy().Contains("authority", StringComparison.Ordinal),
                    "Legacy Play guidance must preserve the session and prevent duplicate damage without internal jargon.");
                RequireNoRollOrHealing();

                foreach (var (blocker, nextStep) in new[]
                {
                    (CharacterSr5HealingBlocker.NotCareerCharacter, "Save and reopen an SR5 Career runner"),
                    (CharacterSr5HealingBlocker.UnsupportedRuleset, "Save and reopen an SR5 Career runner"),
                    (CharacterSr5HealingBlocker.NoDamage, "No damage to heal."),
                    (CharacterSr5HealingBlocker.NoDicePool, "Review attributes and recovery modifiers in Windows"),
                    (CharacterSr5HealingBlocker.GlitchRequiresResolution, "Review the saved glitch with your GM."),
                    (CharacterSr5HealingBlocker.None, "Reload saved recovery to check which actions are available."),
                    ((CharacterSr5HealingBlocker)int.MaxValue, "Reload saved recovery to check which actions are available.")
                })
                {
                    var blocked = quote with { CanPlan = false, Blocker = blocker };
                    ShowRecovery(state with { Tracks = [new(quote.Track, 3, 10, blocked)] });
                    Require(Copy().Contains(nextStep, StringComparison.Ordinal)
                        && !Copy().Contains(blocker.ToString(), StringComparison.Ordinal)
                        && !EnabledButtons().Any(x => x.AutomationId?.StartsWith("sr5-healing-plan-", StringComparison.Ordinal) == true),
                        "Each blocked track must explain its next step and keep planning unavailable.");
                    RequireNoRollOrHealing();
                }

                var unknownTrack = quote with { Track = (CharacterSr5HealingTrack)int.MaxValue, CanPlan = false };
                ShowRecovery(state with { Tracks = [new(unknownTrack.Track, 3, 10, unknownTrack)] });
                Require(Copy().Contains("Unknown:", StringComparison.Ordinal)
                    && !Copy().Contains(int.MaxValue.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal),
                    "An unrecognized track must use a friendly fallback instead of a numeric enum code.");
                RequireNoRollOrHealing();

                var command = new Sr5RecoveryCommand(new(runtime.Id, Guid.NewGuid(), activity, Sr5RecoveryAction.Reserve,
                    quote.Track, start, start), "owner", entry.Runner.SavedRevision, "auxiliary", "ledger", "quote", "activity", true);
                var actionStatus = typeof(Sr5NaturalRecoveryPage).GetMethod("RecoveryActionStatus", BindingFlags.Static | BindingFlags.NonPublic)!;
                foreach (var (action, english) in new[]
                {
                    (Sr5RecoveryAction.Reserve, "Reserving recovery time…"),
                    (Sr5RecoveryAction.Start, "Starting rest…"),
                    (Sr5RecoveryAction.Roll, "Recording recovery roll…"),
                    (Sr5RecoveryAction.Complete, "Applying recovery…"),
                    (Sr5RecoveryAction.Cancel, "Cancelling recovery…")
                })
                {
                    Require((string?)actionStatus.Invoke(null, [action]) == english,
                        "Each confirmed recovery action must name the work being performed.");
                    foreach (var language in new[] { "de", "es" })
                    {
                        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                        Require(actionStatus.Invoke(null, [action]) is string localized && localized != english,
                            "Recovery stages must be translated in both supported phone languages.");
                    }
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
                }

                // Queue a real confirm tap behind the activation gate. The display review is
                // deliberately unissued: these progress observations must never grant a write.
                ShowRecovery(state);
                T RecoveryField<T>(string field) => (T)typeof(Sr5NaturalRecoveryPage)
                    .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                var progressScreen = RecoveryField<NativeRecoveryScreen>("_screen");
                var displayReview = JsonSerializer.Deserialize<Sr5RecoveryReview>(JsonSerializer.Serialize(new
                { Command = command with { ExplicitlyConfirmed = false }, Activity = saved }))!;
                var nativeReview = new NativeRecoveryReview(progressScreen, displayReview);
                typeof(Sr5NaturalRecoveryPage).GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, nativeReview);
                IssuedPageLifecycle(page, "Refresh");
                int reports = 0;
                Require(await runtime.Coordinator.ConfirmNaturalRecoveryAsync(nativeReview, () => true, CancellationToken.None, _ => reports++) is null
                    && reports == 0, "An unissued review must not report recovery or runner refresh.");
                var confirm = EnabledButtons().Single(x => x.AutomationId == "sr5-healing-confirm");
                var activation = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                    .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
                var reportStage = typeof(Sr5NaturalRecoveryPage).GetMethod("ReportRecoveryStage", BindingFlags.Instance | BindingFlags.NonPublic)!;
                long progressGeneration = RecoveryField<long>("_generation");
                var progressToken = RecoveryField<CancellationTokenSource>("_lifetime").Token;
                void Report(NativeRecoveryStage stage, long generation, CancellationToken token)
                    => reportStage.Invoke(page, [generation, token, stage]);
                Task? confirmClick = null;
                Label? progressLabel = null;
                await activation.WaitAsync();
                try
                {
                    confirmClick = ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
                    Require(!confirmClick.IsCompleted, "The confirm tap must remain queued for the progress observation.");
                    progressLabel = IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-healing-status");
                    Require(progressLabel.Text == "Reserving recovery time…"
                        && IssuedElements(page).OfType<ActivityIndicator>().Count(x => x.AutomationId == "sr5-healing-working" && x.IsRunning) == 1
                        && !Copy().Contains("Saving the confirmed action", StringComparison.Ordinal)
                        && !Copy().Contains("Checking your saved progress", StringComparison.Ordinal)
                        && Copy().Contains("reopen this runner’s Play changes and recovery with the same account", StringComparison.Ordinal)
                        && Copy().Contains("Do not repeat the action.", StringComparison.Ordinal),
                        "A queued reservation must show one specific status, one spinner and interruption guidance.");
                    Require(EnabledButtons().Any(x => x.AutomationId == "sr5-healing-back")
                        && EnabledButtons().All(x => x.AutomationId == "sr5-healing-back"),
                        "Busy recovery must keep action and reload controls disabled while allowing Back.");
                    long progressRender = RecoveryField<long>("_render");
                    int progressReads = probe.Reads, progressJournalReads = preferences.MutationReads;
                    Report(NativeRecoveryStage.CheckingOriginalResult, progressGeneration, progressToken);
                    Require(progressLabel.Text == "Checking original recovery result…", "Readback must have its own stage.");
                    Report(NativeRecoveryStage.RefreshingRunner, progressGeneration - 1, progressToken);
                    Report(NativeRecoveryStage.RefreshingRunner, progressGeneration, new CancellationToken(true));
                    var contextField = typeof(Sr5NaturalRecoveryPage).GetField("_context", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    contextField.SetValue(page, entry with { Runner = entry.Runner with { WorkspaceId = new(Guid.NewGuid().ToString("D")) } });
                    try { Report(NativeRecoveryStage.RefreshingRunner, progressGeneration, progressToken); }
                    finally { contextField.SetValue(page, entry); }
                    Require(progressLabel.Text == "Checking original recovery result…",
                        "Stale, cancelled and other-runner callbacks must not update progress.");
                    Report(NativeRecoveryStage.RefreshingRunner, progressGeneration, progressToken);
                    Require(progressLabel.Text == "Refreshing runner…" && !Copy().Contains("Time reserved.", StringComparison.Ordinal)
                        && RecoveryField<bool>("_busy") && RecoveryField<long>("_render") == progressRender
                        && ReferenceEquals(progressLabel, IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-healing-status"))
                        && probe.Reads == progressReads && preferences.MutationReads == progressJournalReads,
                        "Progress must update the existing label without resetting the busy page, reading again or claiming success.");
                }
                finally
                {
                    activation.Release();
                    if (confirmClick is not null) await JoinIssuedPageAsync(confirmClick);
                }
                Report(NativeRecoveryStage.CheckingOriginalResult, progressGeneration, progressToken);
                Require(progressLabel?.Text == "Refreshing runner…"
                    && !IssuedElements(page).OfType<Label>().Any(x => x.AutomationId == "sr5-healing-status")
                    && Copy().Contains("The result is unconfirmed.", StringComparison.Ordinal)
                    && !Copy().Contains("Time reserved.", StringComparison.Ordinal) && probe.UnexpectedCalls == 0,
                    "A rejected action must keep unconfirmed guidance and discard progress callbacks without claiming a save.");
                var reserved = state with { Activities = [saved] };
                ShowRecovery(reserved, pending: new(command, "command", true));
                Require(EnabledButtons().Any(x => x.AutomationId == "sr5-healing-recover" && x.Text == "Check reservation")
                    && !EnabledButtons().Any(x => x.AutomationId == "sr5-healing-start"),
                    "An unconfirmed reservation must keep its original-result check and withhold the start action.");
                RequireNoRollOrHealing();
                ShowRecovery(reserved);
                Require(EnabledButtons().Any(x => x.AutomationId == "sr5-healing-start" && x.Text == "Start reserved recovery"),
                    "Once the pending observation is cleared, ordinary recovery must remain accessible.");
                RequireNoRollOrHealing();

                var unresolved = state with { Activities = [saved with { Phase = Sr5RecoveryPhase.RollUnresolved }] };
                var rollCommand = command with { Request = command.Request with
                    { Action = Sr5RecoveryAction.Roll, GameTimeUtc = start.AddHours(1) } };
                ShowRecovery(unresolved, pending: new(rollCommand, "command", true));
                Require(EnabledButtons().Any(x => x.AutomationId == "sr5-healing-recover" && x.Text == "Check roll result")
                    && !EnabledButtons().Any(x => x.AutomationId == "sr5-healing-cancel"),
                    "An unconfirmed roll must keep the original-result check without allowing cancellation or another roll.");
                RequireNoRollOrHealing();
                ShowRecovery(unresolved);
                Require(Copy().Contains("Check the original roll result.", StringComparison.Ordinal)
                    && Copy().Contains("Do not roll again or apply healing", StringComparison.Ordinal)
                    && Copy().Contains("3 damage", StringComparison.Ordinal) && Copy().Contains("7 dice", StringComparison.Ordinal),
                    "An unconfirmed roll must keep its original interval and damage visible with a no-repeat instruction.");
                RequireNoRollOrHealing();

                foreach (var (hits, summary) in new[] { (0, "Saved roll: 0 hits."), (1, "Saved roll: 1 hit."), (2, "Saved roll: 2 hits.") })
                {
                    var glitch = new CharacterSr5HealingRollReceipt(Guid.NewGuid(), activity, 7,
                        [1, 1, 1, 1, 1, hits > 0 ? 5 : 2, hits > 1 ? 6 : 2],
                        hits, 5, true, hits == 0, start.AddHours(1), "start", "roll");
                    ShowRecovery(state with { Activities = [saved with { Phase = Sr5RecoveryPhase.Rolled, Roll = glitch }] });
                    Require(Copy().Contains(summary, StringComparison.Ordinal)
                        && Copy().Contains("Review the saved glitch with your GM.", StringComparison.Ordinal)
                        && Copy().Contains("Healing from this roll is unavailable here.", StringComparison.Ordinal)
                        && !Copy().Contains("resolution authority", StringComparison.Ordinal),
                        "A saved glitch must show the exact hits and explain the limitation without another roll or healing.");
                    RequireNoRollOrHealing();
                }

                var condition = JsonSerializer.Deserialize<SessionPlayConditionState5412>(
                    "{\"Physical\":3,\"PhysicalMaximum\":10,\"Stun\":2,\"StunMaximum\":10,\"Health\":2147483647}")
                    ?? throw new Exception("Condition display fixture was not read.");
                ShowRecovery(state, new(true, condition, condition));
                Require(Copy().Contains("health Unknown", StringComparison.Ordinal)
                    && !Copy().Contains("2147483647", StringComparison.Ordinal),
                    "An unrecognized health observation must use a friendly unknown label.");
                RequireNoRollOrHealing();

                var dead = condition with { Health = SessionPlayCrashHealth.Dead };
                ShowRecovery(state with { Tracks = [new(quote.Track, 3, 10, quote)] }, new(true, dead, dead));
                Require(Copy().Contains("health Dead", StringComparison.Ordinal)
                    && !EnabledButtons().Any(x => x.AutomationId?.StartsWith("sr5-healing-plan-", StringComparison.Ordinal) == true),
                    "Friendly health labels must preserve the existing prohibition on natural recovery after death.");
                RequireNoRollOrHealing();

                var homeOwner = Guid.NewGuid();
                var homeSource = Guid.NewGuid();
                var ai = new CharacterSheetAiConditionValues(new(2, 8),
                    new(homeOwner, homeSource, "source", "Selected Home", 6, new(3, 9)), 3, 3, 0, false, 0);
                ShowRecovery(state, new(true) { LiveAi = ai, CanonicalAi = ai });
                Require(Copy().Contains("Core 2/8", StringComparison.Ordinal)
                    && Copy().Contains("Home Matrix 3/9 · Selected Home", StringComparison.Ordinal)
                    && !Copy().Contains(homeOwner.ToString("D"), StringComparison.Ordinal)
                    && !Copy().Contains(homeSource.ToString("D"), StringComparison.Ordinal)
                    && !Copy().Contains("Home instance:", StringComparison.Ordinal)
                    && !Copy().Contains("Source:", StringComparison.Ordinal),
                    "Core/Home observations must keep the selected Home and damage visible without internal identifiers.");
                RequireNoRollOrHealing();
                Require(probe.UnexpectedCalls == 0, "Displaying friendly recovery guidance must never dispatch a write.");

                // Exercise all prerequisite controls in one render. Count actual
                // journal preference reads, including the partitioned journal.
                var prerequisiteNode = JsonSerializer.SerializeToNode(state)!;
                prerequisiteNode["Prerequisites"] = JsonSerializer.SerializeToNode(new
                {
                    Condition = Sr5RecoveryPrerequisiteState.Available,
                    Calendar = Sr5RecoveryPrerequisiteState.Available,
                    HasLegacyConditionLimits = true
                });
                var prerequisiteState = prerequisiteNode.Deserialize<Sr5RecoveryScreen>()
                    ?? throw new Exception("Recovery prerequisite fixture was not read.");
                var reservedWithoutLiveWounds = prerequisiteState with
                {
                    Activities = [saved],
                    Tracks = [new(physical.Track, 3, 10, physical), new(quote.Track, 3, 11, quote)]
                };
                foreach (var noJournal in new Sr5SessionRecoveryView?[] { null, new(false) })
                {
                    ShowRecovery(reservedWithoutLiveWounds, noJournal);
                    Require(Copy().Contains("Physical: 3/10 saved damage", StringComparison.Ordinal)
                        && Copy().Contains("Stun: 3/11 saved damage", StringComparison.Ordinal)
                        && EnabledButtons().Any(b => b.AutomationId == "sr5-healing-start"),
                        "Without a Play summary, a reserved rest must still show both saved damage tracks.");
                }
                ShowRecovery(prerequisiteState with { Activities = [saved] }, matching);
                Require(EnabledButtons().Any(b => b.AutomationId == "sr5-healing-start")
                    && !IssuedElements(page).Any(e => e.AutomationId is "sr5-healing-calendar" or "sr5-healing-open-live-play"),
                    "A reserved rest should lead to Start without locked setup controls.");
                ShowRecovery(prerequisiteState with { Activities = [saved with { Phase = Sr5RecoveryPhase.Started }] }, matching);
                var restControls = IssuedElements(page).Select(e => e.AutomationId).ToList();
                Require(restControls.IndexOf("sr5-healing-roll") >= 0
                    && restControls.IndexOf("sr5-healing-roll") < restControls.IndexOf("sr5-healing-time")
                    && restControls.IndexOf("sr5-healing-time") < restControls.IndexOf("sr5-healing-cancel"),
                    "Only interruption needs the time picker. Record the saved interval first.");
                int journalReads = preferences.MutationReads;
                ShowRecovery(prerequisiteState);
                Require(preferences.MutationReads == journalReads + 2,
                    "One prerequisite render must read each mutation journal once, not once per control.");
                Require(EnabledButtons().Any(x => x.AutomationId == "sr5-healing-open-live-play")
                    && IssuedElements(page).OfType<Button>().Count(x => x.AutomationId?.StartsWith("sr5-healing-record-", StringComparison.Ordinal) == true) == 2,
                    "Sharing the render observation must preserve live Play and both condition controls.");
                journalReads = preferences.MutationReads;
                ShowRecovery(prerequisiteState);
                Require(preferences.MutationReads == journalReads + 2,
                    "A later render must inspect the journals again.");
                var calendar = EnabledButtons().Single(x => x.AutomationId == "sr5-healing-calendar");
                Require(Array.IndexOf(EnabledButtons(), calendar) < Array.FindIndex(EnabledButtons(),
                    x => x.AutomationId == "sr5-healing-open-live-play"), "A missing week should come before optional damage edits.");
                Require(!IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-check-calendar"),
                    "Without a pending calendar request, the original-result check must stay hidden.");
                string pendingMutation = JsonSerializer.Serialize(new Sr5CareerMutationOwner(1,
                    Sr5CareerMutationDomains.DowntimeCalendar, entry.Runner.WorkspaceId.Value, entry.Runner.OwnerId,
                    Guid.NewGuid(), 2, entry.Runner.ContentRevision, new string('a', 64)));
                preferences.Set(SavedHealingPreferences.MutationKey, pendingMutation);
                try
                {
                    int navigationCount = navigation.Navigation.NavigationStack.Count;
                    journalReads = preferences.MutationReads;
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)calendar).SendClicked()));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(preferences.MutationReads > journalReads && navigation.Navigation.NavigationStack.Count == navigationCount,
                        "An already rendered calendar button must recheck a new pending mutation before navigating.");
                    ShowRecovery(prerequisiteState);
                    Require(!EnabledButtons().Any(x => x.AutomationId is "sr5-healing-calendar" or "sr5-healing-open-live-play"
                        || x.AutomationId?.StartsWith("sr5-healing-record-", StringComparison.Ordinal) == true),
                        "A new pending mutation must disable every prerequisite on the next render.");
                    Require(!IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-check-calendar"),
                        "A fabricated shared owner without its exact typed Applying journal must not offer a calendar check.");
                    Require(preferences.Get(SavedHealingPreferences.MutationKey, string.Empty) == pendingMutation,
                        "Rendering and rejecting stale navigation must preserve the pending journal.");
                }
                finally { preferences.Remove(SavedHealingPreferences.MutationKey); }

                // Retain a real, store-created Applying journal, but never dispatch its request
                // or manufacture a receipt. The recovery screen remains a display observation.
                var calendarLoad = await new RunnerSessionSr5DowntimeCalendarAuthority(runtime.Coordinator).LoadAsync();
                Require(calendarLoad.IsReady, "Pending calendar fixture needs the saved calendar: " + calendarLoad.Blocker);
                var calendarSession = new Sr5DowntimeCalendarDesktopSession();
                calendarSession.Bind(calendarLoad.Binding!, calendarLoad.Editor!);
                Require(calendarSession.TryPreviewAdd(Guid.NewGuid(), 2088, 1, out var calendarBlocker),
                    "Pending calendar preview failed: " + calendarBlocker);
                var calendarStore = Sr5DowntimeCalendarJournalStore.CreateDefault();
                var calendarBackend = new PreferencesSr5DowntimeCalendarJournalBackend();
                var mutationBackend = new PreferencesSr5CareerMutationOwnerBackend();
                Require(calendarBackend.Read() == string.Empty && mutationBackend.Read() == string.Empty,
                    "Pending calendar fixture must start without another retained journal.");
                string coreOwner = entry.Owner.Owner.NormalizedValue;
                try
                {
                    Require(calendarStore.TryWriteReview(calendarSession, entry.Runner.OwnerId, out var calendarReview,
                        out calendarBlocker, coreOwner), "Calendar review was not retained: " + calendarBlocker);
                    Require(calendarSession.TryConfirm(calendarSession.State.Preview!.PreviewDigest),
                        "Calendar fixture preview was not confirmed.");
                    var add = calendarSession.CreateAddRequest() ?? throw new Exception("Calendar add request was not created.");
                    var action = new WorkspaceCalendarAdd(add.ExpectedCalendarRevision, add.ExpectedSourceAuthorityDigest,
                        add.NewIdentity, add.RequestedFirstYear, add.RequestedFirstWeek);
                    var request = new WorkspaceWizardRequest(runtime.Id, entry.Runner.ContentRevision,
                        WorkspaceWizardTransaction.OperationIdentity(runtime.Id, entry.Runner.ContentRevision, action), action);
                    Require(calendarStore.TryBeginApplying(calendarReview, out var applying, out calendarBlocker, request, coreOwner),
                        "Calendar fixture did not enter Applying: " + calendarBlocker);
                    Require(applying.IsExact() && applying.Phase == Sr5DowntimeCalendarJournalPhase.Applying
                        && applying.Review.WorkspaceId == runtime.Id.Value && applying.CoreOwnerId == coreOwner
                        && applying.CoreRequest == request && applying.Receipt is null && applying.CommittedReceipt is null,
                        "The fixture must retain the exact original Core request without a receipt.");
                    string applyingBytes = calendarBackend.Read();
                    string ownerBytes = mutationBackend.Read();
                    var sharedOwner = JsonSerializer.Deserialize<Sr5CareerMutationOwner>(ownerBytes)!;
                    var ownerBackend = mutationBackend.For(sharedOwner);
                    Require(sharedOwner.WorkspaceId == applying.Review.WorkspaceId && sharedOwner.OwnerId == applying.OwnerId
                        && sharedOwner.ActionId == applying.ActionId && sharedOwner.ApplyingCheckpointVersion == applying.Version,
                        "The store must retain the matching shared mutation owner.");

                    void RequireEditsBlocked() => Require(!EnabledButtons().Any(x =>
                        x.AutomationId is "sr5-healing-calendar" or "sr5-healing-open-live-play"
                        || x.AutomationId?.StartsWith("sr5-healing-record-", StringComparison.Ordinal) == true),
                        "Checking an original calendar save must leave every edit and condition prerequisite disabled.");
                    void RequireNoCalendarCheck() => Require(!IssuedElements(page).Any(x =>
                        x.AutomationId == "sr5-healing-check-calendar"),
                        "Only the current runner's exact shared and typed Applying request may offer a calendar check.");
                    Button MatchingCalendarCheck()
                    {
                        int before = preferences.MutationReads;
                        ShowRecovery(prerequisiteState);
                        Require(preferences.MutationReads == before + 2,
                            "A pending calendar render must still inspect each shared mutation journal only once.");
                        RequireEditsBlocked();
                        return EnabledButtons().Single(x => x.AutomationId == "sr5-healing-check-calendar");
                    }
                    async Task RejectStaleCalendarCheckAsync(Button check, bool inspectJournal = true)
                    {
                        int navigations = navigation.Navigation.NavigationStack.Count;
                        int receiptReads = probe.Reads;
                        string retainedCalendar = calendarBackend.Read();
                        string retainedOwner = preferences.Get(SavedHealingPreferences.MutationKey, string.Empty);
                        string retainedPartition = preferences.Get(SavedHealingPreferences.PartitionedMutationKey, string.Empty);
                        int before = preferences.MutationReads;
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)check).SendClicked()));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require((!inspectJournal || preferences.MutationReads > before)
                            && navigation.Navigation.NavigationStack.Count == navigations && probe.Reads == receiptReads
                            && probe.UnexpectedCalls == 0 && calendarBackend.Read() == retainedCalendar
                            && preferences.Get(SavedHealingPreferences.MutationKey, string.Empty) == retainedOwner
                            && preferences.Get(SavedHealingPreferences.PartitionedMutationKey, string.Empty) == retainedPartition,
                            "A stale calendar check must revalidate without navigation, receipt lookup, dispatch or journal changes.");
                    }

                    _ = MatchingCalendarCheck();
                    Require(calendarBackend.Read() == applyingBytes && mutationBackend.Read() == ownerBytes,
                        "Rendering the calendar check must preserve both original journals.");
                    foreach (var rejected in new Sr5DowntimeCalendarJournal?[]
                    {
                        null,
                        Sr5DowntimeCalendarJournal.Sign(applying with { Phase = Sr5DowntimeCalendarJournalPhase.Review }),
                        Sr5DowntimeCalendarJournal.Sign(applying with { CoreRequest = null }),
                        Sr5DowntimeCalendarJournal.Sign(applying with { CoreOwnerId = null }),
                        Sr5DowntimeCalendarJournal.Sign(applying with { CoreOwnerId = coreOwner + "-other" }),
                        Sr5DowntimeCalendarJournal.Sign(applying with
                            { CoreRequest = request with { ExpectedContentRevision = request.ExpectedContentRevision + 1 } }),
                        applying with { JournalDigest = "invalid" }
                    })
                    {
                        var check = MatchingCalendarCheck();
                        if (rejected is null) calendarBackend.Remove();
                        else calendarBackend.Write(JsonSerializer.Serialize(rejected));
                        try
                        {
                            await RejectStaleCalendarCheckAsync(check);
                            ShowRecovery(prerequisiteState);
                            RequireNoCalendarCheck();
                            RequireEditsBlocked();
                        }
                        finally { calendarBackend.Write(applyingBytes); }
                    }
                    foreach (var rejected in new[]
                    {
                        sharedOwner with { Domain = Sr5CareerMutationDomains.DowntimeCalendar + "-other" },
                        sharedOwner with { WorkspaceId = Guid.NewGuid().ToString("D") },
                        sharedOwner with { OwnerId = Guid.NewGuid() },
                        sharedOwner with { ActionId = Guid.NewGuid() },
                        sharedOwner with { ApplyingCheckpointVersion = sharedOwner.ApplyingCheckpointVersion + 1 },
                        sharedOwner with { ExpectedContentRevision = sharedOwner.ExpectedContentRevision + 1 },
                        sharedOwner with { IdempotencyKey = new string(sharedOwner.IdempotencyKey[0] == '0' ? '1' : '0', 64) }
                    })
                    {
                        var check = MatchingCalendarCheck();
                        ownerBackend.Remove();
                        var otherBackend = mutationBackend.For(rejected);
                        otherBackend.Write(JsonSerializer.Serialize(rejected));
                        try
                        {
                            await RejectStaleCalendarCheckAsync(check);
                            ShowRecovery(prerequisiteState);
                            RequireNoCalendarCheck();
                            RequireEditsBlocked();
                        }
                        finally { otherBackend.Remove(); ownerBackend.Write(ownerBytes); }
                    }

                    var competingCheck = MatchingCalendarCheck();
                    var competingOwner = sharedOwner with { WorkspaceId = Guid.NewGuid().ToString("D"), ActionId = Guid.NewGuid() };
                    var competingBackend = mutationBackend.For(competingOwner);
                    competingBackend.Write(JsonSerializer.Serialize(competingOwner));
                    try
                    {
                        await RejectStaleCalendarCheckAsync(competingCheck);
                        ShowRecovery(prerequisiteState);
                        RequireNoCalendarCheck();
                        RequireEditsBlocked();
                    }
                    finally { competingBackend.Remove(); }

                    ShowRecovery(prerequisiteState, pending: new(command, "command", true));
                    RequireNoCalendarCheck();
                    ShowRecovery(prerequisiteState, transferPending: new(transfer, true));
                    RequireNoCalendarCheck();
                    ShowRecovery(prerequisiteState with { Activities = [saved] });
                    RequireNoCalendarCheck();

                    var staleContextCheck = MatchingCalendarCheck();
                    var contextField = typeof(Sr5NaturalRecoveryPage).GetField("_context", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    contextField.SetValue(page, entry with { Runner = entry.Runner with { WorkspaceId = new(Guid.NewGuid().ToString("D")) } });
                    try { await RejectStaleCalendarCheckAsync(staleContextCheck, inspectJournal: false); }
                    finally { contextField.SetValue(page, entry); }

                    var staleApplyingCheck = MatchingCalendarCheck();
                    // This controlled fixture never dispatched: returning its exact request to
                    // Review needs no invented save receipt. A new Applying version is distinct.
                    Require(calendarStore.TryReturnToReview(applying, out var returnedReview, out calendarBlocker),
                        "Unsubmitted calendar fixture did not return to Review: " + calendarBlocker);
                    Require(calendarStore.TryBeginApplying(returnedReview, out var successor, out calendarBlocker, request, coreOwner),
                        "Replacement Applying fixture was not retained: " + calendarBlocker);
                    Require(successor.IsExact() && successor.JournalDigest != applying.JournalDigest,
                        "A replacement Applying version must have its own exact journal identity.");
                    await RejectStaleCalendarCheckAsync(staleApplyingCheck);
                    var matchingCheck = MatchingCalendarCheck();
                    string retainedCalendar = calendarBackend.Read();
                    string retainedOwner = mutationBackend.Read();
                    string retainedPartition = preferences.Get(SavedHealingPreferences.PartitionedMutationKey, string.Empty);
                    var workspaceBefore = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                    int navigations = navigation.Navigation.NavigationStack.Count;
                    int receiptReads = probe.Reads;
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)matchingCheck).SendClicked()));
                    await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
                    Require(navigation.Navigation.NavigationStack.Count == navigations + 1,
                        "A matching original calendar check must navigate exactly once.");
                    var calendarPage = navigation.Navigation.NavigationStack.LastOrDefault() as Sr5DowntimeCalendarWizardPage
                        ?? throw new Exception("The original calendar check did not open the real Calendar destination.");
                    try
                    {
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(calendarPage, "OnAppearing")));
                        await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
                        void RequireOriginalCalendarCheck()
                        {
                            var original = CalendarField<Sr5DowntimeCalendarJournal>(calendarPage, "_journal");
                            var visible = MinimalVisible(calendarPage).ToArray();
                            Require(CalendarField<string>(calendarPage, "_checkJournalDigest") == successor.JournalDigest
                                && original.IsExact() && original.JournalDigest == successor.JournalDigest
                                && original.Phase == Sr5DowntimeCalendarJournalPhase.Applying && original.CoreRequest == request
                                && original.Receipt is null && original.CommittedReceipt is null
                                && CalendarField<WorkspaceWizardResult?>(calendarPage, "_recordedResult") is null
                                && CalendarField<bool>(calendarPage, "_outcomeUnknown")
                                && visible.OfType<Label>().Any(x => x.AutomationId == "sr5-downtime-calendar-outcome-unknown"
                                    && x.Text.Contains("The save is unresolved.", StringComparison.Ordinal))
                                && !visible.Any(x => x.AutomationId == "sr5-downtime-calendar-receipt"),
                                "Checking the exact unsubmitted original must show an unresolved save without inventing a receipt.");
                        }
                        void RequireReadOnlyCalendarCheck()
                        {
                            var visible = MinimalVisible(calendarPage).ToArray();
                            Require(!visible.Any(x => x is Entry or Microsoft.Maui.Controls.Editor or Picker or CheckBox
                                || x.AutomationId is "sr5-downtime-calendar-review" or "sr5-downtime-calendar-apply"
                                    or "sr5-downtime-calendar-edit-review" or "sr5-downtime-calendar-discard-review"
                                    or "sr5-downtime-calendar-clear-applied" or "sr5-downtime-lifestyles"
                                    or "sr5-downtime-training" or "sr5-downtime-training-card"
                                || x.AutomationId?.StartsWith("sr5-training-", StringComparison.Ordinal) == true),
                                "The original calendar check must hide save, edit, training and discard controls.");
                            Require(calendarBackend.Read() == retainedCalendar && mutationBackend.Read() == retainedOwner
                                && preferences.Get(SavedHealingPreferences.PartitionedMutationKey, string.Empty) == retainedPartition
                                && probe.Reads == receiptReads && probe.UnexpectedCalls == 0,
                                "Checking the original calendar save must preserve both retained journals without recovery writes.");
                            var workspaceAfter = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                            RequireSameRewardDocument(workspaceBefore, workspaceAfter);
                            Require(workspaceBefore.LastUpdatedUtc == workspaceAfter.LastUpdatedUtc
                                && runtime.Coordinator.State.WorkspaceId == runtime.Id
                                && runtime.Coordinator.State.ContentRevision == entry.Runner.ContentRevision
                                && runtime.Coordinator.State.SavedRevision == entry.Runner.SavedRevision,
                                "Checking the original calendar save must leave the saved workspace and selected revision unchanged.");
                        }
                        RequireOriginalCalendarCheck();
                        RequireReadOnlyCalendarCheck();

                        IssuedPageLifecycle(calendarPage, "OnDisappearing");
                        Require(CalendarField<string>(calendarPage, "_checkJournalDigest") == successor.JournalDigest,
                            "Leaving the original calendar check must retain its exact request identity for re-entry.");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(calendarPage, "OnAppearing")));
                        await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
                        RequireOriginalCalendarCheck();
                        RequireReadOnlyCalendarCheck();

                        IssuedPageLifecycle(calendarPage, "OnDisappearing");
                        // The fixture remains unsubmitted; replace it through the real store while the page is away.
                        Require(calendarStore.TryReturnToReview(successor, out var reentryReview, out calendarBlocker),
                            "Unsubmitted re-entry fixture did not return to Review: " + calendarBlocker);
                        Require(calendarStore.TryBeginApplying(reentryReview, out var replacement, out calendarBlocker, request, coreOwner),
                            "Replacement re-entry fixture was not retained: " + calendarBlocker);
                        Require(replacement.IsExact() && replacement.JournalDigest != successor.JournalDigest,
                            "The replacement must be a distinct exact Applying journal.");
                        retainedCalendar = calendarBackend.Read();
                        retainedOwner = mutationBackend.Read();
                        retainedPartition = preferences.Get(SavedHealingPreferences.PartitionedMutationKey, string.Empty);
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(calendarPage, "OnAppearing")));
                        await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
                        Require(CalendarField<string>(calendarPage, "_checkJournalDigest") == successor.JournalDigest
                            && CalendarField<Sr5DowntimeCalendarJournal?>(calendarPage, "_journal") is null
                            && CalendarField<WorkspaceWizardResult?>(calendarPage, "_recordedResult") is null
                            && !MinimalVisible(calendarPage).Any(x => x.AutomationId == "sr5-downtime-calendar-receipt"),
                            "Re-entry must reject a replacement Applying journal without rebinding the original check or displaying a receipt.");
                        RequireReadOnlyCalendarCheck();
                    }
                    finally
                    {
                        IssuedPageLifecycle(calendarPage, "OnDisappearing");
                        await JoinIssuedPageAsync(navigation.Navigation.PopAsync(animated: false));
                        await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
                    }
                }
                finally
                {
                    // Remove only this private, unsubmitted fixture; no resolved receipt is claimed.
                    calendarBackend.Remove();
                    preferences.Remove(SavedHealingPreferences.MutationKey);
                    preferences.Remove(SavedHealingPreferences.PartitionedMutationKey);
                }

                IssuedPageLifecycle(page, "OnDisappearing");
                reads = probe.Reads;
                probe.Saved = saved;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Require(probe.Reads == reads + 1 && IssuedElements(page).OfType<Label>().Any(x => x.AutomationId == "sr5-healing-saved-outcome"),
                    "A new appearance must read and display the saved receipt again without retaining the prior observation.");
                Require(probe.UnexpectedCalls == 0, "Saved-result and prerequisite observations must never dispatch a write.");
                IssuedPageLifecycle(page, "OnDisappearing");
                GC.KeepAlive(navigation);
                await CheckLoadedRecoveryHistoryAsync(runtime, ui, probe, entry, saved);
                await CheckRecoveryReloadFeedbackAsync(runtime, ui, probe, entry, command, saved);
                await CheckPendingReservationFeedbackAsync(runtime, ui, owners, probe, entry, command, saved, priorSave);
            }
            finally { CultureInfo.CurrentUICulture = culture; }
        });
        await ui.RunAsync(() => CheckCommittedHealingAsync(contentRoot, ui, returnReceipt: false));
    }

    private static async Task CheckRetainedTransferGateWaitAsync(NativeRewardRuntime runtime, CareerSocialEntry entry,
        Sr5ConditionTransferPending pending, Action unchanged)
    {
        var coordinator = runtime.Coordinator;
        var coordinatorType = typeof(RunnerSessionCoordinator);
        var activation = (SemaphoreSlim)coordinatorType.GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
        var stateProperty = runtime.Presenter.GetType().GetProperty(nameof(runtime.Presenter.State))!;
        var generationField = coordinatorType.GetField("_afterRunRewardSelectionGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var workspaceField = coordinatorType.GetField("_afterRunRewardObservedWorkspace", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var state = runtime.Presenter.State;
        var generation = generationField.GetValue(coordinator);
        var workspace = workspaceField.GetValue(coordinator);
        foreach (var route in new[] { "opening", "checked transfer", "checked review" })
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Task<NativeRecoveryScreen?> Load(Func<bool> current) => coordinator.LoadRetainedNaturalRecoveryCheckAsync(
                entry, current, timeout.Token, openingPage: route == "opening",
                checkedTransfer: route == "checked transfer" ? pending : null,
                checkedTransferReview: route == "checked review" ? pending.Review : null);
            var admitted = await Load(() => true).WaitAsync(timeout.Token);
            Require(admitted is { Session: null, Pending: null, TransferPending: not null }
                && pending.SameOriginal(admitted.TransferPending),
                $"The matching {route} must admit the retained original before testing gate invalidation.");
            unchanged();
            foreach (bool changeRunner in new[] { false, true })
            {
                bool current = true;
                Task<NativeRecoveryScreen?>? queued = null;
                await activation.WaitAsync(timeout.Token);
                try
                {
                    try
                    {
                        queued = Load(() => current);
                        Require(!queued.IsCompleted, $"A retained {route} must wait for the activation gate.");
                        if (changeRunner)
                        {
                            stateProperty.SetValue(runtime.Presenter, state with
                            {
                                WorkspaceId = new CharacterWorkspaceId(Guid.NewGuid().ToString("D"))
                            });
                            Require(current && !coordinator.IsNaturalRecoveryEntryCurrent(entry),
                                "The queued runner-switch case must invalidate coordinator selection while its page callback stays current.");
                        }
                        else current = false;
                    }
                    finally { activation.Release(); }
                    Require(await queued!.WaitAsync(timeout.Token) is null,
                        $"A retired page or changed runner must not receive a queued retained {route}.");
                    unchanged();
                }
                finally
                {
                    // This fixture-only selection change must not invalidate later cases.
                    // Join admission before restoring the original selection generation.
                    try { if (queued is { IsCompleted: false }) await queued.WaitAsync(TimeSpan.FromSeconds(5)); }
                    finally
                    {
                        stateProperty.SetValue(runtime.Presenter, state);
                        generationField.SetValue(coordinator, generation);
                        workspaceField.SetValue(coordinator, workspace);
                    }
                }
            }
        }
    }

    private static async Task CheckPlayResultOwnerChangeAsync()
    {
        using var fixture = new ActualAccountFixture();
        await fixture.Owner.InitializeAsync();
        var writer = (SemaphoreSlim)fixture.Account.GetType()
            .GetField("_credentialCommitGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Account)!;
        foreach (bool cancel in new[] { true, false })
        {
            var owner = fixture.Owner.Capture();
            using var stop = new CancellationTokenSource();
            var entering = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int attempts = 0;
            Task<bool> admitted;
            Require(await writer.WaitAsync(TimeSpan.FromSeconds(5)), "Expected a free synthetic credential gate.");
            try
            {
                admitted = fixture.Owner.RunSingleLeaseSaveStepAsync(owner, () =>
                {
                    Interlocked.Increment(ref attempts);
                    entering.SetResult();
                    if (!fixture.Owner.TryAcquire(owner, out var lease)) return false;
                    lease.Dispose();
                    return true;
                }, stop.Token);
                await entering.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (cancel) stop.Cancel();
                else
                {
                    fixture.Account.OwnerAuthority.Invalidate();
                    fixture.Account.OwnerAuthority.PublishLocal();
                    Require(fixture.Owner.Capture() != owner, "Expected a new local account revision.");
                }
            }
            finally { writer.Release(); }
            Require(!await admitted.WaitAsync(TimeSpan.FromSeconds(10)) && attempts == 1,
                "A cancelled or replaced Play owner acquired a lease or retried the result check.");
        }
        Require(fixture.Requests == 0, "A local result check contacted the account service.");
        Console.WriteLine("PASS Play result admission refuses cancellation and a replaced account revision.");
    }

    private static async Task CheckConditionTransferRenderAsync(string contentRoot, IssuedPageUiContext ui)
    {
        var culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        void Check(bool success, string message) => Require(success, "CONDITION_TRANSFER_RENDER: " + message);
        using var account = new ActualAccountFixture();
        account.BeforeStatus = _ => throw new HttpRequestException("Offline recovery fixture");
        account.BeforePoll = _ => throw new HttpRequestException("Offline recovery fixture");
        await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true, durablePlay: true,
            creationFinalization: true, accountService: account.Account, linkedOwners: account.Owner, realNaturalRecovery: true);
        var bridgeField = typeof(RunnerSessionCoordinator).GetField("_sessionRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var screenField = typeof(Sr5NaturalRecoveryPage).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var busyField = typeof(Sr5NaturalRecoveryPage).GetField("_busy", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var renderField = typeof(Sr5NaturalRecoveryPage).GetField("_render", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var realBridge = runtime.Services.GetRequiredService<ISr5SessionRecoveryBridge>();
        var bridge = DispatchProxy.Create<ISr5SessionRecoveryBridge, ConditionTransferRenderProbe>();
        var probe = (ConditionTransferRenderProbe)(object)bridge;
        probe.Inner = realBridge;
        var journal = new Sr5NaturalRecoveryJournal(Path.Combine(runtime.StateDirectory, "natural-recovery"));
        var transferClock = new DamageSaveFeedbackClock();
        DamageSaveFeedbackTimer? transferTimer = null;
        int transferTimerCreations = 0;
        Sr5NaturalRecoveryPage NewPage() => new(runtime.Coordinator, transferClock,
            () =>
            {
                transferTimerCreations++;
                return transferTimer = new DamageSaveFeedbackTimer();
            });
        var page = NewPage();
        var navigation = new NavigationPage(page);
        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
        const string savedStatus = "Play condition saved. Review natural recovery below.";
        const string unresolvedStatus = "Your Play save is unconfirmed. Check the original result. Do not save these changes again.";
        const string unverifiedCheckStatus = "Chummer couldn't retrieve the original Play save result. Your review is still here. Do not save these changes again.";
        const string unmatchedCheckStatus = "Chummer couldn't match the Play save result to this review. Keep this review and do not save these changes again.";
        const string unverifiedRunnerStatus = "Chummer found the original Play save result but couldn't finish checking the saved runner. Do not save these changes again.";
        void CheckTransferStatus(string expected)
        {
            var labels = IssuedElements(page).OfType<Label>().ToArray();
            var statuses = labels.Where(label => label.AutomationId is "sr5-healing-condition-status" or "sr5-healing-ammunition-status").ToArray();
            Check(statuses.Length == 1 && statuses[0].IsVisible && statuses[0].Text == expected
                && SemanticProperties.GetDescription(statuses[0]) == expected
                && labels.Count(label => label.Text == expected) == 1
                && !labels.Any(label => label.AutomationId == "sr5-healing-status"),
                "A transfer must have one visible, accessible, localized status without generic recovery progress.");
        }
        void CheckUnresolvedTransfer(bool checkedWithoutResult = false, string? incompleteStatus = null)
        {
            CheckTransferStatus(Sr5CareerFlowStrings.Text(incompleteStatus ?? (checkedWithoutResult ? unverifiedCheckStatus : unresolvedStatus)) + " "
                + Sr5CareerFlowStrings.Text(RunnerSessionCoordinator.PendingPlayReadOnlyNotice));
            var controls = IssuedElements(page).OfType<Button>().ToArray();
            Check(controls.Count(button => button.AutomationId == "sr5-healing-condition-recover" && button.IsEnabled) == 1
                && !controls.Any(button => button.AutomationId is "sr5-healing-condition-review" or "sr5-healing-condition-confirm")
                && !IssuedElements(page).OfType<Label>().Any(label => label.Text == Sr5CareerFlowStrings.Text(savedStatus)),
                "An unresolved original must offer checking, without another save, a saved claim or a duplicate pending status.");
        }
        void CheckInitialIncompleteTransfer(string expected)
        {
            CheckUnresolvedTransfer(incompleteStatus: expected);
            Check(typeof(Sr5NaturalRecoveryPage).GetField("_inspectionCandidate", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(page) is null
                && !IssuedElements(page).OfType<Button>().Any(button => button.AutomationId is
                    "sr5-healing-dismiss-transfer" or "sr5-healing-start" or "sr5-healing-roll" or "sr5-healing-complete"
                    or "sr5-healing-confirm" or "sr5-healing-cancel"
                    || button.AutomationId?.StartsWith("sr5-healing-plan-", StringComparison.Ordinal) == true),
                "Initial incomplete-check feedback must not authorize inspection, dismissal, retry or another recovery operation.");
        }
        void CheckInitialFeedbackScope(string expected)
        {
            var feedback = typeof(Sr5NaturalRecoveryPage).GetField("_unverifiedTransferCheck", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var generation = typeof(Sr5NaturalRecoveryPage).GetField("_generation", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var refresh = typeof(Sr5NaturalRecoveryPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var screen = (NativeRecoveryScreen)screenField.GetValue(page)!;
            var pending = screen.TransferPending!;
            var issuedFeedback = feedback.GetValue(page);
            long issuedGeneration = (long)generation.GetValue(page)!;
            var counts = (probe.Submits, probe.Lookups, probe.Reviews, probe.AbsenceReads, probe.LiveReads,
                probe.HistoryReads, probe.NaturalSubmits, probe.NaturalLookups, account.Requests);
            Check(issuedFeedback is not null, "An initial incomplete lookup must retain its exact feedback scope.");
            foreach (bool staleGeneration in new[] { false, true })
            {
                try
                {
                    if (staleGeneration) generation.SetValue(page, issuedGeneration + 1);
                    else screenField.SetValue(page, screen with
                    {
                        TransferPending = new Sr5ConditionTransferPending(pending.Review with { Digest = "different-review" },
                            screen.Entry.Owner.Owner.IsLocalSingleUser)
                    });
                    refresh.Invoke(page, null);
                    CheckUnresolvedTransfer();
                    Check(feedback.GetValue(page) is null
                        && !IssuedElements(page).OfType<Label>().Any(label =>
                            label.Text?.Contains(Sr5CareerFlowStrings.Text(expected), StringComparison.Ordinal) == true),
                        "Detailed initial feedback must be retired for a different retained review or page generation.");
                }
                finally
                {
                    generation.SetValue(page, issuedGeneration);
                    screenField.SetValue(page, screen);
                    feedback.SetValue(page, issuedFeedback);
                    refresh.Invoke(page, null);
                }
                CheckInitialIncompleteTransfer(expected);
            }
            Check(pending.SameOriginal(journal.ReadTransfer(screen.Entry.Owner, runtime.Id))
                && counts == (probe.Submits, probe.Lookups, probe.Reviews, probe.AbsenceReads, probe.LiveReads,
                    probe.HistoryReads, probe.NaturalSubmits, probe.NaturalLookups, account.Requests),
                "Changing only feedback scope must not read, save, check, inspect or dismiss the retained original.");
        }
        async Task TapAsync(string id, TaskCompletionSource? historyBarrier = null,
            bool expectDismissalRefresh = false)
        {
            var button = IssuedElements(page).OfType<Button>().Single(button => button.AutomationId == id && button.IsEnabled);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool transfer = id is "sr5-healing-condition-confirm" or "sr5-healing-condition-recover" or "sr5-healing-dismiss-transfer";
            int submits = probe.Submits, lookups = probe.Lookups, baselineLiveReads = probe.LiveReads;
            var statuses = new List<(long Render, string? Text, string? Description, bool Visible, bool Busy, int Submits, int Lookups, int LiveReads)>();
            bool preview = id == "sr5-healing-condition-review";
            bool compactWait = false;
            bool genericProgress = false;
            DamageSaveFeedbackTimer? issuedTimer = null;
            bool slowFeedback = false;
            void ObserveStatus(object? sender, ElementEventArgs args)
            {
                if ((preview || transfer) && !compactWait && busyField.GetValue(page) is true
                    && args.Element is Button { AutomationId: "sr5-healing-back", IsEnabled: true })
                {
                    var children = body.Children;
                    compactWait = children.OfType<Button>().All(control => ReferenceEquals(control, args.Element))
                        && children.OfType<Label>().Count() == 2
                        && children.OfType<ActivityIndicator>().Count(x => x.AutomationId == "sr5-healing-working" && x.IsRunning) == 1;
                    if (preview && transferTimer is { IsRunning: true } timer)
                    {
                        issuedTimer = timer;
                        var progress = children.OfType<Label>().Single(x => x.AutomationId == "sr5-healing-status");
                        string checking = Sr5CareerFlowStrings.Text("Checking live and saved condition…");
                        long render = (long)renderField.GetValue(page)!;
                        bool initialPreview = progress.Text == checking;
                        transferClock.Advance(5);
                        timer.Fire();
                        slowFeedback = initialPreview && progress.Text == checking + "
"
                            + Sr5CareerFlowStrings.Format("Still working. {0} s elapsed.", 5)
                            && (long)renderField.GetValue(page)! == render
                            && (probe.Submits, probe.Lookups, probe.LiveReads) == (submits, lookups, baselineLiveReads);
                    }
                }
                if (!transfer || args.Element is not Label label) return;
                if (label.AutomationId == "sr5-healing-status") genericProgress = true;
                if (label.AutomationId is "sr5-healing-condition-status" or "sr5-healing-ammunition-status")
                    statuses.Add(((long)renderField.GetValue(page)!, label.Text, SemanticProperties.GetDescription(label),
                        label.IsVisible, busyField.GetValue(page) is true, probe.Submits, probe.Lookups, probe.LiveReads));
                if (statuses.Count != 1 || issuedTimer is not null || label.AutomationId != "sr5-healing-condition-status") return;
                issuedTimer = transferTimer;
                if (issuedTimer is not { IsRunning: true }) return;
                string? initial = label.Text;
                transferClock.Advance(4);
                issuedTimer.Fire();
                if (label.Text != initial) return;
                transferClock.Advance(1);
                issuedTimer.Fire();
                slowFeedback = label.Text == initial + "\n" + Sr5CareerFlowStrings.Format("Still working. {0} s elapsed.", 5)
                    && SemanticProperties.GetDescription(label) == label.Text
                    && (long)renderField.GetValue(page)! == statuses[0].Render
                    && (probe.Submits, probe.Lookups, probe.LiveReads) == (submits, lookups, baselineLiveReads);
            }
            body.ChildAdded += ObserveStatus;
            try
            {
                var callback = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                bool busyControlsDisabled = busyField.GetValue(page) is not true
                    || IssuedElements(page).OfType<Button>().Where(control => control.AutomationId != "sr5-healing-back")
                        .All(control => !control.IsEnabled);
                if (id is "sr5-healing-condition-confirm" or "sr5-healing-condition-recover" or "sr5-healing-dismiss-transfer")
                {
                    // Use the first saved rest budget for durable work. Keep observing
                    // the one issued click with the render listener still attached.
                    using var timer = new CancellationTokenSource();
                    var progress = Task.Delay(TimeSpan.FromSeconds(30), timer.Token);
                    if (await Task.WhenAny(callback, progress) == progress && !callback.IsCompleted)
                    {
                        Console.WriteLine($"CONDITION_TRANSFER pendingMs={watch.ElapsedMilliseconds} action={id} "
                            + $"busy={busyField.GetValue(page)} renders={renderField.GetValue(page)} "
                            + $"submits={probe.Submits} lookups={probe.Lookups} history={probe.HistoryReads}");
                    }
                    timer.Cancel();
                    try { await callback.WaitAsync(TimeSpan.FromSeconds(60)); }
                    catch (TimeoutException)
                    {
                        // WaitAsync only times out the observer. Unblock and join the
                        // original click before disposal, preserving the failed deadline.
                        historyBarrier?.TrySetResult();
                        await JoinIssuedPageAsync(callback);
                        throw;
                    }
                }
                else await JoinIssuedPageAsync(callback);
                await ui.DrainDispatchedAsyncVoidAsync();
                if (transfer || preview)
                    Check(compactWait && issuedTimer is { IsRunning: false } && slowFeedback,
                        "The Play wait must expose Back beside timed progress before any review or action controls.");
                if (transfer)
                {
                    string initial = Sr5CareerFlowStrings.Text(id is "sr5-healing-condition-recover" or "sr5-healing-dismiss-transfer"
                        ? "Checking the original condition save…" : "Saving the reviewed live condition…");
                    Check(statuses.Count > 0 && statuses[0].Text == initial
                        && statuses[0].Submits == submits && statuses[0].Lookups == lookups,
                        "Saving/checking feedback must appear immediately, before submitting or looking up the original.");
                    Check(slowFeedback && issuedTimer is { IsRunning: false },
                        "Slow save and original check must update the issued label without reads or repaint, then stop the timer.");
                    Check(statuses.All(status => status.Visible && status.Description == status.Text)
                        && statuses.GroupBy(status => status.Render).All(render => render.Count() == 1)
                        && !genericProgress && busyControlsDisabled,
                        "Each transfer render must keep one accessible status and the existing disabled busy controls.");
                    Check(statuses.Where(status => status.Busy).All(status => status.Text?.Contains(
                        Sr5CareerFlowStrings.Text("Reload to check the original saved result."), StringComparison.Ordinal) != true),
                        "Busy transfer feedback must show progress rather than instructing an unavailable reload.");
                    if (id == "sr5-healing-dismiss-transfer")
                    {
                        string refreshing = Sr5CareerFlowStrings.Text("Refreshing runner…");
                        Check(statuses.Any(status => status.Text?.StartsWith(refreshing, StringComparison.Ordinal) == true)
                                == expectDismissalRefresh
                            && !IssuedElements(page).OfType<Label>().Any(label =>
                                label.Text?.StartsWith(refreshing, StringComparison.Ordinal) == true),
                            "Only dismissal with proof refreshes the runner. Its progress must clear after readback.");
                    }
                    Check(statuses.Where(status => status.Text?.StartsWith(Sr5CareerFlowStrings.Text(savedStatus), StringComparison.Ordinal) == true)
                        .All(status => status.Lookups == lookups + 1 && status.LiveReads >= baselineLiveReads + 1),
                        "Saved feedback must wait for the original lookup and a fresh authoritative condition readback.");
                }
                Console.WriteLine($"CONDITION_TRANSFER finishedMs={watch.ElapsedMilliseconds} action={id}");
            }
            finally { body.ChildAdded -= ObserveStatus; }
        }
        async Task SettledTapAsync(string id)
        {
            var previous = screenField.GetValue(page);
            var finished = new HashSet<long>();
            var busy = new Dictionary<string, HashSet<long>>
            {
                ["transfer"] = new(),
                ["reload"] = new(),
                ["history"] = new()
            };
            void CountBusyRender(object? sender, ElementEventArgs args)
            {
                if (args.Element is not ActivityIndicator { AutomationId: "sr5-healing-working" }
                    || busyField.GetValue(page) is not true
                    || previous is not NativeRecoveryScreen original
                    || !runtime.Coordinator.IsNaturalRecoverySelectionCurrent(original.Entry)) return;
                // This runner has saved wounds but no prior recovery result.
                // The history read is required and must produce no extra render.
                string phase = ReferenceEquals(screenField.GetValue(page), previous) ? "transfer"
                    : body.Children.OfType<Label>().Any(label => label.AutomationId == "sr5-healing-saved-outcome")
                        ? "history" : "reload";
                busy[phase].Add((long)renderField.GetValue(page)!);
            }
            void CountSettledRender(object? sender, ElementEventArgs args)
            {
                // Match the existing rest-confirmation observation: one count per
                // issued render of a new screen, excluding busy and review views.
                if (busyField.GetValue(page) is false && screenField.GetValue(page) is NativeRecoveryScreen next
                    && !ReferenceEquals(next, previous)) finished.Add((long)renderField.GetValue(page)!);
            }
            body.ChildAdded += CountBusyRender;
            body.ChildAdded += CountSettledRender;
            try { await TapAsync(id); }
            finally
            {
                body.ChildAdded -= CountBusyRender;
                body.ChildAdded -= CountSettledRender;
            }
            Check(finished.Count == 1, $"{id} rebuilt the settled screen {finished.Count} times instead of once.");
            foreach (var (phase, renders) in busy)
            {
                int expected = phase == "history" ? 0 : 1;
                Check(renders.Count == expected, $"{id} rendered {phase} {renders.Count} times, expected {expected}.");
            }
        }
        async Task<(long Revision, int Physical, int Stun, string Saved, string Transfers, int Count)> SnapshotAsync()
        {
            var owner = account.Owner.Capture();
            var store = FileWorkspaceStore.CreateWithRetainedRuleSources(runtime.StateDirectory,
                runtime.Services.GetRequiredService<ICharacterFileQueries>(),
                new FileWorkspaceStore.OriginTrustDomain(Path.Combine(runtime.StateDirectory, "app-no-backup", "workspace-origin-custody")));
            return await account.Owner.RunReadAsync(owner, () => store.WithCurrentRuleEnvironment(account.Owner, owner,
                runtime.Id, (saved, _) =>
                {
                    var monitor = CharacterCurrentConditionMonitorQuery.Project(saved, runtime.SourceResolver)
                        ?? throw new Exception("Expected actual saved condition authority.");
                    var rows = new FileSessionLedgerStore(runtime.StateDirectory).Inspect(owner.Owner, runtime.Id.Value,
                        reader => reader!.ReadConditionTransfers());
                    Check(saved.ContentRevision == saved.SavedRevision, "The saved runner became dirty.");
                    return (saved.SavedRevision, monitor.PhysicalFilled, monitor.StunFilled,
                        JsonSerializer.Serialize(new { saved.Document.State, saved.LastUpdatedUtc }), JsonSerializer.Serialize(rows), rows.Count);
                }), default);
        }
        async Task RecordHealingAsync(int physical, int stun)
        {
            var saved = await SnapshotAsync();
            var play = runtime.Coordinator.CreateLocalPlayPresenter(() => runtime.Coordinator.CaptureLocalPlayContext(1))
                ?? throw new Exception("Expected the real durable Play presenter.");
            await play.LoadAsync(CancellationToken.None);
            var frame = play.Screen.Frame ?? throw new Exception("Expected a current Play frame.");
            var before = frame.Snapshot.Play!.Condition5412 ?? throw new Exception("Expected retained Play condition.");
            var current = before.Current;
            Check(current.Overflow == 0, "Expected ordinary wounds before healing.");
            var treatment = new SessionPlayCrashRecoveryInput(SessionPlayCrashRecoveryKind.Healing,
                new(current.PhysicalMaximum, current.StunMaximum, physical, stun), current.Overflow, false,
                "Managed fixture", "Synthetic table healing result", 0, true, current.Physical, current.Stun, current.Overflow)
                { ExcessStunRemainder = current.ExcessStunRemainder };
            var command = new SessionPlayConditionCommand5412(before.InitialDigest, before.Revision,
                frame.Snapshot.Play.ReplicaCursor, Guid.NewGuid().ToString("D"), "Managed fixture",
                "Synthetic table healing result", true, null, treatment);
            var preview = SessionPlayConditionRecovery5412.Preview(before, command);
            Check(preview.Physical == physical && preview.Stun == stun, "Core rejected the synthetic table result.");
            await play.RecordCondition5412Async(frame, command, true, CancellationToken.None);
            Check(play.Screen.Pending is null && play.Screen.Frame?.Snapshot.Play?.Condition5412?.Current == preview
                && await SnapshotAsync() == saved, "Recording a live receipt changed saved wounds or left an unconfirmed Play action.");
        }
        void CheckSettled(int physical, int stun)
        {
            var screen = (NativeRecoveryScreen?)screenField.GetValue(page);
            Check(screen is { Pending: null, TransferPending: null, Session: { HasJournal: true, Blocker: null, NeedsTransfer: false } }
                && screen.Session.Live == screen.Session.Canonical && screen.Session.Live is { } live
                && live.Physical == physical && live.Stun == stun
                && screen.Session.CanonicalRevision == screen.Entry.Runner.SavedRevision
                && journal.Read(account.Owner.Capture(), runtime.Id) is null
                && journal.ReadTransfer(account.Owner.Capture(), runtime.Id) is null,
                "The settled screen must show verified saved wounds after clearing only the resolved original.");
            CheckTransferStatus(Sr5CareerFlowStrings.Text(savedStatus));
            Check(transferTimer is { IsRunning: false }
                && !IssuedElements(page).Any(element => element.AutomationId is "sr5-healing-working" or "sr5-healing-reload-status"),
                "A completed verified-save reload must stop progress and remove its loading controls.");
        }
        async Task ConfirmUnresolvedWithoutOptionalReadsAsync()
        {
            var optionalRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseOptional = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void BlockOptionalRead()
            {
                optionalRead.TrySetResult();
                releaseOptional.Task.GetAwaiter().GetResult();
            }
            int beforeLive = probe.LiveReads, beforeHistory = probe.HistoryReads;
            int beforeSubmits = probe.Submits, beforeLookups = probe.Lookups, beforeReviews = probe.Reviews;
            int beforeAbsence = probe.AbsenceReads, beforeNaturalSubmits = probe.NaturalSubmits,
                beforeNaturalLookups = probe.NaturalLookups;
            var reviewed = (NativeConditionTransferReview)typeof(Sr5NaturalRecoveryPage)
                .GetField("_transferReview", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            Check(reviewed.Screen.TransferPending is null,
                "The fresh confirmation regression must start without a pending transfer on its screen.");
            probe.BeforeHistoryRead = BlockOptionalRead;
            probe.BeforeLiveRead = BlockOptionalRead;
            Task confirming = TapAsync("sr5-healing-condition-confirm", releaseOptional);
            bool settledWithoutOptional;
            try
            {
                Task winner = await Task.WhenAny(confirming, optionalRead.Task);
                settledWithoutOptional = winner == confirming && !optionalRead.Task.IsCompleted;
            }
            finally
            {
                probe.BeforeHistoryRead = null;
                probe.BeforeLiveRead = null;
                releaseOptional.TrySetResult();
                await confirming;
            }
            var retained = journal.ReadTransfer(account.Owner.Capture(), runtime.Id);
            CheckInitialIncompleteTransfer(unverifiedCheckStatus);
            Check(settledWithoutOptional && busyField.GetValue(page) is false
                && screenField.GetValue(page) is NativeRecoveryScreen { Session: null, TransferPending: { } reread }
                && retained is not null && retained.SameOriginal(reread)
                && SessionPlayEncoding.Digest(retained.Review) == SessionPlayEncoding.Digest(reviewed.Review)
                && probe.LiveReads == beforeLive && probe.HistoryReads == beforeHistory
                && probe.Submits == beforeSubmits + 1 && probe.Lookups == beforeLookups + 1 && probe.Reviews == beforeReviews
                && probe.AbsenceReads == beforeAbsence && probe.NaturalSubmits == beforeNaturalSubmits
                && probe.NaturalLookups == beforeNaturalLookups && account.Requests == 0
                && !IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "sr5-healing-dismiss-transfer" && b.IsEnabled),
                "A fresh unresolved confirmation must release controls from its exact durable original, with one apply and no replay, "
                + "optional reads, saved claim or permission to dismiss an unknown result.");
        }
        try
        {
            foreach (string language in new[] { "de-DE", "es-ES" })
                foreach (string source in new[] { "Saving the reviewed live condition…", "Checking the original condition save…",
                    unresolvedStatus, savedStatus, "Core and Home damage saved. Recovery is unavailable for this runner." })
                    Check(Sr5CareerFlowStrings.Text(source, CultureInfo.GetCultureInfo(language)) is { Length: > 0 } translated
                        && translated != source, $"Missing {language} transfer status: {source}");
            await PrepareFirstSavedRestAsync(runtime, account, Check, _ => { });
            bridgeField.SetValue(runtime.Coordinator, bridge);
            await RecordHealingAsync(3, 1);
            var original = await SnapshotAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
            await TapAsync("sr5-healing-condition-review");
            var saveButton = body.Children.OfType<Button>().Single(b => b.AutomationId == "sr5-healing-condition-confirm");
            var backButton = body.Children.OfType<Button>().Single(b => b.AutomationId == "sr5-healing-back");
            var reviewRender = (long)renderField.GetValue(page)!;
            async Task RefuseHiddenSaveAsync()
            {
                Check(saveButton.IsEnabled && (long)renderField.GetValue(page)! == reviewRender,
                    "Setup requires the original save callback before disappearance or redraw.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)saveButton).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
                Check((long)renderField.GetValue(page)! == reviewRender && busyField.GetValue(page) is false
                    && probe.Submits == 0 && probe.Lookups == 0 && probe.Reviews == 1
                    && journal.ReadTransfer(account.Owner.Capture(), runtime.Id) is null,
                    "An obscured or detached confirmation started a save, checked a result or changed the review.");
            }
            foreach (bool modal in new[] { false, true })
            {
                var cover = new ContentPage();
                if (modal) await navigation.Navigation.PushModalAsync(cover, animated: false);
                else await navigation.PushAsync(cover, animated: false);
                Check(ReferenceEquals(modal ? page.Navigation.ModalStack.LastOrDefault()
                    : page.Navigation.NavigationStack.LastOrDefault(), cover) && body.Children.Contains(saveButton),
                    "Setup requires the review to stay attached behind the covering page.");
                await RefuseHiddenSaveAsync();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)backButton).SendClicked()));
                Check(ReferenceEquals(modal ? page.Navigation.ModalStack.LastOrDefault()
                    : page.Navigation.NavigationStack.LastOrDefault(), cover),
                    "A covered recovery page dismissed another page.");
                if (modal) await navigation.Navigation.PopModalAsync(animated: false);
                else await navigation.PopAsync(animated: false);
            }
            int saveIndex = body.Children.IndexOf(saveButton);
            body.Children.RemoveAt(saveIndex);
            await RefuseHiddenSaveAsync();
            body.Children.Insert(saveIndex, saveButton);
            int liveReads = probe.LiveReads, historyReads = probe.HistoryReads;
            await SettledTapAsync("sr5-healing-condition-confirm");
            var confirmed = await SnapshotAsync();
            Check(probe.Submits == 1 && probe.Lookups == 1 && probe.Reviews == 1
                && probe.LiveReads == liveReads + 1 && probe.HistoryReads == historyReads + 1
                && confirmed.Revision == original.Revision + 1 && confirmed is { Physical: 3, Stun: 1, Count: 1 },
                "Confirm must save once, check the original once and reuse its one verified live read while refreshing history.");
            CheckSettled(3, 1);
            Check(ReferenceEquals(((NativeRecoveryScreen)screenField.GetValue(page)!).Session, probe.LastLiveRead),
                "The automatic screen must bind the exact verified live readback.");
            liveReads = probe.LiveReads; historyReads = probe.HistoryReads;
            probe.LiveUnavailable = true;
            try { await TapAsync("sr5-healing-reload"); }
            finally { probe.LiveUnavailable = false; }
            Check(screenField.GetValue(page) is null && probe.LiveReads == liveReads + 1
                && probe.HistoryReads == historyReads + 1 && await SnapshotAsync() == confirmed,
                "Explicit reload must perform a fresh read and expose its failure instead of restoring the transfer snapshot.");

            await RecordHealingAsync(3, 0);
            liveReads = probe.LiveReads; historyReads = probe.HistoryReads;
            await TapAsync("sr5-healing-reload");
            Check(probe.LiveReads == liveReads + 1 && probe.HistoryReads == historyReads + 1
                && screenField.GetValue(page) is NativeRecoveryScreen { Session: { NeedsTransfer: true, Live.Stun: 0 } },
                "A later explicit reload must observe newly recorded live condition.");
            await TapAsync("sr5-healing-condition-review");
            probe.DropTransferResponse = true;
            probe.OriginalUnavailable = true;
            // Until the original can be checked, optional live observation is
            // unavailable too; no newer canonical revision may settle the save.
            probe.LiveUnavailable = true;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            await ConfirmUnresolvedWithoutOptionalReadsAsync();
            var pending = journal.ReadTransfer(account.Owner.Capture(), runtime.Id)
                ?? throw new Exception("A lost condition-save response must retain the original review.");
            var committed = await SnapshotAsync();
            Check(probe.Submits == 2 && probe.Lookups == 2 && probe.Reviews == 2
                && committed.Revision == confirmed.Revision + 1 && committed is { Physical: 3, Stun: 0, Count: 2 }
                && pending.SameOriginal(((NativeRecoveryScreen)screenField.GetValue(page)!).TransferPending),
                "Response loss must retain the exact original after one real save, without replaying it.");
            CheckUnresolvedTransfer(checkedWithoutResult: true);
            await TapAsync("sr5-healing-reload");
            CheckUnresolvedTransfer(checkedWithoutResult: true);
            Check(pending.SameOriginal(((NativeRecoveryScreen)screenField.GetValue(page)!).TransferPending)
                && probe.Submits == 2 && probe.Lookups == 2 && probe.Reviews == 2 && await SnapshotAsync() == committed,
                "Reload after a lost save response must retain the original without checking, resubmitting or changing saved state.");
            // A fresh page has no in-memory transfer status. The durable original
            // must restore the same unresolved choice in the current language.
            IssuedPageLifecycle(page, "OnDisappearing");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("es-ES");
            page = NewPage();
            navigation = new NavigationPage(page);
            body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
            liveReads = probe.LiveReads; historyReads = probe.HistoryReads;
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
            CheckUnresolvedTransfer();
            Check(pending.SameOriginal(((NativeRecoveryScreen)screenField.GetValue(page)!).TransferPending)
                && ((NativeRecoveryScreen)screenField.GetValue(page)!).Session is null
                && probe.LiveReads == liveReads && probe.HistoryReads == historyReads
                && probe.Submits == 2 && probe.Lookups == 2 && probe.Reviews == 2 && await SnapshotAsync() == committed,
                "Reopening must retain the exact unresolved original without optional reads, automatic checks, resubmission or changed wounds.");
            probe.DropTransferResponse = false;
            probe.OriginalUnavailable = false;
            probe.LiveUnavailable = false;
            liveReads = probe.LiveReads; historyReads = probe.HistoryReads;
            // Exercise the real credential gate on the first explicit lookup
            // after reopening the pending review. Keep the existing click and
            // exact receipt, byte, render and call-count checks below.
            var writer = (SemaphoreSlim)account.Account.GetType()
                .GetField("_credentialCommitGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(account.Account)!;
            Check(await writer.WaitAsync(TimeSpan.FromSeconds(5)), "Could not hold the credential writer before checking Play.");
            Task originalCheck;
            bool waitingForPlayOwner;
            try
            {
                originalCheck = SettledTapAsync("sr5-healing-condition-recover");
                await Task.WhenAny(originalCheck, Task.Delay(150));
                waitingForPlayOwner = !originalCheck.IsCompleted && busyField.GetValue(page) is true
                    && probe.Submits == 2 && probe.Lookups == 2 && probe.Reviews == 2;
            }
            finally { writer.Release(); }
            await originalCheck;
            Check(waitingForPlayOwner, "Play must wait for the same owner without dispatching or dropping the original check.");
            Check(probe.Submits == 2 && probe.Lookups == 3 && probe.Reviews == 2
                && probe.LiveReads == liveReads + 1 && probe.HistoryReads == historyReads + 1
                && await SnapshotAsync() == committed,
                "Check original result must reuse its one exact readback and read history without resubmitting or changing saved wounds or receipts.");
            CheckSettled(3, 0);
            Console.WriteLine("PASS Play recovers the original receipt once after a credential writer.");

            await RecordHealingAsync(2, 0);
            await TapAsync("sr5-healing-reload");
            await TapAsync("sr5-healing-condition-review");
            var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            probe.BeforeHistoryRead = () =>
            {
                var activation = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                    .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
                Check(activation.CurrentCount == 0, "The post-transfer history and screen preparation must retain the resolving activation gate.");
                reading.TrySetResult();
                release.Task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
            };
            int timersBeforeReload = transferTimerCreations;
            Task confirming = TapAsync("sr5-healing-condition-confirm", release);
            try
            {
                await Task.WhenAny(reading.Task, confirming);
                Check(reading.Task.IsCompletedSuccessfully, "Confirm never reached its final saved-history reload.");
                var loading = IssuedElements(page).OfType<Label>().Single(label => label.AutomationId == "sr5-healing-reload-status");
                var saved = IssuedElements(page).OfType<Label>().Single(label => label.AutomationId == "sr5-healing-condition-status");
                var loadingTimer = transferTimer!;
                long loadingRender = (long)renderField.GetValue(page)!;
                var loadingReads = (probe.LiveReads, probe.HistoryReads, probe.Submits, probe.Lookups);
                string loadingText = Sr5CareerFlowStrings.Text("Loading saved play condition and recovery… You can go back while this is checked.");
                Check(!confirming.IsCompleted && busyField.GetValue(page) is true
                    && saved.IsVisible && saved.Text == Sr5CareerFlowStrings.Text(savedStatus)
                    && SemanticProperties.GetDescription(saved) == saved.Text
                    && loading.IsVisible && loading.Text!.StartsWith(loadingText, StringComparison.Ordinal)
                    && IssuedElements(page).OfType<ActivityIndicator>().Single(indicator => indicator.AutomationId == "sr5-healing-working") is { IsVisible: true, IsRunning: true }
                    && IssuedElements(page).OfType<Button>().Where(button => button.AutomationId != "sr5-healing-back").All(button => !button.IsEnabled)
                    && IssuedElements(page).OfType<Button>().Single(button => button.AutomationId == "sr5-healing-back").IsEnabled
                    && loadingTimer.IsRunning && transferTimerCreations == timersBeforeReload + 1,
                    "A verified save awaiting its subsequent read must retain Saved, show loading with busy controls and reuse the transfer timer.");
                foreach (int seconds in new[] { 6, 8 })
                {
                    transferClock.Advance(seconds == 6 ? 1 : 2);
                    loadingTimer.Fire();
                    Check(loading.Text == loadingText + "\n" + Sr5CareerFlowStrings.Format("Still working. {0} s elapsed.", seconds)
                        && saved.Text == Sr5CareerFlowStrings.Text(savedStatus)
                        && (long)renderField.GetValue(page)! == loadingRender
                        && (probe.LiveReads, probe.HistoryReads, probe.Submits, probe.Lookups) == loadingReads
                        && ReferenceEquals(transferTimer, loadingTimer) && transferTimerCreations == timersBeforeReload + 1,
                        "The held post-verification reload must update live elapsed text without repaint, reads, another save or a duplicate timer.");
                }
                IssuedPageLifecycle(page, "OnDisappearing");
                long hiddenRender = (long)renderField.GetValue(page)!;
                var hiddenChildren = body.Children.ToArray();
                Check(hiddenChildren.Length == 0, "Leaving recovery must retire the previous runner's displayed result.");
                string? hiddenProgress = loading.Text;
                transferClock.Advance(1);
                loadingTimer.Fire();
                Check(!loadingTimer.IsRunning && busyField.GetValue(page) is false
                    && typeof(Sr5NaturalRecoveryPage).GetField("_progress", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page) is null
                    && typeof(Sr5NaturalRecoveryPage).GetField("_elapsedSeconds", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page) is null
                    && typeof(Sr5NaturalRecoveryPage).GetField("_recoveryStatusLabel", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page) is null
                    && loading.Text == hiddenProgress,
                    "Leaving during the verified-save reload must cancel progress, clear elapsed state and retire its issued label.");
                release.TrySetResult();
                await confirming;
                Check((long)renderField.GetValue(page)! == hiddenRender && screenField.GetValue(page) is null
                    && body.Children.SequenceEqual(hiddenChildren), "A hidden page published the completed transfer reload.");
            }
            finally { probe.BeforeHistoryRead = null; release.TrySetResult(); await confirming; }
            var hiddenSave = await SnapshotAsync();
            Check(probe.Submits == 3 && probe.Lookups == 4 && probe.Reviews == 3
                && hiddenSave.Revision == committed.Revision + 1 && hiddenSave is { Physical: 2, Stun: 0, Count: 3 }
                && journal.ReadTransfer(account.Owner.Capture(), runtime.Id) is null
                && journal.Read(account.Owner.Capture(), runtime.Id) is null
                && probe.NaturalSubmits == 0 && probe.NaturalLookups == 0 && account.Requests == 0,
                "Hiding the page must preserve the one committed save and cleared journal without replay, healing rolls or account access.");

            // A full, otherwise empty journal fails before bridge dispatch. The page
            // must allow a fresh review after a successful reload on the same visit.
            await RecordHealingAsync(1, 0);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
            await TapAsync("sr5-healing-condition-review");
            var journalField = typeof(RunnerSessionCoordinator).GetField("_naturalRecoveryJournal", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var realJournal = journalField.GetValue(runtime.Coordinator);
            string fullDirectory = Path.Combine(runtime.StateDirectory, "full-condition-journal");
            Directory.CreateDirectory(fullDirectory);
            for (int i = 0; i < 1024; ++i) File.WriteAllBytes(Path.Combine(fullDirectory, $"{i}.tmp"), Array.Empty<byte>());
            var fullJournal = new Sr5NaturalRecoveryJournal(fullDirectory);
            journalField.SetValue(runtime.Coordinator, fullJournal);
            try
            {
                await TapAsync("sr5-healing-condition-confirm");
                CheckTransferStatus(Sr5CareerFlowStrings.Text("Condition review is unavailable or changed. Reload saved recovery and review again."));
                Check(screenField.GetValue(page) is null && probe.Submits == 3 && probe.Lookups == 4 && probe.Reviews == 4
                    && fullJournal.ReadTransfer(account.Owner.Capture(), runtime.Id) is null
                    && fullJournal.Read(account.Owner.Capture(), runtime.Id) is null && await SnapshotAsync() == hiddenSave,
                    "Failed journal creation must report a pre-dispatch failure without submitting, checking or claiming a saved result.");
                File.Delete(Path.Combine(fullDirectory, "0.tmp"));
                await TapAsync("sr5-healing-reload");
                Check(screenField.GetValue(page) is NativeRecoveryScreen
                    { Pending: null, TransferPending: null, Session: { NeedsTransfer: true, Blocker: null } }
                    && IssuedElements(page).OfType<Button>().Any(button => button.AutomationId == "sr5-healing-condition-review" && button.IsEnabled)
                    && !IssuedElements(page).OfType<Label>().Any(label => label.AutomationId == "sr5-healing-condition-status")
                    && probe.Submits == 3 && probe.Lookups == 4 && probe.Reviews == 4 && await SnapshotAsync() == hiddenSave,
                    "An authoritative empty reload must clear only the proven pre-dispatch status and restore review without another operation.");
            }
            finally
            {
                journalField.SetValue(runtime.Coordinator, realJournal);
                Directory.Delete(fullDirectory, recursive: true);
            }

            // Once the bridge has received a submission, even a fresh unchanged
            // snapshot and a missing local journal cannot establish non-dispatch.
            await TapAsync("sr5-healing-condition-review");
            probe.TransferUnavailable = true;
            probe.OriginalUnavailable = true;
            await ConfirmUnresolvedWithoutOptionalReadsAsync();
            CheckUnresolvedTransfer(checkedWithoutResult: true);
            var unknown = journal.ReadTransfer(account.Owner.Capture(), runtime.Id)
                ?? throw new Exception("An unknown dispatch must retain its original review.");
            string unknownPath = Directory.GetFiles(Path.Combine(runtime.StateDirectory, "natural-recovery"), "*.condition").Single();
            byte[] unknownBytes = File.ReadAllBytes(unknownPath);
            var unknownEntry = ((NativeRecoveryScreen)screenField.GetValue(page)!).Entry;
            liveReads = probe.LiveReads; historyReads = probe.HistoryReads;
            var mismatched = await runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(unknownEntry,
                () => true, CancellationToken.None, checkedTransferReview: unknown.Review with { Digest = "different-review" });
            var retired = await runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(unknownEntry,
                () => false, CancellationToken.None, checkedTransferReview: unknown.Review);
            Check(mismatched is null && retired is null
                && probe.LiveReads == liveReads && probe.HistoryReads == historyReads
                && probe.Submits == 4 && probe.Lookups == 5 && probe.AbsenceReads == 0
                && File.ReadAllBytes(unknownPath).SequenceEqual(unknownBytes),
                "A matching operation ID alone or a retired attempt must not bind an unresolved confirmation to a journal.");
            var retainedScreen = screenField.GetValue(page);
            long retainedRender = (long)renderField.GetValue(page)!;
            await CheckRetainedTransferGateWaitAsync(runtime, unknownEntry, unknown, () =>
                Check(ReferenceEquals(screenField.GetValue(page), retainedScreen)
                    && (long)renderField.GetValue(page)! == retainedRender
                    && probe.LiveReads == liveReads && probe.HistoryReads == historyReads
                    && probe.Submits == 4 && probe.Lookups == 5 && probe.Reviews == 5 && probe.AbsenceReads == 0
                    && probe.NaturalSubmits == 0 && probe.NaturalLookups == 0 && account.Requests == 0
                    && unknown.SameOriginal(journal.ReadTransfer(unknownEntry.Owner, runtime.Id))
                    && File.ReadAllBytes(unknownPath).SequenceEqual(unknownBytes),
                    "Queued retained checks must leave the page and exact original unchanged without readback or a second dispatch."));
            bool collisionRejected = false;
            try { journal.CreateTransfer(unknown); }
            catch (InvalidOperationException) { collisionRejected = true; }
            Check(collisionRejected && File.ReadAllBytes(unknownPath).SequenceEqual(unknownBytes),
                "An earlier retained original must not be classified as a recoverable pre-dispatch creation error.");
            await TapAsync("sr5-healing-reload");
            CheckUnresolvedTransfer(checkedWithoutResult: true);
            File.Move(unknownPath, unknownPath + ".held");
            try
            {
                var missing = await runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(unknownEntry,
                    () => true, CancellationToken.None, checkedTransferReview: unknown.Review);
                Check(missing is null && probe.Submits == 4 && probe.Lookups == 5 && probe.AbsenceReads == 0,
                    "A missing durable original must not be reconstructed from the confirmed review or resolve the unknown save.");
                await TapAsync("sr5-healing-reload");
                Check(screenField.GetValue(page) is NativeRecoveryScreen
                    { Pending: null, TransferPending: null, Session: { NeedsTransfer: true, Blocker: null } },
                    "The missing-journal case must exercise a successful authoritative reload, not an unavailable screen.");
                CheckTransferStatus(Sr5CareerFlowStrings.Text(unresolvedStatus) + " "
                    + Sr5CareerFlowStrings.Text("Reload to check the original saved result."));
                Check(!IssuedElements(page).OfType<Button>().Any(button => button.AutomationId is
                    "sr5-healing-condition-review" or "sr5-healing-condition-confirm" or "sr5-healing-condition-recover"
                    or "sr5-healing-start" or "sr5-healing-roll" or "sr5-healing-complete" or "sr5-healing-cancel"
                    || button.AutomationId?.StartsWith("sr5-healing-plan-", StringComparison.Ordinal) == true),
                    "A missing journal after uncertain dispatch must not expose another save or recovery action.");
            }
            finally { File.Move(unknownPath + ".held", unknownPath); }
            await TapAsync("sr5-healing-reload");
            CheckUnresolvedTransfer();
            Check(unknown.SameOriginal(((NativeRecoveryScreen)screenField.GetValue(page)!).TransferPending)
                && File.ReadAllBytes(unknownPath).SequenceEqual(unknownBytes)
                && probe.Submits == 4 && probe.Lookups == 5 && probe.Reviews == 5 && await SnapshotAsync() == hiddenSave
                && probe.NaturalSubmits == 0 && probe.NaturalLookups == 0 && account.Requests == 0,
                "Reloads must preserve the uncertain original and exact journal bytes without submitting, checking automatically or changing saved state.");
            // Exercise the existing proof-only dismissal from a fresh retained-only page.
            IssuedPageLifecycle(page, "OnDisappearing");
            page = NewPage();
            navigation = new NavigationPage(page);
            body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
            liveReads = probe.LiveReads; historyReads = probe.HistoryReads;
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
            CheckUnresolvedTransfer();
            Check(screenField.GetValue(page) is NativeRecoveryScreen { Session: null, TransferPending: not null }
                && probe.LiveReads == liveReads && probe.HistoryReads == historyReads
                && probe.Submits == 4 && probe.Lookups == 5 && probe.AbsenceReads == 0
                && File.ReadAllBytes(unknownPath).SequenceEqual(unknownBytes),
                "Reopening an unpublished original must neither read optional details nor inspect, dismiss or replay it automatically.");
            const string dismiss = "sr5-healing-dismiss-transfer";
            bool OffersDismissal() => IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == dismiss && b.IsEnabled);
            Check(!OffersDismissal(), "Unknown results must not offer dismissal.");
            async Task CheckPendingWithoutOptionalReadsAsync(bool unavailable, int expectedLookups)
            {
                var lookupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                if (unavailable)
                {
                    var staleButton = IssuedElements(page).OfType<Button>().Single(button =>
                        button.AutomationId == "sr5-healing-condition-recover" && button.IsEnabled);
                    typeof(Sr5NaturalRecoveryPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)staleButton).SendClicked()));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    CheckUnresolvedTransfer();
                    Check(probe.Lookups == expectedLookups - 1 && probe.Submits == 4 && probe.AbsenceReads == 0
                        && probe.LiveReads == liveReads && probe.HistoryReads == historyReads && probe.Reviews == 5
                        && probe.NaturalSubmits == 0 && probe.NaturalLookups == 0 && account.Requests == 0
                        && File.ReadAllBytes(unknownPath).SequenceEqual(unknownBytes) && await SnapshotAsync() == hiddenSave,
                        "A stale render click must not check, resend, dismiss or claim a completed check.");
                    probe.BeforeOriginalLookup = () =>
                    {
                        lookupStarted.TrySetResult();
                        releaseLookup.Task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
                    };
                }
                var optionalRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseOptional = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void BlockOptionalRead()
                {
                    optionalRead.TrySetResult();
                    releaseOptional.Task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
                }
                int beforeLive = probe.LiveReads, beforeHistory = probe.HistoryReads;
                probe.OriginalUnavailable = unavailable;
                probe.BeforeHistoryRead = BlockOptionalRead;
                probe.BeforeLiveRead = BlockOptionalRead;
                Task checking = TapAsync("sr5-healing-condition-recover", releaseOptional);
                bool settledWithoutOptional;
                using var deadline = new CancellationTokenSource();
                try
                {
                    if (unavailable)
                    {
                        await lookupStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                        var waiting = IssuedElements(page).OfType<Label>().Single(label =>
                            label.AutomationId == "sr5-healing-condition-status");
                        long waitingRender = (long)renderField.GetValue(page)!;
                        transferClock.Advance(180);
                        transferTimer!.Fire();
                        Check(!checking.IsCompleted && busyField.GetValue(page) is true && waiting.IsVisible
                            && waiting.Text!.StartsWith(Sr5CareerFlowStrings.Text("Checking the original condition save…"), StringComparison.Ordinal)
                            && !waiting.Text.Contains(Sr5CareerFlowStrings.Text(unverifiedCheckStatus), StringComparison.Ordinal)
                            && SemanticProperties.GetDescription(waiting) == waiting.Text
                            && (long)renderField.GetValue(page)! == waitingRender
                            && IssuedElements(page).OfType<Button>().Where(button => button.AutomationId != "sr5-healing-back")
                                .All(button => !button.IsEnabled)
                            && probe.Lookups == expectedLookups && probe.Submits == 4 && probe.AbsenceReads == 0,
                            "An admitted delayed lookup must keep checking visible and controls disabled without resending or claiming completion.");
                        releaseLookup.TrySetResult();
                    }
                    Task winner = await Task.WhenAny(checking, optionalRead.Task,
                        Task.Delay(TimeSpan.FromSeconds(15), deadline.Token));
                    settledWithoutOptional = winner == checking && !optionalRead.Task.IsCompleted;
                }
                finally
                {
                    deadline.Cancel();
                    probe.BeforeOriginalLookup = null;
                    releaseLookup.TrySetResult();
                    probe.BeforeHistoryRead = null;
                    probe.BeforeLiveRead = null;
                    releaseOptional.TrySetResult();
                    await checking;
                }
                CheckUnresolvedTransfer(checkedWithoutResult: unavailable);
            Check(!IssuedElements(page).OfType<Label>().Any(label =>
                    label.Text?.Contains("session_recovery_result_unknown", StringComparison.Ordinal) == true),
                "A failed original check must not expose the internal error code.");
                // Check original must finish from its journal alone. The following
                // user-initiated Reload is a separate read of history and live state.
                Check(settledWithoutOptional && busyField.GetValue(page) is false
                    && screenField.GetValue(page) is NativeRecoveryScreen { Session: null, TransferPending: { } reread }
                    && unknown.SameOriginal(reread) && OffersDismissal() == !unavailable
                    && probe.LiveReads == beforeLive && probe.HistoryReads == beforeHistory
                    && probe.Submits == 4 && probe.Lookups == expectedLookups && probe.Reviews == 5
                    && probe.AbsenceReads == 0 && probe.NaturalSubmits == 0 && probe.NaturalLookups == 0
                    && File.ReadAllBytes(unknownPath).SequenceEqual(unknownBytes)
                    && await SnapshotAsync() == hiddenSave && account.Requests == 0,
                    "One explicit pending check must release controls using only its exact retained original; "
                    + "blocked optional reads must not delay it, mutate anything or grant inspection without its result.");
                if (unavailable)
                {
                    transferClock.Advance(180);
                    transferTimer!.Fire();
                    typeof(Sr5NaturalRecoveryPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                    CheckUnresolvedTransfer(checkedWithoutResult: true);
                    await TapAsync("sr5-healing-reload");
                    CheckUnresolvedTransfer(checkedWithoutResult: true);
                    Check(busyField.GetValue(page) is false
                        && screenField.GetValue(page) is NativeRecoveryScreen { TransferPending: { } refreshed }
                        && unknown.SameOriginal(refreshed) && !OffersDismissal()
                        && probe.LiveReads == beforeLive + 1 && probe.HistoryReads == beforeHistory + 1
                        && probe.Submits == 4 && probe.Lookups == expectedLookups && probe.Reviews == 5
                        && probe.AbsenceReads == 0 && probe.NaturalSubmits == 0 && probe.NaturalLookups == 0
                        && File.ReadAllBytes(unknownPath).SequenceEqual(unknownBytes)
                        && await SnapshotAsync() == hiddenSave && account.Requests == 0,
                        "Manual reload must read current history and condition once, retaining the exact unresolved review without dispatch.");
                    var noticeField = typeof(Sr5NaturalRecoveryPage).GetField("_notice", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    string strongerNotice = Sr5CareerFlowStrings.Text("Chummer could not confirm dismissal. Check the current review before continuing.");
                    noticeField.SetValue(page, strongerNotice);
                    typeof(Sr5NaturalRecoveryPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                    CheckTransferStatus(Sr5CareerFlowStrings.Text(unresolvedStatus) + " "
                        + Sr5CareerFlowStrings.Text(RunnerSessionCoordinator.PendingPlayReadOnlyNotice) + "\n" + strongerNotice);
                    noticeField.SetValue(page, null);
                    typeof(Sr5NaturalRecoveryPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                    CheckUnresolvedTransfer(checkedWithoutResult: true);
                    Check(transferTimer is { IsRunning: false } && !OffersDismissal(),
                        "An unknown result must persist on the same page after time, render and reload, without authorizing dismissal.");
                }
            }
            await CheckPendingWithoutOptionalReadsAsync(unavailable: true, expectedLookups: 6);
            await CheckPendingWithoutOptionalReadsAsync(unavailable: false, expectedLookups: 7);
            CheckUnresolvedTransfer();
            Check(OffersDismissal() && probe.Submits == 4 && probe.Lookups == 7 && probe.AbsenceReads == 0
                && File.ReadAllBytes(unknownPath).SequenceEqual(unknownBytes),
                "A missing intent only permits a separate check. It cannot itself clear the phone review.");

            probe.WrongAbsence = true;
            await TapAsync(dismiss);
            CheckUnresolvedTransfer();
            Check(OffersDismissal() && probe.AbsenceReads == 1 && probe.Submits == 4 && probe.Lookups == 7
                && File.ReadAllBytes(unknownPath).SequenceEqual(unknownBytes),
                "An absence for another review must leave the exact original untouched.");
            probe.WrongAbsence = false;
            probe.InspectionUnavailable = true;
            await TapAsync(dismiss);
            probe.InspectionUnavailable = false;
            CheckUnresolvedTransfer();
            Check(OffersDismissal() && probe.AbsenceReads == 2 && probe.Submits == 4 && probe.Lookups == 7
                && File.ReadAllBytes(unknownPath).SequenceEqual(unknownBytes),
                "A failed proof read must retain the exact original.");

            // Deletion can succeed before directory sync fails.
            int syncs = 0;
            var uncertainJournal = new Sr5NaturalRecoveryJournal(Path.GetDirectoryName(unknownPath)!, _ =>
            {
                syncs++;
                throw new IOException("Synthetic directory sync failure after deletion.");
            });
            journalField.SetValue(runtime.Coordinator, uncertainJournal);
            try { await TapAsync(dismiss, expectDismissalRefresh: true); }
            finally { journalField.SetValue(runtime.Coordinator, realJournal); }
            const string cleanupNotice = "Chummer could not confirm dismissal. Check the current review before continuing.";
            Check(syncs == 1 && probe.AbsenceReads == 3 && !File.Exists(unknownPath) && !OffersDismissal()
                && screenField.GetValue(page) is NativeRecoveryScreen { TransferPending: null }
                && IssuedElements(page).OfType<Label>().Any(l => l.Text == Sr5CareerFlowStrings.Text(cleanupNotice))
                && probe.Submits == 4 && probe.Lookups == 7 && probe.NaturalSubmits == 0 && probe.NaturalLookups == 0,
                "An uncertain directory sync must refresh the journal and show the uncertainty.");

            // Simulate the original directory entry surviving a failed sync.
            using (var restored = File.Open(unknownPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                restored.Write(unknownBytes);
            await TapAsync("sr5-healing-reload");
            Check(!IssuedElements(page).OfType<Label>().Any(l =>
                    l.Text?.Contains(Sr5CareerFlowStrings.Text(cleanupNotice), StringComparison.Ordinal) == true),
                "A restored original must replace the earlier dismissal warning.");
            CheckUnresolvedTransfer();
            Check(!OffersDismissal() && probe.Submits == 4 && probe.Lookups == 7 && probe.AbsenceReads == 3
                && unknown.SameOriginal(((NativeRecoveryScreen)screenField.GetValue(page)!).TransferPending)
                && File.ReadAllBytes(unknownPath).SequenceEqual(unknownBytes),
                "Restoring the same journal must require an explicit check without changing or replaying it.");
            await TapAsync("sr5-healing-condition-recover");
            Check(OffersDismissal() && probe.AbsenceReads == 3, "Restored reviews must obtain a new proof.");
            await TapAsync(dismiss, expectDismissalRefresh: true);
            Check(probe.AbsenceReads == 4 && probe.Submits == 4 && probe.Lookups == 8 && probe.Reviews == 5
                && probe.NaturalSubmits == 0 && probe.NaturalLookups == 0
                && journal.ReadTransfer(account.Owner.Capture(), runtime.Id) is null && !OffersDismissal()
                && screenField.GetValue(page) is NativeRecoveryScreen
                    { Pending: null, TransferPending: null, Session: { NeedsTransfer: true, Blocker: null } }
                && IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "sr5-healing-condition-review" && b.IsEnabled)
                && await SnapshotAsync() == hiddenSave && account.Requests == 0,
                "Only proven absence releases the phone review. Keep live changes available without another submission.");

            // A committed save still needs exact fresh readback before either
            // settlement or the automatic display handoff is allowed.
            probe.TransferUnavailable = false; probe.OriginalUnavailable = false;
            await TapAsync("sr5-healing-condition-review");
            var exactReview = (NativeConditionTransferReview)typeof(Sr5NaturalRecoveryPage)
                .GetField("_transferReview", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            var beforeMismatchedSave = await SnapshotAsync();
            int beforeMismatchedSubmits = probe.Submits, beforeMismatchedLookups = probe.Lookups,
                beforeMismatchedReviews = probe.Reviews, beforeMismatchedAbsence = probe.AbsenceReads,
                beforeMismatchedNaturalSubmits = probe.NaturalSubmits, beforeMismatchedNaturalLookups = probe.NaturalLookups;
            probe.TransformLiveRead = value => value with { CanonicalRevision = value.CanonicalRevision + 1 };
            liveReads = probe.LiveReads; historyReads = probe.HistoryReads;
            await TapAsync("sr5-healing-condition-confirm");
            var mismatchedSave = await SnapshotAsync();
            var mismatchedPending = journal.ReadTransfer(account.Owner.Capture(), runtime.Id);
            CheckInitialIncompleteTransfer(unverifiedRunnerStatus);
            CheckInitialFeedbackScope(unverifiedRunnerStatus);
            var originalChecks = IssuedElements(page).OfType<Button>()
                .Where(button => button.AutomationId == "sr5-healing-condition-recover").ToArray();
            Check(mismatchedPending is not null
                && SessionPlayEncoding.Digest(mismatchedPending.Review) == SessionPlayEncoding.Digest(exactReview.Review)
                && busyField.GetValue(page) is false
                && screenField.GetValue(page) is NativeRecoveryScreen { Pending: null, Session: null, TransferPending: { } retainedMismatch } mismatchScreen
                && mismatchedPending.SameOriginal(retainedMismatch)
                && mismatchScreen.Entry.Owner == exactReview.Screen.Entry.Owner
                && mismatchScreen.Entry.Runner.SameSelection(exactReview.Screen.Entry.Runner)
                && mismatchScreen.Entry.Runner.SavedRevision == exactReview.Screen.Entry.Runner.SavedRevision + 1
                && mismatchScreen.Entry.Runner.ContentRevision == mismatchScreen.Entry.Runner.SavedRevision
                && mismatchScreen.Entry.Runner.SavedRevision == mismatchedSave.Revision
                && runtime.Coordinator.IsNaturalRecoveryEntryCurrent(mismatchScreen.Entry)
                && originalChecks.Length == 1 && originalChecks[0].IsEnabled && originalChecks[0].IsVisible
                && originalChecks[0].Text == Sr5CareerFlowStrings.Text("Check original Play save result")
                && !OffersDismissal()
                && !IssuedElements(page).OfType<Button>().Any(button => button.AutomationId == dismiss && button.IsVisible)
                && mismatchedSave.Revision == beforeMismatchedSave.Revision + 1
                && mismatchedSave.Count == beforeMismatchedSave.Count + 1
                && probe.Submits == beforeMismatchedSubmits + 1 && probe.Lookups == beforeMismatchedLookups + 1
                && probe.Reviews == beforeMismatchedReviews && probe.AbsenceReads == beforeMismatchedAbsence
                && probe.NaturalSubmits == beforeMismatchedNaturalSubmits && probe.NaturalLookups == beforeMismatchedNaturalLookups
                && probe.LiveReads == liveReads + 1 && probe.HistoryReads == historyReads && account.Requests == 0,
                "A different saved revision must retain the exact original and skip automatic history and screen preparation; "
                + "before Reload, the clean saved successor must immediately offer one visible original-result check, "
                + "without another operation, dismissal, saved claim or account request.");
            int settledSubmits = probe.Submits;
            foreach (string failure in new[] { "live", "canonical", "blocked", "throw" })
            {
                probe.TransformLiveRead = value => failure switch
                {
                    "live" => value with { Live = null },
                    "canonical" => value with { Canonical = null },
                    "blocked" => value with { Blocker = "Synthetic readback failure" },
                    _ => throw new IOException("Synthetic readback failure")
                };
                liveReads = probe.LiveReads; historyReads = probe.HistoryReads;
                int lookups = probe.Lookups;
                await TapAsync("sr5-healing-condition-recover");
                Check(mismatchedPending!.SameOriginal(journal.ReadTransfer(account.Owner.Capture(), runtime.Id))
                    && probe.Submits == settledSubmits && probe.Lookups == lookups + 1
                    && probe.LiveReads == liveReads + 1 && probe.HistoryReads == historyReads
                    && await SnapshotAsync() == mismatchedSave,
                    "Failed exact readback must retain the original without replay or automatic display preparation: " + failure);
                if (failure == "live")
                {
                    // The first visible check must work directly from the automatic
                    // successor handoff. Reload remains a separate, later action.
                    probe.TransformLiveRead = null;
                    await TapAsync("sr5-healing-reload");
                    Check(mismatchedPending!.SameOriginal(journal.ReadTransfer(account.Owner.Capture(), runtime.Id))
                        && screenField.GetValue(page) is NativeRecoveryScreen { TransferPending: { } reloadedMismatch }
                        && mismatchedPending.SameOriginal(reloadedMismatch)
                        && probe.Submits == settledSubmits && probe.Lookups == lookups + 1
                        && probe.Reviews == beforeMismatchedReviews && probe.AbsenceReads == beforeMismatchedAbsence
                        && probe.NaturalSubmits == beforeMismatchedNaturalSubmits && probe.NaturalLookups == beforeMismatchedNaturalLookups
                        && !OffersDismissal() && await SnapshotAsync() == mismatchedSave && account.Requests == 0,
                        "Manual Reload after the first failed visible check must retain the exact original without replay or dismissal.");
                }
            }
            probe.TransformLiveRead = null;
            liveReads = probe.LiveReads; historyReads = probe.HistoryReads;
            await SettledTapAsync("sr5-healing-condition-recover");
            Check(probe.Submits == settledSubmits && probe.LiveReads == liveReads + 1
                && probe.HistoryReads == historyReads + 1 && await SnapshotAsync() == mismatchedSave,
                "Retrying original verification must read freshly once and settle without another apply.");
            CheckSettled(1, 0);

            // A real receipt for another original cannot describe this initial save.
            var earlierOriginal = probe.LastOriginalReceipt
                ?? throw new Exception("Expected the preceding verified transfer receipt.");
            await RecordHealingAsync(0, 0);
            await TapAsync("sr5-healing-reload");
            await TapAsync("sr5-healing-condition-review");
            var unmatchedReview = (NativeConditionTransferReview)typeof(Sr5NaturalRecoveryPage)
                .GetField("_transferReview", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            var beforeUnmatched = await SnapshotAsync();
            var beforeUnmatchedCounts = (probe.Submits, probe.Lookups, probe.Reviews, probe.AbsenceReads,
                probe.LiveReads, probe.HistoryReads, probe.NaturalSubmits, probe.NaturalLookups);
            probe.OriginalReceiptOverride = earlierOriginal;
            try { await TapAsync("sr5-healing-condition-confirm"); }
            finally { probe.OriginalReceiptOverride = null; }
            var unmatchedSave = await SnapshotAsync();
            CheckInitialIncompleteTransfer(unmatchedCheckStatus);
            CheckInitialFeedbackScope(unmatchedCheckStatus);
            Check(screenField.GetValue(page) is NativeRecoveryScreen { Session: null, TransferPending: { } unmatchedPending } unmatchedScreen
                && unmatchedScreen.Entry == unmatchedReview.Screen.Entry
                && runtime.Coordinator.IsNaturalRecoveryEntryCurrent(unmatchedScreen.Entry)
                && unmatchedPending.SameOriginal(journal.ReadTransfer(unmatchedScreen.Entry.Owner, runtime.Id))
                && SessionPlayEncoding.Digest(unmatchedPending.Review) == SessionPlayEncoding.Digest(unmatchedReview.Review)
                && unmatchedSave.Revision == beforeUnmatched.Revision + 1 && unmatchedSave.Count == beforeUnmatched.Count + 1
                && (probe.Submits, probe.Lookups, probe.Reviews, probe.AbsenceReads, probe.LiveReads,
                    probe.HistoryReads, probe.NaturalSubmits, probe.NaturalLookups)
                    == (beforeUnmatchedCounts.Submits + 1, beforeUnmatchedCounts.Lookups + 1, beforeUnmatchedCounts.Reviews,
                        beforeUnmatchedCounts.AbsenceReads, beforeUnmatchedCounts.LiveReads, beforeUnmatchedCounts.HistoryReads,
                        beforeUnmatchedCounts.NaturalSubmits, beforeUnmatchedCounts.NaturalLookups)
                && account.Requests == 0,
                "An initial mismatched receipt must retain the exact owner, runner and review after one save and lookup, "
                + "without live/history reads, inspection, dismissal, recovery or a second dispatch.");
            await SettledTapAsync("sr5-healing-condition-recover");
            Check(await SnapshotAsync() == unmatchedSave && probe.Submits == beforeUnmatchedCounts.Submits + 1,
                "Checking the actual original after a mismatched receipt must settle without another save.");
            CheckSettled(0, 0);

            ui.AssertHealthy();
            Console.WriteLine("PASS one settled condition-confirm and condition-recover render, with no stale transfer publication.");
        }
        finally
        {
            IssuedPageLifecycle(page, "OnDisappearing");
            bridgeField.SetValue(runtime.Coordinator, realBridge);
            CultureInfo.CurrentUICulture = culture;
            GC.KeepAlive(navigation);
        }
    }

    public class ConditionTransferRenderProbe : DispatchProxy
    {
        internal ISr5SessionRecoveryBridge Inner { get; set; } = null!;
        internal bool DropTransferResponse { get; set; }
        internal bool WrongAbsence { get; set; }
        internal bool InspectionUnavailable { get; set; }
        internal int AbsenceReads { get; private set; }
        internal bool TransferUnavailable { get; set; }
        internal bool OriginalUnavailable { get; set; }
        internal SessionConditionTransferReceipt? LastOriginalReceipt { get; private set; }
        internal SessionConditionTransferReceipt? OriginalReceiptOverride { get; set; }
        internal Action? BeforeOriginalLookup { get; set; }
        internal bool LiveUnavailable { get; set; }
        internal Action? BeforeLiveRead { get; set; }
        internal Action? BeforeHistoryRead { get; set; }
        internal Func<Sr5SessionRecoveryView, Sr5SessionRecoveryView>? TransformLiveRead { get; set; }
        internal Sr5SessionRecoveryView? LastLiveRead { get; private set; }
        internal int Submits { get; private set; }
        internal int Lookups { get; private set; }
        internal int Reviews { get; private set; }
        internal int LiveReads { get; private set; }
        internal int HistoryReads { get; private set; }
        internal int NaturalSubmits { get; private set; }
        internal int NaturalLookups { get; private set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.Transfer))
            {
                Submits++;
                if (TransferUnavailable) throw new IOException("Condition-transfer outcome unavailable after dispatch.");
                var result = method.Invoke(Inner, args);
                if (DropTransferResponse) throw new IOException("Condition transfer committed; response lost.");
                return result;
            }
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.InspectUnpublishedTransfer))
            {
                AbsenceReads++;
                if (InspectionUnavailable) throw new IOException("Synthetic inspection failure.");
                if (WrongAbsence)
                {
                    var requested = (SessionConditionTransferReview)args![2]!;
                    return SessionApiResult<SessionConditionTransferAbsence>.Implemented(
                        new(requested.OperationId, "mismatched-review"));
                }
            }
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.RecoverTransfer))
            {
                Lookups++;
                BeforeOriginalLookup?.Invoke();
                if (OriginalUnavailable) return SessionApiResult<SessionConditionTransferReceipt>.Failed(
                    SessionPlayFailures.Unavailable("session_recovery_result_unknown"));
                var result = (SessionApiResult<SessionConditionTransferReceipt>)method.Invoke(Inner, args)!;
                if (result.Payload is { } original) LastOriginalReceipt = original;
                return OriginalReceiptOverride is { } replacement
                    ? SessionApiResult<SessionConditionTransferReceipt>.Implemented(replacement) : result;
            }
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.ReviewTransfer)) Reviews++;
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.Read))
            {
                LiveReads++;
                BeforeLiveRead?.Invoke();
                if (LiveUnavailable) throw new IOException("Optional condition observation unavailable.");
                var readback = (Sr5SessionRecoveryView)method.Invoke(Inner, args)!;
                return LastLiveRead = TransformLiveRead?.Invoke(readback) ?? readback;
            }
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.ReadSavedOutcome))
            {
                HistoryReads++;
                BeforeHistoryRead?.Invoke();
            }
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.Execute)) NaturalSubmits++;
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.Recover)) NaturalLookups++;
            return method!.Invoke(Inner, args);
        }
    }

    private static async Task CheckCommittedHealingAsync(string contentRoot, IssuedPageUiContext ui, bool returnReceipt)
    {
        var culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        string directory = Directory.CreateTempSubdirectory("chummer-complete-response-loss-").FullName;
        void Check(bool success, string message) => Require(success, "COMPLETE_RESPONSE_LOSS: " + message);
        using var account = new ActualAccountFixture();
        account.BeforeStatus = _ => throw new HttpRequestException("Offline recovery fixture");
        account.BeforePoll = _ => throw new HttpRequestException("Offline recovery fixture");
        NativeRewardRuntime CreateRuntime() => new(contentRoot, retainedRuleSources: true, durablePlay: true,
            creationFinalization: true, accountService: account.Account, linkedOwners: account.Owner,
            realNaturalRecovery: true, retainedStateDirectory: directory,
            preferenceStore: new RestartPlayPreferences(Path.Combine(directory, "preferences.json")));
        var bridgeField = typeof(RunnerSessionCoordinator).GetField("_sessionRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var reviewField = typeof(Sr5NaturalRecoveryPage).GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var screenField = typeof(Sr5NaturalRecoveryPage).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var journal = new Sr5NaturalRecoveryJournal(Path.Combine(directory, "natural-recovery"));
        SessionNaturalRecoveryReceipt[] Receipts(NativeRewardRuntime runtime) => new FileSessionLedgerStore(directory)
            .Inspect(account.Owner.Capture().Owner, runtime.Id.Value, reader => reader!.ReadNaturalRecoveries()
                .Select(row => row.Receipt ?? throw new Exception("Expected a real committed recovery receipt.")).ToArray());
        async Task<SavedRestPageSnapshot> SnapshotAsync(NativeRewardRuntime runtime)
        {
            var owner = account.Owner.Capture();
            var store = FileWorkspaceStore.CreateWithRetainedRuleSources(directory,
                runtime.Services.GetRequiredService<ICharacterFileQueries>(),
                new FileWorkspaceStore.OriginTrustDomain(Path.Combine(directory, "app-no-backup", "workspace-origin-custody")));
            return await account.Owner.RunReadAsync(owner, () => store.WithCurrentRuleEnvironment(account.Owner, owner,
                runtime.Id, (saved, _) =>
                {
                    var monitor = CharacterCurrentConditionMonitorQuery.Project(saved, runtime.SourceResolver)
                        ?? throw new Exception("Expected actual saved condition authority.");
                    var rows = new FileSessionLedgerStore(directory).Inspect(owner.Owner, runtime.Id.Value,
                        reader => reader!.ReadNaturalRecoveries());
                    var latest = rows.Last().Receipt ?? throw new Exception("Expected a real committed recovery receipt.");
                    Check(saved.ContentRevision == saved.SavedRevision, "The saved runner became dirty.");
                    // Include the workspace write timestamp so even an identical replacement is observable.
                    return new SavedRestPageSnapshot(JsonSerializer.Serialize(new { saved.Document.State, saved.LastUpdatedUtc }),
                        saved.SavedRevision, monitor.PhysicalFilled, monitor.StunFilled, JsonSerializer.Serialize(rows),
                        rows.Count, SessionPlayEncoding.Digest(latest.Operation.Activity));
                }), default);
        }
        static bool Visible(Element element) => element is not VisualElement { IsVisible: false }
            && (element.Parent is null || Visible(element.Parent));
        Button[] Buttons(Sr5NaturalRecoveryPage page) => IssuedElements(page).OfType<Button>()
            .Where(button => button.IsEnabled && Visible(button)).ToArray();
        async Task TapAsync(Sr5NaturalRecoveryPage page, string id)
        {
            var button = Buttons(page).Single(button => button.AutomationId == id);
            var callback = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            // Match the existing first-rest test's 30-second progress check plus 60-second wait.
            if (id == "sr5-healing-confirm") await callback.WaitAsync(TimeSpan.FromSeconds(90));
            else await JoinIssuedPageAsync(callback);
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        async Task OpenAsync(Sr5NaturalRecoveryPage page)
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        void RequireNoResubmit(Sr5NaturalRecoveryPage page, bool pending = true) => Check(!Buttons(page).Any(button => button.AutomationId is
            "sr5-healing-start" or "sr5-healing-roll" or "sr5-healing-complete" or "sr5-healing-confirm" or "sr5-healing-cancel"
            or "sr5-healing-dismiss-reservation"
            || pending && button.AutomationId?.StartsWith("sr5-healing-plan-", StringComparison.Ordinal) == true),
            "A pending or completed result offered another recovery action.");
        const string completionChecked = "Check finished. The original recovery completion is still unconfirmed.";
        void CheckCompletionFeedback(Sr5NaturalRecoveryPage page, bool expected)
        {
            string copy = string.Join("\n", IssuedElements(page).OfType<Label>().Select(label => label.Text));
            Check(copy.Contains(completionChecked, StringComparison.Ordinal) == expected,
                "Finished-check feedback must describe only this page's explicit, still-unconfirmed completion lookup.");
            if (expected)
                Check(!IssuedElements(page).OfType<ActivityIndicator>().Any(indicator => indicator.IsRunning)
                    && Buttons(page).Any(button => button.AutomationId == "sr5-healing-recover"
                        && button.Text == "Check recovery completion"),
                    "A finished lookup must stop its progress indicator and keep the original-result check available.");
        }
        try
        {
            CharacterWorkspaceId id;
            SavedRestPageSnapshot rolledSave, committedSave;
            Sr5RecoveryActivity rolled;
            Sr5NaturalRecoveryPending pending;
            SessionNaturalRecoveryReceipt committed, earlierRoll;
            int diceDraws = 0;
            await using (var first = CreateRuntime())
            {
                await PrepareFirstSavedRestAsync(first, account, Check, _ => { });
                id = first.Id;
                var store = first.Services.GetRequiredService<IWorkspaceStore>();
                // Use Core's existing test-only entropy seam on the actual retained store.
                // Only the first die hits; Core still creates and persists every receipt.
                var dieField = typeof(FileWorkspaceStore).GetField("_naturalRecoveryTestDie", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new Exception("Core's deterministic natural recovery seam is unavailable.");
                var priorDie = dieField.GetValue(store);
                var realBridge = first.Services.GetRequiredService<ISr5SessionRecoveryBridge>();
                var bridge = DispatchProxy.Create<ISr5SessionRecoveryBridge, CommittedHealingResponseLossProbe>();
                var probe = (CommittedHealingResponseLossProbe)(object)bridge;
                probe.Inner = realBridge;
                probe.ReturnReceipt = returnReceipt;
                var settledBridge = DispatchProxy.Create<ISr5SessionRecoveryBridge, CommittedHealingResponseLossProbe>();
                var settled = (CommittedHealingResponseLossProbe)(object)settledBridge;
                settled.Inner = realBridge;
                settled.ReturnReceipt = true;
                var page = new Sr5NaturalRecoveryPage(first.Coordinator);
                var navigation = new NavigationPage(page);
                try
                {
                    dieField.SetValue(store, (Func<int>)(() => ++diceDraws == 1 ? 5 : 2));
                    await OpenAsync(page);
                    var starts = ((NativeRecoveryScreen)screenField.GetValue(page)!).State.Calendar.Single().Start;
                    IssuedElements(page).OfType<DatePicker>().Single(p => p.AutomationId == "sr5-healing-date").Date = starts.UtcDateTime.Date;
                    IssuedElements(page).OfType<TimePicker>().Single(p => p.AutomationId == "sr5-healing-time").Time = starts.UtcDateTime.TimeOfDay;
                    bridgeField.SetValue(first.Coordinator, settledBridge);
                    var credentials = (SemaphoreSlim)account.Account.GetType()
                        .GetField("_credentialCommitGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(account.Account)!;
                    var scheduledReads = (SemaphoreSlim)account.Owner.GetType()
                        .GetField("_scheduledReadGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(account.Owner)!;
                    var settledRenders = new Dictionary<Sr5RecoveryAction, int>();
                    async Task ConfirmWithRenderCheckAsync(Sr5RecoveryAction action)
                    {
                        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                        var busy = typeof(Sr5NaturalRecoveryPage).GetField("_busy", BindingFlags.Instance | BindingFlags.NonPublic)!;
                        var render = typeof(Sr5NaturalRecoveryPage).GetField("_render", BindingFlags.Instance | BindingFlags.NonPublic)!;
                        var previous = screenField.GetValue(page);
                        var finished = new HashSet<long>();
                        var writer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        void CountSettledRender(object? sender, ElementEventArgs args)
                        {
                            // Start a credential refresh only after Reserve has produced its
                            // verified receipt. The next display read must wait for this gate.
                            if (action == Sr5RecoveryAction.Reserve && !writer.Task.IsCompleted
                                && args.Element is Label { AutomationId: "sr5-healing-saved-outcome" }
                                && busy.GetValue(page) is true && credentials.Wait(0))
                                writer.SetResult();
                            // A render adds multiple controls, and the same control can
                            // raise layout events more than once. Count the new screen once
                            // per issued render, excluding progress and the original review.
                            if (busy.GetValue(page) is false && screenField.GetValue(page) is NativeRecoveryScreen next
                                && !ReferenceEquals(next, previous))
                                finished.Add((long)render.GetValue(page)!);
                        }
                        body.ChildAdded += CountSettledRender;
                        try
                        {
                            var confirm = TapAsync(page, "sr5-healing-confirm");
                            if (action == Sr5RecoveryAction.Reserve)
                            {
                                await Task.WhenAny(writer.Task, confirm);
                                Check(writer.Task.IsCompletedSuccessfully, "Missing saved Reserve feedback before planning.");
                                bool waiting;
                                try
                                {
                                    bool joined = await Task.Run(() => SpinWait.SpinUntil(
                                        () => scheduledReads.CurrentCount == 0 || confirm.IsCompleted, TimeSpan.FromSeconds(10)));
                                    waiting = joined && !confirm.IsCompleted && scheduledReads.CurrentCount == 0;
                                }
                                finally { credentials.Release(); }
                                Check(waiting, "Recovery planning must wait for the credential writer without resubmitting Reserve.");
                            }
                            await confirm;
                        }
                        finally { body.ChildAdded -= CountSettledRender; }
                        settledRenders.Add(action, finished.Count);
                    }
                    async Task ConfirmHistoryAsync(Sr5RecoveryAction action, int count)
                    {
                        int reads = settled.LiveReads;
                        await ConfirmWithRenderCheckAsync(action);
                        Check(settled.Submits == count && settled.Recoveries == 0
                            && settled.ReceiptReads == count && settled.LiveReads == reads + 1
                            && settled.Committed?.Intent.Command.Request.Action == action
                            && journal.Read(account.Owner.Capture(), id) is null,
                            $"{action} must check the durable receipt and fresh live state without another recovery transaction.");
                    }
                    await TapAsync(page, "sr5-healing-plan-Stun");
                    await ConfirmHistoryAsync(Sr5RecoveryAction.Reserve, 1);
                    Check(Buttons(page).Any(button => button.AutomationId == "sr5-healing-start"),
                        "The accepted reservation must still offer Start after a credential refresh.");
                    Console.WriteLine("PASS one Reserve and fresh options after credential contention.");
                    var reservedEntry = ((NativeRecoveryScreen)screenField.GetValue(page)!).Entry;
                    async Task CancelBlockedReadAsync(Func<CancellationToken, Task> read)
                    {
                        using var cancellation = new CancellationTokenSource();
                        await credentials.WaitAsync();
                        try
                        {
                            var pendingRead = read(cancellation.Token);
                            Check(await Task.Run(() => SpinWait.SpinUntil(
                                () => scheduledReads.CurrentCount == 0 || pendingRead.IsCompleted, TimeSpan.FromSeconds(10)))
                                && !pendingRead.IsCompleted, "A background recovery read did not wait for the writer.");
                            cancellation.Cancel();
                            try
                            {
                                await pendingRead.WaitAsync(TimeSpan.FromSeconds(10));
                                Check(false, "A canceled recovery read published a result.");
                            }
                            catch (OperationCanceledException) when (pendingRead.IsCanceled) { }
                            Check(scheduledReads.CurrentCount == 1 && credentials.CurrentCount == 0,
                                "A canceled read leaked its slot or released the writer's credentials.");
                        }
                        finally { credentials.Release(); }
                    }
                    await CancelBlockedReadAsync(ct => first.Coordinator.LoadSavedNaturalRecoveryOutcomeAsync(reservedEntry, () => true, ct));
                    await CancelBlockedReadAsync(ct => first.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(reservedEntry, () => true, ct));
                    Console.WriteLine("PASS canceled recovery reads leave the original reservation available.");
                    await TapAsync(page, "sr5-healing-start");
                    await ConfirmHistoryAsync(Sr5RecoveryAction.Start, 2);
                    var started = Receipts(first).Last().Operation.Activity;
                    var finish = started.Reservation.Plan.CompletesAtUtc;
                    IssuedElements(page).OfType<DatePicker>().Single(p => p.AutomationId == "sr5-healing-date").Date = finish.UtcDateTime.Date;
                    IssuedElements(page).OfType<TimePicker>().Single(p => p.AutomationId == "sr5-healing-time").Time = finish.UtcDateTime.TimeOfDay;
                    await TapAsync(page, "sr5-healing-roll");
                    await ConfirmHistoryAsync(Sr5RecoveryAction.Roll, 3);
                    bridgeField.SetValue(first.Coordinator, realBridge);
                    earlierRoll = Receipts(first).Last();
                    // A receipt for an earlier action must not substitute for the Roll,
                    // even though all three actions have the same runner revision.
                    var originalOwner = account.Owner.Capture();
                    string reservedDigest = SessionPlayEncoding.Digest(Receipts(first).First());
                    bool rejected = await Task.Run(() =>
                    {
                        Chummer.Application.Owners.IOwnerContextLeaseAccessor access = account.Owner;
                        if (!access.TryAcquire(originalOwner, out var lease) || lease is null)
                            throw new Exception("Test recovery owner is unavailable.");
                        using (lease)
                        {
                            try
                            {
                                realBridge.ReadAcknowledged(originalOwner, lease, id.Value,
                                    earlierRoll.Intent.Command.Request.OperationId, reservedDigest);
                                return false;
                            }
                            catch (InvalidOperationException ex) when (ex.Message == "The saved recovery receipt changed.")
                            {
                                return true;
                            }
                        }
                    });
                    Check(rejected, "Readback accepted the Reserve receipt instead of the Roll.");
                    rolled = earlierRoll.Operation.Activity;
                    rolledSave = await SnapshotAsync(first);
                    Check(rolled.Phase == Sr5RecoveryPhase.Rolled && CharacterSr5NaturalRecoveryTransaction.ValidActivity(rolled)
                        && rolled.Roll is { Hits: 1, Glitch: false } roll && diceDraws == rolled.Quote.DicePool && diceDraws == 7
                        && roll.RollId == earlierRoll.Intent.Command.Request.OperationId
                        && roll.CompletedAtUtc == finish && rolled.Completion is { CanComplete: true, BoxesHealed: 1, DamageBoxesAfter: 1 }
                        && rolledSave is { Physical: 3, Stun: 2, OperationCount: 3 },
                        "Expected one genuinely saved positive Stun roll, without healing or a favorable reroll.");

                    await TapAsync(page, "sr5-healing-complete");
                    var review = (NativeRecoveryReview)reviewField.GetValue(page)!;
                    Check(await SnapshotAsync(first) == rolledSave && review.SessionReview is not null,
                        "Complete review wrote damage or bypassed live review.");
                    bridgeField.SetValue(first.Coordinator, bridge);
                    bool pendingAtReadback = false;
                    probe.BeforeAcknowledgedRead = (operationId, digest) =>
                    {
                        var retained = journal.Read(originalOwner, id);
                        pendingAtReadback = probe.Committed is { } saved && retained?.Command == saved.Intent.Command
                            && saved.Intent.Command.Request.OperationId == operationId && SessionPlayEncoding.Digest(saved) == digest;
                    };
                    if (returnReceipt) await ConfirmWithRenderCheckAsync(Sr5RecoveryAction.Complete);
                    else await TapAsync(page, "sr5-healing-confirm");
                    committed = probe.Committed ?? throw new Exception("Complete never committed through the production bridge.");
                    if (returnReceipt)
                    {
                        var saved = await SnapshotAsync(first);
                        var screen = (NativeRecoveryScreen?)screenField.GetValue(page);
                        Check(probe.Submits == 1 && probe.Recoveries == 0,
                            "One confirmed Complete must not dispatch another recovery operation.");
                        Check(saved.Revision == rolledSave.Revision + 1 && saved is { Physical: 3, Stun: 1, OperationCount: 4 }
                            && committed.Operation.Activity.Phase == Sr5RecoveryPhase.Completed
                            && SessionPlayEncoding.Digest(committed.Operation.Activity.Roll!) == SessionPlayEncoding.Digest(rolled.Roll!)
                            && Receipts(first).Count(receipt => receipt.Intent.Command.Request.Action == Sr5RecoveryAction.Complete) == 1
                            && diceDraws == 7 && account.Requests == 0,
                            "Complete changed the saved roll, wound result, operation count or offline state.");
                        var display = first.Coordinator.State;
                        Check(display.WorkspaceId == id && display.SavedRevision == saved.Revision
                            && display.DisplayOwnerContext == originalOwner && !display.IsDirty,
                            $"Complete lost the selected successor (matching runner: {display.WorkspaceId == id}, "
                            + $"matching owner: {display.DisplayOwnerContext == originalOwner}, "
                            + $"revision: {display.SavedRevision}, busy: {display.IsBusy}, error: {display.Error is not null}).");
                        Check(display.ActiveTabId == "tab-combat" && display.ActiveActionId == "tab-combat.conditionmonitor"
                            && display.ActiveSectionId == "conditionmonitor" && display.ActiveConditionMonitor is { } monitor
                            && monitor.Tracks.Single(t => t.Track == WorkspaceConditionMonitorTrack.Physical).Filled == saved.Physical
                            && monitor.Tracks.Single(t => t.Track == WorkspaceConditionMonitorTrack.Stun).Filled == saved.Stun,
                            "The selected condition monitor must show the completed rest's saved wounds.");
                        Check(probe.ReceiptReads == 1 && probe.LiveReads == 1 && probe.HistoryReads == 0 && pendingAtReadback,
                            "Complete must check the original receipt and live wounds together before clearing.");
                        Check(journal.Read(originalOwner, id) is null && screen is { Pending: null, Session.Live: { Physical: 3, Stun: 1 } }
                            && screen.Session.Live == screen.Session.Canonical && screen.Session.CanonicalRevision == saved.Revision
                            && screen.Entry.Runner.SavedRevision == committed.Operation.RecordedRevision,
                            "The completed rest is not visible with the exact successor and no pending command.");
                        RequireNoResubmit(page, pending: false);
                        Check(settledRenders.Count == 4, "Expected to observe all four rest confirmations.");
                        foreach (var (action, renders) in settledRenders)
                            Check(renders == 1, $"{action} rendered the settled screen {renders} times.");
                        ui.AssertHealthy();
                        Console.WriteLine("PASS one Complete submission, exact successor and durable readback without another recovery transaction.");
                        return;
                    }
                    pending = journal.Read(account.Owner.Capture(), id) ?? throw new Exception("Lost Complete must remain pending.");
                    committedSave = await SnapshotAsync(first);
                    Check(probe.Submits == 1 && probe.Recoveries == 1 && pending.Command == committed.Intent.Command
                        && pending.CommandDigest == committed.Operation.CommandDigest && pending.Command.Request.Action == Sr5RecoveryAction.Complete
                        && pending.Command.WorkspaceRevision == rolledSave.Revision
                        && committed.Operation.RecordedRevision == rolledSave.Revision + 1
                        && committedSave.Revision == rolledSave.Revision + 1 && committedSave is { Physical: 3, Stun: 1, OperationCount: 4 }
                        && Receipts(first).Count(receipt => receipt.Intent.Command.Request.Action == Sr5RecoveryAction.Complete) == 1,
                        "Response loss must retain the exact Complete request after exactly one wound reduction and completion record.");
                    RequireNoResubmit(page);
                    Check(await first.Coordinator.ConfirmNaturalRecoveryAsync(review, () => true, default) is null
                        && await first.Coordinator.PreviewNaturalRecoveryAsync(review.Screen,
                            pending.Command.Request with { OperationId = Guid.NewGuid() }, () => true, default) is null
                        && probe.Submits == 1 && pending.SameOriginal(journal.Read(account.Owner.Capture(), id))
                        && await SnapshotAsync(first) == committedSave,
                        "A lost response allowed a consumed confirmation or new Complete review to submit again.");
                    CheckCompletionFeedback(page, expected: false);
                    await TapAsync(page, "sr5-healing-recover");
                    CheckCompletionFeedback(page, expected: true);
                    IssuedPageLifecycle(page, "Refresh");
                    CheckCompletionFeedback(page, expected: true);
                    Check(probe.Submits == 1 && probe.Recoveries == 2 && diceDraws == 7
                        && pending.SameOriginal(journal.Read(originalOwner, id)) && await SnapshotAsync(first) == committedSave,
                        "Checking on the original screen must retain Complete and all saved state without replay or new dice.");
                    probe.OriginalUnavailable = false;
                    probe.OriginalOverride = earlierRoll;
                    await TapAsync(page, "sr5-healing-recover");
                    CheckCompletionFeedback(page, expected: true);
                    Check(probe.Submits == 1 && probe.Recoveries == 3 && diceDraws == 7
                        && pending.SameOriginal(journal.Read(originalOwner, id)) && await SnapshotAsync(first) == committedSave,
                        "A wrong receipt on the original screen must remain unconfirmed without changing the saved result.");
                    RequireNoResubmit(page);
                }
                finally
                {
                    IssuedPageLifecycle(page, "OnDisappearing");
                    bridgeField.SetValue(first.Coordinator, realBridge);
                    dieField.SetValue(store, priorDie);
                    GC.KeepAlive(navigation);
                }
            }

            // Recreate the entire graph, restoring the newer saved revision while the old request survives.
            await using (var reopened = CreateRuntime())
            {
                await reopened.Coordinator.InitializeAsync();
                await AccountStartupTask(reopened.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
                Check(reopened.Coordinator.State.WorkspaceId == id && reopened.Coordinator.State.SavedRevision == committedSave.Revision,
                    "Offline startup did not restore the committed revision.");
                reopened.Id = id;
                var realBridge = reopened.Services.GetRequiredService<ISr5SessionRecoveryBridge>();
                var bridge = DispatchProxy.Create<ISr5SessionRecoveryBridge, CommittedHealingResponseLossProbe>();
                var probe = (CommittedHealingResponseLossProbe)(object)bridge;
                probe.Inner = realBridge;
                bridgeField.SetValue(reopened.Coordinator, bridge);
                var page = new Sr5NaturalRecoveryPage(reopened.Coordinator);
                var navigation = new NavigationPage(page);
                try
                {
                    await OpenAsync(page);
                    RequireNoResubmit(page);
                    void CheckOriginalOnly()
                    {
                        var screen = (NativeRecoveryScreen)screenField.GetValue(page)!;
                        Check(screen.Session is null && screen.TransferPending is null
                            && screen.State.Activities.Count == 0 && pending.SameOriginal(screen.Pending)
                            && screen.Entry.Runner.SavedRevision == committedSave.Revision
                            && probe.OptionalReads == 0 && probe.Submits == 0
                            && Buttons(page).Any(button => button.AutomationId == "sr5-healing-recover"
                                && button.Text == "Check recovery completion")
                            && !IssuedElements(page).Any(element => element.AutomationId is
                                "sr5-healing-saved-outcome" or "sr5-healing-completed-outcome"),
                            "A pending completion must offer its exact check before reading optional projections or claiming success.");
                    }
                    CheckOriginalOnly();
                    CheckCompletionFeedback(page, expected: false);
                    Check(probe.Recoveries == 0, "Opening a pending completion must wait for the user to request a lookup.");
                    await TapAsync(page, "sr5-healing-recover"); // Original lookup is still temporarily unavailable.
                    Check(pending.SameOriginal(journal.Read(account.Owner.Capture(), id)) && probe.Submits == 0 && probe.Recoveries == 1
                        && await SnapshotAsync(reopened) == committedSave, "An unavailable Original lookup cleared or rewrote Complete.");
                    RequireNoResubmit(page);
                    CheckCompletionFeedback(page, expected: true);
                    IssuedPageLifecycle(page, "Refresh");
                    CheckCompletionFeedback(page, expected: true);

                    CheckOriginalOnly();
                    // Use an actual earlier receipt as the mismatch control; never synthesize success evidence.
                    probe.OriginalUnavailable = false;
                    probe.OriginalOverride = earlierRoll;
                    await TapAsync(page, "sr5-healing-recover");
                    Check(pending.SameOriginal(journal.Read(account.Owner.Capture(), id)) && probe.Submits == 0 && probe.Recoveries == 2
                        && await SnapshotAsync(reopened) == committedSave, "An earlier Roll receipt incorrectly acknowledged Complete.");
                    RequireNoResubmit(page);
                    CheckCompletionFeedback(page, expected: true);

                    CheckOriginalOnly();
                    probe.OriginalOverride = null;
                    var serviceField = typeof(RunnerSessionCoordinator).GetField("_naturalRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var realService = (ICharacterSr5NaturalRecoveryService)serviceField.GetValue(reopened.Coordinator)!;
                    var service = DispatchProxy.Create<ICharacterSr5NaturalRecoveryService, PendingHealingReadProbe>();
                    var reader = (PendingHealingReadProbe)(object)service;
                    reader.Inner = realService;
                    var planningEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var releasePlanning = new ManualResetEventSlim();
                    reader.DuringRead = () =>
                    {
                        planningEntered.TrySetResult(true);
                        if (!releasePlanning.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Complete planning was not released.");
                    };
                    serviceField.SetValue(reopened.Coordinator, service);
                    var recovering = TapAsync(page, "sr5-healing-recover");
                    try
                    {
                        await planningEntered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                        void CheckCompletedWhilePlanning()
                        {
                            CheckCompletionFeedback(page, expected: false);
                            var saved = IssuedElements(page).OfType<Label>().Single(label => label.AutomationId == "sr5-healing-saved-outcome");
                            var copy = string.Join("\n", IssuedElements(page).OfType<Label>().Select(label => label.Text));
                            Check(!recovering.IsCompleted && reader.Reads == 1 && journal.Read(account.Owner.Capture(), id) is null
                                && saved.IsVisible && saved.Text?.Contains("Recovery saved: 2 → 1 damage.", StringComparison.Ordinal) == true
                                && !copy.Contains("unconfirmed", StringComparison.Ordinal)
                                && !copy.Contains("Checking original recovery result", StringComparison.Ordinal)
                                && !copy.Contains("Refreshing runner", StringComparison.Ordinal)
                                && screenField.GetValue(page) is null && reviewField.GetValue(page) is null
                                && IssuedElements(page).OfType<ActivityIndicator>().Any(element => element.AutomationId == "sr5-healing-working" && element.IsRunning)
                                && Buttons(page).Any(button => button.AutomationId == "sr5-healing-back")
                                && Buttons(page).All(button => button.AutomationId == "sr5-healing-back"),
                                "Verified Complete must remain visible while fresh planning blocks; only Back may remain enabled.");
                        }
                        CheckCompletedWhilePlanning();
                        IssuedPageLifecycle(page, "Refresh");
                        CheckCompletedWhilePlanning();
                    }
                    finally
                    {
                        releasePlanning.Set();
                        try { await recovering; }
                        finally { reader.DuringRead = null; serviceField.SetValue(reopened.Coordinator, realService); }
                    }
                    var screen = (NativeRecoveryScreen)screenField.GetValue(page)!;
                    var completed = screen.State.Activities.Single();
                    Check(probe.LiveReads == 1 && probe.HistoryReads == 0,
                        "Complete must verify live wounds once and plan from that readback without another history lookup.");
                    Check(probe.Recoveries == 3 && probe.Submits == 0 && probe.OptionalReads > 0
                        && probe.Recovered is { } original
                        && SessionPlayEncoding.Digest(original) == SessionPlayEncoding.Digest(committed)
                        && journal.Read(account.Owner.Capture(), id) is null && screen.Pending is null
                        && screen.Entry.Runner.SavedRevision == rolledSave.Revision + 1
                        && screen.Session is { Live: { Physical: 3, Stun: 1 } } && screen.Session.Live == screen.Session.Canonical
                        && screen.Session.CanonicalRevision == committedSave.Revision
                        && completed.Phase == Sr5RecoveryPhase.Completed && CharacterSr5NaturalRecoveryTransaction.ValidActivity(completed)
                        && completed.Quote.ActivityId == rolled.Quote.ActivityId && completed.Roll!.RollId == rolled.Roll!.RollId
                        && SessionPlayEncoding.Digest(completed.Roll) == SessionPlayEncoding.Digest(rolled.Roll)
                        && completed.Completed is { DamageBoxesBefore: 2, DamageBoxesAfter: 1 }
                        && await SnapshotAsync(reopened) == committedSave && diceDraws == 7,
                        "Original lookup must recover exactly the committed Complete, retain its roll and reload the new revision without another write.");
                    await TapAsync(page, "sr5-healing-reload");
                    Check(probe.LiveReads == 2 && probe.HistoryReads == 1,
                        "Explicit reload must reread the saved outcome and current wounds independently of the resolved attempt.");
                    Check(await SnapshotAsync(reopened) == committedSave && probe.Submits == 0 && probe.Recoveries == 3
                        && IssuedElements(page).OfType<Label>().Single(label => label.AutomationId == "sr5-healing-completed-outcome")
                            .Text?.Contains("Recovery saved: 2 → 1 damage.", StringComparison.Ordinal) == true,
                        "Reload must display the original completed outcome without another lookup, submit or write.");
                    RequireNoResubmit(page, pending: false);
                    CheckCompletionFeedback(page, expected: false);
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await CheckRecoveryPlayReturnAsync(reopened, ui);
                    Check(await SnapshotAsync(reopened) == committedSave && probe.Submits == 0 && probe.Recoveries == 3
                        && diceDraws == 7 && journal.Read(account.Owner.Capture(), id) is null,
                        "Returning to Play must only reload; it must not repeat recovery or record damage.");
                }
                finally
                {
                    IssuedPageLifecycle(page, "OnDisappearing");
                    bridgeField.SetValue(reopened.Coordinator, realBridge);
                    GC.KeepAlive(navigation);
                }
            }
            Check(!account.Account.Snapshot.IsLinked && account.Requests == 0, "Recovery accessed account transport.");
            ui.AssertHealthy();
            Console.WriteLine("PASS original Complete receipt after response loss, offline reopen and stale Roll receipt.");
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task CheckRecoveryPlayReturnAsync(NativeRewardRuntime runtime, IssuedPageUiContext ui)
    {
        var culture = CultureInfo.CurrentUICulture;
        var play = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.Playtime);
        var navigation = new NavigationPage(play);
        var panel = (Sr5LocalPlayPanel)typeof(Sr5TableWizardPage)
            .GetField("_durablePlay", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(play)!;
        Sr5NaturalRecoveryPage? recovery = null;
        async Task Appear(NativePageBase page)
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        async Task Tap(Page page, string id)
        {
            var button = IssuedElements(page).OfType<Button>().Single(button => button.AutomationId == id && button.IsEnabled);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        async Task ExpandPlay()
        {
            if (IssuedElements(play).OfType<Button>().Any(button => button.AutomationId == "sr5-local-play-open-all-actions"
                && button.IsEnabled && button.IsVisible))
                await Tap(play, "sr5-local-play-open-all-actions");
        }
        try
        {
            await Appear(play);
            await ExpandPlay();
            var controls = IssuedElements(play).ToList();
            var review = controls.OfType<Button>().Single(b => b.AutomationId == "sr5-local-play-save-condition");
            var injuries = controls.Single(e => e.AutomationId == "sr5-table-playtime-injuries");
            Check(review.IsVisible && review.IsEnabled && controls.IndexOf(review) < controls.IndexOf(injuries),
                "Review saved Play changes must stay above the expanding injury controls.");
            await Tap(play, "sr5-local-play-save-condition");
            recovery = navigation.CurrentPage as Sr5NaturalRecoveryPage
                ?? throw new Exception("Play's existing recovery action did not push the recovery page.");
            IssuedPageLifecycle(play, "OnDisappearing");
            await Appear(recovery);
            foreach (var (language, back, hint) in new[]
            {
                ("en-US", "Back to Play", "Play will reload the saved condition when you return."),
                ("de", "Zurück zum Spiel", "Das Spiel lädt den gespeicherten Zustand neu, wenn du zurückkehrst."),
                ("es", "Volver a la partida", "La partida volverá a cargar el estado guardado cuando regreses.")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                IssuedPageLifecycle(recovery, "Refresh");
                Require(IssuedElements(recovery).OfType<Button>().Single(button => button.AutomationId == "sr5-healing-back").Text == back
                    && IssuedElements(recovery).OfType<Label>().Single(label => label.AutomationId == "sr5-healing-play-return-hint").Text == hint,
                    "Play's recovery route must name its existing Back action and explain the return reload in every phone language.");
            }
            CultureInfo.CurrentUICulture = culture;
            long admission = panel.AdmissionGeneration;
            await Tap(recovery, "sr5-healing-back");
            Require(ReferenceEquals(navigation.CurrentPage, play) && navigation.Navigation.NavigationStack.Count == 1,
                "Back to Play must pop to the existing Play page without opening a damage-entry route.");
            IssuedPageLifecycle(recovery, "OnDisappearing");
            await Appear(play);
            await ExpandPlay();
            var presenter = (Sr5LocalPlayPresenter)typeof(Sr5LocalPlayPanel)
                .GetField("_presenter", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;
            Require(panel.AdmissionGeneration > admission && presenter.Screen.Frame is { } frame && presenter.IsCurrent(frame)
                && presenter.Screen.LoadFailure is null,
                "The existing Play appearance path must reload a current frame after reconciliation and return.");
        }
        finally
        {
            if (recovery is not null) IssuedPageLifecycle(recovery, "OnDisappearing");
            IssuedPageLifecycle(play, "OnDisappearing");
            CultureInfo.CurrentUICulture = culture;
            GC.KeepAlive(navigation);
        }
    }

    public class CommittedHealingResponseLossProbe : DispatchProxy
    {
        internal ISr5SessionRecoveryBridge Inner { get; set; } = null!;
        internal bool OriginalUnavailable { get; set; } = true;
        internal bool ReturnReceipt { get; set; }
        internal Action<Guid, string>? BeforeAcknowledgedRead { get; set; }
        internal int ReceiptReads { get; private set; }
        internal int LiveReads { get; private set; }
        internal int HistoryReads { get; private set; }
        internal int OptionalReads => LiveReads + HistoryReads;
        internal SessionNaturalRecoveryReceipt? OriginalOverride { get; set; }
        internal SessionNaturalRecoveryReceipt? Committed { get; private set; }
        internal SessionNaturalRecoveryReceipt? Recovered { get; private set; }
        internal int Submits { get; private set; }
        internal int Recoveries { get; private set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.ReadAcknowledged))
            {
                ReceiptReads++; LiveReads++;
                BeforeAcknowledgedRead?.Invoke((Guid)args![3]!, (string)args[4]!);
            }
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.Read)) LiveReads++;
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.ReadSavedOutcome)) HistoryReads++;
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.Recover))
            {
                Recoveries++;
                if (OriginalUnavailable) return SessionApiResult<SessionNaturalRecoveryReceipt>.Failed(
                    SessionPlayFailures.Unavailable("session_recovery_result_unknown"));
                if (OriginalOverride is { } earlier) return SessionApiResult<SessionNaturalRecoveryReceipt>.Implemented(earlier);
                var original = (SessionApiResult<SessionNaturalRecoveryReceipt>)method.Invoke(Inner, args)!;
                Recovered = original.Payload;
                return original;
            }
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.Execute))
            {
                Submits++;
                var result = (SessionApiResult<SessionNaturalRecoveryReceipt>)method.Invoke(Inner, args)!;
                Committed = result.Failure is null ? result.Payload : null;
                if (ReturnReceipt) return result;
                throw new IOException("Complete committed, but its response was lost.");
            }
            return method!.Invoke(Inner, args);
        }
    }

    // Read-only display receipts; these projections never authorize a mutation.
    private static Sr5RecoveryActivity CompletedRestForDisplay(Sr5RecoveryActivity template, int? hits, int after = 0)
    {
        var id = Guid.NewGuid();
        var start = template.Reservation.Plan.StartsAtUtc;
        var node = JsonSerializer.SerializeToNode(template with
        {
            Quote = template.Quote with { ActivityId = id },
            Reservation = template.Reservation with { Plan = template.Reservation.Plan with { ActivityId = id } },
            Phase = Sr5RecoveryPhase.Completed,
            Roll = hits is { } count ? new CharacterSr5HealingRollReceipt(Guid.NewGuid(), id, 7,
                Enumerable.Repeat(5, count).Concat(Enumerable.Repeat(2, 7 - count)).ToArray(),
                count, 0, false, false, start.AddHours(1), "start", "roll") : null
        })!;
        node["Completed"] = JsonSerializer.SerializeToNode(new { DamageBoxesBefore = 3, DamageBoxesAfter = after });
        return node.Deserialize<Sr5RecoveryActivity>() ?? throw new Exception("Completed recovery display fixture was not read.");
    }

    private static async Task CheckLoadedRecoveryHistoryAsync(NativeRewardRuntime runtime, IssuedPageUiContext ui,
        SavedHealingOutcomeProbe probe, CareerSocialEntry entry, Sr5RecoveryActivity template)
    {
        Sr5RecoveryActivity Completed(int? hits, int after = 0) => CompletedRestForDisplay(template, hits, after);
        Sr5RecoveryActivity Rolled(int hits, int boxes)
        {
            var node = JsonSerializer.SerializeToNode(Completed(hits, after: 3 - boxes) with
                { Phase = Sr5RecoveryPhase.Rolled, Completed = null })!;
            node["Completion"] = JsonSerializer.SerializeToNode(new { BoxesHealed = boxes });
            return node.Deserialize<Sr5RecoveryActivity>() ?? throw new Exception("Rolled recovery display fixture was not read.");
        }

        var service = DispatchProxy.Create<ICharacterSr5NaturalRecoveryService, PendingHealingReadProbe>();
        var reader = (PendingHealingReadProbe)(object)service;
        var state = new Sr5RecoveryScreen(runtime.Id, entry.Runner.SavedRevision, "auxiliary", "ledger", [], [], []);
        var serviceField = typeof(RunnerSessionCoordinator).GetField("_naturalRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var journalField = typeof(RunnerSessionCoordinator).GetField("_naturalRecoveryJournal", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var priorService = serviceField.GetValue(runtime.Coordinator);
        var priorJournal = journalField.GetValue(runtime.Coordinator);
        var priorSaved = probe.Saved;
        var priorSession = probe.Session;
        int recoveries = probe.Recoveries;
        int submits = probe.Submits;
        serviceField.SetValue(runtime.Coordinator, service);
        journalField.SetValue(runtime.Coordinator, new Sr5NaturalRecoveryJournal(Path.Combine(runtime.StateDirectory, "loaded-healing-history")));
        probe.Session = new(false);
        var page = new Sr5NaturalRecoveryPage(runtime.Coordinator);
        var navigation = new NavigationPage(page);
        Label[] Labels() => IssuedElements(page).OfType<Label>().ToArray();
        Label Outcome() => Labels().Single(x => x.AutomationId == "sr5-healing-completed-outcome");
        void RequireReadOnly() => Require(!IssuedElements(page).OfType<Button>().Any(x => x.IsEnabled
            && x.AutomationId is "sr5-healing-start" or "sr5-healing-roll" or "sr5-healing-confirm"
                or "sr5-healing-complete" or "sr5-healing-cancel"),
            "Completed history must never offer another roll or apply healing.");
        async Task Open(params Sr5RecoveryActivity[] activities)
        {
            IssuedPageLifecycle(page, "OnDisappearing");
            reader.Screen = state with { Activities = activities };
            probe.Saved = activities.LastOrDefault(a => a.Phase == Sr5RecoveryPhase.Completed);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        }
        async Task CheckRefreshAndReopen(Sr5RecoveryActivity activity, Action check)
        {
            int reads = reader.Reads;
            await Open(activity);
            Require(reader.Reads > reads, "The initial appearance must read the current recovery screen.");
            check();
            reads = reader.Reads;
            var reload = IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == "sr5-healing-reload");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(reader.Reads > reads, "The reload must read the current recovery screen.");
            check();
            reads = reader.Reads;
            await Open(activity);
            Require(reader.Reads > reads, "The reopen must read the current recovery screen.");
            check();
        }
        try
        {
            var latest = Completed(5);
            var earlier = Completed(2, after: 1);
            var cancelled = template with { Phase = Sr5RecoveryPhase.Cancelled };
            await Open(earlier, latest, cancelled);
            // Reopen a fully loaded screen, rather than exercising only its loading receipt.
            await Open(earlier, latest, cancelled);
            var text = Outcome().Text;
            var plan = latest.Reservation.Plan;
            Require(reader.Reads >= 2 && text.Contains("Stun · ", StringComparison.Ordinal)
                && text.Contains(plan.StartsAtUtc.UtcDateTime.ToString("g", CultureInfo.CurrentUICulture), StringComparison.Ordinal)
                && text.Contains(plan.CompletesAtUtc.UtcDateTime.ToString("g", CultureInfo.CurrentUICulture), StringComparison.Ordinal)
                && text.Contains("Saved roll: 5 hits.", StringComparison.Ordinal)
                && text.Contains("Recovery saved: 3 → 0 damage.", StringComparison.Ordinal),
                "A reopened loaded history must show the completed track, interval, actual saved hits and before/after damage.");
            Require(Labels().Count(x => x.Text?.Contains("Recovery saved: 3 → 0 damage.", StringComparison.Ordinal) == true) == 1
                && !Labels().Any(x => x.AutomationId == "sr5-healing-saved-outcome")
                && !Labels().Any(x => x.Text?.Contains("Saved roll: 2 hits.", StringComparison.Ordinal) == true)
                && !text.Contains("Review", StringComparison.Ordinal) && !text.Contains("applying", StringComparison.Ordinal),
                "A terminal result must appear once without actionable roll-review wording or a duplicate loading receipt.");
            RequireReadOnly();

            var saved = new SessionPlayConditionState5412(PhysicalMaximum: 10, StunMaximum: 10,
                Physical: 0, Stun: 0, Overflow: 0, Body: 4, OverflowLimit: 4, Stabilized: null, Health: null);
            probe.Session = new(true, saved with { Stun = 2 }, saved, CanonicalRevision: entry.Runner.SavedRevision);
            await Open(latest);
            Require(Outcome().Text == text && text.StartsWith("Last completed rest", StringComparison.Ordinal)
                && IssuedElements(page).OfType<Button>().Any(x => x.AutomationId == "sr5-healing-condition-review"),
                "A new Play injury must preserve the separate previous rest and the live transfer review.");
            RequireReadOnly();
            probe.Session = new(true, Blocker: "Saved condition authority is unavailable.");
            await Open(latest);
            Require(Outcome().Text == text && !IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-condition-review"),
                "A session blocker must retain saved history without offering live transfer.");
            RequireReadOnly();

            var rolled = Rolled(2, 1);
            const string rolledSummary = "Saved roll: 2 hits. Review 1 box of healing before applying.";
            void RequireBlockedRollHistory(bool visible, string expected = rolledSummary)
            {
                var summaries = Labels().Where(x => x.Text?.Contains("Saved roll:", StringComparison.Ordinal) == true).ToArray();
                Require(visible ? summaries.Length == 1 && summaries[0].IsVisible && summaries[0].Text == expected
                    : summaries.Length == 0,
                    "Blocked rolled history must show its actual saved hits and healing boxes once, only for the current workspace and revision.");
                var intervals = Labels().Where(x => x.Text?.Contains("campaign time (UTC)", StringComparison.Ordinal) == true).ToArray();
                Require(visible ? intervals.Length == 1 && intervals[0].IsVisible
                    && intervals[0].Text.Contains(rolled.Reservation.Plan.StartsAtUtc.UtcDateTime.ToString("g", CultureInfo.CurrentUICulture), StringComparison.Ordinal)
                    && intervals[0].Text.Contains(rolled.Reservation.Plan.CompletesAtUtc.UtcDateTime.ToString("g", CultureInfo.CurrentUICulture), StringComparison.Ordinal)
                    : intervals.Length == 0,
                    "Only the matching saved recovery interval may appear while Play is blocked.");
                Require(!Labels().Any(x => x.AutomationId is "sr5-healing-saved-outcome" or "sr5-healing-completed-outcome")
                    && IssuedElements(page).OfType<Button>().All(x => x.AutomationId is "sr5-healing-reload" or "sr5-healing-back"),
                    "Blocked rolled history must offer only reload and back, without a duplicate receipt or mutation controls.");
            }
            await CheckRefreshAndReopen(rolled, () => RequireBlockedRollHistory(true));
            var glitch = rolled with
            {
                Roll = new CharacterSr5HealingRollReceipt(Guid.NewGuid(), rolled.Quote.ActivityId, 7,
                    [5, 5, 1, 1, 1, 1, 2], 2, 4, true, false, rolled.Reservation.Plan.StartsAtUtc.AddHours(1), "start", "roll"),
                Completion = null
            };
            await CheckRefreshAndReopen(glitch, () => RequireBlockedRollHistory(true,
                "Saved roll: 2 hits. Review the saved glitch with your GM. Healing from this roll is unavailable here."));
            var matchingState = state;
            foreach (var stale in new[]
            {
                matchingState with { WorkspaceId = new(Guid.NewGuid().ToString("D")) },
                matchingState with { WorkspaceRevision = entry.Runner.SavedRevision + 1 }
            })
            {
                state = stale;
                await CheckRefreshAndReopen(rolled, () => RequireBlockedRollHistory(false));
            }
            state = matchingState;
            await CheckRefreshAndReopen(rolled, () => RequireBlockedRollHistory(true));
            probe.Session = new(false);

            // Zero is a saved fact; absent rolls must not be reconstructed from healed boxes.
            var cancellations = Enumerable.Range(0, 4).Select(_ => Completed(null) with
                { Phase = Sr5RecoveryPhase.Cancelled, Completed = null }).ToArray();
            foreach (var hits in new int?[] { 0, null })
            {
                int after = hits.HasValue ? 3 : 1;
                await Open(new[] { Completed(hits, after) }.Concat(cancellations).ToArray());
                text = Outcome().Text;
                Require(text.Contains($"Recovery saved: 3 → {after} damage.", StringComparison.Ordinal)
                    && (hits.HasValue ? text.Contains("Saved roll: 0 hits.", StringComparison.Ordinal)
                        : !text.Contains("Saved roll:", StringComparison.Ordinal)),
                    "The latest completed rest must survive the recent-history limit, retain zero hits and omit missing roll facts.");
                RequireReadOnly();
            }
            foreach (var (language, expected) in new[]
            {
                ("de", "Gespeicherter Wurf: 0 Erfolge."), ("es", "Tirada guardada: 0 éxitos.")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                await Open(Completed(0, after: 3));
                Require(Outcome().Text.Contains(expected, StringComparison.Ordinal), "Saved terminal hits must be localized.");
            }
            foreach (var (language, hits, boxes, expected) in new[]
            {
                ("en-US", 0, 0, "Saved roll: 0 hits. Review 0 boxes of healing before applying."),
                ("en-US", 1, 1, "Saved roll: 1 hit. Review 1 box of healing before applying."),
                ("en-US", 2, 1, "Saved roll: 2 hits. Review 1 box of healing before applying."),
                ("en-US", 2, 2, "Saved roll: 2 hits. Review 2 boxes of healing before applying."),
                ("de", 0, 0, "Gespeicherter Wurf: 0 Erfolge. Prüfe 0 Kästchen Heilung vor dem Anwenden."),
                ("de", 1, 1, "Gespeicherter Wurf: 1 Erfolg. Prüfe 1 Kästchen Heilung vor dem Anwenden."),
                ("de", 2, 1, "Gespeicherter Wurf: 2 Erfolge. Prüfe 1 Kästchen Heilung vor dem Anwenden."),
                ("de", 2, 2, "Gespeicherter Wurf: 2 Erfolge. Prüfe 2 Kästchen Heilung vor dem Anwenden."),
                ("es", 0, 0, "Tirada guardada: 0 éxitos. Revisa 0 casillas de curación antes de aplicarlas."),
                ("es", 1, 1, "Tirada guardada: 1 éxito. Revisa 1 casilla de curación antes de aplicarla."),
                ("es", 2, 1, "Tirada guardada: 2 éxitos. Revisa 1 casilla de curación antes de aplicarla."),
                ("es", 2, 2, "Tirada guardada: 2 éxitos. Revisa 2 casillas de curación antes de aplicarlas.")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                await CheckRefreshAndReopen(Rolled(hits, boxes), () =>
                    Require(Labels().Any(x => x.Text == expected),
                        $"Saved hits and healing boxes must agree independently in {language}, including after reload and reopen: {expected}"));
                string expectedRoll = expected[..(expected.IndexOf('.') + 1)];
                await CheckRefreshAndReopen(Completed(hits, after: 3 - boxes), () =>
                {
                    Require(Outcome().Text.Contains(expectedRoll, StringComparison.Ordinal)
                        && !Outcome().Text.Contains(expected, StringComparison.Ordinal),
                        $"Completed history must retain the actual localized hit count without healing-review wording in {language}: {expectedRoll}");
                    RequireReadOnly();
                });
            }
            Require(reader.UnexpectedCalls == 0 && reader.Recoveries == 0
                && probe.UnexpectedCalls == 0 && probe.Recoveries == recoveries && probe.Submits == submits,
                "Loading, reloading and reopening recovery history must never submit or dispatch a recovery write.");
        }
        finally
        {
            IssuedPageLifecycle(page, "OnDisappearing");
            serviceField.SetValue(runtime.Coordinator, priorService);
            journalField.SetValue(runtime.Coordinator, priorJournal);
            probe.Saved = priorSaved; probe.Session = priorSession;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            GC.KeepAlive(navigation);
        }
    }

    private static async Task CheckPendingReservationFeedbackAsync(NativeRewardRuntime runtime, IssuedPageUiContext ui,
        ControlledLinkedOwner owners, SavedHealingOutcomeProbe probe, CareerSocialEntry entry,
        Sr5RecoveryCommand template, Sr5RecoveryActivity activity, long earlierRevision)
    {
        // Supply controlled Core responses. The real coordinator issues the screens,
        // reads the real pending journal and resolves button taps through the bridge.
        var service = DispatchProxy.Create<ICharacterSr5NaturalRecoveryService, PendingHealingReadProbe>();
        var reader = (PendingHealingReadProbe)(object)service;
        reader.Screen = new(runtime.Id, entry.Runner.SavedRevision, new string('a', 64), new string('b', 64), [], [], []);
        var journal = new Sr5NaturalRecoveryJournal(Path.Combine(runtime.StateDirectory, "pending-healing-feedback"));
        var coordinatorType = typeof(RunnerSessionCoordinator);
        var serviceField = coordinatorType.GetField("_naturalRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var journalField = coordinatorType.GetField("_naturalRecoveryJournal", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var priorService = serviceField.GetValue(runtime.Coordinator);
        var priorJournal = journalField.GetValue(runtime.Coordinator);
        serviceField.SetValue(runtime.Coordinator, service);
        journalField.SetValue(runtime.Coordinator, journal);
        probe.Saved = null;
        var condition = new SessionPlayConditionState5412(PhysicalMaximum: 10, StunMaximum: 10,
            Physical: 3, Stun: 2, Overflow: 0, Body: 4, OverflowLimit: 4, Stabilized: null, Health: null);
        probe.Session = new(true, condition, condition, CanonicalRevision: entry.Runner.SavedRevision);
        var clock = new DamageSaveFeedbackClock();
        DamageSaveFeedbackTimer? timer = null;
        TaskCompletionSource? warmProgressStarted = null;
        var page = new Sr5NaturalRecoveryPage(runtime.Coordinator, clock, () =>
        {
            timer = new DamageSaveFeedbackTimer();
            warmProgressStarted?.TrySetResult();
            return timer;
        });
        Label Progress() => IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-healing-status");
        var navigation = new NavigationPage(page);
        const string checkedCopy = "Reservation checked. The result is still unconfirmed.";
        const string proofCopy = "Chummer will dismiss this request only if it can confirm that no time was reserved.";
        string Copy() => string.Join("\n", IssuedElements(page).OfType<Label>().Select(x => x.Text));
        Button[] Buttons() => IssuedElements(page).OfType<Button>().Where(x => x.IsEnabled).ToArray();
        void RequireReservationOrder(bool ammunitionExpected)
        {
            var elements = IssuedElements(page).ToArray();
            int checkIndex = Array.FindIndex(elements, x => x.AutomationId == "sr5-healing-recover");
            int dismissIndex = Array.FindIndex(elements, x => x.AutomationId == "sr5-healing-dismiss-reservation");
            int liveIndex = Array.FindIndex(elements, x => x is Label label
                && label.Text?.StartsWith("Current live wounds:", StringComparison.Ordinal) == true);
            int savedIndex = Array.FindIndex(elements, x => x is Label label
                && label.Text?.StartsWith("Saved wounds:", StringComparison.Ordinal) == true);
            Require(checkIndex >= 0 && dismissIndex == checkIndex + 1 && liveIndex > dismissIndex && savedIndex > liveIndex
                && elements.Take(dismissIndex).OfType<Label>().Count() == 3,
                "Both reservation choices must precede the live and saved wounds, with only the title, pending notice and proof guidance above them.");
            int ammunitionIndex = Array.FindIndex(elements, x => x.AutomationId == "sr5-healing-ammunition-status");
            Require(ammunitionExpected ? ammunitionIndex > dismissIndex && ammunitionIndex < liveIndex : ammunitionIndex < 0,
                "A relevant ammunition status must follow the reservation choices and precede wounds; an empty category must be omitted.");
        }
        async Task Tap(string id)
        {
            var button = Buttons().Single(x => x.AutomationId == id);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        Sr5NaturalRecoveryPending Pending(Sr5RecoveryAction action, bool session = true,
            Guid? operationId = null, long? revision = null, string? auxiliaryDigest = null,
            Sr5RecoveryActivity? reviewedActivity = null, DateTimeOffset? gameTimeUtc = null,
            CharacterSr5HealingCancellationQuote? cancellation = null)
        {
            string hash = new('a', 64);
            var command = new Sr5RecoveryCommand(template.Request with
                { OperationId = operationId ?? Guid.NewGuid(), Action = action, GameTimeUtc = gameTimeUtc ?? template.Request.GameTimeUtc },
                entry.Owner.Owner.NormalizedValue, revision ?? entry.Runner.SavedRevision, auxiliaryDigest ?? hash, hash,
                cancellation?.ExpectedQuoteDigest ?? hash,
                cancellation is null ? hash : CharacterSr5NaturalRecoveryTransaction.Digest(reviewedActivity), true);
            command = command with { ReviewDigest = CharacterSr5NaturalRecoveryTransaction.ReviewDigest(command) };
            var review = new Sr5RecoveryReview(command with { ExplicitlyConfirmed = false }, reviewedActivity ?? activity, null, cancellation);
            var live = JsonSerializer.Deserialize<SessionNaturalRecoveryReview>(JsonSerializer.Serialize(new
            { OwnerId = command.OwnerId, CharacterId = runtime.Id.Value, Recovery = review, Digest = "" }))
                ?? throw new Exception("Pending lookup fixture needs a live review.");
            live = live with { Digest = SessionPlayEncoding.Digest(live) };
            var pending = new Sr5NaturalRecoveryPending(command, CharacterSr5NaturalRecoveryTransaction.Digest(command),
                entry.Owner.Owner.IsLocalSingleUser) { OriginalReview = review, SessionReview = session ? live : null };
            Require(pending.IsValid, "Pending lookup fixture must pass the production journal validation.");
            return pending;
        }
        async Task Open(Sr5NaturalRecoveryPending pending)
        {
            IssuedPageLifecycle(page, "OnDisappearing");
            if (journal.Read(entry.Owner, runtime.Id) is { } previous) journal.ClearResolved(previous);
            journal.Create(pending);
            probe.Pending = pending;
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        }
        void RequireRetained(Sr5NaturalRecoveryPending pending)
        {
            Require(pending.SameOriginal(journal.Read(entry.Owner, runtime.Id)), "An unresolved lookup must retain the exact original request.");
            Require(!Buttons().Any(x => x.AutomationId is "sr5-healing-start" or "sr5-healing-roll"
                or "sr5-healing-confirm" or "sr5-healing-complete" or "sr5-healing-cancel")
                && !Copy().Contains("Time reserved.", StringComparison.Ordinal)
                && !Copy().Contains("The original action was not applied.", StringComparison.Ordinal)
                && !Copy().Contains("was dismissed.", StringComparison.Ordinal)
                && !Copy().Contains("Saved recovery refreshed.", StringComparison.Ordinal),
                "Missing results must neither claim success or absence nor enable another recovery action.");
        }
        async Task CheckVerifiedReadbacksAsync()
        {
            string hash = new('a', 64);
            var before = reader.Screen ?? throw new Exception("Readback fixture needs a planning screen.");
            var matched = probe.Session ?? throw new Exception("Readback fixture needs a live session.");
            var pageType = typeof(Sr5NaturalRecoveryPage);
            var screenField = pageType.GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new Exception("Readback fixture needs the page screen field.");
            var reviewField = pageType.GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new Exception("Readback fixture needs the page review field.");
            NativeRecoveryScreen Issued() => screenField.GetValue(page) as NativeRecoveryScreen
                ?? throw new Exception("Readback fixture needs a coordinator-issued screen.");
            var starts = activity.Reservation.Plan.StartsAtUtc;
            if (!CharacterSr5DowntimeHealingRules.TryCreateQuote(new(runtime.Id, entry.Runner.SavedRevision, 1,
                template.Request.ActivityId, true, "sr5", template.Request.Track, condition.Stun, condition.Body, 3, [], starts,
                hash, hash, hash, hash), out var quote) || quote is null)
                throw new Exception("Readback fixture needs a coherent Core quote.");
            if (!CharacterSr5DowntimeHealingRules.TryCreatePlan(quote, Guid.NewGuid(), starts, out var plan) || plan is null)
                throw new Exception("Readback fixture needs a coherent plan.");
            if (!CharacterSr5DowntimeHealingRules.TryReserve(quote, plan, quote.QuoteDigest, plan.PlanDigest,
                entry.Runner.SavedRevision, 1, starts, true, out var reservation) || reservation is null)
                throw new Exception("Readback fixture needs a reservation.");
            if (!CharacterSr5DowntimeHealingRules.TryStart(quote, reservation, reservation.ReservationDigest,
                entry.Runner.SavedRevision, 1, starts, true, out var started) || started is null)
                throw new Exception("Readback fixture needs a started interval.");
            var reserved = new Sr5RecoveryActivity(quote, reservation, Sr5RecoveryPhase.Reserved, hash);
            var startedActivity = reserved with { Phase = Sr5RecoveryPhase.Started, Started = started };
            if (!CharacterSr5DowntimeHealingRules.TryCreateRollReceipt(started, started.StartDigest, Guid.NewGuid(),
                started.EligibleCompletionUtc, Enumerable.Repeat(5, quote.DicePool).ToArray(), out var roll)
                || !CharacterSr5DowntimeHealingRules.TryCreateCompletionQuote(quote, started, roll, out var completion))
                throw new Exception("Readback fixture needs a coherent settled roll and completion quote.");
            var rolled = startedActivity with { Phase = Sr5RecoveryPhase.Rolled, Roll = roll, Completion = completion };
            async Task TapWithBlockedPlanningAsync(string id, Sr5RecoveryAction action, Action? whileBlocked = null,
                CharacterSr5HealingRollReceipt? savedRoll = null)
            {
                var expectedRoll = savedRoll ?? roll;
                var button = Buttons().Single(x => x.AutomationId == id);
                var reload = Buttons().Single(x => x.AutomationId == "sr5-healing-reload");
                var original = probe.Pending ?? throw new Exception("Readback fixture needs the original request.");
                var readbackEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var planningEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var releaseReadback = new ManualResetEventSlim();
                using var releasePlanning = new ManualResetEventSlim();
                var priorSessionRead = probe.DuringSessionRead;
                var priorPlanningRead = reader.DuringRead;
                probe.DuringSessionRead = () =>
                {
                    priorSessionRead?.Invoke();
                    readbackEntered.TrySetResult(true);
                    if (!releaseReadback.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Readback was not released.");
                };
                reader.DuringRead = () =>
                {
                    priorPlanningRead?.Invoke();
                    planningEntered.TrySetResult(true);
                    if (!releasePlanning.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Prepared planning was not released.");
                };
                var tapping = Tap(id);
                try
                {
                    await readbackEntered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                    Require(original.SameOriginal(journal.Read(entry.Owner, runtime.Id))
                        && !IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-saved-outcome"),
                        "An original receipt must not show acceptance before verified readback clears the guarded journal.");
                    var wait = timer ?? throw new Exception("Recovery needs progress while readback is pending.");
                    var status = Progress();
                    string? originalStage = status.Text;
                    var reads = (reader.Reads, probe.SessionReads, probe.Reads, probe.Submits, probe.Recoveries);
                    clock.Advance(4);
                    wait.Fire();
                    Require(wait.IsRunning && wait.IsRepeating && wait.Interval == TimeSpan.FromSeconds(5)
                        && status.Text == originalStage, "A short wait must show just the current stage.");
                    clock.Advance(1);
                    wait.Fire();
                    Require(ReferenceEquals(Progress(), status) && status.Text == $"{originalStage}\nStill working. 5 s elapsed."
                        && reads == (reader.Reads, probe.SessionReads, probe.Reads, probe.Submits, probe.Recoveries),
                        "A long readback must update the issued status without new reads, writes or a redraw.");
                    releaseReadback.Set();
                    await planningEntered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                    var saved = IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-healing-saved-outcome");
                    Require(!tapping.IsCompleted && journal.Read(entry.Owner, runtime.Id) is null
                        && saved.IsVisible && saved.Text?.Contains(action switch
                        {
                            Sr5RecoveryAction.Reserve => "Time reserved.",
                            Sr5RecoveryAction.Start => "Recovery started.",
                            _ => $"Saved roll: {expectedRoll.Hits} {(expectedRoll.Hits == 1 ? "hit" : "hits")}."
                        }, StringComparison.Ordinal) == true
                        && !Copy().Contains("unconfirmed", StringComparison.Ordinal)
                        && !Copy().Contains("Checking original recovery result", StringComparison.Ordinal)
                        && !Copy().Contains("Refreshing runner", StringComparison.Ordinal)
                        && screenField.GetValue(page) is null && reviewField.GetValue(page) is null
                        && IssuedElements(page).OfType<ActivityIndicator>().Any(x => x.AutomationId == "sr5-healing-working" && x.IsRunning)
                        && Buttons().Any(x => x.AutomationId == "sr5-healing-back")
                        && Buttons().All(x => x.AutomationId == "sr5-healing-back"),
                        "Verified Reserve/Start/Roll acknowledgement must be visible while fresh planning blocks; only Back may remain enabled.");
                    clock.Advance(5);
                    wait.Fire();
                    Require(ReferenceEquals(timer, wait) && Progress().Text?.EndsWith("Still working. 10 s elapsed.", StringComparison.Ordinal) == true
                        && status.Text == $"{originalStage}\nStill working. 5 s elapsed.",
                        "Fresh planning must keep elapsed time and leave the retired readback label untouched.");
                    // Retained controls must not reenter the coordinator while the gate is held.
                    ((IButtonController)button).SendClicked();
                    ((IButtonController)reload).SendClicked();
                    whileBlocked?.Invoke();
                }
                finally
                {
                    releaseReadback.Set(); releasePlanning.Set();
                    try { await tapping; }
                    finally { probe.DuringSessionRead = priorSessionRead; reader.DuringRead = priorPlanningRead; }
                }
            }
            try
            {
                foreach (var action in new[] { Sr5RecoveryAction.Reserve, Sr5RecoveryAction.Start, Sr5RecoveryAction.Roll })
                {
                    var completed = action switch
                    {
                        Sr5RecoveryAction.Reserve => reserved,
                        Sr5RecoveryAction.Start => startedActivity,
                        _ => rolled
                    };
                    var reviewed = action == Sr5RecoveryAction.Roll ? startedActivity : reserved;
                    Require(CharacterSr5NaturalRecoveryTransaction.ValidActivity(completed),
                        "Readback tests must use an activity that passes real acknowledgement validation.");
                    var pending = Pending(action, reviewedActivity: reviewed,
                        operationId: action == Sr5RecoveryAction.Roll ? roll.RollId : null,
                        gameTimeUtc: action == Sr5RecoveryAction.Roll ? roll.CompletedAtUtc : null);
                    var sessionReview = pending.SessionReview ?? throw new Exception("Readback fixture needs a live review.");
                    var receipt = new SessionNaturalRecoveryReceipt(new(sessionReview, pending.Command, starts),
                        new(pending.Command, pending.CommandDigest, completed, entry.Runner.SavedRevision, hash, hash, hash),
                        null!, condition, hash);
                    probe.RecoveryResult = SessionApiResult<SessionNaturalRecoveryReceipt>.Implemented(receipt);
                    probe.ReviewResult = SessionApiResult<SessionNaturalRecoveryReview>.Implemented(sessionReview);
                    reader.Screen = before with { LedgerDigest = hash, Activities = [reviewed] };
                    int initialHistory = probe.Reads, initialSessions = probe.SessionReads, initialPlans = reader.Reads;
                    int initialSubmits = probe.Submits, initialLookups = probe.Recoveries;
                    await Open(pending);
                    Require(Issued() is { Session: null, TransferPending: null } && pending.SameOriginal(Issued().Pending)
                        && probe.Reads == initialHistory && probe.SessionReads == initialSessions && reader.Reads == initialPlans
                        && probe.Submits == initialSubmits && probe.Recoveries == initialLookups
                        && Buttons().Single(b => b.AutomationId == "sr5-healing-recover").IsEnabled,
                        $"Opening a pending {action} must offer the original check without reading optional details or executing it.");
                    RequireRetained(pending);
                    if (action is Sr5RecoveryAction.Reserve or Sr5RecoveryAction.Roll)
                    {
                        await Tap("sr5-healing-reload");
                        Require(Issued().Session is not null && pending.SameOriginal(Issued().Pending)
                            && probe.SessionReads == initialSessions + 1 && reader.Reads == initialPlans + 1
                            && probe.Submits == initialSubmits && probe.Recoveries == initialLookups,
                            "Explicit reload must still read current wounds and planning details without repeating the action.");
                        RequireRetained(pending);
                    }
                    journal.ClearResolved(pending);
                    await Tap("sr5-healing-reload");
                    var review = await runtime.Coordinator.PreviewNaturalRecoveryAsync(Issued(), pending.Command.Request,
                        () => true, CancellationToken.None) ?? throw new Exception("Readback fixture needs an issued live review.");
                    reviewField.SetValue(page, review);
                    IssuedPageLifecycle(page, "Refresh");
                    reader.Screen = (reader.Screen ?? throw new Exception("Readback fixture lost its planning screen."))
                        with { Activities = [completed] };
                    bool leasedRead = false, separatePlanningLease = false;
                    probe.DuringSessionRead = () => leasedRead = owners.ActiveLeases == 1;
                    reader.DuringRead = () =>
                    {
                        if (owners.ActiveLeases != 0) return;
                        if (((IOwnerContextLeaseAccessor)owners).TryAcquire(entry.Owner, out var lease))
                        { using (lease) separatePlanningLease = owners.ActiveLeases == 1; }
                    };
                    int sessions = probe.SessionReads, plans = reader.Reads, history = probe.Reads;
                    int submits = probe.Submits, recoveries = probe.Recoveries;
                    await TapWithBlockedPlanningAsync("sr5-healing-confirm", action);
                    probe.DuringSessionRead = null; reader.DuringRead = null;
                    Require(probe.SessionReads == sessions + 1 && reader.Reads == plans + 1 && probe.Reads == history
                        && probe.Submits == submits + 1 && probe.Recoveries == recoveries + 1
                        && leasedRead && separatePlanningLease && journal.Read(entry.Owner, runtime.Id) is null
                        && Issued().Entry.Runner.SavedRevision == entry.Runner.SavedRevision
                        && Issued().State.Activities.Single() == completed
                        && Buttons().Any(x => x.AutomationId == (action switch
                        {
                            Sr5RecoveryAction.Reserve => "sr5-healing-start",
                            Sr5RecoveryAction.Start => "sr5-healing-roll",
                            _ => "sr5-healing-complete"
                        })),
                        "Live Reserve/Start/Roll must submit once, verify one leased read and plan once outside that lease at the same revision.");
                    string expectedPhase = action switch
                    {
                        Sr5RecoveryAction.Reserve => "Time reserved.",
                        Sr5RecoveryAction.Start => "Recovery started.",
                        _ => "Saved roll:"
                    };
                    void RequireSinglePhase() =>
                        Require(IssuedElements(page).OfType<Label>().Count(label =>
                            label.IsVisible && label.Text?.StartsWith(expectedPhase, StringComparison.Ordinal) == true) == 1,
                            $"Show the current {action} result once, preserving the interval and next action.");
                    RequireSinglePhase();
                    int acknowledgements = 0;
                    Require(await runtime.Coordinator.ConfirmNaturalRecoveryAsync(review, () => true, CancellationToken.None,
                        readbackAccepted: _ => acknowledgements++) is null
                        && acknowledgements == 0 && probe.Submits == submits + 1 && probe.SessionReads == sessions + 1,
                        "A prepared screen must not make the consumed confirmation replayable.");

                    sessions = probe.SessionReads; plans = reader.Reads;
                    await Tap("sr5-healing-reload");
                    Require(probe.SessionReads == sessions + 1 && reader.Reads == plans + 1 && probe.Submits == submits + 1,
                        "A later reload must not reuse the prepared readback at the same revision.");
                    RequireSinglePhase();
                    probe.Session = matched with { Blocker = "Changed live admission" };
                    Require(await runtime.Coordinator.PreviewNaturalRecoveryAsync(Issued(), pending.Command.Request with
                        { OperationId = Guid.NewGuid() }, () => true, CancellationToken.None) is null
                        && probe.SessionReads == sessions + 2 && probe.Submits == submits + 1,
                        "The next action must check current live admission even at the same saved revision.");
                    probe.Session = matched;

                    await Open(pending);
                    sessions = probe.SessionReads; plans = reader.Reads; history = probe.Reads; submits = probe.Submits; recoveries = probe.Recoveries;
                    await TapWithBlockedPlanningAsync("sr5-healing-recover", action);
                    Require(probe.SessionReads == sessions + 1 && reader.Reads == plans + 1 && probe.Reads == history
                        && probe.Submits == submits && probe.Recoveries == recoveries + 1 && journal.Read(entry.Owner, runtime.Id) is null,
                        "Original-result lookup must use the same one-read handoff without another submit.");

                    await Open(pending);
                    sessions = probe.SessionReads; plans = reader.Reads;
                    submits = probe.Submits; recoveries = probe.Recoveries;
                    NativeRecoveryResolution? displayed = null;
                    var afterDisplayError = await runtime.Coordinator.RecoverNaturalRecoveryAsync(
                        Issued(), () => true, CancellationToken.None, readbackAccepted: accepted =>
                        {
                            displayed = accepted;
                            throw new InvalidOperationException("Failed to refresh the saved result.");
                        });
                    Require(displayed is { Pending: false }
                        && afterDisplayError is { Pending: false, PreparedScreen: { } freshPlan, PlanFailure: null }
                        && afterDisplayError.Result == displayed.Result
                        && freshPlan.Entry == entry && freshPlan.Pending is null && freshPlan.TransferPending is null
                        && freshPlan.State.Activities.Single() == completed
                        && journal.Read(entry.Owner, runtime.Id) is null && probe.SessionReads == sessions + 1
                        && reader.Reads == plans + 1 && probe.Submits == submits && probe.Recoveries == recoveries + 1,
                        $"A display failure must preserve the verified {action} result and load one fresh plan without replay.");

                    foreach (var cancel in new[] { true, false })
                    {
                        await Open(pending);
                        using var lifetime = new CancellationTokenSource();
                        bool selected = true;
                        sessions = probe.SessionReads; plans = reader.Reads; recoveries = probe.Recoveries;
                        var abandoned = await runtime.Coordinator.RecoverNaturalRecoveryAsync(
                            Issued(), () => selected, lifetime.Token, readbackAccepted: _ =>
                            {
                                if (cancel) lifetime.Cancel(); else selected = false;
                                throw new InvalidOperationException("The view went away during acknowledgement.");
                            });
                        Require(abandoned is { Pending: true, PreparedScreen: null } && reader.Reads == plans
                            && journal.Read(entry.Owner, runtime.Id) is null && probe.SessionReads == sessions + 1
                            && probe.Submits == submits && probe.Recoveries == recoveries + 1,
                            "A verified receipt stays settled when the page leaves. No read or action can cross the selection.");
                    }

                    foreach (string fault in new[] { "checking", "refreshing", "changed", "cancel-progress", "stale-progress" })
                    {
                        await Open(pending);
                        using var stopped = new CancellationTokenSource();
                        int views = 0, stages = 0;
                        bool active = true;
                        void Progress(NativeRecoveryStage stage)
                        {
                            stages++;
                            if (fault == "cancel-progress") stopped.Cancel();
                            if (fault == "stale-progress") active = false;
                            if (fault == "checking" && stage == NativeRecoveryStage.CheckingOriginalResult
                                || fault == "refreshing" && stage == NativeRecoveryStage.RefreshingRunner
                                || !active || stopped.IsCancellationRequested)
                                throw new InvalidOperationException("Progress view unavailable.");
                        }
                        void Changed(object? sender, EventArgs args)
                        {
                            views++;
                            throw new InvalidOperationException("Result view unavailable.");
                        }
                        recoveries = probe.Recoveries; sessions = probe.SessionReads;
                        if (fault == "changed") runtime.Coordinator.Changed += Changed;
                        NativeRecoveryResolution? observed;
                        try
                        {
                            observed = await runtime.Coordinator.RecoverNaturalRecoveryAsync(
                                Issued(), () => active, stopped.Token, stageChanged: Progress);
                        }
                        finally { runtime.Coordinator.Changed -= Changed; }
                        Require(probe.Submits == submits, "A failed display must never resubmit an action.");
                        if (fault is "cancel-progress" or "stale-progress")
                        {
                            Require(observed is { Pending: true } && stages == 1 && probe.Recoveries == recoveries
                                && probe.SessionReads == sessions && pending.SameOriginal(journal.Read(entry.Owner, runtime.Id)),
                                "Cancellation or stale selection during progress must leave the exact original untouched.");
                            continue;
                        }
                        Require(observed is { Pending: false } && stages == 2 && probe.Recoveries == recoveries + 1
                            && probe.SessionReads == sessions + 1 && observed.Result.Operation == receipt.Operation
                            && journal.Read(entry.Owner, runtime.Id) is null
                            && observed.PlanFailure is null && observed.PreparedScreen is { } currentPlan
                            && currentPlan.Entry == entry && currentPlan.State.Activities.Single() == completed
                            && (fault != "changed" || views == 1),
                            $"A {fault} display failure must preserve the matched {action} receipt and readback.");
                    }

                    if (action is Sr5RecoveryAction.Reserve or Sr5RecoveryAction.Roll)
                    {
                        bool checkingRoll = action == Sr5RecoveryAction.Roll;
                        string checkLabel = checkingRoll ? "Check roll result" : "Check reservation";
                        string nextAction = checkingRoll ? "sr5-healing-complete" : "sr5-healing-start";
                        await Open(pending);
                        Require(await runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(entry, () => true,
                            CancellationToken.None, pending.Command with { ReviewDigest = hash }, openingPage: true) is null,
                            "A different request must not borrow this original check.");
                        journal.ClearResolved(pending);
                        await Tap("sr5-healing-reload");
                        var retryReview = await runtime.Coordinator.PreviewNaturalRecoveryAsync(Issued(),
                            pending.Command.Request, () => true, CancellationToken.None)
                            ?? throw new Exception("Missing original recovery preview.");
                        reviewField.SetValue(page, retryReview);
                        IssuedPageLifecycle(page, "Refresh");
                        probe.RecoveryResult = null;
                        sessions = probe.SessionReads; plans = reader.Reads; history = probe.Reads;
                        submits = probe.Submits; recoveries = probe.Recoveries;
                        await Tap("sr5-healing-confirm");
                        RequireRetained(pending);
                        Require(Issued().Session is null && pending.SameOriginal(Issued().Pending)
                            && Buttons().Any(b => b.AutomationId == "sr5-healing-recover" && b.Text == checkLabel)
                            && !Buttons().Any(b => b.AutomationId is "sr5-healing-roll" or "sr5-healing-confirm" or "sr5-healing-complete")
                            && probe.SessionReads == sessions && reader.Reads == plans && probe.Reads == history
                            && probe.Submits == submits + 1 && probe.Recoveries == recoveries + 1,
                            $"Unconfirmed {action} needs an immediate original lookup without any optional load or repeat.");
                        submits = probe.Submits;
                        using (var allowOptional = new ManualResetEventSlim())
                        {
                            var savedHistoryHook = probe.AfterRead;
                            var savedSessionHook = probe.DuringSessionRead;
                            var savedPlanningHook = reader.DuringRead;
                            void BlockOptional()
                            {
                                if (!allowOptional.Wait(TimeSpan.FromSeconds(30)))
                                    throw new TimeoutException("Optional reservation display was not released.");
                            }
                            probe.AfterRead = BlockOptional;
                            probe.DuringSessionRead = BlockOptional;
                            reader.DuringRead = BlockOptional;
                            Task? checking = null;
                            try
                            {
                                checking = Tap("sr5-healing-recover");
                                await checking.WaitAsync(TimeSpan.FromSeconds(15));
                                RequireRetained(pending);
                                Require(Issued().Session is null && pending.SameOriginal(Issued().Pending)
                                    && Buttons().Any(b => b.AutomationId == "sr5-healing-recover")
                                    && Copy().Contains(checkingRoll ? "Do not roll again." : checkedCopy, StringComparison.Ordinal)
                                    && (!checkingRoll || !Buttons().Any(b => b.AutomationId is "sr5-healing-dismiss-reservation"
                                        or "sr5-healing-roll" or "sr5-healing-confirm" or "sr5-healing-complete"))
                                    && probe.Reads == history && reader.Reads == plans && probe.SessionReads == sessions
                                    && probe.Submits == submits && probe.Recoveries == recoveries + 2
                                    && owners.ActiveLeases == 0,
                                    "Another unresolved check must retain the original without waiting on optional reads.");
                            }
                            finally
                            {
                                allowOptional.Set();
                                try { if (checking is not null) await checking; }
                                finally
                                {
                                    probe.AfterRead = savedHistoryHook;
                                    probe.DuringSessionRead = savedSessionHook;
                                    reader.DuringRead = savedPlanningHook;
                                }
                            }
                        }
                        probe.RecoveryResult = SessionApiResult<SessionNaturalRecoveryReceipt>.Implemented(receipt);
                        await Tap("sr5-healing-recover");
                        Require(journal.Read(entry.Owner, runtime.Id) is null && probe.Submits == submits
                            && probe.Recoveries == recoveries + 3 && probe.SessionReads == sessions + 1
                            && reader.Reads == plans + 1 && Buttons().Any(b => b.AutomationId == nextAction),
                            $"Only fresh readback of the checked original may offer {nextAction}.");
                        RequireSinglePhase();
                    }

                    var failures = new[] { "live", "canonical", "revision", "blocked", "throw", "cancel", "stale", "replacement", "receipt", "review", "operation", "digest" }
                        .Concat(action == Sr5RecoveryAction.Roll
                            ? new[] { "invalid-roll", "unresolved", "lost", "ambiguous" } : []);
                    foreach (string failure in failures)
                    {
                        await Open(pending);
                        bool current = true;
                        using var cancellation = new CancellationTokenSource();
                        var replacement = Pending(action, reviewedActivity: reviewed);
                        probe.Session = failure switch
                        {
                            "live" => matched with { Live = condition with { Stun = condition.Stun + 1 } },
                            "canonical" => matched with { Canonical = condition with { Stun = condition.Stun + 1 } },
                            "revision" => matched with { CanonicalRevision = entry.Runner.SavedRevision + 1 },
                            "blocked" => matched with { Blocker = "Readback unavailable" },
                            _ => matched
                        };
                        probe.DuringSessionRead = () =>
                        {
                            if (failure == "throw") throw new IOException("Readback unavailable");
                            if (failure == "cancel") cancellation.Cancel();
                            if (failure == "stale") current = false;
                            if (failure == "replacement") { journal.ClearResolved(pending); journal.Create(replacement); }
                        };
                        if (failure == "receipt") probe.RecoveryResult = SessionApiResult<SessionNaturalRecoveryReceipt>.Implemented(
                            receipt with { Intent = receipt.Intent with { Command = replacement.Command } });
                        if (failure is "review" or "operation" or "digest" or "invalid-roll" or "unresolved")
                        {
                            var rejected = failure switch
                            {
                                "review" => receipt with { Intent = receipt.Intent with { Review = replacement.SessionReview! } },
                                "operation" => receipt with { Operation = receipt.Operation with { Command = replacement.Command } },
                                "digest" => receipt with { Operation = receipt.Operation with { CommandDigest = new string('b', 64) } },
                                "invalid-roll" => receipt with { Operation = receipt.Operation with
                                    { Activity = rolled with { Roll = roll with { Hits = roll.Hits + 1 } } } },
                                _ => receipt with { Operation = receipt.Operation with
                                    { Activity = startedActivity with { Phase = Sr5RecoveryPhase.RollUnresolved } } }
                            };
                            if (failure == "unresolved")
                                Require(CharacterSr5NaturalRecoveryTransaction.ValidActivity(rejected.Operation.Activity),
                                    "The unresolved control must be coherent so its phase alone blocks acknowledgement.");
                            probe.RecoveryResult = SessionApiResult<SessionNaturalRecoveryReceipt>.Implemented(rejected);
                        }
                        if (failure == "lost") probe.RecoveryResult = null;
                        if (failure == "ambiguous") probe.RecoveryResult = SessionApiResult<SessionNaturalRecoveryReceipt>.Failed(
                            SessionPlayFailures.Unavailable("session_recovery_result_unknown"));
                        bool rejectedBeforeReadback = failure is "receipt" or "review" or "operation" or "digest"
                            or "invalid-roll" or "unresolved" or "lost" or "ambiguous";
                        sessions = probe.SessionReads; plans = reader.Reads;
                        acknowledgements = 0;
                        var result = await runtime.Coordinator.RecoverNaturalRecoveryAsync(Issued(), () => current, cancellation.Token,
                            readbackAccepted: _ => acknowledgements++);
                        Require(result is { Pending: true, PreparedScreen: null } && acknowledgements == 0 && probe.Submits == submits
                            && probe.SessionReads == sessions + (rejectedBeforeReadback ? 0 : 1) && reader.Reads == plans
                            && (failure == "replacement" ? replacement : pending).SameOriginal(journal.Read(entry.Owner, runtime.Id)),
                            "Stale, failed or mismatched readback must retain the exact journal without acknowledgement, preparation or submit.");
                        if (failure is "review" or "operation" or "digest")
                        {
                            recoveries = probe.Recoveries; history = probe.Reads;
                            int absenceChecks = probe.AbsenceChecks, reservationResolutions = probe.ReservationResolutions;
                            await Tap("sr5-healing-recover");
                            RequireRetained(pending);
                            Require(pending.SameOriginal(Issued().Pending) && probe.Submits == submits
                                && probe.Recoveries == recoveries + 1 && probe.Reads == history
                                && probe.SessionReads == sessions && reader.Reads == plans
                                && probe.AbsenceChecks == absenceChecks && probe.ReservationResolutions == reservationResolutions
                                && Buttons().Any(b => b.AutomationId == "sr5-healing-recover"),
                                $"A mismatched {failure} for pending {action} must keep the original check without submitting, dismissing or advancing.");
                        }
                        probe.DuringSessionRead = null; probe.Session = matched;
                        probe.RecoveryResult = SessionApiResult<SessionNaturalRecoveryReceipt>.Implemented(receipt);
                    }

                    // Exercise the page itself with a failing observer. In particular,
                    // Reserve should immediately offer Start without another user reload.
                    await Open(pending);
                    sessions = probe.SessionReads; plans = reader.Reads; recoveries = probe.Recoveries;
                    int notifications = 0;
                    void DisplayError(object? sender, EventArgs args)
                    {
                        notifications++;
                        throw new InvalidOperationException("A different view could not refresh.");
                    }
                    runtime.Coordinator.Changed += DisplayError;
                    try { await Tap("sr5-healing-recover"); }
                    finally { runtime.Coordinator.Changed -= DisplayError; }
                    string next = action switch
                    {
                        Sr5RecoveryAction.Reserve => "sr5-healing-start",
                        Sr5RecoveryAction.Start => "sr5-healing-roll",
                        _ => "sr5-healing-complete"
                    };
                    Require(notifications == 1 && Issued().State.Activities.Single() == completed
                        && Buttons().Any(x => x.AutomationId == next)
                        && !Buttons().Any(x => x.AutomationId is "sr5-healing-recover" or "sr5-healing-confirm")
                        && journal.Read(entry.Owner, runtime.Id) is null && probe.SessionReads == sessions + 1
                        && reader.Reads == plans + 1 && probe.Submits == submits && probe.Recoveries == recoveries + 1,
                        $"An unrelated view error must leave the {action} receipt and its next step available.");

                    foreach (string failure in new[] { "revision", "throw", "interrupted", "null" })
                    {
                        await Open(pending);
                        var validPlan = reader.Screen ?? throw new Exception("Readback fixture needs a valid fallback plan.");
                        if (failure == "throw") reader.ThrowOnRead = true;
                        else if (failure == "interrupted") reader.DuringRead = () => throw new OperationCanceledException();
                        else if (failure == "null") reader.Screen = null;
                        else reader.Screen = validPlan with { WorkspaceRevision = entry.Runner.SavedRevision + 1 };
                        sessions = probe.SessionReads; plans = reader.Reads; history = probe.Reads;
                        recoveries = probe.Recoveries;
                        int localRecoveries = reader.Recoveries;
                        string savedCopy = action switch
                        {
                            Sr5RecoveryAction.Reserve => "Time reserved.",
                            Sr5RecoveryAction.Start => "Recovery started.",
                            _ => $"Saved roll: {roll.Hits} hits."
                        };
                        await Tap("sr5-healing-recover");
                        var saved = IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-healing-saved-outcome");
                        Require(journal.Read(entry.Owner, runtime.Id) is null && screenField.GetValue(page) is null
                            && reviewField.GetValue(page) is null
                            && probe.SessionReads == sessions + 1 && reader.Reads == plans + 1
                            && probe.Reads == history && probe.Submits == submits
                            && probe.Recoveries == recoveries + 1 && reader.Recoveries == localRecoveries
                            && saved.IsVisible && saved.Text?.Contains(savedCopy, StringComparison.Ordinal) == true
                            && Copy().Contains("Recovery options could not be loaded.", StringComparison.Ordinal)
                            && !Copy().Contains("unconfirmed", StringComparison.Ordinal),
                            $"Accepted {action} with {failure} planning must retain its saved receipt after one failed plan read without a hidden retry or replay.");
                        string reason = failure switch
                        {
                            "throw" => "sr5-healing-options-read-failed",
                            "interrupted" => "sr5-healing-options-interrupted",
                            "null" => "sr5-healing-options-unavailable",
                            _ => "sr5-healing-options-stale"
                        };
                        Require(IssuedElements(page).OfType<Label>().Any(x => x.AutomationId == reason && x.IsVisible),
                            "A failed plan must distinguish unavailable, stale and failed reads without exposing technical details.");
                        Require(Buttons().Any(x => x.AutomationId == "sr5-healing-reload" && x.Text == "Reload saved recovery")
                            && Buttons().Any(x => x.AutomationId == "sr5-healing-back")
                            && Buttons().All(x => x.AutomationId is "sr5-healing-reload" or "sr5-healing-back"),
                            "Unavailable recovery options must offer only Reload saved recovery and Back.");
                        reader.ThrowOnRead = false; reader.DuringRead = null; reader.Screen = validPlan;
                        sessions = probe.SessionReads; plans = reader.Reads;
                        await Tap("sr5-healing-reload");
                        var resumed = Issued();
                        Require(probe.SessionReads == sessions + 1 && reader.Reads == plans + 1
                            && probe.Reads == history && probe.Submits == submits
                            && probe.Recoveries == recoveries + 1 && reader.Recoveries == localRecoveries
                            && journal.Read(entry.Owner, runtime.Id) is null
                            && resumed.Entry.Owner == entry.Owner && resumed.Entry.Runner == entry.Runner
                            && resumed.State.Activities.Single() == completed,
                            $"Explicit Reload after {action} with {failure} planning must read current session and plan for the same owner/runner without resubmitting or replacing the saved roll.");
                        Require(action switch
                        {
                            Sr5RecoveryAction.Reserve => Buttons().Any(x => x.AutomationId == "sr5-healing-start")
                                && !Buttons().Any(x => x.AutomationId is "sr5-healing-roll" or "sr5-healing-complete"),
                            Sr5RecoveryAction.Start => Buttons().Any(x => x.AutomationId == "sr5-healing-roll")
                                && !Buttons().Any(x => x.AutomationId is "sr5-healing-start" or "sr5-healing-complete"),
                            _ => Buttons().Any(x => x.AutomationId == "sr5-healing-complete") == (completed.Completion?.CanComplete == true)
                                && !Buttons().Any(x => x.AutomationId is "sr5-healing-start" or "sr5-healing-roll")
                        }, "Reload must resume the saved activity with Start, Roll or the applicable completion, without offering a second roll.");
                    }

                    await Open(pending);
                    sessions = probe.SessionReads; plans = reader.Reads;
                    await TapWithBlockedPlanningAsync("sr5-healing-recover", action,
                        () => IssuedPageLifecycle(page, "OnDisappearing"));
                    Require(screenField.GetValue(page) is null && probe.SessionReads == sessions + 1
                        && reader.Reads == plans + 1 && probe.Submits == submits,
                        "Navigating away during preparation must discard the late screen without another read or submit.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    Require(probe.SessionReads == sessions + 2 && reader.Reads == plans + 2 && probe.Submits == submits
                        && Issued().State.Activities.Single() == completed,
                        "Reopening after interrupted planning must read current live state and plan afresh without replay.");
                }

                // Keep the existing Stun request; Core must issue both the glitch and its blocked completion.
                foreach (int hits in new[] { 1, 2 })
                {
                    var dice = Enumerable.Repeat(1, quote.DicePool - hits).Concat(Enumerable.Repeat(5, hits)).ToArray();
                    if (!CharacterSr5DowntimeHealingRules.TryCreateRollReceipt(started, started.StartDigest, Guid.NewGuid(),
                        started.EligibleCompletionUtc, dice, out var glitchRoll)
                        || !CharacterSr5DowntimeHealingRules.TryCreateCompletionQuote(quote, started, glitchRoll, out var glitchCompletion))
                        throw new Exception("Readback fixture needs a Core-generated glitch and completion quote.");
                    var glitchActivity = startedActivity with { Phase = Sr5RecoveryPhase.Rolled, Roll = glitchRoll, Completion = glitchCompletion };
                    Require(glitchRoll.Glitch && glitchRoll.Hits == hits && glitchCompletion is { CanComplete: false }
                        && CharacterSr5NaturalRecoveryTransaction.ValidActivity(glitchActivity),
                        "Positive-hit glitch readbacks must pass production activity validation and prohibit completion.");
                    var pending = Pending(Sr5RecoveryAction.Roll, reviewedActivity: startedActivity,
                        operationId: glitchRoll.RollId, gameTimeUtc: glitchRoll.CompletedAtUtc);
                    var sessionReview = pending.SessionReview ?? throw new Exception("Glitch readback needs a live review.");
                    var receipt = new SessionNaturalRecoveryReceipt(new(sessionReview, pending.Command, starts),
                        new(pending.Command, pending.CommandDigest, glitchActivity, entry.Runner.SavedRevision, hash, hash, hash),
                        null!, condition, hash);
                    probe.RecoveryResult = SessionApiResult<SessionNaturalRecoveryReceipt>.Implemented(receipt);
                    probe.ReviewResult = SessionApiResult<SessionNaturalRecoveryReview>.Implemented(sessionReview);
                    reader.Screen = before with { LedgerDigest = hash, Activities = [glitchActivity] };
                    await Open(pending);
                    string savedCopy = $"Saved roll: {hits} {(hits == 1 ? "hit" : "hits")}.";
                    void RequireSavedGlitch()
                    {
                        var saved = IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-healing-saved-outcome");
                        Require(saved.IsVisible && saved.Text?.Contains(savedCopy, StringComparison.Ordinal) == true
                            && saved.Text.Contains("Review the saved glitch with your GM.", StringComparison.Ordinal)
                            && !Buttons().Any(x => x.AutomationId is "sr5-healing-roll" or "sr5-healing-complete" or "sr5-healing-confirm"),
                            "A verified positive-hit glitch must retain its actual hits and GM guidance without another roll or completion.");
                    }
                    int sessions = probe.SessionReads, plans = reader.Reads, history = probe.Reads;
                    int submits = probe.Submits, recoveries = probe.Recoveries, localRecoveries = reader.Recoveries;
                    reader.ThrowOnRead = true;
                    await TapWithBlockedPlanningAsync("sr5-healing-recover", Sr5RecoveryAction.Roll, RequireSavedGlitch, glitchRoll);
                    RequireSavedGlitch();
                    Require(journal.Read(entry.Owner, runtime.Id) is null && screenField.GetValue(page) is null
                        && reviewField.GetValue(page) is null && Copy().Contains("Recovery options could not be loaded.", StringComparison.Ordinal)
                        && probe.SessionReads == sessions + 1 && reader.Reads == plans + 1 && probe.Reads == history
                        && probe.Submits == submits && probe.Recoveries == recoveries + 1 && reader.Recoveries == localRecoveries
                        && Buttons().Any(x => x.AutomationId == "sr5-healing-reload")
                        && Buttons().All(x => x.AutomationId is "sr5-healing-reload" or "sr5-healing-back"),
                        "Failed planning must preserve the verified glitch after one original-result lookup without resubmitting or retrying.");
                    reader.ThrowOnRead = false;
                    await Tap("sr5-healing-reload");
                    Require(probe.SessionReads == sessions + 2 && reader.Reads == plans + 2 && probe.Reads == history
                        && probe.Submits == submits && probe.Recoveries == recoveries + 1 && reader.Recoveries == localRecoveries
                        && journal.Read(entry.Owner, runtime.Id) is null && Issued().State.Activities.Single() == glitchActivity
                        && Copy().Contains(savedCopy, StringComparison.Ordinal)
                        && Copy().Contains("Review the saved glitch with your GM.", StringComparison.Ordinal)
                        && !Buttons().Any(x => x.AutomationId is "sr5-healing-start" or "sr5-healing-roll"
                            or "sr5-healing-complete" or "sr5-healing-confirm"),
                        "Reload must retain the exact saved glitch and hits with GM guidance without a new roll, completion or submission.");
                }
            }
            finally
            {
                reader.Screen = before; reader.DuringRead = null; reader.ThrowOnRead = false;
                probe.Session = matched; probe.DuringSessionRead = null; probe.RecoveryResult = null; probe.ReviewResult = null;
            }

            // The same lookup must be available before and after the cancellation
            // advances the runner, even when every optional read is unavailable.
            foreach (var subject in new[] { reserved, startedActivity, rolled })
            {
                var at = subject.Roll?.CompletedAtUtc ?? starts;
                Require(CharacterSr5DowntimeHealingRules.TryCreateCancellationQuote(subject.Quote,
                    subject.Started is null ? subject.Reservation : null, subject.Started, at, out var cancellation),
                    "The cancellation fixture needs an exact Core review.");
                await CheckRetainedAdmissionAsync(Pending(Sr5RecoveryAction.Cancel,
                    reviewedActivity: subject, gameTimeUtc: at, cancellation: cancellation), "Check cancellation");
            }

            long previous = entry.Runner.SavedRevision - 1;
            if (!CharacterSr5DowntimeHealingRules.TryCreateQuote(new(runtime.Id, previous, 1,
                    template.Request.ActivityId, true, "sr5", template.Request.Track, condition.Stun, condition.Body, 3, [], starts,
                    hash, hash, hash, hash), out var priorQuote)
                || !CharacterSr5DowntimeHealingRules.TryCreatePlan(priorQuote, Guid.NewGuid(), starts, out var priorPlan)
                || !CharacterSr5DowntimeHealingRules.TryReserve(priorQuote, priorPlan, priorQuote.QuoteDigest,
                    priorPlan.PlanDigest, previous, 1, starts, true, out var priorReservation)
                || !CharacterSr5DowntimeHealingRules.TryCreateCancellationQuote(priorQuote, priorReservation, null,
                    starts, out var priorCancellation))
                throw new Exception("The previous revision needs a reviewed reservation cancellation.");
            await CheckRetainedAdmissionAsync(Pending(Sr5RecoveryAction.Cancel, revision: previous,
                reviewedActivity: new(priorQuote, priorReservation, Sr5RecoveryPhase.Reserved, hash),
                gameTimeUtc: starts, cancellation: priorCancellation), "Check cancellation");
        }
        async Task CheckRetainedAdmissionAsync(Sr5NaturalRecoveryPending pending, string checkLabel)
        {
            var screenField = typeof(Sr5NaturalRecoveryPage).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!;
            NativeRecoveryScreen Issued() => screenField.GetValue(page) as NativeRecoveryScreen
                ?? throw new Exception("Retained recovery needs a coordinator-issued screen.");
            var priorHistoryRead = probe.AfterRead;
            var priorSessionRead = probe.DuringSessionRead;
            var priorPlanRead = reader.DuringRead;
            var priorSaved = probe.Saved;
            try
            {
                // These callbacks would hold the activation gate or fail if any
                // optional read were started, even in an unawaited background task.
                foreach (bool fail in new[] { false, true })
                {
                    using var release = new ManualResetEventSlim();
                    void Unavailable()
                    {
                        if (fail) throw new IOException("Optional recovery display unavailable");
                        if (!release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Optional read was not released.");
                    }
                    probe.AfterRead = Unavailable; probe.DuringSessionRead = Unavailable; reader.DuringRead = Unavailable;
                    probe.Saved = activity;
                    int history = probe.Reads, sessions = probe.SessionReads, plans = reader.Reads;
                    int submits = probe.Submits, recoveries = probe.Recoveries;
                    Task? loading = null;
                    try
                    {
                        loading = Open(pending);
                        await loading.WaitAsync(TimeSpan.FromSeconds(15));
                        Require(Issued() is { Session: null, TransferPending: null } && Issued().State.Activities.Count == 0
                            && Buttons().Any(x => x.AutomationId == "sr5-healing-recover" && x.Text == checkLabel)
                            && Buttons().All(x => x.AutomationId is "sr5-healing-recover" or "sr5-healing-reload" or "sr5-healing-back")
                            && !IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-saved-outcome")
                            && !Copy().Contains("Recovery started.", StringComparison.Ordinal),
                            "A retained recovery must offer only its exact check, reload and Back without displaying success or current wounds.");
                        Require(!IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-ammunition-status")
                            && !Copy().Contains("Recorded Play ammunition is unavailable.", StringComparison.Ordinal),
                            "A retained check with no session read must not claim that Play records are unavailable.");
                        RequireRetained(pending);
                        Require(await runtime.Coordinator.PreviewNaturalRecoveryAsync(Issued(), pending.Command.Request,
                            () => true, CancellationToken.None) is null
                            && await runtime.Coordinator.RecoverNaturalRecoveryAsync(Issued() with { },
                                () => true, CancellationToken.None) is null,
                            "The retained screen must neither authorize a new action nor allow a page-created copy to recover.");

                        if (pending.Command.Request.Action == Sr5RecoveryAction.Cancel)
                            Require(await runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(entry, () => true,
                                CancellationToken.None, pending.Command with { ReviewDigest = "" }) is null,
                                "A different cancellation must not borrow this original lookup.");

                        var check = Buttons().Single(x => x.AutomationId == "sr5-healing-recover");
                        loading = JoinIssuedPageAsync(ui.BeginAsyncVoid(() =>
                        {
                            ((IButtonController)check).SendClicked();
                            ((IButtonController)check).SendClicked();
                        }));
                        await loading.WaitAsync(TimeSpan.FromSeconds(15));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(probe.Recoveries == recoveries + 1 && probe.Submits == submits,
                            "Repeated recovery checks must look up the original once and never submit it again.");
                        typeof(Sr5NaturalRecoveryPage).GetField("_notice", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .SetValue(page, "Recovery started.");
                        loading = Tap("sr5-healing-reload");
                        await loading.WaitAsync(TimeSpan.FromSeconds(15));
                        Require(!Copy().Contains("Recovery started.", StringComparison.Ordinal),
                            "Reloading a retained action must discard a previous page success notice.");
                        loading = Open(pending);
                        await loading.WaitAsync(TimeSpan.FromSeconds(15));
                        RequireRetained(pending);
                        Require(probe.Reads == history && probe.SessionReads == sessions && reader.Reads == plans
                            && probe.Recoveries == recoveries + 1 && probe.Submits == submits && owners.ActiveLeases == 0,
                            "Opening, checking, reloading and reopening a retained action must finish without optional reads or an orphaned lease.");
                    }
                    finally
                    {
                        release.Set();
                        try { if (loading is not null) await loading; }
                        finally { probe.AfterRead = priorHistoryRead; probe.DuringSessionRead = priorSessionRead; reader.DuringRead = priorPlanRead; }
                    }
                }

                if (pending.Command.Request.Action == Sr5RecoveryAction.Cancel) return;
                int reads = probe.Reads, liveReads = probe.SessionReads, planning = reader.Reads, lookups = probe.Recoveries;
                foreach (var stale in new[]
                {
                    entry with { Owner = new OwnerContextStamp(ContactsOwnerB, Guid.NewGuid().ToString("N"), 1) },
                    entry with { Owner = new OwnerContextStamp(entry.Owner.Owner, Guid.NewGuid().ToString("N"), 1) },
                    entry with { Runner = entry.Runner with { WorkspaceId = new(Guid.NewGuid().ToString("D")) } },
                    entry with { Runner = entry.Runner with { SavedRevision = entry.Runner.SavedRevision + 1 } },
                    entry with { Runner = entry.Runner with { ActivationGeneration = entry.Runner.ActivationGeneration + 1 } }
                })
                    Require(await runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(stale, () => true, CancellationToken.None) is null,
                        "Retained Start admission must reject another owner, owner session, runner, revision or activation.");

                var activation = (SemaphoreSlim)coordinatorType.GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
                await activation.WaitAsync();
                bool current = true;
                Task<NativeRecoveryScreen?>? queued = null;
                try
                {
                    queued = runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(entry, () => current, CancellationToken.None);
                    Require(!queued.IsCompleted, "Retained Start admission must wait for the real activation gate.");
                    current = false;
                }
                finally { activation.Release(); }
                Require(queued is not null && await queued is null, "A page invalidated while queued must not receive a retained Start screen.");

                var noActivityReview = pending.OriginalReview! with { Activity = null };
                var noActivitySession = pending.SessionReview! with { Recovery = noActivityReview, Digest = "" };
                noActivitySession = noActivitySession with { Digest = SessionPlayEncoding.Digest(noActivitySession) };
                foreach (var rejected in new[]
                {
                    Pending(Sr5RecoveryAction.Start, revision: earlierRevision),
                    Pending(Sr5RecoveryAction.Start, revision: entry.Runner.SavedRevision + 1),
                    Pending(Sr5RecoveryAction.Start, session: false),
                    Pending(Sr5RecoveryAction.Reserve),
                    Pending(Sr5RecoveryAction.Complete), // No reviewed roll or completion quote.
                    Pending(Sr5RecoveryAction.Cancel), // No reviewed cancellation quote.
                    pending with { OriginalReview = noActivityReview, SessionReview = noActivitySession }
                })
                {
                    journal.ClearResolved(journal.Read(entry.Owner, runtime.Id)!); journal.Create(rejected);
                    Require(await runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(entry, () => true, CancellationToken.None) is null
                        && rejected.SameOriginal(journal.Read(entry.Owner, runtime.Id)),
                        "Unrelated revisions and incomplete or ineligible requests must retain their existing route.");
                }
                Require(probe.Reads == reads && probe.SessionReads == liveReads && reader.Reads == planning && probe.Recoveries == lookups,
                    "Rejected early admission must not read optional projections or look up an operation.");

                journal.ClearResolved(journal.Read(entry.Owner, runtime.Id)!); journal.Create(pending);
                string path = Directory.GetFiles(Path.Combine(runtime.StateDirectory, "pending-healing-feedback"), "*.json").Single();
                string original = File.ReadAllText(path);
                try
                {
                    File.WriteAllText(path, original.Replace(pending.CommandDigest, new string('0', 64), StringComparison.Ordinal));
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    Require(screenField.GetValue(page) is null && Buttons().All(x => x.AutomationId is "sr5-healing-reload" or "sr5-healing-back")
                        && probe.Reads == reads && probe.SessionReads == liveReads && reader.Reads == planning,
                        "An invalid original journal must fail closed before history or any recovery choice is loaded.");
                }
                finally { File.WriteAllText(path, original); }

                var transfer = JsonSerializer.Deserialize<SessionConditionTransferReview>(JsonSerializer.Serialize(new
                {
                    OwnerId = entry.Owner.Owner.NormalizedValue, CharacterId = runtime.Id.Value,
                    OperationId = Guid.NewGuid().ToString("D"), Digest = "",
                    Condition = new { Current = condition },
                    Ammunition = new
                    {
                        Before = new SessionPlayAmmunition("empty", [], []),
                        After = new SessionPlayAmmunition("empty", [], []), Operations = Array.Empty<object>()
                    }
                }))!;
                transfer = transfer with { Digest = SessionPlayEncoding.Digest(transfer) };
                var transferPending = new Sr5ConditionTransferPending(transfer, entry.Owner.Owner.IsLocalSingleUser);
                journal.ClearResolved(pending); journal.CreateTransfer(transferPending);
                var previousView = probe.Session;
                try
                {
                    Require(await runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(entry, () => true, CancellationToken.None) is null,
                        "Manual reload must retain its current-condition path for a Play transfer.");
                    int history = probe.Reads, sessions = probe.SessionReads, plans = reader.Reads;
                    int transferChecks = probe.TransferLookups, submissions = probe.Submits;
                    var otherTransfer = transfer with { OperationId = Guid.NewGuid().ToString("D"), Digest = "" };
                    otherTransfer = otherTransfer with { Digest = SessionPlayEncoding.Digest(otherTransfer) };
                    Require(await runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(entry, () => true,
                            CancellationToken.None, checkedTransfer: new Sr5ConditionTransferPending(otherTransfer,
                                entry.Owner.Owner.IsLocalSingleUser)) is null,
                        "An explicit result for another original must not acquire the retained transfer screen.");
                    foreach (bool fail in new[] { false, true })
                    {
                        using var release = new ManualResetEventSlim();
                        void Unavailable()
                        {
                            if (fail) throw new IOException("Optional transfer display unavailable.");
                            if (!release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Optional transfer read was not released.");
                        }
                        probe.AfterRead = Unavailable; probe.DuringSessionRead = Unavailable; reader.DuringRead = Unavailable;
                        var reopened = new Sr5NaturalRecoveryPage(runtime.Coordinator);
                        var reopenedNavigation = new NavigationPage(reopened);
                        Task? loading = null;
                        try
                        {
                            loading = JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing")));
                            await loading.WaitAsync(TimeSpan.FromSeconds(15));
                            var shown = screenField.GetValue(reopened) as NativeRecoveryScreen;
                            var controls = IssuedElements(reopened).OfType<Button>().Where(x => x.IsEnabled).ToArray();
                            string copy = string.Join("\n", IssuedElements(reopened).OfType<Label>().Select(x => x.Text));
                            Require(shown is { Session: null, Pending: null, TransferPending: not null }
                                && transferPending.SameOriginal(shown.TransferPending)
                                && shown.State.Activities.Count == 0 && shown.State.Tracks.Count == 0
                                && controls.Count(x => x.AutomationId == "sr5-healing-condition-recover") == 1
                                && controls.All(x => x.AutomationId is "sr5-healing-condition-recover" or "sr5-healing-reload" or "sr5-healing-back")
                                && copy.Contains("Your Play save is unconfirmed.", StringComparison.Ordinal)
                                && copy.Contains("Reviewed condition in the unconfirmed save", StringComparison.Ordinal)
                                && Sr5AmmunitionSettlementSummary5712.Lines(transfer.Ammunition!).All(line => copy.Contains(line, StringComparison.Ordinal))
                                && !copy.Contains("Current live wounds", StringComparison.Ordinal)
                                && !IssuedElements(reopened).Any(x => x.AutomationId == "sr5-healing-saved-outcome"),
                                "A fresh transfer page must retain reviewed wounds and ammunition with only the original lookup, reload and Back.");
                            Require(await runtime.Coordinator.PreviewNaturalRecoveryAsync(shown!, pending.Command.Request,
                                    () => true, CancellationToken.None) is null
                                && await runtime.Coordinator.RecoverRecoveryConditionTransferAsync(shown! with { },
                                    () => true, CancellationToken.None) is null,
                                "A retained transfer grants no recovery authority and a copied screen cannot check its original.");
                            Require(probe.Reads == history && probe.SessionReads == sessions && reader.Reads == plans
                                && probe.TransferLookups == transferChecks && probe.Submits == submissions && owners.ActiveLeases == 0,
                                "Fresh transfer review must finish without optional reads, automatic lookups, writes or an orphaned lease.");
                        }
                        finally
                        {
                            release.Set();
                            try { if (loading is not null) await loading; }
                            finally
                            {
                                IssuedPageLifecycle(reopened, "OnDisappearing");
                                probe.AfterRead = priorHistoryRead; probe.DuringSessionRead = priorSessionRead; reader.DuringRead = priorPlanRead;
                                GC.KeepAlive(reopenedNavigation);
                            }
                        }
                    }
                    foreach (var stale in new[]
                    {
                        entry with { Owner = new OwnerContextStamp(ContactsOwnerB, Guid.NewGuid().ToString("N"), 1) },
                        entry with { Owner = new OwnerContextStamp(entry.Owner.Owner, Guid.NewGuid().ToString("N"), 1) },
                        entry with { Runner = entry.Runner with { WorkspaceId = new(Guid.NewGuid().ToString("D")) } },
                        entry with { Runner = entry.Runner with { SavedRevision = entry.Runner.SavedRevision + 1 } },
                        entry with { Runner = entry.Runner with { ActivationGeneration = entry.Runner.ActivationGeneration + 1 } }
                    })
                        foreach (bool opening in new[] { true, false })
                            Require(await runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(stale, () => true,
                                    CancellationToken.None, openingPage: opening,
                                    checkedTransfer: opening ? null : transferPending) is null,
                                "Opening and checked transfers must reject another owner, session, runner, revision or activation.");

                    // A conflicting durable recovery cannot borrow the transfer-only route.
                    try
                    {
                        File.WriteAllText(path, original);
                        foreach (bool opening in new[] { true, false })
                            Require(await runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(entry, () => true,
                                    CancellationToken.None, openingPage: opening,
                                    checkedTransfer: opening ? null : transferPending) is null,
                                "A transfer and a recovery original together must not admit a transfer-only screen.");
                    }
                    finally { File.Delete(path); }

                    var gateDispatches = (probe.Recoveries, probe.UnexpectedCalls, reader.Recoveries, reader.UnexpectedCalls);
                    await CheckRetainedTransferGateWaitAsync(runtime, entry, transferPending, () =>
                        Require(probe.Reads == history && probe.SessionReads == sessions && reader.Reads == plans
                            && probe.TransferLookups == transferChecks && probe.Submits == submissions
                            && gateDispatches == (probe.Recoveries, probe.UnexpectedCalls, reader.Recoveries, reader.UnexpectedCalls)
                            && transferPending.SameOriginal(journal.ReadTransfer(entry.Owner, runtime.Id))
                            && owners.ActiveLeases == 0,
                            "Queued retained transfers must preserve the original without optional reads, lookups, writes or an orphaned lease."));
                    using (var cancelled = new CancellationTokenSource())
                    {
                        cancelled.Cancel();
                        try
                        {
                            Require(await runtime.Coordinator.LoadRetainedNaturalRecoveryCheckAsync(entry, () => true,
                                    cancelled.Token, openingPage: true) is null,
                                "A cancelled opening must not issue a transfer screen.");
                        }
                        catch (OperationCanceledException) { }
                    }

                    string transferPath = Directory.GetFiles(Path.Combine(runtime.StateDirectory, "pending-healing-feedback"), "*.condition").Single();
                    string transferBytes = File.ReadAllText(transferPath);
                    try
                    {
                        File.WriteAllText(transferPath, transferBytes.Replace(transfer.Digest, new string('0', 64), StringComparison.Ordinal));
                        IssuedPageLifecycle(page, "OnDisappearing");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                        Require(screenField.GetValue(page) is null
                            && Buttons().All(x => x.AutomationId is "sr5-healing-reload" or "sr5-healing-back")
                            && probe.Reads == history && probe.SessionReads == sessions && reader.Reads == plans,
                            "An invalid durable transfer must fail closed before optional reads or original controls.");
                    }
                    finally { File.WriteAllText(transferPath, transferBytes); }
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    Require(Buttons().Any(x => x.AutomationId == "sr5-healing-condition-recover")
                        && !Buttons().Any(x => x.AutomationId == "sr5-healing-recover")
                        && transferPending.SameOriginal(journal.ReadTransfer(entry.Owner, runtime.Id)),
                        "A pending transfer must keep the original Play-save lookup route without a Start choice.");

                    // A committed transfer can be visible through live condition before
                    // the presenter has received its reply. Never use that revision as
                    // the selected runner's projection or as proof of this transfer.
                    int previousReads = probe.SessionReads, previousPlans = reader.Reads;
                    int previousSubmits = probe.Submits, previousUnexpected = probe.UnexpectedCalls;
                    probe.Session = new(true, condition, condition, CanonicalRevision: entry.Runner.SavedRevision + 1);
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    Require(Issued() is { Session: null, Pending: null, TransferPending: not null } lookup
                        && transferPending.SameOriginal(lookup.TransferPending)
                        && lookup.State.WorkspaceRevision == entry.Runner.SavedRevision
                        && lookup.State.Activities.Count == 0 && lookup.State.Tracks.Count == 0
                        && Buttons().Count(x => x.AutomationId == "sr5-healing-condition-recover") == 1
                        && !Buttons().Any(x => x.AutomationId is "sr5-healing-condition-review"
                            or "sr5-healing-condition-confirm" or "sr5-healing-recover" or "sr5-healing-confirm")
                        && probe.SessionReads == previousReads && reader.Reads == previousPlans
                        && probe.Submits == previousSubmits && probe.UnexpectedCalls == previousUnexpected
                        && transferPending.SameOriginal(journal.ReadTransfer(entry.Owner, runtime.Id)),
                        "A newer live revision must retain only the original transfer check without merging or submitting.");
                    int beforeCheck = probe.TransferLookups;
                    await Tap("sr5-healing-condition-recover");
                    Require(probe.TransferLookups == beforeCheck + 1
                        && probe.LastTransferOperation == transferPending.Review.OperationId
                        && transferPending.SameOriginal(journal.ReadTransfer(entry.Owner, runtime.Id))
                        && probe.Submits == previousSubmits && probe.UnexpectedCalls == previousUnexpected
                        && reader.Reads == previousPlans && Issued().Session is null
                        && Buttons().Count(x => x.AutomationId == "sr5-healing-condition-recover") == 1,
                        "An unavailable original check must retain the exact transfer without a second submission.");

                    // A same-selection busy transition denies a fresh screen. The
                    // terminal notice still has to retire on a later Changed event.
                    var clean = runtime.Presenter.State;
                    var stateProperty = runtime.Presenter.GetType().GetProperty(nameof(runtime.Presenter.State))!;
                    var contextField = typeof(Sr5NaturalRecoveryPage).GetField("_context", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var notify = coordinatorType.GetMethod("NotifyChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    const string unconfirmed = "Your Play save is unconfirmed.";
                    foreach (var stale in new[]
                    {
                        entry with { Owner = new OwnerContextStamp(entry.Owner.Owner, Guid.NewGuid().ToString("N"), 1) },
                        entry with { Runner = entry.Runner with { WorkspaceId = new(Guid.NewGuid().ToString("D")) } }
                    })
                    {
                        IssuedPageLifecycle(page, "OnDisappearing");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                        int checks = probe.TransferLookups, sessionReads = probe.SessionReads;
                        var pendingSelection = Issued().Entry;
                        try
                        {
                            probe.DuringTransferLookup = () => stateProperty.SetValue(runtime.Presenter, clean with { IsBusy = true });
                            await Tap("sr5-healing-condition-recover");
                            Require(runtime.Presenter.State.IsBusy && screenField.GetValue(page) is null
                                && Equals(contextField.GetValue(page), pendingSelection) && Copy().Contains(unconfirmed, StringComparison.Ordinal),
                                "Unadmitted reload must keep the selection binding for the pending Play notice.");
                        }
                        finally
                        {
                            probe.DuringTransferLookup = null;
                            stateProperty.SetValue(runtime.Presenter, clean);
                        }
                        // Model an old selection without invalidating the shared fixture.
                        contextField.SetValue(page, stale);
                        notify.Invoke(runtime.Coordinator, null);
                        await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
                        Require(!Copy().Contains(unconfirmed, StringComparison.Ordinal)
                            && Copy().Contains("The selected runner or account changed.", StringComparison.Ordinal)
                            && !Buttons().Any(x => x.AutomationId is "sr5-healing-condition-confirm" or "sr5-healing-condition-recover")
                            && probe.TransferLookups == checks + 1 && probe.LastTransferOperation == transferPending.Review.OperationId
                            && probe.SessionReads == sessionReads && reader.Reads == previousPlans && probe.Submits == previousSubmits
                            && probe.UnexpectedCalls == previousUnexpected && transferPending.SameOriginal(journal.ReadTransfer(entry.Owner, runtime.Id)),
                            "Queued owner or runner change must retire feedback without a second lookup, submission or journal change.");
                    }
                }
                finally
                {
                    probe.Session = previousView;
                    journal.ClearTransfer(transferPending);
                }
                try
                {
                    probe.Session = new(true, condition, condition, CanonicalRevision: entry.Runner.SavedRevision + 1);
                    Require(await runtime.Coordinator.LoadNaturalRecoveryAsync(entry, () => true, CancellationToken.None) is null,
                        "A different live revision without a pending transfer cannot issue a recovery screen.");
                    Console.WriteLine("PASS newer live condition keeps exact original transfer lookup only");
                }
                finally { probe.Session = previousView; }
            }
            finally
            {
                probe.Saved = priorSaved; probe.AfterRead = priorHistoryRead;
                probe.DuringSessionRead = priorSessionRead; reader.DuringRead = priorPlanRead;
            }
        }
        async Task CheckPreparedReservationDismissal(Sr5NaturalRecoveryPending pending)
        {
            var screenField = typeof(Sr5NaturalRecoveryPage).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!;
            NativeRecoveryScreen Issued() => (NativeRecoveryScreen)screenField.GetValue(page)!;
            var absence = new SessionNaturalRecoveryAbsence(pending.Command.Request.OperationId, pending.CommandDigest);
            var proof = SessionApiResult<SessionNaturalRecoveryAbsence>.Implemented(absence);
            var inspectionRequired = SessionApiResult<SessionNaturalRecoveryAbsence>.Failed(
                SessionPlayFailures.Conflict("recovery-original-needs-inspection"));
            int resolutions = probe.ReservationResolutions;
            try
            {
                probe.AbsenceResult = proof;
                await Tap("sr5-healing-dismiss-reservation");
                Require(journal.Read(entry.Owner, runtime.Id) is null && probe.ReservationResolutions == resolutions,
                    "An original with no journal intent must still dismiss using absence proof alone.");

                await Open(pending);
                probe.AbsenceResult = inspectionRequired;
                probe.ResolutionResult = proof;
                probe.RecoveryResult = SessionApiResult<SessionNaturalRecoveryReceipt>.Failed(inspectionRequired.Failure!);
                int checks = probe.AbsenceChecks;
                await Tap("sr5-healing-recover");
                Require(probe.AbsenceChecks == checks && probe.ReservationResolutions == resolutions,
                    "Ordinary checking must not inspect absence or resolve even an exact needs-inspection response.");
                RequireRetained(pending);
                bool leaseHeld = false;
                probe.DuringResolution = () => leaseHeld = owners.ActiveLeases == 1;
                await Tap("sr5-healing-dismiss-reservation");
                probe.DuringResolution = null;
                Require(probe.ReservationResolutions == ++resolutions && leaseHeld
                    && journal.Read(entry.Owner, runtime.Id) is null
                    && Copy().Contains("The unapplied reservation was dismissed.", StringComparison.Ordinal)
                    && !Copy().Contains("Time reserved.", StringComparison.Ordinal),
                    "Only explicit dismissal with exact Core proof under the owner lease may clear a prepared reservation.");

                await Open(pending);
                foreach (string code in new[] { "original-operation-needs-inspection", "recovery-canonical-original-needs-inspection",
                    "recovery-original-review-mismatch", "recovery-live-review-stale", "recovery-no-effect-proof-unavailable" })
                {
                    probe.AbsenceResult = SessionApiResult<SessionNaturalRecoveryAbsence>.Failed(SessionPlayFailures.Conflict(code));
                    await Tap("sr5-healing-dismiss-reservation");
                    Require(probe.ReservationResolutions == resolutions, "Other failures must never authorize reservation resolution.");
                    RequireRetained(pending);
                }
                probe.AbsenceResult = SessionApiResult<SessionNaturalRecoveryAbsence>.Failed(inspectionRequired.Failure! with
                { OperationId = Guid.NewGuid().ToString("D") });
                await Tap("sr5-healing-dismiss-reservation");
                Require(probe.ReservationResolutions == resolutions, "A failure naming a different original must not authorize resolution.");
                RequireRetained(pending);

                probe.AbsenceResult = inspectionRequired;
                foreach (var missingOrMismatched in new SessionApiResult<SessionNaturalRecoveryAbsence>?[]
                {
                    null, new(), inspectionRequired,
                    SessionApiResult<SessionNaturalRecoveryAbsence>.Implemented(absence with { OperationId = Guid.NewGuid() }),
                    SessionApiResult<SessionNaturalRecoveryAbsence>.Implemented(absence with { CommandDigest = new string('b', 64) })
                })
                {
                    probe.ResolutionResult = missingOrMismatched;
                    await Tap("sr5-healing-dismiss-reservation");
                    Require(probe.ReservationResolutions == ++resolutions, "Each explicit dismissal may attempt resolution only once.");
                    RequireRetained(pending);
                }

                probe.ResolutionResult = proof;
                foreach (Exception interruption in new Exception[] { new IOException("Resolution response lost."), new NotSupportedException() })
                {
                    string journalPath = Directory.GetFiles(Path.Combine(runtime.StateDirectory, "pending-healing-feedback"), "*.json").Single();
                    string before = File.ReadAllText(journalPath);
                    probe.DuringResolution = () => throw interruption;
                    await Tap("sr5-healing-dismiss-reservation");
                    probe.DuringResolution = null;
                    Require(probe.ReservationResolutions == ++resolutions && File.ReadAllText(journalPath) == before,
                        "A lost resolution response or unsupported bridge must preserve the original journal bytes.");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    await Tap("sr5-healing-reload");
                    await Tap("sr5-healing-recover");
                    Require(probe.ReservationResolutions == resolutions && File.ReadAllText(journalPath) == before,
                        "Reopening, reloading and checking after a lost response must never retry resolution.");
                    RequireRetained(pending);
                }

                // Preserve both a different command under the same ID and a different
                // retained review under the same command, before and after resolution.
                var changedReview = pending.SessionReview! with { Cursor = "different-retained-review", Digest = "" };
                changedReview = changedReview with { Digest = SessionPlayEncoding.Digest(changedReview) };
                foreach (var replacement in new[]
                {
                    Pending(Sr5RecoveryAction.Reserve, operationId: pending.Command.Request.OperationId, auxiliaryDigest: new string('b', 64)),
                    pending with { SessionReview = changedReview }
                })
                foreach (bool afterResolution in new[] { false, true })
                {
                    await Open(pending);
                    void ReplaceOriginal()
                    { journal.ClearResolved(pending); journal.Create(replacement); probe.Pending = replacement; }
                    if (afterResolution) probe.DuringResolution = ReplaceOriginal;
                    else probe.DuringAbsenceCheck = ReplaceOriginal;
                    await Tap("sr5-healing-dismiss-reservation");
                    probe.DuringResolution = null; probe.DuringAbsenceCheck = null;
                    if (afterResolution) resolutions++;
                    Require(probe.ReservationResolutions == resolutions,
                        "A changed original must stop resolution before dispatch or prevent dismissal after its response.");
                    RequireRetained(replacement);
                }

                var staleRevision = Pending(Sr5RecoveryAction.Reserve, revision: entry.Runner.SavedRevision + 1);
                await Open(staleRevision);
                checks = probe.AbsenceChecks;
                await Tap("sr5-healing-dismiss-reservation");
                Require(probe.AbsenceChecks == checks && probe.ReservationResolutions == resolutions,
                    "A pending command from a future revision must not inspect or resolve.");
                RequireRetained(staleRevision);

                var older = Pending(Sr5RecoveryAction.Reserve, revision: earlierRevision);
                var olderProof = SessionApiResult<SessionNaturalRecoveryAbsence>.Implemented(
                    new(older.Command.Request.OperationId, older.CommandDigest));
                await Open(older);
                probe.AbsenceResult = olderProof;
                await Tap("sr5-healing-dismiss-reservation");
                RequireRetained(older);
                Require(probe.ReservationResolutions == resolutions,
                    "Simple absence cannot clear an earlier revision after an unrelated save.");
                probe.AbsenceResult = inspectionRequired;
                probe.ResolutionResult = proof;
                await Tap("sr5-healing-dismiss-reservation");
                Require(probe.ReservationResolutions == ++resolutions, "Core must check the exact historical review.");
                RequireRetained(older);
                probe.ResolutionResult = olderProof;
                await Tap("sr5-healing-recover");
                Require(probe.ReservationResolutions == resolutions, "Checking cannot resubmit a historical dismissal.");
                RequireRetained(older);
                await Tap("sr5-healing-dismiss-reservation");
                Require(probe.ReservationResolutions == ++resolutions && journal.Read(entry.Owner, runtime.Id) is null,
                    "Exact retained no-effect proof must reconcile a lost dismissal response after a later save.");
                probe.ResolutionResult = proof;
                await Open(pending);
                foreach (bool afterResolution in new[] { false, true })
                {
                    using var cancellation = new CancellationTokenSource();
                    if (afterResolution) probe.DuringResolution = cancellation.Cancel;
                    else probe.DuringAbsenceCheck = cancellation.Cancel;
                    Require(!await runtime.Coordinator.DismissUncommittedRecoveryReservationAsync(Issued(), () => true, cancellation.Token),
                        "Cancellation during inspection or resolution must not dismiss the pending original.");
                    probe.DuringResolution = null; probe.DuringAbsenceCheck = null;
                    if (afterResolution) resolutions++;
                    Require(probe.ReservationResolutions == resolutions, "Cancelled inspection must not dispatch resolution.");
                    RequireRetained(pending);
                }
                bool current = true;
                probe.DuringAbsenceCheck = () => current = false;
                Require(!await runtime.Coordinator.DismissUncommittedRecoveryReservationAsync(Issued(), () => current, CancellationToken.None)
                    && probe.ReservationResolutions == resolutions, "A stale page must not dispatch resolution after inspection.");
                RequireRetained(pending);
            }
            finally
            {
                probe.AbsenceResult = null; probe.ResolutionResult = null; probe.RecoveryResult = null;
                probe.DuringResolution = null; probe.DuringAbsenceCheck = null;
            }
        }
        try
        {
            await CheckVerifiedReadbacksAsync();
            await CheckRetainedAdmissionAsync(Pending(Sr5RecoveryAction.Start), "Check rest start");
            int priorRecoveries = probe.Recoveries;
            var pending = Pending(Sr5RecoveryAction.Reserve);
            await Open(pending);
            Require(!Copy().Contains(checkedCopy, StringComparison.Ordinal)
                && Copy().Contains("You asked to reserve a healing interval.", StringComparison.Ordinal),
                "The initial pending display must not claim a user check has finished.");
            RequireReservationOrder(ammunitionExpected: false);
            Require(!Copy().Contains("Recorded Play ammunition is unavailable.", StringComparison.Ordinal),
                "A wound-only pending reservation must not acquire an unrelated ammunition reload warning.");
            probe.Session = probe.Session! with { AmmunitionCheckpointPending = true };
            await Tap("sr5-healing-reload");
            RequireReservationOrder(ammunitionExpected: true);
            Require(Copy().Contains("Recorded Play ammunition is unavailable. Reload the saved runner before reviewing expenditure.", StringComparison.Ordinal),
                "A pending ammunition checkpoint must remain explicit when both projections are missing.");
            probe.Session = probe.Session! with { AmmunitionCheckpointPending = false };
            await Tap("sr5-healing-reload");
            RequireReservationOrder(ammunitionExpected: false);
            int reads = probe.Reads, sessionReads = probe.SessionReads, planningReads = reader.Reads;
            string journalPath = Directory.GetFiles(Path.Combine(runtime.StateDirectory, "pending-healing-feedback"), "*.json").Single();
            string originalJournal = File.ReadAllText(journalPath);
            await Tap("sr5-healing-recover");
            Require(Copy().Contains(checkedCopy, StringComparison.Ordinal) && Copy().Contains(proofCopy, StringComparison.Ordinal)
                && !Copy().Contains("You asked to reserve a healing interval.", StringComparison.Ordinal)
                && !Copy().Contains("check again later", StringComparison.Ordinal)
                && probe.Recoveries == priorRecoveries + 1 && probe.AbsenceChecks == 0
                && probe.Reads == reads && probe.SessionReads == sessionReads + 1 && reader.Reads == planningReads + 1
                && File.ReadAllText(journalPath) == originalJournal,
                "A completed unresolved user check must show distinct feedback and the proof choice, reloading live state and planning once without reading unrelated history.");
            RequireRetained(pending);

            foreach (string language in new[] { "de", "es" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                await Tap("sr5-healing-reload");
                string localizedCheck = Sr5CareerFlowStrings.Text(checkedCopy), localizedProof = Sr5CareerFlowStrings.Text(proofCopy);
                Require(localizedCheck != checkedCopy && localizedProof != proofCopy
                    && !Copy().Contains(localizedCheck, StringComparison.Ordinal), "Reload must clear check feedback in each phone language.");
                await Tap("sr5-healing-recover");
                Require(Copy().Contains(localizedCheck, StringComparison.Ordinal) && Copy().Contains(localizedProof, StringComparison.Ordinal),
                    "Completed lookup feedback and the proof next step must both be localized.");
            }
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            int recoveries = probe.Recoveries;
            await Tap("sr5-healing-dismiss-reservation");
            Require(probe.AbsenceChecks == 1 && probe.Recoveries == recoveries && File.ReadAllText(journalPath) == originalJournal,
                "Only the explicit dismiss choice may request absence proof; missing proof must leave the journal unchanged.");
            RequireRetained(pending);

            await CheckPreparedReservationDismissal(pending);
            foreach (var action in new[] { Sr5RecoveryAction.Start, Sr5RecoveryAction.Roll, Sr5RecoveryAction.Complete, Sr5RecoveryAction.Cancel })
            {
                var other = Pending(action);
                const string completionChecked = "Check finished. The original recovery completion is still unconfirmed.";
                int priorPlans = reader.Reads, priorSessions = probe.SessionReads;
                if (action == Sr5RecoveryAction.Roll)
                    reader.Screen = reader.Screen! with { Activities = [CompletedRestForDisplay(activity, 2)] };
                await Open(other);
                if (action == Sr5RecoveryAction.Roll)
                {
                    Require(Copy().Contains("Last completed rest", StringComparison.Ordinal)
                        && Copy().Contains("Saved roll: 2 hits.", StringComparison.Ordinal)
                        && Buttons().Any(x => x.AutomationId == "sr5-healing-recover"),
                        "Checking a new roll must keep the original action separate from previous rest history.");
                    RequireRetained(other);
                    reader.Screen = reader.Screen! with { WorkspaceRevision = entry.Runner.SavedRevision + 1 };
                    await Open(other);
                    Require(!Copy().Contains("Last completed rest", StringComparison.Ordinal),
                        "A pending operation cannot disclose history from another revision.");
                    RequireRetained(other);
                    reader.Screen = reader.Screen! with { WorkspaceRevision = entry.Runner.SavedRevision, Activities = [] };
                    priorPlans++; priorSessions++;
                }
                Require(probe.SessionReads == priorSessions + (action == Sr5RecoveryAction.Start ? 0 : 1)
                    && reader.Reads == priorPlans + (action == Sr5RecoveryAction.Start ? 0 : 1),
                    "Start skips display reads. Incomplete Roll, Complete and Cancel reviews keep their normal live and planning reads.");
                if (action == Sr5RecoveryAction.Start)
                {
                    Require(Buttons().Any(x => x.AutomationId == "sr5-healing-recover" && x.Text == "Check rest start")
                        && !Buttons().Any(x => x.AutomationId is "sr5-healing-roll" or "sr5-healing-start" or "sr5-healing-confirm"),
                        "An interrupted Start must offer only its original-result check.");
                    RequireRetained(other);
                }
                Require(!Copy().Contains(completionChecked, StringComparison.Ordinal),
                    "A new pending action must not inherit a previous completion check.");
                var writesBeforeCheck = (probe.Submits, probe.AbsenceChecks, probe.ReservationResolutions, reader.Recoveries);
                int lookupsBeforeCheck = probe.Recoveries;
                string pendingBytes = File.ReadAllText(journalPath);
                await Tap("sr5-healing-recover");
                Require(writesBeforeCheck == (probe.Submits, probe.AbsenceChecks, probe.ReservationResolutions, reader.Recoveries)
                    && probe.Recoveries == lookupsBeforeCheck + 1 && File.ReadAllText(journalPath) == pendingBytes,
                    "An original-result check must leave the pending bytes and every write/dismiss/fallback counter unchanged.");
                if (action == Sr5RecoveryAction.Start)
                    Require(reader.Reads == priorPlans, "An unresolved Start reload must stay read-only.");
                Require(!Copy().Contains(checkedCopy, StringComparison.Ordinal) && !Copy().Contains(proofCopy, StringComparison.Ordinal)
                    && !Buttons().Any(x => x.AutomationId == "sr5-healing-dismiss-reservation"),
                    "Other pending actions must retain their own guidance without suggesting reservation dismissal.");
                RequireRetained(other);
                if (action == Sr5RecoveryAction.Complete)
                {
                    Require(Copy().Contains(completionChecked, StringComparison.Ordinal),
                        "An unresolved completion lookup needs explicit finished feedback on the same screen.");
                    foreach (var (language, expected) in new[]
                    {
                        ("en-US", completionChecked),
                        ("de", "Prüfung abgeschlossen. Der ursprüngliche Genesungsabschluss ist weiterhin unbestätigt."),
                        ("es", "Comprobación finalizada. La finalización de la recuperación original sigue sin confirmarse.")
                    })
                    {
                        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                        IssuedPageLifecycle(page, "Refresh");
                        Require(Copy().Contains(expected, StringComparison.Ordinal)
                            && Buttons().Single(button => button.AutomationId == "sr5-healing-back").Text == Sr5CareerFlowStrings.Text("Back")
                            && !IssuedElements(page).Any(element => element.AutomationId == "sr5-healing-play-return-hint")
                            && probe.Recoveries == lookupsBeforeCheck + 1 && File.ReadAllText(journalPath) == pendingBytes,
                            "Rendering must preserve localized check feedback without another lookup; non-Play entries must keep ordinary Back.");
                    }
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
                    await Tap("sr5-healing-reload");
                    Require(!Copy().Contains(completionChecked, StringComparison.Ordinal),
                        "A new reload must clear the previous explicit-check status.");
                    await Tap("sr5-healing-recover");
                    Require(Copy().Contains(completionChecked, StringComparison.Ordinal), "The same original may be checked again explicitly.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    Require(!Copy().Contains(completionChecked, StringComparison.Ordinal),
                        "A new appearance must clear finished feedback even without a preceding disappearance callback.");
                    await Tap("sr5-healing-recover");
                    await Open(other);
                    Require(!Copy().Contains(completionChecked, StringComparison.Ordinal),
                        "Leaving and reopening Recovery must not inherit a completed check.");
                    var completionReplacement = Pending(Sr5RecoveryAction.Complete);
                    probe.DuringRecover = () =>
                    {
                        journal.ClearResolved(other);
                        journal.Create(completionReplacement);
                        probe.Pending = completionReplacement;
                    };
                    try { await Tap("sr5-healing-recover"); }
                    finally { probe.DuringRecover = null; }
                    Require(!Copy().Contains(completionChecked, StringComparison.Ordinal),
                        "A late lookup must not label a replacement completion request as checked.");
                    RequireRetained(completionReplacement);
                    await Open(other);
                }
                var screen = (NativeRecoveryScreen)typeof(Sr5NaturalRecoveryPage)
                    .GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                int checks = probe.AbsenceChecks, resolutions = probe.ReservationResolutions;
                Require(!await runtime.Coordinator.DismissUncommittedRecoveryReservationAsync(screen, () => true, CancellationToken.None)
                    && probe.AbsenceChecks == checks && probe.ReservationResolutions == resolutions,
                    "The coordinator must reject non-Reserve dismissal without any bridge call.");
            }
            var canonical = Pending(Sr5RecoveryAction.Reserve, session: false);
            await Open(canonical);
            await Tap("sr5-healing-recover");
            Require(!Copy().Contains(checkedCopy, StringComparison.Ordinal) && !Buttons().Any(x => x.AutomationId == "sr5-healing-dismiss-reservation"),
                "A canonical reservation must not acquire Session absence guidance.");
            RequireRetained(canonical);

            await Open(pending);
            var screenField = typeof(Sr5NaturalRecoveryPage).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var issued = (NativeRecoveryScreen)screenField.GetValue(page)!;
            var transfer = JsonSerializer.Deserialize<SessionConditionTransferReview>("{}")!;
            screenField.SetValue(page, issued with { TransferPending = new(transfer, true) });
            IssuedPageLifecycle(page, "Refresh");
            Require(!Buttons().Any(x => x.AutomationId is "sr5-healing-recover" or "sr5-healing-dismiss-reservation")
                && Buttons().Any(x => x.AutomationId == "sr5-healing-condition-recover"),
                "A pending Play save must keep its own original-result route ahead of reservation dismissal.");
            screenField.SetValue(page, issued with { Pending = pending with { CommandDigest = "invalid" } });
            IssuedPageLifecycle(page, "Refresh");
            Require(!Buttons().Any(x => x.AutomationId == "sr5-healing-dismiss-reservation"), "An invalid pending reservation must not offer dismissal.");
            recoveries = probe.Recoveries;
            await Tap("sr5-healing-recover");
            Require(probe.Recoveries == recoveries && !Copy().Contains(checkedCopy, StringComparison.Ordinal),
                "A rejected, unissued screen must not claim a completed lookup.");
            RequireRetained(pending);

            // Replace the retained request during the lookup, before its reload.
            var replacement = Pending(Sr5RecoveryAction.Reserve);
            probe.DuringRecover = () =>
            {
                journal.ClearResolved(pending); journal.Create(replacement); probe.Pending = replacement;
            };
            try { await Tap("sr5-healing-recover"); }
            finally { probe.DuringRecover = null; }
            Require(!Copy().Contains(checkedCopy, StringComparison.Ordinal), "A late lookup must not label a different pending request as checked.");
            RequireRetained(replacement);
            await Open(pending);

            // Reopen the same page while the interrupted bridge lookup still holds its gate.
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var lookupExited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var release = new ManualResetEventSlim();
            int interruptedRecoveries = probe.Recoveries;
            var interruptedWrites = (probe.Submits, probe.AbsenceChecks, probe.ReservationResolutions, reader.Recoveries);
            var interruptedReads = (probe.Reads, probe.SessionReads, reader.Reads);
            string interruptedJournal = File.ReadAllText(journalPath);
            probe.DuringRecover = () =>
            {
                entered.TrySetResult(true);
                bool wasReleased = release.Wait(TimeSpan.FromSeconds(30));
                lookupExited.TrySetResult(wasReleased);
                if (!wasReleased) throw new TimeoutException("Pending lookup was not released.");
            };
            var check = Buttons().Single(x => x.AutomationId == "sr5-healing-recover");
            Task interrupted = ui.BeginAsyncVoid(() => ((IButtonController)check).SendClicked());
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                var waiting = timer ?? throw new Exception("Missing original lookup timer.");
                var waitingLabel = Progress();
                string? initial = waitingLabel.Text;
                IssuedPageLifecycle(page, "OnDisappearing");
                clock.Advance(10);
                waiting.FireQueued();
                Require(!waiting.IsRunning && waitingLabel.Text == initial, "Leaving must retire progress and ignore a queued tick.");

                warmProgressStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Task reopened = ui.AttachAsyncVoid(interrupted, () => IssuedPageLifecycle(page, "OnAppearing"));
                await warmProgressStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
                Require(ReferenceEquals(reopened, interrupted) && !reopened.IsCompleted && !release.IsSet,
                    "Warm appearance must join the still-blocked lookup's actual callback group.");
                Require(!lookupExited.Task.IsCompleted && owners.ActiveLeases == 1,
                    "Reopening must show progress before the interrupted lookup releases its owner lease.");
                var reopening = timer ?? throw new Exception("Missing warm appearance timer.");
                var reopeningLabel = Progress();
                string? loading = reopeningLabel.Text;
                Require(!ReferenceEquals(reopening, waiting) && !ReferenceEquals(reopeningLabel, waitingLabel)
                    && reopening.IsRunning && reopening.IsRepeating && reopening.Interval == TimeSpan.FromSeconds(5)
                    && loading == "Loading saved play condition and recovery… You can go back while this is checked."
                    && Buttons().Any(x => x.AutomationId == "sr5-healing-back")
                    && Buttons().All(x => x.AutomationId == "sr5-healing-back"),
                    "Warm return must show its own loading feedback and only Back while the old lookup holds the gate.");
                clock.Advance(5);
                reopening.Fire();
                string? elapsed = reopeningLabel.Text;
                Require(ReferenceEquals(Progress(), reopeningLabel) && elapsed == $"{loading}\nStill working. 5 s elapsed."
                    && !reopened.IsCompleted && !release.IsSet,
                    "The new appearance must update its own wait label before the old lookup is released.");
                clock.Advance(5);
                waiting.FireQueued();
                Require(!waiting.IsRunning && waitingLabel.Text == initial && reopening.IsRunning
                    && ReferenceEquals(Progress(), reopeningLabel) && reopeningLabel.Text == elapsed,
                    "A queued old tick must leave both the retired label and the new appearance's label untouched.");
                Require(!lookupExited.Task.IsCompleted && !release.IsSet
                    && probe.Recoveries == interruptedRecoveries + 1
                    && interruptedWrites == (probe.Submits, probe.AbsenceChecks, probe.ReservationResolutions, reader.Recoveries)
                    && interruptedReads == (probe.Reads, probe.SessionReads, reader.Reads)
                    && !Copy().Contains(checkedCopy, StringComparison.Ordinal),
                    "Warm waiting and timer ticks must not start another lookup, read or command, or claim a completed check.");
                RequireRetained(pending);
            }
            finally
            {
                release.Set();
                // This exact task now tracks both the interrupted tap and the warm appearance.
                try { await JoinIssuedPageAsync(interrupted); }
                finally { probe.DuringRecover = null; warmProgressStarted = null; }
            }
            await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
            Require(!Copy().Contains(checkedCopy, StringComparison.Ordinal), "An interrupted lookup must not publish completed feedback after reopening.");
            Require(lookupExited.Task.IsCompletedSuccessfully && lookupExited.Task.Result
                && probe.Recoveries == interruptedRecoveries + 1
                && interruptedWrites == (probe.Submits, probe.AbsenceChecks, probe.ReservationResolutions, reader.Recoveries)
                && File.ReadAllText(journalPath) == interruptedJournal
                && Buttons().Any(x => x.AutomationId == "sr5-healing-recover"),
                "Both joined callbacks must retain the original request and check route without replaying a command or lookup.");
            RequireRetained(pending);

            // Queue a real tap, then change account before coordinator admission.
            var activation = (SemaphoreSlim)coordinatorType.GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
            await activation.WaitAsync();
            Task? stale = null;
            Task<bool>? staleDismissal = null;
            recoveries = probe.Recoveries;
            int absenceChecks = probe.AbsenceChecks, reservationResolutions = probe.ReservationResolutions;
            try
            {
                var dismissalScreen = (NativeRecoveryScreen)screenField.GetValue(page)!;
                check = Buttons().Single(x => x.AutomationId == "sr5-healing-recover");
                stale = ui.BeginAsyncVoid(() => ((IButtonController)check).SendClicked());
                staleDismissal = runtime.Coordinator.DismissUncommittedRecoveryReservationAsync(
                    dismissalScreen, () => true, CancellationToken.None);
                var waiting = timer ?? throw new Exception("Missing queued recovery progress.");
                var waitingLabel = Progress();
                string? initial = waitingLabel.Text;
                owners.Set(ContactsOwnerB);
                IssuedPageLifecycle(page, "Refresh");
                clock.Advance(10);
                waiting.FireQueued();
                Require(!waiting.IsRunning && waitingLabel.Text == initial && !Copy().Contains("Still working.", StringComparison.Ordinal),
                    "Changing the owner must stop the previous wait and ignore late feedback.");
            }
            finally { activation.Release(); if (stale is not null) await JoinIssuedPageAsync(stale); }
            Require(staleDismissal is not null && !await staleDismissal
                && probe.AbsenceChecks == absenceChecks && probe.ReservationResolutions == reservationResolutions,
                "A queued dismissal must reject an owner change before inspecting or resolving the original.");
            Require(probe.Recoveries == recoveries && !Copy().Contains(checkedCopy, StringComparison.Ordinal)
                && !Buttons().Any(x => x.AutomationId is "sr5-healing-recover" or "sr5-healing-dismiss-reservation")
                && pending.SameOriginal(journal.Read(entry.Owner, runtime.Id)),
                "An owner change must discard stale feedback and choices without checking or removing the original request.");
            Require(probe.UnexpectedCalls == 0 && reader.UnexpectedCalls == 0,
                "Checking and dismissal must never dispatch Reserve, a review, a roll or another recovery write.");
        }
        finally
        {
            IssuedPageLifecycle(page, "OnDisappearing");
            serviceField.SetValue(runtime.Coordinator, priorService);
            journalField.SetValue(runtime.Coordinator, priorJournal);
            probe.Session = null; probe.Pending = null; probe.DuringRecover = null;
            probe.AbsenceResult = null; probe.ResolutionResult = null; probe.RecoveryResult = null;
            probe.DuringAbsenceCheck = null; probe.DuringResolution = null;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            GC.KeepAlive(navigation);
        }
    }

    public class PendingHealingReadProbe : DispatchProxy
    {
        internal ICharacterSr5NaturalRecoveryService? Inner { get; set; }
        internal Sr5RecoveryScreen? Screen { get; set; }
        internal int Reads { get; private set; }
        internal int Recoveries { get; private set; }
        internal int UnexpectedCalls { get; private set; }
        internal Action? DuringRead { get; set; }
        internal bool ThrowOnRead { get; set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == nameof(ICharacterSr5NaturalRecoveryService.Read))
            {
                Reads++; DuringRead?.Invoke();
                if (ThrowOnRead) throw new IOException("Planning unavailable");
                return Inner is null ? Screen : method.Invoke(Inner, args);
            }
            if (method?.Name == nameof(ICharacterSr5NaturalRecoveryService.Recover))
            { Recoveries++; return new Sr5RecoveryResult(Sr5RecoveryOutcome.Unknown); }
            UnexpectedCalls++;
            throw new InvalidOperationException("Only recovery reads are expected.");
        }
    }

    public class SavedHealingOutcomeProbe : DispatchProxy
    {
        internal CareerSocialEntry? Entry { get; set; }
        internal Sr5RecoveryActivity? Saved { get; set; }
        internal Action? AfterRead { get; set; }
        internal int Reads { get; private set; }
        internal int UnexpectedCalls { get; private set; }
        internal Sr5SessionRecoveryView? Session { get; set; }
        internal Sr5NaturalRecoveryPending? Pending { get; set; }
        internal Action? DuringRecover { get; set; }
        internal Action? DuringSessionRead { get; set; }
        internal SessionApiResult<SessionNaturalRecoveryReview>? ReviewResult { get; set; }
        internal int Submits { get; private set; }
        internal int SessionReads { get; private set; }
        internal int TransferLookups { get; private set; }
        internal string? LastTransferOperation { get; private set; }
        internal Action? DuringTransferLookup { get; set; }
        internal int Recoveries { get; private set; }
        internal int AbsenceChecks { get; private set; }
        internal int ReservationResolutions { get; private set; }
        internal SessionApiResult<SessionNaturalRecoveryAbsence>? AbsenceResult { get; set; }
        internal SessionApiResult<SessionNaturalRecoveryAbsence>? ResolutionResult { get; set; }
        internal SessionApiResult<SessionNaturalRecoveryReceipt>? RecoveryResult { get; set; }
        internal Action? DuringAbsenceCheck { get; set; }
        internal Action? DuringResolution { get; set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (Session is not null && Entry is { } current && args is [OwnerContextStamp stamp, IOwnerContextLease currentLease, ..]
                && stamp == current.Owner && currentLease.Stamp == stamp)
            {
                if (method?.Name == nameof(ISr5SessionRecoveryBridge.Read) && args is [_, _, string id] && id == current.Runner.WorkspaceId.Value)
                { SessionReads++; DuringSessionRead?.Invoke(); return Session; }
                if (method?.Name == nameof(ISr5SessionRecoveryBridge.RecoverTransfer)
                    && args is [_, _, string runner, string transferOperation] && runner == current.Runner.WorkspaceId.Value)
                {
                    TransferLookups++;
                    LastTransferOperation = transferOperation;
                    DuringTransferLookup?.Invoke();
                    return SessionApiResult<SessionConditionTransferReceipt>.Failed(
                        SessionPlayFailures.Unavailable("session_recovery_result_unknown"));
                }
                if (method?.Name == nameof(ISr5SessionRecoveryBridge.Review) && args is [_, _, Sr5RecoveryRequest request]
                    && request == ReviewResult?.Payload?.Recovery.Command.Request) return ReviewResult;
                if (method?.Name == nameof(ISr5SessionRecoveryBridge.Execute)
                    && args is [_, _, SessionNaturalRecoveryReview submitted, CancellationToken _]
                    && submitted == ReviewResult?.Payload)
                { Submits++; return RecoveryResult; }
                if (method?.Name == nameof(ISr5SessionRecoveryBridge.Recover) && args is [_, _, string character, Guid operation]
                    && character == current.Runner.WorkspaceId.Value && operation == Pending?.Command.Request.OperationId)
                { Recoveries++; DuringRecover?.Invoke(); return RecoveryResult; }
                if (method?.Name == nameof(ISr5SessionRecoveryBridge.InspectUncommittedReservation)
                    && args is [_, _, SessionNaturalRecoveryReview review] && Pending?.SessionReview is { } expected
                    && SessionPlayEncoding.Digest(review) == SessionPlayEncoding.Digest(expected))
                { AbsenceChecks++; DuringAbsenceCheck?.Invoke(); return AbsenceResult; }
                if (method?.Name == nameof(ISr5SessionRecoveryBridge.ResolveInterruptedReservation)
                    && args is [_, _, SessionNaturalRecoveryReview retained] && Pending?.SessionReview is { } original
                    && Pending.Command.Request.Action == Sr5RecoveryAction.Reserve
                    && SessionPlayEncoding.Digest(retained) == SessionPlayEncoding.Digest(original))
                { ReservationResolutions++; DuringResolution?.Invoke(); return ResolutionResult; }
            }
            if (method?.Name != nameof(ISr5SessionRecoveryBridge.ReadSavedOutcome) || Entry is not { } entry
                || args is not [OwnerContextStamp owner, IOwnerContextLease lease, string characterId, long revision]
                || owner != entry.Owner || lease.Stamp != owner || characterId != entry.Runner.WorkspaceId.Value
                || revision != entry.Runner.SavedRevision)
            {
                UnexpectedCalls++;
                throw new InvalidOperationException("Expected a read-only receipt lookup for the current runner.");
            }
            Reads++;
            AfterRead?.Invoke();
            return Saved;
        }
    }

    private sealed class SavedHealingPreferences : IPreferences, ISr5CareerCyberwareCheckpointKeys
    {
        internal const string MutationKey = "sr5.career.mutation-owner.v1";
        internal const string PartitionedMutationKey = "sr5.career.mutation-owner.v2";
        private readonly RuntimePreferences _inner = new();
        internal int MutationReads { get; private set; }
        public IEnumerable<string> CyberwareCheckpointKeys() => _inner.CyberwareCheckpointKeys();
        public bool ContainsKey(string key, string? sharedName = null) => _inner.ContainsKey(key, sharedName);
        public void Remove(string key, string? sharedName = null) => _inner.Remove(key, sharedName);
        public void Clear(string? sharedName = null) => _inner.Clear(sharedName);
        public void Set<T>(string key, T value, string? sharedName = null) => _inner.Set(key, value, sharedName);
        public T Get<T>(string key, T defaultValue, string? sharedName = null)
        {
            if (key is MutationKey or PartitionedMutationKey) MutationReads++;
            return _inner.Get(key, defaultValue, sharedName);
        }
    }

    private static async Task CheckRecoveryReloadFeedbackAsync(NativeRewardRuntime runtime, IssuedPageUiContext ui,
        SavedHealingOutcomeProbe probe, CareerSocialEntry entry, Sr5RecoveryCommand template, Sr5RecoveryActivity activity)
    {
        // Exercise a real issued review/Confirm with an uncertain result. Accepted
        // resolutions below are display fixtures at the coordinator/page boundary;
        // they grant no service or mutation authority.
        var service = DispatchProxy.Create<ICharacterSr5NaturalRecoveryService, RecoveryReloadReadProbe>();
        var reader = (RecoveryReloadReadProbe)(object)service;
        string hash = new('a', 64);
        reader.Screen = new(runtime.Id, entry.Runner.SavedRevision, hash, hash, [], [], []);
        reader.Activity = activity;
        reader.Command = new(template.Request, entry.Owner.Owner.NormalizedValue,
            entry.Runner.SavedRevision, hash, hash, hash, hash, false);
        var journal = new Sr5NaturalRecoveryJournal(Path.Combine(runtime.StateDirectory, "recovery-reload-feedback"));
        var serviceField = typeof(RunnerSessionCoordinator).GetField("_naturalRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var journalField = typeof(RunnerSessionCoordinator).GetField("_naturalRecoveryJournal", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var priorService = serviceField.GetValue(runtime.Coordinator);
        var priorJournal = journalField.GetValue(runtime.Coordinator);
        serviceField.SetValue(runtime.Coordinator, service);
        journalField.SetValue(runtime.Coordinator, journal);
        probe.Session = new(false);
        probe.Saved = null;
        var clock = new DamageSaveFeedbackClock();
        DamageSaveFeedbackTimer? reloadTimer = null;
        var page = new Sr5NaturalRecoveryPage(runtime.Coordinator, clock, () => reloadTimer = new DamageSaveFeedbackTimer());
        var navigation = new NavigationPage(page);
        const string retry = "Choose Reload saved recovery to check the original result. Do not repeat the action.";
        const string unavailable = "Recovery options could not be loaded. Choose Reload saved recovery to continue.";
        var otherOwner = new OwnerContextStamp(ContactsOwnerB, Guid.NewGuid().ToString("N"), 1);
        var otherSession = new OwnerContextStamp(entry.Owner.Owner, Guid.NewGuid().ToString("N"), 1);
        var otherRunner = new CharacterWorkspaceId(Guid.NewGuid().ToString("D"));
        var pageType = typeof(Sr5NaturalRecoveryPage);
        var attemptType = pageType.GetNestedType("RecoveryAttempt", BindingFlags.NonPublic)!;
        var attemptField = pageType.GetField("_recoveryAttempt", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var screenField = pageType.GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string Copy() => string.Join("\n", IssuedElements(page).OfType<Label>().Select(x => x.Text));
        async Task Tap(string id)
        {
            var button = IssuedElements(page).OfType<Button>().Single(x => x.IsEnabled && x.AutomationId == id);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        void SetResolution(NativeRecoveryResolution resolution, CareerSocialEntry? attemptedEntry = null)
            => attemptField.SetValue(page, Activator.CreateInstance(attemptType,
                attemptedEntry ?? entry, Sr5RecoveryAction.Reserve, resolution));
        void RequireReadOnly()
        {
            Require(IssuedElements(page).OfType<Button>().Where(x => x.IsEnabled)
                .All(x => x.AutomationId is "sr5-healing-reload" or "sr5-healing-back"),
                "A missing recovery screen may offer reload/back, never planning, confirmation or another action.");
            Require(!Copy().Contains("ammunition", StringComparison.OrdinalIgnoreCase),
                "A missing recovery screen must not diagnose unrelated Play ammunition.");
        }
        try
        {
            int reads = probe.Reads;
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Require(probe.Reads == reads + 1 && reader.Reads == 1,
                "A fresh recovery page must read saved history and load the current plan.");
            var issued = (NativeRecoveryScreen)screenField.GetValue(page)!;
            var review = await runtime.Coordinator.PreviewNaturalRecoveryAsync(issued, template.Request, () => true, CancellationToken.None)
                ?? throw new Exception("Reload feedback fixture requires a coordinator-issued review.");
            pageType.GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, review);
            IssuedPageLifecycle(page, "Refresh");
            reader.AfterSubmit = () => serviceField.SetValue(runtime.Coordinator, null);
            // An older receipt must not make this new, uncertain reservation look saved.
            probe.Saved = activity with { Quote = activity.Quote with { DamageBoxesBefore = 9 } };
            reads = probe.Reads;
            await Tap("sr5-healing-confirm");
            var pending = journal.Read(entry.Owner, runtime.Id) ?? throw new Exception("The confirmed request was not retained.");
            string journalPath = Directory.GetFiles(Path.Combine(runtime.StateDirectory, "recovery-reload-feedback"), "*.json").Single();
            string originalJournal = File.ReadAllText(journalPath);
            Require(reader.Submits == 1 && probe.Reads == reads
                && Copy().Contains("You asked to reserve a healing interval.", StringComparison.Ordinal)
                && Copy().Contains(retry, StringComparison.Ordinal)
                && !Copy().Contains("Time reserved.", StringComparison.Ordinal)
                && !IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-saved-outcome"),
                "One real Confirm followed by an unavailable reload must keep the original reservation unconfirmed, without showing an older success.");
            Require(!Copy().Contains("Reload saved recovery to check which actions are available.", StringComparison.Ordinal)
                && !Copy().Contains("Rest to recover Stun or Physical damage.", StringComparison.Ordinal)
                && IssuedElements(page).OfType<Label>().Count(x => x.Text?.Contains(retry, StringComparison.Ordinal) == true) == 1,
                "The pending action needs one recovery instruction without a second generic prompt.");
            RequireReadOnly();
            reads = probe.Reads;
            await Tap("sr5-healing-reload");
            Require(reader.Submits == 1 && probe.Reads == reads && File.ReadAllText(journalPath) == originalJournal
                && Copy().Contains(retry, StringComparison.Ordinal),
                "Reload must preserve the original pending bytes and guidance without resubmitting.");

            // End the uncertain fixture; accepted display observations have no pending request.
            journal.ClearResolved(pending);
            var acceptedResult = JsonSerializer.Deserialize<Sr5RecoveryResult>(JsonSerializer.Serialize(new
            {
                Outcome = Sr5RecoveryOutcome.Recovered,
                Operation = new { Command = pending.Command, CommandDigest = pending.CommandDigest, Activity = activity }
            }))!;
            var accepted = new NativeRecoveryResolution(entry, acceptedResult, false);
            foreach (bool throws in new[] { false, true })
            {
                serviceField.SetValue(runtime.Coordinator, throws ? service : null);
                reader.ThrowOnRead = throws;
                SetResolution(accepted);
                reads = probe.Reads;
                int planReads = reader.Reads;
                await Tap("sr5-healing-reload");
                Require(probe.Reads == reads && reader.Reads == planReads + (throws ? 1 : 0),
                    "A verified accepted result must skip redundant history while still attempting the current plan reload.");
                var saved = IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-healing-saved-outcome");
                Require(saved.Text.Contains("Time reserved.", StringComparison.Ordinal)
                    && saved.Text.Contains("3 damage", StringComparison.Ordinal)
                    && !saved.Text.Contains("9 damage", StringComparison.Ordinal)
                    && Copy().Contains(unavailable, StringComparison.Ordinal)
                    && !Copy().Contains("unconfirmed", StringComparison.Ordinal),
                    "A missing or throwing reload must preserve only the specific accepted result for the current runner/revision.");
                RequireReadOnly();
            }
            reader.ThrowOnRead = false;
            SetResolution(accepted);
            reads = probe.Reads;
            int loadedPlanReads = reader.Reads;
            await Tap("sr5-healing-reload");
            Require(probe.Reads == reads && reader.Reads == loadedPlanReads + 1
                && screenField.GetValue(page) is NativeRecoveryScreen && attemptField.GetValue(page) is null
                && Copy().Contains("Time reserved.", StringComparison.Ordinal),
                "A verified fast reload must still load a fresh planning screen and retire the accepted attempt.");
            reader.ThrowOnRead = true;
            foreach (var unconfirmed in new[]
            {
                accepted with { Pending = true },
                accepted with { Pending = true, Result = new(Sr5RecoveryOutcome.NotFound) },
                accepted with { Result = new(Sr5RecoveryOutcome.Unknown) },
                accepted with { Entry = entry with { Owner = otherOwner } },
                accepted with { Entry = entry with { Owner = otherSession } },
                accepted with { Entry = entry with { Runner = entry.Runner with { ActivationGeneration = entry.Runner.ActivationGeneration + 1 } } },
                accepted with { Entry = entry with { Runner = entry.Runner with { SavedRevision = entry.Runner.SavedRevision + 1 } } },
                accepted with { Entry = entry with { Runner = entry.Runner with { ContentRevision = entry.Runner.ContentRevision + 1 } } },
                accepted with { Entry = entry with { Runner = entry.Runner with { WorkspaceId = otherRunner } } }
            })
            {
                SetResolution(unconfirmed);
                reads = probe.Reads;
                await Tap("sr5-healing-reload");
                Require(probe.Reads == reads && Copy().Contains(retry, StringComparison.Ordinal)
                    && !Copy().Contains("Time reserved.", StringComparison.Ordinal)
                    && !Copy().Contains("The original action was not applied.", StringComparison.Ordinal)
                    && !IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-saved-outcome"),
                    "Pending, unknown, other-owner/runner or stale-revision results must not become accepted outcomes after a failed reload.");
                RequireReadOnly();
            }
            foreach (string language in new[] { "de", "es" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                SetResolution(accepted);
                await Tap("sr5-healing-reload");
                Require(Sr5CareerFlowStrings.Text(unavailable) != unavailable
                    && Copy().Contains(Sr5CareerFlowStrings.Text(unavailable), StringComparison.Ordinal),
                    "The accepted-result reload guidance must be translated.");
                SetResolution(accepted with { Pending = true });
                await Tap("sr5-healing-reload");
                Require(Sr5CareerFlowStrings.Text(retry) != retry
                    && Copy().Contains(Sr5CareerFlowStrings.Text(retry), StringComparison.Ordinal),
                    "The uncertain-result reload guidance must be translated.");
            }
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            // A late completion belonging to a different selection must be discarded,
            // even if its supplied result happens to name the current runner.
            SetResolution(accepted, entry with { Owner = otherOwner });
            reads = probe.Reads;
            await Tap("sr5-healing-reload");
            Require(probe.Reads == reads && attemptField.GetValue(page) is null && !Copy().Contains("Time reserved.", StringComparison.Ordinal)
                && !Copy().Contains(retry, StringComparison.Ordinal)
                && !IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-saved-outcome"),
                "An attempt from a stale selection must not leak its result or reservation guidance into the current selection.");
            RequireReadOnly();

            async Task ReloadDuringPlanAsync(Action invalidate)
            {
                SetResolution(accepted);
                int historyReads = probe.Reads, planReads = reader.Reads;
                var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var release = new ManualResetEventSlim();
                reader.DuringRead = () =>
                {
                    entered.TrySetResult(true);
                    if (!release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Recovery plan reload was not released.");
                };
                var reload = IssuedElements(page).OfType<Button>().Single(x => x.IsEnabled && x.AutomationId == "sr5-healing-reload");
                var previousTimer = reloadTimer;
                Task loading = ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked());
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                    Require(probe.Reads == historyReads
                        && IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-saved-outcome"),
                        "The accepted result must remain visible while planning loads without another history read.");
                    var wait = reloadTimer ?? throw new Exception("Reload needs progress while planning is pending.");
                    var status = IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-healing-status");
                    string? stage = status.Text;
                    var calls = (reader.Reads, probe.SessionReads, probe.Reads, probe.Submits, probe.Recoveries);
                    clock.Advance(4);
                    wait.Fire();
                    Require(wait.IsRunning && !ReferenceEquals(previousTimer, wait) && status.Text == stage,
                        "Each reload needs its own clock and short waits must stay quiet.");
                    clock.Advance(1);
                    wait.Fire();
                    Require(status.Text == $"{stage}\nStill working. 5 s elapsed."
                        && ReferenceEquals(status, IssuedElements(page).Single(x => x.AutomationId == "sr5-healing-status"))
                        && calls == (reader.Reads, probe.SessionReads, probe.Reads, probe.Submits, probe.Recoveries),
                        "A slow reload must update the visible status without reloading or replacing the saved result.");
                    invalidate();
                }
                finally
                {
                    release.Set();
                    try { await JoinIssuedPageAsync(loading); }
                    finally { reader.DuringRead = null; }
                }
                Require(reloadTimer is { IsRunning: false },
                    "Reload must retire progress on success, failure, leaving the page or changing runners.");
                Require(probe.Reads == historyReads && reader.Reads == planReads + 1,
                    "An interrupted fast reload must neither fetch history nor replay an action.");
            }
            foreach (var invalidated in new[]
            {
                accepted with { Pending = true },
                accepted with { Entry = entry with { Runner = entry.Runner with { SavedRevision = entry.Runner.SavedRevision + 1 } } },
                accepted with { Entry = entry with { Runner = entry.Runner with { ContentRevision = entry.Runner.ContentRevision + 1 } } }
            })
            {
                foreach (bool throws in new[] { false, true })
                {
                    reader.ThrowOnRead = throws;
                    await ReloadDuringPlanAsync(() => SetResolution(invalidated));
                    Require(!IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-saved-outcome")
                        && !Copy().Contains("Time reserved.", StringComparison.Ordinal)
                        && Copy().Contains("You asked to reserve a healing interval.", StringComparison.Ordinal),
                        "An in-flight reload must replace stale success with the unconfirmed reservation.");
                    if (throws)
                    {
                        Require(Copy().Contains(retry, StringComparison.Ordinal),
                            "A failed plan read must preserve the option to check the original result.");
                        RequireReadOnly();
                    }
                    else
                    {
                        Require(screenField.GetValue(page) is NativeRecoveryScreen && attemptField.GetValue(page) is null,
                            "A successful plan read must retire the stale attempt and display the current plan.");
                    }
                }
            }
            await ReloadDuringPlanAsync(() =>
            {
                SetResolution(accepted, entry with { Owner = otherOwner });
                IssuedPageLifecycle(page, "Refresh");
            });
            Require(attemptField.GetValue(page) is null
                && !IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-saved-outcome"),
                "A late plan completion must not repaint an accepted result after its selection changes.");
            long cancelledRender = 0;
            await ReloadDuringPlanAsync(() =>
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                cancelledRender = (long)pageType.GetField("_render", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            });
            Require(attemptField.GetValue(page) is null && screenField.GetValue(page) is null
                && (long)pageType.GetField("_render", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)! == cancelledRender,
                "A cancelled reload must neither restore an accepted attempt nor repaint the departed page.");
            reads = probe.Reads;
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Require(probe.Reads == reads + 1
                && IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-healing-saved-outcome").Text.Contains("9 damage", StringComparison.Ordinal),
                "A cold reopen after cancellation must read fresh history instead of retaining the accepted display.");
            Require(reader.Submits == 1 && reader.UnexpectedCalls == 0 && probe.UnexpectedCalls == 0,
                "Result display and reload must never submit again or acquire new mutation authority.");
        }
        finally
        {
            IssuedPageLifecycle(page, "OnDisappearing");
            serviceField.SetValue(runtime.Coordinator, priorService);
            journalField.SetValue(runtime.Coordinator, priorJournal);
            probe.Session = null; probe.Saved = null;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            GC.KeepAlive(navigation);
        }
    }

    public class RecoveryReloadReadProbe : DispatchProxy
    {
        internal Sr5RecoveryScreen Screen { get; set; } = null!;
        internal Sr5RecoveryActivity Activity { get; set; } = null!;
        internal Sr5RecoveryCommand Command { get; set; } = null!;
        internal bool ThrowOnRead { get; set; }
        internal Action? DuringRead { get; set; }
        internal int Reads { get; private set; }
        internal Action? AfterSubmit { get; set; }
        internal int Submits { get; private set; }
        internal int UnexpectedCalls { get; private set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == nameof(ICharacterSr5NaturalRecoveryService.Read))
            {
                Reads++; DuringRead?.Invoke();
                return ThrowOnRead ? throw new InvalidOperationException("Recovery reload unavailable.") : Screen;
            }
            if (method?.Name == nameof(ICharacterSr5NaturalRecoveryService.Preview) && args is [_, Sr5RecoveryRequest request, ..])
            {
                var command = Command with { Request = request };
                command = command with { ReviewDigest = CharacterSr5NaturalRecoveryTransaction.ReviewDigest(command with { ExplicitlyConfirmed = true }) };
                return new Sr5RecoveryResult(Sr5RecoveryOutcome.Available)
                { Review = new(command, Activity, null, null) };
            }
            if (method?.Name == nameof(ICharacterSr5NaturalRecoveryService.Execute))
            { Submits++; AfterSubmit?.Invoke(); return new Sr5RecoveryResult(Sr5RecoveryOutcome.Unknown); }
            UnexpectedCalls++;
            throw new InvalidOperationException("Unexpected recovery feedback fixture call.");
        }
    }
}
