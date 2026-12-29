using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Owners;
using Chummer.Infrastructure.Workspaces;
using Chummer.Infrastructure.Xml;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunGearRead9605Async(string contentRoot, string stateDirectory,
        string workspaceId, string baselineCatalogPath)
    {
        var queries = new XmlCharacterFileQueries(new CharacterFileService());
        var store = FileWorkspaceStore.CreateWithRetainedRuleSources(stateDirectory, queries);
        var owners = new LocalOwnerContextAccessor();
        var owner = owners.Capture();
        var id = new CharacterWorkspaceId(workspaceId);
        string record = Path.GetFullPath(Path.Combine(stateDirectory, "workspaces", workspaceId + ".json"));
        string archive = Directory.EnumerateFiles(Path.Combine(stateDirectory, "workspaces", ".retained-rule-sources"),
            "*.bin", SearchOption.AllDirectories).Single();
        byte[] original = File.ReadAllBytes(record), source = File.ReadAllBytes(archive);
        var resolver = new FileSystemCharacterSourceDataResolver(new FileSystemContentOverlayCatalogService(contentRoot, contentRoot, null));
        ICharacterCareerGearEquipmentService service = new WorkspaceCharacterCareerGearEquipmentService(store, resolver, owners);
        var display = (IWorkspaceCurrentDisplayStoreCapability)store;
        bool DisplayAvailable()
        {
            Require(owners.TryAcquire(owner, out var lease) && lease is not null, "Actual owner lease required.");
            using (lease) return display.GetCurrentDisplayWorkspace(owners, owner, lease!, id).Success;
        }
        var baseline = JsonSerializer.Deserialize<CharacterCareerGearEquipmentCatalog>(File.ReadAllBytes(baselineCatalogPath))!;
        var clock = Stopwatch.StartNew();
        var first = service.Read(owner, id, CancellationToken.None);
        Require(first is { Outcome: CharacterCareerGearEquipmentOutcome.Available, Catalog: not null, Error: null },
            "Current saved Gear catalog must be available.");
        var comparable = first.Catalog! with { Binding = first.Catalog.Binding with { RuntimeDigest = baseline.Binding.RuntimeDigest } };
        Require(CharacterCareerGearEquipmentTransaction.Same(comparable, baseline),
            "Optimization must preserve the complete catalog and binding except rebuilt runtime identity.");
        Console.WriteLine("GEAR_READ9605_TIMING " + JsonSerializer.Serialize(new { elapsedMs = clock.ElapsedMilliseconds, first.Catalog.Nodes.Count }));

        using (var alreadyCanceled = new CancellationTokenSource())
        {
            alreadyCanceled.Cancel();
            bool refused = false;
            try { service.Read(owner, id, alreadyCanceled.Token); }
            catch (OperationCanceledException) { refused = true; }
            Require(refused, "Pre-canceled Gear read must not begin work.");
        }
        var gateSync = typeof(FileWorkspaceStore).GetField("GateRegistrySync", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var gates = (IDictionary)typeof(FileWorkspaceStore).GetField("GateRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        bool Held()
        {
            lock (gateSync)
            {
                object? gate = gates[record];
                return gate is not null && ((SemaphoreSlim)gate.GetType().GetProperty("Semaphore")!.GetValue(gate)!).CurrentCount == 0;
            }
        }
        Task<CharacterCareerGearEquipmentReadResult> Start(CancellationToken token)
            => Task.Factory.StartNew(() => service.Read(owner, id, token), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
        async Task ExpectCanceled(Task<CharacterCareerGearEquipmentReadResult> task, string label)
        {
            bool canceled = false;
            try { await task.WaitAsync(TimeSpan.FromSeconds(3)); }
            catch (OperationCanceledException) { canceled = true; }
            Require(canceled, label + " must cancel, not return a stale catalog or an unavailable result.");
        }
        using (var holderCancellation = new CancellationTokenSource())
        using (var waiterCancellation = new CancellationTokenSource())
        {
            Task<CharacterCareerGearEquipmentReadResult> holder = Start(holderCancellation.Token);
            try
            {
                var wait = Stopwatch.StartNew();
                while (!Held() && !holder.IsCompleted && wait.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(5);
                Require(Held() && !holder.IsCompleted, "Observe the actual pending Gear workspace lease.");
                Task<CharacterCareerGearEquipmentReadResult> waiter = Start(waiterCancellation.Token);
                await Task.Delay(100);
                Require(!holder.IsCompleted, "The competing read must still own the lease for this cancellation case.");
                waiterCancellation.Cancel();
                await ExpectCanceled(waiter, "Gear read waiting on the workspace gate");
                var cancelClock = Stopwatch.StartNew();
                holderCancellation.Cancel();
                await ExpectCanceled(holder, "Gear read inside current-rule evaluation");
                Require(!Held(), "Canceled Gear read must release its workspace lease.");
                Console.WriteLine("GEAR_CANCEL9605_TIMING " + JsonSerializer.Serialize(new { releasedAfterMs = cancelClock.ElapsedMilliseconds }));
            }
            finally
            {
                holderCancellation.Cancel(); waiterCancellation.Cancel();
                try { await holder.WaitAsync(TimeSpan.FromSeconds(10)); } catch (OperationCanceledException) { }
            }
        }
        Require(DisplayAvailable(), "Returning to the parent after cancellation must admit the actual saved workspace.");

        using (var foreignLock = new FileStream(record + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (var cancellation = new CancellationTokenSource())
        {
            var pending = Start(cancellation.Token);
            var wait = Stopwatch.StartNew();
            while (!Held() && !pending.IsCompleted && wait.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(5);
            Require(Held() && !pending.IsCompleted, "Observe cross-process-file lease wait.");
            cancellation.Cancel();
            await ExpectCanceled(pending, "Gear read waiting on the file lease");
        }
        Require(service.Read(owner with { TransitionRevision = owner.TransitionRevision + 1 }, id,
            CancellationToken.None).Outcome == CharacterCareerGearEquipmentOutcome.Conflict, "Stale owner must remain refused.");
        foreach (bool alterSource in new[] { false, true })
        {
            string path = alterSource ? archive : record;
            byte[] bytes = alterSource ? source : original;
            DateTime timestamp = File.GetLastWriteTimeUtc(path);
            try
            {
                if (alterSource)
                {
                    byte[] changed = (byte[])source.Clone(); changed[changed.Length / 2] ^= 1;
                    File.WriteAllBytes(path, changed);
                }
                else
                {
                    var changed = JsonNode.Parse(original)!.AsObject();
                    changed["SavedRevision"] = changed["SavedRevision"]!.GetValue<long>() - 1;
                    File.WriteAllText(path, changed.ToJsonString());
                }
                Require(service.Read(owner, id, CancellationToken.None).Catalog is null,
                    "Changed saved record or retained source must not yield a Gear catalog.");
            }
            finally { File.WriteAllBytes(path, bytes); File.SetLastWriteTimeUtc(path, timestamp); }
        }
        Require(DisplayAvailable() && original.SequenceEqual(File.ReadAllBytes(record)) && source.SequenceEqual(File.ReadAllBytes(archive)),
            "Cancellation and refused reads must preserve the saved runner/source and release all leases.");
        Console.WriteLine("PASS Gear9605: exact catalog, pre/during/waiting cancellation, parent read recovery, stale owner and record/source refusal, unchanged saved data.");
    }

    public static async Task RunGearCancellation9605Async(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (Type pageType in new[] { typeof(Sr5BeforeRunGearPage), typeof(Sr5BeforeRunLoadoutsPage) })
            {
                using var gear = new CancelableGearRead9605();
                await using var runtime = new NativeRewardRuntime(contentRoot, beforeRunGearService: gear);
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync();
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var entry = typeof(RunnerSessionCoordinator).GetMethod("CaptureBeforeRunEntry", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(runtime.Coordinator, null)!;
                var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.BeforeRun);
                var parentNavigation = new NavigationPage(parent);
                await (Task)typeof(Sr5TableWizardPage).GetMethod("LoadBeforeRunConditionMonitorAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(parent, [entry, 0L, CancellationToken.None])!;
                object frame = typeof(Sr5TableWizardPage).GetField("_beforeRunGear", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(parent)!;
                object[] arguments = pageType == typeof(Sr5BeforeRunGearPage) ? [runtime.Coordinator, frame, null!] : [runtime.Coordinator, frame];
                var page = (NativePageBase)Activator.CreateInstance(pageType, BindingFlags.Instance | BindingFlags.NonPublic, null, arguments, null)!;
                var navigation = new NavigationPage(page);
                Task? pending = null;
                try
                {
                    pending = (Task)pageType.GetMethod("PrepareForAppearanceRefreshAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(page, [CancellationToken.None])!;
                    await gear.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    if (pageType == typeof(Sr5BeforeRunLoadoutsPage))
                    {
                        var displayed = IssuedElements(page).OfType<Label>().Select(label => label.Text ?? "").ToArray();
                        Require(!displayed.Any(text => text == "Presets unavailable"
                            || text.StartsWith("Equipment could not be loaded", StringComparison.Ordinal)),
                            "A pending Loadouts read must not present a terminal load failure.");
                        Require(IssuedElements(page).Any(element => element.AutomationId == "loadouts2510-progress"),
                            "A pending Loadouts read must expose its loading indicator.");
                    }
                    Console.WriteLine("GEAR_CANCEL9605_NATIVE_ENTERED " + pageType.Name + " legacy=" + gear.LegacyReadUsed);
                    IssuedPageLifecycle(page, "OnDisappearing");
                    bool canceled = false;
                    try { await pending.WaitAsync(TimeSpan.FromSeconds(1)); }
                    catch (OperationCanceledException) { canceled = true; }
                    Require(canceled && gear.CancellationObserved && !gear.LegacyReadUsed,
                        "Page departure must reach the service's actual read token.");
                    Require(gear.Reads == 1 && gear.Mutations == 0 && runtime.Coordinator.State.ContentRevision == 1
                        && runtime.Coordinator.State.SavedRevision == 1, "Canceling navigation must not replay or mutate.");
                    Console.WriteLine("PASS Gear9605 native managed departure: " + pageType.Name);
                }
                finally
                {
                    gear.Release();
                    if (pending is not null) try { await pending; } catch (OperationCanceledException) { }
                    IssuedPageLifecycle(parent, "OnDisappearing");
                    GC.KeepAlive(navigation); GC.KeepAlive(parentNavigation);
                }
            }
        });
    }

    public static async Task RunGearReturn9645Async(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var gear = new CancelableGearRead9605 { HoldCancelledCleanup = true };
            await using var runtime = new NativeRewardRuntime(contentRoot, beforeRunGearService: gear);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync(JournalAccountCareerRunner(contentRoot));
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var entry = typeof(RunnerSessionCoordinator).GetMethod("CaptureBeforeRunEntry", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(runtime.Coordinator, null)!;
            var prepare = typeof(RunnerSessionCoordinator).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(method => method.Name == "PrepareBeforeRunGearAsync" && method.GetParameters().Length == 2);
            var operations = (IWorkspaceOperationCoordinator)typeof(RunnerSessionCoordinator)
                .GetField("_workspaceOperationCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(runtime.Coordinator)!;
            using var cancel = new CancellationTokenSource();
            Task pending = (Task)prepare.Invoke(runtime.Coordinator, [entry, cancel.Token])!;
            Task<WorkspaceOperationExecution<bool>>? parent = null;
            bool overlapped = false;
            try
            {
                await gear.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                cancel.Cancel();
                await gear.CleanupEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var admitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                // Before Run's authority refresh uses this same production queue.
                parent = operations.RunCurrentAsync(runtime.Id, _ =>
                {
                    admitted.TrySetResult();
                    return Task.FromResult(true);
                }, CancellationToken.None);
                await Task.WhenAny(admitted.Task, Task.Delay(150));
                overlapped = admitted.Task.IsCompleted;
                Console.WriteLine("GEAR_RETURN9645_OVERLAP " + overlapped);
            }
            finally
            {
                gear.Release();
                try { await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (OperationCanceledException) { }
            }
            Require(parent is not null && (await parent.WaitAsync(TimeSpan.FromSeconds(5))).CanPublish,
                "Returning parent must resume after the old read releases its resources.");
            Require(!overlapped, "GEAR_RETURN_OVERLAPPED_CANCELLED_CORE_CLEANUP");

            // A queued page cancelled before admission must never invoke Core.
            var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<WorkspaceOperationExecution<bool>> blocker = operations.RunCurrentAsync(runtime.Id, async _ =>
            {
                held.TrySetResult();
                await release.Task;
                return true;
            }, CancellationToken.None);
            await held.Task;
            int reads = gear.Reads;
            using var queuedCancellation = new CancellationTokenSource();
            try
            {
                Task queued = (Task)prepare.Invoke(runtime.Coordinator, [entry, queuedCancellation.Token])!;
                queuedCancellation.Cancel();
                bool cancelled = false;
                try { await queued.WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (OperationCanceledException) { cancelled = true; }
                Require(cancelled && gear.Reads == reads, "A cancelled queued Gear read must not dispatch to Core.");
            }
            finally { release.TrySetResult(); await blocker; }

            // A synchronous preview cannot stop mid-call. A second page must queue behind
            // it until Core releases the owner, even after the first page disappears.
            var snapshot = runtime.Coordinator.CaptureBeforeRunEntry()
                ?? throw new InvalidOperationException("Expected a current Before Run entry.");
            var frame = new Sr5BeforeRunGearFrame(snapshot.Owner, snapshot.Runner,
                new CharacterCareerGearEquipmentCatalog(null!, [])
                {
                    WeaponSwaps = new([], []),
                    Autosofts = new([], [])
                }, null, null);
            Task Swap(CancellationToken token) => runtime.Coordinator.ReviewBeforeRunWeaponSwapAsync(frame,
                new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()), token);
            Task Assign(CancellationToken token) => runtime.Coordinator.ReviewBeforeRunAutosoftAsync(frame,
                new(Guid.NewGuid(), Guid.NewGuid()), token);

            async Task ExpectCancelled(Task preview)
            {
                try { await preview.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (OperationCanceledException) { return; }
                throw new InvalidOperationException("A cancelled equipment preview must not publish a command.");
            }

            async Task CheckDrain(Func<CancellationToken, Task> start, Func<CancellationToken, Task> next)
            {
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var finish = new ManualResetEventSlim();
                using var leaving = new CancellationTokenSource();
                using var queued = new CancellationTokenSource();
                int previews = 0;
                gear.OnPreview = () =>
                {
                    if (Interlocked.Increment(ref previews) != 1)
                        throw new InvalidOperationException("Preview overlapped the previous owner read.");
                    entered.TrySetResult();
                    if (!finish.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Held gear preview.");
                };
                Task first = start(leaving.Token);
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    leaving.Cancel();
                    Task second = next(queued.Token);
                    await Task.WhenAny(second, Task.Delay(150));
                    Require(!second.IsCompleted, "The next equipment page must wait for the in-flight preview.");
                    queued.Cancel();
                    await ExpectCancelled(second);
                    Require(previews == 1, "The cancelled queued page dispatched another preview.");
                }
                finally
                {
                    finish.Set();
                    await ExpectCancelled(first);
                    gear.OnPreview = null;
                }
            }
            await CheckDrain(Swap, Assign);
            await CheckDrain(Assign, Swap);

            // Returning parent performs an actual fresh condition read after drain.
            var readCondition = typeof(RunnerSessionCoordinator).GetMethod("LoadBeforeRunConditionMonitorAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var condition = (Task<CharacterConditionMonitorSection?>)readCondition.Invoke(runtime.Coordinator,
                [entry, (Func<bool>)(() => true), CancellationToken.None])!;
            Require(await condition.WaitAsync(TimeSpan.FromSeconds(30)) is not null,
                "The saved runner's condition must load after cancelled Gear cleanup.");
            Require(gear.Reads == 1 && gear.Mutations == 0
                && runtime.Coordinator.State.ContentRevision == 1 && runtime.Coordinator.State.SavedRevision == 1,
                "Returning and cancelling queued reads must preserve the saved runner without mutation.");
            Console.WriteLine("PASS Gear9645 cancelled Core drain, queued cancellation and fresh saved condition read");
        });
    }

    private sealed class CancelableGearRead9605 : ICharacterCareerGearEquipmentService, IDisposable
    {
        private readonly ManualResetEventSlim _release = new(false);
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CleanupEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool HoldCancelledCleanup;
        public int Reads, Mutations;
        public Action? OnPreview;
        public bool LegacyReadUsed, CancellationObserved;
        public CharacterCareerGearEquipmentReadResult Read(OwnerContextStamp owner, CharacterWorkspaceId id)
        { LegacyReadUsed = true; return Read(owner, id, CancellationToken.None); }
        public CharacterCareerGearEquipmentReadResult Read(OwnerContextStamp owner, CharacterWorkspaceId id, CancellationToken token)
        {
            Interlocked.Increment(ref Reads); Entered.TrySetResult();
            try { _release.Wait(token); }
            catch (OperationCanceledException)
            {
                CancellationObserved = true;
                if (HoldCancelledCleanup)
                {
                    CleanupEntered.TrySetResult();
                    _release.Wait();
                }
                throw;
            }
            return new(CharacterCareerGearEquipmentOutcome.Unavailable);
        }
        public CharacterCareerGearEquipmentPreviewResult Preview(OwnerContextStamp owner, CharacterCareerGearEquipmentBinding displayed,
            CharacterCareerGearEquipmentRequest request)
        {
            (OnPreview ?? throw new InvalidOperationException("Unexpected preview."))();
            return new(CharacterCareerGearEquipmentOutcome.Unavailable);
        }
        public CharacterCareerGearEquipmentResult Commit(OwnerContextStamp owner, CharacterCareerGearEquipmentCommand command,
            CancellationToken token = default) { Mutations++; throw new InvalidOperationException("Unexpected commit."); }
        public CharacterCareerGearEquipmentResult Lookup(OwnerContextStamp owner, string originalOwnerId, bool trustedLocalOwner,
            CharacterWorkspaceId workspace, Guid operationId, string commandDigest, string incarnationId, string slotGeneration)
            => throw new InvalidOperationException("Unexpected lookup.");
        public void Release() => _release.Set();
        public void Dispose() { _release.Set(); _release.Dispose(); }
    }
}
