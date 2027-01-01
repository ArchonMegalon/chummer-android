using System.Globalization;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

internal static partial class Checks
{
    private static readonly Guid Pistols = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");
    private static readonly string Digest = "sha256:" + new string('a', 64);
    // Controlled authoritative projection facts exercise the production Core table
    // projection and Android input route. This is not a native character-creation receipt.
    private static Sr5LocalPlayFrame RangedFrame(Sr5LocalPlayContext? context = null)
    {
        var frame = Frame(context ?? Context());
        var play = frame.Snapshot.Play!;
        var skill = new CharacterSheetSkillValue(Pistols.ToString("D"), "Pistols", "LOG", 4, 7, null)
        {
            Specializations = [new("Semi-Automatics", 2, 9), new("Other", 2, 9)]
        };
        var ranged = new CharacterRangedWeaponTest(Pistol, Guid.Parse("ffffffff-0000-0000-0000-000000000001"),
            "Colt America L36", Digest, skill.Guid, skill.Name, skill.Attribute, 10, -2, -1,
            ["SS", "SA", "BF"], ["Semi-Automatics", "Unlearned"],
            new("amended light pistol", Digest, Digest, Digest, Digest, Digest, 0,
                [new("short", 35, 0), new("medium", 70, -1), new("long", 140, -3), new("extreme", 280, -6)]), null)
        { SkillSourceId = Guid.NewGuid().ToString("D"), SkillSourceDigest = Digest, LoadoutAuthorityDigest = Digest };
        return frame with { Snapshot = frame.Snapshot with { Play = play with
        { Derived = play.Derived with { Skills = [.. play.Derived.Skills, skill], RangedWeaponTests = [ranged] } } } };
    }

    private static Sr5LocalPlayFrame ChangeRanged(Sr5LocalPlayFrame frame, Func<CharacterRangedWeaponTest, CharacterRangedWeaponTest> change)
    {
        var play = frame.Snapshot.Play!;
        return frame with { Snapshot = frame.Snapshot with { Play = play with
        { Derived = play.Derived with { RangedWeaponTests = [change(play.Derived.RangedWeaponTests!.Single())] } } } };
    }

    private static Sr5LocalPlayFrame WithPistolsPool(Sr5LocalPlayFrame frame, int pool)
    {
        var play = frame.Snapshot.Play!;
        return frame with { Snapshot = frame.Snapshot with { Play = play with { Derived = play.Derived with
        { Skills = play.Derived.Skills.Select(s => s.Guid == Pistols.ToString("D") ? s with { DicePool = pool } : s).ToArray() } } } };
    }

