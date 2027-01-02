using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Desktop.Runtime;
using Chummer.Infrastructure.Workspaces;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunAndroidContinuationRoamingCasesAsync()
    {
        if (Environment.GetEnvironmentVariable("CHUMMER_ROAMING_RECOVERY_PACKET") is { } packet)
        {
            await RunRoamingRecoveryProcessAsync(packet,
                Environment.GetEnvironmentVariable("CHUMMER_ROAMING_RECOVERY_PHASE")!);
            return;
        }
        await RunSavedRunnerSyncAdmissionCasesAsync();
        await RunRoamingOwnerAdmissionAsync();
        await RunRoamingConfirmedCasAsync();
        await RunRoamingChangedRemoteAsync(raceAfterList: false);
        await RunRoamingChangedRemoteAsync(raceAfterList: true);
        await RunRoamingMissingBaseAsync();
        foreach (bool existing in new[] { false, true })
        foreach (bool committed in new[] { false, true })
            await RunRoamingUnknownOutcomeAsync(existing, committed);
        await RunRoamingUnknownRestartAsync();
        await RunRoamingNewerAfterExplicitRecoveryAsync();
        await RunRoamingLocalChangeDuringCheckAsync();
        await RunRoamingRecoveredAdoptionJournalIdentityAsync(interruptedAfterBaseWrite: false);
        await RunRoamingRecoveredAdoptionJournalIdentityAsync(interruptedAfterBaseWrite: true);
        await RunRoamingRemoteDeletionAsync();
        await RunAndroidSyncRecoveryNoticeCasesAsync();
        await RunRoamingRecoveryProcessesAsync();
        Console.WriteLine("PASS actual Core/account continuation roaming cases, including explicit recovery with newer saved edits");
    }

    private static async Task RunRoamingRecoveryProcessesAsync()
    {
        foreach (string scenario in new[] { "newer", "saved-sync", "conflict", "owner", "roster-loss" })
        {
            var packet = System.IO.Directory.CreateTempSubdirectory("roaming-original-cold-");
            try
            {
                File.WriteAllText(Path.Combine(packet.FullName, "scenario"), scenario);
                string[] phases = scenario == "roster-loss"
                    ? ["save", "sync-without-roster", "check-without-roster", "recover"]
                    : ["save", "offline", "recover"];
                foreach (string phase in phases)
                {
                    var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
                        { RedirectStandardOutput = true, RedirectStandardError = true };
                    if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
                        start.ArgumentList.Add(typeof(AfterRunAuthorityHarness).Assembly.Location);
                    start.ArgumentList.Add("--android-continuation-roaming");
                    start.Environment["CHUMMER_ROAMING_RECOVERY_PACKET"] = packet.FullName;
                    start.Environment["CHUMMER_ROAMING_RECOVERY_PHASE"] = phase;
                    using var child = System.Diagnostics.Process.Start(start)!;
                    Task<string> output = child.StandardOutput.ReadToEndAsync();
                    Task<string> error = child.StandardError.ReadToEndAsync();
                    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                    try { await child.WaitForExitAsync(deadline.Token); }
                    catch { child.Kill(entireProcessTree: true); throw; }
                    Console.Write(await output);
                    Require(child.ExitCode == 0, "Fresh recovery process failed: " + await error);
                }
            }
            finally { packet.Delete(recursive: true); }
        }
    }

    private static async Task RunRoamingRecoveryProcessAsync(string packet, string phase)
    {
        string scenario = File.ReadAllText(Path.Combine(packet, "scenario"));
        using var fixture = await RoamingFixture.CreateAsync(nativeImport: phase != "save", retainedDirectory: packet);
        if (phase == "save")
        {
            Require((await fixture.PublishAsync()).Success, "Cold baseline publication failed.");
            fixture.ChangeLocal("Original saved edit");
            Require(fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, fixture.Id, 2).Success, "Original checkpoint failed.");
            fixture.DropNextWriteResponse = fixture.CommitDroppedWrite = true;
            Require(!(await fixture.PublishAsync()).Success && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true,
                "Interrupted original must remain pending.");
            fixture.ChangeLocal("Newer offline saved edit");
            Require(fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, fixture.Id, 3).Success, "Newer offline checkpoint failed.");
            File.WriteAllText(Path.Combine(packet, "local-before.json"), fixture.LocalBytes());
            fixture.SaveServer();
        }
        else
        {
            string before = File.ReadAllText(Path.Combine(packet, "local-before.json"));
            Require(fixture.LocalBytes() == before, "A fresh OS process lost the saved local edit.");
            if (phase is "sync-without-roster" or "check-without-roster")
            {
                bool check = phase == "check-without-roster";
                string? attention = null;
                int reads = 0;
                fixture.Account.ListResponse = () =>
                {
                    reads++;
                    throw new HttpRequestException("Roster unavailable after original receipt");
                };
                var result = check
                    ? await fixture.Sync.RecoverPendingOutboundAsync(fixture.Stamp, fixture.Id, 3, 3, () => true,
                        default, message => attention = message)
                    : await fixture.Sync.SynchronizeSavedRunnerAsync(fixture.Stamp, fixture.Id, 3, () => true);
                string expected = PhoneStrings.Get("RoamingSyncCurrentOnlineUnavailable",
                    "The earlier upload was saved online, but the current online copy could not be checked. Your local edits are kept; check again when connected.");
                Require(reads > 0 && fixture.PublicationRequests == (check ? 0 : 1)
                    && result.Outcome == DesktopWorkspaceRoamingOutcome.Unavailable
                    && result.SourceRecoveryMessage == expected && fixture.Sync.RecoveryMessage == expected
                    && (!check || attention == expected) && fixture.Upserts == 0
                    && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true
                    && fixture.Sync.ReadReopenWork(fixture.Stamp, fixture.Id, 3)
                        == AndroidWorkspaceContinuationRoamingSync.ReopenWork.CheckOriginal,
                    "Roster loss hid the confirmed receipt or allowed automatic publication of newer work.");
            }
            else if (phase == "offline")
            {
                fixture.Account.ListResponse = () => throw new HttpRequestException("Offline test roster");
                fixture.Account.UpsertResponse = _ => throw new HttpRequestException("Offline test lookup");
                Require(!(await fixture.Sync.SynchronizeReopenedRunnerAsync(fixture.Stamp, fixture.Id, 3, () => true, default)).Success
                    && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true && fixture.Upserts == 0,
                    "Offline fresh-process reopen must keep custody without publishing.");
            }
            else if (scenario == "owner")
            {
                await fixture.Account.LinkAsync("another-subject", "other-local-test-grant");
                var other = fixture.Account.Owner.Capture();
                Require(!(await fixture.Sync.RecoverPendingOutboundAsync(other, fixture.Id, 3, 3, () => true, default)).Success
                    && fixture.Account.ContinuationRequests == 0 && fixture.Upserts == 0,
                    "A different owner must not inspect or dispatch the original upload.");
            }
            else
            {
                bool conflict = scenario == "conflict";
                if (conflict) fixture.Remote!["serverToken"] = new string('f', 64);
                var original = (fixture.RemoteRevision, fixture.RemoteToken);
                if (scenario == "roster-loss")
                {
                    Require(fixture.Sync.ReadReopenWork(fixture.Stamp, fixture.Id, 3)
                        == AndroidWorkspaceContinuationRoamingSync.ReopenWork.CheckOriginal,
                        "Reopen must check the recovered original before syncing newer work.");
                }
                var result = scenario == "saved-sync"
                    ? await fixture.Sync.SynchronizeSavedRunnerAsync(fixture.Stamp, fixture.Id, 3, () => true)
                    : scenario == "roster-loss"
                        ? await fixture.Sync.SynchronizeReopenedRunnerAsync(fixture.Stamp, fixture.Id, 3, () => true, default)
                        : await fixture.Sync.RecoverPendingOutboundAsync(fixture.Stamp, fixture.Id, 3, 3, () => true, default);
                if (scenario == "roster-loss")
                    Require(fixture.PublicationRequests == 0, "Reopen must reuse proof without issuing another request to publish or recover.");
                if (!conflict)
                    Require(!result.Success && result.SourceRecoveryMessage == fixture.Sync.RecoveryMessage
                        && !string.IsNullOrWhiteSpace(result.SourceRecoveryMessage)
                        && result.SourceRecoveryMessage != PhoneStrings.SavedRunnerOnlineUnconfirmed(false),
                        "Recovery must explain that the original upload succeeded and the newer checkpoint is still local.");
                Require(fixture.Upserts == 0 && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == conflict,
                    "Fresh recovery must retire only the proven original with a matching online version.");
                var synced = await fixture.Sync.SynchronizeSavedRunnerAsync(fixture.Stamp, fixture.Id, 3, () => true);
                Require(synced.Success == !conflict && fixture.Upserts == (conflict ? 0 : 1),
                    "Fresh explicit Sync must preserve conflicts or publish the newer checkpoint once.");
                if (!conflict)
                {
                    Require(fixture.Preconditions.Single() == original,
                        "Only the next explicit sync may publish, using the recovered revision and server token.");
                    fixture.AssertRemoteEqualsActualExport();
                }
            }
            Require(fixture.LocalBytes() == before, "Recovery changed the durable local runner.");
        }
        Console.WriteLine($"PASS fresh OS process {Environment.ProcessId}: {scenario}/{phase}; publications={fixture.Upserts}");
    }

    private static async Task RunRoamingNewerAfterExplicitRecoveryAsync()
    {
        foreach (bool remoteChanged in new[] { false, true })
        {
            using var fixture = await RoamingFixture.CreateAsync();
            Require((await fixture.PublishAsync()).Success, "Initial publication failed.");
            fixture.ChangeLocal("Original saved edit");
            Require(fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, fixture.Id, 2).Success, "Original checkpoint failed.");
            fixture.DropNextWriteResponse = fixture.CommitDroppedWrite = true;
            Require(!(await fixture.PublishAsync()).Success && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true,
                "Lost acknowledgement must retain the original publication.");
            fixture.ChangeLocal("Newer offline saved edit");
            Require(fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, fixture.Id, 3).Success, "Newer checkpoint failed.");
            string before = fixture.LocalBytes();
            int writes = fixture.Upserts;
            if (remoteChanged) fixture.Remote!["serverToken"] = new string('f', 64);
            var result = await fixture.Sync.RecoverPendingOutboundAsync(fixture.Stamp, fixture.Id, 3, 3, () => true, default);
            Require(!result.Success && fixture.Upserts == writes && fixture.LocalBytes() == before,
                "Explicit original lookup must keep newer local edits without uploading them.");
            Require(fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == remoteChanged,
                "Retire the proven original only after matching the current online CAS and local slot; newer edits are separate work.");
            if (!remoteChanged) Require(result.SourceRecoveryMessage == fixture.Sync.RecoveryMessage
                && !string.IsNullOrEmpty(result.SourceRecoveryMessage),
                "The explicit check must explain that the original was saved and newer edits need Sync.");
            var next = await fixture.Sync.SynchronizeSavedRunnerAsync(fixture.Stamp, fixture.Id, 3, () => true);
            Require(next.Success == !remoteChanged && fixture.Upserts == writes + (remoteChanged ? 0 : 1)
                && fixture.LocalBytes() == before, "One explicit Sync must publish newer saved work, while a changed online copy must retain both branches.");
        }
        Console.WriteLine("PASS explicit original recovery with newer saved edits and a conflicting online version");
    }

    private static async Task RunRoamingLocalChangeDuringCheckAsync()
    {
        using var fixture = await RoamingFixture.CreateAsync();
        fixture.DropNextWriteResponse = fixture.CommitDroppedWrite = true;
        Require(!(await fixture.PublishAsync()).Success && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true,
            "The original publication must need receipt recovery.");
        var list = fixture.Account.ListResponse!;
        string? changed = null;
        fixture.Account.ListResponse = () =>
        {
            fixture.Account.ListResponse = list;
            fixture.ChangeLocal("Saved during the recovery check");
            Require(fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, fixture.Id, 2).Success, "New checkpoint failed.");
            changed = fixture.LocalBytes();
            return list();
        };
        var result = await fixture.Sync.RecoverPendingOutboundAsync(fixture.Stamp, fixture.Id, 1, 1, () => true, default);
        Require(changed is not null && fixture.LocalBytes() == changed && !result.Success && fixture.Upserts == 1
            && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true
            && result.SourceRecoveryMessage == PhoneStrings.Get("RoamingSyncChangedDuringCheck",
                "Your runner changed during the check. Keep the local copy and reopen it."),
            "A changed local slot must preserve the upload journal and request a fresh check.");
        await fixture.Sync.RecoverPendingOutboundAsync(fixture.Stamp, fixture.Id, 2, 2, () => true, default);
        Require(fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == false && fixture.Upserts == 1
            && fixture.LocalBytes() == changed, "A fresh check must settle only the original without replay.");
        Console.WriteLine("PASS original receipt retained on local change during roster check and settled without replay");
    }

    private static async Task RunRoamingRecoveredAdoptionJournalIdentityAsync(bool interruptedAfterBaseWrite)
    {
        using var fixture = await RoamingFixture.CreateAsync();
        var exported = fixture.Export();
        fixture.SetRemote(exported);
        var selected = (await fixture.Account.Transport.ListContinuationsAsync(fixture.Stamp)).Single();
        var workspace = exported.Snapshot.Workspace;
        var binding = new WorkspacePrivateRuleSourceClosureBinding(WorkspacePrivateRuleSourceClosureBinding.SchemaV2,
            fixture.Stamp.Owner.NormalizedValue, fixture.Id, workspace.ContentRevision, workspace.SavedRevision,
            exported.SnapshotDigest, "sha256:" + new string('a', 64), 1, 1024, 0)
            { CurrentEnvironmentDigest = "sha256:" + new string('b', 64) };
        var transfer = new WorkspaceRuleEnvironmentTransfer(WorkspaceRuleEnvironmentTransfer.SchemaV1, binding, 4096);
        var journal = new AndroidRuleEnvironmentTransferJournal(fixture.Directory);
        var pending = journal.RecordRestore(fixture.Stamp, transfer, Guid.NewGuid(), new string('c', 64),
            decision: "preserve-local-and-adopt-incoming/v1", remote: selected);
        var prior = pending.Roaming! with { Token = "previous-roaming-base" };
        journal.WriteRoamingBase(fixture.Stamp, fixture.Id, prior);

        string incarnation = Guid.NewGuid().ToString("N");
        string generation = Guid.NewGuid().ToString("N");
        var receipt = new WorkspaceContinuationRestoreReceipt(pending.OperationId, pending.AdmissionDigest,
            binding.ContinuationDigest, binding.ClosureDigest, incarnation,
            binding.ContentRevision, binding.SavedRevision, DateTimeOffset.UtcNow);
        var admitted = pending.Roaming! with
        {
            AdoptionReceipt = receipt,
            AdoptionTransfer = transfer,
            AdoptionSlotGeneration = generation,
            LocalIncarnationId = incarnation,
            LocalSlotGeneration = generation,
            Decision = pending.Decision
        };
        Require(admitted.Valid(fixture.Stamp.Owner.NormalizedValue, fixture.Id.Value),
            "Recovered adoption fixture must contain a structurally valid admitted roaming base.");
        string root = Path.Combine(fixture.Directory, "rule-environment-transfers-v1");
        string pendingPath = System.IO.Directory.GetFiles(root, "restore-*.json").Single();
        string basePath = System.IO.Directory.GetFiles(root, "roaming-*.base.json").Single();
        byte[] pendingBefore = File.ReadAllBytes(pendingPath);
        byte[] baseBefore = File.ReadAllBytes(basePath);
        // Keep operation, admission and roaming proof identical; only the
        // remembered owner transition differs from the durable original.
        var stale = pending with
        {
            OriginalOwnerTransitionRevision = pending.OriginalOwnerTransitionRevision!.Value + 1
        };
        bool rejected = false;
        try { journal.CommitRecoveredAdoption(fixture.Stamp, fixture.Id, stale, admitted); }
        catch (IOException) { rejected = true; }
        var restarted = new AndroidRuleEnvironmentTransferJournal(fixture.Directory);
        Require(rejected && File.ReadAllBytes(basePath).SequenceEqual(baseBefore)
            && File.ReadAllBytes(pendingPath).SequenceEqual(pendingBefore)
            && restarted.ReadRoamingBase(fixture.Stamp, fixture.Id) == prior
            && restarted.ReadRestore(fixture.Stamp, fixture.Id) == pending,
            "A stale recovered adoption identity must throw before changing the prior base or pending restore.");

        if (interruptedAfterBaseWrite)
        {
            // Simulate process exit after the base is durable and before retiring the request.
            restarted.WriteRoamingBase(fixture.Stamp, fixture.Id, admitted);
            restarted = new AndroidRuleEnvironmentTransferJournal(fixture.Directory);
            Require(restarted.ReadRoamingBase(fixture.Stamp, fixture.Id) == admitted
                && restarted.ReadRestore(fixture.Stamp, fixture.Id) == pending
                && File.ReadAllBytes(pendingPath).SequenceEqual(pendingBefore),
                "The saved base must leave the exact original operation available for recovery.");
        }

        restarted.CommitRecoveredAdoption(fixture.Stamp, fixture.Id, pending, admitted);
        var committed = new AndroidRuleEnvironmentTransferJournal(fixture.Directory);
        Require(committed.ReadRoamingBase(fixture.Stamp, fixture.Id) == admitted
            && committed.ReadRestore(fixture.Stamp, fixture.Id) is null && !File.Exists(pendingPath),
            "The exact recovered adoption identity must durably write the admitted base and retire pending.");
        Console.WriteLine(interruptedAfterBaseWrite
            ? "PASS recovered adoption journal retires the exact pending operation after a durable base write and reopen"
            : "PASS recovered adoption journal rejects stale original owner identity before writes and commits the exact pair");
    }

    public static async Task RunSavedRunnerSyncAdmissionCasesAsync()
    {
        using (var fixture = await RoamingFixture.CreateAsync())
        {
            string before = fixture.LocalBytes();
            var stale = fixture.Stamp with { TransitionRevision = fixture.Stamp.TransitionRevision + 1 };
            var departed = await fixture.Sync.SynchronizeSavedRunnerAsync(fixture.Stamp, fixture.Id, 1, () => false);
            var wrongOwner = await fixture.Sync.SynchronizeSavedRunnerAsync(stale, fixture.Id, 1, () => true);
            Require(!departed.Success && !wrongOwner.Success && fixture.Account.ContinuationRequests == 0
                && fixture.LocalBytes() == before, "Explicit sync sent or changed data after selection/owner departure.");
        }
        using (var fixture = await RoamingFixture.CreateAsync())
        {
            fixture.ChangeLocal("Unsaved edits must stay local");
            string before = fixture.LocalBytes();
            var result = await fixture.Sync.SynchronizeSavedRunnerAsync(fixture.Stamp, fixture.Id, 1, () => true);
            Require(!result.Success && fixture.Upserts == 0 && fixture.Account.ContinuationRequests == 1
                && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == false && fixture.LocalBytes() == before,
                "Explicit sync saved or uploaded dirty data instead of requiring a complete saved revision.");
        }
        using (var fixture = await RoamingFixture.CreateAsync())
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Account.BeforeHttpResponse = async () => { entered.TrySetResult(); await release.Task; };
            string before = fixture.LocalBytes();
            Task<DesktopWorkspaceRoamingResult> first = fixture.Sync.SynchronizeSavedRunnerAsync(fixture.Stamp, fixture.Id, 1, () => true);
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                int requests = fixture.Account.ContinuationRequests;
                var overlap = await fixture.Sync.SynchronizeSavedRunnerAsync(fixture.Stamp, fixture.Id, 1, () => true);
                bool canceled = false;
                try { await fixture.Sync.SynchronizeSavedRunnerAsync(fixture.Stamp, fixture.Id, 1, () => true, new CancellationToken(true)); }
                catch (OperationCanceledException) { canceled = true; }
                Require(!overlap.Success && canceled && fixture.Account.ContinuationRequests == requests,
                    "An overlapping/canceled explicit sync started another transfer.");
                await fixture.Account.LinkAsync("saved-sync-other-owner", "saved-sync-other-grant");
            }
            finally { release.TrySetResult(); }
            var result = await first.WaitAsync(TimeSpan.FromSeconds(10));
            Require(!result.Success && fixture.Upserts == 0 && fixture.LocalBytes() == before
                && fixture.Sync.GetRecoveryMessage(fixture.Account.Owner.Capture()) is null,
                "An owner switch released the old runner or its feedback through explicit sync.");
        }
        Console.WriteLine("PASS explicit saved-runner sync: selection, owner, dirty data, overlap and cancellation");
    }

    public static async Task RunAndroidSyncRecoveryNoticeCasesAsync()
    {
        await RunRoamingRecoveryNoticeOwnerAsync(readOtherOwner: true);
        await RunRoamingRecoveryNoticeOwnerAsync(readOtherOwner: false);
        await RunRoamingLateOwnerNoticeAsync();
        await RunRoamingSupersededNoticeAsync(newerInFlight: false);
        await RunRoamingSupersededNoticeAsync(newerInFlight: true);
        await RunRoamingAccountPendingNoticeAsync();
        Console.WriteLine("PASS 6 actual Core/account sync recovery notice cases");
    }

    private static async Task RunRoamingRecoveryNoticeOwnerAsync(bool readOtherOwner)
    {
        using var fixture = await RoamingFixture.CreateAsync();
        fixture.SetRemote(fixture.Export());
        fixture.ChangeLocal("Local edits after the online copy was listed");
        Require((await fixture.PublishAsync()).Outcome == DesktopWorkspaceRoamingOutcome.Conflict,
            "Recovery notice fixture did not produce an actual sync conflict.");
        string? notice = fixture.Sync.GetRecoveryMessage(fixture.Stamp);
        Require(notice is not null && notice == fixture.Sync.RecoveryMessage,
            "A current same-owner conflict disappeared from the account check or public reader.");
        int writes = fixture.Upserts;
        string before = fixture.LocalBytes();
        await fixture.Account.LinkAsync("notice-B", "notice-grant-B");
        if (readOtherOwner)
            Require(fixture.Sync.GetRecoveryMessage(fixture.Account.Owner.Capture()) is null
                && fixture.Sync.RecoveryMessage is null,
                "A different account saw the previous owner's transient conflict.");
        await fixture.Account.Account.UnlinkAsync();
        if (readOtherOwner)
            Require(fixture.Sync.RecoveryMessage is null,
                "An unlinked account saw the previous owner's transient conflict.");
        await fixture.Account.LinkAsync("subject", "notice-grant-A2");
        OwnerContextStamp returned = fixture.Account.Owner.Capture();
        Require(returned != fixture.Stamp && fixture.Sync.GetRecoveryMessage(returned) is null
            && fixture.Sync.RecoveryMessage is null && fixture.Upserts == writes && fixture.LocalBytes() == before,
            "An account return/unlink/relink revived old-epoch feedback or changed saved data.");
        Console.WriteLine("PASS recovery notice current owner and account/unlink/relink epochs, intervening read=" + readOtherOwner);
    }

    private static async Task RunRoamingLateOwnerNoticeAsync()
    {
        using var fixture = await RoamingFixture.CreateAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Account.BeforeHttpResponse = async () =>
        {
            fixture.Account.BeforeHttpResponse = null;
            entered.SetResult();
            await release.Task;
            throw new HttpRequestException("Delayed old account list failure.");
        };
        var older = fixture.PublishAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await fixture.Account.LinkAsync("notice-late-B", "notice-late-B");
        }
        finally { release.TrySetResult(); }
        Require((await older).Outcome == DesktopWorkspaceRoamingOutcome.Unauthorized
            && fixture.Sync.GetRecoveryMessage(fixture.Account.Owner.Capture()) is null
            && fixture.Sync.RecoveryMessage is null && fixture.Upserts == 0,
            "An earlier owner's delayed failure poisoned the current account check.");
        await fixture.Account.Account.UnlinkAsync();
        await fixture.Account.LinkAsync("subject", "notice-late-A2");
        Require(fixture.Sync.GetRecoveryMessage(fixture.Account.Owner.Capture()) is null
            && fixture.Sync.RecoveryMessage is null,
            "A delayed old invocation became feedback after returning to its account.");
        Console.WriteLine("PASS delayed old-owner sync failure stays fenced across account return");
    }

    private static async Task RunRoamingSupersededNoticeAsync(bool newerInFlight)
    {
        using var fixture = await RoamingFixture.CreateAsync();
        fixture.SetRemote(fixture.Export());
        var other = new CharacterWorkspaceId("older-notice-runner");
        Require(fixture.Store.CreateWorkspaceDocument(fixture.Stamp.Owner, other,
                new WorkspaceDocument("<character><name>Older runner</name></character>", "sr5")).Success
            && fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, other, 1).Success,
            "Superseding notice fixture did not create the second real workspace.");
        var olderEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOlder = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var newerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseNewer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Account.BeforeHttpResponse = async () =>
        {
            fixture.Account.BeforeHttpResponse = null;
            olderEntered.SetResult();
            await releaseOlder.Task;
            throw new HttpRequestException("Delayed earlier invocation list failure.");
        };
        var older = fixture.Sync.SynchronizeOutboundAsync(fixture.Stamp, other, default);
        Task<DesktopWorkspaceRoamingResult>? newer = null;
        try
        {
            await olderEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (newerInFlight)
                fixture.Account.BeforeHttpResponse = async () =>
                {
                    fixture.Account.BeforeHttpResponse = null;
                    newerEntered.SetResult();
                    await releaseNewer.Task;
                };
            newer = fixture.PublishAsync();
            if (newerInFlight) await newerEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            else Require((await newer).Outcome == DesktopWorkspaceRoamingOutcome.AlreadyCurrent,
                "The newer invocation did not complete its actual exact-digest read.");
            releaseOlder.SetResult();
            Require((await older.WaitAsync(TimeSpan.FromSeconds(10))).Outcome == DesktopWorkspaceRoamingOutcome.Unavailable
                && fixture.Sync.GetRecoveryMessage(fixture.Stamp) is null && fixture.Sync.RecoveryMessage is null,
                "A delayed earlier failure replaced feedback from a newer completed or in-flight invocation.");
            releaseNewer.TrySetResult();
            Require((await newer).Outcome == DesktopWorkspaceRoamingOutcome.AlreadyCurrent
                && fixture.Sync.GetRecoveryMessage(fixture.Stamp) is null && fixture.Sync.RecoveryMessage is null
                && fixture.Upserts == 0,
                "Superseding read-only sync produced an extra upload or inherited the earlier failure.");
        }
        finally
        {
            releaseOlder.TrySetResult();
            releaseNewer.TrySetResult();
            await older.WaitAsync(TimeSpan.FromSeconds(10));
            if (newer is not null) await newer;
        }
        Console.WriteLine("PASS newer sync fences late failure, newer in flight=" + newerInFlight);
    }

    private static async Task RunRoamingAccountPendingNoticeAsync()
    {
        using var fixture = await RoamingFixture.CreateAsync(configurePublicationStorage: false);
        // This fixture has no original-publication transport custody configured.
        // The real service must retain its prepared original as durable pending.
        Require((await fixture.PublishAsync()).Outcome == DesktopWorkspaceRoamingOutcome.Unavailable
            && fixture.Upserts == 0 && fixture.Sync.ReadPendingSync(fixture.Stamp, fixture.Id) == true,
            "Account pending fixture did not retain an actual prepared original upload.");
        // A later invocation for another runner clears transient feedback, while
        // Home's account-level check must still find the original durable entry.
        await fixture.Sync.SynchronizeOutboundAsync(fixture.Stamp, new CharacterWorkspaceId("missing-notice-runner"), default);
        Require(fixture.Sync.RecoveryMessage is null, "A new invocation retained an earlier transient notice.");
        string? pending = fixture.Sync.GetRecoveryMessage(fixture.Stamp);
        Require(pending?.Contains("original runner", StringComparison.Ordinal) == true
            && pending.Contains("original account", StringComparison.Ordinal)
            && pending.Contains("automatically", StringComparison.Ordinal),
            "Account-level recovery hid a durable upload belonging to another runner.");
        await fixture.Account.LinkAsync("notice-pending-B", "notice-pending-B");
        Require(fixture.Sync.GetRecoveryMessage(fixture.Account.Owner.Capture()) is null,
            "Another account saw the original account's durable pending upload.");
        await fixture.Account.Account.UnlinkAsync();
        await fixture.Account.LinkAsync("subject", "notice-pending-A2");
        OwnerContextStamp returned = fixture.Account.Owner.Capture();
        var recreated = new AndroidWorkspaceContinuationRoamingSync(fixture.Owners,
            new WorkspaceContinuationExportService(new FileWorkspaceStore(fixture.Directory), fixture.Owners),
            fixture.Account.Transport, fixture.Directory);
        Require(recreated.GetRecoveryMessage(returned) == pending && recreated.RecoveryMessage is null,
            "Reconstruction or a fresh owner epoch erased genuine account-wide pending custody.");
        var exported = fixture.Exporter.Export(returned, fixture.Id);
        Require(exported.Success && exported.Value is not null, "Read-only recovery lost the original saved runner.");
        var snapshot = exported.Value!.Snapshot.Workspace;
        await recreated.RecoverPendingOutboundAsync(returned, fixture.Id, snapshot.ContentRevision,
            snapshot.SavedRevision, () => true, default);
        Require(fixture.Upserts == 0 && recreated.GetRecoveryMessage(returned) == pending,
            "Checking the saved original replayed an upload or hid its unresolved durable identity.");
        Console.WriteLine("PASS account-wide durable pending feedback survives a different runner, adapter and owner epoch without replay");
    }

    private static async Task RunRoamingOwnerAdmissionAsync()
    {
        using var fixture = await RoamingFixture.CreateAsync();
        OwnerContextStamp original = fixture.Stamp;
        string before = fixture.LocalBytes();
        Require((await fixture.Sync.SynchronizeOutboundAsync(original.Owner, fixture.Id, default)).Outcome
                == DesktopWorkspaceRoamingOutcome.Unavailable
            && (await fixture.Sync.SynchronizeInboundAsync(original.Owner, default)).Outcome
                == DesktopWorkspaceRoamingOutcome.Unavailable
            && fixture.Account.ContinuationRequests == 0 && fixture.Owners.Attempts == 0,
            "A value-only owner or startup roster hook authorized continuation transport.");
        Require((await fixture.Sync.SynchronizeOutboundAsync(original with { AuthorityInstanceId = "foreign-issuer" },
                fixture.Id, default)).Outcome == DesktopWorkspaceRoamingOutcome.Unauthorized,
            "An unissued owner stamp reached the Core export boundary.");
        await fixture.Account.LinkAsync("roaming-B", "roaming-grant-B");
        await fixture.Account.LinkAsync("subject", "roaming-grant-A2");
        Require((await fixture.Sync.SynchronizeOutboundAsync(original, fixture.Id, default)).Outcome
                == DesktopWorkspaceRoamingOutcome.Unauthorized
            && fixture.Account.ContinuationRequests == 0 && fixture.LocalBytes() == before,
            "A real account A-to-B-to-A transition revived a queued roaming operation.");

        OwnerContextStamp current = fixture.Account.Owner.Capture();
        fixture.Account.BeforeHttpResponse = async () =>
        {
            fixture.Account.BeforeHttpResponse = null;
            await fixture.Account.LinkAsync("roaming-C", "roaming-grant-C");
        };
        var result = await fixture.Sync.SynchronizeOutboundAsync(current, fixture.Id, default)
            .WaitAsync(TimeSpan.FromSeconds(10));
        Require(result.Outcome == DesktopWorkspaceRoamingOutcome.Unauthorized && fixture.Upserts == 0
            && fixture.Owners.Active == 0 && fixture.LocalBytes() == before,
            "A list wait retained a credential lease or uploaded under a superseding actual account.");
        await fixture.Account.Account.UnlinkAsync();
        OwnerContextStamp local = fixture.Account.Owner.Capture();
        int requests = fixture.Account.ContinuationRequests;
        Require(local.Owner == OwnerScope.LocalSingleUser
            && (await fixture.Sync.SynchronizeOutboundAsync(local, fixture.Id, default)).Outcome
                == DesktopWorkspaceRoamingOutcome.Unavailable
            && fixture.Account.ContinuationRequests == requests,
            "The genuine device-local owner was incorrectly used for linked continuation transport.");
        Console.WriteLine("PASS roaming rejects unbound/foreign/stale owners and account change during the actual list wait");
    }

    private static async Task RunRoamingConfirmedCasAsync()
    {
        using var fixture = await RoamingFixture.CreateAsync();
        int leaseChecks = 0;
        int priorRequests = fixture.Account.ContinuationRequests;
        fixture.Account.BeforeHttpResponse = () =>
        {
            bool acquired = fixture.Account.Owner.TryAcquire(fixture.Stamp, out var lease);
            Require(fixture.Owners.Active == 0 && acquired,
                "Roaming retained or reentered the actual non-reentrant owner lease across HTTP.");
            using (lease) leaseChecks++;
            return Task.CompletedTask;
        };
        var first = await fixture.PublishAsync();
        Require(first.Outcome == DesktopWorkspaceRoamingOutcome.Applied && fixture.Upserts == 1
            && fixture.Preconditions[0] == (0L, null) && fixture.Owners.Attempts >= 1,
            "Initial publish did not use missing-only CAS and actual Core owner-lease admission.");
        fixture.AssertRemoteEqualsActualExport();
        long firstRevision = fixture.RemoteRevision;
        string firstToken = fixture.RemoteToken!;
        fixture.ChangeLocal("Confirmed local edit two");
        var second = await fixture.PublishAsync();
        Require(second.Outcome == DesktopWorkspaceRoamingOutcome.Applied && fixture.Upserts == 2
            && fixture.Preconditions[1] == (firstRevision, firstToken),
            "A legitimate later local edit did not bind the exact previously confirmed remote CAS base.");
        fixture.AssertRemoteEqualsActualExport();
        Require(fixture.Export().Snapshot.Workspace is { ContentRevision: 2, SavedRevision: 1 },
            "The real Core fixture failed to retain dirty content and its earlier saved checkpoint.");
        long secondRevision = fixture.RemoteRevision;
        string secondToken = fixture.RemoteToken!;
        fixture.ChangeLocal("Confirmed local edit three");
        Require((await fixture.PublishAsync()).Outcome == DesktopWorkspaceRoamingOutcome.Applied
            && fixture.Preconditions[2] == (secondRevision, secondToken),
            "The second confirmed remote base was not advanced for the next legitimate edit.");
        int writes = fixture.Upserts;
        Require((await fixture.PublishAsync()).Outcome == DesktopWorkspaceRoamingOutcome.AlreadyCurrent
            && fixture.Upserts == writes && leaseChecks == fixture.Account.ContinuationRequests - priorRequests && leaseChecks > writes && fixture.Owners.Active == 0,
            "An exact-digest read unnecessarily wrote again or failed to release the owner lease before transport.");
        fixture.AssertRemoteEqualsActualExport();
        Console.WriteLine("PASS actual Core export → signed initial publish → repeated confirmed CAS → exact no-op, without nested owner leases");
    }

    private static async Task RunRoamingChangedRemoteAsync(bool raceAfterList)
    {
        using var fixture = await RoamingFixture.CreateAsync();
        Require((await fixture.PublishAsync()).Outcome == DesktopWorkspaceRoamingOutcome.Applied,
            "Remote conflict fixture failed its genuine initial publication.");
        fixture.ChangeLocal("Other device's real exported document");
        WorkspaceContinuationExport competing = fixture.Export();
        fixture.ChangeLocal("Local document kept after conflict");
        string localBefore = fixture.LocalBytes();
        if (raceAfterList) fixture.BeforePublication = () => fixture.SetRemote(competing);
        else fixture.SetRemote(competing);
        var result = await fixture.PublishAsync();
        Require(result.Outcome == DesktopWorkspaceRoamingOutcome.Conflict
            && fixture.Upserts == (raceAfterList ? 2 : 1)
            && fixture.RemoteDigest == competing.SnapshotDigest && fixture.LocalBytes() == localBefore,
            "A changed remote copy bypassed read-base validation or the actual signed transport's final CAS conflict.");
        Console.WriteLine("PASS actual roaming remote conflict " + (raceAfterList ? "after signed list, before CAS" : "before list"));
    }

    private static async Task RunRoamingMissingBaseAsync()
    {
        using var fixture = await RoamingFixture.CreateAsync();
        Require((await fixture.PublishAsync()).Outcome == DesktopWorkspaceRoamingOutcome.Applied,
            "Base-loss fixture did not publish its initial remote version.");
        fixture.ChangeLocal("Local changes after losing transient remote-base memory");
        string before = fixture.LocalBytes();
        // A normal reopening retains the durable base. Use an empty sync-state
        // directory to exercise actual base loss while keeping the local runner.
        string emptySyncState = Path.Combine(fixture.Directory, "empty-sync-state");
        Directory.CreateDirectory(emptySyncState);
        var restarted = new AndroidWorkspaceContinuationRoamingSync(fixture.Owners,
            new WorkspaceContinuationExportService(new FileWorkspaceStore(fixture.Directory), fixture.Owners),
            fixture.Account.Transport, emptySyncState);
        Require((await restarted.SynchronizeOutboundAsync(fixture.Stamp, fixture.Id, default)).Outcome
                == DesktopWorkspaceRoamingOutcome.Conflict
            && fixture.Upserts == 1 && fixture.LocalBytes() == before,
            "A reconstructed adapter guessed a remote base for divergent local content.");
        // An exact read may establish a base for this fresh adapter; it is not a
        // mutation or timestamp-based overwrite of an unknown remote revision.
        fixture.SetRemote(fixture.Export());
        Require((await restarted.SynchronizeOutboundAsync(fixture.Stamp, fixture.Id, default)).Outcome
                == DesktopWorkspaceRoamingOutcome.AlreadyCurrent && fixture.Upserts == 1,
            "An identical full digest could not reconcile a lost transient base without writing.");
        Console.WriteLine("PASS reconstructed roaming adapter with real cold FileStore rejects divergent base loss and reconciles exact identity");
    }

    private static async Task RunRoamingUnknownOutcomeAsync(bool existing, bool committed)
    {
        using var fixture = await RoamingFixture.CreateAsync();
        if (existing)
        {
            Require((await fixture.PublishAsync()).Outcome == DesktopWorkspaceRoamingOutcome.Applied,
                "Unknown-update fixture failed initial publish.");
            fixture.ChangeLocal("Local edit with unknown remote outcome");
        }
        fixture.DropNextWriteResponse = true;
        fixture.CommitDroppedWrite = committed;
        var unknown = await fixture.PublishAsync();
        int writes = fixture.Upserts;
        string before = fixture.LocalBytes();
        Require(unknown.Outcome == DesktopWorkspaceRoamingOutcome.Unavailable,
            "A connection loss was reported as a confirmed roaming commit.");
        var observed = await fixture.PublishAsync();
        Require(fixture.Upserts == writes && fixture.LocalBytes() == before
            && (committed ? observed.Outcome == DesktopWorkspaceRoamingOutcome.AlreadyCurrent
                : observed.Outcome is DesktopWorkspaceRoamingOutcome.Conflict or DesktopWorkspaceRoamingOutcome.Unavailable),
            "Roaming automatically replayed an unknown " + (existing ? "update" : "initial publish")
                + " instead of read-only exact reconciliation or an explicit conflict.");
        Console.WriteLine("PASS roaming unknown " + (existing ? "update" : "initial publish")
            + "/" + (committed ? "committed" : "uncommitted") + " never issues an automatic mutation retry");
    }

    private static async Task RunRoamingRemoteDeletionAsync()
    {
        using var fixture = await RoamingFixture.CreateAsync();
        Require((await fixture.PublishAsync()).Outcome == DesktopWorkspaceRoamingOutcome.Applied,
            "Remote deletion fixture did not first establish a confirmed remote base.");
        fixture.Remote = null;
        fixture.ChangeLocal("Local edits after remote deletion");
        string before = fixture.LocalBytes();
        var result = await fixture.PublishAsync();
        Require(result.Outcome is DesktopWorkspaceRoamingOutcome.Conflict or DesktopWorkspaceRoamingOutcome.Unavailable
            && fixture.Upserts == 1 && fixture.Remote is null && fixture.LocalBytes() == before,
            "A disappeared confirmed remote row was silently resurrected by missing-only creation.");
        Console.WriteLine("PASS roaming refuses to recreate a disappeared confirmed remote row");
    }

    private static async Task RunRoamingUnknownRestartAsync()
    {
        using var fixture = await RoamingFixture.CreateAsync();
        fixture.DropNextWriteResponse = true;
        fixture.CommitDroppedWrite = false;
        Require((await fixture.PublishAsync()).Outcome == DesktopWorkspaceRoamingOutcome.Unavailable
            && fixture.Upserts == 1 && fixture.Remote is null,
            "Durable uncertainty fixture did not actually lose an initial HTTP write outcome.");
        foreach (bool replaceAccountEpoch in new[] { false, true })
        {
            if (replaceAccountEpoch)
            {
                await fixture.Account.LinkAsync("roaming-restart-B", "roaming-restart-B");
                await fixture.Account.LinkAsync("subject", "roaming-restart-A2");
            }
            OwnerContextStamp current = fixture.Account.Owner.Capture();
            var recreated = new AndroidWorkspaceContinuationRoamingSync(fixture.Owners,
                new WorkspaceContinuationExportService(new FileWorkspaceStore(fixture.Directory), fixture.Owners),
                fixture.Account.Transport, fixture.Directory);
            var result = await recreated.SynchronizeOutboundAsync(current, fixture.Id, default);
            Require(result.Outcome is DesktopWorkspaceRoamingOutcome.Conflict or DesktopWorkspaceRoamingOutcome.Unavailable
                && fixture.Upserts == 1 && fixture.Remote is null,
                "Losing transient bases or replacing the account epoch erased the durable uncertain-publish marker.");
        }
        Console.WriteLine("PASS durable unknown-publish protection survives adapter reconstruction and real account epoch replacement");
    }

    private sealed class RoamingFixture : IDisposable
    {
        private readonly DirectoryInfo _directory;
        private readonly bool _preserveState;
        internal readonly ContinuationAccountFixture Account = new();
        internal CharacterWorkspaceId Id = new("actual-roaming-runner");
        internal string Directory => _directory.FullName;
        internal FileWorkspaceStore Store { get; }
        internal RoamingOwnerObserver Owners { get; }
        internal OwnerContextStamp Stamp { get; private set; }
        internal WorkspaceContinuationExportService Exporter { get; }
        internal AndroidWorkspaceContinuationRoamingSync Sync { get; }
        internal JsonObject? Remote;
        internal int Upserts;
        internal int PublicationRequests;
        internal readonly List<(long Revision, string? Token)> Preconditions = new();
        private readonly Dictionary<Guid, JsonObject> _publicationReceipts = new();
        internal Action? BeforePublication;
        internal bool DropNextWriteResponse;
        internal bool CommitDroppedWrite;
        internal long RemoteRevision => Remote?["remoteRevision"]!.GetValue<long>() ?? 0;
        internal string? RemoteToken => Remote?["serverToken"]!.GetValue<string>();
        internal string? RemoteDigest => Remote?["workspaceContinuationDigest"]!.GetValue<string>();

        private RoamingFixture(Chummer.Presentation.IOwnerBoundWorkspaceRuleEnvironmentClient? environment,
            bool configurePublicationStorage, string? retainedDirectory = null)
        {
            _preserveState = retainedDirectory is not null;
            _directory = retainedDirectory is null ? System.IO.Directory.CreateTempSubdirectory("android-continuation-roaming-")
                : new DirectoryInfo(retainedDirectory);
            if (File.Exists(Path.Combine(Directory, "server.json")))
            {
                var server = JsonNode.Parse(File.ReadAllText(Path.Combine(Directory, "server.json")))!;
                Remote = server["remote"]!.DeepClone().AsObject();
                foreach (var receipt in server["receipts"]!.AsObject())
                    _publicationReceipts.Add(Guid.Parse(receipt.Key), receipt.Value!.DeepClone().AsObject());
            }
            Store = new FileWorkspaceStore(Directory);
            Owners = new(Account.Owner);
            if (configurePublicationStorage)
            {
                Account.Account.GetType().GetMethod("ConfigureRuleEnvironmentTransfers",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(Account.Account, [Directory, (Func<FileWorkspaceStore>)(() => Store),
                        (Func<IOwnerContextLeaseAccessor>)(() => Owners)]);
            }
            Exporter = new(Store, Owners);
            Sync = new(Owners, Exporter, Account.Transport, Directory, environment);
            Account.ListResponse = () =>
            {
                var rows = new JsonArray();
                if (Remote is not null) rows.Add(Remote.DeepClone());
                HttpResponseMessage captured = ContinuationJsonResponse(new JsonObject { ["snapshots"] = rows });
                return captured;
            };
            Account.UpsertResponse = RespondToPublication;
        }

        private HttpResponseMessage RespondToPublication(HttpRequestMessage request)
        {
            PublicationRequests++;
            using JsonDocument wire = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            JsonElement envelope = wire.RootElement;
            Guid operation = envelope.GetProperty("operationId").GetGuid();
            string original = envelope.GetProperty("original").GetRawText();
            string digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(original)));
            bool recover = request.RequestUri!.AbsolutePath.EndsWith("/recover", StringComparison.Ordinal);

            if (_publicationReceipts.TryGetValue(operation, out var saved))
            {
                Require(recover && saved["originalRequestDigest"]!.GetValue<string>() == digest,
                    "An original publication was repeated or its immutable request changed.");
                return ContinuationJsonResponse(saved);
            }

            string receiptDigest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{operation:D}:{digest}")));
            var response = new JsonObject
            {
                ["operationId"] = operation.ToString(), ["workspaceId"] = Id.Value,
                ["originalRequestDigest"] = digest, ["requestDigest"] = receiptDigest, ["status"] = "unresolved"
            };
            if (recover)
                return ContinuationJsonResponse(response);

            Require(request.RequestUri.AbsolutePath.EndsWith("/publish", StringComparison.Ordinal),
                "Expected a signed original publication.");
            Upserts++;
            BeforePublication?.Invoke();
            BeforePublication = null;
            var body = JsonNode.Parse(original)!.AsObject();
            long expected = body["expectedRemoteRevision"]!.GetValue<long>();
            string? token = body["expectedServerToken"]?.GetValue<string>();
            Preconditions.Add((expected, token));
            if (expected != RemoteRevision || token != RemoteToken)
            {
                response["status"] = "conflicted";
                response["rejectionStatusCode"] = 409;
                _publicationReceipts.Add(operation, response);
                var conflict = ContinuationJsonResponse(response);
                conflict.StatusCode = HttpStatusCode.Conflict;
                return conflict;
            }

            bool drop = DropNextWriteResponse;
            DropNextWriteResponse = false;
            if (!drop || CommitDroppedWrite)
            {
                body["summary"] = new JsonObject();
                body["remoteRevision"] = RemoteRevision + 1;
                body["serverToken"] = RoamingServerToken(RemoteRevision + 1, Upserts);
                Remote = body;
                response["status"] = "committed";
                response["originalRemoteRevision"] = RemoteRevision;
                response["originalServerToken"] = RemoteToken;
                _publicationReceipts.Add(operation, response);
            }
            if (drop) throw new HttpRequestException("Simulated lost roaming response after possible server commit.");
            return ContinuationJsonResponse(response);
        }

        internal static async Task<RoamingFixture> CreateAsync(string? payload = null,
            Chummer.Presentation.IOwnerBoundWorkspaceRuleEnvironmentClient? environment = null, bool nativeImport = false,
            bool configurePublicationStorage = true, string? retainedDirectory = null)
        {
            var fixture = new RoamingFixture(environment, configurePublicationStorage, retainedDirectory);
            try
            {
                await fixture.Account.LinkAsync("subject", "roaming-grant-A");
                fixture.Stamp = fixture.Account.Owner.Capture();
                if (!nativeImport) Require(fixture.Store.CreateWorkspaceDocument(fixture.Stamp.Owner, fixture.Id,
                        new WorkspaceDocument(payload ?? "<character><name>Actual file-backed roaming runner</name></character>", "sr5")).Success
                    && fixture.Store.SaveCheckpoint(fixture.Stamp.Owner, fixture.Id, 1).Success,
                    "The real owner-scoped FileWorkspaceStore could not create the roaming fixture.");
                return fixture;
            }
            catch { fixture.Dispose(); throw; }
        }

        internal Task<DesktopWorkspaceRoamingResult> PublishAsync()
            => Sync.SynchronizeOutboundAsync(Stamp, Id, default).WaitAsync(TimeSpan.FromSeconds(10));

        internal WorkspaceContinuationExport Export()
        {
            var result = Exporter.Export(Stamp, Id);
            Require(result.Success && result.Value is not null, "The actual owner-leased Core continuation export failed.");
            return result.Value!;
        }

        internal void ChangeLocal(string name)
        {
            var read = Store.Get(Stamp.Owner, Id);
            Require(read.Success && Store.ReplaceWorkspaceDocument(Stamp.Owner, Id, read.Value!.ContentRevision,
                read.Value.Document with { State = read.Value.Document.State with
                    { Payload = "<character><name>" + name + "</name></character>" } }).Success,
                "The real FileWorkspaceStore did not commit the local revision used by the roaming test.");
        }

        internal void SetRemote(WorkspaceContinuationExport full)
        {
            long next = RemoteRevision + 1;
            JsonObject row = ContinuationRow(full);
            row["remoteRevision"] = next;
            row["serverToken"] = RoamingServerToken(next, Upserts + 100);
            Remote = row;
        }

        internal void AssertRemoteEqualsActualExport()
        {
            Require(Remote is not null && WorkspaceContinuationCodec.TryDecodeCandidate(
                    Encoding.UTF8.GetBytes(Remote["workspaceContinuation"]!.ToJsonString()), 512 * 1024, out var transported)
                && WorkspaceContinuationCodec.Encode(transported, 512 * 1024)
                    .SequenceEqual(WorkspaceContinuationCodec.Encode(Export(), 512 * 1024)),
                "The roaming adapter did not transmit the exact current real Core export.");
        }

        internal string LocalBytes() => JsonSerializer.Serialize(new FileWorkspaceStore(Directory).Get(Stamp.Owner, Id).Value);
        internal void SaveServer()
        {
            var receipts = new JsonObject();
            foreach (var receipt in _publicationReceipts) receipts[receipt.Key.ToString()] = receipt.Value.DeepClone();
            File.WriteAllText(Path.Combine(Directory, "server.json"), new JsonObject
                { ["remote"] = Remote!.DeepClone(), ["receipts"] = receipts }.ToJsonString());
        }
        public void Dispose() { Account.Dispose(); if (!_preserveState) _directory.Delete(recursive: true); }
        private static string RoamingServerToken(long revision, int sequence)
            => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"roaming-test:{revision}:{sequence}")));
    }

    // Observation only: admission and thread-affine exclusion still come from
    // the real Android account credential authority used by the HTTP transport.
    private sealed class RoamingOwnerObserver(IOwnerContextLeaseAccessor inner) : IOwnerContextLeaseAccessor
    {
        internal int Attempts;
        internal int Active;
        public OwnerScope Current => inner.Current;
        public OwnerContextStamp Capture() => inner.Capture();
        public bool TryAcquire(OwnerContextStamp expected, [NotNullWhen(true)] out IOwnerContextLease? lease)
        {
            Attempts++;
            lease = null;
            if (!inner.TryAcquire(expected, out var actual)) return false;
            Interlocked.Increment(ref Active);
            lease = new ObservedLease(actual, this);
            return true;
        }
        private sealed class ObservedLease(IOwnerContextLease actual, RoamingOwnerObserver owner) : IOwnerContextLease
        {
            private bool _disposed;
            public OwnerContextStamp Stamp => actual.Stamp;
            public void Dispose()
            {
                if (_disposed) return;
                actual.Dispose();
                _disposed = true;
                Interlocked.Decrement(ref owner.Active);
            }
        }
    }
}
