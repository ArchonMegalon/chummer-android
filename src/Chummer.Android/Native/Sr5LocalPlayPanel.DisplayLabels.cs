using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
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
