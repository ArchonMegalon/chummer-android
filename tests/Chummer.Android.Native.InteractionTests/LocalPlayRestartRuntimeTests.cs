using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Session;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

internal static partial class AfterRunAuthorityHarness
{
    // Managed MAUI only. Each phase is a separate OS process, with production
    // workspace, outbox and ledger files. No presenter screen/result is supplied.
    public static async Task RunLocalPlayRestartAsync(string contentRoot, string output)
    {
        Require(Directory.Exists(Path.Combine(contentRoot, "data")), "Content root must be Core/Chummer, containing data/.");
        output = Path.GetFullPath(output);
        Require(!Directory.Exists(output), "Use a fresh private output directory for restart evidence.");
        Directory.CreateDirectory(output);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(output, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(output, "binaries.json"), JsonSerializer.Serialize(new[]
            { typeof(AfterRunAuthorityHarness).Assembly, typeof(Sr5TableWizardPage).Assembly,
                typeof(Sr5LocalPlayPresenter).Assembly, typeof(FileSessionLedgerStore).Assembly }
            .ToDictionary(a => a.GetName().Name!, a => new { a.Location,
                sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(a.Location))) })));
        foreach (string phase in new[] { "commit-and-exit", "unavailable", "recover", "cold-read" })
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!)
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
                start.ArgumentList.Add(typeof(AfterRunAuthorityHarness).Assembly.Location);
            foreach (string argument in new[] { "--local-play-restart-phase", Path.GetFullPath(contentRoot), output, phase })
                start.ArgumentList.Add(argument);
            using var child = Process.Start(start) ?? throw new InvalidOperationException("Restart child could not start.");
            Task<string> stdout = child.StandardOutput.ReadToEndAsync(), stderr = child.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try { await child.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync();
                throw new TimeoutException($"Restart phase {phase} exceeded 120 seconds; owned process tree terminated.");
            }
            finally
            {
                File.WriteAllText(Path.Combine(output, phase + ".log"), await stdout + await stderr);
            }
            Require(child.ExitCode == (phase == "commit-and-exit" ? 73 : 0),
                $"Restart phase {phase} failed ({child.ExitCode}); see {Path.Combine(output, phase + ".log")}.");
            Console.WriteLine($"PASS restart phase {phase}: process={child.Id}, exit={child.ExitCode}");
        }
        Console.WriteLine("LOCAL_PLAY_RESTART_SUMMARY total=3 passed=3 failed=0: unavailable retains custody; original recovery exactly once; cold runner usable. Managed Linux MAUI; no native Android/device evidence.");
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(new
        { total = 3, passed = 3, failed = 0, processes = 4, nativeDeviceTests = 0, boundary = "managed MAUI with durable local Core storage" }));
    }

    public static async Task RunLocalPlayRestartPhaseAsync(string contentRoot, string output, string phase)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            void Progress(string message) => File.AppendAllText(Path.Combine(output, phase + "-progress.log"),
                DateTimeOffset.UtcNow.ToString("O") + " " + message + Environment.NewLine);
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            using var application = new LoadedDroneApplication();
            ProductionApplicationResources.Apply(Application.Current!);
            var preferences = new RestartPlayPreferences(Path.Combine(output, "preferences.json"));
            using var account = new ActualAccountFixture(); // Synthetic local account service; no external provider.
            var client = DispatchProxy.Create<ISessionClient, RestartPlaySessionObserver>();
            var observer = (RestartPlaySessionObserver)client;
            observer.Trace = Progress;
            observer.ReadbackUnavailable = phase == "unavailable";
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                retainedStateDirectory: Path.Combine(output, "state"), durablePlay: true, beforeRunGear: true, creationFinalization: true,
                accountService: account.Account, linkedOwners: account.Owner, preferenceStore: preferences,
                localPlayClientDecorator: inner => { observer.Inner = inner; return client; });
            Progress("Runtime constructed; initializing normal startup");
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
            string manifestPath = Path.Combine(output, "original.json");
            RestartPlayOriginal? original = phase == "commit-and-exit" ? null
                : JsonSerializer.Deserialize<RestartPlayOriginal>(File.ReadAllText(manifestPath))!;
            if (original is null)
            {
                // Reuse the canonical synthetic fixture from the existing
                // ConditionReceipt5412 tests. Core creates/finalizes its own
                // trusted runner; no imported authority or Play result is forged.
                Progress("Preparing existing canonical finalization fixture");
                PrepareActualFinalizationReadyContext(runtime);
                await runtime.Shell.InitializeAsync(default);
                await runtime.Presenter.InitializeAsync(default);
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                var ready = runtime.Coordinator.LoadCreationFinalization().Value!;
                var review = await runtime.Coordinator.ReviewCreationFinalizationAsync(ready.Binding, FinalizationFixtureCash(ready));
                Require(review.Value is { CanConfirm: true }, "Canonical fixture finalization review failed.");
                var finalized = await runtime.Coordinator.ConfirmCreationFinalizationAsync(review.Value!, "restart-play-fixture-finalization");
                Require(finalized.Outcome == CharacterCreationFinalizationOutcomes.Applied, "Core did not finalize the synthetic runner.");
                Progress("Activating finalized saved runner");
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            }
            // Restart uses ordinary startup restoration of the persisted selection.
            // Never import, activate a different runner, or supply a display state.
            var state = runtime.Coordinator.State;
            Require(state.WorkspaceId is not null && state.DisplayOwnerContext is { IsValid: true }
                && state.Session.ActiveWorkspaceId == state.WorkspaceId && state.Session.OwnerContext == state.DisplayOwnerContext
                && runtime.Shell.State.OwnerContext == state.DisplayOwnerContext && state.Profile?.Created == true
                && state.Rules?.GameEdition == "SR5" && state.ContentRevision == state.SavedRevision
                && !state.IsDirty && !state.IsBusy && state.Error is null, "Normal startup did not restore a clean current SR5 owner/runner.");
            string workspace = state.WorkspaceId!.Value.Value;
            var owner = state.DisplayOwnerContext!.Value;
            var workspaceStore = (FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>();
            bool admittedSources = original is not null;
            WorkspaceStoredDocument ReadSaved() => admittedSources
                ? workspaceStore.WithCurrentRuleEnvironment(account.Owner, owner, new(workspace), (document, _) => document)
                : workspaceStore.Get(new(workspace)).Value
                    ?? throw new InvalidOperationException("The synthetic native runner could not be read before Play admission.");
            string Saved() => JsonSerializer.Serialize(ReadSaved());
            string savedXml = ReadSaved().Document.Content;
            var journal = new Sr5LocalPlayJournal(Path.Combine(runtime.StateDirectory, "sr5-local-play-requests"));
            var ledger = runtime.Services.GetRequiredService<FileSessionLedgerStore>();
            SessionPlayStoredOperation[] Operations() => ledger.Inspect(owner.Owner, workspace,
                reader => reader?.ReadOperations().ToArray() ?? []);
            string saved = Saved();
            if (original is not null)
            {
                Require(original.Workspace == workspace && original.Owner == owner.Owner.NormalizedValue,
                    "Restart changed the owner partition or selected runner.");
                Require(original.SavedDocument == saved, "Restart changed the canonical saved runner.");
                Require(original.ProcessId != Environment.ProcessId, "Recovery did not cross an OS process boundary.");
            }

            // Runner is the normal selected-runner tab. Its actual Career rows
            // issue the Play page; the test never constructs or injects that page.
            var root = new BuildPage(runtime.Coordinator);
            Progress("Attaching normal Runner page");
            var navigation = new NavigationPage(root);
            application.Window.Page = navigation;
            var pageAlerts = new List<IssuedPageAlerts>();
            void AttachAlerts(Page page)
            {
                // The Linux controls have no native scroll handler. Acknowledge
                // presentation completion, as the existing issued-page tests do.
                foreach (var scroll in IssuedElements(page).OfType<ScrollView>())
                    scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                pageAlerts.Add(new IssuedPageAlerts(page, application.Window,
                    page is Sr5TableWizardPage ? args => { Progress("Accepting rendered confirmation: " + args.Title); args.SetResult(true); } : null));
            }
            AttachAlerts(root);
            navigation.Pushed += (_, args) => AttachAlerts(args.Page);
            async Task Appear(NativePageBase page)
            {
                Progress("Joining attached appearance: " + page.GetType().Name);
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(pageAlerts.All(a => a.Messages.Count == 0), "Attached page reported: "
                    + string.Join(" | ", pageAlerts.SelectMany(a => a.Messages)));
                IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(pageAlerts.All(a => a.Messages.Count == 0), "Normal page reported: "
                    + string.Join(" | ", pageAlerts.SelectMany(a => a.Messages)));
            }
            Button Find(Page page, string id) => IssuedElements(page).OfType<Button>().SingleOrDefault(b => b.AutomationId == id)
                ?? throw new InvalidOperationException("Missing rendered control " + id + ": "
                    + string.Join(" | ", IssuedElements(page).OfType<Label>().Select(l => l.Text)));
            async Task Click(Page page, Button button)
            {
                Require(button.IsEnabled && button.IsVisible && IssuedElements(page).Contains(button)
                    && ReferenceEquals(page.GetParentWindow(), application.Window)
                    && ReferenceEquals(navigation.CurrentPage, page), "Action must use an enabled control on the current attached page.");
                using var actionAlerts = page is Sr5TableWizardPage
                    ? new IssuedPageAlerts(page, application.Window, args =>
                        { Progress("Accepting rendered confirmation: " + args.Title); args.SetResult(true); }) : null;
                Progress("Clicking " + button.AutomationId);
                try { await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked())); }
                catch (Exception error)
                {
                    object Field(object target, string name) => target.GetType().GetField(name,
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
                    Progress("Click failed: " + error + "; workspaceGate=" + ((SemaphoreSlim)Field(runtime.Coordinator, "_workspaceActivationGate")).CurrentCount
                        + "; readGate=" + ((SemaphoreSlim)Field(account.Owner, "_scheduledReadGate")).CurrentCount
                        + "; credentialGate=" + ((SemaphoreSlim)Field(Field(account.Owner, "_authority"), "_credentialGate")).CurrentCount
                        + "; platformEnabled=" + ((IVisualElementController)page).IsPlatformEnabled);
                    throw;
                }
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            await Appear(root);
            Progress("Opening Career through rendered row");
            await Click(root, Find(root, "build-sr5-career-wizard"));
            var career = navigation.CurrentPage as Sr5CareerWizardPage ?? throw new InvalidOperationException("Runner did not issue Career.");
            await Appear(career);
            Progress("Opening action family through rendered row");
            var route = Sr5CareerWizardPhoneCatalog.Actions.Single(a => a.ActionId == Sr5CareerWizardActionIds.Playtime);
            var family = Sr5CareerWizardPhoneCatalog.Families.Single(f => f.FamilyId == route.FamilyId);
            await Click(career, Find(career, family.RouteId));
            var familyPage = (NativePageBase)navigation.CurrentPage;
            await Appear(familyPage);
            Progress("Opening Play through rendered row");
            await Click(familyPage, Find(familyPage, route.AutomationId));
            var play = navigation.CurrentPage as Sr5TableWizardPage ?? throw new InvalidOperationException("Career did not issue Play.");
            await Appear(play);
            Progress("Normal Play entry loaded");
            await pageAlerts.Last().PreflightAsync();
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var panel = (Sr5LocalPlayPanel)typeof(Sr5TableWizardPage).GetField("_durablePlay", fields)!.GetValue(play)!;
            Sr5LocalPlayPresenter Presenter() => (Sr5LocalPlayPresenter)typeof(Sr5LocalPlayPanel)
                .GetField("_presenter", fields)!.GetValue(panel)!;
            void SaveEvidence(string name, object value) => File.WriteAllText(Path.Combine(output, phase + "-" + name + ".json"), JsonSerializer.Serialize(value));
            SaveEvidence("entry", new { context = runtime.Coordinator.CaptureLocalPlayContext(1), screen = Presenter()?.Screen });
            try
            {
                if (original is null)
                {
                    Require(Operations().Length == 0, "Fixture already has Play effects.");
                    // Enter full durable Play using the ordinary rendered action.
                    // Recovery must bypass this Initial Edge entry on restart.
                    await Click(play, Find(play, "sr5-local-play-open-all-actions"));
                    Require(Presenter().Screen.Frame is { } current && Presenter().IsCurrent(current),
                        "Opening all Play actions did not issue a current frame: " + Presenter().Screen.Message);
                    // First Play admission retains its source authority. Baseline
                    // that storage before the action, while independently checking
                    // that admission itself preserved the canonical character XML.
                    admittedSources = true;
                    Require(ReadSaved().Document.Content == savedXml,
                        "Opening Play changed the canonical character XML.");
                    saved = Saved();
                    var spend = Find(play, "sr5-local-play-edge-spend");
                    observer.AfterCommit = result =>
                    {
                        var pending = journal.ReadPending(owner.Owner.NormalizedValue, workspace);
                        Require(pending is not null && observer.Requests.Count == 1 && result.Payload is not null,
                            "Crash boundary lacks the real persisted request and Core acknowledgement.");
                        var operation = Operations().Single();
                        Require(operation.Intent.Events.Single().EventType == SessionEventTypes.ResourceSpend
                            && operation.Intent.Events.Single().Payload["trackerId"].StringValue == "edge"
                            && operation.Result!.Snapshot!.Trackers.Single(t => t.Definition.TrackerId == "edge") is { } edge
                            && edge.CurrentValue == edge.Definition.MaximumValue - 1,
                            "Rendered action did not spend exactly one Edge.");
                        Require(operation.Intent.OperationId == observer.Requests.Single().OperationId
                            && operation.Result?.Snapshot is not null && operation.Result.Failure is null,
                            "Core did not durably commit the original operation before exit.");
                        var evidence = new RestartPlayOriginal(workspace, owner.Owner.NormalizedValue, saved,
                            pending!.RequestJson, operation, Environment.ProcessId);
                        File.WriteAllText(manifestPath, JsonSerializer.Serialize(evidence));
                        Require(Saved() == saved, "Session action changed canonical runner bytes.");
                        Console.WriteLine("CRASH after real Core commit, before the actual page receives acknowledgement: " + operation.Intent.OperationId);
                        Console.Out.Flush();
                        Environment.Exit(73); // No coordinator/presenter disposal or manufactured recovery notice.
                    };
                    await Click(play, spend);
                    throw new InvalidOperationException("The rendered Edge action never reached the durable crash boundary: " + Presenter()?.Screen.Message);
                }

                Require(!IssuedElements(play).Any(e => e.AutomationId == "sr5-local-play-initial-edge-spend"),
                    "Restart hid the original request behind Initial Edge.");
                if (phase != "cold-read")
                {
                    var pending = journal.ReadPending(owner.Owner.NormalizedValue, workspace);
                    Require(pending?.RequestJson == original.RequestJson && Presenter().Screen.Pending?.RequestJson == original.RequestJson,
                        "Normal entry did not retain the exact original request.");
                    int reads = observer.Recoveries.Count;
                    var recover = Find(play, "sr5-local-play-recover");
                    await Click(play, recover);
                    Require(observer.Recoveries.Count > reads && observer.Recoveries.Skip(reads).All(r =>
                        r.Owner == owner && r.Workspace == workspace && r.Operation == original.Operation.Intent.OperationId),
                        "Rendered recovery did not reread the same operation under the current owner/runner.");
                    Require(observer.Requests.Count == 0, "Recovery resubmitted a mutation.");
                    if (phase == "unavailable")
                    {
                        Require(journal.ReadPending(owner.Owner.NormalizedValue, workspace)?.RequestJson == original.RequestJson
                            && Presenter().Screen.Pending is not null && Presenter().Screen.Frame is null,
                            "Unavailable readback cleared custody or authorized new effects.");
                        Require(Find(play, "sr5-local-play-recover").IsEnabled, "Pending recovery cannot be checked again.");
                    }
                    else
                    {
                        Require(journal.ReadPending(owner.Owner.NormalizedValue, workspace) is null && Presenter().Screen.Pending is null,
                            "Successful original readback did not clear the pending request.");
                        Require(observer.Results.Last().Payload is { } result
                            && result.OperationId == original.Operation.Intent.OperationId
                            && JsonSerializer.Serialize(result) == JsonSerializer.Serialize(original.Operation.Result),
                            "Recovery did not return the original persisted result.");
                        await Click(play, Find(play, "sr5-local-play-reload"));
                        Require(Presenter().Screen.Frame is { } frame && Presenter().IsCurrent(frame), "Recovered runner has no usable current frame.");
                        var entry = IssuedElements(play).OfType<Entry>().Single(e => e.AutomationId == "sr5-local-play-note");
                        entry.Text = "Usable after original restart recovery";
                        await Click(play, Find(play, "sr5-local-play-note-save"));
                        Require(observer.Requests.Count == 1 && observer.Requests[0].OperationId != original.Operation.Intent.OperationId
                            && observer.Requests[0].Events.Single().EventType == SessionEventTypes.NoteAppend,
                            "Follow-up rendered action failed or reused the original identity.");
                    }
                }
                else
                {
                    Require(journal.ReadPending(owner.Owner.NormalizedValue, workspace) is null && Presenter().Screen.Pending is null,
                        "Completed recovery returned to pending after another process restart.");
                    Require(Presenter().Screen.Frame is { } frame && Presenter().IsCurrent(frame)
                        && frame.Snapshot.Play!.History.Count(e => e.EventType == SessionEventTypes.NoteAppend
                            && e.Payload.TryGetValue("text", out var text) && text.StringValue == "Usable after original restart recovery") == 1,
                        "Cold normal entry did not retain the one subsequent action.");
                    Require(observer.Requests.Count == 0, "Cold entry repeated a mutation.");
                }
                var operations = Operations();
                Require(operations.Count(o => o.Intent.OperationId == original.Operation.Intent.OperationId) == 1
                    && JsonSerializer.Serialize(operations.Single(o => o.Intent.OperationId == original.Operation.Intent.OperationId))
                        == JsonSerializer.Serialize(original.Operation), "Original operation/result changed or duplicated.");
                Require(operations.Length == (phase == "unavailable" ? 1 : 2), "Unexpected effects in the durable ledger.");
                Require(operations.SelectMany(o => o.Intent.Events).Count(e => e.EventType == SessionEventTypes.ResourceSpend) == 1
                    && operations.Last().Result!.Snapshot!.Trackers.Single(t => t.Definition.TrackerId == "edge").CurrentValue
                        == original.Operation.Result!.Snapshot!.Trackers.Single(t => t.Definition.TrackerId == "edge").CurrentValue,
                    "Recovery or subsequent use spent Edge again.");
                Require(Saved() == original.SavedDocument, "Recovery or subsequent Play changed canonical saved runner bytes.");
                SaveEvidence("ledger", operations);
                SaveEvidence("readbacks", observer.Recoveries);
                SaveEvidence("screen", Presenter().Screen);
                SaveEvidence("result", new { phase, processId = Environment.ProcessId, workspace, owner = owner.Owner.NormalizedValue,
                    original = original.Operation.Intent.OperationId, applies = observer.Requests.Count, passed = true });
                Console.WriteLine("PASS " + phase + ": real issued page, current owner/runner, durable original identity; no duplicated effect.");
            }
            finally
            {
                IssuedPageLifecycle(play, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
                foreach (var alerts in pageAlerts.AsEnumerable().Reverse()) alerts.Dispose();
            }
        });
    }

    private sealed record RestartPlayOriginal(string Workspace, string Owner, string SavedDocument,
        string RequestJson, SessionPlayStoredOperation Operation, int ProcessId);
}

