using System.Net;
using System.Text;
using System.Text.Json;
using Chummer.Android.Platform;
using Chummer.Run.Contracts.Community;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunOriginChapterNotificationHttpCasesAsync()
    {
        await RunNotificationDispatchRecoveryAsync();
        await RunNotificationCredentialContentionAsync();
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("notification-subject", "notification-grant");
        var account = new AndroidOriginChapterNotificationAccount(fixture.Account);
        var owner = await account.CurrentAsync(default);
        Require(owner is not null, "The linked test account has no notification authority.");
        var source = OriginChapterNotificationTests.Source();
        var facts = source.Facts.ToArray();
        source = source with { Facts = facts };
        var captured = OriginChapterSourceIdentity.Capture(source);
        var ready = OriginChapterNotificationTests.Job(captured, "Synthetic full transport chapter.");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.BeforeHttpResponse = async () =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(5));
        };
        var paths = new List<string>();
        fixture.ChapterResponse = (path, _) =>
        {
            paths.Add(path);
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(ready, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                    Encoding.UTF8, "application/json")
            };
        };
        OriginChapterSource? observed = null;
        fixture.Account.ChapterNotificationObserver = (observedOwner, observedSource, result) =>
        {
            if (result is { Outcome: AndroidOriginChapterOutcome.Unavailable, Job: null,
                RetryableReadFailure: false, UnknownRemoteOutcome: false }) return Task.CompletedTask;
            Require(observedOwner == owner && result.Outcome == AndroidOriginChapterOutcome.Available,
                "Authenticated observation changed owner/result.");
            observed = observedSource;
            return Task.CompletedTask;
        };
        var ui = fixture.Account.ReadChapterAsync(fixture.Owner.Capture(), source);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        facts[0] = facts[0] with { Text = "Changed by the caller during the await." };
        var background = account.ReadAsync(owner!, captured, default);
        using var canceled = new CancellationTokenSource();
        var detached = account.ReadAsync(owner!, captured, canceled.Token);
        var detachedUi = fixture.Account.ReadChapterAsync(fixture.Owner.Capture(), captured, canceled.Token);
        canceled.Cancel();
        bool cancellationObserved = false;
        try { await detached; } catch (OperationCanceledException) { cancellationObserved = true; }
        Require(cancellationObserved && !background.IsCompleted && fixture.ChapterRequests == 1,
            "Canceling a waiter canceled shared work or issued another status call.");
        var canceledUi = await detachedUi.WaitAsync(TimeSpan.FromSeconds(5));
        Require(canceledUi is { Outcome: AndroidOriginChapterOutcome.Unavailable, Job: null,
            RetryableReadFailure: false, UnknownRemoteOutcome: false }
            && !ui.IsCompleted && !background.IsCompleted && fixture.ChapterRequests == 1,
            "Canceling a public read escaped its result contract or interrupted another waiter.");
        release.SetResult();
        var results = await Task.WhenAll(ui, background).WaitAsync(TimeSpan.FromSeconds(5));
        Require(results.All(result => result.Outcome == AndroidOriginChapterOutcome.Available)
            && fixture.ChapterRequests == 1 && paths.SequenceEqual(["/api/v2/android/linked/origin/chapters/read"]),
            "Foreground/background reads failed to coalesce or dispatched a mutation.");
        Require(observed is not null && OriginChapterSourceIdentity.Digest(observed) == OriginChapterSourceIdentity.Digest(captured),
            "The registration observed caller-mutated facts after HTTP completed.");
        // Only in-flight requests are shared. A completed read must not become
        // an accidental cache while its cleanup continuation awaits a thread.
        fixture.ChapterResponse = (_, _) => new(HttpStatusCode.Conflict);
        Require((await account.ReadAsync(owner!, captured, default)).Outcome == AndroidOriginChapterOutcome.Conflict
            && fixture.ChapterRequests == 2, "A completed status response was reused by a later read.");
        int beforeCanceled = fixture.ChapterRequests;
        try { await account.ReadAsync(owner!, captured, canceled.Token); }
        catch (OperationCanceledException) { }
        Require(fixture.ChapterRequests == beforeCanceled, "An already canceled read dispatched HTTP.");
        var preCanceledUi = await fixture.Account.ReadChapterAsync(fixture.Owner.Capture(), captured, canceled.Token)
            .WaitAsync(TimeSpan.FromSeconds(5));
        Require(preCanceledUi is { Outcome: AndroidOriginChapterOutcome.Unavailable, Job: null,
            RetryableReadFailure: false, UnknownRemoteOutcome: false }
            && fixture.ChapterRequests == beforeCanceled,
            "A pre-canceled public read escaped its result contract or dispatched HTTP.");
        await fixture.LinkAsync("different-subject", "different-grant");
        Require(!account.IsCurrent(owner!) && !await account.RunCurrentAsync(owner!, () => throw new InvalidOperationException("Foreign lease"), default),
            "Relinking preserved a stale credential lease.");
        int readsBefore = fixture.ChapterRequests;
        Require((await account.ReadAsync(owner!, captured, default)).Outcome == AndroidOriginChapterOutcome.Unauthorized
            && fixture.ChapterRequests == readsBefore, "A stale notification authority dispatched HTTP.");
        Console.WriteLine("PASS shared signed chapter status read, detached cancellation, immutable observation and stale owner rejection");
    }

    private static async Task RunNotificationDispatchRecoveryAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("dispatch-subject", "dispatch-grant");
        var account = new AndroidOriginChapterNotificationAccount(fixture.Account);
        var clock = new OriginChapterNotificationTests.Clock();
        var sink = new OriginChapterNotificationTests.Sink();
        var scheduler = new OriginChapterNotificationTests.Scheduler();
        string directory = Directory.CreateTempSubdirectory("origin-notice-http-dispatch-").FullName;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<AndroidOriginChapterResult>? request = null;
        try
        {
            var store = new OriginChapterNotificationFileStore(directory);
            var queue = new OriginChapterNotificationQueue(account, store, sink, scheduler, clock);
            fixture.Account.ChapterNotificationPreparing = queue.PrepareRequestAsync;
            var source = OriginChapterNotificationTests.Source();
            var ready = OriginChapterNotificationTests.Job(source, "Recovered exact transport chapter.");
            var paths = new List<string>();
            fixture.ChapterResponse = (path, body) =>
            {
                paths.Add(path);
                if (path.EndsWith("/read", StringComparison.Ordinal))
                    Require(body["requestId"]!.GetValue<string>() == ready.RequestId, "Restart read a different request.");
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(ready,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8, "application/json") };
            };
            fixture.BeforeHttpResponse = async () => { entered.TrySetResult(); await release.Task.WaitAsync(TimeSpan.FromSeconds(5)); };
            request = fixture.Account.RequestChapterAsync(fixture.Owner.Capture(), source, true);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Require(!request.IsCompleted && fixture.ChapterRequests == 1 && store.Load().Entries.Single().RequestId == ready.RequestId
                && scheduler.Next == clock.Now.AddMinutes(5), "Generation dispatched before durable recovery/scheduling.");
            // The original response/observer has not run. A fresh queue/store
            // must recover solely from intent already present at dispatch.
            fixture.BeforeHttpResponse = null;
            clock.Now = clock.Now.AddMinutes(5);
            var recoveredSink = new OriginChapterNotificationTests.Sink();
            var recovered = new OriginChapterNotificationQueue(account, new OriginChapterNotificationFileStore(directory),
                recoveredSink, scheduler, clock);
            await recovered.RestoreAsync();
            await recovered.PollAsync();
            Require(paths.SequenceEqual(["/api/v2/android/linked/origin/chapters/read"])
                && fixture.ChapterRequests == 2 && recoveredSink.Shown.Count == 1,
                "Dispatch-boundary recovery replayed generation/acceptance or missed completion.");
            release.TrySetResult();
            await request.WaitAsync(TimeSpan.FromSeconds(5));
            int before = fixture.ChapterRequests;
            fixture.Account.ChapterNotificationPreparing = (_, _, _) => Task.FromException<bool>(new IOException("Synthetic storage failure"));
            var rejected = await fixture.Account.RequestChapterAsync(fixture.Owner.Capture(), OriginChapterNotificationTests.Source("blocked"), true);
            Require(rejected.Outcome == AndroidOriginChapterOutcome.Unavailable && !rejected.UnknownRemoteOutcome
                && fixture.ChapterRequests == before, "Failed intent persistence still dispatched generation.");
            fixture.Account.ChapterNotificationPreparing = (_, _, _) => Task.FromResult(false);
            rejected = await fixture.Account.RequestChapterAsync(fixture.Owner.Capture(), OriginChapterNotificationTests.Source("full"), true);
            Require(rejected.Outcome == AndroidOriginChapterOutcome.Unavailable && fixture.ChapterRequests == before,
                "Refused intent admission still dispatched generation.");
        }
        finally
        {
            release.TrySetResult();
            if (request is not null) await request.WaitAsync(TimeSpan.FromSeconds(5));
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task RunNotificationCredentialContentionAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("contention-subject", "contention-grant");
        var account = new AndroidOriginChapterNotificationAccount(fixture.Account);
        var owner = (await account.CurrentAsync(default))!;
        var source = OriginChapterNotificationTests.Source();
        var ready = OriginChapterNotificationTests.Job(source, "Lease-protected full chapter.");
        var store = new OriginChapterNotificationTests.MemoryStore();
        var sink = new OriginChapterNotificationTests.Sink();
        var queue = new OriginChapterNotificationQueue(account, store, sink, new OriginChapterNotificationTests.Scheduler());
        var gate = (SemaphoreSlim)typeof(AndroidAccountLinkService).GetField("_credentialCommitGate",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(fixture.Account)!;
        await gate.WaitAsync();
        Task observation;
        try
        {
            observation = queue.ObserveAsync(owner, source, new(AndroidOriginChapterOutcome.Available, ready));
            Require(!observation.IsCompleted && store.Document.Entries.Length == 0, "Held writer did not defer notification enrollment.");
        }
        finally { gate.Release(); }
        await observation.WaitAsync(TimeSpan.FromSeconds(5));
        var route = await queue.ResolveAsync(sink.Shown.Single(), default);
        Require(route is not null, "Current-owner contention discarded registration.");
        fixture.ChapterResponse = (_, _) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(ready,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8, "application/json") };
        var read = await queue.ReadForTapAsync(route!, source, default);
        Require(read?.Text == ready.DraftText, "Exact tap lookup did not return authorized text.");
        await gate.WaitAsync();
        bool displayed = false;
        Task<bool> display;
        try
        {
            display = queue.RunCurrentAsync(route!, () => displayed = read?.Text == ready.DraftText, default);
            Require(!display.IsCompleted && !displayed, "Final display lease synchronously blocked or bypassed the writer.");
        }
        finally { gate.Release(); }
        Require(await display.WaitAsync(TimeSpan.FromSeconds(5)) && displayed, "Same-owner display failed after writer release.");
        await gate.WaitAsync();
        try
        {
            display = queue.RunCurrentAsync(route!, () => throw new InvalidOperationException("Foreign chapter display"), default);
            Require(!display.IsCompleted, "Account-change case did not await the writer.");
            fixture.Account.OwnerAuthority.Invalidate();
        }
        finally { gate.Release(); }
        Require(!await display.WaitAsync(TimeSpan.FromSeconds(5)), "Account change admitted an obsolete display lease.");
    }
}