    private static void RangedAvailability()
    {
        var frame = RangedFrame();
        var source = Source(frame);
        var pins = Pins(Pistol);
        var choice = new CharacterSr5RangedAttackChoice("SA", "medium", "Semi-Automatics", true, true, true);
        var options = source.RangedOptions(pins)!;
        Check(options.FireModes.SequenceEqual(["SS", "SA"]) && options.Ranges.Count == 4,
            "only Core-admitted modes and source-backed bands are offered");
        Check(options.Specializations.SequenceEqual(["", "Semi-Automatics"]) && options.Ranges[1].MaximumMeters == 70,
            "only learned applicable specialization and amended range evidence offered");
        var action = source.Resolve(Sr5QuickActionKind.PrimaryWeapon, pins, choice);
        Check(action is { CanRoll: true, Pool: 8, Skill.Attribute: "LOG", RangeBand.Modifier: -1, Specialization.Bonus: 2 },
            "Core includes current signed basis, wounds, sustaining, selected specialization and range exactly once");
        Check(!source.Resolve(Sr5QuickActionKind.PrimaryWeapon, pins).CanRoll, "no default ranged context");
        foreach (var unsupported in new[] { choice with { FireMode = "BF" }, choice with { RangeBand = "outside" },
            choice with { Specialization = "Other" }, choice with { Specialization = null },
            choice with { NoPriorRecoil = false }, choice with { NoAmmunitionTestModifiers = false },
            choice with { NoOtherSituationalModifiers = false } })
            Check(source.Resolve(Sr5QuickActionKind.PrimaryWeapon, pins, unsupported).Pool is null, "unsupported input has no guessed pool");
        foreach (var unavailable in new[] { ChangeRanged(frame, w => w with { Range = null }),
            ChangeRanged(frame, w => w with { UnavailableReason = "unsupported current weapon effects" }),
            ChangeRanged(frame, w => w with { FireModes = ["BF"] }),
            ChangeRanged(frame, w => w with { SkillSourceDigest = null }) })
            Check(Source(unavailable).RangedOptions(pins) is null && !Source(unavailable).Resolve(Sr5QuickActionKind.PrimaryWeapon, pins, choice).CanRoll,
                "unavailable runtime facts produce no inputs or invented total");
        var edition = frame with { Snapshot = frame.Snapshot with
        { BaseCharacterVersion = frame.Snapshot.BaseCharacterVersion with { RulesetId = "sr6" } } };
        Check(Source(edition).RangedOptions(pins) is null && !Source(edition).Resolve(Sr5QuickActionKind.PrimaryWeapon, pins, choice).CanRoll,
            "ranged favorites refuse SR6");
        Check(!Source(frame, Weapons(Weapon(Pistol, "equipped"), Weapon(Pistol, "duplicate", false)))
            .Resolve(Sr5QuickActionKind.PrimaryWeapon, pins, choice).CanRoll, "duplicate owned GUID is ambiguous even if one is unequipped");
        var zero = ChangeRanged(frame, w => w with { UnpenalizedDicePool = 0 });
        var zeroPlay = zero.Snapshot.Play!;
        zero = zero with { Snapshot = zero.Snapshot with { Play = zeroPlay with { Derived = zeroPlay.Derived with
        { Skills = zeroPlay.Derived.Skills.Select(s => s.Guid == Pistols.ToString("D") ? s with { DicePool = 0 } : s).ToArray() } } } };
        Check(Source(zero).Resolve(Sr5QuickActionKind.PrimaryWeapon, pins, choice).Pool == 0
            && !Source(zero).Resolve(Sr5QuickActionKind.PrimaryWeapon, pins, choice).CanRoll, "proven zero is preserved");
    }

    private static void FillShot(Sr5LocalPlayPanel panel)
    {
        panel.Picker("sr5-quick-ranged-mode").SelectedIndex = 1;
        panel.Picker("sr5-quick-ranged-range").SelectedIndex = 0;
        panel.Picker("sr5-quick-ranged-specialization").SelectedIndex = 0;
        panel.CheckBox("sr5-quick-ranged-recoil").IsChecked = true;
        panel.CheckBox("sr5-quick-ranged-ammunition").IsChecked = true;
        panel.CheckBox("sr5-quick-ranged-situation").IsChecked = true;
    }

