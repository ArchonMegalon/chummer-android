using System.Text.Json;
using Chummer.Android.Native;

internal static partial class AfterRunAuthorityHarness
{
    private const string CheckpointKey = "sr5.after-run.settlement.checkpoint.v1";
    private const string OwnerKey = "sr5.career.mutation-owner.v2";
    private const string LegacyOwnerKey = "sr5.career.mutation-owner.v1";

    // Run each case in a fresh process: production uncertainty is intentionally
    // process-wide and has no test reset/retry escape hatch.
    public static async Task<int> RunDurabilityAsync(string[] args)
    {
        string mode = args[0];
        var disk = global::Android.Preferences.PreferenceManager.Store;
        disk.Open(args[1]);
        var editor = Editor(Input());
        var draft = Draft(editor);
        var presenter = new FakePresenter(Binding(41));
        int dispatches = 0;
        presenter.SettleHandler = _ => { dispatches++; return null; };
        var owner = new TestOwner(OwnerId);
        var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(owner, editor, () => presenter.Binding);
        var store = Sr5AfterRunSettlementCheckpointStore.CreateDefault(authority);
        var coordinator = new Sr5AfterRunSettlementCoordinator(presenter, owner);
        var owners = Sr5CareerMutationOwnerStore.CreateDefault();

        if (mode == "legacy" || mode == "partition")
        {
            var first = new Sr5CareerMutationOwner(1, Sr5CareerMutationDomains.AfterRunSettlement,
                WorkspaceId.Value, OwnerId, TransactionId, 2, 41, new string('a', 64));
            var second = first with { WorkspaceId = "other-runner", Domain = Sr5CareerMutationDomains.AttributeAdvance };
            if (mode == "legacy")
            {
                disk.Memory[LegacyOwnerKey] = JsonSerializer.Serialize(first);
                disk.PersistSetup();
            }
            var backend = new PreferencesSr5CareerMutationOwnerBackend().For(first);
            backend.Write(JsonSerializer.Serialize(first));
            if (mode == "legacy")
                Require(disk.Disk.ContainsKey(LegacyOwnerKey) && !disk.Disk.ContainsKey(OwnerKey), "Legacy key moved.");
            else
            {
                new PreferencesSr5CareerMutationOwnerBackend().For(second).Write(JsonSerializer.Serialize(second));
                Require(!owners.TryRunWhenUnowned(() => (true, ""), out _), "Unscoped cross-lane ownership disappeared.");
            }
            bool rejected = false;
            try { backend.Write(JsonSerializer.Serialize(second)); } catch (InvalidOperationException) { rejected = true; }
            Require(rejected, "Foreign runner write accepted.");
            var stale = new PreferencesSr5CareerMutationOwnerBackend(new(OwnerId, WorkspaceId.Value, () => false));
            rejected = false;
            try { stale.Remove(); } catch (InvalidOperationException) { rejected = true; }
            Require(rejected, "Stale owner removed a journal.");
            backend.Remove();
            Require(backend.Read() == "", "Owner removal failed.");
            if (mode == "partition")
                Require(new PreferencesSr5CareerMutationOwnerBackend().For(second).Read() == JsonSerializer.Serialize(second),
                    "Another runner's owner was removed.");
            else Require(!disk.Disk.ContainsKey(LegacyOwnerKey), "Legacy removal was not committed.");
            Console.WriteLine("PASS modeled " + mode + " keys, owner scope and durable removal");
            return 0;
        }

        if (mode == "reopen")
        {
            Require(store.TryReadOwnedRecovery(out var recovered, out string recoveryBlocker), recoveryBlocker);
            Require(recovered.Phase == Sr5CareerCheckpointPhase.Applying, "Applying did not survive modeled process reopen.");
            Require(!store.TryBeginApply(Sr5AfterRunSettlementCheckpointCas.From(recovered), out _, out _), "Reopen permitted redispatch.");
            Require(!owners.TryRunWhenUnowned(() => (true, ""), out _), "Reopen lost cross-lane owner.");
            var observed = await coordinator.ResolveAsync(recovered, store);
            Require(observed.Status == Sr5AfterRunSettlementRecoveryStatus.OutcomeUnknown && dispatches == 0,
                "Unavailable recovery dispatched or released the original action.");
            Console.WriteLine("PASS fresh-process modeled Applying recovery, unavailable lookup, no redispatch");
            return 0;
        }

        Require(store.TryCreate(Sr5AfterRunSettlementCheckpoint.FromDraft(draft), out var reviewed, out string blocker), blocker);
        // Model the completed earlier review save, including for the old Apply
        // implementation used as the failing negative control.
        disk.PersistSetup();
        var expected = Sr5AfterRunSettlementCheckpointCas.From(reviewed);
        Require(!Sr5DurablePreferences.RequiresRestart, "Successful review unexpectedly blocked settlement.");
        if (mode is "owner-false" or "checkpoint-false" or "checkpoint-throw")
        {
            string failedKey = mode == "owner-false" ? OwnerKey : CheckpointKey;
            disk.BeforeCommit = (key, _) => key != failedKey ? true
                : mode.EndsWith("throw") ? throw new IOException("Injected ambiguous commit") : false;
            bool began = store.TryBeginApply(expected, out var applying, out blocker);
            if (began) await coordinator.ApplyAsync(draft, applying, store);
            Require(!began && dispatches == 0, "FAILED DISK FENCE ALLOWED PRE-DISPATCH ACCEPTANCE.");
            Require(Sr5DurablePreferences.RequiresRestart, "Failed commit did not require process recovery.");
            int commits = disk.CommitCount;
            Require(!store.TryBeginApply(expected, out _, out _), "Failed cache write was accepted on retry.");
            Require(!Sr5CareerMutationOwnerStore.CreateDefault().TryRunWhenUnowned(() => (true, ""), out _),
                "Ambiguous ownership was treated as absent by a fresh store.");
            Require(!store.TryRead(out _, out var readBlocker) && !string.IsNullOrWhiteSpace(readBlocker),
                "Cache read falsely proved rollback durability.");
            Require(disk.CommitCount == commits, "Uncertain storage was replayed during rollback/retry.");
            if (failedKey == CheckpointKey)
                Require(disk.Disk.ContainsKey(OwnerKey), "Checkpoint failure released the committed owner.");
            Require(disk.Memory[failedKey] != disk.Disk.GetValueOrDefault(failedKey),
                "Failure model did not expose a dirty in-memory value.");
            Console.WriteLine("PASS modeled " + mode + ": zero dispatch, no cache acceptance/rollback release/retry");
            return 0;
        }

        Sr5AfterRunSettlementCheckpoint active;
        if (mode == "blocked")
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            disk.BeforeCommit = (key, _) =>
            {
                if (key == CheckpointKey) { entered.Set(); if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException(); }
                return true;
            };
            var pending = Task.Run(() =>
            {
                bool ok = store.TryBeginApply(expected, out var saved, out var why);
                return (ok, saved, why);
            });
            try
            {
                Require(entered.Wait(TimeSpan.FromSeconds(5)), "Commit did not reach the blocking model.");
                Require(!pending.IsCompleted && dispatches == 0, "Dispatch escaped a blocked fence.");
                await Task.Yield(); // Caller stays available while the disk fence is blocked.
            }
            finally { release.Set(); }
            var transition = await pending;
            Require(transition.ok, transition.why);
            active = transition.saved;
            disk.BeforeCommit = null;
        }
        else Require(store.TryBeginApply(expected, out active, out blocker), blocker);
        Require(disk.Disk.ContainsKey(OwnerKey) && disk.Disk[CheckpointKey] == JsonSerializer.Serialize(active),
            "PRE-DISPATCH READ-BACK WAS ACCEPTED WITHOUT OWNER AND APPLYING ON DISK.");
        Require(disk.ApplyCount == 0, "Critical storage used asynchronous Apply.");

