using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Dispatching;

internal static partial class AfterRunAuthorityHarness
{
    // Actual managed native lifecycle/button dispatch, owner-scoped File/Core
    // mutation/save, and durable journal APIs. Not Android input, authentication,
    // process-kill durability, or operation-ID attribution evidence.
    public static async Task RunDamageReviewOwnerDispatchCasesAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (var (language, expected) in new[]
            {
                ("en", "Waiting for confirmation. Do not repeat this change."),
                ("de", "Die Bestätigung steht noch aus. Wiederhole diese Änderung nicht."),
                ("es", "Esperando la confirmación. No repitas este cambio.")
            })
                DamageReviewDispatchRequire(Sr5CareerFlowStrings.Text(
                        "Waiting for confirmation. Do not repeat this change.", CultureInfo.GetCultureInfo(language)) == expected,
                    "Missing localized pending-confirmation/no-repeat guidance: " + language);
            await CheckDamagePreparationSummaryAsync(contentRoot, ui);
            try { await PreflightDamageReviewNavigationAsync(); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Console.WriteLine("FAIL SETUP damage review navigation observer preflight: " + error);
                throw;
            }
            string[] cases = ["same", "owner-b", "owner-aba", "queued-b", "queued-aba",
                "departure", "old-render", "duplicate", "private-save", "saving-refresh", "saving-reentry",
                "feedback-start-failure", "feedback-stop-failure", "committed-redraw", "checkpoint-feedback",
                "covered-stack", "covered-modal", "queued-stack", "queued-modal", "committed-stack", "committed-modal"];
            var failures = new List<string>();
            int executed = 0, passed = 0;
            foreach (string scenario in cases)
            {
                executed++;
                try
                {
                    await RunDamageReviewOwnerDispatchCaseAsync(contentRoot, ui, scenario);
                    passed++;
                    Console.WriteLine("PASS actual damage review dispatch: " + scenario);
                }
                catch (DamageReviewDispatchProductException error)
                {
                    failures.Add(scenario + ": " + error.Message);
                    Console.WriteLine($"FAIL PRODUCT actual damage review dispatch: {scenario}: {error}");
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    Console.WriteLine($"FAIL SETUP/unjoined actual damage review dispatch: {scenario}: {error}");
                    Console.WriteLine($"DAMAGE_REVIEW_DISPATCH total={cases.Length} executed={executed} passed={passed} productFailed={failures.Count} setupFailed=1 notRun={cases.Length - executed}");
                    throw; // Never run another case over unavailable setup or a live callback.
                }
            }
            Console.WriteLine($"DAMAGE_REVIEW_DISPATCH total={cases.Length} executed={executed} passed={passed} productFailed={failures.Count} setupFailed=0 notRun=0");
            Require(failures.Count == 0, string.Join(Environment.NewLine, failures));
        });
    }

    private static async Task CheckDamagePreparationSummaryAsync(string contentRoot, IssuedPageUiContext ui)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await SeedJournalAccountRuntimeAsync(runtime, owners, contentRoot);
        CultureInfo prior = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (language, physical, stun, template) in new[]
            {
                ("en", "Physical", "Stun", "{0} · {1} to {2} filled boxes. Awaiting confirmation."),
                ("de", "Körperlich", "Betäubung", "{0} · von {1} auf {2} gefüllte Kästchen. Bestätigung steht noch aus."),
                ("es", "Físico", "Aturdimiento", "{0} · de {1} a {2} casillas marcadas. Pendiente de confirmación.")
            })
            foreach (var track in new[] { WorkspaceConditionMonitorTrack.Physical, WorkspaceConditionMonitorTrack.Stun })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                using var backend = new DamagePreparationBackend();
                var store = new Sr5PlaytimeDamageJournalStore(backend,
                    Sr5CareerMutationOwnerStore.CreateDefault(), ContactsOwnerA, runtime.Id, track);
                var page = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator, track, runtime.Id, store);
                var navigation = new NavigationPage(page);
                var window = new Window(navigation);
                using var alerts = new IssuedPageAlerts(page, window);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                string token = Sr5PlaytimeDamageWizardPage.Token(track);
                Picker filled = IssuedElements(page).OfType<Picker>().Single();
                Button review = IssuedElements(page).OfType<Button>().Single(button =>
                    button.AutomationId == $"sr5-playtime-damage-{token}-open-review");
                Label boundary = IssuedElements(page).OfType<Label>().Single(label =>
                    label.AutomationId == $"sr5-playtime-damage-{token}-boundary");
                ActivityIndicator progress = IssuedElements(page).OfType<ActivityIndicator>().Single(indicator =>
                    indicator.AutomationId == $"sr5-playtime-damage-{token}-preparing");
                int before = track == WorkspaceConditionMonitorTrack.Physical ? 2 : 4;
                int requested = track == WorkspaceConditionMonitorTrack.Physical ? 5 : 1;
                Require(filled.SelectedIndex == before && review.IsEnabled,
                    "SETUP: original damage editor values unavailable.");
                string boundaryText = boundary.Text;
                DamageReviewDispatchRequire(!progress.IsVisible && !progress.IsRunning
                        && boundaryText == Sr5CareerFlowStrings.Text("Changes Physical or Stun damage only.")
                        && review.Text == Sr5CareerFlowStrings.Text("Review damage change"),
                    "Idle damage editing acquired preparation feedback.");
                filled.SelectedIndex = requested;
                string expected = string.Format(CultureInfo.CurrentUICulture, template,
                    track == WorkspaceConditionMonitorTrack.Physical ? physical : stun, before, requested);
                var state = runtime.Coordinator.State;
                Task pending = ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked());
                try
                {
                    await backend.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    // The paused write holds the owner lease. Coordinator.State would wait
                    // for that same lease, so inspect the snapshot only after joining.
                    DamageReviewDispatchRequire(!pending.IsCompleted && owners.ActiveLeases == 1
                            && boundary.Text == expected
                            && SemanticProperties.GetDescription(progress) == expected
                            && progress.IsVisible && progress.IsRunning && !filled.IsEnabled && !review.IsEnabled
                            && review.Text == Sr5CareerFlowStrings.Text("Preparing damage review…"),
                        $"Preparation lost the displayed track/counts, pending guidance, accessibility or disabled controls: {language}/{token}.");
                }
                finally
                {
                    backend.ContinueWrite.Set();
                    await JoinIssuedPageAsync(pending);
                    await ui.DrainDispatchedAsyncVoidAsync();
                    IssuedPageLifecycle(page, "OnDisappearing");
                }
                Require(!backend.WriteTimedOut, $"SETUP: paused damage write timed out: {language}/{token}.");
                DamageReviewDispatchRequire(!progress.IsVisible && !progress.IsRunning
                        && SemanticProperties.GetDescription(progress) == Sr5CareerFlowStrings.Text("Preparing damage review…")
                        && boundary.Text == boundaryText && filled.IsEnabled && review.IsEnabled
                        && review.Text == Sr5CareerFlowStrings.Text("Review damage change")
                        && owners.ActiveLeases == 0 && ReferenceEquals(runtime.Coordinator.State, state),
                    $"Damage preparation did not reset or changed the runner: {language}/{token}.");
                DamageReviewDispatchRequire(navigation.CurrentPage is Sr5PlaytimeDamageReviewPage && alerts.Titles.Count == 0,
                    $"Damage preparation did not open the review page: {language}/{token}.");
                DamageReviewDispatchRequire(store.TryRead(out var journal, out _) && journal is { Phase: Sr5PlaytimeDamageTransactionPhase.Reviewed }
                        && journal.Quote.Original.Track == track && journal.Quote.Original.Filled == before
                        && journal.Quote.FilledAfter == requested,
                    $"Damage preparation did not retain the reviewed values: {language}/{token}.");
                Console.WriteLine($"PASS damage preparation summary: {language}/{token}");
            }
        }
        finally { CultureInfo.CurrentUICulture = prior; }
    }

    // Pause only the review checkpoint so the real Clicked callback's transient
    // presentation can be inspected. This is not durable-storage/device evidence.
    private sealed class DamagePreparationBackend : ISr5CareerCheckpointBackend, IDisposable
    {
        private string _payload = string.Empty;
        public readonly TaskCompletionSource WriteStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim ContinueWrite = new();
        public bool WriteTimedOut { get; private set; }
        public string Read() => _payload;
        public void Write(string payload)
        {
            WriteStarted.TrySetResult();
            WriteTimedOut = !ContinueWrite.Wait(TimeSpan.FromSeconds(10));
            Require(!WriteTimedOut, "SETUP: damage preparation checkpoint was not released.");
            _payload = payload;
        }
        public void Remove() => _payload = string.Empty;
        public void Dispose() => ContinueWrite.Dispose();
    }

    private static async Task RunDamageReviewOwnerDispatchCaseAsync(
        string contentRoot, IssuedPageUiContext ui, string scenario)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await SeedJournalAccountRuntimeAsync(runtime, owners, contentRoot);
        var activationReceipt = await runtime.Coordinator.SwitchWorkspaceAsync(
            runtime.Coordinator.State.OpenWorkspaces.Single(item => item.Id == runtime.Id));
        Require(activationReceipt is { Kind: NativeWorkspaceActivationKind.WorkspaceSwitch }
                && runtime.Coordinator.IsWorkspaceActivationCurrent(activationReceipt, NativeWorkspaceActivationKind.WorkspaceSwitch),
            "SETUP: actual initial workspace activation did not join.");
        await HydrateJournalAccountRuntimeAsync(runtime, owners, 1);
        var issuedOwner = owners.Capture();
        var issuedFrame = runtime.Coordinator.State;
        var snapshot = Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(
            runtime.Coordinator, issuedOwner, runtime.Id, JournalAccountTrack);
        Require(snapshot is { Filled: 2, WorkspaceRevision: 1, SavedRevision: 1 }
                && snapshot.AccountOwner == ContactsOwnerA && snapshot.IsExact(),
            "SETUP: real original-owner damage projection is unavailable.");
        Require(Sr5PlaytimeDamageIntegrity.TryQuote(snapshot!, 3, Guid.NewGuid(), out var quote),
            "SETUP: actual projection could not be quoted.");
        var aBackend = JournalAccountBackend(ContactsOwnerA, runtime.Id);
        var privacyBackend = scenario == "private-save" ? new DamagePrivacyBackend(aBackend) : null;
        using var checkpointBackend = scenario is "checkpoint-feedback" or "committed-stack" or "committed-modal"
            ? new DamageAppliedPauseBackend(aBackend) : null;
        ISr5CareerCheckpointBackend? decoratedBackend = privacyBackend ?? (ISr5CareerCheckpointBackend?)checkpointBackend;
        var store = decoratedBackend is null ? JournalAccountStore(ContactsOwnerA, runtime.Id)
            : new Sr5PlaytimeDamageJournalStore(decoratedBackend, Sr5CareerMutationOwnerStore.CreateDefault(),
                ContactsOwnerA, runtime.Id, JournalAccountTrack);
        Require(store.TryWriteReview(quote, Guid.NewGuid(), out var review, out var blocker),
            "SETUP: actual durable review write failed: " + blocker);
        var bBackend = JournalAccountBackend(ContactsOwnerB, runtime.Id);
        var reservationBackend = new PreferencesSr5CareerMutationOwnerBackend();
        string reviewedBytes = aBackend.Read(), initialReservation = reservationBackend.Read();
        Require(reviewedBytes.Length > 0 && bBackend.Read().Length == 0 && initialReservation.Length == 0,
            "SETUP: original reviewed journal or empty foreign/reservation namespace differs.");
        var before = ReadJournalAccountRows(runtime);
        string originalXml = new FileWorkspaceStore(runtime.StateDirectory)
            .Get(ContactsOwnerA, runtime.Id).Value!.Document.Content;

        if (privacyBackend is not null)
        {
            await CheckDamagePrivateLoadAsync(runtime, store, privacyBackend);
            DamageReviewDispatchRequire(aBackend.Read() == reviewedBytes && reservationBackend.Read() == initialReservation,
                "A failed damage-history load changed the original review or reservation.");
            privacyBackend.FailAppliedWrites = true;
        }

        var feedbackClock = new DamageSaveFeedbackClock();
        var feedbackTimer = new DamageSaveFeedbackTimer
        {
            FailStart = scenario == "feedback-start-failure",
            FailStop = scenario == "feedback-stop-failure"
        };
        var page = new Sr5PlaytimeDamageReviewPage(runtime.Coordinator, store, review,
            feedbackClock, () => feedbackTimer);
        var rootPage = new ContentPage { Title = "Original damage route" };
        var navigation = new NavigationPage(rootPage);
        await navigation.PushAsync(page, animated: false);
        var window = new Window(navigation);
        using var navigationObserver = new DamageReviewNavigationObserver(page);
        int poppedEvents = 0;
        navigation.Popped += (_, _) => poppedEvents++; // Diagnostic only; absent without a native handler.
        using var alerts = new IssuedPageAlerts(page, window);
        await alerts.PreflightAsync();
        alerts.Messages.Clear();
        var outcomeShown = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action? dismissOutcome = null;
        if (privacyBackend is not null)
        {
            alerts.HoldNextInformation = dismiss =>
            {
                dismissOutcome = dismiss;
                outcomeShown.TrySetResult(true);
            };
        }
        var activation = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
            .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        var actionGate = (NativePageActionGate)typeof(NativePageBase)
            .GetField("_actionGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        Task? pending = null;
        bool gateHeld = false, unjoined = false;
        Exception? actionFailure = null;
        Page expectedTop = page;
        Page? cover = null;
        bool modalCover = scenario.EndsWith("-modal", StringComparison.Ordinal);
        Button? reenteredConfirm = null;
        Button? reenteredCancel = null;
        string? applyingBytes = null, applyingReservation = null;
        Label? issuedElapsed = null;
        // Recreate the control tree on the issued appearance after the real
        // checkpoint commits, before the page receives its journal readback.
        var context = SynchronizationContext.Current!;
        bool redrawnAfterSave = false;
        int redrawScheduled = 0;
        void RedrawAfterSave(object? sender, EventArgs args)
        {
            if (runtime.Coordinator.Notice != "Damage saved."
                || runtime.Coordinator.State is not { ContentRevision: 2, SavedRevision: 2 }
                || Interlocked.Exchange(ref redrawScheduled, 1) != 0) return;
            context.Post(_ =>
            {
                if (ReadReviewJournal().Phase != Sr5PlaytimeDamageTransactionPhase.Applying) return;
                typeof(Sr5PlaytimeDamageReviewPage).GetMethod("Refresh",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);
                redrawnAfterSave = true;
            }, null);
        }
        if (scenario == "committed-redraw") runtime.Coordinator.Changed += RedrawAfterSave;
        int clicks = 0;
        var deliveries = new List<string>();
        try
        {
            Require(IssuedPageField<long>(page, "_appearanceGeneration") == 0,
                "SETUP: navigation unexpectedly started an unjoined appearance.");
            pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await JoinPendingAsync();
            long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
            var readiness = new
            {
                appeared = appearance > 0,
                subscribed = IssuedPageField<int>(page, "_subscribed") == 1,
                refreshJoined = IssuedPageField<int>(page, "_appearanceRefreshActive") == 0,
                lifetimeReleased = IssuedPageField<object?>(page, "_appearanceLifetime") is null,
                originalDisplayRetained = ReferenceEquals(runtime.Coordinator.State, issuedFrame),
                noAlerts = alerts.Titles.Count == 0
            };
            Console.WriteLine("DAMAGE_REVIEW_APPEARANCE " + JsonSerializer.Serialize(new { scenario, readiness }));
            Require(readiness.appeared && readiness.subscribed && readiness.refreshJoined
                    && readiness.lifetimeReleased && readiness.originalDisplayRetained && readiness.noAlerts,
                "SETUP: actual review appearance did not join its original display: " + JsonSerializer.Serialize(readiness));
            Button originalButton = IssuedElements(page).OfType<Button>()
                .Single(button => button.AutomationId == "sr5-playtime-damage-physical-confirm");
            Require(originalButton.IsEnabled, "SETUP: genuine original review confirmation is not enabled.");
            Button originalCancel = IssuedElements(page).OfType<Button>()
                .Single(button => button.AutomationId == "sr5-playtime-damage-physical-cancel");
            Action originalNavigationAvailability = ReadNavigationAvailability()
                ?? throw new InvalidOperationException("SETUP: review navigation availability was not bound.");
            Label originalIdentity = IssuedElements(page).OfType<Label>()
                .Single(label => label.AutomationId == "sr5-playtime-damage-review-identity");
            Label elapsed = issuedElapsed = IssuedElements(page).OfType<Label>()
                .Single(label => label.AutomationId == "sr5-playtime-damage-physical-saving-elapsed");
            DamageReviewDispatchRequire(!elapsed.IsVisible && !feedbackTimer.IsRunning,
                "An unconfirmed review started elapsed feedback.");
            DamageReviewDispatchRequire(originalIdentity.Text == Sr5CareerFlowStrings.Text("Nothing is saved until you confirm."),
                "An unconfirmed review did not show the pre-confirm guidance.");

            if (scenario is "owner-b" or "owner-aba") await ChangeOwnerAsync(scenario == "owner-aba");
            if (scenario == "old-render")
            {
                typeof(Sr5PlaytimeDamageReviewPage).GetMethod("Refresh",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);
                Require(ReferenceEquals(runtime.Coordinator.State, issuedFrame)
                        && !IssuedElements(page).Contains(originalButton)
                        && IssuedElements(page).OfType<Button>().Single(button =>
                            button.AutomationId == "sr5-playtime-damage-physical-confirm").IsEnabled,
                    "SETUP: actual Refresh did not replace only the original confirmation render.");
            }
            if (scenario is "covered-stack" or "covered-modal")
                await CoverAsync();
            if (scenario is "queued-b" or "queued-aba" or "departure" or "duplicate" or "saving-refresh" or "saving-reentry"
                or "queued-stack" or "queued-modal")
            {
                await activation.WaitAsync();
                gateHeld = true;
            }
            // Count only the synchronous UI projections. Applying runs on a
            // worker and must acquire its own lease regardless of this count.
            int clickThread = Environment.CurrentManagedThreadId;
            int reviewReads = 0;
            bool controlsLocked = false;
            if (gateHeld)
                owners.AfterAcquire = () =>
                {
                    if (Environment.CurrentManagedThreadId != clickThread) return;
                    reviewReads++;
                    controlsLocked = !originalButton.IsEnabled && elapsed.IsVisible;
                };
            try { pending = ui.BeginAsyncVoid(() => Deliver(originalButton)); }
            finally { owners.AfterAcquire = null; }
            if (gateHeld)
            {
                DamageReviewDispatchRequire(reviewReads == 1 && controlsLocked,
                    $"Expected one review read after locking the controls, observed {reviewReads} (locked={controlsLocked}).");
                Require(!pending.IsCompleted && actionGate.IsClaimed,
                    "SETUP: actual Confirm callback did not queue behind the native activation barrier.");
                ActivityIndicator saving = IssuedElements(page).OfType<ActivityIndicator>()
                    .Single(indicator => indicator.AutomationId == "sr5-playtime-damage-physical-saving");
                DamageReviewDispatchRequire(originalIdentity.Text == Sr5CareerFlowStrings.Text("Saving your damage change. Please wait.")
                        && !IssuedElements(page).OfType<Label>().Any(label =>
                            label.Text == Sr5CareerFlowStrings.Text("Nothing is saved until you confirm."))
                        && !originalButton.IsEnabled && !IssuedElements(page).OfType<Button>().Single(button =>
                            button.AutomationId == "sr5-playtime-damage-physical-cancel").IsEnabled
                        && originalButton.Text == PhoneStrings.Get("SavingRunnerSync", "Saving runner…")
                        && saving.IsVisible && saving.IsRunning
                        && SemanticProperties.GetDescription(saving) == originalButton.Text,
                    "Paused confirmation did not immediately replace pre-confirm guidance while preserving disabled controls and the spinner.");
                // Applying now commits off the UI thread. Join that boundary
                // before changing the owner while Core is queued behind activation.
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline)
                {
                    bool ready = await Task.Run(() => store.TryRead(out var pendingJournal, out _)
                        && pendingJournal?.Phase == Sr5PlaytimeDamageTransactionPhase.Applying);
                    if (ready && owners.ActiveLeases == 0
                        && ReadReviewJournal().Phase == Sr5PlaytimeDamageTransactionPhase.Applying) break;
                    await Task.Delay(1);
                }
                Require(store.TryRead(out var applying, out blocker)
                        && applying is { Phase: Sr5PlaytimeDamageTransactionPhase.Applying }
                        && applying.Quote == quote && applying.IsExact()
                        && ReadReviewJournal() == applying,
                    "SETUP: durable Applying was not written before queued mutation admission: " + blocker);
                applyingBytes = aBackend.Read();
                applyingReservation = reservationBackend.Read();
                Require(applyingReservation.Length > 0, "SETUP: queued Applying has no durable shared reservation.");
                DamageReviewDispatchRequire(owners.ActiveLeases == 0,
                    "The queued review retained an account lease across await.");
                string waiting = Sr5CareerFlowStrings.Text("Waiting for confirmation. Do not repeat this change.");
                DamageReviewDispatchRequire(feedbackTimer.IsRunning && feedbackTimer.Interval == TimeSpan.FromSeconds(5)
                        && feedbackTimer.IsRepeating && elapsed.IsVisible && elapsed.Text == waiting,
                    "A held save did not immediately explain that confirmation is pending and must not be repeated.");
                foreach (long advance in new long[] { 5, 271 })
                {
                    feedbackClock.Advance(advance);
                    int ownerReads = owners.ReadCount;
                    feedbackTimer.Fire();
                    DamageReviewDispatchRequire(elapsed.Text == waiting + "\n"
                            + Sr5CareerFlowStrings.Format("Still working. {0} s elapsed.", feedbackClock.Seconds)
                            && owners.ReadCount == ownerReads
                            && SemanticProperties.GetDescription(elapsed) == waiting
                            && !pending.IsCompleted && actionGate.IsClaimed && owners.ActiveLeases == 0
                            && aBackend.Read() == applyingBytes && reservationBackend.Read() == applyingReservation
                            && !originalButton.IsEnabled && saving.IsRunning && saving.IsVisible
                            && originalIdentity.Text == Sr5CareerFlowStrings.Text("Saving your damage change. Please wait.")
                            && alerts.Titles.Count == 0 && navigationObserver.PopCalls == 0,
                        "Elapsed feedback lost the held save, stable accessible guidance, spinner or no-replay boundary.");
                }
                if (scenario is "queued-b" or "queued-aba") await ChangeOwnerAsync(scenario == "queued-aba", hydrate: false);
                if (scenario is "queued-stack" or "queued-modal") await CoverAsync();
                if (scenario == "departure")
                {
                    IssuedPageLifecycle(page, "OnDisappearing");
                    Require(IssuedPageField<int>(page, "_subscribed") == 0
                            && IssuedPageField<long>(page, "_appearanceGeneration") > appearance,
                        "SETUP: actual departure did not retire this appearance.");
                    CheckRetiredFeedback();
                    expectedTop = new ContentPage { Title = "Newer route" };
                    await navigation.PushAsync(expectedTop, animated: false);
                }
                if (scenario == "duplicate")
                {
                    // The UI pump tracks both real async-void callbacks. Do not
                    // manufacture a second tracking Task over the pending first.
                    Deliver(originalButton);
                    DamageReviewDispatchRequire(actionGate.IsClaimed && aBackend.Read() == applyingBytes
                            && reservationBackend.Read() == applyingReservation && navigationObserver.PopCalls == 0
                            && originalIdentity.Text == Sr5CareerFlowStrings.Text("Saving your damage change. Please wait."),
                        "A duplicate Confirm changed the pending guidance, journal/reservation or navigation.");
                }
                if (scenario is "saving-refresh" or "saving-reentry")
                {
                    // This still retires the queued mutation's render guard.
                    // Saving UI must remain accurate until that callback joins.
                    typeof(Sr5PlaytimeDamageReviewPage).GetMethod("Refresh",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                        binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);
                    Button redrawnConfirm = IssuedElements(page).OfType<Button>().Single(button =>
                        button.AutomationId == "sr5-playtime-damage-physical-confirm");
                    Label redrawnIdentity = IssuedElements(page).OfType<Label>().Single(label =>
                        label.AutomationId == "sr5-playtime-damage-review-identity");
                    ActivityIndicator redrawnSaving = IssuedElements(page).OfType<ActivityIndicator>().Single(indicator =>
                        indicator.AutomationId == "sr5-playtime-damage-physical-saving");
                    Require(!pending.IsCompleted && actionGate.IsClaimed
                            && ReferenceEquals(runtime.Coordinator.State, issuedFrame)
                            && IssuedPageField<long>(page, "_appearanceGeneration") == appearance
                            && !IssuedElements(page).Contains(originalButton)
                            && !IssuedElements(page).Contains(originalIdentity)
                            && !IssuedElements(page).Contains(saving)
                            && !saving.IsRunning && !saving.IsVisible,
                        "SETUP: mid-save Refresh did not replace the controls on the same queued review.");
                    CheckRetiredFeedback();
                    DamageReviewDispatchRequire(redrawnIdentity.Text == Sr5CareerFlowStrings.Text("Saving your damage change. Please wait.")
                            && redrawnConfirm.Text == PhoneStrings.Get("SavingRunnerSync", "Saving runner…")
                            && !redrawnConfirm.IsEnabled && !IssuedElements(page).OfType<Button>().Single(button =>
                                button.AutomationId == "sr5-playtime-damage-physical-cancel").IsEnabled
                            && redrawnSaving.IsVisible && redrawnSaving.IsRunning
                            && SemanticProperties.GetDescription(redrawnSaving) == redrawnConfirm.Text
                            && !IssuedElements(page).OfType<Label>().Any(label =>
                                label.Text == Sr5CareerFlowStrings.Text("Nothing is saved until you confirm.")),
                        "A mid-save redraw lost saving guidance, disabled buttons, localized text or the accessible running indicator.");
                    Deliver(redrawnConfirm);
                    DamageReviewDispatchRequire(actionGate.IsClaimed && !pending.IsCompleted
                            && aBackend.Read() == applyingBytes && reservationBackend.Read() == applyingReservation
                            && navigationObserver.PopCalls == 0 && alerts.Titles.Count == 0
                            && IssuedElements(page).Contains(redrawnConfirm)
                            && redrawnIdentity.Text == Sr5CareerFlowStrings.Text("Saving your damage change. Please wait.")
                            && !redrawnConfirm.IsEnabled && redrawnSaving.IsVisible && redrawnSaving.IsRunning,
                        "A duplicate redrawn Confirm changed the pending review, durable state or navigation.");
                    if (scenario == "saving-reentry")
                    {
                        IssuedPageLifecycle(page, "OnDisappearing");
                        DamageReviewDispatchRequire(ReadNavigationAvailability() is null,
                            "Departure retained a navigation availability hook for detached controls.");
                        // The existing UI pump joins this real appearance together
                        // with the pending Clicked callback, without a second tracker.
                        IssuedPageLifecycle(page, "OnAppearing");
                        var appearanceDeadline = DateTime.UtcNow.AddSeconds(10);
                        while (IssuedPageField<int>(page, "_appearanceRefreshActive") != 0
                               && DateTime.UtcNow < appearanceDeadline) await Task.Delay(1);
                        Require(IssuedPageField<long>(page, "_appearanceGeneration") > appearance
                                && IssuedPageField<int>(page, "_subscribed") == 1
                                && IssuedPageField<int>(page, "_appearanceRefreshActive") == 0
                                && !pending.IsCompleted && actionGate.IsClaimed,
                            "SETUP: the real re-entry did not render while the original save was queued.");
                        reenteredConfirm = IssuedElements(page).OfType<Button>().Single(button =>
                            button.AutomationId == "sr5-playtime-damage-physical-confirm");
                        reenteredCancel = IssuedElements(page).OfType<Button>().Single(button =>
                            button.AutomationId == "sr5-playtime-damage-physical-cancel");
                        DamageReviewDispatchRequire(!IssuedElements(page).Contains(redrawnConfirm)
                                && reenteredConfirm.Text == Sr5CareerFlowStrings.Text("Confirm and save")
                                && !reenteredConfirm.IsEnabled
                                && !reenteredCancel.IsEnabled
                                && IssuedElements(page).OfType<Label>().Single(label =>
                                    label.AutomationId == "sr5-playtime-damage-review-identity").Text
                                    == Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice()
                                && IssuedElements(page).OfType<ActivityIndicator>().Single(indicator =>
                                    indicator.AutomationId == "sr5-playtime-damage-physical-saving")
                                    is { IsVisible: false, IsRunning: false }
                                && !IssuedElements(page).OfType<Label>().Single(label =>
                                    label.AutomationId == "sr5-playtime-damage-physical-saving-elapsed").IsVisible,
                            "A new appearance inherited progress or enabled controls while the departed save still held the action gate.");
                        int started = ui.AsyncVoidStarts;
                        ((IButtonController)reenteredCancel).SendClicked();
                        DamageReviewDispatchRequire(ui.AsyncVoidStarts == started
                                && !pending.IsCompleted && actionGate.IsClaimed
                                && navigationObserver.PopCalls == 0 && alerts.Titles.Count == 0
                                && aBackend.Read() == applyingBytes && reservationBackend.Read() == applyingReservation,
                            "Cancel dispatched or changed durable state while the original save was pending.");
                    }
                }
                activation.Release();
                gateHeld = false;
            }
            if (checkpointBackend is not null)
            {
                await checkpointBackend.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                // Drain already-posted Changed handlers without joining the held
                // Clicked callback. The real checkpoint has already published;
                // only the final Applied journal write is paused under its lease.
                await Task.Yield();
                var checkpoint = runtime.Presenter.State;
                Require(checkpoint.DisplayOwnerContext == issuedOwner
                        && checkpoint.Session.OwnerContext == issuedOwner && checkpoint.WorkspaceId == runtime.Id
                        && checkpoint is { ContentRevision: 2, SavedRevision: 2, IsDirty: false }
                        && checkpoint.ActiveConditionMonitor!.Tracks.Single(track => track.Track == JournalAccountTrack).Filled == 3
                        && checkpointBackend.PendingApplied is { Phase: Sr5PlaytimeDamageTransactionPhase.Applied,
                            Receipt: { } pendingReceipt } && pendingReceipt.IsExact() && pendingReceipt.ActionId == quote.ActionId
                        && ReadReviewJournal().Phase == Sr5PlaytimeDamageTransactionPhase.Applying
                        && !pending!.IsCompleted && actionGate.IsClaimed && owners.ActiveLeases == 1,
                    "SETUP: final journal write was not paused after the real original-owner checkpoint.");
                ActivityIndicator saving = IssuedElements(page).OfType<ActivityIndicator>()
                    .Single(indicator => indicator.AutomationId == "sr5-playtime-damage-physical-saving");
                string waiting = Sr5CareerFlowStrings.Text("Waiting for confirmation. Do not repeat this change.");
                string heldJournal = aBackend.Read(), heldReservation = reservationBackend.Read();
                // ReadCount itself takes the owner lock held by TryComplete.
                // Count attempted reads without acquiring it from this UI thread.
                int tickOwnerReads = 0;
                owners.BeforeRead = () => Interlocked.Increment(ref tickOwnerReads);
                try
                {
                    foreach (long advance in new long[] { 5, 271 })
                    {
                        // Repeat the checkpoint notification path while the
                        // final writer owns the lease. Neither Changed nor the
                        // tick may synchronously enter the owner-aware State.
                        typeof(RunnerSessionCoordinator).GetMethod("NotifySaveFeedbackProgress",
                            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(runtime.Coordinator, null);
                        await Task.Yield();
                        feedbackClock.Advance(advance);
                        feedbackTimer.Fire();
                        DamageReviewDispatchRequire(Volatile.Read(ref tickOwnerReads) == 0
                                && feedbackTimer.IsRunning && elapsed.IsVisible
                                && elapsed.Text == waiting + "\n"
                                    + Sr5CareerFlowStrings.Format("Still working. {0} s elapsed.", feedbackClock.Seconds)
                                && SemanticProperties.GetDescription(elapsed) == waiting
                                && !originalButton.IsEnabled && saving.IsVisible && saving.IsRunning
                                && !pending.IsCompleted && actionGate.IsClaimed && owners.ActiveLeases == 1
                                && aBackend.Read() == heldJournal && reservationBackend.Read() == heldReservation
                                && alerts.Titles.Count == 0 && navigationObserver.PopCalls == 0,
                            "Checkpoint notifications retired pending elapsed/no-repeat feedback, read the owner or unlocked Confirm before the Applied journal write joined.");
                    }
                }
                finally
                {
                    owners.BeforeRead = null;
                    if (scenario is "committed-stack" or "committed-modal") await CoverAsync();
                    checkpointBackend.ContinueWrite.Set();
                }
            }
            if (privacyBackend is not null)
            {
                await outcomeShown.Task.WaitAsync(TimeSpan.FromSeconds(10));
                ActivityIndicator saving = IssuedElements(page).OfType<ActivityIndicator>()
                    .Single(indicator => indicator.AutomationId == "sr5-playtime-damage-physical-saving");
                string journalWhileOpen = aBackend.Read();
                string reservationWhileOpen = reservationBackend.Read();
                var stateWhileOpen = runtime.Presenter.State;
                CheckRetiredFeedback();
                DamageReviewDispatchRequire(!pending!.IsCompleted && actionGate.IsClaimed
                        && IssuedElements(page).Contains(originalButton)
                        && !saving.IsRunning && !saving.IsVisible
                        && originalButton.Text == Sr5CareerFlowStrings.Text("Damage outcome unknown")
                        && originalIdentity.Text == Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice()
                        && !originalButton.IsEnabled
                        && !IssuedElements(page).OfType<Button>().Single(button =>
                            button.AutomationId == "sr5-playtime-damage-physical-cancel").IsEnabled,
                    "An open terminal damage dialog retained saving feedback, refreshed the review or unlocked its controls.");
                Deliver(originalButton);
                await Task.Yield();
                var stateAfterDuplicate = runtime.Presenter.State;
                DamageReviewDispatchRequire(!pending.IsCompleted && actionGate.IsClaimed
                        && stateAfterDuplicate.DisplayOwnerContext == stateWhileOpen.DisplayOwnerContext
                        && stateAfterDuplicate.WorkspaceId == stateWhileOpen.WorkspaceId
                        && stateAfterDuplicate.ContentRevision == stateWhileOpen.ContentRevision
                        && stateAfterDuplicate.SavedRevision == stateWhileOpen.SavedRevision
                        && aBackend.Read() == journalWhileOpen
                        && reservationBackend.Read() == reservationWhileOpen
                        && privacyBackend.WriteFailures == 1 && navigationObserver.PopCalls == 0
                        && !originalButton.IsEnabled && !saving.IsRunning && !saving.IsVisible
                        && originalButton.Text == Sr5CareerFlowStrings.Text("Damage outcome unknown")
                        && originalIdentity.Text == Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice(),
                    "A duplicate Confirm during the terminal dialog repeated the mutation or changed its outcome.");
                dismissOutcome!();
                dismissOutcome = null;
            }
            await JoinPendingAsync();
            CheckRetiredFeedback();
            if (cover is not null)
            {
                Button coveredCancel = IssuedElements(page).OfType<Button>().Single(button =>
                    button.AutomationId == "sr5-playtime-damage-physical-cancel");
                string journalBeforeCancel = aBackend.Read(), reservationBeforeCancel = reservationBackend.Read();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)coveredCancel).SendClicked()));
                DamageReviewDispatchRequire(navigationObserver.PopCalls == 0 && alerts.Titles.Count == 0
                        && aBackend.Read() == journalBeforeCancel && reservationBackend.Read() == reservationBeforeCancel,
                    "Covered Confirm/Cancel changed the durable result, displayed an outcome or popped another route.");
                await UncoverAsync();
            }
            if (scenario is "departure" or "saving-refresh" or "saving-reentry")
            {
                // A captured callback must not unlock an older render or a
                // departed appearance after the real action releases its gate.
                originalNavigationAvailability();
                DamageReviewDispatchRequire(!originalCancel.IsEnabled
                        && (scenario != "departure" || ReadNavigationAvailability() is null),
                    "Action release or a stale hook updated navigation on retired controls.");
            }
            if (checkpointBackend is not null)
                DamageReviewDispatchRequire(!checkpointBackend.WriteTimedOut && checkpointBackend.AppliedWrites == 1,
                    "The final Applied journal write timed out or ran more than once.");
            if (scenario == "committed-redraw")
            {
                Require(redrawnAfterSave && !IssuedElements(page).Contains(originalButton),
                    "SETUP: no same-appearance redraw between checkpoint and receipt.");
                DamageReviewDispatchRequire(ReadReviewJournal() is { Phase: Sr5PlaytimeDamageTransactionPhase.Applied,
                        Receipt: { } accepted } && accepted.IsExact() && accepted.ActionId == quote.ActionId
                        && IssuedElements(page).OfType<Label>().Single(label =>
                            label.AutomationId == "sr5-playtime-damage-review-identity").Text
                            == Sr5CareerFlowStrings.Text("Damage saved")
                        && !IssuedElements(page).OfType<Button>().Single(button =>
                            button.AutomationId == "sr5-playtime-damage-physical-confirm").IsEnabled,
                    "The replacement view lost the verified damage result or offered a duplicate save.");
            }
            if (scenario is "same" or "duplicate" or "departure" or "private-save" or "saving-refresh" or "saving-reentry"
                or "feedback-start-failure" or "feedback-stop-failure" or "checkpoint-feedback")
            {
                // Only the retired departure view needs an explicit render. All
                // other checks observe the visible tree left by the joined callback.
                if (scenario == "departure")
                    typeof(Sr5PlaytimeDamageReviewPage).GetMethod("Refresh",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                        binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);
                string expectedGuidance = scenario is "departure" or "private-save" or "saving-refresh" or "saving-reentry"
                    ? PhoneStrings.Get("PlaytimeDamageSaveUnconfirmed", "Missing damage recovery copy")
                    : Sr5CareerFlowStrings.Text("Damage saved");
                DamageReviewDispatchRequire(IssuedElements(page).OfType<Label>().Single(label =>
                            label.AutomationId == "sr5-playtime-damage-review-identity").Text == expectedGuidance
                        && !IssuedElements(page).OfType<Button>().Single(button =>
                            button.AutomationId == "sr5-playtime-damage-physical-confirm").IsEnabled
                        && IssuedElements(page).OfType<Button>().Single(button =>
                            button.AutomationId == "sr5-playtime-damage-physical-confirm").Text
                            == Sr5CareerFlowStrings.Text("Confirm and save")
                        && IssuedElements(page).OfType<Button>().Single(button =>
                            button.AutomationId == "sr5-playtime-damage-physical-cancel").IsEnabled
                        && IssuedElements(page).OfType<ActivityIndicator>().Single(indicator =>
                            indicator.AutomationId == "sr5-playtime-damage-physical-saving") is { IsVisible: false, IsRunning: false }
                        && !IssuedElements(page).OfType<Label>().Single(label =>
                            label.AutomationId == "sr5-playtime-damage-physical-saving-elapsed").IsVisible
                        && !IssuedElements(page).OfType<Label>().Any(label =>
                            label.Text == Sr5CareerFlowStrings.Text("Nothing is saved until you confirm.")
                            || label.Text == Sr5CareerFlowStrings.Text("Saving your damage change. Please wait.")),
                    "A joined Applied/Applying review retained progress, lost final guidance or offered another save.");
                if (scenario is "saving-refresh" or "saving-reentry")
                    DamageReviewDispatchRequire(alerts.Titles.Count == 0
                            && (reenteredConfirm is null || IssuedElements(page).Contains(reenteredConfirm))
                            && (reenteredCancel is null || IssuedElements(page).Contains(reenteredCancel)
                                && reenteredCancel.IsEnabled),
                        "A retired render presented a stale alert or replaced the re-entered review on completion.");
                if (privacyBackend is not null)
                {
                    DamageReviewDispatchRequire(privacyBackend.WriteFailures == 1
                            && alerts.Titles.SequenceEqual(new[] { Sr5CareerFlowStrings.Text("Damage outcome unknown") })
                            && alerts.Messages.SequenceEqual(new[] { expectedGuidance })
                            && !alerts.Messages.Any(message => message.Contains(DamagePrivateSentinel, StringComparison.Ordinal)),
                        "The real receipt-write failure exposed private details or lost useful save recovery guidance.");
                    CheckDamagePrivateReviewTranslations(page);
                }
            }
            if (scenario is "queued-b" or "queued-aba")
            {
                var controls = IssuedElements(page).ToArray();
                DamageReviewDispatchRequire(ReadReviewJournal().Phase == Sr5PlaytimeDamageTransactionPhase.Applying
                        && controls.OfType<Label>().Single(label =>
                            label.AutomationId == "sr5-playtime-damage-review-unconfirmed").Text
                            == PhoneStrings.Get("PlaytimeDamageSaveUnconfirmed", "Missing damage recovery copy")
                        && controls.OfType<Button>().Single() is
                            { AutomationId: "sr5-playtime-damage-review-back", IsEnabled: true }
                        && !controls.OfType<Label>().Any(label =>
                            label.Text == Sr5PlaytimeDamageWizardPage.Detail(quote)
                            || label.Text == Sr5CareerFlowStrings.Text("Damage saved")),
                    "Losing the original runner during a save must leave only safe recovery guidance and a way back.");
                foreach (bool modal in new[] { false, true })
                {
                    modalCover = modal;
                    await CoverAsync();
                    Button back = IssuedElements(page).OfType<Button>().Single();
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)back).SendClicked()));
                    DamageReviewDispatchRequire(navigationObserver.PopCalls == 0
                            && aBackend.Read() == applyingBytes && reservationBackend.Read() == applyingReservation,
                        "Covered Back popped another page or changed the uncertain operation.");
                    await UncoverAsync();
                }
            }
            // Native activation uses the same barrier as the queued mutation.
            // Change the real owner while queued, then hydrate only after the
            // gate is released and the refused callback has joined.
            if (scenario is "queued-b" or "queued-aba")
                await HydrateJournalAccountRuntimeAsync(runtime, owners, 1);
            if (scenario == "saving-reentry")
            {
                DamageReviewDispatchRequire(reenteredCancel is { IsEnabled: true } && !actionGate.IsClaimed,
                    "The joined save did not release Cancel on the current review.");
                pending = ui.BeginAsyncVoid(() => Deliver(reenteredCancel!));
                await JoinPendingAsync();
                DamageReviewDispatchRequire(navigationObserver.PopCalls == 1
                        && ReferenceEquals(navigation.CurrentPage, rootPage)
                        && navigation.Navigation.NavigationStack.SequenceEqual(new Page[] { rootPage })
                        && !actionGate.IsClaimed && alerts.Titles.Count == 0
                        && aBackend.Read() == applyingBytes && reservationBackend.Read() == applyingReservation,
                    "Released Cancel did not pop exactly once while preserving the original recovery state.");
                expectedTop = rootPage;
            }
            ui.AssertHealthy();
        }
        catch (IssuedPageUnjoinedException) { unjoined = true; throw; }
        catch (Exception error) when (error is not OutOfMemoryException) { actionFailure = error; }
        finally
        {
            if (scenario == "committed-redraw") runtime.Coordinator.Changed -= RedrawAfterSave;
            checkpointBackend?.ContinueWrite.Set();
            if (gateHeld) activation.Release();
            alerts.HoldNextInformation = null;
            dismissOutcome?.Invoke();
            if (pending is not null && !unjoined) await JoinPendingAsync();
            if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
        }

        // No canonical cold read occurs over a live appearance or Clicked task.
        var after = ReadJournalAccountRows(runtime);
        bool found = JournalAccountStore(ContactsOwnerA, runtime.Id).TryRead(out var journal, out blocker);
        string[] changed = before.Keys.Where(key => before[key].Complete != after[key].Complete).ToArray();
        Console.WriteLine("DAMAGE_REVIEW_DISPATCH_OBSERVATION " + JsonSerializer.Serialize(new
        {
            scenario, issuedOwner, liveOwner = owners.Capture(), clicks, deliveries,
            before = Summary(before), after = Summary(after), changed,
            phase = journal?.Phase.ToString(), receiptExact = journal?.Receipt?.IsExact(),
            accountOwner = journal?.Quote.Original.AccountOwner.NormalizedValue,
            reservationRetained = reservationBackend.Read().Length > 0,
            foreignJournalEmpty = bBackend.Read().Length == 0,
            pops = navigationObserver.PopCalls, navigationObserver.PopInvocations, poppedEvents,
            navigationDepth = navigation.Navigation.NavigationStack.Count, alerts.Titles,
            actionClaimed = actionGate.IsClaimed, owners.ActiveLeases,
            actionFailure = actionFailure?.ToString()
        }));
        if (actionFailure is DamageReviewDispatchProductException product) throw product;
        if (actionFailure is not null) throw new InvalidOperationException("SETUP: actual review action failed after cold observation.", actionFailure);
        DamageReviewDispatchRequire(!actionGate.IsClaimed && owners.ActiveLeases == 0,
            "A joined review left an action or account lease held.");
        DamageReviewDispatchRequire(found && journal is not null && journal.IsExact()
                && journal.Quote == quote && bBackend.Read().Length == 0,
            "Dispatch lost its original A review binding or wrote a foreign journal.");
        bool positive = scenario is "same" or "duplicate" or "feedback-start-failure" or "feedback-stop-failure" or "checkpoint-feedback";
        if (positive || privacyBackend is not null || scenario is "committed-redraw" or "committed-stack" or "committed-modal")
        {
            var expected = XDocument.Parse(originalXml);
            expected.Root!.Element("physicalcmfilled")!.Value = "3";
            string actual = new FileWorkspaceStore(runtime.StateDirectory)
                .Get(ContactsOwnerA, runtime.Id).Value!.Document.Content;
            DamageReviewDispatchRequire(changed.SequenceEqual(new[] { "a" })
                    && after["a"] is { Content: 2, Saved: 2, Filled: "3" }
                    && XDocument.Parse(actual).ToString(SaveOptions.DisableFormatting) == expected.ToString(SaveOptions.DisableFormatting),
                "The real damage save did not produce exactly one original-owner successor.");
            if (scenario is "committed-redraw" or "committed-stack" or "committed-modal")
            {
                DamageReviewDispatchRequire(journal == ReadReviewJournal() && reservationBackend.Read().Length == 0
                        && navigationObserver.PopCalls == 0 && alerts.Titles.Count == 0,
                    "The replaced render issued feedback or lost its saved receipt.");
            }
            else if (positive)
            {
                DamageReviewDispatchRequire(journal is { Phase: Sr5PlaytimeDamageTransactionPhase.Applied, Receipt: { } receipt }
                        && receipt.IsExact() && receipt.AccountOwner == ContactsOwnerA
                        && receipt.WorkspaceId == runtime.Id && receipt.ActionId == quote.ActionId
                        && receipt.ExpectedWorkspaceRevision == 1 && receipt.AppliedWorkspaceRevision == 2
                        && receipt.FilledBefore == 2 && receipt.FilledAfter == 3
                        && navigationObserver.PopCalls == 1 && reservationBackend.Read().Length == 0
                        && alerts.Titles.SequenceEqual(new[] { "Damage saved" }),
                    "Positive review did not produce exactly one A2/2 successor, applied receipt, success alert and pop.");
                expectedTop = rootPage;
            }
            else
            {
                DamageReviewDispatchRequire(journal is { Phase: Sr5PlaytimeDamageTransactionPhase.Applying, Receipt: null }
                        && journal.Quote == quote && reservationBackend.Read().Length > 0
                        && navigationObserver.PopCalls == 0 && !alerts.Titles.Contains("Damage saved"),
                    "An uncertain receipt-write failure lost its original recovery lock, claimed success or navigated.");
            }
        }
        else
        {
            DamageReviewDispatchRequire(changed.Length == 0
                    && navigationObserver.PopCalls == (scenario == "saving-reentry" ? 1 : 0) && journal!.Receipt is null
                    && !alerts.Titles.Contains("Damage saved"),
                "An old review changed a canonical partition, claimed success or issued unexpected navigation.");
            if (applyingBytes is not null)
                DamageReviewDispatchRequire(journal.Phase == Sr5PlaytimeDamageTransactionPhase.Applying
                        && aBackend.Read() == applyingBytes && reservationBackend.Read() == applyingReservation,
                    "Rejected queued review did not retain exact Applying journal/reservation for recovery.");
            else
                DamageReviewDispatchRequire(journal.Phase == Sr5PlaytimeDamageTransactionPhase.Reviewed
                        && aBackend.Read() == reviewedBytes && reservationBackend.Read() == initialReservation,
                    "Rejected pre-admission review changed durable journal/reservation state.");
        }
        Page[] expectedStack = positive || scenario == "saving-reentry" ? [rootPage]
            : scenario == "departure" ? [rootPage, page, expectedTop] : [rootPage, page];
        DamageReviewDispatchRequire(ReferenceEquals(navigation.CurrentPage, expectedTop)
                && navigation.Navigation.NavigationStack.SequenceEqual(expectedStack)
                && clicks == (scenario == "saving-reentry" ? 3
                    : scenario is "duplicate" or "private-save" or "saving-refresh" ? 2 : 1),
            "An old review replaced a newer route or did not exercise the intended callback count.");
        Require(owners.TryAcquire(owners.Capture(), out var releasedLease),
            "SETUP: live owner admission unavailable after joined review.");
        releasedLease!.Dispose();
        DamageReviewDispatchRequire(owners.ActiveLeases == 0, "Post-review owner admission leaked its lease.");

        async Task CoverAsync()
        {
            long generation = IssuedPageField<long>(page, "_appearanceGeneration");
            cover = new ContentPage { Title = "Cover without lifecycle delivery" };
            if (modalCover) await navigation.Navigation.PushModalAsync(cover, animated: false);
            else await navigation.PushAsync(cover, animated: false);
            Require(IssuedPageField<int>(page, "_subscribed") == 1
                    && IssuedPageField<long>(page, "_appearanceGeneration") == generation
                    && (modalCover ? navigation.Navigation.ModalStack.LastOrDefault() == cover
                        : navigation.CurrentPage == cover),
                "SETUP: cover must retain the actual active appearance; no lifecycle fields are synthesized.");
        }

        async Task UncoverAsync()
        {
            Page? popped = modalCover ? await navigation.Navigation.PopModalAsync(animated: false)
                : await navigation.PopAsync(animated: false);
            Require(ReferenceEquals(popped, cover) && ReferenceEquals(navigation.CurrentPage, page),
                "SETUP: the covered action displaced its covering route.");
            cover = null;
        }

        Sr5PlaytimeDamageJournal ReadReviewJournal()
            => (Sr5PlaytimeDamageJournal)typeof(Sr5PlaytimeDamageReviewPage)
                .GetField("_journal", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

        Action? ReadNavigationAvailability()
            => (Action?)typeof(Sr5PlaytimeDamageReviewPage)
                .GetField("_updateNavigationAvailability", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);

        async Task JoinPendingAsync()
        {
            Task joining = pending!;
            try { await JoinIssuedPageAsync(joining); }
            finally { if (joining.IsCompleted) pending = null; }
        }
        async Task ChangeOwnerAsync(bool aba, bool hydrate = true)
        {
            owners.Set(ContactsOwnerB);
            if (aba) owners.Set(ContactsOwnerA);
            if (hydrate) await HydrateJournalAccountRuntimeAsync(runtime, owners, 1);
            bool staleAccepted = owners.TryAcquire(issuedOwner, out var staleLease);
            staleLease?.Dispose();
            Require(owners.Capture() != issuedOwner && !staleAccepted,
                "SETUP: real B/ABA transition did not retire the original owner epoch.");
        }
        void Deliver(Button button)
        {
            int started = ui.AsyncVoidStarts;
            string delivery = "ordinary SendClicked";
            ((IButtonController)button).SendClicked();
            if (!button.IsEnabled && ui.AsyncVoidStarts == started)
            {
                // Exercise this detached/disabled Button's registered handler,
                // without enabling controls or invoking private ConfirmAsync.
                Type element = typeof(Button).Assembly.GetType("Microsoft.Maui.Controls.Internals.IButtonElement", true)!;
                element.GetMethod("PropagateUpClicked")!.Invoke(button, null);
                delivery = "adversarial registered Clicked propagation after disabled rejection";
            }
            Require(ui.AsyncVoidStarts > started, "SETUP: actual Confirm button callback never started.");
            clicks++;
            deliveries.Add(delivery);
        }
        void CheckRetiredFeedback()
        {
            Label elapsed = issuedElapsed ?? throw new InvalidOperationException("SETUP: elapsed label was not issued.");
            string prior = elapsed.Text;
            feedbackClock.Advance(300);
            feedbackTimer.FireQueued();
            DamageReviewDispatchRequire(!feedbackTimer.IsRunning && !elapsed.IsVisible && elapsed.Text == prior,
                "Retired elapsed feedback kept running, remained visible or accepted a queued tick.");
        }
        static object Summary(Dictionary<string, JournalAccountRow> rows)
            => rows.ToDictionary(pair => pair.Key, pair => new
            { pair.Value.Content, pair.Value.Saved, pair.Value.Filled, pair.Value.Digest, pair.Value.DocumentDigest });
    }

    private sealed class DamageSaveFeedbackClock : TimeProvider
    {
        public long Seconds { get; private set; }
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
        public void Advance(long seconds) => Seconds += seconds;
    }

    private sealed class DamageSaveFeedbackTimer : IDispatcherTimer
    {
        private EventHandler? _queued;
        public bool FailStart { get; init; }
        public bool FailStop { get; init; }
        public TimeSpan Interval { get; set; }
        public bool IsRepeating { get; set; }
        public bool IsRunning { get; private set; }
        public event EventHandler? Tick;
        public void Start()
        {
            _queued = Tick;
            if (FailStart) throw new InvalidOperationException("Synthetic feedback start failure.");
            IsRunning = true;
        }
        public void Stop()
        {
            IsRunning = false;
            if (FailStop) throw new InvalidOperationException("Synthetic feedback stop failure.");
        }
        public void Fire() { if (IsRunning) Tick?.Invoke(this, EventArgs.Empty); }
        public void FireQueued() => _queued?.Invoke(this, EventArgs.Empty);
    }

    // Keep the real checkpoint and journal backend; pause only the final Applied
    // write so the notification-to-journal tail remains observable on the UI pump.
    private sealed class DamageAppliedPauseBackend(ISr5CareerCheckpointBackend inner) : ISr5CareerCheckpointBackend, IDisposable
    {
        private int _appliedWrites;
        public readonly TaskCompletionSource WriteStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim ContinueWrite = new();
        public Sr5PlaytimeDamageJournal? PendingApplied { get; private set; }
        public int AppliedWrites => Volatile.Read(ref _appliedWrites);
        public bool WriteTimedOut { get; private set; }
        public string Read() => inner.Read();
        public void Write(string payload)
        {
            if (JsonSerializer.Deserialize<Sr5PlaytimeDamageJournal>(payload) is
                { Phase: Sr5PlaytimeDamageTransactionPhase.Applied } applied)
            {
                PendingApplied = applied;
                Interlocked.Increment(ref _appliedWrites);
                WriteStarted.TrySetResult();
                WriteTimedOut = !ContinueWrite.Wait(TimeSpan.FromSeconds(10));
                Require(!WriteTimedOut, "SETUP: final damage journal write was not released.");
            }
            inner.Write(payload);
        }
        public void Remove() => inner.Remove();
        public void Dispose() => ContinueWrite.Dispose();
    }

    private const string DamagePrivateSentinel = "PRIVATE-DAMAGE-SENTINEL /private/account/runner token=synthetic";

    private sealed class DamagePrivacyBackend(ISr5CareerCheckpointBackend inner) : ISr5CareerCheckpointBackend
    {
        public bool FailReads { get; set; }
        public bool FailAppliedWrites { get; set; }
        public int ReadFailures { get; private set; }
        public int WriteFailures { get; private set; }

        public string Read()
        {
            if (FailReads)
            {
                ReadFailures++;
                throw new IOException(DamagePrivateSentinel);
            }
            return inner.Read();
        }

        public void Write(string payload)
        {
            if (FailAppliedWrites && JsonSerializer.Deserialize<Sr5PlaytimeDamageJournal>(payload)?.Phase
                == Sr5PlaytimeDamageTransactionPhase.Applied)
            {
                WriteFailures++;
                throw new IOException(DamagePrivateSentinel);
            }
            inner.Write(payload);
        }

        public void Remove() => inner.Remove();
    }

    private static async Task CheckDamagePrivateLoadAsync(NativeRewardRuntime runtime,
        Sr5PlaytimeDamageJournalStore store, DamagePrivacyBackend backend)
    {
        CultureInfo prior = CultureInfo.CurrentUICulture;
        int failuresBefore = backend.ReadFailures;
        backend.FailReads = true;
        try
        {
            foreach (string language in new[] { "en", "de", "es" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                var wizard = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                    JournalAccountTrack, runtime.Id, store);
                // The existing joined load harness runs the real asynchronous
                // ReadLatest/store/render path, with no mutation or model substitute.
                await DamageJournalLoadAsync(wizard);
                Label unavailable = IssuedElements(wizard).OfType<Label>().Single(label =>
                    label.AutomationId == "sr5-playtime-damage-physical-unavailable");
                string expected = PhoneStrings.Get("PlaytimeDamageLoadFailed", "Missing damage loading copy");
                DamageReviewDispatchRequire(Sr5PlaytimeDamageWizardPage.JournalNotice(DamagePrivateSentinel) == expected
                        && Sr5PlaytimeDamageWizardPage.JournalNotice(DamagePrivateSentinel, saveResultUnconfirmed: true)
                            == Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice(),
                    "An unrecognized journal failure reached the damage UI.");
                DamageReviewDispatchRequire(expected != "Missing damage loading copy"
                        && unavailable.Text == expected
                        && !IssuedElements(wizard).OfType<Picker>().Any()
                        && !IssuedElements(wizard).OfType<Label>().Any(label =>
                            label.Text?.Contains(DamagePrivateSentinel, StringComparison.Ordinal) == true),
                    "The real failed history load exposed private details, offered editing or lost localized loading guidance: " + language);
            }
            DamageReviewDispatchRequire(backend.ReadFailures == failuresBefore + 3,
                "The loading privacy checks did not exercise the private backend failure in each language.");
        }
        finally
        {
            backend.FailReads = false;
            CultureInfo.CurrentUICulture = prior;
        }
    }

    private static void CheckDamagePrivateReviewTranslations(Sr5PlaytimeDamageReviewPage page)
    {
        CultureInfo prior = CultureInfo.CurrentUICulture;
        try
        {
            foreach (string language in new[] { "en", "de", "es" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                typeof(Sr5PlaytimeDamageReviewPage).GetMethod("Refresh",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);
                string expected = PhoneStrings.Get("PlaytimeDamageSaveUnconfirmed", "Missing damage recovery copy");
                DamageReviewDispatchRequire(expected != "Missing damage recovery copy"
                        && IssuedElements(page).OfType<Label>().Single(label =>
                            label.AutomationId == "sr5-playtime-damage-review-identity").Text == expected
                        && !IssuedElements(page).OfType<Button>().Single(button =>
                            button.AutomationId == "sr5-playtime-damage-physical-confirm").IsEnabled
                        && !IssuedElements(page).OfType<Label>().Any(label =>
                            label.Text?.Contains(DamagePrivateSentinel, StringComparison.Ordinal) == true),
                    "An uncertain save lost localized recovery guidance or offered replay: " + language);
            }
        }
        finally { CultureInfo.CurrentUICulture = prior; }
    }

    private static async Task PreflightDamageReviewNavigationAsync()
    {
        // Presentation-only: no workspace, journal, owner, or product callback.
        foreach (string entry in new[] { "page-default", "page-bool", "observer-default" })
        {
            var root = new ContentPage();
            var probe = new ContentPage();
            var navigation = new NavigationPage(root);
            await navigation.PushAsync(probe, animated: false);
            var window = new Window(navigation);
            var proxy = (NavigationProxy)probe.Navigation;
            INavigation prior = proxy.Inner;
            using (var observer = new DamageReviewNavigationObserver(probe))
            {
                Require(observer.PopCalls == 0 && ReferenceEquals(probe.Window, window)
                        && navigation.Navigation.NavigationStack.SequenceEqual(new[] { root, probe }),
                    "SETUP: navigation observer preflight lacks the genuine two-page stack.");
                Task<Page> pending = entry switch
                {
                    "page-default" => probe.Navigation.PopAsync(),
                    "page-bool" => probe.Navigation.PopAsync(animated: false),
                    _ => ((INavigation)observer).PopAsync()
                };
                Require(observer.PopCalls == 1,
                    "SETUP: actual PopAsync admission was not recorded exactly once.");
                Page popped = await pending;
                Require(ReferenceEquals(popped, probe) && observer.PopCalls == 1
                        && ReferenceEquals(navigation.CurrentPage, root)
                        && navigation.Navigation.NavigationStack.SequenceEqual(new[] { root }),
                    "SETUP: recorded PopAsync did not forward to the actual navigation stack.");
            }
            Require(ReferenceEquals(proxy.Inner, prior),
                "SETUP: navigation observer did not restore its prior implementation.");
        }
        Console.WriteLine("DAMAGE_REVIEW_NAVIGATION_PREFLIGHT PASS actual delegated PopAsync; presentation-only, not a product case");
    }

    private sealed class DamageReviewNavigationObserver : INavigation, IDisposable
    {
        // MAUI 10.0.20 NavigationPage.SendHandlerUpdateAsync changes the stack
        // before its no-handler return, but raises Popped only after that return.
        // https://github.com/dotnet/maui/blob/10.0.20/src/Controls/src/Core/NavigationPage/NavigationPage.cs#L581-L645
        // Count the page's actual admission before forwarding; never infer calls
        // from stack shape and never replace the prior navigation's behavior.
        private readonly NavigationProxy _proxy;
        private readonly INavigation _prior;
        private readonly List<string> _popInvocations = [];
        public DamageReviewNavigationObserver(Page page)
        {
            _proxy = page.Navigation as NavigationProxy
                ?? throw new InvalidOperationException("SETUP: page navigation is not the expected MAUI proxy.");
            _prior = _proxy.Inner
                ?? throw new InvalidOperationException("SETUP: page has no actual prior navigation implementation.");
            try { _proxy.Inner = this; }
            catch { _proxy.Inner = _prior; throw; }
        }
        public void Dispose() => _proxy.Inner = _prior;
        public int PopCalls => _popInvocations.Count;
        public IReadOnlyList<string> PopInvocations => _popInvocations;
        public IReadOnlyList<Page> NavigationStack => _prior.NavigationStack;
        public IReadOnlyList<Page> ModalStack => _prior.ModalStack;
        public Task<Page> PopAsync()
        {
            _popInvocations.Add("PopAsync()");
            return _prior.PopAsync();
        }
        public Task<Page> PopAsync(bool animated)
        {
            _popInvocations.Add($"PopAsync({animated})");
            return _prior.PopAsync(animated);
        }
        public void InsertPageBefore(Page value, Page before) => _prior.InsertPageBefore(value, before);
        public Task<Page> PopModalAsync() => _prior.PopModalAsync();
        public Task<Page> PopModalAsync(bool animated) => _prior.PopModalAsync(animated);
        public Task PopToRootAsync() => _prior.PopToRootAsync();
        public Task PopToRootAsync(bool animated) => _prior.PopToRootAsync(animated);
        public Task PushAsync(Page value) => _prior.PushAsync(value);
        public Task PushAsync(Page value, bool animated) => _prior.PushAsync(value, animated);
        public Task PushModalAsync(Page value) => _prior.PushModalAsync(value);
        public Task PushModalAsync(Page value, bool animated) => _prior.PushModalAsync(value, animated);
        public void RemovePage(Page value) => _prior.RemovePage(value);
    }

    private sealed class DamageReviewDispatchProductException(string message) : Exception(message);
    private static void DamageReviewDispatchRequire([DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition) throw new DamageReviewDispatchProductException(message);
    }
}
