using Chummer.Contracts.Session;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private const string AmmunitionUpgradeReason11209 = "This run has an older journal without ammunition tracking. Enable ammunition actions from the same saved loadout. Existing notes and rolls stay unchanged; this adoption does not fire, reload or change any rounds.";

    private void RenderAmmunitionUpgradeReview11209(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame,
        SessionPlayAmmunitionUpgradeOffer11207 review)
    {
        body.Add(NativeTheme.Eyebrow(Text("Review ammunition adoption")));
        body.Add(NativeTheme.Body(Text(AmmunitionUpgradeReason11209)));
        foreach (var weapon in review.Ammunition.Weapons)
        {
            var row = NativeTheme.Body(Sr5LocalPlayDisplayText.Loaded(weapon.DisplayName, weapon.LoadedRounds));
            row.AutomationId = "sr5-local-play-ammo-adoption-loaded";
            body.Add(row);
        }
        foreach (var item in review.Ammunition.Inventory)
        {
            var row = NativeTheme.Body(Sr5LocalPlayDisplayText.Inventory(item.DisplayName, item.AvailableRounds, item.TotalRounds));
            row.AutomationId = "sr5-local-play-ammo-adoption-reserve";
            body.Add(row);
        }
        body.Add(NativeTheme.Body(Text("After confirmation, review each shot separately. After Run saves the remaining ammunition."), NativeTheme.Muted));
        ButtonAction("Confirm ammunition adoption", "sr5-local-play-ammo-adoption-confirm", async () =>
        {
            if (!presenter.IsCurrent(frame) || !ReferenceEquals(presenter.Screen.AmmunitionUpgradeReview11209, review)) return;
            if (await confirm(Text("Enable ammunition actions"), Text(AmmunitionUpgradeReason11209))
                && presenter.IsCurrent(frame) && ReferenceEquals(presenter.Screen.AmmunitionUpgradeReview11209, review))
                await presenter.ConfirmAmmunitionUpgrade11209Async(frame, review, true, CancellationToken.None);
        });
        ButtonAction("Cancel ammunition adoption", "sr5-local-play-ammo-adoption-cancel", () =>
        {
            presenter.CancelAmmunitionUpgrade11209(frame);
            return Task.CompletedTask;
        });
    }

    private void RenderMountedAmmunition(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame, Guid weaponId)
    {
        var ammunition = frame.Snapshot.Play?.Ammunition;
        var weapon = ammunition?.Weapons.SingleOrDefault(w => w.WeaponId == weaponId);
        var status = NativeTheme.Body(weapon is null
            ? Text("Mounted ammunition is unavailable for this saved loadout. Reload and check the ammunition diagnostics; the attack test does not spend rounds.")
            : Sr5LocalPlayDisplayText.Loaded(AmmunitionIdentity(weapon.DisplayName, weapon.WeaponId), weapon.LoadedRounds));
        status.AutomationId = "sr5-local-play-drone-ammo-loaded";
        body.Add(status);
        if (weapon is null) return;
        var loadedSource = NativeTheme.Body(Format("Loaded ammunition: {0}", AmmunitionSource(ammunition!, weapon)));
        loadedSource.AutomationId = "sr5-local-play-drone-ammo-source";
        body.Add(loadedSource);
        foreach (var item in ammunition!.Inventory.Where(a => weapon.CompatibleGearIds.Contains(a.GearId)))
        {
            var reserve = NativeTheme.Body(Sr5LocalPlayDisplayText.Inventory(AmmunitionIdentity(item.DisplayName, item.GearId), item.AvailableRounds, item.TotalRounds));
            reserve.AutomationId = "sr5-local-play-drone-ammo-reserve";
            body.Add(reserve);
        }
        body.Add(NativeTheme.Body(Text("Rolling records an attack test without spending ammunition. Record each shot once with a separate ammunition action; do not record it again in After Run. After Run saves the reviewed remaining quantities."), NativeTheme.Muted));
        foreach (var action in frame.Actions.Where(a => a.EventType == SessionPlayEventTypes.WeaponFire
            && a.Payload.TryGetValue("weaponId", out var id) && Guid.TryParse(id.StringValue, out var selected) && selected == weaponId))
        {
            var retained = action;
            ButtonAction(Format("Review {0}", LocalActionText(action, frame)), "sr5-local-play-drone-ammo-review", () =>
                presenter.PreviewAmmunitionFire5706Async(frame, retained, CancellationToken.None));
        }
    }

    private void RenderAmmunitionReview5706(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame,
        SessionPlayAmmunitionReview5701 review)
    {
        var requested = review.Request.Events.Single();
        body.Add(NativeTheme.Eyebrow(Text("Review ammunition")));
        string action = requested.EventType switch
        {
            SessionPlayEventTypes.WeaponFire => "Fire selected mode",
            SessionPlayEventTypes.WeaponUnload => "Unload to owned inventory",
            _ => "Load or replace from owned inventory"
        };
        body.Add(NativeTheme.Body(Text(action)));
        if (requested.Payload.TryGetValue("mode", out var mode))
            body.Add(NativeTheme.Body(Text("Selected fire mode") + ": " + (Enum.TryParse<CharacterWeaponFireMode>(mode.StringValue, out var fireMode) && Enum.IsDefined(fireMode)
                ? Sr5LocalPlayDisplayText.FireMode(fireMode) : mode.StringValue)));
        if (requested.Payload.TryGetValue("rounds", out var rounds))
            body.Add(NativeTheme.Body(Text("Selected rounds") + ": " + rounds.IntegerValue));

        // Display only values returned by Core. No round arithmetic, pricing or
        // legality is calculated by the native review.
        foreach (var after in review.After.Weapons)
        {
            var before = review.Before.Weapons.Single(w => w.WeaponId == after.WeaponId);
            var row = NativeTheme.Body(Sr5LocalPlayDisplayText.LoadedReview(AmmunitionIdentity(after.DisplayName, after.WeaponId), before.LoadedRounds, after.LoadedRounds));
            row.AutomationId = "sr5-local-play-ammo-reviewed-loaded";
            body.Add(row);
            var source = NativeTheme.Body(Format("Loaded ammunition: {0} → {1}",
                AmmunitionSource(review.Before, before), AmmunitionSource(review.After, after)));
            source.AutomationId = "sr5-local-play-ammo-reviewed-source";
            body.Add(source);
        }
        foreach (var after in review.After.Inventory)
        {
            var before = review.Before.Inventory.Single(a => a.GearId == after.GearId);
            var row = NativeTheme.Body(Sr5LocalPlayDisplayText.InventoryReview(AmmunitionIdentity(after.DisplayName, after.GearId), before.AvailableRounds, after.AvailableRounds, before.TotalRounds, after.TotalRounds));
            row.AutomationId = "sr5-local-play-ammo-reviewed-inventory";
            body.Add(row);
        }
        body.Add(NativeTheme.Body(Text("Uses owned ammunition. Save these Play changes through After Run before returning the character to Windows."), NativeTheme.Muted));
        ButtonAction("Confirm reviewed ammunition action", "sr5-local-play-ammo-confirm", async () =>
        {
            if (!presenter.IsCurrent(frame) || !ReferenceEquals(presenter.Screen.AmmunitionReview5706, review)) return;
            string detail = requested.EventType == SessionPlayEventTypes.WeaponFire
                && requested.Payload.TryGetValue("confirmPartial", out var partial) && partial.BooleanValue == true
                ? Text("This confirms a shortened burst using the remaining loaded rounds. ") : "";
            if (await confirm(Text("Apply reviewed ammunition"), detail + Text("Apply the exact quantities shown in this review?"))
                && presenter.IsCurrent(frame) && ReferenceEquals(presenter.Screen.AmmunitionReview5706, review))
                await presenter.ConfirmAmmunition5706Async(frame, review, true, CancellationToken.None);
        });
        ButtonAction("Cancel ammunition review", "sr5-local-play-ammo-cancel", () =>
        {
            presenter.CancelAmmunitionReview5706(frame);
            return Task.CompletedTask;
        });
    }

    private static string AmmunitionIdentity(string name, Guid id) => $"{name} [{id.ToString("N")[..8]}]";

    private static string AmmunitionSource(SessionPlayAmmunition ammunition, SessionPlayAmmoWeapon weapon)
    {
        if (weapon.LoadedRounds == 0) return Text("No ammunition loaded");
        var source = ammunition.Inventory.SingleOrDefault(a => a.GearId == weapon.LoadedGearId);
        return source is null ? Text("unavailable") : AmmunitionIdentity(source.DisplayName, source.GearId);
    }
}
