using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunRunnerDeletionAsync(string contentRoot, string? exportState = null)
    {
        foreach (string scenario in new[] { "local", "linked", "dirty", "inactive", "cancel", "revision",
                     "owner-b", "owner-aba", "queued-aba", "queued-cancel" })
        {
            var owners = new ControlledLinkedOwner();
            OwnerScope originalOwner = scenario == "local" ? OwnerScope.LocalSingleUser : ContactsOwnerA;
            owners.Set(originalOwner);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            await runtime.LoadRunnerAsync();
            var target = runtime.Id;
            if (scenario == "dirty") await runtime.Presenter.UpdateMetadataAsync(PersistenceMetadata(), default);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = ReadPersistencePartition(store, originalOwner, target).Value!;
            foreach (OwnerScope owner in new[] { OwnerScope.LocalSingleUser, ContactsOwnerA, ContactsOwnerB })
                if (owner != originalOwner)
                    Require((owner.IsLocalSingleUser ? store.CreateWorkspaceDocument(target, original.Document)
                        : store.CreateWorkspaceDocument(owner, target, original.Document)).Success,
                        "Could not construct isolated same-ID runner partitions.");
            var second = await runtime.Client.ImportAsync(new WorkspaceImportDocument(
                original.Document.Content.Replace("Native reward runner", "Keep this runner", StringComparison.Ordinal), "sr5"), default);
            if (scenario == "inactive") await runtime.Presenter.LoadAsync(second.Id, default);
            var workspace = runtime.Coordinator.State.Session.FindWorkspace(target)!;
            NativeRunnerDeletionRequest request = runtime.Coordinator.CaptureRunnerDeletionRequest(workspace)
                ?? throw new InvalidOperationException("No deletion confirmation for the displayed runner.");
            Require(runtime.Coordinator.CaptureRunnerDeletionRequest(workspace with { }) is null,
                "A reconstructed roster item was treated as the rendered runner.");
            if (scenario == "revision") await runtime.Presenter.UpdateMetadataAsync(PersistenceMetadata(), default);
            var before = PersistencePartitionSnapshots(store, target);
            using var canceled = new CancellationTokenSource();
            var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
            bool queued = scenario.StartsWith("queued-", StringComparison.Ordinal);
            if (queued) await gate.WaitAsync();
            Task<bool>? pending = null;
            bool deleted = false;
            try
            {
                if (scenario is "owner-b" or "owner-aba") owners.Set(ContactsOwnerB);
                if (scenario == "owner-aba") owners.Set(ContactsOwnerA);
                pending = runtime.Coordinator.DeleteRunnerAsync(request, scenario != "cancel", canceled.Token);
                if (queued)
                {
                    Require(!pending.IsCompleted, "Deletion bypassed the workspace action queue.");
                    if (scenario == "queued-cancel") canceled.Cancel();
                    else { owners.Set(ContactsOwnerB); owners.Set(ContactsOwnerA); }
                }
            }
            finally { if (queued) gate.Release(); }
            try { deleted = await pending!.WaitAsync(TimeSpan.FromSeconds(20)); }
            catch (InvalidOperationException) { }
            catch (OperationCanceledException) when (canceled.IsCancellationRequested) { }
            var cold = new FileWorkspaceStore(runtime.StateDirectory);
            var after = PersistencePartitionSnapshots(cold, target);
            bool shouldDelete = scenario is "local" or "linked" or "dirty" or "inactive";
            Require(deleted == shouldDelete, "Wrong deletion outcome: " + scenario);
            Require(before.All(pair => pair.Key == originalOwner && shouldDelete
                    ? pair.Value != after[pair.Key] : pair.Value == after[pair.Key]),
                "Deletion changed the wrong runner/account or a canceled/stale target: " + scenario);
            Require(ReadPersistencePartition(cold, originalOwner, target).Success == !shouldDelete
                && ReadPersistencePartition(cold, originalOwner, second.Id).Success,
                "Cold local storage does not match deletion or lost the unrelated runner: " + scenario);
            if (shouldDelete)
            {
                Require(runtime.Coordinator.State.OpenWorkspaces.All(row => row.Id != target)
                    && runtime.Coordinator.State.WorkspaceId != target,
                    "Deleted runner remains in the active/session projection.");
                if (scenario == "inactive") Require(runtime.Coordinator.State.WorkspaceId == second.Id,
                    "Deleting an inactive runner closed the active runner.");
                await runtime.Presenter.LoadAsync(target, default);
                Require(runtime.Presenter.State.WorkspaceId != target
                    && !ReadPersistencePartition(new FileWorkspaceStore(runtime.StateDirectory), originalOwner, target).Success,
                    "Deleted runner reopened from retained view bytes.");
            }
            Require(!await runtime.Coordinator.DeleteRunnerAsync(request, true),
                "A used or canceled confirmation was replayed.");
            Require(owners.ActiveLeases == 0, "Deletion leaked an account lease.");
            Console.WriteLine("PASS runner deletion: " + scenario);
        }

        foreach (string change in new[] { "before-review", "during-review", "cancel", "different-revision", "owner-aba", "left-page" })
        {
            var owners = new ControlledLinkedOwner();
            owners.Set(ContactsOwnerA);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            await runtime.LoadRunnerAsync();
            var target = runtime.Id;
            var coordinator = runtime.Coordinator;
            var row = coordinator.State.Session.FindWorkspace(target)!;
            var gesture = coordinator.CaptureRunnerDeletionRequest(row)
                ?? throw new InvalidOperationException("Missing runner for the automatic refresh test.");
            int prompts = 0;
            bool present = true;
            async Task RebuildAsync()
            {
                await runtime.Presenter.LoadAsync(target, default);
                var next = coordinator.State.Session.FindWorkspace(target);
                Require(next is not null && !ReferenceEquals(row, next) && next.ContentRevision == row.ContentRevision,
                    "Expected the same stored runner with a newly rendered row.");
            }
            if (change is "before-review" or "cancel") await RebuildAsync();
            async Task<bool> ConfirmAsync()
            {
                prompts++;
                if (change == "during-review") await RebuildAsync();
                if (change == "different-revision")
                    await runtime.Presenter.UpdateMetadataAsync(PersistenceMetadata(), default);
                if (change == "owner-aba") { owners.Set(ContactsOwnerB); owners.Set(ContactsOwnerA); }
                if (change == "left-page") present = false;
                return change != "cancel";
            }
            bool deleted = false;
            try { deleted = await coordinator.DeleteRunnerFromListAsync(gesture, ConfirmAsync, () => present); }
            catch (InvalidOperationException) when (change is "different-revision" or "owner-aba") { }
            var disk = new FileWorkspaceStore(runtime.StateDirectory);
            bool shouldDelete = change is "before-review" or "during-review";
            Require(prompts == 1 && deleted == shouldDelete
                && ReadPersistencePartition(disk, ContactsOwnerA, target).Success == !shouldDelete,
                "Automatic refresh failed to retain the selected runner, owner, revision or consent: " + change);
            Require(!await coordinator.DeleteRunnerAsync(gesture, true), "The original request was reusable.");
            Console.WriteLine("PASS automatic runner deletion refresh " + change);
        }

        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await RunBusyRunnerDeletionAsync(contentRoot);
            await RunUnopenedRunnerDeletionAsync(contentRoot, ui);
            foreach (string decision in new[] { "cancel", "confirm", "departure" })
            {
                using var account = new ActualAccountFixture();
                await account.Account.InitializeAsync();
                await using var runtime = new NativeRewardRuntime(contentRoot,
                    linkedOwners: account.Owner, accountService: account.Account);
                await runtime.LoadRunnerAsync();
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                var target = runtime.Id;
                var page = new RunnersPage(runtime.Coordinator);
                var window = new Window(page);
                int confirmations = 0;
                using var alerts = new IssuedPageAlerts(page, window, args =>
                {
                    Require(args.Title == "Delete runner" && args.Accept == "Delete from device"
                        && args.Cancel == "Cancel" && args.Message!.Contains("Native reward runner", StringComparison.Ordinal)
                        && args.Message.Contains("Online copies", StringComparison.Ordinal),
                        "Deletion confirmation does not identify the runner and exact local-only scope.");
                    confirmations++;
                    if (decision == "departure") IssuedPageLifecycle(page, "OnDisappearing");
                    args.SetResult(decision != "cancel");
                });
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                var button = IssuedElements(page).OfType<Button>()
                    .Single(item => item.AutomationId == "home-delete-current-runner");
                Require(button.IsEnabled && button.Text == "Delete runner", "Home has no usable deletion action.");
                await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                Require(confirmations == 1 && new FileWorkspaceStore(runtime.StateDirectory).Get(target).Success
                    == (decision != "confirm"), "Actual Home deletion gesture ignored cancellation/confirmation/departure.");
                IssuedPageLifecycle(page, "OnDisappearing");
                Console.WriteLine("PASS actual MAUI Home deletion confirmation: " + decision);
            }
        });

        if (exportState is not null)
        {
            Require(!Directory.Exists(exportState), "Native smoke state destination already exists.");
            await using var runtime = new NativeRewardRuntime(contentRoot);
            for (int index = 1; index <= 7; index++)
                await runtime.LoadRunnerAsync(ContactsCreationXml
                    .Replace("<created>False</created>", "<created>True</created>", StringComparison.Ordinal)
                    .Replace("Contacts owner fixture", $"Delete smoke {index}", StringComparison.Ordinal));
            // Fixture state only, not real user data. A separate diagnostic app owns it.
            foreach (string file in Directory.EnumerateFiles(runtime.StateDirectory, "*", SearchOption.AllDirectories))
            {
                string destination = Path.Combine(exportState, Path.GetRelativePath(runtime.StateDirectory, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
            }
            Console.WriteLine("Exported seven synthetic saved runners for isolated API36 smoke.");
        }
    }

    private static async Task RunBusyRunnerDeletionAsync(string contentRoot)
    {
        foreach (string scenario in new[] { "idle", "still-busy", "cancel-wait", "cancel-review", "left-page",
                     "revision", "revision-aba", "owner-b", "owner-aba", "detached", "detached-aba", "replaced",
                     "queued-revision-aba", "queued-owner-aba", "queued-timeout", "review-busy", "busy-again", "lost-receipt" })
        {
            var owners = new ControlledLinkedOwner();
            owners.Set(ContactsOwnerA);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            await runtime.LoadRunnerAsync();
            var coordinator = runtime.Coordinator;
            var original = coordinator.State;
            var row = original.Session.FindWorkspace(runtime.Id)!;
            var gesture = coordinator.CaptureRunnerDeletionRequest(row)!;
            var before = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), runtime.Id);
            var presenter = DispatchProxy.Create<IRunnerDeletionPresenterProbe, RunnerDeletionPresenterProbe>();
            var probe = (RunnerDeletionPresenterProbe)presenter;
            probe.Inner = runtime.Presenter;
            probe.UiContext = SynchronizationContext.Current
                ?? throw new InvalidOperationException("Busy deletion test requires the UI context.");
            probe.LoseReceipt = scenario == "lost-receipt";
            var presenterField = typeof(RunnerSessionCoordinator).GetField("_presenter",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            presenterField.SetValue(coordinator, presenter);
            var clock = new RunnerDeletionClock();
            coordinator.RunnerDeletionTimeProvider = clock;
            using var cancellation = new CancellationTokenSource();
            var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
            bool queued = scenario.StartsWith("queued-", StringComparison.Ordinal);
            bool gateHeld = queued;
            if (queued) await gate.WaitAsync();
            int prompts = 0;
            bool present = true;
            bool deleted = false;
            Exception? failure = null;
            Task<bool>? pending = null;
            bool Current()
            {
                Require(ReferenceEquals(SynchronizationContext.Current, probe.UiContext),
                    "Deletion page-lifetime check left the UI context.");
                return present;
            }
            Task<bool> Confirm()
            {
                Require(ReferenceEquals(SynchronizationContext.Current, probe.UiContext)
                    && !coordinator.State.IsBusy, "Deletion confirmation ran busy or outside the UI context.");
                prompts++;
                if (scenario == "review-busy") probe.Publish(original with { IsBusy = true });
                else Require(probe.Refreshes == 1, "Busy deletion asked for consent before its single refresh.");
                if (scenario == "busy-again") probe.Publish(coordinator.State with { IsBusy = true });
                return Task.FromResult(scenario != "cancel-review");
            }
            void PublishRow(OpenWorkspaceState? replacement)
            {
                OpenWorkspaceState[] rows = replacement is null ? [] : [replacement];
                probe.Publish(original with
                {
                    IsBusy = true,
                    OpenWorkspaces = rows,
                    Session = original.Session with { OpenWorkspaces = rows }
                });
            }
            try
            {
                if (scenario != "review-busy") probe.Publish(original with { IsBusy = true });
                pending = coordinator.DeleteRunnerFromListAsync(gesture, Confirm, Current, cancellation.Token);
                Require(!pending.IsCompleted && probe.Subscriptions == 1 && clock.ActiveTimers == 1
                    && probe.Refreshes == 0 && probe.Deletions == 0 && prompts == (scenario == "review-busy" ? 1 : 0),
                    "Busy deletion failed to wait without refreshing, prompting or deleting: " + scenario);
                switch (scenario)
                {
                    case "still-busy":
                    case "queued-timeout":
                        clock.Expire();
                        break;
                    case "cancel-wait":
                        cancellation.Cancel();
                        break;
                    case "left-page":
                        present = false;
                        probe.Publish(null);
                        break;
                    case "revision":
                    case "revision-aba":
                    case "queued-revision-aba":
                        PublishRow(row with { ContentRevision = row.ContentRevision + 1 });
                        if (scenario != "revision") probe.Publish(null);
                        break;
                    case "owner-b":
                    case "owner-aba":
                    case "queued-owner-aba":
                        owners.Set(ContactsOwnerB);
                        probe.Publish(original with { IsBusy = true });
                        if (scenario != "owner-b") owners.Set(ContactsOwnerA);
                        probe.Publish(null);
                        break;
                    case "detached":
                    case "detached-aba":
                        PublishRow(null);
                        if (scenario == "detached-aba") probe.Publish(null);
                        break;
                    case "replaced":
                        PublishRow(row with { Name = "Replacement runner" });
                        break;
                    default:
                        probe.Publish(null);
                        break;
                }
                if (gateHeld && scenario != "queued-timeout") { gate.Release(); gateHeld = false; }
                try { deleted = await pending.WaitAsync(TimeSpan.FromSeconds(20)); }
                catch (Exception error) when (error is InvalidOperationException or OperationCanceledException or IOException)
                { failure = error; }

                bool shouldDelete = scenario is "idle" or "review-busy";
                bool dispatched = shouldDelete || scenario == "lost-receipt";
                bool reviewed = dispatched || scenario is "cancel-review" or "busy-again";
                Require(deleted == shouldDelete && prompts == (reviewed ? 1 : 0)
                    && probe.Refreshes == (reviewed ? 1 : 0) && probe.Deletions == (dispatched ? 1 : 0),
                    "Busy deletion did not preserve the single refresh, consent or dispatch: " + scenario);
                Require(ReadPersistencePartition(new FileWorkspaceStore(runtime.StateDirectory), ContactsOwnerA,
                    runtime.Id).Success == !dispatched, "Busy deletion changed unexpected stored bytes: " + scenario);
                var after = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), runtime.Id);
                Require(before.All(pair => pair.Key == ContactsOwnerA && dispatched
                        ? pair.Value != after[pair.Key] : pair.Value == after[pair.Key]),
                    "Busy deletion changed a canceled target or another owner's partition: " + scenario);
                Require(scenario == "cancel-wait" ? failure is OperationCanceledException
                    : scenario == "lost-receipt" ? failure is IOException
                    : shouldDelete || scenario is "cancel-review" or "left-page" ? failure is null
                    : failure is InvalidOperationException,
                    "Busy deletion returned the wrong failure: " + scenario);
                Require(probe.Subscriptions == 0 && clock.ActiveTimers == 0 && owners.ActiveLeases == 0,
                    "Busy deletion leaked a state subscription, timeout or owner lease: " + scenario);
                if (gateHeld) { gate.Release(); gateHeld = false; }
                Require(gate.Wait(0), "Busy deletion leaked the activation gate: " + scenario);
                gate.Release();
                Require(!await coordinator.DeleteRunnerAsync(gesture, true), "Busy deletion replayed the retained gesture.");
                Console.WriteLine("PASS busy runner deletion: " + scenario);
            }
            finally
            {
                cancellation.Cancel();
                if (gateHeld) gate.Release();
                if (pending is not null)
                    try { await pending.WaitAsync(TimeSpan.FromSeconds(20)); }
                    catch (Exception error) when (error is InvalidOperationException or OperationCanceledException or IOException) { }
                presenterField.SetValue(coordinator, runtime.Presenter);
            }
        }
    }

    private static async Task RunUnopenedRunnerDeletionAsync(string contentRoot, IssuedPageUiContext ui)
    {
        foreach (string scenario in new[] { "replaced", "busy-idle", "replaced-revision", "busy-idle-revision", "updated-time-revision" })
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: account.Owner,
                accountService: account.Account, localRosterMetadata: true);
            var imported = await runtime.Client.ImportAsync(new WorkspaceImportDocument(ContactsCreationXml
                .Replace("<created>False</created>", "<created>True</created>", StringComparison.Ordinal)
                .Replace("Contacts owner fixture", "Unopened deletion runner", StringComparison.Ordinal), "sr5"), default);
            var target = imported.Id;
            Require((await runtime.Client.SaveAsync(target, default)).Success, "Unopened deletion fixture did not save.");
            var coordinator = runtime.Coordinator;
            var page = new RunnersPage(coordinator);
            var window = new Window(page);
            try { await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(20)); }
            finally { IssuedPageLifecycle(page, "OnDisappearing"); }
            var original = coordinator.State;
            var row = original.Session.FindWorkspace(target)!;
            var stored = ReadPersistencePartition(new FileWorkspaceStore(runtime.StateDirectory), OwnerScope.LocalSingleUser, target).Value!;
            long revision = stored.ContentRevision;
            Require(original.Profile is null && original.WorkspaceId is null && !original.IsBusy
                && row.ContentRevision == 0 && row.SavedRevision == 0 && revision > 0,
                "Deletion fixture must be an unopened metadata summary backed by a positive stored revision.");

            var presenter = DispatchProxy.Create<IRunnerDeletionPresenterProbe, RunnerDeletionPresenterProbe>();
            var probe = (RunnerDeletionPresenterProbe)presenter;
            probe.Inner = runtime.Presenter;
            probe.UiContext = SynchronizationContext.Current
                ?? throw new InvalidOperationException("Unopened deletion test requires the UI context.");
            probe.ClearPublishedOnRefresh = true;
            var presenterField = typeof(RunnerSessionCoordinator).GetField("_presenter",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            presenterField.SetValue(coordinator, presenter);
            var clock = new RunnerDeletionClock();
            coordinator.RunnerDeletionTimeProvider = clock;
            using var cancellation = new CancellationTokenSource();
            bool busy = scenario.StartsWith("busy-", StringComparison.Ordinal);
            bool changedRevision = scenario.EndsWith("-revision", StringComparison.Ordinal);
            bool updatedTime = scenario == "updated-time-revision";
            var expected = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), target);
            int prompts = 0;
            Task<bool>? pending = null;
            void ChangeStoredRevision()
            {
                // The summary gets LastOpenedUtc from the record's file time. Exercise
                // both a visible change and two revisions sharing one filesystem tick.
                string path = Path.Combine(runtime.StateDirectory, "workspaces", target.Value + ".json");
                DateTime displayed = File.GetLastWriteTimeUtc(path);
                Require(displayed == row.LastOpenedUtc.UtcDateTime,
                    "The unopened summary did not reflect the original store timestamp.");
                var store = new FileWorkspaceStore(runtime.StateDirectory);
                Require(store.ReplaceWorkspaceDocument(target, revision, stored.Document).Success,
                    "Could not advance the unopened runner's stored revision.");
                File.SetLastWriteTimeUtc(path, updatedTime ? displayed.AddSeconds(2) : displayed);
                var cold = new FileWorkspaceStore(runtime.StateDirectory);
                Require(ReadPersistencePartition(cold, OwnerScope.LocalSingleUser, target).Value?.ContentRevision == revision + 1,
                    "The revision control did not change the stored runner.");
                expected = PersistencePartitionSnapshots(cold, target);
            }
            bool Current()
            {
                Require(ReferenceEquals(SynchronizationContext.Current, probe.UiContext),
                    "Unopened deletion page-lifetime check left the UI context.");
                return true;
            }
            Task<bool> ConfirmAsync()
            {
                prompts++;
                Require(prompts == 1 && ReferenceEquals(coordinator.State.Session.FindWorkspace(target), row)
                    && row.ContentRevision == 0 && probe.Refreshes == 0 && probe.Deletions == 0,
                    "Unopened deletion refreshed, dispatched or repeated consent before pinning the stored revision.");
                // Preparation has already pinned R before asking for consent.
                if (!busy && changedRevision) ChangeStoredRevision();
                var replacement = row with { };
                OpenWorkspaceState[] rows = [replacement];
                probe.Publish(busy ? original with { IsBusy = true } : original with
                {
                    OpenWorkspaces = rows,
                    Session = original.Session with { OpenWorkspaces = rows }
                });
                return Task.FromResult(true);
            }
            try
            {
                var gesture = coordinator.CaptureRunnerDeletionRequest(row)
                    ?? throw new InvalidOperationException("Missing unopened runner deletion gesture.");
                Require(gesture.ExpectedRevision == 0, "The unopened gesture invented a displayed revision.");
                pending = coordinator.DeleteRunnerFromListAsync(gesture, ConfirmAsync, Current, cancellation.Token);
                if (busy)
                {
                    // Reading the stored revision before consent can yield.
                    using var ready = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                    while (!pending.IsCompleted && probe.Subscriptions == 0)
                        await Task.Delay(10, ready.Token);
                    Require(!pending.IsCompleted && prompts == 1 && probe.Subscriptions == 1 && clock.ActiveTimers == 1
                        && probe.Refreshes == 0 && probe.Deletions == 0,
                        "A pinned unopened summary did not wait for idle before its stale retry: " + scenario);
                    if (changedRevision) ChangeStoredRevision();
                    probe.Publish(null);
                }
                bool deleted = false;
                Exception? failure = null;
                try { deleted = await pending.WaitAsync(TimeSpan.FromSeconds(20)); }
                catch (InvalidOperationException error) { failure = error; }
                bool shouldDelete = !changedRevision;
                Require(deleted == shouldDelete && (shouldDelete ? failure is null : failure is InvalidOperationException)
                    && prompts == 1 && probe.Refreshes == 1 && probe.Deletions == (shouldDelete ? 1 : 0)
                    && (shouldDelete ? probe.DeletionRevisions.SequenceEqual(new[] { revision }) : probe.DeletionRevisions.Count == 0),
                    "Unopened deletion failed to preserve the pinned revision, single refresh, consent or dispatch: " + scenario);
                var after = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), target);
                Require(expected.All(pair => pair.Key == OwnerScope.LocalSingleUser && shouldDelete
                        ? pair.Value != after[pair.Key] : pair.Value == after[pair.Key])
                    && ReadPersistencePartition(new FileWorkspaceStore(runtime.StateDirectory), OwnerScope.LocalSingleUser, target).Success == !shouldDelete,
                    "Unopened deletion removed a changed revision or changed another owner: " + scenario);
                if (changedRevision)
                {
                    var refreshed = coordinator.State.Session.FindWorkspace(target)!;
                    Require(refreshed.Name == row.Name && refreshed.Alias == row.Alias
                        && refreshed.ConflictState == row.ConflictState
                        && refreshed.LastOpenedUtc == (updatedTime ? row.LastOpenedUtc.AddSeconds(2) : row.LastOpenedUtc),
                        "Revision control changed the unopened runner's displayed identity unexpectedly: " + scenario);
                }
                Require(probe.Subscriptions == 0 && clock.ActiveTimers == 0,
                    "Unopened deletion leaked its busy wait subscription or timeout.");
                var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
                Require(gate.Wait(0), "Unopened deletion leaked the activation gate.");
                gate.Release();
                Require(!await coordinator.DeleteRunnerAsync(gesture, true)
                    && probe.Deletions == (shouldDelete ? 1 : 0) && prompts == 1,
                    "Unopened deletion replayed a retained gesture or consent.");
                Console.WriteLine("PASS unopened runner deletion refresh: " + scenario);
            }
            finally
            {
                cancellation.Cancel();
                if (pending is not null)
                    try { await pending.WaitAsync(TimeSpan.FromSeconds(20)); }
                    catch (Exception error) when (error is InvalidOperationException or OperationCanceledException or IOException) { }
                presenterField.SetValue(coordinator, runtime.Presenter);
            }
        }
    }

    private sealed class RunnerDeletionClock : TimeProvider
    {
        private readonly List<Timer> _timers = [];
        public int ActiveTimers => _timers.Count(timer => timer.Active);
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Require(dueTime == TimeSpan.FromSeconds(5) && period == Timeout.InfiniteTimeSpan,
                "Deletion wait must have one bounded, non-repeating timeout.");
            var timer = new Timer(callback, state);
            _timers.Add(timer);
            return timer;
        }
        public void Expire() => _timers.Single(timer => timer.Active).Fire();
        private sealed class Timer(TimerCallback callback, object? state) : ITimer
        {
            public bool Active { get; private set; } = true;
            public void Fire() { Active = false; callback(state); }
            public bool Change(TimeSpan dueTime, TimeSpan period)
            { Active = dueTime != Timeout.InfiniteTimeSpan; return true; }
            public void Dispose() => Active = false;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}

