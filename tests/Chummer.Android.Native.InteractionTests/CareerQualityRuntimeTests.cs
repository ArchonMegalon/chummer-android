using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerQualitySlowRecoveryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var owners = new ControlledLinkedOwner();
            owners.Set(OwnerScope.LocalSingleUser);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                careerQualityWorkspaceFactory: client => new AndroidCareerQualityAtomicWorkspace(client));
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync($"""
                <character><name>Quality recovery</name><gameedition>SR5</gameedition>
                <settings>{CharacterCreationBootstrapProfiles.PrioritySettingsProfileId}</settings>
                <metatype>Human</metatype><metatypeguid>a53d885d-a4a4-443d-b6a6-b0a55b0a96c7</metatypeguid>
                <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><karma>100</karma><nuyen>1000</nuyen>
                <qualities/><improvements/><contacts/><expenses/><notes>Original notes</notes></character>
                """);
            var presenter = new RunnerSessionSr5CareerQualityPresenter(runtime.Coordinator);
            var authority = new Sr5CareerQualityCoordinator(presenter, presenter);
            var editor = (await authority.PrepareAsync())!;
            var snapshot = await presenter.ReadRecoverySnapshotAsync(default);
            Require(snapshot is not null
                && JsonSerializer.Serialize(CareerQualityWorkflow.Project(snapshot)) == JsonSerializer.Serialize(editor),
                "Owner-bound snapshot projection differs from the editor load used by existing recovery routes.");
            var quote = editor.Quotes.Single(row => row.Definition.Name == "Erased"
                && row.Operation == CharacterCareerQualityOperation.AcquireLevel);
            var draft = await authority.ReviewAsync(editor, quote, Guid.NewGuid(), new DateTime(2026, 12, 21, 12, 0, 0));
            var seed = new QualityDisplayBackend();
            var seedOwner = new MemoryBackend();
            var live = new Sr5CareerQualityLiveCheckpointAuthority(presenter, editor, () => presenter.Binding);
            var journal = new Sr5CareerQualityCheckpointStore(seed, live, new Sr5CareerMutationOwnerStore(seedOwner));
            Require(journal.TryCreate(Sr5CareerQualityCheckpoint.FromDraft(draft), out var checkpoint, out var blocker), blocker);
            Require(journal.TryBeginApply(Sr5CareerQualityCheckpointCas.From(checkpoint), out checkpoint, out blocker), blocker);
            string applying = seed.Payload, applyingOwner = seedOwner.Read();
            await AssertQualityCheckpointReadsAsync(presenter, checkpoint, Sr5CareerQualityRecoveryStatus.NotAppliedVerified);
            var applied = await authority.ApplyAsync(draft, checkpoint, journal);
            Require(applied.Status == Sr5CareerQualityApplyStatus.Applied, "SETUP: quality purchase failed.");
            Require(journal.TryRecordAuthoritativeResolution(Sr5CareerQualityCheckpointCas.From(checkpoint),
                applied.Resolution, out checkpoint, out blocker), blocker);
            string saved = seed.Payload, savedOwner = seedOwner.Read();
            await AssertQualityCheckpointReadsAsync(presenter, checkpoint, Sr5CareerQualityRecoveryStatus.AppliedVerified);
            var receiptPage = new Sr5CareerQualityReceiptPage(runtime.Coordinator, applied.Receipt!, checkpoint,
                authority, journal, live);
            var receiptNavigation = new NavigationPage(new ContentPage());
            await receiptNavigation.PushAsync(receiptPage, false);
            var receiptWindow = new Window(receiptNavigation);
            using (var dialogs = new QualityPageDialogs(receiptPage, receiptWindow))
            {
                await AppearQualityPageAsync(ui, receiptPage);
                Require(QualityButton(receiptPage, "correct").IsEnabled, "SETUP: exact receipt cannot undo.");
                var state = runtime.Coordinator.State;
                Require(await runtime.Coordinator.ApplyCharacterNotesEditAsync(new(runtime.Id, state.ContentRevision,
                    "Later ordinary save", string.Empty, string.Empty) { OriginalOwner = state.DisplayOwnerContext }),
                    "SETUP: later save failed.");
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(!QualityButton(receiptPage, "correct").IsEnabled,
                    "A later ordinary save left the retained receipt's undo control enabled.");
                await QueuedQualityClickAsync(ui, QualityButton(receiptPage, "correct"));
                Require(dialogs.PromptCount == 0 && dialogs.AlertCount == 0 && seed.Payload == saved,
                    "A queued undo after a later save opened a prompt or changed the checkpoint.");
                IssuedPageLifecycle(receiptPage, "OnDisappearing");
            }
            editor = (await authority.PrepareAsync())!;
            var files = new FileWorkspaceStore(runtime.StateDirectory);
            string originalDocument = JsonSerializer.Serialize(files.Get(runtime.Id).Value!);
            var other = await runtime.Client.ImportAsync(new WorkspaceImportDocument(
                files.Get(runtime.Id).Value!.Document.Content, "sr5"), default);
            Require((await runtime.Client.SaveAsync(other.Id, default)).Success, "SETUP: alternate runner failed.");
            await AssertQualityCheckpointReadsAsync(presenter, checkpoint, Sr5CareerQualityRecoveryStatus.AppliedVerified,
                snapshotReads: 2, recoveries: 1);
            await AssertQualityRecoveryDriftAsync(presenter, checkpoint);

            foreach (bool isApplied in new[] { false, true })
            foreach (string ending in new[] { "quick", "complete", "depart", "owner", "workspace" })
            {
                using var culture = new QualityTestCulture(ending == "depart" ? "de-AT"
                    : ending == "owner" ? "es-ES" : "en-GB");
                var owner = new QualityDisplayOwner(presenter);
                var delayed = new HeldCareerQualityRecoveryPresenter(presenter);
                var checking = new Sr5CareerQualityCoordinator(delayed, owner);
                bool holdLease = ending == "complete";
                var current = new Sr5CareerQualityLiveCheckpointAuthority(
                    holdLease ? presenter : owner, editor, () => presenter.Binding);
                var backend = new QualityDisplayBackend();
                backend.Write(isApplied ? saved : applying);
                var ownerBackend = new MemoryBackend();
                ownerBackend.Write(isApplied ? savedOwner : applyingOwner);
                var store = new Sr5CareerQualityCheckpointStore(backend, current, new Sr5CareerMutationOwnerStore(ownerBackend));
                var clock = new DamageSaveFeedbackClock();
                var timer = new DamageSaveFeedbackTimer();
                var page = new Sr5CareerQualityWizardPage(runtime.Coordinator, editor, checking, store, current,
                    clock, () => timer);
                var navigation = new NavigationPage(new ContentPage());
                await navigation.PushAsync(page, false);
                var window = new Window(navigation);
                using var alerts = new IssuedPageAlerts(page, window);
                var elapsed = IssuedElements(page).OfType<Label>().Single(label =>
                    label.AutomationId == "sr5-career-quality-resolution-elapsed");
                Task pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                try
                {
                    await delayed.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                    int reads = delayed.Reads, journalReads = backend.ReadCount, writes = backend.MutationCount;
                    Require(delayed.HeldOffUiThread && delayed.ReadToken.CanBeCanceled && timer.IsRunning,
                        "Recovery did not leave the UI thread, propagate cancellation or start feedback.");
                    clock.Advance(9);
                    timer.Fire();
                    Require(!elapsed.IsVisible, "Quick verification changed its existing feedback.");
                    if (ending != "quick")
                    {
                        clock.Advance(136);
                        if (holdLease)
                        {
                            // Core holds the credential gate during a slow read. The
                            // test accessor rejects a nested lease on the same thread.
                            // The timer may check the displayed owner but must not
                            // mistake that exclusion for a change of account.
                            Require(owners.TryAcquire(owners.Capture(), out var lease), "SETUP: hold the Core read lease.");
                            using (lease)
                            {
                                Require(presenter.CurrentOwnerId == Guid.Empty,
                                    "SETUP: competing owner admission should be unavailable.");
                                timer.Fire();
                                Require(!delayed.ReadToken.IsCancellationRequested && timer.IsRunning && elapsed.IsVisible,
                                    "Progress cancelled its own saved-result lookup while Core held the owner lease.");
                            }
                        }
                        else timer.Fire();
                        string guidance = ending == "depart" ? "Vor- und Nachteile erneut öffnen"
                            : ending == "owner" ? "abrir Cualidades de nuevo" : "reopen Qualities";
                        Require(elapsed.IsVisible && elapsed.Text.Contains("145") && elapsed.Text.Contains(guidance),
                            "Slow recovery lacks elapsed time or localized safe-leave guidance.");
                        Require(!elapsed.Text.Contains("Erased") && !elapsed.Text.Contains(draft.TransactionId.ToString()),
                            "Elapsed feedback disclosed quality or transaction data.");
                        clock.Advance(1);
                        timer.Fire();
                        Require(elapsed.Text.Contains("146") && !delayed.ReadToken.IsCancellationRequested,
                            "Elapsed feedback stopped advancing or imposed a verification timeout.");
                    }
                    foreach (var button in IssuedElements(page).OfType<Button>().Where(button =>
                        button.AutomationId is "sr5-career-quality-resolve-outcome" or "sr5-career-quality-view-receipt"))
                        SendQueuedQualityClick(button);
                    Require(delayed.Reads == reads && backend.ReadCount == journalReads && backend.MutationCount == writes,
                        "Timer ticks or repeated clicks performed extra reads or writes.");

                    bool completes = ending is "quick" or "complete";
                    if (ending == "depart")
                    {
                        IssuedPageLifecycle(page, "OnDisappearing");
                        IssuedPageLifecycle(page, "OnAppearing");
                    }
                    else if (ending == "owner") owner.Revoked = true;
                    else if (ending == "workspace") await runtime.Presenter.LoadAsync(other.Id, default);
                    if (!completes)
                    {
                        RefreshQualityPage(page);
                        timer.Fire();
                        Require(delayed.ReadToken.IsCancellationRequested && !timer.IsRunning && !elapsed.IsVisible,
                            "Departure or stale ownership did not retire feedback and cancel the read.");
                    }
                    delayed.Release.TrySetResult();
                    await JoinIssuedPageAsync(pending);
                    await ui.DrainDispatchedAsyncVoidAsync();
                    string retiredText = elapsed.Text;
                    clock.Advance(300);
                    timer.FireQueued();
                    Require(!timer.IsRunning && !elapsed.IsVisible && elapsed.Text == retiredText && alerts.Titles.Count == 0,
                        "Completed feedback accepted a queued tick or raised an unexpected alert.");
                    if (completes)
                    {
                        Require(navigation.CurrentPage is Sr5CareerQualityReceiptPage
                            && JsonSerializer.Deserialize<Sr5CareerQualityCheckpoint>(backend.Payload)!.Phase == Sr5CareerCheckpointPhase.Applied,
                            "Verified recovery did not display the receipt and retain Applied custody.");
                        Require(delayed.Loads == 0 && delayed.Snapshots == 2 && delayed.Recoveries == 1,
                            "Later-save recovery repeated the initial editor/snapshot read or skipped readback.");
                        Require(!QualityButton(navigation.CurrentPage, "correct").IsEnabled
                            && QualityButton(navigation.CurrentPage, "acknowledge").IsEnabled,
                            "A recovered historical receipt must allow acknowledgement but disable undo.");
                    }
                    else
                        Require(navigation.CurrentPage == page && delayed.Reads == reads
                            && backend.ReadCount == journalReads && backend.MutationCount == writes,
                            "A late read navigated, repeated I/O or changed the checkpoint after retirement.");
                    Require(JsonSerializer.Serialize(files.Get(runtime.Id).Value!) == originalDocument,
                        "Read-only recovery changed the saved runner.");
                }
                finally
                {
                    delayed.Release.TrySetResult();
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await JoinIssuedPageAsync(pending);
                    if (ending == "workspace") await runtime.Presenter.LoadAsync(runtime.Id, default);
                }
            }
        });
    }

    private static async Task AssertQualityCheckpointReadsAsync(RunnerSessionSr5CareerQualityPresenter presenter,
        Sr5CareerQualityCheckpoint checkpoint, Sr5CareerQualityRecoveryStatus status,
        int snapshotReads = 1, int recoveries = 0)
    {
        var observed = new HeldCareerQualityRecoveryPresenter(presenter);
        observed.Release.TrySetResult();
        var authority = new Sr5CareerQualityCoordinator(observed, presenter);
        // A second operation must obtain a fresh snapshot, even at the same revision.
        for (int operation = 1; operation <= 2; operation++)
        {
            var result = await authority.ResolveCheckpointAsync(checkpoint);
            Require(result.Correction is null && result.Resolution?.Status == status
                && observed.Loads == 0 && observed.Snapshots == operation * snapshotReads
                && observed.Recoveries == operation * recoveries,
                "Checkpoint recovery reused an earlier observation, repeated its initial read or skipped verification.");
        }
        if (snapshotReads == 1)
        {
            var loadOnly = new HeldCareerQualityRecoveryPresenter(presenter) { SnapshotResult = (_, _) => null };
            loadOnly.Release.TrySetResult();
            var fallback = await new Sr5CareerQualityCoordinator(loadOnly, presenter).ResolveCheckpointAsync(checkpoint);
            Require(fallback.Correction is null && fallback.Resolution?.Status == status
                && loadOnly.Loads == 1 && loadOnly.Snapshots == 1 && loadOnly.Recoveries == 0,
                "A presenter without snapshot support lost its existing editor-based recovery route.");
        }
    }

    private static async Task AssertQualityRecoveryDriftAsync(RunnerSessionSr5CareerQualityPresenter presenter,
        Sr5CareerQualityCheckpoint checkpoint)
    {
        foreach (string change in new[] { "readback", "incomplete", "owner", "cancel" })
        {
            using var cancellation = new CancellationTokenSource();
            var owner = new QualityDisplayOwner(presenter);
            var observed = new HeldCareerQualityRecoveryPresenter(presenter);
            observed.Release.TrySetResult();
            observed.SnapshotResult = (read, snapshot) => snapshot is null ? null
                : change == "readback" && read == 2
                    ? snapshot with { Binding = snapshot.Binding with { ContentDigest = new string('a', 64) } }
                : change == "incomplete" && read == 1
                    ? snapshot with { Candidates = snapshot.Candidates.Concat(snapshot.Candidates.Take(1)).ToArray() }
                : snapshot;
            observed.AfterRecovery = () =>
            {
                if (change == "owner") owner.Revoked = true;
                if (change == "cancel") cancellation.Cancel();
            };
            var authority = new Sr5CareerQualityCoordinator(observed, owner);
            bool rejected = false;
            try
            {
                var result = await authority.ResolveCheckpointAsync(checkpoint, cancellation.Token);
                rejected = change is "readback" or "owner"
                    && result.Correction is null && result.Resolution?.Status == Sr5CareerQualityRecoveryStatus.OutcomeUnknown;
            }
            catch (OperationCanceledException) when (change == "cancel" && cancellation.IsCancellationRequested)
            {
                rejected = true;
            }
            catch (InvalidOperationException) when (change == "incomplete")
            {
                rejected = true;
            }
            Require(rejected && observed.Loads == 0
                && observed.Snapshots == (change == "readback" ? 2 : 1)
                && observed.Recoveries == (change == "incomplete" ? 0 : 1),
                $"Recovery accepted {change} drift or continued reading after losing authority.");
        }
    }

    internal static async Task RunCareerQualityAsync(string contentRoot)
    {
        foreach (var (culture, spend, gain, unchanged) in new[]
        {
            ("en-GB", "Spend 16 Karma", "Gain 8 Karma", "No Karma change"),
            ("de-AT", "16 Karma ausgeben", "8 Karma erhalten", "Karma unverändert"),
            ("es-ES", "Gastar 16 de Karma", "Ganar 8 de Karma", "Karma sin cambios")
        })
        {
            using var copyCulture = new QualityTestCulture(culture);
            Require(Sr5CareerQualityWizardPage.KarmaChangeLabel(-16) == spend
                && Sr5CareerQualityWizardPage.KarmaChangeLabel(8) == gain
                && Sr5CareerQualityWizardPage.KarmaChangeLabel(0) == unchanged,
                $"Quality cost direction or localization is incorrect for {culture}.");
        }
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (var (linked, failOutcomeRead) in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                var owners = new ControlledLinkedOwner();
                var scope = linked ? new OwnerScope("career-quality-linked") : OwnerScope.LocalSingleUser;
                owners.Set(scope);
                using var oldCulture = new QualityTestCulture(linked ? "de-AT" : "en-GB");
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                    careerQualityWorkspaceFactory: client => new AndroidCareerQualityAtomicWorkspace(client));
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await runtime.LoadRunnerAsync($"""
                    <character><name>Career quality runner</name><gameedition>SR5</gameedition>
                    <settings>{CharacterCreationBootstrapProfiles.PrioritySettingsProfileId}</settings>
                    <metatype>Human</metatype><metatypeguid>a53d885d-a4a4-443d-b6a6-b0a55b0a96c7</metatypeguid>
                    <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                    <created>True</created><karma>100</karma><nuyen>1000</nuyen>
                    <qualities/><improvements/><contacts/><expenses/><notes>Retain unrelated data</notes></character>
                    """);
                var presenter = new RunnerSessionSr5CareerQualityPresenter(runtime.Coordinator);
                var delayedApply = new DelayedCareerQualityApplyPresenter(presenter);
                var authority = new Sr5CareerQualityCoordinator(delayedApply, presenter);
                var editor = await authority.PrepareAsync() ?? throw new InvalidOperationException("Actual Core quality editor missing.");
                Require(editor.OwnerId == scope.NormalizedValue, "Device owner GUID replaced actual Core scope.");
                var originalOwner = runtime.Coordinator.State.DisplayOwnerContext;
                Require(await runtime.Coordinator.PrepareCareerQualityAsync() is null,
                    "Quality reads without explicit owner custody must stay unavailable.");
                var hubStore = new FileWorkspaceStore(runtime.StateDirectory);
                var beforeHub = (linked ? hubStore.Get(scope, runtime.Id) : hubStore.Get(runtime.Id)).Value!;
                var hub = await new RunnerSessionSr5CareerWizardPhoneAuthority(runtime.Coordinator).LoadAsync();
                Require(hub.IsReady, "Career hub projection unavailable: " + hub.Blocker);
                Require(hub.Snapshot!.Families.SelectMany(x => x.Actions)
                    .Single(x => x.ActionId == Chummer.Presentation.Overview.Sr5CareerWizardActionIds.ChangeQuality).CanOpen,
                    "The Career hub dropped a working quality route because it lost the original owner.");
                Require(!hub.Snapshot.Families.SelectMany(x => x.Actions)
                    .Single(x => x.ActionId == Chummer.Presentation.Overview.Sr5CareerWizardActionIds.EditKarmaExpense).CanOpen,
                    "An absent Karma expense must remain unavailable without hiding quality changes.");
                RequireSameRewardDocument(beforeHub,
                    (linked ? hubStore.Get(scope, runtime.Id) : hubStore.Get(runtime.Id)).Value!);
                var eligible = editor.Quotes.Single(x => x.Definition.Name == "Erased"
                    && x.Operation == CharacterCareerQualityOperation.AcquireLevel);
                Require(eligible.CanApply && eligible.RuleKarmaCost == 16, "Real Career cost or admission is wrong.");
                var displayOwner = new QualityDisplayOwner(presenter);
                var live = new Sr5CareerQualityLiveCheckpointAuthority(displayOwner, editor, () => presenter.Binding);
                var backend = new QualityDisplayBackend();
                var ownerBackend = new MemoryBackend();
                var journal = new Sr5CareerQualityCheckpointStore(backend, live, new Sr5CareerMutationOwnerStore(ownerBackend));
                var root = new ContentPage();
                var navigation = new NavigationPage(root);
                var choose = new Sr5CareerQualityWizardPage(runtime.Coordinator, editor, authority, journal, live);
                await navigation.PushAsync(choose, false);
                var window = new Window(navigation);
                using (var alerts = new IssuedPageAlerts(choose, window))
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(choose, "OnAppearing")));
                    var negative = editor.Quotes.First(x => x.CanApply && x.RuleKarmaCost < 0
                        && x.CharacterKarmaDelta == 0
                        && x.Operation == CharacterCareerQualityOperation.AcquireLevel);
                    SelectCareerQualityQuote(choose, editor, negative);
                    var summary = MinimalVisible(choose).OfType<Label>()
                        .Single(x => x.AutomationId == "sr5-career-quality-summary");
                    string unchanged = linked ? "Karma unverändert" : "No Karma change";
                    Require(summary.Text == $"{unchanged} · Karma 100 → 100",
                        "The real negative-quality rule value was presented as spendable Career Karma.");
                    SelectCareerQualityQuote(choose, editor, eligible);
                    string spend = linked ? "16 Karma ausgeben" : "Spend 16 Karma";
                    Require(summary.Text == $"{spend} · Karma 100 → 84",
                        "Positive quality display does not match the actual Core Karma delta.");
                    AssertQualityCopy(choose);
                    var review = MinimalVisible(choose).OfType<Button>().Single(x => x.AutomationId == "sr5-career-quality-review");
                    Require(review.IsEnabled, "Actual eligible quality cannot be reviewed.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked()));
                    Require(alerts.Titles.Count == 0, "Choose failed: " + string.Join("; ", alerts.Messages));
                }
                Require(navigation.CurrentPage is Sr5CareerQualityReviewPage, "Review did not advance the wizard.");
                var reviewPage = (Sr5CareerQualityReviewPage)navigation.CurrentPage;
                var otherRunner = await runtime.Client.ImportAsync(new WorkspaceImportDocument(beforeHub.Document.Content, "sr5"), default);
                Require((await runtime.Client.SaveAsync(otherRunner.Id, default)).Success, "SETUP: other runner could not be saved.");
                using (var alerts = new IssuedPageAlerts(reviewPage, window))
                {
                    await AppearQualityPageAsync(ui, reviewPage);
                    AssertQualityCopy(reviewPage);
                    await AssertQualityReviewRetirementAsync(ui, runtime, reviewPage, otherRunner.Id, displayOwner, backend, alerts);
                    var apply = MinimalVisible(reviewPage).OfType<Button>().Single(x => x.AutomationId == "sr5-career-quality-apply");
                    Require(apply.IsEnabled, "Exact owner-bound review cannot apply.");
                    await AssertQualityApplyingFeedbackAsync(ui, runtime, reviewPage, navigation, otherRunner.Id,
                        displayOwner, backend, live, journal, authority, delayedApply, returnDuringApply: linked,
                        failOutcomeRead: failOutcomeRead);
                    Require(alerts.Titles.Count == (failOutcomeRead && !linked ? 1 : 0),
                        "Apply showed an unexpected number of alerts.");
                }
                Require(navigation.CurrentPage is Sr5CareerQualityReceiptPage, "Saved quality did not advance to its receipt.");
                var receiptPage = (Sr5CareerQualityReceiptPage)navigation.CurrentPage;
                AssertQualityCopy(receiptPage);
                await AssertQualityReceiptRetirementAsync(ui, runtime, receiptPage, window, otherRunner.Id, displayOwner, backend);
                var store = new FileWorkspaceStore(runtime.StateDirectory);
                var saved = (linked ? store.Get(scope, runtime.Id) : store.Get(runtime.Id)).Value!;
                var xml = XElement.Parse(saved.Document.Content);
                Require(saved.ContentRevision == 2 && saved.SavedRevision == 2
                    && xml.Element("karma")!.Value == "84"
                    && xml.Element("qualities")!.Elements("quality").Single().Element("name")!.Value == "Erased"
                    && xml.Element("improvements")!.Elements("improvement").Any(x => x.Element("improvementttype")?.Value == "Erased")
                    && xml.Element("notes")!.Value == "Retain unrelated data", "Actual graph/budget was not saved exactly.");
                Require(journal.TryRead(out var applied, out var blocker), blocker);
                byte[] retained = JsonSerializer.SerializeToUtf8Bytes(saved);
                // Reconstruct the phone journal/presenter and read actual files.
                // This is managed cold readback, not an Android process-death claim.
                var reopenedPresenter = new RunnerSessionSr5CareerQualityPresenter(runtime.Coordinator);
                var reopenedAuthority = new Sr5CareerQualityCoordinator(reopenedPresenter, reopenedPresenter);
                var reopenedEditor = (await reopenedAuthority.PrepareAsync())!;
                var reopenedLive = new Sr5CareerQualityLiveCheckpointAuthority(reopenedPresenter, reopenedEditor, () => reopenedPresenter.Binding);
                var reopenedJournal = new Sr5CareerQualityCheckpointStore(backend, reopenedLive, new Sr5CareerMutationOwnerStore(ownerBackend));
                Require(reopenedJournal.TryRead(out var restored, out blocker), blocker);
                var resolution = await reopenedAuthority.ResolveAsync(restored);
                Require(resolution.Status == Sr5CareerQualityRecoveryStatus.AppliedVerified
                    && resolution.Receipt?.TransactionId == applied.Draft.TransactionId, "Cold readback lost the exact operation.");
                Require(retained.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(
                    (linked ? store.Get(scope, runtime.Id) : store.Get(runtime.Id)).Value)), "Readback replayed a write.");
                var correction = await reopenedAuthority.CorrectAsync(restored, resolution.Receipt!, Guid.NewGuid(), "Accidental selection");
                // Simulate process loss before retiring the phone journal: no
                // mutation result is retained by the reconstructed reader.
                var correctedPresenter = new RunnerSessionSr5CareerQualityPresenter(runtime.Coordinator);
                var correctedAuthority = new Sr5CareerQualityCoordinator(correctedPresenter, correctedPresenter);
                var correctedEditor = (await correctedAuthority.PrepareAsync())!;
                var correctedLive = new Sr5CareerQualityLiveCheckpointAuthority(correctedPresenter, correctedEditor, () => correctedPresenter.Binding);
                var correctedJournal = new Sr5CareerQualityCheckpointStore(backend, correctedLive, new Sr5CareerMutationOwnerStore(ownerBackend));
                Require(correctedJournal.TryRead(out var interrupted, out blocker), blocker);
                var correctionReadback = await correctedAuthority.ResolveCorrectionAsync(interrupted);
                Require(correctionReadback?.Correction.CorrectionId == correction.CorrectionId,
                    "The committed correction was not recovered from actual Core files.");
                var correctionReads = new HeldCareerQualityRecoveryPresenter(correctedPresenter);
                correctionReads.Release.TrySetResult();
                var combinedCorrection = await new Sr5CareerQualityCoordinator(correctionReads, correctedPresenter)
                    .ResolveCheckpointAsync(interrupted);
                Require(combinedCorrection.Resolution is null
                    && JsonSerializer.Serialize(combinedCorrection.Correction) == JsonSerializer.Serialize(correctionReadback)
                    && correctionReads.Loads == 0 && correctionReads.Snapshots == 1 && correctionReads.Recoveries == 0,
                    "Combined correction recovery did not preserve the exact inverse proof with one snapshot.");
                Require(correctedJournal.TryDeleteCorrected(Sr5CareerQualityCheckpointCas.From(interrupted),
                    correctionReadback!.Receipt, correctionReadback.Correction, out blocker), blocker);
                var final = (linked ? new FileWorkspaceStore(runtime.StateDirectory).Get(scope, runtime.Id)
                    : new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id)).Value!;
                var finalXml = XElement.Parse(final.Document.Content);
                Require(final.ContentRevision == 3 && final.SavedRevision == 3 && finalXml.Element("karma")!.Value == "100"
                    && !finalXml.Element("qualities")!.Elements().Any() && !finalXml.Element("expenses")!.Elements().Any(),
                    "Confirmed correction did not restore the actual saved values.");
                foreach (var page in navigation.Navigation.NavigationStack.OfType<NativePageBase>())
                    if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
                var historyBackend = new QualityDisplayBackend();
                historyBackend.Write(JsonSerializer.Serialize(applied));
                var historyStore = new Sr5CareerQualityCheckpointStore(historyBackend, live,
                    new Sr5CareerMutationOwnerStore(new MemoryBackend()));
                var historyPage = new Sr5CareerQualityReceiptPage(runtime.Coordinator, resolution.Receipt!, applied,
                    authority, historyStore, live);
                await navigation.PushAsync(historyPage, false);
                using (var dialogs = new QualityPageDialogs(historyPage, window))
                {
                    await AppearQualityPageAsync(ui, historyPage);
                    Require(!QualityButton(historyPage, "acknowledge").IsEnabled
                        && !QualityButton(historyPage, "correct").IsEnabled,
                        "A receipt retained before correction must offer neither acknowledgement nor another undo.");
                    await QueuedQualityClickAsync(ui, QualityButton(historyPage, "correct"));
                    Require(dialogs.PromptCount == 0, "A historical receipt opened an unavailable correction prompt.");
                    await QueuedQualityClickAsync(ui, QualityButton(historyPage, "acknowledge"));
                    Require(historyBackend.Read() == JsonSerializer.Serialize(applied) && dialogs.AlertCount == 0
                        && ReferenceEquals(navigation.CurrentPage, historyPage), "A stale receipt cleared the checkpoint after a correction.");
                    await navigation.PopAsync(false);
                }
                if (IssuedPageField<int>(historyPage, "_subscribed") != 0) IssuedPageLifecycle(historyPage, "OnDisappearing");
                await navigation.PushAsync(receiptPage, false);
                using var staleDialogs = new QualityPageDialogs(receiptPage, window);
                await AppearQualityPageAsync(ui, receiptPage);
                Label[] retainedReceiptValues = QualityMetricLabels(receiptPage);
                int readsBeforeOwnerChange = backend.ReadCount;
                owners.Set(new OwnerScope("career-quality-other"));
                owners.Set(scope);
                await QueuedQualityClickAsync(ui, QualityButton(receiptPage, "acknowledge"));
                await QueuedQualityClickAsync(ui, QualityButton(receiptPage, "correct"));
                Require(retainedReceiptValues.Length == 8 && retainedReceiptValues.All(label => string.IsNullOrEmpty(label.Text))
                    && QualityMetricLabels(receiptPage).Length == 0
                    && !QualityButton(receiptPage, "acknowledge").IsEnabled
                    && !QualityButton(receiptPage, "correct").IsEnabled
                    && backend.ReadCount == readsBeforeOwnerChange && staleDialogs.PromptCount == 0 && staleDialogs.AlertCount == 0,
                    "Owner ABA retained receipt values, dispatched acknowledgement or opened a stale prompt.");
                Require(reopenedPresenter.CurrentOwnerId == Guid.Empty, "A -> B -> A revived the prior phone owner session.");
                Require(await runtime.Coordinator.PrepareCareerQualityAsync(default, originalOwner) is null,
                    "A -> B -> A revived the captured quality-probe owner.");
                Require(owners.ActiveLeases == 0, "Phone quality flow retained an owner lease.");
                foreach (var page in navigation.Navigation.NavigationStack.OfType<NativePageBase>())
                    IssuedPageLifecycle(page, "OnDisappearing");
                ui.AssertHealthy();
                Console.WriteLine($"PASS Career quality {(linked ? "linked" : "local")} ({(failOutcomeRead ? "failed outcome read" : "normal outcome read")}): real review/apply 100→84 and correction 84→100, suspended Applying saving status, private values retired, no redispatch, away/back continuation fenced, stale queued clicks and prompt/read returns fenced, valid runner return and historical acknowledgement, owner ABA fence");
            }
        });
    }

    private static async Task AssertQualityApplyingFeedbackAsync(IssuedPageUiContext ui, NativeRewardRuntime runtime,
        Sr5CareerQualityReviewPage page, NavigationPage navigation, CharacterWorkspaceId otherRunner,
        QualityDisplayOwner owner, QualityDisplayBackend backend, ISr5CareerQualityCheckpointAuthority live,
        Sr5CareerQualityCheckpointStore journal, Sr5CareerQualityCoordinator authority,
        DelayedCareerQualityApplyPresenter delayed, bool returnDuringApply, bool failOutcomeRead)
    {
        var apply = IssuedElements(page).OfType<Button>().Single(button => button.AutomationId == "sr5-career-quality-apply");
        var feedback = (Label)typeof(Sr5CareerQualityReviewPage)
            .GetField("_blocker", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        var detailsCard = (Border)typeof(Sr5CareerQualityReviewPage)
            .GetField("_detailsCard", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        Label[] retained = QualityMetricLabels(page);
        Task? pending = ui.BeginAsyncVoid(() => SendQueuedQualityClick(apply));
        try
        {
            await delayed.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var applying = JsonSerializer.Deserialize<Sr5CareerQualityCheckpoint>(backend.Payload)!;
            Require(applying.Phase == Sr5CareerCheckpointPhase.Applying
                && !live.OwnsReviewed(applying) && live.OwnsCurrentRunner(applying),
                "SETUP: Apply must suspend after retiring Reviewed custody for the current runner.");
            Require(retained.Length == 8 && retained.All(label => string.IsNullOrEmpty(label.Text)),
                "Applying retained private review values after Reviewed custody ended.");
            AssertFeedback("Saving your quality change…");
            string retainedCheckpoint = backend.Payload;
            SendQueuedQualityClick(apply);
            Require(delayed.ConfirmCalls == 1 && backend.Payload == retainedCheckpoint,
                "A queued duplicate Apply redispatched or rewrote its Applying checkpoint.");

            owner.Revoked = true;
            RefreshQualityPage(page);
            AssertStale();
            SendQueuedQualityClick(apply);
            owner.Revoked = false;
            RefreshQualityPage(page);
            AssertFeedback("Saving your quality change…");

            await runtime.Presenter.LoadAsync(otherRunner, default);
            RefreshQualityPage(page);
            AssertStale();
            SendQueuedQualityClick(apply);
            await runtime.Presenter.LoadAsync(runtime.Id, default);
            RefreshQualityPage(page);
            AssertFeedback("Saving your quality change…");
            Require(delayed.ConfirmCalls == 1 && backend.Payload == retainedCheckpoint,
                "A foreign owner or runner changed the pending checkpoint or dispatched again.");

            delayed.Release.TrySetResult();
            await delayed.Committed.Task.WaitAsync(TimeSpan.FromSeconds(30));
            RefreshQualityPage(page);
            Require(runtime.Coordinator.State.ContentRevision == applying.Draft.ExpectedWorkspaceRevision + 1
                && runtime.Coordinator.State.SavedRevision == runtime.Coordinator.State.ContentRevision,
                "SETUP: actual Core commit must advance the clean revision before receipt verification resumes.");
            AssertFeedback("Saving your quality change…");
            SendQueuedQualityClick(apply);
            Require(delayed.ConfirmCalls == 1, "Receipt verification allowed another Apply.");

            if (returnDuringApply)
            {
                long oldAppearance = IssuedPageField<long>(page, "_appearanceGeneration");
                IssuedPageLifecycle(page, "OnDisappearing");
                await navigation.PopAsync(false);
                await navigation.PushAsync(page, false);
                IssuedPageLifecycle(page, "OnAppearing");
                RefreshQualityPage(page);
                Require(IssuedPageField<long>(page, "_appearanceGeneration") > oldAppearance,
                    "SETUP: Applying must cross an actual away/back appearance.");
                AssertFeedback("Go back to Qualities to check the saved change.");
            }
            var stack = navigation.Navigation.NavigationStack.ToArray();
            int failedOutcomeReads = 0;
            if (failOutcomeRead)
            {
                backend.BeforeRead = () =>
                {
                    Interlocked.Increment(ref failedOutcomeReads);
                    throw new InvalidOperationException("Deferred quality outcome read failed.");
                };
            }
            delayed.ReceiptRelease.TrySetResult();
            await JoinIssuedPageAsync(pending);
            pending = null;
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(typeof(Sr5CareerQualityReviewPage)
                .GetField("_saving", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(page) is false,
                "A completed quality action retained its Saving state.");
            if (returnDuringApply || failOutcomeRead)
                AssertFeedback("Go back to Qualities to check the saved change.");
            if (failOutcomeRead)
            {
                Require(failedOutcomeReads == 1 && backend.Payload == retainedCheckpoint
                    && live.OwnsCurrentRunner(applying),
                    "The deferred outcome-read failure lost Applying custody or changed its checkpoint.");
                Require(runtime.Coordinator.State.ContentRevision == applying.Draft.ExpectedWorkspaceRevision + 1
                    && runtime.Coordinator.State.SavedRevision == runtime.Coordinator.State.ContentRevision,
                    "The outcome-read failure changed the original saved revision.");
            }
            SendQueuedQualityClick(apply);
            Require(delayed.ConfirmCalls == 1, "A completed quality action was dispatched again.");
            if (returnDuringApply || failOutcomeRead)
            {
                Require(ReferenceEquals(navigation.CurrentPage, page)
                    && navigation.Navigation.NavigationStack.SequenceEqual(stack),
                    "A departed or failed Applying continuation changed navigation.");
                Require(journal.TryRead(out var applied, out var blocker), blocker);
                var resolution = await authority.ResolveAsync(applied);
                Require(resolution.Status == Sr5CareerQualityRecoveryStatus.AppliedVerified && resolution.Receipt is not null,
                    "The departed or failed Apply did not retain a verifiable receipt without redispatch.");
                if (applied.Phase == Sr5CareerCheckpointPhase.Applying)
                {
                    Require(journal.TryRecordAuthoritativeResolution(Sr5CareerQualityCheckpointCas.From(applied),
                        resolution, out applied, out blocker), blocker);
                }
                IssuedPageLifecycle(page, "OnDisappearing");
                await navigation.PushAsync(new Sr5CareerQualityReceiptPage(runtime.Coordinator, resolution.Receipt!,
                    applied, authority, journal, live), false);
            }
        }
        finally
        {
            backend.BeforeRead = null;
            owner.Revoked = false;
            delayed.Release.TrySetResult();
            delayed.ReceiptRelease.TrySetResult();
            if (pending is not null) await JoinIssuedPageAsync(pending);
        }

        void AssertStale() => AssertFeedback("These choices are out of date. Reopen the quality list for the runner you want to change.");
        void AssertFeedback(string message)
        {
            Require(feedback.Text == Sr5CareerFlowStrings.Text(message)
                && !apply.IsEnabled && !detailsCard.IsVisible
                && QualityMetricLabels(page).Length == 0,
                "Applying showed incorrect status, exposed review values or enabled Apply.");
            AssertQualityCopy(page);
        }
    }

    private static async Task AssertQualityReviewRetirementAsync(IssuedPageUiContext ui, NativeRewardRuntime runtime,
        Sr5CareerQualityReviewPage page, CharacterWorkspaceId otherRunner, QualityDisplayOwner owner,
        QualityDisplayBackend backend, IssuedPageAlerts alerts)
    {
        var apply = IssuedElements(page).OfType<Button>().Single(button => button.AutomationId == "sr5-career-quality-apply");
        foreach (bool switchRunner in new[] { false, true })
        {
            Label[] retained = QualityMetricLabels(page);
            Require(retained.Length == 8 && apply.IsEnabled, "SETUP: valid review values are missing.");
            string checkpoint = backend.Payload;
            if (switchRunner)
            {
                await runtime.Presenter.LoadAsync(otherRunner, default);
                await ui.DrainDispatchedAsyncVoidAsync();
                IssuedPageLifecycle(page, "OnDisappearing");
                Task appearing = AppearQualityPageAsync(ui, page);
                Require(retained.All(label => string.IsNullOrEmpty(label.Text)),
                    "Reappearing review exposed the previous runner while initialization was pending.");
                await appearing;
            }
            else owner.Revoked = true;
            int reads = backend.ReadCount;
            // Deliver the registered callback even if a coordinator refresh has
            // already disabled the button. The callback must recheck authority.
            await QueuedQualityClickAsync(ui, apply);
            Require(retained.All(label => string.IsNullOrEmpty(label.Text)) && QualityMetricLabels(page).Length == 0
                && !apply.IsEnabled && backend.ReadCount == reads && backend.Payload == checkpoint && alerts.Titles.Count == 0,
                $"A stale {(switchRunner ? "runner" : "owner")} review kept values or started Apply.");
            if (switchRunner) await runtime.Presenter.LoadAsync(runtime.Id, default);
            else owner.Revoked = false;
            RefreshQualityPage(page);
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(QualityMetricLabels(page).Length == 8 && apply.IsEnabled,
                "Returning to a current valid review did not restore its details and Apply.");
        }
    }

    private static async Task AssertQualityReceiptRetirementAsync(IssuedPageUiContext ui, NativeRewardRuntime runtime,
        Sr5CareerQualityReceiptPage page, Window window, CharacterWorkspaceId otherRunner,
        QualityDisplayOwner owner, QualityDisplayBackend backend)
    {
        using var dialogs = new QualityPageDialogs(page, window);
        await AppearQualityPageAsync(ui, page);
        string checkpoint = backend.Payload;
        foreach (bool switchRunner in new[] { false, true })
        {
            Label[] retained = QualityMetricLabels(page);
            Require(retained.Length == 8 && QualityButton(page, "correct").IsEnabled
                && QualityButton(page, "acknowledge").IsEnabled, "SETUP: valid receipt actions are missing.");
            if (switchRunner)
            {
                await runtime.Presenter.LoadAsync(otherRunner, default);
                await ui.DrainDispatchedAsyncVoidAsync();
                IssuedPageLifecycle(page, "OnDisappearing");
                Task appearing = AppearQualityPageAsync(ui, page);
                Require(retained.All(label => string.IsNullOrEmpty(label.Text)),
                    "Reappearing receipt exposed the previous runner while initialization was pending.");
                await appearing;
            }
            else owner.Revoked = true;
            int reads = backend.ReadCount;
            await QueuedQualityClickAsync(ui, QualityButton(page, "correct"));
            await QueuedQualityClickAsync(ui, QualityButton(page, "acknowledge"));
            AssertRetired(retained);
            Require(backend.ReadCount == reads && backend.Payload == checkpoint
                && dialogs.PromptCount == 0 && dialogs.AlertCount == 0,
                "A stale receipt read the journal or opened a prompt.");
            if (switchRunner) await runtime.Presenter.LoadAsync(runtime.Id, default);
            else owner.Revoked = false;
            RefreshQualityPage(page);
            await ui.DrainDispatchedAsyncVoidAsync();
        }

        // A prompt holds the action gate, so no coordinator refresh can rescue
        // the page. Its continuation must retire the old values itself.
        var reason = new TaskCompletionSource<Action<string?>>(TaskCreationOptions.RunContinuationsAsynchronously);
        dialogs.Prompt = answer => reason.TrySetResult(answer);
        Label[] beforePrompt = QualityMetricLabels(page);
        Task pending = ui.BeginAsyncVoid(() => SendQueuedQualityClick(QualityButton(page, "correct")));
        Action<string?> answer = await reason.Task.WaitAsync(TimeSpan.FromSeconds(10));
        owner.Revoked = true;
        answer("Retained prompt owner changed");
        await JoinIssuedPageAsync(pending);
        AssertRetired(beforePrompt);
        Require(dialogs.PromptCount == 1 && dialogs.AlertCount == 0 && backend.Payload == checkpoint,
            "An owner change during the reason prompt reached confirmation or mutation.");
        owner.Revoked = false;
        RefreshQualityPage(page);
        await ui.DrainDispatchedAsyncVoidAsync();

        var confirmation = new TaskCompletionSource<AlertArguments>(TaskCreationOptions.RunContinuationsAsynchronously);
        dialogs.Prompt = complete => complete("Retained confirmation runner changed");
        dialogs.Confirm = args => confirmation.TrySetResult(args);
        Label[] beforeConfirmation = QualityMetricLabels(page);
        pending = ui.BeginAsyncVoid(() => SendQueuedQualityClick(QualityButton(page, "correct")));
        AlertArguments confirm = await confirmation.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.Presenter.LoadAsync(otherRunner, default);
        confirm.SetResult(true);
        await JoinIssuedPageAsync(pending);
        AssertRetired(beforeConfirmation);
        Require(dialogs.PromptCount == 2 && dialogs.AlertCount == 1 && backend.Payload == checkpoint,
            "A runner switch during confirmation reached correction or presented late result UI.");
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        RefreshQualityPage(page);
        await ui.DrainDispatchedAsyncVoidAsync();

        Label[] beforeRead = QualityMetricLabels(page);
        backend.BeforeRead = () => owner.Revoked = true;
        await QueuedQualityClickAsync(ui, QualityButton(page, "acknowledge"));
        AssertRetired(beforeRead);
        Require(dialogs.AlertCount == 1 && backend.Payload == checkpoint,
            "An owner change during acknowledgement deleted the checkpoint or showed a late failure.");
        owner.Revoked = false;
        RefreshQualityPage(page);
        Require(QualityMetricLabels(page).Length == 8 && QualityButton(page, "correct").IsEnabled
            && QualityButton(page, "acknowledge").IsEnabled, "The valid receipt was not usable after stale callbacks.");

        void AssertRetired(Label[] labels)
        {
            Require(labels.Length == 8 && labels.All(label => string.IsNullOrEmpty(label.Text))
                && QualityMetricLabels(page).Length == 0 && !QualityButton(page, "correct").IsEnabled
                && !QualityButton(page, "acknowledge").IsEnabled,
                "A retained receipt kept old detail values or enabled actions after losing custody.");
        }
    }

    private static Label[] QualityMetricLabels(Page page)
        => IssuedElements(page).OfType<Grid>().SelectMany(grid => grid.Children.OfType<Label>()).ToArray();

    private static Button QualityButton(Page page, string action)
        => IssuedElements(page).OfType<Button>().Single(button => button.AutomationId == "sr5-career-quality-receipt-" + action);

    private static void RefreshQualityPage(NativePageBase page)
        => page.GetType().GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.Invoke(page, null);

    private static Task AppearQualityPageAsync(IssuedPageUiContext ui, NativePageBase page)
        => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => page.GetType().GetMethod("OnAppearing",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.Invoke(page, null)));

    private static async Task QueuedQualityClickAsync(IssuedPageUiContext ui, Button button)
    {
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SendQueuedQualityClick(button)));
        await ui.DrainDispatchedAsyncVoidAsync();
    }

    private static void SendQueuedQualityClick(Button button)
    {
        Type element = typeof(Button).Assembly.GetType("Microsoft.Maui.Controls.Internals.IButtonElement", true)!;
        element.GetMethod("PropagateUpClicked")!.Invoke(button, null);
    }

    private sealed class QualityDisplayOwner(ISr5CareerCheckpointOwnerAuthority inner) : ISr5CareerCheckpointOwnerAuthority
    {
        internal volatile bool Revoked;
        public Guid CurrentOwnerId => Revoked ? Guid.Empty : inner.CurrentOwnerId;
    }

    private sealed class DelayedCareerQualityApplyPresenter(ISr5CareerQualityPresenter inner) : ISr5CareerQualityPresenter
    {
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Committed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource ReceiptRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int ConfirmCalls;
        public Sr5CareerRunnerBinding Binding => inner.Binding;
        public Task<CareerQualityEditorState?> LoadAsync(CancellationToken ct) => inner.LoadAsync(ct);
        public Task<CareerQualityAuthoritySnapshot?> ReadRecoverySnapshotAsync(CancellationToken ct)
            => inner.ReadRecoverySnapshotAsync(ct);
        public Task<CharacterCareerQualityCommitResult?> RecoverReceiptAsync(CharacterCareerQualityPlan plan, CancellationToken ct)
            => inner.RecoverReceiptAsync(plan, ct);
        public Task<CareerQualityReview> ReviewAsync(CareerQualityDraft draft, CancellationToken ct) => inner.ReviewAsync(draft, ct);
        public async Task<CareerQualityConfirmation> ConfirmAndRefreshAsync(CareerQualityReview review, Guid id,
            DateTime date, CancellationToken ct)
        {
            Interlocked.Increment(ref ConfirmCalls);
            Entered.TrySetResult();
            await Release.Task.WaitAsync(ct);
            var confirmation = await inner.ConfirmAndRefreshAsync(review, id, date, ct);
            Committed.TrySetResult();
            await ReceiptRelease.Task.WaitAsync(ct);
            return confirmation;
        }
        public Task<CareerQualityCorrectionConfirmation> CorrectAndRefreshAsync(CareerQualityCorrectionRequest request,
            CancellationToken ct) => inner.CorrectAndRefreshAsync(request, ct);
    }

    private sealed class HeldCareerQualityRecoveryPresenter(ISr5CareerQualityPresenter inner)
        : ISr5CareerQualityPresenter
    {
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationToken ReadToken;
        internal bool HeldOffUiThread;
        internal int Reads;
        internal int Loads;
        internal int Snapshots;
        internal int Recoveries;
        internal Func<int, CareerQualityAuthoritySnapshot?, CareerQualityAuthoritySnapshot?>? SnapshotResult;
        internal Action? AfterRecovery;
        private int _held;
        public Sr5CareerRunnerBinding Binding => inner.Binding;
        public Task<CareerQualityEditorState?> LoadAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Interlocked.Increment(ref Reads);
            Interlocked.Increment(ref Loads);
            return inner.LoadAsync(ct);
        }
        public async Task<CareerQualityAuthoritySnapshot?> ReadRecoverySnapshotAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            bool offUiThread = SynchronizationContext.Current is not IssuedPageUiContext;
            Interlocked.Increment(ref Reads);
            int read = Interlocked.Increment(ref Snapshots);
            var result = await inner.ReadRecoverySnapshotAsync(ct).ConfigureAwait(false);
            await HoldAsync(ct, offUiThread);
            return SnapshotResult is { } transform ? transform(read, result) : result;
        }
        private async Task HoldAsync(CancellationToken ct, bool offUiThread)
        {
            if (Interlocked.Exchange(ref _held, 1) != 0) return;
            ReadToken = ct;
            HeldOffUiThread = offUiThread;
            Entered.TrySetResult();
            // Deliberately return an already-read value after cancellation to
            // exercise the page's stale-result guard, without polling or sleeps.
            await Release.Task.ConfigureAwait(false);
        }
        public async Task<CharacterCareerQualityCommitResult?> RecoverReceiptAsync(CharacterCareerQualityPlan plan, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Interlocked.Increment(ref Reads);
            Interlocked.Increment(ref Recoveries);
            var result = await inner.RecoverReceiptAsync(plan, ct).ConfigureAwait(false);
            AfterRecovery?.Invoke();
            return result;
        }
        public Task<CareerQualityReview> ReviewAsync(CareerQualityDraft draft, CancellationToken ct)
            => throw new InvalidOperationException("Recovery must not review a new change.");
        public Task<CareerQualityConfirmation> ConfirmAndRefreshAsync(CareerQualityReview review, Guid id, DateTime date, CancellationToken ct)
            => throw new InvalidOperationException("Recovery must not apply or replay a change.");
        public Task<CareerQualityCorrectionConfirmation> CorrectAndRefreshAsync(CareerQualityCorrectionRequest request, CancellationToken ct)
            => throw new InvalidOperationException("Recovery must not undo a change.");
    }

    private sealed class QualityDisplayBackend : ISr5CareerCheckpointBackend
    {
        private string _payload = string.Empty;
        private int _reads;
        private int _mutations;
        internal Action? BeforeRead;
        internal int ReadCount => Volatile.Read(ref _reads);
        internal int MutationCount => Volatile.Read(ref _mutations);
        internal string Payload => _payload;
        public string Read()
        {
            Interlocked.Increment(ref _reads);
            Interlocked.Exchange(ref BeforeRead, null)?.Invoke();
            return _payload;
        }
        public void Write(string payload) { Interlocked.Increment(ref _mutations); _payload = payload; }
        public void Remove() { Interlocked.Increment(ref _mutations); _payload = string.Empty; }
    }

