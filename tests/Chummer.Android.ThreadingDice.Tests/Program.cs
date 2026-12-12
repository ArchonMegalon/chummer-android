using System.Globalization;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;

CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
var source = XDocument.Load(Path.Combine(args.Single(), "data/complexforms.xml"))
    .Descendants("complexform").Single(e => (string?)e.Element("name") == "Resonance Spike");
int passed = 0;
void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
void Check(string name, Action<Fixture> test)
{
    var f = new Fixture(source);
    test(f);
    Require(f.Coordinator.Publications == 0 && f.Coordinator.GenericRolls == 0
        && f.Coordinator.LastSr5QuickDiceRoll is null && Preferences.Default.Writes == 0,
        "Wizard dice must not publish, persist or use generic/free-dice state");
    Console.WriteLine("PASS " + name); passed++;
}

Check("production roll buttons use Core threading 17 - 3 = 14 and Fading 8, target 23 stays manual", f =>
{
    Require(f.Find<Label>("threading-setup").Text.Contains("threading pool 14")
        && f.Find<Label>("threading-setup").Text.Contains("resistance pool 8"), "Prepared pool display");
    var oldRoll = f.Find<Button>("threading-dice-roll");
    f.Click(oldRoll);
    var first = f.Input.Rolls[0]!;
    Require(first.Faces.Count == 14 && first.Faces.All(x => x is >= 1 and <= 6), "Threading faces use current wounds exactly once");
    f.Click(oldRoll);
    Require(ReferenceEquals(first, f.Input.Rolls[0]), "Retained/double-tapped button rerolled");
    f.Click("fading-dice-roll");
    Require(f.Input.Rolls[1]!.Faces.Count == 8, "Fading must not inherit wound or threading pool");
    Require(f.Find<Label>("threading-dice-faces-1").Text.Contains(string.Join(", ", first.Faces)), "Faces visible");
    Require(f.Find<Label>("threading-dice-summary").Text.Contains(first.Summary.Hits.ToString()), "Hits visible");
    Require(f.Input.Values.SequenceEqual(new[] { "4", "23", "3", "2", "1" }), "Roll adopted hits automatically");
    Require(!f.Input.Ordinary && f.Previews == 0 && f.Confirms == 0, "Roll declared or dispatched outcome");
    Require(Fixture.Walk(f.View).OfType<Button>().All(b => !b.AutomationId.Contains("opposition")), "Opponent must remain manual");
});

Check("explicit independent adoption preserves raw hits above Level and requires fresh declaration", f =>
{
    f.Seed(0, [5, 6, 5, 6, 5, 6, 2, 2, 2, 2, 2, 2, 2, 2]);
    f.Seed(1, [5, 6, 2, 2, 2, 2, 2, 2]);
    var staleUse = f.Find<Button>("threading-dice-use");
    f.Click(staleUse);
    Require(f.Input.Values[2] == "6" && f.Input.Values[4] == "1", "Only raw threading hits imported");
    Require(f.Input.Values[1] == "23" && f.Input.Values[3] == "2" && !f.Input.Ordinary, "Target/declaration changed");
    f.Click("fading-dice-use");
    Require(f.Input.Values[2] == "6" && f.Input.Values[4] == "2", "Independent Fading adoption");
    f.Click("threading-review"); Require(f.Previews == 0, "Adoption bypassed declaration");
    f.Find<CheckBox>("threading-ordinary").IsChecked = true;
    f.Click("threading-review");
    Require(f.LastValues!.SequenceEqual(new[] { 4, 23, 6, 2, 2 }) && f.Confirms == 0, "Review input/explicit confirmation");
    f.Click(staleUse);
    Require(f.Find<Button>("threading-confirm").IsEnabled, "Stale use invalidated a new review");
    var confirm = f.Find<Button>("threading-confirm");
    f.ThrowOnConfirm = true; f.Click(confirm); f.Click(confirm);
    f.Click("threading-dice-roll"); f.Click("threading-cancel");
    Require(f.Confirms == 1 && f.Find<Label>("threading-result").Text.Contains("uncertain"), "Dispatched outcome replayed after lost return");
});

