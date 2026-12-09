using System.Globalization;
using Chummer.Application.Session;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private void RenderVehicleFields5393(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame)
    {
        void Field(string key, string label, bool number = false) => ElementalEntry5369(presenter, frame, key, label, number);
        void Choice(string key, string label, params string[] choices) => ElementalChoice5369(presenter, frame, key, label, choices);
        void ConditionFields()
        {
            Field("physical-max", "Acting character physical maximum", true); Field("stun-max", "Acting character stun maximum", true);
            Field("physical", "Current physical damage", true); Field("stun", "Current stun damage", true);
        }
                        Field("driver", "Driver or autonomous Pilot identity"); Choice("pilot-skill", "Applicable source skill (SR5:146–147)", Enum.GetValues<SessionPlayPilotSkill>().Select(SessionPlayElementalFollowups.PilotSkillName5393).ToArray());
                        Choice("control", "Control mode", "Manual", "Onboard AR", "Remote AR", "Remote cold-sim", "Remote hot-sim", "Jumped-in cold-sim", "Jumped-in hot-sim", "Autonomous Pilot");
                        Field("skill", "Applicable skill (including specialization); Core checks whether 0 may default; autonomous requires Maneuvering", true);
                        Field("reaction", "Driver Reaction or autonomous Pilot rating", true);
                        Field("handling", "Current terrain Handling before damage, AR/VR and control rig adjustments", true);
                        Field("vehicle-body", "Vehicle Body", true); Field("vehicle-damage", "Current standard physical damage boxes", true);
                        Choice("drone", "Vehicle monitor type", "Vehicle", "Ordinary drone");
                        Field("speed", "Current speed in metres per Combat Turn (table context)", true);
                        Field("terrain", "Actual terrain and hazard"); Field("base-threshold", "GM difficulty threshold for this contact and speed", true);
                        Field("terrain-modifier", "Terrain threshold increase", true);
                        Field("dice-modifier", "Other net dice modifier (signed; include visibility/light/noise)", true);
                        Field("modifier-reason", "Rules and table rationale for modifiers and difficulty");
                        if (ElementalValue5369("control") is "5" or "6") Field("rig", "Installed control rig rating", true);
                        if (ElementalValue5369("control") == "6") body.Add(NativeTheme.Body(Text("Core applies the adopted hot-sim rule. Review the calculated pool before recording hits."), NativeTheme.Muted));
                        if (ElementalValue5369("control") is "2" or "3" or "4") Field("data-processing", "Controlling device Data Processing", true);
                        if (ElementalValue5369("control") != "7") ConditionFields();
                        Choice("aware", "Pilot awareness of this contact", "Aware: roll test", "Unaware or incapacitated: no test possible");
                        Choice("ordinary", "Standard wounds and vehicle monitor; no Edge or glitch", "Confirmed", "Special context — leave open");
                        Choice("collision", "Table consequence if control is not retained", "Collision course: crash", "Uncontrolled, no collision yet");
                        Field("failure-decision", "Table collision-course or uncontrolled-motion decision");
    }
    private SessionPlayVehicleTestInput ElementalVehicleTest5393()
        {
            string V(string key) => ElementalValue5369(key);
            int N(string key) => ElementalInt5369(key);
            decimal D(string key) => Sr5PlayDecimalInput.Parse(V(key));
            bool Ordinary() => N("ordinary") == 0;
            SessionPlayFollowupCondition Condition() => new(N("physical-max"), N("stun-max"), N("physical"), N("stun"));
            var control = (SessionPlayVehicleControl)N("control");
            bool jumped = control is SessionPlayVehicleControl.JumpedCold or SessionPlayVehicleControl.JumpedHot;
            bool remote = control is SessionPlayVehicleControl.RemoteAr or SessionPlayVehicleControl.RemoteCold or SessionPlayVehicleControl.RemoteHot;
            return new(V("driver"), SessionPlayElementalFollowups.PilotSkillName5393((SessionPlayPilotSkill)N("pilot-skill")), control, N("skill"), N("reaction"), N("handling"),
                N("vehicle-body"), N("drone") == 1, N("vehicle-damage"), jumped ? N("rig") : 0,
                remote ? N("data-processing") : 0, int.Parse(V("dice-modifier"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
                N("base-threshold"), N("terrain-modifier"), D("speed"), V("terrain"), V("modifier-reason"), N("aware") == 0,
                Ordinary(), N("collision") == 0, V("failure-decision"), null)
                { PilotSkill = (SessionPlayPilotSkill)N("pilot-skill"), Condition = control == SessionPlayVehicleControl.Autonomous ? null : Condition(),
                    JumpedHotSimBonus = 0 };
        }

    private static SessionPlayElementalAction[] CollisionActions5393(SessionPlayCrashIncident x)
    {
        var actions = new List<SessionPlayElementalAction>();
        if (x.Collided && !x.VehicleResistanceRecorded) actions.Add(SessionPlayElementalAction.CollisionDamage);
        if (x.VehicleResistanceRecorded && x.Occupants.Count < x.OccupantCount) actions.Add(SessionPlayElementalAction.PassengerResistance);
        if (x.Occupants.Any(p => !SessionPlayElementalFollowups.ComposureResolved5401(p)
            || p.Input.OwnedCharacterId is not null && p.ComposureState != SessionPlayCrashComposureState.NotApplicableDead)) actions.Add(SessionPlayElementalAction.CrashComposure);
        if (!x.MovementResolved) actions.Add(SessionPlayElementalAction.UncontrolledMovement);
        if (x.Occupants.Any(p => p.Input.OwnedCharacterId is not null && p.Damage > 0 && !p.AppliedToOwnedRunner))
            actions.Add(SessionPlayElementalAction.ApplyOwnedCrashDamage);
        return actions.ToArray();
    }
    private void RenderCollisionFields5393(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame, SessionPlayElementalEffect effect)
    {
        var incident = effect.Incident!;
        void Field(string key, string label, bool number = false) => ElementalEntry5369(presenter, frame, key, label, number);
        void Choice(string key, string label, params string[] choices) => ElementalChoice5369(presenter, frame, key, label, choices);
        switch (_elementalAction)
        {
            case SessionPlayElementalAction.CollisionDamage:
                body.Add(NativeTheme.Body($"Retained vehicle Body {incident.OriginalTest.Body}, prior damage {incident.PriorVehicleDamage ?? incident.OriginalTest.VehicleDamage}. Core derives crash DV, AP −6 and resistance."));
                Field("crash-armor", "Chassis Armor at collision", true);
                Field("occupant-count", "Total occupants caught in crash, including onboard driver (0 if empty)", true);
                Choice("complete-roster", "All occupants and onboard driver counted", "Confirmed", "Incomplete — leave open");
                Field("roster-decision", "Roster identities/seat references and table context"); break;
            case SessionPlayElementalAction.PassengerResistance:
                body.Add(NativeTheme.Body($"Resolve every one of {incident.OccupantCount} occupants. Recorded seat indexes: {string.Join(", ", incident.Occupants.Select(p => p.Input.Index))}."));
                Field("occupant-index", "Fixed occupant/seat index (1 through declared count)", true);
                Field("actor", "Occupant identity including onboard driver if applicable");
                Field("body", "Occupant Body", true); Field("armor", "Occupant Armor", true);
                Field("charisma", "Charisma", true); Field("willpower", "Willpower", true);
                Field("physical-max", "Physical monitor maximum", true); Field("stun-max", "Stun monitor maximum", true);
                Field("physical", "Physical damage immediately before crash", true); Field("stun", "Stun damage immediately before crash", true);
                Field("passenger-excess-stun", "Retained unpaired excess Stun before crash (0 or 1; blank means 0)", true);
                Field("passenger-overflow", "Physical overflow immediately before crash (0 if none)", true);
                Field("overflow-modifier", "Source overflow allowance modifier, signed (0 for standard Body allowance)", true);
                Choice("passenger-stabilized", "Existing overflow treatment", "No stabilized overflow", "Already stabilized by actual treatment");
                Choice("ordinary", "Standard resistance/condition rules, no special immunity, Edge or glitch", "Confirmed", "Special context — leave open");
                Choice("occupant-role", "Occupant role", "Passenger", "Retained onboard driver");
                Choice("owned-passenger", "Identity binding", "External table occupant (never mutate)", "This owned runner; apply damage separately"); break;
            case SessionPlayElementalAction.CrashComposure:
                Field("occupant-index", "Retained occupant index requiring Composure", true);
                foreach (var occupant in incident.Occupants)
                    body.Add(NativeTheme.Body($"Seat {occupant.Input.Index}: {occupant.Input.Actor}; {SessionPlayElementalFollowups.CrashConditionSummary5401(SessionPlayElementalFollowups.PassengerCondition5401(occupant))}; Composure {occupant.ComposureState}."));
                Choice("composure-followup", "Composure or actual recovery result", "Roll if conscious / record incapacity without a roll",
                    "Record actual stabilization", "Record actual healing", "Record one unattended Body-minute interval");
                if (ElementalValue5369("composure-followup") is "1" or "2" or "3")
                {
                    Field("recovery-physical", "Physical damage after the recorded treatment/interval", true);
                    Field("recovery-stun", "Stun damage after the recorded treatment/interval", true);
                    Field("recovery-excess-stun", "Retained unpaired excess Stun after treatment (0 or 1; lowering Stun clears it)", true);
                    Field("recovery-overflow", "Physical overflow after the recorded treatment/interval", true);
                    Choice("recovery-stabilized", "Resulting overflow", "No stabilized overflow", "Stabilized overflow remains");
                    Field("recovery-gm", "GM / treatment adjudicator");
                    Field("recovery-evidence", "Actual treatment method, resolved result and table evidence (not a requested automatic heal)");
                    if (ElementalValue5369("composure-followup") == "3") Field("recovery-minutes", "Elapsed unattended minutes (exactly this actor's Body)", true);
                    Choice("recovery-owned", "Owned runner recovery write", "External occupant: record only", "Explicitly apply this actual result to this owned runner");
                    body.Add(NativeTheme.Body("Owned crash damage must be applied first. Review and confirm this recovery separately. Core checks prior monitors, overflow and the permitted transition; this records an already resolved table treatment, not a healing roll."));
                }
                else
                {
                    Choice("composure-timing", "Timing for a recovered occupant (GM adjudicates)", "Initial test / still incapacitated",
                        "GM: test now after recovery", "GM: consequence interval elapsed while incapacitated");
                    if (ElementalValue5369("composure-timing") is "1" or "2")
                    {
                        Field("composure-turns", "Combat Turns elapsed since the crash", true);
                        Field("composure-gm", "GM deciding the timing"); Field("composure-ruling", "GM timing ruling and evidence");
                    }
                    body.Add(NativeTheme.Body("Core uses retained Charisma, Willpower and post-crash wounds; threshold 4. An incapacitated actor receives no roll or success: confirm the deferred state, record treatment, then return here when conscious. Death is recorded without a test. The GM must decide the timing after recovery; elapsed consequences are not recorded as a successful roll."));
                }
                break;
            case SessionPlayElementalAction.UncontrolledMovement:
                body.Add(NativeTheme.Body($"Next movement action {incident.MovementTurn + 1}. Retained speed {incident.SpeedMetersPerTurn} m/turn; heading {incident.Heading}."));
                var anchor = SessionPlayElementalFollowups.CollisionTimingAnchor5411(incident, frame.ElementalEffects!.History);
                var previous = incident.MovementTiming;
                string since = anchor.Basis == SessionPlayCrashTimeBasis.DriverComposure ? "the retained driver's Composure test"
                    : anchor.Basis == SessionPlayCrashTimeBasis.Collision ? "this collision" : "this uncontrolled incident";
                body.Add(NativeTheme.Body($"Time reference: {since}, {incident.Vehicle}, collision {incident.CollisionNumber}. "
                    + (previous is not null && previous.Basis == anchor.Basis && previous.AnchorId == anchor.AnchorId
                        ? $"Last confirmed elapsed time: {previous.ElapsedCombatTurns} Combat Turns. " : "No elapsed time confirmed for this reference yet. ")
                    + "Enter completed Combat Turns. Use 0 for the same turn as the reference; repeated actions do not advance time."));
                Field("movement-elapsed-turns", $"Completed Combat Turns since {since}", true);
                Field("movement-time-gm", "GM / time adjudicator"); Field("movement-time-evidence", "Actual elapsed-time ruling and table evidence");
                if (incident.Collided && !incident.VehicleResistanceRecorded)
                    body.Add(NativeTheme.Body("Resolve this collision's chassis damage before requesting autopilot takeover."));
                if (!SessionPlayElementalFollowups.CollisionChassisOperable5411(incident))
                    body.Add(NativeTheme.Body("Chassis is inoperable: driver and autopilot cannot regain driving control. Record actual coasting, collision or a confirmed stop; enabling the Pilot does not stop the vehicle."));
                Choice("movement-decision", "Outcome of this movement interval", "Driver attempts to regain control", "Enabled autopilot takes over", "Continue uncontrolled", "Vehicle has stopped", "Collision on retained trajectory");
                Field("heading", "Actual last heading/location"); Field("movement-speed", "Actual speed in metres per Combat Turn", true);
                Choice("accelerator", "Accelerator", "Not locked", "Locked");
                Field("pilot-rating", "Vehicle Pilot rating (0 if absent)", true);
                Choice("pilot-enabled", "Autopilot program", "Disabled/absent", "Enabled");
                Field("movement-decision-note", "Table movement, collision or stop evidence");
                if (ElementalValue5369("movement-decision") == "0")
                {
                    body.Add(NativeTheme.Body("Re-enter the same retained driver, vehicle and skill; use current conditions, damage and modifiers. Core checks identity and derives the control test. Core adds onboard uncontrolled −2 and retained driver Composure penalties. Do not include those again in other modifiers."));
                    RenderVehicleFields5393(presenter, frame);
                }
                break;
            case SessionPlayElementalAction.ApplyOwnedCrashDamage:
                Field("occupant-index", "Retained owned-runner occupant index", true);
                Choice("apply-review", "Pending damage review", "Apply the originally reviewed transition",
                    "Refresh and review damage against current health");
                body.Add(NativeTheme.Body("If other damage changed your health, refresh this screen and choose a new review. The original resistance, hits and crash damage remain fixed. Review both condition changes before confirming once. Resolve any pending original operation before starting a replacement review."));
                Choice("apply-owned", "Apply this occupant’s calculated crash damage to this runner’s local monitor", "Explicitly apply", "Cancel — do not apply");
                body.Add(NativeTheme.Body("This is a separate monitor mutation. Core checks owned identity, current monitor values, source binding and once-only incident state. Review the before/after Physical, Stun, overflow and incapacity state. Stun conversion and overflow are retained with this separately confirmed write.")); break;
        }
    }
    private SessionPlayElementalCommand CollisionCommand5393(Sr5LocalPlayFrame frame, SessionPlayElementalEffect effect, SessionPlayElementalCommand c)
    {
        int N(string key) => ElementalInt5369(key);
        string V(string key) => ElementalValue5369(key);
        decimal D(string key) => Sr5PlayDecimalInput.Parse(V(key));
        var incident = effect.Incident!;
        SessionPlayCrashCondition OwnedCondition() => SessionPlayElementalFollowups.SnapshotOwnedCondition5425(
            frame.Snapshot, frame.Context.Owner.Owner.NormalizedValue);
        int ExpectedOverflow() => frame.Snapshot.Play?.Condition5412?.Current.Overflow
            ?? SessionPlayElementalFollowups.LastOwnedCrashWrite5401(frame.ElementalEffects!.History,
                frame.Context.CharacterId, frame.Context.Owner.Owner.NormalizedValue)?.After.Overflow ?? 0;
        int Current(string track) => frame.Snapshot.Trackers.Single(t => t.Definition.TrackerId == track).CurrentValue;
        SessionPlayCrashMovementTiming MovementTiming()
        {
            var anchor = SessionPlayElementalFollowups.CollisionTimingAnchor5411(incident, frame.ElementalEffects!.History);
            return new(1, anchor.Basis, anchor.AnchorId, N("movement-elapsed-turns"), V("movement-time-gm"), V("movement-time-evidence"));
        }
        SessionPlayComposureInput Composure()
        {
            int mode = N("composure-followup"), index = N("occupant-index");
            if (mode == 0)
            {
                int timing = N("composure-timing");
                if (timing is < 0 or > 2) throw new InvalidOperationException("Choose Composure timing.");
                return new(index, null) { IncapacityRuling = timing == 0 ? null : new(
                    (SessionPlayCrashComposureTiming)(timing - 1), N("composure-turns"), V("composure-gm"), V("composure-ruling")) };
            }
            if (mode is < 1 or > 3) throw new InvalidOperationException("Choose a recovery result.");
            var occupant = incident.Occupants.Single(p => p.Input.Index == index);
            var before = occupant.Input.OwnedCharacterId is not null ? OwnedCondition()
                : SessionPlayElementalFollowups.PassengerCondition5401(occupant);
            return new(index, null) { Recovery = new((SessionPlayCrashRecoveryKind)(mode - 1),
                new(before.PhysicalMaximum, before.StunMaximum, N("recovery-physical"), N("recovery-stun")),
                N("recovery-overflow"), N("recovery-stabilized") == 1, V("recovery-gm"), V("recovery-evidence"),
                mode == 3 ? N("recovery-minutes") : 0, N("recovery-owned") == 1,
                Current("physical"), Current("stun"), ExpectedOverflow())
                { ExcessStunRemainder = string.IsNullOrEmpty(V("recovery-excess-stun")) ? before.ExcessStunRemainder : N("recovery-excess-stun") } };
        }
        SessionPlayPassengerInput Passenger()
        {
            bool owned = N("owned-passenger") == 1;
            var health = owned ? OwnedCondition() : null;
            return new(N("occupant-index"), V("actor"), health?.Body ?? N("body"), N("armor"), N("charisma"), N("willpower"),
                health is null ? new(N("physical-max"), N("stun-max"), N("physical"), N("stun"))
                    : new(health.PhysicalMaximum, health.StunMaximum, health.Physical, health.Stun), N("ordinary") == 0,
                owned ? frame.Context.CharacterId : null, owned ? frame.Context.Owner.Owner.NormalizedValue : null, null) {
                    IsOnboardDriver = N("occupant-role") == 1,
                    PhysicalOverflow = health?.Overflow ?? N("passenger-overflow"),
                    OverflowModifier = health is null ? int.Parse(V("overflow-modifier"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)
                        : health.OverflowLimit - health.Body,
                    Stabilized = health?.Stabilized ?? (N("passenger-stabilized") == 1),
                    ExcessStunRemainder = health?.ExcessStunRemainder ?? (string.IsNullOrEmpty(V("passenger-excess-stun")) ? 0 : N("passenger-excess-stun")) };
        }
        return c.Action switch {
            SessionPlayElementalAction.CollisionDamage => c with { Collision = new(N("crash-armor"), N("occupant-count"), N("complete-roster") == 0, V("roster-decision"), null) },
            SessionPlayElementalAction.PassengerResistance => c with { Passenger = Passenger() },
            SessionPlayElementalAction.CrashComposure => c with { Composure = Composure() },
            SessionPlayElementalAction.UncontrolledMovement => c with { Movement = new(incident.MovementTurn + 1, (SessionPlayMovementDecision)N("movement-decision"),
                V("heading"), D("movement-speed"), N("accelerator") == 1, N("pilot-rating"), N("pilot-enabled") == 1, V("movement-decision-note"),
                N("movement-decision") == 0 ? ElementalVehicleTest5393() : null) { Timing = MovementTiming() } },
            SessionPlayElementalAction.ApplyOwnedCrashDamage => c with { OwnedCrashDamage = new(N("occupant-index"), frame.Context.CharacterId, frame.Context.Owner.Owner.NormalizedValue,
                frame.Snapshot.Trackers.Single(t => t.Definition.TrackerId == "physical").CurrentValue,
                frame.Snapshot.Trackers.Single(t => t.Definition.TrackerId == "stun").CurrentValue, N("apply-owned") == 0) { ExpectedOverflow = ExpectedOverflow(), ReviewRebase = V("apply-review") == "1" } },
            _ => throw new InvalidOperationException("No incident action selected.") };
    }
    private static string CollisionInputSummary5393(SessionPlayElementalCommand c) => c.Action switch {
        SessionPlayElementalAction.CollisionDamage => $"Incident {c.IncidentId}; chassis Armor {c.Collision!.Armor}, occupant count {c.Collision.OccupantCount}; {c.Collision.RosterDecision}; hits {c.Collision.Hits?.ToString() ?? "pending"}.",
        SessionPlayElementalAction.PassengerResistance => $"Seat {c.Passenger!.Index}: {c.Passenger.Actor}; Body {c.Passenger.Body}, Armor {c.Passenger.Armor}, Charisma {c.Passenger.Charisma}, Willpower {c.Passenger.Willpower}; {ElementalConditionSummary5369(c.Passenger.Condition)}; overflow {c.Passenger.PhysicalOverflow}; retained excess Stun {c.Passenger.ExcessStunRemainder}/1, allowance modifier {c.Passenger.OverflowModifier}, stabilized {c.Passenger.Stabilized}; owned {c.Passenger.OwnedCharacterId ?? "no"}; hits {c.Passenger.Hits?.ToString() ?? "pending"}.",
        SessionPlayElementalAction.CrashComposure => c.Composure!.Recovery is { } recovery
            ? $"Incident {c.IncidentId}; occupant {c.Composure.Index}: {recovery.Kind}; Physical {recovery.Condition.PhysicalDamage}, Stun {recovery.Condition.StunDamage}, overflow {recovery.PhysicalOverflow}; retained excess Stun {recovery.ExcessStunRemainder}/1, stabilized {recovery.Stabilized}. {recovery.Adjudicator}: {recovery.Evidence}. Elapsed minutes {recovery.ElapsedMinutes}; explicit owned write {recovery.ExplicitlyApplyOwned}; expected Physical {recovery.ExpectedPhysical}, Stun {recovery.ExpectedStun}, overflow {recovery.ExpectedOverflow}."
            : $"Incident {c.IncidentId}; occupant {c.Composure.Index}; Composure hits {c.Composure.Hits?.ToString() ?? "none: Core checks consciousness before offering a roll"}; GM timing {c.Composure.IncapacityRuling?.Timing}, elapsed turns {c.Composure.IncapacityRuling?.ElapsedCombatTurns}; {c.Composure.IncapacityRuling?.Adjudicator}: {c.Composure.IncapacityRuling?.Evidence}.",
        SessionPlayElementalAction.UncontrolledMovement => $"Retained vehicle incident; movement action {c.Movement!.Turn}; {c.Movement.Decision}; heading {c.Movement.Heading}, speed {c.Movement.SpeedMetersPerTurn}; Pilot {c.Movement.PilotRating}, enabled {c.Movement.PilotEnabled}; accelerator locked {c.Movement.AcceleratorLocked}; {c.Movement.TableDecision}. {(c.Movement.Timing is { } time ? $"GM time: {time.ElapsedCombatTurns} completed Combat Turns since {(time.Basis == SessionPlayCrashTimeBasis.DriverComposure ? "the driver’s retained Composure test" : time.Basis == SessionPlayCrashTimeBasis.Collision ? "this collision" : "this uncontrolled incident")}; {time.Adjudicator}: {time.Evidence}." : "Elapsed Combat Turns were not recorded for this saved movement.")} {ElementalVehicleSummary5381(c.Movement.Test)}",
        SessionPlayElementalAction.ApplyOwnedCrashDamage => $"Apply retained seat {c.OwnedCrashDamage!.Index} damage to owned runner {c.OwnedCrashDamage.CharacterId}; expected physical {c.OwnedCrashDamage.ExpectedPhysical}, stun {c.OwnedCrashDamage.ExpectedStun}, overflow {c.OwnedCrashDamage.ExpectedOverflow}; explicit permission {c.OwnedCrashDamage.ExplicitlyApply}. {(c.OwnedCrashDamage.ReviewRebase ? "Explicit replacement review against current health; original resistance and damage retained." : "Original reviewed transition.")}",
        _ => "Unsupported context remains open." };
}
