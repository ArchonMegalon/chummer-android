using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Session;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunReservationProofFeedbackAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var culture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                var bridge = DispatchProxy.Create<ISr5SessionRecoveryBridge, ReservationProofFeedbackProbe>();
                var probe = (ReservationProofFeedbackProbe)(object)bridge;
                var owners = new ControlledLinkedOwner();
                await using var runtime = new NativeRewardRuntime(contentRoot, durablePlay: true,
                    sessionRecovery: bridge, preferenceStore: new SavedHealingPreferences(), linkedOwners: owners);
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync(await CreateRunContactImportAsync(contentRoot, Guid.NewGuid(), Guid.NewGuid()));
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var entry = runtime.Coordinator.CaptureNaturalRecoveryEntry()
                    ?? throw new Exception("Reservation feedback needs a saved runner.");
                probe.Entry = entry;
                var condition = new SessionPlayConditionState5412(PhysicalMaximum: 10, StunMaximum: 10,
                    Physical: 3, Stun: 2, Overflow: 0, Body: 4, OverflowLimit: 4, Stabilized: null, Health: null);
                probe.Session = new(true, condition, condition, CanonicalRevision: entry.Runner.SavedRevision);
                var service = DispatchProxy.Create<ICharacterSr5NaturalRecoveryService, PendingHealingReadProbe>();
                var reader = (PendingHealingReadProbe)(object)service;
                string hash = new('a', 64);
                reader.Screen = new(runtime.Id, entry.Runner.SavedRevision, hash, hash, [], [], []);
                var journal = new Sr5NaturalRecoveryJournal(Path.Combine(runtime.StateDirectory, "reservation-proof-feedback"));
                var coordinatorType = typeof(RunnerSessionCoordinator);
                var serviceField = coordinatorType.GetField("_naturalRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var journalField = coordinatorType.GetField("_naturalRecoveryJournal", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var priorService = serviceField.GetValue(runtime.Coordinator);
                var priorJournal = journalField.GetValue(runtime.Coordinator);
                serviceField.SetValue(runtime.Coordinator, service);
                journalField.SetValue(runtime.Coordinator, journal);
                var starts = new DateTimeOffset(2088, 1, 5, 9, 0, 0, TimeSpan.Zero);
                var request = new Sr5RecoveryRequest(runtime.Id, Guid.NewGuid(), Guid.NewGuid(),
                    Sr5RecoveryAction.Reserve, CharacterSr5HealingTrack.Stun, starts, starts);
                if (!CharacterSr5DowntimeHealingRules.TryCreateQuote(new(runtime.Id, entry.Runner.SavedRevision, 1,
                        request.ActivityId, true, "sr5", request.Track, condition.Stun, condition.Body, 3, [], starts,
                        hash, hash, hash, hash), out var quote) || quote is null
                    || !CharacterSr5DowntimeHealingRules.TryCreatePlan(quote, Guid.NewGuid(), starts, out var plan) || plan is null
                    || !CharacterSr5DowntimeHealingRules.TryReserve(quote, plan, quote.QuoteDigest, plan.PlanDigest,
                        entry.Runner.SavedRevision, 1, starts, true, out var reservation) || reservation is null)
                    throw new Exception("Reservation feedback needs a coherent Core reservation.");
                var activity = new Sr5RecoveryActivity(quote, reservation, Sr5RecoveryPhase.Reserved, hash);
                var command = new Sr5RecoveryCommand(request, entry.Owner.Owner.NormalizedValue,
                    entry.Runner.SavedRevision, hash, hash, quote.QuoteDigest, hash, false);
                command = command with { ReviewDigest = CharacterSr5NaturalRecoveryTransaction.ReviewDigest(command) };
                var review = new Sr5RecoveryReview(command, activity, null, null);
                var live = JsonSerializer.Deserialize<SessionNaturalRecoveryReview>(JsonSerializer.Serialize(new
                    { OwnerId = command.OwnerId, CharacterId = runtime.Id.Value, Recovery = review, Digest = "" }))
                    ?? throw new Exception("Reservation feedback needs a retained session review.");
                live = live with { Digest = SessionPlayEncoding.Digest(live) };
                var confirmed = command with { ExplicitlyConfirmed = true };
                var pending = new Sr5NaturalRecoveryPending(confirmed, CharacterSr5NaturalRecoveryTransaction.Digest(confirmed),
                    entry.Owner.Owner.IsLocalSingleUser) { OriginalReview = review, SessionReview = live };
                Require(pending.IsValid && CharacterSr5NaturalRecoveryTransaction.ValidActivity(activity),
                    "Reservation feedback must use valid journal and activity data.");
                probe.Pending = pending;
                probe.ReviewResult = SessionApiResult<SessionNaturalRecoveryReview>.Implemented(live);
                var page = new Sr5NaturalRecoveryPage(runtime.Coordinator);
                var navigation = new NavigationPage(page);
                const string unavailable = "The original reservation result could not be confirmed.";
                const string retained = "The original reservation remains retained. Check its result.";
                const string checkedCopy = "Reservation checked. The result is still unconfirmed.";
                const string absenceUnavailable = "The reservation could not be proven unapplied. It remains retained; check its original result.";
                const string proofRequired = "Chummer will dismiss this request only if it can confirm that no time was reserved.";
                var pageType = typeof(Sr5NaturalRecoveryPage);
                var screenField = pageType.GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!;
                string Copy() => string.Join("\n", IssuedElements(page).OfType<Label>().Select(x => x.Text));
                Button[] Buttons() => IssuedElements(page).OfType<Button>().Where(x => x.IsEnabled).ToArray();
                async Task Tap(string id)
                {
                    var button = Buttons().Single(x => x.AutomationId == id);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                void RequireUnconfirmed(string journalPath, string originalJournal)
                {
                    Require(pending.SameOriginal(journal.Read(entry.Owner, runtime.Id))
                        && File.ReadAllText(journalPath) == originalJournal,
                        "Unconfirmed feedback must preserve the exact original journal bytes.");
                    Require(Buttons().Any(x => x.AutomationId == "sr5-healing-recover" && x.Text == "Check reservation")
                        && Buttons().Any(x => x.AutomationId == "sr5-healing-dismiss-reservation")
                        && Copy().Contains(proofRequired, StringComparison.Ordinal),
                        "Both existing choices and the absence-proof requirement must remain available.");
                    Require(!Buttons().Any(x => x.AutomationId is "sr5-healing-confirm" or "sr5-healing-start"
                            or "sr5-healing-roll" or "sr5-healing-complete" or "sr5-healing-cancel")
                        && !Copy().Contains("Time reserved.", StringComparison.Ordinal)
                        && !Copy().Contains("The original action was not applied.", StringComparison.Ordinal)
                        && !Copy().Contains("was dismissed.", StringComparison.Ordinal)
                        && !IssuedElements(page).Any(x => x.AutomationId is "sr5-healing-saved-outcome" or "sr5-healing-status"),
                        "An unavailable proof must end progress without showing success, absence or another action.");
                    Require(!Copy().Contains(ReservationProofFeedbackProbe.PrivateError, StringComparison.Ordinal)
                        && !originalJournal.Contains(ReservationProofFeedbackProbe.PrivateError, StringComparison.Ordinal)
                        && owners.ActiveLeases == 0 && reader.UnexpectedCalls == 0 && probe.UnexpectedCalls == 0,
                        "Private errors must not reach UI or storage, and no unexpected request or lease may remain.");
                }
                try
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    var screen = (NativeRecoveryScreen)screenField.GetValue(page)!;
                    var issued = await runtime.Coordinator.PreviewNaturalRecoveryAsync(screen, request, () => true, default)
                        ?? throw new Exception("Reservation feedback needs a coordinator-issued review.");
                    pageType.GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, issued);
                    IssuedPageLifecycle(page, "Refresh");
                    probe.InterruptSubmission = true;
                    await Tap("sr5-healing-confirm");
                    probe.InterruptSubmission = false;
                    string journalPath = Directory.GetFiles(Path.Combine(runtime.StateDirectory, "reservation-proof-feedback"), "*.json").Single();
                    string originalJournal = File.ReadAllText(journalPath);
                    Require(probe.Submits == 1 && probe.Recoveries == 1 && probe.AbsenceChecks == 0
                        && probe.ReservationResolutions == 0 && Copy().Contains(unavailable, StringComparison.Ordinal)
                        && Copy().Contains(retained, StringComparison.Ordinal) && !Copy().Contains(checkedCopy, StringComparison.Ordinal),
                        "An interrupted Reserve without original proof must explain the unconfirmed result without resubmitting or claiming a completed check.");
                    RequireUnconfirmed(journalPath, originalJournal);

                    foreach (var error in new Exception[] { new IOException(ReservationProofFeedbackProbe.PrivateError),
                        new InvalidOperationException(ReservationProofFeedbackProbe.PrivateError),
                        new NotSupportedException(ReservationProofFeedbackProbe.PrivateError),
                        new OperationCanceledException(ReservationProofFeedbackProbe.PrivateError) })
                    {
                        int checks = probe.Recoveries;
                        probe.DuringRecover = () => throw error;
                        await Tap("sr5-healing-recover");
                        probe.DuringRecover = null;
                        Require(probe.Recoveries == checks + 1 && probe.Submits == 1 && probe.AbsenceChecks == 0
                            && probe.ReservationResolutions == 0 && Copy().Contains(unavailable, StringComparison.Ordinal)
                            && !Copy().Contains(checkedCopy, StringComparison.Ordinal),
                            "A failed original lookup must not say Reservation checked or initiate an absence check or a new action.");
                        RequireUnconfirmed(journalPath, originalJournal);
                    }

                    await Tap("sr5-healing-recover");
                    Require(Copy().Contains(checkedCopy, StringComparison.Ordinal)
                        && !Copy().Contains(unavailable, StringComparison.Ordinal),
                        "A completed unresolved lookup must retain its existing distinct feedback and clear the interruption notice.");
                    RequireUnconfirmed(journalPath, originalJournal);

                    int missingScreenChecks = probe.Recoveries;
                    probe.DuringRecover = () =>
                    {
                        serviceField.SetValue(runtime.Coordinator, null);
                        throw new IOException(ReservationProofFeedbackProbe.PrivateError);
                    };
                    try
                    {
                        await Tap("sr5-healing-recover");
                        Require(Copy().Contains(unavailable, StringComparison.Ordinal)
                            && Copy().Contains("Choose Reload saved recovery to check the original result. Do not repeat the action.", StringComparison.Ordinal)
                            && !Copy().Contains(checkedCopy, StringComparison.Ordinal)
                            && !Copy().Contains(ReservationProofFeedbackProbe.PrivateError, StringComparison.Ordinal)
                            && Buttons().Any(x => x.AutomationId == "sr5-healing-reload")
                            && Buttons().All(x => x.AutomationId is "sr5-healing-reload" or "sr5-healing-back")
                            && pending.SameOriginal(journal.Read(entry.Owner, runtime.Id))
                            && File.ReadAllText(journalPath) == originalJournal
                            && probe.Recoveries == missingScreenChecks + 1 && probe.Submits == 1
                            && probe.AbsenceChecks == 0 && owners.ActiveLeases == 0,
                            "A failed lookup with unavailable options must retain accurate reload guidance and the original journal without authorizing another action.");
                    }
                    finally
                    {
                        probe.DuringRecover = null;
                        serviceField.SetValue(runtime.Coordinator, service);
                    }
                    await Tap("sr5-healing-reload");
                    await Tap("sr5-healing-recover");
                    RequireUnconfirmed(journalPath, originalJournal);
                    int recoveries = probe.Recoveries;
                    foreach (var response in new SessionApiResult<SessionNaturalRecoveryAbsence>?[]
                    {
                        null,
                        SessionApiResult<SessionNaturalRecoveryAbsence>.Failed(SessionPlayFailures.Conflict("recovery-no-effect-proof-unavailable")),
                        SessionApiResult<SessionNaturalRecoveryAbsence>.Implemented(new(Guid.NewGuid(), pending.CommandDigest)),
                        SessionApiResult<SessionNaturalRecoveryAbsence>.Implemented(new(request.OperationId, new string('b', 64)))
                    })
                    {
                        probe.AbsenceResult = response;
                        int inspections = probe.AbsenceChecks;
                        await Tap("sr5-healing-dismiss-reservation");
                        Require(Copy().Contains(absenceUnavailable, StringComparison.Ordinal)
                            && probe.AbsenceChecks == inspections + 1 && probe.ReservationResolutions == 0
                            && probe.Recoveries == recoveries && probe.Submits == 1,
                            "Missing or mismatched absence proof must explain why dismissal did not occur without another lookup or submission.");
                        RequireUnconfirmed(journalPath, originalJournal);
                    }

                    probe.DuringAbsenceCheck = () => throw new IOException(ReservationProofFeedbackProbe.PrivateError);
                    await Tap("sr5-healing-dismiss-reservation");
                    probe.DuringAbsenceCheck = null;
                    Require(Copy().Contains(absenceUnavailable, StringComparison.Ordinal),
                        "An interrupted absence inspection must leave accurate dismissal feedback.");
                    RequireUnconfirmed(journalPath, originalJournal);
                    probe.AbsenceResult = SessionApiResult<SessionNaturalRecoveryAbsence>.Failed(
                        SessionPlayFailures.Conflict("recovery-original-needs-inspection"));
                    probe.DuringResolution = () => throw new IOException(ReservationProofFeedbackProbe.PrivateError);
                    await Tap("sr5-healing-dismiss-reservation");
                    probe.DuringResolution = null;
                    Require(probe.ReservationResolutions == 1 && Copy().Contains(absenceUnavailable, StringComparison.Ordinal),
                        "A lost resolution response must explain that absence remains unproved.");
                    RequireUnconfirmed(journalPath, originalJournal);
                    await Tap("sr5-healing-reload");
                    await Tap("sr5-healing-recover");
                    Require(probe.ReservationResolutions == 1 && probe.Submits == 1,
                        "Reload and Check reservation must never retry interrupted dismissal or Reserve.");
                    RequireUnconfirmed(journalPath, originalJournal);

                    probe.AbsenceResult = SessionApiResult<SessionNaturalRecoveryAbsence>.Implemented(
                        new(request.OperationId, pending.CommandDigest));
                    recoveries = probe.Recoveries;
                    await Tap("sr5-healing-dismiss-reservation");
                    Require(journal.Read(entry.Owner, runtime.Id) is null && probe.Submits == 1
                        && probe.Recoveries == recoveries && probe.ReservationResolutions == 1
                        && Copy().Contains("The unapplied reservation was dismissed.", StringComparison.Ordinal)
                        && !Copy().Contains("Time reserved.", StringComparison.Ordinal) && owners.ActiveLeases == 0,
                        "Only exact absence proof may dismiss the original request, without applying or resubmitting recovery.");
                }
                finally
                {
                    IssuedPageLifecycle(page, "OnDisappearing");
                    serviceField.SetValue(runtime.Coordinator, priorService);
                    journalField.SetValue(runtime.Coordinator, priorJournal);
                    _ = navigation;
                }
            }
            finally { CultureInfo.CurrentUICulture = culture; }
        });
    }

    public class ReservationProofFeedbackProbe : SavedHealingOutcomeProbe
    {
        internal const string PrivateError = "Private reservation error: synthetic runner/account/path";
        internal bool InterruptSubmission { get; set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            var response = base.Invoke(method, args);
            if (InterruptSubmission && method?.Name == nameof(ISr5SessionRecoveryBridge.Execute))
                throw new IOException(PrivateError);
            return response;
        }
    }
}
