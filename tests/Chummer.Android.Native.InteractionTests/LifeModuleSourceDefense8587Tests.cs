using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;

internal static partial class AfterRunAuthorityHarness
{
    private static void VerifyLifeModuleRetainedCatalogParity8587(string contentRoot)
    {
        string path = Path.Combine(contentRoot, "data", "lifemodules.xml");
        byte[] bytes = File.ReadAllBytes(path);
        var original = new Chummer.Infrastructure.Xml.XmlLifeModulesCatalogService(path);
        var retained = new Chummer.Infrastructure.Xml.XmlLifeModulesCatalogService(bytes.AsMemory());
        var originalAuthority = original.GetAuthority();
        var retainedAuthority = retained.GetAuthority();
        Require(JsonSerializer.Serialize(originalAuthority) == JsonSerializer.Serialize(retainedAuthority)
            && original.ReadSourceBytes(originalAuthority.RawXmlDigest)!.SequenceEqual(bytes)
            && retained.ReadSourceBytes(retainedAuthority.RawXmlDigest)!.SequenceEqual(bytes),
            "Retained module parsing changed the actual catalog bytes or source identity.");

        var originalOptions = original.GetOptionProjections();
        var retainedOptions = retained.GetOptionProjections();
        // Exactly the real Cyclops journey, including its parent-bound nationality.
        foreach (string id in new[] { "83c132b5-fcf5-4a43-b9de-6c8ab206a586", "924ccfd0-136c-4385-94fe-a8d7be2eb7ed",
                     "f0393b9e-2698-4955-bd31-112b619ac7b8", "5a2eee69-cedb-403e-9649-fdc9a1377374",
                     "47bf63cf-9a2a-4008-b455-c8ab68add581" })
        {
            var expected = originalOptions.Single(row => row.ModuleId == id);
            var actual = retainedOptions.Single(row => row.ModuleId == id);
            foreach (var version in expected.Versions)
            {
                var replay = actual.Versions.Single(row => row.VersionId == version.VersionId);
                Require(JsonSerializer.Serialize(version.Requirements) == JsonSerializer.Serialize(replay.Requirements),
                    "Retained module requirement projection differs: " + id + "/" + version.VersionId);
            }
            Require(JsonSerializer.Serialize(expected) == JsonSerializer.Serialize(actual),
                "Retained module effect/prompt/source projection differs: " + id);
        }
        var requirement = retainedOptions.Single(row => row.ModuleId == "83c132b5-fcf5-4a43-b9de-6c8ab206a586")
            .Versions.Single(row => row.VersionId == "db539cd7-d694-4f9c-9e4c-e24a3bcd0128").Requirements.Single();
        Require(requirement.SubjectKind == "metatype" && requirement.AcceptedValues.Contains("Troll")
            && XElement.Parse(requirement.RawXml).Elements("metatype").Any(row => row.Value == "Troll"),
            "The actual Cyclops nationality lost its parent-metatype requirement.");
        Console.WriteLine("PASS actual Cyclops module path/retained catalog parity8587; bytes and requirements retained.");
    }

