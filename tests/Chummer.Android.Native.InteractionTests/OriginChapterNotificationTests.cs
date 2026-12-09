using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Run.Contracts.Community;

internal static class OriginChapterNotificationTests
{
    internal static OriginChapterSource Source(string chapter = "chapter-2") => new(
        "workspace", chapter, new string('a', 64), "choice-2", "en", "Synthetic runner",
        [new("fact", "choice-2", "Synthetic approved fact")]);

    internal static OriginChapterAuthoringJob Job(OriginChapterSource source, string? text = null) => new(
        OriginChapterSourceIdentity.RequestId(source), OriginChapterSourceIdentity.Digest(source), source,
        text is null ? OriginChapterAuthoringStates.AwaitingAuthoring : OriginChapterAuthoringStates.ReviewRequired,
        "first_book_ai", text, text is null ? null : new string('b', 64));

    private static void Check(bool condition, string reason)
    { if (!condition) throw new InvalidOperationException(reason); }

    public static async Task RunAsync()
    {
        await PendingCompletionAndRoutingAsync();
        await DenialAndRestartAsync();
        await OwnerChangeDuringReadAsync();
        await TerminalResultsAndCorrectionsAsync();
        await PreparedRequestRestartAsync();
        await CredentialContentionAsync();
        await AcceptedHistoryCapacityAsync();
        await NotificationHandoffAsync();
        await NotificationHandoffAuthorityAsync();
        await NotificationReadinessWaitAsync();
        await NotificationSessionOwnerAdmissionAsync();
        PermissionPolicy();
        Console.WriteLine("PASS chapter notification queue, persistence, owner/source rejection, dedupe, permission, cold-start custody, busy drain and readiness cancellation");
    }

    private static async Task NotificationSessionOwnerAdmissionAsync()
    {
        var f = new Fixture();
        var target = new CharacterWorkspaceId("11111111111111111111111111111111");
        var other = new CharacterWorkspaceId("22222222222222222222222222222222");
        var source = Source() with { WorkspaceId = target.Value };
        string complete = "Specifically addressed chapter.\n" + new string('x', 12000) + "\nChapter end.";
        var unrelated = source with { ChapterId = "chapter-1" };
        await f.Queue.ObserveAsync(f.Account.Owner!, unrelated,
            new(AndroidOriginChapterOutcome.Available, Job(unrelated, "Another chapter.")));
        f.Account.Result = new(AndroidOriginChapterOutcome.Available, Job(source, complete));
        await f.Queue.ObserveAsync(f.Account.Owner!, source, f.Account.Result);
        var route = await f.Queue.ResolveAsync(f.Sink.Shown.Last(), default)
            ?? throw new InvalidOperationException("The addressed chapter has no notification route.");
        var owner = new OwnerContextStamp(new OwnerScope("owner"), "process", 1);
        var cold = new PhoneInitialRouteReadiness(PhoneInitialRouteReadinessKind.Ready, owner, null, false);

        // Exercise the production pre-switch predicate, then the existing queue
        // read/lease path. Native activation and retained-book checks remain separate.
        foreach (var session in new[] { cold, cold with { WorkspaceId = other, HasProfile = true } })
        {
            Check(session.WorkspaceId != target
                && OriginChapterNotificationPage.SessionOwnerMatches(f.Queue, route, session),
                "An initialized same-owner session must admit the target before it is displayed.");
            var read = await f.Queue.ReadForTapAsync(route, source, default);
            string? displayed = null;
            Check(read?.Route.Notice.Source.ChapterId == source.ChapterId
                && await f.Queue.RunCurrentAsync(route, () => displayed = read?.Text, default)
                && displayed == complete,
                "Cold/other-workspace admission must preserve the exact complete addressed chapter.");
        }

        foreach (var session in new[]
        {
            cold with { Kind = PhoneInitialRouteReadinessKind.Pending },
            cold with { Kind = PhoneInitialRouteReadinessKind.Unavailable },
            cold with { Owner = null },
            cold with { Owner = default(OwnerContextStamp) },
            cold with { Owner = owner with { Owner = new OwnerScope("other-owner") } },
            cold with { Owner = owner with { AuthorityInstanceId = "other-process" } },
            cold with { Owner = owner with { TransitionRevision = 2 } }
        })
            Check(!OriginChapterNotificationPage.SessionOwnerMatches(f.Queue, route, session),
                "Pending, unavailable, foreign or stale session authority admitted a workspace switch.");

        var original = f.Account.Owner!;
        foreach (var current in new OriginNotificationOwner?[]
        {
            null, // unlink/unavailable authority
            original with { OwnerKey = "other-owner" },
            original with { Binding = new string('d', 64) },
            original with { Epoch = "process:3" }, // A -> B -> A, same subject/grant
            original with { Epoch = "restarted-process:1" }
        })
        {
            f.Account.Owner = current;
            Check(!OriginChapterNotificationPage.SessionOwnerMatches(f.Queue, route, cold),
                "A retained matching session must not replace the live account/epoch check.");
        }

        // Owner change after pre-switch admission still fences the final lease.
        f.Account.Owner = original;
        Check(OriginChapterNotificationPage.SessionOwnerMatches(f.Queue, route, cold),
            "The unchanged account unexpectedly lost admission.");
        bool staleDisplayed = false;
        Task<bool> display;
        await f.Account.CredentialGate.WaitAsync();
        try
        {
            display = f.Queue.RunCurrentAsync(route, () => staleDisplayed = true, default);
            Check(!display.IsCompleted, "Display bypassed credential exclusion.");
            f.Account.Owner = original with { Epoch = "process:3" };
        }
        finally { f.Account.CredentialGate.Release(); }
        Check(!await display.WaitAsync(TimeSpan.FromSeconds(5)) && !staleDisplayed
            && !OriginChapterNotificationPage.SessionOwnerMatches(f.Queue, route, cold),
            "A late same-subject epoch change admitted the stale continuation.");

        // Durable notices can be reopened after process death, but a retained
        // route from the old process must never be reused as the new authority.
        f.Account.Owner = original with { Epoch = "restarted-process:1" };
        var reopened = await f.Queue.ResolveAsync(route.Notice.Token, default)
            ?? throw new InvalidOperationException("Same-binding cold reopen lost the notice.");
        var restarted = cold with { Owner = owner with { AuthorityInstanceId = "restarted-process" } };
        Check(OriginChapterNotificationPage.SessionOwnerMatches(f.Queue, reopened, restarted)
            && !OriginChapterNotificationPage.SessionOwnerMatches(f.Queue, route, restarted)
            && (await f.Queue.ReadForTapAsync(reopened, source, default))?.Text == complete,
            "Cold reopen must bind the full chapter to the new epoch without reviving an old route.");
    }

