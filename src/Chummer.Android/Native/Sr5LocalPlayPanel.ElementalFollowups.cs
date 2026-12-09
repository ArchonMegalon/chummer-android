using System.Globalization;
using Chummer.Application.Session;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private string? _elementalId, _elementalRevision;
    private SessionPlayElementalAction? _elementalAction;
    private readonly Dictionary<string, string> _elementalFields = new(StringComparer.Ordinal);
    private void ClearElementalForm5369()
    { _elementalId = _elementalRevision = null; _elementalAction = null; _elementalFields.Clear(); }

    private void RenderElemental5369(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame)
    {
        body.Add(NativeTheme.Eyebrow(PlayText("Elemental follow-ups")));
        body.Add(NativeTheme.Body(PlayText("Local table calculations and decisions. Only the separate Apply owned crash damage action changes this runner’s local monitor; external actors and vehicles are never modified. Core previews vehicle tests and living, barrier or vehicle fire resistance. For burning objects, record the table’s material damage resolution before advancing the turn. Special protections, nonstandard wounds, Edge and glitched rolls need separate adjudication."), NativeTheme.Muted));
        if (frame.ElementalEffects is not { } effects)
        { body.Add(NativeTheme.Body(PlayText("No retained elemental follow-up is available."), NativeTheme.Muted)); return; }
        foreach (var h in effects.History.TakeLast(12)) RenderElementalOutcome5369(h, "sr5-local-play-elemental-history-" + h.EventId);
        if (presenter.Screen.ElementalReview is { } review)
        {
            body.Add(NativeTheme.Body($"{review.Before.Subject} · {review.Before.Source.SourceBook} {review.Before.Source.SourcePage} · {review.Before.Rules}"));
            body.Add(NativeTheme.Body(ElementalInputSummary5369(review.Command)));
            foreach (var roll in review.Rolls)
                body.Add(NativeTheme.Body($"{roll.Label}: {roll.Pool} dice" + (roll.Threshold is { } t ? $" · threshold {t}" : "") + (roll.Limit is { } limit ? $" · limit {limit}" : "") + $" · {roll.Rule}"));
            if (review.Outcome is { } outcome)
            {
                RenderElementalOutcome5369(outcome, "sr5-local-play-elemental-review", false);
                ButtonAction("Confirm local follow-up", "sr5-local-play-elemental-confirm", async () =>
                {
                    if (presenter.IsCurrent(frame) && await confirm(Text("Confirm table effect"), outcome.Summary + " " + Text(outcome.Input.Action == SessionPlayElementalAction.ApplyOwnedCrashDamage ? "Apply this exact retained damage to this owned runner’s local monitor?" : "Record this exact result locally? No character damage or equipment change is applied."))
                        && presenter.IsCurrent(frame))
                        await presenter.ConfirmElementalFollowupAsync(frame, review, true, CancellationToken.None);
                });
            }
            else
            {
                ElementalEntry5369(presenter, frame, "hits", "Hits from the displayed Core pool", true);
                ButtonAction("Review roll result", "sr5-local-play-elemental-hits-review", () => SubmitElemental5369(() =>
                {
                    int hits = ElementalInt5369("hits");
                    var c = review.Command;
                    c = c.Action switch {
                        SessionPlayElementalAction.CollisionDamage => c with { Collision = c.Collision! with { Hits = hits } },
                        SessionPlayElementalAction.PassengerResistance => c with { Passenger = c.Passenger! with { Hits = hits } },
                        SessionPlayElementalAction.CrashComposure => c with { Composure = c.Composure! with { Hits = hits } },
                        SessionPlayElementalAction.UncontrolledMovement => c with { Movement = c.Movement! with { Test = c.Movement.Test! with { Hits = hits } } },
                        SessionPlayElementalAction.FireTick => c with { FireTick = c.FireTick! with { Hits = hits } },
                        SessionPlayElementalAction.Extinguish => c with { Extinguish = c.Extinguish! with { Hits = hits } },
                        SessionPlayElementalAction.Spread => c with { Spread = c.Spread! with { Hits = hits } },
                        SessionPlayElementalAction.FireBarrierTick => c with { Barrier = c.Barrier! with { Hits = hits } },
                        SessionPlayElementalAction.FireVehicleTick => c with { BurningVehicle = c.BurningVehicle! with { Hits = hits } },
                        SessionPlayElementalAction.IceVehicle => c with { Vehicle = c.Vehicle! with { Test = c.Vehicle.Test! with { Hits = hits } } },
                        SessionPlayElementalAction.IceCrossing => c with { Crossing = c.Crossing! with { Hits = hits } },
                        _ => throw new InvalidOperationException("No roll is available.") };
                    return presenter.PreviewElementalFollowupAsync(frame, c, CancellationToken.None);
                }));
            }
            ButtonAction("Back to follow-up inputs", "sr5-local-play-elemental-back", () =>
            { presenter.CancelElementalReview(frame); _elementalFields.Remove("hits"); return Task.CompletedTask; });
            ButtonAction("Cancel follow-up", "sr5-local-play-elemental-cancel", () =>
            { presenter.CancelElementalReview(frame); ClearElementalForm5369(); return Task.CompletedTask; });
            return;
        }
        var selected = effects.Effects.SingleOrDefault(e => e.EffectId == _elementalId && e.Revision == _elementalRevision && e.Active);
        if (selected is null)
        {
            ClearElementalForm5369();
            foreach (var effect in effects.Effects)
            {
                body.Add(NativeTheme.Body($"{effect.Subject} · {effect.Kind} · {(effect.Active ? "pending" : "ended/adjudicated")} · cast {effect.CastEventId}"));
                if (effect.Active) ButtonAction("Open " + effect.Subject, "sr5-local-play-elemental-open-" + effect.EffectId, () =>
                { _elementalId = effect.EffectId; _elementalRevision = effect.Revision; return Task.CompletedTask; });
            }
            return;
        }
        body.Add(NativeTheme.Body($"{selected.Subject} · {selected.Source.DisplayName} · {selected.Source.SourceBook} {selected.Source.SourcePage}"));
        if (selected.Kind == "fire") body.Add(NativeTheme.Body($"Turn {selected.Turn} · fire DV {selected.FireDamage} · end-of-turn damage {(selected.TurnDamageRecorded ? "recorded" : "pending")}"));
        if (selected.Kind == "ice") body.Add(NativeTheme.Body($"{selected.RemainingSquareMeters:0.###} m² remaining · elapsed {selected.ElapsedMinutes} min · crossing threshold {selected.CrossingThreshold}"));
        if (selected.Incident is { } incident)
        {
            body.Add(NativeTheme.Body($"Incident {incident.IncidentId} · Crash Test {incident.OriginalCrashTestEventId}"));
            foreach (var item in SessionPlayElementalFollowups.RemainingCollision5393(incident)) body.Add(NativeTheme.Body(item, NativeTheme.Muted));
        }
        if (_elementalAction is null)
        {
            var actions = selected.Kind switch {
                "fire" => new[] { SessionPlayElementalAction.FireTick, SessionPlayElementalAction.FireBarrierTick, SessionPlayElementalAction.FireVehicleTick, SessionPlayElementalAction.FireMaterialTick, SessionPlayElementalAction.FireNextTurn, SessionPlayElementalAction.Extinguish, SessionPlayElementalAction.Spread, SessionPlayElementalAction.FireConsumed },
                "ice" => new[] { SessionPlayElementalAction.IceCrossing, SessionPlayElementalAction.IceVehicle, SessionPlayElementalAction.IceMelt },
                "vehicle-incident" => CollisionActions5393(selected.Incident!),
                "unlinked-fire" => new[] { SessionPlayElementalAction.ExistingFire },
                _ => new[] { SessionPlayElementalAction.DangerousBreakage } };
            foreach (var action in actions)
                ButtonAction(ElementalActionLabel5369(action), "sr5-local-play-elemental-action-" + action, () =>
                { _elementalAction = action; _elementalFields.Clear(); return Task.CompletedTask; });
        }
        else
        {
            body.Add(NativeTheme.Eyebrow(Text(ElementalActionLabel5369(_elementalAction.Value))));
            ElementalEntry5369(presenter, frame, "action", "Unique table action reference (reuse it for this same action)");
            void Field(string key, string label, bool number = false) => ElementalEntry5369(presenter, frame, key, label, number);
            void Choice(string key, string label, params string[] choices) => ElementalChoice5369(presenter, frame, key, label, choices);
            void ConditionFields()
            {
                Field("physical-max", "Acting character physical monitor maximum", true);
                Field("stun-max", "Acting character stun monitor maximum", true);
                Field("physical", "Current physical damage", true);
                Field("stun", "Current stun damage", true);
            }
            switch (_elementalAction.Value)
            {
                case SessionPlayElementalAction.CollisionDamage:
                case SessionPlayElementalAction.PassengerResistance:
                case SessionPlayElementalAction.CrashComposure:
                case SessionPlayElementalAction.UncontrolledMovement:
                case SessionPlayElementalAction.ApplyOwnedCrashDamage:
                    RenderCollisionFields5393(presenter, frame, selected); break;
                case SessionPlayElementalAction.ExistingFire:
                    body.Add(NativeTheme.Body(Text("The original cast declared existing fire. Link its exact retained effect or explicitly declare a separate untracked fire before recording any tick.")));
                    Choice("existing", "Existing fire identity", effects.Effects.Where(e => e.Kind == "fire" && e.Active)
                        .Select(e => e.Subject + " [" + e.EffectId[..8] + "]").Append("Separate previously untracked fire").ToArray());
                    Field("decision", "GM/table identity decision"); break;
                case SessionPlayElementalAction.FireTick:
                    Field("body", "Affected living target Body", true); Field("armor", "Armor", true); Field("resistance", "Fire Resistance", true);
                    Choice("ordinary", "Ordinary living target, no special immunity/armor or roll effects", "Confirmed", "Special context — leave open"); break;
                case SessionPlayElementalAction.FireBarrierTick:
                    Field("structure", "Barrier Structure", true); Field("armor", "Barrier Armor", true); Field("resistance", "Fire Resistance", true);
                    Field("prior-damage", "Prior damage in the declared barrier section", true);
                    Field("material", "Actual barrier material"); Field("extent", "Extent and location of standard SR5 barrier sections");
                    Field("decision", "Table material/rating/section decision; standard resistance, no Edge/glitch"); break;
                case SessionPlayElementalAction.FireVehicleTick:
                    Field("body", "Vehicle Body", true); Field("armor", "Vehicle Armor", true); Field("resistance", "Fire Resistance", true);
                    Field("prior-damage", "Current physical damage", true); Choice("drone", "Vehicle monitor type", "Vehicle", "Ordinary drone");
                    body.Add(NativeTheme.Body(Text("Core uses the adopted character rules for vehicle Armor equality. Review the resistance result before recording damage."), NativeTheme.Muted));
                    Field("decision", "Table chassis/armor decision; standard resistance, no Edge/glitch"); break;
                case SessionPlayElementalAction.FireMaterialTick:
                    Choice("material-kind", "Burning subject", "Object material", "Barrier material", "Vehicle material or component");
                    Field("material", "Actual burning material"); Field("extent", "Affected extent or components");
                    Field("gm", "Adjudicator"); Field("resolution", "This turn's damage resolution and rules/rationale (include any table-resolved structure or vehicle damage)");
                    Choice("consumed", "Material remaining after this turn", "Still burning", "Completely consumed");
                    body.Add(NativeTheme.Body(Text("Record the actual table resolution. This does not calculate zero damage, assign an invented item monitor, or change any character, barrier or vehicle record.")));
                    break;
                case SessionPlayElementalAction.FireConsumed:
                    Choice("destroyed", "Burning subject completely destroyed at the table", "Confirmed", "Still exists — leave open");
                    Field("gm", "Adjudicator"); Field("decision", "Table destruction decision"); break;
                case SessionPlayElementalAction.FireNextTurn:
                    body.Add(NativeTheme.Body(Text("Core requires the current turn's damage result first. This action only starts the following turn."))); break;
                case SessionPlayElementalAction.Extinguish:
                    Field("actor", "Acting character"); Field("agility", "Agility", true); Field("intuition", "Intuition", true);
                    Choice("method", "Method", "Water", "Smother", "Other");
                    if (ElementalValue5369("method") == "2") Field("detail", "Describe the method");
                    Choice("ordinary", "Standard wounds; no other modifiers, Edge or glitch", "Confirmed", "Special context — leave open");
                    ConditionFields(); break;
                case SessionPlayElementalAction.Spread:
                    Choice("nearby", "Nearby flammable exposure", "One nearby subject", "No nearby flammables");
                    if (ElementalValue5369("nearby") != "1")
                    { Field("subject", "Unique nearby subject identity"); Field("armor", "Subject Armor", true); Field("resistance", "Fire Resistance", true); Field("threshold", "GM ignition threshold for this exposure", true); }
                    Field("decision", "GM/table spread decision and exposure context"); break;
                case SessionPlayElementalAction.IceCrossing:
                    Field("actor", "Crossing character"); Field("agility", "Agility", true); Field("reaction", "Reaction", true);
                    Choice("ordinary", "Standard wounds; no other modifiers, Edge or glitch", "Confirmed", "Special context — leave open");
                    ConditionFields(); break;
                case SessionPlayElementalAction.IceVehicle:
                    Field("vehicle", "Vehicle identity"); Choice("contact", "Vehicle contact with remaining ice", "Touches ice: immediate Crash Test required", "No contact");
                    Field("decision", "GM/table contact decision");
                    if (ElementalValue5369("contact") == "0")
                    {
                        RenderVehicleFields5393(presenter, frame);
                    }
                    break;
                case SessionPlayElementalAction.IceMelt:
                    Field("elapsed", "Total elapsed minutes since the sheet formed", true);
                    Choice("temperature", "Temperature during this interval", "Room temperature", "Below freezing", "Cooler but above freezing", "Hotter than room temperature");
                    if (ElementalValue5369("temperature") is "2" or "3")
                    { Field("rate", "GM melting rate in m²/min", true); Field("decision", "GM rate decision and temperature context"); }
                    break;
                case SessionPlayElementalAction.DangerousBreakage:
                    Choice("danger", "GM dangerous-breakage decision", "Injury", "Explosion", "Other danger", "No additional consequence (explain)");
                    Field("affected", "Affected actors or objects"); Field("gm", "Adjudicator"); Field("consequence", "Exact table consequence and rationale"); break;
            }
            ButtonAction("Preview follow-up with Core", "sr5-local-play-elemental-preview", () => SubmitElemental5369(() =>
                presenter.PreviewElementalFollowupAsync(frame, ElementalCommand5369(frame, selected), CancellationToken.None)));
        }
        ButtonAction("Back to pending effects", "sr5-local-play-elemental-close", () =>
        { ClearElementalForm5369(); return Task.CompletedTask; });
    }

    private SessionPlayElementalCommand ElementalCommand5369(Sr5LocalPlayFrame frame, SessionPlayElementalEffect effect)
    {
        string V(string key) => ElementalValue5369(key);
        int N(string key) => ElementalInt5369(key);
        decimal D(string key) => Sr5PlayDecimalInput.Parse(V(key));
        bool Ordinary() => N("ordinary") == 0;
        SessionPlayFollowupCondition Condition() => new(N("physical-max"), N("stun-max"), N("physical"), N("stun"));
        var c = new SessionPlayElementalCommand(effect.EffectId, effect.Revision, frame.Snapshot.Play!.ReplicaCursor, V("action"), _elementalAction!.Value) { IncidentId = effect.Incident?.IncidentId };
        var knownFires = frame.ElementalEffects!.Effects.Where(e => e.Kind == "fire" && e.Active).ToArray();
        SessionPlayExistingFireInput Existing()
        {
            int selected = N("existing");
            return selected == knownFires.Length ? new(true, null, null, V("decision"))
                : new(false, knownFires[selected].EffectId, knownFires[selected].Revision, V("decision"));
        }
        return c.Action switch {
            SessionPlayElementalAction.CollisionDamage or SessionPlayElementalAction.PassengerResistance or
                SessionPlayElementalAction.CrashComposure or SessionPlayElementalAction.UncontrolledMovement or
                SessionPlayElementalAction.ApplyOwnedCrashDamage => CollisionCommand5393(frame, effect, c),
            SessionPlayElementalAction.ExistingFire => c with { ExistingFire = Existing() },
            SessionPlayElementalAction.FireTick => c with { FireTick = new(effect.Turn, N("body"), N("armor"), N("resistance"), Ordinary(), null) },
            SessionPlayElementalAction.FireBarrierTick => c with { Barrier = new(effect.Turn, N("structure"), N("armor"), N("resistance"),
                N("prior-damage"), V("material"), V("extent"), V("decision"), null) },
            SessionPlayElementalAction.FireVehicleTick => c with { BurningVehicle = new(effect.Turn, N("body"), N("armor"), N("resistance"),
                N("drone") == 1, N("prior-damage"), SessionPlayVehicleArmorEquality.Unspecified, V("decision"), null) },
            SessionPlayElementalAction.FireMaterialTick => c with { Material = new(effect.Turn,
                (SessionPlayBurningMaterialKind)N("material-kind"), V("material"), V("extent"), V("gm"), V("resolution"), N("consumed") == 1) },
            SessionPlayElementalAction.FireConsumed => c with { Consumed = new(effect.Turn, N("destroyed") == 0, V("gm"), V("decision")) },
            SessionPlayElementalAction.FireNextTurn => c with { NextTurn = checked(effect.Turn + 1) },
            SessionPlayElementalAction.Extinguish => c with { Extinguish = new(effect.Turn, V("actor"), N("agility"), N("intuition"),
                (SessionPlayExtinguishMethod)N("method"), N("method") == 2 ? V("detail") : "", Ordinary(), null) { Condition = Condition() } },
            SessionPlayElementalAction.Spread => c with { Spread = N("nearby") == 1
                ? new(effect.Turn, true, "", 0, 0, 0, V("decision"), null)
                : new(effect.Turn, false, V("subject"), N("armor"), N("resistance"), N("threshold"), V("decision"), null) },
            SessionPlayElementalAction.IceCrossing => c with { Crossing = new(V("actor"), N("agility"), N("reaction"), Ordinary(), null) { Condition = Condition() } },
            SessionPlayElementalAction.IceVehicle => c with { Vehicle = new(V("vehicle"), N("contact") == 0, V("decision")) { Test = N("contact") == 0 ? ElementalVehicleTest5393() : null } },
            SessionPlayElementalAction.IceMelt => c with { Melt = new(D("elapsed"), (SessionPlayIceTemperature)N("temperature"),
                N("temperature") >= 2 ? D("rate") : null, N("temperature") >= 2 ? V("decision") : "") },
            SessionPlayElementalAction.DangerousBreakage => c with { Danger = new((SessionPlayDangerDecision)N("danger"), V("affected"), V("gm"), V("consequence")) },
            _ => throw new InvalidOperationException("Select a follow-up action.") };
    }
    private string ElementalValue5369(string key) => _elementalFields.GetValueOrDefault(key, "");
    private int ElementalInt5369(string key) => int.Parse(ElementalValue5369(key), NumberStyles.None, CultureInfo.InvariantCulture);
    private async Task SubmitElemental5369(Func<Task> submit)
    {
        try { await submit(); }
        catch (Exception e) when (e is FormatException or OverflowException)
        { _notice = "Complete the typed fields and selections. Use whole numbers for ratings/hits and decimal minutes/rates."; }
    }
    private void ElementalEntry5369(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame, string key, string label, bool numeric = false)
    {
        body.Add(NativeTheme.Body(Text(label)));
        long generation = _renderGeneration;
        var input = new Entry { Text = ElementalValue5369(key), Placeholder = Text(label), MaxLength = 160,
            Keyboard = numeric ? Keyboard.Numeric : Keyboard.Default, AutomationId = "sr5-local-play-elemental-" + key };
        input.TextChanged += (_, e) => { if (generation == _renderGeneration && presenter.IsCurrent(frame)) _elementalFields[key] = e.NewTextValue ?? ""; };
        body.Add(input);
    }
    private void ElementalChoice5369(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame, string key, string label, string[] choices)
    {
        long generation = _renderGeneration;
        var picker = new Picker { Title = Text(label), AutomationId = "sr5-local-play-elemental-" + key };
        foreach (var choice in choices) picker.Items.Add(Text(choice));
        if (int.TryParse(ElementalValue5369(key), out int index)) picker.SelectedIndex = index;
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (generation != _renderGeneration || !presenter.IsCurrent(frame) || picker.SelectedIndex < 0) return;
            _elementalFields[key] = picker.SelectedIndex.ToString(CultureInfo.InvariantCulture); Render();
        };
        body.Add(picker);
    }
    private void RenderElementalOutcome5369(SessionPlayElementalOutcome outcome, string id, bool accepted = true)
    {
        var result = NativeTheme.Body(outcome.Summary); result.AutomationId = id; body.Add(result);
        body.Add(NativeTheme.Body($"{(accepted ? "Read-only table result" : "Proposed table result")} · cast {outcome.CastEventId} · action {outcome.Input.TableActionId}", NativeTheme.Muted));
        body.Add(NativeTheme.Body(ElementalInputSummary5369(outcome.Input), NativeTheme.Muted));
        if (outcome.NonlivingFire is { } fire)
            body.Add(NativeTheme.Body($"{fire.Kind}: resistance {fire.Pool} dice, effective Armor {fire.EffectiveArmor}; damage {fire.PriorDamage} → {fire.DamageAfter}; armor stopped damage: {fire.ArmorStoppedDamage}", NativeTheme.Muted));
        if (outcome.VehicleTest is { } test)
            body.Add(NativeTheme.Body($"Vehicle test: {test.Pool} dice · limit {test.Limit} · threshold {test.Threshold} · counted hits {test.CountedHits?.ToString() ?? "no roll"} · crash: {test.Crashed}", NativeTheme.Muted));
        foreach (var open in outcome.OpenItems) body.Add(NativeTheme.Body(open, NativeTheme.Muted));
    }
    private static string ElementalConditionSummary5369(SessionPlayFollowupCondition? c) => c is null ? "condition missing" : $"physical {c.PhysicalDamage}/{c.PhysicalMaximum}, stun {c.StunDamage}/{c.StunMaximum}, standard wounds";
    private static string ElementalInputSummary5369(SessionPlayElementalCommand c) => c.Action switch {
        SessionPlayElementalAction.ExistingFire => $"Existing fire: {(c.ExistingFire!.DeclaredSeparate ? "separate untracked subject" : "link " + c.ExistingFire.OriginalEffectId)}; {c.ExistingFire.GmDecision}",
        SessionPlayElementalAction.FireTick => $"Turn {c.FireTick!.Turn}; Body {c.FireTick.Body}, Armor {c.FireTick.Armor}, Fire Resistance {c.FireTick.FireResistance}; ordinary living target; hits {c.FireTick.Hits?.ToString() ?? "pending"}.",
        SessionPlayElementalAction.FireBarrierTick => $"Turn {c.Barrier!.Turn}; {c.Barrier.Material}; {c.Barrier.Extent}; Structure {c.Barrier.Structure}, Armor {c.Barrier.Armor}, Fire Resistance {c.Barrier.FireResistance}, prior damage {c.Barrier.PriorDamage}; {c.Barrier.TableDecision}; hits {c.Barrier.Hits?.ToString() ?? "pending/not required"}.",
        SessionPlayElementalAction.FireVehicleTick => $"Turn {c.BurningVehicle!.Turn}; Body {c.BurningVehicle.Body}, Armor {c.BurningVehicle.Armor}, Fire Resistance {c.BurningVehicle.FireResistance}, prior damage {c.BurningVehicle.PriorDamage}, drone {c.BurningVehicle.Drone}; equality {c.VehiclePolicy?.ArmorEquality.ToString() ?? "retained legacy policy"}; {c.BurningVehicle.TableDecision}; hits {c.BurningVehicle.Hits?.ToString() ?? "pending/not required"}.",
        SessionPlayElementalAction.FireMaterialTick => $"Turn {c.Material!.Turn}; {c.Material.Kind}; {c.Material.Material}; {c.Material.Extent}; adjudicator {c.Material.Adjudicator}; {c.Material.DamageResolution}; consumed: {c.Material.CompletelyConsumed}.",
        SessionPlayElementalAction.FireConsumed => $"Turn {c.Consumed!.Turn}; {c.Consumed.Adjudicator}; completely destroyed: {c.Consumed.CompletelyDestroyed}; {c.Consumed.Decision}",
        SessionPlayElementalAction.FireNextTurn => $"Start turn {c.NextTurn}; no damage applied.",
        SessionPlayElementalAction.Extinguish => $"{c.Extinguish!.Actor}; turn {c.Extinguish.Turn}; Agility {c.Extinguish.Agility}, Intuition {c.Extinguish.Intuition}; {c.Extinguish.Method} {c.Extinguish.MethodDetail}; {ElementalConditionSummary5369(c.Extinguish.Condition)}; hits {c.Extinguish.Hits?.ToString() ?? "pending"}.",
        SessionPlayElementalAction.Spread => $"Turn {c.Spread!.Turn}; {(c.Spread.NoNearbyFlammables ? "no nearby flammables" : c.Spread.Subject + $"; Armor {c.Spread.Armor}, Fire Resistance {c.Spread.FireResistance}, table threshold {c.Spread.GmThreshold}, hits {c.Spread.Hits?.ToString() ?? "pending"}")}; {c.Spread.GmDecision}",
        SessionPlayElementalAction.IceCrossing => $"{c.Crossing!.Actor}; Agility {c.Crossing.Agility}, Reaction {c.Crossing.Reaction}; {ElementalConditionSummary5369(c.Crossing.Condition)}; hits {c.Crossing.Hits?.ToString() ?? "pending"}.",
        SessionPlayElementalAction.IceVehicle => $"{c.Vehicle!.Vehicle}; ice contact: {c.Vehicle.TouchesSheet}; {c.Vehicle.GmDecision}. " + ElementalVehicleSummary5381(c.Vehicle.Test),
        SessionPlayElementalAction.IceMelt => $"Elapsed {c.Melt!.ElapsedMinutes} minutes; {c.Melt.Temperature}; {(c.Melt.TableRateSquareMetersPerMinute is { } rate ? $"table rate {rate} m²/min; {c.Melt.GmDecision}" : "Core temperature rate")}.",
        SessionPlayElementalAction.DangerousBreakage => $"{c.Danger!.Adjudicator}; {c.Danger.Decision}; affected: {c.Danger.AffectedActorsOrObjects}; {c.Danger.Consequence}",
        _ => CollisionInputSummary5393(c) };
    private static string ElementalVehicleSummary5381(SessionPlayVehicleTestInput? x) => x is null ? "No vehicle test." :
        $"{x.Driver}; {x.Control}; {x.SkillName} {x.Skill}, Reaction/Pilot {x.ReactionOrPilot}; Handling {x.Handling}; Body {x.Body}, damage {x.VehicleDamage}, drone {x.Drone}; rig {x.ControlRig}, hot-sim bonus from adopted rules, Data Processing {x.DataProcessing}; "
        + $"speed {x.SpeedMetersPerTurn} m/turn, terrain {x.Terrain}, difficulty {x.BaseThreshold} + terrain {x.TerrainModifier}; other dice {x.DiceModifier}: {x.ModifierReason}; "
        + $"{(x.Control == SessionPlayVehicleControl.Autonomous ? "autonomous" : ElementalConditionSummary5369(x.Condition))}; aware {x.Aware}; collision on failure {x.CollisionOnFailure}: {x.FailureDecision}; hits {x.Hits?.ToString() ?? "pending"}.";
    private static string ElementalActionLabel5369(SessionPlayElementalAction action) => action switch {
        SessionPlayElementalAction.ExistingFire => "Identify the existing fire",
        SessionPlayElementalAction.FireTick => "Resolve living-target fire damage",
        SessionPlayElementalAction.FireBarrierTick => "Resolve barrier fire damage",
        SessionPlayElementalAction.FireVehicleTick => "Resolve vehicle fire damage",
        SessionPlayElementalAction.FireMaterialTick => "Adjudicate burning material at end of turn",
        SessionPlayElementalAction.FireConsumed => "Record complete destruction of burning subject",
        SessionPlayElementalAction.FireNextTurn => "Start next Combat Turn",
        SessionPlayElementalAction.Extinguish => "Fight the fire",
        SessionPlayElementalAction.Spread => "Review nearby fire spread",
        SessionPlayElementalAction.IceCrossing => "Cross the Ice Sheet",
        SessionPlayElementalAction.IceVehicle => "Resolve vehicle contact and Crash Test",
        SessionPlayElementalAction.IceMelt => "Advance Ice Sheet melting",
        SessionPlayElementalAction.DangerousBreakage => "Record dangerous breakage decision",
        SessionPlayElementalAction.CollisionDamage => "Resolve collision chassis damage and occupant count",
        SessionPlayElementalAction.PassengerResistance => "Resolve an occupant’s crash resistance",
        SessionPlayElementalAction.CrashComposure => "Resolve an occupant’s Composure",
        SessionPlayElementalAction.UncontrolledMovement => "Resolve movement and vehicle control",
        SessionPlayElementalAction.ApplyOwnedCrashDamage => "Apply owned runner’s retained crash damage",
        _ => "Unavailable follow-up" };
}
