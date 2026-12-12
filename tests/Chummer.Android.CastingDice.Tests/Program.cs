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
void Check(string name, Action<Fixture> test)
{
    var f = new Fixture(contentRoot);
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

Check("manual inputs remain possible without rolling and indirect flow has no new dice actions", f =>
{
    f.Fill(); f.Click("casting-result-preview");
    Require(f.Client.Requests.Count == 1, "Manual preview unavailable");
    f.Publish(f.Review with { Setup = f.Setup with { IndirectKind = "indirect-single" } });
    f.Panel.Render();
    Require(f.Maybe<Button>("casting-dice-roll") is null && f.Maybe<Button>("drain-dice-roll") is null, "Indirect flow changed");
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
    internal Fixture(string root)
    {
        var source = XElement.Load(Path.Combine(root, "data/spells.xml")).Descendants("spell").Single(s => (string?)s.Element("name") == "Manabolt");
        string drain = source.Element("dv")!.Value;
        Choice = new("source-spell", Guid.NewGuid(), Guid.Parse(source.Element("id")!.Value), "Manabolt", "SR5", source.Element("page")!.Value,
            "source-digest", "WIL", "P", drain, int.Parse(drain[1..]), 6, 12, 3);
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
            SessionPlayEventTypes.SpellCast, new Dictionary<string, RulesetCapabilityValue>(), DateTimeOffset.UnixEpoch)]);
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
