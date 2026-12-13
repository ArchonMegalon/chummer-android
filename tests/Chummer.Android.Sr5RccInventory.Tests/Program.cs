using System.Globalization;
using System.Text.RegularExpressions;
using Chummer.Contracts.Characters;
using Chummer.Android.Native;

var checks = 0;
void Require(bool condition, string message)
{
    checks++;
    if (!condition) throw new InvalidOperationException(message);
}
CharacterDroneAutosoftCopy Copy(int id, string model = "AK-97", int rating = 3) => new(
    Guid.Parse($"00000000-0000-0000-0000-{id:D12}"), Guid.Empty, "Targeting", model, rating, "copy", null);
CharacterRccAutosoftConsole ConsoleCopy(int id, params CharacterDroneAutosoftCopy[] copies) => new(
    Guid.Parse($"10000000-0000-0000-0000-{id:D12}"), Guid.Empty, "Vulcan Liegelord", "console", 5, 5, 5, true, copies, null);
var first = Copy(1);
var second = Copy(2);
var console = ConsoleCopy(1, second, first);
var emptyConsole = ConsoleCopy(2);

foreach (var language in new[] { "en", "de", "es" })
{
    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
    // The autosoft page uses these same production resources for its spinner,
    // status label and disabled action button.
    foreach (var (source, german, spanish) in new[]
    {
        ("Reviewing the autosoft allocation…", "Autosoft-Zuweisung wird geprüft…", "Revisando la asignación del autosoft…"),
        ("Recording the confirmed autosoft change…", "Bestätigte Autosoft-Änderung wird gespeichert…", "Guardando el cambio de autosoft confirmado…"),
        ("Checking the earlier saved autosoft result…", "Früheres gespeichertes Autosoft-Ergebnis wird geprüft…", "Comprobando el resultado de autosoft guardado anteriormente…"),
        ("Reviewing saved RCC autosoft applicability…", "Anwendbarkeit der gespeicherten RCC-Autosoft wird geprüft…", "Revisando la compatibilidad del autosoft guardado en la RCC…"),
    })
        Require(Sr5CareerFlowStrings.Text(source) == (language == "de" ? german : language == "es" ? spanish : source),
            "Autosoft action progress was not localized: " + language + " / " + source);
    Require(Sr5RccConfigurationPanel.Project([]).Children.Count == 0, "Empty inventory invented a console.");
    var labels = Sr5RccConfigurationPanel.Project([console]).Children;
    Require(labels.Count == 3, "The paid console and two physical programs were not all rendered.");
    Require(labels[0].Text.Contains("Vulcan Liegelord"), "Console name missing.");
    Require(labels[0].AutomationId == "rcc-configuration-owned-console-" + console.Id.ToString("N"), "Console ID changed.");
    foreach (var copy in new[] { first, second })
    {
        var label = labels.Single(l => l.AutomationId == "rcc-configuration-owned-program-" + copy.Id.ToString("N"));
        Require(label.Text.Contains("Targeting") && label.Text.Contains("AK-97") && label.Text.Contains("3"), "Program name, target or rating missing.");
        Require(!label.Text.Contains(copy.Id.ToString()) && !label.Text.Contains(copy.Id.ToString("N")), "Raw copy identity is player text.");
    }
    Require(labels[1].Text != labels[2].Text, "Identical physical copies cannot be distinguished.");
    Require(labels[1].Text.EndsWith("2") && labels[2].Text.EndsWith("1"), "Copy numbers do not follow stable identities.");
    Require(labels.Skip(1).Select(l => l.AutomationId).SequenceEqual(new[] { second, first }
        .Select(c => "rcc-configuration-owned-program-" + c.Id.ToString("N"))), "Program presentation order changed.");
    Require(labels.All(l => !Regex.IsMatch(l.Text, @"[a-fA-F0-9]{8}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{12}")), "A player row contains a GUID.");
    var reordered = Sr5RccConfigurationPanel.Project([console with { Copies = [first, second] }]).Children;
    Require(labels.All(l => reordered.Single(r => r.AutomationId == l.AutomationId).Text == l.Text), "Reordering changed copy labels or IDs.");
    var both = Sr5RccConfigurationPanel.Project([emptyConsole, console]).Children;
    var reversed = Sr5RccConfigurationPanel.Project([console, emptyConsole]).Children;
    Require(both.Count == 5, "Multiple consoles or empty-program explanation missing.");
    Require(both.Where(l => l.AutomationId is not null).All(l => reversed.Single(r => r.AutomationId == l.AutomationId).Text == l.Text), "Console copy labels changed on reorder.");
    Require(both[0].Text != both[2].Text, "Duplicate consoles are indistinguishable.");
    Require(both[0].AutomationId == "rcc-configuration-owned-console-" + emptyConsole.Id.ToString("N")
        && both[2].AutomationId == "rcc-configuration-owned-console-" + console.Id.ToString("N"), "Console presentation order changed.");
    var blocked = console with { ConfigurationBlocker = "blocked", Copies = [first with { Blocker = "blocked", Equipped = false }] };
    Require(Sr5RccConfigurationPanel.Project([blocked]).Children.Count == 2, "Read-only ownership hid a blocked program.");
    Require(console.Copies.SequenceEqual(new[] { second, first }) && console.ConfigurationBlocker is null, "Read-only inventory changed Core data.");
    var distinct = Sr5RccConfigurationPanel.Project([console with
        { Copies = [first, Copy(3, "AK-98"), Copy(4, rating: 4), Copy(5) with { Name = "Clearsight" }] }]).Children;
    string ratingLabel = language switch { "de" => "Stufe", "es" => "Nivel", _ => "Rating" };
    Require(distinct.Skip(1).Select(l => l.Text).SequenceEqual(new[]
    {
        $"Targeting · AK-97 · {ratingLabel} 3", $"Targeting · AK-98 · {ratingLabel} 3",
        $"Targeting · AK-97 · {ratingLabel} 4", $"Clearsight · AK-97 · {ratingLabel} 3"
    }), "Different names/models/ratings must keep unnumbered localized descriptions.");
    if (language != "en")
    {
        Require(!both[1].Text.Contains("No owned programs"), "Empty inventory was not localized.");
        Require(!labels[1].Text.Contains("Rating"), "Program rating was not localized.");
    }
}

