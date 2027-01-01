using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

// Real local Core writes and cold partition reads. The controlled owner and
// Changed subscriber model interruption timing, not deployed account authority.
internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunDamageSaveReceiptCasesAsync(string contentRoot)
    {
        int passed = 0;
        foreach (string scenario in new[] { "same", "saved-notification-throws", "switch-after-mutation", "switch-after-save" })
        {
            try
            {
                await RunDamageSaveReceiptCaseAsync(contentRoot, scenario);
                passed++;
                Console.WriteLine("PASS actual damage save receipt: " + scenario);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Console.WriteLine("FAIL actual damage save receipt: " + scenario + ": " + error);
                Console.WriteLine($"DAMAGE_SAVE_RECEIPT_SUMMARY total=4 passed={passed} failed=1 notRun={3 - passed}");
                throw; // A setup failure or unjoined operation cannot become later green coverage.
            }
        }
        Console.WriteLine("DAMAGE_SAVE_RECEIPT_SUMMARY total=4 passed=4 failed=0 notRun=0");
        await RunDamageCheckpointRefreshCasesAsync(contentRoot);
        await RunDamageLostCheckpointRecoveryAsync(contentRoot);
    }

    private static async Task RunDamageLostCheckpointRecoveryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var owners = new ControlledLinkedOwner();
            owners.Set(ContactsOwnerA);
            var admission = new DamageNonblockingOwner(owners);
            await using var runtime = new NativeRewardRuntime(contentRoot,
                linkedOwners: admission, retainedRuleSources: true);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await SeedJournalAccountRuntimeAsync(runtime, owners, contentRoot);
            var original = runtime.Coordinator.State;
            var owner = owners.Capture();
            var before = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), runtime.Id);
            var initial = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
            var store = JournalAccountStore(ContactsOwnerA, runtime.Id);
            var journalBackend = JournalAccountBackend(ContactsOwnerA, runtime.Id);
            var reservationBackend = new PreferencesSr5CareerMutationOwnerBackend();
            var mutationOwners = Sr5CareerMutationOwnerStore.CreateDefault();
            var wizard = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator, JournalAccountTrack, runtime.Id, store);
            var navigation = new NavigationPage(wizard);
            var window = new Window(navigation);
            using var wizardAlerts = new IssuedPageAlerts(wizard, window);
            var pages = new List<NativePageBase> { wizard };

            // Source-derived condition edits dispatch through the typed wizard
            // client. Lose that real reply before the presenter sees the receipt.
            var client = DispatchProxy.Create<IAfterRunCalendarProjectionClient, DamageLostCheckpointClient>();
            var writes = (DamageLostCheckpointClient)(object)client;
            writes.Inner = runtime.Client;
            writes.ExpectedOwner = owner;
            writes.ExpectedId = runtime.Id;
            writes.BeforeResponseLoss = () => Require(OriginalCleanProjection()
                    && runtime.Presenter.WizardMutationDispatched && owners.ActiveLeases == 0,
                "SETUP: lost checkpoint response was already published, undispatched, or retained its Core owner lease. "
                    + Observation());
            var presenterClient = typeof(CharacterOverviewPresenter).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var coordinatorClient = typeof(RunnerSessionCoordinator).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
            object? priorPresenterClient = presenterClient.GetValue(runtime.Presenter);
            object? priorCoordinatorClient = coordinatorClient.GetValue(runtime.Coordinator);
            presenterClient.SetValue(runtime.Presenter, client);
            coordinatorClient.SetValue(runtime.Coordinator, client);
            try
            {
                await AppearAsync(wizard);
                IssuedElements(wizard).OfType<Picker>().Single().SelectedIndex = 3;
                await ClickAsync(wizard, "sr5-playtime-damage-physical-open-review");
                var review = navigation.CurrentPage as Sr5PlaytimeDamageReviewPage
                    ?? throw new InvalidOperationException("SETUP: real damage review did not open.");
                pages.Add(review);
                IssuedPageLifecycle(wizard, "OnDisappearing");
                Button issuedConfirm;
                using (var reviewAlerts = new IssuedPageAlerts(review, window))
                {
                    await AppearAsync(review);
                    issuedConfirm = IssuedElements(review).OfType<Button>().Single(button =>
                        button.AutomationId == "sr5-playtime-damage-physical-confirm");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)issuedConfirm).SendClicked()));
                    // The real presenter publishes the transport error. That
                    // gates projection and suppresses review outcome feedback;
                    // it does not prove that the committed edit was rolled back.
                    Require(writes.LostResponses == 1 && writes.Applies == 1
                        && writes.Saves == 0 && writes.LegacyWrites == 0
                        && writes.Receipt is { PreviousRevision: 1, CommittedRevision: 2 }
                        && runtime.Presenter.WizardMutationDispatched
                        && runtime.Presenter.LastWizardMutationResult?.Outcome == WorkspaceWizardOutcome.Unknown
                        && runtime.Coordinator.State.ContentRevision == original.ContentRevision
                        && runtime.Coordinator.State.SavedRevision == original.SavedRevision
                        && !runtime.Coordinator.State.IsDirty && !runtime.Coordinator.State.IsBusy
                        && runtime.Coordinator.State.Error == DamageLostCheckpointClient.ResponseLossError
                        && ReferenceEquals(runtime.Coordinator.State.ActiveConditionMonitor, original.ActiveConditionMonitor)
                        && Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(runtime.Coordinator, owner,
                            runtime.Id, JournalAccountTrack) is null
                        && reviewAlerts.Messages.Count == 0 && owners.ActiveLeases == 0,
                        "SETUP: real typed commit response loss did not leave the stale presenter error-gated with an unknown outcome. "
                            + Observation() + $" reviewAlerts={reviewAlerts.Messages.Count}");
                }
                Require(store.TryRead(out var applying, out var blocker)
                        && applying is { Phase: Sr5PlaytimeDamageTransactionPhase.Applying },
                    "Committed response loss did not retain Applying: " + blocker);
                Sr5CareerMutationOwner? pendingOwner = null;
                Require(mutationOwners.TryInspectCurrent(current =>
                    {
                        pendingOwner = current;
                        return (current is not null, string.Empty);
                    }, out blocker) && pendingOwner is not null,
                    "Committed response loss did not retain its shared reservation: " + blocker);
                string applyingBytes = journalBackend.Read(), reservationBytes = reservationBackend.Read();
                var committed = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), runtime.Id);
                var row = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
                var expectedXml = XDocument.Parse(initial.Document.Content);
                expectedXml.Root!.Element("physicalcmfilled")!.Value = "3";
                Require(row.ContentRevision == 2 && row.SavedRevision == 2
                        && XDocument.Parse(row.Document.Content).ToString(SaveOptions.DisableFormatting)
                            == expectedXml.ToString(SaveOptions.DisableFormatting)
                        && row.Document.AuxiliaryState.WorkspaceWizardReceipts?.Count(receipt => receipt == writes.Receipt) == 1
                        && committed[ContactsOwnerA] != before[ContactsOwnerA]
                        && committed.Where(pair => pair.Key != ContactsOwnerA).All(pair => pair.Value == before[pair.Key]),
                    "Lost response did not follow exactly one real original-owner damage checkpoint.");

                // Use the real user error-clear path after leaving review. It
                // clears feedback without loading the committed runner. The
                // resulting clean-looking but stale projection must not release
                // Applying or make the old confirm button actionable again.
                IssuedPageLifecycle(review, "OnDisappearing");
                await runtime.Coordinator.CloseDialogAsync();
                Require(OriginalCleanProjection()
                        && runtime.Presenter.LastWizardMutationResult?.Outcome == WorkspaceWizardOutcome.Unknown
                        && journalBackend.Read() == applyingBytes && reservationBackend.Read() == reservationBytes
                        && writes.Applies == 1 && writes.Saves == 0 && writes.LegacyWrites == 0
                        && owners.ActiveLeases == 0,
                    "SETUP: user error dismissal did not preserve the stale original projection and pending commit. " + Observation());
                await navigation.PopAsync(animated: false);
                Require(ReferenceEquals(navigation.CurrentPage, wizard), "SETUP: review departure did not return to the wizard.");
                await AppearAsync(wizard);
                // MAUI suppresses Clicked on a disabled button. A stale tap
                // must leave the page idle, with no second mutation.
                int startsBeforeStaleTap = ui.AsyncVoidStarts;
                Require(!issuedConfirm.IsEnabled, "Closed review still allows confirmation.");
                ((IButtonController)issuedConfirm).SendClicked();
                Require(ui.AsyncVoidStarts == startsBeforeStaleTap, "Disabled confirmation started another action.");
                RequirePending(wizard);

                // The explicit recovery route carries the exact pending owner and
                // journal, just as the injuries view does; it cannot trust stale UI.
                var recovery = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator, JournalAccountTrack,
                    runtime.Id, store, preserveDraftOnContextChange: true,
                    recoveryOwner: pendingOwner, recoveryJournal: applying);
                pages.Add(recovery);
                IssuedPageLifecycle(wizard, "OnDisappearing");
                await navigation.PushAsync(recovery, animated: false);
                using var recoveryAlerts = new IssuedPageAlerts(recovery, window);
                await AppearAsync(recovery);
                RequirePending(recovery);

                // A real owner-bound reload publishes the canonical saved track.
                // No presenter/journal state assignment stands in for recovery.
                IssuedPageLifecycle(recovery, "OnDisappearing");
                await ((IOwnerBoundWorkspaceRefreshPresenter)runtime.Presenter).LoadAsync(owner, runtime.Id, default);
                await OpenJournalAccountMonitorAsync(runtime);
                await AppearAsync(recovery);
                Require(store.TryRead(out var applied, out blocker)
                        && applied is { Phase: Sr5PlaytimeDamageTransactionPhase.Applied, Receipt: { } receipt }
                        && receipt.IsExact() && applied.Quote == applying!.Quote
                        && receipt.ExpectedWorkspaceRevision == 1 && receipt.AppliedWorkspaceRevision == 2
                        && receipt.FilledBefore == 2 && receipt.FilledAfter == 3
                        && reservationBackend.Read().Length == 0
                        && IssuedElements(recovery).Any(element => element.AutomationId == "sr5-playtime-damage-physical-receipt")
                        && runtime.Coordinator.State is { ContentRevision: 2, SavedRevision: 2, IsDirty: false }
                        && writes.Applies == 1 && writes.Saves == 0 && writes.LegacyWrites == 0
                        && writes.LostResponses == 1 && owners.ActiveLeases == 0,
                    "Fresh canonical reload did not resolve the original receipt without another write: " + blocker + " " + Observation());
                var after = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), runtime.Id);
                Require(committed.All(pair => after[pair.Key] == pair.Value) && owners.Capture() == owner,
                    "Departure/recovery/reload changed canonical bytes, partitions or the original owner.");
                // Retain genuine controls while lifecycle delivery is absent.
                // The exact recovered receipt must survive stale actions, then
                // remain acknowledgeable on this same visible owner.
                string receiptBytes = journalBackend.Read();
                Button ReceiptButton() => IssuedElements(recovery).OfType<Button>().Single(button =>
                    button.AutomationId == "sr5-playtime-damage-physical-receipt-acknowledge");
                async Task RefuseStaleReceiptAsync(Button button)
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                    Require(journalBackend.Read() == receiptBytes && reservationBackend.Read().Length == 0
                            && store.TryRead(out var retainedReceipt, out _) && retainedReceipt == applied
                            && recoveryAlerts.Titles.Count == 0 && owners.ActiveLeases == 0,
                        "Stale receipt action cleared/replaced the exact receipt or displayed feedback.");
                }
                Button retiredRender = ReceiptButton();
                typeof(Sr5PlaytimeDamageWizardPage).GetMethod("Refresh",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.Invoke(recovery, null);
                await RefuseStaleReceiptAsync(retiredRender);
                Button retiredAppearance = ReceiptButton();
                IssuedPageLifecycle(recovery, "OnDisappearing");
                await AppearAsync(recovery);
                await RefuseStaleReceiptAsync(retiredAppearance);
                foreach (bool modal in new[] { false, true })
                {
                    Button issuedReceipt = ReceiptButton();
                    long generation = IssuedPageField<long>(recovery, "_appearanceGeneration");
                    var cover = new ContentPage { Title = "Receipt cover without lifecycle delivery" };
                    if (modal) await navigation.Navigation.PushModalAsync(cover, animated: false);
                    else await navigation.PushAsync(cover, animated: false);
                    Require(IssuedPageField<int>(recovery, "_subscribed") == 1
                            && IssuedPageField<long>(recovery, "_appearanceGeneration") == generation
                            && (modal ? navigation.Navigation.ModalStack.LastOrDefault() == cover
                                : navigation.CurrentPage == cover),
                        "SETUP: receipt cover did not retain the actual active appearance.");
                    await RefuseStaleReceiptAsync(issuedReceipt);
                    Page? popped = modal ? await navigation.Navigation.PopModalAsync(animated: false)
                        : await navigation.PopAsync(animated: false);
                    Require(ReferenceEquals(popped, cover) && ReferenceEquals(navigation.CurrentPage, recovery),
                        "Stale acknowledgment displaced another route.");
                }
                // Hold the off-thread owner acquisition after the visible tap.
                // Both actual departure and route cover without lifecycle delivery
                // must retire the queued deletion, even if the cover is removed again.
                foreach (string departure in new[] { "lifecycle", "stack", "modal", "stack-return", "modal-return" })
                using (var resumeOwner = new ManualResetEventSlim())
                {
                    Button queuedReceipt = ReceiptButton();
                    long generation = IssuedPageField<long>(recovery, "_appearanceGeneration");
                    bool modal = departure.StartsWith("modal", StringComparison.Ordinal);
                    ContentPage? cover = departure == "lifecycle" ? null
                        : new ContentPage { Title = "Cover after receipt tap without lifecycle delivery" };
                    var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    admission.BeforeJournalLease = () =>
                    {
                        waiting.TrySetResult();
                        if (!resumeOwner.Wait(TimeSpan.FromSeconds(15)))
                            throw new TimeoutException("Damage acknowledgment lease was not released.");
                    };
                    Task queued = ui.BeginAsyncVoid(() => ((IButtonController)queuedReceipt).SendClicked());
                    try
                    {
                        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        if (cover is null) IssuedPageLifecycle(recovery, "OnDisappearing");
                        else
                        {
                            if (modal) await navigation.Navigation.PushModalAsync(cover, animated: false);
                            else await navigation.PushAsync(cover, animated: false);
                            Require(IssuedPageField<int>(recovery, "_subscribed") == 1
                                    && IssuedPageField<long>(recovery, "_appearanceGeneration") == generation
                                    && ReferenceEquals(ReceiptButton(), queuedReceipt)
                                    && (modal ? navigation.Navigation.ModalStack.LastOrDefault() == cover
                                        : navigation.CurrentPage == cover)
                                    && journalBackend.Read() == receiptBytes,
                                "SETUP: queued receipt cover did not retain the issued receipt and active appearance: " + departure);
                            if (departure.EndsWith("-return", StringComparison.Ordinal))
                            {
                                await RemoveCoverAsync();
                                Require(IssuedPageField<int>(recovery, "_subscribed") == 1
                                        && IssuedPageField<long>(recovery, "_appearanceGeneration") == generation
                                        && ReferenceEquals(ReceiptButton(), queuedReceipt)
                                        && Sr5PlaytimeDamageWizardPage.IsVisibleDamagePage(recovery),
                                    "SETUP: uncovering changed the issued receipt or active appearance: " + departure);
                            }
                        }
                    }
                    finally
                    {
                        admission.BeforeJournalLease = null;
                        resumeOwner.Set();
                        await JoinIssuedPageAsync(queued);
                    }
                    Require(journalBackend.Read() == receiptBytes && reservationBackend.Read().Length == 0
                            && store.TryRead(out var retainedReceipt, out _) && retainedReceipt == applied
                            && recoveryAlerts.Titles.Count == 0 && owners.ActiveLeases == 0
                            && writes.Applies == 1 && writes.Saves == 0 && writes.LegacyWrites == 0,
                        "A queued acknowledgment consumed the receipt or displayed feedback after departure: " + departure);
                    if (cover is not null)
                        await RemoveCoverAsync();
                    if (departure != "lifecycle")
                        IssuedPageLifecycle(recovery, "OnDisappearing");
                    await AppearAsync(recovery);

                    async Task RemoveCoverAsync()
                    {
                        Page? popped = modal ? await navigation.Navigation.PopModalAsync(animated: false)
                            : await navigation.PopAsync(animated: false);
                        Require(ReferenceEquals(popped, cover) && ReferenceEquals(navigation.CurrentPage, recovery),
                            "Queued acknowledgment displaced the covering route: " + departure);
                        cover = null;
                    }
                }
                Button acknowledgedReceipt = ReceiptButton();
                await ClickAsync(recovery, "sr5-playtime-damage-physical-receipt-acknowledge");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)acknowledgedReceipt).SendClicked()));
                var acknowledged = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), runtime.Id);
                Require(journalBackend.Read().Length == 0 && reservationBackend.Read().Length == 0
                        && committed.All(pair => acknowledged[pair.Key] == pair.Value)
                        && ReferenceEquals(navigation.CurrentPage, recovery) && owners.Capture() == owner
                        && recoveryAlerts.Titles.Count == 0 && owners.ActiveLeases == 0
                        && writes.Applies == 1 && writes.Saves == 0 && writes.LegacyWrites == 0,
                    "Visible same-owner acknowledgment failed to clear only the original receipt without replay.");
                Console.WriteLine("PASS damage checkpoint response lost before presenter publication: stale return and explicit recovery retain Applying; canonical reload resolves without replay");

                void RequirePending(Sr5PlaytimeDamageWizardPage page)
                {
                    Require(journalBackend.Read() == applyingBytes && reservationBackend.Read() == reservationBytes
                            && store.TryRead(out var retained, out _) && retained == applying
                            && OriginalCleanProjection()
                            && runtime.Presenter.LastWizardMutationResult?.Outcome == WorkspaceWizardOutcome.Unknown
                            && writes.Applies == 1 && writes.Saves == 0 && writes.LegacyWrites == 0 && writes.LostResponses == 1
                            && IssuedElements(page).OfType<Label>().Any(label =>
                                label.AutomationId == "sr5-playtime-damage-physical-applying-conflict"
                                && label.Text == Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice())
                            && !IssuedElements(page).Any(element => element is Picker
                                || element.AutomationId is "sr5-playtime-damage-physical-open-review" or "sr5-playtime-damage-physical-resume")
                            && owners.ActiveLeases == 0,
                        "Stale page recovery released Applying, lost uncertainty, or offered/sent duplicate damage. " + Observation());
                }
            }
            finally
            {
                foreach (var page in pages)
                    if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
                presenterClient.SetValue(runtime.Presenter, priorPresenterClient);
                coordinatorClient.SetValue(runtime.Coordinator, priorCoordinatorClient);
            }

            bool OriginalCleanProjection()
                => runtime.Coordinator.State.ContentRevision == original.ContentRevision
                    && runtime.Coordinator.State.SavedRevision == original.SavedRevision
                    && runtime.Coordinator.State is { IsDirty: false, IsBusy: false, Error: null, ConflictState: null }
                    && ReferenceEquals(runtime.Coordinator.State.ActiveConditionMonitor, original.ActiveConditionMonitor)
                    && Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(runtime.Coordinator, owner,
                        runtime.Id, JournalAccountTrack) is { Filled: 2, WorkspaceRevision: 1 };

            // Only fixture counters, revisions and classifications; no owner IDs,
            // workspace payloads, operation IDs, receipts or raw error text.
            string Observation()
            {
                var state = runtime.Coordinator.State;
                return JsonSerializer.Serialize(new
                {
                    writes.Applies, writes.Saves, writes.LegacyWrites, writes.LostResponses,
                    committedRevision = writes.Receipt?.CommittedRevision,
                    state.ContentRevision, state.SavedRevision, state.IsDirty, state.IsBusy,
                    error = state.Error is null ? "none"
                        : state.Error == DamageLostCheckpointClient.ResponseLossError ? "injected-response-loss" : "other",
                    conflict = state.ConflictState is not null,
                    originalMonitor = ReferenceEquals(state.ActiveConditionMonitor, original.ActiveConditionMonitor),
                    originalOwner = owners.Capture() == owner,
                    runtime.Presenter.WizardMutationDispatched,
                    outcome = runtime.Presenter.LastWizardMutationResult?.Outcome.ToString(),
                    owners.ActiveLeases
                });
            }

            Task AppearAsync(NativePageBase page)
                => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Task ClickAsync(NativePageBase page, string id)
                => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)IssuedElements(page)
                    .OfType<Button>().Single(button => button.AutomationId == id)).SendClicked()));
        });
    }

    // Same exact owner/stamp and synchronous lease disposal as the existing
    // fixture, but ordinary admission refuses contention instead of waiting.
    private sealed class DamageNonblockingOwner(ControlledLinkedOwner inner) : IOwnerContextLeaseAccessor
    {
        private readonly object _gate = typeof(ControlledLinkedOwner).GetField("_gate",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(inner)!;
        public Chummer.Contracts.Owners.OwnerScope Current => inner.Current;
        public OwnerContextStamp Capture() => inner.Capture();
        public Action? BeforeJournalLease;
        public bool TryAcquire(OwnerContextStamp expected, [NotNullWhen(true)] out IOwnerContextLease? lease)
        {
            if (SynchronizationContext.Current is null)
                Interlocked.Exchange(ref BeforeJournalLease, null)?.Invoke();
            lease = null;
            if (!Monitor.TryEnter(_gate)) return false;
            try { return inner.TryAcquire(expected, out lease); }
            finally { Monitor.Exit(_gate); }
        }
    }

    private static async Task RunDamageCheckpointRefreshCasesAsync(string contentRoot)
    {
        int passed = 0;
        foreach (bool atomic in new[] { false, true })
        foreach (bool incompleteShell in new[] { false, true })
        {
            try
            {
                await RunDamageCheckpointRefreshCaseAsync(contentRoot, atomic, incompleteShell);
                passed++;
                Console.WriteLine($"PASS damage checkpoint refresh: atomic={atomic} incompleteShell={incompleteShell}");
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Console.WriteLine($"FAIL damage checkpoint refresh: atomic={atomic} incompleteShell={incompleteShell}: {error}");
                Console.WriteLine($"DAMAGE_CHECKPOINT_REFRESH_SUMMARY total=4 passed={passed} failed=1 notRun={3 - passed}");
                throw;
            }
        }
        Console.WriteLine("DAMAGE_CHECKPOINT_REFRESH_SUMMARY total=4 passed=4 failed=0 notRun=0");
    }

    private static async Task RunDamageCheckpointRefreshCaseAsync(string contentRoot, bool atomic, bool incompleteShell)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        bool observing = false;
        int shellLists = 0;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, retainedRuleSources: atomic,
            beforeShellWorkspaceList: () => { if (observing) shellLists++; });
        if (atomic) await SeedJournalAccountRuntimeAsync(runtime, owners, contentRoot);
        else
        {
            await runtime.LoadRunnerAsync(JournalAccountLegacyRunner(contentRoot));
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var row = store.Get(ContactsOwnerA, runtime.Id).Value!;
            Require(store.CreateWorkspaceDocument(ContactsOwnerB, runtime.Id, row.Document).Success
                && store.SaveCheckpoint(ContactsOwnerB, runtime.Id, 1).Success,
                "SETUP: legacy refresh B partition is absent.");
            await HydrateJournalAccountRuntimeAsync(runtime, owners, 1);
        }
        CharacterOverviewState original = runtime.Coordinator.State;
        var owner = owners.Capture();
        Require(original.ActiveConditionMonitor?.SourceDerivedEditAvailable == atomic,
            "SETUP: refresh fixture did not select the intended atomic/legacy checkpoint path.");
        var before = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), runtime.Id);
        var initial = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
        if (incompleteShell)
            typeof(ShellPresenter).GetProperty("State")!.SetValue(runtime.Shell, runtime.Shell.State with { Commands = [] });

        var presenter = DispatchProxy.Create<ICorrectionPresenterProbe, DamageCheckpointPresenterProbe>();
        var writes = (DamageCheckpointPresenterProbe)presenter;
        writes.Inner = runtime.Presenter;
        writes.Atomic = atomic;
        writes.HoldCheckpoint = !incompleteShell;
        var client = DispatchProxy.Create<ICorrectionClientProbe, CorrectionClientProbe>();
        var reads = (CorrectionClientProbe)client;
        reads.Inner = runtime.Client;
        reads.ExpectedOwner = owner;
        reads.ExpectedId = runtime.Id;
        void Inject(string name, object value) => typeof(RunnerSessionCoordinator)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(runtime.Coordinator, value);
        Inject("_presenter", presenter);
        Inject("_client", client);
        var admission = typeof(RunnerSessionCoordinator).GetMethod("CanReuseCareerNonstructuralShell",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var shellSyncGate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_shellSyncGate",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        bool shellGateHeld = false;
        Task<WorkspaceSaveReceipt?>? saving = null;
        WorkspaceSaveReceipt? receipt;
        try
        {
            observing = true;
            saving = runtime.Coordinator.TryApplyAndSaveBoundConditionMonitorEditAsync(
                new(JournalAccountTrack, 3), original, () => true);
            if (!incompleteShell)
            {
                await Task.WhenAny(writes.CheckpointReady.Task, saving);
                Require(writes.CheckpointReady.Task.IsCompletedSuccessfully && !saving.IsCompleted,
                    "SETUP: the checkpoint did not pause before returning its canonical result.");
                // Keep the save pending while taking the real gate, before the
                // coordinator can enter its postcommit shell/feedback step.
                await shellSyncGate.WaitAsync();
                shellGateHeld = true;
                Require((bool)admission.Invoke(runtime.Coordinator, [original, runtime.Coordinator.State])!,
                    "SETUP: the delayed checkpoint did not publish its exact complete successor shell.");
                Require(runtime.Coordinator.Notice != "Damage saved.",
                    "SETUP: saved feedback was already present before the held checkpoint returned.");
                writes.ContinueCheckpoint.TrySetResult();
            }
            receipt = await saving;
            if (!incompleteShell)
                Require(receipt is { ContentRevision: 2, SavedRevision: 2 } && receipt.Id == runtime.Id
                    && runtime.Coordinator.Notice == "Damage saved." && shellSyncGate.CurrentCount == 0,
                    "Damage success and saved feedback did not arrive while the shell gate remained held.");
        }
        finally
        {
            if (shellGateHeld) shellSyncGate.Release();
            writes.ContinueCheckpoint.TrySetResult();
            try { if (saving is not null) await saving; }
            finally
            {
                observing = false;
                Inject("_presenter", runtime.Presenter);
                Inject("_client", runtime.Client);
            }
        }

        Require(receipt is { ContentRevision: 2, SavedRevision: 2 } && receipt.Id == runtime.Id
            && writes.Applies == 1 && writes.Saves == (atomic ? 0 : 1) && reads.Reads == (atomic ? 1 : 0),
            "Refresh changed the one-mutation checkpoint contract or issued a second atomic save.");
        CharacterOverviewState saved = runtime.Coordinator.State;
        if (!incompleteShell)
            Require((bool)admission.Invoke(runtime.Coordinator, [original, saved])!,
                "The complete damage shell was not eligible for exact SR5 postcommit reuse.");
        Require(saved.ContentRevision == 2 && saved.SavedRevision == 2 && !saved.IsDirty
            && saved.ActiveConditionMonitor?.Tracks.Single(track => track.Track == JournalAccountTrack).Filled == 3
            && runtime.Coordinator.Notice == "Damage saved.",
            "Checkpoint did not retain its postcommit projection and saved feedback.");
        Require(incompleteShell ? shellLists > 0 : shellLists == 0,
            incompleteShell ? "An incomplete damage shell skipped its required full refresh."
                : "A complete damage shell repeated roster/inbound synchronization after its checkpoint.");
        var after = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), runtime.Id);
        var actual = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
        var expectedXml = XDocument.Parse(initial.Document.Content);
        expectedXml.Root!.Element("physicalcmfilled")!.Value = "3";
        Require(actual.ContentRevision == 2 && actual.SavedRevision == 2
            && XDocument.Parse(actual.Document.Content).ToString(SaveOptions.DisableFormatting)
                == expectedXml.ToString(SaveOptions.DisableFormatting)
            && after[ContactsOwnerA] != before[ContactsOwnerA]
            && after.Where(pair => pair.Key != ContactsOwnerA).All(pair => pair.Value == before[pair.Key])
            && owners.Capture() == owner && owners.ActiveLeases == 0,
            "Damage refresh replayed the checkpoint, changed extra bytes/partitions, or leaked owner authority.");
        Console.WriteLine("DAMAGE_CHECKPOINT_REFRESH_OBSERVATION " + JsonSerializer.Serialize(new
        { atomic, incompleteShell, shellLists, writes.Applies, writes.Saves, reads.Reads, receipt }));
    }

    private static async Task RunDamageSaveReceiptCaseAsync(string contentRoot, string scenario)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
        // Explicit alternate saved SR5 track with no retained/current capture: the
        // legacy edit must remain dirty until the explicit original-owner Save.
        await runtime.LoadRunnerAsync(JournalAccountLegacyRunner(contentRoot));
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var initial = store.Get(ContactsOwnerA, runtime.Id);
        Require(initial.Success && initial.Value is { ContentRevision: 1, SavedRevision: 1 },
            "SETUP: canonical original saved row is absent.");
        var initialRow = initial.Value!;
        Require(store.CreateWorkspaceDocument(ContactsOwnerB, runtime.Id, initialRow.Document).Success
            && store.SaveCheckpoint(ContactsOwnerB, runtime.Id, 1).Success,
            "SETUP: actual same-ID saved B partition could not be created.");
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        await runtime.Coordinator.SelectTabAsync("tab-combat", default);
        Require(runtime.Presenter.State.ActiveTabId == "tab-combat" && runtime.Shell.State.ActiveTabId == "tab-combat",
            "SETUP: native combat tab did not join shell and presenter.");
        var surface = runtime.Services.GetRequiredService<IShellSurfaceResolver>()
            .Resolve(runtime.Presenter.State, runtime.Shell.State);
        await runtime.Presenter.ExecuteWorkspaceActionAsync(
            surface.WorkspaceActions.Single(action => action.Id == "tab-combat.conditionmonitor"), default);
        CharacterOverviewState original = runtime.Coordinator.State;
        var originalOwner = owners.Capture();
        Require(original.WorkspaceId == runtime.Id && original.Session.ActiveWorkspaceId == runtime.Id
            && original.DisplayOwnerContext == originalOwner && original.Session.OwnerContext == originalOwner
            && runtime.Shell.State.OwnerContext == originalOwner && original.Profile?.Created == true
            && original.ContentRevision == 1 && original.SavedRevision == 1 && !original.IsDirty
            && !original.IsBusy && original.Error is null && original.ConflictState is null
            && original.ActiveConditionMonitor is { CareerEditable: true } monitor
            && monitor.Tracks.Count(track => track.Track == WorkspaceConditionMonitorTrack.Physical) == 1
            && monitor.Tracks.Single(track => track.Track == WorkspaceConditionMonitorTrack.Physical)
                is { Filled: 2, EditableMaximum: >= 3 },
            "SETUP: real issued condition frame is not actionable.");
        Require(original.ActiveConditionMonitor is { SourceDerivedEditAvailable: false }
            && original.ActiveConditionMonitor.Tracks.Single(x => x.Track == WorkspaceConditionMonitorTrack.Physical).ActsAsAlternateTrack,
            "SETUP: legacy save tests require an explicit alternate saved track.");
        var before = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), runtime.Id);
        int hookCalls = 0;
        int? leasesAtHook = null;
        string? hookSetupFailure = null;
        object? hookObservation = null;
        EventHandler interruption = (_, _) =>
        {
            if (scenario == "same" || hookCalls != 0) return;
            CharacterOverviewState state = runtime.Coordinator.State;
            long requiredSaved = scenario == "switch-after-mutation" ? 1 : 2;
            if (state.WorkspaceId != runtime.Id || state.DisplayOwnerContext != originalOwner
                || state.ContentRevision != 2 || state.SavedRevision != requiredSaved
                || scenario == "saved-notification-throws" && runtime.Coordinator.Notice != "Damage saved.") return;
            if (Interlocked.CompareExchange(ref hookCalls, 1, 0) != 0) return;
            leasesAtHook = owners.ActiveLeases;
            var cold = new FileWorkspaceStore(runtime.StateDirectory);
            var a = cold.Get(ContactsOwnerA, runtime.Id);
            var b = cold.Get(ContactsOwnerB, runtime.Id);
            hookObservation = new
            {
                state.ContentRevision, state.SavedRevision, leasesAtHook,
                aContent = a.Value?.ContentRevision, aSaved = a.Value?.SavedRevision,
                bContent = b.Value?.ContentRevision, bSaved = b.Value?.SavedRevision
            };
            if (leasesAtHook != 0 || !a.Success || a.Value is not { ContentRevision: 2 } aRow
                || aRow.SavedRevision != requiredSaved || !b.Success
                || b.Value is not { ContentRevision: 1, SavedRevision: 1 })
            {
                hookSetupFailure = "SETUP: Changed hook was not outside the real lease at its claimed canonical commit boundary.";
                throw new InvalidOperationException(hookSetupFailure);
            }
            if (scenario == "saved-notification-throws")
                throw new IOException("Synthetic optional final damage notification failure");
            owners.Set(ContactsOwnerB); // Real accessor invalidates the original stamp; no State assignment.
        };
        WorkspaceSaveReceipt? receipt = null;
        Exception? dispatchFailure = null;
        runtime.Coordinator.Changed += interruption;
        try
        {
            receipt = await runtime.Coordinator.TryApplyAndSaveBoundConditionMonitorEditAsync(
                new(WorkspaceConditionMonitorTrack.Physical, 3), original, () => true, default);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { dispatchFailure = error; }
        finally { runtime.Coordinator.Changed -= interruption; }

        // The complete helper is joined before independently opening either row.
        // Fixture disposal also joins actual presenter/owner/Core queue work.
        var after = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), runtime.Id);
        var actual = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
        Console.WriteLine("DAMAGE_SAVE_RECEIPT_OBSERVATION " + JsonSerializer.Serialize(new
        {
            scenario, originalOwner, liveOwner = owners.Capture(), hookCalls, hookObservation, hookSetupFailure,
            receipt,
            before = before.Select(pair => new { owner = pair.Key.NormalizedValue, snapshot = pair.Value }).ToArray(),
            after = after.Select(pair => new { owner = pair.Key.NormalizedValue, snapshot = pair.Value }).ToArray(),
            owners.ActiveLeases,
            dispatchFailure = dispatchFailure?.ToString()
        }));
        Require(hookSetupFailure is null, hookSetupFailure ?? "SETUP: unexpected hook failure.");
        Require(hookCalls == (scenario == "same" ? 0 : 1) && (scenario == "same" || leasesAtHook == 0),
            "SETUP: the intended interruption never ran at its actual commit boundary.");
        bool saved = scenario != "switch-after-mutation";
        Require(dispatchFailure is null && (saved
                ? receipt is not null && receipt.Id == runtime.Id && receipt.ContentRevision == 2
                    && receipt.SavedRevision == 2 && !string.IsNullOrWhiteSpace(receipt.ReceiptId)
                : receipt is null),
            "Actual damage helper lost a known receipt or claimed a checkpoint after owner drift.");
        var expectedXml = XDocument.Parse(initialRow.Document.Content);
        expectedXml.Root!.Element("physicalcmfilled")!.Value = "3";
        Require(actual.ContentRevision == 2 && actual.SavedRevision == (saved ? 2 : 1)
            && XDocument.Parse(actual.Document.Content).ToString(SaveOptions.DisableFormatting)
                == expectedXml.ToString(SaveOptions.DisableFormatting)
            && after[ContactsOwnerA] != before[ContactsOwnerA]
            && after.Where(pair => pair.Key != ContactsOwnerA).All(pair => pair.Value == before[pair.Key])
            && owners.ActiveLeases == 0,
            "Damage helper replayed, retargeted, or changed bytes beyond the actual original-owner edit/checkpoint.");
        Require(scenario.StartsWith("switch-", StringComparison.Ordinal)
                ? owners.Capture().Owner == ContactsOwnerB && owners.Capture() != originalOwner
                : owners.Capture() == originalOwner,
            "Interruption fixture did not retain its intended live owner.");
    }
}

