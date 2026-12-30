using System.Reflection;
using System.Xml.Linq;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

internal static partial class AfterRunAuthorityHarness
{
    private static void VerifyCreationPrioritySource8565(CharacterCreationRuleSourceExecutionContext sources,
        WorkspaceStoredDocument original, string originalXml)
    {
        Require(original.Document.Content == originalXml, "SETUP priority guard needs the actual original workspace.");
        var capture = typeof(CharacterCreationRuleSourceExecutionContext)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Select(field => field.GetValue(sources)).OfType<CharacterCreationRuleSourceCapture>().Single();
        var resolution = capture.CreateExecutionResolution(CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4)!;
        Require(resolution.EnablePurchaseSourceExecution() && resolution.EnableCompleteSkillCapSourceExecution()
            && resolution.EnableCandidateSourcebookSelection(), "SETUP actual retained priority source unavailable.");
        using var originalScope = (resolution.Resolver as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
        var originalContext = (originalScope ?? resolution.Resolver).TryCreateContext(originalXml)
            ?? throw new InvalidOperationException("SETUP original retained context unavailable.");
        var assembly = typeof(CharacterCreationCompletionPlanner).Assembly;
        var proofType = assembly.GetType("Chummer.Application.Characters.CharacterCreationPriorityGrantAuthority3563", true)!;
        var graphType = assembly.GetType("Chummer.Application.Characters.CharacterSheetOwnerGraph", true)!;
        var captureMethod = proofType.GetMethod("Capture", BindingFlags.Static | BindingFlags.NonPublic,
            null, [typeof(WorkspaceStoredDocument), typeof(ICharacterSourceDataContext), typeof(ICharacterCreationRuleSourceRecovery)], null)!;
        var originalProof = captureMethod.Invoke(null, [original, originalContext, null])!;
        var readPrerequisite = proofType.GetMethod("Read", BindingFlags.Instance | BindingFlags.NonPublic)!;
        // Reflection needs the optional token on newer Core builds. Both paths
        // replay the same retained source and return the draft in slot one.
        object?[] prerequisite = readPrerequisite.GetParameters() switch
        {
            [_, _, _, _, _] => [originalContext, null, null, null, null],
            [_, _, _, _, _, { IsOptional: true, ParameterType: var type }] when type == typeof(CancellationToken)
                => [originalContext, null, null, null, null, CancellationToken.None],
            _ => throw new InvalidOperationException("SETUP unexpected priority source read signature.")
        };
        Require((bool)readPrerequisite.Invoke(originalProof, prerequisite)!,
            "SETUP confirmed prerequisite source replay unavailable.");
        var root = XElement.Parse(originalXml);
        // The pending saved draft intentionally lacks final Priority fields.
        // Use the same actual compiler as preview/finalization, then bind its
        // exact graph to the concrete retained read view before source replay.
        typeof(CharacterCreationCompletionFinalizationProjector)
            .GetMethod("CompilePrerequisiteSelection", BindingFlags.Static | BindingFlags.NonPublic,
                null, [typeof(XElement), typeof(CharacterCreationPrerequisiteDraft), typeof(bool), typeof(string)], null)!
            .Invoke(null, [root, (CharacterCreationPrerequisiteDraft)prerequisite[1]!, false,
                CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4]);
        string compiledXml = root.ToString(SaveOptions.DisableFormatting);
        var read = (CharacterCreationCompiledGraphRead)typeof(CharacterCreationCompiledGraphRead)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
            .Invoke([resolution, capture.IntegrityDigest, originalXml, compiledXml,
                CharacterCreationFinalizationDigest.Compute("priority-source-guard-fixture8565")]);
        var view = resolution.CreateCompiledGraphRead(read)
            ?? throw new InvalidOperationException("SETUP exact compiled prerequisite view unavailable.");
        using var scope = (view as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
        var context = (scope ?? view).TryCreateContext(compiledXml)
            ?? throw new InvalidOperationException("SETUP compiled retained context unavailable.");
        object Capture() => captureMethod.Invoke(null, [original, context, null])!;
        var proof = Capture();
        var resolve = proofType.GetMethod("TryResolve", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object?[] resolved = [root, context, null, null, null];
        Require(proof is not null && (bool)resolve.Invoke(proof, resolved)!, "SETUP actual native priority proof refused.");
        string digest = (string)resolved[4]!;
        var revalidate = graphType.GetMethod("RevalidatePrioritySource8110", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var compile = graphType.GetMethod("CompilePrioritySkillGrants3563", BindingFlags.Instance | BindingFlags.NonPublic,
            null, [proofType], null)!;
        object Graph(ICharacterSourceDataContext source) => Activator.CreateInstance(graphType,
            BindingFlags.Instance | BindingFlags.NonPublic, null, [root, source, new List<Func<bool>>(), null], null)!;
        bool Check(object graph, object? grant = null, string? expected = null)
            => (bool)revalidate.Invoke(graph, [grant ?? proof, expected ?? digest])!;
        bool Cold()
        {
            object?[] args = [root, context, null, null, null];
            return (bool)resolve.Invoke(proof, args)! && (string)args[4]! == digest;
        }

        using var count = new PrioritySourceCounter8565();
        var unseeded = Graph(context);
        Require(Check(unseeded) && Check(unseeded) && count.Hits == 0 && count.InitialSeeds8566 == 0 && Cold(),
            "An uncompiled graph seeded or reused a private priority observation.");
        var graph = Graph(context);
        // Only the real compiler's completed grant/owner reconciliation may seed
        // reuse. Calling revalidation on a bare graph must remain cold.
        compile.Invoke(graph, [proof]);
        Require(count.InitialSeeds8566 == 1 && count.Hits == 0,
            "Actual priority compilation did not issue exactly one initial source observation.");
        Require(Check(graph) && count.Hits == 1 && Check(graph) && count.Hits == 2 && Cold(),
            "Real retained priority cold/warm observations differ or bypass initial evaluation.");
        int hits = count.Hits;
        Require(!Check(graph, expected: CharacterCreationFinalizationDigest.Compute("foreign-priority8565"))
            && count.Hits == hits, "A different expected source digest reused the old priority proof.");
        var foreign = Capture();
        Require(!ReferenceEquals(proof, foreign) && Check(graph, foreign) && count.Hits == hits,
            "A different privately captured proof incorrectly used another proof's observation.");

        string? talent = root.Element("prioritytalent")?.Value;
        Require(talent is not null, "SETUP original character has no priority talent selection.");
        root.SetElementValue("prioritytalent", "not-the-selected-talent8565");
        Require(!Check(graph) && !Cold() && count.Hits == hits,
            "Changed priority selection retained a successful source observation.");
        root.SetElementValue("prioritytalent", talent);
        var alias = root.Element("alias");
        string? oldAlias = alias?.Value;
        root.SetElementValue("alias", "different-whole-root8565");
        Require(Check(graph) == Cold() && count.Hits == hits,
            "Different whole-root bytes reused the prior observation or differ from cold replay.");
        if (alias is null) root.Element("alias")!.Remove(); else root.SetElementValue("alias", oldAlias);
        Require(Check(graph) && count.Hits == hits + 1, "Exact root restoration changed valid priority semantics.");

        hits = count.Hits;
        bool threadResult = false;
        Exception? threadError = null;
        var thread = new Thread(() => { try { threadResult = Check(graph); } catch (Exception error) { threadError = error; } });
        thread.Start();
        Require(thread.Join(TimeSpan.FromSeconds(15)) && threadError is null && threadResult && count.Hits == hits,
            "A separate thread reused private observations or failed the existing independent replay path.");

        var adapter = DispatchProxy.Create<ICharacterSourceDataContext, PrioritySourceAdapter8565>();
        var proxy = (PrioritySourceAdapter8565)(object)adapter;
        proxy.Target = context;
        var publicGraph = Graph(adapter);
        compile.Invoke(publicGraph, [proof]);
        Require(count.InitialSeeds8566 == 1 && count.Hits == hits,
            "A caller-supplied context acquired a compiler-seeded priority observation.");
        Require(Check(publicGraph), "Forwarded public context failed its existing cold replay.");
        int calls = proxy.Calls;
        Require(Check(publicGraph) && proxy.Calls > calls && count.Hits == hits,
            "A caller-supplied context acquired retained-source reuse.");

        // Inject an observed source-invalid state into this real private snapshot,
        // then restore the test marker. Its already-invalid graph must stay refused.
        var snapshot = context.GetType().GetField("_sourceInputs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(context)!;
        var drift = (HashSet<string>)snapshot.GetType().GetField("_driftedFiles", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(snapshot)!;
        const string marker = "priority-source-test-drift8565";
        Require(drift.Add(marker), "SETUP test source marker already exists.");
        try { Require(!Check(graph), "Observed private source drift retained a successful priority proof."); }
        finally { drift.Remove(marker); }
        Require(!Check(graph) && count.Hits == hits, "A source-invalid graph recovered its old cached observation.");
        Console.WriteLine("PASS actual private priority source matches cold replay; changed root/selection/digest/proof, public adapter, separate thread and observed source drift cannot retain a stale observation");
    }

    private sealed class PrioritySourceCounter8565 : System.Diagnostics.Tracing.EventListener
    {
        internal int Hits { get; private set; }
        internal int InitialSeeds8566 { get; private set; }
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "Chummer-Completion-Cost3340")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Informational);
        }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs value)
        {
            if (value.EventId == 1 && value.Payload is { Count: > 0 } && value.Payload[0] is int phase)
            {
                if (phase == 8565) Hits++;
                if (phase == 8566) InitialSeeds8566++;
            }
        }
    }
}

public class PrioritySourceAdapter8565 : DispatchProxy
{
    public ICharacterSourceDataContext Target { get; set; } = null!;
    public int Calls { get; private set; }
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        Calls++;
        return targetMethod!.Invoke(Target, args);
    }
}
