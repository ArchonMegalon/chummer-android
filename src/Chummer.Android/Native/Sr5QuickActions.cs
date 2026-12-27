using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

// Preferences contain identities only. Values, owner authority and revision admission
// always come from a fresh Core projection, including when the device is offline.
internal sealed record Sr5QuickActionFavorites(int Schema = 1, string? PerceptionId = null,
    bool PerceptionPinned = false, Guid? PrimaryWeaponId = null, bool PrimaryPinned = false);

internal sealed class Sr5QuickActionStore(Func<string, string?> read, Action<string, string> write)
{
    private static string Key(Sr5LocalPlayContext context)
        => "sr5-quick-actions-v1-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new[] { context.Owner.Owner.NormalizedValue, context.CharacterId }))));

    public Sr5QuickActionFavorites Read(Sr5LocalPlayContext context)
    {
        string? json = read(Key(context));
        if (string.IsNullOrEmpty(json)) return new();
        var saved = JsonSerializer.Deserialize<Sr5QuickActionFavorites>(json);
        if (saved is not { Schema: 1 } || saved.PrimaryWeaponId == Guid.Empty
            || saved.PerceptionId is { } id && (string.IsNullOrWhiteSpace(id) || id.Length > 256)
            || saved.PerceptionPinned && saved.PerceptionId is null
            || saved.PrimaryPinned && saved.PrimaryWeaponId is null)
            throw new InvalidDataException("Invalid quick-action preferences.");
        return saved;
    }