Check("manual route and set-aside clear only the chosen hit field", f =>
{
    f.Seed(0, [5, 5, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2]);
    f.Seed(1, [5, 5, 2, 2, 2, 2, 2, 2]);
    f.Click("threading-dice-use"); f.Click("fading-dice-use");
    f.Click("threading-dice-manual");
    Require(f.Input.Values[2] == "" && f.Input.Values[4] == "2" && f.Input.Rolls[1] is not null, "Set-aside touched another result");
    f.Find<Entry>("threading-hits").Text = "4";
    f.Click("fading-dice-manual"); f.Find<Entry>("threading-fading-hits").Text = "3";
    f.Find<CheckBox>("threading-ordinary").IsChecked = true; f.Click("threading-review");
    Require(f.LastValues!.SequenceEqual(new[] { 4, 23, 4, 2, 3 }), "Manual hits changed");
});

foreach (bool fading in new[] { false, true })
foreach (bool critical in new[] { false, true })
Check($"{(fading ? "Fading" : "threading")} {(critical ? "critical glitch" : "glitch")} shown and cannot enter ordinary review", f =>
{
    int count = fading ? 8 : 14;
    var faces = Enumerable.Repeat(1, count / 2 + 1).Concat(Enumerable.Repeat(2, count / 2 - 1)).ToArray();
    if (!critical) faces[^1] = 5;
    f.Seed(fading ? 1 : 0, faces);
    string id = fading ? "fading-dice" : "threading-dice";
    Require(f.Find<Label>(id + "-outcome").Text == (critical ? "Critical glitch" : "Glitch"), "Glitch display");
    Require(f.Maybe<Button>(id + "-use") is null && !f.Find<Button>(id + "-roll").IsEnabled, "Glitch adopt/reroll offered");
    var rolled = f.Input.Rolls[fading ? 1 : 0]; f.Click(id + "-roll");
    Require(ReferenceEquals(rolled, f.Input.Rolls[fading ? 1 : 0]), "Disabled glitch roll ran");
    f.Find<CheckBox>("threading-ordinary").IsChecked = true; f.Click("threading-review");
    Require(f.Previews == 0, "Ordinary declaration laundered glitch");
    f.Click(id + "-manual"); Require(!f.Input.Ordinary, "Set-aside kept declaration");
    f.Find<Entry>(fading ? "threading-fading-hits" : "threading-hits").Text = "1";
    f.Find<CheckBox>("threading-ordinary").IsChecked = true; f.Click("threading-review");
    Require(f.Previews == 1, "Manual route lost after table resolution");
});

Check("Core half-ones boundary remains ordinary", f =>
{
    f.Seed(1, [1, 1, 1, 1, 5, 2, 2, 2]);
    Require(f.Find<Label>("fading-dice-outcome").Text == "No glitch", "Shared evaluator boundary");
    f.Click("fading-dice-use"); Require(f.Input.Values[4] == "1", "Boundary adoption");
});

foreach (string change in new[] { "level", "selection", "source", "pool", "fading-pool", "capability" })
Check(change + " invalidates both rolls, adopted fields and retained controls", f =>
{
    f.SeedAndAdopt();
    var stale = f.Find<Button>("fading-dice-use");
    var roll = f.Find<Button>("threading-dice-roll");
    switch (change)
    {
        case "level": f.Find<Entry>("threading-level").Text = "5"; break;
        case "selection": f.Find<Picker>("threading-choice").SelectedIndex = 1; break;
        case "source": f.Choices[0] = f.Choices[0] with { SourceDigest = "changed" }; break;
        case "pool": f.Choices[0] = f.Choices[0] with { ThreadingPool = 19 }; break;
        case "fading-pool": f.Choices[0] = f.Choices[0] with { FadingResistancePool = 10 }; break;
        case "capability": f.Choices[0] = f.Choices[0] with { CapabilityId = "changed" }; break;
    }
    f.Click(stale); f.Click(roll);
    Require(f.Input.Rolls.All(r => r is null) && f.Input.Values[2] == "" && f.Input.Values[4] == "", "Stale results survived");
    Require(!f.Input.Ordinary && f.Previews == 0 && f.Input.Values[1] == "23" && f.Input.Values[3] == "2", "Invalidation changed target or dispatched");
});

