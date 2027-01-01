using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Session;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

await Checks.Run();

internal static partial class Checks
{
    private static readonly Guid Skill = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid Sword = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid Club = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid Pistol = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    private static int _passed;
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); _passed++; }
    private static Sr5LocalPlayContext Context(string runner = "runner-a", string runtime = "offline-amended-runtime")
        => new(new(new OwnerScope("owner-a"), "owner-authority", 4), runner, 8, runtime, 12, 3, true);
    private static Sr5LocalPlayFrame Frame(Sr5LocalPlayContext context, int? perception = 7, int? sword = 9,
        string? blocked = null)
    {
        var derived = new CharacterSheetDerivedSection([new("INT", 5)],
            [new(Skill.ToString("D"), "Perception", "INT", 4, perception, null)], null, null, null, null, null, null, blocked)
        {
            AuthorityDigest = "source-authority",
            Condition = new(10, 10, 3, 0, 0, -2, 5, 5, 0),
            MeleeWeaponTests = [new(Sword, "Sword", "Blades", null, 0, 11, sword, null), new(Club, "Club", "Clubs", null, 0, 7, 5, null)]
        };
        var version = new CharacterVersionReference(context.CharacterId, context.Revision.ToString(), "sr5", context.RuntimeFingerprint);
        var snapshot = new SessionOverlaySnapshot("local-overlay", version, [], [], [], [], new("local", 0, null))
        {
            Play = new("last-operation", "cursor-2", derived, null, [], [], [])
        };
        return new(context, snapshot);
    }
    private static CharacterWeaponSummary Weapon(Guid id, string name, bool equipped = true)
        => new(id.ToString("D"), name, "", "", "", "", "", "", "", "", equipped);
    private static CharacterWeaponsSection Weapons(params CharacterWeaponSummary[] weapons) => new(weapons.Length, weapons);
    private static Sr5QuickActionFavorites Pins(Guid? primary = null) => new(1, Skill.ToString("D"), true, primary ?? Sword, true);
    private static Sr5QuickActionsSource Source(Sr5LocalPlayFrame? frame = null, CharacterWeaponsSection? weapons = null)
        => new(frame ?? Frame(Context()), weapons ?? Weapons(Weapon(Sword, "Sword"), Weapon(Club, "Club"), Weapon(Pistol, "Pistol")));

    internal static async Task Run()
    {
        Persistence();
        IdentityAndAvailability();
        await StaleAndDoubleTap();
        await ReaderFences();
        await RetainedWeaponReads();
        await PerceptionWithoutEquipment();
        await DeferredFavorites();
        await EquipmentRecoveryAndRefresh();
        await EquippedAmmunition();
        await RollEquipmentCoherence();
        await ProductPanel();
        await ExplanationDetails();
        await ExplanationFrameFences();
        RangedAvailability();
        await RangedProductPanel();
        await RangedStalePanels();
        RangedLocalization();
        Localization();
        Routes();
        Console.WriteLine($"PASS: {_passed} focused assertions; actual favorites renderer, store, resolver, roll gate, coordinator reader and shared dice session; canonical Core DTOs and scorer.");
    }

    private static void Persistence()
    {
        Dictionary<string, string> disk = [];
        Sr5QuickActionStore Open() => new(key => disk.GetValueOrDefault(key), (key, value) => disk[key] = value);
        var a = Context(); var b = Context("runner-b");
        Check(Open().CanOpenWithInitialEdge(a), "a new runner can read injuries without all Play projections");
        Check(!Open().CanOpenWithInitialEdge(a with { CleanSaved = false }), "dirty saves need ordinary admission");
        Check(Open().Write(a, Pins() with { PerceptionPinned = false, PrimaryPinned = false }, () => true)
            && Open().CanOpenWithInitialEdge(a), "remembered but unpinned identities are not favorites");
        Check(Open().Write(a, Pins() with { PrimaryPinned = false }, () => true)
            && !Open().CanOpenWithInitialEdge(a), "Perception alone needs the current pool");
        Check(Open().Write(a, Pins(), () => true), "pin runner A");
        Check(!Open().CanOpenWithInitialEdge(a) && Open().CanOpenWithInitialEdge(b),
            "a favorite requires full Play on its own runner only");
        Check(Open().CanOpenWithInitialEdge(a with { Owner = a.Owner with { Owner = new("owner-b") } }),
            "opening decisions must not follow a runner ID between accounts");
        Check(Open().Read(b) == new Sr5QuickActionFavorites(), "runner B does not inherit A pins");
        Open().Write(b, Pins(Club) with { PerceptionPinned = false }, () => true);
        Check(!Open().CanOpenWithInitialEdge(b), "a pinned weapon alone needs the current projection");
        Check(Open().Read(a).PrimaryWeaponId == Sword && Open().Read(b).PrimaryWeaponId == Club, "reopen preserves exact runner choices");
        Check(Open().Read(a with { Owner = a.Owner with { TransitionRevision = 7 }, Revision = 20, Appearance = 9 }) == Pins(), "preference identities survive reopening, revisions and owner transitions");
        Check(Open().Read(a with { Owner = a.Owner with { Owner = new("owner-b") } }) == new Sr5QuickActionFavorites(), "another owner cannot inherit pins");
        Check(!Open().Write(a, Pins(Club), () => false) && Open().Read(a) == Pins(), "stale preference write blocked");
        Check(disk.Values.All(s => !s.Contains("DicePool") && !s.Contains("RuntimeFingerprint")), "no numeric pool or authority persisted");
        disk[disk.Keys.First()] = "{\"Schema\":7}";
        bool rejected = false; try { Open().Read(a); } catch (InvalidDataException) { rejected = true; }
        Check(rejected, "unknown schema fails closed instead of silently clearing pins");
        Check(!Open().CanOpenWithInitialEdge(a), "unknown schema keeps ordinary error handling visible");
        var inaccessible = new Sr5QuickActionStore(_ => throw new IOException(), (_, _) => throw new Exception());
        Check(!inaccessible.CanOpenWithInitialEdge(a), "unreadable preferences must not hide an error");
    }

    private static void IdentityAndAvailability()
    {
        var source = Source();
        Check(source.Resolve(Sr5QuickActionKind.Perception, Pins()).Pool == 7, "uses Core skill pool without adding wounds again");
        Check(source.Resolve(Sr5QuickActionKind.PrimaryWeapon, Pins()).Pool == 9, "uses exact current melee pool without adding raw/focus/wounds");
        Check(!source.Resolve(Sr5QuickActionKind.PrimaryWeapon, new()).CanRoll, "never select first weapon");
        Check(!Source(weapons: Weapons(Weapon(Sword, "Sword"))).Resolve(Sr5QuickActionKind.PrimaryWeapon, new()).CanRoll, "single weapon still requires deliberate primary");
        var changed = Source(Frame(Context(), sword: 4), Weapons(Weapon(Club, "Sword"), Weapon(Sword, "Renamed sword")));
        Check(changed.Resolve(Sr5QuickActionKind.PrimaryWeapon, Pins()).Pool == 4
            && changed.Resolve(Sr5QuickActionKind.PrimaryWeapon, Pins()).Label == "Renamed sword", "reorder and rename resolve exact identity and current pool");
        Check(changed.Resolve(Sr5QuickActionKind.PrimaryWeapon, Pins(Club)).Pool == 5, "deliberate changed primary uses its own projection");
        Check(!Source(weapons: Weapons(Weapon(Sword, "Sword", false), Weapon(Club, "Club"))).Resolve(Sr5QuickActionKind.PrimaryWeapon, Pins()).CanRoll, "unequipped saved primary never falls back");
        Check(!Source(weapons: Weapons(Weapon(Sword, "one"), Weapon(Sword, "duplicate"))).Resolve(Sr5QuickActionKind.PrimaryWeapon, Pins()).CanRoll, "ambiguous weapon identity blocked");
        Check(!source.Resolve(Sr5QuickActionKind.PrimaryWeapon, Pins(Pistol)).CanRoll, "no guessed ranged pool");
        var missingSkill = Pins() with { PerceptionId = Guid.NewGuid().ToString("D") };
        Check(!source.Resolve(Sr5QuickActionKind.Perception, missingSkill).CanRoll, "removed skill identity is not silently rebound");
        Check(!Source(Frame(Context(), perception: 0)).Resolve(Sr5QuickActionKind.Perception, Pins()).CanRoll, "known zero cannot quick roll");
        Check(Source(Frame(Context(), perception: 0)).Resolve(Sr5QuickActionKind.Perception, Pins()).Pool == 0, "zero distinct from unknown");
        Check(Source(Frame(Context(), perception: null)).Resolve(Sr5QuickActionKind.Perception, Pins()).Pool is null, "unknown stays null");
        Check(!Source(Frame(Context(), perception: 101)).Resolve(Sr5QuickActionKind.Perception, Pins()).CanRoll, "oversize pool needs advanced flow");
        Check(!Source(Frame(Context(), blocked: "rules missing")).Resolve(Sr5QuickActionKind.Perception, Pins()).CanRoll, "unavailable rule environment blocked");
        Check(Source(Frame(Context(), blocked: "rules missing")).Resolve(Sr5QuickActionKind.Perception, Pins()).Pool is null, "unavailable source never advertises a current number");
        var bound = Frame(Context());
        var badVersion = bound.Snapshot.BaseCharacterVersion with { RuntimeFingerprint = "obsolete-amend" };
        Check(!Source(bound with { Snapshot = bound.Snapshot with { BaseCharacterVersion = badVersion } }).Resolve(Sr5QuickActionKind.Perception, Pins()).CanRoll, "snapshot binding must match original runtime");
        var noAuthority = bound.Snapshot.Play! with { Derived = bound.Snapshot.Play!.Derived with { AuthorityDigest = null } };
        Check(Source(bound with { Snapshot = bound.Snapshot with { Play = noAuthority } }).Resolve(Sr5QuickActionKind.Perception, Pins()).Pool is null, "Core refuses missing source digest");
        var opaqueSkill = bound.Snapshot.Play!.Derived.Skills[0] with { Guid = "stable-source-skill-instance" };
        var opaquePlay = bound.Snapshot.Play with { Derived = bound.Snapshot.Play.Derived with { Skills = [opaqueSkill] } };
        Check(Source(bound with { Snapshot = bound.Snapshot with { Play = opaquePlay } }).Resolve(Sr5QuickActionKind.Perception,
            Pins() with { PerceptionId = opaqueSkill.Guid }).Pool == 7, "canonical string skill identity remains opaque");
        var asleep = Frame(Context());
        var play = asleep.Snapshot.Play! with { Condition5412 = new("condition", new(10, 10, 0, 10, 0, 3, 3, null, null), "1") };
        Check(!Source(asleep with { Snapshot = asleep.Snapshot with { Play = play } }).Resolve(Sr5QuickActionKind.Perception, Pins()).CanRoll, "unknown condition health cannot authorize acting");
    }

    private static async Task StaleAndDoubleTap()
    {
        var original = Context();
        foreach (var changed in new[]
        {
            original with { CharacterId = "runner-b" }, original with { Revision = 9 },
            original with { RuntimeFingerprint = "new-amend" }, original with { SelectionGeneration = 14 },
            original with { Appearance = 4 }, original with { Owner = original.Owner with { TransitionRevision = 5 } }
        })
        {
            var live = original;
            var gate = new Sr5QuickRollGate(); int calls = 0;
            bool result = await gate.RollAsync(() => live == original, () => { live = changed; return Task.FromResult<Sr5QuickAction?>(Source().Resolve(Sr5QuickActionKind.Perception, Pins())); },
                (_, _) => { calls++; return Task.CompletedTask; });
            Check(!result && calls == 0, "stale async read blocked for " + changed);
        }
        var held = new TaskCompletionSource(); var entered = new TaskCompletionSource();
        var single = new Sr5QuickRollGate(); int rolls = 0;
        Task<bool> Tap() => single.RollAsync(() => true, () => Task.FromResult<Sr5QuickAction?>(Source().Resolve(Sr5QuickActionKind.Perception, Pins())),
            async (_, _) => { rolls++; entered.SetResult(); await held.Task; });
        var first = Tap(); await entered.Task;
        Check(!await Tap() && rolls == 1, "double tap opens exactly one shared roll");
        held.SetResult(); Check(await first && !single.IsBusy, "gate released after shared UI finishes");
    }

    private static (RunnerSessionCoordinator coordinator, LocalWeapons client) Coordinator(Sr5LocalPlayFrame frame,
        IWorkspaceCurrentWeaponsCapability? weapons = null, IOwnerContextAccessor? owners = null)
    {
        var client = new LocalWeapons { Section = Weapons(Weapon(Sword, "Sword"), Weapon(Club, "Club"), Weapon(Pistol, "Pistol")) };
        var coordinator = new RunnerSessionCoordinator(weapons, owners) { Context = frame.Context, FreshFrame = frame, _client = client };
        return (coordinator, client);
    }

    private static async Task ReaderFences()
    {
        var original = Context(); var (coordinator, client) = Coordinator(Frame(original));
        var fresh = await coordinator.ReadQuickActionsAsync(original, () => true, CancellationToken.None);
        Check(fresh is not null && client.LastOwner == original.Owner && client.LastWorkspace.Value == original.CharacterId, "reads retain original owner and workspace offline");
        coordinator.FreshFrame = Frame(original, perception: 3);
        fresh = await coordinator.ReadQuickActionsAsync(original, () => true, CancellationToken.None);
        Check(fresh!.Resolve(Sr5QuickActionKind.Perception, Pins()).Pool == 3, "offline amended projection supplies current pool");
        client.OnRead = () => coordinator.RevisionRead++;
        Check(await coordinator.ReadQuickActionWeaponsAsync(original, () => true, CancellationToken.None) is null, "before/after saved revision mismatch blocks equipment");
        client.OnRead = () => coordinator.Context = original with { Appearance = 5 };
        Check(await coordinator.ReadQuickActionsAsync(original, () => true, CancellationToken.None) is null, "reopened runner blocks read completion");
        coordinator.Context = original; client.OnRead = null; coordinator.RuntimeCurrent = false;
        Check(await coordinator.ReadQuickActionsAsync(original, () => true, CancellationToken.None) is null, "final current runtime check blocks old amend");
    }

    private static async Task PerceptionWithoutEquipment()
    {
        Preferences.Default.Data.Clear();
        Sr5QuickDiceRollView.Calls = 0;
        var frame = Frame(Context());
        var (coordinator, client) = Coordinator(frame);
        var panel = new Sr5LocalPlayPanel(coordinator);
        int reads = 0, projections = 0;
        client.OnRead = () => { reads++; throw new IOException("Synthetic equipment failure"); };
        await panel.Open(frame);
        panel.Button("sr5-quick-perception-pin").Tap();
        await panel.Open(frame);
        const string id = "sr5-quick-perception-roll";
        var held = new TaskCompletionSource();
        coordinator.FreshFrame = Frame(frame.Context, perception: 4);
        coordinator.BeforeProjection = () => { projections++; return held.Task; };
        var button = panel.Button(id);
        button.Tap();
        button.Tap();
        bool busy = !button.IsEnabled && button.Text == Sr5QuickActionsText.Text("Checking dice pool…")
            && button.Description == button.Text && projections == 1;
        string initial = button.Text;
        for (int i = 0; i < 150 && button.Description == initial; i++) await Task.Delay(100);
        button.Tap();
        Check(button.Text != initial && button.Description == button.Text && button.Text.EndsWith(" s", StringComparison.Ordinal)
            && !button.IsEnabled && projections == 1 && Sr5QuickDiceRollView.Calls == 0,
            "A slow roll reports elapsed time without repeating the read or rolling before admission.");
        held.SetResult();
        await Wait(() => panel.Button(id) != button);
        Check(reads == 0 && projections == 2 && Sr5QuickDiceRollView.Calls == 1 && Sr5QuickDiceRollView.Pool == 4,
            "Perception alone uses the freshly confirmed pool once even if equipment cannot load.");
        Check(busy && panel.Button(id).IsEnabled, "The roll has immediate accessible feedback and becomes available again.");

        coordinator.BeforeProjection = () =>
        {
            if (++projections == 4) coordinator.FreshFrame = Frame(frame.Context, perception: 6);
            return Task.CompletedTask;
        };
        button = panel.Button(id);
        button.Tap();
        await Wait(() => panel.Button(id) != button);
        Check(projections == 4 && reads == 0 && Sr5QuickDiceRollView.Calls == 1,
            "A different live pool on the confirmation read blocks Perception.");
        coordinator.BeforeProjection = null;
        coordinator.RuntimeCurrent = false;
        button = panel.Button(id);
        button.Tap();
        await Wait(() => panel.Button(id) != button);
        Check(reads == 0 && Sr5QuickDiceRollView.Calls == 1, "The final amended rules check still blocks a stale roll.");

        coordinator.RuntimeCurrent = true;
        var delayed = new TaskCompletionSource();
        coordinator.BeforeProjection = () => delayed.Task;
        panel.Button(id).Tap();
        var pendingToken = coordinator.LastProjectionToken;
        panel.Leave();
        Check(pendingToken.IsCancellationRequested, "Leaving Play cancels the outstanding dice pool read.");
        var next = Frame(frame.Context with { Appearance = 9 });
        coordinator.FreshFrame = next;
        await panel.Open(next);
        var replacement = panel.Button(id);
        Check(!replacement.IsEnabled, "An old read must release the roll gate before another tap can be admitted.");
        delayed.SetResult();
        await Wait(() => replacement.IsEnabled);
        Check(Sr5QuickDiceRollView.Calls == 1 && reads == 0 && panel.Button(id) == replacement,
            "The old read cannot roll, publish its result or strand the next view's button.");
        coordinator.BeforeProjection = null;
        replacement.Tap();
        await Wait(() => panel.Button(id) != replacement);
        Check(Sr5QuickDiceRollView.Calls == 2 && Sr5QuickDiceRollView.Pool == 7, "A new tap on the reopened view works.");
    }

    private static async Task EquippedAmmunition()
    {
        Preferences.Default.Data.Clear();
        var original = Frame(Context());
        var frame = original with { Snapshot = original.Snapshot with
        {
            Play = original.Snapshot.Play! with { Weapons =
            [
                new(new(Sword, 1, Guid.Empty), "Stowed", 12, null, [], null, "one"),
                new(new(Club, 1, Guid.Empty), "Backup", 0, null, [], null, "two"),
                new(new(Pistol, 1, Guid.Empty), "Primary", 5, null, [], null, "three")
            ] }
        } };
        var (coordinator, client) = Coordinator(frame);
        client.Section = Weapons(Weapon(Sword, "Stowed", false), Weapon(Pistol, "Primary"), Weapon(Club, "Backup"));
        int reads = 0;
        client.OnRead = () => ++reads;
        var panel = new Sr5LocalPlayPanel(coordinator);
        await panel.Open(frame);
        Check(reads == 0, "Opening the ammunition overview does not request equipment.");
        await panel.ShowEquipment();
        Check(reads == 1, "One explicit equipment request loads ammunition even without a favorite.");
        var ammo = Source(frame, client.Section).EquippedAmmunition(Pistol);
        Check(ammo.Select(w => w.AmmoRemaining).SequenceEqual([5, 0]),
            "Only equipped totals, including zero, with primary first.");
        Check(new Sr5QuickActionsSource(frame, null).EquippedAmmunition(Pistol).Count == 0
            && Source(frame, Weapons(Weapon(Pistol, "A"), Weapon(Pistol, "B")))
                .EquippedAmmunition(Pistol).Count == 0,
            "Missing equipment or duplicate identities cannot publish ammunition.");
    }

    private static async Task RollEquipmentCoherence()
    {
        foreach (var change in new[] { "removed", "empty", "refused", "throw", "live", "perception" })
        {
            Preferences.Default.Data.Clear();
            var original = Frame(Context());
            var frame = original with { Snapshot = original.Snapshot with
            {
                Play = original.Snapshot.Play! with { Weapons =
                [
                    new(new(Sword, 1, Guid.Empty), "Sword", 4, null, [], null, "one"),
                    new(new(Club, 1, Guid.Empty), "Club", 3, null, [], null, "two")
                ] }
            } };
            var (coordinator, client) = Coordinator(frame);
            var store = new Sr5QuickActionStore(key => Preferences.Default.Get<string?>(key, null),
                (key, value) => Preferences.Default.Set(key, value));
            var pins = Pins(Club) with { PrimaryPinned = change != "perception" };
            Check(store.Write(frame.Context, pins, () => true), "Seed exact roll favorites.");
            var panel = new Sr5LocalPlayPanel(coordinator);
            await panel.Open(frame);
            await panel.ShowEquipment();
            Guid[] VisibleWeapons() => new Sr5QuickActionsSource(frame, panel.OverviewWeapons)
                .EquippedAmmunition(Club).Select(item => item.Identity.WeaponId).ToArray();
            Check(VisibleWeapons().SequenceEqual([Club, Sword]), "SETUP: both weapons are in the overview.");
            int reads = 0, rolls = Sr5QuickDiceRollView.Calls;
            client.OnRead = () =>
            {
                reads++;
                if (change == "throw") throw new IOException("Controlled equipment refusal");
            };
            // Use a distinct snapshot object even when the live state is unchanged.
            coordinator.FreshFrame = frame with { Snapshot = frame.Snapshot with { } };
            if (change == "removed") client.Section = Weapons(Weapon(Sword, "Sword"));
            if (change == "empty") client.Section = Weapons();
            if (change == "refused") client.Section = null!;
            if (change == "live") coordinator.FreshFrame = Frame(frame.Context, perception: 3);
            var roll = panel.Button(change is "perception" or "live"
                ? "sr5-quick-perception-roll" : "sr5-quick-primary-roll");
            Check(roll.IsEnabled, "SETUP: selected roll must be available.");
            roll.Tap();
            await Wait(() => !panel.Views.Contains(roll));
            Check(store.Read(frame.Context) == pins, "A fresh roll must not rewrite the saved pin.");
            if (change == "perception")
            {
                panel.Button("sr5-quick-manage").Tap();
                Check(reads == 0 && VisibleWeapons().SequenceEqual([Club, Sword]) && panel.Primary.SelectedIndex == 1
                    && Sr5QuickDiceRollView.Calls == rolls + 1,
                    "Perception without an equipment read keeps a matching overview and picker.");
                continue;
            }
            Check(reads == 1, "A roll must not retry the equipment lookup.");
            if (change == "live")
            {
                Check(!panel.OverviewObserved && VisibleWeapons().Length == 0 && Sr5QuickDiceRollView.Calls == rolls + 1
                    && panel.Label("sr5-quick-perception-pool").Text.Contains("3"),
                    "Fresh Perception can roll but a different Play observation must retire old fire controls.");
                continue;
            }
            Check(Sr5QuickDiceRollView.Calls == rolls, "An unavailable primary must not roll.");
            if (change is "empty" or "removed")
            {
                Check(panel.OverviewObserved && panel.OverviewWeapons is not null
                    && VisibleWeapons().SequenceEqual(change == "empty" ? Array.Empty<Guid>() : new[] { Sword })
                    && !panel.Button("sr5-quick-primary-roll").IsEnabled,
                    "A verified roll inventory must also replace the overview and fire selection.");
            }
            else
                Check(panel.OverviewWeapons is null && VisibleWeapons().Length == 0
                    && !panel.Views.Any(v => v.AutomationId == "sr5-quick-primary-roll"),
                    "A refused roll observation must retire the previous ammunition list without unpinning.");
        }
    }

    private static async Task DeferredFavorites()
    {
        Preferences.Default.Data.Clear();
        var frame = Frame(Context());
        var (coordinator, client) = Coordinator(frame);
        var panel = new Sr5LocalPlayPanel(coordinator);
        int reads = 0;
        client.OnRead = () => reads++;
        await panel.Open(frame);
        Check(reads == 0, "Opening Play without favorites skips the equipment projection.");
        panel.Button("sr5-quick-perception-pin").Tap();
        await panel.Open(frame);
        Check(reads == 0 && panel.Label("sr5-quick-perception-pool").Text.Contains("7"),
            "Perception alone opens with its current pool without an equipment read.");

        var hold = new TaskCompletionSource();
        client.HoldRead = hold.Task;
        var manage = panel.Button("sr5-quick-manage");
        manage.Tap();
        manage.Tap();
        Check(reads == 1 && !panel.Views.Contains(manage)
            && panel.Label("sr5-local-play-progress").Text == Sr5QuickActionsText.Text("Loading equipped weapons…"),
            "Repeated Manage taps start one read and replace the old controls with visible progress.");
        panel.Leave();
        Check(client.LastToken.IsCancellationRequested, "Leaving the panel cancels the equipment read.");
        client.HoldRead = null;
        var next = panel.Open(Frame(Context("runner-b")));
        Check(!next.IsCompleted, "Reopening joins the canceled equipment producer before displaying a successor.");
        hold.SetResult();
        await next;
        Check(reads == 1 && !panel.Views.OfType<Picker>().Any() && Preferences.Default.Data.Count == 1,
            "A late read cannot open the previous runner's picker or write another favorite.");
        await panel.Open(frame);
        client.OnRead = () => { reads++; throw new IOException("Synthetic read failure"); };
        panel.Button("sr5-quick-manage").Tap();
        Check(reads == 2 && panel.Button("sr5-quick-manage").IsEnabled && !panel.Views.OfType<Picker>().Any(),
            "Failed reads allow another explicit attempt without an empty picker.");
        client.OnRead = () => reads++;
        panel.Button("sr5-quick-manage").Tap();
        Check(reads == 3 && panel.Primary.SelectedIndex == -1, "Successful retry does not select an arbitrary item.");
        panel.Primary.SelectedIndex = 1;
        panel.Button("sr5-quick-primary-pin").Tap();
        await panel.Open(frame);
        Check(reads == 3 && panel.Label("sr5-quick-primary-pool").Text == Sr5QuickActionsText.EquipmentHint(false)
            && !panel.Views.Any(v => v.AutomationId == "sr5-quick-primary-roll"),
            "The saved pin waits for equipment without reporting it missing or offering an unverified roll.");
        var perception = panel.Button("sr5-quick-perception-roll");
        int rolls = Sr5QuickDiceRollView.Calls;
        perception.Tap();
        await Wait(() => panel.Button("sr5-quick-perception-roll") != perception);
        Check(reads == 3 && Sr5QuickDiceRollView.Calls == rolls + 1
            && panel.Label("sr5-quick-primary-pool").Text == Sr5QuickActionsText.EquipmentHint(false),
            "An unrelated Perception roll must not force a pinned weapon read.");
        await panel.ShowEquipment();
        Check(reads == 4 && panel.Label("sr5-quick-primary-pool").Text.Contains("Club"),
            "The explicit read resolves the exact saved primary once.");
        panel.Button("sr5-quick-manage").Tap();
        Check(reads == 4 && panel.Primary.SelectedIndex == 1, "Managing reuses only this frame's loaded choices.");
        await panel.Open(frame, pending: new object());
        Check(reads == 4 && panel.Views.Count == 0, "A pending Play action suppresses even a pinned equipment read.");
        await panel.Open(Frame(Context("runner-b")));
        var pickerRequest = panel.Button("sr5-quick-manage");
        client.OnRead = () => { reads++; coordinator.RevisionRead++; };
        pickerRequest.Tap();
        Check(reads == 5 && !panel.Views.OfType<Picker>().Any() && Preferences.Default.Data.Count == 1,
            "A revision change during the read cannot publish choices or save a preference.");
        pickerRequest.Tap();
        Check(reads == 5, "The retired button cannot reopen the selector.");
        client.OnRead = () => reads++;
        client.Section = Weapons();
        panel.Button("sr5-quick-manage").Tap();
        Check(reads == 6 && !panel.Views.OfType<Picker>().Any()
            && panel.Views.OfType<Label>().Any(l => l.Text == Sr5QuickActionsText.Text("No equipped weapons available.")),
            "Empty equipment is explained without an inactive picker.");
    }

    private static async Task EquipmentRecoveryAndRefresh()
    {
        Preferences.Default.Data.Clear();
        var frame = Frame(Context());
        var (coordinator, client) = Coordinator(frame);
        var store = new Sr5QuickActionStore(key => Preferences.Default.Get<string?>(key, null),
            (key, value) => Preferences.Default.Set(key, value));
        Check(store.Write(frame.Context, Pins(Club), () => true),
            "Seed an exact primary pin.");
        var panel = new Sr5LocalPlayPanel(coordinator);
        await panel.Open(frame);
        int reads = 0;
        client.OnRead = () => { reads++; throw new IOException("Synthetic read failure"); };
        await panel.ShowEquipment();
        Check(reads == 1 && panel.Label("sr5-quick-primary-pool").Text == Sr5QuickActionsText.EquipmentHint(true)
            && panel.Button("sr5-quick-primary-pin").IsEnabled && store.Read(frame.Context).PrimaryWeaponId == Club,
            "An unavailable read keeps the pin and offers retry or unpin.");
        client.OnRead = () => reads++;
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        panel.Recover = () => held.Task;
        var pending = panel.ShowEquipment();
        Check(!pending.IsCompleted && reads == 2 && !panel.Views.OfType<Button>().Any(),
            "Equipment cannot publish before the recovery check returns.");
        coordinator.RefreshEquipment();
        held.SetResult();
        await pending;
        Check(panel.Label("sr5-quick-primary-pool").Text == Sr5QuickActionsText.EquipmentHint(false)
            && !panel.Views.Any(v => v.AutomationId == "sr5-quick-primary-roll"),
            "A same-frame workspace refresh invalidates the pending observation.");
        panel.Recover = null;
        await panel.ShowEquipment();
        Check(reads == 3 && panel.Label("sr5-quick-primary-pool").Text.Contains("Club"),
            "A fresh user request recovers the pinned weapon.");
        client.Section = Weapons();
        await panel.ShowEquipment();
        Check(reads == 4 && !panel.Button("sr5-quick-primary-roll").IsEnabled
            && panel.Views.OfType<Label>().Any(l => l.Text == Sr5QuickActionsText.Text(
                "The selected weapon is no longer equipped or available. Choose a primary weapon.")),
            "A successfully loaded inventory can establish that a pinned weapon is missing.");
    }

    private static async Task ProductPanel()
    {
        Preferences.Default.Data.Clear(); Sr5QuickDiceRollView.Calls = 0;
        var original = Context(); var frame = Frame(original); var (coordinator, client) = Coordinator(frame);
        string? explanation = null;
        var panel = new Sr5LocalPlayPanel(coordinator, (_, detail) => { explanation = detail; return Task.CompletedTask; });
        await panel.Open(frame);
        Check(Sr5QuickDiceRollView.Calls == 0 && !panel.Views.OfType<Picker>().Any(), "opening/refresh neither rolls nor selects a first weapon");
        panel.Button("sr5-quick-perception-pin").Tap();
        Check(panel.Label("sr5-quick-perception-pool").Text.Contains("7"), "ordinary panel shows pinned pool");
        panel.Button("sr5-quick-perception-why").Tap();
        Check(explanation?.Contains("-2") == true && explanation.Contains("already included"), "tappable why explains current wound inclusion");
        panel.Button("sr5-quick-manage").Tap();
        panel.Primary.SelectedIndex = 1;
        panel.Button("sr5-quick-primary-pin").Tap();
        Check(panel.Label("sr5-quick-primary-pool").Text.Contains("Club") && panel.Label("sr5-quick-primary-pool").Text.Contains("5"), "user-selected second weapon rendered");
        var reopened = new Sr5LocalPlayPanel(coordinator); await reopened.Open(frame);
        await reopened.ShowEquipment();
        Check(reopened.Label("sr5-quick-primary-pool").Text.Contains("Club"), "product reopen restores exact primary");
        var other = Frame(Context("runner-b")); await reopened.Open(other);
        Check(!reopened.Views.OfType<Button>().Any(v => v.AutomationId == "sr5-quick-primary-roll"), "product runner B has no runner A favorite");
        await reopened.Open(frame);
        var obsolete = reopened.Button("sr5-quick-perception-roll");
        reopened.Render(); obsolete.Tap();
        Check(Sr5QuickDiceRollView.Calls == 0, "retired rendered button cannot roll");
        coordinator.FreshFrame = Frame(original, perception: 3);
        var roll = reopened.Button("sr5-quick-perception-roll");
        roll.Tap(); await Wait(() => Sr5QuickDiceRollView.Calls == 1);
        Check(Sr5QuickDiceRollView.Pool == 3, "one tap uses re-read offline pool, not displayed stale value");
        await Wait(() => reopened.Button("sr5-quick-perception-roll") != roll);
        Check(reopened.Label("sr5-quick-perception-pool").Text.Contains("3"), "fresh pool remains visible after the roll");
        roll.Tap(); Check(Sr5QuickDiceRollView.Calls == 1, "already consumed button cannot reroll");
        var held = new TaskCompletionSource(); Sr5QuickDiceRollView.Wait = () => held.Task;
        var current = reopened.Button("sr5-quick-perception-roll"); current.Tap(); current.Tap();
        await Wait(() => Sr5QuickDiceRollView.Calls == 2);
        Check(Sr5QuickDiceRollView.Calls == 2, "native duplicate callback opens one roll");
        reopened.Leave(); Check(Sr5QuickDiceRollView.Current?.Invoke() == false, "shared UI callback invalidated when leaving");
        held.SetResult(); Sr5QuickDiceRollView.Wait = null;
        await Task.Delay(10);
        var reopenFrame = Frame(original with { Appearance = 10 }); coordinator.FreshFrame = reopenFrame;
        await reopened.Open(reopenFrame); current.Tap();
        Check(Sr5QuickDiceRollView.Calls == 2, "same runner reopened rejects earlier button");
        reopened.Button("sr5-quick-perception-pin").Tap();
        Check(!reopened.Views.OfType<Button>().Any(v => v.AutomationId == "sr5-quick-perception-roll"), "unpin removes quick-roll card");
        Check(reopened.Views.OfType<Button>().All(b => b.MinimumHeightRequest >= 48 && !string.IsNullOrEmpty(b.Description)), "touch target and accessible labels");
    }

    private static async Task Wait(Func<bool> done)
    {
        for (int i = 0; i < 100 && !done(); i++) await Task.Delay(10);
        Check(done(), "bounded async product callback finished");
    }

    private static async Task ExplanationDetails()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new("en");
            var frame = Frame(Context(runtime: "private-amendment-runtime"));
            var play = frame.Snapshot.Play!;
            frame = frame with { Snapshot = frame.Snapshot with
            {
                ActiveEffects = [new("private-effect-id", "Unrelated amendment +6", true)],
                Notes = ["private-note-marker"],
                Play = play with { Derived = play.Derived with
                { Skills = [play.Derived.Skills.Single() with { Specializations = [new("Visual", 2, 9)] }] } }
            } };
            string detail = await Explain(frame);
            Check(detail.Contains("Perception · 7 dice") && detail.Contains("Pool source: Perception.")
                && detail.Contains("Effective skill rating: 4; attribute INT: 5.")
                && detail.Contains("Current wound modifier: -2 (already included)."),
                "Perception explanation names the current skill, effective rating, attribute value and wound contribution");
            Check(detail.Contains("No specialization is applied") && !detail.Contains("Visual")
                && !detail.Contains("Applicable specialization bonus"),
                "learned specializations do not imply applicability or alter ordinary Perception");
            Check(detail.Contains("Amendment attribution is unavailable")
                && !detail.Contains("Unrelated amendment") && !detail.Contains("private-")
                && !detail.Contains("source-authority"),
                "environment presence, annotations, notes and authority identifiers neither prove amendment impact nor leak into help");

            play = frame.Snapshot.Play!;
            var missing = frame with { Snapshot = frame.Snapshot with { Play = play with
            { Derived = play.Derived with
            {
                Attributes = [new("INT", 5), new("INT", 99)],
                Skills = [play.Derived.Skills.Single() with { EffectiveRating = null }],
                Condition = null
            } } } };
            detail = await Explain(missing);
            Check(detail.Contains("Effective skill rating: Unavailable; attribute INT: Unavailable.")
                && detail.Contains("Wound modifier attribution is unavailable")
                && detail.Contains("Sustaining modifier attribution is unavailable")
                && !detail.Contains("modifier: 0"),
                "missing or ambiguous contributions remain unknown rather than guessed zeros or first matches");
            var ai = missing with { Snapshot = missing.Snapshot with { Play = missing.Snapshot.Play! with
            { Derived = missing.Snapshot.Play!.Derived with { AiCondition = new(new(2, 8), null, 0, 3, 0, false, -1) } } } };
            Check((await Explain(ai)).Contains("Current wound modifier: -1 (already included)."),
                "AI wound evidence remains separate from biological condition evidence");

            var melee = frame with { Snapshot = frame.Snapshot with { Play = play with
            {
                MechanicalEffects = new("private-sustaining-authority", [], [], 1, -1),
                Derived = play.Derived with
                {
                    Skills = [.. play.Derived.Skills, new(Guid.NewGuid().ToString("D"), "Blades", "AGI", 99, 99, null)],
                    MeleeWeaponTests = [new(Sword, "Sword", "Blades", Guid.NewGuid(), 2, 11, 8, null)]
                }
            } } };
            detail = await Explain(melee, Sr5QuickActionKind.PrimaryWeapon);
            Check(detail.Contains("Sword · 8 dice") && detail.Contains("Pool source: Blades attack.")
                && detail.Contains("Attack pool before wounds and sustaining: 11 dice (includes weapon focus).")
                && detail.Contains("Weapon focus dice: 2 (already included).")
                && detail.Contains("Current sustaining modifier: -1 (already included)."),
                "melee explains the authoritative attack basis, focus and sustaining without recomputing the total");
            Check(detail.Contains("Skill rating and attribute contributions are unavailable")
                && detail.Contains("Specialization attribution is unavailable") && !detail.Contains("99"),
                "melee skill name alone cannot authorize an attribute, rating or specialization attribution");

            detail = await Explain(Frame(Context(), perception: 0));
            Check(detail.Contains("Perception · 0 dice") && detail.Contains("advanced dice")
                && detail.Contains("Current wound modifier: -2"), "a genuine zero retains both its explanation and roll block");
            var unavailable = frame with { Snapshot = frame.Snapshot with
            { SyncState = frame.Snapshot.SyncState with { RuntimeFingerprintMismatch = true } } };
            detail = await Explain(unavailable);
            Check(detail.Contains("pool unavailable") && detail.Contains("attribution are unavailable until")
                && !detail.Contains("Effective skill rating") && !detail.Contains("already included"),
                "an unavailable action does not present retained skill or wound facts as admitted contributions");

            foreach (var (culture, source, amendments) in new[]
                { ("de", "Poolgrundlage: Wahrnehmung.", "Regeländerungen"), ("es", "Base de la reserva: Percepción.", "enmiendas") })
            {
                CultureInfo.CurrentUICulture = new(culture);
                detail = await Explain(frame);
                Check(detail.Contains(source) && detail.Contains(amendments)
                    && !detail.Contains("attribution is unavailable") && !detail.Contains("{0}"),
                    "rendered explanation localizes source, missing amendment evidence and formatted values in " + culture);
            }
        }
        finally { CultureInfo.CurrentUICulture = originalCulture; }

        async Task<string> Explain(Sr5LocalPlayFrame reviewed, Sr5QuickActionKind kind = Sr5QuickActionKind.Perception)
        {
            Preferences.Default.Data.Clear();
            var store = new Sr5QuickActionStore(key => Preferences.Default.Get<string?>(key, null),
                (key, value) => Preferences.Default.Set(key, value));
            store.Write(reviewed.Context, Pins() with { PrimaryPinned = kind == Sr5QuickActionKind.PrimaryWeapon }, () => true);
            var (coordinator, client) = Coordinator(reviewed);
            int reads = 0;
            client.OnRead = () => reads++;
            coordinator.BeforeProjection = () => { reads++; return Task.CompletedTask; };
            string? detail = null;
            var panel = new Sr5LocalPlayPanel(coordinator, (_, text) => { detail = text; return Task.CompletedTask; });
            await panel.Open(reviewed);
            if (kind == Sr5QuickActionKind.PrimaryWeapon) await panel.ShowEquipment();
            string id = kind == Sr5QuickActionKind.Perception ? "sr5-quick-perception" : "sr5-quick-primary";
            string total = panel.Label(id + "-pool").Text;
            bool canRoll = panel.Button(id + "-roll").IsEnabled;
            string before = JsonSerializer.Serialize(new { coordinator.FreshFrame, client.Section, Preferences.Default.Data });
            int readsBefore = reads, rollsBefore = Sr5QuickDiceRollView.Calls;
            panel.Button(id + "-why").Tap();
            Check(detail is not null && panel.Label(id + "-pool").Text == total
                && panel.Button(id + "-roll").IsEnabled == canRoll && reads == readsBefore
                && Sr5QuickDiceRollView.Calls == rollsBefore
                && before == JsonSerializer.Serialize(new { coordinator.FreshFrame, client.Section, Preferences.Default.Data }),
                "Why is a read of the reviewed frame: no fresh read, roll, preference, condition, ammo or eligibility mutation");
            panel.Leave();
            return detail!;
        }
    }

    private static async Task ExplanationFrameFences()
    {
        Preferences.Default.Data.Clear();
        var frame = Frame(Context()); var (coordinator, _) = Coordinator(frame);
        int shown = 0; string? detail = null;
        var panel = new Sr5LocalPlayPanel(coordinator, (_, text) => { shown++; detail = text; return Task.CompletedTask; });
        await panel.Open(frame);
        panel.Button("sr5-quick-perception-pin").Tap();
        var retired = panel.Button("sr5-quick-perception-why");
        var next = Frame(frame.Context, perception: 6);
        coordinator.FreshFrame = next;
        await panel.Open(next);
        retired.Tap();
        Check(shown == 0, "a retired Why callback cannot explain an earlier frame");
        var current = panel.Button("sr5-quick-perception-why");
        current.Tap();
        Check(shown == 1 && detail?.StartsWith(Sr5QuickActionsText.Format("{0} · {1} dice",
            Sr5QuickActionsText.Text("Perception"), 6)) == true, "current Why keeps the reviewed total");
        coordinator.Context = next.Context with { Owner = next.Context.Owner with { Owner = new("owner-b") } };
        current.Tap();
        Check(shown == 1, "owner change retires even a retained Why callback");
        panel.Leave();
        current.Tap();
        Check(shown == 1, "leaving Play cannot reopen the explanation");
    }

    private static void Localization()
    {
        Check(Sr5QuickActionsText.Text("Perception", new("de")) == "Wahrnehmung", "German action label");
        Check(Sr5QuickActionsText.Text("Perception", new("es")) == "Percepción", "Spanish action label");
        Check(Sr5QuickActionsText.Text("Perception", new("en")) == "Perception", "English action label");
        foreach (var (culture, label, progress) in new[]
        {
            ("en-GB", "Show equipped weapons", "Loading equipped weapons…"),
            ("de-AT", "Ausgerüstete Waffen anzeigen", "Ausgerüstete Waffen werden geladen…"),
            ("es-MX", "Mostrar armas equipadas", "Cargando armas equipadas…")
        })
        {
            string Localize(string key) => Sr5QuickActionsText.Text(key, new(culture));
            Check(Localize("Show equipped weapons") == label, culture + " equipment button");
            Check(Localize("Loading equipped weapons…") == progress, culture + " equipment progress");
            foreach (string hint in new[] { "Equipment could not be loaded. Tap Show equipped weapons to try again.",
                "Equipped weapons have not been loaded. Tap Show equipped weapons." })
            {
                Check(Localize(hint).Contains(label, StringComparison.Ordinal), culture + " hint names the displayed button");
            }
        }
        foreach (var source in new[] { "Favorites", "Choose primary weapon", "Why {0}?", "Pin {0}", "Unpin {0}",
            "Loading equipment…", "Checking dice pool…", "Checking dice pool… {0} s", "Equipment could not be loaded. Try again.", "No equipped weapons available.",
            "The current pool is unknown.", "The current pool is zero. Use the advanced dice and Edge flow.",
            "A current attack pool is unavailable for this weapon.", "The runner or rules changed. Reload Play before rolling." })
            foreach (var culture in new[] { "de", "es" })
                Check(Sr5QuickActionsText.Text(source, new(culture)) != source, "localized " + culture + " " + source);
    }

    private static void Routes()
    {
        string? root = Environment.GetEnvironmentVariable("CHUMMER_QUICK_ACTION_REPO");
        if (root is null) throw new Exception("Set CHUMMER_QUICK_ACTION_REPO to verify the actual ordinary routes.");
        string Read(string file) => File.ReadAllText(Path.Combine(root, "src/Chummer.Android/Native", file));
        Check(Read("PhoneShellPages.cs").Contains("Sr5TableWizardLane.Playtime") && Read("Sr5CareerWizardPage.cs").Contains("new Sr5TableWizardPage(Coordinator, Sr5TableWizardLane.Playtime)"), "ordinary Table and Career enter actual wizard");
        var panel = Read("Sr5LocalPlayPanel.cs");
        Check(Read("Sr5TableWizardPage.cs").Contains("AppearAsync(cancellationToken, ShowPlayOpeningStage)")
            && panel.Contains("_quickFavorites.CanOpenWithInitialEdge(initialContext)")
            && panel.Contains("RenderQuickActions(presenter);"), "ordinary Play keeps full projection for favorites");
        Check(panel.Contains("await coordinator.ReadInitialPlayEdgeAsync(initialContext, ct)")
            && Read("Sr5LocalPlayPanel.InitialEdge.cs").Contains("openAllActions: true"),
            "the initial view uses Core and exposes full Play through the existing action");
        Check(Read("Sr5LocalPlayPanel.QuickActions.cs").Contains("Sr5QuickDiceRollView.ShowAsync"), "actual panel uses sibling shared UI entry point");
    }
}

internal sealed class LocalWeapons : IOwnerBoundWorkspaceProjectionClient, IOwnerBoundWorkspaceDisplayObservationClient
{
    public CharacterWeaponsSection Section = null!;
    public Action? OnRead;
    public Task? HoldRead;
    public CancellationToken LastToken;
    public OwnerContextStamp LastOwner;
    public CharacterWorkspaceId LastWorkspace;
    public async Task<JsonNode> GetSectionAsync(OwnerContextStamp owner, CharacterWorkspaceId id, string section, CancellationToken token)
    {
        if (section != "weapons") throw new Exception("Unexpected section read");
        LastOwner = owner; LastWorkspace = id; LastToken = token; OnRead?.Invoke();
        if (HoldRead is { } held) await held;
        return JsonSerializer.SerializeToNode(Section, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }
    public Task<T> ObserveWorkspaceDisplayAsync<T>(OwnerContextStamp owner, CharacterWorkspaceId id, Func<CancellationToken, Task<T>> project, CancellationToken token) => project(token);
}
