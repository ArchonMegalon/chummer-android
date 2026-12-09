using System.Reflection;
using System.Xml.Linq;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

// Consumer regressions, not a Centaur admission/finalization fixture. The synthetic
// Human amendment isolates Centaur's dormant range from its unsupported grants.
internal static class LifeModuleDormantResonanceTests
{
    internal static void Run(XDocument source, CharacterCreationMetatypeSourceContextAuthority context,
        Assembly application, Assembly infrastructure)
    {
        Type projector = infrastructure.GetType("Chummer.Infrastructure.Xml.CharacterCreationMetatypeCatalogProjector", true)!;
        var project = projector.GetMethod("ProjectLegacyForBuildMethod", BindingFlags.Static | BindingFlags.NonPublic)!;
        Type rules = application.GetType("Chummer.Application.Characters.CharacterCreationLifeModuleAttributeRules", true)!;
        var evaluate = rules.GetMethod("Evaluate", BindingFlags.Static | BindingFlags.NonPublic)!;
        XElement centaur = source.Root!.Element("metatypes")!.Elements("metatype")
            .Single(row => row.Element("id")?.Value == "8768ec05-4fbb-43ae-b3ba-94ba57610069");
        Check(centaur.Element("karma")?.Value == "60" && centaur.Element("resmin")?.Value == "1"
            && centaur.Element("resmax")?.Value == "6" && centaur.Element("resaug")?.Value == "0",
            "Fixture must retain actual Centaur cost and RES 1/6/0.");
        string original = source.ToString(SaveOptions.DisableFormatting);
        CharacterCreationMetatypeCatalogAuthority Catalog(XDocument xml, string method,
            CharacterCreationMetatypeSourceContextAuthority? selected = null)
            => (CharacterCreationMetatypeCatalogAuthority)project.Invoke(null, [xml, selected ?? context, method, null])!;
        CharacterCreationMetatypeOptionProjection? Human(CharacterCreationMetatypeCatalogAuthority catalog)
            => catalog.Options.SingleOrDefault(row => row.Label == "Human" && row.IsEnabled);
        var baseline = Catalog(source, CharacterCreationBuildMethods.LifeModules);
        Check(Human(baseline) is not null, "Source fixture must admit stock Human.");

        XDocument Amend(string prefix = "res", string minimum = "1", string maximum = "6", string augmented = "0")
        {
            var copy = new XDocument(source);
            var human = copy.Root!.Element("metatypes")!.Elements("metatype")
                .Single(row => row.Element("name")?.Value == "Human");
            human.SetElementValue(prefix + "min", minimum);
            human.SetElementValue(prefix + "max", maximum);
            human.SetElementValue(prefix + "aug", augmented);
            return copy;
        }
        var amended = Amend();
        Check(Human(Catalog(amended, CharacterCreationBuildMethods.LifeModules)) is null,
            "The separate source-admission prerequisite must remain closed.");
        // Exercise the real quote consumer with a sealed plan fixture retaining the
        // source values. This is not evidence of catalog admission or finalization.
        var option = Human(baseline)! with { Attributes = Human(baseline)!.Attributes.Select(row => row.AttributeId == "RES"
            ? row with { Minimum = (int)centaur.Element("resmin")!, Maximum = (int)centaur.Element("resmax")!,
                AugmentedMaximum = (int)centaur.Element("resaug")! } : row).ToArray() };
        foreach (var expected in new[] { ("Human", 0), ("Elf", 40), ("Ork", 50), ("Dwarf", 50), ("Troll", 90) })
            Check(baseline.Options.Single(row => row.Label == expected.Item1) is { IsEnabled: true } metatype
                && metatype.BaseKarma == expected.Item2, "Stock base admission/cost regressed: " + expected.Item1);
        foreach (string method in new[] { CharacterCreationBuildMethods.Karma,
                     CharacterCreationBuildMethods.Priority, CharacterCreationBuildMethods.SumToTen })
            Check(Human(Catalog(amended, method)) is null, "Other creation methods must keep strict range admission: " + method);
        Check(Human(Catalog(amended, CharacterCreationBuildMethods.LifeModules,
            context with { EnabledSourcebooks = [] })) is null, "Dormant range support bypassed enabled books.");
        foreach (var invalid in new[] { Amend("res", "-1"), Amend("res", "7", "6"),
                     Amend("res", "1", "6", "1"), Amend("res", "1", "6", "-1"),
                     Amend("bod"), Amend("mag"), Amend("dep") })
            Check(Human(Catalog(invalid, CharacterCreationBuildMethods.LifeModules)) is null,
                "Dormant RES must not hide malformed ranges or activate another zero-augmented attribute.");
        var duplicate = Amend();
        duplicate.Root!.Element("metatypes")!.Elements("metatype").Single(row => row.Element("name")?.Value == "Human")
            .Add(new XElement("resaug", 0));
        Check(Human(Catalog(duplicate, CharacterCreationBuildMethods.LifeModules)) is null,
            "Duplicate source range fields must be refused.");

        string raw = "<character><buildmethod>" + CharacterCreationBuildMethods.LifeModules
            + "</buildmethod><created>False</created><attributes /></character>";
        Type integrity = typeof(CharacterCreationFoundationService).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationFoundationDraftLedgerIntegrity", true)!;
        var canonical = integrity.GetMethod("ComputeCanonicalDigest", BindingFlags.Static | BindingFlags.Public)!;
        string Digest<T>(T value) => (string)canonical.MakeGenericMethod(typeof(T)).Invoke(null, [value])!;
        string RawDigest(string xml) => (string)integrity.GetMethod("ComputeRawCharacterXmlDigest")!.Invoke(null, [xml])!;
        var effects = new CharacterCreationFoundationSequenceWritePlan("fixture", new CharacterWorkspaceId("range-fixture"),
            1, "draft", RawDigest(raw),
            "compilation", "source", "context", "catalog", [], [], [], [], 0, 0, 0, string.Empty);
        effects = effects with { PlanDigest = Digest(effects) };
        CharacterCreationLifeModuleMetatypeWritePlan Racial(CharacterCreationMetatypeOptionProjection metatype)
        {
            var plan = new CharacterCreationLifeModuleMetatypeWritePlan("fixture", effects.DraftDigest,
                effects.PlanDigest, metatype, context, [], [], [], [], [], string.Empty);
            return plan with { PlanDigest = Digest(plan) };
        }
        var racial = Racial(option!);
        var policy = new CharacterCreationAttributePolicy(CharacterCreationAttributePolicy.SchemaV1,
            context.SettingsProfileId, CharacterCreationBuildMethods.LifeModules, 5, 1, false, false,
            context.RawProfileInputsDigest, context.SourceAnchorIds, string.Empty);
        policy = policy with { AuthorityDigest = CharacterCreationAttributePolicyAuthority.ComputeDigest(policy) };
        (CharacterCreationLifeModuleAttributeQuote? Quote, IReadOnlyList<string> Blockers) Quote(
            CharacterCreationLifeModuleMetatypeWritePlan plan, CharacterCreationLifeModuleTalentWritePlan? talent = null,
            IReadOnlyList<CharacterCreationLifeModuleAttributePurchase>? purchases = null,
            string? xml = null, CharacterCreationFoundationSequenceWritePlan? sequence = null)
        {
            object result = evaluate.Invoke(null, [xml ?? raw, sequence ?? effects, plan, policy, purchases ?? [], talent])!;
            return ((CharacterCreationLifeModuleAttributeQuote?)result.GetType().GetProperty("Quote")!.GetValue(result),
                (IReadOnlyList<string>)result.GetType().GetProperty("Blockers")!.GetValue(result)!);
        }
        foreach (var invalid in new[] { ("RES", -1, 6, 0), ("RES", 7, 6, 0), ("RES", 1, 6, 1),
                     ("RES", 1, 6, -1), ("BOD", 1, 6, 0), ("MAG", 1, 6, 0), ("DEP", 1, 6, 0) })
        {
            var invalidPlan = Racial(option with { Attributes = option.Attributes.Select(row => row.AttributeId == invalid.Item1
                ? row with { Minimum = invalid.Item2, Maximum = invalid.Item3, AugmentedMaximum = invalid.Item4 } : row).ToArray() });
            Check(Quote(invalidPlan).Quote is null, "Quote accepted an invalid range: " + invalid);
        }
        var dormant = Quote(racial);
        Check(racial.Metatype.Attributes.Single(row => row.AttributeId == "RES")
            is { Minimum: 1, Maximum: 6, AugmentedMaximum: 0 }, "Quote must not normalize the source range.");
        Check(dormant.Quote is { KarmaUsed: 0, Attributes.Count: 9 } && dormant.Blockers.Count == 0
            && dormant.Quote.Attributes.All(row => row.AttributeId != "RES"),
            "Dormant RES must not grant a rating or cost karma.");
        Check(Quote(racial, purchases: [new("RES", 1)]).Quote is null, "Cannot buy dormant RES.");
        var purchase = Quote(racial, purchases: [new("BOD", 1)]);
        Check(purchase.Quote is { KarmaUsed: 10 } && purchase.Quote.Attributes.Single(row => row.AttributeId == "BOD")
            is { Current: 2, KarmaLevels: 1 }, "Dormant RES changed ordinary attribute pricing.");

        CharacterCreationLifeModuleTalentWritePlan Talent(CharacterCreationLifeModuleMetatypeWritePlan plan, string enabled)
        {
            var choice = new CharacterCreationKarmaTalentOption("range-test", "Range test", 0, enabled,
                "", "", true, [], context.SourceAnchorIds);
            var catalog = new CharacterCreationLifeModuleTalentCatalog(CharacterCreationLifeModuleTalentCatalog.SchemaV1,
                context.SettingsProfileId, context.RawProfileInputsDigest, "fixture", 1, [choice],
                new Dictionary<string, IReadOnlyList<string>>(), context.SourceAnchorIds, "fixture");
            var result = new CharacterCreationLifeModuleTalentWritePlan("fixture", effects.PlanDigest, plan.PlanDigest,
                catalog, new("range-test"), choice, null, [], [], [], [], string.Empty);
            return result with { PlanDigest = Digest(result) };
        }
        Check(Quote(racial, Talent(racial, "RES")).Quote is null,
            "A bound resonance talent cannot activate source RES 1/6/0.");
        var ordinary = Racial(option! with { Attributes = option!.Attributes.Select(row => row.AttributeId == "RES"
            ? row with { AugmentedMaximum = 6 } : row).ToArray() });
        var resonance = Talent(ordinary, "RES");
        Check(Quote(ordinary, resonance).Quote?.Attributes.Single(row => row.AttributeId == "RES").Current == 1,
            "Ordinary valid resonance activation regressed.");
        Check(Quote(ordinary, resonance with { PlanDigest = "stale" }).Quote is null, "Stale talent was accepted.");
        Check(Quote(racial with { PlanDigest = "stale" }).Quote is null, "Stale racial plan was accepted.");
        Check(Quote(racial, sequence: effects with { PlanDigest = "stale" }).Quote is null, "Stale module plan was accepted.");
        Check(Quote(racial, xml: raw.Replace("<attributes />", "<attributes></attributes>")).Quote is null,
            "Changed raw character input was accepted.");
        Check(source.ToString(SaveOptions.DisableFormatting) == original, "Range checks mutated the source document.");
        Console.WriteLine("PASS Life Modules dormant RES: closed source admission, raw range, pricing, activation and stale-input refusal; isolated range fixture.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
