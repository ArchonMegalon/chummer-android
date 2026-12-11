using Chummer.Application.Characters;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    // Available even when Core cannot project Play because an original command is pending.
    private bool RenderRccRecoveryEntry()
    {
        if (!coordinator.SupportsBeforeRunGearEntry) return false;
        ButtonAction(_reviewRccConfiguration ? "Refresh gear" : "Open RCC setup or recover original outcome", "sr5-local-play-rcc-open", async () =>
        {
            var requested = Capture();
            if (requested is null) return;
            var gear = await coordinator.PrepareBeforeRunGearAsync(_appearanceLifetime?.Token ?? CancellationToken.None);
            if (Capture() != requested || gear.Owner != requested.Owner
                || gear.Selection.WorkspaceId.Value != requested.CharacterId
                || gear.Selection.ContentRevision != requested.Revision || !coordinator.IsBeforeRunGearCurrent(gear)) return;
            _rccConfiguration?.Dispose(); _rccConfiguration = null;
            _droneAttackGear = gear;
            _reviewRccConfiguration = true;
        }, readOnly: true);
        if (!_reviewRccConfiguration || _droneAttackGear is not { } frame) return false;
        var context = Capture();
        bool CurrentRcc() => context is not null && Capture() == context && ReferenceEquals(_droneAttackGear, frame)
            && coordinator.IsBeforeRunGearCurrent(frame);
        ButtonAction("Back to local Play", "sr5-local-play-rcc-close", async () =>
        {
            _rccConfiguration?.Dispose(); _rccConfiguration = null; _reviewRccConfiguration = false;
            if (_presenter is not null) await _presenter.LoadAsync(CancellationToken.None);
        }, readOnly: true);
        if (!CurrentRcc())
        {
            body.Add(NativeTheme.Body(PlayText("This runner has changed. Refresh gear before reviewing another change.")));
            return true;
        }
        if (frame.Blocker is { } blocker)
        {
            body.Add(NativeTheme.Body(PlayText(blocker)));
            return true;
        }
        if (frame.Retained is { } retained)
        {
            var (description, checkLabel) = Sr5BeforeRunGearRecoveryText.Describe(retained.Command);
            body.Add(NativeTheme.Body(description));
            if (openSavedGearReview is not null)
                ButtonAction(checkLabel, "sr5-local-play-rcc-saved-gear",
                    () => CurrentRcc() ? openSavedGearReview(frame) : Task.CompletedTask, readOnly: true);
            else
                body.Add(NativeTheme.Body(PlayText("Resolve the previous equipment change in Before Run, then reload.")));
            return true;
        }
        if (frame.Catalog is null)
        {
            body.Add(NativeTheme.Body(PlayText("Gear could not be loaded. Try again.")));
            return true;
        }
        _rccConfiguration ??= new(frame.Catalog,
            (request, token) => coordinator.ReviewRccConfigurationAsync(frame, request, token), CurrentRcc, Render,
            coordinator.CreateRccConfigurationFlow(frame, SessionRccConfigurationContext.ManualAllocation, CurrentRcc));
        _rccConfiguration.Render(body); return true;
    }

    private Sr5BeforeRunGearFrame? _droneAttackGear;
    private Sr5RccConfigurationPanel? _rccConfiguration;
    private bool _reviewRccConfiguration;
    private SessionDroneAttackLoadoutReview? _droneAttackReview;
    private Sr5LocalPlayFrame? _rccTargetingReviewFrame;
    private Guid? _attackDrone, _attackWeapon, _attackProgram;
    private Guid? _attackConsole;
    private bool _inspectRccAttack;
    private bool _runTargetingLocally;
    private string? _attackRange;

    private void ClearDroneAttack()
    {
        ClearDroneManeuver();
        _rccConfiguration?.Dispose();
        _rccConfiguration = null;
        _reviewRccConfiguration = false;
        _droneAttackGear = null; _droneAttackReview = null;
        _rccTargetingReviewFrame = null;
        _attackDrone = _attackWeapon = _attackProgram = null;
        _attackConsole = null; _inspectRccAttack = false;
        _runTargetingLocally = false; _attackRange = null;
    }

    private void RenderDroneAttackLoadout(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame playFrame)
    {
        if (!coordinator.SupportsBeforeRunGearEntry || _working) return;
        body.Add(NativeTheme.Eyebrow(PlayText("Autonomous drone")));
        ButtonAction("Read drone equipment", "sr5-local-play-drone-read", async () =>
        {
            var context = Capture();
            ClearDroneAttack();
            var gear = await coordinator.PrepareBeforeRunGearAsync(CancellationToken.None);
            if (context is not null && Capture() == context && gear.Owner == context.Owner
                && gear.Selection.WorkspaceId.Value == context.CharacterId
                && gear.Selection.ContentRevision == context.Revision)
                _droneAttackGear = gear;
        }, readOnly: true);
        if (_droneAttackGear is not { } frame) return;
        if (!coordinator.IsBeforeRunGearCurrent(frame)) { ClearDroneAttack(); return; }
        if (frame.Retained is not null || frame.Blocker is not null || frame.Catalog?.Autosofts is not { } catalog)
        {
            body.Add(NativeTheme.Body(PlayText(frame.Blocker ?? frame.Catalog?.AutosoftError
                ?? "Resolve the previous equipment change in Before Run, then reload.")));
            return;
        }
        ButtonAction("Review RCC play configuration", "sr5-local-play-rcc-configuration", () =>
        {
            _reviewRccConfiguration = !_reviewRccConfiguration;
            if (!_reviewRccConfiguration) { _rccConfiguration?.Dispose(); _rccConfiguration = null; }
            return Task.CompletedTask;
        }, readOnly: true);
        if (_reviewRccConfiguration)
        {
            var context = Capture();
            bool CurrentRcc() => context is not null && Capture() == context && ReferenceEquals(_droneAttackGear, frame)
                && coordinator.IsBeforeRunGearCurrent(frame);
            _rccConfiguration ??= new(frame.Catalog!,
                (request, token) => coordinator.ReviewRccConfigurationAsync(frame, request, token),
                CurrentRcc, Render, coordinator.CreateRccConfigurationFlow(frame, SessionRccConfigurationContext.ManualAllocation, CurrentRcc));
            _rccConfiguration.Render(body);
            return;
        }
        var drone = catalog.Drones.FirstOrDefault(d => d.Id == _attackDrone) ?? catalog.Drones.FirstOrDefault();
        if (drone is null) { body.Add(NativeTheme.Body(PlayText("No owned drone is available."))); return; }
        _attackDrone = drone.Id;
        DronePicker("Owned drone", "drone", catalog.Drones.Select(d => $"{d.Name} · {d.Id:D}").ToArray(),
            catalog.Drones.ToList().IndexOf(drone), i => { _attackDrone = catalog.Drones[i].Id; _attackWeapon = _attackProgram = null; });
        DronePicker("Drone action", "action", [PlayText("Autonomous drone attack"), PlayText("Maneuvering")],
            _reviewManeuver ? 1 : 0, i => _reviewManeuver = i == 1);
        // Maneuvering must remain reachable for an unarmed drone. This branch is
        // independent of mounted-weapon availability.
        if (_reviewManeuver) { RenderDroneManeuver(frame, drone, presenter, playFrame); return; }
        var weapons = drone.Weapons ?? [];
        var weapon = weapons.FirstOrDefault(w => w.Id == _attackWeapon) ?? weapons.FirstOrDefault();
        if (weapon is null) { body.Add(NativeTheme.Body(PlayText(drone.Blocker ?? "This drone has no installed ranged weapon."))); return; }
        _attackWeapon = weapon.Id;
        DronePicker("Installed weapon", "weapon", weapons.Select(w => $"{w.Name} · {w.Id:D}").ToArray(),
            weapons.ToList().IndexOf(weapon), i => _attackWeapon = weapons[i].Id);
        RenderMountedAmmunition(presenter, playFrame, weapon.Id);
        DronePicker("Autosoft source", "source", [PlayText("Drone-local Targeting"), PlayText("RCC Targeting")],
            _inspectRccAttack ? 1 : 0, i => { _inspectRccAttack = i == 1; _attackProgram = null; });
        Chummer.Contracts.Characters.CharacterRccAutosoftConsole? console = null;
        if (_inspectRccAttack)
        {
            var consoles = catalog.Consoles ?? [];
            console = consoles.FirstOrDefault(c => c.Id == _attackConsole) ?? consoles.FirstOrDefault();
            if (console is null) { body.Add(NativeTheme.Body(PlayText("No owned RCC is available in saved gear."))); return; }
            _attackConsole = console.Id;
            DronePicker("Owned RCC", "rcc", consoles.Select(c => $"{c.Name} · {c.Id:D}").ToArray(),
                consoles.ToList().IndexOf(console), i => { _attackConsole = consoles[i].Id; _attackProgram = null; });
            body.Add(NativeTheme.Body(PlayFormat("{0} · Source {1:D}\nDevice Rating {2} · Data Processing {3} · Program slots {4}", console.Name, console.SourceId, console.DeviceRating?.ToString() ?? PlayText("unavailable"), console.DataProcessing?.ToString() ?? PlayText("unavailable"), console.ProgramSlots?.ToString() ?? PlayText("unavailable"))));
            if (console.Blocker is not null) body.Add(NativeTheme.Body(PlayText(console.Blocker)));
        }
        var programs = (console?.Copies ?? drone.Assigned).Where(p => p.SourceId == CharacterDroneAutosoftTransaction.TargetingSourceId).ToArray();
        var program = programs.FirstOrDefault(p => p.Id == _attackProgram) ?? programs.FirstOrDefault();
        if (program is null) { body.Add(NativeTheme.Body(PlayText(_inspectRccAttack
            ? "No Targeting copy is saved directly under this RCC. Review the RCC loadout in Before Run."
            : "Assign an owned matching Targeting copy in Before Run."))); return; }
        _attackProgram = program.Id;
        DronePicker("Assigned Targeting copy", "program", programs.Select(p => PlayFormat("{0} · Rating {1} · {2:D}", p.Model, p.Rating, p.Id)).ToArray(),
            Array.IndexOf(programs, program), i => _attackProgram = programs[i].Id);
        var source = frame.Catalog!.Autosofts!.Attacks?.SingleOrDefault(s => s.DroneId == drone.Id && s.WeaponId == weapon.Id);
        if (source is not null)
        {
            body.Add(NativeTheme.Body(PlayFormat("Source Pilot: {0} · Targeting: {1} · Accuracy limit: {2}", source.Pilot?.ToString() ?? PlayText("unavailable"), program.Rating, source.Accuracy?.ToString() ?? PlayText("unavailable"))));
            var ranges = source.Ranges;
            DronePicker("Target range", "range", new[] { PlayText("Choose range") }.Concat(ranges.Select(r =>
                PlayFormat("{0}: {1}{2}–{3} m · {4:+0;-0;0} dice", PlayText(r.Name), (r.Name == "short" ? "" : ">"), r.Minimum, r.Maximum, r.Modifier))).ToArray(),
                ranges.ToList().FindIndex(r => r.Name == _attackRange) + 1,
                i => _attackRange = i == 0 ? null : ranges[i - 1].Name, resetRunning: false);
        }
        if (console is not null)
        {
            var selectedConsole = console;
            ButtonAction("Preview RCC Targeting", "sr5-local-play-drone-review", async () =>
            {
                var context = Capture();
                _droneAttackReview = null;
                var review = await coordinator.ReviewDroneAttackLoadoutAsync(frame, new(drone.Id, weapon.Id, program.Id)
                    { ConsoleId = selectedConsole.Id, Range = _attackRange }, CancellationToken.None, playFrame.Snapshot);
                if (context is not null && Capture() == context && presenter.IsCurrent(playFrame) && ReferenceEquals(_droneAttackGear, frame))
                {
                    _droneAttackReview = review;
                    _rccTargetingReviewFrame = playFrame;
                }
            });
            if (ReferenceEquals(_rccTargetingReviewFrame, playFrame) && _droneAttackReview is { RccInspection: not null } shared)
            {
                RenderAttackReview(shared, sharedTargeting: true);
                if (shared is { AttackBlocker: null, DicePool: > 0 and <= 100, Source.AttackReady: true })
                    OfferRoll(shared);
            }
            return;
        }
        body.Add(NativeTheme.Body(PlayText("Standard autonomous SS/SA attack test: local Targeting only, no RCC sharing, sensor targeting, smartgun bonus or recoil. Apply situational modifiers at the table; this test does not spend ammunition or resolve a target's defense."), NativeTheme.Muted));
        DronePicker("Running programs for this test", "running", [PlayText("Choose running programs"),
            PlayText("Run this Targeting copy locally; all other programs stopped; no RCC sharing")],
            _runTargetingLocally ? 1 : 0, i => _runTargetingLocally = i == 1, resetRunning: false);
        ButtonAction("Preview autonomous attack test", "sr5-local-play-drone-review", async () =>
        {
            var context = Capture();
            _droneAttackReview = null;
            var review = await coordinator.ReviewDroneAttackLoadoutAsync(frame, new(drone.Id, weapon.Id, program.Id)
                { RunLocallyAlone = _runTargetingLocally, Range = _attackRange }, CancellationToken.None);
            if (context is not null && Capture() == context && ReferenceEquals(_droneAttackGear, frame)) _droneAttackReview = review;
        });
        if (_droneAttackReview is not { } reviewed) return;
        var identities = NativeTheme.Body(PlayFormat("{0} · {1}\n{2} · Rating {3}\n", drone.Name, weapon.Name, program.Model, program.Rating)
            + PlayFormat("Drone source: {0:D}\nWeapon source: {1:D}\nTargeting source: {2:D}", drone.SourceId, weapon.SourceId, program.SourceId));
        identities.AutomationId = "sr5-local-play-drone-identities";
        body.Add(identities);
        var status = NativeTheme.Body(PlayText(reviewed.LoadoutMatches
            ? "The saved Targeting copy matches this installed weapon. Running programs are chosen explicitly for this test."
            : "This loadout cannot be used for an autonomous attack."));
        status.AutomationId = "sr5-local-play-drone-loadout-status";
        body.Add(status);
        RenderAttackReview(reviewed, sharedTargeting: false);
        if (reviewed.CanRoll) OfferRoll(reviewed);

        void RenderAttackReview(SessionDroneAttackLoadoutReview review, bool sharedTargeting)
        {
            // Core's validated pool is useful even when ammunition or firing mode blocks the attack.
            // Never reconstruct a pool from catalog facts or let a preview authorize a roll.
            if (review.LoadoutMatches && review is { DicePool: > 0 and <= 100, Source.CanPreview: true, Program: not null }
                && CharacterCareerGearEquipmentTransaction.Same(review.Binding, frame.Catalog!.Binding))
            {
                var preview = NativeTheme.Body(PlayFormat(sharedTargeting
                    ? "RCC Targeting preview: {0} Pilot + {1} Targeting with range modifier = {2} dice [Accuracy {3}]."
                    : "Autonomous attack preview: {0} Pilot + {1} Targeting with range modifier = {2} dice [Accuracy {3}].",
                    review.Source.Pilot, review.Program.Rating, review.DicePool, review.Source.Accuracy));
                preview.AutomationId = "sr5-local-play-drone-attack-preview";
                body.Add(preview);
            }
            var readiness = NativeTheme.Body(PlayFormat("Attack readiness: {0}", PlayText(review.AttackBlocker
                ?? ((sharedTargeting ? review.Source?.AttackReady == true : review.CanRoll)
                    ? "Ready for an attack test." : "Attack unavailable."))));
            readiness.AutomationId = "sr5-local-play-drone-attack-blocker";
            body.Add(readiness);
        }

        void OfferRoll(SessionDroneAttackLoadoutReview accepted)
        {
            ButtonAction("Roll once and record attack test", "sr5-local-play-drone-roll", async () =>
            {
                if (!presenter.IsCurrent(playFrame) || !ReferenceEquals(_droneAttackReview, accepted)) return;
                // Consume this preview before any await. A new request always needs another explicit review.
                _droneAttackReview = null; _runTargetingLocally = false;
                bool shared = accepted.Selection.ConsoleId.HasValue;
                var current = await coordinator.ReviewDroneAttackLoadoutAsync(frame, accepted.Selection, CancellationToken.None,
                    shared ? playFrame.Snapshot : null);
                if (!presenter.IsCurrent(playFrame) || !CharacterCareerGearEquipmentTransaction.Same(current, accepted))
                    throw new InvalidOperationException("The attack inputs changed. Preview the current drone again.");
                if (shared)
                    await presenter.RollSharedDroneAttackAsync(playFrame, current, frame.Catalog!, CancellationToken.None);
                else
                    await presenter.RollDroneAttackAsync(playFrame, current, CancellationToken.None);
                _notice = PlayText("Attack tests do not spend ammunition. Reload current local play, then use the separate reviewed fire action or read drone equipment again to review its ammunition.");
            });
        }
    }

    private void DronePicker(string title, string id, string[] items, int selected, Action<int> change, bool resetRunning = true)
    {
        var picker = new Picker { Title = PlayText(title), AutomationId = "sr5-local-play-drone-" + id };
        foreach (var item in items) picker.Items.Add(item);
        picker.SelectedIndex = selected;
        SemanticProperties.SetDescription(picker, PlayText(title));
        var generation = _renderGeneration;
        var context = Capture();
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (_working || generation != _renderGeneration || context is null || Capture() != context
                || _droneAttackGear is null || !coordinator.IsBeforeRunGearCurrent(_droneAttackGear)
                || picker.SelectedIndex < 0 || picker.SelectedIndex >= items.Length) return;
            change(picker.SelectedIndex);
            _maneuverReview = null;
            if (resetRunning) { _runTargetingLocally = false; _maneuverRunning = false; _attackRange = null; }
            _droneAttackReview = null; Render();
        };
        body.Add(picker);
    }
}
