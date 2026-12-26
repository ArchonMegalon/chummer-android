using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Dispatching;

// Headless managed regressions, not Android input/dispatcher or account-custody
// evidence. The real account fixture uses a test HTTP handler and temporary keys.
// All mutation, owner leases, projections, and cold reads use actual Core/UI code.
internal static partial class AfterRunAuthorityHarness
{
    public static Task RunIssuedPageUiTimerCasesAsync() => IssuedPageUiContext.RunTimerCasesAsync();

    public static async Task RunIssuedArmConditionPageCasesAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var failures = new List<string>();
            int passed = 0;
            var cases = (from entry in new[] { "primary-arm", "condition-apply", "condition-clear" }
                         from scenario in new[] { "same", "owner-b", "owner-aba", "departure" }
                         select (entry, scenario)).Concat(new[]
                         {
                             ("condition-apply", "old-render"), ("condition-clear", "old-render"),
                             ("primary-arm", "unissued-copy")
                         }).ToArray();
            foreach (var (entry, scenario) in cases)
            {
                try
                {
                    await RunIssuedArmConditionPageCaseAsync(contentRoot, ui, entry, scenario);
                    passed++;
                    Console.WriteLine($"PASS actual issued page: {entry}/{scenario}");
                }
                catch (IssuedPageUnjoinedException) { throw; } // Never start another case over a live callback.
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    failures.Add($"{entry}/{scenario}: {error.Message}");
                    Console.WriteLine($"FAIL actual issued page: {entry}/{scenario}: {error}");
                    if (error.Message.StartsWith("SETUP", StringComparison.Ordinal) || error.InnerException is not null)
                        throw; // Never continue the batch after invalid setup/action infrastructure.
                }
            }
            Console.WriteLine($"ISSUED_PAGE_SUMMARY total={cases.Length} passed={passed} failed={failures.Count} skipped=0");
            Require(failures.Count == 0, "Original issued-page regression: " + string.Join("; ", failures));
        }); // The process scope owns the overall deadline; do not tear down a live UI pump.
    }

    private static async Task RunIssuedArmConditionPageCaseAsync(
        string contentRoot, IssuedPageUiContext ui, string entry, string scenario)
    {
        // Obtain both partition identities from the actual account service. These
        // controlled HTTP responses are fixture construction, not real Hub grants.
        using var account = new ActualAccountFixture();
        await account.Account.InitializeAsync();
        await account.LinkAsync("issued-page-B", "issued-page-grant-B-seed");
        OwnerScope ownerB = account.Owner.Capture().Owner;
        await account.Account.UnlinkAsync();
        await account.LinkAsync("issued-page-A", "issued-page-grant-A-seed");
        OwnerScope ownerA = account.Owner.Capture().Owner;
        Require(ownerA != ownerB && ownerA != OwnerScope.LocalSingleUser,
            "SETUP: real account fixture did not produce distinct linked owners.");
        await using var runtime = new NativeRewardRuntime(contentRoot,
            linkedOwners: account.Owner, accountService: account.Account);
        await runtime.Coordinator.InitializeAsync();
        await AwaitNativeAccountOwnerInitializationAsync(runtime, account, account.Owner.Capture());
        await runtime.LoadRunnerAsync("""
            <character><name>Issued owner page</name><gameedition>SR5</gameedition>
            <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
            <metatype>Human</metatype><buildmethod>Priority</buildmethod>
            <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
            <created>True</created><karma>30</karma><nuyen>1000</nuyen>
            <streetcred>10</streetcred><notoriety>4</notoriety><publicawareness>6</publicawareness>
            <burntstreetcred>0</burntstreetcred><improvements/><primaryarm>Right</primaryarm>
            <physicalcm>10</physicalcm><physicalcmoverflow>3</physicalcmoverflow><physicalcmfilled>2</physicalcmfilled>
            <stuncm>10</stuncm><stuncmfilled>4</stuncmfilled>
            <contacts/><expenses/><notes>Preserve unrelated issued-page data</notes></character>
            """);
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var originalRow = store.Get(ownerA, runtime.Id);
        Require(originalRow.Success && originalRow.Value is { ContentRevision: 1, SavedRevision: 1 },
            "SETUP: real saved A runner is unavailable.");
        Require(store.CreateWorkspaceDocument(ownerB, runtime.Id, originalRow.Value!.Document).Success
            && store.SaveCheckpoint(ownerB, runtime.Id, 1).Success,
            "SETUP: real same-ID saved B partition could not be constructed.");
        var initialActivation = await runtime.Coordinator.SwitchWorkspaceAsync(
            runtime.Coordinator.State.OpenWorkspaces.Single(value => value.Id == runtime.Id));
        Require(initialActivation is { Kind: NativeWorkspaceActivationKind.WorkspaceSwitch }
            && initialActivation.WorkspaceId == runtime.Id
            && runtime.Coordinator.IsWorkspaceActivationCurrent(initialActivation, NativeWorkspaceActivationKind.WorkspaceSwitch),
            "SETUP: real native initial activation did not join presenter and shell.");
        await SelectSurfaceAsync();
        RequireNativeAccountDisplay(runtime, account, account.Owner.Capture(), runtime.Id, "before issuing editor");
        OwnerContextStamp issuedOwner = account.Owner.Capture();
        CharacterOverviewState issuedDisplay = runtime.Coordinator.State;
        PrimaryArmEditorState? issuedEditor = entry == "primary-arm"
            ? await runtime.Coordinator.PreparePrimaryArmEditAsync() : null;
        if (entry == "primary-arm")
            Require(issuedEditor is { Value: "Right", Ambidextrous: false }
                && runtime.Coordinator.IsPrimaryArmEditorCurrent(issuedEditor),
                "SETUP: real coordinator did not issue an actionable primary-arm editor.");
        PrimaryArmEditorState? pageEditor = scenario == "unissued-copy" ? issuedEditor! with { } : issuedEditor;
        if (scenario == "unissued-copy")
            Require(pageEditor == issuedEditor && !ReferenceEquals(pageEditor, issuedEditor)
                && !runtime.Coordinator.IsPrimaryArmEditorCurrent(pageEditor!),
                "SETUP: copied editor did not isolate issued-reference admission.");
        // Successful primary-arm preparation legitimately publishes a fresh
        // overview record. Retain the original issued frame/owner and editor,
        // but compare appearance against the actual post-prepare display.
        CharacterOverviewState appearanceBaseline = runtime.Coordinator.State;
        NativePageBase page = entry == "primary-arm"
            ? new PrimaryArmPage(runtime.Coordinator, pageEditor!)
            : new ConditionMonitorEditPage(runtime.Coordinator, WorkspaceConditionMonitorTrack.Physical);
        var rootPage = new ContentPage { Title = "Original route" };
        var navigation = new NavigationPage(rootPage);
        await navigation.PushAsync(page, animated: false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        await alerts.PreflightAsync();
        Task? pending = null;
        bool gateHeld = false;
        var activation = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
            .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        var actionGate = (NativePageActionGate)typeof(NativePageBase)
            .GetField("_actionGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        var before = ColdRows();
        Exception? failure = null;
        string delivery = "ordinary SendClicked";
        Page expectedTop = page;
        long appearance = 0;
        try
        {
            Require(IssuedPageField<long>(page, "_appearanceGeneration") == 0,
                "SETUP: navigation unexpectedly started an unjoined appearance.");
            pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await JoinIssuedPageAsync(pending);
            pending = null;
            appearance = IssuedPageField<long>(page, "_appearanceGeneration");
            var appearanceReadiness = new
            {
                generationStarted = appearance > 0,
                subscribed = IssuedPageField<int>(page, "_subscribed") == 1,
                refreshJoined = IssuedPageField<int>(page, "_appearanceRefreshActive") == 0,
                lifetimeReleased = IssuedPageField<object?>(page, "_appearanceLifetime") is null,
                postPrepareDisplayRetained = ReferenceEquals(runtime.Coordinator.State, appearanceBaseline),
                originalFrameRetained = ReferenceEquals(runtime.Coordinator.State, issuedDisplay),
                noAlerts = alerts.Titles.Count == 0
            };
            Console.WriteLine("ISSUED_APPEARANCE_READINESS " + JsonSerializer.Serialize(new { entry, scenario, appearanceReadiness }));
            Require(appearanceReadiness.generationStarted && appearanceReadiness.subscribed
                && appearanceReadiness.refreshJoined && appearanceReadiness.lifetimeReleased
                && appearanceReadiness.postPrepareDisplayRetained && appearanceReadiness.noAlerts,
                "SETUP: actual appearance readiness failed: " + JsonSerializer.Serialize(appearanceReadiness));
            Button button = IssuedElements(page).OfType<Button>().Single(value => value.AutomationId == (entry switch
            {
                "primary-arm" => "primary-arm-save", "condition-apply" => "condition-monitor-save-physical",
                _ => "condition-monitor-clear-physical"
            }));
            Picker picker = IssuedElements(page).OfType<Picker>().Single();
            picker.SelectedIndex = entry == "primary-arm" ? 0 : 3;
            Require(button.IsEnabled == (scenario != "unissued-copy"),
                "SETUP: issued button capability differs from the intended case.");
            if (scenario is "owner-b" or "owner-aba")
            {
                await ChangeOwnerAsync("issued-page-B", ownerB);
                if (scenario == "owner-aba") await ChangeOwnerAsync("issued-page-A", ownerA);
                bool staleAccepted = account.Owner.TryAcquire(issuedOwner, out var unexpectedLease);
                unexpectedLease?.Dispose();
                Require(account.Owner.Capture() != issuedOwner && !staleAccepted,
                    "SETUP: B/ABA did not invalidate the actual original account epoch.");
            }
            else if (scenario == "old-render")
            {
                long oldRender = (long)typeof(ConditionMonitorEditPage)
                    .GetField("_renderGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                typeof(ConditionMonitorEditPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                Require(ReferenceEquals(runtime.Coordinator.State, issuedDisplay)
                    && !IssuedElements(page).Contains(button)
                    && (long)typeof(ConditionMonitorEditPage).GetField("_renderGeneration",
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)! > oldRender,
                    "SETUP: actual Refresh did not detach only the original condition render.");
            }
            Require(ColdRows().All(pair => before[pair.Key] == pair.Value),
                "SETUP: appearance or account hydration already changed a canonical row.");
            if (scenario == "departure")
            {
                await activation.WaitAsync();
                gateHeld = true;
            }
            int startedBefore = ui.AsyncVoidStarts;
            if (!button.IsEnabled)
            {
                ((IButtonController)button).SendClicked();
                Require(ui.AsyncVoidStarts == startedBefore && !actionGate.IsClaimed,
                    "Ordinary disabled-button delivery entered an action.");
                delivery = "adversarial registered Clicked propagation after disabled ordinary rejection";
                // MAUI 10.0.20's internal propagation entry invokes this exact
                // Button's real registered handler. Do not enable the button or
                // rewrite any page guard. This is not an Android disabled tap.
                Type element = typeof(Button).Assembly.GetType("Microsoft.Maui.Controls.Internals.IButtonElement", true)!;
                MethodInfo propagate = element.GetMethod("PropagateUpClicked")
                    ?? throw new InvalidOperationException("SETUP: actual MAUI Clicked propagation is unavailable.");
                pending = ui.BeginAsyncVoid(() => propagate.Invoke(button, null));
            }
            else pending = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            Require(ui.AsyncVoidStarts > startedBefore, "SETUP: actual button callback never started.");
            if (scenario == "departure")
            {
                Require(!pending.IsCompleted && actionGate.IsClaimed,
                    "SETUP: real page callback did not queue behind the activation barrier.");
                IssuedPageLifecycle(page, "OnDisappearing");
                Require(IssuedPageField<int>(page, "_subscribed") == 0
                    && IssuedPageField<long>(page, "_appearanceGeneration") > appearance,
                    "SETUP: real departure did not retire page appearance.");
                expectedTop = new ContentPage { Title = "Newer route" };
                await navigation.PushAsync(expectedTop, animated: false);
            }
            if (gateHeld) { activation.Release(); gateHeld = false; }
            await JoinIssuedPageAsync(pending);
            pending = null;
            ui.AssertHealthy();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { failure = error; }
        finally
        {
            if (gateHeld) activation.Release();
            if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
            if (pending is not null) await JoinIssuedPageAsync(pending);
        }
        // Complete cold rows are observed after every joined dispatch, including
        // a swallowed page error. A navigation/alert failure cannot hide a write.
        var after = ColdRows();
        string[] changed = after.Keys.Where(key => before[key] != after[key]).ToArray();
        Console.WriteLine("ISSUED_PAGE_OBSERVATION " + JsonSerializer.Serialize(new
        {
            entry, scenario, delivery, issuedOwner, liveOwner = account.Owner.Capture(), appearance,
            displayOwner = runtime.Coordinator.State.DisplayOwnerContext,
            sessionOwner = runtime.Coordinator.State.Session.OwnerContext,
            runtime.Coordinator.State.WorkspaceId, runtime.Coordinator.State.ContentRevision,
            runtime.Coordinator.State.SavedRevision, runtime.Coordinator.State.Error,
            changed, before = Summarize(before), after = Summarize(after), alerts.Titles,
            navigationDepth = navigation.Navigation.NavigationStack.Count,
            failure = failure?.GetType().Name, failureDetails = failure?.ToString()
        }));
        if (failure is not null) throw new InvalidOperationException("SETUP/action failure after cold observation.", failure);
        Require(!actionGate.IsClaimed && alerts.Titles.Count == 0,
            "Actual page action was left claimed or hid a rejected/failed positive in an alert.");
        if (scenario == "same")
        {
            var row = new FileWorkspaceStore(runtime.StateDirectory).Get(ownerA, runtime.Id).Value!;
            string field = entry == "primary-arm" ? "primaryarm" : "physicalcmfilled";
            string value = entry == "primary-arm" ? "Left" : entry == "condition-apply" ? "3" : "0";
            var expectedXml = XDocument.Parse(originalRow.Value!.Document.Content);
            expectedXml.Root!.Element(field)!.Value = value;
            Require(changed.SequenceEqual(new[] { "a" }) && row.ContentRevision == 2
                && row.SavedRevision == (entry == "primary-arm" ? 2 : 1)
                && XDocument.Parse(row.Document.Content).ToString(SaveOptions.DisableFormatting)
                    == expectedXml.ToString(SaveOptions.DisableFormatting)
                && runtime.Coordinator.State.DisplayOwnerContext == issuedOwner
                && runtime.Coordinator.State.Session.OwnerContext == issuedOwner
                && runtime.Coordinator.State.ContentRevision == row.ContentRevision
                && runtime.Coordinator.State.SavedRevision == row.SavedRevision,
                "POSITIVE: real issued page did not mutate only A with exact existing checkpoint semantics.");
            if (entry == "primary-arm") expectedTop = rootPage;
        }
        else Require(changed.Length == 0, "DEFECT: original issued page mutated canonical partition(s): " + string.Join(",", changed));
        Require(ReferenceEquals(navigation.CurrentPage, expectedTop),
            "An old page popped or replaced a newer route, or a successful primary-arm save did not return.");
        Require(account.Owner.TryAcquire(account.Owner.Capture(), out var lease),
            "Joined page action left actual owner admission unavailable.");
        lease!.Dispose();

        async Task SelectSurfaceAsync()
        {
            await runtime.Coordinator.SelectTabAsync("tab-combat", default);
            Require(runtime.Presenter.State.ActiveTabId == "tab-combat" && runtime.Shell.State.ActiveTabId == "tab-combat",
                "SETUP: actual native tab selection did not synchronize shell/presenter.");
            if (entry != "primary-arm")
            {
                var surface = runtime.Services.GetRequiredService<IShellSurfaceResolver>().Resolve(runtime.Presenter.State, runtime.Shell.State);
                await runtime.Presenter.ExecuteWorkspaceActionAsync(surface.WorkspaceActions.Single(item => item.Id == "tab-combat.conditionmonitor"), default);
                Require(runtime.Coordinator.State.ActiveConditionMonitor is { CareerEditable: true } monitor
                    && monitor.Tracks.Single(track => track.Track == WorkspaceConditionMonitorTrack.Physical)
                        is { Filled: 2, EditableMaximum: >= 3 },
                    "SETUP: genuine career condition action is unavailable.");
            }
        }

        async Task ChangeOwnerAsync(string subject, OwnerScope expectedOwner)
        {
            OwnerContextStamp current;
            // Join the final linked owner, as the real account regression does.
            // The transient empty Local partition is not this stale-page case.
            await activation.WaitAsync();
            try
            {
                await account.Account.UnlinkAsync();
                await account.LinkAsync(subject, "issued-page-grant-" + Guid.NewGuid().ToString("N"));
                current = account.Owner.Capture();
            }
            finally { activation.Release(); }
            Require(current.Owner == expectedOwner, "SETUP: fixture changed the wrong actual account identity.");
            await AwaitNativeAccountOwnerInitializationAsync(runtime, account, current);
            var item = runtime.Coordinator.State.OpenWorkspaces.Single(value => value.Id == runtime.Id);
            var receipt = await runtime.Coordinator.SwitchWorkspaceAsync(item);
            Require(receipt is { Kind: NativeWorkspaceActivationKind.WorkspaceSwitch }
                && receipt.WorkspaceId == runtime.Id
                && runtime.Coordinator.IsWorkspaceActivationCurrent(receipt, NativeWorkspaceActivationKind.WorkspaceSwitch),
                "SETUP: actual native same-ID account reopening failed.");
            await SelectSurfaceAsync();
            RequireNativeAccountDisplay(runtime, account, current, runtime.Id, "after actual linked owner reopening");
            Require(runtime.Coordinator.State.ContentRevision == 1 && runtime.Coordinator.State.SavedRevision == 1,
                "SETUP: same-ID owner transition did not retain exact saved revisions.");
        }

        Dictionary<string, string> ColdRows()
        {
            var cold = new FileWorkspaceStore(runtime.StateDirectory);
            return new[] { (Name: "a", Owner: ownerA), (Name: "b", Owner: ownerB) }.ToDictionary(pair => pair.Name, pair =>
            {
                var read = cold.Get(pair.Owner, runtime.Id);
                Require(read.Success && read.Value is not null, "SETUP: canonical owner partition disappeared.");
                return JsonSerializer.Serialize(read.Value);
            });
        }
        static object Summarize(Dictionary<string, string> rows) => rows.ToDictionary(pair => pair.Key, pair =>
        {
            using var json = JsonDocument.Parse(pair.Value);
            return new { contentRevision = json.RootElement.GetProperty("ContentRevision").GetInt64(),
                savedRevision = json.RootElement.GetProperty("SavedRevision").GetInt64(),
                completeRowSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(pair.Value))),
                documentSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                    json.RootElement.GetProperty("Document").GetRawText()))) };
        });
    }

    private static async Task JoinIssuedPageAsync(Task task)
    {
        try { await task.WaitAsync(TimeSpan.FromSeconds(30)); }
        catch (TimeoutException error) { throw new IssuedPageUnjoinedException("Actual page callback did not join; stop this run.", error); }
    }
    private sealed class IssuedPageUnjoinedException(string message, Exception inner) : Exception(message, inner);
    private static T IssuedPageField<T>(NativePageBase page, string field)
        => (T)typeof(NativePageBase).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
    private static void IssuedPageLifecycle(NativePageBase page, string method)
        => typeof(NativePageBase).GetMethod(method,
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
            binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);
    private static IEnumerable<Element> IssuedElements(Element root)
    {
        yield return root;
        IEnumerable<Element> children = root switch
        {
            ContentPage page when page.Content is not null => [page.Content],
            ScrollView scroll when scroll.Content is not null => [scroll.Content],
            Border border when border.Content is not null => [border.Content],
            Layout layout => layout.Children.OfType<Element>(), _ => []
        };
        foreach (Element child in children)
        foreach (Element descendant in IssuedElements(child)) yield return descendant;
    }

    private static void ThrowIssuedPageFailures(IReadOnlyList<Exception> failures)
    {
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException(failures);
    }

    // A serial managed UI pump, not a native dispatcher emulator. It tracks the
    // actual async-void methods via their BCL lifecycle, not a forged Task result.
    internal sealed class IssuedPageUiContext : SynchronizationContext, IDispatcherProvider, IDispatcher, IDisposable
    {
        private readonly BlockingCollection<Action> _queue = new();
        private readonly Thread _thread;
        private readonly IDispatcherProvider _prior = DispatcherProvider.Current;
        private readonly List<Exception> _errors = [];
        private readonly List<TimerGeneration> _timerGenerations = [];
        private readonly Func<TimeSpan, CancellationToken, Task> _timerDelay;
        private Task? _timerDrain;
        private bool _timersShuttingDown;
        private bool _disposed;
        private TaskCompletionSource? _callback;
        private TaskCompletionSource? _operationsJoined;
        private Action? _beforeNextPostedCallback;
        private int _operations;
        public int AsyncVoidStarts { get; private set; }
        public IssuedPageUiContext() : this(Task.Delay) { }

        private IssuedPageUiContext(Func<TimeSpan, CancellationToken, Task> timerDelay)
        {
            _timerDelay = timerDelay;
            _thread = new Thread(() =>
            {
                SetSynchronizationContext(this);
                foreach (Action action in _queue.GetConsumingEnumerable())
                    try { action(); }
                    catch (Exception error) { _errors.Add(error); _callback?.TrySetException(error); }
            }) { IsBackground = true, Name = "issued-page-managed-ui" };
            DispatcherProvider.SetCurrent(this);
            _thread.Start();
        }
        public Task RunAsync(Func<Task> action)
        {
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(_ => _ = CompleteAsync(), null);
            return completed.Task;
            async Task CompleteAsync()
            {
                try { await action(); AssertHealthy(); completed.SetResult(); }
                catch (Exception error) { completed.SetException(error); }
            }
        }
        public Task BeginAsyncVoid(Action action)
        {
            Require(ReferenceEquals(Current, this) && _operations == 0,
                $"SETUP: overlapping or off-context async-void admission (operations={_operations}, current={Current?.GetType().Name ?? "null"}).");
            _callback = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int previous = AsyncVoidStarts;
            action();
            Require(AsyncVoidStarts > previous, "SETUP: callback was not an actual async-void page entry.");
            if (_operations == 0) _callback.TrySetResult();
            return _callback.Task;
        }
        public Task AttachAsyncVoid(Task pending, Action action)
        {
            var callback = _callback;
            Require(ReferenceEquals(Current, this) && !IsDispatchRequired && _operations > 0
                && !pending.IsCompleted && callback is not null && ReferenceEquals(callback.Task, pending),
                "SETUP: attachment requires the exact pending async-void group on the managed UI pump.");
            // Opt in to another real lifecycle entry without replacing the source;
            // OperationCompleted joins the entire group when its last entry ends.
            int previous = AsyncVoidStarts;
            action();
            Require(ReferenceEquals(_callback, callback) && AsyncVoidStarts > previous,
                "SETUP: attachment replaced the callback source or did not enter actual async-void.");
            return pending;
        }
        public async Task DrainDispatchedAsyncVoidAsync()
        {
            Require(ReferenceEquals(Current, this), "SETUP: drain must run on the managed UI pump.");
            // A completed click can have queued a real async-void scroll reset.
            // Let already-dispatched work start, then join its BCL completion;
            // do not substitute a delay or declare the UI idle prematurely.
            while (true)
            {
                await Task.Yield();
                if (_operations == 0) break;
                await _operationsJoined!.Task;
            }
            AssertHealthy();
        }
        public override void OperationStarted()
        {
            if (_operations++ == 0)
                _operationsJoined = new(TaskCreationOptions.RunContinuationsAsynchronously);
            AsyncVoidStarts++;
        }
        public override void OperationCompleted()
        {
            if (--_operations != 0) return;
            _callback?.TrySetResult();
            // A callback fault may already have completed _callback. Draining
            // must still join every other operation before reporting that fault.
            _operationsJoined!.TrySetResult();
        }
        public void BeforeNextPostedCallback(Action action)
        {
            Require(ReferenceEquals(Current, this) && _beforeNextPostedCallback is null,
                "SETUP: continuation interleaving must be armed once on the managed UI pump.");
            _beforeNextPostedCallback = action;
        }
        public override void Post(SendOrPostCallback callback, object? state) => _queue.Add(() =>
        {
            var before = Interlocked.Exchange(ref _beforeNextPostedCallback, null);
            try { before?.Invoke(); }
            finally { callback(state); }
        });
        public IDispatcher GetForCurrentThread() => this;
        public bool IsDispatchRequired => Environment.CurrentManagedThreadId != _thread.ManagedThreadId;
        public bool Dispatch(Action action) { _queue.Add(action); return true; }
        public bool DispatchDelayed(TimeSpan delay, Action action) => throw new NotSupportedException("Unexpected delayed dispatcher action.");
        public IDispatcherTimer CreateTimer() => new PumpTimer(this);

        // This is terminal producer shutdown, called on the live UI pump. Stop
        // only requests cancellation: even a stopped/replaced generation can
        // still need this context to resume its awaited delay and finish.
        public Task DrainTimersAsync()
        {
            Require(ReferenceEquals(Current, this) && !IsDispatchRequired,
                "SETUP: timer drain must run on the managed UI pump.");
            return _timerDrain ??= DrainTimerGenerationsAsync();
        }

        private async Task DrainTimerGenerationsAsync()
        {
            _timersShuttingDown = true;
            TimerGeneration[] generations = _timerGenerations.ToArray();
            foreach (TimerGeneration generation in generations)
                generation.Timer.StopGeneration(generation);
            try
            {
                await Task.WhenAll(generations.Select(generation => generation.Completion));
            }
            finally
            {
                // WhenAll joins faulted producers as well. Cancellation sources
                // remain alive until every producer has left its async method.
                foreach (TimerGeneration generation in generations)
                    generation.Lifetime.Dispose();
                _timerGenerations.Clear();
            }
            AssertHealthy();
        }

        private sealed class TimerGeneration
        {
            private readonly TaskCompletionSource<Task> _producer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TimerGeneration(PumpTimer timer)
            {
                Timer = timer;
                Completion = _producer.Task.Unwrap();
            }
            public PumpTimer Timer { get; }
            public CancellationTokenSource Lifetime { get; } = new();
            public Task Completion { get; }
            public bool StopRequested { get; set; }
            // Register a pending join before running any producer code. Even an
            // already-complete delay and reentrant Tick cannot evade the drain.
            public void Track(Task producer) => _producer.SetResult(producer);
        }

        private sealed class PumpTimer(IssuedPageUiContext dispatcher) : IDispatcherTimer
        {
            private TimerGeneration? _active;
            public TimeSpan Interval { get; set; }
            public bool IsRepeating { get; set; }
            public bool IsRunning => _active is not null;
            public event EventHandler? Tick;

            public void Start()
            {
                Require(ReferenceEquals(Current, dispatcher) && !dispatcher.IsDispatchRequired,
                    "SETUP: timer start must run on the managed UI pump.");
                Require(!dispatcher._timersShuttingDown, "Cannot start a timer after UI timer shutdown.");
                if (IsRunning) return;
                if (Interval <= TimeSpan.Zero) throw new InvalidOperationException("Positive timer interval required.");
                var generation = new TimerGeneration(this);
                _active = generation;
                dispatcher._timerGenerations.Add(generation);
                generation.Track(TickAsync(generation));
            }

            private async Task TickAsync(TimerGeneration generation)
            {
                CancellationToken token = generation.Lifetime.Token;
                try
                {
                    do
                    {
                        try { await dispatcher._timerDelay(Interval, token); }
                        catch (OperationCanceledException error) when (token.IsCancellationRequested
                            && error.CancellationToken == token) { return; }
                        if (token.IsCancellationRequested || !ReferenceEquals(_active, generation)) return;
                        if (dispatcher.IsDispatchRequired) throw new InvalidOperationException("Timer left UI thread.");
                        bool repeating = IsRepeating;
                        if (!repeating) StopGeneration(generation);
                        Tick?.Invoke(this, EventArgs.Empty);
                        if (!repeating) return;
                    } while (!token.IsCancellationRequested && ReferenceEquals(_active, generation));
                }
                catch (Exception error)
                {
                    // Only cancellation of the awaited delay is expected. A
                    // callback's exception (including cancellation) is a fault.
                    dispatcher._errors.Add(error);
                    dispatcher._callback?.TrySetException(error);
                    throw;
                }
                finally { StopGeneration(generation); }
            }

            public void Stop()
            {
                Require(ReferenceEquals(Current, dispatcher) && !dispatcher.IsDispatchRequired,
                    "SETUP: timer stop must run on the managed UI pump.");
                if (_active is { } generation) StopGeneration(generation);
            }

            public void StopGeneration(TimerGeneration generation)
            {
                // An older producer finishing must not retire a newer Start.
                if (ReferenceEquals(_active, generation)) _active = null;
                if (generation.StopRequested) return;
                generation.StopRequested = true;
                generation.Lifetime.Cancel();
            }
        }
        public void AssertHealthy()
        {
            Require(_operations == 0,
                $"Headless UI callback fault/unjoined operation (operations={_operations}): "
                    + string.Join("; ", _errors.Select(error => error.Message)));
            ThrowIssuedPageFailures(_errors);
        }
        public void Dispose()
        {
            if (_disposed) return;
            Require(IsDispatchRequired, "Cannot synchronously dispose the managed UI pump on its own thread.");
            Exception? drainFailure = null;
            try { RunAsync(DrainTimersAsync).GetAwaiter().GetResult(); }
            catch (Exception error) { drainFailure = error; }
            // A live async-void operation can still post even after all timers
            // have joined. Fail without destroying the queue it still needs.
            Require(_operations == 0, $"Headless UI pump has {_operations} unjoined async-void operations.");
            DispatcherProvider.SetCurrent(_prior);
            _queue.CompleteAdding();
            Require(_thread.Join(TimeSpan.FromSeconds(5)), "Headless UI pump did not terminate.");
            _queue.Dispose();
            _disposed = true;
            if (drainFailure is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(drainFailure).Throw();
            AssertHealthy();
        }

        public static async Task RunTimerCasesAsync()
        {
            // Exercise real Task.Delay with a cancellation-only wait, so no
            // elapsed interval or scheduler pause can race the cancellation.
            using (var ui = new IssuedPageUiContext((_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token)))
            {
                await ui.RunAsync(async () =>
                {
                    int ticks = 0;
                    IDispatcherTimer timer = ui.CreateTimer();
                    timer.Interval = TimeSpan.FromMilliseconds(1);
                    timer.IsRepeating = true;
                    timer.Tick += (_, _) => ticks++;
                    timer.Start();
                    TimerGeneration generation = ui._timerGenerations.Single();
                    await ui.DrainTimersAsync();
                    Require(generation.Completion.IsCompletedSuccessfully && !timer.IsRunning && ticks == 0,
                        "Real timer cancellation did not join without delivering a retired tick.");
                });
            }
            Console.WriteLine("PASS UI timer: real active cancellation");

            var delays = new ControlledTimerDelays();
            using (var ui = new IssuedPageUiContext(delays.WaitAsync))
            {
                await ui.RunAsync(async () =>
                {
                    int ticks = 0;
                    IDispatcherTimer timer = ui.CreateTimer();
                    timer.Interval = TimeSpan.FromMilliseconds(1);
                    timer.IsRepeating = true;
                    timer.Tick += (_, _) => ticks++;
                    TimerGeneration? generation = null;
                    try
                    {
                        timer.Start();
                        timer.Start();
                        generation = ui._timerGenerations.Single();
                        ControlledTimerWait wait = delays.Waits.Single();
                        Task drain = ui.DrainTimersAsync();
                        Require(wait.Token.IsCancellationRequested && !timer.IsRunning
                            && !generation.Completion.IsCompleted && !drain.IsCompleted,
                            "Timer drain did not cancel and wait for the active producer.");
                        Require(ReferenceEquals(drain, ui.DrainTimersAsync()),
                            "Concurrent timer drains did not share the same producer join.");
                        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        ui.Dispatch(() => dispatched.SetResult());
                        await dispatched.Task;
                        Require(!drain.IsCompleted, "The timer drain finished before its producer was released.");
                    }
                    finally
                    {
                        timer.Stop();
                        foreach (ControlledTimerWait wait in delays.Waits) wait.Release();
                        await ui.DrainTimersAsync();
                    }
                    Require(generation is { Completion.IsCompletedSuccessfully: true } && ticks == 0
                        && ui._timerGenerations.Count == 0,
                        "Active cancellation left a producer or delivered a tick after retirement.");
                });
            }
            Console.WriteLine("PASS UI timer: active cancellation waits for producer shutdown");

            delays = new ControlledTimerDelays();
            using (var ui = new IssuedPageUiContext(delays.WaitAsync))
            {
                await ui.RunAsync(async () =>
                {
                    int ticks = 0;
                    IDispatcherTimer timer = ui.CreateTimer();
                    timer.Interval = TimeSpan.FromMilliseconds(1);
                    timer.IsRepeating = true;
                    timer.Tick += (_, _) => ticks++;
                    TimerGeneration[] generations = [];
                    var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    timer.Tick += (_, _) =>
                    {
                        Require(ReferenceEquals(Current, ui) && !ui.IsDispatchRequired,
                            "A restarted timer delivered its tick off the UI pump.");
                        delivered.TrySetResult();
                    };
                    Task? drain = null;
                    try
                    {
                        timer.Start();
                        timer.Stop();
                        timer.Start();
                        timer.Stop();
                        timer.Start();
                        generations = ui._timerGenerations.ToArray();
                        Require(generations.Length == 3 && delays.Waits.Count == 3,
                            "Stop/start did not retain three distinct timer producers.");
                        delays.Waits[0].Release();
                        await generations[0].Completion;
                        Require(timer.IsRunning && !delays.Waits[2].Token.IsCancellationRequested,
                            "A stopped predecessor's completion retired the restarted timer.");
                        delays.Waits[2].Release();
                        await delivered.Task;
                        Require(ticks == 1 && timer.IsRunning && delays.Waits.Count == 4,
                            "The restarted timer did not deliver exactly one tick and continue repeating.");
                        drain = ui.DrainTimersAsync();
                        Require(delays.Waits.All(wait => wait.Token.IsCancellationRequested) && !timer.IsRunning,
                            "Shutdown did not cancel every timer generation.");
                        // Finish the newest producer first: joining only the
                        // current generation would falsely declare shutdown.
                        delays.Waits[3].Release();
                        await generations[2].Completion;
                        Require(!generations[1].Completion.IsCompleted && !drain.IsCompleted,
                            "Timer drain lost a stopped generation after a later restart completed.");
                    }
                    finally
                    {
                        timer.Stop();
                        foreach (ControlledTimerWait wait in delays.Waits) wait.Release();
                        await ui.DrainTimersAsync();
                    }
                    Require(drain is { IsCompletedSuccessfully: true }
                        && generations.All(generation => generation.Completion.IsCompletedSuccessfully)
                        && ui._timerGenerations.Count == 0 && ticks == 1,
                        "Stop/start left a producer unjoined or delivered a retired generation's tick.");
                });
            }
            Console.WriteLine("PASS UI timer: stop/start joins all generations");

            delays = new ControlledTimerDelays();
            var disposingUi = new IssuedPageUiContext(delays.WaitAsync);
            Task? producer = null;
            Task? disposal = null;
            try
            {
                await disposingUi.RunAsync(() =>
                {
                    IDispatcherTimer timer = disposingUi.CreateTimer();
                    timer.Interval = TimeSpan.FromMilliseconds(1);
                    timer.Start();
                    producer = disposingUi._timerGenerations.Single().Completion;
                    return Task.CompletedTask;
                });
                ControlledTimerWait disposingWait = delays.Waits.Single();
                disposal = Task.Run(disposingUi.Dispose);
                await disposingWait.CancellationRequested;
                Require(!disposal.IsCompleted && producer is { IsCompleted: false },
                    "Dispose completed before its timer producer exited.");
                await disposingUi.RunAsync(() =>
                {
                    disposingWait.Release();
                    return Task.CompletedTask;
                });
            }
            finally
            {
                foreach (ControlledTimerWait wait in delays.Waits) wait.Release();
                if (disposal is not null) await disposal;
                else disposingUi.Dispose();
            }
            Require(producer is { IsCompletedSuccessfully: true } && disposingUi._disposed,
                "Dispose did not join its timer producer before disposing the UI queue.");
            disposingUi.Dispose();
            Console.WriteLine("PASS UI timer: Dispose joins producers with the queue open");
            await RunColdPageLifetimeFailureCasesAsync();
            await RunFaultedCallbackDrainCaseAsync();
        }

        private static async Task RunFaultedCallbackDrainCaseAsync()
        {
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                var failure = new IOException("Injected async-void callback failure.");
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task callback = ui.BeginAsyncVoid(FailCallbackAsync);
                _ = ui.AttachAsyncVoid(callback, async () => await release.Task);
                Task drain = ui.DrainDispatchedAsyncVoidAsync();
                Exception? callbackFailure = null, drainFailure = null;
                Exception[] recorded = [];
                try
                {
                    await Task.WhenAny(callback, drain);
                    Require(callback.IsFaulted && !drain.IsCompleted && ui._operations == 1,
                        "A callback fault bypassed the remaining async-void join.");
                    try { await callback; }
                    catch (Exception error) { callbackFailure = error; }
                }
                finally
                {
                    release.TrySetResult();
                    try { await drain; }
                    catch (Exception error) { drainFailure = error; }
                    recorded = ui._errors.ToArray();
                    // This isolated case consumes its injected fault only after
                    // joining the callbacks; assertions below retain the evidence.
                    ui._errors.Clear();
                }
                Require(ReferenceEquals(callbackFailure, failure) && ReferenceEquals(drainFailure, failure)
                        && recorded.Length == 1 && ReferenceEquals(recorded[0], failure) && ui._operations == 0
                        && failure.StackTrace?.Contains(nameof(FailCallbackAsync), StringComparison.Ordinal) == true,
                    "Callback draining lost an original fault/stack or left an operation alive.");

                async void FailCallbackAsync()
                {
                    await Task.Yield();
                    throw failure;
                }
            });
            Console.WriteLine("PASS UI callbacks: a fault cannot bypass a remaining async-void join");
        }

        private static async Task RunColdPageLifetimeFailureCasesAsync()
        {
            foreach (bool multipleFailures in new[] { false, true })
            {
                var delays = new ControlledTimerDelays();
                using var ui = new IssuedPageUiContext(delays.WaitAsync);
                await ui.RunAsync(async () =>
                {
                    var earlierFailure = new IOException("Injected earlier teardown failure.");
                    var laterFailure = new OperationCanceledException("Injected later teardown cancellation.");
                    var releaseCallback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    bool callbackJoined = false, callbackDrainEntered = false, finalDrainJoined = false;
                    Task callback = ui.BeginAsyncVoid(async () =>
                    {
                        await releaseCallback.Task;
                        callbackJoined = true;
                    });
                    IDispatcherTimer timer = ui.CreateTimer();
                    timer.Interval = TimeSpan.FromMilliseconds(1);
                    timer.Start();
                    TimerGeneration generation = ui._timerGenerations.Single();
                    ControlledTimerWait wait = delays.Waits.Single();
                    Task join = JoinColdPageLifetimePhasesAsync(
                        FailEarlierPhase,
                        async () =>
                        {
                            callbackDrainEntered = true;
                            await ui.DrainDispatchedAsyncVoidAsync();
                        },
                        ui.DrainTimersAsync,
                        FailLaterPhaseAsync,
                        async () =>
                        {
                            await ui.DrainDispatchedAsyncVoidAsync();
                            finalDrainJoined = true;
                        });
                    Exception? observed = null;
                    try
                    {
                        await Task.Yield();
                        Require(callbackDrainEntered && !join.IsCompleted && !callbackJoined,
                            "An earlier teardown failure skipped the live callback join.");
                        releaseCallback.SetResult();
                        await wait.CancellationRequested;
                        Require(callbackJoined && !generation.Completion.IsCompleted && !join.IsCompleted,
                            "Teardown reported a failure before joining its later timer producer.");
                    }
                    finally
                    {
                        releaseCallback.TrySetResult();
                        wait.Release();
                        try { await join; }
                        catch (Exception error) { observed = error; }
                        await callback;
                    }
                    Require(finalDrainJoined && generation.Completion.IsCompletedSuccessfully,
                        "Failed teardown did not finish its final UI and timer joins.");
                    Require(multipleFailures
                            ? observed is AggregateException aggregate && aggregate.InnerExceptions.Count == 2
                                && ReferenceEquals(aggregate.InnerExceptions[0], earlierFailure)
                                && ReferenceEquals(aggregate.InnerExceptions[1], laterFailure)
                            : ReferenceEquals(observed, earlierFailure),
                        "Teardown replaced or lost an original failure or cancellation.");
                    Require(earlierFailure.StackTrace?.Contains(nameof(FailEarlierPhase), StringComparison.Ordinal) == true
                            && (!multipleFailures || laterFailure.StackTrace?.Contains(nameof(FailLaterPhaseAsync), StringComparison.Ordinal) == true),
                        "Teardown lost an original failure stack.");

                    Task FailEarlierPhase() => throw earlierFailure;
                    async Task FailLaterPhaseAsync()
                    {
                        await Task.Yield();
                        if (multipleFailures) throw laterFailure;
                    }
                });
            }
            Console.WriteLine("PASS cold page teardown: failures retain types/stacks after every callback and timer joins");
        }

        // Only these timer-focused cases replace the delay. Cancellation and
        // producer release are separate barriers, so no sleeps, polling, or
        // scheduler timing can make a missing generation join pass the test.
        private sealed class ControlledTimerDelays
        {
            public List<ControlledTimerWait> Waits { get; } = [];
            public Task WaitAsync(TimeSpan interval, CancellationToken token)
            {
                var wait = new ControlledTimerWait(token);
                Waits.Add(wait);
                return wait.Completion;
            }
        }

        private sealed class ControlledTimerWait
        {
            private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly TaskCompletionSource _cancellation = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public ControlledTimerWait(CancellationToken token)
            {
                Token = token;
                // The generation owns/disposes the token source after joining.
                token.Register(() => _cancellation.TrySetResult());
            }
            public CancellationToken Token { get; }
            public Task Completion => _completion.Task;
            public Task CancellationRequested => _cancellation.Task;
            public void Release()
            {
                if (Token.IsCancellationRequested) _completion.TrySetCanceled(Token);
                else _completion.TrySetResult();
            }
        }
    }

