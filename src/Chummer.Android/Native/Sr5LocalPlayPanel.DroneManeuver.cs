using Chummer.Application.Session;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private bool _reviewManeuver, _maneuverRunning, _maneuverScene, _maneuverShared;
    private Guid? _maneuverProgram, _maneuverConsole;
    private string? _maneuverNotice;
    private int _maneuverThreshold, _maneuverTerrain = -1;
    private SessionDroneManeuverReview? _maneuverReview;
    private Sr5BeforeRunGearFrame? _maneuverGear;
    private Sr5LocalPlayFrame? _maneuverPlay;
    private Guid? _maneuverDrone;

    private void ClearDroneManeuver()
    {
        _reviewManeuver = false;
        ResetDroneManeuverInputs();
        _maneuverGear = null; _maneuverPlay = null; _maneuverDrone = null;
    }

    private void ResetDroneManeuverInputs()
    {
        _maneuverRunning = _maneuverScene = _maneuverShared = false;
        _maneuverProgram = _maneuverConsole = null; _maneuverReview = null; _maneuverNotice = null;
        _maneuverThreshold = 0; _maneuverTerrain = -1;
    }

    private void RenderDroneManeuver(Sr5BeforeRunGearFrame gear, CharacterDroneAutosoftDrone drone,
        Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame play)
    {
        // A saved choice never crosses a runner/loadout, refreshed Play frame or drone.
        if (!ReferenceEquals(_maneuverGear, gear) || !ReferenceEquals(_maneuverPlay, play)
            || _maneuverDrone != drone.Id)
        {
            ResetDroneManeuverInputs();
            _maneuverGear = gear; _maneuverPlay = play; _maneuverDrone = drone.Id;
        }
        ManeuverText("Ordinary autonomous Maneuvering: Pilot + model-matched Maneuvering [Handling], against the GM threshold plus terrain. Outside initiative only.", "scope");
        ManeuverText("Drone: {0} · {1:D}\nDrone source: {2:D}", "drone-identity", drone.Name, drone.Id, drone.SourceId);
        DronePicker("Autosoft source", "maneuver-source", [PlayText("Drone-local Maneuvering"), PlayText("Saved RCC sharing")],
            _maneuverShared ? 1 : 0, i =>
            {
                _maneuverShared = i == 1; _maneuverProgram = _maneuverConsole = null;
                _maneuverScene = false; _maneuverNotice = null;
            });
        CharacterRccAutosoftConsole? console = null;
        SessionRccConfigurationState? configuration = null;
        if (_maneuverShared)
        {
            // These are saved roster choices, never client-calculated sharing authority.
            // A second record for one console is ambiguous and must not pick a winner.
            var states = (play.Snapshot.Play?.RccConfiguration?.Configurations ?? [])
                .GroupBy(s => s.Selection.ConsoleId).Where(g => g.Count() == 1).Select(g => g.Single())
                .Where(s => s.Selection.DroneId == drone.Id && s.Selection.ConnectedDroneIds.Contains(drone.Id)).ToArray();
            var consoles = (gear.Catalog?.Autosofts?.Consoles ?? [])
                .Where(c => states.Any(s => s.Selection.ConsoleId == c.Id)).ToArray();
            console = consoles.FirstOrDefault(c => c.Id == _maneuverConsole) ?? consoles.FirstOrDefault();
            if (console is null)
            {
                ManeuverText("No current saved RCC setup is available for this drone. Prepare its device setup in Before Run, then reload Play and drone equipment.", "shared-unavailable");
                return;
            }
            _maneuverConsole = console.Id;
            configuration = states.Single(s => s.Selection.ConsoleId == console.Id);
            DronePicker("Saved RCC", "maneuver-rcc", consoles.Select(c => $"{c.Name} · {c.Id:D}").ToArray(),
                Array.IndexOf(consoles, console), i =>
                { _maneuverConsole = consoles[i].Id; _maneuverProgram = null; _maneuverScene = false; _maneuverNotice = null; });
            ManeuverText("RCC: {0} · {1:D}\nRCC source: {2:D}", "rcc-identity", console.Name, console.Id, console.SourceId);
            if (console.Blocker is not null) ManeuverText(console.Blocker, "rcc-status");
            ManeuverSetup(configuration, "saved-setup");
            if (configuration.Selection.LocalProgramIds.Count != 0)
                ManeuverText("The saved RCC setup still runs local drone programs. Stop them in Before Run and save the device setup before reviewing shared Maneuvering. Equipped copies stay installed.", "local-programs");
        }
        var copies = (console?.Copies ?? drone.Assigned)
            .Where(p => p.SourceId == RunnerSessionCoordinator.ManeuveringSourceId
                && (configuration is null || configuration.Selection.RunningAutosofts.Any(r => r.ProgramId == p.Id && r.WeaponId is null)))
            .ToArray();
        var copy = copies.FirstOrDefault(p => p.Id == _maneuverProgram) ?? copies.FirstOrDefault();
        if (copy is null)
        {
            ManeuverText(_maneuverShared
                ? "No Maneuvering copy is running in this saved RCC setup. Review its device setup in Before Run, then reload Play and drone equipment."
                : "No Maneuvering copy is assigned to this drone. Review its loadout in Before Run.", "copy-status");
            return;
        }
        _maneuverProgram = copy.Id;
        ManeuverText("Autosoft source: {0}", "source-identity", PlayText(_maneuverShared ? "Saved RCC sharing" : "Drone-local Maneuvering"));
        ManeuverText("Program: {0} · {1} · Rating {2} · {3:D}\nProgram source: {4:D}", "program-identity",
            copy.Name, copy.Model, copy.Rating, copy.Id, copy.SourceId);
        if (copy.Blocker is not null) ManeuverText(copy.Blocker, "program-status");
        var copyLabels = new Dictionary<Guid, string>();
        foreach (var group in copies.GroupBy(p => (p.Model, p.Rating)))
        {
            int number = 0;
            bool multiple = group.Count() > 1;
            foreach (var item in group.OrderBy(p => p.Id))
            {
                copyLabels[item.Id] = multiple
                    ? PlayFormat("{0} · Rating {1} · Copy {2}", item.Model, item.Rating, ++number)
                    : PlayFormat("{0} · Rating {1}", item.Model, item.Rating);
            }
        }
        DronePicker(_maneuverShared ? "Maneuvering running on saved RCC" : "Locally installed Maneuvering", "maneuver-program",
            copies.Select(p => copyLabels[p.Id]).ToArray(), Array.IndexOf(copies, copy),
            i => { _maneuverProgram = copies[i].Id; _maneuverNotice = null; });
        DronePicker("GM base threshold", "maneuver-threshold", new[] { PlayText("Choose threshold") }.Concat(Enumerable.Range(1, 100).Select(n => n.ToString())).ToArray(),
            _maneuverThreshold, i => _maneuverThreshold = i, resetRunning: false);
        DronePicker("Terrain", "maneuver-terrain", [PlayText("Choose terrain"), PlayText("Open (+0)"), PlayText("Light (+1)"), PlayText("Restricted (+2)"), PlayText("Tight (+4)")],
            _maneuverTerrain + 1, i => _maneuverTerrain = i - 1, resetRunning: false);
        DronePicker("Running programs for this test", "maneuver-running", [PlayText("Choose running programs"), PlayText(_maneuverShared
                ? "Use this saved RCC sharing roster; all local drone programs stopped; keep installed gear equipped"
                : "Run this local Maneuvering alone; stop all others; no RCC sharing")],
            _maneuverRunning ? 1 : 0, i => { _maneuverRunning = i == 1; _maneuverNotice = null; }, resetRunning: false);
        DronePicker("Scene and control", "maneuver-scene", [PlayText("Confirm scene"), PlayText("Outside initiative; aware autonomous Pilot; understood command; clear conditions; no control override")],
            _maneuverScene ? 1 : 0, i => _maneuverScene = i == 1, resetRunning: false);
        ButtonAction("Review Maneuvering test", "sr5-local-play-drone-maneuver-review", async () =>
        {
            var context = Capture();
            _maneuverReview = null; _maneuverNotice = null;
            if (_maneuverShared && !_maneuverRunning)
            {
                _maneuverNotice = "Confirm use of the saved RCC sharing roster with all local drone programs stopped. Installed gear stays equipped.";
                return;
            }
            var selection = new SessionDroneManeuverSelection(new(drone.Id, copy.Id, console?.Id,
                CharacterDroneManeuverControl.Autonomous, CharacterDroneManeuverLimit.Handling,
                _maneuverThreshold, (CharacterDroneManeuverTerrain)_maneuverTerrain,
                _maneuverScene, _maneuverScene, _maneuverScene, _maneuverScene), !_maneuverShared && _maneuverRunning, _maneuverScene);
            var reviewed = await coordinator.ReviewDroneManeuverAsync(gear, presenter, play, selection);
            if (context is not null && Capture() == context && presenter.IsCurrent(play)
                && ReferenceEquals(_droneAttackGear, gear) && ReferenceEquals(_maneuverGear, gear)
                && ReferenceEquals(_maneuverPlay, play)) _maneuverReview = reviewed;
        }, readOnly: true);
        if (_maneuverNotice is not null) ManeuverText(_maneuverNotice, "unavailable");
        if (_maneuverReview is not { } review) return;
        ButtonAction("Cancel Maneuvering review", "sr5-local-play-drone-maneuver-cancel", () =>
        { _maneuverReview = null; _maneuverRunning = false; return Task.CompletedTask; }, readOnly: true);
        if (!review.CanRoll) { ManeuverText(review.Blocker ?? "Maneuvering unavailable.", "unavailable"); return; }
        ManeuverText("Pilot {0} + Maneuvering {1} = {2} dice [Handling {3}] · Threshold {4}", "pool-limit",
            review.Basis.Pilot, review.Basis.Maneuvering, review.Basis.DicePool, review.Basis.Handling, review.Basis.Threshold);
        ManeuverText("GM base threshold {0} · Terrain {1}", "reviewed-terrain", review.Basis.Selection.BaseThreshold,
            PlayText(review.Basis.Selection.Terrain.ToString()));
        if (review.RccConfiguration is { } acceptedSetup) ManeuverSetup(acceptedSetup, "reviewed-setup");
        ManeuverText(review.Selection.Basis.ConsoleId is not null
            ? "Confirm one Maneuvering test using only this saved RCC sharing roster, with all local drone programs stopped. Installed gear stays equipped."
            : "Confirm one Maneuvering test using this local copy alone, with all other programs stopped and no RCC sharing.", "confirmation");
        ButtonAction("Roll once and record Maneuvering", "sr5-local-play-drone-maneuver-roll", async () =>
        {
            if (!ReferenceEquals(_maneuverReview, review) || !presenter.IsCurrent(play)) return;
            _maneuverReview = null; _maneuverRunning = false;
            await coordinator.ConfirmDroneManeuverAsync(gear, presenter, play, review);
        });
    }

    private void ManeuverSetup(SessionRccConfigurationState setup, string id)
        => ManeuverText("Saved RCC setup: Sharing {0} · Noise reduction {1} · Local programs running {2}\nSetup {3}", id,
            setup.Selection.Sharing, setup.Selection.NoiseReduction, setup.Selection.LocalProgramIds.Count, setup.Digest);

    private void ManeuverText(string text, string id, params object?[] values)
    {
        var label = NativeTheme.Body(values.Length == 0 ? PlayText(text) : PlayFormat(text, values));
        label.AutomationId = "sr5-local-play-drone-maneuver-" + id;
        body.Add(label);
    }
}
