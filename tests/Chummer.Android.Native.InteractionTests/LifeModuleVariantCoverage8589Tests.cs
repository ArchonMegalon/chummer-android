using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Xml;

internal static partial class AfterRunAuthorityHarness
{
    // Reuses the real prepare/confirm/finalize fixture, including its stock base
    // and Cyclops regressions. No second character-construction implementation.
    internal static async Task RunLifeModuleVariantCoverage8589Async(string contentRoot, string? caseFilter = null)
    {
        await RunLifeModuleMetatypeCoverageAsync(contentRoot, includeAdditionalVariants8589: true, caseFilter: caseFilter);
        if (caseFilter is null || caseFilter.Split(',').Contains("Oni", StringComparer.Ordinal))
        {
            await TestLifeModuleVariantSourceDrift8582(contentRoot, "Ork", "Oni");
            await TestLifeModuleVariantSourceDrift8582(contentRoot, "Ork", "Oni", qualitySourceDrift: true);
        }
        Console.WriteLine(caseFilter is null
            ? "PASS additional Life Modules source admission/Oni completion/current reopen8589."
            : "PASS targeted Life Modules variant coverage8589: filter=" + caseFilter + "; full coverage was not run.");
    }

    // Focused continuation after completed journey evidence; never reruns or claims those journeys.
    internal static async Task RunLifeModuleVariantSourceDrift8618Async(string contentRoot)
    {
        Console.WriteLine("SCOPE source-drift-only8618: Cyclops metatype, Oni metatype, Oni quality; full journeys are not run.");
        await TestLifeModuleVariantSourceDrift8582(contentRoot);
        Console.WriteLine("PASS source-drift-only8618: Cyclops metatype; reviewed current-source quote refused; store/draft unchanged.");
        await TestLifeModuleVariantSourceDrift8582(contentRoot, "Ork", "Oni");
        Console.WriteLine("PASS source-drift-only8618: Oni metatype; reviewed current-source quote refused; store/draft unchanged.");
        await TestLifeModuleVariantSourceDrift8582(contentRoot, "Ork", "Oni", qualitySourceDrift: true);
        Console.WriteLine("PASS source-drift-only8618: Oni quality; reviewed current-source quote refused; store/draft unchanged.");
    }

