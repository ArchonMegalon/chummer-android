using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Rulesets;
using Chummer.Contracts.Session;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
var contentRoot = args.Single();
int passed = 0;
void Check(string name, Action<Fixture> test, string spell = "Manabolt")
{
    var f = new Fixture(contentRoot, spell);
    test(f);
    if (f.Client.OtherCalls != 0) throw new Exception("Unexpected transport/resource call");
    Console.WriteLine("PASS " + name);
    passed++;
}
void Require(bool condition, string message) { if (!condition) throw new Exception(message); }

Check("production roll controls use displayed Core pools and do not import or declare", f =>
{
    f.Fill();
    var stale = f.Find<Button>("casting-dice-roll");
    f.Click(stale);
    var casting = f.Roll(false)!;
    Require(casting.Faces.Count == f.Setup.CastingPool && casting.Faces.Count != f.Choice.RawCastingPool, "Used raw rather than displayed pool");
    Require(f.Find<Entry>("casting-hits").Text == "7" && f.Find<Entry>("casting-drain-hits").Text == "2", "Roll imported hits");
    Require(!f.Find<CheckBox>("casting-ordinary").IsChecked, "Roll declared ordinary cast");
    f.Click(stale);
    Require(ReferenceEquals(casting, f.Roll(false)), "Duplicate tap rerolled");
    f.Panel.Render();
    Require(ReferenceEquals(casting, f.Roll(false)), "Redraw rerolled");
    f.Click("drain-dice-roll");
    Require(f.Roll(true)!.Faces.Count == f.Setup.DrainResistancePool, "Wrong drain pool");
    Require(ReferenceEquals(casting, f.Roll(false)), "Drain replaced casting roll");
    Require(f.Client.Requests.Count == 0 && f.Panel.coordinator.LastSr5QuickDiceRoll is null, "Rolling dispatched or exported free roll");
});

Check("distinct scored hits are explicitly copied to only their own field and preview", f =>
{
    f.Fill();
    f.Seed(false, [5, 6, 5, 6, 5, 6, 2, 2, 2]); // six raw hits; Force is four
    f.Seed(true, [5, 2, 2]);
    Require(f.Find<Label>("casting-dice-summary").Text.Contains("6 hits"), "Summary missing hits");
    Require(f.Find<Label>("casting-dice-faces-1").Text.EndsWith("5, 6, 5, 6, 5, 6, 2, 2, 2"), "Faces missing");
    f.Click("casting-dice-use");
    Require(f.Find<Entry>("casting-hits").Text == "6" && f.Find<Entry>("casting-drain-hits").Text == "2", "Casting copied or capped wrong hits");
    f.Click("drain-dice-use");
    Require(f.Find<Entry>("casting-hits").Text == "6" && f.Find<Entry>("casting-drain-hits").Text == "1", "Drain copied wrong hits");
    Require(f.Find<Entry>("casting-target-hits").Text == "0", "Caster roll imported into target");
    Require(!f.Find<CheckBox>("casting-ordinary").IsChecked, "Applying checked declaration");
    f.Find<CheckBox>("casting-ordinary").IsChecked = true;
    f.Click("casting-result-preview");
    var request = f.Client.Requests.Single();
    var rolls = request.Events.Single().Payload["rolls"].Items!.Select(v => v.IntegerValue).ToArray();
    Require(rolls.SequenceEqual(new long?[] { 4, 6, 0, 1 }), "Presenter received swapped/capped hits");
    Require(request.Events.Single().Payload["ordinary"].BooleanValue == true, "Explicit declaration missing");
});

Check("normal and critical glitches show state, refuse import and block preview", f =>
{
    foreach (var faces in new[] { new[] { 1, 1, 5 }, new[] { 1, 1, 2 } })
    {
        f.Fill();
        f.Seed(true, faces);
        Require(f.Maybe<Button>("drain-dice-use") is null, "Glitch offered as supported result");
        Require(!f.Find<Button>("drain-dice-roll").IsEnabled, "Direct drain can reroll an unresolved glitch");
        Require(f.Find<Label>("drain-dice-outcome").Text == (faces[2] == 5 ? "Glitch" : "Critical glitch"), "Missing glitch state");
        f.Find<CheckBox>("casting-ordinary").IsChecked = true;
        f.Click("casting-result-preview");
        Require(f.Client.Requests.Count == 0 && f.Panel._notice!.Contains("at the table"), "Glitch preview passed");
        f.Click("drain-dice-manual");
        Require(f.Roll(true) is null && f.Find<Entry>("casting-drain-hits").Text == "", "Tabletop switch did not retire roll");
        Require(f.Panel._notice is null, "Retired glitch notice remained after tabletop switch");
    }
    f.Fill();
    f.Seed(false, [1, 1, 1, 1, 1, 5, 2, 2, 2]);
    Require(f.Maybe<Button>("casting-dice-use") is null, "Casting glitch offered");
    f.Click("casting-result-preview");
    Require(f.Client.Requests.Count == 0, "Casting glitch preview passed");
});

