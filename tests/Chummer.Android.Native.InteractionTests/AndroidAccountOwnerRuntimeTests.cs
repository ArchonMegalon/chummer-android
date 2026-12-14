using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Shell;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunShellInboundOwnerAdmission9852Async(string contentRoot)
    {
        await RunDeniedStartupHintObservation9879Async(contentRoot);
        foreach (bool linked in new[] { false, true })
            await RunStableInboundWriter9852Async(contentRoot, linked);
        await RunQueuedImportOwnerChecksAsync();
        await RunCancelledInboundWriter9852Async(contentRoot);
        await RunInboundOwnerAba9852Async(contentRoot);
    }

    private static async Task RunQueuedImportOwnerChecksAsync()
    {
        using var fixture = new ActualAccountFixture();
        await fixture.Owner.InitializeAsync();
        var gate = (SemaphoreSlim)typeof(AndroidAccountLinkService)
            .GetField("_credentialCommitGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Account)!;
        foreach (var scenario in new[] { "stable", "canceled", "owner-changed" })
        {
            var expected = fixture.Owner.Capture();
            using var cancellation = new CancellationTokenSource();
            using var started = new ManualResetEventSlim();
            await gate.WaitAsync();
            Task<bool> admission;
            try
            {
                admission = Task.Run(() =>
                {
                    started.Set();
                    if (!fixture.Owner.TryAcquireForImport(expected, cancellation.Token, out var lease)) return false;
                    using (lease)
                    {
                        Require(lease.Stamp == expected, "Queued import admitted a different owner.");
                        Require(!fixture.Owner.TryAcquireForImport(expected, cancellation.Token, out _),
                            "A nested import acquired a second owner lease.");
                        return true;
                    }
                });
                Require(started.Wait(TimeSpan.FromSeconds(5)), "The import worker did not start.");
                Require(!admission.IsCompleted, "Import did not wait for the credential writer.");
                if (scenario == "canceled") cancellation.Cancel();
                if (scenario == "owner-changed")
                {
                    fixture.Account.OwnerAuthority.Invalidate();
                    fixture.Account.OwnerAuthority.PublishLocal();
                }
            }
            finally { gate.Release(); }
            try
            {
                bool admitted = await admission.WaitAsync(TimeSpan.FromSeconds(5));
                Require(scenario != "canceled" && admitted == (scenario == "stable"),
                    "Import settled under the wrong owner or after cancellation.");
            }
            catch (OperationCanceledException) when (scenario == "canceled" && cancellation.IsCancellationRequested) { }
        }
    }

    private static async Task RunDeniedStartupHintObservation9879Async(string contentRoot)
    {
        using var account = new ActualAccountFixture();
        await account.Owner.InitializeAsync();
        var owner = account.Owner.Capture();
        var owners = new DeniedStartupOwner(account.Owner);
        var roaming = new InboundRoamingProbe9852(account);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            accountService: account.Account, persistenceRoaming: roaming, retainedRuleSources: true);
        var imported = await runtime.Client.ImportAsync(new WorkspaceImportDocument("""
            <character><name>Startup observation fixture</name><gameedition>SR5</gameedition>
            <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
            <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion>
            <appversion>5.225.0</appversion><created>True</created><karma>30</karma><nuyen>1000</nuyen>
            <improvements/><contacts/><expenses/></character>
            """, "sr5"), default);
        Require((await runtime.Client.SaveAsync(imported.Id, default)).Success,
            "Startup observation fixture did not save.");
        var shell = (IOwnerBoundShellStateClient)runtime.Client;
        await shell.SaveShellSessionAsync(owner, new Chummer.Contracts.Presentation.ShellSessionState(
            ActiveWorkspaceId: imported.Id.Value, ActiveTabId: "tab-info"), default);
        var before = SavedBytes();
        int requests = account.Requests, inbound = roaming.InboundCalls;
        int denied = 0, projected = 0, unknownReads = 0, selectedReads = 0;
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name == "Chummer.Startup.Shell8910",
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> options)
                => System.Diagnostics.ActivitySamplingResult.AllData,
            SampleUsingParentId = (ref System.Diagnostics.ActivityCreationOptions<string> options)
                => System.Diagnostics.ActivitySamplingResult.AllData,
            ActivityStarted = activity =>
            {
                if (activity.OperationName == "roster-selection-unknown-read") Interlocked.Increment(ref unknownReads);
                if (activity.OperationName == "roster-selected-read") Interlocked.Increment(ref selectedReads);
            }
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        owners.Deny = true;
        owners.BeforeFirstDenial = () => denied++;
        var startup = (Chummer.Presentation.IOwnerBoundWorkspaceStartupObservationClient)runtime.Client;
        await startup.ObserveStartupDisplayAsync(owner, async token =>
        {
            projected++;
            Require(denied == 1 && unknownReads == 0 && selectedReads == 0,
                "Denied optional hint read a workspace before live roster admission.");
            owners.Deny = false; // The same owner becomes readable; no request is replayed.
            var bootstrap = await shell.GetShellBootstrapAsync(owner, "sr5", token);
            var roster = await shell.ListWorkspacesAsync(owner, token);
            Require(bootstrap.ActiveWorkspaceId == imported.Id && bootstrap.Workspaces.Count == 1
                && roster.Count == 1 && roster[0].Id == imported.Id,
                "Recovered hint denial changed the runner selection or roster.");
            Require(unknownReads == 1 && selectedReads == 1,
                "Recovered hint denial lost the invocation's first-row display observation.");
            return true;
        }, default);
        // Disposal must end the observation. An ordinary later read admits itself.
        await shell.ListWorkspacesAsync(owner, default);
        Require(projected == 1 && unknownReads == 1 && selectedReads == 1
            && roaming.InboundCalls == inbound + 3 && account.Requests == requests
            && account.Owner.Capture() == owner,
            "Hint recovery replayed work, escaped its lifetime, or changed owner/transport.");
        var after = SavedBytes();
        Require(before.Count == after.Count && before.All(row => after.GetValueOrDefault(row.Key) == row.Value),
            "Hint recovery changed the original workspace/source bytes.");
        Console.WriteLine("PASS denied startup hint retains bounded roster observation and fresh ordinary reads");

        Dictionary<string, string> SavedBytes() => Directory.EnumerateDirectories(
                runtime.StateDirectory, "workspaces", SearchOption.AllDirectories)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            .ToDictionary(path => Path.GetRelativePath(runtime.StateDirectory, path),
                path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);
    }

    private static async Task RunStableInboundWriter9852Async(string contentRoot, bool linked)
    {
        using var account = new ActualAccountFixture();
        await account.Owner.InitializeAsync();
        if (linked) await account.LinkAsync("inbound-owner", "inbound-grant");
        var owner = account.Owner.Capture();
        var owners = new InboundOwnerProbe9852(account.Owner);
        var roaming = new InboundRoamingProbe9852(account);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            accountService: account.Account, persistenceRoaming: roaming, retainedRuleSources: true);
        var imported = await runtime.Client.ImportAsync(new WorkspaceImportDocument("""
            <character><name>Original inbound runner</name><gameedition>SR5</gameedition>
            <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
            <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion>
            <appversion>5.225.0</appversion><created>True</created><karma>30</karma><nuyen>1000</nuyen>
            <improvements/><contacts/><expenses/><notes>Keep the original runner.</notes></character>
            """, "sr5"), default);
        Require((await runtime.Client.SaveAsync(imported.Id, default)).Success, "Inbound fixture did not save.");
        var shell = (IOwnerBoundShellStateClient)runtime.Client;
        await shell.SaveShellSessionAsync(owner, new Chummer.Contracts.Presentation.ShellSessionState(
            ActiveWorkspaceId: imported.Id.Value, ActiveTabId: "tab-info"), default);
        runtime.Settings.Set("chummer.android.selected-workspace.v1", imported.Id.Value);
        var before = SavedBytes();
        Require(before.Count > 0, "Inbound fixture has no saved runner bytes.");
        int requests = account.Requests;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? writer = null;
        Task<Chummer.Contracts.Presentation.ShellBootstrapSnapshot>? reading = null;
        try
        {
            var startup = (Chummer.Presentation.IOwnerBoundWorkspaceStartupObservationClient)runtime.Client;
            var bootstrap = await startup.ObserveStartupDisplayAsync(owner, async token =>
            {
                // The real startup hint has already acquired AND disposed its lease.
                // This actual identity reread now holds the shared credential gate;
                // it republishes the identical local/linked authority when released.
                account.Metadata.BeforeReadAsync = _ => { entered.TrySetResult(); return release.Task; };
                writer = account.Owner.InitializeAsync();
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Require(!writer.IsCompleted && account.Owner.Capture() == owner,
                    "Fixture did not hold a real credential writer over a stable original owner.");
                // Check mutation admission BEFORE queueing the read: the real
                // executor serializes both, so waiting behind the read would
                // artificially hold the writer past the read's admission budget.
                bool mutationRefused = false;
                try
                {
                    await shell.SaveShellSessionAsync(owner,
                        new Chummer.Contracts.Presentation.ShellSessionState(
                            ActiveWorkspaceId: "wrong-selection", ActiveTabId: "tab-info"), token)
                        .WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch (InvalidOperationException) { mutationRefused = true; }
                Require(mutationRefused, "Read admission weakened the mutation's credential exclusion.");
                owners.ResetDenials();
                reading = shell.GetShellBootstrapAsync(owner, "sr5", token);
                try
                {
                    await owners.Denied.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(roaming.InboundCalls == 0, "Roaming began before original-owner admission.");
                    Console.WriteLine($"OBSERVE9854 stableOwner={account.Owner.Capture() == owner} writerPending={!writer.IsCompleted} mutationRefused={mutationRefused} inboundCalls={roaming.InboundCalls} linked={linked}");
                }
                finally { release.TrySetResult(); }
                await writer.WaitAsync(TimeSpan.FromSeconds(10));
                account.Metadata.BeforeReadAsync = null;
                // EXPECTED RED on source9831: the first denied inbound lease has
                // already faulted reading. Only the read-admission correction may
                // let this SAME request complete; there is no bootstrap retry here.
                return await reading.WaitAsync(TimeSpan.FromSeconds(10));
            }, default);
            Require(account.Owner.Capture() == owner && bootstrap.ActiveWorkspaceId == imported.Id
                && bootstrap.Workspaces.Any(row => row.Id == imported.Id) && roaming.InboundCalls == 1,
                "Stable writer prevented one complete original-owner bootstrap or replayed inbound.");
            Require(account.Requests == requests, "Read-only bootstrap contacted the account transport.");
            if (!linked)
            {
                await runtime.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(20));
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                var ready = runtime.Coordinator.CaptureInitialPhoneRouteReadiness();
                Require(ready.Kind == PhoneInitialRouteReadinessKind.Ready && ready.Owner == owner
                    && ready.WorkspaceId == imported.Id && ready.HasProfile
                    && runtime.Shell.State.Error is null && runtime.Presenter.State.Error is null,
                    "Admitted local bootstrap did not permit the original selected runner to recover.");
                Require(account.Requests == requests, "Local selected-runner recovery contacted Hub.");
            }
            var after = SavedBytes();
            Require(before.Count == after.Count && before.All(row => after.GetValueOrDefault(row.Key) == row.Value),
                "Inbound admission or selected-runner recovery modified original runner/source bytes.");
            Console.WriteLine($"PASS stable {(linked ? "linked" : "local")} credential writer admits original bootstrap without inbound replay");
        }
        finally
        {
            release.TrySetResult();
            if (writer is not null) await writer.WaitAsync(TimeSpan.FromSeconds(10));
            account.Metadata.BeforeReadAsync = null;
            if (reading is not null)
                try { await reading.WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (InvalidOperationException) { } // Drain the expected-red request before teardown.
        }

        Dictionary<string, string> SavedBytes() => Directory.EnumerateDirectories(
            runtime.StateDirectory, "workspaces", SearchOption.AllDirectories)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            .ToDictionary(path => Path.GetRelativePath(runtime.StateDirectory, path),
                path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);
    }

    private static async Task RunCancelledInboundWriter9852Async(string contentRoot)
    {
        using var account = new ActualAccountFixture();
        await account.Owner.InitializeAsync();
        var owner = account.Owner.Capture();
        var owners = new InboundOwnerProbe9852(account.Owner);
        var roaming = new InboundRoamingProbe9852(account);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            accountService: account.Account, persistenceRoaming: roaming);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        account.Metadata.BeforeReadAsync = _ => { entered.TrySetResult(); return release.Task; };
        Task writer = account.Owner.InitializeAsync();
        using var cancellation = new CancellationTokenSource();
        Task? reading = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            reading = ((IOwnerBoundShellStateClient)runtime.Client).GetShellBootstrapAsync(owner, "sr5", cancellation.Token);
            await owners.Denied.Task.WaitAsync(TimeSpan.FromSeconds(10));
            cancellation.Cancel();
            bool cancelled = false;
            try { await reading.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { cancelled = true; }
            Require(cancelled && !writer.IsCompleted && roaming.InboundCalls == 0
                && runtime.Shell.State.OwnerContext is null && account.Owner.Capture() == owner && account.Requests == 0,
                "Cancelled admission waited for the writer, published a shell, roamed or changed owner.");
        }
        finally
        {
            release.TrySetResult();
            await writer.WaitAsync(TimeSpan.FromSeconds(10));
            account.Metadata.BeforeReadAsync = null;
            if (reading is not null)
                try { await reading.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                catch (InvalidOperationException) { } // Drain the expected-red request before teardown.
        }
        Console.WriteLine("PASS cancelled inbound admission leaves writer and original owner intact without roaming");
    }

    private static async Task RunInboundOwnerAba9852Async(string contentRoot)
    {
        using var account = new ActualAccountFixture();
        await account.Owner.InitializeAsync();
        var original = account.Owner.Capture();
        var roaming = new InboundRoamingProbe9852(account);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: account.Owner,
            accountService: account.Account, persistenceRoaming: roaming);
        bool transitionCompleted = false;
        roaming.DuringInbound = async () =>
        {
            // Actual credential publishers must be able to run over this async
            // interval. They return Local with a NEW revision, never the old stamp.
            await account.LinkAsync("inbound-other-owner", "inbound-other-grant");
            await account.Account.UnlinkAsync();
            transitionCompleted = true;
        };
        var shell = (IOwnerBoundShellStateClient)runtime.Client;
        bool refused = false;
        try { await shell.GetShellBootstrapAsync(original, "sr5", default).WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (InvalidOperationException) { refused = true; }
        var current = account.Owner.Capture();
        Require(refused && transitionCompleted && current.IsValid && current.Owner == original.Owner && current != original
            && roaming.InboundCalls == 1 && runtime.Shell.State.OwnerContext is null,
            "Inbound A-B-A published a snapshot under the original revision or repeated roaming.");
        int requests = account.Requests;
        refused = false;
        try { await shell.GetShellBootstrapAsync(original, "sr5", default).WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (InvalidOperationException) { refused = true; }
        Require(refused && roaming.InboundCalls == 1 && account.Requests == requests,
            "Already stale original stamp reached inbound or replayed an account operation.");
        Console.WriteLine("PASS real credential publication during inbound preserves exact original A-B-A rejection");
    }

    // Observe real rejection only; never grant, substitute or make a lease reentrant.
    private sealed class InboundOwnerProbe9852(AndroidAccountOwnerContextAccessor actual) : IOwnerContextLeaseAccessor
    {
        public TaskCompletionSource Denied { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void ResetDenials() => Denied = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public OwnerScope Current => actual.Current;
        public OwnerContextStamp Capture() => actual.Capture();
        public bool TryAcquire(OwnerContextStamp expected,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IOwnerContextLease? lease)
        {
            bool admitted = actual.TryAcquire(expected, out lease);
            if (!admitted) Denied.TrySetResult();
            return admitted;
        }
    }

    private sealed class InboundRoamingProbe9852(ActualAccountFixture account)
        : Chummer.Desktop.Runtime.IDesktopWorkspaceRoamingSync
    {
        public int InboundCalls { get; private set; }
        public Func<Task>? DuringInbound { get; set; }
        public async Task<Chummer.Desktop.Runtime.DesktopWorkspaceRoamingResult> SynchronizeInboundAsync(
            OwnerScope owner, CancellationToken ct)
        {
            InboundCalls++;
            var original = account.Owner.Capture();
            bool admitted = account.Owner.TryAcquire(original, out var lease);
            Require(original.Owner == owner && admitted,
                "Inbound started under another owner or while the admission lease remained held.");
            using (lease)
                Require(!account.Owner.TryAcquire(original, out _), "Real Android gate became reentrant.");
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            if (DuringInbound is not null) await DuringInbound();
            else await account.Owner.InitializeAsync(ct); // A writer must also remain free AFTER the await.
            return new(Chummer.Desktop.Runtime.DesktopWorkspaceRoamingOutcome.Unavailable);
        }
        public Task<Chummer.Desktop.Runtime.DesktopWorkspaceRoamingResult> SynchronizeOutboundAsync(
            OwnerScope owner, CharacterWorkspaceId id, CancellationToken ct)
            => Task.FromResult(Chummer.Desktop.Runtime.DesktopWorkspaceRoamingResult.AlreadyCurrent(id));
    }

    public static async Task RunAndroidAccountOwnerCasesAsync(string contentRoot)
    {
        await RunAccountResumeAdmissionCasesAsync(contentRoot);
        await RunOpaqueAccountOwnerKeyCasesAsync();
        await RunUnknownAccountStartupCasesAsync(contentRoot);
        using var fixture = new ActualAccountFixture();
        Require(!fixture.Owner.Capture().IsValid, "An uninitialized Android account cannot mint Local owner authority.");
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: fixture.Owner,
            creationBootstrap: true, accountService: fixture.Account);
        await runtime.Coordinator.InitializeAsync();
        Require(fixture.Owner.Capture().Owner == OwnerScope.LocalSingleUser,
            "Native startup did not hydrate the actual device-local authority before Shell.");
        Require(runtime.Shell.State.OwnerContext == fixture.Owner.Capture(),
            "The actual Shell was not projected from the Android account owner.");
        Require(fixture.Requests == 0, "Device-local bootstrap cannot wait for or query Hub.");
        Console.WriteLine("PASS actual Android account → Core → Shell local startup");
        OwnerContextStamp local = fixture.Owner.Capture();
        await fixture.Account.InitializeAsync();
        await AwaitNativeAccountOwnerInitializationAsync(runtime, fixture, local);
        Require(fixture.Owner.Capture() == local,
            "Background account initialization invalidated an unchanged device-local owner.");
        CharacterWorkspaceId localRunner = await CreateActualAccountRunnerAsync(runtime, "Device-local runner");
        var activationGate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        OwnerContextStamp linked;
        await activationGate.WaitAsync();
        try
        {
            // Delay the real native initializer, not credential ownership. The
            // linked epoch must publish while the old Shell remains fenced.
            await fixture.LinkAsync("native-account-A", "native-grant-A");
            linked = fixture.Owner.Capture();
            Require(linked.IsValid && linked.Owner.Value ==
                "install-account-v1:2439e7738b045b5b21ad3d31b94018953bad614617b36b09adc7a790240aa752"
                && linked.AuthorityInstanceId == local.AuthorityInstanceId && linked.TransitionRevision > local.TransitionRevision,
                "Authenticated Android link did not become the exact Core owner.");
            Require(!fixture.Owner.TryAcquire(local, out _), "The old local stamp survived an actual account transition.");
            Require(NativeAccountInitializationField<int>(runtime, "_workspaceOwnerInitializationScheduled") == 1
                && runtime.Shell.State.OwnerContext == local && runtime.Presenter.State.Session.OwnerContext == local,
                "The delayed native owner initializer bypassed the activation gate: " + NativeAccountRuntimeDiagnostic(runtime, fixture));
        }
        finally { activationGate.Release(); }
        await AwaitNativeAccountOwnerInitializationAsync(runtime, fixture, linked);
        Console.WriteLine("PASS delayed native account transition joins automatic owner initialization without manual Shell/Presenter reinitialization");
        CharacterWorkspaceId linkedRunner = await CreateActualAccountRunnerAsync(runtime, "Account runner");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        // The unscoped overload is the trusted device-local store boundary;
        // passing LocalSingleUser to the remote-owner overload is rejected.
        Require(store.Get(localRunner).Success && !store.Get(linked.Owner, localRunner).Success
            && store.Get(linked.Owner, linkedRunner).Success && !store.Get(linkedRunner).Success,
            "Actual creation adopted or crossed device-local/account partitions.");
        string localBefore = JsonSerializer.Serialize(store.Get(localRunner).Value);
        await runtime.Presenter.UpdateMetadataAsync(new UpdateWorkspaceMetadata(
            "Saved account runner", "ACCOUNT", "Actual Android account-owned edit"), default);
        RequireNativeAccountDisplay(runtime, fixture, linked, linkedRunner, "before initial account save");
        await runtime.Coordinator.SaveAsync();
        var savedAccount = new FileWorkspaceStore(runtime.StateDirectory).Get(linked.Owner, linkedRunner).Value!;
        Require(runtime.Presenter.State.Error is null && savedAccount.SavedRevision == savedAccount.ContentRevision
            && savedAccount.Document.Content.Contains("Saved account runner", StringComparison.Ordinal)
            && JsonSerializer.Serialize(store.Get(localRunner).Value) == localBefore,
            "Actual Android account edit/save was not durably confined to its account partition.");
        string accountBefore = JsonSerializer.Serialize(savedAccount);
        Console.WriteLine("PASS actual Android grant → Core native creation in separate owner partitions");

        OwnerContextStamp returned;
        await activationGate.WaitAsync();
        try
        {
            Task unlink;
            int originalRequests = fixture.Requests;
            Require(fixture.Owner.TryAcquire(linked, out IOwnerContextLease? held), "Current owner lease unavailable.");
            using (held)
            {
                using var started = new ManualResetEventSlim();
                unlink = Task.Run(async () => { started.Set(); await fixture.Account.UnlinkAsync(); });
                Require(started.Wait(TimeSpan.FromSeconds(5)), "Unlink writer did not start.");
                var accountGate = (SemaphoreSlim)typeof(AndroidAccountLinkService).GetField("_gate",
                    BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fixture.Account)!;
                Require(SpinWait.SpinUntil(() => accountGate.CurrentCount == 0, TimeSpan.FromSeconds(5)),
                    "Unlink did not enter the actual account operation gate.");
                Require(!unlink.IsCompleted && fixture.Requests == originalRequests,
                    "Unlink crossed the live Core lease before credential/request admission.");
                Require(fixture.Owner.Capture() == linked && held!.Stamp == linked, "Live Core ownership changed during the lease.");
                Require(!fixture.Owner.TryAcquire(linked, out _), "A nested lease bypassed the credential exclusion gate.");
                // No await occurs between acquisition and release, as Core requires.
            }
            await unlink.WaitAsync(TimeSpan.FromSeconds(5));
            Require(fixture.Owner.Current == OwnerScope.LocalSingleUser && !fixture.Owner.TryAcquire(linked, out _),
                "Unlink did not retire the original grant stamp.");
            Require(runtime.Presenter.State.DisplayOwnerContext == linked,
                "The stale display negative control was rebound before the attempted unlink edit.");
            await runtime.Presenter.UpdateMetadataAsync(new UpdateWorkspaceMetadata(
                "Rejected stale account runner", "REJECTED", "After unlink"), default);
            Require(JsonSerializer.Serialize(store.Get(linked.Owner, linkedRunner).Value) == accountBefore
                && JsonSerializer.Serialize(store.Get(localRunner).Value) == localBefore,
                "An old account display mutated a runner after actual unlink.");
            Console.WriteLine("PASS actual credential writer waits for Core lease, then retires original ownership");

            await fixture.LinkAsync("native-account-A", "native-grant-A2");
            returned = fixture.Owner.Capture();
            Require(returned.Owner == linked.Owner && returned != linked && !fixture.Owner.TryAcquire(linked, out _),
                "Actual unlink/relink A-to-Local-to-A restored a stale epoch.");
            await fixture.Owner.InitializeAsync();
            Require(fixture.Owner.Capture() == returned, "A read-only local hydration unnecessarily invalidated an unchanged grant.");
            Require(runtime.Presenter.State.DisplayOwnerContext != returned && runtime.Presenter.State.Session.OwnerContext != returned,
                "The relink negative control acquired the new owner before explicit native reopening.");
            await runtime.Presenter.UpdateMetadataAsync(new UpdateWorkspaceMetadata(
                "Rejected old grant runner", "REJECTED", "After relink to the same account"), default);
            Require(JsonSerializer.Serialize(store.Get(linked.Owner, linkedRunner).Value) == accountBefore
                && JsonSerializer.Serialize(store.Get(localRunner).Value) == localBefore,
                "A stale original display was resurrected by relinking the same account.");
        }
        finally { activationGate.Release(); }
        await AwaitNativeAccountOwnerInitializationAsync(runtime, fixture, returned);
        var rosterItem = runtime.Coordinator.State.OpenWorkspaces.Single(item => item.Id == linkedRunner);
        NativeWorkspaceActivationReceipt? activation = await runtime.Coordinator.SwitchWorkspaceAsync(rosterItem);
        var reopenedBeforeEdit = new FileWorkspaceStore(runtime.StateDirectory).Get(returned.Owner, linkedRunner).Value
            ?? throw new InvalidOperationException("The native reopened runner is absent from its exact owner store.");
        Require(activation is { Kind: NativeWorkspaceActivationKind.WorkspaceSwitch }
            && activation.WorkspaceId == linkedRunner
            && runtime.Coordinator.IsWorkspaceActivationCurrent(activation, NativeWorkspaceActivationKind.WorkspaceSwitch)
            && runtime.Coordinator.State.ContentRevision == reopenedBeforeEdit.ContentRevision
            && runtime.Coordinator.State.SavedRevision == reopenedBeforeEdit.SavedRevision
            && JsonSerializer.Serialize(reopenedBeforeEdit) == accountBefore,
            "Native reopening did not return the exact current runner activation receipt: " + NativeAccountRuntimeDiagnostic(runtime, fixture));
        RequireNativeAccountDisplay(runtime, fixture, returned, linkedRunner, "after native account reopen");
        await runtime.Presenter.UpdateMetadataAsync(new UpdateWorkspaceMetadata(
            "Reopened account runner", "ACCOUNT", "Explicitly reopened after relink"), default);
        RequireNativeAccountDisplay(runtime, fixture, returned, linkedRunner, "before relinked account save");
        await runtime.Coordinator.SaveAsync();
        var reopened = new FileWorkspaceStore(runtime.StateDirectory).Get(returned.Owner, linkedRunner).Value!;
        Require(runtime.Presenter.State.Error is null && reopened.SavedRevision == reopened.ContentRevision
            && reopened.Document.Content.Contains("Reopened account runner", StringComparison.Ordinal)
            && JsonSerializer.Serialize(store.Get(localRunner).Value) == localBefore,
            "Explicit reopening under the new account grant did not restore correct edit/save authority.");
        Console.WriteLine("PASS actual Android account edit/save and stale unlink/relink display fencing");
        using (var restart = fixture.Restart())
        {
            Require(!restart.Owner.Capture().IsValid, "Restart acquired identity before secure-store hydration.");
            await restart.Owner.InitializeAsync();
            OwnerContextStamp restored = restart.Owner.Capture();
            Require(restored.Owner == returned.Owner && restored.AuthorityInstanceId != returned.AuthorityInstanceId
                && !restart.Owner.TryAcquire(returned, out _) && restart.Requests == 0,
                "Restart reused process authority or changed the persisted account owner.");
        }
        Console.WriteLine("PASS actual account ABA and new-process issuer isolation with zero-network hydration");

        using (var restart = fixture.Restart())
        {
            await restart.Owner.InitializeAsync();
            OwnerContextStamp beforeExpiry = restart.Owner.Capture();
            Require(restart.Owner.TryAcquire(beforeExpiry, out IOwnerContextLease? expiryLease), "Expiry control needs one live lease.");
            using (expiryLease)
            {
                restart.Clock.Now = DateTimeOffset.UtcNow.AddDays(31);
                Require(restart.Owner.Capture() == beforeExpiry && expiryLease!.Stamp == beforeExpiry,
                    "Clock expiry tore an already admitted synchronous Core operation.");
            }
            Require(!restart.Owner.Capture().IsValid && !restart.Owner.TryAcquire(beforeExpiry, out _),
                "Expired credentials renewed Core access after lease disposal.");
            bool denied = false;
            try { _ = restart.Owner.Current; } catch (InvalidOperationException) { denied = true; }
            Require(denied, "Unknown/expired Current silently returned a local owner.");
        }
        Console.WriteLine("PASS actual account expiry rejects new leases without tearing the admitted operation");

        foreach (bool missing in new[] { true, false })
        {
            string original = fixture.Metadata.Rows["chummer.account.grant-owner.v1"];
            if (missing) fixture.Metadata.Rows.Remove("chummer.account.grant-owner.v1");
            else fixture.Metadata.Rows["chummer.account.grant-owner.v1"] = "{corrupt";
            using (var restart = fixture.Restart())
            {
                try { await restart.Owner.InitializeAsync(); } catch (InvalidDataException) { }
                Require(!restart.Owner.Capture().IsValid && restart.Requests == 0,
                    "Legacy/corrupt owner material authorized a local fallback or performed a hidden network lookup.");
            }
            fixture.Metadata.Rows["chummer.account.grant-owner.v1"] = original;
        }
        Console.WriteLine("PASS actual legacy/corrupt account startup stays unknown rather than device-local");

        fixture.Metadata.Rows.Remove("chummer.account.grant-owner.v1");
        using (var restart = fixture.Restart())
        {
            await restart.Owner.InitializeAsync();
            Require(!restart.Owner.Capture().IsValid && restart.Requests == 0,
                "Legacy local hydration invented an owner before authenticated status.");
            await restart.Account.InitializeAsync();
            OwnerContextStamp migrated = restart.Owner.Capture();
            Require(restart.Account.Snapshot.IsLinked && migrated.IsValid && migrated.Owner == returned.Owner
                && migrated.AuthorityInstanceId != returned.AuthorityInstanceId && restart.Requests == 1,
                "Real account status did not hydrate the original stable Core owner on restart.");
            Require(!restart.Owner.TryAcquire(returned, out _)
                && store.Get(migrated.Owner, linkedRunner).Success && store.Get(localRunner).Success,
                "Legacy owner migration revived an old process stamp or moved durable runners.");
            await restart.Account.InitializeAsync();
            Require(restart.Owner.Capture() == migrated,
                "Repeated authenticated status retired an unchanged Core owner epoch.");
        }
        Console.WriteLine("PASS actual legacy grant → authenticated status → same Core partition, fresh process authority");

        fixture.Subject = "native-account-B";
        fixture.NextGrant = "native-grant-B";
        await fixture.Account.BeginLinkAsync();
        bool interrupted = false;
        fixture.Metadata.BeforeWrite = key =>
        {
            if (key != "chummer.account.grant-owner.v1" || interrupted) return;
            interrupted = true;
            throw new IOException("Injected owner metadata write failure.");
        };
        await fixture.Account.ResumePendingLinkAsync();
        Require(interrupted && !fixture.Account.Snapshot.IsLinked && !fixture.Owner.Capture().IsValid,
            "A torn grant commit exposed old or partial Core authority.");
        fixture.Metadata.BeforeWrite = null;
        int calls = fixture.Requests;
        await fixture.Owner.InitializeAsync();
        Require(fixture.Owner.Current.Value ==
            "install-account-v1:52be106c25f3a9ebd622d7426ce4a4d461991f05282f8f929f70f3d094f5ef1b" && fixture.Requests == calls
            && !fixture.Owner.TryAcquire(returned, out _), "Exact staged recovery failed to publish only the new committed account.");
        Require(store.Get(localRunner).Success && store.Get(linked.Owner, linkedRunner).Success,
            "Credential transitions deleted unrelated durable runner data.");
        Console.WriteLine("PASS actual torn credential commit → exact local recovery, no false Core authority or runner adoption");
    }

    private static async Task RunAccountLinkProgress9653Async()
    {
        foreach (bool cancel in new[] { false, true })
        {
            using var fixture = new ActualAccountFixture();
            await fixture.Account.BeginLinkAsync();
            Require(fixture.Account.Snapshot.IsPending, "The browser approval must remain a pending link.");
            string pending = fixture.Metadata.Rows["chummer.account.pending-state.v1"];
            var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.BeforePoll = async token => { observed.TrySetResult(); await release.Task.WaitAsync(token); };
            using var cancellation = new CancellationTokenSource();
            Task resume = fixture.Account.ResumePendingLinkAsync(cancellationToken: cancellation.Token);
            try
            {
                await observed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Require(fixture.Account.Snapshot.IsLoading && !fixture.Account.Snapshot.IsPending
                    && fixture.Account.Snapshot.Label.Contains("Linking", StringComparison.OrdinalIgnoreCase),
                    "A live account callback did not expose linking progress.");
                if (cancel)
                {
                    cancellation.Cancel();
                    try { await resume; throw new InvalidOperationException("Cancellation was swallowed."); }
                    catch (OperationCanceledException) { }
                    Require(fixture.Account.Snapshot.IsPending && !fixture.Account.Snapshot.IsLoading
                        && fixture.Metadata.Rows["chummer.account.pending-state.v1"] == pending && fixture.Requests == 1,
                        "Canceled progress remained busy, lost the original link or replayed its request.");
                }
                else
                {
                    release.TrySetResult();
                    await resume.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(fixture.Account.Snapshot.IsLinked && !fixture.Account.Snapshot.IsLoading && fixture.Requests == 1,
                        "Successful linking remained busy or sent another poll.");
                }
            }
            finally { release.TrySetResult(); }
        }
        Console.WriteLine("PASS account callback progress, success and cancellation with original pending identity retained.");
    }

    // Keep the real account card in place while simulating a browser that
    // returns without a Shell tab change or a full-page redraw.
    private sealed class ReturningMorePage(RunnerSessionCoordinator coordinator) : MorePage(coordinator)
    {
        protected override Task InitializeForAppearanceAsync(CancellationToken token) => Task.CompletedTask;
        protected override bool TryDeferCoordinatorRefresh() => true;
        protected override void Refresh()
            => typeof(MorePage).GetMethod("AddAccount", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(this, null);
    }

    private static async Task RunMoreLinkReturnAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var fixture = new ActualAccountFixture();
            await fixture.Owner.InitializeAsync();
            await fixture.Account.BeginLinkAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot,
                linkedOwners: fixture.Owner, accountService: fixture.Account);
            var page = new ReturningMorePage(runtime.Coordinator);
            var window = new Window(page);
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(10));
            IEnumerable<Button> Buttons() => IssuedElements(page).OfType<Button>();
            var old = Buttons().Single(b => b.AutomationId == "more-link-account");
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.BeforePoll = async token =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
            };
            Task resume = fixture.Account.ResumePendingLinkAsync();
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                ((Microsoft.Maui.IWindow)window).Activated();
                Require(!Buttons().Any(b => b.AutomationId == "more-link-account")
                    && IssuedElements(page).OfType<ActivityIndicator>().Any(x => x.IsRunning),
                    "The visible More card still offered a link while approval was being checked.");
                Task queued = fixture.Account.BeginLinkAsync();
                release.TrySetResult();
                await Task.WhenAll(resume, queued).WaitAsync(TimeSpan.FromSeconds(10));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(Buttons().Single(b => b.AutomationId == "more-refresh-account").IsEnabled
                    && !Buttons().Any(b => b.AutomationId == "more-link-account")
                    && !IssuedElements(page).OfType<ActivityIndicator>().Any(),
                    "A late browser approval needed another tab change to redraw More.");
                await ui.BeginAsyncVoid(() => ((IButtonController)old).SendClicked()).WaitAsync(TimeSpan.FromSeconds(5));
                ((Microsoft.Maui.IWindow)window).Resumed();
                Require(fixture.Account.Snapshot.IsLinked && fixture.Requests == 1
                    && Buttons().Count(b => b.AutomationId == "more-refresh-account") == 1,
                    "Returning or tapping an old button replayed linking or lost the new grant.");
            }
            finally
            {
                release.TrySetResult();
                IssuedPageLifecycle(page, "OnDisappearing");
            }
        });
    }

    public static async Task RunAccountResumeAdmissionCasesAsync(string contentRoot)
    {
        await RunAccountLinkProgress9653Async();
        await RunMoreLinkReturnAsync(contentRoot);
        Console.WriteLine("PASS visible More tracks pending approval through return, stale tap and late completion.");
        await RunAccountInitializationCancellationUiCaseAsync(contentRoot);
        const string stagedKey = "chummer.account.staged-grant-commit.v1";
        foreach (bool linked in new[] { false, true })
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            if (linked) await account.LinkAsync("resume-owner", "resume-grant");
            await using var runtime = new NativeRewardRuntime(contentRoot,
                linkedOwners: account.Owner, accountService: account.Account);
            var owner = account.Owner.Capture();
            int requests = account.Requests;
            var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            account.Metadata.BeforeReadAsync = async key =>
            {
                if (key != stagedKey) return;
                observed.TrySetResult();
                await release.Task;
            };
            Task resume = account.Account.ResumePendingLinkAsync();
            try
            {
                await observed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                // MainActivity.OnResume and local Shell startup really overlap.
                // A slow *empty* recovery probe must not claim credential-write
                // exclusion or reject this unchanged owner's local projection.
                var bootstrap = await ((IOwnerBoundShellStateClient)runtime.Client)
                    .GetShellBootstrapAsync(owner, "sr5", default).WaitAsync(TimeSpan.FromSeconds(10));
                Require(bootstrap.Workspaces.Count == 0 && account.Owner.Capture() == owner,
                    "No-op foreground recovery blocked or changed the original-owner Shell bootstrap.");
            }
            finally
            {
                release.TrySetResult();
                await resume.WaitAsync(TimeSpan.FromSeconds(10));
                account.Metadata.BeforeReadAsync = null;
            }
            Require(account.Owner.Capture() == owner && account.Requests == requests,
                "No-op foreground recovery changed owner authority or contacted Hub.");
            Console.WriteLine($"PASS actual {(linked ? "linked" : "local")} Shell bootstrap during empty account-resume probe");
        }

        using (var staged = new ActualAccountFixture())
        {
            await staged.Owner.InitializeAsync();
            var owner = staged.Owner.Capture();
            staged.Metadata.Rows[stagedKey] = "{malformed-stage";
            int stageReads = 0;
            var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            staged.Metadata.BeforeReadAsync = async key =>
            {
                if (key != stagedKey || Interlocked.Increment(ref stageReads) != 2) return;
                observed.TrySetResult();
                await release.Task;
            };
            Task resume = staged.Account.ResumePendingLinkAsync();
            try
            {
                await observed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                bool admitted = staged.Owner.TryAcquire(owner, out var lease);
                lease?.Dispose();
                Require(!admitted,
                    "A present stage bypassed credential exclusion during validation/recovery.");
            }
            finally
            {
                release.TrySetResult();
                await resume.WaitAsync(TimeSpan.FromSeconds(10));
            }
            Require(staged.Requests == 0, "Malformed local recovery contacted Hub.");
            Console.WriteLine("PASS present account stage is re-read under credential exclusion");
        }

        using var unreadable = new ActualAccountFixture();
        await unreadable.Owner.InitializeAsync();
        unreadable.Metadata.BeforeReadAsync = key => key == stagedKey
            ? Task.FromException(new IOException("Injected staged-account read failure"))
            : Task.CompletedTask;
        await unreadable.Account.ResumePendingLinkAsync();
        Require(!unreadable.Owner.Capture().IsValid && unreadable.Requests == 0,
            "Unreadable recovery metadata was mistaken for an empty stage and retained owner authority.");
        Console.WriteLine("PASS unreadable account-resume probe still invalidates owner authority");
    }

    private static async Task RunAccountInitializationCancellationUiCaseAsync(string contentRoot)
    {
        using var seed = new ActualAccountFixture();
        await seed.LinkAsync("canceled-check-owner", "canceled-check-grant");
        using var account = seed.Restart();
        await account.Owner.InitializeAsync();
        var owner = account.Owner.Capture();
        string credentials = JsonSerializer.Serialize(account.Metadata.Rows);
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var runtime = new NativeRewardRuntime(contentRoot,
                linkedOwners: account.Owner, accountService: account.Account);
            var page = new AccountPrivacyPage(runtime.Coordinator);
            void Refresh() => IssuedPageLifecycle(page, "Refresh");
            Button Button(string text) => IssuedElements(page).OfType<Button>()
                .Single(button => button.Text == text);
            Refresh();
            Require(account.Account.Snapshot.IsLoading && !Button("Link account").IsEnabled,
                "Account actions must remain unavailable while the initial check is pending.");
            using var cancellation = new CancellationTokenSource();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            account.Metadata.BeforeReadWithCancellationAsync = async (key, token) =>
            {
                if (key != "chummer.account.staged-grant-commit.v1") return;
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
            };
            Task check = account.Account.InitializeAsync(cancellation.Token);
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                cancellation.Cancel();
                bool canceled = false;
                try { await check.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (OperationCanceledException) { canceled = true; }
                Require(canceled && account.Requests == 0 && account.Owner.Capture() == owner
                    && JsonSerializer.Serialize(account.Metadata.Rows) == credentials,
                    "Canceled initialization changed the stored account, owner or contacted Hub.");
                Refresh();
                Require(!account.Account.Snapshot.IsLoading && Button("Link account").IsEnabled
                    && IssuedElements(page).OfType<Label>().Any(label => label.Text == "Account check canceled"),
                    "The actual account page stayed disabled/loading after cancellation.");
            }
            finally
            {
                account.Metadata.BeforeReadWithCancellationAsync = null;
                release.TrySetResult();
                await check.ContinueWith(_ => { }, TaskScheduler.Default).WaitAsync(TimeSpan.FromSeconds(5));
            }
            await account.Account.InitializeAsync();
            Refresh();
            Require(account.Account.Snapshot.IsLinked && Button("Unlink this device").IsEnabled
                && account.Owner.Capture() == owner && account.Requests == 1,
                "An explicit retry did not recover the original linked account controls.");
        });
        using var restart = account.Restart();
        await restart.Owner.InitializeAsync();
        await restart.Account.InitializeAsync();
        Require(restart.Account.Snapshot.IsLinked && restart.Owner.Current == owner.Owner
            && restart.Owner.Capture().AuthorityInstanceId != owner.AuthorityInstanceId,
            "Canceled initialization lost the durable grant on a fresh account-service instance.");
        Console.WriteLine("PASS actual MAUI account controls: pending → canceled → explicit retry, preserved credentials and fresh-instance reopen");
    }

    private static async Task RunOpaqueAccountOwnerKeyCasesAsync()
    {
        using var fixture = new ActualAccountFixture();
        Require(!fixture.Owner.Capture().IsValid, "Owner-key encoding invented an uninitialized account.");
        await fixture.Owner.InitializeAsync();
        Require(fixture.Owner.Current == OwnerScope.LocalSingleUser,
            "Owner-key encoding changed the explicit device-local identity.");
        var normalizedKeys = new HashSet<string>(StringComparer.Ordinal);
        // Interior whitespace is permitted by the existing wire contract;
        // padding remains rejected by the account-service admission tests.
        foreach (string subject in new[] { "opaque-A", "opaque-a", "opaque A", "opaque  A", "e\u0301", "\u00e9" })
        {
            await fixture.LinkAsync(subject, "owner-key-grant-" + normalizedKeys.Count);
            OwnerContextStamp linked = fixture.Owner.Capture();
            Require(linked.IsValid && !linked.Owner.UsesLocalSingleUserValue
                && linked.Owner.Value.StartsWith("install-account-v1:", StringComparison.Ordinal)
                && linked.Owner.Value == linked.Owner.NormalizedValue
                && normalizedKeys.Add(linked.Owner.NormalizedValue),
                "Distinct opaque subjects aliased after Core owner normalization.");
            Require(fixture.Owner.Capture() == linked, "An unchanged subject minted a different owner stamp.");
            using (var restart = fixture.Restart())
            {
                await restart.Owner.InitializeAsync();
                Require(restart.Owner.Current == linked.Owner && restart.Requests == 0
                    && restart.Owner.Capture().AuthorityInstanceId != linked.AuthorityInstanceId,
                    "Credential rehydration changed the exact subject's durable owner key.");
            }
            await fixture.LinkAsync(subject, "owner-key-replacement-grant-" + normalizedKeys.Count);
            OwnerContextStamp replacement = fixture.Owner.Capture();
            Require(replacement.Owner == linked.Owner && replacement != linked
                && replacement.TransitionRevision > linked.TransitionRevision
                && !fixture.Owner.TryAcquire(linked, out _),
                "A new grant changed the durable owner key or retained stale credential authority.");
        }
        Console.WriteLine("PASS actual opaque subject owner isolation, rehydration and credential-revision stability");
    }

    private static async Task RunUnknownAccountStartupCasesAsync(string contentRoot)
    {
        foreach (string mode in new[] { "online", "offline-retry", "corrupt-repair", "dispose", "cancel-startup" })
            await RunUnknownAccountStartupCaseAsync(contentRoot, mode);
    }

    private static async Task RunUnknownAccountStartupCaseAsync(string contentRoot, string mode)
    {
        using var seed = new ActualAccountFixture();
        await seed.Account.InitializeAsync();
        await seed.LinkAsync("startup-account", "startup-grant");
        seed.Metadata.Rows.Remove("chummer.account.grant-owner.v1");
        if (mode == "corrupt-repair") seed.Metadata.Rows["chummer.account.grant-owner.v1"] = "{corrupt";
        using var restart = seed.Restart();
        var statusStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStatus = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        restart.BeforeStatus = async ct =>
        {
            statusStarted.TrySetResult();
            await releaseStatus.Task.WaitAsync(ct);
            if (mode == "offline-retry") throw new HttpRequestException("Synthetic offline status");
        };
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: restart.Owner,
            creationBootstrap: true, accountService: restart.Account);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runtime.Coordinator.Changed += (_, _) =>
        {
            OwnerContextStamp owner = restart.Owner.Capture();
            if (owner.IsValid && runtime.Shell.State.OwnerContext == owner
                && runtime.Presenter.State.Session.OwnerContext == owner
                && !runtime.Coordinator.IsBusy && runtime.Presenter.State.Error is null)
                ready.TrySetResult();
        };
        try
        {
            if (mode == "cancel-startup")
            {
                using var cancellation = new CancellationTokenSource();
                cancellation.Cancel();
                bool canceled = false;
                try { await runtime.Coordinator.InitializeAsync(cancellation.Token); }
                catch (OperationCanceledException) { canceled = true; }
                Require(canceled && restart.Requests == 0 && !restart.Owner.Capture().IsValid,
                    "Canceled startup performed account recovery or swallowed cancellation.");
            }
            await runtime.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Require(!restart.Owner.Capture().IsValid && runtime.Presenter.State.WorkspaceId is null
                && runtime.Presenter.State.OpenWorkspaces.Count == 0 && !runtime.Coordinator.IsBusy,
                "Unknown startup displayed a runner or stayed blocked on account validation.");
            if (mode == "corrupt-repair")
            {
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                Require(restart.Requests == 0 && !ready.Task.IsCompleted && !restart.Owner.Capture().IsValid,
                    "Corrupt local owner metadata reached Hub or bootstrapped a fallback owner.");
                restart.Metadata.Rows.Remove("chummer.account.grant-owner.v1");
            }
            else await statusStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (mode == "dispose") runtime.Coordinator.Dispose();
        }
        finally { releaseStatus.TrySetResult(); }
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        if (mode == "dispose")
        {
            Require(!ready.Task.IsCompleted && runtime.Presenter.State.WorkspaceId is null
                && runtime.Presenter.State.OpenWorkspaces.Count == 0,
                "Disposed startup published or reactivated a workspace from a late account response.");
            Console.WriteLine("PASS actual unknown account startup: dispose fences delayed authenticated status");
            return;
        }
        if (mode is "offline-retry" or "corrupt-repair")
        {
            Require(!ready.Task.IsCompleted && !restart.Owner.Capture().IsValid && !runtime.Coordinator.IsBusy,
                "Failed account recovery manufactured usable authority or left the app blocked.");
            restart.BeforeStatus = null;
            await restart.Account.InitializeAsync();
        }
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        OwnerContextStamp recovered = restart.Owner.Capture();
        Require(recovered.Owner.Value ==
            "install-account-v1:8c1efec2205519c46b77c7c9a34d2b8f70ba3cc65fb8f7241cb360c2d4807eae"
            && restart.Requests == (mode == "offline-retry" ? 2 : 1),
            "Automatic startup recovery invented an owner or repeated the authenticated status request.");
        CharacterWorkspaceId runner = await CreateActualAccountRunnerAsync(runtime, "Recovered startup runner");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        Require(store.Get(recovered.Owner, runner).Success && !store.Get(runner).Success,
            "Recovered startup created its runner under Local instead of the authenticated account.");
        Console.WriteLine($"PASS actual unknown account startup: {mode} → automatic owner-bound Shell → create");
    }

    private static Task AccountStartupTask(RunnerSessionCoordinator coordinator)
        => (Task?)typeof(RunnerSessionCoordinator).GetField("_accountInitialization",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)
            ?? throw new InvalidOperationException("The actual background account recovery was never started.");

    private static T NativeAccountInitializationField<T>(NativeRewardRuntime runtime, string name)
        => (T)typeof(RunnerSessionCoordinator).GetField(name,
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;

    private static string NativeAccountRuntimeDiagnostic(NativeRewardRuntime runtime, ActualAccountFixture fixture)
        => JsonSerializer.Serialize(new
        {
            CurrentOwner = fixture.Owner.Capture(),
            ShellOwner = runtime.Shell.State.OwnerContext,
            SessionOwner = runtime.Presenter.State.Session.OwnerContext,
            runtime.Presenter.State.DisplayOwnerContext,
            runtime.Presenter.State.WorkspaceId,
            runtime.Presenter.State.ContentRevision,
            runtime.Presenter.State.SavedRevision,
            runtime.Presenter.State.Error,
            ShellError = runtime.Shell.State.Error,
            runtime.Coordinator.IsBusy,
            Pending = NativeAccountInitializationField<bool>(runtime, "_workspaceOwnerInitializationPending"),
            Scheduled = NativeAccountInitializationField<int>(runtime, "_workspaceOwnerInitializationScheduled"),
            Requested = NativeAccountInitializationField<int>(runtime, "_workspaceOwnerInitializationRequested")
        });

    private static async Task AwaitNativeAccountOwnerInitializationAsync(NativeRewardRuntime runtime,
        ActualAccountFixture fixture, OwnerContextStamp expectedOwner)
    {
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            // Account mutations have been awaited and the activation gate has
            // been released. Join the actual scheduled worker, including any
            // coalesced follow-up, not a possibly early Changed notification.
            while (NativeAccountInitializationField<int>(runtime, "_workspaceOwnerInitializationScheduled") != 0
                || NativeAccountInitializationField<int>(runtime, "_workspaceOwnerInitializationRequested") != 0)
                await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
        }
        catch (OperationCanceledException exception) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException("Native account owner initialization did not finish: "
                + NativeAccountRuntimeDiagnostic(runtime, fixture), exception);
        }
        Require(fixture.Owner.Capture() == expectedOwner
            && runtime.Shell.State.OwnerContext == expectedOwner
            && runtime.Presenter.State.Session.OwnerContext == expectedOwner
            && !NativeAccountInitializationField<bool>(runtime, "_workspaceOwnerInitializationPending")
            && !runtime.Coordinator.IsBusy && runtime.Presenter.State.Error is null && runtime.Shell.State.Error is null,
            "Actual native owner initialization did not establish the expected ready session: "
                + NativeAccountRuntimeDiagnostic(runtime, fixture));
    }

    private static void RequireNativeAccountDisplay(NativeRewardRuntime runtime, ActualAccountFixture fixture,
        OwnerContextStamp expectedOwner, CharacterWorkspaceId expectedWorkspace, string stage)
        => Require(fixture.Owner.Capture() == expectedOwner
            && runtime.Shell.State.OwnerContext == expectedOwner
            && runtime.Presenter.State.Session.OwnerContext == expectedOwner
            && runtime.Presenter.State.DisplayOwnerContext == expectedOwner
            && runtime.Presenter.State.WorkspaceId == expectedWorkspace
            && runtime.Presenter.State.ContentRevision > 0
            && runtime.Presenter.State.SavedRevision <= runtime.Presenter.State.ContentRevision
            && !runtime.Coordinator.IsBusy && runtime.Presenter.State.Error is null && runtime.Shell.State.Error is null,
            "Native account display is not current " + stage + ": " + NativeAccountRuntimeDiagnostic(runtime, fixture));

    private static async Task<CharacterWorkspaceId> CreateActualAccountRunnerAsync(NativeRewardRuntime runtime, string name)
    {
        await runtime.Coordinator.CreateRunnerAsync();
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", name, default);
        await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
        Require(runtime.Presenter.State.WorkspaceId is not null && runtime.Presenter.State.Error is null,
            "Actual account-owned native runner creation failed: " + runtime.Presenter.State.Error);
        return runtime.Presenter.State.WorkspaceId!.Value;
    }

    private sealed class ActualAccountFixture : IDisposable
    {
        private readonly IDisposable _transport;
        private readonly AccountDeviceKeys _keys = new();
        private readonly bool _ownsKeys;
        internal readonly AccountMetadata Metadata = new();
        internal readonly AccountClock Clock = new();
        internal AndroidAccountLinkService Account { get; }
        internal AndroidAccountOwnerContextAccessor Owner { get; }
        internal int Requests;
        internal string Subject = "native-account-A";
        internal string NextGrant = "native-grant-A";
        internal Func<CancellationToken, Task>? BeforeStatus;
        internal Func<CancellationToken, Task>? BeforePoll;

        internal ActualAccountFixture(AccountMetadata? metadata = null, AccountDeviceKeys? keys = null)
        {
            _ownsKeys = keys is null;
            if (metadata is not null) Metadata = metadata;
            if (keys is not null) _keys = keys;
            var authority = new AndroidAccountLinkKeyAuthority(_keys, Metadata);
            Type transportType = typeof(AndroidAccountLinkService).Assembly.GetType(
                "Chummer.Android.Platform.AndroidAccountLinkHttpTransport", throwOnError: true)!;
            object transport = Activator.CreateInstance(transportType,
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object?[] { new AccountHandler(RespondAsync), TimeSpan.FromSeconds(10) }, null)!;
            _transport = (IDisposable)transport;
            Account = (AndroidAccountLinkService)Activator.CreateInstance(typeof(AndroidAccountLinkService),
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object?[] { transport, new AccountSystem(), authority, Metadata,
                    (Func<string>)(() => "proof-owner"), (Func<string>)(() => "test-only"),
                    (Func<string>)(() => "x64"), Clock }, null)!;
            Owner = new(Account);
        }

        private async Task<HttpResponseMessage> RespondAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/status", StringComparison.Ordinal))
            {
                if (BeforeStatus is not null) await BeforeStatus(cancellationToken);
                using JsonDocument statusBody = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        installationId = statusBody.RootElement.GetProperty("installationId").GetString(),
                        grantId = request.Headers.GetValues("X-Chummer-Grant").Single(),
                        status = "active", subjectId = Subject,
                        issuedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1),
                        expiresAtUtc = DateTimeOffset.Parse(Metadata.Rows["chummer.account.installation-grant-expiry.v1"],
                            System.Globalization.CultureInfo.InvariantCulture),
                        observedAtUtc = DateTimeOffset.UtcNow
                    }), Encoding.UTF8, "application/json")
                };
            }
            if (path.EndsWith("/revoke", StringComparison.Ordinal))
                return new(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            if (BeforePoll is not null) await BeforePoll(cancellationToken);
            using JsonDocument body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            string install = body.RootElement.GetProperty("installationId").GetString()!;
            string operation = body.RootElement.GetProperty("operationId").GetString()!;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    installation = new { installationId = install, grantId = NextGrant, subjectId = Subject, status = "active" },
                    grant = new { installationId = install, grantId = NextGrant, status = "active",
                        issuedAtUtc = DateTimeOffset.UtcNow, expiresAtUtc = DateTimeOffset.UtcNow.AddDays(30) },
                    alreadyClaimed = false, rotated = true, operationId = operation, grantTransport = "android-linked-v2"
                }), Encoding.UTF8, "application/json")
            };
            response.Headers.TryAddWithoutValidation("Authorization", "Bearer native-owner-test-token");
            response.Headers.TryAddWithoutValidation("X-Chummer-Grant", NextGrant);
            return response;
        }

        internal async Task LinkAsync(string subject, string grant)
        {
            Subject = subject;
            NextGrant = grant;
            await Account.BeginLinkAsync();
            await Account.ResumePendingLinkAsync();
            Require(Account.Snapshot.IsLinked, "The real account service did not commit a test grant.");
        }

        internal ActualAccountFixture Restart() => new(Metadata, _keys) { Subject = Subject, NextGrant = NextGrant };
        public void Dispose() { _transport.Dispose(); if (_ownsKeys) _keys.Dispose(); }
    }

    private sealed class AccountMetadata : IAndroidAccountLinkKeyMetadataStore
    {
        internal readonly Dictionary<string, string> Rows = new(StringComparer.Ordinal);
        internal Action<string>? BeforeWrite;
        internal Func<string, Task>? BeforeReadAsync;
        internal Func<string, CancellationToken, Task>? BeforeReadWithCancellationAsync;
        public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (BeforeReadAsync is { } beforeRead) await beforeRead(key);
            if (BeforeReadWithCancellationAsync is { } cancellableRead) await cancellableRead(key, cancellationToken);
            lock (Rows) return Rows.GetValueOrDefault(key);
        }
        public Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); BeforeWrite?.Invoke(key); lock (Rows) Rows[key] = value; return Task.CompletedTask; }
        public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); BeforeWrite?.Invoke(key); lock (Rows) Rows.Remove(key); return Task.CompletedTask; }
    }

    private sealed class AccountClock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class AccountDeviceKeys : IAndroidDeviceKeyStore, IDisposable
    {
        private readonly Dictionary<string, RSA> _keys = new(StringComparer.Ordinal);
        public Task<AndroidDevicePublicKey> CreateAsync(string alias, CancellationToken cancellationToken = default)
        { _keys.Add(alias, RSA.Create(2048)); return GetPublicKeyAsync(alias, cancellationToken); }
        public Task<AndroidDevicePublicKey> GetPublicKeyAsync(string alias, CancellationToken cancellationToken = default)
            => Task.FromResult(_keys.TryGetValue(alias, out RSA? key)
                ? new AndroidDevicePublicKey(AndroidDeviceKeyAvailability.Available, Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()))
                : new AndroidDevicePublicKey(AndroidDeviceKeyAvailability.Missing));
        public Task<byte[]> SignAsync(string alias, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
            => Task.FromResult(_keys[alias].SignData(payload.Span, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        public Task DeleteAsync(string alias, CancellationToken cancellationToken = default)
        { if (_keys.Remove(alias, out RSA? key)) key.Dispose(); return Task.CompletedTask; }
        public void Dispose() { foreach (RSA key in _keys.Values) key.Dispose(); _keys.Clear(); }
    }

    private sealed class AccountHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }

    private sealed class AccountSystem : IAndroidSystemService
    {
        public Task<bool> OpenUriAsync(Uri uri) => Task.FromResult(true);
        public Task<AndroidUpdateCheckResult> CheckForUpdatesAsync() => Task.FromResult(AndroidUpdateCheckResult.Unavailable);
        public Task ShareTextAsync(string text) => Task.CompletedTask;
        public Task<bool> PrintPdfAsync(string name, string payload, string title, CancellationToken ct) => Task.FromResult(false);
    }
}
