using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Chummer.Android.Native;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class ExpenseFeedbackTests
{
    internal static void Run(string workspace, Dictionary<string, string> neutral,
        Dictionary<string, string> german, Dictionary<string, string> spanish)
    {
        string native = Path.Combine(workspace, "src", "Chummer.Android", "Native");
        string source = File.ReadAllText(Path.Combine(native, "CareerCreateExpensePage.cs"));
        var usage = CatalogUsage.ReadSources(new Dictionary<string, string>
        {
            ["CareerCreateExpensePage.cs"] = source,
            ["Sr5CareerFlowStrings.cs"] = File.ReadAllText(Path.Combine(native, "Sr5CareerFlowStrings.cs"))
        });
        string[] keys = usage.Keys.Append("Nuyen").Append("Karma").Distinct().ToArray();
        Check(keys.Contains("Entry not recorded") && keys.Contains("Not enough Nuyen")
            && keys.Contains("Saving entry…") && keys.Contains("Entry saved. Return to Career to continue.")
            && keys.Contains("Reopen the runner and check the balance before trying again."),
            "Expense feedback, balance refusal and recovery must use the Career resource helper.");

        // Execute the actual correction renderer. No Core amounts, player text or dates
        // should be passed through a translation lookup or replaced with catalog copy.
        var review = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
            .OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "CareerExpenseReviewText");
        var methods = review.Members.OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.ValueText is "Correction" or "Signed")
            .Select(m => m.WithModifiers(SyntaxFactory.TokenList(
                SyntaxFactory.Token(SyntaxKind.PublicKeyword), SyntaxFactory.Token(SyntaxKind.StaticKeyword))));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(Sr5CareerFlowStrings).Assembly.Location).Distinct()
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("ExpenseCorrectionRenderer",
            [CSharpSyntaxTree.ParseText("using System; using System.Globalization; using Chummer.Android.Native; "
                + "public static class Review { " + string.Join("\n", methods.Select(m => m.NormalizeWhitespace().ToFullString())) + " }")],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Check(result.Success, "Correction renderer failed to compile: " + string.Join(" | ", result.Diagnostics));
        var correction = Assembly.Load(bytes.ToArray()).GetType("Review")!.GetMethod("Correction")!
            .CreateDelegate<Func<string, decimal, decimal, decimal, string, DateTime, string>>();
        CultureInfo priorCulture = CultureInfo.CurrentCulture, priorUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (culture, catalog) in new[] { ("en-GB", neutral), ("de-AT", german), ("es-MX", spanish) })
            {
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                foreach (string key in keys)
                {
                    Check(catalog.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value),
                        $"{culture}: missing expense resource {key}");
                    Check(Sr5CareerFlowStrings.Text(key) == value, $"{culture}: wrong expense resource {key}");
                    Check(Placeholders(key) == Placeholders(value!), $"{culture}: changed expense placeholders {key}");
                    Check(culture == "en-GB" || key is "Nuyen" or "Karma" or "OK"
                        or "{0} Karma · {1} Nuyen" or "{0} · {1} → {2}" || value != key,
                        $"{culture}: untranslated expense feedback {key}");
                }
                var date = new DateTime(2026, 12, 12, 21, 43, 0);
                string reason = "Player text: Nuyen · 1,234.50 · <keep>";
                string formatted = correction("Nuyen", -1234.5m, 27.125m, 1261.625m, reason, date);
                string Signed(decimal n) => n.ToString("+0.############################;-0.############################;0");
                string expected = string.Join("\n",
                    string.Format(catalog["{0} · {1} → {2}"], catalog["Nuyen"], Signed(-1234.5m), Signed(27.125m)),
                    string.Format(catalog["Balance change · {0}"], Signed(1261.625m)), reason, date.ToString("g"));
                Check(formatted == expected, $"{culture}: correction changed amounts, currency, player text or date");
                string fallback = "Uncatalogued player text";
                Check(Sr5CareerFlowStrings.Text(fallback) == fallback, $"{culture}: missing-key fallback changed");
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = priorCulture;
            CultureInfo.CurrentUICulture = priorUiCulture;
        }
    }

    private static string Placeholders(string value) => string.Join(",", Regex.Matches(value, @"\{\d+(?:[^}]*)\}")
        .Select(m => m.Value).Order(StringComparer.Ordinal));

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