Check("cancel retires results and retained callbacks", f =>
{
    f.Seed(false, [5, 2, 2, 2, 2, 2, 2, 2, 2]);
    var use = f.Find<Button>("casting-dice-use");
    var roll = f.Find<Button>("casting-dice-roll");
    f.Click("casting-cancel");
    f.Click(use); f.Click(roll);
    Require(f.Presenter.Screen.CastingReview is null && f.Form is null, "Cancelled result survived");
    Require(f.Client.Requests.Count == 0, "Cancel dispatched cast");
});

Check("busy, recovery and shared dice admission refuse retained roll controls", f =>
{
    var button = f.Find<Button>("casting-dice-roll");
    f.Panel._working = true;
    ((IButtonController)button).SendClicked();
    Require(f.Roll(false) is null, "Busy panel rolled");
    f.Panel._working = false;
    f.Panel._recoveryBlock = "pending recovery";
    f.Click(button);
    Require(f.Roll(false) is null, "Recovery panel rolled");
    f.Panel._recoveryBlock = null;
    f.Panel.coordinator.QuickDiceSession.TryBegin(1, () => true, _ => { }, out var active, () => 5);
    using (active) f.Click(button);
    Require(f.Roll(false) is null, "Active dice view admitted another roll");
    f.Click(button);
    Require(f.Roll(false) is not null, "Released dice gate did not recover");
});

Check("redraw retires old apply callbacks but retains result and manual text", f =>
{
    f.Fill(); f.Seed(true, [5, 2, 2]);
    var use = f.Find<Button>("drain-dice-use");
    var entry = f.Find<Entry>("casting-drain-hits");
    f.Panel.Render();
    entry.Text = "99";
    f.Click(use);
    Require(f.Find<Entry>("casting-drain-hits").Text == "2", "Retired UI changed retained form");
    f.Click("drain-dice-use");
    Require(f.Find<Entry>("casting-drain-hits").Text == "1", "Current apply failed");
});

foreach (var mutation in new Func<Sr5LocalPlayContext, Sr5LocalPlayContext>[] {
    c => c with { Revision = c.Revision + 1 }, c => c with { CharacterId = "runner-b" },
    c => c with { Owner = c.Owner with { Owner = new OwnerScope("owner-b") } },
    c => c with { SelectionGeneration = c.SelectionGeneration + 1 },
    c => c with { Appearance = c.Appearance + 1 }, c => c with { RuntimeFingerprint = "changed" } })
    Check("stale owner/runner/revision/selection/appearance/runtime refuses apply and roll", f =>
    {
        f.Fill(); f.Seed(true, [5, 2, 2]);
        var oldForm = f.Form!;
        var use = f.Find<Button>("drain-dice-use"); var roll = f.Find<Button>("casting-dice-roll");
        f.Panel.Context = mutation(f.Panel.Context!);
        f.Click(use); f.Click(roll);
        Require(f.Values(oldForm)["sr5-local-play-casting-drain-hits"] == "2" && f.Roll(false) is null, "Stale result applied or rolled");
    });

Check("replacement review invalidates original result even with same context", f =>
{
    f.Fill(); f.Seed(true, [5, 2, 2]);
    var form = f.Form!; var use = f.Find<Button>("drain-dice-use");
    f.Publish(f.Review with { Setup = f.Setup with { Force = 5, Limit = 5 } });
    f.Click(use);
    Require(f.Values(form)["sr5-local-play-casting-drain-hits"] == "2", "Different review accepted old result");
    f.Panel.Render();
    Require(!ReferenceEquals(form, f.Form) && f.Roll(true) is null, "Different review inherited dice");
});

