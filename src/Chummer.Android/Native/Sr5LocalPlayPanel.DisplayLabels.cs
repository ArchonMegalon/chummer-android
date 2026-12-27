using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private static string ExplainPlaySkillPool(Sr5LocalPlayFrame frame, CharacterSheetSkillValue skill)
    {
        var play = frame.Snapshot.Play!;
        var attributes = play.Derived.Attributes.Where(a => a.Name == skill.Attribute).Take(2).ToArray();
        var lines = new List<string>
        {
            Sr5LocalPlayDisplayText.SkillPool(skill, play.Derived.UnavailableReason),
            Sr5QuickActionsText.Format("Pool source: {0}.", skill.Name),
            Sr5QuickActionsText.Format("Effective skill rating: {0}; attribute {1}: {2}.",
                skill.EffectiveRating?.ToString() ?? Sr5QuickActionsText.Text("Unavailable"), skill.Attribute,
                attributes.Length == 1 ? attributes[0].Total.ToString() : Sr5QuickActionsText.Text("Unavailable"))
        };
        int? wounds = play.Derived.Condition?.WoundModifier ?? play.Derived.AiCondition?.WoundModifier;
        lines.Add(wounds is { } woundModifier
            ? Sr5QuickActionsText.Format("Current wound modifier: {0} (already included).", woundModifier)
            : Sr5QuickActionsText.Text("Wound modifier attribution unavailable for this action."));
        lines.Add(play.MechanicalEffects?.DicePoolPenalty is { } sustaining
            ? Sr5QuickActionsText.Format("Current sustaining modifier: {0} (already included).", sustaining)
            : Sr5QuickActionsText.Text("Sustaining modifier attribution unavailable for this action."));
        lines.Add(PlayText("Specialization applicability and amendment contributions are not itemized for this pool."));
        lines.Add(Sr5QuickActionsText.Text("Use the displayed total; do not add these contributions again. Limits and damage are handled separately."));
        return string.Join("\n\n", lines);
    }

    private static string LocalActionText(Sr5LocalPlayAction action, Sr5LocalPlayFrame frame)
    {
        action.Payload.TryGetValue("trackerId", out var tracker);
        action.Payload.TryGetValue("amount", out var amount);
        action.Payload.TryGetValue("mode", out var mode);
        if (action.EventType == SessionPlayEventTypes.WeaponFire
            && action.Payload.TryGetValue("weaponId", out var id) && Guid.TryParse(id.StringValue, out var weaponId)
            && Enum.TryParse<CharacterWeaponFireMode>(mode?.StringValue, out var fireMode) && Enum.IsDefined(fireMode)
            && frame.Snapshot.Play?.Weapons.SingleOrDefault(w => w.Identity.WeaponId == weaponId) is { } weapon
            && CharacterWeaponFireRules.TryCreatePlan(weapon, weapon.Revision, fireMode, out var plan))
            return Sr5LocalPlayDisplayText.Fire(weapon.DisplayName, fireMode, plan.RoundsConsumed, weapon.AmmoRemaining, plan.NewAmmoRemaining);
        return Sr5LocalPlayDisplayText.Action(action.EventType, tracker?.StringValue, amount?.IntegerValue, mode?.StringValue, action.Label);
    }

    private static string? SavedInitiativeText(SessionEventEnvelope saved)
    {
        if (saved.EventType != SessionPlayEventTypes.InitiativeRoll) return null;
        string mode = saved.Payload.TryGetValue("mode", out var selected)
            ? CharacterInitiativeModes.TryParse(selected.StringValue, out var parsed) ? Sr5LocalPlayDisplayText.Mode(parsed) : Text("Unavailable mode")
            : Sr5LocalPlayDisplayText.Mode(CharacterInitiativeMode.Physical);
        return Format("{0} · Saved dice: {1}", mode, string.Join(", ", saved.Payload["dice"].Items!.Select(d => d.IntegerValue)));
    }

    private static string AmmunitionChoiceText(Sr5LocalPlayAmmoChoice choice, Sr5LocalPlayFrame frame)
    {
        var ammunition = frame.Snapshot.Play?.Ammunition;
        var weapon = ammunition?.Weapons.SingleOrDefault(w => w.WeaponId == choice.Transfer.WeaponId);
        if (weapon is null || !Enum.IsDefined(choice.Transfer.Kind)) return choice.Label;
        string label = $"{weapon.DisplayName} [{weapon.WeaponId.ToString("N")[..8]}]";
        if (choice.Transfer.Kind == SessionPlayAmmoTransferKind.Unload)
            return Format("{0} · {1}", label, Sr5LocalPlayDisplayText.TransferKind(choice.Transfer.Kind.ToString()));
        var source = ammunition!.Inventory.SingleOrDefault(a => a.GearId == choice.Transfer.GearId);
        var feed = weapon.Feeds.SingleOrDefault(f => f.Id == choice.Transfer.Feed);
        if (source is null || feed is null) return choice.Label;
        return Format("{0} · {1} [{2}] · {3} · {4}", label, source.DisplayName, source.GearId.ToString("N")[..8],
            Sr5LocalPlayDisplayText.Feed(feed.Id, feed.Capacity), Sr5LocalPlayDisplayText.TransferKind(choice.Transfer.Kind.ToString()));
    }

    private static string AmmunitionConfigurationText(SessionPlayAmmoWeapon weapon)
        => weapon.Configuration is { } configuration
            ? string.Join(", ", configuration.Attachments.Select(a => a.DisplayName
                + (a.Rating > 0 ? Format(" (rating {0})", a.Rating) : "") + (a.Equipped ? "" : Text(" (unequipped)")))) : "";
}