public class DamageCheckpointPresenterProbe : CorrectionPresenterProbe
{
    public bool Atomic, HoldCheckpoint;
    public readonly TaskCompletionSource CheckpointReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource ContinueCheckpoint = new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        object? response = base.Invoke(method, args);
        if (HoldCheckpoint && Atomic && method!.Name == "ApplyConditionMonitorEditAsync")
            return HoldAsync((Task<CommandResult<WorkspaceRevisionReceipt>>)response!);
        if (HoldCheckpoint && !Atomic && method!.Name == "SaveAsync")
            return HoldAsync((Task<CommandResult<WorkspaceSaveReceipt>>)response!);
        return response;
    }

    private async Task<T> HoldAsync<T>(Task<T> response)
    {
        T result = await response;
        CheckpointReady.TrySetResult();
        await ContinueCheckpoint.Task;
        return result;
    }
}

public class DamageLostCheckpointClient : CorrectionClientProbe
{
    public const string ResponseLossError = "Synthetic checkpoint response loss before presenter publication.";
    public int Applies, Saves, LegacyWrites, LostResponses;
    public WorkspaceWizardReceipt? Receipt;
    public Action? BeforeResponseLoss;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        bool damage = method!.DeclaringType == typeof(IWorkspaceWizardMutationClient)
            && method.Name == nameof(IWorkspaceWizardMutationClient.ApplyWizardMutationAsync);
        WorkspaceWizardRequest? issued = null;
        if (damage)
        {
            Applies++;
            if (args is not [OwnerContextStamp owner, WorkspaceWizardRequest request, Action _, CancellationToken _]
                || owner != ExpectedOwner || request.WorkspaceId != ExpectedId
                || request.ExpectedContentRevision != 1 || request.Action is not WorkspaceConditionCorrection)
                throw new InvalidOperationException("Damage checkpoint lost its issued owner, workspace, revision or condition action.");
            issued = request;
        }
        if (method.Name == "SaveAsync") Saves++;
        if (method.Name == "ReplaceWorkspaceDocumentAsync") LegacyWrites++;
        object? response = base.Invoke(method, args);
        return damage && Applies == 1
            ? LoseResponseAsync((Task<WorkspaceWizardResult>)response!, issued!) : response;
    }

    private async Task<WorkspaceWizardResult> LoseResponseAsync(
        Task<WorkspaceWizardResult> response, WorkspaceWizardRequest request)
    {
        var result = await response;
        if (result.Outcome != WorkspaceWizardOutcome.Applied
            || result.Receipt is not { PreviousRevision: 1, CommittedRevision: 2 } committed
            || committed.WorkspaceId != ExpectedId || committed.OwnerId != ExpectedOwner.Owner.NormalizedValue
            || committed.OperationId != request.OperationId
            || committed.CommandDigest != WorkspaceWizardTransaction.RequestDigest(request)
            || !WorkspaceWizardTransaction.ValidLedger(ExpectedId, committed.CommittedRevision, [committed]))
            throw new InvalidOperationException($"SETUP: real typed damage checkpoint did not return its exact committed receipt. "
                + $"outcome={result.Outcome} receiptPresent={result.Receipt is not null} "
                + $"previousRevision={result.Receipt?.PreviousRevision} committedRevision={result.Receipt?.CommittedRevision}");
        Receipt = committed;
        BeforeResponseLoss?.Invoke();
        LostResponses++;
        throw new IOException(ResponseLossError);
    }
}
