using System.Globalization;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

internal static class BeforeRunGearRecoveryTests
{
    internal static void Run()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var workspace = new CharacterWorkspaceId("gear-recovery");
            Guid id = Guid.NewGuid();
            var identity = new CharacterGearEquipmentIdentity([id]);
            var request = new CharacterCareerGearEquipmentRequest(workspace, id, identity, "revision", true);
            var binding = new CharacterCareerGearEquipmentBinding("owner", true, workspace, 1, 1,
                "source", "aux", "environment", "runtime", "original", "slot");
            var command = new CharacterCareerGearEquipmentCommand(request, binding, null);
            var incoming = new CharacterOwnedWeaponSwapWeapon(id, "LMG {2}", "", "", null);
            var outgoing = new CharacterOwnedWeaponSwapWeapon(Guid.NewGuid(), "SMG", "", "", null);
            var mount = new CharacterOwnedWeaponSwapMount(id, id, "Roof", "", 1, [], [], [outgoing], null);
            var swap = new CharacterOwnedWeaponSwapPlan(new(id, id, outgoing.Id, incoming.Id), mount, outgoing, incoming);
            Expect(command with { WeaponSwap = swap }, "Weapon swap on Roof: SMG → LMG {2}", "Check weapon swap");

            var drone = new CharacterDroneAutosoftDrone(id, id, "Lynx", "", [], null);
            var copy = new CharacterDroneAutosoftCopy(id, id, "Targeting", "AK-97", 3, "", null);
            Expect(command with { Autosoft = new(new(id, id), drone, copy) },
                "Autosoft change: Lynx · Targeting", "Check autosoft change");

            var preset = new CharacterCareerLoadoutPlan(new(CharacterCareerLoadoutAction.Save, id, "Run"), [], [], []);
            Expect(command with { Loadout = preset }, "Was the preset saved?", "Check preset save");
            var armor = preset with { Selection = new(CharacterCareerLoadoutAction.ArmorEquipment, id) };
            Expect(command with { Loadout = armor }, "Was the armor change saved?", "Check armor change");

            var gear = new CharacterGearEquipmentState(identity, "Medkit", CharacterGearEquipmentPhase.Career,
                false, true, new(0, 0), "revision");
            Expect(command with { Before = gear }, "Was Medkit equipped?", "Check equipment change");
            Expect(command with { Before = gear, Request = request with { Equipped = false } },
                "Was Medkit unequipped?", "Check equipment change");
            Expect(command, "Was the equipment change saved?", "Check equipment change");
            Console.WriteLine("Passed 7 saved equipment descriptions and their read-only action labels.");
        }
        finally { CultureInfo.CurrentUICulture = originalCulture; }
    }

    private static void Expect(CharacterCareerGearEquipmentCommand command, string description, string label)
    {
        var actual = Sr5BeforeRunGearRecoveryText.Describe(command);
        if (actual.Description != description || actual.CheckLabel != label)
            throw new InvalidOperationException($"Unexpected recovery text: {actual}");
    }
}