    // Insertion hook for the sibling's real Troll -> Cyclops construction fixture.
    // Requires the actual confirmed observation and its production resolver; this
    // helper never invents a source receipt or a finalized-module ownership proof.
    internal static void VerifyConstructedCyclopsDefense8587(WorkspaceStoredDocument observation,
        ICharacterSourceDataResolver resolver)
    {
        const string cyclopeanId = "acd06d4f-7f09-4d80-8bab-006b680392a2";
        string original = observation.Document.Content;
        var root = XElement.Parse(original);
        var saved = root.Element("qualities")!.Elements("quality")
            .Single(q => q.Element("sourceid")?.Value == cyclopeanId);
        Guid ownerId = Guid.Parse(saved.Element("guid")!.Value);
        using var scope = (resolver as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
        var context = (scope ?? resolver).TryCreateContext(original)!;
        Require(context is ICharacterSheetOwnerSourceContext, "SETUP real owner source context unavailable.");
        var sources = (ICharacterSheetOwnerSourceContext)context;
        Require(sources.TryResolveSheetOwnerSource("Quality", Guid.Parse(cyclopeanId), out var receipt)
            && receipt is not null, "SETUP exact admitted Cyclopean Eye source unavailable.");
        var source = XElement.Parse(receipt!.SourceXml);
        Require(source.Element("name")?.Value == "Cyclopean Eye" && source.Element("source")?.Value == "RF"
            && source.Element("bonus")!.Element("defensetest")?.Value == "-1",
            "SETUP stock Cyclopean Eye defense source changed.");

        var sheet = CharacterSheetDerivedQuery.Parse(observation, resolver);
        Require(sheet.UnavailableReason is null && sheet.DefenseUnavailableReason is null && sheet.DefensePool is not null,
            "Constructed Cyclops defense unavailable: " + sheet.UnavailableReason + sheet.DefenseUnavailableReason
                + (sheet.UnavailableReason is null ? string.Empty : DescribeFinalizedCyclopsAuthority8587(observation, context)));
        var trait = sheet.GrantedTraits.Single(row => row.SourceId == receipt.SourceId);
        Require(trait is { Kind: "Quality", Name: "Cyclopean Eye", SourceBook: "RF", ActionUnavailableReason: null, MechanicsUnavailableReason: null }
            && trait.OwnerId == ownerId && trait.ParentMetatypeId == Guid.Parse(root.Element("metatypeid")!.Value)
            && trait.SelectedMetatypeId == Guid.Parse(root.Element("metavariantid")!.Value),
            "Reopened Cyclopean Eye lost its source-bound quality/parent/variant readback.");
        var contribution = sheet.RuleModifiers!.Single(m => m.OwnerId == ownerId
            && m.Kind == CharacterSheetRuleModifierKind.SourceDefenseTestPenalty);
        Require(contribution.Value == -1 && contribution.SourceId == receipt.SourceId
            && contribution.SourceDigest == CharacterCreationFinalizationDigest.Compute(source.ToString(SaveOptions.DisableFormatting))
            && contribution.ActionUnavailableReason is null
            && !sheet.RuleModifiers.Any(m => m.Kind == CharacterSheetRuleModifierKind.UnresolvedDefenseTest),
            "Defense contribution lost its exact current source/owner or remained unresolved.");
        var ownedRows = root.Element("improvements")!.Elements().Where(e => e.Element("sourcename")?.Value == ownerId.ToString("D")).ToArray();
        Require(ownedRows.Length == 2 && ownedRows.Count(e => e.Element("improvementttype")?.Value == "SkillCategory"
                && e.Element("improvedname")?.Value == "Combat Active" && e.Element("val")?.Value == "-1") == 1
            && ownedRows.Count(e => e.Element("improvementttype")?.Value == "Skill"
                && e.Element("improvedname")?.Value == "Gunnery" && e.Element("val")?.Value == "-1") == 1,
            "Cyclopean Eye must persist only the two distinct native skill rows, once each.");

        // This hook targets the simple Cyclops fixture, without unrelated Dodge
        // qualities. Do not silently subtract those effects from a complex runner.
        Require(!root.Element("improvements")!.Elements().Any(e => e.Element("improvementttype")?.Value == "Dodge"),
            "SETUP use the Cyclops fixture without another Dodge contributor.");
        int raw = sheet.Attributes.Single(a => a.Name == "REA").Total + sheet.Attributes.Single(a => a.Name == "INT").Total - 1;
        Require(sheet.DefensePool == Math.Max(0, raw + sheet.Condition!.WoundModifier
            + (sheet.SustainedSpellPreparation?.DicePoolPenalty ?? 0)), "Defense source penalty was lost or applied twice.");

        // Exercise the actual Play basis and its preview recalculation, including
        // wounds/sustaining and repeated projection from the captured raw basis.
        var assembly = typeof(CharacterSheetDerivedQuery).Assembly;
        object?[] playArgs = [observation, resolver, null];
        var play = (CharacterSheetDerivedSection)typeof(CharacterSheetDerivedQuery)
            .GetMethod("ParsePlaySustaining5262", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, playArgs)!;
        Require(play.UnavailableReason is null && play.DefenseUnavailableReason is null
            && play.DefensePool == Math.Max(0, raw + (play.SustainedSpellPreparation?.DicePoolPenalty ?? 0)),
            "Constructed Cyclops uninjured Play read lost its defense penalty.");
        Require(play.GrantedTraits.Single(row => row.SourceId == receipt.SourceId) == trait,
            "Play changed the source-bound Cyclopean Eye quality readback.");
        if (playArgs[2] is SessionPlaySustainingAuthority authority)
        {
            Require(authority.Basis.RawDefense == raw, "Play capture omitted or duplicated the source penalty.");
            var recalculate = assembly.GetType("Chummer.Application.Session.SessionPlaySustainingEffects", true)!
                .GetMethod("Recalculate", BindingFlags.Static | BindingFlags.NonPublic)!;
            var state = new SessionPlaySustainingProjection(authority.Digest, authority.Choices, authority.Baseline, 1, -2);
            var preview = (CharacterSheetDerivedSection)recalculate.Invoke(null, [play, authority, state, -1])!;
            var repeated = (CharacterSheetDerivedSection)recalculate.Invoke(null, [preview, authority, state, -1])!;
            Require(preview.DefensePool == Math.Max(0, raw - 3) && repeated.DefensePool == preview.DefensePool,
                "Play preview compounds the quality, wound, or sustaining penalty.");
        }
        else Console.WriteLine("NOT EXERCISED sustaining8587: this actual runner has no sustaining authority; use a Career Cyclops with a supported sustained spell for that case.");

        VerifySourceDefenseCompiler8587(context, saved);
        VerifyConstructedCyclopsRefusals8587(observation, resolver, ownerId);

        // File-format roundtrip only: native Windows loading remains controller work.
        var roundtrip = XElement.Parse(XElement.Parse(original).ToString(SaveOptions.DisableFormatting));
        Require(XNode.DeepEquals(root, roundtrip) && XNode.DeepEquals(saved.Element("bonus"),
                roundtrip.Element("qualities")!.Elements().Single(q => q.Element("guid")?.Value == ownerId.ToString("D")).Element("bonus"))
            && roundtrip.Element("improvements")!.Elements().All(e => e.Element("improvementttype")?.Value != "DefenseTest")
            && observation.Document.Content == original, "Legacy XML roundtrip changed retained source or invented an Improvement type.");
        var oldModifier = new CharacterSheetRuleModifier(ownerId, CharacterSheetRuleModifierKind.UnresolvedDefenseTest, "Defense", -1);
        Require(!JsonSerializer.Serialize(oldModifier).Contains("SourceId", StringComparison.Ordinal)
            && !JsonSerializer.Serialize(oldModifier).Contains("SourceDigest", StringComparison.Ordinal),
            "New optional fields changed older modifier JSON shape.");
        Console.WriteLine("PASS constructed Cyclops source defense, skill separation, Play read, applicable sustaining preview, and XML-format roundtrip8587.");
    }

    private static string DescribeFinalizedCyclopsAuthority8587(WorkspaceStoredDocument observation,
        ICharacterSourceDataContext context)
    {
        var state = observation.Document.AuxiliaryState;
        bool archiveValid = state.CharacterCreationFinalizationArchive is { } archive
            && state.CharacterCreationFinalizationReceipts is { Count: 1 } receipts
            && CharacterCreationLifeModuleFinalizationTransaction.IsValidArchive(observation.Id, archive, receipts[0].Receipt);
        try
        {
            object?[] args = [observation, context, null];
            object? plan = typeof(CharacterCreationFoundationService).GetMethod("CompileFinalizedLifeModulesForCareer",
                BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, args);
            return $" [archiveValid={archiveValid}; currentModulePlan={plan is not null}; currentContextBound={args[2] is string { Length: > 0 }}]";
        }
        catch (TargetInvocationException error)
        {
            return $" [archiveValid={archiveValid}; moduleReplayException={error.InnerException?.GetType().Name}]";
        }
    }

    private static void VerifyConstructedCyclopsRefusals8587(WorkspaceStoredDocument observation,
        ICharacterSourceDataResolver resolver, Guid ownerId)
    {
        Refuse("changed quality owner", (_, eye) => eye.SetElementValue("guid", Guid.NewGuid().ToString("D")));
        Refuse("foreign quality source", (_, eye) => eye.SetElementValue("sourceid", Guid.NewGuid().ToString("D")));
        Refuse("forged retained defense", (_, eye) => eye.Element("bonus")!.Element("defensetest")!.Value = "-2");
        Refuse("missing racial origin", (_, eye) => eye.SetElementValue("qualitysource", "Selected"));
        Refuse("missing entire racial grant", (root, eye) =>
        {
            eye.Remove();
            root.Element("improvements")!.Elements().Where(row => row.Element("sourcename")?.Value == ownerId.ToString("D")).Remove();
        });
        Refuse("duplicate saved skill effect", (root, _) => root.Element("improvements")!.Add(new XElement(
            root.Element("improvements")!.Elements().First(row => row.Element("sourcename")?.Value == ownerId.ToString("D")))));

        var state = observation.Document.AuxiliaryState;
        var archive = state.CharacterCreationFinalizationArchive!;
        var stale = state with { CharacterCreationFinalizationArchive = archive with
        {
            State = archive.State with { CharacterCreationFoundationDraft = archive.State.CharacterCreationFoundationDraft! with
                { DraftDigest = CharacterCreationFinalizationDigest.Compute("stale-cyclops-archive8587") } }
        } };
        var staleObservation = observation with { Document = observation.Document with
            { State = observation.Document.State with { AuxiliaryState = stale } } };
        Require(CharacterSheetDerivedQuery.Parse(staleObservation, resolver).UnavailableReason is not null,
            "Stale finalization archive admitted by the complete Cyclops sheet.");
        Require(XElement.Parse(observation.Document.Content).Element("qualities")!.Elements("quality")
            .Single(row => row.Element("guid")?.Value == ownerId.ToString("D")).Element("bonus")!.Element("defensetest")!.Value == "-1",
            "Negative read probes changed the actual saved observation.");

        void Refuse(string label, Action<XElement, XElement> mutate)
        {
            var root = XElement.Parse(observation.Document.Content);
            var eye = root.Element("qualities")!.Elements("quality").Single(row => row.Element("guid")?.Value == ownerId.ToString("D"));
            mutate(root, eye);
            var changed = observation with { Document = observation.Document with
                { State = observation.Document.State with { Payload = root.ToString(SaveOptions.DisableFormatting) } } };
            Require(CharacterSheetDerivedQuery.Parse(changed, resolver).UnavailableReason is not null,
                "Complete Cyclops sheet admitted " + label + ".");
        }
    }

    private static void VerifySourceDefenseCompiler8587(ICharacterSourceDataContext context, XElement saved)
    {
        var active = new DefenseGraphProbe8587(context, saved);
        active.Compile();
        Require(active.Penalty == -1 && active.Unavailable is null && active.Expected.Count == 2,
            "Exact stock source did not produce one portable penalty and two legacy skill effects.");
        var sources = (ICharacterSheetOwnerSourceContext)context;
        foreach (string skillName in new[] { "Pistols", "Gunnery" })
        {
            Require(sources.TryResolveSheetNamedSource("Skill", skillName, out var skill) && skill is not null,
                "SETUP stock skill source unavailable: " + skillName);
            var definition = XElement.Parse(skill!.SourceXml);
            int modifier = (int)active.Call("SkillModifier", skillName, definition.Element("category")!.Value,
                definition.Element("skillgroup")?.Value ?? "", definition.Element("attribute")!.Value, false)!;
            Require(modifier == -1, "Combat/Gunnery skill modifier was lost or doubled: " + skillName);
        }
        ExpectDefenseRefusal8587(active.Compile, "Repeated source compilation did not fail closed.");

        var disabled = new DefenseGraphProbe8587(context, saved, enabled: false);
        disabled.Compile();
        Require(disabled.Penalty == 0 && disabled.Unavailable is null
            && disabled.Expected.All(e => e.Element("enabled")?.Value == "0"), "Disabled owner retained mechanics.");
        var suppressed = new DefenseGraphProbe8587(context, saved);
        suppressed.Compile();
        suppressed.Suppressed.Add(Guid.Parse(saved.Element("guid")!.Value));
        Require(suppressed.Penalty == 0 && suppressed.Modifiers?.Any(m =>
            m.Kind == CharacterSheetRuleModifierKind.SourceDefenseTestPenalty) != true, "Suppressed owner retained defense.");

        var finalized = new DefenseGraphProbe8587(context, saved);
        finalized.Call("CompileFinalizedSourceDefense8587", finalized.Owner);
        Require(finalized.Penalty == -1 && finalized.Expected.Count == 0,
            "Finalized-module source pass redispatched its existing skill effects.");

        var missingBonus = new XElement(saved); missingBonus.Element("bonus")!.Remove();
        ExpectDefenseRefusal8587(() => new DefenseGraphProbe8587(context, missingBonus).Compile(), "Missing retained bonus admitted.");
        var alteredBonus = new XElement(saved); alteredBonus.Element("bonus")!.Element("defensetest")!.Value = "-2";
        ExpectDefenseRefusal8587(() => new DefenseGraphProbe8587(context, alteredBonus).Compile(), "Altered retained bonus admitted.");
        var missingOwner = new XElement(saved); missingOwner.SetElementValue("sourceid", Guid.NewGuid().ToString("D"));
        ExpectDefenseRefusal8587(() => new DefenseGraphProbe8587(context, missingOwner).Compile(), "Missing quality source admitted.");
        var mismatch = new DefenseGraphProbe8587(context, saved);
        mismatch.Source.SetElementValue("id", Guid.NewGuid().ToString("D"));
        ExpectDefenseRefusal8587(mismatch.Compile, "Mismatched source identity admitted.");
        var wrongInstance = new DefenseGraphProbe8587(context, saved);
        wrongInstance.Saved.SetElementValue("guid", Guid.NewGuid().ToString("D"));
        ExpectDefenseRefusal8587(wrongInstance.Compile, "Mismatched owner instance admitted.");
        var changedSource = new DefenseGraphProbe8587(context, saved);
        changedSource.Source.Element("bonus")!.Element("defensetest")!.Value = "-2";
        ExpectDefenseRefusal8587(changedSource.Compile, "Altered source with old retained bonus admitted.");
        var duplicate = new DefenseGraphProbe8587(context, saved);
        duplicate.Source.Element("bonus")!.Add(new XElement("defensetest", -1));
        duplicate.Saved.Element("bonus")!.Add(new XElement("defensetest", -1));
        ExpectDefenseRefusal8587(duplicate.Compile, "Duplicate defense nodes admitted.");

        // Negative grammar tests alter only the private parsed tree. They do not
        // create source receipts, use the result for a sheet, or establish authority.
        foreach (var shape in new[] { XElement.Parse("<defensetest>-Rating</defensetest>"),
            XElement.Parse("<defensetest>-0.5</defensetest>"), XElement.Parse("<defensetest>1</defensetest>"),
            XElement.Parse("<defensetest condition='combat'>-1</defensetest>"),
            XElement.Parse("<defensetest><val>-1</val></defensetest>") })
        {
            var unknown = new DefenseGraphProbe8587(context, saved);
            unknown.Source.Element("bonus")!.Element("defensetest")!.ReplaceWith(new XElement(shape));
            unknown.Saved.Element("bonus")!.Element("defensetest")!.ReplaceWith(new XElement(shape));
            try { unknown.Compile(); Require(unknown.Penalty == 0 && unknown.Unavailable is not null, "Unknown defense shape acquired mechanics."); }
            catch (TargetInvocationException error) when (error.InnerException is InvalidDataException or FormatException or ArgumentException) { }
        }

        var proxyContext = DispatchProxy.Create<IDefenseContext8587, DefenseContextProxy8587>();
        var proxy = (DefenseContextProxy8587)(object)proxyContext; proxy.Target = context;
        var checkedGraph = new DefenseGraphProbe8587(proxyContext, saved); checkedGraph.Compile();
        Require(checkedGraph.Checks.All(check => check()), "SETUP actual source recheck failed.");
        proxy.Drift = true;
        Require(checkedGraph.Checks.Any(check => !check()), "Current source drift did not invalidate the captured receipt.");
        proxy.Drift = false; proxy.Missing = true;
        Require(checkedGraph.Checks.Any(check => !check()), "Removed source did not invalidate the captured receipt.");
        ExpectDefenseRefusal8587(() => new DefenseGraphProbe8587(proxyContext, saved).Compile(), "Unavailable current source admitted.");
    }

    private static void ExpectDefenseRefusal8587(Action action, string message)
    {
        try { action(); }
        catch (TargetInvocationException error) when (error.InnerException is InvalidDataException) { return; }
        throw new InvalidOperationException(message);
    }

    // Bounded compiler fixture backed by the caller's actual production context.
    // This is not a complete character admission; that is exercised above.
    private sealed class DefenseGraphProbe8587
    {
        private readonly Type type = typeof(CharacterSheetDerivedQuery).Assembly
            .GetType("Chummer.Application.Characters.CharacterSheetOwnerGraph", true)!;
        private readonly object graph;
        private readonly bool enabled;
        internal readonly List<Func<bool>> Checks = [];
        internal DefenseGraphProbe8587(ICharacterSourceDataContext context, XElement saved, bool enabled = true)
        {
            this.enabled = enabled;
            var root = new XElement("character", new XElement("created", true), new XElement("qualities", new XElement(saved)));
            graph = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic, null, [root, context, Checks, null], null)!;
            Call("ReadContainer", root, "qualities", "Quality", "quality", enabled, "qualities", 0);
        }
        internal object? Call(string name, params object?[] args) => type.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(graph, args);
        private object Field(string name) => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(graph)!;
        internal object Owner => ((IList)Field("owners"))[0]!;
        internal XElement Source => (XElement)Owner.GetType().GetProperty("Source")!.GetValue(Owner)!;
        internal XElement Saved => (XElement)Owner.GetType().GetProperty("Saved")!.GetValue(Owner)!;
        internal List<XElement> Expected => (List<XElement>)Field("expected");
        internal HashSet<Guid> Suppressed => (HashSet<Guid>)Field("suppressedOwners");
        internal int Penalty => (int)type.GetProperty("SourceDefensePenalty8587", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(graph)!;
        internal string? Unavailable => (string?)type.GetProperty("DefenseUnavailableReason", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(graph);
        internal IReadOnlyList<CharacterSheetRuleModifier>? Modifiers => (IReadOnlyList<CharacterSheetRuleModifier>?)Call("RuleModifiers");
        internal void Compile()
        {
            Call("CompileContainer", Owner, Source.Element("bonus"), enabled, "");
            type.GetProperty("Effects", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(graph, Expected.ToArray());
        }
    }
}

public interface IDefenseContext8587 : ICharacterSourceDataContext, ICharacterSheetOwnerSourceContext { }
public class DefenseContextProxy8587 : DispatchProxy
{
    public ICharacterSourceDataContext Target { get; set; } = null!;
    public bool Drift { get; set; }
    public bool Missing { get; set; }
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        object? result = targetMethod!.Invoke(Target, args);
        if (targetMethod.Name == "TryResolveSheetOwnerSource" && args?[2] is CharacterSheetOwnerSource receipt)
        {
            if (Missing) { args[2] = null; return false; }
            if (Drift) args[2] = receipt with { PolicyDigest = CharacterCreationFinalizationDigest.Compute("negative-source-drift8587") };
        }
        return result;
    }
}
