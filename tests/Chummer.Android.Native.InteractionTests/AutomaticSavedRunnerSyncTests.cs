using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Chummer.Android.Platform;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Api;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Desktop.Runtime;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunAutomaticSavedRunnerSyncAsync(string contentRoot)
    {
        if (Environment.GetEnvironmentVariable("CHUMMER_SAVED_REOPEN_PACKET") is { } packet)
        {
            await RunSavedRunnerReopenProcessAsync(contentRoot, packet,
                Environment.GetEnvironmentVariable("CHUMMER_SAVED_REOPEN_PHASE")!);
            return;
        }
        string[] scenarios = ["complete", "two-ordinary-saves", "new-edit", "new-save", "new-edit-transfer", "new-save-transfer", "workspace", "owner", "owner-aba",
            "repeat-save-transfer", "workspace-transfer", "owner-aba-transfer",
            "cancel", "cancel-transfer", "offline", "unknown", "recovered", "recovered-newer", "recovered-home-return",
            "receipt-refused-notice", "receipt-success-notice", "receipt-refused-workspace", "receipt-refused-revision",
            "receipt-refused-cancel"];
        if (Environment.GetEnvironmentVariable("CHUMMER_AUTOMATIC_SAVED_SYNC_CASE") is { } only)
        {
            Require(scenarios.Contains(only), "Unknown automatic saved-runner sync case: " + only);
            await RunAutomaticSavedRunnerSyncCaseAsync(contentRoot, only);
            return;
        }
        if (Environment.GetEnvironmentVariable("CHUMMER_SAVED_REOPEN_ONLY") != "1")
        {
            foreach (string scenario in scenarios)
                await RunAutomaticSavedRunnerSyncCaseAsync(contentRoot, scenario);
            await RunSavedRunnerSyncAdmissionCasesAsync();
        }
        await RunSavedRunnerReopenProcessesAsync(contentRoot);
    }

    private static async Task RunAutomaticSavedRunnerSyncCaseAsync(string contentRoot, string scenario)
    {
        var environment = DispatchProxy.Create<IOwnerBoundWorkspaceRuleEnvironmentClient, DeferredSavedRunnerEnvironment>();
        var prepare = (DeferredSavedRunnerEnvironment)environment;
        using var fixture = await RoamingFixture.CreateAsync(environment: environment, nativeImport: true);
        typeof(AndroidAccountLinkService).GetMethod("ConfigureRuleEnvironmentTransfers", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(fixture.Account.Account, [fixture.Directory, null, null]);
        int publicationAttempts = 0;
        string? publishedOperation = null;
        string? publishedOriginal = null;
        string? newerLocalContent = null;
        bool receiptFeedback = scenario.StartsWith("receipt-", StringComparison.Ordinal);
        bool refused = receiptFeedback && scenario != "receipt-success-notice";
        bool interrupted = receiptFeedback || scenario is "unknown" or "recovered" or "recovered-newer" or "recovered-home-return";
        bool recoveryOffline = interrupted;
        fixture.Account.UpsertResponse = request =>
        {
            using var wire = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            var envelope = wire.RootElement;
            string original = envelope.GetProperty("original").GetRawText();
            bool recover = request.RequestUri!.AbsolutePath.EndsWith("/recover", StringComparison.Ordinal);
            if (recover && recoveryOffline) throw new HttpRequestException("Synthetic offline original lookup");
            if (!recover)
            {
                publicationAttempts++;
                publishedOperation = envelope.GetProperty("operationId").GetString();
                publishedOriginal = original;
                var row = JsonNode.Parse(original)!.AsObject();
                Require(row["expectedRemoteRevision"]!.GetValue<long>() == fixture.RemoteRevision
                    && row["expectedServerToken"]?.GetValue<string>() == fixture.RemoteToken && publicationAttempts == 1,
                    "Automatic sync did not preserve the original CAS or dispatched twice.");
                fixture.Upserts++;
                if (refused) throw new HttpRequestException("Synthetic lost definitive refusal response");
                row["summary"] = new JsonObject();
                row["remoteRevision"] = fixture.RemoteRevision + 1;
                row["serverToken"] = new string('b', 64);
                fixture.Remote = row;
                if (interrupted) throw new HttpRequestException("Synthetic lost response after accepted commit");
            }
            else if (scenario == "recovered-home-return" || receiptFeedback)
                Require(envelope.GetProperty("operationId").GetString() == publishedOperation && original == publishedOriginal,
                    "Receipt lookup used a different operation or changed the original publication.");
            if (recover && refused)
            {
                // Recovery returns HTTP 200 for a definitive receipt; the body
                // carries the original publication's 409 refusal.
                return ContinuationJsonResponse(new JsonObject
                {
                    ["operationId"] = publishedOperation, ["workspaceId"] = fixture.Id.Value,
                    ["originalRequestDigest"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(original))),
                    ["requestDigest"] = new string('d', 64), ["status"] = "conflicted", ["rejectionStatusCode"] = 409
                });
            }
            return ContinuationJsonResponse(new JsonObject
            {
                ["operationId"] = envelope.GetProperty("operationId").GetString(),
                ["workspaceId"] = fixture.Id.Value,
                ["originalRequestDigest"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(original))),
                ["requestDigest"] = new string('d', 64), ["status"] = "committed",
                ["originalRemoteRevision"] = fixture.RemoteRevision, ["originalServerToken"] = fixture.RemoteToken
            });
        };
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: fixture.Account.Owner,
            persistenceRoaming: fixture.Sync, accountService: fixture.Account.Account, retainedStateDirectory: fixture.Directory);
        // Import supplies the canonical Core source binding required by the real
        // native overview. Suppress only this fixture setup's outbound callback:
        // its as-yet unknown ID deliberately cannot match the observation.
        string importXml = receiptFeedback
            ? ContactsCreationXml.Replace("<created>False</created>", "<created>True</created>", StringComparison.Ordinal)
            : ContactsCreationXml;
        using (fixture.Sync.ObserveSave(fixture.Stamp, fixture.Id, 1, () => false))
            fixture.Id = (await runtime.Client.ImportAsync(new WorkspaceImportDocument(importXml, "sr5"), default)).Id;
        Require(fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, fixture.Id, 1).Success,
            "Native fixture could not save its initial imported revision.");
        var initial = fixture.Store.Get(fixture.Stamp.Owner, fixture.Id).Value!;
        var edited = initial.Document with { State = initial.Document.State with
            { Payload = initial.Document.Content.Replace("Contacts owner fixture", "Automatic saved runner fixture", StringComparison.Ordinal) } };
        Require(fixture.Store.ReplaceWorkspaceDocument(fixture.Stamp.Owner, fixture.Id, 1, edited).Success,
            "Automatic fixture could not establish dirty revision 2 / saved revision 1.");
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(fixture.Id, default);
        Require(runtime.Coordinator.State.ContentRevision == 2 && runtime.Coordinator.State.SavedRevision == 1,
            $"The production native presenter did not select the original dirty revision: {runtime.Coordinator.State.ContentRevision}/{runtime.Coordinator.State.SavedRevision}; presenter={runtime.Presenter.State.ContentRevision}/{runtime.Presenter.State.SavedRevision}; {runtime.Presenter.State.Error}; shell={runtime.Shell.State.Error}");
        if (receiptFeedback) Require(runtime.Coordinator.State.Profile?.Created == true
            && string.Equals(runtime.Coordinator.State.Rules?.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase),
            "Receipt feedback must exercise an ordinary imported SR5 Career runner.");
        using var cancellation = new CancellationTokenSource();
        var transferEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transferRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Account.BeforeHttpResponse = async () =>
        {
            if (fixture.Account.LastContinuationPath?.EndsWith("/publish", StringComparison.Ordinal) == true)
            {
                transferEntered.TrySetResult();
                await transferRelease.Task;
            }
        };
        var timer = Stopwatch.StartNew();
        try
        {
            await runtime.Coordinator.SaveAsync(cancellation.Token).WaitAsync(TimeSpan.FromSeconds(5));
            double saveSeconds = timer.Elapsed.TotalSeconds;
            await prepare.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var saved = new FileWorkspaceStore(fixture.Directory).Get(fixture.Stamp.Owner, fixture.Id).Value!;
            Require(saved.ContentRevision == 2 && saved.SavedRevision == 2
                && !runtime.Coordinator.AutomaticSavedRunnerSync.IsCompleted && fixture.Upserts == 0
                && prepare.Calls == 1 && runtime.Coordinator.HasDurableSaveNotice && !runtime.Coordinator.CanSyncSavedRunner,
                "Save waited for preparation, duplicated work or failed to retain the exact durable checkpoint.");
            Console.WriteLine($"OBSERVATION {scenario}: local Save returned in {saveSeconds:F3}s; preparation held; revision 2 durable");
            // Hold safe preparation beyond the former short observation, while the
            // actual local persistence queue remains available for read-only work.
            if (scenario == "complete")
            {
                await Task.Delay(TimeSpan.FromSeconds(11));
                var inventory = await ((IOwnerBoundWorkspacePersistenceClient)runtime.Client)
                    .InspectLocalWorkspacesAsync(fixture.Stamp, default).WaitAsync(TimeSpan.FromSeconds(2));
                Require(inventory.Success && !runtime.Coordinator.AutomaticSavedRunnerSync.IsCompleted,
                    "Background preparation blocked the production local persistence queue.");
            }
            if (scenario == "two-ordinary-saves")
            {
                var current = fixture.Store.Get(fixture.Stamp.Owner, fixture.Id).Value!;
                var newer = current.Document with { State = current.Document.State with
                    { Payload = current.Document.Content.Replace("Automatic saved runner fixture", "Second normal toolbar save", StringComparison.Ordinal) } };
                Require(newer.Content != current.Document.Content && fixture.Store.ReplaceWorkspaceDocument(fixture.Stamp.Owner,
                    fixture.Id, current.ContentRevision, newer).Success, "A new valid character edit is required for the second save.");
                await runtime.Presenter.LoadAsync(fixture.Id, default);
                Require(runtime.Coordinator.State.ContentRevision == 3 && runtime.Coordinator.State.SavedRevision == 2,
                    "The second ordinary save must begin with a distinct dirty revision.");
                await runtime.Coordinator.SaveAsync(default).WaitAsync(TimeSpan.FromSeconds(5));
                var second = new FileWorkspaceStore(fixture.Directory).Get(fixture.Stamp.Owner, fixture.Id).Value!;
                Require(second.ContentRevision == 3 && second.SavedRevision == 3 && fixture.Upserts == 0,
                    "The second Save must be locally durable before either remote write.");
                Console.WriteLine("OBSERVATION second toolbar Save reached persisted revision 3 while previous transfer was paused");
            }
            if (scenario is "new-edit" or "new-save")
            {
                fixture.ChangeLocal("Newer edits must never be offered by the original Save");
                if (scenario == "new-save") Require(fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, fixture.Id, 3).Success,
                    "Could not save the newer revision for the stale snapshot check.");
            }
            if (scenario == "workspace")
            {
                var other = new CharacterWorkspaceId("automatic-other-runner");
                Require(fixture.Store.CreateWorkspaceDocument(fixture.Stamp.Owner, other, initial.Document).Success
                    && fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, other, 1).Success, "Other runner setup failed.");
                await runtime.Presenter.LoadAsync(other, default);
            }
            if (scenario is "owner" or "owner-aba")
            {
                await fixture.Account.LinkAsync("automatic-owner-B", "automatic-grant-B");
                if (scenario == "owner-aba") await fixture.Account.LinkAsync("subject", "automatic-grant-A2");
            }
            if (scenario == "cancel") cancellation.Cancel();
            if (scenario == "offline") fixture.Account.ListResponse = () => throw new HttpRequestException("Synthetic offline");
            prepare.Release.TrySetResult();
            if (interrupted || scenario is "complete" or "cancel-transfer" or "new-edit-transfer" or "new-save-transfer"
                or "repeat-save-transfer" or "workspace-transfer" or "owner-aba-transfer")
            {
                await transferEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Require(fixture.Upserts == 0 && !runtime.Coordinator.CanSyncSavedRunner,
                    "The paused original transfer was already accepted or admitted an overlapping UI action.");
                await runtime.Coordinator.SyncSavedRunnerAsync();
                Require(fixture.Upserts == 0, "The explicit recovery action overlapped the automatic transfer.");
                if (scenario == "repeat-save-transfer")
                {
                    string? localMessage = runtime.Coordinator.ToolbarSaveMessage;
                    Require(!runtime.Coordinator.CanSaveToolbarRunner && runtime.Coordinator.HasDurableSaveNotice
                        && runtime.Coordinator.ToolbarSaveText == PhoneStrings.Get("ToolbarSavedLocally", "Saved locally")
                        && localMessage?.Contains("Online save confirmed", StringComparison.Ordinal) != true,
                        "The unchanged durable revision admitted a repeated Save or claimed online confirmation while pending.");
                    await runtime.Coordinator.SaveAsync(default);
                    Require(prepare.Calls == 1 && fixture.Upserts == 0
                        && runtime.Coordinator.ToolbarSaveMessage == localMessage
                        && !runtime.Coordinator.AutomaticSavedRunnerSync.IsCompleted,
                        "A repeated tap restarted Save, replaced its local feedback or settled the pending original.");
                }
                if (scenario == "workspace-transfer")
                {
                    var other = new CharacterWorkspaceId("automatic-other-runner");
                    Require(fixture.Store.CreateWorkspaceDocument(fixture.Stamp.Owner, other, initial.Document).Success
                        && fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, other, 1).Success, "Other runner setup failed.");
                    await runtime.Presenter.LoadAsync(other, default);
                    Require(runtime.Coordinator.CanSaveToolbarRunner && runtime.Coordinator.ToolbarSaveMessage is null,
                        "The pending original Save disabled or supplied feedback to another runner.");
                }
                if (scenario == "owner-aba-transfer")
                {
                    await fixture.Account.LinkAsync("automatic-owner-B", "automatic-grant-B");
                    await fixture.Account.LinkAsync("subject", "automatic-grant-A2");
                    await runtime.Presenter.LoadAsync(fixture.Id, default);
                    Require(!runtime.Coordinator.CanSaveToolbarRunner && runtime.Coordinator.ToolbarSaveMessage is null,
                        "Returning to the account inherited old feedback or admitted the same pending original Save.");
                    await runtime.Coordinator.SaveAsync(default);
                    Require(prepare.Calls == 1 && fixture.Upserts == 0,
                        "An owner transition restarted the unchanged original while its publication was pending.");
                }
                if (scenario is "new-edit-transfer" or "new-save-transfer")
                {
                    fixture.ChangeLocal("Newer local edits while the original upload is waiting");
                    if (scenario == "new-save-transfer") Require(fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, fixture.Id, 3).Success,
                        "Could not save the newer revision while the original upload was waiting.");
                    newerLocalContent = fixture.Store.Get(fixture.Stamp.Owner, fixture.Id).Value!.Document.Content;
                    // The view deliberately still shows revision 2: the service
                    // must check Core storage, not rely on a presenter reload.
                    Require(runtime.Coordinator.State.ContentRevision == 2 && runtime.Coordinator.State.SavedRevision == 2,
                        "The delayed publication regression needs an unchanged displayed revision.");
                }
                if (scenario == "cancel-transfer") cancellation.Cancel();
            }
        }
        finally { prepare.Release.TrySetResult(); transferRelease.TrySetResult(); }
        await runtime.Coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
        int expectedPublications = interrupted || scenario is "complete" or "two-ordinary-saves" or "cancel-transfer" or "new-edit-transfer" or "new-save-transfer"
            or "repeat-save-transfer" or "workspace-transfer" or "owner-aba-transfer" ? 1 : 0;
        Require(fixture.Upserts == expectedPublications && publicationAttempts == expectedPublications && prepare.Calls == (scenario == "two-ordinary-saves" ? 2 : 1),
            "Automatic Save dispatched the wrong revision, owner, canceled operation or duplicate commit: " + scenario);
        if (scenario is "complete" or "two-ordinary-saves" or "repeat-save-transfer")
        {
            fixture.AssertRemoteEqualsActualExport();
            Require(runtime.Coordinator.ToolbarSaveMessage?.Contains("Online save confirmed", StringComparison.Ordinal) == true
                && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == false
                && runtime.Coordinator.CanSyncSavedRunner && !runtime.Coordinator.ShouldOfferSavedRunnerSync,
                "The actual successful automatic outcome was not displayed.");
        }
        if (scenario is "repeat-save-transfer" or "workspace-transfer" or "owner-aba-transfer")
            Require(runtime.Coordinator.CanSaveToolbarRunner,
                "A completed original publication left the toolbar Save action disabled.");
        if (scenario is "workspace-transfer" or "owner-aba-transfer")
            Require(runtime.Coordinator.ToolbarSaveMessage is null && !runtime.Coordinator.HasDurableSaveNotice
                && runtime.Coordinator.Notice?.Contains("Online save confirmed", StringComparison.Ordinal) != true,
                "A late original publication supplied stale local or online feedback to the replacement view.");
        if (scenario is "new-edit-transfer" or "new-save-transfer")
        {
            var journal = new AndroidRuleEnvironmentTransferJournal(fixture.Directory);
            var pending = journal.ReadRoamingWrite(fixture.Stamp, fixture.Id);
            Require(pending is not null && pending.OperationId.ToString() == publishedOperation
                && journal.ReadConfirmedRoamingPublication(fixture.Stamp, fixture.Id, pending) is not null
                && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true,
                "A late success lost the original operation or its confirmed receipt after local edits.");
            Require(runtime.Coordinator.ShouldOfferSavedRunnerSync
                && runtime.Coordinator.ToolbarSaveMessage == PhoneStrings.SavedRunnerOnlineUnconfirmed(true)
                && runtime.Coordinator.Notice?.Contains("Online save confirmed", StringComparison.Ordinal) != true,
                "A late success described a divergent newer local runner as synced.");
        }
        if (scenario is "offline" or "unknown" or "cancel-transfer")
        {
            bool pending = scenario is "unknown" or "cancel-transfer";
            Require(fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == pending
                && runtime.Coordinator.ShouldOfferSavedRunnerSync
                && runtime.Coordinator.ToolbarSaveMessage?.Contains("confirmed", StringComparison.OrdinalIgnoreCase) == true,
                "Offline/uncertain automatic completion lost its actual pending state or fabricated success.");
            if (scenario == "unknown")
            {
                int attempts = fixture.Upserts;
                runtime.Coordinator.CheckUploadInBackground();
                await runtime.Coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
                Require(fixture.Upserts == attempts && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true,
                    "Read-only recovery replayed or erased an indeterminate original publication.");
                recoveryOffline = false;
                await runtime.Coordinator.CheckPendingSyncAsync();
                Require(fixture.Upserts == attempts && publicationAttempts == 1
                    && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == false,
                    "Confirmed read-only recovery did not settle the same original without replay.");
                Require(runtime.Coordinator.ToolbarSaveMessage is null
                    && runtime.Coordinator.CanSyncSavedRunner && !runtime.Coordinator.ShouldOfferSavedRunnerSync
                    && runtime.Coordinator.Notice?.Contains("last upload", StringComparison.OrdinalIgnoreCase) != true,
                    "A verified upload still asks the player to check or announces the background result.");
            }
        }
        if (scenario is "recovered" or "recovered-newer")
        {
            recoveryOffline = false;
            await CheckRecoveredSavedRunnerHomeAsync(runtime, fixture, environment, newer: scenario == "recovered-newer");
        }
        if (scenario == "recovered-home-return")
        {
            recoveryOffline = false;
            await CheckRecoveredSavedRunnerHomeReturnAsync(runtime, fixture, environment);
            // The save and both read-only lookups each export the current
            // local snapshot. Only the original save may publish it.
            Require(publicationAttempts == 1 && fixture.Upserts == 1 && prepare.Calls == 3,
                $"Expected one publication and three snapshot reads. Got {publicationAttempts} publications and {prepare.Calls} reads.");
        }
        if (receiptFeedback)
        {
            recoveryOffline = false;
            await CheckDelayedSavedRunnerReceiptFeedbackAsync(runtime, fixture, scenario);
            Require(publicationAttempts == 1 && fixture.Upserts == 1,
                "A delayed receipt result replayed the original publication.");
        }
        var cold = new FileWorkspaceStore(fixture.Directory).Get(fixture.Stamp.Owner, fixture.Id).Value!;
        Require(cold.ContentRevision == (scenario is "new-edit" or "new-save" or "new-edit-transfer" or "new-save-transfer" or "two-ordinary-saves" or "recovered" or "recovered-newer" or "receipt-refused-revision" ? 3 : 2)
            && cold.SavedRevision == (scenario is "new-save" or "new-save-transfer" or "two-ordinary-saves" or "recovered" or "recovered-newer" or "receipt-refused-revision" ? 3 : 2),
            "Background continuation wrote another local revision or checkpoint.");
        if (newerLocalContent is not null) Require(cold.Document.Content == newerLocalContent,
            "The late upload response overwrote the newer local runner bytes.");
        Console.WriteLine("PASS production toolbar automatic saved-runner sync: " + scenario);
    }

    private static async Task CheckDelayedSavedRunnerReceiptFeedbackAsync(NativeRewardRuntime runtime,
        RoamingFixture fixture, string scenario)
    {
        Require(fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true,
            "The delayed reply must start with an uncertain original publication.");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int lookups = 0;
        fixture.Account.BeforeHttpResponse = async () =>
        {
            if (fixture.Account.LastContinuationPath?.EndsWith("/recover", StringComparison.Ordinal) != true) return;
            Interlocked.Increment(ref lookups);
            entered.TrySetResult();
            await release.Task; // Return the reply even after cancellation or a selection change.
        };
        using var cancellation = new CancellationTokenSource();
        Task lookup;
        if (scenario == "receipt-refused-cancel") lookup = runtime.Coordinator.CheckPendingSyncAsync(cancellation.Token);
        else
        {
            runtime.Coordinator.CheckUploadInBackground();
            lookup = runtime.Coordinator.AutomaticSavedRunnerSync;
        }
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (scenario == "receipt-refused-workspace")
            {
                CharacterWorkspaceId other;
                using (fixture.Sync.ObserveSave(fixture.Stamp, fixture.Id, 1, () => false))
                    other = (await runtime.Client.ImportAsync(new WorkspaceImportDocument(
                        ContactsCreationXml.Replace("<created>False</created>", "<created>True</created>", StringComparison.Ordinal), "sr5"), default)).Id;
                Require(other != fixture.Id && fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, other, 1).Success,
                    "Delayed refusal needs a different saved runner.");
                await runtime.Presenter.LoadAsync(other, default);
                Require(runtime.Coordinator.State.WorkspaceId == other, "The delayed refusal test did not leave the original runner.");
            }
            if (scenario == "receipt-refused-revision")
            {
                var saved = fixture.Store.Get(fixture.Stamp.Owner, fixture.Id).Value!;
                var edited = saved.Document with { State = saved.Document.State with
                    { Payload = saved.Document.Content.Replace("Automatic saved runner fixture", "Newer Career runner", StringComparison.Ordinal) } };
                Require(edited.Content != saved.Document.Content
                    && fixture.Store.ReplaceWorkspaceDocument(fixture.Stamp.Owner, fixture.Id, 2, edited).Success
                    && fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, fixture.Id, 3).Success,
                    "Delayed refusal needs a newer local saved revision.");
                await runtime.Presenter.LoadAsync(fixture.Id, default);
                Require(runtime.Coordinator.State.ContentRevision == 3 && runtime.Coordinator.State.SavedRevision == 3,
                    "The delayed refusal test did not select the newer revision.");
            }
            if (scenario == "receipt-refused-cancel") cancellation.Cancel();
            // This real foreground action changes only its own notice, not the
            // selected runner, upload, activation or local saved revision.
            await runtime.Coordinator.SortRosterAsync(CharacterRosterSortTarget.Recent, runtime.Coordinator.RosterFavorites.Revision);
            string? newerNotice = runtime.Coordinator.Notice;
            string? toolbar = runtime.Coordinator.ToolbarSaveMessage;
            Require(newerNotice == "Recent runners sorted by document locator.", "The newer foreground action did not own the notice.");
            release.TrySetResult();
            await lookup.WaitAsync(TimeSpan.FromSeconds(10));
            bool current = scenario is "receipt-refused-notice" or "receipt-success-notice";
            Require(lookups == 1 && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == !current,
                "The lookup lost stale/canceled custody or failed to settle the current original.");
            if (scenario == "receipt-refused-notice")
            {
                Require(runtime.Coordinator.Notice?.Contains("earlier upload was not saved online", StringComparison.Ordinal) == true
                    && runtime.Coordinator.ShouldOfferSavedRunnerSync,
                    "A newer local notice hid a definitive upload refusal after its journal entry was retired.");
                string? refusal = runtime.Coordinator.Notice;
                await runtime.Coordinator.CheckPendingSyncAsync();
                Require(lookups == 1 && runtime.Coordinator.Notice == refusal && runtime.Coordinator.ShouldOfferSavedRunnerSync,
                    "An empty-journal check hid the refusal or inferred online confirmation.");
            }
            else
            {
                Require(runtime.Coordinator.Notice == newerNotice,
                    "A silent success or stale/canceled failure replaced the newer foreground notice.");
                if (current) Require(!runtime.Coordinator.ShouldOfferSavedRunnerSync && runtime.Coordinator.ToolbarSaveMessage is null,
                    "Exact background confirmation did not retire the recovery action silently.");
                else Require(runtime.Coordinator.ToolbarSaveMessage == toolbar && runtime.Coordinator.ShouldOfferSavedRunnerSync,
                    "A stale/canceled refusal changed the current runner's toolbar or confirmed its upload.");
            }
        }
        finally
        {
            release.TrySetResult();
            await lookup.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static async Task CheckRecoveredSavedRunnerHomeReturnAsync(NativeRewardRuntime runtime, RoamingFixture fixture,
        IOwnerBoundWorkspaceRuleEnvironmentClient environment)
    {
        typeof(RunnerSessionCoordinator).GetField("_ruleEnvironments", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(runtime.Coordinator, environment);
        typeof(RunnerSessionCoordinator).GetField("_ruleEnvironmentJournal", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(runtime.Coordinator, new AndroidRuleEnvironmentTransferJournal(fixture.Directory));
        CharacterWorkspaceId other;
        using (fixture.Sync.ObserveSave(fixture.Stamp, fixture.Id, 1, () => false))
            other = (await runtime.Client.ImportAsync(new WorkspaceImportDocument(ContactsCreationXml, "sr5"), default)).Id;
        Require(other != fixture.Id && fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, other, 1).Success,
            "Home return needs a second saved runner with its actual imported source binding.");
        // The shell was initialized before the second import. Refresh its
        // owner-bound roster before rendering either saved-runner button.
        await runtime.Shell.SyncWorkspaceContextAsync(fixture.Stamp, fixture.Id, default);
        await runtime.Presenter.LoadAsync(fixture.Id, default);
        await runtime.Coordinator.RefreshLocalRunnersAsync();
        Require(runtime.Coordinator.State.OpenWorkspaces.Any(row => row.Id == other)
            && runtime.Coordinator.State.OpenWorkspaces.Any(row => row.Id == fixture.Id),
            "Home return must start with both saved runners visible.");
        var saved = fixture.Store.Get(fixture.Stamp.Owner, fixture.Id).Value!;
        var otherSaved = fixture.Store.Get(fixture.Stamp.Owner, other).Value!;
        Require(fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true,
            "Home return must start with the durable unknown original publication.");

        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var latestEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var latestRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int lookups = 0;
        fixture.Account.BeforeHttpResponse = async () =>
        {
            if (fixture.Account.LastContinuationPath?.EndsWith("/recover", StringComparison.Ordinal) != true) return;
            int lookup = Interlocked.Increment(ref lookups);
            if (lookup == 1)
            {
                firstEntered.TrySetResult();
                await firstRelease.Task;
                // Still unknown: require a fresh lookup, not a transport receipt
                // cached by the departed activation's late response.
                throw new HttpRequestException("Synthetic lost original lookup response");
            }
            else if (lookup == 2) { latestEntered.TrySetResult(); await latestRelease.Task; }
            else throw new InvalidOperationException("Home return fanned out redundant upload lookups.");
        };
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            var home = new SavedRunnerSyncHomePage(runtime.Coordinator);
            var shell = new Shell();
            shell.Items.Add(new ShellContent { Route = "saved-sync-home", Content = home });
            shell.Items.Add(new ShellContent { Route = "tablet-build", Content = new ContentPage() });
            window.Page = shell;
            try
            {
                await AppearHomeAsync();
                runtime.Coordinator.CheckUploadInBackground();
                Task originalLookup = runtime.Coordinator.AutomaticSavedRunnerSync;
                await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                long originalActivation = runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
                await OpenFromHomeAsync(other);
                runtime.Coordinator.CheckUploadInBackground(); // B waits behind A's held lookup.
                await OpenFromHomeAsync(fixture.Id);
                Require(runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration != originalActivation,
                    "Home A -> B -> A must create a new activation, not just reload the presenter.");
                var section = await home.RenderSyncSectionAsync();
                var retained = section.Children.OfType<Button>().Single(button => button.AutomationId == "home-sync-saved-runner");
                string? notice = runtime.Coordinator.Notice;
                string? toolbar = runtime.Coordinator.ToolbarSaveMessage;
                Task latestLookup = runtime.Coordinator.AutomaticSavedRunnerSync;
                for (int request = 0; request < 4; request++) runtime.Coordinator.CheckUploadInBackground();
                Require(ReferenceEquals(runtime.Coordinator.CheckPendingSyncAsync(), latestLookup),
                    "Home return must schedule recovery itself; redundant checks must only join it.");
                Require(lookups == 1 && fixture.Upserts == 1 && !originalLookup.IsCompleted,
                    "Returning Home overlapped the held original lookup or sent another publication.");
                firstRelease.TrySetResult();
                await originalLookup.WaitAsync(TimeSpan.FromSeconds(10));
                await Task.WhenAny(latestEntered.Task, latestLookup).WaitAsync(TimeSpan.FromSeconds(5));
                Require(latestEntered.Task.IsCompleted && lookups == 2,
                    "Returning to A joined only the stale lookup; its new activation never checked the original upload.");
                Require(fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true
                    && runtime.Coordinator.ShouldOfferSavedRunnerSync && runtime.Coordinator.Notice == notice
                    && runtime.Coordinator.ToolbarSaveMessage == toolbar,
                    "The departed activation settled custody, confirmed the new activation or changed its feedback.");
                for (int request = 0; request < 4; request++) runtime.Coordinator.CheckUploadInBackground();
                Require(ReferenceEquals(runtime.Coordinator.CheckPendingSyncAsync(), latestLookup),
                    "Redundant checks did not join the current activation's lookup.");
                latestRelease.TrySetResult();
                await latestLookup.WaitAsync(TimeSpan.FromSeconds(10));
                Require(fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == false
                    && !runtime.Coordinator.ShouldOfferSavedRunnerSync && runtime.Coordinator.ToolbarSaveMessage is null
                    && lookups == 2 && fixture.Upserts == 1,
                    "The current activation failed to settle the same original exactly once without republishing.");
                int requests = fixture.Account.ContinuationRequests;
                await ui.BeginAsyncVoid(() => ((IButtonController)retained).SendClicked());
                runtime.Coordinator.CheckUploadInBackground();
                await runtime.Coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
                section = await home.RenderSyncSectionAsync();
                Require(!section.IsVisible && fixture.Account.ContinuationRequests == requests && lookups == 2,
                    "A retained callback or repeated Home render restarted a confirmed upload check.");
                var after = fixture.Store.Get(fixture.Stamp.Owner, fixture.Id).Value!;
                var otherAfter = fixture.Store.Get(fixture.Stamp.Owner, other).Value!;
                Require(after.ContentRevision == saved.ContentRevision && after.SavedRevision == saved.SavedRevision
                    && JsonSerializer.Serialize(after.Document) == JsonSerializer.Serialize(saved.Document)
                    && otherAfter.ContentRevision == otherSaved.ContentRevision
                    && otherAfter.SavedRevision == otherSaved.SavedRevision
                    && JsonSerializer.Serialize(otherAfter.Document) == JsonSerializer.Serialize(otherSaved.Document),
                    "Home return replayed a mutation or changed either saved runner.");
                fixture.AssertRemoteEqualsActualExport();
            }
            finally
            {
                firstRelease.TrySetResult();
                latestRelease.TrySetResult();
                try { await runtime.Coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10)); }
                finally
                {
                    IssuedPageLifecycle(home, "OnDisappearing");
                    app.CloseWindow(window);
                    Application.Current = previousApp;
                }
            }

            async Task AppearHomeAsync()
            {
                await ui.DrainDispatchedAsyncVoidAsync();
                IssuedPageLifecycle(home, "OnDisappearing");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(home, "OnAppearing"));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(ReferenceEquals(Shell.Current?.CurrentPage, home), "The saved runner row must be tapped on Home.");
            }

            async Task OpenFromHomeAsync(CharacterWorkspaceId id)
            {
                var row = runtime.Coordinator.State.OpenWorkspaces.Single(row => row.Id == id);
                Button button = home.RenderSavedRunnerRow(row);
                await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()).WaitAsync(TimeSpan.FromSeconds(10));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(runtime.Coordinator.State.WorkspaceId == id && !ReferenceEquals(Shell.Current?.CurrentPage, home),
                    "The actual Home row did not activate and navigate to the selected saved runner.");
                await shell.GoToAsync("//saved-sync-home");
                await AppearHomeAsync();
            }
        });
    }

    private static async Task CheckRecoveredSavedRunnerHomeAsync(NativeRewardRuntime runtime, RoamingFixture fixture,
        IOwnerBoundWorkspaceRuleEnvironmentClient environment, bool newer)
    {
        // Supply the existing empty restore journal to this runtime fixture.
        // The Home section reads it normally; no availability result is forged.
        typeof(RunnerSessionCoordinator).GetField("_ruleEnvironments", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(runtime.Coordinator, environment);
        typeof(RunnerSessionCoordinator).GetField("_ruleEnvironmentJournal", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(runtime.Coordinator, new AndroidRuleEnvironmentTransferJournal(fixture.Directory));
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            if (newer) await SaveNewerLocalEditAsync();
            var home = new SavedRunnerSyncHomePage(runtime.Coordinator);
            var window = new Window(home);
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(home, "OnAppearing"));
            try
            {
                var section = await home.RenderSyncSectionAsync();
                var retained = section.Children.OfType<Button>().Single(button => button.AutomationId == "home-sync-saved-runner");
                Require(section.IsVisible && runtime.Coordinator.ShouldOfferSavedRunnerSync,
                    "An unconfirmed upload lost its manual fallback before the background check.");
                int writes = fixture.Upserts;
                runtime.Coordinator.CheckUploadInBackground();
                await runtime.Coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
                Require(fixture.Upserts == writes && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == false
                    && runtime.Coordinator.CanSyncSavedRunner && runtime.Coordinator.ShouldOfferSavedRunnerSync == newer,
                    "Background recovery either replayed the upload or confused the original with newer saved edits.");
                int requests = fixture.Account.ContinuationRequests;
                if (!newer)
                {
                    // This section is still attached: only the new confirmation
                    // can reject its already-issued callback before a refresh.
                    await ui.BeginAsyncVoid(() => ((IButtonController)retained).SendClicked());
                    Require(fixture.Account.ContinuationRequests == requests && fixture.Upserts == writes,
                        "A retained Sync callback dispatched after exact background confirmation.");
                }
                section = await home.RenderSyncSectionAsync();
                Require(section.IsVisible == newer
                    && section.Children.OfType<Button>().Any(button => button.AutomationId == "home-sync-saved-runner") == newer,
                    "Home left an empty recovery section visible or hid newer unsent edits.");
                Require(fixture.Account.ContinuationRequests == requests,
                    "Rendering saved-runner visibility performed a remote check.");
                if (!newer)
                {
                    await runtime.Coordinator.CheckPendingSyncAsync();
                    Require(!runtime.Coordinator.ShouldOfferSavedRunnerSync && fixture.Account.ContinuationRequests == requests,
                        "An empty-journal check discarded existing exact confirmation or contacted the server.");
                    await SaveNewerLocalEditAsync();
                }
                await runtime.Coordinator.CheckPendingSyncAsync();
                section = await home.RenderSyncSectionAsync();
                Require(runtime.Coordinator.ShouldOfferSavedRunnerSync && section.IsVisible
                    && section.Children.OfType<Button>().Any(button => button.AutomationId == "home-sync-saved-runner")
                    && fixture.Account.ContinuationRequests == requests && fixture.Upserts == writes,
                    "Missing pending custody was mistaken for proof of the newer saved revision.");
            }
            finally { IssuedPageLifecycle(home, "OnDisappearing"); GC.KeepAlive(window); }
        });

        async Task SaveNewerLocalEditAsync()
        {
            var current = fixture.Store.Get(fixture.Stamp.Owner, fixture.Id).Value!;
            var edited = current.Document with { State = current.Document.State with
                { Payload = current.Document.Content.Replace("Automatic saved runner fixture", "Newer unsent saved runner", StringComparison.Ordinal) } };
            Require(edited.Content != current.Document.Content
                && fixture.Store.ReplaceWorkspaceDocument(fixture.Stamp.Owner, fixture.Id, 2, edited).Success
                && fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, fixture.Id, 3).Success,
                "Could not prepare newer saved edits without starting another upload.");
            await runtime.Presenter.LoadAsync(fixture.Id, default);
            Require(runtime.Coordinator.State.ContentRevision == 3 && runtime.Coordinator.State.SavedRevision == 3,
                "The Home regression did not select the newer local checkpoint.");
        }
    }

    // Keep unrelated startup/roster work out of this section test. Use the real
    // page lifecycle, section renderer, journal reads and retained button handler.
    private sealed class SavedRunnerSyncHomePage(RunnerSessionCoordinator coordinator) : HomePage(coordinator)
    {
        protected override Task InitializeForAppearanceAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        internal bool RenderAfterAction { get; set; }
        protected override void Refresh()
        {
            if (RenderAfterAction) base.Refresh();
        }

        internal Button RenderSavedRunnerRow(OpenWorkspaceState workspace)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var body = (VerticalStackLayout)typeof(HomePage).GetField("_body", flags)!.GetValue(this)!;
            body.Clear();
            typeof(HomePage).GetMethod("AddSavedRunnerRow", flags)!.Invoke(this, [workspace]);
            return IssuedElements(this).OfType<Button>().Single(button =>
                button.AutomationId?.StartsWith("home-open-runner-", StringComparison.Ordinal) == true);
        }

        internal async Task<VerticalStackLayout> RenderSyncSectionAsync()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(HomePage).GetMethod("RetireSavedRestoreRead", flags)!.Invoke(this, null);
            var body = (VerticalStackLayout)typeof(HomePage).GetField("_body", flags)!.GetValue(this)!;
            body.Clear();
            typeof(HomePage).GetMethod("AddSavedRestoreSection", flags)!.Invoke(this, null);
            await ((Task)typeof(HomePage).GetField("_savedRestoreReadTask", flags)!.GetValue(this)!)
                .WaitAsync(TimeSpan.FromSeconds(10));
            return body.Children.OfType<VerticalStackLayout>().Single(section => section.AutomationId == "home-saved-restore");
        }
    }

    // Only the local preparation wait is controlled. The fallback export, owner
    // leases, Save/presenter/coordinator, transport, original journal and CAS are
    // production code. No provider, device, large rule archive or socket is used.
    public class DeferredSavedRunnerEnvironment : DispatchProxy
    {
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Calls;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => method?.Name == "ExportAsync" ? PrepareAsync() : throw new NotSupportedException(method?.Name);
        private async Task<WorkspaceRuleEnvironmentExport> PrepareAsync()
        {
            Interlocked.Increment(ref Calls);
            Entered.TrySetResult();
            await Release.Task; // Deliberately non-cooperative: the next production fence must reject stale work.
            return null!;
        }
    }

    // Pause before the real lease is acquired. No lock is held across an await.
    private sealed class ReopenOwnerProbe(IOwnerContextLeaseAccessor inner) : IOwnerContextLeaseAccessor
    {
        internal readonly TaskCompletionSource<bool> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Pause;
        public OwnerScope Current => inner.Current;
        public OwnerContextStamp Capture() => inner.Capture();
        public bool TryAcquire(OwnerContextStamp expected,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IOwnerContextLease? lease)
        {
            if (Pause && Entered.TrySetResult(SynchronizationContext.Current is IssuedPageUiContext))
                Release.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            return inner.TryAcquire(expected, out lease);
        }
    }

    private static async Task RunSavedRunnerReopenProcessesAsync(string contentRoot)
    {
        bool baseline = Environment.GetEnvironmentVariable("CHUMMER_SAVED_REOPEN_BASELINE") == "1";
        foreach (string scenario in baseline ? new[] { "offline" } : new[] { "offline", "offline-open", "retained-offline-open", "retained-offline-purchase", "received-retained-offline-purchase", "received-retained-offline-lifestyle", "received-retained-offline-skill-group", "received-retained-offline-skill-group-conflict", "retained-lost-response-newer", "clean", "imported", "owner", "unknown", "unknown-offline", "unknown-newer", "unknown-newer-offline", "coalesced", "remote-conflict", "remote-conflict-review", "remote-conflict-review-custody", "cancel-open", "switch-inspection", "switch-open", "edit-open", "save-open", "owner-open", "owner-aba-open" })
        {
            if (Environment.GetEnvironmentVariable("CHUMMER_SAVED_REOPEN_CASE") is { } only && !only.Split(',').Contains(scenario)) continue;
            var directory = Directory.CreateTempSubdirectory("saved-runner-cold-");
            try
            {
                File.WriteAllText(Path.Combine(directory.FullName, "scenario"), scenario);
                await Child("save");
                if (scenario is "retained-offline-open" or "retained-offline-purchase")
                    Directory.Delete(Path.Combine(directory.FullName, "amended-sources"), recursive: true);
                await Child("reopen");
                if (scenario is "retained-offline-purchase" or "received-retained-offline-purchase" or "received-retained-offline-lifestyle" or "received-retained-offline-skill-group" or "received-retained-offline-skill-group-conflict") await Child("purchase-reopen");
                if (scenario is "retained-offline-open" or "retained-offline-purchase" or "retained-lost-response-newer") await Child("confirm");
                if (scenario is "offline" or "coalesced") await Child("unmodified");
                Console.WriteLine("PASS fresh-process saved runner: " + scenario);
            }
            finally { directory.Delete(recursive: true); }

            async Task Child(string phase)
            {
                var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true };
                if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
                    start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
                start.ArgumentList.Add("--automatic-saved-runner-sync");
                start.ArgumentList.Add(contentRoot);
                start.Environment["CHUMMER_SAVED_REOPEN_PACKET"] = directory.FullName;
                start.Environment["CHUMMER_SAVED_REOPEN_PHASE"] = phase;
                using var process = Process.Start(start)!;
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                Task<string> error = process.StandardError.ReadToEndAsync();
                // The amended case also creates a finalized runner and captures
                // the entire ordered rule environment in the first child.
                // Keep the separate deadlines on actual Save and roster actions.
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(
                    scenario is "retained-offline-open" or "retained-offline-purchase" or "received-retained-offline-purchase" or "received-retained-offline-lifestyle" or "received-retained-offline-skill-group" or "received-retained-offline-skill-group-conflict" or "retained-lost-response-newer" ? 300 : 90));
                try { await process.WaitForExitAsync(deadline.Token); }
                catch (OperationCanceledException) when (deadline.IsCancellationRequested)
                {
                    if (!process.HasExited) process.Kill(entireProcessTree: true);
                    throw new TimeoutException($"Cold {scenario} {phase} exceeded its deadline. {await output}");
                }
                catch { process.Kill(entireProcessTree: true); throw; }
                Console.Write(await output);
                Require(process.ExitCode == 0, "Cold process " + phase + " failed: " + await error);
            }
        }
    }

    private static async Task RunSavedRunnerReopenProcessAsync(string contentRoot, string packet, string phase)
    {
        string scenario = File.ReadAllText(Path.Combine(packet, "scenario"));
        if (scenario is "received-retained-offline-purchase" or "received-retained-offline-lifestyle" or "received-retained-offline-skill-group" or "received-retained-offline-skill-group-conflict")
        {
            await RunReceivedAmendedRunnerProcessAsync(contentRoot, packet, phase,
                lifestyleScenario: scenario == "received-retained-offline-lifestyle",
                skillGroupScenario: scenario is "received-retained-offline-skill-group" or "received-retained-offline-skill-group-conflict",
                returnConflict: scenario == "received-retained-offline-skill-group-conflict");
            return;
        }
        bool purchaseScenario = scenario == "retained-offline-purchase";
        bool newerAmended = scenario == "retained-lost-response-newer";
        bool retained = scenario == "retained-offline-open" || purchaseScenario || newerAmended;
        if (retained && phase != "save")
            Require(!Directory.Exists(Path.Combine(packet, "amended-sources")),
                "Cold retained reopen must have no external amendment directory.");
        var purchase = purchaseScenario && phase is ("purchase-reopen" or "confirm")
            ? JsonSerializer.Deserialize<CharacterCareerGearPurchaseReceipt>(File.ReadAllText(Path.Combine(packet, "purchase.json")))
                ?? throw new InvalidDataException("Missing actual gear purchase receipt.")
            : null;
        var elapsed = Stopwatch.StartNew();
        void Observe(string step)
        {
            if (retained) Console.WriteLine($"Retained {phase} {step} {elapsed.ElapsedMilliseconds}ms");
        }
        // Use the ordinary runtime and installed base files on reopen. Only
        // the first process has the amendment, before a genuine Core capture.
        string importXml = ContactsCreationXml;
        if (scenario is "remote-conflict-review" or "remote-conflict-review-custody")
            importXml = importXml.Replace("<created>False</created>", "<created>True</created>", StringComparison.Ordinal);
        if (retained && phase == "save")
        {
            string finalized = await CreateRunContactImportAsync(contentRoot,
                Guid.Parse("68d13c30-c402-4c85-8e04-2ad87e6ccc01"), Guid.Parse("68d13c30-c402-4c85-8e04-2ad87e6ccc02"));
            (contentRoot, importXml) = PrepareAmendedSyncImport(packet, finalized);
            Observe("fixture-ready");
        }
        string statePath = Path.Combine(packet, "device");
        Directory.CreateDirectory(statePath);
        using var account = new ContinuationAccountFixture();
        await account.LinkAsync(scenario == "owner" && phase != "save" ? "another-subject" : "subject", "fresh-" + phase);
        var owner = account.Owner.Capture();
        var store = new FileWorkspaceStore(statePath);
        var exporter = new WorkspaceContinuationExportService(store, account.Owner);
        var inspection = new ReopenOwnerProbe(account.Owner);
        var sync = new AndroidWorkspaceContinuationRoamingSync(inspection, exporter, account.Transport, statePath);
        typeof(AndroidAccountLinkService).GetMethod("ConfigureRuleEnvironmentTransfers", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(account.Account, [statePath, null, null]);
        string remotePath = Path.Combine(packet, "remote.json");
        JsonObject? remote = File.Exists(remotePath) ? JsonNode.Parse(File.ReadAllText(remotePath))!.AsObject() : null;
        int publishes = 0, publishAttempts = 0, recoveries = 0, offlineLists = 0;
        bool offline = false, loseResponse = false;
        CharacterWorkspaceId id = default;
        account.ListResponse = () =>
        {
            if (offline)
            {
                offlineLists++;
                throw new HttpRequestException("Synthetic offline before dispatch");
            }
            return ContinuationJsonResponse(new JsonObject { ["snapshots"] = remote is null ? new JsonArray() : new JsonArray(remote.DeepClone()) });
        };
        account.UpsertResponse = request =>
        {
            using var wire = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            var envelope = wire.RootElement;
            string original = envelope.GetProperty("original").GetRawText();
            bool recovering = request.RequestUri!.AbsolutePath.EndsWith("/recover", StringComparison.Ordinal);
            string proofPath = Path.Combine(packet, "original-" + Guid.Parse(envelope.GetProperty("operationId").GetString()!).ToString("N") + ".json");
            if (recovering)
            {
                recoveries++;
                if (loseResponse || !File.Exists(proofPath)) throw new HttpRequestException("Synthetic unavailable original lookup");
                return ContinuationJsonResponse(JsonNode.Parse(File.ReadAllText(proofPath))!);
            }
            else
            {
                publishAttempts++;
                Require(!File.Exists(proofPath), "The synthetic server received a replayed original write.");
                var row = JsonNode.Parse(original)!.AsObject();
                long previous = remote?["remoteRevision"]?.GetValue<long>() ?? 0;
                Require(row["expectedRemoteRevision"]!.GetValue<long>() == previous
                    && row["expectedServerToken"]?.GetValue<string>() == remote?["serverToken"]?.GetValue<string>(),
                    "Reopen did not use the retained common base.");
                row["summary"] = new JsonObject();
                row["remoteRevision"] = previous + 1;
                row["serverToken"] = new string((char)('a' + previous), 64);
                remote = row;
                File.WriteAllText(remotePath, remote.ToJsonString());
                publishes++;
            }
            var proof = new JsonObject
            {
                ["operationId"] = envelope.GetProperty("operationId").GetString(), ["workspaceId"] = id.Value,
                ["originalRequestDigest"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(original))),
                ["requestDigest"] = new string('d', 64), ["status"] = "committed",
                ["originalRemoteRevision"] = remote!["remoteRevision"]!.DeepClone(), ["originalServerToken"] = remote["serverToken"]!.DeepClone()
            };
            File.WriteAllText(proofPath, proof.ToJsonString());
            if (loseResponse) throw new HttpRequestException("Synthetic accepted write with lost response");
            return ContinuationJsonResponse(proof);
        };
        RetainedSyncInterruptedTransport? amendedUpload = null;
        IOwnerBoundWorkspaceRuleEnvironmentClient? retainedRules = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: account.Owner,
            persistenceRoaming: sync, accountService: account.Account, retainedStateDirectory: statePath, localRosterMetadata: true,
            retainedRuleSources: retained, careerGearPurchases: purchaseScenario, persistenceRoamingFactory: retained ? services =>
            {
                var retainedStore = services.GetRequiredService<IWorkspaceStore>();
                var queries = services.GetRequiredService<ICharacterFileQueries>();
                var rules = new WorkspaceRuleEnvironmentClient(retainedStore, account.Owner,
                    services.GetRequiredService<ICharacterSourceDataResolver>(), queries);
                retainedRules = rules;
                amendedUpload = new RetainedSyncInterruptedTransport(account.Transport, queries, statePath)
                {
                    Purchase = purchase,
                    AcceptedPublicationDirectory = newerAmended ? Path.Combine(packet, "accepted-publications") : null
                };
                return sync = new AndroidWorkspaceContinuationRoamingSync(account.Owner,
                    new WorkspaceContinuationExportService(retainedStore, account.Owner), amendedUpload, statePath, rules);
            } : null);
        WorkspaceStoredDocument ReadLocal() => retained
            ? ((FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>())
                .WithCurrentRuleEnvironment(account.Owner, owner, id, (saved, _) => saved)
            : new FileWorkspaceStore(statePath).Get(owner.Owner, id).Value!;
        if (phase == "save")
        {
            using (sync.ObserveSave(owner, new("not-the-imported-runner"), 1, () => false))
                id = (await runtime.Client.ImportAsync(new WorkspaceImportDocument(importXml, "sr5"), default)).Id;
            Require(store.SaveCheckpoint(owner.Owner, id, 1).Success, "Initial saved import failed.");
            File.WriteAllText(Path.Combine(packet, "workspace"), id.Value);
            Observe("saved-import");
            if (scenario != "imported")
            {
                // Simulate the already-imported exact Windows copy. The normal
                // production adoption hook verifies its complete continuation and
                // cold local slot before recording the owner-bound common base.
                remote = ContinuationRow(exporter.Export(owner, id).Value!);
                remote["remoteRevision"] = 1L;
                remote["serverToken"] = new string('a', 64);
                File.WriteAllText(remotePath, remote.ToJsonString());
                var selected = (await account.Transport.ListContinuationsAsync(owner, default)).Single();
                Require(await sync.RecordAdoptedRemoteAsync(owner, selected), "Could not establish the production persisted adopted common base.");
            }
            if (retained)
            {
                // Start with a continuation-only base. The following capture
                // and offline edit must not detach the local runner from it.
                await CaptureNativeRunnerRulesAsync(runtime, id);
                Observe("capture-complete");
                File.WriteAllText(Path.Combine(packet, "retained-sources.json"),
                    ReadRetainedSavedRunnerSources(runtime, account.Owner, owner, id).Sources);
                if (newerAmended)
                {
                    // This case must save its first offline edit without the
                    // synthetic ambient files, not merely delete them on restart.
                    Directory.Delete(Path.Combine(packet, "amended-sources"), recursive: true);
                    Require(!Directory.Exists(Path.Combine(packet, "amended-sources")),
                        "Synthetic amendments must be absent before the offline edit and Save.");
                }
            }
            publishes = 0;
            await runtime.Coordinator.InitializeAsync();
            if (typeof(RunnerSessionCoordinator).GetField("_accountInitialization", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator) is Task startup)
                await startup.WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single());
            Observe("switched");
            if (scenario is not ("clean" or "imported"))
            {
                offline = !scenario.StartsWith("unknown", StringComparison.Ordinal);
                loseResponse = scenario.StartsWith("unknown", StringComparison.Ordinal);
                foreach (string edit in scenario == "coalesced" ? new[] { "Offline original modification", "Latest offline modification" } : new[] { "Offline original modification" })
                {
                    var current = ReadLocal();
                    if (retained)
                    {
                        var profile = runtime.Coordinator.State.Profile!;
                        var updated = await ((IOwnerBoundWorkspacePersistencePresenter)runtime.Presenter).UpdateMetadataAsync(
                            owner, id, current.ContentRevision, new UpdateWorkspaceMetadata(profile.Name, profile.Alias, edit)
                            { GameNotes = "Offline retained game notes", GroupNotes = "Offline retained group notes" }, default);
                        Require(updated.Success && updated.Value is { } metadata
                            && metadata.ContentRevision == current.ContentRevision + 1 && metadata.SavedRevision == current.SavedRevision,
                            "The native metadata edit did not retain the admitted environment and dirty revision.");
                    }
                    else
                    {
                        var document = current.Document with { State = current.Document.State with
                            { Payload = current.Document.Content.Replace(current.ContentRevision == 1 ? "Contacts owner fixture" : "Offline original modification", edit, StringComparison.Ordinal) } };
                        Require(document.Content != current.Document.Content && store.ReplaceWorkspaceDocument(owner.Owner, id, current.ContentRevision, document).Success, "Offline edit failed.");
                    }
                    await runtime.Presenter.LoadAsync(id, default);
                    int offlineListsBeforeSave = offlineLists;
                    Observe("edited");
                    await runtime.Coordinator.SaveAsync().WaitAsync(TimeSpan.FromSeconds(retained ? 100 : 5));
                    Observe("save-completed");
                    await runtime.Coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
                    if (retained) Require(offlineLists > offlineListsBeforeSave && runtime.Coordinator.HasDurableSaveNotice,
                        "Retained toolbar Save did not finish locally and attempt its automatic offline sync.");
                }
                Require(publishAttempts == publishes && publishes == (scenario.StartsWith("unknown", StringComparison.Ordinal) ? 1 : 0)
                    && sync.ReadPendingSync(owner, id) == scenario.StartsWith("unknown", StringComparison.Ordinal), "Unexpected offline/uncertain baseline custody.");
            }
            if (scenario is "unknown-newer" or "unknown-newer-offline")
            {
                var previous = store.Get(owner.Owner, id).Value!;
                var next = previous.Document with { State = previous.Document.State with
                    { Payload = previous.Document.Content.Replace("Offline original modification", "Newer saved modification", StringComparison.Ordinal) } };
                Require(store.ReplaceWorkspaceDocument(owner.Owner, id, previous.ContentRevision, next).Success
                    && store.SaveCheckpoint(owner.Owner, id, previous.ContentRevision + 1).Success, "Newer uncertain-case checkpoint failed.");
            }
            if (retained)
            {
                Require(offlineLists > 0 && publishAttempts == 0 && recoveries == 0 && sync.ReadPendingSync(owner, id) == false,
                    "Retained offline Save did not attempt preflight or dispatched an original publication.");
                Require(amendedUpload is { Attempts: 0, LegacyAttempts: 0, Lookups: 0 },
                    "Retained offline Save reached the amended publication transport.");
                RequireRetainedSavedRunnerEdit(runtime, account.Owner, owner, id, packet);
                Observe("local-checkpoint");
                File.WriteAllBytes(Path.Combine(packet, "retained-record.json"), File.ReadAllBytes(RetainedSavedRunnerPath(statePath, id)));
            }
            File.WriteAllText(Path.Combine(packet, "local.json"), JsonSerializer.Serialize(ReadLocal()));
            if (scenario == "remote-conflict-review")
            {
                await CheckSavedRunnerRemoteConflictHomeAsync(runtime, account, owner, id, sync, statePath, offerReview: false);
                Require(publishAttempts == 0 && publishes == 0 && recoveries == 0,
                    "Rendering the offline Career runner dispatched an online mutation or original lookup.");
            }
            Console.WriteLine($"OBSERVATION save process {Environment.ProcessId}: {scenario}, publications={publishes}, pending={sync.ReadPendingSync(owner, id)}");
            return;
        }
        id = new(File.ReadAllText(Path.Combine(packet, "workspace")));
        string before = File.ReadAllText(Path.Combine(packet, "local.json"));
        if (retained && phase == "confirm")
        {
            // Only the synthetic server's observed request survives here. The
            // new coordinator must recover custody from the production journal.
            using var upload = JsonDocument.Parse(File.ReadAllText(Path.Combine(packet, "interrupted-upload.json")));
            amendedUpload!.Operation = upload.RootElement.GetProperty("Operation").GetGuid();
            amendedUpload.Environment = upload.RootElement.GetProperty("Environment").Deserialize<WorkspaceCurrentRuleEnvironmentBinding>()!;
            amendedUpload.Owner = owner;
            Require(amendedUpload.Operation != Guid.Empty && amendedUpload.Environment.OwnerId == owner.Owner.NormalizedValue
                && amendedUpload.Environment.WorkspaceId == id, "Cold recovery lost the original server request identity.");
            if (newerAmended)
                amendedUpload.Confirmed = new RetainedSyncConfirmedTransport(account, amendedUpload, statePath,
                    (await account.Transport.ListContinuationsAsync(owner)).Single());
        }
        if (scenario is "remote-conflict" or "remote-conflict-review" or "remote-conflict-review-custody") remote!["serverToken"] = new string('f', 64);
        offline = phase != "confirm" && (retained || scenario is "offline-open" or "unknown-newer-offline");
        loseResponse = scenario is "unknown-offline" or "unknown-newer-offline";
        await runtime.Coordinator.InitializeAsync();
        if (typeof(RunnerSessionCoordinator).GetField("_accountInitialization", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator) is Task hydration)
            await hydration.WaitAsync(TimeSpan.FromSeconds(10));
        if (scenario == "owner")
        {
            Require(runtime.Coordinator.State.OpenWorkspaces.Count == 0 && publishes == 0 && recoveries == 0,
                "A changed account saw or uploaded the original runner.");
            return;
        }
        bool interrupted = scenario.EndsWith("-open", StringComparison.Ordinal) && scenario is not ("offline-open" or "retained-offline-open");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (interrupted) account.BeforeHttpResponse = async () =>
        {
            if (account.LastContinuationPath?.EndsWith("/list", StringComparison.Ordinal) == true)
            { entered.TrySetResult(); await release.Task; }
        };
        using var cancellation = new CancellationTokenSource();
        var rowToOpen = runtime.Coordinator.State.OpenWorkspaces.Single(row => row.Id == id);
        int offlineListsBeforeOpen = offlineLists;
        if (scenario == "switch-inspection")
        {
            var other = new CharacterWorkspaceId("new-selection-during-inspection");
            Require(store.CreateWorkspaceDocument(owner.Owner, other, store.Get(owner.Owner, id).Value!.Document).Success
                && store.SaveCheckpoint(owner.Owner, other, 1).Success, "Second saved runner preparation failed.");
            using var ui = new IssuedPageUiContext();
            int requests = account.ContinuationRequests;
            inspection.Pause = true;
            var open = ui.RunAsync(async () =>
            {
                var receipt = await runtime.Coordinator.SwitchWorkspaceAsync(rowToOpen, cancellation.Token);
                Require(receipt is null, "A stale open was accepted after runner replacement.");
            });
            try
            {
                Require(!await inspection.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)),
                    "Reopening inspected sync files on the UI thread.");
                await ui.RunAsync(() => runtime.Presenter.LoadAsync(other, default)).WaitAsync(TimeSpan.FromSeconds(5));
                Require(runtime.Coordinator.State.WorkspaceId == other, "Selection did not change while inspection waited.");
            }
            finally { inspection.Release.TrySetResult(); }
            await open.WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.Coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
            Require(account.ContinuationRequests == requests && publishAttempts == 0 && recoveries == 0
                && runtime.Coordinator.State.WorkspaceId == other && JsonSerializer.Serialize(ReadLocal()) == before,
                "Late inspection touched transport, the selected runner or the original saved checkpoint.");
            return;
        }
        Observe("opening");
        var activation = await runtime.Coordinator.SwitchWorkspaceAsync(rowToOpen, cancellation.Token)
            .WaitAsync(TimeSpan.FromSeconds(retained ? 100 : 5));
        Observe("opened");
        Require(activation is not null && runtime.Coordinator.State.ContentRevision == runtime.Coordinator.State.SavedRevision,
            "Normal cold roster reopen failed.");
        if (interrupted)
        {
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (scenario == "cancel-open") cancellation.Cancel();
                if (scenario == "switch-open")
                {
                    var other = new CharacterWorkspaceId("other-open-runner");
                    Require(store.CreateWorkspaceDocument(owner.Owner, other, store.Get(owner.Owner, id).Value!.Document).Success
                        && store.SaveCheckpoint(owner.Owner, other, 1).Success, "Other runner creation failed.");
                    await runtime.Presenter.LoadAsync(other, default);
                }
                if (scenario is "edit-open" or "save-open")
                {
                    var current = store.Get(owner.Owner, id).Value!;
                    var newer = current.Document with { State = current.Document.State with
                        { Payload = current.Document.Content.Replace("Offline original modification", "Concurrent local change", StringComparison.Ordinal) } };
                    Require(store.ReplaceWorkspaceDocument(owner.Owner, id, current.ContentRevision, newer).Success, "Concurrent edit failed.");
                    await runtime.Presenter.LoadAsync(id, default);
                    if (scenario == "save-open")
                    {
                        await runtime.Coordinator.SaveAsync().WaitAsync(TimeSpan.FromSeconds(5));
                        Require(publishes == 0, "A newer Save overtook the blocked reopen attempt.");
                    }
                    before = JsonSerializer.Serialize(store.Get(owner.Owner, id).Value);
                }
                if (scenario is "owner-open" or "owner-aba-open")
                {
                    await account.LinkAsync("another-subject", "changed-grant");
                    if (scenario == "owner-aba-open") await account.LinkAsync("subject", "changed-back-grant");
                }
            }
            finally { release.TrySetResult(); }
        }
        // The confirmation child validates the retained rules archive locally before
        // checking the original operation. Keep its background wait separate from
        // the foreground roster deadline and the ordinary sync cases.
        bool retainedConfirmation = retained && phase == "confirm";
        await runtime.Coordinator.AutomaticSavedRunnerSync
            .WaitAsync(TimeSpan.FromSeconds(retainedConfirmation ? 100 : 10));
        if (retainedConfirmation)
        {
            Observe("original-upload-checked");
            if (newerAmended)
            {
                Require(publishAttempts == 0 && publishes == 0 && recoveries == 0
                    && JsonSerializer.Serialize(ReadLocal()) == before,
                    "Cold amended recovery entered the plain transport or changed the newer checkpoint.");
                await CheckAmendedNewerRecoveryAsync(runtime, account, owner, id, packet, amendedUpload!);
                return;
            }
            Require(amendedUpload!.Attempts == 0 && amendedUpload.LegacyAttempts == 0 && amendedUpload.Lookups == 1
                && amendedUpload.CheckedOperation == amendedUpload.Operation && amendedUpload.CheckedWorkspace == id
                && amendedUpload.CheckedOwner == owner && sync.ReadPendingSync(owner, id) == true
                && publishAttempts == 0 && publishes == 0 && recoveries == 0
                && runtime.Coordinator.CanSyncSavedRunner && runtime.Coordinator.ShouldOfferSavedRunnerSync
                && JsonSerializer.Serialize(ReadLocal()) == before,
                "Cold native reopen must check the same interrupted original without publishing or changing local data.");
            if (purchase is null) RequireRetainedSavedRunnerEdit(runtime, account.Owner, owner, id, packet);
            else RequireRetainedSavedRunnerPurchase(runtime, account.Owner, owner, id, packet, purchase);
            await CheckAmendedConfirmedReturnAsync(runtime, account, owner, id, packet, amendedUpload);
            Observe("confirmed-return-checked");
            return;
        }
        if (retained)
        {
            Require(offlineLists > offlineListsBeforeOpen && publishAttempts == 0 && recoveries == 0
                && amendedUpload is { Attempts: 0, LegacyAttempts: 0, Lookups: 0 }
                && sync.ReadPendingSync(owner, id) == false && runtime.Coordinator.CanSyncSavedRunner,
                "Fresh retained reopen must attempt offline preflight, keep the saved-runner action and remain unsent.");
            if (purchase is null) RequireRetainedSavedRunnerEdit(runtime, account.Owner, owner, id, packet);
            else RequireRetainedSavedRunnerPurchase(runtime, account.Owner, owner, id, packet, purchase);
            Require(File.ReadAllBytes(RetainedSavedRunnerPath(statePath, id)).AsSpan()
                .SequenceEqual(File.ReadAllBytes(Path.Combine(packet, purchase is null ? "retained-record.json" : "retained-purchase-record.json"))),
                "Unsuccessful reopen sync changed the durable retained record or binding.");
            if (purchaseScenario && phase == "reopen")
            {
                purchase = await PurchaseRetainedSavedRunnerGearAsync(runtime, account.Owner, owner, id, packet);
                Require(publishAttempts == 0 && publishes == 0 && recoveries == 0
                    && amendedUpload is { Attempts: 0, LegacyAttempts: 0, Lookups: 0 }
                    && sync.ReadPendingSync(owner, id) == false,
                    "The offline native purchase dispatched a publication.");
                File.WriteAllText(Path.Combine(packet, "purchase.json"), JsonSerializer.Serialize(purchase));
                File.WriteAllBytes(Path.Combine(packet, "retained-purchase-record.json"),
                    File.ReadAllBytes(RetainedSavedRunnerPath(statePath, id)));
                File.WriteAllText(Path.Combine(packet, "local.json"), JsonSerializer.Serialize(ReadLocal()));
                Observe("native-purchase-saved");
                return;
            }
            offline = false;
            Observe("offline-reopen-verified");
            if (newerAmended)
            {
                await SaveNewerAmendedAfterLostResponseAsync(runtime, account, owner, id, packet, amendedUpload!);
                Require(publishAttempts == 0 && publishes == 0 && recoveries == 0,
                    "The amended lost-response case entered the plain publication transport.");
                return;
            }
            await CheckAmendedReconnectAsync(runtime, owner, id, packet, amendedUpload!, retainedRules!, statePath);
            Observe("reconnect-checked");
        }
        if (scenario == "unknown-newer-offline")
        {
            Require(publishes == 0 && sync.ReadPendingSync(owner, id) == true
                && JsonSerializer.Serialize(new FileWorkspaceStore(statePath).Get(owner.Owner, id).Value) == before,
                "Offline fresh-process reopen must retain the original upload and newer local checkpoint.");
            offline = loseResponse = false;
            int lookups = recoveries;
            await runtime.Coordinator.CheckPendingSyncAsync();
            Require(publishes == 0 && recoveries == lookups + 1 && sync.ReadPendingSync(owner, id) == false
                && runtime.Coordinator.ShouldOfferSavedRunnerSync,
                "Explicit check must retire only the verified original, leaving newer edits for one Sync action.");
            Require(!string.IsNullOrEmpty(sync.RecoveryMessage) && runtime.Coordinator.Notice == sync.RecoveryMessage,
                "The explicit recovery action must show the precise newer-edits guidance.");
            await runtime.Coordinator.SyncSavedRunnerAsync();
            Require(publishes == 1 && recoveries == lookups + 1
                && runtime.Coordinator.CanSyncSavedRunner && !runtime.Coordinator.ShouldOfferSavedRunnerSync,
                "One Sync after explicit recovery must publish the newer checkpoint without another lookup or Save.");
        }
        if (scenario == "unknown-newer")
        {
            Require(publishes == 0 && recoveries == 1 && sync.ReadPendingSync(owner, id) == false,
                "Read-only original reconciliation did not retire the proven original while retaining newer local edits.");
            await runtime.Coordinator.SyncSavedRunnerAsync();
            Require(publishes == 1 && recoveries == 1, "The newer saved revision required another Save or replayed the original.");
        }
        bool baseline = Environment.GetEnvironmentVariable("CHUMMER_SAVED_REOPEN_BASELINE") == "1";
        if (scenario == "offline-open")
        {
            Require(publishes == 0 && runtime.Coordinator.CanSyncSavedRunner, "Offline reopen lost the saved-runner action.");
            offline = false;
            await runtime.Coordinator.SyncSavedRunnerAsync();
        }
        int expected = !baseline && phase != "unmodified" && scenario is "offline" or "coalesced" or "offline-open" or "unknown-newer" or "unknown-newer-offline" or "save-open" ? 1 : 0;
        Require(publishAttempts == publishes && publishes == expected, $"Normal reopen attempted {publishAttempts}, published {publishes}, expected {expected}; notice: {runtime.Coordinator.ToolbarSaveMessage}");
        Require(JsonSerializer.Serialize(ReadLocal()) == before,
            "Reopen changed the durable local runner instead of syncing it.");
        if (scenario is "clean" or "imported" || phase == "unmodified")
            Require(account.ContinuationRequests == 0, "Unmodified/unlinked reopening entered the network sync path.");
        if (scenario is "clean" or "imported")
            Require(runtime.Coordinator.ShouldOfferSavedRunnerSync,
                "A fresh coordinator inferred confirmation from an empty journal or a durable base.");
        if (expected == 1 || scenario == "unknown")
        {
            var actual = exporter.Export(owner, id).Value!;
            Require(remote!["workspaceContinuationDigest"]!.GetValue<string>() == actual.SnapshotDigest
                && sync.ReadPendingSync(owner, id) == false, "The exact saved revision was not confirmed online: "
                    + $"digest matches={remote!["workspaceContinuationDigest"]!.GetValue<string>() == actual.SnapshotDigest}; pending={sync.ReadPendingSync(owner, id)}; recoveries={recoveries}; {sync.RecoveryMessage}");
        }
        if (scenario == "unknown") Require(recoveries == 1 && publishes == 0
            && runtime.Coordinator.ToolbarSaveMessage is null && !runtime.Coordinator.ShouldOfferSavedRunnerSync,
            "Reopen did not reconcile the upload quietly and exactly once.");
        if (scenario == "unknown-offline") Require(recoveries > 0 && publishes == 0 && sync.ReadPendingSync(owner, id) == true,
            "An unresolved original was forgotten or replayed after restart.");
        if (scenario is "remote-conflict" or "remote-conflict-review" or "remote-conflict-review-custody")
        {
            Require(runtime.Coordinator.ToolbarSaveMessage?.Contains("conflicts", StringComparison.OrdinalIgnoreCase) == true,
                "Remote conflict was not explained to the user.");
        }
        Console.WriteLine($"OBSERVATION reopen process {Environment.ProcessId}: {scenario}/{phase}, publications={publishes}, recoveries={recoveries}, local bytes unchanged");
        if (scenario == "remote-conflict-review-custody")
        {
            Require(publishAttempts == 0 && publishes == 0 && recoveries == 0,
                "Cold conflict preparation dispatched an original write or lookup.");
            await CheckSavedRunnerRemoteConflictCustodyHomeAsync(runtime, account, owner, id, sync, statePath);
            return;
        }
        if (scenario is "remote-conflict" or "remote-conflict-review")
        {
            await CheckSavedRunnerRemoteConflictHomeAsync(runtime, account, owner, id, sync, statePath,
                offerReview: scenario == "remote-conflict-review");
            Require(publishAttempts == 0 && publishes == 0 && recoveries == 0,
                "The Home conflict review action published, replayed or recovered an original write.");
        }
        if (amendedUpload is not null)
        {
            File.WriteAllText(Path.Combine(packet, "interrupted-upload.json"),
                JsonSerializer.Serialize(new { amendedUpload.Operation, amendedUpload.Environment }));
        }
    }

    private static async Task CheckSavedRunnerRemoteConflictCustodyHomeAsync(NativeRewardRuntime runtime,
        ContinuationAccountFixture account, OwnerContextStamp owner, CharacterWorkspaceId id,
        AndroidWorkspaceContinuationRoamingSync sync, string statePath)
    {
        const string selector = "home-sync-review-online";
        string savedPath = RetainedSavedRunnerPath(statePath, id);
        string journalPath = Path.Combine(statePath, "rule-environment-transfers-v1");
        var journal = new AndroidRuleEnvironmentTransferJournal(statePath);
        byte[] expectedSaved = File.ReadAllBytes(savedPath);
        string expectedCheckpoint = JsonSerializer.Serialize(new FileWorkspaceStore(statePath).Get(owner.Owner, id).Value);
        var baseline = ReadJournal();
        var list = account.ListResponse!;
        var upsert = account.UpsertResponse;
        Guid dispatchedOperation = Guid.Empty;
        string? dispatchedOriginal = null;
        int dispatched = 0;
        try
        {
            // Retain a real original request through the signed production
            // transport. Only this fixture setup sees the unchanged common base;
            // all review attempts below see the conflicting online token again.
            var known = await Task.Run(() => journal.ReadRoamingBase(owner, id))
                ?? throw new InvalidDataException("Custody setup requires the actual common base.");
            Require(await Task.Run(() => sync.ReadPendingSync(owner, id)) == false,
                "Custody setup requires the actual common base and a verified empty upload journal.");
            account.ListResponse = () =>
            {
                using var response = list();
                var body = JsonNode.Parse(response.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!.AsObject();
                var row = body["snapshots"]!.AsArray().Single()!.AsObject();
                row["remoteRevision"] = known.Revision;
                row["serverToken"] = known.Token;
                return ContinuationJsonResponse(body);
            };
            account.UpsertResponse = request =>
            {
                Require(request.RequestUri!.AbsolutePath.EndsWith("/publish", StringComparison.Ordinal) && ++dispatched == 1,
                    "Custody setup replayed or recovered an original request.");
                using var wire = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                dispatchedOperation = wire.RootElement.GetProperty("operationId").GetGuid();
                dispatchedOriginal = wire.RootElement.GetProperty("original").GetRawText();
                throw new HttpRequestException("Synthetic lost original response for conflict custody regression");
            };
            await Task.Run(() => sync.SynchronizeOutboundAsync(owner, id, default));
            account.ListResponse = list;
            account.UpsertResponse = upsert;
            var pending = await Task.Run(() => journal.ReadRoamingWrite(owner, id))
                ?? throw new InvalidDataException("Custody setup did not retain a pending upload.");
            var original = await Task.Run(() => journal.ReadOriginalPublication(owner, id, dispatchedOperation))
                ?? throw new InvalidDataException("Custody setup did not retain its original request.");
            Require(dispatched == 1 && dispatchedOperation != Guid.Empty && pending.OperationId == dispatchedOperation
                && original.OperationId == dispatchedOperation && dispatchedOriginal is not null
                && JsonNode.DeepEquals(JsonNode.Parse(original.Json), JsonNode.Parse(dispatchedOriginal))
                && await Task.Run(() => journal.OriginalWasDispatched(owner, dispatchedOperation)
                    && journal.ReadOriginalOutcome(owner, original) is null && sync.ReadPendingSync(owner, id) == true),
                "Custody regression must retain the real dispatched original, without an invented outcome.");
            string writePath = Directory.EnumerateFiles(journalPath, "*.write.json").Single();
            byte[] validPending = File.ReadAllBytes(writePath);
            Require(!string.IsNullOrEmpty(pending.LocalSlotGeneration), "The real pending upload must carry its local slot.");

            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                // This is the P2 path: the genuine retained original belongs to
                // a slot that cannot be verified against today's local runner.
                await Task.Run(() => File.WriteAllBytes(writePath, JsonSerializer.SerializeToUtf8Bytes(
                    pending with { LocalSlotGeneration = pending.LocalSlotGeneration + "-previous" })));
                var expected = await Task.Run(ReadJournal);
                int requests = account.ContinuationRequests;
                var conflict = await Task.Run(() => sync.SynchronizeOutboundAsync(owner, id, default));
                Require(conflict.Outcome == DesktopWorkspaceRoamingOutcome.Conflict && conflict.SourceRecoveryMessage is null
                    && await Task.Run(() => sync.ReadPendingSync(owner, id)) == true,
                    "The original-slot regression did not reach the unresolved Conflict outcome.");
                await runtime.Coordinator.SyncSavedRunnerAsync();
                Require(runtime.Coordinator.CanSyncSavedRunner && runtime.Coordinator.CurrentSavedRunnerSyncConflict is null,
                    "An unresolved original-slot Conflict admitted typed review evidence.");
                await RequireNoReviewAsync("an unresolved original slot");
                Require(account.ContinuationRequests == requests, "Pending custody requested a roster or original lookup.");
                await AssertPreservedAsync(expected);

                foreach (bool unreadable in new[] { false, true })
                {
                    await Task.Run(() => File.Delete(writePath));
                    FileStream? blockedRead = null;
                    Dictionary<string, byte[]>? injectedJournal = null;
                    int injections = 0;
                    account.ListResponse = () =>
                    {
                        var response = list();
                        // The sync has already checked an empty journal. Change
                        // custody before its remote-conflict result is observed.
                        File.WriteAllBytes(writePath, unreadable ? validPending : Encoding.UTF8.GetBytes("{"));
                        injectedJournal = ReadJournal();
                        if (unreadable) blockedRead = new FileStream(writePath, FileMode.Open, FileAccess.Read, FileShare.None);
                        injections++;
                        return response;
                    };
                    try
                    {
                        requests = account.ContinuationRequests;
                        await runtime.Coordinator.SyncSavedRunnerAsync();
                        Require(injections == 1 && account.ContinuationRequests == requests + 1
                            && runtime.Coordinator.ToolbarSaveMessage?.Contains("conflicts", StringComparison.OrdinalIgnoreCase) == true
                            && await Task.Run(() => sync.ReadPendingSync(owner, id)) is null,
                            "The conflict regression did not encounter uncertain journal custody after its one preflight list.");
                        Require(runtime.Coordinator.CanSyncSavedRunner && runtime.Coordinator.CurrentSavedRunnerSyncConflict is null,
                            "Uncertain journal custody admitted typed conflict review evidence.");
                        requests = account.ContinuationRequests;
                        await RequireNoReviewAsync(unreadable ? "an unreadable upload journal" : "a malformed upload journal");
                        Require(account.ContinuationRequests == requests, "Uncertain custody requested another roster.");
                    }
                    finally
                    {
                        blockedRead?.Dispose();
                        account.ListResponse = list;
                    }
                    Require(injectedJournal is not null, "The uncertain journal case skipped its injection.");
                    await AssertPreservedAsync(injectedJournal!);
                }

                await Task.Run(() => File.Delete(writePath));
                await runtime.Coordinator.SyncSavedRunnerAsync();
                Require(await Task.Run(() => sync.ReadPendingSync(owner, id)) == false,
                    "The retained click must first be issued for a conflict with verified absent custody.");
                await WithHomeAsync(async (home, window) =>
                {
                    var section = await home.RenderSyncSectionAsync();
                    // A late custody refusal uses the ordinary one-button MAUI alert.
                    // Observe it through this window and leave confirm dialogs unanswered.
                    using var alerts = new IssuedPageAlerts(home, window);
                    await alerts.PreflightAsync();
                    int priorMessages = alerts.Messages.Count;
                    var retained = IssuedElements(home).OfType<Button>().Single(button => button.AutomationId == selector);
                    Require(section.IsVisible && retained.IsVisible && retained.IsEnabled,
                        "The pending-click regression needs a real eligible conflict button.");
                    await Task.Run(() => File.WriteAllBytes(writePath, validPending));
                    Require(await Task.Run(() => sync.ReadPendingSync(owner, id)) == true,
                        "The pending-click regression did not restore the genuine original upload.");
                    expected = await Task.Run(ReadJournal);
                    requests = account.ContinuationRequests;
                    var selection = CurrentSelection();
                    ((IButtonController)retained).SendClicked();
                    Require(!retained.IsEnabled, "The retained callback skipped the production review action.");
                    await home.SavedRunnerOnlineReviewNavigation.WaitAsync(TimeSpan.FromSeconds(10));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(alerts.Titles.SequenceEqual(new[] { "Chummer" })
                        && alerts.Messages.Count == priorMessages + 1
                        && alerts.Messages[^1] == RunnerSessionCoordinator.SavedRunnerOnlineReviewUnavailable,
                        "The retained click must explain why the online review is unavailable.");
                    Require(account.ContinuationRequests == requests && home.Navigation.ModalStack.Count == 0
                        && CurrentSelection() == selection,
                        "A retained conflict click requested a fresh roster or changed runners after pending custody appeared.");
                    await AssertPreservedAsync(expected);
                });
            });
            Console.WriteLine("PASS Home conflict custody: unresolved original, malformed/unreadable journal and retained pending click");

            async Task RequireNoReviewAsync(string reason)
            {
                await WithHomeAsync(async (home, _) =>
                {
                    var selection = CurrentSelection();
                    int requests = account.ContinuationRequests;
                    await home.RenderSyncSectionAsync();
                    Require(!IssuedElements(home).OfType<Button>().Any(button => button.AutomationId == selector)
                        && account.ContinuationRequests == requests && CurrentSelection() == selection,
                        "Home admitted conflict review, contacted the server or changed runners with " + reason + ".");
                });
            }

            async Task WithHomeAsync(Func<SavedRunnerSyncHomePage, Window, Task> check)
            {
                var previousApp = Application.Current;
                var app = new ReviewRouteApplication();
                Application.Current = app;
                var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
                var home = new SavedRunnerSyncHomePage(runtime.Coordinator);
                var shell = new Shell();
                shell.Items.Add(new ShellContent { Route = "saved-sync-home", Content = home });
                shell.Items.Add(new ShellContent { Route = "tablet-build", Content = new ContentPage() });
                window.Page = shell;
                try
                {
                    await ui.DrainDispatchedAsyncVoidAsync();
                    IssuedPageLifecycle(home, "OnDisappearing");
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(home, "OnAppearing"));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    await check(home, window);
                }
                finally
                {
                    try
                    {
                        IssuedPageLifecycle(home, "OnDisappearing");
                        app.CloseWindow(window);
                        await ui.DrainDispatchedAsyncVoidAsync();
                    }
                    finally { Application.Current = previousApp; }
                }
            }
        }
        finally
        {
            account.ListResponse = list;
            account.UpsertResponse = upsert;
            // Restore only this synthetic upload's setup after all byte checks.
            foreach (string path in JournalFiles())
                if (!baseline.ContainsKey(Path.GetFileName(path))) File.Delete(path);
            foreach (var file in baseline) File.WriteAllBytes(Path.Combine(journalPath, file.Key), file.Value);
        }

        // Coordination locks are held during the injected HTTP response. All
        // custody data, including the original body and sent marker, is compared.
        IEnumerable<string> JournalFiles() => Directory.EnumerateFiles(journalPath)
            .Where(path => !path.EndsWith(".lock", StringComparison.Ordinal));

        Dictionary<string, byte[]> ReadJournal() => JournalFiles()
            .ToDictionary(path => Path.GetFileName(path)!, File.ReadAllBytes, StringComparer.Ordinal);

        (CharacterWorkspaceId? Workspace, long Content, long Saved) CurrentSelection()
            => (runtime.Coordinator.State.WorkspaceId, runtime.Coordinator.State.ContentRevision, runtime.Coordinator.State.SavedRevision);

        async Task AssertPreservedAsync(Dictionary<string, byte[]> expected)
        {
            await Task.Run(() =>
            {
                var actual = ReadJournal();
                Require(actual.Count == expected.Count && expected.All(file => actual.TryGetValue(file.Key, out var bytes)
                        && bytes.AsSpan().SequenceEqual(file.Value))
                    && File.ReadAllBytes(savedPath).AsSpan().SequenceEqual(expectedSaved)
                    && JsonSerializer.Serialize(new FileWorkspaceStore(statePath).Get(owner.Owner, id).Value) == expectedCheckpoint,
                    "Conflict review changed the retained original, custody journal or durable local checkpoint.");
            });
        }
    }

    private static async Task CheckSavedRunnerRemoteConflictHomeAsync(NativeRewardRuntime runtime,
        ContinuationAccountFixture account, OwnerContextStamp owner, CharacterWorkspaceId id,
        AndroidWorkspaceContinuationRoamingSync sync, string statePath, bool offerReview)
    {
        const string selector = "home-sync-review-online";
        string savedPath = RetainedSavedRunnerPath(statePath, id);
        byte[] expectedSaved = File.ReadAllBytes(savedPath);
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await WithHomeAsync(async home =>
            {
                var selection = CurrentSelection();
                int requests = account.ContinuationRequests;
                var section = await home.RenderSyncSectionAsync();
                Button? action = IssuedElements(home).OfType<Button>().SingleOrDefault(button => button.AutomationId == selector);
                Require(account.ContinuationRequests == requests, "Rendering the conflict action entered the network path.");
                AssertSavedUnchanged();
                if (!offerReview)
                {
                    Require(action is null, "Offline uncertainty or an incomplete creation exposed online conflict review.");
                    Require(CurrentSelection() == selection, "Rendering conflict availability changed the active runner.");
                    return;
                }
                Require(runtime.Coordinator.State.Profile?.Created == true
                    && string.Equals(runtime.Coordinator.State.Rules?.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase)
                    && section.IsVisible && action is { IsVisible: true, IsEnabled: true }
                    && !string.IsNullOrWhiteSpace(action.Text),
                    "A current linked SR5 Career conflict must expose the visible, labeled Home review action.");

                // Allow the real post-action render for the admitted online row.
                // Other cases retain the issued section to test its binding guards.
                home.RenderAfterAction = true;
                var previous = home.SavedRunnerOnlineReviewNavigation;
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                ((IButtonController)action!).SendClicked();
                var navigation = home.SavedRunnerOnlineReviewNavigation;
                Require(!ReferenceEquals(previous, navigation), "The Home review shortcut did not start.");
                await navigation.WaitAsync(timeout.Token);
                await ui.DrainDispatchedAsyncVoidAsync();
                await runtime.Coordinator.AutomaticSavedRunnerSync.WaitAsync(timeout.Token);
                Require(account.ContinuationRequests == requests + 1,
                    "The shortcut must read the online list once, without resending the saved runner.");
                Require(IssuedElements(home).OfType<Button>().Count(button =>
                        button.AutomationId == "home-online-rule-review-" + id.Value && button.IsVisible && button.IsEnabled) == 1
                    && runtime.Coordinator.OnlineCharacters.Count(character => character.WorkspaceId == id.Value
                        && runtime.Coordinator.HasCompleteOnlineContinuation(character)) == 1,
                    "The shortcut did not reach the matching admitted online row.");
                Require(home.Navigation.ModalStack.Count == 0 && CurrentSelection() == selection,
                    "Finding the online row started a review or changed the active runner without the user's decision.");
                AssertSavedUnchanged();
            });
            if (!offerReview) return;

            await RejectRetainedAsync("canceled page", home =>
            {
                IssuedPageLifecycle(home, "OnDisappearing");
                return Task.CompletedTask;
            });
            await RejectRetainedAsync("superseded workspace", async _ =>
            {
                CharacterWorkspaceId other;
                using (sync.ObserveSave(owner, id, 1, () => false))
                    other = (await runtime.Client.ImportAsync(new WorkspaceImportDocument(
                        ContactsCreationXml.Replace("<created>False</created>", "<created>True</created>", StringComparison.Ordinal), "sr5"), default)).Id;
                Require(other != id && new FileWorkspaceStore(statePath).SaveCheckpoint(owner.Owner, other, 1).Success,
                    "The stale conflict callback needs another saved Career runner.");
                await runtime.Presenter.LoadAsync(other, default);
                Require(runtime.Coordinator.State.WorkspaceId == other, "The conflict test did not leave the original runner.");
            });
            await runtime.Presenter.LoadAsync(id, default);
            await runtime.Coordinator.SyncSavedRunnerAsync();
            await RejectRetainedAsync("superseded revision", async _ =>
            {
                var store = new FileWorkspaceStore(statePath);
                var saved = store.Get(owner.Owner, id).Value!;
                var edited = saved.Document with { State = saved.Document.State with
                    { Payload = saved.Document.Content.Replace("Offline original modification", "Newer conflict review revision", StringComparison.Ordinal) } };
                Require(edited.Content != saved.Document.Content
                    && store.ReplaceWorkspaceDocument(owner.Owner, id, saved.ContentRevision, edited).Success
                    && store.SaveCheckpoint(owner.Owner, id, saved.ContentRevision + 1).Success,
                    "The stale conflict callback needs a genuine newer saved revision.");
                await runtime.Presenter.LoadAsync(id, default);
                Require(runtime.Coordinator.State.ContentRevision == saved.ContentRevision + 1
                    && runtime.Coordinator.State.SavedRevision == saved.ContentRevision + 1,
                    "The newer saved conflict revision was not selected.");
                expectedSaved = File.ReadAllBytes(savedPath); // Only this explicit setup edit may change the checkpoint.
            });
            await runtime.Coordinator.SyncSavedRunnerAsync();
            await WithHomeAsync(async home =>
            {
                Button retained = await ReviewActionAsync(home);
                await account.LinkAsync("conflict-review-owner-B", "conflict-review-grant-B");
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(!new FileWorkspaceStore(statePath).Get(account.Owner.Capture().Owner, id).Success,
                    "The changed account inherited the original private runner.");
                await RejectCallbackAsync(home, retained, "changed account");
                await account.LinkAsync("subject", "conflict-review-grant-A2");
                await ui.DrainDispatchedAsyncVoidAsync();
                await RejectCallbackAsync(home, retained, "account A-B-A");
                await home.RenderSyncSectionAsync();
                Require(!IssuedElements(home).OfType<Button>().Any(button => button.AutomationId == selector),
                    "Returning to the account revived the old conflict action.");
            });
            Console.WriteLine("PASS Home remote-conflict review, cancel and workspace/revision/account callback retirement");

            async Task RejectRetainedAsync(string reason, Func<SavedRunnerSyncHomePage, Task> invalidate)
            {
                await WithHomeAsync(async home =>
                {
                    Button retained = await ReviewActionAsync(home);
                    await invalidate(home);
                    await ui.DrainDispatchedAsyncVoidAsync();
                    await RejectCallbackAsync(home, retained, reason);
                    await home.RenderSyncSectionAsync();
                    Require(!IssuedElements(home).OfType<Button>().Any(button => button.AutomationId == selector),
                        "A " + reason + " still offered the original conflict review.");
                });
            }

            async Task<Button> ReviewActionAsync(SavedRunnerSyncHomePage home)
            {
                var section = await home.RenderSyncSectionAsync();
                var button = IssuedElements(home).OfType<Button>().Single(button => button.AutomationId == selector);
                Require(section.IsVisible && button.IsVisible && button.IsEnabled, "The retained callback must come from a visible conflict action.");
                return button;
            }

            async Task RejectCallbackAsync(SavedRunnerSyncHomePage home, Button retained, string reason)
            {
                var selection = CurrentSelection();
                int requests = account.ContinuationRequests;
                var previous = home.SavedRunnerOnlineReviewNavigation;
                ((IButtonController)retained).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(ReferenceEquals(previous, home.SavedRunnerOnlineReviewNavigation)
                    && account.ContinuationRequests == requests && home.Navigation.ModalStack.Count == 0
                    && CurrentSelection() == selection, "A retained " + reason + " callback opened review, contacted the server or changed the active runner.");
                AssertSavedUnchanged();
            }

            async Task WithHomeAsync(Func<SavedRunnerSyncHomePage, Task> check)
            {
                var previousApp = Application.Current;
                var app = new ReviewRouteApplication();
                Application.Current = app;
                var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
                var home = new SavedRunnerSyncHomePage(runtime.Coordinator);
                var shell = new Shell();
                shell.Items.Add(new ShellContent { Route = "saved-sync-home", Content = home });
                shell.Items.Add(new ShellContent { Route = "tablet-build", Content = new ContentPage() });
                window.Page = shell;
                try
                {
                    // Shell attachment can already dispatch real appearance/scroll
                    // callbacks. Join those before tracking a fresh appearance.
                    await ui.DrainDispatchedAsyncVoidAsync();
                    IssuedPageLifecycle(home, "OnDisappearing");
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(home, "OnAppearing"));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    await check(home);
                }
                finally
                {
                    try
                    {
                        IssuedPageLifecycle(home, "OnDisappearing");
                        app.CloseWindow(window);
                        await ui.DrainDispatchedAsyncVoidAsync();
                    }
                    finally { Application.Current = previousApp; }
                }
            }
        });

        (CharacterWorkspaceId? Workspace, long Content, long Saved) CurrentSelection()
            => (runtime.Coordinator.State.WorkspaceId, runtime.Coordinator.State.ContentRevision, runtime.Coordinator.State.SavedRevision);
        void AssertSavedUnchanged() => Require(File.ReadAllBytes(savedPath).AsSpan().SequenceEqual(expectedSaved),
            "Review, cancellation or a retained conflict callback changed the original saved runner bytes.");
    }

    // This is deliberately a LOCAL capture successor, not an external amended
    // restore. NativeRewardRuntime's OriginTrustDomain has no cross-install issuer,
    // and ContinuationAccountFixture supplies neither archive downloads nor origin
    // enrollment/history authority. Do not invent an admission or adoption receipt
    // to reach RecordRecoveredAdoptionAsync. Reuse the real bridge capture and the
    // production IsLocalCaptureSuccessor/slot checks exercised by outbound sync.
    private static async Task SaveNewerAmendedAfterLostResponseAsync(NativeRewardRuntime runtime,
        ContinuationAccountFixture account, OwnerContextStamp owner, CharacterWorkspaceId id, string packet,
        RetainedSyncInterruptedTransport interrupted)
    {
        var sync = (AndroidWorkspaceContinuationRoamingSync)runtime.Services.GetRequiredService<IDesktopWorkspaceRoamingSync>();
        var journal = new AndroidRuleEnvironmentTransferJournal(runtime.StateDirectory);
        Require(!Directory.Exists(Path.Combine(packet, "amended-sources")), "Ambient amendments survived into reconnect.");
        await runtime.Coordinator.SyncSavedRunnerAsync().WaitAsync(TimeSpan.FromSeconds(100));
        var accepted = ReadRetainedSyncServerReceipt(interrupted.AcceptedPublicationDirectory!, interrupted.Operation);
        var pending = journal.ReadRoamingWrite(owner, id);
        Require(interrupted.Attempts == 1 && interrupted.Lookups == 0 && interrupted.LegacyAttempts == 0
            && interrupted.ExpectedRevision == 1 && interrupted.ExpectedToken == new string('a', 64)
            && accepted.Original.OperationId == interrupted.Operation && accepted.Original.Owner == owner.Owner.NormalizedValue
            && accepted.Original.Workspace == id.Value && accepted.Original.Submitted.ContentRevision == 2
            && accepted.Original.Submitted.SavedRevision == 2 && accepted.Outcome.Revision == 2
            && accepted.Outcome.Token == new string('b', 64)
            && pending is { Expected: { AdoptionReceipt: null, Local.Environment: null } }
            && pending.OperationId == interrupted.Operation
            && pending.Submitted.Environment is not null && !string.IsNullOrEmpty(pending.LocalIncarnationId)
            && !string.IsNullOrEmpty(pending.LocalSlotGeneration)
            && journal.ReadOriginalOutcome(owner, accepted.Original) is null && sync.ReadPendingSync(owner, id) == true,
            "Expected one server-accepted amended publication with a lost response and real local-capture lineage.");
        RequireRetainedSavedRunnerEdit(runtime, account.Owner, owner, id, packet);
        File.WriteAllText(Path.Combine(packet, "interrupted-upload.json"),
            JsonSerializer.Serialize(new { interrupted.Operation, interrupted.Environment }));
        string originalPending = JsonSerializer.Serialize(pending);
        int requests = account.ContinuationRequests;
        var persistence = (IOwnerBoundWorkspacePersistencePresenter)runtime.Presenter;
        var profile = runtime.Coordinator.State.Profile!;
        bool SameRunner() => account.Owner.Capture() == owner && runtime.Coordinator.State.WorkspaceId == id;
        // Make the independent authoritative edit BEFORE any receipt lookup. Defer
        // the persistence callbacks just as toolbar Save does, retaining the original.
        using (sync.ObserveSave(owner, id, 3, SameRunner, deferUntilSaved: true))
        {
            var edited = await persistence.UpdateMetadataAsync(owner, id, 2,
                new UpdateWorkspaceMetadata(profile.Name, profile.Alias, "Newer before recovery modification")
                { GameNotes = "Newer before recovery game notes", GroupNotes = "Newer before recovery group notes" }, default);
            Require(edited.Success && edited.Value is { ContentRevision: 3, SavedRevision: 2 },
                "The newer owner-bound edit did not create an independent dirty revision.");
        }
        using (sync.ObserveSave(owner, id, 3, SameRunner, deferUntilSaved: true))
        {
            var observed = await persistence.ObserveSaveAsync(owner, id, 3, default);
            Require(observed.CanonicalResult is { Success: true, Value: { ContentRevision: 3, SavedRevision: 3 } receipt }
                && receipt.Id == id && !string.IsNullOrEmpty(receipt.ReceiptId), "The newer local checkpoint has no actual Save receipt.");
        }
        Require(await persistence.RefreshLocalSaveViewAsync(owner, id, 3, default) && SameRunner()
            && runtime.Coordinator.State.ContentRevision == 3 && runtime.Coordinator.State.SavedRevision == 3,
            "The native session did not retain the newer saved revision.");
        var (saved, sources) = ReadRetainedSavedRunnerSources(runtime, account.Owner, owner, id);
        byte[] latest = File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id));
        Require(saved.ContentRevision == 3 && saved.SavedRevision == 3
            && sources == File.ReadAllText(Path.Combine(packet, "retained-sources.json"))
            && !latest.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(packet, "retained-record.json")))
            && account.ContinuationRequests == requests && interrupted.Attempts == 1 && interrupted.Lookups == 0
            && interrupted.LegacyAttempts == 0 && originalPending == JsonSerializer.Serialize(journal.ReadRoamingWrite(owner, id))
            && journal.ReadOriginalOutcome(owner, accepted.Original) is null && sync.ReadPendingSync(owner, id) == true
            && runtime.Coordinator.CanSyncSavedRunner && runtime.Coordinator.ShouldOfferSavedRunnerSync,
            "The newer checkpoint lost ordered amendments, changed original custody, published, or became confirmed.");
        File.WriteAllBytes(Path.Combine(packet, "retained-newer-record.json"), latest);
        File.WriteAllText(Path.Combine(packet, "local.json"), JsonSerializer.Serialize(saved));
        Console.WriteLine("OBSERVATION locally amended lost response: server accepted revision 2; distinct revision 3 saved before cold lookup");
    }

    private static async Task CheckAmendedNewerRecoveryAsync(NativeRewardRuntime runtime,
        ContinuationAccountFixture account, OwnerContextStamp owner, CharacterWorkspaceId id, string packet,
        RetainedSyncInterruptedTransport interrupted)
    {
        var sync = (AndroidWorkspaceContinuationRoamingSync)runtime.Services.GetRequiredService<IDesktopWorkspaceRoamingSync>();
        var journal = new AndroidRuleEnvironmentTransferJournal(runtime.StateDirectory);
        var transport = interrupted.Confirmed!;
        Guid originalOperation = interrupted.Operation;
        var accepted = ReadRetainedSyncServerReceipt(interrupted.AcceptedPublicationDirectory!, originalOperation);
        byte[] latest = File.ReadAllBytes(Path.Combine(packet, "retained-newer-record.json"));
        var (saved, sources) = ReadRetainedSavedRunnerSources(runtime, account.Owner, owner, id);
        var known = journal.ReadRoamingBase(owner, id);
        Require(!Directory.Exists(Path.Combine(packet, "amended-sources"))
            && transport.Lookups == 1 && transport.Attempts == 0 && interrupted.Attempts == 0
            && interrupted.Lookups == 0 && interrupted.LegacyAttempts == 0
            && transport.Remote.RemoteRevision == 2 && transport.Remote.ServerToken == new string('b', 64)
            && known is { Revision: 2, Local.ContentRevision: 2, Local.SavedRevision: 2, AdoptionReceipt: null }
            && known.PublicationOperationId == originalOperation && known.Local == accepted.Original.Submitted
            && journal.ReadOriginalOutcome(owner, accepted.Original) == accepted.Outcome
            && sync.ReadPendingSync(owner, id) == false && journal.ReadRoamingWrite(owner, id) is null
            && saved.ContentRevision == 3 && saved.SavedRevision == 3
            && runtime.Coordinator.State.ContentRevision == 3 && runtime.Coordinator.State.SavedRevision == 3
            && runtime.Coordinator.State.WorkspaceId == id && account.Owner.Capture() == owner
            && sources == File.ReadAllText(Path.Combine(packet, "retained-sources.json"))
            && File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan().SequenceEqual(latest)
            && Directory.GetFiles(interrupted.AcceptedPublicationDirectory!, "*.json").Length == 1
            && runtime.Coordinator.CanSyncSavedRunner && runtime.Coordinator.ShouldOfferSavedRunnerSync
            && runtime.Coordinator.ToolbarSaveMessage?.Contains("Online save confirmed", StringComparison.Ordinal) != true
            && runtime.Coordinator.Notice?.Contains("Online save confirmed", StringComparison.Ordinal) != true
            && sync.RecoveryMessage?.Contains("newer edits are still only on this device", StringComparison.Ordinal) == true,
            "Cold recovery must only acknowledge the original: newer bytes/rules remain local and unconfirmed. " + sync.RecoveryMessage);

        // The original journal is retired, but the newer change is still pending
        // publication. One explicit Sync must send precisely that preserved document.
        transport.ExpectedLatestDocumentAuthority = RunnerSessionCoordinator.ComputeDocumentAuthoritySha256(saved.Document);
        using (var record = JsonDocument.Parse(latest))
            transport.ExpectedLatestEnvironment = record.RootElement.GetProperty("RetainedRuleSources")
                .GetProperty("CurrentEnvironment").Deserialize<WorkspaceCurrentRuleEnvironmentBinding>();
        await runtime.Coordinator.SyncSavedRunnerAsync().WaitAsync(TimeSpan.FromSeconds(100));
        Require(transport.Attempts == 1 && transport.Lookups == 1 && interrupted.Attempts == 1
            && interrupted.LegacyAttempts == 0 && interrupted.Operation != originalOperation
            && interrupted.ExpectedRevision == 2 && interrupted.ExpectedToken == new string('b', 64)
            && transport.Remote.RemoteRevision == 3 && transport.Remote.ServerToken == new string('c', 64)
            && sync.ReadPendingSync(owner, id) == false && !runtime.Coordinator.ShouldOfferSavedRunnerSync
            && runtime.Coordinator.Notice?.Contains("Online save confirmed", StringComparison.Ordinal) == true,
            "Exactly one subsequent Sync must publish the preserved latest change against the acknowledged base. " + sync.RecoveryMessage);
        var publishedBase = journal.ReadRoamingBase(owner, id);
        Require(publishedBase?.PublicationOperationId == interrupted.Operation,
            "The acknowledged successor must identify the operation that published it.");
        await runtime.Coordinator.SyncSavedRunnerAsync().WaitAsync(TimeSpan.FromSeconds(100));
        var (after, afterSources) = ReadRetainedSavedRunnerSources(runtime, account.Owner, owner, id);
        var latestBase = journal.ReadRoamingBase(owner, id);
        Require(transport.Attempts == 1 && transport.Lookups == 1 && interrupted.Attempts == 1
            && interrupted.LegacyAttempts == 0 && Directory.GetFiles(interrupted.AcceptedPublicationDirectory!, "*.json").Length == 2
            && JsonSerializer.Serialize(accepted) == JsonSerializer.Serialize(
                ReadRetainedSyncServerReceipt(interrupted.AcceptedPublicationDirectory!, originalOperation))
            && latestBase is { Revision: 3, Local.ContentRevision: 3, Local.SavedRevision: 3 }
            && latestBase == publishedBase && latestBase.PublicationOperationId == interrupted.Operation
            && latestBase.Remote == latestBase.Local
            && sync.ReadPendingSync(owner, id) == false && runtime.Coordinator.CanSyncSavedRunner
            && !runtime.Coordinator.ShouldOfferSavedRunnerSync && after.ContentRevision == 3 && after.SavedRevision == 3
            && afterSources == sources && File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan().SequenceEqual(latest),
            "Confirmed latest sync must be an exact no-op, preserving the original receipt, latest bytes and source order.");
        Require(await sync.RecordAdoptedRemoteAsync(owner, transport.Remote)
            && journal.ReadRoamingBase(owner, id) == publishedBase,
            "Recognizing the same remote copy must keep the original publication identity.");
        string replacementToken = new string('d', 64);
        Require(await sync.RecordAdoptedRemoteAsync(owner, transport.Remote with { ServerToken = replacementToken })
            && journal.ReadRoamingBase(owner, id) is { PublicationOperationId: null } replacement
            && replacement.Token == replacementToken && replacement.Revision == 3,
            "An equal document under a different server token must not inherit the prior publication identity.");
        Console.WriteLine("OBSERVATION locally amended newer edit: cold original-only lookup, unchanged revision 3, one later publication, exact no-op");
    }

    // Exercise the real retained export and lineage checks after the failed
    // offline preflight. First simulate a lost response and an uncertain lookup.
    private static async Task CheckAmendedReconnectAsync(NativeRewardRuntime runtime,
        OwnerContextStamp owner, CharacterWorkspaceId id, string packet, RetainedSyncInterruptedTransport transport,
        IOwnerBoundWorkspaceRuleEnvironmentClient rules, string statePath)
    {
        var sync = (AndroidWorkspaceContinuationRoamingSync)runtime.Services.GetRequiredService<IDesktopWorkspaceRoamingSync>();
        Require(runtime.Coordinator.CanSyncSavedRunner && runtime.Coordinator.ShouldOfferSavedRunnerSync,
            "Offline reopen did not expose the native saved-runner action.");
        // Use the real Home action for the first post-purchase upload. Supply
        // the same rule service and journal as the saved-runner transport.
        if (transport.Purchase is not null)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(RunnerSessionCoordinator).GetField("_ruleEnvironments", flags)!.SetValue(runtime.Coordinator, rules);
            typeof(RunnerSessionCoordinator).GetField("_ruleEnvironmentJournal", flags)!
                .SetValue(runtime.Coordinator, new AndroidRuleEnvironmentTransferJournal(statePath));
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                var home = new SavedRunnerSyncHomePage(runtime.Coordinator);
                var window = new Window(home);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(home, "OnAppearing"));
                try
                {
                    var section = await home.RenderSyncSectionAsync();
                    var button = section.Children.OfType<Button>().Single(b => b.AutomationId == "home-sync-saved-runner");
                    Require(button.IsEnabled && section.IsVisible, "Offline amended purchase lost its Home sync action.");
                    await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                finally
                {
                    IssuedPageLifecycle(home, "OnDisappearing");
                    window.Page = null;
                }
            });
        }
        else await runtime.Coordinator.SyncSavedRunnerAsync();
        Require(transport.Attempts == 1 && transport.Operation != Guid.Empty && transport.Owner == owner
            && transport.ExpectedRevision == 1 && transport.ExpectedToken == new string('a', 64)
            && transport.LegacyAttempts == 0 && transport.Lookups == 0
            && transport.Environment is not null && sync.ReadPendingSync(owner, id) == true
            && runtime.Coordinator.CanSyncSavedRunner && runtime.Coordinator.ShouldOfferSavedRunnerSync
            && runtime.Coordinator.Notice == PhoneStrings.SavedRunnerOnlineUnconfirmed(true)
            && sync.RecoveryMessage?.Contains("check the upload", StringComparison.OrdinalIgnoreCase) == true,
            $"Expected a single interrupted amended upload. Attempts={transport.Attempts}, archive checked={transport.Environment is not null}. "
            + sync.RecoveryMessage);

        // The native retry must look up the original operation, display its
        // unresolved outcome and keep custody without another publication.
        await runtime.Coordinator.SyncSavedRunnerAsync();
        Require(transport.Attempts == 1 && transport.LegacyAttempts == 0 && transport.Lookups == 1
            && transport.Operation == transport.CheckedOperation && transport.CheckedWorkspace == id
            && transport.CheckedOwner == owner && sync.ReadPendingSync(owner, id) == true
            && runtime.Coordinator.CanSyncSavedRunner && runtime.Coordinator.ShouldOfferSavedRunnerSync
            && runtime.Coordinator.Notice == PhoneStrings.SavedRunnerOnlineUnconfirmed(true)
            && sync.RecoveryMessage?.Contains("Online save unconfirmed", StringComparison.Ordinal) == true
            && sync.RecoveryMessage.Contains("Don’t upload it again", StringComparison.Ordinal),
            "Native retry must retain the original and display unresolved-upload guidance. " + sync.RecoveryMessage);
        byte[] record = File.ReadAllBytes(Path.Combine(packet,
            transport.Purchase is null ? "retained-record.json" : "retained-purchase-record.json"));
        using var retained = JsonDocument.Parse(record);
        var savedBinding = retained.RootElement.GetProperty("RetainedRuleSources")
            .GetProperty("CurrentEnvironment").Deserialize<WorkspaceCurrentRuleEnvironmentBinding>()!;
        Require(transport.Environment is { } sent && sent.OwnerId == owner.Owner.NormalizedValue && sent.WorkspaceId == id
            && sent.ContentRevision == (transport.Purchase?.CommittedWorkspaceRevision ?? 2)
            && sent.SavedRevision == sent.ContentRevision && sent.CaptureDigest == savedBinding.CaptureDigest
            && sent.EffectivePolicyDigest == savedBinding.EffectivePolicyDigest
            && sent.ExecutionProfileFingerprint == savedBinding.ExecutionProfileFingerprint
            && JsonSerializer.Serialize(sent.OrderedCustomSources) == JsonSerializer.Serialize(savedBinding.OrderedCustomSources)
            && JsonSerializer.Serialize(sent.RequiredAssets) == JsonSerializer.Serialize(savedBinding.RequiredAssets)
            && File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan().SequenceEqual(record),
            "The reconnect changed the saved runner or omitted its original rule inputs.");
        Console.WriteLine("OBSERVATION amended coordinator reconnect: retained export verified, interrupted original checked without replay, recovery guidance visible");
    }

    private static async Task CheckAmendedConfirmedReturnAsync(NativeRewardRuntime runtime,
        ContinuationAccountFixture account, OwnerContextStamp owner, CharacterWorkspaceId id, string packet,
        RetainedSyncInterruptedTransport interrupted)
    {
        var transport = new RetainedSyncConfirmedTransport(account, interrupted, runtime.StateDirectory,
            (await account.Transport.ListContinuationsAsync(owner)).Single());
        interrupted.Confirmed = transport;
        var sync = (AndroidWorkspaceContinuationRoamingSync)runtime.Services.GetRequiredService<IDesktopWorkspaceRoamingSync>();
        bool StillSelected(long revision) => account.Owner.Capture() == owner
            && runtime.Coordinator.State.WorkspaceId == id && runtime.Coordinator.State.ContentRevision == revision
            && runtime.Coordinator.State.SavedRevision == revision;
        await runtime.Coordinator.SyncSavedRunnerAsync();
        Require(StillSelected(interrupted.Purchase?.CommittedWorkspaceRevision ?? 2)
            && transport.Remote.RemoteRevision == 2 && transport.Remote.ServerToken == new string('b', 64)
            && transport.Attempts == 0 && transport.Lookups == 1 && interrupted.Attempts == 0 && interrupted.Lookups == 1
            && sync.ReadPendingSync(owner, id) == false
            && runtime.Coordinator.CanSyncSavedRunner && !runtime.Coordinator.ShouldOfferSavedRunnerSync
            && runtime.Coordinator.Notice?.Contains("Online save confirmed", StringComparison.Ordinal) == true
            && runtime.Coordinator.ToolbarSaveMessage is null
            && File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan()
                .SequenceEqual(File.ReadAllBytes(Path.Combine(packet,
                    interrupted.Purchase is null ? "retained-record.json" : "retained-purchase-record.json"))),
            "The exact original receipt did not advance the base without replay or local changes. " + sync.RecoveryMessage);
        if (interrupted.Purchase is { } purchase)
        {
            RequireRetainedSavedRunnerPurchase(runtime, account.Owner, owner, id, packet, purchase);
            await runtime.Coordinator.SyncSavedRunnerAsync();
            Require(transport.Attempts == 0 && transport.Lookups == 1 && interrupted.Attempts == 0
                && interrupted.LegacyAttempts == 0 && interrupted.Lookups == 1
                && sync.ReadPendingSync(owner, id) == false && !runtime.Coordinator.ShouldOfferSavedRunnerSync
                && File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan()
                    .SequenceEqual(File.ReadAllBytes(Path.Combine(packet, "retained-purchase-record.json"))),
                "Confirmed purchase sync replayed the original or changed the durable purchase.");
            Console.WriteLine("OBSERVATION amended native purchase: cold original confirmed without replay; 80 charged once, owned gear and revision 3 retained");
            return;
        }

        int requests = account.ContinuationRequests;
        var persistence = (IOwnerBoundWorkspacePersistencePresenter)runtime.Presenter;
        var profile = runtime.Coordinator.State.Profile!;
        // Metadata and checkpoint each have their own post-commit sync callback.
        // Defer both as the native toolbar does for Save, then invoke native Sync.
        bool SameRunner() => account.Owner.Capture() == owner && runtime.Coordinator.State.WorkspaceId == id;
        using (sync.ObserveSave(owner, id, 3, SameRunner, deferUntilSaved: true))
        {
            var edited = await persistence.UpdateMetadataAsync(owner, id, 2,
                new UpdateWorkspaceMetadata(profile.Name, profile.Alias, "Later confirmed modification")
                { GameNotes = "Later confirmed game notes", GroupNotes = "Later confirmed group notes" }, default);
            Require(edited.Success && edited.Value is { ContentRevision: 3, SavedRevision: 2 },
                "The independent owner-bound metadata edit did not create the next dirty revision.");
        }
        Require(account.ContinuationRequests == requests, "The later metadata edit entered the original account transport.");
        using (sync.ObserveSave(owner, id, 3, SameRunner, deferUntilSaved: true))
        {
            var observed = await persistence.ObserveSaveAsync(owner, id, 3, default);
            Require(observed.CanonicalResult is { Success: true, Value: { ContentRevision: 3, SavedRevision: 3 } receipt }
                && receipt.Id == id && !string.IsNullOrEmpty(receipt.ReceiptId), "The later owner-bound Save failed.");
        }
        Require(account.ContinuationRequests == requests, "The later checkpoint entered the original account transport.");
        Require(await persistence.RefreshLocalSaveViewAsync(owner, id, 3, default) && StillSelected(3),
            "The local refresh did not retain the owner and selected revision.");
        Require(account.ContinuationRequests == requests, "Local refresh unexpectedly entered transport.");
        var (saved, sources) = ReadRetainedSavedRunnerSources(runtime, account.Owner, owner, id);
        Require(saved.ContentRevision == 3 && saved.SavedRevision == 3, "The later revision was not durable.");
        Require(sources == File.ReadAllText(Path.Combine(packet, "retained-sources.json")),
            "The later local Save lost its retained amendments.");
        byte[] record = File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id));
        await runtime.Coordinator.SyncSavedRunnerAsync();
        Require(transport.Attempts == 1
            && transport.Lookups == 1 && transport.Remote.RemoteRevision == 3
            && transport.Remote.ServerToken == new string('c', 64) && interrupted.Attempts == 1
            && interrupted.ExpectedRevision == 2 && interrupted.ExpectedToken == new string('b', 64)
            && sync.ReadPendingSync(owner, id) == false
            && runtime.Coordinator.CanSyncSavedRunner && !runtime.Coordinator.ShouldOfferSavedRunnerSync
            && runtime.Coordinator.Notice?.Contains("Online save confirmed", StringComparison.Ordinal) == true,
            "The later saved edit conflicted or failed to use the acknowledged CAS base. " + sync.RecoveryMessage);
        await runtime.Coordinator.SyncSavedRunnerAsync();
        Require(transport.Attempts == 1 && transport.Lookups == 1 && interrupted.LegacyAttempts == 0
            && sync.ReadPendingSync(owner, id) == false
            && runtime.Coordinator.CanSyncSavedRunner && !runtime.Coordinator.ShouldOfferSavedRunnerSync
            && runtime.Coordinator.Notice?.Contains("Online save confirmed", StringComparison.Ordinal) == true
            && File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan().SequenceEqual(record),
            "Confirmed retained sync replayed a write, lost custody, or changed the local runner.");
        Console.WriteLine("OBSERVATION amended coordinator return: cold original confirmed, later metadata/save published with acknowledged CAS, exact no-op");
    }

    private sealed record RetainedSyncServerReceipt(
        AndroidRuleEnvironmentTransferJournal.OriginalPublication Original,
        AndroidRuleEnvironmentTransferJournal.OriginalPublicationOutcome Outcome);

    private static RetainedSyncServerReceipt ReadRetainedSyncServerReceipt(string directory, Guid operation)
    {
        var accepted = JsonSerializer.Deserialize<RetainedSyncServerReceipt>(
            File.ReadAllText(Path.Combine(directory, operation.ToString("N") + ".json")))
            ?? throw new InvalidDataException("Missing synthetic server acceptance.");
        Require(accepted.Original.OperationId == operation && accepted.Outcome.Status == "committed"
            && accepted.Outcome.RequestDigest == accepted.Original.Digest
            && accepted.Outcome.Revision == accepted.Original.ExpectedRevision + 1
            && accepted.Outcome.Token == new string(accepted.Original.ExpectedRevision == 1 ? 'b' : 'c', 64)
            && accepted.Original.Submitted.Environment is not null,
            "The server receipt must bind the exact original amended request and next CAS.");
        return accepted;
    }

    private static AndroidWorkspaceContinuationItem RetainedSyncAcceptedRemote(
        AndroidWorkspaceContinuationItem initial, RetainedSyncInterruptedTransport interrupted)
    {
        if (interrupted.AcceptedPublicationDirectory is null) return initial;
        var accepted = ReadRetainedSyncServerReceipt(interrupted.AcceptedPublicationDirectory, interrupted.Operation);
        Require(accepted.Original.Owner == interrupted.Owner?.Owner.NormalizedValue
            && accepted.Original.Workspace == initial.Character.WorkspaceId
            && accepted.Original.ExpectedRevision == initial.RemoteRevision && accepted.Original.ExpectedToken == initial.ServerToken,
            "The synthetic accepted remote is not the original runner's successor.");
        return initial with { Continuation = null, RemoteRevision = accepted.Outcome.Revision,
            ServerToken = accepted.Outcome.Token, RuleEnvironment = accepted.Original.Submitted.Environment };
    }

    // Synthetic server boundary only. Use the production journal's exact original
    // and receipt validation; roaming itself must persist/advance/retire its base.
    private sealed class RetainedSyncConfirmedTransport(ContinuationAccountFixture account,
        RetainedSyncInterruptedTransport interrupted, string stateDirectory, AndroidWorkspaceContinuationItem initial)
        : IAndroidWorkspaceContinuationTransport
    {
        private readonly Guid _original = interrupted.Operation;
        private readonly OwnerContextStamp? _owner = interrupted.Owner;
        private readonly WorkspaceCurrentRuleEnvironmentBinding _sources = interrupted.Environment!;
        private readonly AndroidRuleEnvironmentTransferJournal _journal = new(stateDirectory);
        internal AndroidWorkspaceContinuationItem Remote = RetainedSyncAcceptedRemote(initial, interrupted);
        internal int Attempts, Lookups;
        internal string? ExpectedLatestDocumentAuthority;
        internal WorkspaceCurrentRuleEnvironmentBinding? ExpectedLatestEnvironment;

        public Task<IReadOnlyList<AndroidWorkspaceContinuationItem>> ListContinuationsAsync(
            OwnerContextStamp owner, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Require(owner == _owner && account.Owner.Capture() == owner, "Retained roster changed owner.");
            return Task.FromResult<IReadOnlyList<AndroidWorkspaceContinuationItem>>([Remote]);
        }

        public Task<AndroidWorkspaceContinuationWriteResult> RecoverOriginalContinuationAsync(
            OwnerContextStamp owner, CharacterWorkspaceId id, Guid operation, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Require(++Lookups == 1 && Attempts == 0 && operation == _original
                && id.Value == initial.Character.WorkspaceId, "Confirmation did not look up the exact interrupted original.");
            return Task.FromResult(Confirm(owner, id, operation, 1, new string('a', 64)));
        }

        public async Task<AndroidWorkspaceContinuationWriteResult> PublishOriginalContinuationAsync(
            OwnerContextStamp owner, Guid operation, WorkspaceContinuationExport continuation,
            WorkspaceRuleEnvironmentTransfer? transfer, ReadOnlyMemory<byte> bytes,
            long expectedRevision, string? expectedToken, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Require(owner == _owner && account.Owner.Capture() == owner
                && ++Attempts == 1 && Lookups == 1 && operation != Guid.Empty && operation != _original
                && expectedRevision == 2 && expectedToken == new string('b', 64), "Later upload reused an operation or stale CAS.");
            // Reuse the existing archive import/digest guards, including rejection
            // of a plain upload. Exact asset digests/order retain the applied 80-nuyen amendments.
            await interrupted.CaptureInterruptedPublicationAsync(owner, operation, continuation, transfer, bytes,
                expectedRevision, expectedToken, ct);
            var sent = interrupted.Environment!;
            var xml = XElement.Parse(continuation.Snapshot.Workspace.Document.Content);
            bool newerBeforeRecovery = interrupted.AcceptedPublicationDirectory is not null;
            Require(owner == _owner && account.Owner.Capture() == owner
                && continuation.Snapshot.OwnerId == owner.Owner.NormalizedValue
                && continuation.Snapshot.Workspace.Id.Value == initial.Character.WorkspaceId
                && sent.OwnerId == _sources.OwnerId && sent.WorkspaceId == _sources.WorkspaceId
                && sent.ContentRevision == 3 && sent.SavedRevision == 3
                && sent.EffectivePolicyDigest == _sources.EffectivePolicyDigest
                && sent.ExecutionProfileFingerprint == _sources.ExecutionProfileFingerprint
                && JsonSerializer.Serialize(sent.OrderedCustomSources) == JsonSerializer.Serialize(_sources.OrderedCustomSources)
                && JsonSerializer.Serialize(sent.RequiredAssets) == JsonSerializer.Serialize(_sources.RequiredAssets)
                && xml.Element("nuyen")?.Value == "1000"
                && xml.Element("notes")?.Value == (newerBeforeRecovery ? "Newer before recovery modification" : "Later confirmed modification")
                && xml.Element("gamenotes")?.Value == (newerBeforeRecovery ? "Newer before recovery game notes" : "Later confirmed game notes")
                && xml.Element("groupnotes")?.Value == (newerBeforeRecovery ? "Newer before recovery group notes" : "Later confirmed group notes"),
                "The later exported archive lost its owner, revision, actual amendments or independent metadata edit.");
            if (newerBeforeRecovery)
                Require(ExpectedLatestDocumentAuthority is not null && ExpectedLatestEnvironment is not null
                    && RunnerSessionCoordinator.ComputeDocumentAuthoritySha256(continuation.Snapshot.Workspace.Document)
                        == ExpectedLatestDocumentAuthority
                    && JsonSerializer.Serialize(sent) == JsonSerializer.Serialize(ExpectedLatestEnvironment),
                    "The subsequent publication must carry the preserved latest document and complete ordered rule binding.");
            return Confirm(owner, continuation.Snapshot.Workspace.Id, operation, expectedRevision, expectedToken!);
        }

        private AndroidWorkspaceContinuationWriteResult Confirm(OwnerContextStamp owner, CharacterWorkspaceId id,
            Guid operation, long expectedRevision, string expectedToken)
        {
            Require(account.Owner.Capture() == owner && owner == _owner, "Synthetic confirmation changed owner.");
            using var writer = _journal.Enter();
            var original = _journal.ReadOriginalPublication(owner, id, operation)
                ?? throw new InvalidDataException("The attempted upload was not retained.");
            Require(_journal.OriginalWasDispatched(owner, operation)
                && original.ExpectedRevision == expectedRevision && original.ExpectedToken == expectedToken
                && original.Submitted.Environment is not null && _journal.ReadOriginalOutcome(owner, original) is null,
                "Expected one outstanding request with an exact remote predecessor.");
            string token = new string(expectedRevision == 1 ? 'b' : 'c', 64);
            var outcome = new AndroidRuleEnvironmentTransferJournal.OriginalPublicationOutcome(
                original.Digest, "committed", expectedRevision + 1, token, null);
            if (interrupted.AcceptedPublicationDirectory is { } directory)
            {
                // This was durably accepted at dispatch, before the lost response
                // and before the independent edit. Recovery only reads that fact.
                var accepted = ReadRetainedSyncServerReceipt(directory, operation);
                Require(JsonSerializer.Serialize(accepted.Original) == JsonSerializer.Serialize(original)
                    && accepted.Outcome == outcome, "Lookup substituted today's request for the accepted original.");
                outcome = accepted.Outcome;
            }
            bool alreadyAccepted = interrupted.AcceptedPublicationDirectory is not null && operation == _original;
            Require(Remote.RemoteRevision == (alreadyAccepted ? outcome.Revision : expectedRevision)
                && Remote.ServerToken == (alreadyAccepted ? outcome.Token : expectedToken),
                "Synthetic confirmation changed the original or successor remote CAS.");
            _journal.RecordOriginalOutcome(owner, original, outcome);
            Remote = Remote with { Continuation = null, RemoteRevision = expectedRevision + 1, ServerToken = token,
                RuleEnvironment = original.Submitted.Environment };
            return new(AndroidWorkspaceContinuationWriteOutcome.Applied, expectedRevision + 1, token, OriginalOperationId: operation);
        }

        public Task<AndroidWorkspaceContinuationWriteResult> UpsertContinuationAsync(OwnerContextStamp owner,
            WorkspaceContinuationExport continuation, long expectedRevision, string? expectedToken, CancellationToken ct = default)
            => interrupted.UpsertContinuationAsync(owner, continuation, expectedRevision, expectedToken, ct);
    }

    private sealed class RetainedSyncInterruptedTransport(IAndroidWorkspaceContinuationTransport roster,
        ICharacterFileQueries queries, string stateDirectory) : IAndroidWorkspaceContinuationTransport
    {
        private readonly AndroidRuleEnvironmentTransferJournal _journal = new(stateDirectory);
        internal int Attempts, LegacyAttempts;
        internal int Lookups;
        internal Guid CheckedOperation;
        internal CharacterWorkspaceId CheckedWorkspace;
        internal OwnerContextStamp? CheckedOwner;
        internal OwnerContextStamp? Owner;
        internal Guid Operation;
        internal long ExpectedRevision;
        internal string? ExpectedToken;
        internal WorkspaceCurrentRuleEnvironmentBinding? Environment;
        internal CharacterCareerGearPurchaseReceipt? Purchase;
        internal RetainedSyncConfirmedTransport? Confirmed;
        internal string? AcceptedPublicationDirectory;

        public Task<IReadOnlyList<AndroidWorkspaceContinuationItem>> ListContinuationsAsync(
            OwnerContextStamp originalOwner, CancellationToken cancellationToken = default)
            => (Confirmed as IAndroidWorkspaceContinuationTransport ?? roster).ListContinuationsAsync(originalOwner, cancellationToken);

        public Task<AndroidWorkspaceContinuationWriteResult> PublishOriginalContinuationAsync(
            OwnerContextStamp owner, Guid operationId, WorkspaceContinuationExport continuation,
            WorkspaceRuleEnvironmentTransfer? transfer, ReadOnlyMemory<byte> bytes,
            long expectedRemoteRevision, string? expectedServerToken, CancellationToken ct = default)
            => Confirmed is { } confirmed
                ? confirmed.PublishOriginalContinuationAsync(owner, operationId, continuation, transfer, bytes,
                    expectedRemoteRevision, expectedServerToken, ct)
                : CaptureInterruptedPublicationAsync(owner, operationId, continuation, transfer, bytes,
                    expectedRemoteRevision, expectedServerToken, ct);

        internal Task<AndroidWorkspaceContinuationWriteResult> CaptureInterruptedPublicationAsync(
            OwnerContextStamp owner, Guid operationId, WorkspaceContinuationExport continuation,
            WorkspaceRuleEnvironmentTransfer? transfer, ReadOnlyMemory<byte> bytes,
            long expectedRemoteRevision, string? expectedServerToken, CancellationToken ct = default)
        {
            Attempts++;
            Owner = owner;
            Operation = operationId;
            ExpectedRevision = expectedRemoteRevision;
            ExpectedToken = expectedServerToken;
            if (transfer is null || !transfer.MatchesBytes(bytes.Span)
                || !transfer.IsValid(owner.Owner.NormalizedValue, continuation.Snapshot.Workspace.Id.Value, continuation.SnapshotDigest))
                throw new InvalidDataException("Missing or mismatched private rule archive.");
            var closure = WorkspacePrivateRuleSourceClosure.Import(bytes, transfer.Binding,
                WorkspacePrivateRuleSourceClosureBinding.MaximumBytes, queries, ct);
            if (closure.ExportContinuation().SnapshotDigest != continuation.SnapshotDigest)
                throw new InvalidDataException("The private archive belongs to a different continuation.");
            Environment = closure.InspectCurrentEnvironment();
            if (Purchase is { } purchase)
            {
                Require(Environment.ContentRevision == purchase.CommittedWorkspaceRevision
                    && Environment.SavedRevision == purchase.CommittedWorkspaceRevision,
                    "The interrupted archive omitted the actual purchase revision.");
                RequireRetainedPurchasedGear(continuation.Snapshot.Workspace.Document.Content, purchase);
            }
            // The synthetic server may lose the response, but the client must
            // already have durable custody of the exact request before sending.
            using var writer = _journal.Enter();
            var id = continuation.Snapshot.Workspace.Id;
            var intent = _journal.ReadPreparation(owner, id, operationId)
                ?? throw new InvalidDataException("Missing prepared upload.");
            var row = JsonNode.Parse(intent.ProjectionJson)!.AsObject();
            row["installationId"] = "synthetic-retained-sync";
            var original = _journal.CaptureOriginalPublication(owner, id, operationId,
                intent.Submitted, expectedRemoteRevision, expectedServerToken, row.ToJsonString());
            Require(original.Submitted.Environment == transfer && original.Submitted.Digest == continuation.SnapshotDigest,
                "Prepared and transmitted rule archives differ.");
            _journal.MarkOriginalDispatch(owner, original);
            _journal.PinOriginalRequestDigest(owner, original, original.Digest);
            if (AcceptedPublicationDirectory is { } directory)
            {
                // Server state lives outside device custody. A duplicate original
                // fails CreateNew; losing the response never seeds a client receipt.
                Directory.CreateDirectory(directory);
                using var receipt = new FileStream(Path.Combine(directory, operationId.ToString("N") + ".json"),
                    FileMode.CreateNew, FileAccess.Write, FileShare.None);
                JsonSerializer.Serialize(receipt, new RetainedSyncServerReceipt(original,
                    new(original.Digest, "committed", expectedRemoteRevision + 1,
                        new string(expectedRemoteRevision == 1 ? 'b' : 'c', 64), null)));
                receipt.Flush(flushToDisk: true);
            }
            return Task.FromResult(new AndroidWorkspaceContinuationWriteResult(
                AndroidWorkspaceContinuationWriteOutcome.Unavailable, OriginalOperationId: operationId,
                UnknownRemoteOutcome: true));
        }

        public Task<AndroidWorkspaceContinuationWriteResult> RecoverOriginalContinuationAsync(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId, Guid operationId, CancellationToken ct = default)
        {
            if (Confirmed is { } confirmed)
                return confirmed.RecoverOriginalContinuationAsync(owner, workspaceId, operationId, ct);
            Lookups++;
            CheckedOperation = operationId;
            CheckedWorkspace = workspaceId;
            CheckedOwner = owner;
            return Task.FromResult(new AndroidWorkspaceContinuationWriteResult(
                AndroidWorkspaceContinuationWriteOutcome.Unavailable, OriginalOperationId: operationId,
                UnknownRemoteOutcome: true));
        }

        public Task<AndroidWorkspaceContinuationWriteResult> UpsertContinuationAsync(
            OwnerContextStamp originalOwner, WorkspaceContinuationExport continuation,
            long expectedRemoteRevision, string? expectedServerToken, CancellationToken cancellationToken = default)
        {
            LegacyAttempts++;
            throw new InvalidOperationException("An amended runner must never fall back to a plain upload.");
        }
    }

    private static (string Sources, string Xml) PrepareAmendedSyncImport(string packet, string finalized,
        bool lifestyleAmendments = false)
    {
        string fixtures = Path.Combine(AppContext.BaseDirectory, "sync-inputs");
        string baseline = Chummer.Tests.AppliedAmendFixtureData.RequireBaseSources(Path.Combine(fixtures, "base"));
        string amend = Chummer.Tests.AppliedAmendFixtureData.RequireFixture(Path.Combine(fixtures, "amend"));
        string sources = Path.Combine(packet, "amended-sources");
        Require(!Directory.Exists(sources), "Expected an empty private source directory.");
        CopyXml(baseline, "data");
        CopyXml(baseline, "lang");
        CopyXml(Path.Combine(amend, "initialize"), "data");
        CopyXml(Path.Combine(amend, "amended"), "customdata");

        if (lifestyleAmendments)
        {
            // Only the private synthetic copy changes, before sender admission.
            // Keep the stock identity and existing gear overlays; order must yield
            // 400 nuyen, while reversing First and Second would yield 300.
            var squatter = XElement.Load(Path.Combine(sources, "data", "lifestyles.xml"))
                .Element("lifestyles")!.Elements("lifestyle")
                .Single(row => row.Element("name")?.Value == "Squatter");
            Require(squatter.Element("cost")?.Value == "500"
                && Guid.TryParse(squatter.Element("id")?.Value, out var squatterId) && squatterId != Guid.Empty,
                "The lifestyle fixture requires the real stock 500-nuyen Squatter identity.");
            foreach (var (directory, cost) in new[] { ("First", 300), ("Second", 400) })
            {
                string path = Path.Combine(sources, "customdata", directory, "amend_lifestyles.xml");
                Require(Directory.Exists(Path.GetDirectoryName(path)!) && !File.Exists(path),
                    "Expected an existing ordered overlay without a lifestyle amendment.");
                new XElement("chummer", new XElement("lifestyles", new XElement("lifestyle",
                    new XElement(squatter.Element("id")!),
                    new XElement("cost", new XAttribute("amendoperation", "replace"), cost))))
                    .Save(path);
            }
        }

        // This is synthetic import XML, before any admission or local history.
        // Select the real ordered overlays. Reversing them would yield 50 instead of 80.
        var character = XElement.Parse(finalized);
        character.SetElementValue("nuyen", "1000");
        character.Elements("customdatadirectorynames").Remove();
        character.Add(new XElement("customdatadirectorynames",
            new[] { "Seed9967", "First", "Second" }.Select(name => new XElement("directoryname", name))));
        return (sources, character.ToString(SaveOptions.DisableFormatting));

        void CopyXml(string from, string folder)
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(from, folder), "*.xml", SearchOption.AllDirectories))
            {
                string to = Path.Combine(sources, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to, overwrite: true);
                File.SetAttributes(to, FileAttributes.Normal);
            }
        }
    }

    private static string RetainedSavedRunnerPath(string statePath, CharacterWorkspaceId id)
        => Directory.EnumerateFiles(statePath, id.Value + ".json", SearchOption.AllDirectories)
            .Single(path => Path.GetFileName(Path.GetDirectoryName(path)) == "workspaces");

    private static (WorkspaceStoredDocument Saved, string Sources) ReadRetainedSavedRunnerSources(
        NativeRewardRuntime runtime, IOwnerContextLeaseAccessor owners,
        OwnerContextStamp owner, CharacterWorkspaceId id)
    {
        Require(!new FileWorkspaceStore(runtime.StateDirectory).Get(owner.Owner, id).Success,
            "The retained fixture unexpectedly admits an ordinary ambient document read.");
        var saved = ((FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>())
            .WithCurrentRuleEnvironment(owners, owner, id, (document, sources) =>
            {
                // Ask the production shopping rules for the cost. An ambient
                // fallback, lost overlay, or source reordering cannot pass this.
                var item = Guid.Parse("22222222-2222-2222-2222-222222222222");
                Require(CharacterCareerGearPurchaseTransaction.TryRead(owner.Owner, document, item, sources,
                    CharacterCareerGearPurchaseTransaction.Hash("android-retained-offline-shop"),
                    out var snapshot, out string error), error);
                var request = new CharacterCareerGearPurchaseRequest(id, Guid.NewGuid(), item, 0, 1m,
                    new DateTime(2026, 11, 23, 12, 0, 0, DateTimeKind.Unspecified));
                Require(CharacterCareerGearPurchaseTransaction.TryPreview(snapshot!, request, out var preview, out error), error);
                Require(preview!.Quote.TotalCost == 80m, "The retained amended item must still cost 80 nuyen.");
                return document;
            });
        using var record = JsonDocument.Parse(File.ReadAllText(RetainedSavedRunnerPath(runtime.StateDirectory, id)));
        var manifest = record.RootElement.GetProperty("RetainedRuleSources");
        var binding = manifest.GetProperty("CurrentEnvironment").Deserialize<WorkspaceCurrentRuleEnvironmentBinding>()!;
        Require(manifest.GetProperty("OwnerId").GetString() == owner.Owner.NormalizedValue
            && manifest.GetProperty("WorkspaceId").GetString() == id.Value
            && binding.OwnerId == owner.Owner.NormalizedValue && binding.WorkspaceId == id
            && binding.ContentRevision == saved.ContentRevision && binding.SavedRevision == saved.SavedRevision
            && !string.IsNullOrEmpty(binding.CaptureDigest) && !string.IsNullOrEmpty(binding.ExecutionProfileFingerprint)
            && binding.RequiredAssets.Count > 0 && binding.OrderedCustomSources.Count >= 7,
            "Expected the original owner, saved revision, seed and six ordered overlay contributions.");
        // A metadata edit recaptures the changed character. Compare original
        // source identities here; the full post-save binding is compared at reopen.
        return (saved, JsonSerializer.Serialize(new { binding.EffectivePolicyDigest,
            binding.ChosenRuleProfileId, binding.CompatibilityProfile, binding.CompatibilityDefinitionFingerprint,
            binding.ResolverSemantics, binding.SourceOrder, binding.RequiredPackageSetDigest, binding.RequiredRulePacks,
            binding.RequiredAssets, binding.OrderedCustomSources, binding.RetainedSettingsFile,
            binding.ExecutionProfile, binding.ExecutionProfileFingerprint }));
    }

    private static async Task<CharacterCareerGearPurchaseReceipt> PurchaseRetainedSavedRunnerGearAsync(
        NativeRewardRuntime runtime, IOwnerContextLeaseAccessor owners, OwnerContextStamp owner,
        CharacterWorkspaceId id, string packet)
    {
        var coordinator = runtime.Coordinator;
        Require(coordinator.CanEnterCareerGearPurchase, "The cold retained Career runner cannot enter native Buy gear.");
        var entry = coordinator.CaptureCareerSocialEntry()
            ?? throw new InvalidOperationException("The cold retained Career runner has no native commerce entry.");
        bool Current() => owners.Capture() == owner && coordinator.State.WorkspaceId == id;
        var screen = await coordinator.LoadCareerGearPurchaseAsync(entry, Current, default)
            ?? throw new InvalidOperationException("Native retained gear catalog loading returned no screen.");
        Require(screen.Pending is null && screen.CatalogResult is
            { Outcome: CharacterCareerGearPurchaseOutcome.Available, Blockers.Count: 0, Catalog: not null },
            $"Native retained gear catalog unavailable: {screen.CatalogResult?.Outcome}; {JsonSerializer.Serialize(screen.CatalogResult?.Blockers)}");
        var sourceId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var row = screen.CatalogResult!.Catalog!.Rows.SingleOrDefault(candidate => candidate.SourceId == sourceId);
        Require(row is not null && coordinator.SelectCareerGearPurchase(screen, row)
            && coordinator.ConfigureCareerGearPurchase(screen, 0, "1", "0", false),
            $"The amended native gear row cannot be selected: {JsonSerializer.Serialize(row?.Blockers)}");
        var quoted = await coordinator.PreviewCareerGearPurchaseAsync(screen, Current, default);
        var review = quoted.Review
            ?? throw new InvalidOperationException("Native retained gear preview blocked: " + quoted.Blocker);
        Require(review.Preview.Quote.TotalCost == 80m && review.Preview.Quote.NuyenBefore == 1000m
            && review.Preview.Quote.NuyenAfter == 920m && review.Preview.Command.Request.Quantity == 1m
            && !review.Preview.Command.ExplicitlyConfirmed,
            "Native Buy gear did not quote the ordered retained amendments at 80 instead of 50.");
        RequireRetainedSavedRunnerEdit(runtime, owners, owner, id, packet);
        Require(File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan()
            .SequenceEqual(File.ReadAllBytes(Path.Combine(packet, "retained-record.json"))),
            "Loading or reviewing native gear changed the saved runner before confirmation.");
        var before = ReadRetainedSavedRunnerSources(runtime, owners, owner, id).Saved;
        Require(XElement.Parse(before.Document.Content).Element("gears")?.Elements("gear")
            .Any(gear => (string?)gear.Element("sourceid") == sourceId.ToString("D")) != true,
            "The amended purchase fixture already owns this item.");

        // Queue the repeated native confirmation against the same issued review.
        // Only the coordinator may dispatch the actual production commit.
        var confirmation = coordinator.ConfirmCareerGearPurchaseAsync(review, Current, default);
        var duplicate = coordinator.ConfirmCareerGearPurchaseAsync(review, Current, default);
        var result = await confirmation;
        Require(await duplicate is null, "A repeated native confirmation dispatched the purchase again.");
        Require(result is { Status: CareerGearPurchaseStatus.Saved, Receipt: not null },
            $"Native retained gear confirmation did not resolve Saved: {result?.Status}; {coordinator.Notice}");
        var receipt = result!.Receipt!;
        Require(receipt.Command == (review.Preview.Command with { ExplicitlyConfirmed = true })
            && receipt.CommittedWorkspaceRevision == before.ContentRevision + 1,
            "The native purchase receipt is not the exact confirmed command and next actual revision.");
        RequireRetainedSavedRunnerPurchase(runtime, owners, owner, id, packet, receipt);
        return receipt;
    }

    private static void RequireRetainedSavedRunnerPurchase(NativeRewardRuntime runtime, IOwnerContextLeaseAccessor owners,
        OwnerContextStamp owner, CharacterWorkspaceId id, string packet, CharacterCareerGearPurchaseReceipt receipt)
    {
        byte[] record = File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id));
        var (saved, sources) = ReadRetainedSavedRunnerSources(runtime, owners, owner, id);
        Require(sources == File.ReadAllText(Path.Combine(packet, "retained-sources.json"))
            && receipt.CommittedWorkspaceRevision == 3 && saved.ContentRevision == 3 && saved.SavedRevision == 3
            && runtime.Coordinator.State.WorkspaceId == id
            && runtime.Coordinator.State.ContentRevision == 3 && runtime.Coordinator.State.SavedRevision == 3,
            "The actual native purchase lost its saved revision or original ordered retained sources.");
        RequireRetainedPurchasedGear(saved.Document.Content, receipt);
        var purchases = (WorkspaceCharacterCareerGearPurchaseService)runtime.Services
            .GetRequiredService<ICharacterCareerGearPurchaseService>();
        var lookup = purchases.RunWithOwnerLease(owners, owner, current => current.Lookup(owner.Owner, id,
            receipt.Command.Request.OperationId, receipt.CommandDigest));
        Require(lookup.Outcome is CharacterCareerGearPurchaseOutcome.Applied or CharacterCareerGearPurchaseOutcome.Replayed
            && lookup.Receipt is not null && CharacterCareerGearPurchaseTransaction.IsCoherent(lookup.Receipt)
            && JsonSerializer.Serialize(lookup.Receipt) == JsonSerializer.Serialize(receipt)
            && new CareerGearPurchaseJournal(Path.Combine(runtime.StateDirectory, "career-gear-purchases")).Read(owner, id) is null
            && File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan().SequenceEqual(record),
            "Durable native purchase lookup lost the exact receipt, left pending custody or changed the runner.");
    }

    private static void RequireRetainedPurchasedGear(string content, CharacterCareerGearPurchaseReceipt receipt)
    {
        var xml = XElement.Parse(content);
        var sourceId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var owned = xml.Element("gears")?.Elements("gear")
            .Where(gear => (string?)gear.Element("sourceid") == sourceId.ToString("D")).ToArray() ?? [];
        Require(receipt.Quote.Source.SourceId == sourceId
            && receipt.Command.Request.Quantity == 1m && receipt.Command.ExplicitlyConfirmed
            && receipt.Quote.TotalCost == 80m && receipt.Quote.NuyenBefore == 1000m && receipt.Quote.NuyenAfter == 920m
            && (decimal?)xml.Element("nuyen") == 920m && owned.Length == 1
            && (string?)owned[0].Element("guid") == receipt.Quote.GearId.ToString("D")
            && XNode.DeepEquals(owned[0], XElement.Parse(receipt.Quote.GearXml))
            && xml.Element("customdatadirectorynames")?.Elements("directoryname").Select(item => item.Value)
                .SequenceEqual(new[] { "Seed9967", "First", "Second" }) == true
            && xml.Element("notes")?.Value == "Offline original modification"
            && xml.Element("gamenotes")?.Value == "Offline retained game notes"
            && xml.Element("groupnotes")?.Value == "Offline retained group notes",
            "The persisted purchase must contain exactly one quoted gear copy, charge exactly 80, and preserve the retained runner.");
    }

    private static void RequireRetainedSavedRunnerEdit(NativeRewardRuntime runtime, IOwnerContextLeaseAccessor owners,
        OwnerContextStamp owner, CharacterWorkspaceId id, string packet)
    {
        var (saved, sources) = ReadRetainedSavedRunnerSources(runtime, owners, owner, id);
        Require(sources == File.ReadAllText(Path.Combine(packet, "retained-sources.json")),
            "Offline edit/save or process restart replaced the captured SR5 source identities.");
        var xml = XElement.Parse(saved.Document.Content);
        Require(saved.ContentRevision == 2 && saved.SavedRevision == 2
            && runtime.Coordinator.State.WorkspaceId == id
            && runtime.Coordinator.State.ContentRevision == 2 && runtime.Coordinator.State.SavedRevision == 2
            && xml.Element("nuyen")?.Value == "1000"
            && xml.Element("customdatadirectorynames")?.Elements("directoryname").Select(item => item.Value)
                .SequenceEqual(new[] { "Seed9967", "First", "Second" }) == true
            && xml.Element("notes")?.Value == "Offline original modification"
            && xml.Element("gamenotes")?.Value == "Offline retained game notes"
            && xml.Element("groupnotes")?.Value == "Offline retained group notes",
            "The admitted retained runner lost the native notes edit or exact durable revision on reopen.");
    }
}