// Failure injection is exclusively at the session transport boundary. Successful
// results always come from the actual local Core service and its private ledger.
public class RestartPlaySessionObserver : DispatchProxy
{
    public ISessionClient Inner = null!;
    public bool ReadbackUnavailable;
    public Action<SessionApiResult<SessionOverlaySnapshot>>? AfterCommit;
    public Action<string>? Trace;
    public List<SessionPatchRequest> Requests = [];
    public List<RestartPlayReadback> Recoveries = [];
    public List<SessionApiResult<SessionPlayOperationResult>> Results = [];
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        Trace?.Invoke("Session client: " + method!.Name);
        if (method!.Name == "RecoverCharacterOperationAsync")
        {
            Recoveries.Add(new((OwnerContextStamp)args![0]!, (string)args[1]!, (string)args[2]!));
            if (ReadbackUnavailable)
                return Task.FromException<SessionApiResult<SessionPlayOperationResult>>(new IOException("Synthetic private storage read interruption."));
            return ObserveRecovery((Task<SessionApiResult<SessionPlayOperationResult>>)method.Invoke(Inner, args)!);
        }
        if (method.Name == "ApplyLocalCharacterPatchesAsync")
        {
            Requests.Add(args!.OfType<SessionPatchRequest>().Single());
            return ObserveApply((Task<SessionApiResult<SessionOverlaySnapshot>>)method.Invoke(Inner, args)!);
        }
        return method.Invoke(Inner, args);
    }
    private async Task<SessionApiResult<SessionOverlaySnapshot>> ObserveApply(Task<SessionApiResult<SessionOverlaySnapshot>> task)
    {
        var result = await task;
        try { AfterCommit?.Invoke(result); }
        catch (Exception error) { Trace?.Invoke("Commit boundary assertion failed: " + error); throw; }
        return result;
    }
    private async Task<SessionApiResult<SessionPlayOperationResult>> ObserveRecovery(Task<SessionApiResult<SessionPlayOperationResult>> task)
    { var result = await task; Results.Add(result); return result; }
}

