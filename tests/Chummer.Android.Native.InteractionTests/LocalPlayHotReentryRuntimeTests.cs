using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Run in the existing managed native interaction fixture, in a fresh private
    // process/state directory. All successful results come from local Core.
    public static async Task RunLocalPlayHotReentryAsync(string contentRoot, string output, bool restoredFixture = false)
    {
        Require(restoredFixture == Directory.Exists(Path.Combine(output, "state")),
            "Use fresh private state, or an explicitly copied retained fixture.");
        Directory.CreateDirectory(output);
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            void Progress(string message) => File.AppendAllText(Path.Combine(output, "progress.log"),
                DateTimeOffset.UtcNow.ToString("O") + " " + message + Environment.NewLine);
            using var application = new LoadedDroneApplication();
            ProductionApplicationResources.Apply(Application.Current!);
            using var account = new ActualAccountFixture();
            var client = DispatchProxy.Create<ISessionClient, RestartPlaySessionObserver>();
            var session = (RestartPlaySessionObserver)client;
            int projections = 0;
            session.BeforeProjection = () => { Interlocked.Increment(ref projections); return Task.CompletedTask; };
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                retainedStateDirectory: Path.Combine(output, "state"), durablePlay: true, beforeRunGear: true,
                creationFinalization: true, accountService: account.Account, linkedOwners: account.Owner,
                preferenceStore: new RestartPlayPreferences(Path.Combine(output, "preferences.json")),
                localPlayClientDecorator: inner => { session.Inner = inner; return client; });
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
            if (!restoredFixture)
            {
                PrepareActualFinalizationReadyContext(runtime);
                await runtime.Shell.InitializeAsync(default);
                await runtime.Presenter.InitializeAsync(default);
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                var ready = runtime.Coordinator.LoadCreationFinalization().Value!;
                var review = await runtime.Coordinator.ReviewCreationFinalizationAsync(ready.Binding, FinalizationFixtureCash(ready));
                Require(review.Value is { CanConfirm: true }, "Fixture finalization review failed.");
                var finalized = await runtime.Coordinator.ConfirmCreationFinalizationAsync(review.Value!, "hot-reentry-fixture");
                Require(finalized.Outcome == CharacterCreationFinalizationOutcomes.Applied, "Fixture finalization failed.");
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            }
            Require(runtime.Coordinator.State.Profile?.Created == true && !runtime.Coordinator.State.IsDirty
                && runtime.Coordinator.State.ContentRevision == runtime.Coordinator.State.SavedRevision,
                "Fixture did not restore a clean saved Career runner.");
            var owner = account.Owner.Capture();
            string workspace = runtime.Coordinator.State.WorkspaceId!.Value.Value;
            var ledger = runtime.Services.GetRequiredService<FileSessionLedgerStore>();
            string Ledger() => JsonSerializer.Serialize(ledger.Inspect(owner.Owner, workspace,
                reader => reader?.ReadOperations().ToArray() ?? []));
            string ledgerBefore = Ledger();
            var store = (FileWorkspaceStore)runtime.Services.GetRequiredService<Chummer.Application.Workspaces.IWorkspaceStore>();
            string SavedWithSources() => store.WithCurrentRuleEnvironment(account.Owner, owner, new(workspace),
                (document, _) => document.Document.Content);
            string savedBefore = restoredFixture ? SavedWithSources() : store.Get(new(workspace)).Value!.Document.Content;
            string WorkspaceBytes() => string.Join("\n", Directory.EnumerateFiles(
                Path.Combine(runtime.StateDirectory, "workspaces"), "*.json").Order().Select(File.ReadAllText));

            // Delay the return of a real display observation while holding the
            // real Android owner lease. The result is never synthesized, and
            // the delay deliberately ignores page cancellation, like a running
            // synchronous Core read. Only this fixture's coordinator is wrapped.
            var display = DispatchProxy.Create<IAfterRunCalendarProjectionClient, HotReentryObservation>();
            var observation = (HotReentryObservation)display;
            observation.Inner = runtime.Client;
            observation.Owner = account.Owner;
            typeof(RunnerSessionCoordinator).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(runtime.Coordinator, display);
            using var first = new HotReentryReadDelay();

            var root = new BuildPage(runtime.Coordinator);
            var navigation = new NavigationPage(root);
            application.Window.Page = navigation;
            var alerts = new List<IssuedPageAlerts>();
            void Attach(Page page)
            {
                foreach (var scroll in IssuedElements(page).OfType<ScrollView>())
                    scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                alerts.Add(new IssuedPageAlerts(page, application.Window));
            }
            Attach(root);
            navigation.Pushed += (_, args) => Attach(args.Page);
            async Task Click(Page page, string id)
            {
                var button = IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == id);
                Require(button.IsEnabled && button.IsVisible, "Navigation control unavailable: " + id);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            await ui.DrainDispatchedAsyncVoidAsync();
            await Click(root, "build-sr5-career-wizard");
            var career = navigation.CurrentPage;
            var route = Sr5CareerWizardPhoneCatalog.Actions.Single(a => a.ActionId == Sr5CareerWizardActionIds.Playtime);
            var family = Sr5CareerWizardPhoneCatalog.Families.Single(f => f.FamilyId == route.FamilyId);
            await Click(career, family.RouteId);
            observation.Next = first;
            await Click(navigation.CurrentPage, route.AutomationId);
            var play = (Sr5TableWizardPage)navigation.CurrentPage;
            object? Field(object value, string name) => value.GetType()
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(value);
            var panel = (Sr5LocalPlayPanel)Field(play, "_durablePlay")!;
            var injuries = (Sr5AfterRunInjuriesView)Field(play, "_playDamageEntry")!;
            Sr5LocalPlayPresenter Presenter() => (Sr5LocalPlayPresenter)Field(panel, "_presenter")!;
            bool CurrentFrame() => Presenter().Screen.Frame is { } frame && Presenter().IsCurrent(frame)
                && Presenter().Screen.LoadFailure is null;
            async Task Until(Func<bool> condition)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                while (!condition()) await Task.Delay(20, timeout.Token);
            }
            void Leave() => IssuedPageLifecycle(play, "OnDisappearing");
            Task Return() => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(play, "OnAppearing")));
            try
            {
                await first.Held.Task.WaitAsync(TimeSpan.FromSeconds(30));
                Progress("first entry state: " + JsonSerializer.Serialize(new
                { projections, frameCurrent = Presenter().Screen.Frame is { } f && Presenter().IsCurrent(f),
                    Presenter().Screen.LoadFailure, Presenter().Screen.ProjectionFailure, Presenter().Screen.Message }));
                Require(CurrentFrame() && projections == 1, "First ordinary entry did not produce one current frame.");
                Require(!account.Owner.TryAcquire(owner, out _), "Fixture did not hold the real credential lease.");
                Progress("first entry: current frame; saved-injury observation owns credential lease");
                // A fresh view has no local read task, but shares the same
                // coordinator and must still wait for the old page's observer.
                var replacementView = new Sr5AfterRunInjuriesView(runtime.Coordinator,
                    () => false, action => action(), _ => Task.CompletedTask, playtimeEntry: true);
                var replacementDrain = replacementView.WaitForReadToDrainAsync(default);
                Require(!replacementDrain.IsCompleted, "A new view forgot the previous view's active observation.");

                Leave();
                var hotReturn = Return();
                await Until(() => (bool)Field(panel, "_openingPlay")!);
                Progress("hot return is opening; projections=" + projections);
                Require(!hotReturn.IsCompleted && projections == 1 && !panel.CanRefreshSavedDamage
                    && IssuedElements(play).Any(e => e.AutomationId == "sr5-table-opening-status"),
                    "Quick return must wait with opening feedback before session dispatch.");
                using var canceledLifetime = new CancellationTokenSource();
                var canceledWait = replacementView.WaitForReadToDrainAsync(canceledLifetime.Token);
                canceledLifetime.Cancel();
                bool canceled = false;
                try { await canceledWait.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (OperationCanceledException) when (canceledLifetime.IsCancellationRequested) { canceled = true; }
                Require(canceled && !first.Release.IsSet && !hotReturn.IsCompleted && projections == 1,
                    "Canceling one waiter released the reader or admitted the current appearance.");
                session.BeforeProjection = () =>
                {
                    Require(Field(injuries, "_monitor") is null, "Canceled old injury result was published.");
                    Interlocked.Increment(ref projections);
                    return Task.CompletedTask;
                };
                first.Release.Set();
                first.Deliver.TrySetResult();
                Progress("released saved-injury observation; joining hot appearance");
                await replacementDrain.WaitAsync(TimeSpan.FromSeconds(5));
                await hotReturn.WaitAsync(TimeSpan.FromSeconds(45));
                await Until(() => !(bool)Field(injuries, "_loading")!);
                Require(CurrentFrame() && projections == 2 && account.Owner.Capture() == owner,
                    "Same-owner return did not load exactly one current projection after draining.");
                Require(Field(injuries, "_monitor") is not null
                    && IssuedElements(play).Any(e => e.AutomationId == "sr5-after-run-injuries-physical"),
                    "Fresh current saved injuries did not render after returning.");
                Progress("quick return: canceled waiter retires independently; return renders current frame and injuries");
                Require(await account.Owner.RunReadAsync(owner, SavedWithSources, default) == savedBefore,
                    "First entry or hot return changed saved character bytes.");
                string workspaceBeforeOwnerChange = WorkspaceBytes();

                session.BeforeProjection = () => { Interlocked.Increment(ref projections); return Task.CompletedTask; };
                using var changed = new HotReentryReadDelay();
                observation.Next = changed;
                var oldRead = injuries.LoadAsync((CancellationToken)Field(play, "_playDamageLifetime")!);
                try
                {
                    await changed.Held.Task.WaitAsync(TimeSpan.FromSeconds(30));
                    var oldPresenter = Presenter();
                    var oldFrame = oldPresenter.Screen.Frame!;
                    Leave();
                    var changedReturn = Return();
                    await Until(() => (bool)Field(panel, "_openingPlay")!);
                    changed.Release.Set();
                    await changed.LeaseReleased.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    // This is the actual Android account writer, not a forged stamp.
                    await account.LinkAsync("hot-reentry-owner-b", "hot-reentry-grant-b");
                    changed.Deliver.TrySetResult();
                    await oldRead.WaitAsync(TimeSpan.FromSeconds(10));
                    await changedReturn.WaitAsync(TimeSpan.FromSeconds(30));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(account.Owner.Capture() != owner && !oldPresenter.IsCurrent(oldFrame)
                        && Field(injuries, "_monitor") is null && projections == 2,
                        "Changed owner accepted an old injury result or dispatched the waiting projection.");
                    bool leased = account.Owner.TryAcquire(owner, out var staleLease);
                    staleLease?.Dispose();
                    Require(!leased, "Old owner still acquired the actual credential lease.");
                    bool rejected = false;
                    try { await session.Inner.GetLocalCharacterProjectionAsync(owner, workspace, default); }
                    catch (InvalidOperationException) { rejected = true; }
                    Require(rejected, "Real session client accepted a changed-owner projection.");
                    Require(!IssuedElements(play).Any(e => e.AutomationId == "sr5-after-run-injuries-physical"),
                        "Changed-owner page retained the old injury labels.");
                }
                finally { changed.Release.Set(); changed.Deliver.TrySetResult(); }
                Require(session.Requests.Count == 0 && Ledger() == ledgerBefore && WorkspaceBytes() == workspaceBeforeOwnerChange,
                    "Read-only reentry sent a mutation or changed saved runner/session bytes.");
                Require(alerts.All(a => a.Messages.Count == 0), "A page reported an unexpected failure.");
                File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(new
                { passed = true, projections, mutations = session.Requests.Count, firstEntry = true,
                    quickReturn = true, crossViewDrain = true, canceledWait = true, changedOwnerSuppressed = true,
                    savedRunnerUnchanged = true, ledgerUnchanged = true, nativeDeviceTests = 0 }));
                Progress("PASS: changed-owner stale suppression; zero mutations; saved runner and ledger unchanged");
            }
            finally
            {
                first.Release.Set(); first.Deliver.TrySetResult(); Leave();
                foreach (var alert in alerts) alert.Dispose();
            }
        });
    }
}

