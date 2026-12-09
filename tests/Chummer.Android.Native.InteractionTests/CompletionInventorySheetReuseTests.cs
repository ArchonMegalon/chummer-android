using System.Reflection;
using System.Xml.Linq;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

internal static partial class AfterRunAuthorityHarness
{
    private static void VerifyInventorySheetRead8573(CharacterCreationRuleSourceExecutionContext sources,
        WorkspaceStoredDocument original, string compiledXml)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var capture = typeof(CharacterCreationRuleSourceExecutionContext)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Select(field => field.GetValue(sources)).OfType<CharacterCreationRuleSourceCapture>().Single();
        var resolution = capture.CreateExecutionResolution(CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4)!;
        Require(resolution.EnablePurchaseSourceExecution() && resolution.EnableCompleteSkillCapSourceExecution()
            && resolution.EnableCandidateSourcebookSelection(), "SETUP actual inventory sheet sources unavailable.");
        using var originalScope = ((ICharacterSourceDataResolverOperationScopeFactory)resolution.Resolver).CreateOperationScope();
        var originalContext = originalScope.TryCreateContext(original.Document.Content)!;
        var assembly = typeof(CharacterCreationCompletionPlanner).Assembly;
        var proofType = assembly.GetType("Chummer.Application.Characters.CharacterCreationPriorityGrantAuthority3563", true)!;
        var captureMethod = proofType.GetMethod("Capture", BindingFlags.Static | BindingFlags.NonPublic,
            null, [typeof(WorkspaceStoredDocument), typeof(ICharacterSourceDataContext), typeof(ICharacterCreationRuleSourceRecovery)], null)!;
        var proof = captureMethod.Invoke(null, [original, originalContext, null])!;
        var read = (CharacterCreationCompiledGraphRead)typeof(CharacterCreationCompiledGraphRead)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
            .Invoke([resolution, capture.IntegrityDigest, original.Document.Content, compiledXml,
                CharacterCreationFinalizationDigest.Compute("actual-reviewed-inventory-sheet8573")]);
        var view = resolution.CreateCompiledGraphRead(read)!;
        using var parentScope = ((ICharacterSourceDataResolverOperationScopeFactory)view).CreateOperationScope();
        using var scope = (ICharacterSourceDataResolverOperationScope)parentScope.GetType()
            .GetMethod("CreateRetainedCreationSheetScope8573", BindingFlags.Instance | BindingFlags.Public)!.Invoke(parentScope, null)!;
        var context = scope.TryCreateContext(compiledXml)!;
        var type = assembly.GetType("Chummer.Application.Characters.CharacterCreationInventorySheetRead8573", true)!;
        IDisposable Create(ICharacterSourceDataResolver reader) => (IDisposable)Activator.CreateInstance(type,
            BindingFlags.Instance | BindingFlags.NonPublic, null, [reader, proof], null)!;
        var method = type.GetMethod("TryRead", BindingFlags.Instance | BindingFlags.NonPublic)!;
        bool Read(object cache, ICharacterSourceDataResolver reader, string xml, out string? digest, object? grant = null)
        {
            object?[] args = [xml, reader, grant ?? proof, null];
            bool result = (bool)method.Invoke(cache, args)!; digest = (string?)args[3]; return result;
        }
        object?[] coldArgs = [compiledXml, scope, proof, null];
        Require((bool)type.GetMethod("TryReadCold", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, coldArgs)!,
            "SETUP actual reviewed final graph did not pass the independent complete sheet calculation.");
        string expected = (string)coldArgs[3]!;
        using var count = new InventorySheetCounter8573();
        using var cache = Create(scope);
        Require(Read(cache, scope, compiledXml, out var first) && first == expected && count.Hits == 0
            && Read(cache, scope, compiledXml, out var warm) && warm == expected && count.Hits == 1,
            "Actual retained inventory sheet digest differs from cold calculation or bypasses initial evaluation.");
        int hits = count.Hits;
        var foreignProof = captureMethod.Invoke(null, [original, originalContext, null])!;
        Require(!ReferenceEquals(proof, foreignProof) && !Read(cache, scope, compiledXml, out _, foreignProof)
            && !Read(cache, view, compiledXml, out _) && count.Hits == hits,
            "Foreign private proof or resolver borrowed the operation's successful sheet observation.");

