using System.Reflection;
using System.Text;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Infrastructure.Workspaces;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunOutputCancellationAsync(string contentRoot)
    {
        foreach (bool json in new[] { false, true })
        {
            foreach (string phase in new[] { "queued", "before-native", "after-native" })
            foreach (string revocation in new[] { "caller", "appearance", "owner", "aba", "dispose" })
                await VerifyOutputCancellationAsync(contentRoot, json, phase, revocation);
            await VerifyOverlappingOutputCancellationAsync(contentRoot, json, cancelSecond: false);
            await VerifyOverlappingOutputCancellationAsync(contentRoot, json, cancelSecond: true);
            await VerifyOutputFailureDoesNotReplayAsync(contentRoot, json);
        }
        Console.WriteLine("PASS real SR5 JSON/original output cancellation, owner/ABA, supplied appearance lifetime, disposal, overlap and no replay.");
    }

    private static Task StartCancellationOutputAsync(NativeRewardRuntime runtime, bool json, CancellationToken token)
        => json ? runtime.Coordinator.ExportAsync(token) : runtime.Coordinator.DownloadOriginalCharacterAsync(token);

    private static SemaphoreSlim CancellationOutputGate(RunnerSessionCoordinator coordinator)
        => (SemaphoreSlim)typeof(RunnerSessionCoordinator)
            .GetField("_outputGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;

    private static async Task DrainCancellationOutputAsync(RunnerSessionCoordinator coordinator)
    {
        // Join the same production drain used by presenter publications; do not
        // clear pending state or reset the handled-binding fence in the test.
        var method = typeof(RunnerSessionCoordinator).GetMethod("ProcessPendingOutputsAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        await ((Task)method.Invoke(coordinator, [CancellationToken.None])!).WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static async Task RepeatCancellationOutputNotificationAsync(RunnerSessionCoordinator coordinator)
    {
        typeof(RunnerSessionCoordinator).GetMethod("OnPresenterStateChanged",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(coordinator, [null, EventArgs.Empty]);
        await DrainCancellationOutputAsync(coordinator);
        await DrainCancellationOutputAsync(coordinator);
    }

    private static async Task JoinCancellationOutputAsync(Task pending)
    {
        try { await pending.WaitAsync(TimeSpan.FromSeconds(30)); }
        catch (OperationCanceledException) { }
    }

    private static async Task VerifyOutputCancellationAsync(string contentRoot, bool json, string phase, string revocation)
    {
        string scenario = $"{(json ? "json" : "original")}/{phase}/{revocation}";
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        var documents = new CancellationDocuments();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            outputDocuments: documents, outputSystem: new OutputProbe());
        await InitializeReputationOwnerAsync(runtime);
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var snapshots = PersistencePartitionSnapshots(store, runtime.Id);
        string original = store.Get(ContactsOwnerA, runtime.Id).Value!.Document.Content;
        using var caller = new CancellationTokenSource();
        using var appearance = new CancellationTokenSource();
        // This exercises a page-supplied lifetime token. It does not claim that
        // existing page buttons (which currently omit tokens) are wired to it.
        using var request = CancellationTokenSource.CreateLinkedTokenSource(caller.Token, appearance.Token);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var priorBinding = runtime.Presenter.State.PendingOutputBinding;
        void Published(object? sender, EventArgs args)
        {
            if (runtime.Presenter.State.PendingOutputBinding is { } binding && !ReferenceEquals(binding, priorBinding))
                entered.TrySetResult();
        }
        async Task Pause()
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
        SemaphoreSlim gate = CancellationOutputGate(runtime.Coordinator);
        bool gateHeld = phase == "queued";
        if (gateHeld)
        {
            await gate.WaitAsync();
            runtime.Presenter.StateChanged += Published;
        }
        else if (phase == "before-native") documents.BeforeWrite = Pause;
        else documents.AfterWrite = Pause;
        Task pending = StartCancellationOutputAsync(runtime, json, request.Token);
        object? retainedBinding = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            retainedBinding = runtime.Presenter.State.PendingOutputBinding;
            Require(retainedBinding is not null && !pending.IsCompleted && owners.ActiveLeases == 0,
                "Output must remain pending at its actual boundary without retaining an owner lease: " + scenario);
            if (revocation == "caller") caller.Cancel();
            else if (revocation == "appearance") appearance.Cancel();
            else if (revocation == "dispose") runtime.Coordinator.Dispose();
            else
            {
                owners.Set(ContactsOwnerB);
                if (revocation == "aba") owners.Set(ContactsOwnerA);
                Require(runtime.Coordinator.State.WorkspaceId is null && runtime.Coordinator.State.Profile is null,
                    "Output exposed an old owner after replacement/ABA: " + scenario);
            }
        }
        finally
        {
            runtime.Presenter.StateChanged -= Published;
            release.TrySetResult();
            if (gateHeld) gate.Release();
            await JoinCancellationOutputAsync(pending);
            await DrainCancellationOutputAsync(runtime.Coordinator);
        }
        int expectedWrites = phase == "after-native" ? 1 : 0;
        Require(documents.Saved.Count == expectedWrites && documents.Attempts == (phase == "queued" ? 0 : 1)
            && owners.ActiveLeases == 0, "Revoked output crossed native selection or leaked its lease: " + scenario);
        Require(runtime.Coordinator.Notice?.StartsWith("Saved ", StringComparison.Ordinal) != true,
            "Revoked output published late success: " + scenario);
        Require(ReferenceEquals(runtime.Presenter.State.PendingOutputBinding, retainedBinding),
            "Delivery invented an empty presenter pending state: " + scenario);
        documents.BeforeWrite = documents.AfterWrite = null;
        await RepeatCancellationOutputNotificationAsync(runtime.Coordinator);
        Require(documents.Saved.Count == expectedWrites && documents.Attempts == (phase == "queued" ? 0 : 1),
            "A repeated notification replayed revoked output: " + scenario);
        if (revocation != "dispose")
        {
            owners.Set(ContactsOwnerA);
            await runtime.Presenter.LoadAsync(runtime.Id, default);
            await StartCancellationOutputAsync(runtime, json, default).WaitAsync(TimeSpan.FromSeconds(30));
            Require(documents.Saved.Count == expectedWrites + 1 && owners.ActiveLeases == 0,
                "Cancellation suppressed a fresh explicit request: " + scenario);
            RequireCancellationOutputBytes(documents.Saved[^1], json, original);
        }
        var after = PersistencePartitionSnapshots(store, runtime.Id);
        Require(snapshots.All(pair => after[pair.Key] == pair.Value), "Output changed persisted owner data: " + scenario);
    }

    private static void RequireCancellationOutputBytes((string MediaType, byte[] Bytes) saved, bool json, string original)
    {
        if (json)
        {
            using var document = JsonDocument.Parse(saved.Bytes);
            Require(saved.MediaType == "application/json" && document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.EnumerateObject().Any(), "Real SR5 JSON export bytes were not delivered.");
        }
        else Require(saved.MediaType == "application/xml" && saved.Bytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(original)),
            "Original SR5 download changed the stored native document bytes.");
    }

    private static async Task VerifyOverlappingOutputCancellationAsync(string contentRoot, bool json, bool cancelSecond)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        var documents = new CancellationDocuments();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            outputDocuments: documents, outputSystem: new OutputProbe());
        await InitializeReputationOwnerAsync(runtime);
        using var firstCancellation = new CancellationTokenSource();
        using var secondCancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        documents.BeforeWrite = async () =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
        };
        Task first = StartCancellationOutputAsync(runtime, json, firstCancellation.Token);
        Task? second = null;
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstBinding = runtime.Presenter.State.PendingOutputBinding;
        void Published(object? sender, EventArgs args)
        {
            if (runtime.Presenter.State.PendingOutputBinding is { } binding && !ReferenceEquals(binding, firstBinding))
                published.TrySetResult();
        }
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            firstBinding = runtime.Presenter.State.PendingOutputBinding;
            runtime.Presenter.StateChanged += Published;
            second = StartCancellationOutputAsync(runtime, !json, secondCancellation.Token);
            await published.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Require(!first.IsCompleted && !second.IsCompleted && documents.Attempts == 1 && owners.ActiveLeases == 0,
                "Overlapping requests lost their pending state or entered native delivery concurrently.");
            if (cancelSecond) secondCancellation.Cancel(); else firstCancellation.Cancel();
        }
        finally
        {
            runtime.Presenter.StateChanged -= Published;
            release.TrySetResult();
            await JoinCancellationOutputAsync(first);
            if (second is not null) await JoinCancellationOutputAsync(second);
            await DrainCancellationOutputAsync(runtime.Coordinator);
        }
        int expectedWrites = cancelSecond ? 0 : 1;
        Require(documents.Saved.Count == expectedWrites && documents.Attempts == (cancelSecond ? 1 : 2),
            "Overlap applied one caller's cancellation to another binding, or delivered a superseded receipt.");
        if (!cancelSecond)
            RequireCancellationOutputBytes(documents.Saved[0], !json,
                new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!.Document.Content);
        documents.BeforeWrite = null;
        await RepeatCancellationOutputNotificationAsync(runtime.Coordinator);
        Require(documents.Saved.Count == expectedWrites && documents.Attempts == (cancelSecond ? 1 : 2),
            "Overlap automatically replayed an output.");
        await StartCancellationOutputAsync(runtime, json, default).WaitAsync(TimeSpan.FromSeconds(30));
        Require(documents.Saved.Count == expectedWrites + 1 && owners.ActiveLeases == 0,
            "Overlap blocked a fresh output or leaked a lease.");
    }

    private static async Task VerifyOutputFailureDoesNotReplayAsync(string contentRoot, bool json)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        var documents = new CancellationDocuments
        {
            AfterWrite = () => Task.FromException(new IOException("Simulated provider completion failure."))
        };
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            outputDocuments: documents, outputSystem: new OutputProbe());
        await InitializeReputationOwnerAsync(runtime);
        await StartCancellationOutputAsync(runtime, json, default).WaitAsync(TimeSpan.FromSeconds(30));
        Require(documents.Saved.Count == 1 && documents.Attempts == 1
            && runtime.Coordinator.Notice?.StartsWith("Saved ", StringComparison.Ordinal) != true,
            "A provider failure after writing reported success or replayed the write.");
        documents.AfterWrite = null;
        await RepeatCancellationOutputNotificationAsync(runtime.Coordinator);
        Require(documents.Saved.Count == 1 && documents.Attempts == 1, "A failed native attempt was blindly replayed.");
        await StartCancellationOutputAsync(runtime, json, default).WaitAsync(TimeSpan.FromSeconds(30));
        Require(documents.Saved.Count == 2 && documents.Attempts == 2 && owners.ActiveLeases == 0,
            "Failure prevented a fresh explicit output.");
    }

    private sealed class CancellationDocuments : IAndroidDocumentService
    {
        internal int Attempts { get; private set; }
        internal List<(string MediaType, byte[] Bytes)> Saved { get; } = [];
        internal Func<Task>? BeforeWrite { get; set; }
        internal Func<Task>? AfterWrite { get; set; }

        public Task<AndroidDocument?> OpenAsync(CancellationToken cancellationToken)
            => throw new InvalidOperationException("No input is expected.");

        public Task<bool> SaveAsAsync(string name, string mediaType, Stream content, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Unbound output is forbidden.");

        public async Task<bool> SaveAsAsync(string name, string mediaType, Stream content,
            Func<bool> isOriginalContextCurrent, CancellationToken cancellationToken)
        {
            Attempts++;
            if (BeforeWrite is not null) await BeforeWrite();
            cancellationToken.ThrowIfCancellationRequested();
            if (!isOriginalContextCurrent()) return false;
            using var bytes = new MemoryStream();
            await content.CopyToAsync(bytes, cancellationToken);
            Saved.Add((mediaType, bytes.ToArray()));
            if (AfterWrite is not null) await AfterWrite();
            // Deliberately report the completed native write even if the caller
            // was revoked during AfterWrite. The coordinator must fence feedback.
            return true;
        }
    }
}