    private static void VerifyOniSourceCoverage8589(XDocument stock,
        CharacterCreationMetatypeCatalogAuthority catalog, CharacterCreationMetatypeOptionProjection option,
        IReadOnlyList<CharacterCreationTalentQualitySource> grants)
    {
        const string orkId = "8ed6892f-88e6-42d0-a704-b805778ec13e";
        const string oniId = "0950b72c-f8b7-4a7d-9680-b1eab3f714e5";
        XElement Child(XDocument xml) => xml.Root!.Element("metatypes")!.Elements("metatype")
            .Single(row => row.Element("id")?.Value == orkId).Element("metavariants")!.Elements("metavariant")
            .Single(row => row.Element("id")?.Value == oniId);
        var child = Child(stock);
        var parent = catalog.Options.Single(row => row.OptionId == orkId);
        Require(option.MetatypeIdentity == new CharacterCreationMetatypeSelectionIdentity(orkId, oniId)
            && option.ParentMetatypeLabel == "Ork" && option.ParentMetatypeCategory == parent.Category
            && option.SourceBook == "RF" && option.SourcePage == 104 && option.BaseKarma == 50
            && option.KarmaCost == 50 * catalog.SourceContext.MetatypeKarmaMultiplier
            && option.BaseBonuses is null && !child.Element("bonus")!.HasElements,
            "Oni must use its exact source identity, independent 50 Karma row and empty bonus.");
        foreach (var range in option.Attributes)
        {
            string prefix = range.AttributeId.ToLowerInvariant();
            Require(range.Minimum == (int)child.Element(prefix + "min")!
                && range.Maximum == (int)child.Element(prefix + "max")!
                && range.AugmentedMaximum == (int)child.Element(prefix + "aug")!,
                "Oni range did not come from its child row: " + range.AttributeId);
        }
        Require(option.Attributes.Single(row => row.AttributeId == "AGI") is { Minimum: 2, Maximum: 7, AugmentedMaximum: 11 }
            && option.Attributes.Single(row => row.AttributeId == "CHA") is { Minimum: 2, Maximum: 7, AugmentedMaximum: 11 }
            && !option.Attributes.SequenceEqual(parent.Attributes), "Oni inherited Ork ranges.");
        Require(option.Movement == parent.Movement
            && option.SourceAnchorIds.Contains($"metatypes.xml#metatype:{orkId}/metavariant:{oniId}")
            && new[] { "walk", "run", "sprint" }.All(field => child.Element(field) is null
                && option.SourceAnchorIds.Contains($"metatypes.xml#metatype:{orkId}/{field}")),
            "Only missing movement fields may inherit their exact parent source anchors.");
        Require(option.GrantedQualities.Select(row => (row.Name, row.Polarity)).SequenceEqual(new[]
            { ("Low-Light Vision", "positive"), ("Striking Skin Pigmentation", "negative") })
            && grants.Count == 2 && grants.All(CharacterCreationTalentQualitySourceRules.IsValidSource)
            && grants.All(source => catalog.SourceContext.EnabledSourcebooks.Contains(source.SourceBook)
                && source.ForcedSelection.Length == 0
                && !XElement.Parse(source.CanonicalSourceXml).Element("bonus")!.HasElements)
            && option.GrantedQualities.All(row => row.SourceAnchorIds.All(anchor => anchor.Contains(
                $"/metavariant:{oniId}/", StringComparison.Ordinal))),
            "Oni lost an exact positive/negative quality, enabled source or child grant anchor.");
        Require(catalog.MetavariantOptions is { Count: 17 }
            && catalog.MetavariantOptions.Where(row => row.IsEnabled).Select(row => row.Label).Order(StringComparer.Ordinal)
                .SequenceEqual(new[] { "Cyclops", "Fomorian", "Giant", "Hanuman", "Menehune", "Oni" })
            && catalog.MetavariantOptions.Where(row => !row.IsEnabled).All(row => row.Blockers.Count > 0),
            "Stock unsupported effects became selectable or the all-17 inventory was truncated.");

        var projector = typeof(FileSystemCharacterSourceDataResolver).Assembly.GetType(
            "Chummer.Infrastructure.Xml.CharacterCreationMetatypeCatalogProjector", true)!;
        var variants = projector.GetMethod("ProjectLifeModuleVariants", BindingFlags.Static | BindingFlags.NonPublic)!;
        CharacterCreationMetatypeCatalogAuthority Project(XDocument xml, CharacterCreationMetatypeCatalogAuthority? basis = null)
            => (CharacterCreationMetatypeCatalogAuthority)variants.Invoke(null, new object?[] { xml, basis ?? catalog, null, false })!;
        var legacy = projector.GetMethod("ProjectLegacyForBuildMethod", BindingFlags.Static | BindingFlags.NonPublic)!;
        var canonical = typeof(CharacterCreationFoundationService).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationFoundationDraftLedgerIntegrity", true)!
            .GetMethod("ComputeCanonicalDigest", BindingFlags.Static | BindingFlags.Public)!
            .MakeGenericMethod(typeof(IReadOnlyList<CharacterCreationMetatypeOptionProjection>));
        string CanonicalOptions(IReadOnlyList<CharacterCreationMetatypeOptionProjection> options)
            => (string)canonical.Invoke(null, new object?[] { options })!;
        foreach (string build in new[] { CharacterCreationBuildMethods.LifeModules, CharacterCreationBuildMethods.Karma,
                     CharacterCreationBuildMethods.Priority, CharacterCreationBuildMethods.SumToTen })
        {
            var basis = (CharacterCreationMetatypeCatalogAuthority)legacy.Invoke(null,
                new object?[] { stock, catalog.SourceContext, build, null })!;
            var projected = Project(stock, basis);
            Require(basis.MetavariantOptions is null
                && JsonSerializer.Serialize(basis.Options) == JsonSerializer.Serialize(projected.Options)
                && basis.SourceContext.AuthorityDigest == projected.SourceContext.AuthorityDigest
                && CanonicalOptions(basis.Options)
                    == CanonicalOptions(projected.Options),
                "Variant projection changed historical base JSON/digest or default admission: " + build);
        }
        var changed = new XDocument(stock);
        Child(changed).Element("karma")!.Value = "51";
        Require(Project(changed).MetavariantOptions!.Single(row => row.OptionId == oniId).KarmaCost
            == 51 * catalog.SourceContext.MetatypeKarmaMultiplier, "Oni cost came from an identity allowlist/cache.");
        foreach (Action<XElement> change in new Action<XElement>[]
        {
            row => row.Element("bonus")!.Add(new XElement("spellresistance", 2)),
            row => row.Element("qualities")!.Element("negative")!.Element("quality")!.SetAttributeValue("select", "Sunlight"),
            row => row.Element("strmax")!.Value = "0"
        })
        {
            changed = new XDocument(stock); change(Child(changed));
            Require(!Project(changed).MetavariantOptions!.Single(row => row.OptionId == oniId).IsEnabled,
                "A known Oni identity bypassed unsupported source grammar/ranges/forced selection.");
        }
        var disabled = Project(stock, catalog with { SourceContext = catalog.SourceContext with
            { EnabledSourcebooks = catalog.SourceContext.EnabledSourcebooks.Where(book => book != "RF").ToArray() } });
        Require(!disabled.MetavariantOptions!.Single(row => row.OptionId == oniId).IsEnabled,
            "Disabled RF source still admitted Oni.");
        VerifyOniQualityGuard8589(grants, catalog.SourceContext.AuthorityDigest);
    }

