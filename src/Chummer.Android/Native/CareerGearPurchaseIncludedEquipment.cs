using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Chummer.Android.Native;

internal sealed record CareerGearIncludedEntry(string Name, decimal Quantity, int Depth, string? ParentName);

internal sealed record CareerGearPurchaseContents(string? PurchaseName,
    IReadOnlyList<CareerGearIncludedEntry> Entries, bool Incomplete);

/// <summary>Read-only display of the exact prepared quote/receipt, never a catalog lookup or a purchase calculation.</summary>
internal static class CareerGearPurchaseIncludedEquipment
{
    internal const int MaximumEntries = 64;
    internal const int MaximumDepth = 16;
    private const int MaximumXmlCharacters = 262144;

    internal static CareerGearPurchaseContents Read(string? gearXml)
    {
        // Old simple receipts can have no retained tree. Keep their existing simple display.
        if (string.IsNullOrWhiteSpace(gearXml)) return new(null, [], false);
        try
        {
            using var input = new StringReader(gearXml);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaximumXmlCharacters
            });
            var root = XDocument.Load(reader).Root;
            if (root?.Name != "gear") return new(null, [], true);
            string? purchaseName = DisplayName(root);
            var entries = new List<CareerGearIncludedEntry>();
            bool incomplete = false;
            Visit(root, purchaseName, 0);
            return new(purchaseName, entries, incomplete);

            bool Visit(XElement parent, string? parentName, int depth)
            {
                // Only the saved parent/children/gear relationship represents included entries.
                foreach (var child in parent.Elements("children").Elements("gear"))
                {
                    if (entries.Count == MaximumEntries || depth == MaximumDepth)
                    {
                        incomplete = true;
                        return false;
                    }
                    string? name = DisplayName(child);
                    if (name is null || !decimal.TryParse((string?)child.Element("qty"),
                            NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                            CultureInfo.InvariantCulture, out decimal quantity) || quantity <= 0)
                    {
                        incomplete = true;
                        continue;
                    }
                    entries.Add(new(name, quantity, depth, parentName));
                    if (!Visit(child, name, depth + 1)) return false;
                }
                return true;
            }
        }
        catch (XmlException)
        {
            return new(null, [], true);
        }
    }

    private static string? DisplayName(XElement gear)
    {
        string? name = (string?)gear.Element("gearname");
        if (string.IsNullOrWhiteSpace(name)) name = (string?)gear.Element("name");
        if (string.IsNullOrWhiteSpace(name) || Guid.TryParse(name, out _)) return null;
        string? selection = (string?)gear.Element("extra");
        return string.IsNullOrWhiteSpace(selection) || Guid.TryParse(selection, out _)
            ? name : Sr5CareerFlowStrings.Format("{0} ({1})", name, selection);
    }

    internal static void AddTo(VerticalStackLayout body, CareerGearPurchaseContents contents,
        string purchaseName, bool saved)
    {
        if (contents.Entries.Count == 0 && !contents.Incomplete) return;
        string id = saved ? "sr5-career-gear-saved-included" : "sr5-career-gear-review-included";
        var group = new VerticalStackLayout { Spacing = 6, AutomationId = id };
        var heading = NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text(saved
            ? "Included equipment per purchased item in this saved purchase" : "Included equipment per purchased item in this quote"));
        heading.AutomationId = id + "-heading";
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        group.Add(heading);
        for (int i = 0; i < contents.Entries.Count; i++)
        {
            var entry = contents.Entries[i];
            string quantity = entry.Quantity.ToString(CultureInfo.CurrentCulture);
            var label = NativeTheme.Body(Sr5CareerFlowStrings.Format("{0} × {1}", quantity, entry.Name));
            label.AutomationId = id + "-" + i;
            label.Margin = new Thickness(Math.Min(entry.Depth + 1, 4) * 12, 0, 0, 0);
            label.LineBreakMode = LineBreakMode.WordWrap;
            label.MaxLines = 4;
            SemanticProperties.SetDescription(label, Sr5CareerFlowStrings.Format(
                "{0}, quantity {1}, included in {2}", entry.Name, quantity, entry.ParentName ?? purchaseName));
            group.Add(label);
        }
        if (contents.Incomplete)
        {
            var warning = NativeTheme.Body(Sr5CareerFlowStrings.Text("Some included equipment details could not be displayed."));
            warning.AutomationId = id + "-incomplete";
            group.Add(warning);
        }
        body.Add(group);
    }
}