foreach (string change in new[] { "runner", "owner", "revision", "runtime", "appearance", "authority", "condition" })
Check(change + " replacement fences old visual and clears adopted results on redraw", f =>
{
    f.SeedAndAdopt();
    var use = f.Find<Button>("threading-dice-use"); var roll = f.Find<Button>("fading-dice-roll");
    f.Find<CheckBox>("threading-ordinary").IsChecked = true; f.Click("threading-review");
    var confirm = f.Find<Button>("threading-confirm");
    f.Context = f.Context with { Revision = f.Context.Revision + 1, Scope = change };
    if (change == "authority") f.Catalog = f.Catalog with { AuthorityDigest = "new-authority" };
    if (change == "condition") f.Condition = f.Condition! with { Rules = f.Condition.Rules.WithDamage(0, 0), PhysicalDamage = 0, StunDamage = 0 };
    f.Click(use); f.Click(roll); f.Click(confirm);
    Require(f.Confirms == 0, "Stale confirmation admitted");
    f.Build(); f.Click(use); f.Click(roll); f.Click(confirm);
    Require(f.Input.Rolls.All(r => r is null) && f.Input.Values[2] == "" && f.Input.Values[4] == "", "Redraw carried stale hits");
});

Check("Core wound offsets and ignored track affect threading only", f =>
{
    f.Condition = new(6, 3, f.Condition!.Rules with { IgnorePhysical = true });
    f.Condition = f.Condition with { Rules = f.Condition.Rules.WithDamage(6, 3) };
    f.Context = f.Context with { Revision = 2 }; f.Build();
    f.Click("threading-dice-roll"); f.Click("fading-dice-roll");
    Require(f.Input.Rolls[0]!.Faces.Count == 16 && f.Input.Rolls[1]!.Faces.Count == 8, "Core wound authority not retained");
});

Check("selected owned form supplies its own distinct preparation", f =>
{
    f.SeedAndAdopt();
    f.Find<Picker>("threading-choice").SelectedIndex = 1;
    f.Click("threading-dice-roll"); f.Click("fading-dice-roll");
    Require(f.Input.Rolls[0]!.Faces.Count == 18 && f.Input.Rolls[1]!.Faces.Count == 10,
        "Selection reused the previous form's pools");
    Require(f.Input.Values[2] == "" && f.Input.Values[4] == "", "Selection retained adopted hits");
});

Check("redraw preserves manually entered values while retiring dice", f =>
{
    f.Context = f.Context with { Revision = 2 }; f.Build();
    Require(f.Input.Values.SequenceEqual(new[] { "4", "23", "3", "2", "1" }), "Manual draft lost");
    f.Click("threading-review"); Require(f.Previews == 1, "Manual draft no longer reviewable");
});

Check("missing condition authority keeps manual inputs without assuming zero wounds", f =>
{
    f.Condition = null; f.Build();
    Require(!f.Find<Button>("threading-dice-roll").IsEnabled && !f.Find<Button>("fading-dice-roll").IsEnabled,
        "Unknown current condition was treated as ordinary");
    Require(f.Find<Label>("threading-setup").Text.Contains("current wound modifier is unavailable"), "Missing authority unspecified");
    Require(f.Find<Entry>("threading-hits").IsEnabled && f.Find<Entry>("threading-fading-hits").IsEnabled, "Manual route unavailable");
});

Check("missing source authority and invalid Level do not invent a pool", f =>
{
    f.Catalog = f.Catalog with { AuthorityDigest = "" }; f.Build();
    Require(!f.Find<Button>("threading-dice-roll").IsEnabled && f.Find<Label>("threading-setup").Text.Contains("Rules for this form are unavailable"), "Missing digest admitted");
    f.Catalog = f.Catalog with { AuthorityDigest = "restored" }; f.Build();
    f.Find<Entry>("threading-level").Text = "19";
    Require(!f.Find<Button>("threading-dice-roll").IsEnabled && f.Find<Entry>("threading-hits").IsEnabled, "Unsupported Level rolled");
});

Check("zero Fading pool stays manual while authoritative threading remains rollable", f =>
{
    f.Choices[0] = f.Choices[0] with { FadingResistancePool = 0 }; f.Build();
    Require(f.Find<Button>("threading-dice-roll").IsEnabled && !f.Find<Button>("fading-dice-roll").IsEnabled, "Independent pool availability");
    f.Click("fading-dice-roll"); Require(f.Input.Rolls[1] is null, "Zero pool rolled");
    f.Find<Entry>("threading-fading-hits").Text = "0";
    f.Find<CheckBox>("threading-ordinary").IsChecked = true; f.Click("threading-review");
    Require(f.LastValues![4] == 0, "Manual zero hit route");
});