    private static async Task NotificationHandoffAsync()
    {
        string first = new('1', 64), second = new('2', 64);
        var dispatcher = new NotificationDispatcher();
        bool shell = false, restored = false;
        var opened = new List<string>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handoff = new OriginChapterNotificationHandoff(async (token, ct) =>
        {
            if (!shell || !restored) return OriginChapterOpenResult.Deferred;
            if (token == first) { entered.TrySetResult(); await release.Task.WaitAsync(ct); }
            opened.Add(token);
            return OriginChapterOpenResult.Opened;
        }, dispatcher.Post);
        handoff.Resume();
        Check(handoff.Capture(first) && handoff.Capture(first), "Duplicate capture should retain one tap.");
        await dispatcher.RunAsync();
        Check(handoff.PendingCount == 1 && opened.Count == 0, "No Shell must retain tap custody.");
        shell = true;
        handoff.Signal();
        await dispatcher.RunAsync();
        Check(handoff.PendingCount == 1 && opened.Count == 0, "Shell alone cannot finish startup readiness.");
        restored = true;
        handoff.Signal(); // selected-workspace Changed, without another resume
        var drain = dispatcher.RunAsync();
        await entered.Task;
        handoff.Capture(second);
        handoff.Capture(first);
        handoff.Signal();
        release.SetResult();
        await drain;
        handoff.Signal();
        await dispatcher.RunAsync();
        Check(opened.SequenceEqual(new[] { first, second }) && handoff.PendingCount == 0,
            "Readiness and busy completion must drain each captured tap once, in order.");

        var cancellationEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool blocking = true;
        int count = 0;
        var paused = new OriginChapterNotificationHandoff(async (_, ct) =>
        {
            if (blocking)
            {
                cancellationEntered.TrySetResult();
                await new TaskCompletionSource().Task.WaitAsync(ct);
            }
            ++count;
            return OriginChapterOpenResult.Opened;
        }, dispatcher.Post);
        paused.Resume();
        paused.Capture(first);
        drain = dispatcher.RunAsync();
        await cancellationEntered.Task;
        paused.Pause();
        await drain;
        paused.Signal();
        await dispatcher.RunAsync();
        Check(count == 0 && paused.PendingCount == 1, "Background cancellation must keep custody without opening.");
        blocking = false;
        paused.Resume();
        await dispatcher.RunAsync();
        Check(count == 1 && paused.PendingCount == 0, "Resume must recover a canceled attempt exactly once.");

        blocking = true;
        cancellationEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        paused.Capture(first);
        drain = dispatcher.RunAsync();
        await cancellationEntered.Task;
        blocking = false;
        paused.Interrupt(); // old window detached, replacement is now ready
        await drain;
        await dispatcher.RunAsync();
        Check(count == 2 && paused.PendingCount == 0,
            "A replacement-window signal must recover interrupted work without another resume.");

        int failures = 0;
        OriginChapterNotificationHandoff? failed = null;
        failed = new((_, _) =>
        {
            ++failures;
            failed!.Signal(); // e.g. a navigation event preceding a platform failure
            throw new InvalidOperationException();
        }, dispatcher.Post);
        failed.Resume();
        failed.Capture(first);
        await dispatcher.RunAsync();
        Check(failures == 1 && failed.PendingCount == 1, "Failure must retain custody without self-replay.");

        var bounded = new OriginChapterNotificationHandoff((_, _) =>
            Task.FromResult(OriginChapterOpenResult.Deferred), dispatcher.Post);
        for (int i = 0; i < OriginChapterNotificationQueue.MaximumEntries; ++i)
            Check(bounded.Capture(i.ToString("x64")), "Available custody capacity was refused.");
        Check(!bounded.Capture(new string('f', 64)) && !bounded.Capture("not-a-token")
            && bounded.PendingCount == OriginChapterNotificationQueue.MaximumEntries,
            "Custody must reject overflow/invalid input without evicting admitted taps.");
        bool accepting = false;
        var unavailableDispatcher = new OriginChapterNotificationHandoff((_, _) =>
            Task.FromResult(OriginChapterOpenResult.Opened), action => accepting && dispatcher.Post(action));
        unavailableDispatcher.Resume();
        unavailableDispatcher.Capture(first);
        Check(unavailableDispatcher.PendingCount == 1, "Missing dispatcher must retain custody.");
        accepting = true;
        unavailableDispatcher.Signal();
        await dispatcher.RunAsync();
        Check(unavailableDispatcher.PendingCount == 0, "Window-ready signal must recover a rejected dispatch.");

        OriginChapterNotificationHandoff? racingDispatcher = null;
        bool reject = true;
        racingDispatcher = new((_, _) => Task.FromResult(OriginChapterOpenResult.Opened), action =>
        {
            if (!reject) return dispatcher.Post(action);
            reject = false;
            racingDispatcher!.Signal();
            return false;
        });
        racingDispatcher.Resume();
        racingDispatcher.Capture(first);
        await dispatcher.RunAsync();
        Check(racingDispatcher.PendingCount == 0, "A readiness event racing dispatch rejection must not be lost.");

        var deferringEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deferringRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        var deferring = new OriginChapterNotificationHandoff(async (_, _) =>
        {
            if (++attempts == 1)
            {
                deferringEntered.SetResult();
                await deferringRelease.Task;
                return OriginChapterOpenResult.Deferred;
            }
            return OriginChapterOpenResult.Opened;
        }, dispatcher.Post);
        deferring.Resume();
        deferring.Capture(first);
        drain = dispatcher.RunAsync();
        await deferringEntered.Task;
        deferring.Signal();
        deferringRelease.SetResult();
        await drain;
        Check(attempts == 2 && deferring.PendingCount == 0, "Readiness during deferred work must trigger a trailing drain.");
    }