        if (mode == "cancel")
        {
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            try { await coordinator.ApplyAsync(draft, active, store, cancel.Token); }
            catch (OperationCanceledException) { }
            Require(dispatches == 0 && !owners.TryRunWhenUnowned(() => (true, ""), out _), "Cancellation lost ownership or dispatched.");
        }
        else if (mode is "owner-remove-false" or "checkpoint-remove-false" or "remove-success")
        {
            var receipt = Receipt(draft);
            presenter.SettleHandler = command =>
            {
                dispatches++; presenter.Binding = Binding(42);
                return SuccessResult(draft, receipt, command, replayed: false);
            };
            var result = await coordinator.ApplyAsync(draft, active, store);
            if (mode == "owner-remove-false") disk.BeforeCommit = (key, remove) => !(key == OwnerKey && remove);
            bool resolved = store.TryRecordAuthoritativeResolution(Sr5AfterRunSettlementCheckpointCas.From(active),
                result.Resolution, out var applied, out blocker);
            if (mode == "owner-remove-false")
            {
                Require(!resolved && disk.Disk.ContainsKey(OwnerKey), "Failed owner removal looked durable.");
                Require(!owners.TryRunWhenUnowned(() => (true, ""), out _), "Removed memory owner opened another lane.");
                Require(!store.TryRead(out _, out _), "Failed removal left a trusted memory read.");
            }
            else
            {
                Require(resolved && !disk.Disk.ContainsKey(OwnerKey), blocker);
                if (mode == "checkpoint-remove-false") disk.BeforeCommit = (key, remove) => !(key == CheckpointKey && remove);
                bool removed = store.TryDeleteApplied(Sr5AfterRunSettlementCheckpointCas.From(applied), out blocker);
                Require(removed == (mode == "remove-success"), "Checkpoint removal result ignored commit failure.");
                Require(disk.Disk.ContainsKey(CheckpointKey) == !removed, "Checkpoint removal disk state is wrong.");
                if (!removed)
                {
                    Require(!store.TryRead(out _, out _), "Deleted cache looked durably absent.");
                    Require(!owners.TryRunWhenUnowned(() => (true, ""), out _), "Ambiguous removal opened another lane.");
                }
            }
            Require(dispatches == 1, "Removal changed command count.");
        }
        else
        {
            var result = await coordinator.ApplyAsync(draft, active, store);
            Require(dispatches == 1 && result.Status == Sr5AfterRunSettlementApplyStatus.OutcomeUnknown,
                "Successful fence did not allow exactly one original dispatch.");
            Require(!store.TryRecordAuthoritativeResolution(Sr5AfterRunSettlementCheckpointCas.From(active), result.Resolution, out _, out _),
                "Unknown outcome was resolved.");
            Require(!owners.TryRunWhenUnowned(() => (true, ""), out _), "Unknown outcome lost cross-lane ownership.");
        }
        Console.WriteLine("PASS modeled " + mode + ": checked disk fence, dispatch/ownership/removal boundaries");
        return 0;
    }
}
