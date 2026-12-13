using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class AugmentationPurchaseTextTests
{
    private static readonly (string Input, string CyberwareKey)[] Labels =
    [
        ("Back to options", "Back to options"),
        ("Bioware", "Cyberware"),
        ("Bioware purchases could not be loaded. Reload to check the current runner and any pending purchase.",
            "Cyberware purchases could not be loaded. Reload to check the current runner and any pending purchase."),
        ("Buy bioware", "Cyberware grades and Adapsin"),
        ("Check bioware purchase", "Check cyberware purchase"),
        ("Checking bioware purchase", "Checking cyberware purchase"),
        ("Choose another purchase", "Choose another purchase"),
        ("Confirm purchase", "Confirm purchase"),
        ("Grade", "Grade"),
        ("No supported Bioware purchases are available for this runner.",
            "No supported Cyberware purchases are available for this runner."),
        ("Reload bioware purchases", "Reload cyberware purchases"),
        ("Review purchase", "Review purchase"),
        ("The selected Bioware source changed. Reload the purchase options.",
            "The selected Cyberware source changed. Reload the purchase options."),
        ("Update quote", "Update quote"),
        ("Waiting stopped. Check the saved result before starting another purchase.",
            "Waiting stopped. Check the saved result before starting another purchase.")
    ];

    private static readonly string[] Notices =
    [
        "Implant purchase verified in the saved runner.",
        "Review the cost and effects, then confirm the purchase.",
        "The purchase result is unknown. Check the saved result again. The purchase will not be repeated.",
        "The purchase result is unknown. Reopen recovery to check the saved runner.",
        "The purchase was not saved."
    ];

    internal static HashSet<string> Run(string workspace, Dictionary<string, string> neutral,
        Dictionary<string, string> german, Dictionary<string, string> spanish, SourceProducer producer)
    {
        string native = Path.Combine(workspace, "src", "Chummer.Android", "Native");
        const string pageFile = "Sr5CareerBiowarePurchasePage.cs";
        var page = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(native, pageFile))).GetRoot();
        var noticeCall = AssertNoticeWrapper(page);
        Reject(() => AssertNoticeWrapper(page.ReplaceNode(noticeCall, noticeCall.ArgumentList.Arguments[0].Expression)),
            "A Render that displays snapshot.Notice without PurchaseText must fail");

        // Only this page's four wrapper entry points contribute label inputs.
        var labelInputs = page.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(call => call.Expression is IdentifierNameSyntax name
                && name.Identifier.ValueText is "PurchaseText" or "Picker" or "AddAction" or "ShowRecoveryReload")
            .Select(call => call.ArgumentList.Arguments[0].Expression).OfType<LiteralExpressionSyntax>()
            .Where(literal => literal.IsKind(SyntaxKind.StringLiteralExpression))
            .Select(literal => literal.Token.ValueText).ToHashSet(StringComparer.Ordinal);
        Check(labelInputs.SetEquals(Labels.Select(label => label.Input)), "Purchase wrapper label inputs changed");
        Check(producer.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(Notices), "Declared purchase notices changed");
        var producerLiterals = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(native, producer.File)))
            .GetRoot().DescendantNodes().OfType<LiteralExpressionSyntax>()
            .Where(literal => literal.IsKind(SyntaxKind.StringLiteralExpression))
            .Select(literal => literal.Token.ValueText).ToHashSet(StringComparer.Ordinal);
        Check(Notices.All(producerLiterals.Contains), "A purchase notice no longer occurs in its declared producer");

        var wrapper = page.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "PurchaseText");
        var lookup = (InvocationExpressionSyntax)wrapper.ExpressionBody!.Expression;
        Check(producer.Consumer == CatalogUsage.Identity(lookup.ArgumentList.Arguments[0].Expression, pageFile),
            "Purchase producer must name the actual canonical lookup boundary");

        // Execute the actual instance method with only its kind field stubbed; Text uses product resources.
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(Sr5CareerFlowStrings).Assembly.Location).Distinct()
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("AugmentationPurchaseCopy",
            [CSharpSyntaxTree.ParseText("""
                using System;
                using static Chummer.Android.Native.Sr5CareerFlowStrings;
                enum CharacterAugmentationKind { Bioware, Cyberware }
                public sealed class PurchaseCopy(bool cyberware)
                {
                    private readonly CharacterAugmentationKind _kind = cyberware
                        ? CharacterAugmentationKind.Cyberware : CharacterAugmentationKind.Bioware;
                """ + wrapper.WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword)))
                    .NormalizeWhitespace().ToFullString() + "}")],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Check(result.Success, "Purchase wrapper failed to compile: " + string.Join(" | ", result.Diagnostics));
        var type = Assembly.Load(bytes.ToArray()).GetType("PurchaseCopy")!;
        var bioware = type.GetMethod("PurchaseText")!.CreateDelegate<Func<string, string>>(
            Activator.CreateInstance(type, new object[] { false })!);
        var cyberware = type.GetMethod("PurchaseText")!.CreateDelegate<Func<string, string>>(
            Activator.CreateInstance(type, new object[] { true })!);
        var cases = Labels.Concat(Notices.Select(key => (Input: key, CyberwareKey: key))).ToArray();
        var proven = new HashSet<string>(StringComparer.Ordinal);
        var priorCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (culture, catalog) in new[] { ("en-GB", neutral), ("de-AT", german), ("es-MX", spanish) })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                foreach (var (input, cyberwareKey) in cases)
                {
                    AssertOutput(bioware, input, input, catalog, culture);
                    AssertOutput(cyberware, input, cyberwareKey, catalog, culture);
                    proven.Add(input);
                    proven.Add(cyberwareKey);
                }
                // Missing translations must fail even when the real helper can fall back to English.
                foreach (var (input, key) in new[] { ("Buy bioware", "Cyberware grades and Adapsin"), (Notices[0], Notices[0]) })
                {
                    var missing = new Dictionary<string, string>(catalog, StringComparer.Ordinal);
                    missing.Remove(key);
                    Reject(() => AssertOutput(cyberware, input, key, missing, culture),
                        $"{culture}: a missing required purchase translation must fail: {key}");
                }
            }
        }
        finally { CultureInfo.CurrentUICulture = priorCulture; }
        return proven;
    }

    private static InvocationExpressionSyntax AssertNoticeWrapper(SyntaxNode page)
    {
        var render = page.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Render");
        var notice = render.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(call => call.Expression.ToString() == "NativeTheme.Body")
            .Select(call => call.ArgumentList.Arguments[0].Expression).OfType<InvocationExpressionSyntax>()
            .SingleOrDefault(call => call.Expression.ToString() == "PurchaseText"
                && call.ArgumentList.Arguments.Count == 1
                && call.ArgumentList.Arguments[0].Expression.ToString() == "snapshot.Notice");
        Check(notice is not null, "Render must display snapshot.Notice through PurchaseText");
        return notice!;
    }

    private static void AssertOutput(Func<string, string> render, string input, string key,
        Dictionary<string, string> catalog, string culture)
    {
        Check(catalog.TryGetValue(key, out string? expected) && !string.IsNullOrWhiteSpace(expected),
            $"{culture}: missing purchase resource {key}");
        Check(render(input) == expected, $"{culture}: wrong purchase wrapper result for {input} -> {key}");
    }

    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException(message);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
