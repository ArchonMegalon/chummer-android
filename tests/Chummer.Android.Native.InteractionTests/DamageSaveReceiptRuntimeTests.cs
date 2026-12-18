using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Extensions.DependencyInjection;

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
