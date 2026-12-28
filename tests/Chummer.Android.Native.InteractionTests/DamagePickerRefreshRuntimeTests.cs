using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunDamagePickerRefresh10813Async(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            // Use the real, isolated offline account service. The strict page
            // proxy deliberately rejects Snapshot reads in normal activation.
            using var account = new ActualAccountFixture();
            var owners = new ControlledLinkedOwner();
            owners.Set(ContactsOwnerA);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                accountService: account.Account, retainedRuleSources: true);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await SeedJournalAccountRuntimeAsync(runtime, owners, contentRoot);
            var state = runtime.Coordinator.State;
            var originalRows = ReadJournalAccountRows(runtime);
            Console.WriteLine("DAMAGE_PICKER_SETUP " + System.Text.Json.JsonSerializer.Serialize(new
            {
                workspace = state.WorkspaceId == runtime.Id,
                active = state.Session.ActiveWorkspaceId == runtime.Id,
                displayOwner = state.DisplayOwnerContext == owners.Capture(),
                sessionOwner = state.Session.OwnerContext == owners.Capture(),
                shellOwner = runtime.Shell.State.OwnerContext == owners.Capture(),
                state.ContentRevision, state.SavedRevision,
                editable = state.ActiveConditionMonitor?.CareerEditable,
                offline = !account.Account.Snapshot.IsLinked && account.Requests == 0
            }));
            var original = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
            var store = JournalAccountStore(ContactsOwnerA, runtime.Id);
            await CheckDamagePresentationAdmission10813Async(runtime, owners, state, store);
            await CheckDamagePresentationReceipt10813Async(runtime, owners, state, store);
            var page = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                WorkspaceConditionMonitorTrack.Physical, runtime.Id, store);

            Require(await DamagePickerCountAdmissions10813Async(page, owners) == 2,
                "Damage entry must use one journal lease and one fresh presentation lease.");
            var picker = DamagePickerControl10813(page, "physical");
            Require(picker.SelectedIndex == 2, "SETUP: expected two saved physical boxes.");
            picker.SelectedIndex = 7;
            DamagePickerRefresh10813(page);
            var refreshed = DamagePickerControl10813(page, "physical");
            Require(refreshed.SelectedIndex == 7,
                "REGRESSION: ordinary Refresh lost unsaved physical box selection (7 -> "
                + refreshed.SelectedIndex + ").");
            Require(!ReferenceEquals(picker, refreshed), "SETUP: production control was not reconstructed.");
            picker.SelectedIndex = 9;
            DamagePickerRefresh10813(page);
            Require(DamagePickerControl10813(page, "physical").SelectedIndex == 7,
                "A removed picker's delayed callback changed the live selection.");
            await DamagePickerLoad10813(page);
            Require(DamagePickerControl10813(page, "physical").SelectedIndex == 7,
                "Same-context appearance/loading refresh lost the draft.");
            Require(refreshed.MinimumHeightRequest >= 48 && refreshed.MinimumWidthRequest >= 48,
                "The real damage picker is smaller than a 48dp accessible target.");
            Require(!string.IsNullOrWhiteSpace(SemanticProperties.GetDescription(refreshed)),
                "The real damage picker has no accessible label.");
            RequireSameRewardDocument(original,
                new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!);
            Require(!store.TryRead(out var untouched, out var emptyBlocker) && untouched is null
                    && string.IsNullOrEmpty(emptyBlocker),
                "Selecting/refreshing boxes unexpectedly wrote a damage journal.");
            Console.WriteLine("PASS actual physical picker: same-context Refresh/loading retains 7; detached callbacks ignored; 48dp label; no save/journal.");

            // A fresh ordinary page for the other immutable track must use its own saved count.
            var stun = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                WorkspaceConditionMonitorTrack.Stun, runtime.Id,
                Sr5PlaytimeDamageJournalStore.CreateDefault(ContactsOwnerA,
                    WorkspaceConditionMonitorTrack.Stun, runtime.Id));
            await DamagePickerLoad10813(stun);
            var stunPicker = DamagePickerControl10813(stun, "stun");
            Require(stunPicker.SelectedIndex == 4, "Physical draft leaked to Stun.");
            stunPicker.SelectedIndex = 6;
            DamagePickerRefresh10813(stun);
            Require(DamagePickerControl10813(stun, "stun").SelectedIndex == 6
                    && DamagePickerControl10813(page, "physical").SelectedIndex == 7,
                "Track-local selections were lost or mixed.");

            // Change the real presenter's exposed frame, then use the ordinary load/refresh path.
            DamagePickerSetFrame10813(runtime, DamagePickerFrameRevision10813(state, 2, 2));
            await DamagePickerLoad10813(page);
            Require(DamagePickerControl10813(page, "physical").SelectedIndex == 2,
                "A new saved revision inherited the previous revision's draft.");
            DamagePickerControl10813(page, "physical").SelectedIndex = 8;
            DamagePickerSetFrame10813(runtime, state with { WorkspaceId = new CharacterWorkspaceId("different-runner-10813") });
            DamagePickerRefresh10813(page);
            Require(!DamagePickerElements10813(page).OfType<Picker>().Any()
                    && DamagePickerElements10813(page).OfType<Label>().Any(label =>
                        label.AutomationId == "sr5-playtime-damage-physical-unavailable"),
                "Refreshing after switching runners must hide the previous track immediately.");
            await DamagePickerLoad10813(page);
            Require(!DamagePickerElements10813(page).OfType<Picker>().Any(),
                "A different workspace exposes the original runner's picker.");
            DamagePickerSetFrame10813(runtime, state);
            await DamagePickerLoad10813(page);
            Require(DamagePickerControl10813(page, "physical").SelectedIndex == 2,
                "Returning from a different workspace resurrected a discarded draft.");

            DamagePickerControl10813(page, "physical").SelectedIndex = 8;
            DamagePickerSetFrame10813(runtime, DamagePickerFrameRevision10813(state, 2, 1));
            await DamagePickerLoad10813(page);
            DamagePickerSetFrame10813(runtime, state);
            await DamagePickerLoad10813(page);
            Require(DamagePickerControl10813(page, "physical").SelectedIndex == 2,
                "An unavailable/dirty snapshot retained a draft for later adoption.");
            Console.WriteLine("PASS actual production refresh: track isolation and reset after revision/workspace/unavailable snapshot changes.");

            DamagePickerControl10813(page, "physical").SelectedIndex = 7;
            owners.Set(ContactsOwnerB);
            await DamagePickerLoad10813(page);
            Require(!DamagePickerElements10813(page).OfType<Picker>().Any(),
                "An old page exposed its draft under a different owner.");
            owners.Set(ContactsOwnerA);
            await HydrateJournalAccountRuntimeAsync(runtime, owners, 1);
            await DamagePickerLoad10813(page);
            Require(!DamagePickerElements10813(page).OfType<Picker>().Any(),
                "An old page survived a changed owner epoch (A -> B -> A).");
            var fresh = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                WorkspaceConditionMonitorTrack.Physical, runtime.Id, store);
            await DamagePickerLoad10813(fresh);
            Require(DamagePickerControl10813(fresh, "physical").SelectedIndex == 2,
                "A new original-owner page adopted the old epoch's draft.");
            Console.WriteLine("PASS original owner/epoch fencing: B and A-B-A cannot reuse the old page; fresh page starts saved.");

            var snapshot = Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(
                runtime.Coordinator, owners.Capture(), runtime.Id, WorkspaceConditionMonitorTrack.Physical)!;
            Require(Sr5PlaytimeDamageIntegrity.TryQuote(snapshot, 7, Guid.NewGuid(), out var quote)
                    && store.TryWriteReview(quote, Guid.NewGuid(), out var review, out _),
                "SETUP: damage review unavailable.");
            store.TryRead(out var reviewed, out _);
            var reviewPage = new Sr5PlaytimeDamageReviewPage(runtime.Coordinator, store, reviewed!);
            DamagePickerRefresh10813(reviewPage);
            var labels = DamagePickerElements10813(reviewPage).OfType<Label>().ToArray();
            Require(labels.Any(l => l.Text == Sr5PlaytimeDamageWizardPage.Detail(quote)),
                "Review no longer shows the user-relevant before/after box change.");
            Require(labels.Any(l => l.AutomationId == "sr5-playtime-damage-review-identity"),
                "Review identity automation anchor was removed.");
            foreach (var p in new ContentPage[] { fresh, reviewPage })
            {
                var copy = string.Join("\n", DamagePickerElements10813(p).OfType<Label>().Select(l => l.Text));
                Require(!copy.Contains(runtime.Id.Value, StringComparison.Ordinal)
                        && !copy.Contains("durable", StringComparison.OrdinalIgnoreCase)
                        && !copy.Contains("Playtime leaf", StringComparison.OrdinalIgnoreCase)
                        && !copy.Contains("Digest-bound", StringComparison.OrdinalIgnoreCase)
                        && !copy.Contains(quote.ActionId.ToString(), StringComparison.OrdinalIgnoreCase),
                    "Initial/review screen still exposes implementation details.");
            }
            Console.WriteLine("PASS initial/review copy: before/after preserved, automation identity retained, implementation prose removed.");
            var staleLoad = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                WorkspaceConditionMonitorTrack.Physical, runtime.Id, store);
            await DamagePickerLoadAcrossBoundary10813Async(staleLoad, () =>
            {
                owners.Set(ContactsOwnerB);
                owners.Set(ContactsOwnerA);
            });
            Require(!DamagePickerElements10813(staleLoad).OfType<Picker>().Any(),
                "A prepared journal survived an owner A-B-A change before display admission.");
            owners.Set(ContactsOwnerB);
            DamagePickerRefresh10813(fresh);
            DamagePickerRefresh10813(reviewPage);
            Require(!DamagePickerElements10813(fresh).OfType<Picker>().Any()
                    && !DamagePickerElements10813(reviewPage).OfType<Label>().Any(label =>
                        label.Text == Sr5PlaytimeDamageWizardPage.Detail(quote))
                    && DamagePickerElements10813(reviewPage).OfType<Label>().Any(label =>
                        label.AutomationId == "sr5-playtime-damage-review-stale")
                    && !DamagePickerElements10813(reviewPage).OfType<Button>().Single(button =>
                        button.AutomationId == "sr5-playtime-damage-physical-confirm").IsEnabled,
                "An account switch must clear the previous runner's picker and quoted box counts.");
            Require(store.TryRead(out var retained, out _) && retained == reviewed,
                "Refreshing the display changed the saved review.");
            var finalRows = ReadJournalAccountRows(runtime);
            Require(originalRows.All(pair => finalRows[pair.Key].Complete == pair.Value.Complete),
                "Refreshing or changing owner/epoch changed a retained account row.");
            Require(!account.Account.Snapshot.IsLinked && account.Requests == 0,
                "The synthetic offline runner unexpectedly contacted account transport.");
            Console.WriteLine("PASS changing runner or account clears the previous damage display and preserves the review.");
        });
        await ui.RunAsync(() => CheckDamageIdleApplyingRead10813Async(contentRoot));
        ui.AssertHealthy();
    }

    private static async Task CheckDamagePresentationAdmission10813Async(NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, CharacterOverviewState frame, Sr5PlaytimeDamageJournalStore store)
    {
        var monitor = frame.ActiveConditionMonitor!;
        CharacterOverviewState[] changedFrames =
        [
            DamagePickerFrameRevision10813(frame, frame.ContentRevision + 1, frame.SavedRevision + 1),
            DamagePickerFrameRevision10813(frame, frame.ContentRevision + 1, frame.SavedRevision),
            frame with { WorkspaceId = new CharacterWorkspaceId("different-damage-presentation") },
            frame with { ActiveConditionMonitor = monitor with { CareerEditable = false } },
            frame with { ActiveConditionMonitor = monitor with
                { SourceDerivedEditAvailable = true, SourceAuthorityDigest = new string('a', 64) } }
        ];
        foreach (var changed in changedFrames)
        {
            var page = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                WorkspaceConditionMonitorTrack.Physical, runtime.Id, store);
            try
            {
                await DamagePickerLoadAcrossBoundary10813Async(page, () => DamagePickerSetFrame10813(runtime, changed));
                Require(!DamagePickerElements10813(page).OfType<Picker>().Any(),
                    "A prepared journal rendered after its runner/revision/source became stale.");
            }
            finally { DamagePickerSetFrame10813(runtime, frame); }
            DamagePickerRefresh10813(page);
            Require(!DamagePickerElements10813(page).OfType<Picker>().Any(),
                "A later render reused a refused load after the original frame returned.");
            Require(await DamagePickerCountAdmissions10813Async(page, owners) == 2
                && DamagePickerControl10813(page, "physical").SelectedIndex == 2,
                "A fresh load did not independently admit the original saved track.");
        }
        var departed = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
            WorkspaceConditionMonitorTrack.Physical, runtime.Id, store);
        await DamagePickerLoadAcrossBoundary10813Async(departed, () =>
        {
            var generation = typeof(NativePageBase).GetField("_appearanceGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!;
            generation.SetValue(departed, (long)generation.GetValue(departed)! + 1);
        });
        Require(!DamagePickerElements10813(departed).OfType<Picker>().Any(),
            "A prepared journal was displayed by a different appearance.");
        Console.WriteLine("PASS damage presentation: one fresh admission; changed revision/workspace/source/appearance refuses pending display.");
    }

    private static async Task CheckDamagePresentationReceipt10813Async(NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, CharacterOverviewState frame, Sr5PlaytimeDamageJournalStore store)
    {
        var original = Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(runtime.Coordinator,
            owners.Capture(), runtime.Id, WorkspaceConditionMonitorTrack.Physical)!;
        Require(Sr5PlaytimeDamageIntegrity.TryQuote(original, original.Filled + 1, Guid.NewGuid(), out var quote),
            "SETUP: receipt presentation quote unavailable.");
        Require(store.TryWriteReview(quote, Guid.NewGuid(), out var reviewed, out var blocker), "SETUP: " + blocker);
        Require(store.TryBeginApplying(reviewed, out var applying, out blocker), "SETUP: " + blocker);
        var backend = JournalAccountBackend(ContactsOwnerA, runtime.Id);
        string pendingBytes = backend.Read();
        var pending = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
            WorkspaceConditionMonitorTrack.Physical, runtime.Id, store);
        // Keep a genuine execution lease, without dispatching a mutation. An
        // unchanged display cannot turn this unresolved intent into a retry.
        using (await store.AcquireApplyingLeaseAsync(applying, CancellationToken.None))
        {
            Require(await DamagePickerCountAdmissions10813Async(pending, owners) == 2,
                "Pending damage presentation repeated its fresh admission.");
            Require(backend.Read() == pendingBytes
                && !DamagePickerElements10813(pending).OfType<Picker>().Any()
                && DamagePickerElements10813(pending).Any(element =>
                    element.AutomationId == "sr5-playtime-damage-physical-applying-conflict"),
                "An unresolved damage intent was changed or exposed a retry picker.");
        }
        var monitor = frame.ActiveConditionMonitor!;
        var successor = DamagePickerFrameRevision10813(frame, frame.ContentRevision + 1, frame.SavedRevision + 1)
            with { ActiveConditionMonitor = monitor with { Tracks = monitor.Tracks.Select(track =>
                track.Track == WorkspaceConditionMonitorTrack.Physical ? track with { Filled = quote.FilledAfter } : track).ToArray() } };
        // Only the presenter fixture changes here; production journal recovery
        // must independently verify the exact successor and persist its receipt.
        try
        {
            DamagePickerSetFrame10813(runtime, successor);
            Require(await DamagePickerCountAdmissions10813Async(pending, owners) == 2,
                "Recovered receipt presentation repeated its fresh admission.");
            Require(store.TryRead(out var applied, out blocker)
                && applied is { Phase: Sr5PlaytimeDamageTransactionPhase.Applied, Receipt: { } }
                && applied.IsExact() && applied.Receipt.IsExact()
                && applied.Receipt.FilledBefore == original.Filled && applied.Receipt.FilledAfter == quote.FilledAfter
                && applied.Receipt.AppliedWorkspaceRevision == successor.SavedRevision,
                "The interrupted intent did not recover its exact successor receipt: " + blocker);
            string receiptBytes = backend.Read();
            var reopened = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                WorkspaceConditionMonitorTrack.Physical, runtime.Id, store);
            Require(await DamagePickerCountAdmissions10813Async(reopened, owners) == 2,
                "Receipt reopen must use one journal lease and one fresh display lease.");
            Require(backend.Read() == receiptBytes
                && DamagePickerElements10813(reopened).Count(element =>
                    element.AutomationId == "sr5-playtime-damage-physical-receipt") == 1
                && !DamagePickerElements10813(reopened).OfType<Picker>().Any(),
                "Receipt reopen changed journal bytes, duplicated the saved card or exposed a retry.");
            int refreshAdmissions = 0;
            owners.AfterAcquire = () => Interlocked.Increment(ref refreshAdmissions);
            try { DamagePickerRefresh10813(reopened); }
            finally { owners.AfterAcquire = null; }
            Require(refreshAdmissions == 1 && backend.Read() == receiptBytes,
                "A later receipt render reused prior admission or changed the journal.");
            Require(store.TryClearApplied(applied!, out blocker), "SETUP cleanup: " + blocker);
        }
        finally { DamagePickerSetFrame10813(runtime, frame); }
        Require(owners.ActiveLeases == 0, "Damage presentation leaked an owner lease.");
        Console.WriteLine("PASS damage presentation: pending intent stays blocked; exact receipt recovers and reopens once without replay.");
    }

    private static async Task CheckDamageIdleApplyingRead10813Async(string contentRoot)
    {
        foreach (string scenario in new[] { "unchanged", "owner-aba", "appearance" })
        {
            using var account = new ActualAccountFixture();
            var owners = new ControlledLinkedOwner();
            owners.Set(ContactsOwnerA);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                accountService: account.Account, retainedRuleSources: true);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await SeedJournalAccountRuntimeAsync(runtime, owners, contentRoot);
            var original = Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(runtime.Coordinator,
                owners.Capture(), runtime.Id, WorkspaceConditionMonitorTrack.Physical)!;
            var journalBackend = new MemoryBackend();
            var reservationBackend = new MemoryBackend();
            var store = new Sr5PlaytimeDamageJournalStore(journalBackend,
                new Sr5CareerMutationOwnerStore(reservationBackend), ContactsOwnerA, runtime.Id,
                WorkspaceConditionMonitorTrack.Physical);
            Require(Sr5PlaytimeDamageIntegrity.TryQuote(original, original.Filled + 1, Guid.NewGuid(), out var quote),
                "SETUP: idle damage recovery quote unavailable.");
            Require(store.TryWriteReview(quote, Guid.NewGuid(), out var reviewed, out var blocker), "SETUP: " + blocker);
            Require(store.TryBeginApplying(reviewed, out var applying, out blocker), "SETUP: " + blocker);
            string applyingBytes = journalBackend.Read(), reservationBytes = reservationBackend.Read();
            int journalChanges = 0, reservationChanges = 0;
            journalBackend.BeforeWrite = journalBackend.BeforeRemove = () => Interlocked.Increment(ref journalChanges);
            reservationBackend.BeforeWrite = reservationBackend.BeforeRemove = () => Interlocked.Increment(ref reservationChanges);
            var before = ReadJournalAccountRows(runtime);
            var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
            var page = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                WorkspaceConditionMonitorTrack.Physical, runtime.Id, store);
            var client = DispatchProxy.Create<IAfterRunCalendarProjectionClient, AfterRunCalendarProjectionProxy>();
            var read = (AfterRunCalendarProjectionProxy)(object)client;
            read.Inner = runtime.Client;
            var presenter = DispatchProxy.Create<ICorrectionPresenterProbe, CorrectionPresenterProbe>();
            var writes = (CorrectionPresenterProbe)presenter;
            writes.Inner = runtime.Presenter;
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var clientField = typeof(RunnerSessionCoordinator).GetField("_client", fields)!;
            var presenterField = typeof(RunnerSessionCoordinator).GetField("_presenter", fields)!;
            object priorClient = clientField.GetValue(runtime.Coordinator)!;
            object priorPresenter = presenterField.GetValue(runtime.Coordinator)!;
            Task? loading = null;
            try
            {
                clientField.SetValue(runtime.Coordinator, client);
                presenterField.SetValue(runtime.Coordinator, presenter);
                Require(Sr5CareerMutationOwnerStore.CaptureIdleExecutionGeneration() is not null,
                    "SETUP: idle recovery must not hold an execution lease.");
                loading = DamagePickerLoad10813(page);
                await Task.WhenAny(read.ReadCompleted.Task, loading).WaitAsync(TimeSpan.FromSeconds(10));
                Require(read.ReadCompleted.Task.IsCompletedSuccessfully && !loading.IsCompleted,
                    "SETUP: idle Applying load did not await the actual authority response.");
                var response = await read.ReadCompleted.Task;
                Require(response.Success && response.Value is { } document && document.Id == runtime.Id
                    && document.ContentRevision == original.WorkspaceRevision && document.SavedRevision == original.SavedRevision
                    && document.Document.Content == saved.Document.Content,
                    "SETUP: delayed authority response did not contain the exact synthetic saved runner.");
                Require(owners.ActiveLeases == 0 && Sr5CareerMutationOwnerStore.CaptureIdleExecutionGeneration() is not null
                    && journalBackend.Read() == applyingBytes && reservationBackend.Read() == reservationBytes
                    && journalChanges == 0 && reservationChanges == 0
                    && !DamagePickerElements10813(page).OfType<Picker>().Any(),
                    "Idle authority read held a lease, changed the intent or offered a premature retry.");
                // Pause after the real local read, before its response reaches
                // recovery. No presenter successor or completed preparation is injected.
                if (scenario == "owner-aba")
                {
                    owners.Set(ContactsOwnerB);
                    owners.Set(ContactsOwnerA);
                }
                else if (scenario == "appearance")
                {
                    var generation = typeof(NativePageBase).GetField("_appearanceGeneration", fields)!;
                    generation.SetValue(page, (long)generation.GetValue(page)! + 1);
                }
                read.Release.TrySetResult();
                await loading.WaitAsync(TimeSpan.FromSeconds(10));
                if (scenario == "unchanged")
                {
                    Require(reservationBackend.Read().Length == 0 && journalChanges == 1 && reservationChanges == 1
                        && store.TryRead(out var recovered, out blocker)
                        && recovered is { Phase: Sr5PlaytimeDamageTransactionPhase.Reviewed, Receipt: null }
                        && recovered.IsExact() && recovered.Quote == applying.Quote && recovered.Version == applying.Version + 1,
                        "Unchanged idle authority did not return the exact intent to review once: " + blocker);
                    Require(DamagePickerControl10813(page, "physical").SelectedIndex == original.Filled
                        && DamagePickerElements10813(page).Count(element =>
                            element.AutomationId == "sr5-playtime-damage-physical-resume") == 1,
                        "Recovered review did not display the original saved count and one resume choice.");
                    string reviewBytes = journalBackend.Read();
                    var reopened = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                        WorkspaceConditionMonitorTrack.Physical, runtime.Id, store);
                    await DamagePickerLoad10813(reopened);
                    Require(journalBackend.Read() == reviewBytes && reservationBackend.Read().Length == 0,
                        "Reopening an idle recovered review rewrote its journal or reservation.");
                }
                else
                {
                    Require(journalBackend.Read() == applyingBytes && reservationBackend.Read() == reservationBytes
                        && journalChanges == 0 && reservationChanges == 0,
                        "A late authority response changed the intent after " + scenario + ".");
                    Require(JournalAccountField<Sr5PlaytimeDamageSnapshot>(page, "_snapshot") is null
                        && JournalAccountField<Sr5PlaytimeDamageJournal>(page, "_journal") is null
                        && !DamagePickerElements10813(page).OfType<Picker>().Any()
                        && !DamagePickerElements10813(page).Any(element => element.AutomationId is
                            "sr5-playtime-damage-physical-resume" or "sr5-playtime-damage-physical-receipt"),
                        "A late authority response exposed stale damage after " + scenario + ".");
                }
                string finalJournal = journalBackend.Read(), finalReservation = reservationBackend.Read();
                DamagePickerRefresh10813(page);
                DamagePickerRefresh10813(page);
                var after = ReadJournalAccountRows(runtime);
                Require(journalBackend.Read() == finalJournal && reservationBackend.Read() == finalReservation
                    && journalChanges == (scenario == "unchanged" ? 1 : 0)
                    && reservationChanges == (scenario == "unchanged" ? 1 : 0)
                    && writes.Applies == 0 && writes.Saves == 0
                    && before.All(pair => after[pair.Key].Complete == pair.Value.Complete)
                    && (scenario == "unchanged" || (JournalAccountField<Sr5PlaytimeDamageSnapshot>(page, "_snapshot") is null
                        && !DamagePickerElements10813(page).OfType<Picker>().Any()))
                    && owners.ActiveLeases == 0 && !account.Account.Snapshot.IsLinked && account.Requests == 0,
                    "Idle recovery/repeated rendering replayed damage, changed saved bytes or accessed transport: " + scenario);
                Console.WriteLine("PASS idle Applying authority response: " + scenario + "; no mutation/save replay.");
            }
            finally
            {
                read.Release.TrySetResult();
                try { if (loading is not null) await loading.WaitAsync(TimeSpan.FromSeconds(10)); }
                finally
                {
                    clientField.SetValue(runtime.Coordinator, priorClient);
                    presenterField.SetValue(runtime.Coordinator, priorPresenter);
                }
            }
        }
    }

    private static async Task<int> DamagePickerCountAdmissions10813Async(
        Sr5PlaytimeDamageWizardPage page, ControlledLinkedOwner owners)
    {
        int admissions = 0;
        owners.AfterAcquire = () => Interlocked.Increment(ref admissions);
        try { await DamagePickerLoad10813(page); }
        finally { owners.AfterAcquire = null; }
        return admissions;
    }

    private static async Task DamagePickerLoadAcrossBoundary10813Async(Sr5PlaytimeDamageWizardPage page, Action beforeRender)
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var generation = typeof(NativePageBase).GetField("_appearanceGeneration", fields)!;
        var subscribed = typeof(NativePageBase).GetField("_subscribed", fields)!;
        object priorGeneration = generation.GetValue(page)!;
        object priorSubscribed = subscribed.GetValue(page)!;
        generation.SetValue(page, Math.Max(1L, (long)priorGeneration));
        subscribed.SetValue(page, 1);
        try
        {
            await (Task)typeof(Sr5PlaytimeDamageWizardPage).GetMethod("PrepareForAppearanceRefreshAsync", fields)!
                .Invoke(page, [CancellationToken.None])!;
            beforeRender();
            DamagePickerRefresh10813(page);
        }
        finally
        {
            generation.SetValue(page, priorGeneration);
            subscribed.SetValue(page, priorSubscribed);
        }
    }

    private static Task DamagePickerLoad10813(Sr5PlaytimeDamageWizardPage page)
        => DamageJournalLoadAsync(page);

    private static void DamagePickerRefresh10813(ContentPage page)
        => page.GetType().GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);

    private static void DamagePickerSetFrame10813(NativeRewardRuntime runtime, CharacterOverviewState frame)
        => typeof(CharacterOverviewPresenter).GetProperty("State")!.SetValue(runtime.Presenter, frame);

    private static CharacterOverviewState DamagePickerFrameRevision10813(
        CharacterOverviewState frame, long content, long saved)
        => frame with
        {
            Session = frame.Session with
            {
                OpenWorkspaces = frame.Session.OpenWorkspaces.Select(w => w.Id == frame.WorkspaceId
                    ? w with { ContentRevision = content, SavedRevision = saved }
                    : w).ToArray()
            }
        };

    private static Picker DamagePickerControl10813(ContentPage page, string track)
        => DamagePickerElements10813(page).OfType<Picker>()
            .Single(p => p.AutomationId == $"sr5-playtime-damage-{track}-filled");

    private static IEnumerable<Element> DamagePickerElements10813(Element root)
    {
        yield return root;
        if (root is Microsoft.Maui.IVisualTreeElement tree)
            foreach (var child in tree.GetVisualChildren().OfType<Element>())
                foreach (var element in DamagePickerElements10813(child)) yield return element;
    }
}
