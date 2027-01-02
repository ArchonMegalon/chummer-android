using System.Reflection;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Android.Sr5AfterRunReward.Tests;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

internal static partial class AfterRunAuthorityHarness
{
    // Managed MAUI ordinary saved-receipt path over a real Core settlement.
    // This does not claim Android handler or emulator execution.
    public static async Task RunSavedSettlementExpensesAsync()
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var setPreferences = typeof(Preferences).GetMethod("SetDefault",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
            var prior = Preferences.Default;
            setPreferences.Invoke(null, [new RuntimePreferences()]);
            try
            {
                foreach (bool paid in new[] { true, false })
                {
                    var id = new CharacterWorkspaceId(Guid.NewGuid().ToString("N"));
                    using var saved = new RealAfterRunRewardFixture(workspaceId: id);
                    var preview = saved.Service.Preview(new(id, Guid.NewGuid(), Guid.NewGuid(), 8, 12500,
                        new DateTime(2078, 9, 6, 18, 30, 0), "Expense receipt run"));
                    var reward = saved.Service.Commit(preview.Preview!.Command with { ExplicitlyConfirmed = true });
                    Require(reward.Receipt is not null, "SETUP: reward receipt missing.");
                    var owners = new ControlledLinkedOwner();
                    var owner = owners.Capture();
                    var snapshots = new AndroidAfterRunWorkspaceSnapshotSource(saved.Store, owners);
                    Require(snapshots.TryRead(id, out var snapshot, out var blocker), blocker);
                    ISr5AfterRunManualProposalBackend proposalBackend = new ManualProposalBackend();
                    var source = new Sr5AfterRunManualProposalSource(snapshots, proposalBackend);
                    var catalog = new PendingProposalCatalog(source);
                    var service = new CharacterAfterRunSettlementService(
                        new WorkspaceCharacterAfterRunSettlementWorkspace(saved.Store, source, owners));
                    var state = StateFor(snapshot);
                    var client = ResourcesDisclosureDependencyProxy.Create<IResourcesDisclosureClient>((method, _) =>
                        method == "CaptureOwnerContext" ? owner
                            : throw new InvalidOperationException("Unexpected expense-test client call: " + method));
                    using var coordinator = CreateCoordinator(catalog, service);
                    var selection = coordinator.CaptureGuidedAfterRunSelection(id, snapshot.ContentRevision)!;
                    bool refused = false;
                    try { _ = new Sr5AfterRunSavedReceiptPage(coordinator, selection, snapshot); }
                    catch (InvalidOperationException) { refused = true; }
                    Require(refused, "Absence of a saved receipt must not be presented as a zero expense.");
                    var empty = SavedAction();
                    await ClickSavedAsync(empty.Action);
                    Require(empty.Navigation.Navigation.NavigationStack.Count == 1
                        && Status(empty.Action) == PhoneStrings.Get("AfterRunSavedReceiptEmpty", "This runner has no saved settlement yet."),
                        "The ordinary saved-result action must explain an empty ledger without opening a receipt.");
                    empty.Action.Disappear();

                    var guided = new Sr5AfterRunGuidedDraft(snapshot);
                    Require(guided.Select(reward.Receipt!.RewardId), "SETUP: saved reward unavailable.");
                    var submission = ManualSubmission() with
                    {
                        WorkspaceId = id, ExpectedWorkspaceRevision = snapshot.ContentRevision,
                        Identity = guided.Identity!, RecordedRewardId = reward.Receipt.RewardId,
                        ExpectedOwner = owner, ExpectedCurrentContextDigest = snapshot.CurrentContextDigest,
                        RewardReceiptDigest = reward.Receipt.ReceiptDigest,
                        KarmaAward = reward.Receipt.Command.KarmaAmount, NuyenAward = reward.Receipt.Command.NuyenAmount,
                        GmReviewId = guided.GmReviewId, OwnerReviewId = guided.OwnerReviewId,
                        Settings = new(100, 100, 6, 6, 1, true, true, false),
                        ContactProposals = paid
                            ? [new(Guid.NewGuid(), "Receipt contact", "Fixer", "Seattle", 3, 2, CharacterAfterRunContactProposalKind.KarmaPurchase)]
                            : []
                    };
                    var published = await coordinator.PublishManualAfterRunProposalAsync(submission);
                    Require(published.Published, published.Blocker);
                    var editor = await coordinator.PrepareAfterRunSettlementAsync();
                    Require(Sr5AfterRunSettlementDraft.TryCreate(editor, editor.Candidates.Single(), Guid.NewGuid(), Guid.NewGuid(),
                        new(true, true, true, true, true, true), out var draft, out blocker), blocker);
                    var result = service.Settle(draft.ToCommand());
                    Require(result.Receipt is { } && result.Receipt.ExpenseAmount == (paid ? -5 : 0),
                        "SETUP: real Core settlement did not record the expected expense.");
                    var original = saved.Store.Get(id).Value!;

                    // Reconstruct the saved reader and ordinary intake page each time.
                    for (int reopened = 0; reopened < 2; reopened++)
                    {
                        var coldReader = new AndroidAfterRunWorkspaceSnapshotSource(saved.Store, owners);
                        Require(coldReader.TryRead(id, out snapshot, out blocker), blocker);
                        state = StateFor(snapshot);
                        var normal = SavedAction();
                        await ClickSavedAsync(normal.Action);
                        Require(normal.Navigation.CurrentPage is Sr5AfterRunSavedReceiptPage,
                            "The ordinary After Run saved-result control did not open the authoritative saved receipt.");
                        RequireSameRewardDocument(original, saved.Store.Get(id).Value!);
                        normal.Action.Disappear();
                        int ordinaryPages = normal.Navigation.Navigation.NavigationStack.Count;
                        await ClickSavedAsync(normal.Action);
                        Require(normal.Navigation.Navigation.NavigationStack.Count == ordinaryPages,
                            "A departed saved-result control opened another receipt.");
                        var intake = new Sr5AfterRunManualProposalPage(coordinator, id, snapshot.ContentRevision);
                        var navigation = new NavigationPage(intake);
                        await InvokePageActionAsync(intake, "LoadRewardsAsync");
                        await InvokePageActionAsync(intake, "OpenSavedReceiptAsync");
                        Require(navigation.CurrentPage is Sr5AfterRunSavedReceiptPage, "Ordinary intake did not open the saved receipt.");
                        var receiptPage = (Sr5AfterRunSavedReceiptPage)navigation.CurrentPage;
                        var summary = Sr5AfterRunExpenseSummary.FromReceipt(result.Receipt);
                        string LabelText(string field) => IssuedElements(receiptPage).OfType<Label>()
                            .Single(x => x.AutomationId == "sr5-after-run-receipt-expense-" + field).Text;
                        Require(LabelText("total") == summary.Total && LabelText("accounting") == summary.Accounting,
                            "Ordinary/reopened receipt lost the signed total or already-accounted-for explanation.");
                        Require(!paid || LabelText("reason").EndsWith(result.Receipt!.ExpenseReason, StringComparison.Ordinal),
                            "The saved receipt did not preserve Core's reason.");
                        RequireSameRewardDocument(original, saved.Store.Get(id).Value!);

                        selection = coordinator.CaptureGuidedAfterRunSelection(id, snapshot.ContentRevision)!;
                        var foreign = new OwnerContextStamp(owner.Owner, Guid.NewGuid().ToString("N"), 0);
                        var entry = snapshot.GuidedFacts!.Settlements.Last();
                        Require(!Sr5AfterRunSavedReceiptPage.MatchesSavedResult(snapshot, selection with { Owner = foreign }, entry),
                            "A mismatched owner must not admit expense information.");
                        int pages = navigation.Navigation.NavigationStack.Count;
                        catalog.BeforeRead = () => state = state with
                        { DisplayOwnerContext = foreign, Session = state.Session with { OwnerContext = foreign } };
                        var stale = SavedAction();
                        await ClickSavedAsync(stale.Action);
                        Require(stale.Navigation.Navigation.NavigationStack.Count == 1,
                            "A changed owner during the saved-result action exposed a receipt.");
                        stale.Action.Disappear();
                        state = StateFor(snapshot);
                        await InvokePageActionAsync(intake, "OpenSavedReceiptAsync");
                        Require(navigation.Navigation.NavigationStack.Count == pages, "An owner switch during the awaited read opened a receipt.");
                        typeof(Sr5AfterRunSavedReceiptPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(receiptPage, null);
                        Require(!IssuedElements(receiptPage).OfType<VerticalStackLayout>()
                            .Single(x => x.AutomationId == "sr5-after-run-saved-receipt-details").IsVisible,
                            "Expense details remained visible after losing the owner.");
                        catalog.BeforeRead = null;
                        state = StateFor(snapshot);
                        RequireSameRewardDocument(original, saved.Store.Get(id).Value!);
                        Require(saved.Store.Get(id).Value!.ContentRevision == original.ContentRevision,
                            "Viewing expense information must not create another saved revision.");
                    }
                    Console.WriteLine($"PASS managed ordinary saved expenses: paid={paid}, reopen, absent receipt, owner mismatch/read race, no accounting write");

                    // This control stays on the reward page across its own save.
                    Sr5AfterRunRewardConsequencesHandoff? handoff = null;
                    var live = SavedAction(rewardReturn: () => handoff);
                    var liveButton = IssuedElements(live.Action).OfType<Button>().Single();
                    Require(liveButton.IsEnabled, "SETUP: receipt action unavailable before the next reward.");
                    var settledBalances = saved.Service.Read(id).Snapshot!;
                    var laterPreview = saved.Service.Preview(new(id, Guid.NewGuid(), Guid.NewGuid(), 2, 250,
                        new DateTime(2078, 9, 7, 18, 30, 0), "Later saved reward"));
                    Require(laterPreview.Preview is not null, "SETUP: later reward preview missing.");
                    var laterReward = saved.Service.Commit(laterPreview.Preview!.Command with { ExplicitlyConfirmed = true });
                    Require(laterReward.Receipt is not null, "SETUP: later reward was not saved.");
                    var laterSaved = saved.Store.Get(id).Value!;
                    var laterBalances = saved.Service.Read(id).Snapshot!;
                    Require(laterSaved.ContentRevision == original.ContentRevision + 1
                            && laterSaved.SavedRevision == laterSaved.ContentRevision
                            && settledBalances.AvailableKarma == result.Receipt!.KarmaAfter
                            && laterBalances.AvailableKarma == settledBalances.AvailableKarma + 2
                            && laterBalances.AvailableNuyen == settledBalances.AvailableNuyen + 250,
                        "SETUP: the later clean save did not retain the settlement and add only its new reward.");

                    Require(snapshots.TryRead(id, out snapshot, out blocker), blocker);
                    state = StateFor(snapshot);
                    live.Action.Refresh();
                    Require(!liveButton.IsEnabled, "An unexplained revision change rebound the receipt action.");
                    var binding = coordinator.CaptureAfterRunRewardBinding(Guid.NewGuid());
                    var laterReceipt = laterReward.Receipt!;
                    var checkpoint = new Sr5AfterRunRewardCheckpoint(Sr5AfterRunRewardCheckpoint.CurrentSchemaVersion,
                        3, binding.OwnerId, Sr5AfterRunRewardCheckpointPhase.Applied,
                        laterReceipt.Command, laterReceipt.CommandDigest, laterReceipt);
                    var confirmed = new Sr5AfterRunRewardConsequencesHandoff(binding, checkpoint, laterBalances);
                    handoff = new(binding with { ActivationGeneration = binding.ActivationGeneration + 1 },
                        checkpoint, laterBalances);
                    live.Action.Refresh();
                    Require(!liveButton.IsEnabled, "A different activation rebound the receipt action.");
                    handoff = confirmed;
                    live.Action.Refresh();
                    Require(liveButton.IsEnabled, "A verified reward stranded the last settlement on the same page.");
                    catalog.BeforeRead = () => handoff = null;
                    await ClickSavedAsync(live.Action);
                    Require(live.Navigation.Navigation.NavigationStack.Count == 1 && !liveButton.IsEnabled,
                        "A superseded reward exposed the historical settlement.");
                    catalog.BeforeRead = null;
                    handoff = confirmed;
                    live.Action.Refresh();
                    await ClickSavedAsync(live.Action);
                    Require(live.Navigation.CurrentPage is Sr5AfterRunSavedReceiptPage samePage
                        && IssuedElements(samePage).OfType<Label>()
                            .Single(x => x.AutomationId == "sr5-after-run-receipt-digest").Text == result.Receipt!.ReceiptDigest,
                        "The reward page did not open the original settlement after recording a later reward.");
                    live.Action.Disappear();
                    RequireSameRewardDocument(laterSaved, saved.Store.Get(id).Value!);
                    Console.WriteLine($"PASS managed same-page settlement after reward: paid={paid}, stale handoff blocked");

                    // Reconstruct the host/source from saved proposal bytes and Core's saved workspace.
                    coordinator.Dispose();
                    var returnedReader = new AndroidAfterRunWorkspaceSnapshotSource(saved.Store, owners);
                    Require(returnedReader.TryRead(id, out snapshot, out blocker), blocker);
                    state = StateFor(snapshot);
                    ISr5AfterRunManualProposalBackend returnedBackend = new ManualProposalBackend();
                    returnedBackend.Write(proposalBackend.Read());
                    var returnedSource = new Sr5AfterRunManualProposalSource(returnedReader, returnedBackend);
                    var returnedCore = new CharacterAfterRunSettlementService(
                        new WorkspaceCharacterAfterRunSettlementWorkspace(saved.Store, returnedSource, owners));
                    int dispatches = 0;
                    var observedService = ResourcesDisclosureDependencyProxy.Create<ISettlementResultCheckService>((method, args) =>
                    {
                        if (method == "Quote") return returnedCore.Quote((CharacterAfterRunSettlementQuoteRequest)args![0]!);
                        if (method == "Lookup") return ((ICharacterAfterRunSettlementRecoveryService)returnedCore)
                            .Lookup((CharacterAfterRunSettlementCommand)args![0]!);
                        if (method == "Settle")
                        {
                            Interlocked.Increment(ref dispatches);
                            return returnedCore.Settle((CharacterAfterRunSettlementCommand)args![0]!);
                        }
                        throw new InvalidOperationException("Unexpected cold expense-test service call: " + method);
                    });
                    using var returned = CreateCoordinator(new PendingProposalCatalog(returnedSource), observedService);
                    var returnedEditor = await returned.PrepareAfterRunSettlementAsync();
                    Require(returnedEditor.WorkspaceRevision == laterSaved.ContentRevision
                            && returnedEditor.Status == Sr5AfterRunCatalogStatus.Missing
                            && returnedEditor.Candidates.Count == 0,
                        "Cold return promoted an already-settled proposal to the later saved revision.");
                    var choose = new Sr5AfterRunSettlementWizardPage(returned, returnedEditor);
                    var chooseNavigation = new NavigationPage(choose);
                    var picker = IssuedElements(choose).OfType<Picker>()
                        .Single(x => x.AutomationId == "sr5-after-run-proposal-picker");
                    var review = PageButton(choose, "sr5-after-run-open-rewards");
                    Require(picker.ItemsSource?.Count == 0 && picker.SelectedIndex == -1 && !review.IsEnabled,
                        "Cold return displayed the settled expense as a current reviewable proposal.");
                    // Disabled MAUI delivery can start no callback. Drain any queued
                    // dispatch before observing navigation and settlement writes.
                    ((IButtonController)review).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(chooseNavigation.Navigation.NavigationStack.Count == 1,
                        "A stale proposal control opened a new settlement review after the later save.");
                    refused = false;
                    try { await returned.SettleAfterRunAsync(draft.ToCommand()); }
                    catch (InvalidOperationException) { refused = true; }
                    Require(refused && dispatches == 0,
                        "Cold return dispatched the original settlement command against a later saved runner.");

                    var returnedSaved = SavedAction(returned);
                    await ClickSavedAsync(returnedSaved.Action);
                    Require(returnedSaved.Navigation.CurrentPage is Sr5AfterRunSavedReceiptPage,
                        "Cold return after a later save lost the authoritative saved settlement receipt.");
                    var returnedReceipt = returnedSaved.Navigation.CurrentPage;
                    string ReturnedLabel(string automationId) => IssuedElements(returnedReceipt).OfType<Label>()
                        .Single(x => x.AutomationId == automationId).Text;
                    var recordedExpense = Sr5AfterRunExpenseSummary.FromReceipt(result.Receipt);
                    var recordedSettlement = snapshot.GuidedFacts!.Settlements.Single();
                    Require(recordedSettlement.CommittedWorkspaceRevision == original.ContentRevision
                            && recordedSettlement.Receipt.ReceiptDigest == result.Receipt!.ReceiptDigest
                            && ReturnedLabel("sr5-after-run-receipt-transaction-id") == result.Receipt.TransactionId.ToString("D")
                            && ReturnedLabel("sr5-after-run-receipt-digest") == result.Receipt.ReceiptDigest
                            && ReturnedLabel("sr5-after-run-receipt-revisions") == PhoneStrings.Format("AfterRunSavedReceiptRevision",
                                "Recorded revision: {0}. Current saved runner revision: {1}.", original.ContentRevision, laterSaved.SavedRevision)
                            && ReturnedLabel("sr5-after-run-receipt-expense-total") == recordedExpense.Total
                            && ReturnedLabel("sr5-after-run-receipt-expense-accounting") == recordedExpense.Accounting
                            && (!paid || ReturnedLabel("sr5-after-run-receipt-expense-reason")
                                .EndsWith(result.Receipt.ExpenseReason, StringComparison.Ordinal)),
                        "Cold return replaced the recorded expense or confused its receipt with the later saved values.");
                    returnedSaved.Action.Disappear();
                    Require(dispatches == 0
                            && laterSaved.Document.AuxiliaryState.CharacterAfterRunRewardReceipts?.Count == 2
                            && laterSaved.Document.AuxiliaryState.CharacterAfterRunSettlementReceipts?.Count == 1,
                        "Cold receipt/proposal navigation dispatched a duplicate settlement or changed the ledgers.");
                    RequireSameRewardDocument(laterSaved, saved.Store.Get(id).Value!);
                    Console.WriteLine($"PASS managed cold saved expenses: paid={paid}, later saved balances, historical receipt, no stale proposal or duplicate dispatch");

                    RunnerSessionCoordinator CreateCoordinator(PendingProposalCatalog proposals, ICharacterAfterRunSettlementService settlements)
                        => new(StrictPageProxy.Create<ICharacterOverviewPresenter>(() => state), client,
                            null!, null!, null!, null!, null!, StrictPageProxy.Create<IShellPresenter>(
                                () => ShellState.Empty with { OwnerContext = owner, ActiveWorkspaceId = id }),
                            null!, null!, null!, null!, null!, StrictPageProxy.Create<IAndroidAccountLinkService>(), null!, null!,
                            afterRunProposalCatalog: proposals, afterRunSettlementService: settlements);

                    CharacterOverviewState StateFor(Sr5AfterRunWorkspaceSnapshot value)
                    {
                        var initial = Program.NewCreationOverview(id, value.ContentRevision, value.SavedRevision);
                        return initial with
                        {
                            DisplayOwnerContext = owner, Session = initial.Session with { OwnerContext = owner },
                            Profile = initial.Profile! with { Created = true },
                            Rules = new CharacterRulesSection("SR5", "", "", 0, 0, 0, 0, [])
                        };
                    }
                    (Sr5AfterRunSavedReceiptAction Action, NavigationPage Navigation) SavedAction(
                        RunnerSessionCoordinator? runner = null, Func<Sr5AfterRunRewardConsequencesHandoff?>? rewardReturn = null)
                    {
                        NavigationPage? navigation = null;
                        var action = new Sr5AfterRunSavedReceiptAction(runner ?? coordinator, () => true,
                            work => work(), page => navigation!.PushAsync(page), rewardReturn);
                        navigation = new NavigationPage(new ContentPage { Content = action });
                        action.Appear();
                        return (action, navigation);
                    }
                    async Task ClickSavedAsync(Sr5AfterRunSavedReceiptAction action)
                    {
                        var button = IssuedElements(action).OfType<Button>().Single();
                        await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                        await ui.DrainDispatchedAsyncVoidAsync();
                    }
                    static string Status(Sr5AfterRunSavedReceiptAction action) => IssuedElements(action)
                        .OfType<Label>().Single(x => x.AutomationId == "sr5-after-run-saved-receipt-read-status").Text;
                }
            }
            finally { setPreferences.Invoke(null, [prior]); }
        });
    }
}