    private static async Task RangedProductPanel()
    {
        Preferences.Default.Data.Clear();
        Sr5QuickDiceRollView.Calls = 0;
        var frame = RangedFrame();
        // General frame modifiers are deliberately different: the explanation
        // must prefer the reviewed ranged action's own authoritative terms.
        frame = frame with { Snapshot = frame.Snapshot with { Play = frame.Snapshot.Play! with
        {
            Derived = frame.Snapshot.Play!.Derived with
            { Condition = frame.Snapshot.Play!.Derived.Condition! with { WoundModifier = -9 } },
            MechanicalEffects = new("private-general-effect-authority", [], [], 4, -8)
        } } };
        var (coordinator, client) = Coordinator(frame);
        string? explanation = null;
        var panel = new Sr5LocalPlayPanel(coordinator, (_, detail) => { explanation = detail; return Task.CompletedTask; });
        await panel.Open(frame);
        panel.Button("sr5-quick-manage").Tap();
        Check(panel.Primary.SelectedIndex == -1, "Opening the selector requires an explicit choice.");
        panel.Primary.SelectedIndex = 2;
        panel.Button("sr5-quick-primary-pin").Tap();
        panel.Button("sr5-quick-manage").Tap();
        Check(panel.Picker("sr5-quick-ranged-mode").SelectedIndex == -1
            && panel.Picker("sr5-quick-ranged-range").SelectedIndex == -1
            && panel.Picker("sr5-quick-ranged-specialization").SelectedIndex == -1,
            "favorite prompts explicitly for mode, range and specialization including none");
        panel.Button("sr5-quick-primary-roll").Tap();
        Check(!panel.Button("sr5-quick-primary-roll").IsEnabled && Sr5QuickDiceRollView.Calls == 0,
            "unreviewed favorite never rolls even from retained native callback");
        FillShot(panel);
        Check(panel.Label("sr5-quick-primary-pool").Text.Contains("7 dice"), "explicit no specialization short shot uses live total");
        panel.Button("sr5-quick-primary-why").Tap();
        Check(explanation?.Contains("specialization: None.") == true
            && !explanation.Contains("Applicable specialization bonus"),
            "explicitly choosing no specialization explains its exclusion despite learned specializations");
        panel.Picker("sr5-quick-ranged-specialization").SelectedIndex = 1;
        Check(panel.Label("sr5-quick-primary-pool").Text.Contains("9 dice"), "actual specialization picker changes authoritative total");
        panel.Picker("sr5-quick-ranged-range").SelectedIndex = 1;
        Check(panel.Label("sr5-quick-primary-pool").Text.Contains("8 dice"), "actual range picker changes authoritative total");
        panel.Button("sr5-quick-primary-why").Tap();
        Check(explanation?.Contains("Pool source: Pistols.") == true
            && explanation.Contains("Effective skill rating: 4; attribute LOG: Unavailable.")
            && explanation.Contains("Attack pool before wounds, sustaining, range and specialization: 10 dice.")
            && explanation.Contains("Fire mode: SA; range: medium; specialization: Semi-Automatics.")
            && explanation.Contains("Applicable specialization bonus: 2 dice (already included).")
            && explanation.Contains("Range modifier: -1 (already included).")
            && explanation.Contains("Current wound modifier: -2 (already included).")
            && explanation.Contains("Current sustaining modifier: -1 (already included).")
            && !explanation.Contains("-9") && !explanation.Contains("-8"),
            "ranged Why names reviewed skill, signed basis, selected specialization, range and action-scoped live modifiers");
        Check(explanation!.Contains("Amendment attribution is unavailable") && !explanation.Contains(Digest)
            && !explanation.Contains("amended light pistol") && !explanation.Contains("private-general"),
            "range/catalog evidence cannot identify a specific amendment impact or expose private authority data");
        var explanationCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (culture, specialization, range) in new[]
            {
                ("de", "Bonus der passenden Spezialisierung: 2 Würfel", "Reichweitenmodifikator: -1"),
                ("es", "Bonificación de la especialización aplicable: 2 dados", "Modificador de alcance: -1")
            })
            {
                CultureInfo.CurrentUICulture = new(culture);
                panel.Button("sr5-quick-primary-why").Tap();
                Check(explanation!.Contains(specialization) && explanation.Contains(range)
                    && !explanation.Contains("already included") && !explanation.Contains("{0}"),
                    "ranged explanation localizes the selected contributions in " + culture);
            }
        }
        finally { CultureInfo.CurrentUICulture = explanationCulture; }
        Check(Sr5QuickDiceRollView.Calls == 0 && panel.Label("sr5-quick-primary-pool").Text.Contains("8 dice"),
            "repeated localized Why reviews neither roll nor alter the authoritative total");
        string before = JsonSerializer.Serialize(new { coordinator.FreshFrame, client.Section });
        var oldRoll = panel.Button("sr5-quick-primary-roll");
        oldRoll.Tap();
        await Wait(() => Sr5QuickDiceRollView.Calls == 1 && panel.Button("sr5-quick-primary-roll") != oldRoll);
        Check(Sr5QuickDiceRollView.Pool == 8, "favorite input route reaches single shared roller with Core pool 8");
        Check(Sr5QuickDiceRollView.Result is { Faces.Count: 8, Summary.Hits: 8 }, "production shared session generates and Core scores all 8 dice");
        Check(before == JsonSerializer.Serialize(new { coordinator.FreshFrame, client.Section }), "dice route applies no game or ammunition effects");
        panel.Picker("sr5-quick-ranged-range").SelectedIndex = 2;
        var second = panel.Button("sr5-quick-primary-roll"); second.Tap();
        await Wait(() => Sr5QuickDiceRollView.Calls == 2 && panel.Button("sr5-quick-primary-roll") != second);
        Check(Sr5QuickDiceRollView.Pool == 6, "changed actual long-range choice reaches shared roller as pool 6");
        Check(Sr5QuickDiceRollView.Result is { Faces.Count: 6, Summary.Hits: 6 }, "changed range reaches production dice generation and scoring");
        // The long-range pool is unchanged, but a newly selected amendment changes
        // the medium-range modifier and receipt. Require a new review, then use it.
        coordinator.FreshFrame = ChangeRanged(frame, w => w with { Range = w.Range! with
        { CustomDataDigest = "sha256:" + new string('b', 64),
            Bands = w.Range.Bands.Select(b => b.Name == "medium" ? b with { Modifier = -4 } : b).ToArray() } });
        var amendmentRoll = panel.Button("sr5-quick-primary-roll"); amendmentRoll.Tap();
        await Wait(() => panel.Button("sr5-quick-primary-roll") != amendmentRoll);
        Check(Sr5QuickDiceRollView.Calls == 2 && panel.Picker("sr5-quick-ranged-range").SelectedIndex == -1,
            "same displayed pool with changed amendment evidence still requires new review");
        FillShot(panel);
        panel.Picker("sr5-quick-ranged-specialization").SelectedIndex = 1;
        panel.Picker("sr5-quick-ranged-range").SelectedIndex = 1;
        var amendedRoll = panel.Button("sr5-quick-primary-roll"); amendedRoll.Tap();
        await Wait(() => Sr5QuickDiceRollView.Calls == 3 && panel.Button("sr5-quick-primary-roll") != amendedRoll);
        Check(Sr5QuickDiceRollView.Pool == 5, "fresh review uses current amended range modifier in Core pool");
        Check(Sr5QuickDiceRollView.Result is { Faces.Count: 5, Summary.Hits: 5 }, "new amendment review reaches actual shared session");
        oldRoll.Tap(); Check(Sr5QuickDiceRollView.Calls == 3, "detached reviewed button cannot roll again");
        var oldRange = panel.Picker("sr5-quick-ranged-range");
        panel.Button("sr5-quick-manage").Tap();
        panel.Primary.SelectedIndex = 1;
        panel.Primary.SelectedIndex = 2;
        oldRange.SelectedIndex = 3;
        Check(panel.Picker("sr5-quick-ranged-range").SelectedIndex == -1, "switching weapon away and back never inherits previous range");
        Check(Preferences.Default.Data.Values.All(json => !json.Contains("RangeBand") && !json.Contains("NoPriorRecoil")),
            "only local favorite identities persist, never shot declarations");
        Check(panel.Views.Where(v => v is Picker or CheckBox).All(v => v.MinimumHeightRequest >= 48 && !string.IsNullOrEmpty(v.Description)),
            "ranged inputs retain touch targets and semantic labels without animation");
        var reopened = new Sr5LocalPlayPanel(coordinator); await reopened.Open(coordinator.FreshFrame!);
        await reopened.ShowEquipment();
        Check(reopened.Picker("sr5-quick-ranged-range").SelectedIndex == -1, "reopened view retains pin but requires new shot review");
    }

    private static async Task RangedStalePanels()
    {
        foreach (string change in new[] { "character", "owner", "revision", "runtime", "edition", "weapon", "source", "skill-source", "loadout", "amendment", "wounds", "read-race" })
        {
            Preferences.Default.Data.Clear(); Sr5QuickDiceRollView.Calls = 0;
            var frame = RangedFrame();
            var (coordinator, client) = Coordinator(frame);
            var store = new Sr5QuickActionStore(key => Preferences.Default.Get<string?>(key, null), (key, value) => Preferences.Default.Set(key, value));
            store.Write(frame.Context, Pins(Pistol), () => true);
            var panel = new Sr5LocalPlayPanel(coordinator); await panel.Open(frame);
            await panel.ShowEquipment();
            FillShot(panel);
            if (change == "character") coordinator.BeforeProjection = () => { coordinator.Context = frame.Context with { CharacterId = "runner-b" }; return Task.CompletedTask; };
            if (change == "owner") coordinator.BeforeProjection = () => { coordinator.Context = frame.Context with { Owner = frame.Context.Owner with { Owner = new("owner-b") } }; return Task.CompletedTask; };
            if (change == "revision") coordinator.BeforeProjection = () => { coordinator.Context = frame.Context with { Revision = 9 }; return Task.CompletedTask; };
            if (change == "runtime") coordinator.BeforeProjection = () => { coordinator.Context = frame.Context with { RuntimeFingerprint = "new-amendment" }; return Task.CompletedTask; };
            if (change == "edition") coordinator.FreshFrame = frame with { Snapshot = frame.Snapshot with
            { BaseCharacterVersion = frame.Snapshot.BaseCharacterVersion with { RulesetId = "sr6" } } };
            if (change == "weapon") client.Section = Weapons(Weapon(Pistol, "Colt America L36", false));
            if (change == "source") coordinator.FreshFrame = ChangeRanged(frame, w => w with { SourceDigest = "sha256:" + new string('b', 64) });
            if (change == "skill-source") coordinator.FreshFrame = ChangeRanged(frame, w => w with { SkillSourceDigest = "sha256:" + new string('b', 64) });
            if (change == "loadout") coordinator.FreshFrame = ChangeRanged(frame, w => w with { LoadoutAuthorityDigest = "sha256:" + new string('b', 64) });
            if (change == "amendment") coordinator.FreshFrame = ChangeRanged(frame, w => w with { Range = w.Range! with { CustomDataDigest = "sha256:" + new string('b', 64) } });
            if (change == "wounds") coordinator.FreshFrame = WithPistolsPool(ChangeRanged(frame, w => w with { WoundModifier = -3 }), 6);
            if (change == "read-race") client.OnRead = () => coordinator.FreshFrame = WithPistolsPool(ChangeRanged(frame, w => w with { SustainingModifier = -2 }), 6);
            var roll = panel.Button("sr5-quick-primary-roll"); roll.Tap();
            await Wait(() => !panel.Views.Contains(roll));
            Check(Sr5QuickDiceRollView.Calls == 0, "actual ranged favorite refuses changed " + change);
            if (change is "source" or "amendment" or "wounds")
                Check(panel.Picker("sr5-quick-ranged-range").SelectedIndex == -1, "changed evidence requires complete new shot review");
        }
        Preferences.Default.Data.Clear();
        var unavailable = ChangeRanged(RangedFrame(), w => w with { UnavailableReason = "unsupported accessory" });
        var (blockedCoordinator, _) = Coordinator(unavailable);
        var blockedStore = new Sr5QuickActionStore(key => Preferences.Default.Get<string?>(key, null), (key, value) => Preferences.Default.Set(key, value));
        blockedStore.Write(unavailable.Context, Pins(Pistol), () => true);
        var blockedPanel = new Sr5LocalPlayPanel(blockedCoordinator); await blockedPanel.Open(unavailable);
        await blockedPanel.ShowEquipment();
        Check(!blockedPanel.Button("sr5-quick-primary-roll").IsEnabled && !blockedPanel.Views.OfType<Picker>().Any(),
            "unsupported favorite remains explained without guessed pool or unusable inputs");
        Check(blockedPanel.Views.OfType<Label>().Any(label => label.Text.Contains("equip a supported weapon and reload Play")),
            "unsupported favorite displays an actionable explanation inline");
        blockedPanel.Button("sr5-quick-primary-why").Tap();
    }

    private static void RangedLocalization()
    {
        foreach (string key in new[] { "Fire mode", "Range band", "Applicable specialization", "None", "short", "medium", "long", "extreme",
            "No prior recoil", "No ammunition test or range modifiers", "No other situational modifiers", "Minimum range: {0} m.",
            "{0} · up to {1} m · modifier {2}", "Fire mode: {0}; range: {1}; specialization: {2}.",
            "The ranged attack context changed. Review the weapon and shot inputs again.",
            "Choose fire mode, range, specialization (or none), and ordinary-shot conditions." })
            foreach (string culture in new[] { "de", "es" })
                Check(Sr5QuickActionsText.Text(key, new(culture)) != key, "localized ranged input " + culture + " " + key);
        var original = CultureInfo.CurrentUICulture;
        try
        {
            foreach (string culture in new[] { "de", "es" })
            {
                CultureInfo.CurrentUICulture = new(culture);
                Check(Sr5QuickActionsText.Block("unknown runtime unavailable reason") != "unknown runtime unavailable reason",
                    "unknown source failure has localized actionable fallback");
            }
        }
        finally { CultureInfo.CurrentUICulture = original; }
    }
}