Check("pending review and confirmation report progress and dispatch once", f =>
{
    f.Pending = new();
    f.Find<CheckBox>("threading-ordinary").IsChecked = true;
    f.Click("threading-review");
    Require(f.Find<ActivityIndicator>("threading-progress").IsRunning &&
        f.Find<Label>("threading-result").Text == "Checking your threading result…", "Missing pending review feedback");
    f.Pending.SetResult(f.Review());
    Require(f.Maybe<ActivityIndicator>("threading-progress") is null &&
        f.Find<Button>("threading-confirm").IsEnabled, "Review completion did not clear feedback");
    f.PendingConfirm = new();
    var confirm = f.Find<Button>("threading-confirm");
    f.Click(confirm); f.Click(confirm);
    Require(f.Confirms == 1 && f.Find<ActivityIndicator>("threading-progress").IsRunning &&
        f.Find<Label>("threading-result").Text == "Recording Fading and the threading result…", "Missing pending save feedback");
    f.PendingConfirm.SetException(new IOException("Simulated lost confirmation response"));
    Require(f.Maybe<ActivityIndicator>("threading-progress") is null &&
        f.Find<Label>("threading-result").Text.Contains("uncertain") && !confirm.IsEnabled, "Uncertain save left busy or enabled");
});

Check("shared admission and in-flight preview prevent rolls; cancel retires pending review", f =>
{
    Require(f.Coordinator.QuickDiceSession.TryBegin(2, () => true, _ => { }, out var active, () => 2), "Fixture shared gate");
    using (active) { f.Click("threading-dice-roll"); Require(f.Input.Rolls[0] is null, "Shared gate bypassed"); }
    f.Pending = new(); // Complete on this managed UI thread; no MAUI dispatcher is installed.
    f.Find<CheckBox>("threading-ordinary").IsChecked = true; f.Click("threading-review");
    f.Click("threading-dice-roll"); Require(f.Input.Rolls[0] is null, "Busy review rolled");
    f.Click("threading-cancel"); f.Pending.SetResult(f.Review());
    Require(f.Find<Button>("threading-review").IsEnabled, "Preview did not finish");
    Require(!f.Find<Button>("threading-confirm").IsEnabled && f.Input.FormId is null && f.Input.Rolls.All(r => r is null), "Canceled preview resurrected");
});

Check("rolling after review invalidates it and never confirms offline", f =>
{
    f.Find<CheckBox>("threading-ordinary").IsChecked = true; f.Click("threading-review");
    var confirm = f.Find<Button>("threading-confirm");
    f.Click("fading-dice-roll"); f.Click(confirm);
    Require(f.Confirms == 0 && !confirm.IsEnabled, "Review survived changed roll");
});

Check("authority change during preview rejects its returned review", f =>
{
    f.SeedAndAdopt();
    f.Pending = new(); // Complete on this managed UI thread; no MAUI dispatcher is installed.
    f.Find<CheckBox>("threading-ordinary").IsChecked = true; f.Click("threading-review");
    f.Choices[0] = f.Choices[0] with { SourceDigest = "changed-during-preview" };
    f.Pending.SetResult(f.Review());
    Require(f.Find<Button>("threading-review").IsEnabled, "Preview did not finish");
    f.Click("threading-confirm");
    Require(f.Confirms == 0 && !f.Find<Button>("threading-confirm").IsEnabled && f.Input.Rolls.All(r => r is null)
        && f.Input.Values[2] == "" && f.Input.Values[4] == "", "Stale review/hits survived authority replacement");
});

Check("authority change after review cannot confirm the original outcome", f =>
{
    f.Find<CheckBox>("threading-ordinary").IsChecked = true; f.Click("threading-review");
    f.Choices[0] = f.Choices[0] with { SourceDigest = "changed-after-review" };
    f.Click("threading-confirm");
    Require(f.Confirms == 0 && !f.Find<Button>("threading-confirm").IsEnabled, "Obsolete authority confirmed");
});

Console.WriteLine($"PASS {passed} focused threading dice checks (managed MAUI; synthetic host/review/confirmation, no device or durable receipt)");

