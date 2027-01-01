using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    private static async Task NativeReputationContinuationPersistsAndReturnsAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        foreach (string scenario in new[] { "same", "depart", "reappear", "rerender", "covered",
            "owner-b", "owner-aba", "runner-b", "runner-aba" })
            await ui.RunAsync(() => NativeMaintenanceReputationEntryAsync(contentRoot, ui, scenario));
        await ui.RunAsync(() => NativeReputationContinuationPersistsAndReturnsOnUiAsync(contentRoot, ui));
        await ui.RunAsync(() => NativeReputationActionsOnUiAsync(contentRoot, ui));
        await ui.RunAsync(() => NativeReputationAccountScopeAsync(contentRoot));
        await ui.RunAsync(() => NativeReputationOtherRunnerPendingAsync(contentRoot));
        foreach (bool beforeApplying in new[] { true, false })
            await ui.RunAsync(() => NativeReputationPrecommitColdRestartAsync(contentRoot, beforeApplying));
        await ui.RunAsync(() => NativeReputationAccountStartupAsync(contentRoot, ui)).WaitAsync(TimeSpan.FromSeconds(60));
        await ui.RunAsync(() => NativeReputationLegacyLinkedScopeAsync(contentRoot));
        await ui.RunAsync(() => NativeReputationLegacyScopeAsync(contentRoot));
    }

    private static async Task NativeMaintenanceReputationEntryAsync(
        string contentRoot, IssuedPageUiContext ui, string scenario)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerB);
        owners.Set(OwnerScope.LocalSingleUser);
        BlockingNativeReputationRead? gate = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true,
            linkedOwners: owners, reputationDecorator: service => gate = new(service));
        await runtime.LoadRunnerAsync();
        var originalId = runtime.Id;
        var replacementId = originalId;
        if (scenario.StartsWith("runner-", StringComparison.Ordinal))
        {
            await runtime.LoadRunnerAsync();
            replacementId = runtime.Id;
            Require(replacementId != originalId, "SETUP: replacement runner reused the original identity.");
            runtime.Id = originalId;
            await runtime.Presenter.LoadAsync(originalId, default);
        }
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(originalId).Value!;
        var replacement = store.Get(replacementId).Value!;
        string journal = ReputationJournalBytes(runtime);
        var page = new BuildPage(runtime.Coordinator);
        var navigation = new NavigationPage(page);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        await alerts.PreflightAsync();
        InstallManagedMaintenanceReputationAppearance(page, 1);
        Button entry = IssuedElements(page).OfType<Button>()
            .Single(button => button.AutomationId == "build-career-reputation");
        var actionGate = IssuedPageField<NativePageActionGate>(page, "_actionGate");
        CancellationToken cancellation = ((CancellationTokenSource)typeof(BuildPage)
            .GetField("_creationDashboardRouteReadyLifetime", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(page)!).Token;
        Task? pending = null;
        try
        {
            pending = ui.BeginAsyncVoid(() => ((IButtonController)entry).SendClicked());
            await gate!.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Require(actionGate.IsClaimed && !pending.IsCompleted,
                "Maintenance reputation preparation did not retain the page action gate.");
            // Deliver the actual retained handler again while preparation is blocked.
            ((IButtonController)entry).SendClicked();
            Require(gate.Reads == 1, "A repeated Maintenance reputation tap started another preparation.");
            if (scenario is "depart" or "reappear")
            {
                RetireManagedMaintenanceReputationAppearance(page);
                Require(cancellation.IsCancellationRequested, "Departure did not cancel reputation preparation.");
                if (scenario == "reappear") InstallManagedMaintenanceReputationAppearance(page, 2);
            }
            else if (scenario == "rerender")
            {
                var render = typeof(BuildPage).GetField("_dossierRenderGeneration",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                render.SetValue(page, (long)render.GetValue(page)! + 1);
            }
            else if (scenario == "covered")
                await navigation.PushAsync(new ContentPage(), false);
            else if (scenario is "owner-b" or "owner-aba")
            {
                owners.Set(ContactsOwnerB);
                if (scenario == "owner-aba") owners.Set(OwnerScope.LocalSingleUser);
            }
            else if (scenario is "runner-b" or "runner-aba")
            {
                await runtime.Presenter.LoadAsync(replacementId, default);
                if (scenario == "runner-aba") await runtime.Presenter.LoadAsync(originalId, default);
            }
            var displayed = runtime.Coordinator.State;
            Page[] stack = navigation.Navigation.NavigationStack.ToArray();
            gate.Release.Set();
            await JoinIssuedPageAsync(pending);
            Require(!actionGate.IsClaimed && alerts.Titles.Count == 0
                && ReferenceEquals(displayed, runtime.Coordinator.State),
                "Maintenance reputation entry leaked its gate, alerted, or replaced the current runner view.");
            if (scenario == "same")
            {
                Require(navigation.Navigation.NavigationStack.Count == 2
                    && ReferenceEquals(navigation.Navigation.NavigationStack[0], page)
                    && navigation.Navigation.NavigationStack[1] is Sr5CareerReputationWizardPage destination
                    && ReputationField<Sr5CareerReputationPhoneModel>(destination, "_model").CanEdit,
                    "Current Maintenance reputation entry did not push exactly one prepared wizard.");
            }
            else Require(navigation.Navigation.NavigationStack.SequenceEqual(stack),
                "A retired Maintenance reputation entry pushed a late destination: " + scenario);
            RequireSameRewardDocument(original, store.Get(originalId).Value!);
            RequireSameRewardDocument(replacement, store.Get(replacementId).Value!);
            Require(gate.Reads == 1 && gate.Previews == 0 && gate.Commits == 0
                && ReputationJournalBytes(runtime) == journal,
                "Maintenance reputation navigation changed canonical data or dispatched another operation.");
            Console.WriteLine("PASS actual Maintenance reputation button: " + scenario);
        }
        finally
        {
            gate!.Release.Set();
            try { if (pending is not null) await JoinIssuedPageAsync(pending); }
            finally { RetireManagedMaintenanceReputationAppearance(page); }
        }
    }

    // Controlled managed appearance; the production row, button callback, action
    // runner, coordinator preparation and navigation execute without OS handlers.
    private static void InstallManagedMaintenanceReputationAppearance(BuildPage page, long generation)
    {
        typeof(NativePageBase).GetField("_appearanceGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(page, generation);
        typeof(NativePageBase).GetField("_subscribed", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(page, 1);
        typeof(BuildPage).GetMethod("BeginRunnerLoad", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(page, null);
        typeof(BuildPage).GetMethod("AddDossier", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(page, null);
    }

    private static void RetireManagedMaintenanceReputationAppearance(BuildPage page)
        => typeof(BuildPage).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(page, null);

    private static async Task<Sr5CareerReputationPhoneModel> ReviewScopedReputationAsync(
        NativeRewardRuntime runtime, string reason)
    {
        var model = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
        Require(model.UpdateDraft(new("1", "", "", reason)), "Scoped reputation draft is unavailable.");
        await model.PreviewAsync(culture: CultureInfo.InvariantCulture);
        Require(model.CanConfirm, "Scoped reputation preview is unavailable.");
        return model;
    }

    private static string ReputationJournalBytes(NativeRewardRuntime runtime)
        => new FileSr5CareerCommandJournalBackend(runtime.StateDirectory, Sr5CareerCommandJournalDomain.Reputation).Read();

    private static Sr5CareerReputationCoordinator ReputationCoordinator(Sr5CareerReputationPhoneModel model)
        => (Sr5CareerReputationCoordinator)typeof(Sr5CareerReputationPhoneModel)
            .GetField("_coordinator", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(model)!;

    private static void RequireReputationAccountScope(Sr5CareerReputationCheckpoint checkpoint,
        Chummer.Contracts.Owners.OwnerScope owner)
    {
        Require(checkpoint.AccountScope is { Length: 64 } scope && scope.All(Uri.IsHexDigit)
            && scope != owner.NormalizedValue
            && scope == CharacterCareerReputationTransaction.Hash(owner.IsLocalSingleUser
                ? "android-career-reputation-local-v1" : "android-career-reputation-owner-v1:" + owner.NormalizedValue),
            "Every new reputation checkpoint, including local work, must hash its exact account scope.");
        Require(checkpoint.ReviewOrigin?.ModuleDigest is { Length: 64 } digest && digest.All(Uri.IsHexDigit),
            "Every new reputation checkpoint must retain its 64-digit review module digest.");
    }

    private static Sr5CareerReputationCheckpoint WriteLegacyReputationCheckpoint(
        NativeRewardRuntime runtime, Sr5CareerReputationCheckpoint checkpoint)
    {
        // Downgrade a real runtime command/receipt, preserving every other row.
        // Use the production seal and typed writer/readback validation so a
        // corrupt test ledger cannot masquerade as successful owner isolation.
        Type type = typeof(Sr5CareerReputationJournal);
        var options = (JsonSerializerOptions)type.GetField("JsonOptions", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;
        using var wire = JsonDocument.Parse(ReputationJournalBytes(runtime));
        var entries = wire.RootElement.GetProperty("Entries").Deserialize<Sr5CareerReputationCheckpoint[]>(options)!;
        int index = Array.FindIndex(entries, entry => entry.Command.Request.OperationId == checkpoint.Command.Request.OperationId);
        Require(index >= 0 && entries[index] == checkpoint && checkpoint.AccountScope is { Length: 64 },
            "Legacy conversion requires the original real, scoped runtime checkpoint.");
        var legacy = checkpoint with { AccountScope = null, ReviewOrigin = null };
        entries[index] = legacy;
        object ledger = type.GetMethod("Seal", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [wire.RootElement.GetProperty("Version").GetInt64(), entries])!;
        object?[] write = [ledger, null];
        Require((bool)type.GetMethod("TryWrite", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(runtime.Services.GetRequiredService<Sr5CareerReputationJournal>(), write)!,
            "Production integrity validation rejected the legacy fixture: " + write[1]);
        using var restored = JsonDocument.Parse(ReputationJournalBytes(runtime));
        var row = restored.RootElement.GetProperty("Entries")[index];
        Require(!row.TryGetProperty(nameof(Sr5CareerReputationCheckpoint.AccountScope), out _)
            && !row.TryGetProperty(nameof(Sr5CareerReputationCheckpoint.ReviewOrigin), out _)
            && row.Deserialize<Sr5CareerReputationCheckpoint>(options) == legacy && legacy.IsExact(),
            "The legacy fixture did not preserve the exact command/receipt in the old wire shape.");
        return legacy;
    }

    private static Action ReputationJournalUnchangedCheck(NativeRewardRuntime runtime)
    {
        string bytes = ReputationJournalBytes(runtime);
        string path = Path.Combine(runtime.StateDirectory, "sr5-career-reputation.v1.json");
        // An old timestamp detects identical-byte rewrites without timing sleeps.
        File.SetLastWriteTimeUtc(path, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        DateTime writtenAt = File.GetLastWriteTimeUtc(path);
        return () => Require(ReputationJournalBytes(runtime) == bytes && File.GetLastWriteTimeUtc(path) == writtenAt,
            "Reputation inspection/recovery rewrote the journal.");
    }

    private static void RequireReputationOperationHidden(Sr5CareerReputationPhoneModel model, Guid operation)
        => Require(model.Checkpoint is null && model.Review is null && !model.HasRetainedIntent
            && !model.CanConfirm && !model.CanRecover && !model.CanRetry && !model.CanFinish
            && model.History.Count == 0 && model.SupersededHistory.Count == 0
            && model.OperationId != operation && model.PendingOperation is null && model.Draft.Reason == "",
            "An unproven reputation owner exposed a private reason, operation or receipt.");

    private static void RequireReputationOwnerHidden(Sr5CareerReputationPhoneModel model)
        => Require(!model.HasCurrentSelection && !model.CanConfirm && !model.CanRecover && !model.CanFinish
            && !model.HasRetainedIntent && model.Status == Sr5CareerReputationPhoneStatus.RunnerChanged
            && model.Review is null && model.Snapshot is null && model.Checkpoint is null
            && model.History.Count == 0 && model.SupersededHistory.Count == 0 && model.Draft.Reason == "",
            "A retired owner epoch exposed reputation data or actions.");

    private static async Task OpenReputationRunnerAsync(NativeRewardRuntime runtime, CharacterWorkspaceId id)
    {
        // This fixture changes the owner directly, outside normal account startup.
        // Rebind the shell as well as the presenter before operating on that account.
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(id, default);
        Require(runtime.Shell.State.OwnerContext is { IsValid: true } owner
            && runtime.Presenter.State.DisplayOwnerContext == owner
            && runtime.Presenter.State.Session.OwnerContext == owner
            && runtime.Presenter.State.WorkspaceId == id && runtime.Presenter.State.Error is null,
            "The reputation fixture did not open the runner under the new account.");
    }

    private static async Task NativeReputationAccountStartupAsync(string contentRoot, IssuedPageUiContext ui)
    {
        using var account = new ActualAccountFixture();
        ReputationActionProbe? probe = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true,
            accountService: account.Account, linkedOwners: account.Owner,
            reputationDecorator: service => probe = new(service));
        await runtime.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(20));
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await AwaitNativeAccountOwnerInitializationAsync(runtime, account, account.Owner.Capture());
        await account.LinkAsync("reputation-startup-a", "reputation-startup-a-1");
        var ownerA = account.Owner.Capture();
        await AwaitNativeAccountOwnerInitializationAsync(runtime, account, ownerA);
        await runtime.LoadRunnerAsync();
        var id = runtime.Id;
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(ownerA.Owner, id).Value!;
        RequireNativeAccountDisplay(runtime, account, ownerA, id, "before account A reputation");
        var modelA = await ReviewScopedReputationAsync(runtime, "Private startup A reason");
        await modelA.ConfirmAsync();
        Require(modelA.CanFinish && modelA.Checkpoint is { } exactA && exactA.IsExact(),
            "Account A did not save an exact reputation receipt after native startup.");
        var receiptA = modelA.Checkpoint!;
        RequireReputationAccountScope(receiptA, ownerA.Owner);
        var savedA = store.Get(ownerA.Owner, id).Value!;

        // Seed B before its notification-driven initializer can read the roster.
        var activation = NativeAccountInitializationField<SemaphoreSlim>(runtime, "_workspaceActivationGate");
        Require(await activation.WaitAsync(TimeSpan.FromSeconds(10)), "Account startup fixture could not acquire activation.");
        try
        {
            await account.LinkAsync("reputation-startup-b", "reputation-startup-b-1");
            var destination = account.Owner.Capture().Owner;
            Require(store.CreateWorkspaceDocument(destination, id, original.Document).Success
                && store.SaveCheckpoint(destination, id, 1).Success,
                "Same-document, same-ID account B Career fixture failed.");
        }
        finally { activation.Release(); }
        var ownerB = account.Owner.Capture();
        await AwaitNativeAccountOwnerInitializationAsync(runtime, account, ownerB);
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(row => row.Id == id));
        RequireNativeAccountDisplay(runtime, account, ownerB, id, "before account B reputation");
        RequireReputationOwnerHidden(modelA);
        var beforeB = store.Get(ownerB.Owner, id).Value!;
        RequireSameRewardDocument(original, beforeB);
        var modelB = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
        RequireReputationOperationHidden(modelB, receiptA.Command.Request.OperationId);
        var career = new BuildPage(runtime.Coordinator);
        var navigation = new NavigationPage(career);
        var page = new Sr5CareerReputationWizardPage(runtime.Coordinator, modelB);
        await navigation.PushAsync(page);
        using var lifetime = InstallManagedReputationLifetime(page);
        await InvokeTokenPageActionAsync(page, "PrepareForAppearanceRefreshAsync", lifetime.Token);
        Require(modelB.UpdateDraft(new("1", "", "", "Private startup B reason")), "Account B draft is unavailable.");
        await modelB.PreviewAsync(culture: CultureInfo.InvariantCulture);
        Require(modelB.CanConfirm && modelB.History.Count == 0, "Account B exposed A history or could not preview.");
        RequireNativeAccountDisplay(runtime, account, ownerB, id, "immediately before account B write");
        await modelB.ConfirmAsync();
        var receiptB = modelB.Checkpoint;
        var savedB = store.Get(ownerB.Owner, id).Value!;
        Require(modelB.CanFinish && receiptB is not null && receiptB.IsExact()
            && receiptB.AccountScope != receiptA.AccountScope
            && receiptB.Command.Request.OperationId != receiptA.Command.Request.OperationId
            && savedB.ContentRevision == beforeB.ContentRevision + 1 && savedB.SavedRevision == savedB.ContentRevision
            && savedB.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Single() == receiptB.Receipt
            && savedA.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Single() == receiptA.Receipt
            && runtime.Coordinator.State.SavedRevision == savedB.SavedRevision
            && runtime.Shell.State.ActiveWorkspaceId == id && probe!.Commits == 2,
            "Account B did not exclusively receive its exact, single reputation save.");
        RequireReputationAccountScope(receiptB!, ownerB.Owner);
        string journal = ReputationJournalBytes(runtime);
        ReputationField<Sr5CareerReputationView>(page, "_view").Refresh();
        Require(ReputationButton(page, "done") is { IsVisible: true, IsEnabled: true }, "Account B cannot finish.");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)ReputationButton(page, "done")).SendClicked()));
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(ReferenceEquals(navigation.CurrentPage, career) && navigation.Navigation.NavigationStack.Count == 1,
            "Account B reputation did not finish back at Career.");
        await modelA.ConfirmAsync();
        await modelB.ConfirmAsync();
        await modelB.RetryAsync();
        RequireReputationOwnerHidden(modelA);
        RequireNativeAccountDisplay(runtime, account, ownerB, id, "after account B finish");
        Require(probe!.Commits == 2 && ReputationJournalBytes(runtime) == journal,
            "Finishing or retained reputation actions replayed a mutation or rewrote the journal.");
        RequireSameRewardDocument(savedA, store.Get(ownerA.Owner, id).Value!);
        RequireSameRewardDocument(savedB, store.Get(ownerB.Owner, id).Value!);
        Console.WriteLine("PASS native account startup and same-ID A-to-B reputation save/finish isolation without replay");
    }

    private static async Task NativeReputationAccountScopeAsync(string contentRoot)
    {
        using var account = new ActualAccountFixture();
        await account.Owner.InitializeAsync();
        await account.LinkAsync("reputation-scope-a", "reputation-scope-a-1");
        string directory = Directory.CreateTempSubdirectory("chummer-reputation-scope-").FullName;
        var preferences = new RuntimePreferences();
        CharacterWorkspaceId id = default;
        Guid pendingOperation = Guid.Empty;
        try
        {
            ReputationActionProbe? scopeProbe = null;
            await using (var runtime = new NativeRewardRuntime(contentRoot, reputation: true,
                linkedOwners: account.Owner, retainedStateDirectory: directory, preferenceStore: preferences,
                reputationDecorator: service => scopeProbe = new(service)))
            {
                var probe = scopeProbe!;
                await runtime.LoadRunnerAsync();
                id = runtime.Id;
                var store = new FileWorkspaceStore(directory);
                var ownerA = account.Owner.Capture().Owner;
                var original = store.Get(ownerA, id).Value!;
                var unsubmittedA = (await ReviewScopedReputationAsync(runtime, "Unsubmitted A review")).Review!;
                var modelA = await ReviewScopedReputationAsync(runtime, "Private scope A reason");
                await modelA.ConfirmAsync();
                Require(modelA.CanFinish && modelA.Checkpoint?.AccountScope is { Length: 64 }, "Account A receipt was not scoped.");
                var receiptA = modelA.Checkpoint!;
                RequireReputationAccountScope(receiptA, ownerA);
                var viewA = new Sr5CareerReputationView(modelA, action => action(), () => Task.CompletedTask);

                await account.LinkAsync("reputation-scope-b", "reputation-scope-b-1");
                var ownerB = account.Owner.Capture().Owner;
                Require(store.CreateWorkspaceDocument(ownerB, id, original.Document).Success
                    && store.SaveCheckpoint(ownerB, id, 1).Success, "Same-ID account B fixture failed.");
                await OpenReputationRunnerAsync(runtime, id);
                RequireReputationOwnerHidden(modelA);
                viewA.Refresh();
                Require(ReputationElement<Editor>(viewA, "reason").Text == ""
                    && ReputationElement<Label>(viewA, "facts").Text == ""
                    && ReputationElement<Picker>(viewA, "history").ItemsSource is null,
                    "The retained native view exposed another account's reason, receipt or history.");
                string journalA = ReputationJournalBytes(runtime);
                Require(!journalA.Contains("reputation-scope-a", StringComparison.Ordinal)
                    && !journalA.Contains(ownerA.NormalizedValue, StringComparison.Ordinal), "The journal exposed an account identifier.");
                var modelB = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
                Require(modelB.CanEdit && modelB.History.Count == 0, "Account B saw account A history.");
                var coordinatorB = ReputationCoordinator(modelB);
                var refusedReview = await coordinatorB.ConfirmAsync(unsubmittedA);
                Require(refusedReview.Status == Sr5CareerReputationResolutionStatus.Blocked
                    && ReputationJournalBytes(runtime) == journalA, "A current B host accepted A's captured review.");
                var journalB = runtime.Services.GetRequiredService<Sr5CareerReputationJournal>()
                    .ForOwner(account.Owner.Capture(), service => service);
                Require(!journalB.TryGet(runtime.Owner.CurrentOwnerId, id, receiptA.Command.Request.OperationId,
                    out var foreign, out _) && foreign is null
                    && !journalB.TryResolve(receiptA, () => true, out _, out _, out _),
                    "Cross-account operation lookup or receipt recovery succeeded.");
                await modelB.ResumeHistoryAsync(receiptA.Command.Request.OperationId);
                Require(modelB.Checkpoint is null && ReputationJournalBytes(runtime) == journalA,
                    "Foreign history selection changed or exposed the journal.");
                modelB = await ReviewScopedReputationAsync(runtime, "Private scope B reason");
                await modelB.ConfirmAsync();
                Require(modelB.CanFinish && modelB.Checkpoint!.AccountScope != receiptA.AccountScope,
                    "Account B did not receive an independent receipt.");
                RequireReputationAccountScope(modelB.Checkpoint!, ownerB);
                var savedB = store.Get(ownerB, id).Value!;

                await account.LinkAsync("reputation-scope-a", "reputation-scope-a-2");
                await OpenReputationRunnerAsync(runtime, id);
                RequireReputationOwnerHidden(modelA);
                RequireReputationOwnerHidden(modelB);
                var reopenedA = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
                Require(reopenedA.History.Count == 1 && reopenedA.History[0] == receiptA,
                    "A -> B -> A did not recover only A's stable history.");

                // Switch epochs after native admission, immediately before Core
                // tries its lease. The captured epoch must prevent this write.
                var late = await ReviewScopedReputationAsync(runtime, "Retain original precommit intent");
                var beforeLate = store.Get(ownerA, id).Value!;
                probe.BeforeCommit = () =>
                {
                    probe.BeforeCommit = null;
                    account.LinkAsync("reputation-scope-b", "reputation-scope-b-2").GetAwaiter().GetResult();
                    account.LinkAsync("reputation-scope-a", "reputation-scope-a-3").GetAwaiter().GetResult();
                };
                await late.ConfirmAsync();
                RequireReputationOwnerHidden(late);
                RequireSameRewardDocument(beforeLate, store.Get(ownerA, id).Value!);
                RequireSameRewardDocument(savedB, store.Get(ownerB, id).Value!);
                await OpenReputationRunnerAsync(runtime, id);
                var retry = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
                Require(retry.Status == Sr5CareerReputationPhoneStatus.Pending && retry.OperationId == late.OperationId,
                    "A late owner change lost the unresolved original operation.");
                int commits = probe.Commits;
                await retry.RecoverAsync();
                Require(probe.Commits == commits, "Lookup retried an unresolved mutation.");

                Require(retry.CanRecover && !retry.CanRetry && retry.CanCloseSuperseded,
                    "An approval from an earlier account session can still write.");
                string beforeRefusal = ReputationJournalBytes(runtime);
                await retry.RetryAsync();
                Require(probe.Commits == commits && retry.OperationId == late.OperationId
                    && ReputationJournalBytes(runtime) == beforeRefusal, "Retry changed an expired approval.");
                await retry.CloseSupersededAsync();
                Require(retry.CanFinish && retry.Status == Sr5CareerReputationPhoneStatus.Superseded
                    && retry.Checkpoint?.Command.Request.OperationId == late.OperationId
                    && retry.Checkpoint.Receipt is null && probe.Commits == commits,
                    "An unchanged workspace could not safely close its expired precommit review.");
                RequireSameRewardDocument(beforeLate, store.Get(ownerA, id).Value!);
                RequireSameRewardDocument(savedB, store.Get(ownerB, id).Value!);
                var refreshed = await ReviewScopedReputationAsync(runtime, "New reviewed reputation change");
                Require(refreshed.CanConfirm && refreshed.OperationId != late.OperationId,
                    "A new review was not independent of the closed operation.");

                // Core commits once under A; a subsequent epoch switch leaves
                // Applying intact for a cold, lookup-only recovery.
                probe.AfterCommit = () =>
                {
                    probe.AfterCommit = null;
                    account.LinkAsync("reputation-scope-b", "reputation-scope-b-3").GetAwaiter().GetResult();
                    account.LinkAsync("reputation-scope-a", "reputation-scope-a-4").GetAwaiter().GetResult();
                };
                await refreshed.ConfirmAsync();
                pendingOperation = refreshed.OperationId;
                RequireReputationOwnerHidden(refreshed);
                Require(probe.Commits == commits + 1
                    && store.Get(ownerA, id).Value!.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Count == 2,
                    "Fresh confirmation did not record exactly one new change.");
                string unresolved = ReputationJournalBytes(runtime);
                await account.LinkAsync("reputation-scope-b", "reputation-scope-b-4");
                await OpenReputationRunnerAsync(runtime, id);
                var blockedB = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
                Require(!blockedB.CanEdit && !blockedB.CanRecover && blockedB.Checkpoint is null
                    && blockedB.History.Count == 0 && ReputationJournalBytes(runtime) == unresolved,
                    "Another account claimed or overwrote unresolved work.");
                RequireSameRewardDocument(savedB, store.Get(ownerB, id).Value!);
                await account.LinkAsync("reputation-scope-a", "reputation-scope-a-5");
            }

            using var restartedAccount = account.Restart();
            await restartedAccount.Owner.InitializeAsync();
            ReputationActionProbe? coldProbe = null;
            await using var cold = new NativeRewardRuntime(contentRoot, reputation: true,
                linkedOwners: restartedAccount.Owner, retainedStateDirectory: directory, preferenceStore: preferences,
                reputationDecorator: service => coldProbe = new(service));
            cold.Id = id;
            await OpenReputationRunnerAsync(cold, id);
            var recovery = await cold.Coordinator.PrepareCareerReputationEntryAsync(owner: cold.Owner);
            Require(recovery.Status == Sr5CareerReputationPhoneStatus.Pending && recovery.OperationId == pendingOperation,
                "Restart did not retain the original account's pending operation.");
            await recovery.RecoverAsync();
            Require(recovery.CanFinish && coldProbe!.Commits == 0, "Cold recovery replayed a committed mutation.");
            await recovery.RetryAsync();
            var history = await cold.Coordinator.PrepareCareerReputationEntryAsync(owner: cold.Owner);
            Require(coldProbe!.Commits == 0 && history.History.Count == 2
                && history.SupersededHistory.Count == 1
                && history.SupersededHistory.Single().Command.Request.Reason == "Retain original precommit intent"
                && history.History.All(row => row.Command.Request.Reason != "Private scope B reason"),
                "Restart mixed histories or duplicated a mutation.");
        }
        finally { Directory.Delete(directory, recursive: true); }
        Console.WriteLine("PASS reputation same-ID account isolation, epoch fencing and cold no-replay recovery");
    }

    private static async Task NativeReputationOtherRunnerPendingAsync(string contentRoot)
    {
        using var account = new ActualAccountFixture();
        await account.Owner.InitializeAsync();
        await account.LinkAsync("reputation-pending-a", "reputation-pending-a-1");
        ReputationActionProbe? observed = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true,
            linkedOwners: account.Owner, reputationDecorator: service => observed = new(service));
        await runtime.LoadRunnerAsync();
        var runnerA = runtime.Id;
        var pending = await ReviewScopedReputationAsync(runtime, "Private original pending reason");
        observed!.FailCommit = true;
        await pending.ConfirmAsync();
        Require(pending.Checkpoint is { IsTerminal: false } && pending.HasRetainedIntent,
            "SETUP: original runner did not retain its pending Reputation change.");
        observed.FailCommit = false;
        var unchanged = ReputationJournalUnchangedCheck(runtime);
        await runtime.LoadRunnerAsync();
        var runnerB = runtime.Id;
        Require(runnerB != runnerA, "SETUP: second runner reused the original workspace.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var savedB = store.Get(account.Owner.Capture().Owner, runnerB).Value!;
        var journal = runtime.Services.GetRequiredService<Sr5CareerReputationJournal>();
        var scopedJournal = journal.ForOwner(account.Owner.Capture(), service => service);
        Require(!scopedJournal.TryInspect(Guid.NewGuid(), runnerB, out var foreignState, out _, out var foreignBlock)
            && foreignState is null && foreignBlock == Sr5CareerReputationInspectionBlock.None
            && !journal.TryInspect(runtime.Owner.CurrentOwnerId, runnerB, out var unknownState, out _, out var unknownBlock)
            && unknownState is null && unknownBlock == Sr5CareerReputationInspectionBlock.None,
            "An incompatible owner or unknown account scope received another runner's recovery guidance.");
        var blocked = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
        var view = new Sr5CareerReputationView(blocked, action => action(), () => Task.CompletedTask);
        int reads = observed.Reads, previews = observed.Previews, commits = observed.Commits, lookups = observed.Lookups;
        var culture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (string language in new[] { "en", "es", "de" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                await blocked.InitializeAsync();
                view.Refresh();
                Require(blocked.Status == Sr5CareerReputationPhoneStatus.OtherRunnerPending && !blocked.CanEdit
                    && !blocked.CanCloseSuperseded && !blocked.UpdateDraft(new("1", "", "", "blocked")),
                    "Another runner's pending change became editable after reload.");
                RequireReputationOperationHidden(blocked, pending.OperationId);
                Require(ReputationElement<Label>(view, "status").Text == PhoneStrings.Get("ReputationWizardOtherRunnerPending", "missing")
                    && ReputationElement<Label>(view, "status").Text != "missing"
                    && !ReputationElement<VerticalStackLayout>(view, "inputs").IsVisible
                    && ReputationElement<Button>(view, "reload").IsEnabled
                    && !ReputationElement<Button>(view, "confirm").IsEnabled,
                    "The native block lost its localized recovery guidance or action fences.");
                await blocked.PreviewAsync();
                await blocked.PreviewAsync(burnStreetCred: true);
                await blocked.ConfirmAsync();
                blocked.CancelReview();
                await blocked.ResumeHistoryAsync(pending.OperationId);
                await blocked.RecoverAsync();
                await blocked.RetryAsync();
                await blocked.CloseSupersededAsync();
                unchanged();
            }
        }
        finally { CultureInfo.CurrentUICulture = culture; }
        Require(observed.Reads == reads && observed.Previews == previews && observed.Commits == commits && observed.Lookups == lookups,
            "Reload or a blocked action dispatched Reputation work for the second runner.");
        RequireSameRewardDocument(savedB, store.Get(account.Owner.Capture().Owner, runnerB).Value!);

        await account.LinkAsync("reputation-pending-b", "reputation-pending-b-1");
        var otherOwner = account.Owner.Capture().Owner;
        Require(store.CreateWorkspaceDocument(otherOwner, runnerB, savedB.Document).Success
            && store.SaveCheckpoint(otherOwner, runnerB, 1).Success, "SETUP: other-account runner failed.");
        await OpenReputationRunnerAsync(runtime, runnerB);
        view.Refresh();
        RequireReputationOwnerHidden(blocked);
        var privateBlock = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
        await privateBlock.InitializeAsync();
        Require(privateBlock.Status == Sr5CareerReputationPhoneStatus.Unavailable && !privateBlock.CanEdit,
            "Another account received guidance revealing the pending runner.");
        RequireReputationOperationHidden(privateBlock, pending.OperationId);
        unchanged();
        Require(observed.Reads == reads && observed.Previews == previews && observed.Commits == commits && observed.Lookups == lookups,
            "A separate account dispatched work for another account's pending Reputation change.");
        Console.WriteLine("PASS reputation other-runner guidance, repeated reload fencing and separate-account privacy");
    }

    private static async Task NativeReputationPrecommitColdRestartAsync(string contentRoot, bool beforeApplying)
    {
        using var account = new ActualAccountFixture();
        await account.Owner.InitializeAsync();
        await account.LinkAsync("reputation-precommit", "reputation-precommit-1");
        string directory = Directory.CreateTempSubdirectory("chummer-reputation-precommit-").FullName;
        var preferences = new RuntimePreferences();
        var owner = account.Owner.Capture().Owner;
        CharacterWorkspaceId id = default;
        WorkspaceStoredDocument original = null!;
        Sr5CareerReputationCheckpoint pending = null!;
        Action unchangedJournal = null!;
        try
        {
            ReputationActionProbe? liveProbe = null;
            await using (var runtime = new NativeRewardRuntime(contentRoot, reputation: true,
                linkedOwners: account.Owner, retainedStateDirectory: directory, preferenceStore: preferences,
                reputationDecorator: service => liveProbe = new(service)))
            {
                await runtime.LoadRunnerAsync();
                id = runtime.Id;
                var store = new FileWorkspaceStore(directory);
                original = store.Get(owner, id).Value!;
                var interrupted = await ReviewScopedReputationAsync(runtime, "Cold precommit reputation intent");
                var command = interrupted.Review!.Preview.Command with { ExplicitlyConfirmed = true };
                var probe = liveProbe!;
                if (beforeApplying)
                {
                    // Stop at the production journal's first durable write. The
                    // runner and command came from the live Core preview above.
                    var stamp = account.Owner.Capture();
                    var journal = runtime.Services.GetRequiredService<Sr5CareerReputationJournal>()
                        .ForOwner(stamp, inner => inner);
                    pending = new Sr5CareerReputationCheckpoint(1, 1, runtime.Owner.CurrentOwnerId,
                        Sr5CareerReputationPhase.Confirmed, command,
                        CharacterCareerReputationTransaction.CommandDigest(command),
                        AccountScope: journal.AccountScope, ReviewOrigin: journal.ReviewOrigin);
                    Require(journal.TryPrepare(pending, () => account.Owner.Capture() == stamp
                        && interrupted.CanConfirm, out var error, out var unknown) && !unknown && probe.Commits == 0,
                        "The production journal could not retain the confirmed review. " + error);
                }
                else
                {
                    probe.FailCommit = true;
                    await interrupted.ConfirmAsync();
                    Require(interrupted.Status == Sr5CareerReputationPhoneStatus.OutcomeUnknown
                        && interrupted.Checkpoint is { Phase: Sr5CareerReputationPhase.Applying, Receipt: null }
                        && interrupted.Checkpoint.Command == command && probe.Commits == 1,
                        "Precommit interruption did not retain the real original Applying command.");
                    pending = interrupted.Checkpoint!;
                }
                RequireReputationAccountScope(pending, owner);
                Require(pending.ReviewOrigin!.ModuleDigest == probe.ReviewModuleDigest,
                    "The interrupted review did not retain the actual Core module digest.");
                unchangedJournal = ReputationJournalUnchangedCheck(runtime);
                if (!beforeApplying)
                {
                    await interrupted.RecoverAsync();
                    await interrupted.CloseSupersededAsync();
                    Require(interrupted.Checkpoint == pending && !interrupted.CanFinish && probe.Commits == 1,
                        "A missing receipt alone retired a review from the current account epoch.");
                }
                unchangedJournal();
                RequireSameRewardDocument(original, store.Get(owner, id).Value!);
            }

            using var restartedAccount = account.Restart();
            await restartedAccount.Owner.InitializeAsync();
            var restartedOwner = restartedAccount.Owner.Capture();
            Require(restartedOwner.Owner == owner && restartedOwner.AuthorityInstanceId != pending.ReviewOrigin!.AuthorityId,
                "Cold restart did not retain the linked account while replacing its authority epoch.");
            ReputationActionProbe? coldProbe = null;
            await using var cold = new NativeRewardRuntime(contentRoot, reputation: true,
                linkedOwners: restartedAccount.Owner, retainedStateDirectory: directory, preferenceStore: preferences,
                reputationDecorator: service => coldProbe = new(service));
            cold.Id = id;
            await OpenReputationRunnerAsync(cold, id);
            var recovery = await cold.Coordinator.PrepareCareerReputationEntryAsync(owner: cold.Owner);
            var probeAfterRestart = coldProbe!;
            var coldStore = new FileWorkspaceStore(directory);
            Require(recovery.Status == Sr5CareerReputationPhoneStatus.Pending && recovery.Checkpoint == pending
                && recovery.OperationId == pending.Command.Request.OperationId
                && recovery.PendingOperation == pending.Command.Request.Operation
                && recovery.HasRetainedIntent && recovery.CanRecover && recovery.CanCloseSuperseded
                && !recovery.CanRetry && !recovery.CanConfirm && !recovery.CanEdit
                && recovery.History.Count == 0 && recovery.SupersededHistory.Count == 0
                && probeAfterRestart.ReviewModuleDigest == pending.ReviewOrigin!.ModuleDigest,
                "Restart replaced the original action or reactivated approval from the previous epoch.");
            unchangedJournal();
            if (!beforeApplying) await recovery.RecoverAsync();
            await recovery.RetryAsync();
            await recovery.ConfirmAsync();
            Require(recovery.Checkpoint == pending && !recovery.CanRetry && !recovery.CanFinish
                && probeAfterRestart.Commits == 0 && (beforeApplying || probeAfterRestart.Lookups > 0),
                "Cold lookup or retained approval replayed or replaced the original action.");
            unchangedJournal();
            RequireSameRewardDocument(original, coldStore.Get(owner, id).Value!);

            // A cold start uses the same Core modules. A changed module
            // digest must still fail the original command's binding check.
            var origin = pending.ReviewOrigin!;
            string differentModule = origin.ModuleDigest == new string('0', 64) ? new string('1', 64) : new string('0', 64);
            Require(await Task.Run(() =>
                !probeAfterRestart.CanRetireExpiredReview(pending.Command, origin.AuthorityId,
                    origin.TransitionRevision, differentModule)
                && probeAfterRestart.CanRetireExpiredReview(pending.Command, origin.AuthorityId,
                    origin.TransitionRevision, origin.ModuleDigest)),
                "Cold retirement accepted the wrong module or rejected the exact unchanged review.");
            unchangedJournal();
            RequireSameRewardDocument(original, coldStore.Get(owner, id).Value!);

            await recovery.CloseSupersededAsync();
            Require(recovery.CanFinish && recovery.Status == Sr5CareerReputationPhoneStatus.Superseded
                && recovery.Checkpoint is { Phase: Sr5CareerReputationPhase.Superseded, Receipt: null } closed
                && closed.Command == pending.Command && closed.CommandDigest == pending.CommandDigest
                && closed.ReviewOrigin == pending.ReviewOrigin && closed.AccountScope == pending.AccountScope
                && closed.SupersededAtRevision == original.ContentRevision
                && probeAfterRestart.Commits == 0,
                "Real Core proof did not explicitly retire only the original unchanged precommit intent.");
            RequireReputationAccountScope(recovery.Checkpoint!, owner);
            RequireSameRewardDocument(original, coldStore.Get(owner, id).Value!);

            var closedJournal = ReputationJournalUnchangedCheck(cold);
            var fresh = await ReviewScopedReputationAsync(cold, pending.Command.Request.Reason);
            Require(fresh.CanConfirm && fresh.OperationId != pending.Command.Request.OperationId
                && fresh.Review!.Preview.Command.Binding.WorkspaceRevision == original.ContentRevision
                && fresh.History.Count == 0 && fresh.SupersededHistory.Count == 1
                && fresh.SupersededHistory.Single() == recovery.Checkpoint && probeAfterRestart.Commits == 0,
                "Closing the old review wrote reputation or failed to require a fresh independent review.");
            await recovery.RetryAsync();
            closedJournal();
            RequireSameRewardDocument(original, coldStore.Get(owner, id).Value!);
            await fresh.ConfirmAsync();
            Require(fresh.CanFinish && fresh.Checkpoint is { Phase: Sr5CareerReputationPhase.Applied, Receipt: not null }
                && probeAfterRestart.Commits == 1,
                "Fresh explicit confirmation did not record exactly one reputation change.");
            RequireReputationAccountScope(fresh.Checkpoint!, owner);
            var saved = coldStore.Get(owner, id).Value!;
            Require(saved.ContentRevision == original.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                && saved.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Count == 1,
                "Precommit recovery introduced an extra workspace write or receipt.");
            var history = await cold.Coordinator.PrepareCareerReputationEntryAsync(owner: cold.Owner);
            Require(history.History.Count == 1 && history.History.Single() == fresh.Checkpoint
                && history.SupersededHistory.Count == 1 && history.SupersededHistory.Single() == recovery.Checkpoint
                && probeAfterRestart.Commits == 1,
                "Cold precommit recovery lost the original action or duplicated fresh confirmation.");
        }
        finally { Directory.Delete(directory, recursive: true); }
        Console.WriteLine($"PASS reputation precommit cold restart, proof-gated retirement and fresh explicit confirmation ({pending.Phase})");
    }

    private static async Task NativeReputationLegacyLinkedScopeAsync(string contentRoot)
    {
        using var account = new ActualAccountFixture();
        await account.Owner.InitializeAsync();
        await account.LinkAsync("reputation-legacy-account-a", "reputation-legacy-account-a-1");
        var ownerA = account.Owner.Capture().Owner;
        string directory = Directory.CreateTempSubdirectory("chummer-reputation-legacy-linked-").FullName;
        var preferences = new RuntimePreferences();
        CharacterWorkspaceId id = default;
        Sr5CareerReputationCheckpoint legacyA = null!;
        Action unchangedJournal = null!, unchangedDocuments = null!;
        try
        {
            ReputationActionProbe? probe = null;
            await using (var runtime = new NativeRewardRuntime(contentRoot, reputation: true,
                linkedOwners: account.Owner, retainedStateDirectory: directory, preferenceStore: preferences,
                reputationDecorator: service => probe = new(service)))
            {
                await runtime.LoadRunnerAsync();
                id = runtime.Id;
                var store = new FileWorkspaceStore(directory);
                var initial = store.Get(ownerA, id).Value!;
                Require(store.CreateWorkspaceDocument(id, initial.Document).Success
                    && store.SaveCheckpoint(id, 1).Success,
                    "Same-ID local runner fixture failed.");
                var savedLocal = store.Get(id).Value!;
                var modelA = await ReviewScopedReputationAsync(runtime, "Private pre-change linked A reason");
                await modelA.ConfirmAsync();
                Require(modelA.CanFinish && probe!.Commits == 1, "Linked A did not produce its real Core receipt.");
                RequireReputationAccountScope(modelA.Checkpoint!, ownerA);
                var savedA = store.Get(ownerA, id).Value!;
                unchangedDocuments = () =>
                {
                    RequireSameRewardDocument(savedLocal, store.Get(id).Value!);
                    RequireSameRewardDocument(savedA, store.Get(ownerA, id).Value!);
                };
                legacyA = WriteLegacyReputationCheckpoint(runtime, modelA.Checkpoint!);
                Guid operation = legacyA.Command.Request.OperationId;
                unchangedJournal = ReputationJournalUnchangedCheck(runtime);

                await account.Account.UnlinkAsync();
                await OpenReputationRunnerAsync(runtime, id);
                Require(account.Owner.Capture().Owner.IsLocalSingleUser && runtime.Owner.CurrentOwnerId == legacyA.OwnerId,
                    "The unlinked fixture must share A's workspace ID, preferences and checkpoint owner GUID.");
                RequireReputationOwnerHidden(modelA);
                var local = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
                Require(local.CanEdit, "A terminal legacy receipt blocked an unrelated local runner.");
                RequireReputationOperationHidden(local, operation);
                var localJournal = runtime.Services.GetRequiredService<Sr5CareerReputationJournal>()
                    .ForOwner(account.Owner.Capture(), service => service);
                Require(!localJournal.TryGet(runtime.Owner.CurrentOwnerId, id, operation, out var foreign, out _) && foreign is null
                    && !localJournal.TryResolve(legacyA, () => true, out _, out _, out _),
                    "Local journal lookup adopted a pre-change linked receipt with null scope.");
                var localLookup = runtime.ReputationService.Lookup(id, operation, legacyA.CommandDigest);
                Require(localLookup.Outcome == CharacterCareerReputationOutcome.NotFound && localLookup.Receipt is null,
                    "The independent local Core partition unexpectedly contains A's receipt.");
                await local.ResumeHistoryAsync(operation);
                await local.RecoverAsync();
                await local.RetryAsync();
                var localCoordinator = ReputationCoordinator(local);
                var refusedRecovery = await localCoordinator.RecoverAsync(operation);
                var refusedRetry = await localCoordinator.RetryAsync(operation);
                Require(refusedRecovery.Status == Sr5CareerReputationResolutionStatus.Blocked && refusedRecovery.Checkpoint is null
                    && refusedRetry.Status == Sr5CareerReputationResolutionStatus.Blocked && refusedRetry.Checkpoint is null
                    && probe!.Commits == 1, "The local runner resumed or repeated A's private operation.");
                RequireReputationOperationHidden(local, operation);
                unchangedJournal();
                unchangedDocuments();

                await account.LinkAsync("reputation-legacy-account-a", "reputation-legacy-account-a-2");
                await OpenReputationRunnerAsync(runtime, id);
                var relinked = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
                Require(account.Owner.Capture().Owner == ownerA && relinked.History.Count == 1 && relinked.History[0] == legacyA,
                    "Relink did not recover A's exact legacy history through its own Core receipt.");
                await relinked.ResumeHistoryAsync(operation);
                Require(relinked.CanFinish && relinked.Checkpoint == legacyA && probe!.Commits == 1,
                    "Relink lost or replayed A's original matching receipt.");
                unchangedJournal();
                unchangedDocuments();
            }

            using var restartedAccount = account.Restart();
            await restartedAccount.Owner.InitializeAsync();
            ReputationActionProbe? coldProbe = null;
            await using var cold = new NativeRewardRuntime(contentRoot, reputation: true,
                linkedOwners: restartedAccount.Owner, retainedStateDirectory: directory, preferenceStore: preferences,
                reputationDecorator: service => coldProbe = new(service));
            cold.Id = id;
            await OpenReputationRunnerAsync(cold, id);
            var history = await cold.Coordinator.PrepareCareerReputationEntryAsync(owner: cold.Owner);
            Require(restartedAccount.Owner.Capture().Owner == ownerA && history.History.Count == 1 && history.History[0] == legacyA,
                "Restart did not recover only A's original legacy receipt.");
            await history.ResumeHistoryAsync(legacyA.Command.Request.OperationId);
            await history.RecoverAsync();
            await history.RetryAsync();
            var lookup = cold.ReputationService.Lookup(id, legacyA.Command.Request.OperationId, legacyA.CommandDigest);
            Require(history.CanFinish && history.Checkpoint == legacyA && history.Checkpoint?.Receipt == legacyA.Receipt
                && lookup.Outcome == CharacterCareerReputationOutcome.Replayed && lookup.Receipt == legacyA.Receipt
                && coldProbe!.Commits == 0, "Cold linked recovery changed the receipt or repeated its mutation.");
            unchangedJournal();
            unchangedDocuments();
        }
        finally { Directory.Delete(directory, recursive: true); }
        Console.WriteLine("PASS real pre-change linked reputation receipt isolation, relink and cold read-only recovery");
    }

    private static async Task NativeReputationLegacyScopeAsync(string contentRoot)
    {
        using var account = new ActualAccountFixture();
        await account.Owner.InitializeAsync();
        string directory = Directory.CreateTempSubdirectory("chummer-reputation-legacy-").FullName;
        var preferences = new RuntimePreferences();
        CharacterWorkspaceId id = default;
        Guid localOperation = Guid.Empty;
        Sr5CareerReputationCheckpoint legacyLocal = null!;
        Action unchangedLegacyJournal = null!, unchangedLocalDocument = null!;
        Action<Chummer.Contracts.Owners.OwnerScope>? seedLinkedCopy = null;
        try
        {
            await using (var original = new NativeRewardRuntime(contentRoot, reputation: true,
                linkedOwners: account.Owner, retainedStateDirectory: directory, preferenceStore: preferences))
            {
                await original.LoadRunnerAsync();
                id = original.Id;
                var seedStore = new FileWorkspaceStore(directory);
                var initial = seedStore.Get(id).Value!.Document;
                seedLinkedCopy = owner => Require(seedStore.CreateWorkspaceDocument(owner, id, initial).Success
                    && seedStore.SaveCheckpoint(owner, id, 1).Success, "Same-ID linked fixture failed.");
                var local = await ReviewScopedReputationAsync(original, "Existing unlinked local receipt");
                await local.ConfirmAsync();
                localOperation = local.OperationId;
                Require(local.CanFinish, "Local fixture did not produce its real Core receipt.");
                RequireReputationAccountScope(local.Checkpoint!, account.Owner.Capture().Owner);
                var savedLocal = seedStore.Get(id).Value!;
                unchangedLocalDocument = () => RequireSameRewardDocument(savedLocal, seedStore.Get(id).Value!);
                legacyLocal = WriteLegacyReputationCheckpoint(original, local.Checkpoint!);
                unchangedLegacyJournal = ReputationJournalUnchangedCheck(original);
            }
            using var restartedAccount = account.Restart();
            await restartedAccount.Owner.InitializeAsync();
            ReputationActionProbe? probe = null;
            await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true,
                linkedOwners: restartedAccount.Owner, retainedStateDirectory: directory, preferenceStore: preferences,
                reputationDecorator: service => probe = new(service));
            runtime.Id = id;
            await OpenReputationRunnerAsync(runtime, id);
            var old = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
            Require(old.History.Count == 1 && old.History[0] == legacyLocal,
                "A legitimate legacy local receipt disappeared on restart.");
            await old.ResumeHistoryAsync(localOperation);
            await old.RecoverAsync();
            await old.RetryAsync();
            var localLookup = runtime.ReputationService.Lookup(id, localOperation, legacyLocal.CommandDigest);
            Require(restartedAccount.Owner.Capture().Owner.IsLocalSingleUser
                && old.CanFinish && old.Checkpoint == legacyLocal && old.Checkpoint?.Receipt == legacyLocal.Receipt
                && localLookup.Outcome == CharacterCareerReputationOutcome.Replayed && localLookup.Receipt == legacyLocal.Receipt
                && probe!.Commits == 0, "Exact local Core lookup lost the legacy receipt or repeated its mutation.");
            unchangedLegacyJournal();
            unchangedLocalDocument();

            string terminalHistory = ReputationJournalBytes(runtime);
            await restartedAccount.LinkAsync("reputation-legacy-linked", "reputation-legacy-grant-1");
            seedLinkedCopy!(restartedAccount.Owner.Capture().Owner);
            await OpenReputationRunnerAsync(runtime, id);
            var linkedHistory = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
            Require(linkedHistory.CanEdit && linkedHistory.History.Count == 0 && linkedHistory.Checkpoint is null
                && ReputationJournalBytes(runtime) == terminalHistory,
                "A linked account adopted or rewrote an existing unscoped local receipt.");
            unchangedLegacyJournal();
            unchangedLocalDocument();
            await restartedAccount.Account.UnlinkAsync();
            await OpenReputationRunnerAsync(runtime, id);

            var pending = await ReviewScopedReputationAsync(runtime, "Unresolved new scoped local reason");
            probe!.FailCommit = true;
            await pending.ConfirmAsync();
            Require(pending.Checkpoint?.Phase == Sr5CareerReputationPhase.Applying, "Local pending fixture failed.");
            var localPending = pending.Checkpoint!;
            RequireReputationAccountScope(localPending, restartedAccount.Owner.Capture().Owner);
            string retained = ReputationJournalBytes(runtime);
            var store = new FileWorkspaceStore(directory);
            await restartedAccount.LinkAsync("reputation-legacy-linked", "reputation-legacy-grant-2");
            var linked = restartedAccount.Owner.Capture();
            await OpenReputationRunnerAsync(runtime, id);
            RequireReputationOwnerHidden(old);
            RequireReputationOwnerHidden(pending);
            var blocked = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
            var scoped = runtime.Services.GetRequiredService<Sr5CareerReputationJournal>().ForOwner(linked, service => service);
            Require(!blocked.CanEdit && !blocked.CanRecover && blocked.History.Count == 0 && blocked.Checkpoint is null
                && !scoped.TryGet(runtime.Owner.CurrentOwnerId, id, localOperation, out var receipt, out _) && receipt is null
                && !scoped.TryGet(runtime.Owner.CurrentOwnerId, id, pending.OperationId, out var intent, out _) && intent is null
                && ReputationJournalBytes(runtime) == retained,
                "A linked account adopted ambiguous local history or pending intent.");

            await restartedAccount.Account.UnlinkAsync();
            await OpenReputationRunnerAsync(runtime, id);
            var recovery = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
            Require(restartedAccount.Owner.Capture().Owner.IsLocalSingleUser
                && recovery.OperationId == pending.OperationId && recovery.Checkpoint == localPending && recovery.CanRecover,
                "Returning to the exact local owner did not preserve its newly scoped pending recovery.");
            int dispatches = probe.Commits;
            await recovery.RecoverAsync();
            Require(probe.Commits == dispatches, "Local lookup dispatched a retry.");
            Require(!recovery.CanRetry && recovery.CanCloseSuperseded, "Unlink reactivated the old local approval.");
            probe.FailCommit = false;
            await recovery.RetryAsync();
            Require(probe.Commits == dispatches && recovery.Checkpoint == localPending,
                "An expired local approval was retried.");
            await recovery.CloseSupersededAsync();
            Require(recovery.CanFinish && recovery.Status == Sr5CareerReputationPhoneStatus.Superseded
                && recovery.Checkpoint?.Command == localPending.Command && recovery.Checkpoint.Receipt is null
                && probe.Commits == dispatches, "Local approval was not closed without a write.");
            unchangedLocalDocument();
            RequireReputationAccountScope(recovery.Checkpoint!, restartedAccount.Owner.Capture().Owner);
            var fresh = await ReviewScopedReputationAsync(runtime, "New scoped local review");
            Require(fresh.CanConfirm && fresh.OperationId != localPending.Command.Request.OperationId,
                "The next local review reused the expired approval.");
            await fresh.ConfirmAsync();
            await fresh.RecoverAsync();
            Require(fresh.CanFinish && probe.Commits == dispatches + 1
                && store.Get(id).Value!.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Count == 2,
                "Fresh local confirmation lost or duplicated a mutation.");

            // A pre-change pending command has no owner proof. Even its former
            // local runner must not claim it merely because the scope is absent.
            var competing = (await ReviewScopedReputationAsync(runtime, "Competing local reputation write")).Review!;
            var ambiguous = await ReviewScopedReputationAsync(runtime, "Private pre-change pending reason");
            probe.FailCommit = true;
            await ambiguous.ConfirmAsync();
            Require(ambiguous.Checkpoint?.Phase == Sr5CareerReputationPhase.Applying,
                "Uncommitted legacy pending fixture failed.");
            RequireReputationAccountScope(ambiguous.Checkpoint!, restartedAccount.Owner.Capture().Owner);
            var legacyPending = WriteLegacyReputationCheckpoint(runtime, ambiguous.Checkpoint!);
            var beforeBlocked = store.Get(id).Value!;
            int blockedCommits = probe.Commits;
            probe.FailCommit = false;
            var unchangedPendingJournal = ReputationJournalUnchangedCheck(runtime);
            var missing = runtime.ReputationService.Lookup(id, ambiguous.OperationId, legacyPending.CommandDigest);
            Require(missing.Outcome == CharacterCareerReputationOutcome.NotFound && missing.Receipt is null
                && missing.CurrentWorkspaceRevision == legacyPending.Command.Binding.WorkspaceRevision,
                "The scope-less pending fixture must have no proven commit or superseding revision.");
            var unavailable = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: runtime.Owner);
            Require(unavailable.Status == Sr5CareerReputationPhoneStatus.Unavailable && !unavailable.CanEdit
                && unavailable.Snapshot is null && !unavailable.UpdateDraft(new("1", "", "", "Blocked competing write")),
                "An unproven scope-less pending action did not block competing writes.");
            RequireReputationOperationHidden(unavailable, ambiguous.OperationId);
            await unavailable.InitializeAsync();
            await unavailable.ResumeHistoryAsync(ambiguous.OperationId);
            await unavailable.RecoverAsync();
            await unavailable.RetryAsync();
            var unavailableCoordinator = ReputationCoordinator(unavailable);
            var refusedRecovery = await unavailableCoordinator.RecoverAsync(ambiguous.OperationId);
            var refusedRetry = await unavailableCoordinator.RetryAsync(ambiguous.OperationId);
            var refusedCompeting = await unavailableCoordinator.ConfirmAsync(competing);
            Require(refusedRecovery.Status == Sr5CareerReputationResolutionStatus.Blocked && refusedRecovery.Checkpoint is null
                && refusedRetry.Status == Sr5CareerReputationResolutionStatus.Blocked && refusedRetry.Checkpoint is null
                && refusedCompeting.Status == Sr5CareerReputationResolutionStatus.Blocked && refusedCompeting.Checkpoint is null
                && probe.Commits == blockedCommits,
                "An ambiguous legacy pending command was exposed, auto-replayed or bypassed by a competing write.");
            RequireReputationOperationHidden(unavailable, ambiguous.OperationId);
            Require(unavailable.Status == Sr5CareerReputationPhoneStatus.Unavailable && !unavailable.CanEdit,
                "A repeated appearance made an unproven legacy pending command available.");
            unchangedPendingJournal();
            RequireSameRewardDocument(beforeBlocked, store.Get(id).Value!);
        }
        finally { Directory.Delete(directory, recursive: true); }
        Console.WriteLine("PASS legacy local receipt lookup, expired approval closure and fresh local confirmation and private unproven legacy pending quarantine");
    }

    private static async Task NativeReputationActionsOnUiAsync(string contentRoot, IssuedPageUiContext ui)
    {
        foreach (bool permitsBurn in new[] { false, true })
        {
            ReputationActionProbe? probe = null;
            await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true,
                reputationDecorator: service => probe = new(service));
            await runtime.LoadRunnerAsync(permitsBurn ? null : """
                <character><name>Reputation without burn</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><karma>0</karma><nuyen>1000</nuyen>
                <streetcred>0</streetcred><notoriety>4</notoriety><publicawareness>6</publicawareness>
                <burntstreetcred>0</burntstreetcred><improvements/>
                <contacts/><expenses/><notes>Retain unrelated data</notes></character>
                """);
            var owner = new ReputationActionOwner(runtime.Owner.CurrentOwnerId);
            var model = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: owner);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(runtime.Id).Value!;
            bool defer = false;
            Func<Task>? queued = null;
            var view = new Sr5CareerReputationView(model, action =>
            {
                if (!defer) return action();
                queued = action;
                return Task.CompletedTask;
            }, () => Task.CompletedTask);
            Button Button(string id) => ReputationElement<Button>(view, id);
            async Task ClickAsync(string id, bool retained = false)
            {
                await ui.BeginAsyncVoid(() =>
                {
                    if (retained) RewardPropagateClick(Button(id));
                    else ((IButtonController)Button(id)).SendClicked();
                });
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            Require(model.CanEdit && model.Snapshot?.Reputation.CanBurnStreetCred == permitsBurn,
                "SETUP: real Core did not establish the requested burn capability.");
            Require(Button("burn").IsVisible == permitsBurn && Button("burn").IsEnabled == permitsBurn
                    && Button("preview").IsVisible && Button("preview").IsEnabled && !Button("reload").IsVisible,
                "Ordinary editing exposed an irrelevant action or hid a permitted preview/burn.");
            Require(new[] { "history-heading", "history", "resume", "older", "newer", "receipt", "separate-burn" }
                    .All(id => !ReputationElement<View>(view, id).IsVisible),
                "An empty history/result retained its heading, controls or blank label.");
            if (!permitsBurn)
            {
                await ClickAsync("burn", retained: true);
                Require(probe!.Previews == 0 && model.Review is null,
                    "A hidden unavailable Burn still dispatched a Core preview.");
                RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
                continue;
            }

            var cred = ReputationElement<Entry>(view, "street-cred");
            var reason = ReputationElement<Editor>(view, "reason");
            cred.Text = "1";
            reason.Text = "Original reputation intent";
            var draft = model.Draft;
            var operation = model.OperationId;
            view.Refresh();
            Require(!Button("burn").IsVisible && ReputationElement<Label>(view, "separate-burn").IsVisible
                    && model.Draft == draft && cred.Text == "1" && reason.Text == draft.Reason,
                "Rendering lost the draft or omitted the separate-burn explanation.");
            await ClickAsync("burn", retained: true);
            Require(probe!.Previews == 0, "A retained conflicting Burn dispatched a preview.");

            defer = true;
            await ClickAsync("preview");
            Require(queued is not null, "The real Preview control did not enter the action runner.");
            owner.CurrentOwnerId = Guid.NewGuid();
            await queued!();
            defer = false;
            Require(!ReputationElement<View>(view, "inputs").IsVisible && cred.Text == "" && reason.Text == ""
                    && ReputationElement<Label>(view, "facts").Text == ""
                    && !Button("reload").IsVisible && !Button("preview").IsVisible && !Button("burn").IsVisible,
                "A changed selection exposed retained runner facts or editing actions.");
            foreach (string id in new[] { "preview", "burn", "reload", "recover", "retry", "close-superseded", "resume", "done" })
                await ClickAsync(id, retained: true);
            Require(probe.Previews == 0 && model.Draft == draft && model.OperationId == operation,
                "A stale selection dispatched or replaced the original intent.");
            await model.InitializeAsync();
            owner.CurrentOwnerId = runtime.Owner.CurrentOwnerId;
            view.Refresh();
            Require(model.HasCurrentSelection && Button("reload").IsVisible && Button("reload").IsEnabled,
                "The original selection could not recover its cleared observation.");
            await ClickAsync("reload");
            Require(model.CanEdit && model.Draft == draft && !Button("reload").IsVisible,
                "In-scope Reload failed to restore editing without replacing the draft.");

            probe.FailRead = true;
            await model.InitializeAsync();
            view.Refresh();
            Require(model.Status == Sr5CareerReputationPhoneStatus.Unavailable
                    && Button("reload").IsVisible && Button("reload").IsEnabled
                    && !Button("preview").IsVisible && !Button("burn").IsVisible,
                "A failed read hid recovery or exposed editing actions.");
            probe.FailRead = false;
            await ClickAsync("reload");
            Require(model.CanEdit && model.Draft == draft && !Button("reload").IsVisible,
                "Read recovery did not preserve the original editable draft.");

            defer = true;
            await ClickAsync("preview");
            cred.Text = "2";
            await queued!();
            Require(probe.Previews == 0, "A queued Preview acted on a newer draft.");
            cred.Text = "";
            await ClickAsync("burn");
            using var nextLifetime = new CancellationTokenSource();
            view.SetLifetime(nextLifetime.Token);
            await queued!();
            defer = false;
            Require(probe.Previews == 0, "A queued Burn acquired a newer page lifetime.");

            cred.Text = "1";
            probe.FailPreview = true;
            await ClickAsync("preview");
            Require(model.Status == Sr5CareerReputationPhoneStatus.ReviewUnavailable
                    && Button("reload").IsVisible && Button("reload").IsEnabled,
                "An unavailable review hid the scoped reload action.");
            probe.FailPreview = false;
            await ClickAsync("reload");
            await ClickAsync("preview");
            Require(model.CanConfirm && probe.Previews > 0 && !Button("reload").IsVisible,
                "The current real Preview control did not produce the Core review.");
            probe.FailCommit = true;
            await ClickAsync("confirm");
            var command = model.Checkpoint!.Command;
            Require(model.Status == Sr5CareerReputationPhoneStatus.OutcomeUnknown && probe.Commits == 1
                    && new[] { "recover", "retry", "close-superseded" }.All(id => Button(id).IsVisible && Button(id).IsEnabled)
                    && !Button("preview").IsVisible && !Button("burn").IsVisible && !Button("reload").IsVisible,
                "Unknown outcome lost its original recovery actions or exposed fresh editing/reload.");
            var pending = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: owner);
            var pendingView = new Sr5CareerReputationView(pending, action => action(), () => Task.CompletedTask);
            Require(pending.Status == Sr5CareerReputationPhoneStatus.Pending && pending.Checkpoint?.Command == command
                    && new[] { "recover", "retry", "close-superseded" }
                        .All(id => ReputationElement<Button>(pendingView, id) is { IsVisible: true, IsEnabled: true })
                    && !ReputationElement<Button>(pendingView, "reload").IsVisible,
                "Reopened pending intent lost its recovery controls or original operation.");
            await ClickAsync("recover");
            Require(probe.Commits == 1 && probe.Lookups > 0 && model.Checkpoint?.Command == command,
                "Lookup recovery replayed or rebound the pending command.");
            RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
            probe.FailCommit = false;
            await ClickAsync("retry");
            Require(model.CanFinish && model.OperationId == operation && model.Checkpoint?.Command == command
                    && Button("done").IsVisible && !Button("reload").IsVisible,
                "Explicit Retry failed to finish the original operation.");
            var saved = store.Get(runtime.Id).Value!;
            foreach (string id in new[] { "confirm", "retry", "recover", "burn" })
                await ClickAsync(id, retained: true);
            Require(probe.Commits == 2 && saved.SavedRevision == original.SavedRevision + 1
                    && saved.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Count == 1,
                "Retained terminal clicks repeated a reputation mutation.");
            var historyModel = await runtime.Coordinator.PrepareCareerReputationEntryAsync(owner: owner);
            Func<Task>? resume = null;
            var historyView = new Sr5CareerReputationView(historyModel, action =>
            { resume = action; return Task.CompletedTask; }, () => Task.CompletedTask);
            var history = ReputationElement<Picker>(historyView, "history");
            var historyOperation = historyModel.OperationId;
            Require(ReputationElement<Label>(historyView, "history-heading").IsVisible && history.Items.Count == 1,
                "Nonempty history lost its heading or actual saved receipt.");
            history.SelectedIndex = 0;
            await ui.BeginAsyncVoid(() => ((IButtonController)ReputationElement<Button>(historyView, "resume")).SendClicked());
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(resume is not null, "The actual history control did not queue its selected receipt.");
            owner.CurrentOwnerId = Guid.NewGuid();
            await resume!();
            Require(history.SelectedIndex == -1 && history.ItemsSource is null
                    && !ReputationElement<Label>(historyView, "history-heading").IsVisible
                    && !history.IsVisible && !ReputationElement<Button>(historyView, "resume").IsVisible
                    && historyModel.OperationId == historyOperation && probe.Commits == 2,
                "A queued history click exposed or resumed a different selection's receipt.");
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        }
        Console.WriteLine("PASS actual reputation control visibility, scoped reload, stale delivery and original-operation recovery");
    }

    private sealed class ReputationActionOwner(Guid ownerId) : ISr5CareerCheckpointOwnerAuthority
    {
        public Guid CurrentOwnerId { get; set; } = ownerId;
    }

    private sealed class ReputationActionProbe(ICharacterCareerReputationService inner) : ICharacterCareerReputationService
    {
        public bool FailRead, FailPreview, FailCommit;
        public Action? BeforeCommit, AfterCommit;
        public int Previews, Commits, Lookups, Reads;
        public string? ReviewModuleDigest => inner.ReviewModuleDigest;
        public CharacterCareerReputationReadResult Read(CharacterWorkspaceId id)
        {
            Interlocked.Increment(ref Reads);
            return FailRead ? throw new IOException("Controlled reputation read failure") : inner.Read(id);
        }
        public CharacterCareerReputationPreviewResult Preview(CharacterCareerReputationRequest request)
        {
            Interlocked.Increment(ref Previews);
            return FailPreview ? throw new IOException("Controlled reputation preview failure") : inner.Preview(request);
        }
        public CharacterCareerReputationResult Commit(CharacterCareerReputationCommand command, CancellationToken token = default)
        {
            Interlocked.Increment(ref Commits);
            BeforeCommit?.Invoke();
            var result = FailCommit ? throw new IOException("Controlled reputation commit interruption") : inner.Commit(command, token);
            AfterCommit?.Invoke();
            return result;
        }
        public bool CanRetireExpiredReview(CharacterCareerReputationCommand command, string originalAuthorityId,
            long originalTransitionRevision, string? originalModuleDigest = null)
            => inner.CanRetireExpiredReview(command, originalAuthorityId, originalTransitionRevision, originalModuleDigest);
        public CharacterCareerReputationResult Lookup(CharacterWorkspaceId id, Guid operation, string digest)
        { Interlocked.Increment(ref Lookups); return inner.Lookup(id, operation, digest); }
    }

    private static async Task NativeReputationContinuationPersistsAndReturnsOnUiAsync(
        string contentRoot, IssuedPageUiContext ui)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true);
        await runtime.LoadRunnerAsync();
        Require(runtime.Coordinator.SupportsCareerReputationEntry, "Actual Core/DI reputation capability was not composed.");
        var reward = await runtime.PrepareRewardAsync();
        var page = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, reward);
        var navigation = new NavigationPage(page);
        var rewardView = RewardPageView(page);
        var reputationButton = RewardElement<Button>(rewardView, "sr5-reward-reputation");
        Require(!reputationButton.IsVisible && !reputationButton.IsEnabled,
            "Unconfirmed rewards exposed an authorized consequence entry.");
        await ExpectConsequencesRejectedAsync(() => page.OpenReputationAsync(default));
        await reward.ConfirmAsync();
        await ShowSavedRewardOptionsAsync(page, ui);
        Require(reward.CanContinue && reputationButton.IsVisible && reputationButton.IsEnabled,
            "Saved rewards did not expose ordinary local reputation review.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var rewarded = store.Get(runtime.Id).Value!;
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            await ExpectConsequencesRejectedAsync(() => page.OpenReputationAsync(canceled.Token), canceled: true);
            Require(navigation.Navigation.NavigationStack.Count == 1, "Canceled entry navigated.");
        }
        await ui.BeginAsyncVoid(() => ((IButtonController)reputationButton).SendClicked());
        await ui.DrainDispatchedAsyncVoidAsync();
        IssuedPageLifecycle(page, "OnDisappearing");
        Require(navigation.CurrentPage is Sr5CareerReputationWizardPage, "Reputation entry used the generic XML editor.");
        var reputationPage = (Sr5CareerReputationWizardPage)navigation.CurrentPage;
        var model = ReputationField<Sr5CareerReputationPhoneModel>(reputationPage, "_model");
        var view = ReputationField<Sr5CareerReputationView>(reputationPage, "_view");
        var inputs = ReputationElement<VerticalStackLayout>(view, "inputs");
        Require(!ReputationButton(reputationPage, "preview").IsEnabled, "Unattached page enabled actions.");
        using var lifetime = InstallManagedReputationLifetime(reputationPage);
        await InvokeTokenPageActionAsync(reputationPage, "PrepareForAppearanceRefreshAsync", lifetime.Token);
        var coreRead = runtime.ReputationService.Read(runtime.Id);
        Require(model.CanEdit && ReputationButton(reputationPage, "preview").IsEnabled,
            $"Actual saved runner reputation projection unavailable: {model.Status}; {coreRead.Outcome}: {coreRead.Error}");
        Require(inputs.IsVisible, "Fresh reputation entry hid its input form.");
        var cred = ReputationElement<Entry>(view, "street-cred");
        var notoriety = ReputationElement<Entry>(view, "notoriety");
        cred.Text = "1";
        notoriety.Text = "-1";
        ReputationElement<Editor>(view, "reason").Text = "Local after-run reputation decision";
        Require(model.Draft.StreetCred == "1" && model.Draft.Notoriety == "-1" && model.Draft.PublicAwareness == "",
            "Native controls changed signed input intent or made an empty field a zero.");
        await model.PreviewAsync(culture: CultureInfo.InvariantCulture);
        view.Refresh();
        Require(model.CanConfirm && ReputationButton(reputationPage, "confirm").IsEnabled,
            "Actual Core preview did not become reviewable: " + model.Status);
        RequireSameRewardDocument(rewarded, store.Get(runtime.Id).Value!);
        await model.ConfirmAsync(); // Explicit managed decision, not a native Android click/alert proof.
        view.Refresh();
        Require(model.CanFinish && model.Status == Sr5CareerReputationPhoneStatus.Recorded,
            "Reputation commit failed to reload actual presenter/shell: " + model.Status);
        Require(!inputs.IsVisible && ReputationButton(reputationPage, "done").IsVisible
            && ReputationButton(reputationPage, "done").IsEnabled,
            "Saved reputation did not replace its disabled form with the finish action.");
        var saved = store.Get(runtime.Id).Value!;
        var xml = XDocument.Parse(saved.Document.Content).Root!;
        Require(saved.ContentRevision == rewarded.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                && runtime.Coordinator.State.SavedRevision == saved.SavedRevision
                && runtime.Shell.State.ActiveWorkspaceId == runtime.Id,
            "The native presenter did not adopt the exact reputation save.");
        Require(xml.Element("streetcred")?.Value == "11" && xml.Element("notoriety")?.Value == "3"
                && xml.Element("publicawareness")?.Value == "6" && xml.Element("karma")?.Value == "38"
                && xml.Element("nuyen")?.Value == "13500" && xml.Element("notes")?.Value == "Retain unrelated data"
                && saved.Document.AuxiliaryState.CharacterAfterRunRewardReceipts?.Count == 1
                && saved.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Count == 1
                && (saved.Document.AuxiliaryState.CharacterAfterRunSettlementReceipts?.Count ?? 0) == 0,
            "Local reputation changed unrelated values, duplicated rewards or invented GM settlement.");
        await model.ConfirmAsync();
        RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        var reopened = await runtime.Coordinator.PrepareCareerReputationEntryAsync();
        Require(reopened.History.Count == 1 && reopened.CanEdit && !reopened.CanFinish,
            "Reconstructed entry lost history or auto-resumed a write.");
        var reopenedView = new Sr5CareerReputationView(reopened, action => action(), () => Task.CompletedTask);
        var historyPicker = ReputationElement<Picker>(reopenedView, "history");
        var resume = ReputationElement<Button>(reopenedView, "resume");
        string expectedHistoryRow = string.Format(CultureInfo.CurrentCulture,
            PhoneStrings.Get("ReputationWizardHistoryRow", "HistoryRow"), saved.SavedRevision,
            PhoneStrings.Get("ReputationWizardRecorded", "Recorded"), model.Checkpoint!.Command.Request.Reason);
        Require(ReputationElement<Label>(reopenedView, "history-heading").IsVisible
                && historyPicker.IsVisible && historyPicker.IsEnabled && historyPicker.Items.Count == 1
                && historyPicker.Items[0] == expectedHistoryRow,
            "Reentered reputation picker did not show the actual committed character save.");
        Require(historyPicker.SelectedIndex == -1 && !resume.IsEnabled,
            "Reentered reputation history selected or resumed an operation automatically.");
        historyPicker.SelectedIndex = 0;
        Require(historyPicker.SelectedIndex == 0 && resume.IsEnabled,
            "Selecting the saved reputation receipt did not enable explicit history resume.");
        await ui.BeginAsyncVoid(() => ((IButtonController)resume).SendClicked());
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(reopened.CanFinish && reopened.Checkpoint?.CommandDigest == model.Checkpoint?.CommandDigest,
            "Explicit receipt history resume did not preserve the original operation.");
        Require(reopened.OperationId == model.OperationId
                && reopened.Checkpoint?.Receipt?.CommittedWorkspaceRevision == saved.SavedRevision
                && historyPicker.Items.Count == 1 && historyPicker.Items[0] == expectedHistoryRow,
            "Picker resume changed the operation or disagreed with its committed character save.");
        RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        Require(!reward.CanContinue, "Child save left the old reward handoff current.");
        await navigation.PopAsync();
        await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(reward.CanContinue && reward.Handoff?.Runner.SavedRevision == saved.SavedRevision,
            "Returning from a saved child left After Run stranded on a stale handoff.");
        RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        IssuedPageLifecycle(page, "OnDisappearing");
        Console.WriteLine("PASS saved reward → local reputation controls/preview/confirmed file save/history → fresh After Run return");
    }

    private static async Task NativeReputationEntryLifecycleFencesAsync(string contentRoot)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true);
        await runtime.LoadRunnerAsync();
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        var model = await runtime.Coordinator.PrepareCareerReputationEntryAsync();
        int checks = 0;
        var changed = new Sr5CareerReputationWizardPage(runtime.Coordinator, model, () => ++checks == 1);
        using var changedLifetime = InstallManagedReputationLifetime(changed);
        await ExpectConsequencesRejectedAsync(() => InvokeTokenPageActionAsync(changed,
            "PrepareForAppearanceRefreshAsync", changedLifetime.Token));
        Require(checks == 2 && !ReputationButton(changed, "preview").IsEnabled,
            "An expired contextual handoff enabled the destination after observation.");
        var replaced = new Sr5CareerReputationWizardPage(runtime.Coordinator,
            await runtime.Coordinator.PrepareCareerReputationEntryAsync());
        using (var missingLifetime = new CancellationTokenSource())
        {
            await ExpectConsequencesRejectedAsync(() => InvokeTokenPageActionAsync(replaced,
                "PrepareForAppearanceRefreshAsync", missingLifetime.Token), canceled: true);
        }
        Require(!ReputationButton(replaced, "preview").IsEnabled, "Missing appearance was treated as attached.");
        using var activeLifetime = InstallManagedReputationLifetime(replaced);
        await InvokeTokenPageActionAsync(replaced, "PrepareForAppearanceRefreshAsync", activeLifetime.Token);
        Require(ReputationButton(replaced, "preview").IsEnabled, "Current appearance did not enable read-only review.");
        typeof(Sr5CareerReputationWizardPage).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(replaced, null);
        Require(!ReputationButton(replaced, "preview").IsEnabled && activeLifetime.IsCancellationRequested,
            "Departure retained action authority.");
        var detachedModel = ReputationField<Sr5CareerReputationPhoneModel>(replaced, "_model");
        var beforeDraft = detachedModel.Draft;
        var detachedView = ReputationField<Sr5CareerReputationView>(replaced, "_view");
        ReputationElement<Entry>(detachedView, "street-cred").Text = "9";
        Require(detachedModel.Draft == beforeDraft, "A late detached editor callback changed retained intent.");
        using var nextLifetime = InstallManagedReputationLifetime(replaced);
        await InvokeTokenPageActionAsync(replaced, "PrepareForAppearanceRefreshAsync", nextLifetime.Token);
        Require(ReputationButton(replaced, "preview").IsEnabled, "Returning page could not reacquire its same runner.");
        RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
        Console.WriteLine("PASS actual reputation destination context checks, unattached/departed/reappearing lifecycle segments");
    }

    private static T ReputationField<T>(Sr5CareerReputationWizardPage page, string name)
        => (T)typeof(Sr5CareerReputationWizardPage).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private static async Task NativeReputationRefreshInterruptionRecoversAsync(string contentRoot, bool cancel)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true);
        await runtime.LoadRunnerAsync();
        var model = await runtime.Coordinator.PrepareCareerReputationEntryAsync();
        Require(model.UpdateDraft(new("1", "", "", "Interrupted native reputation refresh")), "Initial draft unavailable.");
        await model.PreviewAsync(culture: CultureInfo.InvariantCulture);
        Require(model.CanConfirm, "Exact Core reputation preview unavailable.");
        using var cancellation = new CancellationTokenSource();
        int interruptions = 0;
        EventHandler observer = (_, _) =>
        {
            if (cancel && runtime.Presenter.State.IsBusy && interruptions == 0)
            {
                interruptions++;
                cancellation.Cancel();
            }
        };
        runtime.Presenter.StateChanged += observer;
        runtime.Settings.FailSelectedWorkspaceWrite = !cancel;
        try { await model.ConfirmAsync(cancellation.Token); }
        finally
        {
            runtime.Presenter.StateChanged -= observer;
            runtime.Settings.FailSelectedWorkspaceWrite = false;
        }
        Require(cancel ? interruptions == 1 : runtime.Settings.RejectedWrites == 1,
            "The configured fault did not reach actual native reload.");
        Require(model.Status == Sr5CareerReputationPhoneStatus.RefreshRequired && !model.CanFinish
                && model.CanRecover && !model.CanRetry && !model.CanConfirm
                && model.Checkpoint?.Phase == Sr5CareerReputationPhase.Applied,
            "Interrupted refresh lost an already committed reputation outcome: " + model.Status);
        var recoveryView = new Sr5CareerReputationView(model, action => action(), () => Task.CompletedTask);
        Require(ReputationElement<Button>(recoveryView, "recover") is { IsVisible: true, IsEnabled: true }
                && new[] { "reload", "retry", "close-superseded", "done", "preview", "burn" }
                    .All(id => !ReputationElement<Button>(recoveryView, id).IsVisible),
            "Interrupted saved-result refresh lost lookup recovery or exposed an irrelevant action.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var committed = store.Get(runtime.Id).Value!;
        Require(committed.SavedRevision == 2 && committed.ContentRevision == 2
                && committed.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Count == 1,
            "Reputation was not durably saved before interrupted reload.");
        Guid operation = model.OperationId;
        string digest = model.Checkpoint!.CommandDigest;
        await model.RecoverAsync();
        recoveryView.Refresh();
        Require(model.CanFinish && model.Status == Sr5CareerReputationPhoneStatus.Recorded
                && model.OperationId == operation && model.Checkpoint?.CommandDigest == digest
                && runtime.Presenter.State.SavedRevision == 2 && runtime.Presenter.State.Error is null
                && runtime.Shell.State.ActiveWorkspaceId == runtime.Id
                && ReputationElement<Button>(recoveryView, "done") is { IsVisible: true, IsEnabled: true }
                && !ReputationElement<Button>(recoveryView, "recover").IsVisible,
            "Lookup plus actual native reload did not recover exactly the original reputation save: " + model.Status);
        RequireSameRewardDocument(committed, store.Get(runtime.Id).Value!);
        Console.WriteLine($"PASS actual reputation save/refresh {(cancel ? "cancellation" : "preference failure")} and lookup-only recovery");
    }

    private static Button ReputationButton(Sr5CareerReputationWizardPage page, string id)
        => ReputationElement<Button>(ReputationField<Sr5CareerReputationView>(page, "_view"), id);

    private static T ReputationElement<T>(Element root, string id) where T : View
        => LogicalElements(root).OfType<T>().Single(control => control.AutomationId == "sr5-reputation-" + id);

    private static IEnumerable<Element> LogicalElements(Element root)
    {
        yield return root;
        if (root is IElementController element)
            foreach (var child in element.LogicalChildren)
                foreach (var nested in LogicalElements(child)) yield return nested;
    }

    private static async Task NativeReputationOverlappingAppearancesAsync(string contentRoot)
    {
        BlockingNativeReputationRead? gate = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, reputation: true,
            reputationDecorator: service => gate = new(service));
        await runtime.LoadRunnerAsync();
        var model = runtime.Coordinator.CreateCareerReputationModel();
        var page = new Sr5CareerReputationWizardPage(runtime.Coordinator, model);
        using var firstLifetime = InstallManagedReputationLifetime(page);
        Task first = InvokeTokenPageActionAsync(page, "PrepareForAppearanceRefreshAsync", firstLifetime.Token);
        Task? second = null;
        try
        {
            await gate!.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            typeof(Sr5CareerReputationWizardPage).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, null);
            using var secondLifetime = InstallManagedReputationLifetime(page);
            second = InvokeTokenPageActionAsync(page, "PrepareForAppearanceRefreshAsync", secondLifetime.Token);
            Require(!second.IsCompleted && !ReputationButton(page, "preview").IsEnabled,
                "New appearance completed while an older canceled observation still owned the model.");
            gate.Release.Set();
            await ExpectConsequencesRejectedAsync(() => first, canceled: true);
            await second;
            Require(!model.IsBusy && model.CanEdit && ReputationButton(page, "preview").IsEnabled,
                "Rapid leave/return stranded the actual native page on a stale busy render.");
            Require(gate.Reads == 2, "The new appearance reused the prior canceled source observation.");
            var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            Require(saved.ContentRevision == 1 && saved.SavedRevision == 1
                    && (saved.Document.AuxiliaryState.CharacterCareerReputationReceipts?.Count ?? 0) == 0,
                "Appearance recovery wrote the character.");
            await NativeReputationPreviewCancellationAsync(runtime, model, gate);
            await NativeReputationHeldPreviewCancellationAsync(runtime, model, gate);
        }
        finally
        {
            gate?.Release.Set();
            try { await first; } catch (OperationCanceledException) { }
            if (second is not null) try { await second; } catch (OperationCanceledException) { }
            gate?.Release.Dispose();
            gate?.PreviewRelease.Dispose();
        }
        Console.WriteLine("PASS overlapping native reputation appearances drain old read and freshly enable the returning page");
    }

    private static async Task NativeReputationPreviewCancellationAsync(NativeRewardRuntime runtime,
        Sr5CareerReputationPhoneModel model, BlockingNativeReputationRead gate)
    {
        Require(model.UpdateDraft(new("1", "", "", "Canceled preview")), "Canceled preview draft is unavailable.");
        var draft = model.Draft;
        var snapshot = model.Snapshot;
        var status = model.Status;
        Guid operation = model.OperationId;
        var originalState = runtime.Presenter.State;
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        string journal = ReputationJournalBytes(runtime);
        int reads = gate.Reads, previews = gate.Previews, commits = gate.Commits;
        using var cancellation = new CancellationTokenSource();
        Task? preview = null;
        try
        {
            // Setup reads must finish before the next preview read is gated.
            gate.ArmNextRead();
            preview = model.PreviewAsync(culture: CultureInfo.InvariantCulture, token: cancellation.Token);
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            cancellation.Cancel();
            gate.Release.Set();
            await preview;
            Require(gate.Reads == reads + 1 && gate.LastReadOutcome == CharacterCareerReputationOutcome.Available,
                "Canceled preview did not complete its valid owner read.");
            Require(gate.Previews == previews && gate.Commits == commits,
                "Canceled preview dispatched Core preview or commit after its read.");
            Require(!model.IsBusy && model.CanEdit && !model.CanConfirm && !model.HasRetainedIntent
                    && model.Review is null && model.Checkpoint is null && model.Status == status
                    && model.Draft == draft && model.Snapshot == snapshot && model.OperationId == operation
                    && runtime.Presenter.State == originalState,
                "Canceled preview changed the original reputation or selected runner state.");
            RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
            Require(ReputationJournalBytes(runtime) == journal, "Canceled preview changed the reputation journal.");
        }
        finally
        {
            cancellation.Cancel();
            gate.Release.Set();
            if (preview is not null) await preview;
        }
        Console.WriteLine("PASS canceled reputation preview stops after read without preview, commit or state changes");
    }

    private static async Task NativeReputationHeldPreviewCancellationAsync(NativeRewardRuntime runtime,
        Sr5CareerReputationPhoneModel model, BlockingNativeReputationRead gate)
    {
        var page = new Sr5CareerReputationWizardPage(runtime.Coordinator, model);
        using var firstLifetime = InstallManagedReputationLifetime(page);
        await InvokeTokenPageActionAsync(page, "PrepareForAppearanceRefreshAsync", firstLifetime.Token);
        Require(model.UpdateDraft(new("1", "", "", "Held canceled preview")), "Held preview draft is unavailable.");
        var draft = model.Draft;
        var snapshot = model.Snapshot;
        Guid operation = model.OperationId;
        var presenter = runtime.Presenter.State;
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        string journal = ReputationJournalBytes(runtime);
        int reads = gate.Reads, previews = gate.Previews, commits = gate.Commits, lookups = gate.Lookups;
        Task? preview = null, returning = null;
        try
        {
            // Hold a valid Core result, not the preceding read. Cancellation cannot stop Core itself.
            gate.ArmNextPreview();
            preview = model.PreviewAsync(culture: CultureInfo.InvariantCulture, token: firstLifetime.Token);
            await gate.PreviewEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Require(gate.LastPreviewOutcome == CharacterCareerReputationOutcome.Available,
                "SETUP: held Core preview did not produce an available result.");
            typeof(Sr5CareerReputationWizardPage).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, null);
            Require(firstLifetime.IsCancellationRequested, "Departure did not cancel the held preview.");
            var nextLifetime = InstallManagedReputationLifetime(page);
            returning = InvokeTokenPageActionAsync(page, "PrepareForAppearanceRefreshAsync", nextLifetime.Token);
            Require(!returning.IsCompleted && !ReputationButton(page, "preview").IsEnabled,
                "Reentry accepted a busy preview as successful appearance preparation.");

            // Keep the new observation held while the old presenter callback returns.
            gate.ArmNextRead();
            gate.PreviewRelease.Set();
            await preview.WaitAsync(TimeSpan.FromSeconds(15));
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            ReputationField<Sr5CareerReputationView>(page, "_view").Refresh();
            Require(!returning.IsCompleted && model.Review is null && !model.CanConfirm
                    && model.Snapshot == snapshot && model.Draft == draft && model.OperationId == operation
                    && !ReputationButton(page, "confirm").IsEnabled
                    && runtime.Presenter.State == presenter,
                "A canceled preview's late return exposed review or replaced the current presenter.");
            gate.Release.Set();
            await returning.WaitAsync(TimeSpan.FromSeconds(15));
            await model.ConfirmAsync();
            Require(!model.IsBusy && model.CanEdit && model.Review is null && !model.CanConfirm
                    && !model.HasRetainedIntent && model.Checkpoint is null
                    && model.Status == Sr5CareerReputationPhoneStatus.Editing
                    && model.Draft == draft && model.OperationId == operation
                    && ReputationButton(page, "preview").IsEnabled,
                "Returning appearance retained a canceled review or stranded editing.");
            Require(gate.Reads == reads + 2 && gate.Previews == previews + 1
                    && gate.Commits == commits && gate.Lookups == lookups,
                "Canceled preview/reentry skipped fresh observation or dispatched a mutation/recovery.");
            RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
            Require(ReputationJournalBytes(runtime) == journal && runtime.Presenter.State == presenter,
                "Canceled preview/reentry changed durable or presenter state.");

            await model.PreviewAsync(culture: CultureInfo.InvariantCulture, token: nextLifetime.Token);
            Require(model.CanConfirm && model.OperationId == operation && model.Draft == draft,
                "The returning appearance could not create a fresh explicit review.");
            model.CancelReview();
            Require(gate.Commits == commits && gate.Lookups == lookups
                    && ReputationJournalBytes(runtime) == journal,
                "Fresh review after reentry dispatched or journaled a mutation.");
        }
        finally
        {
            gate.PreviewRelease.Set();
            gate.Release.Set();
            if (preview is not null) await preview;
            if (returning is not null) try { await returning; } catch (OperationCanceledException) { }
            typeof(Sr5CareerReputationWizardPage).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, null);
        }
        Console.WriteLine("PASS held Core reputation preview cannot revive canceled review; reentry observes afresh without dispatch");
    }

    private sealed class BlockingNativeReputationRead(ICharacterCareerReputationService inner) : ICharacterCareerReputationService
    {
        public TaskCompletionSource Entered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim Release = new(false);
        public int Reads, Previews, Commits, Lookups;
        public TaskCompletionSource PreviewEntered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim PreviewRelease = new(false);
        public CharacterCareerReputationOutcome? LastPreviewOutcome { get; private set; }
        private int _previewToBlock = -1;
        public CharacterCareerReputationOutcome? LastReadOutcome { get; private set; }
        private int _readToBlock = 1;

        public void ArmNextRead()
        {
            Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Release.Reset();
            _readToBlock = Reads + 1;
        }

        public void ArmNextPreview()
        {
            PreviewEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            PreviewRelease.Reset();
            _previewToBlock = Previews + 1;
        }

        public CharacterCareerReputationReadResult Read(CharacterWorkspaceId id)
        {
            if (Interlocked.Increment(ref Reads) == _readToBlock)
            {
                Entered.SetResult();
                if (!Release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Controlled read gate was not released.");
            }
            var result = inner.Read(id);
            LastReadOutcome = result.Outcome;
            return result;
        }
        public CharacterCareerReputationPreviewResult Preview(CharacterCareerReputationRequest request)
        {
            int preview = Interlocked.Increment(ref Previews);
            var result = inner.Preview(request);
            LastPreviewOutcome = result.Outcome;
            if (preview == _previewToBlock)
            {
                PreviewEntered.SetResult();
                if (!PreviewRelease.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Controlled preview gate was not released.");
            }
            return result;
        }
        public CharacterCareerReputationResult Commit(CharacterCareerReputationCommand command, CancellationToken token = default)
        {
            Interlocked.Increment(ref Commits);
            return inner.Commit(command, token);
        }
        public CharacterCareerReputationResult Lookup(CharacterWorkspaceId id, Guid operation, string digest)
        {
            Interlocked.Increment(ref Lookups);
            return inner.Lookup(id, operation, digest);
        }
    }

    // Exercise actual page preparation/departure with a controlled managed
    // appearance lifetime. This is not handler attachment or OS lifecycle proof.
    private static CancellationTokenSource InstallManagedReputationLifetime(Sr5CareerReputationWizardPage page)
    {
        var lifetime = new CancellationTokenSource();
        typeof(Sr5CareerReputationWizardPage).GetField("_lifetime", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(page, lifetime);
        return lifetime;
    }
}