Check("manual direct inputs remain possible without rolling", f =>
{
    f.Fill(); f.Click("casting-result-preview");
    Require(f.Client.Requests.Count == 1, "Manual preview unavailable");
});

Check("zero and excessive pools preserve manual inputs without attempting randomness", f =>
{
    foreach (int pool in new[] { 0, Sr5QuickDiceRollSession.MaximumPool + 1 })
    {
        f.Publish(f.Review with { Setup = f.Setup with { CastingPool = pool } }); f.Panel.Render();
        var roll = f.Find<Button>("casting-dice-roll");
        Require(!roll.IsEnabled, "Unsupported pool enabled");
        f.Click(roll);
        Require(f.Roll(false) is null, "Unsupported pool rolled");
    }
});
foreach (string spell in new[] { "Clout", "Blast" })
{
    Check($"{spell}: real rolls use only displayed caster pools and preserve all declarations", f =>
    {
        f.FillIndirect();
        var before = f.Inputs();
        var rollButtons = Fixture.Walk(f.Panel.body).OfType<Button>().Where(b => b.AutomationId?.EndsWith("-roll") == true).ToArray();
        Require(rollButtons.Length == 2, "Offered an undeclared target, scatter or item roll");
        var stale = f.Find<Button>("casting-dice-roll");
        f.Click(stale);
        var casting = f.Roll(false)!;
        Require(casting.Faces.Count == f.Setup.CastingPool && casting.Faces.Count == 9 && f.Choice.RawCastingPool == 12, "Reapplied a penalty or used raw pool");
        f.Click(stale); f.Panel.Render();
        Require(ReferenceEquals(casting, f.Roll(false)), "Retired button or redraw rerolled");
        f.Click("drain-dice-roll");
        Require(f.Roll(true)!.Faces.Count == f.Setup.DrainResistancePool && ReferenceEquals(casting, f.Roll(false)), "Drain pool or casting result changed");
        Require(f.Inputs().OrderBy(p => p.Key).SequenceEqual(before.OrderBy(p => p.Key)), "Rolling changed table values");
        Require(!f.Find<CheckBox>("casting-ordinary").IsChecked && f.Find<CheckBox>("indirect-declared").IsChecked, "Roll changed the wrong declaration");
        Require(f.Client.Requests.Count == 0 && f.Panel.Confirmations == 0 && f.Panel.coordinator.LastSr5QuickDiceRoll is null, "Rolling caused a preview, confirmation or free-roll export");
    }, spell);

    Check($"{spell}: explicit adoption preserves target inputs and sends raw caster hits to Core", f =>
    {
        f.FillIndirect();
        var before = f.TargetInputs();
        f.Seed(false, [5, 6, 5, 6, 5, 6, 2, 2, 2]);
        f.Seed(true, [5, 2, 2]);
        Require(f.Find<Label>("casting-dice-summary").Text.Contains("6 hits") && f.Find<Label>("drain-dice-summary").Text.Contains("1 hit"), "Caster readback missing");
        Require(f.Find<Label>("casting-dice-faces-1").Text.EndsWith("5, 6, 5, 6, 5, 6, 2, 2, 2") && f.Find<Label>("drain-dice-faces-1").Text.EndsWith("5, 2, 2"), "Faces missing");
        f.Click("casting-dice-use");
        Require(f.Find<Entry>("indirect-hits").Text == "6" && f.Find<Entry>("indirect-drain-hits").Text == "2", "Casting hit destination/cap is wrong");
        f.Click("drain-dice-use");
        Require(f.Find<Entry>("indirect-hits").Text == "6" && f.Find<Entry>("indirect-drain-hits").Text == "1", "Drain hit destination is wrong");
        Require(!f.Values(f.Form!).ContainsKey("sr5-local-play-casting-hits") && !f.Values(f.Form!).ContainsKey("sr5-local-play-casting-drain-hits"), "Wrote to hidden direct fields");
        Require(before.SequenceEqual(f.TargetInputs()) && f.Find<CheckBox>("indirect-declared").IsChecked, "Adoption changed target declarations");
        Require(!f.Find<CheckBox>("casting-ordinary").IsChecked && f.Client.Requests.Count == 0 && f.Panel.Confirmations == 0, "Adoption automatically approved or dispatched cast");
        f.Find<CheckBox>("casting-ordinary").IsChecked = true;
        f.Click("casting-result-preview");
        f.AssertIndirectRequest(6, 1);
        var outcome = f.ResolveIndirect(4); // Core receives limited hits here; presenter retained all six raw hits.
        Require(outcome.Targets.Count == (f.Area ? 2 : 1), "Wrong Core target count");
        Require(outcome.Targets.All(t => t.DefensePool == (f.Area ? 0 : 7)), "Invented area opposition or changed single-target defense");
        Require(outcome.Targets[0].DamageValue == (f.Area ? 5 : 6), "Core result no longer matches manual target values");
        Require(f.Panel.Confirmations == 0, "Preview implicitly confirmed");
        f.ShowOutcome(outcome);
        Require(f.Maybe<Button>("casting-dice-roll") is null, "Outcome review still offered rolling");
        var confirm = f.Find<Button>("casting-confirm");
        f.Click(confirm); f.Click(confirm);
        Require(f.Panel.Confirmations == 1, "Retained confirmation control prompted twice");
    }, spell);

    Check($"{spell}: table-only results and unsupported pools retain manual workflow", f =>
    {
        foreach (int pool in new[] { 0, Sr5QuickDiceRollSession.MaximumPool + 1 })
        {
            f.Publish(f.Review with { Setup = f.Setup with { CastingPool = pool, DrainResistancePool = pool } });
            f.Panel.Render(); f.FillIndirect();
            var before = f.Inputs();
            foreach (string id in new[] { "casting-dice-roll", "drain-dice-roll" })
            {
                Require(!f.Find<Button>(id).IsEnabled, "Unsupported pool enabled");
                f.Click(id);
            }
            Require(f.Roll(false) is null && f.Roll(true) is null && before.OrderBy(p => p.Key).SequenceEqual(f.Inputs().OrderBy(p => p.Key)), "Unsupported roll changed form");
        }
        f.Publish(f.Review); f.Panel.Render(); f.FillIndirect();
        f.Click("casting-result-preview"); f.AssertIndirectRequest(7, 2);
        Require(f.Panel.Confirmations == 0, "Manual preview confirmed");
    }, spell);

    foreach (bool drain in new[] { false, true })
        foreach (bool critical in new[] { false, true })
            Check($"{spell}: {(drain ? "drain" : "casting")} {(critical ? "critical glitch" : "glitch")} requires an explicit table resolution", f =>
            {
                f.FillIndirect(); var before = f.TargetInputs();
                string id = drain ? "drain-dice" : "casting-dice";
                string field = drain ? "indirect-drain-hits" : "indirect-hits";
                f.Seed(drain, drain ? [1, 1, critical ? 2 : 5] : [1, 1, 1, 1, 1, critical ? 2 : 5, 2, 2, 2]);
                Require(f.Find<Label>(id + "-outcome").Text == (critical ? "Critical glitch" : "Glitch") && f.Maybe<Button>(id + "-use") is null, "Glitch was hidden or offered for adoption");
                var unresolved = f.Roll(drain);
                Require(!f.Find<Button>(id + "-roll").IsEnabled, "Unresolved glitch can be rerolled away");
                f.Click(id + "-roll");
                Require(ReferenceEquals(unresolved, f.Roll(drain)), "Reroll replaced unresolved glitch");
                f.Find<Entry>(field).Text = "1"; // Editing hits and rechecking must not erase the unresolved roll.
                f.Find<CheckBox>("casting-ordinary").IsChecked = true;
                f.Click("casting-result-preview");
                Require(f.Client.Requests.Count == 0 && f.Panel._notice!.Contains("at the table"), "Ordinary review accepted unresolved glitch");
                f.Click(id + "-manual");
                Require(f.Roll(drain) is null && f.Find<Entry>(field).Text == "" && !f.Find<CheckBox>("casting-ordinary").IsChecked && f.Panel._notice is null, "Manual transition retained glitch or awarded hits");
                Require(before.SequenceEqual(f.TargetInputs()), "Manual transition changed targets");
                f.Find<Entry>(field).Text = drain ? "2" : "7";
                f.Find<CheckBox>("casting-ordinary").IsChecked = true;
                f.Click("casting-result-preview"); f.AssertIndirectRequest(7, 2);
            }, spell);

    Check($"{spell}: stale controls cannot change target rows, roll or adopt across review identity", f =>
    {
        f.FillIndirect(); f.Seed(true, [5, 2, 2]);
        var form = f.Form!;
        var use = f.Find<Button>("drain-dice-use"); var roll = f.Find<Button>("casting-dice-roll");
        var target = f.Find<Entry>("indirect-target-0-label");
        f.Panel.Render(); target.Text = "stale target"; f.Click(use); f.Click(roll);
        Require(f.Find<Entry>("indirect-target-0-label").Text == "Target 0" && f.Find<Entry>("indirect-drain-hits").Text == "2" && f.Roll(false) is null, "Retired UI changed retained form");
        use = f.Find<Button>("drain-dice-use"); roll = f.Find<Button>("casting-dice-roll");
        f.Publish(f.Review with { PayloadDigest = "different-target-review" });
        f.Click(use); f.Click(roll);
        Require(f.Values(form)["sr5-local-play-indirect-drain-hits"] == "2" && f.Roll(false) is null, "Replacement target/review accepted stale dice");
        f.Panel.Render();
        Require(!ReferenceEquals(form, f.Form) && f.Roll(true) is null, "Replacement review inherited rolls");
        f.Seed(true, [5, 2, 2]); use = f.Find<Button>("drain-dice-use");
        f.Click("casting-cancel"); f.Click(use);
        Require(f.Form is null && f.Presenter.Screen.CastingReview is null && f.Client.Requests.Count == 0, "Cancellation retained or submitted result");
    }, spell);

    foreach (var mutation in new Func<Sr5LocalPlayContext, Sr5LocalPlayContext>[] {
        c => c with { Revision = c.Revision + 1 }, c => c with { CharacterId = "runner-b" },
        c => c with { Owner = c.Owner with { Owner = new OwnerScope("owner-b") } },
        c => c with { SelectionGeneration = c.SelectionGeneration + 1 },
        c => c with { Appearance = c.Appearance + 1 }, c => c with { RuntimeFingerprint = "changed" } })
        Check($"{spell}: owner/runner/revision/selection/appearance/runtime fence", f =>
        {
            f.FillIndirect(); f.Seed(true, [5, 2, 2]);
            var form = f.Form!; var use = f.Find<Button>("drain-dice-use"); var roll = f.Find<Button>("casting-dice-roll");
            f.Panel.Context = mutation(f.Panel.Context!); f.Click(use); f.Click(roll);
            Require(f.Values(form)["sr5-local-play-indirect-drain-hits"] == "2" && f.Roll(false) is null && f.Client.Requests.Count == 0, "Stale identity accepted roll/adoption");
        }, spell);
}