    // A compact opening must never hide an existing favorite or its read error.
    // These device preferences decide layout only. Core still admits each read.
    public bool CanOpenWithInitialEdge(Sr5LocalPlayContext context)
    {
        if (!context.CleanSaved) return false;
        try { return Read(context) is { PerceptionPinned: false, PrimaryPinned: false }; }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException
            or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    public bool Write(Sr5LocalPlayContext context, Sr5QuickActionFavorites selection, Func<bool> isCurrent)
    {
        if (!isCurrent()) return false;
        write(Key(context), JsonSerializer.Serialize(selection));
        return isCurrent();
    }
}

internal enum Sr5QuickActionKind { Perception, PrimaryWeapon }

internal sealed record Sr5QuickAction(Sr5QuickActionKind Kind, string? Identity, string Label,
    int? Pool, string? Block, CharacterSheetSkillValue? Skill = null, CharacterMeleeWeaponTest? Weapon = null,
    CharacterRangedWeaponTest? RangedWeapon = null, CharacterSr5RangedAttackChoice? RangedChoice = null,
    CharacterRangedWeaponRangeBand? RangeBand = null, CharacterSheetSpecializationValue? Specialization = null)
{
    public bool CanRoll => Block is null && Pool is >= 1 and <= 100;
}

// Shot declarations are view-local review state, never persisted favorites or game events.
internal sealed record Sr5QuickRangedReview(string Key, Guid WeaponId, CharacterSr5RangedAttackChoice Choice);
internal sealed record Sr5QuickRangedOptions(IReadOnlyList<string> FireModes,
    IReadOnlyList<CharacterRangedWeaponRangeBand> Ranges, IReadOnlyList<string> Specializations, int MinimumMeters);

internal sealed record Sr5QuickActionsSource(Sr5LocalPlayFrame Frame, CharacterWeaponsSection? Weapons)
{
    // Include source receipts, saved amendment identity and current live effects, not just the displayed pool.
    public string ReviewKey => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
    {
        Frame.Context, Frame.Snapshot.BaseCharacterVersion, Frame.Snapshot.Play,
        Frame.Snapshot.SyncState.RuntimeFingerprintMismatch, Weapons
    })));

    public Sr5QuickRangedOptions? RangedOptions(Sr5QuickActionFavorites favorites)
    {
        var unresolved = Resolve(Sr5QuickActionKind.PrimaryWeapon, favorites);
        if (unresolved.RangedWeapon is not { Range: { } range } weapon) return null;
        // Core admits the combinations. Android neither calculates modifiers nor maintains a mode/range rules list.
        bool Admitted(string mode, string band, string specialization)
            => Resolve(Sr5QuickActionKind.PrimaryWeapon, favorites,
                new(mode, band, specialization, true, true, true)).Pool is not null;
        var modes = weapon.FireModes.Distinct(StringComparer.Ordinal)
            .Where(mode => range.Bands.Any(band => Admitted(mode, band.Name, ""))).ToArray();
        var bands = range.Bands.Where(band => modes.Any(mode => Admitted(mode, band.Name, ""))).ToArray();
        if (modes.Length == 0 || bands.Length == 0) return null;
        var specs = new[] { "" }.Concat(weapon.Specializations.Distinct(StringComparer.Ordinal)
            .Where(spec => spec.Length > 0 && modes.Any(mode => bands.Any(band => Admitted(mode, band.Name, spec))))).ToArray();
        return new(modes, bands, specs, range.MinimumMeters);
    }

    // Unknown or duplicate identity never becomes a selectable first item.
    public IReadOnlyList<CharacterWeaponSummary> EquippedWeapons => (Weapons?.Weapons ?? [])
        .Where(w => Guid.TryParse(w.Guid, out var id) && id != Guid.Empty)
        .GroupBy(w => Guid.Parse(w.Guid)).Where(g => g.Count() == 1).Select(g => g.Single())
        .Where(w => w.Equipped).ToArray();

    public IReadOnlyList<CharacterWeaponFireState> EquippedAmmunition(Guid? primary)
    {
        if (Frame.Snapshot.Play is not { } play || Weapons is null) return [];
        var equipped = EquippedWeapons.Select(w => Guid.Parse(w.Guid)).ToHashSet();
        return play.Weapons.Where(w => equipped.Contains(w.Identity.WeaponId))
            .OrderBy(w => w.Identity.WeaponId == primary ? 0 : 1).ToArray();
    }

    public Sr5QuickAction Resolve(Sr5QuickActionKind kind, Sr5QuickActionFavorites favorites,
        CharacterSr5RangedAttackChoice? rangedChoice = null)
    {
        var play = Frame.Snapshot.Play;
        var sheet = play?.Derived;
        var version = Frame.Snapshot.BaseCharacterVersion;
        bool authoritative = sheet is { UnavailableReason: null }
            && Frame.Context.CleanSaved && !string.IsNullOrWhiteSpace(Frame.Context.RuntimeFingerprint)
            && version.CharacterId == Frame.Context.CharacterId && version.RulesetId == "sr5"
            && version.VersionId == Frame.Context.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture)
            && version.RuntimeFingerprint == Frame.Context.RuntimeFingerprint
            && !Frame.Snapshot.SyncState.RuntimeFingerprintMismatch;
        string? block = !authoritative
            ? "Current rules are unavailable. Reload Play." : null;
        if (play?.Condition5412 is { Current.Health: not SessionPlayCrashHealth.Conscious })
            block = "This runner cannot act in the current condition.";
        var table = sheet is null ? null : CharacterSr5TableDiceProjection.Project(version.RulesetId, sheet, favorites.PrimaryWeaponId, rangedChoice);
        if (kind == Sr5QuickActionKind.Perception)
        {
            var fact = table?.Perception;
            var skill = fact?.Skill;
            bool selected = skill is not null && !string.IsNullOrWhiteSpace(skill.Guid)
                && (favorites.PerceptionId is null || SameId(skill.Guid, favorites.PerceptionId));
            block ??= !selected ? "The saved Perception action is unavailable. Choose it again after reloading."
                : fact is { CanRoll: false, DicePool: not 0 } ? "The current rules cannot resolve this test." : null;
            return Finish(new(kind, selected ? skill!.Guid : favorites.PerceptionId, "Perception",
                authoritative && selected ? fact?.DicePool : null, block, selected ? skill : null));
        }
        var weapon = EquippedWeapons.SingleOrDefault(w => SameId(w.Guid, favorites.PrimaryWeaponId?.ToString("D")));
        var attack = table?.WeaponAttack;
        block ??= favorites.PrimaryWeaponId is null ? "Choose your primary weapon."
            : weapon is null ? "The selected weapon is no longer equipped or available. Choose a primary weapon."
            : attack is not { CanRoll: true } && attack?.DicePool != 0
                ? attack?.UnavailableReason ?? "A current attack pool is unavailable for this weapon." : null;
        return Finish(new(kind, favorites.PrimaryWeaponId?.ToString("D"), weapon?.Name ?? "Primary weapon",
            authoritative && weapon is not null ? attack?.DicePool : null, block, Skill: attack?.Skill, Weapon: attack?.Weapon,
            RangedWeapon: attack?.RangedWeapon, RangedChoice: attack?.RangedChoice,
            RangeBand: attack?.RangeBand, Specialization: attack?.Specialization));
    }

    private static bool SameId(string? left, string? right)
        => left is not null && right is not null && (string.Equals(left, right, StringComparison.Ordinal)
            || Guid.TryParse(left, out var a) && Guid.TryParse(right, out var b) && a == b);

    private static Sr5QuickAction Finish(Sr5QuickAction action) => action with
    {
        Block = action.Block ?? (action.Pool switch
        {
            null => "The current pool is unknown.",
            0 => "The current pool is zero. Use the advanced dice and Edge flow.",
            < 0 or > 100 => "This pool needs the advanced dice flow.",
            _ => null
        })
    };
}

// Shared by every card in one panel, across renders and appearances. A detached
// button cannot start a second read, or finish a read against a new runner/view.
internal sealed class Sr5QuickRollGate
{
    private int _busy;
    public bool IsBusy => Volatile.Read(ref _busy) != 0;

    public async Task<bool> RollAsync(Func<bool> isCurrent, Func<Task<Sr5QuickAction?>> readCurrent,
        Func<Sr5QuickAction, Func<bool>, Task> show)
    {
        if (!isCurrent() || Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false;
        try
        {
            if (!isCurrent()) return false;
            var action = await readCurrent();
            if (!isCurrent() || action is not { CanRoll: true }) return false;
            await show(action, isCurrent);
            return true;
        }
        finally { Volatile.Write(ref _busy, 0); }
    }
}
