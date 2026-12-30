using System.Globalization;
using Chummer.Contracts.Characters;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Presentation only: fixed identifiers select copy; source names and Core totals stay intact.</summary>
internal static class Sr5LocalPlayDisplayText
{
    internal static string SkillPool(CharacterSheetSkillValue skill, string? sheetUnavailableReason)
        => sheetUnavailableReason is null && skill.UnavailableReason is null && skill.DicePool is { } pool
            ? Format("{0}: {1} dice", skill.Name, pool)
            : Format("{0}: pool unavailable", skill.Name);

    internal static string Tracker(string id, string sourceLabel, object current, object? maximum)
        => Format("{0}: {1} / {2}", id switch
        {
            "physical" => Text("Physical damage"),
            "stun" => Text("Stun damage"),
            "edge" => Text("Edge"),
            _ => sourceLabel
        }, current, maximum);

    internal static string Mode(CharacterInitiativeMode mode) => Text(CharacterInitiativeModes.Label(mode));

    internal static string Initiative(CharacterInitiativeMode mode, int? score, int? defense)
        => Format("{0} initiative: {1} · Defense: {2}", Mode(mode),
            score?.ToString(CultureInfo.CurrentUICulture) ?? Text("turn tracking inactive"),
            defense?.ToString(CultureInfo.CurrentUICulture) ?? Text("unavailable"));

    internal static string InitiativeOption(CharacterInitiativeMode mode, int? value, int? dice)
        => Format("{0}: {1} + {2}D6. ", Mode(mode), value, dice);

    internal static string InitiativeReview(CharacterInitiativeMode mode, int value, IReadOnlyList<int> dice,
        int score, int? previous)
        => Format("{0}: {1} + [{2}] = {3}. Previous score: {4}. ", Mode(mode), value,
            string.Join(", ", dice.Select(d => d.ToString(CultureInfo.CurrentUICulture))), score,
            previous?.ToString(CultureInfo.CurrentUICulture) ?? Text("unrolled"));

    internal static string Action(string eventType, string? trackerId, long? amount, string? mode, string sourceLabel)
    {
        if (eventType == "initiative.end") return Text("Leave turn tracking");
        if (amount is not null)
        {
            string? template = (eventType, trackerId) switch
            {
                ("tracker.increment", "physical") => "Add {0} Physical damage",
                ("tracker.increment", "stun") => "Add {0} Stun damage",
                ("tracker.decrement", "physical") => "Remove {0} Physical damage",
                ("tracker.decrement", "stun") => "Remove {0} Stun damage",
                ("resource.spend", "edge") => "Spend {0} Edge",
                ("resource.restore", "edge") => "Restore {0} Edge",
                _ => null
            };
            if (template is not null) return Format(template, amount);
        }
        if (CharacterInitiativeModes.TryParse(mode, out var parsed))
        {
            if (eventType == "initiative.roll") return Format("Roll {0} initiative", Mode(parsed));
            if (eventType == "initiative.pass") return Format("Next {0} initiative pass", Mode(parsed));
        }
        return sourceLabel;
    }

    internal static string Armor(int armor, int resistance)
        => Format("Armor: {0} · Damage resistance: {1} dice (before AP)", armor, resistance);

    internal static string FireMode(CharacterWeaponFireMode mode) => mode switch
    {
        CharacterWeaponFireMode.SingleShot => Text("Single Shot"),
        CharacterWeaponFireMode.ShortBurst => Text("Short Burst"),
        CharacterWeaponFireMode.LongBurst => Text("Long Burst"),
        CharacterWeaponFireMode.FullBurst => Text("Full Burst"),
        CharacterWeaponFireMode.SuppressiveFire => Text("Suppressive Fire"),
        _ => mode.ToString()
    };

    internal static string Fire(string name, CharacterWeaponFireMode mode, int consumed, int before, int after)
        => Format(consumed == 1 ? "{0} · {1} · {2} round · {3} → {4}" : "{0} · {1} · {2} rounds · {3} → {4}",
            name, FireMode(mode), consumed, before, after);

    internal static string Loaded(string name, int rounds)
        => Format(rounds == 1 ? "{0}: {1} round loaded" : "{0}: {1} rounds loaded", name, rounds);
    internal static string Inventory(string name, int loose, int total)
        => Format(total == 1 ? "{0}: {1} loose / {2} total round" : "{0}: {1} loose / {2} total rounds", name, loose, total);
    internal static string LoadedReview(string name, int before, int after)
        => Format(after == 1 ? "{0}: {1} → {2} round loaded" : "{0}: {1} → {2} rounds loaded", name, before, after);
    internal static string InventoryReview(string name, int beforeLoose, int afterLoose, int beforeTotal, int afterTotal)
        => Format("{0}: loose rounds {1} → {2} · total {3} → {4}", name, beforeLoose, afterLoose, beforeTotal, afterTotal);

    internal static string Feed(string id, int capacity)
    {
        string kind = id.EndsWith("(c)", StringComparison.Ordinal) ? "clip"
            : id.EndsWith("(cy)", StringComparison.Ordinal) ? "cylinder"
            : id.EndsWith("(m)", StringComparison.Ordinal) ? "internal magazine"
            : id.EndsWith("(d)", StringComparison.Ordinal) ? "drum"
            : id.EndsWith("(belt)", StringComparison.Ordinal) ? "belt" : "feed";
        return Format(capacity == 1 ? "{0}: {1} round ({2})" : "{0}: {1} rounds ({2})", Text(kind), capacity, id);
    }

    internal static string TransferKind(string kind) => kind switch
    {
        "Unload" => Text("Unload to original inventory"),
        "Reload" => Text("Load/top up"),
        "Replace" => Text("Replace (return all loaded rounds)"),
        _ => kind
    };
}