    private static async Task NotificationHandoffAuthorityAsync()
    {
        var fixture = new Fixture();
        var source = Source();
        await fixture.Queue.ObserveAsync(fixture.Account.Owner!, source,
            new(AndroidOriginChapterOutcome.Available, Job(source, "Exact authorized chapter")));
        string staleToken = fixture.Store.Document.Entries.Single().Token;
        var dispatcher = new NotificationDispatcher();
        bool ready = false;
        int opened = 0;
        var handoff = new OriginChapterNotificationHandoff(async (token, ct) =>
        {
            if (!ready) return OriginChapterOpenResult.Deferred;
            var route = await fixture.Queue.ResolveAsync(token, ct);
            if (route is null) return OriginChapterOpenResult.Rejected;
            var text = await fixture.Queue.ReadForTapAsync(route, source, ct);
            if (text is null) return OriginChapterOpenResult.Rejected;
            ++opened;
            return OriginChapterOpenResult.Opened;
        }, dispatcher.Post);
        handoff.Resume();
        handoff.Capture(staleToken);
        await dispatcher.RunAsync();
        fixture.Account.Owner = new("different-owner", "different-binding", "different-epoch");
        ready = true;
        handoff.Signal();
        await dispatcher.RunAsync();
        Check(opened == 0 && handoff.PendingCount == 0, "Changed owner must reject a deferred old-owner token.");

        await fixture.Queue.ObserveAsync(fixture.Account.Owner, source,
            new(AndroidOriginChapterOutcome.Available, Job(source, "New chapter")));
        string currentToken = fixture.Store.Document.Entries.Single().Token;
        fixture.Account.Result = new(AndroidOriginChapterOutcome.Available, Job(Source("other-chapter"), "Wrong source"));
        handoff.Capture(currentToken);
        await dispatcher.RunAsync();
        Check(opened == 0 && handoff.PendingCount == 0, "Wrong source must be rejected by the real tap reader.");
        fixture.Store.Document = new(1, []);
        handoff.Capture(currentToken);
        await dispatcher.RunAsync();
        Check(opened == 0 && handoff.PendingCount == 0, "Deleted token must be rejected, not retried or adopted.");
    }