#pragma warning disable CS0618 // Same locked MAUI presentation transport as IssuedPageAlerts; additionally answers prompts.
    private sealed class QualityPageDialogs : IDisposable
    {
        private readonly Page _page;
        private readonly bool _priorEnabled;
        private readonly object _manager;
        private readonly FieldInfo _subscription;
        private readonly object? _priorSubscription;
        internal Action<Action<string?>>? Prompt;
        internal Action<AlertArguments>? Confirm;
        internal int PromptCount, AlertCount;
        internal QualityPageDialogs(Page page, Window window)
        {
            _page = page;
            _priorEnabled = ((IVisualElementController)page).IsPlatformEnabled;
            Require(ReferenceEquals(page.GetParentWindow(), window), "SETUP: quality page has no containing Window.");
            _manager = typeof(Window).GetProperty("AlertManager", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(window)!;
            _subscription = _manager.GetType().GetField("_subscription", BindingFlags.Instance | BindingFlags.NonPublic)!;
            _priorSubscription = _subscription.GetValue(_manager);
            object transport = DispatchProxy.Create(_subscription.FieldType, typeof(QualityPageDialogTransport));
            ((QualityPageDialogTransport)transport).Requested = (source, method, args) =>
            {
                Require(ReferenceEquals(source, page), "Unrelated page reached quality dialog transport.");
                if (method == "OnPromptRequested")
                {
                    PromptCount++;
                    Action<string?> answer = value => args.GetType().GetMethod("SetResult", [typeof(string)])!.Invoke(args, [value]);
                    if (Prompt is { } prompt) prompt(answer);
                    else answer(null);
                }
                else if (method == "OnAlertRequested" && args is AlertArguments alert)
                {
                    AlertCount++;
                    if (!string.IsNullOrEmpty(alert.Accept) && Confirm is { } confirm) confirm(alert);
                    else alert.SetResult(false);
                }
                else throw new InvalidOperationException("Unexpected quality dialog request: " + method);
            };
            _subscription.SetValue(_manager, transport);
            ((IVisualElementController)page).IsPlatformEnabled = true;
        }
        public void Dispose()
        {
            try { _subscription.SetValue(_manager, _priorSubscription); }
            finally { ((IVisualElementController)_page).IsPlatformEnabled = _priorEnabled; }
        }
    }
#pragma warning restore CS0618

    private static void AssertQualityCopy(Page page)
    {
        string text = string.Join("\n", MinimalVisible(page).OfType<Label>().Select(x => x.Text));
        Require(!Regex.IsMatch(text, @"\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b|\b[0-9a-f]{64}\b", RegexOptions.IgnoreCase),
            "Ordinary quality screen exposes machine identifiers.");
    }

    private sealed class QualityTestCulture : IDisposable
    {
        private readonly CultureInfo _before = CultureInfo.CurrentUICulture;
        public QualityTestCulture(string culture)
            => CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        public void Dispose() => CultureInfo.CurrentUICulture = _before;
    }
}

// DispatchProxy requires a publicly visible base for MAUI's internal interface.
public class QualityPageDialogTransport : DispatchProxy
{
    internal Action<Page, string, object>? Requested;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method?.ReturnType != typeof(void) || args is not [Page page, object request])
            throw new InvalidOperationException("Unexpected quality presentation transport request.");
        (Requested ?? throw new InvalidOperationException("Quality dialog transport is unconfigured."))(page, method.Name, request);
        return null;
    }
}