// Count visits to the original inventories, not elapsed time. Each list needs
// one grouping pass and one presentation pass, independent of duplicate count.
const int duplicateCount = 64;
var manyCopies = new CountingReadOnlyList<CharacterDroneAutosoftCopy>(
    Enumerable.Range(1, duplicateCount).Reverse().Select(i => Copy(i)).ToArray());
var manyConsoles = new CountingReadOnlyList<CharacterRccAutosoftConsole>(
    Enumerable.Range(1, duplicateCount).Reverse().Select(i => ConsoleCopy(i) with
    { Copies = i == duplicateCount ? manyCopies : Array.Empty<CharacterDroneAutosoftCopy>() }).ToArray());
CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
var large = Sr5RccConfigurationPanel.Project(manyConsoles).Children;
Require(manyConsoles.Visits <= 2 * duplicateCount, $"Duplicate console numbering made {manyConsoles.Visits} source visits; expected at most {2 * duplicateCount}.");
Require(manyCopies.Visits <= 2 * duplicateCount, $"Duplicate program numbering made {manyCopies.Visits} source visits; expected at most {2 * duplicateCount}.");
Require(large[0].Text == "Owned RCC: Vulcan Liegelord · copy 64", "Large console group has the wrong stable number.");
Require(large[1].Text == "Targeting · AK-97 · Rating 3 · copy 64", "Large program group has the wrong stable number.");
Require(large[duplicateCount].Text == "Targeting · AK-97 · Rating 3 · copy 1", "Large program group changed presentation order.");
Require(large.Count == duplicateCount + duplicateCount + duplicateCount - 1, "Large inventory dropped rows or empty-console explanations.");
System.Console.WriteLine($"Duplicate source visits for {duplicateCount} entries: consoles {manyConsoles.Visits}, programs {manyCopies.Visits} (bound {2 * duplicateCount} each).");
System.Console.WriteLine($"PASS {checks} compiled inventory projection checks (real product source/resources; synthetic Core records; label-host stubs, no native UI).");

internal sealed class CountingReadOnlyList<T>(IReadOnlyList<T> items) : IReadOnlyList<T>
{
    public int Visits { get; private set; }
    public int Count => items.Count;
    public T this[int index] => items[index];
    public IEnumerator<T> GetEnumerator()
    {
        foreach (var item in items) { Visits++; yield return item; }
    }
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

namespace Chummer.Android.Native
{
    // Bounded label host, deliberately not an Android/native acceptance substitute.
    internal sealed class Label(string text)
    {
        public string Text { get; } = text;
        public string? AutomationId { get; set; }
    }
    internal sealed class VerticalStackLayout
    {
        public List<Label> Children { get; } = [];
        public void Add(Label label) => Children.Add(label);
    }
    internal static class NativeTheme
    {
        public static Label Body(string text) => new(text);
    }
    internal sealed partial class Sr5RccConfigurationPanel
    {
        internal static VerticalStackLayout Project(IReadOnlyList<CharacterRccAutosoftConsole> consoles)
        {
            var body = new VerticalStackLayout();
            RenderOwnedRccInventory(body, consoles);
            return body;
        }
    }
}