    private static async Task NotificationReadinessWaitAsync()
    {
        EventHandler? changed = null;
        bool pending = true;
        Task wait = OriginChapterNotificationHandoff.WaitWhilePendingAsync(() => pending,
            h => changed += h, h => changed -= h, CancellationToken.None);
        Check(!wait.IsCompleted && changed is not null, "Incomplete restore must retain an appearance observer.");
        changed?.Invoke(null, EventArgs.Empty);
        pending = false;
        changed?.Invoke(null, EventArgs.Empty);
        await wait;
        Check(changed is null, "Ready appearance must release its observer.");
        using var cancellation = new CancellationTokenSource();
        pending = true;
        wait = OriginChapterNotificationHandoff.WaitWhilePendingAsync(() => pending,
            h => changed += h, h => changed -= h, cancellation.Token);
        cancellation.Cancel();
        try { await wait; throw new InvalidOperationException("Departed appearance did not cancel."); }
        catch (OperationCanceledException) { }
        Check(changed is null, "Canceled appearance must release its observer.");
        await OriginChapterNotificationHandoff.WaitWhilePendingAsync(() => pending,
            h => { changed += h; pending = false; h(null, EventArgs.Empty); }, h => changed -= h,
            CancellationToken.None);
        Check(changed is null, "A readiness transition during subscription must not be lost.");
    }

    private sealed class NotificationDispatcher
    {
        private readonly Queue<Func<Task>> _work = new();
        internal bool Post(Func<Task> work) { lock (_work) _work.Enqueue(work); return true; }
        internal async Task RunAsync()
        {
            while (true)
            {
                Func<Task>? work;
                lock (_work) if (!_work.TryDequeue(out work)) return;
                await work();
            }
        }
    }