Check("area: scatter, add/remove and target identity survive caster rolls without target dice", f =>
{
    f.FillIndirect();
    f.Find<Entry>("indirect-hits").Text = "2";
    foreach (var (id, face) in new[] { ("distance-1", "1"), ("distance-2", "2"), ("direction-1", "3"), ("direction-2", "4") })
        f.Find<Entry>("indirect-" + id).Text = face;
    var removed = f.Find<Entry>("indirect-target-0-label");
    f.Click("indirect-target-0-remove"); removed.Text = "retired";
    f.Click("indirect-add-target"); f.FillTarget(2);
    var before = f.Inputs();
    f.Click("drain-dice-roll");
    Require(before.OrderBy(p => p.Key).SequenceEqual(f.Inputs().OrderBy(p => p.Key)), "Roll changed scatter/targets");
    Require(f.Maybe<Entry>("indirect-target-0-label") is null && f.Maybe<Entry>("indirect-target-1-defense") is null, "Removed target or area opposition appeared");
    f.Click("drain-dice-manual"); f.Find<Entry>("indirect-drain-hits").Text = "2";
    f.Find<CheckBox>("casting-ordinary").IsChecked = true; f.Click("casting-result-preview");
    var outcome = f.ResolveIndirect(2);
    Require(outcome.ScatterMeters == 1 && outcome.ScatterDirectionTotal == 7 && outcome.Targets.Select(t => t.Label).SequenceEqual(new[] { "Target 1", "Target 2" }), "Core did not receive actual scatter/target declarations");
}, "Blast");

