using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Contracts.Workspaces;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunSavedHealingOutcomeAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var culture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                var bridge = DispatchProxy.Create<ISr5SessionRecoveryBridge, SavedHealingOutcomeProbe>();
                var probe = (SavedHealingOutcomeProbe)(object)bridge;
                var preferences = new SavedHealingPreferences();
                await using var runtime = new NativeRewardRuntime(contentRoot, durablePlay: true,
                    sessionRecovery: bridge, preferenceStore: preferences);
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync(await CreateRunContactImportAsync(contentRoot, Guid.NewGuid(), Guid.NewGuid()));
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var entry = runtime.Coordinator.CaptureNaturalRecoveryEntry() ?? throw new Exception("Healing fixture requires a saved runner.");
                probe.Entry = entry;
                var start = new DateTimeOffset(2088, 1, 5, 9, 0, 0, TimeSpan.Zero);
                var activity = Guid.NewGuid();
                var quote = new CharacterSr5HealingQuote(runtime.Id, entry.Runner.SavedRevision, 1, activity,
                    CharacterSr5HealingTrack.Stun, 3, 3, 4, 7, [], 7, 0, TimeSpan.FromHours(1), start,
                    "runtime", "source", "content", "calendar", new("SR5", "recovery", "source"), [],
                    true, CharacterSr5HealingBlocker.None, "quote");
                var plan = new CharacterSr5HealingPlan(Guid.NewGuid(), activity, runtime.Id, entry.Runner.SavedRevision,
                    1, start, start.AddHours(1), "quote", "plan");
                var saved = new Sr5RecoveryActivity(quote, new(1, plan, start, "reservation", "receipt"), Sr5RecoveryPhase.Reserved, "auxiliary");
                probe.Saved = saved;

                // This runtime can read the prior result, but has no canonical recovery planner.
                var page = new Sr5NaturalRecoveryPage(runtime.Coordinator);
                var navigation = new NavigationPage(page);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                var outcome = IssuedElements(page).OfType<Label>().SingleOrDefault(x => x.AutomationId == "sr5-healing-saved-outcome");
                Require(outcome?.Text?.Contains("3 damage", StringComparison.Ordinal) == true
                    && outcome.Text.Contains("7 dice", StringComparison.Ordinal),
                    "A saved healing receipt must stay visible after current rules fail to load.");
                var buttons = IssuedElements(page).OfType<Button>().Where(x => x.IsEnabled).ToArray();
                var reload = buttons.Single(x => x.AutomationId == "sr5-healing-reload");
                Require(!buttons.Any(x => x.AutomationId is "sr5-healing-roll" or "sr5-healing-confirm" or "sr5-healing-complete"),
                    "A read-only saved outcome cannot enable a recovery action.");
                int reads = probe.Reads;
                probe.Saved = null;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(probe.Reads > reads && !IssuedElements(page).OfType<Label>().Any(x => x.AutomationId == "sr5-healing-saved-outcome"),
                    "Reload must clear the old outcome when no current receipt is returned.");
                Require(probe.UnexpectedCalls == 0, "Reading and reloading the saved result must never dispatch a write.");

                reads = probe.Reads;
                var staleEntry = entry with { Runner = entry.Runner with
                {
                    ContentRevision = entry.Runner.ContentRevision + 1,
                    SavedRevision = entry.Runner.SavedRevision + 1
                } };
                Require(await runtime.Coordinator.LoadSavedNaturalRecoveryOutcomeAsync(staleEntry, () => true, CancellationToken.None) is null
                    && probe.Reads == reads, "A stale saved revision must be refused before reading its receipt.");
                bool current = true;
                probe.Saved = saved;
                probe.AfterRead = () => current = false;
                try
                {
                    Require(await runtime.Coordinator.LoadSavedNaturalRecoveryOutcomeAsync(entry, () => current, CancellationToken.None) is null
                        && probe.Reads == reads + 1, "A receipt read that finishes after the page becomes stale must not be published.");
                }
                finally { probe.AfterRead = null; probe.Saved = null; }

                // Render observations only. These fixtures are not coordinator-issued mutation authority.
                var state = new Sr5RecoveryScreen(runtime.Id, entry.Runner.SavedRevision, "auxiliary", "ledger", [], [], []);
                void ShowRecovery(Sr5RecoveryScreen observation, Sr5SessionRecoveryView? session = null,
                    Sr5NaturalRecoveryPending? pending = null, Sr5ConditionTransferPending? transferPending = null)
                {
                    var screenField = typeof(Sr5NaturalRecoveryPage).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)
                        ?? throw new Exception("Recovery screen field was not found.");
                    screenField.SetValue(page, new NativeRecoveryScreen(entry, observation, pending, session, transferPending));
                    IssuedPageLifecycle(page, "Refresh");
                }
                string Copy() => string.Join("\n", IssuedElements(page).OfType<Label>().Select(x => x.Text));
                Button[] EnabledButtons() => IssuedElements(page).OfType<Button>().Where(x => x.IsEnabled).ToArray();
                void RequireNoRollOrHealing() => Require(!EnabledButtons().Any(x =>
                    x.AutomationId is "sr5-healing-roll" or "sr5-healing-confirm" or "sr5-healing-complete"),
                    "A blocker or unconfirmed result must not offer another roll or apply healing.");

                const string diagnostic = "session-recovery-custody-unavailable: internal-receipt-42";
                ShowRecovery(state with { UnavailableReason = diagnostic });
                Require(!Copy().Contains(diagnostic, StringComparison.Ordinal)
                    && Copy().Contains("Review the runner's wounds, campaign weeks and SR5 rules in Windows", StringComparison.Ordinal),
                    "An unavailable recovery observation must show a useful next step instead of a diagnostic.");
                RequireNoRollOrHealing();

                ShowRecovery(state, new(true, Blocker: diagnostic));
                Require(!Copy().Contains(diagnostic, StringComparison.Ordinal)
                    && Copy().Contains("Check any unconfirmed Play result", StringComparison.Ordinal),
                    "An unknown Play blocker must keep original-result guidance without exposing its identifier.");
                RequireNoRollOrHealing();

                var transfer = JsonSerializer.Deserialize<SessionConditionTransferReview>("{}")
                    ?? throw new Exception("Play save display fixture was not read.");
                ShowRecovery(state, transferPending: new(transfer, true));
                Require(Copy().Contains("Your Play save is unconfirmed.", StringComparison.Ordinal)
                    && !Copy().Contains("readback", StringComparison.Ordinal)
                    && EnabledButtons().Any(x => x.AutomationId == "sr5-healing-condition-recover"
                        && x.Text == "Check original Play save result"),
                    "An unconfirmed Play save must retain its original-result check with plain-language guidance.");
                RequireNoRollOrHealing();

                ShowRecovery(state, new(true, Blocker: "Recorded Play counters: Physical 3/10; Stun 2/10. "
                    + "This Play journal began without retained saved-condition authority."));
                Require(Copy().Contains("Keep this Play session.", StringComparison.Ordinal)
                    && Copy().Contains("import a separate corrected runner", StringComparison.Ordinal)
                    && Copy().Contains("Do not record the same damage again.", StringComparison.Ordinal)
                    && !Copy().Contains("authority", StringComparison.Ordinal),
                    "Legacy Play guidance must preserve the session and prevent duplicate damage without internal jargon.");
                RequireNoRollOrHealing();

                foreach (var (blocker, nextStep) in new[]
                {
                    (CharacterSr5HealingBlocker.NotCareerCharacter, "Save and reopen an SR5 Career runner"),
                    (CharacterSr5HealingBlocker.UnsupportedRuleset, "Save and reopen an SR5 Career runner"),
                    (CharacterSr5HealingBlocker.NoDamage, "No damage to heal."),
                    (CharacterSr5HealingBlocker.NoDicePool, "Review attributes and recovery modifiers in Windows"),
                    (CharacterSr5HealingBlocker.GlitchRequiresResolution, "Review the saved glitch with your GM."),
                    (CharacterSr5HealingBlocker.None, "Reload saved recovery to check which actions are available."),
                    ((CharacterSr5HealingBlocker)int.MaxValue, "Reload saved recovery to check which actions are available.")
                })
                {
                    var blocked = quote with { CanPlan = false, Blocker = blocker };
                    ShowRecovery(state with { Tracks = [new(quote.Track, 3, 10, blocked)] });
                    Require(Copy().Contains(nextStep, StringComparison.Ordinal)
                        && !Copy().Contains(blocker.ToString(), StringComparison.Ordinal)
                        && !EnabledButtons().Any(x => x.AutomationId?.StartsWith("sr5-healing-plan-", StringComparison.Ordinal) == true),
                        "Each blocked track must explain its next step and keep planning unavailable.");
                    RequireNoRollOrHealing();
                }

                var unknownTrack = quote with { Track = (CharacterSr5HealingTrack)int.MaxValue, CanPlan = false };
                ShowRecovery(state with { Tracks = [new(unknownTrack.Track, 3, 10, unknownTrack)] });
                Require(Copy().Contains("Unknown:", StringComparison.Ordinal)
                    && !Copy().Contains(int.MaxValue.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal),
                    "An unrecognized track must use a friendly fallback instead of a numeric enum code.");
                RequireNoRollOrHealing();

                var command = new Sr5RecoveryCommand(new(runtime.Id, Guid.NewGuid(), activity, Sr5RecoveryAction.Reserve,
                    quote.Track, start, start), "owner", entry.Runner.SavedRevision, "auxiliary", "ledger", "quote", "activity", true);
                var actionStatus = typeof(Sr5NaturalRecoveryPage).GetMethod("RecoveryActionStatus", BindingFlags.Static | BindingFlags.NonPublic)!;
                foreach (var (action, english) in new[]
                {
                    (Sr5RecoveryAction.Reserve, "Reserving recovery time…"),
                    (Sr5RecoveryAction.Start, "Starting rest…"),
                    (Sr5RecoveryAction.Roll, "Recording recovery roll…"),
                    (Sr5RecoveryAction.Complete, "Applying recovery…"),
                    (Sr5RecoveryAction.Cancel, "Cancelling recovery…")
                })
                {
                    Require((string?)actionStatus.Invoke(null, [action]) == english,
                        "Each confirmed recovery action must name the work being performed.");
                    foreach (var language in new[] { "de", "es" })
                    {
                        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                        Require(actionStatus.Invoke(null, [action]) is string localized && localized != english,
                            "Recovery stages must be translated in both supported phone languages.");
                    }
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
                }

                // Queue a real confirm tap behind the activation gate. The display review is
                // deliberately unissued: these progress observations must never grant a write.
                ShowRecovery(state);
                T RecoveryField<T>(string field) => (T)typeof(Sr5NaturalRecoveryPage)
                    .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                var progressScreen = RecoveryField<NativeRecoveryScreen>("_screen");
                var displayReview = JsonSerializer.Deserialize<Sr5RecoveryReview>(JsonSerializer.Serialize(new
                { Command = command with { ExplicitlyConfirmed = false }, Activity = saved }))!;
                var nativeReview = new NativeRecoveryReview(progressScreen, displayReview);
                typeof(Sr5NaturalRecoveryPage).GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, nativeReview);
                IssuedPageLifecycle(page, "Refresh");
                int reports = 0;
                Require(await runtime.Coordinator.ConfirmNaturalRecoveryAsync(nativeReview, () => true, CancellationToken.None, _ => reports++) is null
                    && reports == 0, "An unissued review must not report recovery or runner refresh.");
                var confirm = EnabledButtons().Single(x => x.AutomationId == "sr5-healing-confirm");
                var activation = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                    .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
                var reportStage = typeof(Sr5NaturalRecoveryPage).GetMethod("ReportRecoveryStage", BindingFlags.Instance | BindingFlags.NonPublic)!;
                long progressGeneration = RecoveryField<long>("_generation");
                var progressToken = RecoveryField<CancellationTokenSource>("_lifetime").Token;
                void Report(NativeRecoveryStage stage, long generation, CancellationToken token)
                    => reportStage.Invoke(page, [generation, token, stage]);
                Task? confirmClick = null;
                Label? progressLabel = null;
                await activation.WaitAsync();
                try
                {
                    confirmClick = ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
                    Require(!confirmClick.IsCompleted, "The confirm tap must remain queued for the progress observation.");
                    progressLabel = IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-healing-status");
                    Require(progressLabel.Text == "Reserving recovery time…"
                        && IssuedElements(page).OfType<ActivityIndicator>().Count(x => x.AutomationId == "sr5-healing-working" && x.IsRunning) == 1
                        && !Copy().Contains("Saving the confirmed action", StringComparison.Ordinal)
                        && !Copy().Contains("Checking your saved progress", StringComparison.Ordinal)
                        && Copy().Contains("reopen this runner’s Play changes and recovery with the same account", StringComparison.Ordinal)
                        && Copy().Contains("Do not repeat the action.", StringComparison.Ordinal),
                        "A queued reservation must show one specific status, one spinner and interruption guidance.");
                    Require(EnabledButtons().Any(x => x.AutomationId == "sr5-healing-back")
                        && EnabledButtons().All(x => x.AutomationId == "sr5-healing-back"),
                        "Busy recovery must keep action and reload controls disabled while allowing Back.");
                    long progressRender = RecoveryField<long>("_render");
                    int progressReads = probe.Reads, progressJournalReads = preferences.MutationReads;
                    Report(NativeRecoveryStage.CheckingOriginalResult, progressGeneration, progressToken);
                    Require(progressLabel.Text == "Checking original recovery result…", "Readback must have its own stage.");
                    Report(NativeRecoveryStage.RefreshingRunner, progressGeneration - 1, progressToken);
                    Report(NativeRecoveryStage.RefreshingRunner, progressGeneration, new CancellationToken(true));
                    var contextField = typeof(Sr5NaturalRecoveryPage).GetField("_context", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    contextField.SetValue(page, entry with { Runner = entry.Runner with { WorkspaceId = new(Guid.NewGuid().ToString("D")) } });
                    try { Report(NativeRecoveryStage.RefreshingRunner, progressGeneration, progressToken); }
                    finally { contextField.SetValue(page, entry); }
                    Require(progressLabel.Text == "Checking original recovery result…",
                        "Stale, cancelled and other-runner callbacks must not update progress.");
                    Report(NativeRecoveryStage.RefreshingRunner, progressGeneration, progressToken);
                    Require(progressLabel.Text == "Refreshing runner…" && !Copy().Contains("Time reserved.", StringComparison.Ordinal)
                        && RecoveryField<bool>("_busy") && RecoveryField<long>("_render") == progressRender
                        && ReferenceEquals(progressLabel, IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-healing-status"))
                        && probe.Reads == progressReads && preferences.MutationReads == progressJournalReads,
                        "Progress must update the existing label without resetting the busy page, reading again or claiming success.");
                }
                finally
                {
                    activation.Release();
                    if (confirmClick is not null) await JoinIssuedPageAsync(confirmClick);
                }
                Report(NativeRecoveryStage.CheckingOriginalResult, progressGeneration, progressToken);
                Require(progressLabel?.Text == "Refreshing runner…"
                    && !IssuedElements(page).OfType<Label>().Any(x => x.AutomationId == "sr5-healing-status")
                    && Copy().Contains("The result is unconfirmed.", StringComparison.Ordinal)
                    && !Copy().Contains("Time reserved.", StringComparison.Ordinal) && probe.UnexpectedCalls == 0,
                    "A rejected action must keep unconfirmed guidance and discard progress callbacks without claiming a save.");
                var reserved = state with { Activities = [saved] };
                ShowRecovery(reserved, pending: new(command, "command", true));
                Require(EnabledButtons().Any(x => x.AutomationId == "sr5-healing-recover" && x.Text == "Check reservation")
                    && !EnabledButtons().Any(x => x.AutomationId == "sr5-healing-start"),
                    "An unconfirmed reservation must keep its original-result check and withhold the start action.");
                RequireNoRollOrHealing();
                ShowRecovery(reserved);
                Require(EnabledButtons().Any(x => x.AutomationId == "sr5-healing-start" && x.Text == "Start reserved recovery"),
                    "Once the pending observation is cleared, ordinary recovery must remain accessible.");
                RequireNoRollOrHealing();

                var unresolved = state with { Activities = [saved with { Phase = Sr5RecoveryPhase.RollUnresolved }] };
                var rollCommand = command with { Request = command.Request with
                    { Action = Sr5RecoveryAction.Roll, GameTimeUtc = start.AddHours(1) } };
                ShowRecovery(unresolved, pending: new(rollCommand, "command", true));
                Require(EnabledButtons().Any(x => x.AutomationId == "sr5-healing-recover" && x.Text == "Check roll result")
                    && !EnabledButtons().Any(x => x.AutomationId == "sr5-healing-cancel"),
                    "An unconfirmed roll must keep the original-result check without allowing cancellation or another roll.");
                RequireNoRollOrHealing();
                ShowRecovery(unresolved);
                Require(Copy().Contains("Check the original roll result.", StringComparison.Ordinal)
                    && Copy().Contains("Do not roll again or apply healing", StringComparison.Ordinal)
                    && Copy().Contains("3 damage", StringComparison.Ordinal) && Copy().Contains("7 dice", StringComparison.Ordinal),
                    "An unconfirmed roll must keep its original interval and damage visible with a no-repeat instruction.");
                RequireNoRollOrHealing();

                var glitch = new CharacterSr5HealingRollReceipt(Guid.NewGuid(), activity, 7, [1, 1, 1, 1, 1, 2, 2],
                    0, 5, true, true, start.AddHours(1), "start", "roll");
                ShowRecovery(state with { Activities = [saved with { Phase = Sr5RecoveryPhase.Rolled, Roll = glitch }] });
                Require(Copy().Contains("Review the saved glitch with your GM.", StringComparison.Ordinal)
                    && Copy().Contains("Healing from this roll is unavailable here.", StringComparison.Ordinal)
                    && !Copy().Contains("resolution authority", StringComparison.Ordinal),
                    "A saved glitch must explain the limitation without offering another roll or healing.");
                RequireNoRollOrHealing();

                var condition = JsonSerializer.Deserialize<SessionPlayConditionState5412>(
                    "{\"Physical\":3,\"PhysicalMaximum\":10,\"Stun\":2,\"StunMaximum\":10,\"Health\":2147483647}")
                    ?? throw new Exception("Condition display fixture was not read.");
                ShowRecovery(state, new(true, condition, condition));
                Require(Copy().Contains("health Unknown", StringComparison.Ordinal)
                    && !Copy().Contains("2147483647", StringComparison.Ordinal),
                    "An unrecognized health observation must use a friendly unknown label.");
                RequireNoRollOrHealing();

                var dead = condition with { Health = SessionPlayCrashHealth.Dead };
                ShowRecovery(state with { Tracks = [new(quote.Track, 3, 10, quote)] }, new(true, dead, dead));
                Require(Copy().Contains("health Dead", StringComparison.Ordinal)
                    && !EnabledButtons().Any(x => x.AutomationId?.StartsWith("sr5-healing-plan-", StringComparison.Ordinal) == true),
                    "Friendly health labels must preserve the existing prohibition on natural recovery after death.");
                RequireNoRollOrHealing();

                var homeOwner = Guid.NewGuid();
                var homeSource = Guid.NewGuid();
                var ai = new CharacterSheetAiConditionValues(new(2, 8),
                    new(homeOwner, homeSource, "source", "Selected Home", 6, new(3, 9)), 3, 3, 0, false, 0);
                ShowRecovery(state, new(true) { LiveAi = ai, CanonicalAi = ai });
                Require(Copy().Contains("Core 2/8", StringComparison.Ordinal)
                    && Copy().Contains("Home Matrix 3/9 · Selected Home", StringComparison.Ordinal)
                    && !Copy().Contains(homeOwner.ToString("D"), StringComparison.Ordinal)
                    && !Copy().Contains(homeSource.ToString("D"), StringComparison.Ordinal)
                    && !Copy().Contains("Home instance:", StringComparison.Ordinal)
                    && !Copy().Contains("Source:", StringComparison.Ordinal),
                    "Core/Home observations must keep the selected Home and damage visible without internal identifiers.");
                RequireNoRollOrHealing();
                Require(probe.UnexpectedCalls == 0, "Displaying friendly recovery guidance must never dispatch a write.");

                // Exercise all prerequisite controls in one render. Count actual
                // journal preference reads, including the partitioned journal.
                var prerequisiteNode = JsonSerializer.SerializeToNode(state)!;
                prerequisiteNode["Prerequisites"] = JsonSerializer.SerializeToNode(new
                {
                    Condition = Sr5RecoveryPrerequisiteState.Available,
                    Calendar = Sr5RecoveryPrerequisiteState.Available,
                    HasLegacyConditionLimits = true
                });
                var prerequisiteState = prerequisiteNode.Deserialize<Sr5RecoveryScreen>()
                    ?? throw new Exception("Recovery prerequisite fixture was not read.");
                int journalReads = preferences.MutationReads;
                ShowRecovery(prerequisiteState);
                Require(preferences.MutationReads == journalReads + 2,
                    "One prerequisite render must read each mutation journal once, not once per control.");
                Require(EnabledButtons().Any(x => x.AutomationId == "sr5-healing-open-live-play")
                    && IssuedElements(page).OfType<Button>().Count(x => x.AutomationId?.StartsWith("sr5-healing-record-", StringComparison.Ordinal) == true) == 2,
                    "Sharing the render observation must preserve live Play and both condition controls.");
                journalReads = preferences.MutationReads;
                ShowRecovery(prerequisiteState);
                Require(preferences.MutationReads == journalReads + 2,
                    "A later render must inspect the journals again.");
                var calendar = EnabledButtons().Single(x => x.AutomationId == "sr5-healing-calendar");
                string pendingMutation = JsonSerializer.Serialize(new Sr5CareerMutationOwner(1,
                    Sr5CareerMutationDomains.DowntimeCalendar, entry.Runner.WorkspaceId.Value, entry.Runner.OwnerId,
                    Guid.NewGuid(), 2, entry.Runner.ContentRevision, new string('a', 64)));
                preferences.Set(SavedHealingPreferences.MutationKey, pendingMutation);
                try
                {
                    int navigationCount = navigation.Navigation.NavigationStack.Count;
                    journalReads = preferences.MutationReads;
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)calendar).SendClicked()));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(preferences.MutationReads > journalReads && navigation.Navigation.NavigationStack.Count == navigationCount,
                        "An already rendered calendar button must recheck a new pending mutation before navigating.");
                    ShowRecovery(prerequisiteState);
                    Require(!EnabledButtons().Any(x => x.AutomationId is "sr5-healing-calendar" or "sr5-healing-open-live-play"
                        || x.AutomationId?.StartsWith("sr5-healing-record-", StringComparison.Ordinal) == true),
                        "A new pending mutation must disable every prerequisite on the next render.");
                    Require(preferences.Get(SavedHealingPreferences.MutationKey, string.Empty) == pendingMutation,
                        "Rendering and rejecting stale navigation must preserve the pending journal.");
                }
                finally { preferences.Remove(SavedHealingPreferences.MutationKey); }

                IssuedPageLifecycle(page, "OnDisappearing");
                reads = probe.Reads;
                probe.Saved = saved;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Require(probe.Reads == reads + 1 && IssuedElements(page).OfType<Label>().Any(x => x.AutomationId == "sr5-healing-saved-outcome"),
                    "A new appearance must read and display the saved receipt again without retaining the prior observation.");
                Require(probe.UnexpectedCalls == 0, "Saved-result and prerequisite observations must never dispatch a write.");
                IssuedPageLifecycle(page, "OnDisappearing");
                GC.KeepAlive(navigation);
            }
            finally { CultureInfo.CurrentUICulture = culture; }
        });
    }

    public class SavedHealingOutcomeProbe : DispatchProxy
    {
        internal CareerSocialEntry? Entry { get; set; }
        internal Sr5RecoveryActivity? Saved { get; set; }
        internal Action? AfterRead { get; set; }
        internal int Reads { get; private set; }
        internal int UnexpectedCalls { get; private set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != nameof(ISr5SessionRecoveryBridge.ReadSavedOutcome) || Entry is not { } entry
                || args is not [OwnerContextStamp owner, IOwnerContextLease lease, string characterId, long revision]
                || owner != entry.Owner || lease.Stamp != owner || characterId != entry.Runner.WorkspaceId.Value
                || revision != entry.Runner.SavedRevision)
            {
                UnexpectedCalls++;
                throw new InvalidOperationException("Expected a read-only receipt lookup for the current runner.");
            }
            Reads++;
            AfterRead?.Invoke();
            return Saved;
        }
    }

    private sealed class SavedHealingPreferences : IPreferences, ISr5CareerCyberwareCheckpointKeys
    {
        internal const string MutationKey = "sr5.career.mutation-owner.v1";
        private readonly RuntimePreferences _inner = new();
        internal int MutationReads { get; private set; }
        public IEnumerable<string> CyberwareCheckpointKeys() => _inner.CyberwareCheckpointKeys();
        public bool ContainsKey(string key, string? sharedName = null) => _inner.ContainsKey(key, sharedName);
        public void Remove(string key, string? sharedName = null) => _inner.Remove(key, sharedName);
        public void Clear(string? sharedName = null) => _inner.Clear(sharedName);
        public void Set<T>(string key, T value, string? sharedName = null) => _inner.Set(key, value, sharedName);
        public T Get<T>(string key, T defaultValue, string? sharedName = null)
        {
            if (key is MutationKey or "sr5.career.mutation-owner.v2") MutationReads++;
            return _inner.Get(key, defaultValue, sharedName);
        }
    }
}