        bool otherThread = true; Exception? threadError = null;
        var thread = new Thread(() => { try { otherThread = Read(cache, scope, compiledXml, out _); }
            catch (Exception error) { threadError = error; } }) { IsBackground = true };
        thread.Start();
        Require(thread.Join(TimeSpan.FromSeconds(10)) && threadError is null && !otherThread && count.Hits == hits,
            "Inventory sheet reuse escaped its synchronous thread.");

        var adapter = DispatchProxy.Create<ICharacterSourceDataResolver, InventoryResolverAdapter8573>();
        var proxy = (InventoryResolverAdapter8573)(object)adapter; proxy.Target = scope;
        using (var publicCache = Create(adapter))
        {
            Require(Read(publicCache, adapter, compiledXml, out var publicFirst) && publicFirst == expected,
                "Public adapter changed the independent sheet result.");
            int calls = proxy.Calls;
            Require(Read(publicCache, adapter, compiledXml, out var publicAgain) && publicAgain == expected
                && proxy.Calls > calls && count.Hits == hits, "A public adapter acquired private retained sheet reuse.");
        }
        using (var changedCache = Create(scope))
        {
            Require(Read(changedCache, scope, compiledXml, out _), "SETUP changed-XML guard failed.");
            var root = XElement.Parse(compiledXml); root.SetElementValue("alias", "changed-exact-graph8573");
            Require(!Read(changedCache, scope, root.ToString(SaveOptions.DisableFormatting), out _)
                && !Read(changedCache, scope, compiledXml, out _) && count.Hits == hits,
                "Changed graph or restoration revived an invalidated exact graph observation.");
        }
        var snapshot = context.GetType().GetField("_sourceInputs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(context)!;
        var drift = (HashSet<string>)snapshot.GetType().GetField("_driftedFiles", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(snapshot)!;
        const string marker = "inventory-sheet-drift8573";
        Require(drift.Add(marker), "SETUP inventory source drift marker already exists.");
        try { Require(!Read(cache, scope, compiledXml, out _), "Source drift retained a successful inventory sheet."); }
        finally { drift.Remove(marker); }
        Require(!Read(cache, scope, compiledXml, out _) && count.Hits == hits,
            "Source restoration revived invalidated inventory sheet reuse.");
        using var expired = Create(scope);
        Require(Read(expired, scope, compiledXml, out _), "SETUP lifetime observation unavailable.");
        scope.Dispose();
        bool disposedSource = false;
        try { Read(expired, scope, compiledXml, out _); }
        catch (TargetInvocationException error) when (error.InnerException is ObjectDisposedException) { disposedSource = true; }
        Require(disposedSource && !Read(expired, scope, compiledXml, out _),
            "Disposed source operation retained or revived its inventory sheet observation.");
        expired.Dispose();
        Require(!Read(expired, scope, compiledXml, out _), "Disposed inventory sheet remained usable.");
        Console.WriteLine("PASS actual reviewed inventory sheet equals independent cold calculation; changed XML, foreign resolver/proof, public adapter, thread, source drift/restoration and disposed lifetimes refuse reuse; elapsed_ms=" + timer.ElapsedMilliseconds);
    }

    private sealed class InventorySheetCounter8573 : System.Diagnostics.Tracing.EventListener
    {
        internal int Hits { get; private set; }
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "Chummer-Completion-Cost3340") EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Informational);
        }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs value)
        {
            if (value.EventId == 1 && value.Payload is { Count: > 0 } && value.Payload[0] is int phase && phase == 8573) Hits++;
        }
    }
}

public class InventoryResolverAdapter8573 : DispatchProxy
{
    public ICharacterSourceDataResolver Target { get; set; } = null!;
    public int Calls { get; private set; }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    { Calls++; return method!.Invoke(Target, args); }
}