Check("area: empty final area remains a manual declaration with one shared caster roll", f =>
{
    f.FillIndirect(); f.Click("indirect-target-0-remove"); f.Click("indirect-target-1-remove");
    f.Seed(false, [5, 5, 5, 5, 2, 2, 2, 2, 2]); f.Click("casting-dice-use");
    f.Find<CheckBox>("casting-ordinary").IsChecked = true; f.Click("casting-result-preview");
    Require(f.ResolveIndirect(4).Targets.Count == 0, "Invented a target for empty area");
}, "Blast");

foreach (string spell in new[] { "Acid Stream", "Fireball", "Lightning Bolt", "Ice Storm" })
    Check($"{spell}: elemental table inputs survive caster adoption without item rolls", f =>
    {
        f.FillIndirect(); var before = f.TargetInputs();
        f.Seed(false, [5, 5, 5, 5, 5, 5, 2, 2, 2]); f.Seed(true, [5, 2, 2]);
        f.Click("casting-dice-use"); f.Click("drain-dice-use");
        Require(before.SequenceEqual(f.TargetInputs()), "Lost elemental declarations");
        Require(Fixture.Walk(f.Panel.body).OfType<Button>().Count(b => b.AutomationId?.EndsWith("-roll") == true) == 2, "Invented an elemental/target roll");
        f.Find<CheckBox>("casting-ordinary").IsChecked = true; f.Click("casting-result-preview"); f.AssertIndirectRequest(6, 1);
        Require(f.ResolveIndirect(4).Targets.All(t => t.Elemental is not null), "Core did not receive elemental inputs");
    }, spell);