#pragma warning disable CS0618 // Locked MAUI presentation-only alert adapter, no authority fields.
    internal sealed class IssuedPageAlerts : IDisposable
    {
        private readonly Page _page;
        private readonly bool _priorEnabled;
        private readonly object _manager;
        private readonly FieldInfo _subscription;
        private readonly object? _priorSubscription;
        public List<string> Titles { get; } = [];
        public List<string> Messages { get; } = [];
        public Action<Action>? HoldNextInformation { get; set; }
        public IssuedPageAlerts(Page page, Window window, Action<AlertArguments>? confirm = null, string? informationalDismiss = null)
        {
            _page = page;
            _priorEnabled = ((IVisualElementController)page).IsPlatformEnabled;
            Require(ReferenceEquals(page.GetParentWindow(), window), "SETUP: alert page has no real containing Window.");
            _manager = typeof(Window).GetProperty("AlertManager", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
                .GetValue(window) ?? throw new InvalidOperationException("SETUP: real Window alert manager is absent.");
            _subscription = _manager.GetType().GetField("_subscription", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("SETUP: locked MAUI alert transport field is absent.");
            Require(_subscription.FieldType.IsInterface
                && _subscription.FieldType.FullName == "Microsoft.Maui.Controls.Platform.AlertManager+IAlertManagerSubscription",
                "SETUP: locked MAUI alert transport identity differs.");
            _priorSubscription = _subscription.GetValue(_manager);
            object transport = DispatchProxy.Create(_subscription.FieldType, typeof(IssuedPageAlertTransport));
            ((IssuedPageAlertTransport)transport).Acknowledge = (source, args) =>
            {
                Require(ReferenceEquals(source, page), "Unrelated page reached filtered alert handler.");
                if (!string.IsNullOrEmpty(args.Accept) && confirm is not null)
                {
                    Titles.Add(args.Title ?? "");
                    Messages.Add(args.Message ?? "");
                    confirm(args);
                    return;
                }
                Require(string.IsNullOrEmpty(args.Accept)
                    && (args.Cancel == "OK" || args.Cancel == Sr5CareerFlowStrings.Text("OK")
                        || (informationalDismiss is not null && args.Cancel == informationalDismiss)),
                    "Headless adapter cannot answer confirmation or a non-informational dialog.");
                Titles.Add(args.Title ?? "");
                Messages.Add(args.Message ?? "");
                // Only informational OK dialogs reach this point. A test may inspect
                // the page while this one is still waiting for dismissal.
                if (HoldNextInformation is { } hold)
                {
                    HoldNextInformation = null;
                    hold(() => args.SetResult(false));
                }
                else args.SetResult(false);
            };
            try
            {
                // MAUI 10 uses Window.AlertManager, not the obsolete messaging
                // signal. Only this private test Window's presentation transport
                // is supplied; no lifecycle, coordinator, or authority fields.
                _subscription.SetValue(_manager, transport);
                ((IVisualElementController)page).IsPlatformEnabled = true;
            }
            catch { Dispose(); throw; }
        }
        public async Task PreflightAsync()
        {
            await _page.DisplayAlertAsync("Issued-page adapter preflight", "No product action.", "OK")
                .WaitAsync(TimeSpan.FromSeconds(2));
            Require(Titles.SequenceEqual(new[] { "Issued-page adapter preflight" }), "SETUP: actual alert adapter did not acknowledge once.");
            Titles.Clear();
        }
        public void Dispose()
        {
            try { _subscription.SetValue(_manager, _priorSubscription); }
            finally { ((IVisualElementController)_page).IsPlatformEnabled = _priorEnabled; }
        }
    }
#pragma warning restore CS0618
}

// DispatchProxy's base must be publicly visible; the reflected locked MAUI
// interface is internal. This proxy cannot supply navigation or mutation results.
public class IssuedPageAlertTransport : DispatchProxy
{
    internal Action<Page, AlertArguments>? Acknowledge;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method?.Name != "OnAlertRequested" || method.ReturnType != typeof(void)
            || args is not [Page page, AlertArguments alert])
            throw new InvalidOperationException("Unexpected headless presentation transport request.");
        (Acknowledge ?? throw new InvalidOperationException("Headless alert transport is unconfigured."))(page, alert);
        return null;
    }
}
