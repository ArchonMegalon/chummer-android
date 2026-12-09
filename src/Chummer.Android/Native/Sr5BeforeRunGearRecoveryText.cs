using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

internal static class Sr5BeforeRunGearRecoveryText
{
    internal static (string Description, string CheckLabel) Describe(CharacterCareerGearEquipmentCommand command)
    {
        if (command.WeaponSwap is { } swap)
            return (Sr5CareerFlowStrings.Format("Weapon swap on {0}: {1} → {2}", swap.Mount.DisplayName,
                swap.Mounted.Name, swap.Inventory.Name), Sr5CareerFlowStrings.Text("Check weapon swap"));

        if (command.Autosoft is { } autosoft)
            return (Sr5CareerFlowStrings.Format("Autosoft change: {0} · {1}", autosoft.Drone.Name, autosoft.Copy.Name),
                Sr5CareerFlowStrings.Text("Check autosoft change"));

        if (command.Loadout is { } loadout)
        {
            return loadout.Selection.Action switch
            {
                CharacterCareerLoadoutAction.Save => (Sr5CareerFlowStrings.Text("Was the preset saved?"), Sr5CareerFlowStrings.Text("Check preset save")),
                CharacterCareerLoadoutAction.Apply => (Sr5CareerFlowStrings.Text("Was the preset applied?"), Sr5CareerFlowStrings.Text("Check preset application")),
                CharacterCareerLoadoutAction.Rename => (Sr5CareerFlowStrings.Text("Was the preset renamed?"), Sr5CareerFlowStrings.Text("Check preset rename")),
                CharacterCareerLoadoutAction.Delete => (Sr5CareerFlowStrings.Text("Was the preset deleted?"), Sr5CareerFlowStrings.Text("Check preset deletion")),
                CharacterCareerLoadoutAction.ArmorEquipment => (Sr5CareerFlowStrings.Text("Was the armor change saved?"), Sr5CareerFlowStrings.Text("Check armor change")),
                _ => (Sr5CareerFlowStrings.Text("Was the preset change completed?"), Sr5CareerFlowStrings.Text("Check preset change"))
            };
        }
        if (command.Before is { } gear)
        {
            string description = command.Request.Equipped
                ? Sr5CareerFlowStrings.Format("Was {0} equipped?", gear.DisplayPath)
                : Sr5CareerFlowStrings.Format("Was {0} unequipped?", gear.DisplayPath);
            return (description, Sr5CareerFlowStrings.Text("Check equipment change"));
        }
        return (Sr5CareerFlowStrings.Text("Was the equipment change saved?"), Sr5CareerFlowStrings.Text("Check equipment change"));
    }

    // The gear journal is shared by presets and equipment. These are presentation
    // outcomes, not translations of Core errors or player-supplied names.
    internal static string RecoveryResult(bool resolved, bool applied, string message, System.Globalization.CultureInfo? culture = null)
    {
        culture ??= System.Globalization.CultureInfo.CurrentUICulture;
        if (!resolved)
            return Sr5CareerFlowStrings.Text("The previous result is still unknown. Check again before making another change.", culture);
        if (message == "That equipment change was saved for the original runner. Your current runner is unchanged.")
            return Sr5CareerFlowStrings.Text("The previous change was completed for the original runner. Your current runner is unchanged.", culture);
        if (message == "That equipment change was not saved. Your current runner is unchanged.")
            return Sr5CareerFlowStrings.Text("The previous change was not completed. Your current runner is unchanged.", culture);
        if (!applied)
            return Sr5CareerFlowStrings.Text("The previous change was not completed. Reopen the runner to review its equipment.", culture);
        if (message is "Gear was saved. Reopen the original runner to refresh."
            or "Gear was saved. The active view changed during refresh."
            or "Gear was saved. Reopen the original runner to refresh; do not reapply.")
            return Sr5CareerFlowStrings.Text("The previous change was completed. Reopen the original runner to refresh; do not apply it again.", culture);

        string result = Sr5CareerFlowStrings.Text("The previous change was completed. Nuyen and Karma are unchanged.", culture);
        // Preserve the already-localized PhoneStrings sync hint on the known
        // successful coordinator response; never pass arbitrary messages to Text.
        const string savedPrefix = "Gear Equipped saved. Nuyen and Karma unchanged.";
        return message.StartsWith(savedPrefix + " ", StringComparison.Ordinal)
            ? result + message[savedPrefix.Length..] : result;
    }
}
