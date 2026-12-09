using System.Xml.Linq;

namespace Chummer.Android.Native;

internal static class NumericCasting
{
    private const string Prefix = "sr5-local-play-";
    private const string Preview = "casting-result-preview";
    private static string ContentRoot = "";

    // Host admission, authority inputs and transport use the existing fixture.
    // Entries, casting callbacks, presenter, journal and Core casting rules are real.
    internal static SessionPlayCastingChoice Choice(string? kind, string? element)
    {
        string name = kind is null ? "Manabolt" : element == "electricity" ? "Lightning Bolt"
            : kind == "indirect-area" ? "Fireball" : "Flamethrower";
        var spell = XElement.Load(Path.Combine(ContentRoot, "data", "spells.xml"))
            .Descendants("spell").Single(s => s.Element("name")?.Value == name);
        string drain = spell.Element("dv")!.Value;
        return new("input-" + name, Guid.NewGuid(), Guid.Parse(spell.Element("id")!.Value), name,
            spell.Element("source")!.Value, spell.Element("page")!.Value, "fixture-source",
            kind is null ? "Willpower" : "Body", spell.Element("damage")!.Value, drain,
            int.Parse(drain[1..], System.Globalization.CultureInfo.InvariantCulture), 6, 12, 10)
        { IndirectKind = kind, Element = element };
    }

    private static void Check(bool valid, string message)
    { if (!valid) throw new InvalidOperationException(message); }
    private static IEnumerable<Element> Walk(Element element)
    {
        yield return element;
        if (element is Layout layout)
            foreach (Element child in layout.Children.OfType<Element>())
                foreach (Element descendant in Walk(child)) yield return descendant;
    }
    private static T Find<T>(Fixture f, string id) where T : Element
        => Walk(f.P.Body).OfType<T>().SingleOrDefault(e => e.AutomationId == Prefix + id)
            ?? throw new InvalidOperationException("Missing " + id + "; notice=" + f.P.Notice);
    private static void Set(Fixture f, string id, string text) => Find<Entry>(f, id).Text = text;
    private static async Task Click(Fixture f, string id)
    {
        Find<Button>(f, id).SendClicked();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (f.P.Working && DateTime.UtcNow < deadline) await Task.Delay(5);
        Check(!f.P.Working, "Casting callback timed out.");
    }
    private static void NoWrite(Fixture f)
    {
        Check(f.ApplyCalls == 0 && f.Journal.ReadPending("owner-a", "runner-a") is null,
            "Rejected/preview input dispatched or journaled a cast.");
        Check(f.Snapshot.Trackers.All(t => t.CurrentValue == 0), "Preview/rejection changed damage or Drain.");
    }
    private static async Task Reject(Fixture f, string id, string raw, string action, string message)
    {
        var entry = Find<Entry>(f, id);
        var prepared = f.C.Presenter.Screen.CastingReview;
        int requests = f.Requests.Count;
        entry.Text = raw;
        Console.WriteLine($"INPUT {id}: MaxLength={entry.MaxLength}; paste={raw}; Text={entry.Text}");
        await Click(f, action);
        Console.WriteLine($"PREVIEW {id}: Force={f.C.Presenter.Screen.CastingReview?.Setup.Force}; outcome={f.C.Presenter.Screen.CastingReview?.Outcome is not null}; writes={f.ApplyCalls}");
        Check(entry.MaxLength >= raw.Length, "Native input limit discards the pasted suffix: " + id);
        Check(Find<Entry>(f, id).Text == raw, "Full pasted input was not retained: " + id);
        Check(f.P.Notice == message, "Missing existing input message: " + f.P.Notice);
        Check(f.Requests.Count == requests && ReferenceEquals(prepared, f.C.Presenter.Screen.CastingReview),
            "Malformed input reached Core or discarded the prepared review.");
        NoWrite(f);
    }
    private static async Task Direct(string root)
    {
        var f = new Fixture(root);
        await f.Start();
        await Click(f, "casting-cancel");
        Find<Picker>(f, "casting-choice").SelectedIndex = 0;
        Set(f, "casting-force", "004x");
        Console.WriteLine($"BASELINE FIELD: MaxLength={Find<Entry>(f, "casting-force").MaxLength}; managed Text={Find<Entry>(f, "casting-force").Text}");
        await Click(f, "casting-setup");
        Check(f.C.Presenter.Screen.CastingReview is null, "The whole malformed Force passed parsing.");
        Set(f, "casting-force", "004");
        await Click(f, "casting-setup");
        Check(f.C.Presenter.Screen.CastingReview?.Setup is { DisplayName: "Manabolt", Force: 4 }, "The clipped prefix did not reproduce legal Force 4.");
        NoWrite(f);
        Console.WriteLine("PREFIX PATH: 004 reaches real Manabolt Force 4 setup; Android clipboard filtering itself is unexecuted.");
        await Click(f, "casting-cancel");
        foreach (string raw in new[] { "004x", "4.0", "-1", "2147483648", new string('0', 30) + "4x" })
            await Reject(f, "casting-force", raw, "casting-setup", "Enter a whole number for Force.");
        foreach (string raw in new[] { "0", "13" })
        {
            Set(f, "casting-force", raw);
            await Click(f, "casting-setup");
            Check(f.LastFailure is not null && f.C.Presenter.Screen.CastingReview is null
                && Find<Entry>(f, "casting-force").Text == raw
                && !string.IsNullOrWhiteSpace(f.C.Presenter.Screen.Message), "Core Force rejection lost its value/message.");
            NoWrite(f);
        }
        Set(f, "casting-force", new string('0', 30) + "4");
        await Click(f, "casting-setup");
        Check(f.C.Presenter.Screen.CastingReview?.Setup is { DisplayName: "Manabolt", Force: 4 }, "Valid Manabolt setup failed.");
        string[] fields = ["casting-target-pool", "casting-hits", "casting-target-hits", "casting-drain-hits"];
        foreach (string id in fields) Set(f, id, id == fields[0] ? "4" : "1");
        Find<CheckBox>(f, "casting-ordinary").IsChecked = true;
        foreach (string id in fields)
        {
            foreach (string raw in new[] { "004x", new string('0', 30) + "4x", "2147483648" })
                await Reject(f, id, raw, Preview, "Enter whole numbers for the target pool and each roll's raw hits.");
            Set(f, id, id == fields[0] ? "004" : "1");
        }
        Set(f, "casting-hits", "9999");
        var prepared = f.C.Presenter.Screen.CastingReview;
        await Click(f, Preview);
        Check(f.LastFailure?.Code == "casting-manual-hits-outside-pool"
            && ReferenceEquals(prepared, f.C.Presenter.Screen.CastingReview)
            && Find<Entry>(f, "casting-hits").Text == "9999", "Core roll rejection lost the prepared form.");
        NoWrite(f);
        Set(f, "casting-hits", "004");
        await Click(f, Preview);
        Check(f.C.Presenter.Screen.CastingReview?.Outcome is { Force: 4, CastingHits: 4 }, "Corrected ordinary cast failed Core preview.");
        NoWrite(f);
        Console.WriteLine("PASS Manabolt: Force/direct paste, overflow and Core bounds; prepared input retained; correction reaches Core without a cast write or Drain.");
    }