sealed record TestContext(string Scope, int Revision);
sealed class Fixture
{
    internal readonly RunnerSessionCoordinator Coordinator = new();
    internal readonly Sr5ComplexFormThreadingInput Input = new();
    internal readonly List<SessionPlayThreadingChoice> Choices;
    internal SessionPlayThreadingProjection Catalog;
    internal SessionPlayThreadingCondition? Condition;
    internal TestContext Context = new("runner-a", 1);
    internal Sr5ComplexFormThreadingControls View = null!;
    internal int Previews, Confirms;
    internal bool ThrowOnConfirm;
    internal int[]? LastValues;
    internal TaskCompletionSource<SessionPlayThreadingReview?>? Pending;
    internal TaskCompletionSource? PendingConfirm;
    private int _visual;
    internal Fixture(XElement source)
    {
        string Value(string key) => source.Element(key)!.Value;
        Choices = [new("thread-capability", Guid.NewGuid(), Guid.Parse(Value("id")), Value("name"), Value("source"),
            Value("page"), "fixture-source-digest", 6, 17, 8, Value("fv"))];
        Choices.Add(Choices[0] with { FormId = Guid.NewGuid(), CapabilityId = "second-owned-form", ThreadingPool = 21, FadingResistancePool = 10 });
        Catalog = new("fixture-authority", Choices, [], []);
        var rules = new CharacterSheetConditionValues(10, 11, 3, 0, 0, 0, 7, 9, 0).WithDamage(6, 3);
        Condition = new(6, 3, rules);
        Input.FormId = Choices[0].FormId; Input.Values = ["4", "23", "3", "2", "1"]; Input.Ordinary = true;
        // Confirm this fixture's source distinction through actual Core preparation.
        var c = Choices[0];
        if (!CharacterComplexFormThreadingRules.TryPrepare(new(c.FormId, c.SourceId, c.DisplayName, c.SourceDigest,
            c.SourceBook, c.SourcePage, c.Resonance, c.ThreadingPool + rules.WoundModifier, c.FadingResistancePool, c.FadingExpression),
            4, true, out var setup) || setup!.Pool != 14 || setup.FadingResistancePool != 8)
            throw new Exception("Core preparation fixture mismatch");
        Build();
    }
    internal void Build()
    {
        var context = Context; int visual = ++_visual;
        View = new(Catalog, Input, () => Context == context && _visual == visual,
            (_, values, _) => { Previews++; LastValues = values; return Pending?.Task ?? Task.FromResult<SessionPlayThreadingReview?>(Review()); },
            _ => { Confirms++; if (ThrowOnConfirm) throw new IOException("Simulated lost return"); return PendingConfirm?.Task ?? Task.CompletedTask; },
            () => { }, condition: Condition, diceSession: Coordinator.QuickDiceSession);
    }
    internal SessionPlayThreadingReview Review() => new(null!, "synthetic-review",
        new("event", Choices[0].FormId, Choices[0].DisplayName, 4, 6, 14, 6, 4, 23, 2, 2, 2, 2, 8, 2, "stun", 0, 3, 3))
        { Condition = Condition, RawThreadingPool = 17 };
    internal void Seed(int index, int[] faces)
    {
        int next = 0;
        if (!Coordinator.QuickDiceSession.TryBegin(faces.Length, () => true, result => Input.Rolls[index] = result,
            out var roll, () => faces[next++])) throw new Exception("Seed admission failed");
        roll!.Dispose();
        // Deterministic UI cases seed a scored result, then use an ordinary form event
        // to refresh the real controls. Actual production-random roll clicks are tested separately.
        Find<CheckBox>("threading-ordinary").IsChecked = !Find<CheckBox>("threading-ordinary").IsChecked;
    }
    internal void SeedAndAdopt()
    {
        Seed(0, [5, 5, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2]); Seed(1, [5, 2, 2, 2, 2, 2, 2, 2]);
        Click("threading-dice-use"); Click("fading-dice-use");
    }
    internal static IEnumerable<Element> Walk(Element root)
    {
        yield return root;
        if (root is IElementController e) foreach (var child in e.LogicalChildren) foreach (var nested in Walk(child)) yield return nested;
    }
    internal T? Maybe<T>(string id) where T : Element => Walk(View).OfType<T>().SingleOrDefault(e => e.AutomationId == "sr5-local-play-" + id);
    internal T Find<T>(string id) where T : Element => Maybe<T>(id) ?? throw new Exception("Missing " + id);
    internal void Click(string id) => Click(Find<Button>(id));
    internal void Click(Button button) => ((IButtonController)button).SendClicked();
}
