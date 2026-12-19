using Chummer.Android.Native;

internal static class CatalogUsageTests
{
    internal static void Run(string nativeRoot)
    {
        // Use the product helper and Roslyn, not a second approximation of its API.
        var usage = CatalogUsage.ReadSources(new Dictionary<string, string>
        {
            ["Sr5CareerFlowStrings.cs"] = File.ReadAllText(Path.Combine(nativeRoot, "Sr5CareerFlowStrings.cs")),
            ["WindowOutsideTheOldPageList.cs"] = """
                using System.Globalization;
                using Career = Chummer.Android.Native.Sr5CareerFlowStrings;
                using static Chummer.Android.Native.Sr5CareerFlowStrings;
                namespace Example;
                class Window
                {
                    bool Enabled { get; set; }
                    string? Reason => Enabled ? null : "Payment unavailable";
                    void Render(bool choice)
                    {
                        Text("No owned programs on this RCC.");
                        Career.Text("Alias label");
                        Career.Format(CultureInfo.GetCultureInfo("de-AT"), "Whole " + "template {0}", 3);
                        Career.Format(englishTemplate: "Named {0}", arguments: new object[] { 1 });
                        Label(choice ? "First label" : "Second label");
                        Other.Text("Not a Career key");
                        Other.Format("Not a Career format", 1);
                        Text(Reason ?? "Payment available");
                        Text(LocalProducer());
                    }
                    static string Label(string label) => Text(label);
                    static string LocalProducer() => Other.Text("A different catalog's fallback");
                    const string Unused = "A genuinely unused resource";
                }
                static class Other
                {
                    public static string Text(string value) => value;
                    public static string Format(string value, params object[] args) => value;
                }
                """,
            ["ShadowedHelper.cs"] = """
                using static Chummer.Android.Native.Sr5CareerFlowStrings;
                namespace Example;
                class Shadow
                {
                    static string Text(string value) => value;
                    string Render() => Text("Local helper, not a Career key");
                }
                """
        });
        string[] expected = ["No owned programs on this RCC.", "Alias label", "Whole template {0}",
            "Named {0}", "First label", "Second label", "Payment unavailable", "Payment available"];
        Require(usage.Keys.SetEquals(expected), "Source ownership, aliases, helper parameters or concatenation regressed");
        Require(usage.Dynamic.Count == 1 && usage.Dynamic[0].EndsWith(" | LocalProducer()", StringComparison.Ordinal),
            "Crossing into another helper must remain unproven, not import its fallback keys");
        string[] catalog = [.. expected, "A genuinely unused resource"];
        Require(catalog.Except(usage.Keys).SequenceEqual(["A genuinely unused resource"]),
            "A literal outside a localization call must remain genuinely unused");
        Require(usage.Keys.Except(expected.Where(key => key != "Alias label")).SequenceEqual(["Alias label"]),
            "Removing a used catalog key must be detected");

        foreach (var (culture, stable, notStable, rounds) in new[]
        {
            ("en-GB", "Stable", "Not stable", "rounds"),
            ("de-AT", "Stabil", "Nicht stabil", "Schuss"),
            ("es-MX", "Estable", "No estable", "proyectiles")
        })
        {
            var locale = System.Globalization.CultureInfo.GetCultureInfo(culture);
            Require(Sr5CareerFlowStrings.Text("Stable", locale) == stable, "Standalone Stable alias");
            Require(Sr5CareerFlowStrings.Text("Not stable", locale) == notStable, "Standalone Not stable alias");
            Require(Sr5CareerFlowStrings.Text("rounds", locale) == rounds, "Inline rounds alias");
            Require(Sr5CareerFlowStrings.Text("Learn a knowledge skill", locale)
                == (culture == "en-GB" ? "Learn a knowledge skill" : culture == "de-AT"
                    ? "Wissensfertigkeit lernen" : "Aprender una habilidad de conocimiento"), "Knowledge action alias");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