public interface IRunnerDeletionPresenterProbe : ICharacterOverviewPresenter, IOwnerBoundWorkspaceCleanupPresenter,
    IOwnerBoundWorkspaceRefreshPresenter, IOwnerBoundWorkspaceRosterRefreshPresenter { }

public class RunnerDeletionPresenterProbe : DispatchProxy
{
    internal ICharacterOverviewPresenter Inner = null!;
    internal SynchronizationContext UiContext = null!;
    internal bool LoseReceipt;
    internal bool ClearPublishedOnRefresh;
    internal readonly List<long> DeletionRevisions = [];
    internal int Refreshes, Deletions, Subscriptions;
    private CharacterOverviewState? _published;
    private event EventHandler? Changed;
    internal void Publish(CharacterOverviewState? state)
    { _published = state; Changed?.Invoke(this, EventArgs.Empty); }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        switch (method!.Name)
        {
            case "get_State": return _published ?? Inner.State;
            case "add_StateChanged":
                Changed += (EventHandler)args![0]!;
                Inner.StateChanged += (EventHandler)args[0]!;
                Subscriptions++;
                return null;
            case "remove_StateChanged":
                Changed -= (EventHandler)args![0]!;
                Inner.StateChanged -= (EventHandler)args[0]!;
                Subscriptions--;
                return null;
            // The metadata-only roster has no active document. Refresh takes
            // the InitializeAsync branch until the first runner is opened.
            case "InitializeAsync" when ClearPublishedOnRefresh:
            case nameof(IOwnerBoundWorkspaceRosterRefreshPresenter.TryRefreshRosterAsync):
                Refreshes++;
                if (ClearPublishedOnRefresh) _published = null;
                break;
            case nameof(IOwnerBoundWorkspaceCleanupPresenter.DeleteStoredWorkspaceAsync):
                Deletions++;
                DeletionRevisions.Add((long)args![2]!);
                return DeleteAsync(method, args);
        }
        return method.Invoke(Inner, args);
    }
    private async Task<WorkspaceStoredDeletionResult> DeleteAsync(MethodInfo method, object?[]? args)
    {
        if (!ReferenceEquals(SynchronizationContext.Current, UiContext))
            throw new InvalidOperationException("Deletion dispatch left the UI context.");
        var result = await (Task<WorkspaceStoredDeletionResult>)method.Invoke(Inner, args)!;
        if (LoseReceipt) throw new IOException("Synthetic lost deletion receipt after commit.");
        return result;
    }
}
