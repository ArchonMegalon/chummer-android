using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Platform;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Desktop.Runtime;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;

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
        if (Environment.GetEnvironmentVariable("CHUMMER_SAVED_REOPEN_ONLY") != "1")
        {
            foreach (string scenario in new[] { "complete", "two-ordinary-saves", "new-edit", "new-save", "workspace", "owner", "owner-aba",
            "cancel", "cancel-transfer", "offline", "unknown" })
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
        bool recoveryOffline = scenario == "unknown";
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
                var row = JsonNode.Parse(original)!.AsObject();
                Require(row["expectedRemoteRevision"]!.GetValue<long>() == fixture.RemoteRevision
                    && row["expectedServerToken"]?.GetValue<string>() == fixture.RemoteToken && publicationAttempts == 1,
                    "Automatic sync did not preserve the original CAS or dispatched twice.");
                fixture.Upserts++;
                row["summary"] = new JsonObject();
                row["remoteRevision"] = fixture.RemoteRevision + 1;
                row["serverToken"] = new string('b', 64);
                fixture.Remote = row;
                if (scenario == "unknown") throw new HttpRequestException("Synthetic lost response after accepted commit");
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
        using (fixture.Sync.ObserveSave(fixture.Stamp, fixture.Id, 1, () => false))
            fixture.Id = (await runtime.Client.ImportAsync(new WorkspaceImportDocument(ContactsCreationXml, "sr5"), default)).Id;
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
            if (scenario is "complete" or "unknown" or "cancel-transfer")
            {
                await transferEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Require(fixture.Upserts == 0 && !runtime.Coordinator.CanSyncSavedRunner,
                    "The paused original transfer was already accepted or admitted an overlapping UI action.");
                await runtime.Coordinator.SyncSavedRunnerAsync();
                Require(fixture.Upserts == 0, "The explicit recovery action overlapped the automatic transfer.");
                if (scenario == "cancel-transfer") cancellation.Cancel();
            }
        }
        finally { prepare.Release.TrySetResult(); transferRelease.TrySetResult(); }
        await runtime.Coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
        int expectedCommits = scenario is "complete" or "two-ordinary-saves" or "unknown" or "cancel-transfer" ? 1 : 0;
        Require(fixture.Upserts == expectedCommits && publicationAttempts == expectedCommits && prepare.Calls == (scenario == "two-ordinary-saves" ? 2 : 1),
            "Automatic Save dispatched the wrong revision, owner, canceled operation or duplicate commit: " + scenario);
        if (scenario is "complete" or "two-ordinary-saves")
        {
            fixture.AssertRemoteEqualsActualExport();
            Require(runtime.Coordinator.ToolbarSaveMessage?.Contains("Online save confirmed", StringComparison.Ordinal) == true
                && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == false,
                "The actual successful automatic outcome was not displayed.");
        }
        if (scenario is "offline" or "unknown" or "cancel-transfer")
        {
            bool pending = scenario is "unknown" or "cancel-transfer";
            Require(fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == pending
                && runtime.Coordinator.ToolbarSaveMessage?.Contains("confirmed", StringComparison.OrdinalIgnoreCase) == true,
                "Offline/uncertain automatic completion lost its actual pending state or fabricated success.");
            if (scenario == "unknown")
            {
                int attempts = fixture.Upserts;
                await runtime.Coordinator.CheckPendingSyncAsync();
                Require(fixture.Upserts == attempts && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true,
                    "Read-only recovery replayed or erased an indeterminate original publication.");
                recoveryOffline = false;
                await runtime.Coordinator.CheckPendingSyncAsync();
                Require(fixture.Upserts == attempts && publicationAttempts == 1
                    && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == false,
                    "Confirmed read-only recovery did not settle the same original without replay.");
            }
        }
        var cold = new FileWorkspaceStore(fixture.Directory).Get(fixture.Stamp.Owner, fixture.Id).Value!;
        Require(cold.ContentRevision == (scenario is "new-edit" or "new-save" or "two-ordinary-saves" ? 3 : 2)
            && cold.SavedRevision == (scenario is "new-save" or "two-ordinary-saves" ? 3 : 2),
            "Background continuation wrote another local revision or checkpoint.");
        Console.WriteLine("PASS production toolbar automatic saved-runner sync: " + scenario);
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

    private static async Task RunSavedRunnerReopenProcessesAsync(string contentRoot)
    {
        bool baseline = Environment.GetEnvironmentVariable("CHUMMER_SAVED_REOPEN_BASELINE") == "1";
        foreach (string scenario in baseline ? new[] { "offline" } : new[] { "offline", "offline-open", "clean", "imported", "owner", "unknown", "unknown-offline", "unknown-newer", "unknown-newer-offline", "coalesced", "remote-conflict", "cancel-open", "switch-open", "edit-open", "save-open", "owner-open", "owner-aba-open" })
        {
            if (Environment.GetEnvironmentVariable("CHUMMER_SAVED_REOPEN_CASE") is { } only && !only.Split(',').Contains(scenario)) continue;
            var directory = Directory.CreateTempSubdirectory("saved-runner-cold-");
            try
            {
                File.WriteAllText(Path.Combine(directory.FullName, "scenario"), scenario);
                await Child("save");
                await Child("reopen");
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
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                try { await process.WaitForExitAsync(deadline.Token); }
                catch { process.Kill(entireProcessTree: true); throw; }
                Console.Write(await output);
                Require(process.ExitCode == 0, "Cold process " + phase + " failed: " + await error);
            }
        }
    }

    private static async Task RunSavedRunnerReopenProcessAsync(string contentRoot, string packet, string phase)
    {
        string scenario = File.ReadAllText(Path.Combine(packet, "scenario"));
        string statePath = Path.Combine(packet, "device");
        Directory.CreateDirectory(statePath);
        using var account = new ContinuationAccountFixture();
        await account.LinkAsync(scenario == "owner" && phase != "save" ? "another-subject" : "subject", "fresh-" + phase);
        var owner = account.Owner.Capture();
        var store = new FileWorkspaceStore(statePath);
        var exporter = new WorkspaceContinuationExportService(store, account.Owner);
        var sync = new AndroidWorkspaceContinuationRoamingSync(account.Owner, exporter, account.Transport, statePath);
        typeof(AndroidAccountLinkService).GetMethod("ConfigureRuleEnvironmentTransfers", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(account.Account, [statePath, null, null]);
        string remotePath = Path.Combine(packet, "remote.json");
        JsonObject? remote = File.Exists(remotePath) ? JsonNode.Parse(File.ReadAllText(remotePath))!.AsObject() : null;
        int publishes = 0, publishAttempts = 0, recoveries = 0;
        bool offline = false, loseResponse = false;
        CharacterWorkspaceId id = default;
        account.ListResponse = () =>
        {
            if (offline) throw new HttpRequestException("Synthetic offline before dispatch");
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
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: account.Owner,
            persistenceRoaming: sync, accountService: account.Account, retainedStateDirectory: statePath, localRosterMetadata: true);
        if (phase == "save")
        {
            using (sync.ObserveSave(owner, new("not-the-imported-runner"), 1, () => false))
                id = (await runtime.Client.ImportAsync(new WorkspaceImportDocument(ContactsCreationXml, "sr5"), default)).Id;
            Require(store.SaveCheckpoint(owner.Owner, id, 1).Success, "Initial saved import failed.");
            File.WriteAllText(Path.Combine(packet, "workspace"), id.Value);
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
            publishes = 0;
            await runtime.Coordinator.InitializeAsync();
            if (typeof(RunnerSessionCoordinator).GetField("_accountInitialization", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator) is Task startup)
                await startup.WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single());
            if (scenario is not ("clean" or "imported"))
            {
                offline = !scenario.StartsWith("unknown", StringComparison.Ordinal);
                loseResponse = scenario.StartsWith("unknown", StringComparison.Ordinal);
                foreach (string edit in scenario == "coalesced" ? new[] { "Offline original modification", "Latest offline modification" } : new[] { "Offline original modification" })
                {
                    var current = store.Get(owner.Owner, id).Value!;
                    var document = current.Document with { State = current.Document.State with
                        { Payload = current.Document.Content.Replace(current.ContentRevision == 1 ? "Contacts owner fixture" : "Offline original modification", edit, StringComparison.Ordinal) } };
                    Require(document.Content != current.Document.Content && store.ReplaceWorkspaceDocument(owner.Owner, id, current.ContentRevision, document).Success, "Offline edit failed.");
                    await runtime.Presenter.LoadAsync(id, default);
                    await runtime.Coordinator.SaveAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    await runtime.Coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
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
            File.WriteAllText(Path.Combine(packet, "local.json"), JsonSerializer.Serialize(store.Get(owner.Owner, id).Value));
            Console.WriteLine($"OBSERVATION save process {Environment.ProcessId}: {scenario}, publications={publishes}, pending={sync.ReadPendingSync(owner, id)}");
            return;
        }
        id = new(File.ReadAllText(Path.Combine(packet, "workspace")));
        string before = File.ReadAllText(Path.Combine(packet, "local.json"));
        if (scenario == "remote-conflict") remote!["serverToken"] = new string('f', 64);
        offline = scenario is "offline-open" or "unknown-newer-offline";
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
        bool interrupted = scenario.EndsWith("-open", StringComparison.Ordinal) && scenario != "offline-open";
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (interrupted) account.BeforeHttpResponse = async () =>
        {
            if (account.LastContinuationPath?.EndsWith("/list", StringComparison.Ordinal) == true)
            { entered.TrySetResult(); await release.Task; }
        };
        using var cancellation = new CancellationTokenSource();
        var rowToOpen = runtime.Coordinator.State.OpenWorkspaces.Single(row => row.Id == id);
        var activation = await runtime.Coordinator.SwitchWorkspaceAsync(rowToOpen, cancellation.Token).WaitAsync(TimeSpan.FromSeconds(5));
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
        await runtime.Coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
        if (scenario == "unknown-newer-offline")
        {
            Require(publishes == 0 && sync.ReadPendingSync(owner, id) == true
                && JsonSerializer.Serialize(new FileWorkspaceStore(statePath).Get(owner.Owner, id).Value) == before,
                "Offline fresh-process reopen must retain the original upload and newer local checkpoint.");
            offline = loseResponse = false;
            int lookups = recoveries;
            await runtime.Coordinator.CheckPendingSyncAsync();
            Require(publishes == 0 && recoveries == lookups + 1 && sync.ReadPendingSync(owner, id) == false,
                "Explicit check must retire only the verified original, leaving newer edits for one Sync action.");
            Require(!string.IsNullOrEmpty(sync.RecoveryMessage) && runtime.Coordinator.Notice == sync.RecoveryMessage,
                "The explicit recovery action must show the precise newer-edits guidance.");
            await runtime.Coordinator.SyncSavedRunnerAsync();
            Require(publishes == 1 && recoveries == lookups + 1,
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
        Require(JsonSerializer.Serialize(new FileWorkspaceStore(statePath).Get(owner.Owner, id).Value) == before,
            "Reopen changed the durable local runner instead of syncing it.");
        if (scenario is "clean" or "imported" || phase == "unmodified")
            Require(account.ContinuationRequests == 0, "Unmodified/unlinked reopening entered the network sync path.");
        if (expected == 1 || scenario == "unknown")
        {
            var actual = exporter.Export(owner, id).Value!;
            Require(remote!["workspaceContinuationDigest"]!.GetValue<string>() == actual.SnapshotDigest
                && sync.ReadPendingSync(owner, id) == false, "The exact saved revision was not confirmed online: "
                    + $"digest matches={remote!["workspaceContinuationDigest"]!.GetValue<string>() == actual.SnapshotDigest}; pending={sync.ReadPendingSync(owner, id)}; recoveries={recoveries}; {sync.RecoveryMessage}");
        }
        if (scenario == "unknown") Require(recoveries == 1 && publishes == 0, "Uncertain original was not lookup-only.");
        if (scenario == "unknown-offline") Require(recoveries > 0 && publishes == 0 && sync.ReadPendingSync(owner, id) == true,
            "An unresolved original was forgotten or replayed after restart.");
        if (scenario == "remote-conflict") Require(runtime.Coordinator.ToolbarSaveMessage?.Contains("conflicts", StringComparison.OrdinalIgnoreCase) == true,
            "Remote conflict was not explained to the user.");
        Console.WriteLine($"OBSERVATION reopen process {Environment.ProcessId}: {scenario}/{phase}, publications={publishes}, recoveries={recoveries}, local bytes unchanged");
    }
}