    private static async Task Indirect(string root, string kind, string element)
    {
        var f = new Fixture(root, kind, element);
        await f.Start();
        var entries = Walk(f.P.Body).OfType<Entry>().ToArray();
        foreach (var entry in entries)
        {
            bool metadata = entry.AutomationId.EndsWith("-label", StringComparison.Ordinal)
                || entry.AutomationId.EndsWith("-aim", StringComparison.Ordinal);
            Check(metadata ? entry.MaxLength == 120 : entry.MaxLength == int.MaxValue,
                "Wrong numeric/metadata input limit: " + entry.AutomationId);
            entry.Text = metadata ? "Declared target" : "0";
        }
        foreach (var check in Walk(f.P.Body).OfType<CheckBox>()) check.IsChecked = true;
        bool area = kind == "indirect-area";
        Set(f, "indirect-hits", area ? "2" : "4");
        if (area)
            foreach (string id in new[] { "distance-1", "distance-2", "direction-1", "direction-2" }) Set(f, "indirect-" + id, "1");
        else
            foreach (string id in new[] { "reaction", "intuition", "body", "armor" }) Set(f, "indirect-target-0-" + id, "4");
        var ids = entries.Where(e => e.MaxLength == int.MaxValue).Select(e => e.AutomationId[Prefix.Length..]).ToArray();
        foreach (string id in ids)
        {
            string original = Find<Entry>(f, id).Text;
            string raw = id.EndsWith("-initiative", StringComparison.Ordinal) ? new string('0', 120) + "x"
                : id.StartsWith("elemental-", StringComparison.Ordinal) ? "0004x" : "004x";
            string message = id.StartsWith("elemental-", StringComparison.Ordinal)
                ? "Complete each elemental protection, equipment, roll and effect input explicitly; select the acid smoke decision where shown."
                : id is "indirect-hits" or "indirect-drain-hits" ? "Enter whole numbers for casting and drain hits."
                : id.Contains("distance-", StringComparison.Ordinal) || id.Contains("direction-", StringComparison.Ordinal)
                    ? "Complete all four scatter dice, or leave all four empty."
                    : "Complete every target's attributes, Armor and raw resistance hits with whole numbers.";
            await Reject(f, id, raw, Preview, message);
            Set(f, id, original);
        }
        if (element == "electricity")
        {
            Set(f, "elemental-0-initiative", "-2");
            Check(Find<Entry>(f, "elemental-0-initiative").Keyboard == Keyboard.Default, "Signed initiative lost its ordinary keyboard.");
        }
        await Click(f, Preview);
        Check(f.C.Presenter.Screen.CastingReview?.Outcome?.Indirect is not null,
            "Corrected indirect preview failed: " + f.LastFailure?.Code);
        NoWrite(f);
        Console.WriteLine($"PASS {Choice(kind, element).DisplayName}: {ids.Length} numeric entries retain and reject malformed paste; text limits retained; correction reaches Core without a write.");
    }

    public static async Task Main(string[] args)
    {
        ContentRoot = args[1];
        await Direct(args[0]);
        await Indirect(args[0], "indirect-single", "fire");
        await Indirect(args[0], "indirect-area", "fire");
        await Indirect(args[0], "indirect-single", "electricity");
        Console.WriteLine("PASS managed production MAUI casting fields/Core; full-host native admission and Android clipboard/IME qualification are unexecuted.");
    }
}