    private static async Task PendingCompletionAndRoutingAsync()
    {
        var f = new Fixture();
        var source = Source();
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Unavailable));
        Check(f.Store.Document.Entries.Length == 0, "A generic outage must not invent a remote registration.");
        await f.Queue.ObserveAsync(f.Account.Owner!, source,
            new(AndroidOriginChapterOutcome.Unavailable, UnknownRemoteOutcome: true));
        Check(f.Store.Document.Entries.Length == 1 && f.Scheduler.Next == f.Clock.Now.AddMinutes(5),
            "An uncertain dispatched request must persist a read-only recovery slot.");
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, Job(source)));
        f.Clock.Now = f.Clock.Now.AddMinutes(5).AddTicks(-1);
        await f.Queue.PollAsync();
        Check(f.Account.Reads == 0 && f.Sink.Shown.Count == 0, "The five-minute minimum was ignored.");
        f.Clock.Now = f.Clock.Now.AddTicks(1);
        const string prose = "Full synthetic chapter two.\nSecond paragraph remains intact.";
        f.Account.Result = new(AndroidOriginChapterOutcome.Available, Job(source, prose));
        await f.Queue.PollAsync();
        string token = f.Sink.Shown.Single();
        Check(f.Account.Reads == 1 && f.Scheduler.Next is null, "Completed polling did not stop.");
        var route = await f.Queue.ResolveAsync(token, default);
        Check(route is not null && route.Notice.Source.ChapterId == "chapter-2", "Tap lost the exact chapter.");
        Check(await f.Queue.ResolveAsync(new string('f', 64), default) is null
            && await f.Queue.ResolveAsync("../chapter-2", default) is null, "Foreign or malformed token resolved.");
        Check(await f.Queue.ReadForTapAsync(route!, Source("chapter-1"), default) is null && f.Account.Reads == 1,
            "Wrong chapter performed a read.");
        Check(await f.Queue.ReadForTapAsync(route!, source with { WorkspaceId = "another-workspace" }, default) is null,
            "Wrong workspace was admitted.");
        Check((await f.Queue.ReadForTapAsync(route!, source, default))?.Text == prose, "Exact full prose was not returned.");
        f.Account.Result = new(AndroidOriginChapterOutcome.Available, Job(source, "A different completed text."));
        Check(await f.Queue.ReadForTapAsync(route!, source, default) is null, "A stale digest displayed revised prose.");
        await f.Queue.PollAsync();
        await f.Queue.RestoreAsync();
        Check(f.Sink.Shown.Count == 1, "Completed polls/reopens duplicated an alert.");
    }

    private static async Task DenialAndRestartAsync()
    {
        string directory = Directory.CreateTempSubdirectory("origin-notice-test-").FullName;
        try
        {
            var store = new OriginChapterNotificationFileStore(directory);
            var f = new Fixture(store);
            f.Sink.Allowed = false;
            var source = Source();
            await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, Job(source)));
            var restored = new OriginChapterNotificationFileStore(directory);
            Check(restored.Load().Entries.Single().SourceDigest == OriginChapterSourceIdentity.Digest(source),
                "Pending source identity did not survive fresh-store recovery.");
            // Reconstruct every queue object, as a new process does. Only epoch changes.
            var cold = new Fixture(restored);
            cold.Account.Owner = cold.Account.Owner! with { Epoch = "new-process:1" };
            cold.Sink.Allowed = false;
            cold.Clock.Now = f.Clock.Now.AddMinutes(5);
            cold.Account.Result = new(AndroidOriginChapterOutcome.Available, Job(source, "Synthetic complete prose."));
            await cold.Queue.RestoreAsync();
            await cold.Queue.PollAsync();
            Check(cold.Account.Reads == 1 && cold.Sink.Shown.Count == 0,
                "Denial stopped completion recovery or posted an alert.");
            var ready = restored.Load().Entries.Single();
            Check(ready.CompletedTextDigest is not null && ready.DeliveredTextDigests.Length == 0,
                "Denied alert was falsely marked delivered.");
            Check(!File.ReadAllText(Path.Combine(directory, "chapter-notifications-v1.json")).Contains("Synthetic complete prose."),
                "Queue persisted private completed prose.");
            cold.Sink.Allowed = true;
            await cold.Queue.RestoreAsync();
            Check(cold.Sink.Shown.Count == 1, "Enabling notifications did not recover the undelivered completion.");
            var restarted = new Fixture(new OriginChapterNotificationFileStore(directory));
            await restarted.Queue.RestoreAsync();
            Check(restarted.Sink.Shown.Count == 0, "A restart duplicated the same request/text alert.");
            restarted.Account.Owner = restarted.Account.Owner! with { Binding = new string('d', 64) };
            await restarted.Queue.RestoreAsync();
            Check(restored.Load().Entries.Length == 0 && restarted.Scheduler.Next is null
                && await restarted.Queue.ResolveAsync(ready.Token, default) is null,
                "Relinking revived the prior installation/grant route.");
            File.WriteAllText(Path.Combine(directory, "chapter-notifications-v1.json"), "{broken}");
            bool rejected = false;
            try { restored.Load(); } catch (JsonException) { rejected = true; }
            Check(rejected, "Corrupt durable queue was silently accepted.");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static async Task OwnerChangeDuringReadAsync()
    {
        var f = new Fixture();
        var source = Source();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<AndroidOriginChapterResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Account.Read = (_, _, _) => { entered.SetResult(); return release.Task; };
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, Job(source)));
        f.Clock.Now = f.Clock.Now.AddMinutes(5);
        var poll = f.Queue.PollAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        f.Account.Owner = new("other-owner", new string('e', 64), "other-process:1");
        release.SetResult(new(AndroidOriginChapterOutcome.Available, Job(source, "Private old-owner prose.")));
        await poll.WaitAsync(TimeSpan.FromSeconds(5));
        Check(f.Sink.Shown.Count == 0 && f.Store.Document.Entries.Length == 0 && f.Scheduler.Next is null,
            "An in-flight response crossed the account change.");
    }

    private static async Task TerminalResultsAndCorrectionsAsync()
    {
        var f = new Fixture();
        var source = Source();
        var ready = Job(source, "First synthetic text.");
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, ready));
        string oldToken = f.Sink.Shown.Single();
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, Job(source)));
        Check(await f.Queue.ResolveAsync(oldToken, default) is null && f.Scheduler.Next is not null,
            "A pending correction retained a completed tap route.");
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, ready));
        Check(f.Sink.Shown.Count == 1, "An old completed digest was notified twice after regression.");
        var corrected = Job(source, "Second synthetic text.");
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, corrected));
        Check(f.Sink.Shown.Count == 2 && f.Sink.Shown.Distinct().Count() == 2, "A new completion did not rotate its route.");
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available,
            corrected with { ReaderAcceptedTextDigest = OriginChapterNotificationQueue.DigestText(corrected.DraftText!) }));
        Check(f.Sink.Canceled.Contains(f.Sink.Shown.Last()) && f.Store.Document.Entries.Length == 0
            && await f.Queue.ResolveAsync(f.Sink.Shown.Last(), default) is null,
            "Reader acceptance retained its alert, source facts or retired route.");
        var historical = Source("historical-chapter");
        var accepted = Job(historical, "Previously accepted prose.");
        await f.Queue.ObserveAsync(f.Account.Owner!, historical, new(AndroidOriginChapterOutcome.Available,
            accepted with { ReaderAcceptedTextDigest = OriginChapterNotificationQueue.DigestText(accepted.DraftText!) }));
        Check(f.Sink.Shown.Count == 2, "An already accepted chapter produced a new alert.");
        Check(f.Store.Document.Entries.Length == 0, "Accepted history consumed notification capacity.");
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, Job(source)));
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.NotFound));
        Check(f.Store.Document.Entries.Length == 1, "A proxy/ambiguous 404 erased a registration.");
        await f.Queue.ObserveAsync(f.Account.Owner!, source,
            new(AndroidOriginChapterOutcome.NotFound, MissingRegistrationConfirmed: true));
        Check(f.Store.Document.Entries.Length == 0, "Authenticated absence retained a stale route.");
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, Job(source)));
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Unauthorized));
        Check(f.Store.Document.Entries.Length == 0, "Grant rejection did not clear the entire binding.");
        await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, Job(source)));
        f.Clock.Now = f.Clock.Now.AddMinutes(5);
        f.Account.Result = new(AndroidOriginChapterOutcome.Available, Job(Source("wrong-chapter"), "Foreign prose."));
        await f.Queue.PollAsync();
        Check(f.Store.Document.Entries.Length == 0 && f.Sink.Shown.Count == 2, "Background source mismatch was accepted.");
    }

    private static async Task PreparedRequestRestartAsync()
    {
        string directory = Directory.CreateTempSubdirectory("origin-notice-dispatch-").FullName;
        try
        {
            var store = new OriginChapterNotificationFileStore(directory);
            var before = new Fixture(store);
            var source = Source();
            Check(await before.Queue.PrepareRequestAsync(before.Account.Owner!, source, default), "Recovery intent was not admitted.");
            // No observation/response occurred. Reconstruct the queue at the
            // dispatch-before-response crash boundary, with a fresh epoch.
            var after = new Fixture(new OriginChapterNotificationFileStore(directory));
            after.Account.Owner = after.Account.Owner! with { Epoch = "restarted:1" };
            after.Clock.Now = before.Clock.Now.AddMinutes(5);
            after.Account.Read = (owner, captured, _) =>
            {
                Check(owner == after.Account.Owner && OriginChapterSourceIdentity.Digest(captured) == OriginChapterSourceIdentity.Digest(source),
                    "Recovery changed the exact owner/source/request.");
                return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Available, Job(source, "Recovered chapter.")));
            };
            await after.Queue.RestoreAsync();
            await after.Queue.PollAsync();
            Check(after.Account.Reads == 1 && after.Sink.Shown.Count == 1, "Prepared intent did not recover using only a read.");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static async Task CredentialContentionAsync()
    {
        var f = new Fixture();
        var owner = f.Account.Owner!;
        var source = Source();
        await f.Account.CredentialGate.WaitAsync();
        Task observation;
        try
        {
            observation = f.Queue.ObserveAsync(owner, source, new(AndroidOriginChapterOutcome.Available, Job(source, "Contended chapter.")));
            Check(!observation.IsCompleted && f.Store.Document.Entries.Length == 0, "Contention dropped enrollment or bypassed its lease.");
        }
        finally { f.Account.CredentialGate.Release(); }
        await observation.WaitAsync(TimeSpan.FromSeconds(5));
        var route = await f.Queue.ResolveAsync(f.Sink.Shown.Single(), default);
        Check(route is not null, "Same-owner enrollment failed after writer release.");
        await f.Account.CredentialGate.WaitAsync();
        bool displayed = false;
        Task<bool> display;
        try
        {
            display = f.Queue.RunCurrentAsync(route!, () => displayed = true, default);
            Check(!display.IsCompleted && !displayed, "Tap assignment did not await its held lease.");
        }
        finally { f.Account.CredentialGate.Release(); }
        Check(await display.WaitAsync(TimeSpan.FromSeconds(5)) && displayed, "Same-owner tap was lost to contention.");
        await f.Account.CredentialGate.WaitAsync();
        try
        {
            display = f.Queue.RunCurrentAsync(route!, () => throw new InvalidOperationException("Foreign display"), default);
            Check(!display.IsCompleted, "Owner-change case did not contend.");
            f.Account.Owner = owner with { Epoch = "changed:2" };
        }
        finally { f.Account.CredentialGate.Release(); }
        Check(!await display.WaitAsync(TimeSpan.FromSeconds(5)), "Waited lease admitted an obsolete epoch.");
    }

    private static async Task AcceptedHistoryCapacityAsync()
    {
        var f = new Fixture();
        var pending = Source("still-pending");
        var completed = Source("outstanding-tap");
        var ready = Job(completed, "Outstanding private chapter.");
        await f.Queue.ObserveAsync(f.Account.Owner!, pending, new(AndroidOriginChapterOutcome.Available, Job(pending)));
        await f.Queue.ObserveAsync(f.Account.Owner!, completed, new(AndroidOriginChapterOutcome.Available, ready));
        string token = f.Sink.Shown.Single();
        for (int i = 0; i < OriginChapterNotificationQueue.MaximumEntries + 32; i++)
        {
            var source = Source("accepted-" + i);
            var accepted = Job(source, "Accepted historical text.") with
            { ReaderAcceptedTextDigest = OriginChapterNotificationQueue.DigestText("Accepted historical text.") };
            // Some entries previously had live pending work; others are first
            // historical reads. Both must release/avoid private source storage.
            if (i % 2 == 0) await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, Job(source)));
            await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, accepted));
            await f.Queue.ObserveAsync(f.Account.Owner!, source, new(AndroidOriginChapterOutcome.Available, accepted));
            Check(f.Store.Document.Entries.Length == 2, "Accepted history retained private source facts or capacity.");
        }
        var next = Source("new-pending-after-history");
        Check(await f.Queue.PrepareRequestAsync(f.Account.Owner!, next, default), "History prevented a new pending registration.");
        await f.Queue.ObserveAsync(f.Account.Owner!, completed, new(AndroidOriginChapterOutcome.Available, ready));
        Check(f.Store.Document.Entries.Length == 3 && f.Store.Document.Entries.Any(e => e.RequestId == OriginChapterSourceIdentity.RequestId(pending))
            && await f.Queue.ResolveAsync(token, default) is not null && f.Sink.Shown.Count == 1,
            "History evicted pending work, invalidated a valid tap or lost request/text dedupe.");
        // The bound still applies to live work, which is never evicted to fit a new request.
        for (int i = 3; i < OriginChapterNotificationQueue.MaximumEntries; i++)
            Check(await f.Queue.PrepareRequestAsync(f.Account.Owner!, Source("live-" + i), default), "Live queue filled early.");
        Check(!await f.Queue.PrepareRequestAsync(f.Account.Owner!, Source("overflow"), default)
            && f.Store.Document.Entries.Length == OriginChapterNotificationQueue.MaximumEntries,
            "Full queue silently evicted pending work or exceeded its bound.");
    }

    private static void PermissionPolicy()
    {
        Check(OriginChapterNotificationPermissionPolicy.ShouldAsk(33, false, false), "First deliberate entry omitted the prompt.");
        Check(!OriginChapterNotificationPermissionPolicy.ShouldAsk(33, false, true), "Denial caused another automatic prompt.");
        Check(!OriginChapterNotificationPermissionPolicy.ShouldAsk(33, true, false), "Granted permission was prompted again.");
        Check(!OriginChapterNotificationPermissionPolicy.ShouldAsk(32, false, false), "Pre-33 requested a runtime permission.");
    }

    private sealed class Fixture
    {
        internal readonly Clock Clock = new();
        internal readonly Account Account = new();
        internal readonly MemoryStore Store = new();
        internal readonly Sink Sink = new();
        internal readonly Scheduler Scheduler = new();
        internal OriginChapterNotificationQueue Queue { get; }
        internal Fixture(IOriginChapterNotificationStore? store = null)
            => Queue = new(Account, store ?? Store, Sink, Scheduler, Clock);
    }
    internal sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class Account : IOriginChapterNotificationAccount
    {
        internal OriginNotificationOwner? Owner = new("owner", new string('c', 64), "process:1");
        internal int Reads;
        internal AndroidOriginChapterResult Result = new(AndroidOriginChapterOutcome.Unavailable);
        internal Func<OriginNotificationOwner, OriginChapterSource, CancellationToken, Task<AndroidOriginChapterResult>>? Read;
        internal readonly SemaphoreSlim CredentialGate = new(1, 1);
        public Task<OriginNotificationOwner?> CurrentAsync(CancellationToken ct) => Task.FromResult(Owner);
        public bool IsCurrent(OriginNotificationOwner owner) => Owner == owner;
        public async Task<bool> RunCurrentAsync(OriginNotificationOwner owner, Action action, CancellationToken ct)
        {
            await CredentialGate.WaitAsync(ct);
            try { if (!IsCurrent(owner)) return false; action(); return true; }
            finally { CredentialGate.Release(); }
        }
        public Task<AndroidOriginChapterResult> ReadAsync(OriginNotificationOwner owner, OriginChapterSource source, CancellationToken ct)
        { Reads++; return Read?.Invoke(owner, source, ct) ?? Task.FromResult(Result); }
    }
    internal sealed class MemoryStore : IOriginChapterNotificationStore
    {
        internal OriginChapterNotificationDocument Document = new(1, []);
        public OriginChapterNotificationDocument Load() => Document;
        public void Save(OriginChapterNotificationDocument document) => Document = document;
    }
    internal sealed class Sink : IOriginChapterNotificationSink
    {
        public bool Allowed { get; set; } = true;
        internal readonly List<string> Shown = [];
        internal readonly List<string> Canceled = [];
        public void Show(string token) => Shown.Add(token);
        public void Cancel(string token) => Canceled.Add(token);
    }
    internal sealed class Scheduler : IOriginChapterNotificationScheduler
    {
        internal DateTimeOffset? Next;
        public void Schedule(DateTimeOffset? nextReadUtc) => Next = nextReadUtc;
    }
}
