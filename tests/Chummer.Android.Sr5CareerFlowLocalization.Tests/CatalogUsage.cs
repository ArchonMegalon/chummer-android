using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal sealed class CatalogUsage
{
    public HashSet<string> Keys { get; } = new(StringComparer.Ordinal);
    public List<string> Dynamic { get; } = [];
    public HashSet<string> FiniteTemplates { get; } = new(StringComparer.Ordinal);
    public int Calls { get; private set; }
    public int CandidateCalls { get; private set; }

    public static CatalogUsage Read(string root)
        => ReadSources(Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .ToDictionary(path => path, File.ReadAllText));

    internal static CatalogUsage ReadSources(IReadOnlyDictionary<string, string> sources)
    {
        var trees = sources.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => CSharpSyntaxTree.ParseText(pair.Value,
                CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview), pair.Key))
            .ToArray();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("CatalogConsumers", trees.Append(
            CSharpSyntaxTree.ParseText("global using System; global using System.Linq; global using System.Collections.Generic;", CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var result = new CatalogUsage();
        callIndex = compilation.SyntaxTrees.SelectMany(tree => tree.GetRoot().DescendantNodes()
            .OfType<InvocationExpressionSyntax>()).ToLookup(CallName);
        parameterCache.Clear();
        models = compilation.SyntaxTrees.ToDictionary(tree => tree, tree => compilation.GetSemanticModel(tree));
        foreach (var tree in trees)
        {
            if (Path.GetFileName(tree.FilePath) == "Sr5CareerFlowStrings.cs") continue;
            var model = models[tree];
            foreach (var call in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                string name = CallName(call);
                if (name is not ("Text" or "Format")) continue;
                var info = model.GetSymbolInfo(call);
                var methods = info.Symbol is IMethodSymbol bound ? new[] { bound }
                    : info.CandidateSymbols.OfType<IMethodSymbol>().ToArray();
                if (methods.Length == 0 || !methods.All(IsCareer)) continue;
                if (info.Symbol is null) result.CandidateCalls++;
                result.Calls++;
                // Missing MAUI/Core references can prevent overload resolution, but all
                // candidates must still belong to this exact helper. Both Text overloads
                // take source first; Format takes it second only for CultureInfo first.
                int index = name == "Format" && model.GetTypeInfo(call.ArgumentList.Arguments[0].Expression)
                    .Type?.ToDisplayString() == "System.Globalization.CultureInfo" ? 1 : 0;
                var template = call.ArgumentList.Arguments.FirstOrDefault(arg =>
                    arg.NameColon?.Name.Identifier.ValueText is "englishSource" or "englishTemplate")?.Expression
                    ?? call.ArgumentList.Arguments[index].Expression;
                if (!AddKeys(template, model, result.Keys, compilation, new HashSet<ISymbol>(SymbolEqualityComparer.Default)))
                    result.Dynamic.Add(Identity(template));
                else result.FiniteTemplates.Add(Identity(template));
            }
        }
        return result;
    }

    private static Dictionary<SyntaxTree, SemanticModel> models = null!;
    private static ILookup<string, InvocationExpressionSyntax> callIndex = null!;
    private static readonly Dictionary<IParameterSymbol, (HashSet<string> Keys, bool Complete)> parameterCache = new(SymbolEqualityComparer.Default);
    private static string CallName(InvocationExpressionSyntax call) => call.Expression switch {
        IdentifierNameSyntax id => id.Identifier.ValueText,
        MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
        _ => ""
    };

    private static bool IsCareer(IMethodSymbol method)
        => method.ContainingType.ToDisplayString() == "Chummer.Android.Native.Sr5CareerFlowStrings";

    internal static string Identity(SyntaxNode node, string? file = null)
        => (file ?? Path.GetFileName(node.SyntaxTree.FilePath)) + " | " +
            (node.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault() switch
            {
                MethodDeclarationSyntax m => m.Identifier.ValueText,
                ConstructorDeclarationSyntax c => c.Identifier.ValueText,
                PropertyDeclarationSyntax p => p.Identifier.ValueText,
                _ => "<field>"
            }) + " | " + node.NormalizeWhitespace().ToFullString();

    private static bool AddKeys(ExpressionSyntax expression, SemanticModel model, HashSet<string> keys,
        CSharpCompilation compilation, HashSet<ISymbol> visiting)
    {
        if (expression.IsKind(SyntaxKind.NullLiteralExpression)) return true;
        if (model.GetConstantValue(expression) is { HasValue: true, Value: string value })
        { keys.Add(value); return true; }
        if (expression is ParenthesizedExpressionSyntax parens) return AddKeys(parens.Expression, model, keys, compilation, visiting);
        if (expression is ConditionalExpressionSyntax conditional)
            return AddKeys(conditional.WhenTrue, model, keys, compilation, visiting) & AddKeys(conditional.WhenFalse, model, keys, compilation, visiting);
        if (expression is SwitchExpressionSyntax choice)
        {
            bool complete = true;
            foreach (var arm in choice.Arms) complete &= AddKeys(arm.Expression, model, keys, compilation, visiting);
            return complete;
        }
        if (expression is BinaryExpressionSyntax coalesce && coalesce.IsKind(SyntaxKind.CoalesceExpression))
            return AddKeys(coalesce.Left, model, keys, compilation, visiting) & AddKeys(coalesce.Right, model, keys, compilation, visiting);
        if (expression is ElementAccessExpressionSyntax element)
            return AddKeys(element.Expression, model, keys, compilation, visiting);
        if (expression is CollectionExpressionSyntax collection)
        {
            bool complete = true;
            foreach (var item in collection.Elements)
                complete &= item is ExpressionElementSyntax elementValue && AddKeys(elementValue.Expression, model, keys, compilation, visiting);
            return complete;
        }
        if (expression is InvocationExpressionSyntax invocation)
        {
            var info = model.GetSymbolInfo(invocation);
            var methods = info.Symbol is IMethodSymbol bound ? new[] { bound }
                : info.CandidateSymbols.OfType<IMethodSymbol>().ToArray();
            if (methods.Length > 0 && methods.All(IsCareer))
            {
                int templateIndex = CallName(invocation) == "Format" && model.GetTypeInfo(invocation.ArgumentList.Arguments[0].Expression)
                    .Type?.ToDisplayString() == "System.Globalization.CultureInfo" ? 1 : 0;
                return AddKeys(invocation.ArgumentList.Arguments[templateIndex].Expression, model, keys, compilation, visiting);
            }
            // Only renderer-local producers are followed. Crossing into PhoneStrings,
            // other catalogs, or service projections would import their key universe.
            if (methods.Length == 1 && methods[0].ReturnType.SpecialType == SpecialType.System_String
                && SymbolEqualityComparer.Default.Equals(methods[0].ContainingType,
                    model.GetEnclosingSymbol(expression.SpanStart)?.ContainingType)
                && visiting.Add(methods[0]))
            {
                bool found = false, complete = true;
                foreach (var reference in methods[0].DeclaringSyntaxReferences)
                {
                    var declaration = reference.GetSyntax();
                    IEnumerable<ExpressionSyntax> returns = declaration switch
                    {
                        MethodDeclarationSyntax { ExpressionBody.Expression: { } body } => new[] { body },
                        MethodDeclarationSyntax method => method.Body?.DescendantNodes().OfType<ReturnStatementSyntax>()
                            .Where(r => r.Expression is not null).Select(r => r.Expression!) ?? [],
                        _ => []
                    };
                    foreach (var returned in returns)
                    { found = true; complete &= AddKeys(returned, models[returned.SyntaxTree], keys, compilation, visiting); }
                }
                visiting.Remove(methods[0]);
                if (found) return complete;
            }
        }
        var expressionSymbol = model.GetSymbolInfo(expression).Symbol;
        // A renderer's read-only expression property can supply a finite set of
        // notices (e.g. unavailable payments). Never infer keys across a DTO.
        if (expressionSymbol is IPropertySymbol
            {
                IsVirtual: false, IsOverride: false, IsAbstract: false, SetMethod: null,
                Type.SpecialType: SpecialType.System_String
            } property
            && SymbolEqualityComparer.Default.Equals(property.ContainingType,
                model.GetEnclosingSymbol(expression.SpanStart)?.ContainingType)
            && property.DeclaringSyntaxReferences is [var propertyReference]
            && propertyReference.GetSyntax() is PropertyDeclarationSyntax { ExpressionBody.Expression: { } propertyBody }
            && visiting.Add(property))
        {
            try { return AddKeys(propertyBody, models[propertyBody.SyntaxTree], keys, compilation, visiting); }
            finally { visiting.Remove(property); }
        }
        if (expressionSymbol is IParameterSymbol cached && parameterCache.TryGetValue(cached, out var saved))
        { keys.UnionWith(saved.Keys); return saved.Complete; }
        if (expressionSymbol is IParameterSymbol parameter && visiting.Add(parameter))
        {
            bool found = false, complete = true;
            var collected = new HashSet<string>(StringComparer.Ordinal);
            foreach (var caller in callIndex[parameter.ContainingSymbol.Name])
            {
                var callerModel = models[caller.SyntaxTree];
                var info = callerModel.GetSymbolInfo(caller);
                if (!SymbolEqualityComparer.Default.Equals(info.Symbol, parameter.ContainingSymbol)
                    && !info.CandidateSymbols.Any(symbol => SymbolEqualityComparer.Default.Equals(symbol, parameter.ContainingSymbol))) continue;
                var argument = caller.ArgumentList.Arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == parameter.Name)
                    ?? caller.ArgumentList.Arguments.ElementAtOrDefault(parameter.Ordinal);
                if (argument is null) continue;
                found = true;
                complete &= AddKeys(argument.Expression, callerModel, collected, compilation, visiting);
            }
            visiting.Remove(parameter);
            keys.UnionWith(collected);
            parameterCache[parameter] = (collected, found && complete);
            if (found) return complete;
        }
        // Local renderer variables/fields can carry finite labels. Follow only their
        // actual initializer/assignments; external values remain explicitly unresolved.
        if (expressionSymbol is ILocalSymbol or IFieldSymbol && visiting.Add(expressionSymbol))
        {
            bool found = false, complete = true;
            foreach (var syntax in expressionSymbol.DeclaringSyntaxReferences)
            {
                var declaration = syntax.GetSyntax();
                var initializer = declaration is VariableDeclaratorSyntax variable ? variable.Initializer?.Value
                    : declaration.Ancestors().OfType<IsPatternExpressionSyntax>().FirstOrDefault()?.Expression;
                if (initializer is not null)
                { found = true; complete &= AddKeys(initializer, models[initializer.SyntaxTree], keys, compilation, visiting); }
            }
            foreach (var tree in compilation.SyntaxTrees)
            {
                foreach (var assignment in tree.GetRoot().DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.Left.ToString() == expressionSymbol.Name || a.Left.ToString() == "this." + expressionSymbol.Name))
                {
                    var assignmentModel = models[tree];
                    if (!SymbolEqualityComparer.Default.Equals(assignmentModel.GetSymbolInfo(assignment.Left).Symbol, expressionSymbol)) continue;
                    found = true;
                    complete &= AddKeys(assignment.Right, assignmentModel, keys, compilation, visiting);
                }
            }
            visiting.Remove(expressionSymbol);
            if (found) return complete;
        }
        return false;
    }
}