    private static void VerifyOniQualityGuard8589(IReadOnlyList<CharacterCreationTalentQualitySource> grants, string seed)
    {
        Require(CharacterCreationPriorityRacialQualities.TryProjectCurrentNativeSkillCosts(grants, seed,
                out var qualities, out var effects, allowLifeModuleRacialDice: true)
            && qualities.Length == 2 && effects.Length == 0
            && qualities.Single(row => row.Element("name")?.Value == "Striking Skin Pigmentation")
                .Element("qualitytype")?.Value == "Negative",
            "Oni quality projection lost its negative grant or invented improvements.");
        var pigment = grants.Single(source => source.Name == "Striking Skin Pigmentation");
        foreach (Action<XElement> change in new Action<XElement>[]
        {
            row => row.Element("bonus")!.Add(new XElement("spellresistance", 2)),
            row => row.Element("bonus")!.Add(new XElement("specificskill", new XElement("name", "Swimming"), new XElement("bonus", 2))),
            row => row.Element("bonus")!.Add(new XElement("defensetest", -1)),
            row => row.Element("bonus")!.SetAttributeValue("unexpected", "true"),
            row => row.Add(new XElement("addweapon", "Fangs")),
            row => row.Add(new XElement("required", new XElement("oneof", new XElement("quality", "Changeling (Class I SURGE)")))),
            row => row.Add(new XElement("forbidden", new XElement("oneof", new XElement("quality", "Low-Light Vision")))),
            row => row.Add(new XElement("firstlevelbonus", new XElement("notoriety", 1)))
        })
        {
            var xml = XElement.Parse(pigment.CanonicalSourceXml); change(xml);
            string canonical = xml.ToString(SaveOptions.DisableFormatting);
            var altered = pigment with
            {
                CanonicalSourceXml = canonical,
                CanonicalSourceXmlDigest = CharacterCreationMagicResonanceDigest.ComputeUtf8(canonical),
                SourceNodeDigest = CharacterCreationTalentQualitySourceRules.ComputeSourceNodeDigest(
                    pigment.EffectiveSourceDigest, pigment.SourceId, canonical)
            };
            Require(CharacterCreationTalentQualitySourceRules.IsValidSource(altered), "SETUP changed source envelope invalid.");
            var sources = grants.Select(source => source.SourceId == pigment.SourceId ? altered : source).ToArray();
            Require(!CharacterCreationPriorityRacialQualities.TryProjectCurrentNativeSkillCosts(sources, seed,
                out _, out _, allowLifeModuleRacialDice: true), "Known racial quality swallowed an unsupported effect/restriction.");
        }
        var forced = grants.Select(source => source.SourceId == pigment.SourceId
            ? source with { ForcedSelection = "Sunlight" } : source).ToArray();
        Require(!CharacterCreationPriorityRacialQualities.TryProjectCurrentNativeSkillCosts(forced, seed,
            out _, out _, allowLifeModuleRacialDice: true), "Unconsumed racial forced choice was discarded.");
    }

