using System.Xml.Linq;

namespace Chummer.Android.Native;

internal static class NumericSustaining
{
    private const string Prefix = "sr5-local-play-sustaining-";
    private const string Invalid = "Enter whole numbers for Force and Net Hits.";
    private static string ContentRoot = "";

    // Catalog identity is real; registration bounds/host admission are seeded.
    internal static SessionPlaySustainingChoice Choice()
    {
        var spell = XElement.Load(Path.Combine(ContentRoot, "data", "spells.xml"))
            .Descendants("spell").Single(s => s.Element("name")?.Value == "Armor");
        Check(spell.Element("duration")?.Value == "S", "Fixture requires a sustained spell.");
        return new("input-armor", Guid.Parse(spell.Element("id")!.Value), Guid.NewGuid(), "Armor",
            spell.Element("source")!.Value, spell.Element("page")!.Value, "fixture-source", 1, 12, 0, 12);
    }

    private static void Check(bool valid, string message)
    { if (!valid) throw new InvalidOperationException(message); }

    private static T Find<T>(Fixture f, string id) where T : Element
        => f.P.Body.Children.OfType<T>().SingleOrDefault(e => e.AutomationId == Prefix + id)
            ?? throw new InvalidOperationException("Missing " + id + "; notice=" + f.P.Notice);

    private static async Task Click(Fixture f, Button button)
    {
        button.SendClicked();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (f.P.Working && DateTime.UtcNow < deadline) await Task.Delay(5);
        Check(!f.P.Working, "Sustaining callback timed out.");
    }
    private static Task Click(Fixture f, string id) => Click(f, Find<Button>(f, id));

    private static void NoWrite(Fixture f)
    {
        Check(f.ApplyCalls == 0 && f.Journal.ReadPending("owner-a", "runner-a") is null,
            "Input or review dispatched/journaled a sustaining mutation.");
        Check(f.Snapshot.Play!.MechanicalEffects!.Instances.Count == 0
            && f.Snapshot.Trackers.All(t => t.CurrentValue == 0), "Input/review mutated sustaining or damage.");
    }

    private static async Task Reject(Fixture f, string id, string raw)
    {
        var entry = Find<Entry>(f, id);
        int requests = f.Requests.Count;
        entry.Text = raw;
        Check(entry.Text == raw, "Managed input lost text: " + id);
        // Managed MAUI Text assignment does not emulate Android clipboard filtering.
        // This assertion also detects the old native MaxLength before a legal prefix can be pasted.
        Check(entry.MaxLength >= raw.Length, "Native input limit discards the pasted suffix: " + id);
        await Click(f, "preview");
        Check(Find<Entry>(f, id).Text == raw && f.P.Notice == Invalid,
            "Rejected input lost its text/message: " + id);
        Check(f.Requests.Count == requests && f.C.Presenter.Screen.SustainingReview is null,
            "Malformed or overflow input reached preview/review: " + id);
        Check(f.DialogCalls == 0, "Rejected input offered confirmation.");
        NoWrite(f);
    }

    private static async Task Inputs(string root)
    {
        var f = new Fixture(root);
        await f.Start();
        Find<Picker>(f, "choice").SelectedIndex = 0;
        Find<Entry>(f, "force").Text = "2";
        Find<Entry>(f, "hits").Text = "2";
        foreach (string id in new[] { "force", "hits" })
        {
            foreach (string raw in new[] { "0000000002x", "2147483648", new string('0', 30) + "2x" })
                await Reject(f, id, raw);

            // This must reach Core as 20, never the ten-character prefix's 2.
            string twenty = "00000000020";
            Find<Entry>(f, id).Text = twenty;
            int requests = f.Requests.Count;
            await Click(f, "preview");
            Check(f.Requests.Count == requests + 1 && f.LastFailure is not null
                && f.C.Presenter.Screen.SustainingReview is null
                && Find<Entry>(f, id).Text == twenty && !string.IsNullOrWhiteSpace(f.C.Presenter.Screen.Message),
                "Core bounds did not reject the entire value 20: " + id);
            NoWrite(f);

            Find<Entry>(f, id).Text = new string('0', 30) + "2";
            await Click(f, "preview");
            var review = f.C.Presenter.Screen.SustainingReview;
            Check(review?.After.Instances.Single() is { Force: 2, NetHits: 2 },
                "Long valid input did not reach Core as 2: " + id);
            NoWrite(f);
            await Click(f, "cancel");
            Check(Find<Entry>(f, id).Text == new string('0', 30) + "2", "Review lost leading zeroes: " + id);
            Find<Entry>(f, id).Text = "2";
            Console.WriteLine($"PASS {id}: malformed suffix/overflow retained and blocked; whole 20 rejected by Core; long leading-zero 2 reviewed without a write.");
        }

        // Corrected ordinary values still use the authoritative review and explicit dialog.
        await Click(f, "preview");
        Check(f.C.Presenter.Screen.SustainingReview?.After.Instances.Single() is { Force: 2, NetHits: 2 },
            "Corrected normal input did not reach authoritative preview.");
        NoWrite(f);
        await Click(f, "confirm");
        Check(f.DialogCalls == 1 && f.C.Presenter.Screen.SustainingReview is not null,
            "Declined confirmation lost the review.");
        NoWrite(f);
        f.Confirm = true;
        var confirm = Find<Button>(f, "confirm");
        await Click(f, confirm);
        Check(f.DialogCalls == 2 && f.ApplyCalls == 1 && f.Completed is not null,
            "Explicit confirmation did not dispatch exactly one reviewed mutation.");
        Check(f.Completed!.Snapshot.Play!.MechanicalEffects!.Instances.Single() is { Force: 2, NetHits: 2 },
            "Confirmed mutation changed the reviewed values.");
        await Click(f, confirm);
        Check(f.ApplyCalls == 1 && f.DialogCalls == 2, "Retired confirmation duplicated a mutation.");
        Console.WriteLine("PASS corrected normal values; declined dialog writes nothing; explicit confirmation writes once; retired confirm cannot replay.");
    }

    private static async Task Stale(string root)
    {
        var f = new Fixture(root);
        await f.Start();
        Find<Picker>(f, "choice").SelectedIndex = 0;
        Find<Entry>(f, "force").Text = "2";
        Find<Entry>(f, "hits").Text = "2";
        var oldInput = Find<Entry>(f, "force");
        var oldPreview = Find<Button>(f, "preview");
        f.P.Render();
        oldInput.Text = "3";
        await Click(f, oldPreview);
        Check(Find<Entry>(f, "force").Text == "2" && f.Requests.Count == 0,
            "Retired input or preview changed the current form.");
        await Click(f, "preview");
        f.Confirm = true;
        f.DuringConfirm = () => f.C.Owner = "owner-b";
        await Click(f, "confirm");
        Check(f.DialogCalls == 1, "Owner-switch check did not reach the dialog.");
        NoWrite(f);
        Console.WriteLine("PASS retired input/preview and owner change during confirmation cannot mutate.");
    }

    public static async Task Main(string[] args)
    {
        ContentRoot = args[1];
        await Inputs(args[0]);
        await Stale(args[0]);
        Console.WriteLine("PASS managed production MAUI sustaining fields/presenter/Core; Android clipboard/IME and full native runner admission are unexecuted.");
    }
}