Console.WriteLine($"PASS {passed} managed MAUI casting checks; no Android device, resource persistence or provider execution.");

sealed class Fixture
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    internal Sr5LocalPlayPanel Panel = new();
    internal CastingClient Client;
    internal Sr5LocalPlayPresenter Presenter;
    internal SessionPlayCastingChoice Choice;
    internal SessionPlayCastingSetup Setup;
    internal SessionPlayCastingReview Review;
    internal object? Form => typeof(Sr5LocalPlayPanel).GetField("_castingResultForm", Hidden)!.GetValue(Panel);
    internal bool Area => Setup.IndirectKind == "indirect-area";
    internal Fixture(string root, string spell)
    {
        var source = XElement.Load(Path.Combine(root, "data/spells.xml")).Descendants("spell").Single(s => (string?)s.Element("name") == spell);
        string drain = source.Element("dv")!.Value;
        bool indirect = source.Element("descriptor")!.Value.Contains("Indirect");
        bool area = source.Element("range")!.Value.Contains("(A)");
        Choice = new("source-spell", Guid.NewGuid(), Guid.Parse(source.Element("id")!.Value), spell, source.Element("source")!.Value, source.Element("page")!.Value,
            "source-digest", indirect ? "REA+INT" : "WIL", source.Element("damage")!.Value,
            drain, drain == "F" ? 0 : int.Parse(drain[1..]), 6, 12, 3) {
                IndirectKind = indirect ? area ? "indirect-area" : "indirect-single" : null,
                Element = spell switch { "Acid Stream" => "acid", "Fireball" => "fire", "Lightning Bolt" => "electricity", "Ice Storm" => "cold", _ => null }
            };
        var option = new SessionPlayCastingOption(Choice, 9);
        var core = typeof(OwnerContextStamp).Assembly.GetType("Chummer.Application.Session.SessionPlayCasting")!;
        Setup = (SessionPlayCastingSetup)core.GetMethod("Describe", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [option, 4])!;
        var context = new Sr5LocalPlayContext(new(new OwnerScope("owner-a"), "test-authority", 1), "runner-a", 1, "runtime-a", 1, 1, true);
        Panel.Context = context;
        var version = new CharacterVersionReference(context.CharacterId, "1", "sr5", context.RuntimeFingerprint);
        var snapshot = new SessionOverlaySnapshot("overlay", version, [], [], [], [], new("local", 0, null)) {
            Play = new("", "cursor", new([], [], null, null, null, null, null, null, null), null, [], [], []) { Casting = new("authority", [option], [], []) }
        };
        Panel.Frame = new(context, snapshot, []);
        var request = new SessionPatchRequest(snapshot.OverlayId, version, [new("event", snapshot.OverlayId, version, "native-local", "owner-a", 1,
            indirect ? SessionPlayEventTypes.IndirectSpellCast : SessionPlayEventTypes.SpellCast, new Dictionary<string, RulesetCapabilityValue>(), DateTimeOffset.UnixEpoch)]);
        Review = new(request, "digest", Setup, null);
        var transport = DispatchProxy.Create<ISessionClient, CastingClient>(); Client = (CastingClient)(object)transport;
        Client.Setup = Setup;
        Presenter = Panel.Presenter = new(transport, null!, () => Panel.Context, new(1, 1), () => Task.CompletedTask, _ => true);
        Publish(Review); Panel.Render();
    }
    internal void Publish(SessionPlayCastingReview review) => typeof(Sr5LocalPlayPresenter).GetMethod("PublishScreen", Hidden)!
        .Invoke(Presenter, [Panel.Context, new Sr5LocalPlayScreen(Panel.Frame, null, "") { CastingReview = review }]);
    internal Dictionary<string, string> Values(object form) => (Dictionary<string, string>)form.GetType().GetField("Values", Hidden)!.GetValue(form)!;
    internal Sr5QuickDiceRollResult? Roll(bool drain) => Form is not { } form ? null : (Sr5QuickDiceRollResult?)form.GetType().GetField(drain ? "DrainRoll" : "CastingRoll", Hidden)!.GetValue(form);
    internal void Seed(bool drain, int[] faces)
    {
        int i = 0;
        var session = new Sr5QuickDiceRollSession();
        session.TryBegin(faces.Length, () => true, result => Form!.GetType().GetField(drain ? "DrainRoll" : "CastingRoll", Hidden)!.SetValue(Form, result), out var roll, () => faces[i++]);
        roll!.Dispose(); Panel.Render();
    }
    internal void Fill()
    {
        Find<Entry>("casting-target-pool").Text = "4"; Find<Entry>("casting-target-hits").Text = "0";
        Find<Entry>("casting-hits").Text = "7"; Find<Entry>("casting-drain-hits").Text = "2";
        Find<CheckBox>("casting-ordinary").IsChecked = true;
    }
    internal SortedDictionary<string, string?> Inputs()
    {
        var values = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (var element in Walk(Panel.body).Where(e => e.AutomationId is not null && e.AutomationId != "sr5-local-play-casting-ordinary"))
            if (element is Entry entry) values[element.AutomationId] = entry.Text;
            else if (element is CheckBox check) values[element.AutomationId] = check.IsChecked.ToString();
            else if (element is Picker picker) values[element.AutomationId] = picker.SelectedIndex.ToString(CultureInfo.InvariantCulture);
        return values;
    }
    internal KeyValuePair<string, string?>[] TargetInputs() => Inputs()
        .Where(p => p.Key is not "sr5-local-play-indirect-hits" and not "sr5-local-play-indirect-drain-hits").ToArray();
    internal void FillIndirect()
    {
        Find<Entry>("indirect-aim").Text = Area ? "Final area" : "Declared target";
        Find<Entry>("indirect-hits").Text = "7";
        Find<Entry>("indirect-drain-hits").Text = "2";
        if (Area) { Click("indirect-add-target"); Click("indirect-add-target"); }
        FillTarget(0);
        if (Area) FillTarget(1);
        Find<CheckBox>("indirect-declared").IsChecked = true;
        Find<CheckBox>("casting-ordinary").IsChecked = true;
    }
    internal void FillTarget(int id)
    {
        string prefix = $"indirect-target-{id}-";
        Find<Entry>(prefix + "label").Text = $"Target {id}";
        if (!Area)
        {
            Find<Entry>(prefix + "reaction").Text = "3";
            Find<Entry>(prefix + "intuition").Text = "4";
            Find<Entry>(prefix + "defense").Text = "2";
        }
        Find<Entry>(prefix + "body").Text = (4 + id).ToString(CultureInfo.InvariantCulture);
        Find<Entry>(prefix + "armor").Text = "8";
        Find<Entry>(prefix + "soak").Text = (1 + id).ToString(CultureInfo.InvariantCulture);
        if (Setup.Element is not { } element) return;
        prefix = $"elemental-{id}-";
        if (element != "acid") Find<Entry>(prefix + "protection").Text = "2";
        if (element == "electricity")
        {
            Find<Entry>(prefix + "turns").Text = "1";
            Find<Entry>(prefix + "initiative").Text = "10";
        }
        else if (element == "cold")
        {
            Find<Entry>(prefix + "cold-0-label").Text = $"Armor {id}";
            Find<Entry>(prefix + "cold-0-armor").Text = "8";
            Find<Entry>(prefix + "cold-0-hits").Text = "1";
            Find<Picker>(prefix + "cold-0-outcome").SelectedIndex = 0;
        }
        else
        {
            Find<Entry>(prefix + "item-0-label").Text = $"Armor {id}";
            Find<Entry>(prefix + "item-0-armor").Text = "8";
            if (element == "acid") Find<Picker>(prefix + "smoke").SelectedIndex = 1;
            else
            {
                Find<Entry>(prefix + "item-0-resistance").Text = "2";
                Find<Entry>(prefix + "item-0-hits").Text = "1";
                Find<Entry>(prefix + "item-0-burning").Text = "0";
            }
        }
        Find<CheckBox>(prefix + "complete").IsChecked = true;
    }
    internal void AssertIndirectRequest(int hits, int drain)
    {
        var request = Client.Requests.Single();
        var e = request.Events.Single();
        if (e.EventType != SessionPlayEventTypes.IndirectSpellCast
            || !e.Payload["rolls"].Items!.Select(v => v.IntegerValue).SequenceEqual(new long?[] { 0, hits, 0, drain })
            || e.Payload["ordinary"].BooleanValue != true)
            throw new Exception("Wrong indirect event, raw caster hits or ordinary declaration");
        var indirect = e.Payload["indirect"].Items!;
        if (indirect[0].StringValue != (Area ? "Final area" : "Declared target") || indirect[1].BooleanValue != true
            || indirect[2].Items!.Count != 0 || indirect[3].Items!.Count != (Area ? 2 : 1))
            throw new Exception("Indirect aim/declaration/scatter/target count changed");
        for (int id = 0; id < indirect[3].Items!.Count; id++)
        {
            var target = indirect[3].Items![id].Items!;
            if (target[0].StringValue != $"Target {id}" || !target.Skip(1).Take(6).Select(v => v.IntegerValue)
                .SequenceEqual(new long?[] { Area ? 0 : 3, Area ? 0 : 4, Area ? 0 : 2, 4 + id, 8, 1 + id }))
                throw new Exception("Target label, attributes, defense or soak changed");
        }
    }
    internal SessionPlayIndirectOutcome ResolveIndirect(int limitedHits)
    {
        var core = typeof(OwnerContextStamp).Assembly.GetType("Chummer.Application.Session.SessionPlayIndirect5338")!;
        return (SessionPlayIndirectOutcome)core.GetMethod("Resolve", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [Choice, Setup.Force, limitedHits, Client.Requests.Single().Events.Single().Payload["indirect"]])!;
    }
    internal void ShowOutcome(SessionPlayIndirectOutcome indirect)
    {
        // Only prompt fencing is tested here; this is not a persisted Core cast receipt.
        var outcome = new SessionPlayCastOutcome("event", Choice.SpellId, Choice.DisplayName, Setup.Force,
            Setup.CastingPool, 6, 4, 0, 0, 0, Choice.DamageType, Setup.DrainValue, Setup.DrainResistancePool,
            1, "stun", 1, 0, 1, "fixture") { Indirect = indirect };
        Publish(Review with { Outcome = outcome }); Panel.Render();
    }
    internal static IEnumerable<Element> Walk(Element root)
    {
        yield return root;
        if (root is IElementController e) foreach (var child in e.LogicalChildren) foreach (var nested in Walk(child)) yield return nested;
    }
    internal T? Maybe<T>(string id) where T : Element => Walk(Panel.body).OfType<T>().SingleOrDefault(e => e.AutomationId == "sr5-local-play-" + id);
    internal T Find<T>(string id) where T : Element => Maybe<T>(id) ?? throw new Exception("Missing " + id);
    internal void Click(string id) => Click(Find<Button>(id));
    internal void Click(Button button)
    {
        ((IButtonController)button).SendClicked();
        if (!SpinWait.SpinUntil(() => !Panel._working, TimeSpan.FromSeconds(5))) throw new Exception("Button timed out");
    }
}

public class CastingClient : DispatchProxy
{
    public List<SessionPatchRequest> Requests = [];
    public int OtherCalls;
    public SessionPlayCastingSetup Setup = null!;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "PreviewCharacterCastingAsync")
        {
            var request = (SessionPatchRequest)args![2]!; Requests.Add(request);
            return Task.FromResult(SessionApiResult<SessionPlayCastingReview>.Implemented(new(request, "digest", Setup, null)));
        }
        OtherCalls++;
        throw new Exception("Unexpected call " + method.Name);
    }
}