    private static void VerifyConstructedOniCoverage8589(WorkspaceStoredDocument observation,
        CharacterCreationMetatypeOptionProjection option, IReadOnlyList<CharacterCreationTalentQualitySource> grants,
        ICharacterSourceDataResolver resolver)
    {
        string original = observation.Document.Content;
        var root = XElement.Parse(original);
        var identity = option.MetatypeIdentity!;
        Require(root.Element("metatype")?.Value == "Ork" && root.Element("metavariant")?.Value == "Oni"
            && new[] { "metatypeid", "metatypeguid" }.All(field => root.Element(field)?.Value == identity.ParentMetatypeOptionId)
            && new[] { "metavariantid", "metavariantguid" }.All(field => root.Element(field)?.Value == identity.MetavariantOptionId)
            && root.Element("metatypebp")?.Value == option.KarmaCost.ToString(CultureInfo.InvariantCulture)
            && !root.Element("improvements")!.Elements("improvement").Any(row => row.Element("improvementsource")?.Value == "Metatype"),
            "Finalized Oni lost its independent price/pair or inherited unrelated racial effects.");
        foreach (var range in option.Attributes.Where(row => row.AttributeId is not ("MAG" or "RES" or "DEP")))
        {
            var saved = root.Element("attributes")!.Elements("attribute").Single(row => row.Element("name")?.Value == range.AttributeId);
            Require((int)saved.Element("metatypemin")! == range.Minimum
                && (int)saved.Element("metatypemax")! == range.Maximum
                && (int)saved.Element("metatypeaugmax")! == range.AugmentedMaximum,
                "Finalized Oni child range changed: " + range.AttributeId);
        }
        foreach (var (field, rate) in new[] { ("walk", option.Movement.Walk), ("run", option.Movement.Run), ("sprint", option.Movement.Sprint) })
        {
            string expected = string.Join('/', new[] { rate.Ground, rate.Swim, rate.Fly }.Select(value => value.ToString(CultureInfo.InvariantCulture)));
            Require(root.Element(field)?.Value == expected && root.Element(field + "alt")?.Value == expected,
                "Finalized Oni lost source-backed movement fallback: " + field);
        }
        var racial = root.Element("qualities")!.Elements("quality").Where(row => row.Element("qualitysource")?.Value == "Metatype").ToArray();
        Require(racial.Length == grants.Count, "Finalized Oni duplicated or dropped racial grants.");
        foreach (var source in grants)
        {
            var saved = racial.Single(row => row.Element("sourceid")?.Value == source.SourceId);
            var definition = XElement.Parse(source.CanonicalSourceXml);
            Require(saved.Element("name")?.Value == source.Name && saved.Element("source")?.Value == source.SourceBook
                && saved.Element("page")?.Value == source.Page && saved.Element("qualitytype")?.Value == definition.Element("category")?.Value
                && saved.Element("contributetolimit")?.Value == "False" && saved.Element("extra")?.Value == string.Empty
                && XNode.DeepEquals(saved.Element("bonus"), definition.Element("bonus"))
                && !root.Element("improvements")!.Elements("improvement")
                    .Any(row => row.Element("sourcename")?.Value == saved.Element("guid")?.Value),
                "Finalized Oni quality lost its source/polarity/bonus or acquired invented effects.");
        }
        using var scope = (resolver as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
        var context = (scope ?? resolver).TryCreateContext(original)!;
        Require(context.TryResolveCreationMetatypeCatalog(out var catalog)
            && CharacterCreationMetatypeSelectionRules.ResolveSaved(catalog, root, true)?.MetatypeIdentity == identity
            && context.TryResolveCreationLifeModuleMetatypeSources(identity, out var currentGrants)
            && currentGrants.Select(source => source.SourceNodeDigest).SequenceEqual(grants.Select(source => source.SourceNodeDigest)),
            "Fresh persisted Oni did not resolve the same current pair and quality sources.");
        foreach (string field in new[] { "metatypeid", "metatypeguid", "metavariantid", "metavariantguid" })
        {
            var foreign = new XElement(root); foreign.SetElementValue(field, expectedHuman8582);
            Require(CharacterCreationMetatypeSelectionRules.ResolveSaved(catalog, foreign, true) is null,
                "Current Oni accepted conflicting saved alias: " + field);
        }
        var sheet = CharacterSheetDerivedQuery.Parse(observation, resolver);
        Require(sheet.UnavailableReason is null && sheet.DefenseUnavailableReason is null && sheet.DefensePool is not null,
            "Current Oni sheet unavailable: " + sheet.UnavailableReason + sheet.DefenseUnavailableReason);
        Require(sheet.Attributes.Single(row => row.Name == "AGI").Total >= 2
            && sheet.Attributes.Single(row => row.Name == "CHA").Total >= 2
            && observation.Document.Content == original, "Current Oni sheet lost child minima or mutated saved XML.");
        Console.WriteLine("PASS Oni exact source/ranges/price/grants/finalized XML/current-sheet fresh-store reopen8589.");
    }
}
