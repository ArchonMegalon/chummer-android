using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunBeforeRunEdgeConfirmProgressAsync(string contentRoot)
    {
        foreach (string departure in new[] { "stay", "leave", "return" })
            await RunBeforeRunEdgeConfirmCaseAsync(contentRoot, departure);
        foreach (string departure in new[] { "leave", "return", "covered", "modal" })
            await RunBeforeRunEdgeConfirmCaseAsync(contentRoot, departure, HeldEdgeConfirmWriteOutcome.Persist);
        foreach (string departure in new[] { "stay", "leave", "return", "modal" })
            await RunBeforeRunEdgeConfirmCaseAsync(contentRoot, departure, HeldEdgeConfirmWriteOutcome.FailReadback);
        await RunBeforeRunEdgeConfirmCaseAsync(contentRoot, "stay", HeldEdgeConfirmWriteOutcome.Apply);
        await RunBeforeRunEdgeConfirmCaseAsync(contentRoot, "stay", HeldEdgeConfirmWriteOutcome.DispatchUnknown);
    }

    private static async Task RunBeforeRunEdgeConfirmCaseAsync(
        string contentRoot, string departure,
        HeldEdgeConfirmWriteOutcome outcome = HeldEdgeConfirmWriteOutcome.Refuse)
    {
        using var ui = new IssuedPageUiContext();
        using var backend = new HeldEdgeConfirmBackend(outcome);
        NativeRewardRuntime? runtime = null;
        Sr5TableWizardReviewPage? page = null;
        NavigationPage? navigation = null;
        Window? window = null;
        IssuedPageAlerts? alerts = null;
        AfterRunCalendarProjectionProxy? probe = null;
        HeldEdgeConfirmCommandClient? commandProbe = null;
        FieldInfo? clientField = null;
        object? originalClient = null;
        Button? confirm = null;
        string originalJournal = "";
        Sr5TableWizardTransactionJournal? originalReview = null;
        async Task CoverAsync(NativePageBase reviewPage, bool modal)
        {
            long appearance = IssuedPageField<long>(reviewPage, "_appearanceGeneration");
            var cover = new ContentPage();
            if (modal) await navigation!.Navigation.PushModalAsync(cover, animated: false);
            else await navigation!.PushAsync(cover, animated: false);
            Require(appearance > 0 && IssuedPageField<long>(reviewPage, "_appearanceGeneration") == appearance
                && IssuedPageField<int>(reviewPage, "_subscribed") != 0
                && ReferenceEquals(modal ? reviewPage.Navigation.ModalStack.LastOrDefault()
                    : reviewPage.Navigation.NavigationStack.LastOrDefault(), cover),
                "SETUP: navigation must cover the page before its disappearance callback.");
        }

        int uiThread = 0;
        var failures = new List<Exception>();
        var launched = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await ui.RunAsync(async () =>
            {
                uiThread = Environment.CurrentManagedThreadId;
                runtime = new NativeRewardRuntime(contentRoot);
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync("""
                    <character><name>Before Run Edge confirm regression</name><gameedition>SR5</gameedition>
                    <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                    <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                    <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                    <created>True</created><karma>30</karma><nuyen>1000</nuyen>
                    <attributes><attribute><name>EDG</name><base>4</base><karma>0</karma><totalvalue>4</totalvalue></attribute></attributes>
                    <edgeused>1</edgeused><gears/><contacts/><expenses/><improvements/>
                    <notes>Preserve unrelated preparation data</notes></character>
                    """);
                await runtime.Coordinator.SwitchWorkspaceAsync(
                    runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.BeforeRun);
                navigation = new NavigationPage(parent);
                window = new Window(navigation);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(parent, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();
                var session = (Sr5TableWizardSession)typeof(Sr5TableWizardPage)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(parent)!;
                Require(session.TrySelect(session.State.Snapshot.Actions.Single(
                    x => x.Identity.Kind == Sr5TableWizardActionKind.SpendEdge).Identity),
                    "SETUP: select the real Before Run Spend Edge quote.");
                if (departure == "stay" && outcome == HeldEdgeConfirmWriteOutcome.Refuse)
                {
                    using var drafts = new HeldEdgeConfirmBackend(outcome);
                    var draftStore = new Sr5TableWizardTransactionStore(drafts);
                    var quote = new Sr5TableWizardQuotePage(runtime.Coordinator, session, draftStore);
                    await navigation.PushAsync(quote, animated: false);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(quote, "OnAppearing")));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    var open = IssuedElements(quote).OfType<Button>().Single(
                        x => x.AutomationId == "sr5-table-wizard-open-review");
                    foreach (bool modal in new[] { false, true })
                    {
                        await CoverAsync(quote, modal);
                        ((IButtonController)open).SendClicked();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(drafts.WriteAttempts == 0 && drafts.Payload.Length == 0
                            && !navigation.Navigation.NavigationStack.OfType<Sr5TableWizardReviewPage>().Any(),
                            "A covered quote must not replace the draft or open a review.");
                        if (modal) await navigation.Navigation.PopModalAsync(animated: false);
                        else await navigation.PopAsync(animated: false);
                    }
                    IssuedPageLifecycle(quote, "Refresh");
                    ((IButtonController)open).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(drafts.WriteAttempts == 0 && ReferenceEquals(navigation.Navigation.NavigationStack.Last(), quote),
                        "A detached button must not open the replacement quote.");
                    var current = IssuedElements(quote).OfType<Button>().Single(
                        x => x.AutomationId == "sr5-table-wizard-open-review");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)current).SendClicked()));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(drafts.WriteAttempts == 1
                        && navigation.Navigation.NavigationStack.Last() is Sr5TableWizardReviewPage,
                        "The same quote must open one real review when uncovered.");
                    IssuedPageLifecycle(quote, "OnDisappearing");
                    await navigation.PopAsync(animated: false);
                    await navigation.PopAsync(animated: false);
                }
                var entry = runtime.Coordinator.CaptureBeforeRunEntry()!;
                var transactions = new Sr5TableWizardTransactionStore(backend);
                Require(transactions.TryWriteReview(session, entry.Runner.OwnerId, Guid.NewGuid(), out var review,
                    runtime.Coordinator.State.DisplayOwnerContext?.Owner.NormalizedValue),
                    "SETUP: the real typed store must persist an exact reviewed journal.");
                originalJournal = backend.Payload;
                originalReview = review;
                page = new Sr5TableWizardReviewPage(runtime.Coordinator, session, transactions, review!);
                IssuedPageLifecycle(parent, "OnDisappearing");
                await navigation.PushAsync(page);
                alerts = new IssuedPageAlerts(page, window);
                await alerts.PreflightAsync();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();
                confirm = IssuedElements(page).OfType<Button>().Single(
                    x => x.AutomationId == "sr5-table-wizard-confirm");
                Require(confirm.IsEnabled && page.AutomationId == Sr5CareerWizardRoutes.BeforeRunReview,
                    "SETUP: the shipping Before Run table review must admit confirmation.");

                // Only the positive case forwards a real command to the fixture's
                // in-process Core client. All existing refusal cases keep their guard.
                bool invokesCoordinator = outcome is HeldEdgeConfirmWriteOutcome.Apply
                    or HeldEdgeConfirmWriteOutcome.DispatchUnknown;
                var client = invokesCoordinator
                    ? DispatchProxy.Create<IAfterRunCalendarProjectionClient, HeldEdgeConfirmCommandClient>()
                    : DispatchProxy.Create<IAfterRunCalendarProjectionClient, AfterRunCalendarProjectionProxy>();
                probe = (AfterRunCalendarProjectionProxy)(object)client;
                commandProbe = probe as HeldEdgeConfirmCommandClient;
                probe.Inner = runtime.Client;
                probe.PauseProjection = false;
                probe.MutationFault = outcome switch
                {
                    HeldEdgeConfirmWriteOutcome.Apply => null,
                    HeldEdgeConfirmWriteOutcome.DispatchUnknown => "queued",
                    _ => "before-dispatch"
                };
                clientField = typeof(CharacterOverviewPresenter).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
                originalClient = clientField.GetValue(runtime.Presenter);
                clientField.SetValue(runtime.Presenter, client);
                runtime.Coordinator.ResetWizardMutationObservation();
                if (departure == "stay" && outcome == HeldEdgeConfirmWriteOutcome.Refuse)
                {
                    int writes = backend.WriteAttempts;
                    foreach (bool modal in new[] { false, true })
                    {
                        await CoverAsync(page!, modal);
                        ((IButtonController)confirm).SendClicked();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(confirm.IsEnabled && backend.WriteAttempts == writes && backend.Payload == originalJournal
                            && probe.ApplyCalls == 0 && !runtime.Coordinator.WizardMutationDispatched && alerts.Titles.Count == 0,
                            "A covered review must not consume Confirm, claim an action or dispatch Edge use.");
                        if (modal) await navigation.Navigation.PopModalAsync(animated: false);
                        else await navigation.PopAsync(animated: false);
                    }
                }
                backend.HoldNextWrite();
            }).WaitAsync(TimeSpan.FromSeconds(30));

            var store = new FileWorkspaceStore(runtime!.StateDirectory);
            var originalDocument = store.Get(runtime.Id).Value!;
            int writesBefore = backend.WriteAttempts;
            try
            {
                // Admission runs on the real managed UI pump. The watchdog and
                // release run outside it, so synchronous old code cannot hang us.
                ui.Post(_ =>
                {
                    try { launched.TrySetResult(ui.BeginAsyncVoid(() => ((IButtonController)confirm!).SendClicked())); }
                    catch (Exception error) { launched.TrySetException(error); }
                }, null);
                await backend.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await EdgeConfirmOnUiAsync(ui, () =>
                {
                    Require(launched.Task.IsCompletedSuccessfully && !launched.Task.Result.IsCompleted,
                        "Confirmation must yield while the real store transition is held.");
                    Require(backend.HeldThread != uiThread,
                        "TryBeginApplying must not block the UI thread.");
                    Require(backend.HeldJournal is { } claimed && claimed.IsExact()
                        && claimed.Phase == Sr5TableWizardTransactionPhase.Applying
                        && claimed.Quote.Identity.Kind == Sr5TableWizardActionKind.SpendEdge
                        && claimed == Sr5TableWizardTypedTransactionPresenter.BeginApplying(originalReview!),
                        "The held write must be the actual typed Edge Reviewed-to-Applying transition.");
                    // The typed store holds ProcessSync until release. Inspect only
                    // lock-free backend snapshots while admission is pending.
                    Require(backend.Payload == (outcome == HeldEdgeConfirmWriteOutcome.Refuse
                            ? originalJournal : backend.HeldPayload),
                        "The held backend must expose the original bytes or the exact persisted Applying claim.");
                    Require(confirm is { IsEnabled: false }
                        && IssuedElements(page!).OfType<Label>().Any(x => x.IsVisible
                            && x.AutomationId == "sr5-table-wizard-saving"
                            && x.Text == Sr5CareerFlowStrings.Text("Saving runner…")),
                        "Progress must be visible and Confirm disabled before the held transition is released.");
                    Require(probe!.ApplyCalls == 0 && !runtime.Coordinator.WizardMutationDispatched,
                        "A held table journal must not dispatch Edge use.");
                    for (int click = 0; click < 3; click++)
                        ((IButtonController)confirm!).SendClicked();
                    Require(backend.WriteAttempts == writesBefore + 1 && probe.ApplyCalls == 0,
                        "Repeated Confirm clicks must not start another transition or dispatch.");
                    return Task.CompletedTask;
                }).WaitAsync(TimeSpan.FromSeconds(2));

                bool eventProcessed = false;
                await EdgeConfirmOnUiAsync(ui, async () =>
                {
                    eventProcessed = true; // A second queued UI event, still before release.
                    if (departure == "stay") return;
                    if (departure is "covered" or "modal")
                    {
                        await CoverAsync(page!, departure == "modal");
                        return;
                    }
                    IssuedPageLifecycle(page!, "OnDisappearing");
                    await navigation!.PushAsync(new ContentPage());
                    if (departure == "return")
                    {
                        await navigation.PopAsync();
                        ui.AttachAsyncVoid(launched.Task.Result, () => IssuedPageLifecycle(page!, "OnAppearing"));
                    }
                    Require(probe!.ApplyCalls == 0 && !runtime.Coordinator.WizardMutationDispatched
                        && backend.Payload == (outcome == HeldEdgeConfirmWriteOutcome.Refuse
                            ? originalJournal : backend.HeldPayload),
                        "Leaving or returning while held must preserve the backend snapshot without dispatch.");
                    Require(confirm is { IsEnabled: false } && alerts!.Titles.Count == 0
                        && !IssuedElements(page!).OfType<View>().Any(x => x.IsVisible
                            && x.AutomationId == "sr5-table-wizard-saving"),
                        "Leaving or returning must retire stale saving controls without enabling Confirm or showing alerts.");
                    Require(backend.WriteAttempts == writesBefore + 1 && backend.RemoveAttempts == 0,
                        "Departure and reappearance must not block on or mutate the held store.");
                }).WaitAsync(TimeSpan.FromSeconds(2));
                Require(eventProcessed && !backend.Released,
                    "The UI must process another event before the backend is released.");
            }
            catch (Exception error) { failures.Add(error); }
            finally
            {
                backend.Release();
                try
                {
                    if (commandProbe is not null)
                    {
                        try
                        {
                            await commandProbe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                            await EdgeConfirmOnUiAsync(ui, () =>
                            {
                                Require(commandProbe.CommandCalls == 1 && !launched.Task.Result.IsCompleted
                                    && confirm is { IsEnabled: false }
                                    && backend.Payload == backend.HeldPayload
                                    && backend.HeldJournal is { Phase: Sr5TableWizardTransactionPhase.Applying }
                                    && IssuedElements(page!).OfType<Label>().Any(x => x.IsVisible
                                        && x.AutomationId == "sr5-table-wizard-saving")
                                    && backend.WriteAttempts == writesBefore + 1 && backend.RemoveAttempts == 0,
                                    "The invoked coordinator must retain its exact Applying claim while the command is pending.");
                                for (int click = 0; click < 3; click++)
                                    ((IButtonController)confirm!).SendClicked();
                                Require(commandProbe.CommandCalls == 1 && backend.WriteAttempts == writesBefore + 1,
                                    "Retained taps while the coordinator is pending must not dispatch or claim again.");
                                return Task.CompletedTask;
                            }).WaitAsync(TimeSpan.FromSeconds(2));
                        }
                        finally { commandProbe.ContinueCommand.TrySetResult(); }
                    }
                    await JoinIssuedPageAsync(await launched.Task.WaitAsync(TimeSpan.FromSeconds(5)));
                    await ui.RunAsync(ui.DrainDispatchedAsyncVoidAsync).WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch (Exception error) { failures.Add(error); }
            }

            if (failures.Count == 0)
                await ui.RunAsync(async () =>
                {
                    Require(confirm is { IsEnabled: false },
                        "An attempted exact review must stay disabled after completion or reappearance.");
                    int expectedWrites = writesBefore + (outcome is HeldEdgeConfirmWriteOutcome.Persist
                        or HeldEdgeConfirmWriteOutcome.Apply ? 2 : 1);
                    string settledPayload = backend.Payload;
                    Require(backend.WriteAttempts == expectedWrites && backend.RemoveAttempts == 0,
                        "Admission and any exact return must already be settled before a retained control is clicked.");
                    // Click the retained control again after the action gate releases,
                    // including after this same review has left and returned.
                    ((IButtonController)confirm!).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(!backend.TimedOut && backend.WriteAttempts == expectedWrites
                        && backend.RemoveAttempts == 0 && backend.Payload == settledPayload,
                        "Retained controls must not change settled bytes or retry admission, return, or removal.");
                    if (commandProbe is not null)
                    {
                        Require(commandProbe.CommandCalls == 1 && probe!.ApplyCalls == 1,
                            "Exactly one original typed command must reach the client after repeated and retained taps.");
                        if (outcome == HeldEdgeConfirmWriteOutcome.Apply)
                            await RequireEdgeConfirmSavedAsync(runtime, backend, probe!, originalReview!, originalDocument);
                        else
                        {
                            Require(runtime.Coordinator.WizardMutationDispatched
                                && runtime.Coordinator.LastWizardMutationResult?.Outcome == WorkspaceWizardOutcome.Unknown
                                && probe!.Pending == originalReview!.CoreRequest
                                && backend.Payload == backend.HeldPayload
                                && backend.HeldJournal == Sr5TableWizardTypedTransactionPresenter.BeginApplying(originalReview!),
                                "An unknown result after dispatch must keep the original Applying bytes, never return to Reviewed or clear them.");
                            RequireSameRewardDocument(originalDocument, store.Get(runtime.Id).Value!);
                        }
                        Require(alerts!.Titles.Count == 1
                            && alerts.Titles[0] == Sr5CareerFlowStrings.Text(outcome == HeldEdgeConfirmWriteOutcome.Apply
                                ? "Table action saved" : "Save not verified"),
                            "Only the verified success or explicit ambiguous result may be reported.");
                        Require(!IssuedElements(page!).OfType<View>().Any(x => x.IsVisible
                            && x.AutomationId == "sr5-table-wizard-saving"),
                            "The settled command must retire its saving status.");
                        return;
                    }
                    Require(probe!.ApplyCalls == 0 && !runtime.Coordinator.WizardMutationDispatched,
                        "Held admission must remain pre-dispatch after departure/reentry or an unverified write.");
                    if (outcome == HeldEdgeConfirmWriteOutcome.Refuse)
                    {
                        Require(backend.Payload == originalJournal,
                            "A refused transition must preserve the original reviewed journal bytes exactly.");
                    }
                    else if (outcome == HeldEdgeConfirmWriteOutcome.Persist)
                    {
                        var claimed = backend.HeldJournal!;
                        var reviewed = originalReview!;
                        var returned = System.Text.Json.JsonSerializer.Deserialize<Sr5TableWizardTransactionJournal>(
                            Convert.FromBase64String(backend.Payload));
                        var expected = Sr5TableWizardTypedTransactionPresenter.ReturnToReview(claimed);
                        string expectedPayload = Convert.ToBase64String(
                            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(expected));
                        Require(returned is not null && returned.IsExact()
                            && backend.Payload == expectedPayload
                            && returned == expected && returned.Phase == Sr5TableWizardTransactionPhase.Reviewed
                            && returned.Version == checked(claimed.Version + 1)
                            && claimed.Version == checked(reviewed.Version + 1)
                            && returned.TransactionId == reviewed.TransactionId
                            && returned.IdempotencyKey == reviewed.IdempotencyKey
                            && returned.CoreRequest == reviewed.CoreRequest
                            && returned.CoreOwnerId == reviewed.CoreOwnerId,
                            "Only the original exact Applying claim may return to Reviewed with its request identity and a new monotonic version.");
                    }
                    else
                    {
                        Require(backend.ReadbackFailures == 1 && backend.Payload == backend.HeldPayload
                            && backend.HeldJournal is { Phase: Sr5TableWizardTransactionPhase.Applying },
                            "A write followed by failed readback must leave the actually written Applying bytes untouched.");
                    }
                    Require(backend.ReadbackFailures == (outcome == HeldEdgeConfirmWriteOutcome.FailReadback ? 1 : 0),
                        "Only the explicit uncertain-write case may fail its first post-write readback.");
                    RequireSameRewardDocument(originalDocument, store.Get(runtime.Id).Value!);
                    Require(alerts!.Titles.Count == (departure == "stay" ? 1 : 0),
                        "Only the current appearance may present a pre-dispatch admission failure.");
                    Require(!IssuedElements(page!).OfType<View>().Any(x => x.IsVisible
                        && x.AutomationId == "sr5-table-wizard-saving"),
                        "Completed confirmation must retire its saving status.");
                }).WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            backend.Release();
            commandProbe?.ContinueCommand.TrySetResult();
            await ui.RunAsync(async () =>
            {
                if (page is not null) IssuedPageLifecycle(page, "OnDisappearing");
                alerts?.Dispose();
                if (runtime is not null && clientField is not null)
                    clientField.SetValue(runtime.Presenter, originalClient);
                if (runtime is not null) await runtime.DisposeAsync();
                GC.KeepAlive(window);
                GC.KeepAlive(navigation);
            }).WaitAsync(TimeSpan.FromSeconds(10));
        }
        ThrowIssuedPageFailures(failures);
        Console.WriteLine($"PASS managed Before Run Edge confirm: {departure}/{outcome}; responsive progress; no retained retry; exact journal and saved-state outcome verified.");
    }

    private static async Task RequireEdgeConfirmSavedAsync(
        NativeRewardRuntime runtime, HeldEdgeConfirmBackend backend, AfterRunCalendarProjectionProxy probe,
        Sr5TableWizardTransactionJournal reviewed, WorkspaceStoredDocument original)
    {
        var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
        var observed = await new RunnerSessionSr5TableWizardPhoneAuthority(runtime.Coordinator)
            .LoadAsync(Sr5TableWizardLane.BeforeRun, CancellationToken.None);
        Require(observed is not null && observed.WorkspaceId == runtime.Id
            && observed.Lane == Sr5TableWizardLane.BeforeRun
            && observed.Edge.EdgeUsed == 2
            && reviewed.Quote.Identity.Kind == Sr5TableWizardActionKind.SpendEdge
            && reviewed.Quote.EdgeUsedBefore == 1 && reviewed.Quote.EdgeUsedAfter == 2
            && saved.ContentRevision == original.ContentRevision + 1
            && saved.SavedRevision == saved.ContentRevision
            && observed.WorkspaceRevision == saved.SavedRevision
            && runtime.Coordinator.State.ContentRevision == saved.ContentRevision
            && runtime.Coordinator.State.SavedRevision == saved.SavedRevision
            && !runtime.Coordinator.State.IsDirty && runtime.Coordinator.State.Error is null,
            "The real typed Edge readback and durable saved revisions must prove exactly one spent Edge.");

        var beforeXml = XElement.Parse(original.Document.Content);
        var savedXml = XElement.Parse(saved.Document.Content);
        Require(beforeXml.Elements("edgeused").Count() == 1 && savedXml.Elements("edgeused").Count() == 1
            && beforeXml.Element("edgeused")!.Value == "1" && savedXml.Element("edgeused")!.Value == "2",
            "The stored character must change its single EdgeUsed value from one to two.");
        beforeXml.Element("edgeused")!.Value = "2";
        Require(XNode.DeepEquals(beforeXml, savedXml),
            "Spending Edge must preserve every other character field, including creation, notes, karma and nuyen.");

        string appliedPayload = backend.Payload;
        var applied = JsonSerializer.Deserialize<Sr5TableWizardTransactionJournal>(
            Convert.FromBase64String(appliedPayload));
        Require(applied is { Phase: Sr5TableWizardTransactionPhase.Applied, Receipt: not null }
            && applied.IsExact() && applied.Receipt.IsExact()
            && applied == Sr5TableWizardTypedTransactionPresenter.Complete(backend.HeldJournal!, observed!)
            && applied.TransactionId == reviewed.TransactionId && applied.IdempotencyKey == reviewed.IdempotencyKey
            && applied.Review == reviewed.Review && applied.Quote == reviewed.Quote
            && applied.CoreRequest == reviewed.CoreRequest && applied.CoreOwnerId == reviewed.CoreOwnerId
            && applied.Version == reviewed.Version + 2 && applied.CommittedReceipt is null
            && applied.Receipt.TransactionId == reviewed.TransactionId
            && applied.Receipt.ExpectedWorkspaceRevision == original.ContentRevision
            && applied.Receipt.AppliedWorkspaceRevision == saved.ContentRevision,
            "The page must persist the original reviewed operation's exact Applied journal and matching observed receipt.");
        Require(probe.Pending == reviewed.CoreRequest && reviewed.CoreRequest is not null
            && probe.PendingOwner is { } owner && owner.Owner.NormalizedValue == reviewed.CoreOwnerId,
            "The real client must receive the original typed request and owner, without replacement identities.");
        var lookup = await runtime.Coordinator.LookupWizardMutationAsync(
            reviewed.CoreRequest!, CancellationToken.None, reviewed.CoreOwnerId);
        var beforeReceipts = original.Document.AuxiliaryState.WorkspaceWizardReceipts;
        var savedReceipts = saved.Document.AuxiliaryState.WorkspaceWizardReceipts;
        if (probe.ApplyResult?.Applied == true)
        {
            var receipt = probe.ApplyResult!.Receipt!;
            Require(lookup.Applied && lookup.Receipt == receipt
                && receipt.WorkspaceId == runtime.Id && receipt.OwnerId == reviewed.CoreOwnerId
                && receipt.OperationId == reviewed.CoreRequest!.OperationId
                && receipt.CommandDigest == WorkspaceWizardTransaction.RequestDigest(reviewed.CoreRequest!)
                && receipt.CommittedRevision == saved.ContentRevision
                && WorkspaceWizardTransaction.ValidLedger(runtime.Id, saved.ContentRevision, savedReceipts)
                && savedReceipts is not null && savedReceipts.Count == (beforeReceipts?.Count ?? 0) + 1
                && savedReceipts.Count(x => x == receipt) == 1
                && JsonSerializer.Serialize(savedReceipts.Where(x => x != receipt).ToArray())
                    == JsonSerializer.Serialize(beforeReceipts?.ToArray() ?? []),
                "The actual saved ledger and read-only lookup must contain exactly one matching receipt and preserve earlier receipts.");
        }
        else
        {
            Require(probe.ApplyResult?.Outcome == WorkspaceWizardOutcome.Legacy
                && lookup.Outcome == WorkspaceWizardOutcome.Legacy
                && saved.Document.AuxiliaryStateDigest == original.Document.AuxiliaryStateDigest,
                "Legacy success requires an actual Legacy client response and lookup, unchanged auxiliary state, and the verified typed save above.");
            Console.WriteLine("FIXTURE: real Edge command used verified Legacy save; exact local typed receipt checked; Core ledger receipt unavailable.");
        }
        var beforeAuxiliary = JsonSerializer.SerializeToNode(original.Document.AuxiliaryState)!.AsObject();
        var savedAuxiliary = JsonSerializer.SerializeToNode(saved.Document.AuxiliaryState)!.AsObject();
        beforeAuxiliary.Remove(nameof(original.Document.AuxiliaryState.WorkspaceWizardReceipts));
        savedAuxiliary.Remove(nameof(saved.Document.AuxiliaryState.WorkspaceWizardReceipts));
        Require(JsonNode.DeepEquals(beforeAuxiliary, savedAuxiliary),
            "The Edge command must preserve auxiliary content outside its single matching receipt.");
        Require(backend.Payload == appliedPayload,
            "Typed readback and receipt lookup must preserve the exact saved Applied journal bytes.");
        RequireSameRewardDocument(saved, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
    }

    // Hold the real client boundary only after the coordinator has been invoked.
    // No applied result or receipt is supplied by this fixture.
    public class HeldEdgeConfirmCommandClient : AfterRunCalendarProjectionProxy
    {
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource ContinueCommand = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int CommandCalls;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => method!.Name == nameof(IWorkspaceWizardMutationClient.ApplyWizardMutationAsync)
                ? HoldCommandAsync(method, args) : base.Invoke(method, args);

        private async Task<WorkspaceWizardResult> HoldCommandAsync(MethodInfo method, object?[]? args)
        {
            CommandCalls++;
            Entered.TrySetResult();
            await ContinueCommand.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return await (Task<WorkspaceWizardResult>)base.Invoke(method, args)!;
        }
    }

    // Unlike RunAsync this can observe a deliberately pending async-void click;
    // the existing UI harness still joins and checks that click after release.
    private static Task EdgeConfirmOnUiAsync(IssuedPageUiContext ui, Func<Task> action)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(_ => _ = CompleteAsync(), null);
        return completed.Task;
        async Task CompleteAsync()
        {
            try { await action(); completed.TrySetResult(); }
            catch (Exception error) { completed.TrySetException(error); }
        }
    }

    private enum HeldEdgeConfirmWriteOutcome { Refuse, Persist, FailReadback, Apply, DispatchUnknown }

    private sealed class HeldEdgeConfirmBackend(HeldEdgeConfirmWriteOutcome outcome) : ISr5TableWizardCheckpointBackend, IDisposable
    {
        private readonly ManualResetEventSlim _release = new();
        private int _holdNextWrite;
        private int _writes;
        private int _removes;
        private int _failNextReadback;
        private int _readbackFailures;
        private string _payload = "";
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Payload => Volatile.Read(ref _payload);
        public int WriteAttempts => Volatile.Read(ref _writes);
        public int RemoveAttempts => Volatile.Read(ref _removes);
        public int ReadbackFailures => Volatile.Read(ref _readbackFailures);
        public int HeldThread { get; private set; }
        public string HeldPayload { get; private set; } = "";
        public Sr5TableWizardTransactionJournal? HeldJournal { get; private set; }
        public bool TimedOut { get; private set; }
        public bool Released => _release.IsSet;
        public string Read()
        {
            if (Interlocked.Exchange(ref _failNextReadback, 0) != 0)
            {
                Interlocked.Increment(ref _readbackFailures);
                throw new IOException("Persisted Applying readback unavailable.");
            }
            return Payload;
        }
        public void HoldNextWrite() => Interlocked.Exchange(ref _holdNextWrite, 1);
        public void Write(string payload)
        {
            Interlocked.Increment(ref _writes);
            if (Interlocked.Exchange(ref _holdNextWrite, 0) != 0)
            {
                HeldThread = Environment.CurrentManagedThreadId;
                HeldPayload = payload;
                HeldJournal = System.Text.Json.JsonSerializer.Deserialize<Sr5TableWizardTransactionJournal>(
                    Convert.FromBase64String(payload));
                if (outcome != HeldEdgeConfirmWriteOutcome.Refuse)
                    Volatile.Write(ref _payload, payload);
                Entered.TrySetResult();
                TimedOut = !_release.Wait(TimeSpan.FromSeconds(10));
                if (TimedOut) throw new TimeoutException("Held table journal was not released within its bound.");
                // Deliberate, known store refusal before persistence or dispatch.
                if (outcome == HeldEdgeConfirmWriteOutcome.Refuse)
                    throw new IOException("Held table journal write refused before persistence.");
                // Arm only after release so the real store's immediate readback
                // fails, rather than a fixture snapshot or reappearance check.
                if (outcome == HeldEdgeConfirmWriteOutcome.FailReadback)
                    Interlocked.Exchange(ref _failNextReadback, 1);
                return;
            }
            Volatile.Write(ref _payload, payload);
        }
        public void Remove()
        {
            Interlocked.Increment(ref _removes);
            Volatile.Write(ref _payload, "");
        }
        public void Release() => _release.Set();
        public void Dispose() => _release.Dispose();
    }
}
