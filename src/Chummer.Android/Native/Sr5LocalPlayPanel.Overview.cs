using System.Text.Json;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private Sr5QuickActionFavorites? WorkingPlayFavorites(Sr5LocalPlayFrame frame)
    {
        try { return _quickFavorites.Read(frame.Context); }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException
            or UnauthorizedAccessException or JsonException) { return null; }
    }

    private IReadOnlyList<Sr5LocalPlayAction> WorkingPlayActions(Sr5LocalPlayFrame frame)
    {
        if (frame.Snapshot.Play is not { } play) return [];
        var actions = frame.Actions.Where(a => (a.EventType is SessionEventTypes.ResourceSpend or SessionEventTypes.ResourceRestore)
            && a.Payload.TryGetValue("trackerId", out var tracker) && tracker.StringValue == "edge").Take(2).ToList();
        if (play.Condition5412 is { Current.Health: not SessionPlayCrashHealth.Conscious }
            || !HasEquipmentObservation(frame) || _quickWeapons is null) return actions;
        var primary = WorkingPlayFavorites(frame)?.PrimaryWeaponId;
        var visible = new Sr5QuickActionsSource(frame, _quickWeapons).EquippedAmmunition(primary)
            .Take(3).Select(w => w.Identity.WeaponId).ToHashSet();
        var fire = frame.Actions.Where(a => a.EventType == SessionPlayEventTypes.WeaponFire
            && a.Payload.TryGetValue("weaponId", out var weapon) && Guid.TryParse(weapon.StringValue, out var id)
            && visible.Contains(id))
            .OrderBy(a => Guid.Parse(a.Payload["weaponId"].StringValue!) == primary ? 0 : 1).FirstOrDefault();
        if (fire is not null) actions.Add(fire);
        return actions;
    }

    private void RenderPlayOverview(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame)
    {
        if (frame.Snapshot.Play is not { } play) return;
        long generation = _renderGeneration;
        bool Current() => _visible && !_working && !_quickExplanationBusy && !_quickRoll.IsBusy
            && !presenter.IsBusy && generation == _renderGeneration && ReferenceEquals(_presenter, presenter)
            && ReferenceEquals(presenter.Screen.Frame, frame) && presenter.Screen.Pending is null
            && _recoveryBlock is null && presenter.IsCurrent(frame) && Capture() == frame.Context;
        var overview = new VerticalStackLayout { Spacing = 6, AutomationId = "sr5-local-play-overview" };
        overview.Add(NativeTheme.Eyebrow(PlayText("Current wounds and Edge")));
        foreach (string id in new[] { "physical", "stun", "edge" })
        {
            var matches = frame.Snapshot.Trackers.Where(t => t.Definition.TrackerId == id).Take(2).ToArray();
            var label = NativeTheme.Body(matches.Length == 1
                ? TrackerText(matches[0], play.Condition5412?.Current)
                : PlayFormat("{0}: unavailable", Sr5CareerFlowStrings.Text(id switch
                {
                    "physical" => "Physical damage", "stun" => "Stun damage", _ => "Edge"
                })));
            label.AutomationId = "sr5-local-play-overview-" + id;
            overview.Add(label);
        }
        overview.Add(NativeTheme.Eyebrow(PlayText("Equipped ammunition")));
        var favorites = WorkingPlayFavorites(frame);
        bool observed = HasEquipmentObservation(frame);
        var equipment = observed ? _quickWeapons : null;
        var ammunition = new Sr5QuickActionsSource(frame, equipment)
            .EquippedAmmunition(favorites?.PrimaryWeaponId);
        if (equipment is null)
        {
            var unavailable = NativeTheme.Body(Sr5QuickActionsText.EquipmentHint(observed), NativeTheme.Muted);
            unavailable.AutomationId = "sr5-local-play-overview-ammo-unavailable";
            overview.Add(unavailable);
        }
        else if (ammunition.Count == 0)
        {
            var empty = NativeTheme.Body(PlayText("No equipped weapon has a current ammunition total."), NativeTheme.Muted);
            empty.AutomationId = "sr5-local-play-overview-no-ammo";
            overview.Add(empty);
        }
        else
        {
            for (int i = 0; i < Math.Min(3, ammunition.Count); i++)
            {
                var weapon = ammunition[i];
                var label = NativeTheme.Body(Sr5LocalPlayDisplayText.Loaded(weapon.DisplayName, weapon.AmmoRemaining));
                label.AutomationId = "sr5-local-play-overview-ammo-" + i;
                overview.Add(label);
            }
            if (ammunition.Count > 3)
                overview.Add(NativeTheme.Body(PlayText("Open all Play actions for more ammunition and pools."), NativeTheme.Muted));
        }
        overview.Add(EquipmentOverviewButton(presenter, frame));
        overview.Add(NativeTheme.Eyebrow(PlayText("Current skill pools · tap for source details")));
        // A pinned Perception card already exposes this pool and its existing
        // review. Keep that action in Favorites instead of adding it twice.
        var pinnedSkill = favorites is { PerceptionPinned: true }
            ? new Sr5QuickActionsSource(frame, equipment).Resolve(Sr5QuickActionKind.Perception, favorites).Skill : null;
        var skills = play.Derived.Skills.Where(s => play.Derived.UnavailableReason is null
            && s.UnavailableReason is null && s.DicePool is not null
            && (pinnedSkill is null || s.Guid != pinnedSkill.Guid)).ToArray();
        Label? expanded = null;
        for (int i = 0; i < Math.Min(4, skills.Length); i++)
        {
            var skill = skills[i];
            var pool = QuickButton(Sr5LocalPlayDisplayText.SkillPool(skill, play.Derived.UnavailableReason),
                "sr5-local-play-overview-pool-" + i);
            var detail = NativeTheme.Body(ExplainPlaySkillPool(frame, skill), NativeTheme.Muted);
            detail.AutomationId = pool.AutomationId + "-detail";
            detail.IsVisible = false;
            pool.Clicked += (_, _) =>
            {
                if (!Current()) return;
                bool open = !detail.IsVisible;
                if (expanded is not null) expanded.IsVisible = false;
                detail.IsVisible = open;
                expanded = open ? detail : null;
            };
            overview.Add(pool);
            overview.Add(detail);
        }
        if (skills.Length == 0 && pinnedSkill is null)
            overview.Add(NativeTheme.Body(PlayText("Current skill pools are unavailable."), NativeTheme.Muted));
        if (skills.Length > 4)
            overview.Add(NativeTheme.Body(PlayText("Open all Play actions for more ammunition and pools."), NativeTheme.Muted));
        body.Add(NativeTheme.Card(overview));
    }
}
