using System.Collections;
using System.Reflection;
using System.Xml.Linq;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    // Uses the existing harness and actual stock quality; does not enable a
    // metavariant or claim a resolved defense action. Reflection targets the
    // existing Core implementation, not copied compiler code in this project.
    internal static async Task RunLifeModuleCyclopeanEyeEffects8583Async(string contentRoot)
    {
        XElement eye = XDocument.Load(Path.Combine(contentRoot, "data", "qualities.xml"))
            .Root!.Element("qualities")!.Elements("quality")
            .Single(row => row.Element("id")?.Value == "acd06d4f-7f09-4d80-8bab-006b680392a2");
        var source = CyclopeanSource8583(eye);
        Require(CharacterCreationTalentQualitySourceRules.IsValidSource(source), "Exact stock source must bind.");
        Require(eye.Element("name")!.Value == "Cyclopean Eye"
            && eye.Element("forbidden")!.Element("oneof")!.Element("quality")!.Value == "Third Eye",
            "Use the actual stock Cyclopean Eye definition and restriction.");
        const string owner = "8043544a-86d4-44df-9f89-1b63a2224df9";
        var compiled = CompileCyclopean8583(source, owner, retainDefense: true);
        Require(compiled.Count == 2, "Only the two legacy skill improvements may be persisted.");
        var category = compiled.Single(row => row.Element("improvementttype")!.Value == "SkillCategory");
        var gunnery = compiled.Single(row => row.Element("improvementttype")!.Value == "Skill");
        Require(category.Element("improvedname")!.Value == "Combat Active"
            && gunnery.Element("improvedname")!.Value == "Gunnery"
            && compiled.All(row => row.Element("val")!.Value == "-1"
                && row.Element("addtorating")!.Value == "0" && row.Element("condition")!.Value == ""
                && row.Element("sourcename")!.Value == owner && row.Element("improvementsource")!.Value == "Quality"),
            "Exact stock penalties must remain source-owned dice penalties.");
        XElement saved = SaveCyclopean8583(source, owner);
        Require(XNode.DeepEquals(saved.Element("bonus"), eye.Element("bonus"))
            && saved.Element("bonus")!.Element("defensetest")!.Value == "-1"
            && saved.Element("forbidden") is null
            && XNode.DeepEquals(XElement.Parse(source.CanonicalSourceXml).Element("forbidden"), eye.Element("forbidden"))
            && saved.Element("sourceid")!.Value == source.SourceId && saved.Element("guid")!.Value == owner,
            "Saving must retain the defense penalty and source/owner identity; restrictions remain in the authoritative source.");
        RejectCyclopean8583(() => CompileCyclopean8583(source, owner), "Unresolved defense must require native opt-in.");
        RejectCyclopean8583(() => CompileCyclopean8583(source, owner, true,
            XElement.Parse("<bonus><defensetest>-9</defensetest></bonus>")),
            "Native defense opt-in must reject a detached source bonus.");
        RejectCyclopean8583(() => CompileCyclopean8583(source with
            { SourceId = "f6b9a051-814f-450b-8caf-7767702e5950" }, owner, true),
            "Native defense opt-in must reject a foreign source identity.");
        Require(!CharacterCreationPriorityRacialQualities.TryProject([source], source.EffectiveSourceDigest, out _),
            "This increment must not admit Cyclopean Eye through the Priority transaction.");

        var defenseOnly = new XElement(eye);
        defenseOnly.Element("bonus")!.ReplaceNodes(new XElement("defensetest", "-1"));
        Require(!CharacterCreationPriorityRacialQualities.TryProject([CyclopeanSource8583(defenseOnly)],
            source.EffectiveSourceDigest, out _), "Defense-only sources must not silently widen Priority admission.");
        foreach (string value in new[] { "-1", "-3" })
        {
            var defense = XElement.Parse($"<defensetest>{value}</defensetest>");
            Require(RecognizeCyclopean8583("IsLiteralDefenseTestPenalty", defense), "Literal negative defense shape rejected.");
            var definition = new XElement(eye);
            definition.Element("bonus")!.ReplaceNodes(defense);
            Require(CompileCyclopean8583(CyclopeanSource8583(definition), owner, true).Count == 0,
                "Unresolved defense must never be fabricated as a legacy improvement.");
        }

        foreach (string bad in new[]
        {
            "<skillcategory><name>Combat Active</name><bonus>-1</bonus><extra>1</extra></skillcategory>",
            "<skillcategory><name>Combat Active</name><bonus>-1</bonus><bonus>-2</bonus></skillcategory>",
            "<skillcategory><name>Combat Active</name><bonus>-1</bonus><condition>career</condition><condition>career</condition></skillcategory>",
            "<skillcategory><name>Combat Active</name><bonus>-1</bonus><applytorating>perhaps</applytorating></skillcategory>",
            "<skillcategory><name>Combat Active </name><bonus>-1</bonus></skillcategory>",
            "<skillcategory><name></name><bonus>-1</bonus></skillcategory>",
            "<skillcategory><name>Combat Active</name></skillcategory>",
            "<skillcategory><name>Combat Active</name><bonus>-1.5</bonus></skillcategory>",
            "<skillcategory><name>Combat Active</name><bonus>Rating * -1</bonus></skillcategory>",
            "<skillcategory><name>Combat Active</name><bonus>-2147483649</bonus></skillcategory>",
            "<skillcategory><name>Combat Active</name><bonus>-1</bonus><applytorating>True</applytorating></skillcategory>",
            "<skillcategory><name>Combat Active</name><bonus>-1</bonus><exclude>Gunnery</exclude></skillcategory>",
            "<skillcategory><name>Combat Active</name><bonus value='-1'>-1</bonus></skillcategory>",
            "<skillcategory><name><nested>Combat Active</nested></name><bonus>-1</bonus></skillcategory>",
            "<skillcategory><name>Combat Active</name><bonus>-1</bonus><x:condition xmlns:x='urn:other'>career</x:condition></skillcategory>",
            "<skillcategory mode='dice'><name>Combat Active</name><bonus>-1</bonus></skillcategory>",
            "<skillcategory xmlns='urn:other'><name>Combat Active</name><bonus>-1</bonus></skillcategory>"
        }) RejectCyclopeanShape8583(eye, owner, bad, "IsDiceOnlySkillCategoryGrant");
        foreach (string bad in new[]
        {
            "<defensetest />", "<defensetest>0</defensetest>", "<defensetest>1</defensetest>",
            "<defensetest>-1.5</defensetest>", "<defensetest>Rating * -1</defensetest>",
            "<defensetest>-2147483649</defensetest>", "<defensetest condition='career'>-1</defensetest>",
            "<defensetest><bonus>-1</bonus></defensetest>", "<defensetest xmlns='urn:other'>-1</defensetest>"
        }) RejectCyclopeanShape8583(eye, owner, bad, "IsLiteralDefenseTestPenalty");

        var restrictions = CyclopeanType8583("CharacterCreationAwakenedLegacyProjector")
            .GetMethod("CheckRestrictions", BindingFlags.Static | BindingFlags.NonPublic)!;
        restrictions.Invoke(null, [eye, new XElement("character", new XElement("qualities")),
            Array.Empty<XElement>(), new HashSet<string>(), false]);
        var thirdEye = new XElement("quality", new XElement("name", "Third Eye"));
        RejectCyclopean8583(() => restrictions.Invoke(null, [eye,
            new XElement("character", new XElement("qualities", thirdEye)), Array.Empty<XElement>(), new HashSet<string>(), false]),
            "Third Eye conflict in existing qualities must reject.");
        RejectCyclopean8583(() => restrictions.Invoke(null, [eye,
            new XElement("character", new XElement("qualities")), new[] { thirdEye }, new HashSet<string>(), false]),
            "Third Eye conflict in the same grant batch must reject.");
        Require(!CharacterCreationTalentQualitySourceRules.IsValidSource(source with
            { SourceId = "f6b9a051-814f-450b-8caf-7767702e5950" }), "Foreign source identity must reject.");
        Require(!CharacterCreationTalentQualitySourceRules.IsValidSource(source with
            { CanonicalSourceXml = source.CanonicalSourceXml.Replace("<bonus>-1</bonus>", "<bonus>-9</bonus>") }),
            "Changed source bytes without fresh binding must reject.");

        // Obtain real retained skill/metatype catalogs using the current native
        // harness. The fixture below isolates the dice consumer: it is not an
        // enabled Cyclops catalog entry or a Foundation confirmation request.
        await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
            productionCreationOverview: true, lifeModuleInputDrafts: true, linkedOwners: new ControlledLinkedOwner());
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.Coordinator.CreateRunnerAsync();
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Cyclopean dice regression", default);
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", CharacterCreationBuildMethods.LifeModules, default);
        await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
        var id = runtime.Coordinator.State.WorkspaceId!.Value;
        var workspace = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
        var context = runtime.Services.GetRequiredService<ICharacterSourceDataResolver>().TryCreateContext(workspace.Document.Content)!;
        Require(context.TryResolveCreationMetatypeCatalog(out var metatypes) && metatypes is not null,
            "Actual retained metatype catalog must resolve.");
        Require(context.TryResolveCreationSkillsCatalog(out var skills) && skills is not null,
            "Actual retained skills catalog must resolve.");
        Require(skills!.ActiveSkills.Single(row => row.Name == "Gunnery").Category == "Vehicle Active"
            && skills.ActiveSkills.Single(row => row.Name == "Pistols").Category == "Combat Active"
            && skills.ActiveSkills.Single(row => row.Name == "Perception").Category == "Physical Active",
            "Stock targets must keep Gunnery separate from the Combat Active category penalty.");
        var diceOnly = new XElement(eye);
        diceOnly.Element("bonus")!.Element("defensetest")!.Remove();
        foreach (string value in new[] { "-1", "-3" })
        {
            diceOnly.Element("bonus")!.Element("skillcategory")!.Element("bonus")!.Value = value;
            var boundSource = CyclopeanSource8583(diceOnly);
            var rows = CompileCyclopean8583(boundSource, owner);
            var quality = SaveCyclopean8583(boundSource, owner);
            var racial = new CharacterCreationLifeModuleMetatypeWritePlan("test", "test", "test",
                metatypes!.Options.Single(row => row.Label == "Troll") with
                { GrantedQualities = [new("Cyclopean Eye", "Negative", boundSource.SourceAnchorIds)] },
                metatypes.SourceContext, [boundSource], [quality.ToString(SaveOptions.DisableFormatting)],
                rows.Select(row => row.ToString(SaveOptions.DisableFormatting)).ToArray(), [], [], "test");
            Require(ReadCyclopeanModifiers8583(racial, skills!, out var modifiers), "Native unconditional category dice penalty rejected.");
            Require(((IEnumerable)modifiers!.GetType().GetProperty("Costs", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(modifiers)!).Cast<object>().Count() == 0
                && ((IDictionary)modifiers.GetType().GetProperty("SkillLevels", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(modifiers)!).Count == 0, "Dice penalties must issue neither Karma prices nor purchased skill levels.");
            foreach (string field in new[] { "sourcename", "val", "rating", "condition" })
            {
                var changed = rows.Select(row => new XElement(row)).ToArray();
                var changedCategory = changed.Single(row => row.Element("improvementttype")!.Value == "SkillCategory");
                if (field == "condition") changedCategory.Element(field)!.Remove();
                else changedCategory.Element(field)!.Value = field == "sourcename" ? Guid.NewGuid().ToString("D") : "-99";
                Require(!ReadCyclopeanModifiers8583(racial with
                    { ImprovementXml = changed.Select(row => row.ToString(SaveOptions.DisableFormatting)).ToArray() }, skills!, out _),
                    "Malformed or foreign unconditional category improvement must reject: " + field);
            }
            Require(!ReadCyclopeanModifiers8583(racial with
                { ImprovementXml = racial.ImprovementXml.Concat([rows.Single(row => row.Element("improvementttype")!.Value == "SkillCategory")
                    .ToString(SaveOptions.DisableFormatting)]).ToArray() }, skills!, out _),
                "Duplicate category application must reject.");
            Require(!ReadCyclopeanModifiers8583(racial with
                { ImprovementXml = rows.Where(row => row.Element("improvementttype")!.Value != "SkillCategory")
                    .Select(row => row.ToString(SaveOptions.DisableFormatting)).ToArray() }, skills!, out _), "Omitted category penalty must reject.");
            Require(!ReadCyclopeanModifiers8583(racial with { QualityXml = [] }, skills!, out _),
                "Missing source owner must reject even when every category row is omitted.");
            Require(!ReadCyclopeanModifiers8583(racial with { QualityXml = [], ImprovementXml = [] }, skills!, out _),
                "A source category penalty must not disappear with its owner.");
            var duplicateOwner = new XElement(quality);
            duplicateOwner.Element("guid")!.Value = Guid.NewGuid().ToString("D");
            Require(!ReadCyclopeanModifiers8583(racial with
                { QualityXml = [.. racial.QualityXml, duplicateOwner.ToString(SaveOptions.DisableFormatting)] }, skills!, out _),
                "Duplicated source ownership must reject.");
            foreach (string field in new[] { "sourceid", "name", "qualitysource", "bonus" })
            {
                var foreignOwner = new XElement(quality);
                foreignOwner.Element(field)!.Value = field == "sourceid" ? Guid.NewGuid().ToString("D") : "foreign";
                Require(!ReadCyclopeanModifiers8583(racial with
                    { QualityXml = [foreignOwner.ToString(SaveOptions.DisableFormatting)] }, skills!, out _),
                    "Unconditional category source ownership must reconcile: " + field);
            }

            var qualified = new XElement(diceOnly);
            qualified.Element("bonus")!.Element("skillcategory")!.Add(new XElement("condition", "career"));
            var qualifiedSource = CyclopeanSource8583(qualified);
            var qualifiedRows = CompileCyclopean8583(qualifiedSource, owner);
            Require(qualifiedRows.Single(row => row.Element("improvementttype")!.Value == "SkillCategory")
                .Element("condition")!.Value == "career", "Conditional category semantics changed.");
            Require(ReadCyclopeanModifiers8583(racial with { Sources = [qualifiedSource],
                QualityXml = [SaveCyclopean8583(qualifiedSource, owner).ToString(SaveOptions.DisableFormatting)],
                ImprovementXml = qualifiedRows.Select(row => row.ToString(SaveOptions.DisableFormatting)).ToArray() }, skills!, out _),
                "Existing conditional category consumer changed.");
        }
        var ratingSkill = new XElement(diceOnly);
        ratingSkill.Element("bonus")!.ReplaceNodes(XElement.Parse(
            "<specificskill><name>Gunnery</name><bonus>1</bonus><condition>career</condition><applytorating>True</applytorating></specificskill>"));
        XElement ratingRow = CompileCyclopean8583(CyclopeanSource8583(ratingSkill), owner).Single();
        Require(ratingRow.Element("addtorating")!.Value == "1" && ratingRow.Element("condition")!.Value == "career",
            "Existing specificskill rating/conditional compiler behavior changed.");
        Console.WriteLine("Cyclopean Eye source/dice regression checks passed; defense actions remain explicitly unresolved.");
    }

    private static Type CyclopeanType8583(string name) => typeof(CharacterCreationFoundationService).Assembly
        .GetType("Chummer.Application.Characters." + name, throwOnError: true)!;

    private static CharacterCreationTalentQualitySource CyclopeanSource8583(XElement definition)
    {
        string xml = definition.ToString(SaveOptions.DisableFormatting);
        string id = definition.Element("id")!.Value;
        string digest = CharacterCreationMagicResonanceDigest.ComputeUtf8("cyclopean-eye-regression-fixture/8583");
        return new(definition.Element("name")!.Value, "", id, definition.Element("name")!.Value,
            definition.Element("source")!.Value, definition.Element("page")!.Value, digest,
            CharacterCreationTalentQualitySourceRules.ComputeSourceNodeDigest(digest, id, xml), xml,
            CharacterCreationMagicResonanceDigest.ComputeUtf8(xml), ["qualities.xml#quality:" + id]);
    }

    private static List<XElement> CompileCyclopean8583(CharacterCreationTalentQualitySource source, string owner,
        bool retainDefense = false, XElement? bonusOverride = null)
    {
        var rows = new List<XElement>();
        var gear = new List<(XElement Saved, CharacterCreationTalentGearSource Source)>();
        CyclopeanType8583("CharacterCreationAwakenedLegacyProjector").GetMethod("CompileBonus", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [bonusOverride ?? XElement.Parse(source.CanonicalSourceXml).Element("bonus"), "", Array.Empty<string>(), source, owner,
                new HashSet<string>(), rows, gear, null, retainDefense]);
        Require(gear.Count == 0, "A penalty must not create a gear grant.");
        return rows;
    }

    private static XElement SaveCyclopean8583(CharacterCreationTalentQualitySource source, string owner)
    {
        object?[] args = [source, owner, "", "Metatype", null];
        Require((bool)typeof(CharacterCreationLegacySourceProjector).GetMethod("TryBuildGrantedQualityInstance",
            BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, args)!, "Source-owned saved quality failed.");
        return (XElement)args[4]!;
    }

    private static bool RecognizeCyclopean8583(string method, XElement effect) => (bool)
        CyclopeanType8583("CharacterCreationAwakenedLegacyProjector").GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [effect])!;

    private static void RejectCyclopeanShape8583(XElement eye, string owner, string xml, string recognizer)
    {
        XElement effect = XElement.Parse(xml);
        Require(!RecognizeCyclopean8583(recognizer, effect), "Malformed source shape was recognized: " + xml);
        var definition = new XElement(eye);
        definition.Element("bonus")!.ReplaceNodes(effect);
        RejectCyclopean8583(() => CompileCyclopean8583(CyclopeanSource8583(definition), owner, true), "Malformed source shape compiled: " + xml);
    }

    private static void RejectCyclopean8583(Action action, string message)
    {
        try { action(); }
        catch (TargetInvocationException error) when (error.InnerException is InvalidDataException) { return; }
        throw new InvalidOperationException(message);
    }

    private static bool ReadCyclopeanModifiers8583(CharacterCreationLifeModuleMetatypeWritePlan racial,
        CharacterCreationSkillsCatalog catalog, out object? modifiers)
    {
        var effects = new CharacterCreationFoundationSequenceWritePlan("test", default, 0, "test", "test", "test", "test",
            "test", "test", [], [], [], [], 0, 0, 0, "test");
        object?[] args = [effects, racial, null, catalog, null];
        bool result = (bool)CyclopeanType8583("CharacterCreationLifeModuleSkillsRules")
            .GetMethod("TryReadModifiers", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, args)!;
        modifiers = args[4];
        return result;
    }
}