public sealed class HotReentryReadDelay : IDisposable
{
    public readonly ManualResetEventSlim Release = new();
    public readonly TaskCompletionSource Held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource LeaseReleased = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Deliver = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Dispose() { Release.Set(); Deliver.TrySetResult(); }
}

public class HotReentryObservation : DispatchProxy
{
    public IChummerClient Inner = null!;
    public AndroidAccountOwnerContextAccessor Owner = null!;
    public HotReentryReadDelay? Next;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        object? result;
        try { result = method!.Invoke(Inner, args); }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
        if (method!.Name != "ObserveWorkspaceDisplayAsync"
            || method.GetGenericArguments().Single() != typeof(CharacterConditionMonitorSection)
            || Interlocked.Exchange(ref Next, null) is not { } delay)
            return result;
        return typeof(HotReentryObservation).GetMethod(nameof(DelayAsync), BindingFlags.Instance | BindingFlags.NonPublic)!
            .MakeGenericMethod(method.GetGenericArguments()).Invoke(this, [result, args![0], delay]);
    }
    private async Task<T> DelayAsync<T>(Task<T> read, OwnerContextStamp owner, HotReentryReadDelay delay)
    {
        T result = await read;
        await Owner.RunReadAsync(owner, () =>
        {
            if (!Owner.TryAcquire(owner, out var lease)) throw new InvalidOperationException("Fixture owner lease unavailable.");
            using (lease)
            {
                delay.Held.TrySetResult();
                if (!delay.Release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Fixture read was not released.");
            }
            return true;
        }, default);
        delay.LeaseReleased.TrySetResult();
        await delay.Deliver.Task.WaitAsync(TimeSpan.FromSeconds(30));
        return result;
    }
}
