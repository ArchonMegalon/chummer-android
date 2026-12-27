using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Session;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;

internal static partial class AfterRunAuthorityHarness
{
    // Explicit controller entry: --rest-preview-progress <contentRoot>.
    // Uses the managed UI pump and synthetic local session transport only.
    public static async Task RunRestPreviewProgressAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var culture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                var bridge = DispatchProxy.Create<ISr5SessionRecoveryBridge, RestPreviewSessionProbe>();
                var probe = (RestPreviewSessionProbe)(object)bridge;
                var owners = new ControlledLinkedOwner();
                int identityReads = 0;
                owners.BeforeRead = () => Interlocked.Increment(ref identityReads);
                await using var runtime = new NativeRewardRuntime(contentRoot, durablePlay: true,
                    sessionRecovery: bridge, preferenceStore: new SavedHealingPreferences(), linkedOwners: owners);
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync(await CreateRunContactImportAsync(contentRoot, Guid.NewGuid(), Guid.NewGuid()));
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var entry = runtime.Coordinator.CaptureNaturalRecoveryEntry()
                    ?? throw new Exception("Rest preview needs a saved runner.");
                probe.Entry = entry;
                var condition = new SessionPlayConditionState5412(PhysicalMaximum: 10, StunMaximum: 10,
                    Physical: 3, Stun: 2, Overflow: 0, Body: 4, OverflowLimit: 4, Stabilized: null, Health: null);
                probe.Session = new(true, condition, condition, CanonicalRevision: entry.Runner.SavedRevision);
                var start = new DateTimeOffset(2088, 1, 5, 9, 0, 0, TimeSpan.Zero);
                var template = RestPreviewReview(entry, new(runtime.Id, Guid.NewGuid(), Guid.NewGuid(),
                    Sr5RecoveryAction.Reserve, CharacterSr5HealingTrack.Stun, start, start));
                var service = DispatchProxy.Create<ICharacterSr5NaturalRecoveryService, PendingHealingReadProbe>();
                var reader = (PendingHealingReadProbe)(object)service;
                reader.Screen = new(runtime.Id, entry.Runner.SavedRevision, RestPreviewHash, RestPreviewHash,
                    [new(CharacterSr5HealingTrack.Stun, 2, 10, template.Recovery.Activity.Quote)],
                    [new(Guid.NewGuid(), start, start.AddDays(7))], []);
                var journal = new Sr5NaturalRecoveryJournal(Path.Combine(runtime.StateDirectory, "rest-preview-progress"));
                var serviceField = typeof(RunnerSessionCoordinator).GetField("_naturalRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var journalField = typeof(RunnerSessionCoordinator).GetField("_naturalRecoveryJournal", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var priorService = serviceField.GetValue(runtime.Coordinator);
                var priorJournal = journalField.GetValue(runtime.Coordinator);
                serviceField.SetValue(runtime.Coordinator, service);
                journalField.SetValue(runtime.Coordinator, journal);
                try
                {
                    foreach (string outcome in new[] { "available", "unavailable", "failure", "entry-stale", "reopen", "owner-changed" })
                        await CheckPreviewAsync(outcome);
                }
                finally
                {
                    serviceField.SetValue(runtime.Coordinator, priorService);
                    journalField.SetValue(runtime.Coordinator, priorJournal);
                    probe.Release.Set();
                    probe.Release.Dispose();
                }

                async Task CheckPreviewAsync(string outcome)
                {
                    void Check(bool success, string message) => Require(success, $"REST_PREVIEW_PROGRESS {outcome}: {message}");
                    probe.Arm(outcome);
                    var clock = new RestPreviewClock();
                    var timers = new List<RestPreviewTimer>();
                    var page = new Sr5NaturalRecoveryPage(runtime.Coordinator, clock, () =>
                    {
                        var timer = new RestPreviewTimer();
                        timers.Add(timer);
                        return timer;
                    });
                    var navigation = new NavigationPage(page);
                    Task? pending = null;
                    try
                    {
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                        Check(timers.Count > 0 && timers.All(t => !t.IsRunning && t.Subscribers == 0),
                            "Opening progress was not retired before preview.");
                        var date = IssuedElements(page).OfType<DatePicker>().Single(x => x.AutomationId == "sr5-healing-date");
                        var time = IssuedElements(page).OfType<TimePicker>().Single(x => x.AutomationId == "sr5-healing-time");
                        var draft = start.AddDays(2).AddHours(4).AddMinutes(47);
                        date.Date = draft.UtcDateTime.Date;
                        time.Time = draft.UtcDateTime.TimeOfDay;
                        var plan = IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == "sr5-healing-plan-Stun" && x.IsEnabled);
                        var savedBefore = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                        int previews = probe.Previews, timerCount = timers.Count;
                        pending = ui.BeginAsyncVoid(() => ((IButtonController)plan).SendClicked());
                        await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                        Check(owners.ActiveLeases == 1 && probe.Previews == previews + 1 && timers.Count == timerCount + 1,
                            "Preview must wait inside exactly one real owner lease with one new progress timer.");
                        var timer = timers.Last();
                        var status = Status();
                        const string stage = "Checking saved rules, wounds and calendar…";
                        Check(status.Text == stage && timer.IsRunning && timer.IsRepeating && timer.Interval == TimeSpan.FromSeconds(5),
                            "A pending preview must identify its read and use the shared five-second interval.");
                        Check(!Copy().Contains("If interrupted, reopen", StringComparison.Ordinal)
                            && !Copy().Contains("Do not repeat the action.", StringComparison.Ordinal)
                            && !Buttons().Any(x => x.AutomationId == "sr5-healing-confirm"),
                            "A nonmutating preview must not imply a save, pending action or premature confirmation.");
                        var busyDate = IssuedElements(page).OfType<DatePicker>().Single(x => x.AutomationId == "sr5-healing-date");
                        var busyTime = IssuedElements(page).OfType<TimePicker>().Single(x => x.AutomationId == "sr5-healing-time");
                        long render = (long)RestPreviewField("_render").GetValue(page)!;
                        int ownerReads = Volatile.Read(ref identityReads);
                        var calls = Calls();
                        clock.Advance(4); timer.Fire();
                        Check(status.Text == stage, "A short read must not show elapsed feedback.");
                        clock.Advance(1); timer.Fire();
                        Check(status.Text == stage + "\nStill working. 5 s elapsed.", "The five-second elapsed update is missing.");
                        clock.Advance(8); timer.Fire();
                        Check(status.Text == stage + "\nStill working. 13 s elapsed.", "Elapsed time must follow the injected monotonic clock.");
                        ((IButtonController)plan).SendClicked(); // Reenter the actual issued event while it is busy.
                        busyDate.Date = draft.UtcDateTime.Date.AddDays(1);
                        busyTime.Time = TimeSpan.FromHours(1); // Disabled/stale control events cannot replace the retained draft.
                        Check(ReferenceEquals(status, Status()) && ReferenceEquals(busyDate,
                                IssuedElements(page).OfType<DatePicker>().Single(x => x.AutomationId == "sr5-healing-date"))
                            && ReferenceEquals(busyTime, IssuedElements(page).OfType<TimePicker>().Single(x => x.AutomationId == "sr5-healing-time"))
                            && (long)RestPreviewField("_render").GetValue(page)! == render
                            && Volatile.Read(ref identityReads) == ownerReads && Calls() == calls && timers.Count == timerCount + 1,
                            "Ticks and repeated taps must not query the owner, rebuild inputs or start duplicate work.");
                        Check(probe.LastRequest is { ExplicitlyConfirmed: false } request
                            && request.Request.StartsAtUtc == draft && request.Request.GameTimeUtc == draft,
                            "Preview must retain the exact edited campaign time and stay unconfirmed.");

                        if (outcome == "reopen")
                        {
                            IssuedPageLifecycle(page, "OnDisappearing");
                            Check(!timer.IsRunning && timer.Subscribers == 0, "Departure must stop and detach the pending preview timer.");
                            ui.AttachAsyncVoid(pending, () => IssuedPageLifecycle(page, "OnAppearing"));
                            var openingTimer = timers.Last();
                            var openingStatus = Status();
                            Check(!ReferenceEquals(timer, openingTimer) && openingTimer.IsRunning
                                && !openingStatus.Text.Contains(stage, StringComparison.Ordinal),
                                "Reopening must own fresh opening feedback while the old review is still pending.");
                            string openingCopy = openingStatus.Text;
                            timer.FireQueued();
                            Check(openingStatus.Text == openingCopy, "A retired preview tick must not overwrite reopening feedback.");
                            clock.Advance(5); openingTimer.Fire();
                            Check(openingStatus.Text == openingCopy + "\nStill working. 5 s elapsed.",
                                "The new opening timer must remain usable while the old owner read is blocked.");
                        }
                        else if (outcome == "entry-stale")
                        {
                            // Expire admission without a render/generation change. The
                            // preview's finally must still dispose its own feedback.
                            ui.BeforeNextPostedCallback(() => RestPreviewField("_context").SetValue(page,
                                entry with { Owner = new OwnerContextStamp(ContactsOwnerB, Guid.NewGuid().ToString("N"), 1) }));
                        }
                        else if (outcome == "owner-changed")
                        {
                            // The worker has left its lease before this queued UI continuation.
                            ui.BeforeNextPostedCallback(() =>
                            {
                                owners.Set(ContactsOwnerB);
                                IssuedPageLifecycle(page, "Refresh");
                            });
                        }

                        probe.Release.Set();
                        await JoinIssuedPageAsync(pending);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        pending = null;
                        Check(!timer.IsRunning && timer.Subscribers == 0 && timers.All(x => !x.IsRunning && x.Subscribers == 0)
                            && owners.ActiveLeases == 0, "Completion must stop and detach every retired timer and release its owner lease.");
                        if (outcome == "entry-stale")
                        {
                            Check((long)RestPreviewField("_render").GetValue(page)! == render
                                && RestPreviewField("_review").GetValue(page) is null,
                                "Expired admission must retire its timer without publishing a review or repainting the stale entry.");
                            IssuedPageLifecycle(page, "Refresh");
                        }
                        string oldStatus = status.Text;
                        long completedRender = (long)RestPreviewField("_render").GetValue(page)!;
                        string completedCopy = Copy();
                        clock.Advance(60); timer.FireQueued(); timer.Fire();
                        Check(status.Text == oldStatus && Copy() == completedCopy
                            && (long)RestPreviewField("_render").GetValue(page)! == completedRender,
                            "A queued tick after disposal must not repaint either the old label or current page.");
                        Check(!Copy().Contains(stage, StringComparison.Ordinal)
                            && !IssuedElements(page).Any(x => x.AutomationId == "sr5-healing-status")
                            && !Copy().Contains(RestPreviewSessionProbe.PrivateError, StringComparison.Ordinal),
                            "Completed, failed and retired previews must remove progress without exposing raw errors.");
                        var savedAfter = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                        RequireSameRewardDocument(savedBefore, savedAfter);
                        Check(savedBefore.LastUpdatedUtc == savedAfter.LastUpdatedUtc
                            && journal.Read(entry.Owner, runtime.Id) is null && journal.ReadTransfer(entry.Owner, runtime.Id) is null
                            && reader.UnexpectedCalls == 0 && reader.Recoveries == 0 && probe.UnexpectedCalls == 0
                            && probe.Submits == 0 && probe.Recoveries == 0 && probe.AbsenceChecks == 0
                            && probe.ReservationResolutions == 0 && probe.TransferLookups == 0 && probe.Previews == previews + 1,
                            "Preview and its feedback must preserve saved data, original-result fences and all mutation counts.");
                        if (outcome == "available")
                        {
                            var review = RestPreviewField("_review").GetValue(page) as NativeRecoveryReview;
                            Check(review is not null && !review.Review.Command.ExplicitlyConfirmed
                                && Buttons().Any(x => x.AutomationId == "sr5-healing-confirm"),
                                "A successful preview still requires explicit confirmation.");
                            await Tap("sr5-healing-review-back");
                            CheckDraft();
                            CheckPendingViews(review!);
                        }
                        else
                        {
                            Check(RestPreviewField("_review").GetValue(page) is null
                                && !Buttons().Any(x => x.AutomationId == "sr5-healing-confirm"),
                                "A failed or stale preview must never issue an actionable late review.");
                            if (outcome is not ("entry-stale" or "owner-changed")) CheckDraft();
                            else Check(!Buttons().Any(x => x.AutomationId == "sr5-healing-plan-Stun")
                                && RestPreviewField("_screen").GetValue(page) is null,
                                "An owner change must clear the old runner's recovery view before its completion.");
                        }

                        void CheckDraft()
                        {
                            Check(IssuedElements(page).OfType<DatePicker>().Single(x => x.AutomationId == "sr5-healing-date").Date == draft.UtcDateTime.Date
                                && IssuedElements(page).OfType<TimePicker>().Single(x => x.AutomationId == "sr5-healing-time").Time == draft.UtcDateTime.TimeOfDay,
                                "Preview completion, failure and reopening must preserve the campaign draft.");
                        }
                        void CheckPendingViews(NativeRecoveryReview review)
                        {
                            var screen = (NativeRecoveryScreen)RestPreviewField("_screen").GetValue(page)!;
                            var confirmed = review.Review.Command with { ExplicitlyConfirmed = true };
                            var retained = new Sr5NaturalRecoveryPending(confirmed, CharacterSr5NaturalRecoveryTransaction.Digest(confirmed),
                                entry.Owner.Owner.IsLocalSingleUser) { OriginalReview = review.Review, SessionReview = review.SessionReview };
                            Check(retained.IsValid, "The unknown-result view needs a valid retained original request.");
                            RestPreviewField("_screen").SetValue(page, screen with { Pending = retained });
                            IssuedPageLifecycle(page, "Refresh");
                            Check(Buttons().Any(x => x.AutomationId == "sr5-healing-recover")
                                && !Buttons().Any(x => x.AutomationId is "sr5-healing-plan-Stun" or "sr5-healing-confirm")
                                && !Copy().Contains(stage, StringComparison.Ordinal),
                                "An unknown recovery result must retain its check action without preview progress or confirmation.");
                            var transfer = JsonSerializer.Deserialize<SessionConditionTransferReview>("{}")!;
                            RestPreviewField("_screen").SetValue(page, screen with { Pending = retained, TransferPending = new(transfer, true) });
                            IssuedPageLifecycle(page, "Refresh");
                            string transferCopy = Copy();
                            timer.FireQueued();
                            Check(Buttons().Any(x => x.AutomationId == "sr5-healing-condition-recover")
                                && !Buttons().Any(x => x.AutomationId is "sr5-healing-recover" or "sr5-healing-confirm" or "sr5-healing-plan-Stun")
                                && Copy() == transferCopy && !Copy().Contains(stage, StringComparison.Ordinal),
                                "An unresolved transfer must retain its own original-result check and ignore disposed preview ticks.");
                        }
                        Label Status() => IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-healing-status");
                        string Copy() => string.Join("\n", IssuedElements(page).OfType<Label>().Select(x => x.Text));
                        Button[] Buttons() => IssuedElements(page).OfType<Button>().Where(x => x.IsEnabled).ToArray();
                        (int, int, int, int, int, int, int) Calls() => (reader.Reads, reader.Recoveries, reader.UnexpectedCalls,
                            probe.SessionReads, probe.Reads, probe.Previews, probe.Submits);
                        async Task Tap(string id)
                        {
                            var button = Buttons().Single(x => x.AutomationId == id);
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                            await ui.DrainDispatchedAsyncVoidAsync();
                        }
                    }
                    finally
                    {
                        probe.Release.Set();
                        try
                        {
                            if (pending is not null) await JoinIssuedPageAsync(pending);
                        }
                        finally { IssuedPageLifecycle(page, "OnDisappearing"); _ = navigation; }
                    }
                }
            }
            finally { CultureInfo.CurrentUICulture = culture; }
        });
    }

    private const string RestPreviewHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static FieldInfo RestPreviewField(string name)
        => typeof(Sr5NaturalRecoveryPage).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static SessionNaturalRecoveryReview RestPreviewReview(CareerSocialEntry entry, Sr5RecoveryRequest request)
    {
        if (!CharacterSr5DowntimeHealingRules.TryCreateQuote(new(request.WorkspaceId, entry.Runner.SavedRevision, 1,
                request.ActivityId, true, "sr5", request.Track, 2, 4, 3, [], request.StartsAtUtc,
                RestPreviewHash, RestPreviewHash, RestPreviewHash, RestPreviewHash), out var quote) || quote is null
            || !CharacterSr5DowntimeHealingRules.TryCreatePlan(quote, Guid.NewGuid(), request.StartsAtUtc, out var plan) || plan is null
            || !CharacterSr5DowntimeHealingRules.TryReserve(quote, plan, quote.QuoteDigest, plan.PlanDigest,
                entry.Runner.SavedRevision, 1, request.GameTimeUtc, true, out var reservation) || reservation is null)
            throw new Exception("Rest preview needs a coherent Core reservation review.");
        var activity = new Sr5RecoveryActivity(quote, reservation, Sr5RecoveryPhase.Reserved, RestPreviewHash);
        var command = new Sr5RecoveryCommand(request, entry.Owner.Owner.NormalizedValue, entry.Runner.SavedRevision,
            RestPreviewHash, RestPreviewHash, quote.QuoteDigest, RestPreviewHash, false);
        command = command with { ReviewDigest = CharacterSr5NaturalRecoveryTransaction.ReviewDigest(command) };
        var review = new Sr5RecoveryReview(command, activity, null, null);
        var live = JsonSerializer.Deserialize<SessionNaturalRecoveryReview>(JsonSerializer.Serialize(new
        {
            OwnerId = command.OwnerId, CharacterId = request.WorkspaceId.Value, Recovery = review, Digest = ""
        })) ?? throw new Exception("Rest preview session review could not be created.");
        return live with { Digest = SessionPlayEncoding.Digest(live) };
    }

    public class RestPreviewSessionProbe : SavedHealingOutcomeProbe
    {
        internal const string PrivateError = "Private preview error: synthetic runner/account/path";
        internal int Previews { get; private set; }
        internal Sr5RecoveryCommand? LastRequest { get; private set; }
        internal TaskCompletionSource Entered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal ManualResetEventSlim Release { get; } = new();
        private string _outcome = "available";
        internal void Arm(string outcome)
        {
            _outcome = outcome; Release.Reset();
            Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == nameof(ISr5SessionRecoveryBridge.Review) && Entry is { } entry
                && args is [OwnerContextStamp stamp, IOwnerContextLease lease, Sr5RecoveryRequest request]
                && stamp == entry.Owner && lease.Stamp == stamp)
            {
                Previews++;
                var review = RestPreviewReview(entry, request);
                LastRequest = review.Recovery.Command;
                Entered.TrySetResult();
                if (!Release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Rest preview was not released.");
                if (_outcome == "failure") throw new IOException(PrivateError);
                return _outcome == "unavailable"
                    ? SessionApiResult<SessionNaturalRecoveryReview>.Failed(SessionPlayFailures.Unavailable("session_recovery_unavailable"))
                    : SessionApiResult<SessionNaturalRecoveryReview>.Implemented(review);
            }
            return base.Invoke(method, args);
        }
    }

    private sealed class RestPreviewClock : TimeProvider
    {
        private long _seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => _seconds;
        internal void Advance(long seconds) => _seconds += seconds;
    }

    private sealed class RestPreviewTimer : IDispatcherTimer
    {
        private EventHandler? _tick;
        private EventHandler? _queued;
        public TimeSpan Interval { get; set; }
        public bool IsRepeating { get; set; }
        public bool IsRunning { get; private set; }
        internal int Subscribers => _tick?.GetInvocationList().Length ?? 0;
        public event EventHandler? Tick { add => _tick += value; remove => _tick -= value; }
        public void Start() { _queued = _tick; IsRunning = true; }
        public void Stop() => IsRunning = false;
        internal void Fire() { if (IsRunning) _tick?.Invoke(this, EventArgs.Empty); }
        internal void FireQueued() => _queued?.Invoke(this, EventArgs.Empty);
    }
}