public sealed record RestartPlayReadback(OwnerContextStamp Owner, string Workspace, string Operation);

// Linux has no Android Preferences implementation. Persist only this test's
// platform preferences; authority, workspace/outbox/ledger storage stay real.
internal sealed class RestartPlayPreferences(string path) : IPreferences
{
    private readonly Dictionary<string, JsonElement> values = File.Exists(path)
        ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(path))! : [];
    private static string Key(string key, string? shared) => JsonSerializer.Serialize(new[] { shared, key });
    public bool ContainsKey(string key, string? sharedName = null) { lock (values) return values.ContainsKey(Key(key, sharedName)); }
    public T Get<T>(string key, T defaultValue, string? sharedName = null)
    { lock (values) return values.TryGetValue(Key(key, sharedName), out var value) ? value.Deserialize<T>()! : defaultValue; }
    public void Set<T>(string key, T value, string? sharedName = null)
    { lock (values) { values[Key(key, sharedName)] = JsonSerializer.SerializeToElement(value); Save(); } }
    public void Remove(string key, string? sharedName = null)
    { lock (values) { values.Remove(Key(key, sharedName)); Save(); } }
    public void Clear(string? sharedName = null)
    { lock (values) { foreach (string key in values.Keys.Where(k => JsonSerializer.Deserialize<string?[]>(k)![0] == sharedName).ToArray()) values.Remove(key); Save(); } }
    private void Save()
    {
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(path + ".tmp", options))
        { JsonSerializer.Serialize(stream, values); stream.Flush(flushToDisk: true); }
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
