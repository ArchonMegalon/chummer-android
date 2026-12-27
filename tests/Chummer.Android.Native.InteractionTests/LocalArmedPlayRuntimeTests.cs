using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Application.Session;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Infrastructure.Files;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Entry: --local-play-armed-native <content-root>
    // One fresh synthetic native bootstrap -> stock Complete -> saved Apply ->
    // Play journey. The shared planner and Review/Apply each retain their existing
    // eight-minute budgets. No imported runner, forged receipt, replay or child
    // process is used; elapsed stages are diagnostics, not a performance claim.
    public static async Task RunLocalNativeArmedPlayAsync(string contentRoot)
    {
        VerifyArmedPlayDiagnosticCodes();
        using var ui = new IssuedPageUiContext();
        await RunArmedPlaySafelyAsync(() => ui.RunAsync(async () =>
        {
            using var application = new LoadedDroneApplication();
            ProductionApplicationResources.Apply(Application.Current!);
            using var account = new ActualAccountFixture();
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                durablePlay: true, beforeRunGear: true, runContacts: true,
                creationCompletion: true, creationFinalization: true, productionCreationOverview: true,
                accountService: account.Account, linkedOwners: account.Owner);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            void Progress(string stage) => Console.WriteLine("INFO armed-play stage=" + stage
                + " elapsed_ms=" + clock.ElapsedMilliseconds);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
            Progress("native-stock-start");
            await RunCompletionAmmunition8547Async(contentRoot, runtime, account.Owner,
                verifyCareer: false, verifyApply: true, verifyPlay: async savedWeapon =>
            {
                Sr5LocalPlayPanel? panel = null;
                try
                {
                    Progress("native-stock-saved");
                    await runtime.Coordinator.SwitchWorkspaceAsync(
                        runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                    Require(runtime.Coordinator.State.Profile?.Created == true
                        && !runtime.Coordinator.State.IsDirty
                        && runtime.Coordinator.State.ContentRevision == runtime.Coordinator.State.SavedRevision,
                        "SETUP: armed Play requires a clean saved synthetic Career runner.");

                    var page = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.Playtime);
                    const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    object? Field(object value, string name) => value.GetType().GetField(name, flags)!.GetValue(value);
                    panel = (Sr5LocalPlayPanel)Field(page, "_durablePlay")!;
                    Require(await panel.AppearAsync(CancellationToken.None, offerEarlyEdgeReview: false),
                        "SETUP: real native Play admission failed.");
                    Progress("play-appearance-returned");
                    var presenter = (Sr5LocalPlayPresenter?)Field(panel, "_presenter")
                        ?? throw new InvalidOperationException("SETUP: real local Play presenter is missing.");
                    Console.WriteLine("INFO armed-play stage=projection; " + ArmedPlayRefusal(presenter));
                    var frame = presenter.Screen.Frame
                        ?? throw new InvalidOperationException("SETUP: Core did not return a local Play frame. "
                            + ArmedPlayRefusal(presenter));
                    var owner = account.Owner.Capture();
                    Require(presenter.IsCurrent(frame) && frame.Context.Owner == owner
                        && frame.Snapshot.BaseCharacterVersion.RulesetId == "sr5"
                        && frame.Context.CleanSaved && presenter.Screen.Pending is null,
                        "SETUP: armed projection must retain current SR5 owner and saved-runner admission.");
                    var play = frame.Snapshot.Play
                        ?? throw new InvalidOperationException("SETUP: Core did not return Play state.");
                    var equipment = (CharacterWeaponsSection?)Field(panel, "_quickWeapons")
                        ?? throw new InvalidOperationException("SETUP: real equipped-weapon read failed.");
                    Require(Equals(Field(panel, "_quickWeaponsContext"), frame.Context),
                        "The native equipment read lost its admitted owner/runner context.");
                    var owned = equipment.Weapons.Where(w => Guid.TryParse(w.Guid, out var id) && id != Guid.Empty)
                        .GroupBy(w => Guid.Parse(w.Guid)).ToDictionary(g => g.Key, g => g.Single());
                    var equipped = play.Weapons.Where(w => owned.TryGetValue(w.Identity.WeaponId, out var item)
                        && item.Equipped).ToArray();
                    // Compare with the real saved-stock Core read from Apply, never
                    // with a fixture clip count or an assumed magazine capacity.
                    Require(owned.Count == 1 && play.Weapons.Count == 1 && equipped.Length == 1
                        && equipped[0].Identity == savedWeapon.Identity
                        && equipped[0].AmmoRemaining == savedWeapon.AmmoRemaining && savedWeapon.AmmoRemaining > 0,
                        "SETUP: equipped Play ammunition must equal the positive saved Core load. "
                            + ArmedPlayRefusal(presenter));
                    var favorites = ((Sr5QuickActionStore)Field(panel, "_quickFavorites")!).Read(frame.Context);
                    Require(!favorites.PrimaryPinned && !favorites.PerceptionPinned,
                        "SETUP: use fresh fixture preferences so the compact equipped action is exercised.");
                    var expectedAmmo = equipped.OrderBy(w => w.Identity.WeaponId == favorites.PrimaryWeaponId ? 0 : 1)
                        .Take(3).ToArray();

                    void CheckOverview()
                    {
                        var overview = IssuedElements(page).Single(e => e.AutomationId == "sr5-local-play-overview");
                        var labels = IssuedElements(overview).OfType<Label>().Where(e => e.AutomationId?.StartsWith(
                            "sr5-local-play-overview-ammo-", StringComparison.Ordinal) == true).ToArray();
                        Require(labels.Length == expectedAmmo.Length && labels.All(l => l.IsVisible)
                            && labels.Select(l => l.Text).SequenceEqual(expectedAmmo.Select(w =>
                                Sr5LocalPlayDisplayText.Loaded(w.DisplayName, w.AmmoRemaining))),
                            "Compact ammunition labels must show Core totals for equipped weapons only.");
                        Require(!IssuedElements(page).Any(e => e.AutomationId is "sr5-local-play-overview-no-ammo"
                            or "sr5-local-play-note"), "Armed compact Play must retain its bounded opening view.");
                    }

                    CheckOverview();
                    var fireActions = frame.Actions.Where(a => a.EventType == SessionPlayEventTypes.WeaponFire)
                        .ToDictionary(a => "sr5-local-play-" + a.Id);
                    // Compact actions are siblings of the overview card in the
                    // real panel, not children of its ammunition label layout.
                    var fireButton = IssuedElements(page).OfType<Button>()
                        .Single(b => b.AutomationId is not null && fireActions.ContainsKey(b.AutomationId));
                    var action = fireActions[fireButton.AutomationId!];
                    var weaponId = Guid.Parse(action.Payload["weaponId"].StringValue!);
                    var selected = expectedAmmo.Single(w => w.Identity.WeaponId == weaponId);
                    Require(fireButton.IsEnabled && selected.AmmoRemaining > 0,
                        "The compact review action must target a loaded equipped weapon from Core.");

                    string State() => JsonSerializer.Serialize(new
                    {
                        Context = presenter.Screen.Frame?.Context,
                        Snapshot = presenter.Screen.Frame?.Snapshot,
                        Persistence = ArmedPlayPersistence(runtime, owner)
                    });
                    string before = State();
                    var filesBefore = CompletionFiles(runtime);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)fireButton).SendClicked()));
                    Progress("ammunition-review-returned");
                    Console.WriteLine("INFO armed-play stage=review; " + ArmedPlayRefusal(presenter));
                    var review = presenter.Screen.AmmunitionReview5706
                        ?? throw new InvalidOperationException("Compact fire tap did not open the existing ammunition review: "
                            + ArmedPlayRefusal(presenter));
                    var requested = review.Request.Events.Single();
                    Require(requested.EventType == SessionPlayEventTypes.WeaponFire
                        && Guid.Parse(requested.Payload["weaponId"].StringValue!) == weaponId
                        && review.Before.Weapons.Single(w => w.WeaponId == weaponId).LoadedRounds == selected.AmmoRemaining,
                        "Compact fire must use the existing Core review for the displayed equipped weapon.");
                    Require(presenter.Screen.Pending is null && presenter.Screen.CommittedActionSnapshot is null
                        && State() == before,
                        "Opening ammunition review must not spend rounds, append operations or change saved bytes.");
                    AssertCompletionFilesUnchanged(runtime, filesBefore);
                    Require(IssuedElements(page).OfType<Button>()
                        .Single(b => b.AutomationId == "sr5-local-play-ammo-confirm").IsEnabled,
                        "The existing reviewed-ammunition confirmation must remain available.");
                    var cancel = IssuedElements(page).OfType<Button>()
                        .Single(b => b.AutomationId == "sr5-local-play-ammo-cancel");
                    Require(cancel.IsEnabled, "The existing ammunition review must remain cancellable.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)cancel).SendClicked()));
                    Progress("ammunition-cancel-returned");
                    Require(presenter.Screen.AmmunitionReview5706 is null && presenter.Screen.Pending is null
                        && presenter.Screen.CommittedActionSnapshot is null && presenter.IsCurrent(frame)
                        && State() == before,
                        "Cancel must return to the same admitted armed state, ledger and exact saved workspace bytes.");
                    AssertCompletionFilesUnchanged(runtime, filesBefore);
                    CheckOverview();
                    Require(IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == fireButton.AutomationId).IsEnabled
                        && !IssuedElements(page).Any(e => e.AutomationId == "sr5-local-play-ammo-confirm"),
                        "Cancel must restore the compact equipped action and close its review.");
                    Console.WriteLine("PASS armed-play code=native-stock-review-cancel-unchanged; managed-maui-only");
                    VerifyArmedPlayStowedFilter(frame, equipment);
                    Require(State() == before, "The isolated stowed filter regression changed live Play state.");
                    AssertCompletionFilesUnchanged(runtime, filesBefore);
                }
                finally { panel?.Disappear(); }
            });
            Require(account.Requests == 0, "Synthetic armed Play must not make account provider requests.");
            Progress("complete");
        }));
    }

    // Independent presentation-only regression: the native stock fixture owns
    // one equipped gun. These detached inventory variants are never installed
    // in the runtime, sent to Core, or used to admit an ammunition review.
    private static void VerifyArmedPlayStowedFilter(Sr5LocalPlayFrame frame, CharacterWeaponsSection equipment)
    {
        var weapon = equipment.Weapons.Single();
        Guid id = Guid.Parse(weapon.Guid);
        var stowed = new CharacterWeaponsSection(1, [weapon with { Equipped = false }]);
        var source = new Sr5QuickActionsSource(frame, stowed);
        Require(weapon.Equipped && source.EquippedWeapons.Count == 0
            && source.EquippedAmmunition(id).Count == 0 && source.EquippedAmmunition(null).Count == 0,
            "Stowed inventory must not expose ammunition even when selected as primary.");
        Require(new Sr5QuickActionsSource(frame, null).EquippedAmmunition(id).Count == 0
            && new Sr5QuickActionsSource(frame, new(2, [weapon, weapon with { Equipped = false }]))
                .EquippedAmmunition(id).Count == 0,
            "Missing equipment or duplicate inventory identity must not expose ammunition.");
        Require(new Sr5QuickActionsSource(frame, equipment).EquippedAmmunition(id).Single().Identity.WeaponId == id
            && equipment.Weapons.Single().Equipped,
            "Detached stowed filter cases must preserve the real equipped observation.");
        Console.WriteLine("PASS armed-play code=stowed-missing-duplicate-filter; presentation-only");
    }

    // Entry: --local-play-armed-import-refusal <content-root> <synthetic-before-run-play.chum5>
    // Use only the synthetic import. A file cannot prove native finalization.
    public static async Task RunArmedPlayImportRefusalAsync(string contentRoot, string syntheticRunnerXml)
    {
        VerifyArmedPlayDiagnosticCodes();
        using var ui = new IssuedPageUiContext();
        await RunArmedPlaySafelyAsync(() => ui.RunAsync(async () =>
        {
            using var application = new LoadedDroneApplication();
            ProductionApplicationResources.Apply(Application.Current!);
            using var account = new ActualAccountFixture();
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                durablePlay: true, beforeRunGear: true,
                accountService: account.Account, linkedOwners: account.Owner);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
            await runtime.LoadRunnerAsync(syntheticRunnerXml);
            await runtime.Coordinator.SwitchWorkspaceAsync(
                runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            Require(runtime.Coordinator.State.Profile?.Created == true && !runtime.Coordinator.State.IsDirty
                && runtime.Coordinator.State.ContentRevision == runtime.Coordinator.State.SavedRevision,
                "SETUP: import refusal requires a clean saved synthetic Career import.");
            var owner = account.Owner.Capture();
            string before = ArmedPlayPersistence(runtime, owner);
            var page = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.Playtime);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var panel = (Sr5LocalPlayPanel)typeof(Sr5TableWizardPage).GetField("_durablePlay", flags)!.GetValue(page)!;
            try
            {
                await panel.AppearAsync(CancellationToken.None, offerEarlyEdgeReview: false);
                var presenter = (Sr5LocalPlayPresenter?)typeof(Sr5LocalPlayPanel).GetField("_presenter", flags)!.GetValue(panel)
                    ?? throw new InvalidOperationException("SETUP: import refusal presenter unavailable.");
                Console.WriteLine("INFO armed-play stage=import-refusal; " + ArmedPlayRefusal(presenter));
                Require(presenter.Screen.ProjectionFailure is { Kind: Sr5LocalPlayProjectionFailureKind.Conflict,
                        Code: "session-initial-native-finalization-required" }
                    && presenter.Screen.Frame is null && presenter.Screen.Pending is null
                    && presenter.Screen.AmmunitionReview5706 is null && presenter.Screen.CommittedActionSnapshot is null,
                    "Synthetic import must fail the native finalization guard. " + ArmedPlayRefusal(presenter));
                Require(account.Owner.Capture() == owner && ArmedPlayPersistence(runtime, owner) == before
                    && account.Requests == 0,
                    "Import refusal must preserve saved workspace bytes and ledger operations without provider requests.");
                Console.WriteLine("PASS armed-play code=session-initial-native-finalization-required; synthetic-import-refused");
            }
            finally { panel.Disappear(); }
        }));
    }

    private static async Task RunArmedPlaySafelyAsync(Func<Task> run)
    {
        try { await run(); }
        catch (Exception error)
        {
            // Shared fixture helpers can include source or receipt bodies in a
            // failure. Preserve failure, but never forward that message or inner
            // exception through this entry. Stages/Core codes are logged above.
            string code = error switch
            {
                IssuedPageUnjoinedException => "page-callback-unjoined",
                OperationCanceledException => "canceled",
                TimeoutException => "timeout",
                TargetParameterCountException => "fixture-parameter-count",
                MissingMethodException => "fixture-signature",
                TargetInvocationException => "fixture-invocation",
                NullReferenceException => "fixture-reference",
                InvalidOperationException when error.Message.StartsWith("Fresh live original read outside planning failed", StringComparison.Ordinal) => "original-read-changed",
                InvalidOperationException when error.Message.StartsWith("Completion changed saved files", StringComparison.Ordinal) => "planning-files-changed",
                InvalidOperationException when error.Message.StartsWith("Planning observation or owner lease", StringComparison.Ordinal) => "planning-lease",
                InvalidOperationException when error.Message.StartsWith("No service for type", StringComparison.Ordinal) => "fixture-service-missing",
                InvalidOperationException when error.Message.StartsWith("SETUP", StringComparison.Ordinal) => "fixture-prerequisite",
                InvalidOperationException => "fixture-state-or-assertion",
                _ => "setup-or-assertion-failed"
            };
            throw new InvalidOperationException("armed-play code=" + code);
        }
    }

    private static string ArmedPlayPersistence(NativeRewardRuntime runtime, OwnerContextStamp owner)
    {
        string workspace = runtime.Coordinator.State.WorkspaceId!.Value.Value;
        var ledger = runtime.Services.GetRequiredService<FileSessionLedgerStore>();
        return JsonSerializer.Serialize(new
        {
            Operations = ledger.Inspect(owner.Owner, workspace, r => r?.ReadOperations().ToArray() ?? []),
            WorkspaceBytes = Directory.EnumerateFiles(Path.Combine(runtime.StateDirectory, "workspaces"),
                "*.json", SearchOption.AllDirectories).Order().ToDictionary(
                    p => Path.GetRelativePath(runtime.StateDirectory, p),
                    p => Convert.ToHexString(File.ReadAllBytes(p)))
        });
    }

    // Only structured Core codes cross this diagnostic boundary. Never print a
    // screen message, exception, runner XML, owner, path or request/receipt body.
    private static string ArmedPlayDiagnosticCode(string? code) =>
        code is { Length: > 0 and <= 96 } && code[0] is >= 'a' and <= 'z'
            && code.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
            && !Guid.TryParse(code, out _)
            ? code : "unavailable";

    private static string ArmedPlayRefusal(Sr5LocalPlayPresenter presenter)
    {
        var load = presenter.Screen.LoadFailure;
        string code = load is null ? "none" : $"{load.Stage}/{load.Error}";
        string projection = ArmedPlayDiagnosticCode(presenter.Screen.ProjectionFailure?.Code);
        string diagnostics = string.Join(",", (presenter.Screen.Frame?.Snapshot.Play?.Diagnostics ?? [])
            .Select(d => ArmedPlayDiagnosticCode(d.Code)).Distinct().Order().Take(12));
        return $"load-code={code}; projection-code={projection}; capability-codes=[{diagnostics}].";
    }

    private static void VerifyArmedPlayDiagnosticCodes()
    {
        const string counters = "session-initial-condition-counters-missing";
        Require(ArmedPlayDiagnosticCode(counters) == counters
            && ArmedPlayDiagnosticCode("session-initial-native-finalization-required") == "session-initial-native-finalization-required"
            && ArmedPlayDiagnosticCode("weapon-clip-unavailable") == "weapon-clip-unavailable",
            "Structured initial-condition and ammunition refusal codes must remain actionable.");
        foreach (string? unsafeCode in new string?[]
            { null, "", "/private/runner.chum5", "owner@example.invalid", "runner\nsecret", "<character/>",
                "6a20a001-9b26-4d27-8a20-000000000001", "aa20a001-9b26-4d27-8a20-000000000001",
                new string('a', 97) })
            Require(ArmedPlayDiagnosticCode(unsafeCode) == "unavailable",
                "Armed Play diagnostics must omit missing, unbounded and non-code values.");
    }
}
