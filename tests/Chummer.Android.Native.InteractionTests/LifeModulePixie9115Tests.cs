using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Infrastructure.Xml;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    private static void VerifyLifeModulePixieSourceShape9254(ICharacterSourceDataContext context,
        CharacterCreationMetatypeCatalogAuthority catalog)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        var type = context.GetType();
        var inputs = type.GetField("_sourceInputs", instance)!.GetValue(context)!;
        string? schema = (string?)inputs.GetType().GetProperty("CreationSourceExecutionSchema", instance)!.GetValue(inputs);
        using var scope = (IDisposable)inputs.GetType().GetMethod("Enter", instance)!.Invoke(inputs, null)!;
        // Read the same retained/effective tree as the catalog, not a separately
        // loaded stock file (XDocument.Load(path) discards this indentation).
        object?[] loadArgs = [type.GetField("_catalog", instance)!.GetValue(context), "metatypes.xml", null];
        Require((bool)typeof(FileSystemCharacterSourceDataResolver).GetMethod("TryLoadEffectiveDocument", statics)!
            .Invoke(null, loadArgs)!, "Pixie shape regression could not load the effective source.");
        object?[] documentArgs = ["metatypes.xml", new[] { ("metatypes", "metatype") }, loadArgs[2]];
        Require((bool)type.GetMethod("TryProjectCurrentSourceDocument", instance)!.Invoke(context, documentArgs)!,
            "Pixie shape regression could not project the effective source.");
        var document = (XDocument)documentArgs[2]!;
        var row = document.Root!.Element("metatypes")!.Elements("metatype")
            .Single(item => item.Element("id")?.Value == CharacterCreationLifeModulePixie9115.SourceId);
        var original = new XElement(row);
        var magic = row.Element("bonus")!.Element("enableattribute")!;
        var powers = row.Element("powers")!;
        Require(magic.Nodes().OfType<XText>().Any(text => string.IsNullOrWhiteSpace(text.Value))
            && powers.Nodes().OfType<XText>().Any(text => string.IsNullOrWhiteSpace(text.Value)),
            "Pixie regression must exercise indentation retained by the effective source reader.");
        Require(!XNode.DeepEquals(magic, new XElement("enableattribute", new XElement("name", "MAG"))),
            "Pixie regression did not reach the formerly rejected bonus shape.");
        var project = typeof(FileSystemCharacterSourceDataResolver).Assembly
            .GetType("Chummer.Infrastructure.Xml.CharacterCreationMetatypeCatalogProjector")!
            .GetMethod("TryProjectPixie9115", statics)!;
        bool Project(XElement candidate, out CharacterCreationMetatypeOptionProjection? option)
        {
            object?[] args = [candidate, catalog.SourceContext, schema, null];
            bool recognized = (bool)project.Invoke(null, args)!;
            option = args[3] as CharacterCreationMetatypeOptionProjection;
            return recognized;
        }
        Require(Project(row, out var formatted) && formatted is { IsEnabled: true,
                BaseBonuses: { InnateMagic9115: true, CritterTab9115: true, LifestyleCostPercent: 100 } },
            "Effective Pixie indentation still rejects the supported source semantics.");
        var compact = XElement.Parse(row.ToString(SaveOptions.DisableFormatting));
        Require(Project(compact, out var unformatted)
            && JsonSerializer.Serialize(formatted) == JsonSerializer.Serialize(unformatted),
            "Formatting changed the Pixie source projection.");
        void Refuse(string label, Action<XElement> change)
        {
            var changed = new XElement(row);
            change(changed);
            Require(!Project(changed, out _), "Pixie shape accepted malformed/unknown semantics: " + label);
        }
        Refuse("unknown attribute", value => value.Element("bonus")!.Element("enableattribute")!
            .Element("name")!.Value = "RES");
        Refuse("marker attribute", value => value.Element("bonus")!.Element("enabletab")!
            .SetAttributeValue("unknown9254", "true"));
        Refuse("duplicate marker name", value => value.Element("bonus")!.Element("enableattribute")!
            .Add(new XElement("name", "MAG")));
        Refuse("leaf whitespace", value => value.Element("bonus")!.Element("enableattribute")!
            .Element("name")!.Value = " MAG ");
        Refuse("mixed marker text", value => value.Element("bonus")!.Element("enableattribute")!.Add("unknown9254"));
        Refuse("CDATA is not formatting", value => value.Element("bonus")!.Element("enableattribute")!
            .Add(new XCData(" ")));
        Refuse("marker namespace", value => value.Element("bonus")!.Element("enableattribute")!
            .Name = XName.Get("enableattribute", "urn:unknown9254"));
        Refuse("unknown bonus", value => value.Element("bonus")!.Add(new XElement("unknown9254", "1")));
        Refuse("duplicate bonus", value => value.Add(new XElement(value.Element("bonus")!)));
        Refuse("power selection", value => value.Element("powers")!.Elements("power").First()
            .SetAttributeValue("select", "Other"));
        Refuse("power attribute", value => value.Element("powers")!.Elements("power").First()
            .SetAttributeValue("unknown9254", "true"));
        Refuse("unknown power", value => value.Element("powers")!.Add(new XElement("power", "Other")));
        Refuse("foreign metatype", value => value.Element("id")!.Value = "a53d885d-a4a4-443d-b6a6-b0a55b0a96c7");
        Require(XNode.DeepEquals(row, original), "Pixie shape comparison mutated the retained source.");
    }

    internal static async Task RunLifeModulePixie9115Async(string contentRoot)
    {
        string isolated = CopyRacialContent8590(contentRoot);
        try
        {
            foreach (string talent in new[] { "Mundane", "Adept", "Magician" })
            {
                await RunLifeModuleMetatypeCoverageAsync(isolated, caseFilter: "Pixie",
                    pixieTalent9115: talent, pixieCareer9115: true,
                    pixieBeforeConfirm9115: async (session, coordinator, stateDirectory, resolver) =>
                    {
                        if (talent != "Mundane") return session;
                        var store = new FileWorkspaceStore(stateDirectory);
                        var id = session.Preview!.Binding.WorkspaceId;
                        foreach (string change in new[] { "power", "disabled-HS" })
                        {
                            var before = store.Get(id).Value!;
                            string serialized = JsonSerializer.Serialize(before);
                            var authored = session.Input!;
                            var consumedPreview = session.Preview!;
                            string file = Path.Combine(isolated, "data", change == "power" ? "critterpowers.xml" : "settings-native-sr5.xml");
                            byte[] bytes = File.ReadAllBytes(file);
                            try
                            {
                                var xml = XDocument.Load(file);
                                if (change == "power")
                                    xml.Descendants("power").First(row => row.Element("name")?.Value == "Vanishing")
                                        .Add(new XElement("unsupported9115", "must refuse"));
                                else
                                {
                                    var books = xml.Descendants("setting").Single(row => row.Element("buildmethod")?.Value == CharacterCreationBuildMethods.LifeModules)
                                        .Element("books")!;
                                    Require(books.Elements("book").Any(book => book.Value == "HS"), "Fixture must enable the actual first Vanishing source.");
                                    books.Elements("book").Where(book => book.Value == "HS").Remove();
                                }
                                xml.Save(file);
                                var refused = await coordinator.ConfirmLifeModuleCompletionAsync(session.Preview!, true, default, () => session.FrameCurrent);
                                Require(refused.Value is null && JsonSerializer.Serialize(new FileWorkspaceStore(stateDirectory).Get(id).Value!) == serialized,
                                    "Changed/disabled Pixie source reused a finalization preview or mutated the workspace: " + change);
                                // Confirmation consumes coordinator authority even on refusal.
                                // Reusing that session is a retired-review check, not a source read.
                                await session.ReviewAsync(default, () => true);
                        // Current coordinator retires both state and review after a
                        // confirm attempt. ReviewAsync then refuses at Ready; its old
                        // display object is not authority and need not be cleared.
                        Require(!session.Ready && !session.Reviewed && !session.CanConfirm
                            && !coordinator.IsLifeModuleCompletionStateCurrent(session.State!)
                            && !coordinator.IsLifeModuleCompletionPreviewCurrent(consumedPreview)
                            && JsonSerializer.Serialize(session.Input) == JsonSerializer.Serialize(authored),
                            "Consumed Pixie state/review remained authoritative or lost authored choices.");
                        var replay = await coordinator.ConfirmLifeModuleCompletionAsync(consumedPreview, true,
                            default, () => session.FrameCurrent);
                        Require(replay.Value is null && replay.Blockers.Contains(
                            CharacterCreationFoundationBlockers.StaleWorkspaceRevision),
                            "Retired Pixie confirmation must explicitly refuse replay.");
                        VerifyPixieReviewRefusal9271(session.CanConfirm, replay.Blockers.Count,
                            JsonSerializer.Serialize(new FileWorkspaceStore(stateDirectory).Get(id).Value!) == serialized);

                                // Read the actual changed files in a NEW source context. This
                                // must refuse the complete definition, independently of stale
                                // request/draft digests or missing allocation answers.
                                var context = resolver.TryCreateContext(before.Document.Content);
                                Require(context is not null && context.TryResolveCreationMetatypeCatalog(out var catalog)
                                    && catalog.IsAuthoritative && catalog.SourceContext.IsAuthoritative
                                    && catalog.Options.Single(row => row.OptionId == CharacterCreationLifeModulePixie9115.SourceId)
                                        is { IsEnabled: false, Blockers.Count: > 0 },
                                    "Fresh source catalog admitted changed/disabled Pixie mechanics.");

                                // Load fresh Core authority; never reuse the consumed state or
                                // preview. Re-author the same choices against this new binding
                                // only if Core admits a state; every selection is still validated.
                                var fresh = await coordinator.LoadLifeModuleCompletionAsync(default, () => session.FrameCurrent);
                                if (fresh.Value is { } state)
                                {
                                    var request = authored with { Binding = state.Binding,
                                        DraftRevision = state.PendingDraft!.DraftRevision, DraftDigest = state.PendingDraft.DraftDigest };
                                    var reviewed = await coordinator.PreviewLifeModuleCompletionAsync(state, request,
                                        default, () => session.FrameCurrent);
                                    VerifyPixieReviewRefusal9271(reviewed.Value?.CanConfirm == true, reviewed.Blockers.Count,
                                        JsonSerializer.Serialize(new FileWorkspaceStore(stateDirectory).Get(id).Value!) == serialized);
                                }
                                else
                                    VerifyPixieReviewRefusal9271(false, fresh.Blockers.Count,
                                        JsonSerializer.Serialize(new FileWorkspaceStore(stateDirectory).Get(id).Value!) == serialized);
                            }
                            finally { File.WriteAllBytes(file, bytes); }
                            // Exact restoration permits a new session, never resurrection of
                            // the consumed review. The original input store has not been rebound.
                            var restoredContext = resolver.TryCreateContext(before.Document.Content);
                            Require(restoredContext is not null && restoredContext.TryResolveCreationMetatypeCatalog(out var restoredCatalog)
                                && restoredCatalog.IsAuthoritative && restoredCatalog.SourceContext.IsAuthoritative
                                && restoredCatalog.Options.Single(row => row.OptionId == CharacterCreationLifeModulePixie9115.SourceId)
                                    is { IsEnabled: true, Blockers.Count: 0 },
                                "Restored exact source did not restore the Pixie catalog.");
                            session = new LifeModuleCompletionSession(coordinator, new(stateDirectory));
                            await session.OpenAsync(default, () => true);
                            Require(session.CanConfirm && !ReferenceEquals(session.Preview, consumedPreview)
                                && !coordinator.IsLifeModuleCompletionPreviewCurrent(consumedPreview)
                                && JsonSerializer.Serialize(session.Input) == JsonSerializer.Serialize(authored)
                                && JsonSerializer.Serialize(new FileWorkspaceStore(stateDirectory).Get(id).Value!) == serialized,
                                "Restored exact source did not admit a new unchanged review after " + change);
                        }
                        return session;
                    });
            }
        }
        finally { Directory.Delete(isolated, recursive: true); }
        Console.WriteLine("PASS Pixie9115 Mundane/Adept/Magician finalization, current Career MAG/save/reopen, Uneducated buy-off/correction and source/owner refusals; not all metatypes or native-device acceptance.");
    }

    private static void VerifyPixieReviewRefusal9271(bool canConfirm, int blockerCount, bool workspaceBytesUnchanged)
    {
        bool refused = !canConfirm && blockerCount > 0 && workspaceBytesUnchanged;
        if (!refused)
            Console.WriteLine("DIAGNOSTIC Pixie source refusal9271: " + JsonSerializer.Serialize(new
            { CanConfirm = canConfirm, blockerCount, workspaceBytesUnchanged }));
        Require(refused, "Changed/disabled Pixie source admitted a review or mutated the workspace.");
    }

    private static void VerifyPixieSource9115(CharacterCreationMetatypeOptionProjection option,
        IReadOnlyList<CharacterCreationTalentQualitySource> sources, CharacterCreationMetatypeCatalogAuthority catalog)
    {
        Require(CharacterCreationLifeModulePixie9115.IsPixie(option) && option.BaseKarma == 70
            && option.KarmaCost == 70 * catalog.SourceContext.MetatypeKarmaMultiplier
            && option.Attributes.Single(row => row.AttributeId == "MAG") is { Minimum: 1, Maximum: 6, AugmentedMaximum: 6 }
            && option.Attributes.Single(row => row.AttributeId == "BOD") is { Minimum: 1, Maximum: 2, AugmentedMaximum: 6 }
            && option.BaseBonuses!.LifestyleCostPercent == 100
            && option.Movement.Walk == new CharacterCreationMetatypeMovementRate(1, 1, 2)
            && option.Movement.Run == new CharacterCreationMetatypeMovementRate(2, 0, 6)
            && option.Movement.Sprint == new CharacterCreationMetatypeMovementRate(1, 1, 2), "Pixie source bounds/price/innate effects changed.");
        Require(sources.Select(row => row.Name).SequenceEqual(new[] { "Astral Perception", "Uneducated" })
            && option.GrantedQualities.Single(row => row.Name == "Uneducated").Removable9115 == true,
            "Pixie lost a source-required quality or its removable origin.");
        Require(option.CritterPowers9115 is { Count: 2 }
            && option.CritterPowers9115[0].SourceId == "1898d408-116a-4f98-b413-939660692ce7"
            && option.CritterPowers9115[1].SourceId == "a8090271-057c-41d5-bd68-df117ea15b7d"
            && option.CritterPowers9115[1].SourceBook == "HS", "Vanishing did not resolve first-in-source HS identity.");
        Require(CharacterCreationLifeModulePixie9115.TryCompilePowers(option, catalog.SourceContext.AuthorityDigest, out var powers, out var links)
            && powers.Select(row => row.Element("extra")?.Value).SequenceEqual(new[] { "Self-Only", "Upon Death" })
            && powers.All(row => row.Element("rating")?.Value == "0"
                && row.Elements("counttowardslimit").ToArray() is [var limit]
                && !limit.HasAttributes && !limit.HasElements && limit.Value == "false")
            && links.Length == 2
            && links.All(row => row.Element("improvementsource")?.Value == "Metatype"
                && row.Elements("sourcename").ToArray() is [var name]
                && !name.HasAttributes && !name.HasElements && name.Value == string.Empty)
            && links.Select(row => row.Element("improvedname")?.Value)
                .SequenceEqual(powers.Select(row => row.Element("guid")?.Value)),
            "Source selections were discarded or guessed as power ratings.");
        var changed = XElement.Parse(option.CritterPowers9115![1].SourceXml);
        changed.Add(new XElement("bonus", new XElement("armor", 99)));
        string changedXml = changed.ToString(SaveOptions.DisableFormatting);
        var bad = option with { CritterPowers9115 = [option.CritterPowers9115[0], option.CritterPowers9115[1] with
            { SourceXml = changedXml, SourceNodeDigest = CharacterCreationQualitiesRules.ComputeSourceNodeDigest(changedXml) }] };
        Require(!CharacterCreationLifeModulePixie9115.TryCompilePowers(bad, catalog.SourceContext.AuthorityDigest, out _, out _),
            "Unknown power mechanics were discarded despite a coherent source-node digest.");
    }

    private static async Task VerifyPixieTalentBudget9115(LifeModuleCompletionSession session)
    {
        var original = session.Input!;
        var magic = session.Preview!.AttributeQuote!.Attributes.Single(row => row.AttributeId == "MAG");
        Require(magic is { Minimum: 1, Maximum: 6, Current: 1, KarmaLevels: 0, KarmaCost: 0 }
            && !session.Preview.AttributeQuote.Attributes.Any(row => row.AttributeId == "RES"),
            "Mundane must retain innate MAG without an unbought Resonance attribute.");
        var skills = session.Preview.SkillsCatalog!;
        var assensing = skills.ActiveSkills.Single(row => row.Name == "Assensing");
        var technical = skills.ActiveSkills.OrderBy(row => row.SourceSkillId, StringComparer.Ordinal)
            .First(row => row.Category == "Technical Active" && !row.IsExotic
            && !session.Preview.SkillsQuote!.Skills.Any(value => value.Allocation.SourceSkillId == row.SourceSkillId
                && (value.ModuleLevels != 0 || value.ModuleGroupLevels != 0 || value.GroupLevels != 0)));
        // The projector saves selected and granted skills, not every catalog row.
        // Explicit zero-rank selection exercises native defaulting without an
        // invented saved skill or an assumption about incidental module grants.
        var untrained = skills.ActiveSkills.OrderBy(row => row.SourceSkillId, StringComparer.Ordinal)
            .First(row => row.Category == "Technical Active" && !row.IsExotic && row.CanDefault
                && row.SourceSkillId != technical.SourceSkillId
                && !session.Preview.SkillsQuote!.Skills.Any(value => value.Allocation.SourceSkillId == row.SourceSkillId));
        original = original with { SkillSelection = new([.. original.SkillSelection!.Skills,
            new(assensing.SourceSkillId, assensing.Kind, 1), new(technical.SourceSkillId, technical.Kind, 1),
            new(untrained.SourceSkillId, untrained.Kind, 0)], []) };
        session.Change(original);
        await session.ReviewAsync(default, () => true);
        Require(session.CanConfirm
            && session.Preview!.SkillsQuote!.Skills.Single(row => row.Name == "Assensing") is { IsEnabled: true, KarmaCost: 2 }
            && session.Preview.SkillsQuote.Skills.Single(row => row.Name == technical.Name) is { IsEnabled: true, KarmaCost: 4 },
            "Source-required Assensing purchase or Uneducated's actual doubled technical skill price failed.");
        Require(session.Preview!.SkillsQuote!.Skills.Single(row => row.Name == untrained.Name)
            is { Rating: 0, KarmaCost: 0 }, "Explicit untrained selection was not preserved at zero cost.");
        session.Change(original with { AttributePurchases = [new("MAG", 1)] });
        await session.ReviewAsync(default, () => true);
        Require(session.CanConfirm && session.Preview!.AttributeQuote!.Attributes.Single(row => row.AttributeId == "MAG")
            is { Current: 2, KarmaCost: 10, KarmaLevels: 1 }, "Innate MAG was charged twice or lost its normal attribute cost.");
        var adept = session.Preview!.TalentCatalog!.Options.Single(row => row.Name == "Adept");
        session.Change(original with { TalentSelection = new(adept.OptionId) });
        await session.ReviewAsync(default, () => true);
        Require(session.CanConfirm && session.Preview!.AttributeQuote!.Attributes.Single(row => row.AttributeId == "MAG").Current == 1,
            "Adept talent doubled or suppressed Pixie innate MAG.");
        var technomancer = session.Preview!.TalentCatalog!.Options.Single(row => row.Name == "Technomancer");
        session.Change(original with { TalentSelection = new(technomancer.OptionId) });
        await session.ReviewAsync(default, () => true);
        Require(!session.CanConfirm, "Canonical Technomancer magenabling exclusion was ignored.");
        session.Change(original);
        await session.ReviewAsync(default, () => true);
        Require(session.CanConfirm, "Restoring authored Mundane answers did not restore finalization.");
    }

    private static void VerifyPersistedPixie9115(WorkspaceStoredDocument saved, ICharacterSourceDataResolver resolver, ICharacterFileQueries queries)
    {
        var root = XElement.Parse(saved.Document.Content);
        Require(root.Element("metatypeid")?.Value == CharacterCreationLifeModulePixie9115.SourceId
            && root.Element("magenabled")?.Value == "True"
            && root.Elements("critter").ToArray() is [var tab]
            && !tab.HasAttributes && !tab.HasElements && tab.Value == "True"
            && new[] { "iscritter", "critterenabled" }.All(name => !root.Elements(name).Any()
                || root.Elements(name).ToArray() is [var flag]
                    && !flag.HasAttributes && !flag.HasElements && bool.TryParse(flag.Value, out bool enabled) && !enabled)
            && root.Element("resenabled")?.Value == "False", "Saved Pixie flags/identity are incomplete.");
        VerifyPixiePowerOwners9115(saved, root);
        var uneducated = root.Elements("qualities").Elements("quality").Single(row => row.Element("name")?.Value == "Uneducated");
        Require(uneducated.Element("qualitysource")?.Value == "MetatypeRemovable"
            && uneducated.Element("bp")?.Value == "-8", "Uneducated lost its source buy-off value or removable origin.");
        var effects = root.Elements("improvements").Elements().Where(row => row.Element("sourcename")?.Value == uneducated.Element("guid")!.Value).ToArray();
        Require(effects.Count(row => row.Element("improvementttype")?.Value == "BlockSkillCategoryDefault") == 3
            && effects.Single(row => row.Element("improvementttype")?.Value == "Notoriety").Element("val")?.Value == "1"
            && effects.Count(row => row.Element("improvementttype")?.Value == "SkillCategoryKarmaCostMultiplier" && row.Element("val")?.Value == "200") == 3,
            "Uneducated lost real defaulting/notoriety/skill-price effects.");
        var sheet = ReadPixieSheet10679(saved, resolver, queries);
        Require(sheet.UnavailableReason is null && sheet.DefenseUnavailableReason is null
            && sheet.Attributes.Single(row => row.Name == "MAG").Total == 1
            && sheet.UnlockedSkills.Any(row => row.Name == "Assensing")
            && sheet.Skills.Single(row => row.Name == "Assensing") is { LearnedRating: 1, UnavailableReason: null }
            && sheet.OtherPoolsAndModifiers["NotorietyModifier"] == 1
            && sheet.RuleModifiers!.Count(row => row.Kind == CharacterSheetRuleModifierKind.SkillCategoryDefaultBlocked) == 3
            && sheet.GrantedTraits.Count(row => row.Kind == "CritterPower") == 2
            && sheet.OtherPoolsAndModifiers["LifestyleCost"] == 100,
            "Fresh-store Pixie owner reconstruction failed: " + sheet.UnavailableReason + "/" + sheet.DefenseUnavailableReason);
        var initiative = sheet.PhysicalInitiative;
        var sourceInitiative = saved.Document.AuxiliaryState.CharacterCreationFinalizationArchive!.LifeModuleAuthority!.Parts.Racial.Metatype.Initiative;
        Require(!string.IsNullOrWhiteSpace(sheet.AuthorityDigest) && initiative is { Created: true }
            && initiative.BaseDice == (sourceInitiative.DirectDice886 ?? sourceInitiative.MinimumDiceFallback)
            && initiative.Dice == initiative.BaseDice
            && initiative.Value == sheet.Attributes.Single(row => row.Name == "REA").Total
                + sheet.Attributes.Single(row => row.Name == "INT").Total
            && initiative.WoundModifier == 0 && initiative.InitiativeImprovement == 0,
            "Saved Pixie did not reconstruct source-bound physical initiative independently of its Critter tab.");
        foreach (Action<XElement> corrupt in new Action<XElement>[]
        {
            copy => copy.Element("critterpowers")!.Elements().First().SetElementValue("rating", 1),
            copy => copy.Element("critterpowers")!.Elements().Last().SetElementValue("sourceid", "1ad48bb5-2f28-4076-8f4b-185c02f85456"),
            copy => copy.Element("critterpowers")!.Elements().Last().SetElementValue("extra", ""),
            copy => copy.Element("qualities")!.Elements().Single(row => row.Element("name")?.Value == "Uneducated").Remove()
        })
        {
            var changed = new XElement(root); corrupt(changed);
            var observation = saved with { Document = saved.Document with { State = saved.Document.State with { Payload = changed.ToString(SaveOptions.DisableFormatting) } } };
            Require(ReadPixieSheet10679(observation, resolver, queries).UnavailableReason is not null,
                "Forged power owner/rating/selection or unreceipted racial buy-off survived reconstruction.");
        }
    }
    private static async Task SelectPixieTalent9115(LifeModuleCompletionSession session, string name)
    {
        var talent = session.Preview!.TalentCatalog!.Options.Single(row => row.Name == name);
        session.Change(session.Input! with { TalentSelection = new(talent.OptionId) });
        await session.ReviewAsync(default, () => true);
        if (name == "Magician")
        {
            var tradition = session.Preview!.MagicCatalog!.Catalogs.Single(row => row.Kind == "tradition")
                .Options.Single(row => row.Name == "Hermetic" && row.IsEnabled && row.Blockers.Count == 0);
            session.Change(session.Input! with { MagicSelection = new(tradition.Identity, null, [], [], []) });
            await session.ReviewAsync(default, () => true);
        }
        Require(session.CanConfirm && session.Preview!.AttributeQuote!.Attributes.Single(row => row.AttributeId == "MAG").Current == 1
            && session.Preview.MagicQuote!.Access.AllowsAdeptPowers == (name == "Adept")
            && session.Preview.MagicQuote.Access.AllowsSpells == (name == "Magician"),
            "Actual Pixie talent/tradition selection failed: " + name + ": " + string.Join(",", session.Blockers));
    }

    private static void VerifyPixiePowerOwners9115(WorkspaceStoredDocument saved, XElement root)
    {
        var racial = saved.Document.AuxiliaryState.CharacterCreationFinalizationArchive!.LifeModuleAuthority!.Parts.Racial;
        var seedInput = new
        { Semantics = "life-module-racial-contribution/v1", racial.DraftDigest, PlanDigest = racial.EffectPlanDigest,
            Metatype = racial.Metatype, CatalogContext = racial.SourceContext, Sources = racial.Sources };
        // As in the existing source-defense harness, invoke the exact internal
        // compiler helper; do not duplicate its canonical JSON hashing algorithm.
        var integrity = typeof(CharacterCreationLifeModulePixie9115).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationFoundationDraftLedgerIntegrity", throwOnError: true)!;
        string seed = (string)integrity.GetMethod("ComputeCanonicalDigest", BindingFlags.Public | BindingFlags.Static)!
            .MakeGenericMethod(seedInput.GetType()).Invoke(null, new object[] { seedInput })!;
        Require(CharacterCreationLifeModulePixie9115.TryCompilePowers(racial.Metatype, seed, out var powers, out var links),
            "Saved racial authority could not recompile its generated owners.");
        var actual = root.Element("critterpowers")!.Elements().ToArray();
        Require(actual.Length == 2 && actual.Zip(powers).All(pair => XNode.DeepEquals(pair.First, pair.Second))
            && racial.CritterPowerXml9115!.SequenceEqual(powers.Select(row => row.ToString(SaveOptions.DisableFormatting)))
            && actual.All(row => row.Elements("counttowardslimit").ToArray() is [var limit]
                && !limit.HasElements && !limit.HasAttributes && limit.Value == "false")
            && actual.Select(row => row.Element("guid")!.Value).Distinct(StringComparer.Ordinal).Count() == 2,
            "Generated power source fields/owner IDs/rating/selection/counttowardslimit/archive differ.");
        var actualLinks = root.Element("improvements")!.Elements().Where(row => row.Element("improvementttype")?.Value == "CritterPower").ToArray();
        Require(actualLinks.Length == 2 && actualLinks.Zip(links).All(pair => XNode.DeepEquals(pair.First, pair.Second))
            && actualLinks.All(row => row.Element("improvementsource")?.Value == "Metatype"
                && row.Elements("sourcename").ToArray() is [var name]
                && !name.HasElements && !name.HasAttributes && name.Value == string.Empty),
            "Generated Metatype power links must match the complete native record with empty sourcename.");
    }

    // Public current-environment admission and actual Profile execution; this is
    // the Career owner/attribute compiler, not a catalog-only or XML-only check.
    private static CharacterSheetDerivedSection ReadPixieSheet10679(WorkspaceStoredDocument saved,
        ICharacterSourceDataResolver resolver, ICharacterFileQueries queries)
    {
        using var scope = (resolver as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
        if ((scope ?? resolver) is ICharacterCreationRuleSourceCapture captures
            && captures.TryCaptureChummer5aRuleSources(saved.Document.Content, out var capture, out _)
            && capture is not null)
        {
            var current = CharacterCurrentRuleEnvironmentAdmission.CreateCurrentEnvironmentContext(saved, capture, queries);
            if (current is { Stage: CharacterCurrentRuleStage.Career }
                && capture.CreateCurrentEnvironmentResolution(current.SemanticsProfile, current.SemanticsFingerprint) is { } resolution)
                return CharacterSheetDerivedQuery.Parse(saved, resolution.Resolver);
        }
        return ReadRacialSheet8590(saved, resolver);
    }

    private static bool PixieCurrentProfile9115(WorkspaceStoredDocument saved,
        ICharacterSourceDataResolver resolver, ICharacterFileQueries queries, bool reportRefusal9298 = false)
    {
        using var scope = (resolver as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
        if ((scope ?? resolver) is not ICharacterCreationRuleSourceCapture captures
            || !captures.TryCaptureChummer5aRuleSources(saved.Document.Content, out var capture, out _)
            || capture is null) return PixieCurrentProfileRefusal9298(reportRefusal9298, "capture");
        var current = CharacterCurrentRuleEnvironmentAdmission.CreateCurrentEnvironmentContext(saved, capture, queries);
        if (current is null || current.Stage != CharacterCurrentRuleStage.Career)
            return PixieCurrentProfileRefusal9298(reportRefusal9298, "admission", current);
        var resolution = capture.CreateCurrentEnvironmentResolution(current.SemanticsProfile, current.SemanticsFingerprint);
        if (resolution is null) return PixieCurrentProfileRefusal9298(reportRefusal9298, "resolution", current);
        var catalog = resolution.ValidateCurrentRuleCatalog(current, CharacterCurrentRuleDomain.Profile);
        if (catalog is not { IsComplete: true })
            return PixieCurrentProfileRefusal9298(reportRefusal9298, "catalog", current, resolution, catalog);
        var execution = resolution.ExecuteCurrentRuleDomain(current, catalog);
        return execution is { IsComplete: true }
            || PixieCurrentProfileRefusal9298(reportRefusal9298, "execution", current, resolution, catalog, execution);
    }

    // Failure-only metadata for the genuine fresh Career journey. The public
    // resolver drops incomplete reports; inspect its existing guarded consumers
    // to recover codes, never to grant acceptance or replace the original result.
    private static bool PixieCurrentProfileRefusal9298(bool report, string stage,
        CharacterCurrentRuleEnvironmentContext? current = null, CharacterCreationRuleSourceResolution? resolution = null,
        CharacterCurrentRuleCatalogValidation? catalog = null, CharacterCurrentRuleDomainExecution? execution = null)
    {
        if (!report) return false;
        var input = catalog?.Input;
        var inspectedCatalog = catalog;
        var inspectedExecution = execution;
        bool inspectionFailed = false;
        try
        {
            if (current is { IsUnchanged: true, Stage: CharacterCurrentRuleStage.Career } && resolution is not null)
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var type = resolution.GetType();
                if (inspectedCatalog is null)
                {
                    input = (CharacterCurrentRuleCatalogInput?)type.GetMethod("ReadCurrentCatalog", flags)!
                        .Invoke(resolution, [current, CharacterCurrentRuleDomain.Profile, CancellationToken.None]);
                    if (input is not null)
                    {
                        object?[] args = [current, input, CancellationToken.None, null];
                        type.GetMethod("ValidateCurrentCreationCatalog", flags)!.Invoke(resolution, args);
                        inspectedCatalog = (CharacterCurrentRuleCatalogValidation?)args[3];
                    }
                }
                if (stage == "execution" && catalog is { IsComplete: true } && inspectedExecution is null)
                {
                    object?[] args = [current, catalog, CancellationToken.None, null];
                    type.GetMethod("ExecuteCurrentCreation", flags)!.Invoke(resolution, args);
                    inspectedExecution = (CharacterCurrentRuleDomainExecution?)args[3];
                }
            }
        }
        catch (Exception error) when (error is TargetInvocationException or MemberAccessException
            or AmbiguousMatchException or ArgumentException or InvalidCastException or NullReferenceException)
        {
            // Reflection/source refusal must not hide the original failure or
            // print an exception message containing character or source content.
            inspectionFailed = true;
        }
        Console.WriteLine("PIXIE_CURRENT_PROFILE9298 " + JsonSerializer.Serialize(new
        {
            stage, currentPresent = current is not null,
            career = current?.Stage == CharacterCurrentRuleStage.Career, unchanged = current?.IsUnchanged,
            resolutionPresent = resolution is not null, catalogPresent = catalog is not null,
            catalogComplete = catalog?.IsComplete, executionPresent = execution is not null,
            executionComplete = execution?.IsComplete, inspectionFailed,
            inspectedInputPresent = input is not null, inspectedCatalogPresent = inspectedCatalog is not null,
            inspectedCatalogComplete = inspectedCatalog?.IsComplete, inspectedExecutionPresent = inspectedExecution is not null,
            inspectedExecutionComplete = inspectedExecution?.IsComplete,
            inspectedOutcomePresent = !string.IsNullOrWhiteSpace(inspectedExecution?.CanonicalOutcomeDigest),
            inputBlockers = Codes(input?.Blockers), catalogBlockers = Codes(inspectedCatalog?.Blockers),
            executionBlockers = Codes(inspectedExecution?.Blockers)
        }));
        return false;

        static string[] Codes(IReadOnlyList<string>? values) => (values ?? []).Take(16)
            .Select(value => value is { Length: > 0 and <= 96 }
                && (value.StartsWith("current-", StringComparison.Ordinal) || value.StartsWith("magic_", StringComparison.Ordinal))
                && value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')
                    ? value : "redacted-code").Distinct(StringComparer.Ordinal).ToArray();
    }

    private static CharacterCurrentMagicRuleQuote1949? ReadPixieSpellQuote9115(WorkspaceStoredDocument saved,
        ICharacterSourceDataResolver resolver, ICharacterFileQueries queries)
    {
        using var scope = (resolver as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
        Require((scope ?? resolver) is ICharacterCreationRuleSourceCapture, "Current source capture unavailable.");
        var captures = (ICharacterCreationRuleSourceCapture)(scope ?? resolver);
        Require(captures.TryCaptureChummer5aRuleSources(saved.Document.Content, out var capture, out _) && capture is not null,
            "Current spell sources could not be captured.");
        var current = CharacterCurrentRuleEnvironmentAdmission.CreateCurrentEnvironmentContext(saved, capture!, queries)!;
        Require(current is { Stage: CharacterCurrentRuleStage.Career }, "Spell observation is not current Career.");
        var resolution = capture!.CreateCurrentEnvironmentResolution(current.SemanticsProfile, current.SemanticsFingerprint)!;
        var catalog = resolution.ValidateCurrentRuleCatalog(current, CharacterCurrentRuleDomain.Spells)!;
        Require(catalog is { IsComplete: true }, "Current spell catalog unavailable.");
        var spell = catalog.Entries.Single(row => row.Name == "Heal" && row.State == CharacterCurrentRuleEntryState.AvailableNotSelected);
        var source = resolution.Resolver.TryCreateContext(saved.Document.Content)!;
        return CharacterCurrentRuleEnvironmentConsumers.QuoteCurrentCareerMagic(current, catalog, source, spell.Key);
    }

    private static CharacterCareerMagicEvaluation ReadPixieMagic9115(WorkspaceStoredDocument saved,
        ICharacterSourceDataResolver resolver)
    {
        using var scope = (resolver as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
        var context = (scope ?? resolver).TryCreateContext(saved.Document.Content)!;
        Require(context is not null, "Current saved Pixie source context unavailable.");
        return ReadPixieMagicWithContext9150(saved, context!);
    }

    private static CharacterCareerMagicEvaluation ReadPixieMagicWithContext9150(WorkspaceStoredDocument saved,
        ICharacterSourceDataContext context)
    {
        Require(context!.TryResolveCareerSettingsProfile(out var settings, out _), "Current settings disappeared.");
        // The XML-only evaluator intentionally has no saved-archive authority.
        // Exercise the exact saved adapter used by Career consumers instead of
        // fabricating an ownership carrier or inferring permission from a catalog.
        return (CharacterCareerMagicEvaluation)typeof(CharacterCareerMagicEvaluator)
            .GetMethod("EvaluateSaved9142", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object?[] { saved, XElement.Parse(saved.Document.Content), XElement.Parse(settings), null, context })!;
    }

    private static void VerifyPixieRefusals9115(WorkspaceStoredDocument saved,
        ICharacterSourceDataResolver resolver, ICharacterFileQueries queries, Func<WorkspaceStoredDocument> reread)
    {
        Require(PixieCurrentProfile9115(saved, resolver, queries), "Positive current Career control unavailable before corruption probes.");
        var original = XElement.Parse(saved.Document.Content);
        var mutations = new (string Label, bool Sheet, Action<XElement> Change)[]
        {
            ("limit missing", true, x => x.Element("critterpowers")!.Elements().First().Element("counttowardslimit")!.Remove()),
            ("limit true", true, x => x.Element("critterpowers")!.Elements().First().SetElementValue("counttowardslimit", true)),
            ("power link source name", true, x => x.Element("improvements")!.Elements().First(e => e.Element("improvementttype")?.Value == "CritterPower").SetElementValue("sourcename", CharacterCreationLifeModulePixie9115.SourceId)),
            ("power owner", true, x => x.Element("critterpowers")!.Elements().First().SetElementValue("guid", Guid.NewGuid().ToString("D"))),
            ("power rating", true, x => x.Element("critterpowers")!.Elements().First().SetElementValue("rating", 1)),
            ("power source", true, x => x.Element("critterpowers")!.Elements().Last().SetElementValue("sourceid", "1ad48bb5-2f28-4076-8f4b-185c02f85456")),
            ("power selection", true, x => x.Element("critterpowers")!.Elements().Last().SetElementValue("extra", "")),
            ("unreceipted buy-off", true, x => x.Element("qualities")!.Elements().Single(e => e.Element("name")?.Value == "Uneducated").Remove()),
            ("critter false", true, x => x.SetElementValue("critter", false)),
            ("critter missing", true, x => x.Element("critter")!.Remove()),
            ("critter duplicate", false, x => x.Add(new XElement("critter", true))),
            ("critter nested", false, x => x.Element("critter")!.ReplaceNodes(new XElement("value", "True"))),
            ("critter attributed", false, x => x.Element("critter")!.SetAttributeValue("value", "True")),
            ("critter unparseable", false, x => x.SetElementValue("critter", "enabled")),
            ("critterenabled alias", false, x => x.SetElementValue("critterenabled", true)),
            ("full critter kind", false, x => x.SetElementValue("iscritter", true)),
            ("critter marker missing", true, x => x.Element("improvements")!.Elements().Single(e => e.Element("improvementttype")?.Value == "SpecialTab" && e.Element("improvedname")?.Value == "Critter").Remove())
        };
        foreach (var (label, sheet, change) in mutations)
        {
            var root = new XElement(original); change(root);
            var invalid = saved with { Document = saved.Document with { State = saved.Document.State with
                { Payload = root.ToString(SaveOptions.DisableFormatting) } } };
            Refuse(label, invalid, sheet);
            if ((label.StartsWith("critter", StringComparison.Ordinal) && label != "critter marker missing") || label == "full critter kind")
                Require(!ReadPixieMagic9115(invalid, resolver).IsSupported, "Magic evaluator admitted " + label);
        }
        var auxiliary = saved.Document.AuxiliaryState;
        var archive = auxiliary.CharacterCreationFinalizationArchive!;
        Refuse("missing archive", saved with { Document = saved.Document with { State = saved.Document.State with
            { AuxiliaryState = auxiliary with { CharacterCreationFinalizationArchive = null } } } }, true);
        Refuse("stale archive", saved with { Document = saved.Document with { State = saved.Document.State with
            { AuxiliaryState = auxiliary with { CharacterCreationFinalizationArchive = archive with { State = archive.State with
                { CharacterCreationFoundationDraft = archive.State.CharacterCreationFoundationDraft! with
                    { DraftDigest = CharacterCreationFinalizationDigest.Compute("stale-pixie9140") } } } } } } }, true);
        Require(!PixieCurrentProfile9115(saved with { Document = saved.Document with { State = saved.Document.State with { RulesetId = "sr6" } } }, resolver, queries),
            "SR6 observation acquired the SR5 Pixie exception.");
        RequireSameRewardDocument(saved, reread());

        void Refuse(string label, WorkspaceStoredDocument invalid, bool sheet)
        {
            string detached = JsonSerializer.Serialize(invalid);
            Require(!PixieCurrentProfile9115(invalid, resolver, queries), "Current Career admitted " + label);
            if (sheet) Require(ReadPixieSheet10679(invalid, resolver, queries).UnavailableReason is not null, "Sheet admitted " + label);
            Require(JsonSerializer.Serialize(invalid) == detached, "Refusal rewrote detached probe: " + label);
            RequireSameRewardDocument(saved, reread());
        }
    }

    // Reflection reaches existing internal readers, not private constructors. Every
    // proof is acquired from a real saved document and the effective source resolver.
    private static object? PixiePowerRead9150(object observation, ICharacterSourceDataContext context)
    {
        var graph = typeof(CharacterCareerMagicEvaluator).Assembly.GetType("Chummer.Application.Characters.CharacterCareerPowerGraph", true)!;
        var method = graph.GetMethods(BindingFlags.NonPublic | BindingFlags.Static).Single(row => row.Name == "EvaluateRead"
            && row.GetParameters()[0].ParameterType == observation.GetType());
        try { return method.Invoke(null, new[] { observation, context }); }
        catch (TargetInvocationException error) when (error.InnerException is InvalidDataException) { return null; }
    }

    private static bool PixiePowerReadSupported9150(object? read) => read is not null
        && (IReadOnlyList<string>)read.GetType().GetProperty("Blockers")!.GetValue(read)! is { Count: 0 }
        && (decimal?)read.GetType().GetProperty("RemainingPoints")!.GetValue(read) > 0;

    private static bool PixiePowerQuote9150(object observation, ICharacterSourceDataContext context, Guid source)
    {
        var graph = typeof(CharacterCareerMagicEvaluator).Assembly.GetType("Chummer.Application.Characters.CharacterCareerPowerGraph", true)!;
        var method = graph.GetMethods(BindingFlags.NonPublic | BindingFlags.Static).Single(row => row.Name == "TryQuoteCurrent"
            && row.GetParameters()[0].ParameterType == observation.GetType());
        object?[] args = [observation, context, source, 1, null];
        return (bool)method.Invoke(null, args)! && args[4] is CharacterAdeptPowerPointIncreaseQuote { HasEnoughPoints: true };
    }

    private static CharacterCareerSpellLearningCatalog? PixieSpellCatalog9150(WorkspaceStoredDocument saved,
        ICharacterSourceDataResolver resolver, Chummer.Contracts.Owners.OwnerScope owner, string runtime)
    {
        object?[] args = [owner, saved, resolver, runtime, null, null, null, null];
        bool available = (bool)typeof(CharacterCareerSpellLearningTransaction)
            .GetMethod("TryCatalog", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args)!;
        return available ? (CharacterCareerSpellLearningCatalog?)args[5] : null;
    }

    private static bool PixieNativeMagicQuote9150(WorkspaceStoredDocument saved, ICharacterSourceDataResolver resolver,
        ICharacterFileQueries queries, CharacterCurrentRuleDomain domain, string name)
    {
        using var scope = (resolver as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
        if ((scope ?? resolver) is not ICharacterCreationRuleSourceCapture captures
            || !captures.TryCaptureChummer5aRuleSources(saved.Document.Content, out var capture, out _) || capture is null) return false;
        var current = CharacterCurrentRuleEnvironmentAdmission.CreateCurrentEnvironmentContext(saved, capture, queries);
        if (current is not { Stage: CharacterCurrentRuleStage.Career }) return false;
        var resolution = capture.CreateCurrentEnvironmentResolution(current.SemanticsProfile, current.SemanticsFingerprint);
        var catalog = resolution?.ValidateCurrentRuleCatalog(current, domain);
        var entry = catalog?.Entries.SingleOrDefault(row => row.Name == name && row.State == CharacterCurrentRuleEntryState.AvailableNotSelected);
        var context = resolution?.Resolver.TryCreateContext(saved.Document.Content);
        if (catalog is not { IsComplete: true } || entry is null || context is null) return false;
        return domain == CharacterCurrentRuleDomain.Powers
            ? CharacterCurrentRuleEnvironmentConsumers.QuoteCurrentPower(current, catalog, context, entry.Key, 1) is not null
            : CharacterCurrentRuleEnvironmentConsumers.QuoteCurrentCareerMagic(current, catalog, context, entry.Key) is not null;
    }

    private static WorkspaceStoredDocument PixieObservation9150(WorkspaceStoredDocument saved, XElement root)
        => saved with { Document = saved.Document with { State = saved.Document.State with
            { Payload = root.ToString(SaveOptions.DisableFormatting) } } };

    private static void VerifyPixieSavedAuthority9150(string contentRoot, NativeRewardRuntime runtime, ControlledLinkedOwner owners,
        WorkspaceStoredDocument saved, string talent)
    {
        var resolver = runtime.Services.GetRequiredService<ICharacterSourceDataResolver>();
        var queries = runtime.Services.GetRequiredService<ICharacterFileQueries>();
        var store = runtime.Services.GetRequiredService<IWorkspaceStore>();
        var owner = owners.Capture();
        string powerRuntime = ((ICharacterCareerPowerAtomicCommitCapability)store).CareerPowerRuntimeFingerprint;
        string initiationRuntime = ((ICharacterCareerInitiationAtomicCommitCapability)store).CareerInitiationRuntimeFingerprint;
        string spellRuntime = ((ICharacterCareerSpellLearningAtomicCommitCapability)store).CareerSpellLearningRuntimeDigest;
        WorkspaceStoredDocument Reread() => new FileWorkspaceStore(runtime.StateDirectory).Get(saved.Id).Value!;
        var original = XElement.Parse(saved.Document.Content);
        string archive = JsonSerializer.Serialize(saved.Document.AuxiliaryState.CharacterCreationFinalizationArchive);
        string receipts = JsonSerializer.Serialize(saved.Document.AuxiliaryState.CharacterCreationFinalizationReceipts);
        using var scope = ((ICharacterSourceDataResolverOperationScopeFactory)resolver).CreateOperationScope();
        var context = scope.TryCreateContext(saved.Document.Content)!;
        Require(context is not null && context.TryResolveCareerPowerCatalog(out _), "Saved Pixie power source unavailable.");
        Require(((ICharacterCareerSpellLearningCatalogSourceContext)context!).TryResolveCareerSpellLearningCatalog(out var spellSources)
            && spellSources is not null, "Saved Pixie spell source unavailable.");
        var heal = spellSources!.Sources.Single(row => row.Name == "Heal");
        var spellRequest = new CharacterCareerSpellLearningRequest(saved.Id, Guid.NewGuid(), heal.SourceId,
            CharacterCareerSpellLearningKind.Spell, new DateTime(2026, 11, 20, 12, 0, 30));
        Require(context!.TryResolveCareerPowerCatalog(out var powerSources), "Saved power catalog disappeared.");
        var combatSense = powerSources.Single(row => row.Name == "Combat Sense");
        var command = new CharacterCareerPowerCommand(Guid.NewGuid(), new(Guid.NewGuid(), combatSense.SourceId, ""), 1, false);
        CharacterCareerMagicRead? nativeRead = null;
        if (talent == "Adept")
        {
            using var services = MagicCoreServices(runtime, owners);
            nativeRead = services.GetRequiredService<ICareerMagicTransactions>().Read(owner, saved.Id);
            Require(nativeRead is { RemainingPowerPoints: 1 } && nativeRead.Choices.Count > 0,
                "Saved native Adept read/quote unavailable; this positive route cannot be skipped.");
            command = nativeRead!.Choices.SelectMany(row => row.Targets).Single(row => row.Plan.Command.Identity.SourceId == combatSense.SourceId
                && row.Plan.Command.Identity.Extra == "" && row.Plan.Command.PaidRating == 1 && !row.Plan.Command.ApplyWayDiscount).Plan.Command;
        }
        var initiation = new CharacterCareerInitiationAuthorityResolver(resolver);
        var selection = new CharacterCareerInitiationSelection(Guid.Empty, AcceptObligations: true);
        Require(((ICharacterCareerInitiationSourceContext)context).TryResolveCareerInitiationSources(out var initiationSources)
            && initiationSources is not null, "Saved initiation sources unavailable.");
        if (talent == "Magician")
        {
            using var choices = initiation.Open(owner, saved, selection, initiationRuntime);
            Require(choices is not null && choices.IsCurrent(), "Saved Magician initiation catalog unavailable.");
            var benefit = choices!.Quote.Benefits.Where(row => row.Blockers.Count == 0
                && row.Kind != CharacterCareerInitiationBenefitKind.PowerPoint).OrderBy(row => row.SourceId).First();
            Require(initiationSources!.Metamagics.Any(row => row.Enabled && XNode.DeepEquals(XElement.Parse(row.Xml), XElement.Parse(benefit.SourceXml))),
                "Selected initiation benefit lost its actual enabled source.");
            selection = selection with { BenefitSourceId = benefit.SourceId };
        }
        var powers = new OwnerManagedCareerPowerAuthorityResolver(resolver);
        using var retainedPower = talent == "Adept" ? powers.Open(owner.Owner, saved, command, powerRuntime) : null;
        if (talent == "Adept")
        {
            Require(retainedPower is not null && retainedPower.IsCurrent()
                && CharacterCareerPowerTransaction.TryBuild(owner.Owner, saved, retainedPower.Plan, retainedPower, powerRuntime,
                    out var detachedBuild, out var entry) && detachedBuild is not null && entry is not null,
                "Saved Adept transaction build unavailable; no write was requested.");
        }
        Exercise(saved, true, "genuine finalized " + talent);

        Require(context.TryResolveCareerSettingsProfile(out var settings, out _), "Saved settings disappeared.");
        Require(CharacterCareerMagicEvaluator.Evaluate(original, XElement.Parse(settings), sourceContext: context)
                .Blockers.Contains("magic_pixie_saved_ownership_unavailable"),
            "XML-only Magic inferred saved Pixie authority.");
        Require(!CharacterCareerInitiationProjection.TryQuote(owner, saved, selection, initiationRuntime, initiationSources!, out var contextFree)
            || contextFree is { CanApply: false }, "Context-free initiation inferred saved Pixie authority.");
        Require(!PixiePowerReadSupported9150(PixiePowerRead9150(saved.Document.Content, context))
            && !PixiePowerQuote9150(saved.Document.Content, context, combatSense.SourceId), "XML-only power read/quote inferred saved authority.");
        var graph = typeof(CharacterCareerMagicEvaluator).Assembly.GetType("Chummer.Application.Characters.CharacterCareerPowerGraph", true)!;
        bool xmlBuilt = false;
        try
        {
            graph.GetMethods(BindingFlags.NonPublic | BindingFlags.Static).Single(row => row.Name == "Build"
                && row.GetParameters()[0].ParameterType == typeof(string)).Invoke(null, new object[] { saved.Document.Content, context, command });
            xmlBuilt = true;
        }
        catch (TargetInvocationException error) when (error.InnerException is InvalidDataException) { }
        Require(!xmlBuilt, "XML-only power build inferred saved authority.");

        var proofType = typeof(CharacterCreationLifeModulePixie9115).GetNestedType("SavedPowerAuthority9142", BindingFlags.NonPublic)!;
        object AcquireProof(WorkspaceStoredDocument observation)
        {
            object?[] args = [observation, context, null];
            Require((bool)proofType.GetMethod("TryObserve", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args)!
                && args[2] is not null, "Real saved power proof unavailable.");
            return args[2]!;
        }
        var proof = AcquireProof(saved);
        var matches = proofType.GetMethod("Matches", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Require((bool)matches.Invoke(proof, new object[] { original })!, "Saved proof did not match its exact original graph.");

        // Model CritterPower.Save's exact field order/defaults on detached copies.
        // This is serializer-contract coverage, not execution of Windows Load/Save.
        var native = new XElement(original);
        string[] nativeOrder = ["sourceid", "guid", "name", "extra", "rating", "category", "type", "action", "range", "duration",
            "grade", "source", "page", "karma", "points", "counttowardslimit", "bonus", "notes", "notesColor", "sortorder"];
        foreach (var power in native.Element("critterpowers")!.Elements())
        {
            power.Element("count")!.Remove();
            power.SetElementValue("counttowardslimit", "False");
            foreach (string name in new[] { "grade", "karma", "points", "sortorder" }) power.SetElementValue(name, "0");
            power.SetElementValue("notes", "Native saved note");
            power.SetElementValue("notesColor", "#123456");
            power.ReplaceNodes(nativeOrder.Select(name => new XElement(power.Element(name)!)).ToArray());
        }
        var normalized = PixieObservation9150(saved, native);
        Require(native.Element("critterpowers")!.Elements().Select(row => row.Element("guid")!.Value)
                .SequenceEqual(original.Element("critterpowers")!.Elements().Select(row => row.Element("guid")!.Value))
            && XNode.DeepEquals(native.Element("improvements"), original.Element("improvements")), "Native normalization changed owner order or links.");
        Exercise(normalized, true, "native Save defaults");
        Require(!(bool)matches.Invoke(proof, new object[] { native })!, "Old saved proof matched an altered graph.");
        var nativeProof = AcquireProof(normalized);
        Require(proofType.GetProperty("Digest", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(proof) is string digest
            && digest != (string)proofType.GetProperty("Digest", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(nativeProof)!,
            "Fresh saved proof did not bind the changed native observation.");
        var numeric = new XElement(native);
        foreach (var power in numeric.Element("critterpowers")!.Elements())
        {
            power.SetElementValue("count", " +1 ");
            power.SetElementValue("counttowardslimit", "false");
            foreach (string name in new[] { "grade", "karma", "sortorder" }) power.SetElementValue(name, " +0 ");
            power.SetElementValue("points", "0.00");
        }
        Exercise(PixieObservation9150(saved, numeric), true, "typed numeric defaults");

        XElement First(XElement root) => root.Element("critterpowers")!.Elements().First();
        XElement Link(XElement root) => root.Element("improvements")!.Elements().First(row => row.Element("improvementttype")?.Value == "CritterPower");
        XElement Marker(XElement root, string type) => root.Element("improvements")!.Elements().Single(row => row.Element("sourcename")?.Value
            == CharacterCreationLifeModulePixie9115.SourceId && row.Element("improvementttype")?.Value == type);
        var mutations = new List<(string Label, Action<XElement> Change)>
        {
            ("one power deleted", x => First(x).Remove()),
            ("both powers deleted", x => x.Element("critterpowers")!.RemoveNodes()),
            ("powers and Critter tab deleted", x => { x.Element("critterpowers")!.RemoveNodes(); x.SetElementValue("critter", false); }),
            ("buildmethod changed", x => x.SetElementValue("buildmethod", "Priority")),
            ("powers deleted and buildmethod changed", x => { x.Element("critterpowers")!.RemoveNodes(); x.SetElementValue("buildmethod", "Priority"); }),
            ("owner changed", x => First(x).SetElementValue("guid", Guid.NewGuid().ToString("D"))),
            ("duplicate owner elsewhere", x => x.Element("qualities")!.Elements().First().SetElementValue("guid", First(x).Element("guid")!.Value)),
            ("foreign source", x => First(x).SetElementValue("sourceid", combatSense.SourceId.ToString("D"))),
            ("source case", x => First(x).SetElementValue("source", First(x).Element("source")!.Value.ToLowerInvariant())),
            ("name", x => First(x).SetElementValue("name", "Foreign Power")),
            ("page", x => First(x).SetElementValue("page", "999")),
            ("selection case", x => First(x).SetElementValue("extra", First(x).Element("extra")!.Value.ToLowerInvariant())),
            ("power order", x => x.Element("critterpowers")!.ReplaceNodes(x.Element("critterpowers")!.Elements().Reverse().Select(row => new XElement(row)).ToArray())),
            ("missing link", x => Link(x).Remove()),
            ("disabled link", x => Link(x).SetElementValue("enabled", false)),
            ("foreign link owner", x => Link(x).SetElementValue("improvedname", Guid.NewGuid().ToString("D"))),
            ("nonempty link source name", x => Link(x).SetElementValue("sourcename", CharacterCreationLifeModulePixie9115.SourceId)),
            ("second foreign link", x => { var link = new XElement(Link(x)); link.SetElementValue("improvedname", Guid.NewGuid().ToString("D")); x.Element("improvements")!.Add(link); }),
            ("MAG marker missing", x => Marker(x, "Attribute").Remove()),
            ("Critter marker disabled", x => Marker(x, "SpecialTab").SetElementValue("enabled", false)),
            ("rating missing", x => First(x).Element("rating")!.Remove()),
            ("rating nonzero", x => First(x).SetElementValue("rating", "1")),
            ("rating malformed", x => First(x).SetElementValue("rating", "not-an-integer")),
            ("unknown scalar", x => First(x).Add(new XElement("unknown9150", "0"))),
            ("nested bonus", x => First(x).Element("bonus")!.Add(new XElement("armor", 1)))
        };
        foreach (string value in new[] { "0", "2" }) mutations.Add(("count " + value, x => First(x).SetElementValue("count", value)));
        mutations.Add(("missing limit", x => First(x).Element("counttowardslimit")!.Remove()));
        foreach (string value in new[] { "True", "0", "not-a-boolean" }) mutations.Add(("limit " + value, x => First(x).SetElementValue("counttowardslimit", value)));
        foreach (string name in new[] { "grade", "karma", "points", "sortorder" })
        {
            mutations.Add((name + " nonzero", x => First(x).SetElementValue(name, "1")));
            mutations.Add((name + " malformed", x => First(x).SetElementValue(name, "NaN")));
        }
        foreach (string name in new[] { "count", "counttowardslimit", "grade", "karma", "points", "sortorder", "notes", "notesColor" })
        {
            // Test each optional/default scalar's shape on otherwise valid native output.
            mutations.Add((name + " duplicate", x => First(x).Add(new XElement(name, name == "count" ? "1" : First(x).Element(name)!.Value))));
            mutations.Add((name + " nested", x => { First(x).SetElementValue(name, ""); First(x).Element(name)!.Add(new XElement("value", "0")); }));
            mutations.Add((name + " attributed", x => { First(x).SetElementValue(name, name == "count" ? "1" : First(x).Element(name)!.Value); First(x).Element(name)!.SetAttributeValue("value", "0"); }));
            mutations.Add((name + " namespace", x => { First(x).SetElementValue(name, name == "count" ? "1" : First(x).Element(name)!.Value); First(x).Element(name)!.Name = XName.Get(name, "urn:pixie9150"); }));
        }
        // Count is optional in native Save; include its legitimate value so a
        // duplicate-count probe actually duplicates it rather than adding it once.
        var negativeBase = new XElement(native);
        foreach (var power in negativeBase.Element("critterpowers")!.Elements()) power.SetElementValue("count", "1");
        var negativeProof = AcquireProof(PixieObservation9150(saved, negativeBase));
        Require((bool)matches.Invoke(negativeProof, new object[] { negativeBase })!,
            "Retained negative-test proof did not match its unchanged normalized baseline.");
        foreach (var (label, change) in mutations)
        {
            var changed = new XElement(negativeBase); change(changed);
            Require(!XNode.DeepEquals(changed, negativeBase), "Mutation was a no-op: " + label);
            Exercise(PixieObservation9150(saved, changed), false, label);
            Require(!(bool)matches.Invoke(negativeProof, new object[] { changed })!, "Retained saved proof matched " + label);
        }
        var auxiliary = saved.Document.AuxiliaryState;
        void Auxiliary(string label, WorkspaceDocumentAuxiliaryState state) => Exercise(saved with
            { Document = saved.Document with { State = saved.Document.State with { AuxiliaryState = state } } }, false, label);
        Auxiliary("missing archive", auxiliary with { CharacterCreationFinalizationArchive = null });
        Auxiliary("missing receipt", auxiliary with { CharacterCreationFinalizationReceipts = [] });
        var finalization = auxiliary.CharacterCreationFinalizationReceipts!.Single();
        Auxiliary("future receipt revision", auxiliary with { CharacterCreationFinalizationReceipts = [finalization with
            { Receipt = finalization.Receipt with { ContentRevision = saved.ContentRevision + 1, SavedRevision = saved.SavedRevision + 1 } }] });
        var completed = auxiliary.CharacterCreationFinalizationArchive!;
        Auxiliary("invalid archived plan", auxiliary with { CharacterCreationFinalizationArchive = completed with
            { LifeModuleAuthority = completed.LifeModuleAuthority! with { Parts = completed.LifeModuleAuthority!.Parts with
                { Racial = completed.LifeModuleAuthority.Parts.Racial with { EffectPlanDigest = "invalid-plan" } } } } });
        Exercise(saved with { Document = saved.Document with { State = saved.Document.State with { RulesetId = "sr6" } } }, false, "SR6 metadata");
        if (retainedPower is not null)
        {
            Require(!CharacterCareerPowerTransaction.TryBuild(owner.Owner, saved with { ContentRevision = saved.ContentRevision + 1,
                SavedRevision = saved.SavedRevision + 1 }, retainedPower.Plan, retainedPower, powerRuntime, out _, out _), "Retained power plan crossed revision fence.");
            Require(!CharacterCareerPowerTransaction.TryBuild(new Chummer.Contracts.Owners.OwnerScope(owner.Owner.NormalizedValue + "-foreign9150"),
                saved, retainedPower.Plan, retainedPower, powerRuntime, out _, out _), "Retained power plan crossed owner fence.");
        }
        if (talent == "Adept")
        {
            var evaluationType = typeof(CharacterCareerMagicEvaluator).Assembly.GetType("Chummer.Application.Characters.CharacterCareerPowerReadEvaluation", true)!;
            foreach (string mutation in new[] { "power", "racial", "profile" })
            {
                using var capturedScope = ((ICharacterSourceDataResolverOperationScopeFactory)resolver).CreateOperationScope();
                var capturedSource = capturedScope.TryCreateContext(saved.Document.Content)!;
                object evaluation = Activator.CreateInstance(evaluationType, BindingFlags.Instance | BindingFlags.NonPublic, null,
                    new object[] { owner, saved, powerRuntime, nativeRead!.Binding, capturedSource }, CultureInfo.InvariantCulture)!;
                var captured = (ICharacterSourceDataContext)evaluationType.GetProperty("Context", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(evaluation)!;
                Require(PixiePowerReadSupported9150(PixiePowerRead9150(saved, captured)), "Captured saved power read unavailable before " + mutation);
                var observe = captured.GetType().GetMethod("TryObserveFinalizedModules")!;
                string ModuleDigest(WorkspaceStoredDocument document)
                {
                    object?[] args = [document, null];
                    Require((bool)observe.Invoke(captured, args)! && args[1] is not null, "Captured module observation unavailable.");
                    return (string)args[1]!.GetType().GetProperty("Digest")!.GetValue(args[1])!;
                }
                Require(ModuleDigest(saved) != ModuleDigest(normalized), "Captured module digest omitted the changed Pixie saved-power proof.");
                var matchesRead = evaluationType.GetMethod("Matches", BindingFlags.NonPublic | BindingFlags.Instance)!;
                Require((bool)matchesRead.Invoke(evaluation, new object[] { owner, saved, powerRuntime })!
                    && !(bool)matchesRead.Invoke(evaluation, new object[] { owner, normalized, powerRuntime })!,
                    "Captured read binding did not distinguish the altered saved graph.");
                using var sourceAdmission = powers.Open(owner.Owner, saved, command, powerRuntime);
                Require(sourceAdmission is not null && sourceAdmission.IsCurrent(), "Source-current power admission unavailable before " + mutation);
                string file = Path.Combine(contentRoot, "data", mutation switch
                    { "power" => "critterpowers.xml", "racial" => "qualities.xml", _ => "settings-native-sr5.xml" });
                byte[] bytes = File.ReadAllBytes(file);
                try
                {
                    var changed = XDocument.Load(file);
                    if (mutation == "power") changed.Descendants("power").First(row => row.Element("name")?.Value == "Vanishing").SetElementValue("page", "999");
                    else if (mutation == "racial") changed.Descendants("quality").Single(row => row.Element("id")?.Value == completed.LifeModuleAuthority!.Parts.Racial.Sources.Single(source => source.Name == "Uneducated").SourceId)
                        .Element("bonus")!.Add(new XElement("armor", 1));
                    else
                    {
                        var books = changed.Descendants("setting").Single(row => row.Element("buildmethod")?.Value == CharacterCreationBuildMethods.LifeModules).Element("books")!;
                        Require(books.Elements("book").Any(row => row.Value == "HS"), "Mutable profile must contain the actual first-source book.");
                        books.Elements("book").Where(row => row.Value == "HS").Remove();
                    }
                    changed.Save(file);
                    Exercise(saved, false, "source drift " + mutation);
                    Require(!PixiePowerReadSupported9150(PixiePowerRead9150(saved, capturedSource)),
                        "Retained source context admitted changed Pixie evidence: " + mutation);
                    using var freshScope = ((ICharacterSourceDataResolverOperationScopeFactory)resolver).CreateOperationScope();
                    var freshSource = freshScope.TryCreateContext(saved.Document.Content)!;
                    Require(!(bool)evaluationType.GetMethod("Complete", BindingFlags.NonPublic | BindingFlags.Instance)!
                            .Invoke(evaluation, new object[] { freshSource })!
                        && !sourceAdmission!.IsCurrent()
                        && !CharacterCareerPowerTransaction.TryBuild(owner.Owner, saved, sourceAdmission.Plan, sourceAdmission, powerRuntime, out _, out _),
                        "Captured read or retained power plan survived source drift: " + mutation);
                }
                finally { File.WriteAllBytes(file, bytes); }
                Require(File.ReadAllBytes(file).SequenceEqual(bytes), "Failed exact private-source restoration: " + mutation);
                Exercise(saved, true, "restored source " + mutation);
            }
        }
        RequireSameRewardDocument(saved, Reread());

        void Exercise(WorkspaceStoredDocument observation, bool valid, string label)
        {
            string before = JsonSerializer.Serialize(observation);
            Require(PixieCurrentProfile9115(observation, resolver, queries) == valid, "Native owner/MAG compiler: " + talent + "/" + label);
            var magic = ReadPixieMagic9115(observation, resolver);
            var sheet = ReadPixieSheet10679(observation, resolver, queries);
            Require(magic.IsSupported == valid, "Saved Magic adapter: " + talent + "/" + label);
            Require((sheet.UnavailableReason is null) == valid, "Saved sheet: " + talent + "/" + label);
            if (valid) Require(magic is { Magic: 1, MagicMaximum: 6 } && magic.IsAdept == (talent == "Adept")
                && magic.IsMagician == (talent == "Magician") && sheet.Attributes.Single(row => row.Name == "MAG").Total == 1,
                "Saved normalization changed innate Magic or talent authority: " + talent + "/" + label);
            using var admission = initiation.Open(owner, observation, selection, initiationRuntime);
            bool canInitiate = admission is not null && admission.IsCurrent() && admission.Quote.CanApply;
            Require(canInitiate == (valid && talent == "Magician"), "Saved initiation: " + talent + "/" + label);
            bool learned = CharacterCareerSpellLearningTransaction.TryRead(owner.Owner, observation, spellRequest, resolver, spellRuntime, out var spell, out _);
            Require(learned == (valid && talent == "Magician"), "Direct saved spell read: " + talent + "/" + label);
            var catalog = PixieSpellCatalog9150(observation, resolver, owner.Owner, spellRuntime);
            if (valid && talent == "Magician")
                Require(spell is { Quote.EffectiveMagic: 1 } && catalog is not null
                    && catalog.Entries.Single(row => row.SourceId == heal.SourceId) is { IsAvailable: true, KarmaCost: > 0 },
                    "Positive saved Heal/tradition catalog unavailable: " + label);
            else Require(catalog is null || catalog.Entries.All(row => !row.IsAvailable && row.Blockers.Count > 0),
                "Saved spell catalog offered an action without authority: " + talent + "/" + label);
            Require(PixieNativeMagicQuote9150(observation, resolver, queries, CharacterCurrentRuleDomain.Spells, "Heal") == (valid && talent == "Magician"),
                "Current spell quote: " + talent + "/" + label);
            var source = resolver.TryCreateContext(observation.Document.Content)!;
            Require(source is not null, "Source context unexpectedly absent for detached observation: " + label);
            var powerRead = PixiePowerRead9150(observation, source!);
            Require(PixiePowerReadSupported9150(powerRead) == (valid && talent == "Adept")
                && PixiePowerQuote9150(observation, source!, combatSense.SourceId) == (valid && talent == "Adept"), "Saved power read/quote: " + talent + "/" + label);
            // Remove only the optional read binding for fresh read-only admission;
            // otherwise a changed payload could hide a missing saved-power check.
            using var power = powers.Open(owner.Owner, observation, command with { ReadBinding = null }, powerRuntime);
            Require((power is not null && power.IsCurrent()) == (valid && talent == "Adept"), "Saved power build: " + talent + "/" + label);
            if (valid && talent == "Adept") Require((decimal?)powerRead!.GetType().GetProperty("RemainingPoints")!.GetValue(powerRead) == 1
                && power!.Plan.Quote.CurrentRemainingPoints == 1 && power.Plan.Quote.IncrementalCost > 0,
                "Native defaults changed the actual saved Adept pool or price: " + label);
            Require(PixieNativeMagicQuote9150(observation, resolver, queries, CharacterCurrentRuleDomain.Powers, "Combat Sense") == (valid && talent == "Adept"),
                "Current power quote: " + talent + "/" + label);
            if (!valid && retainedPower is not null)
                Require(!CharacterCareerPowerTransaction.TryBuild(owner.Owner, observation, retainedPower.Plan, retainedPower, powerRuntime, out _, out _),
                    "Retained power transaction built across changed saved evidence: " + label);
            Require(JsonSerializer.Serialize(observation) == before, "Probe mutated detached observation: " + label);
            if (valid) Require(JsonSerializer.Serialize(observation.Document.AuxiliaryState.CharacterCreationFinalizationArchive) == archive
                && JsonSerializer.Serialize(observation.Document.AuxiliaryState.CharacterCreationFinalizationReceipts) == receipts,
                "Normalization rewrote genuine completed archive/receipt: " + label);
            RequireSameRewardDocument(saved, Reread());
        }
    }

    private static async Task VerifyPixieCurrentCareer9115(string contentRoot, string stateDirectory,
        CharacterWorkspaceId id, string talent, bool extendedChecks10679 = true, bool profilesOnly10679 = false)
    {
        // Reconstruct services/resolver and open the finalized document by its real
        // ID. Never re-import XML: that would discard the authentic creation archive.
        var owners = new ControlledLinkedOwner();
        await using var fresh = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            productionCreationOverview: true, retainedRuleSources: true, retainedStateDirectory: stateDirectory,
            careerQualityWorkspaceFactory: client => new AndroidCareerQualityAtomicWorkspace(client));
        await fresh.Coordinator.InitializeAsync();
        await AccountStartupTask(fresh.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await fresh.Presenter.LoadAsync(id, default);
        WorkspaceStoredDocument Read() => new FileWorkspaceStore(stateDirectory).Get(id).Value!;
        var saved = Read();
        var resolver = fresh.Services.GetRequiredService<ICharacterSourceDataResolver>();
        var queries = fresh.Services.GetRequiredService<ICharacterFileQueries>();
        Require(fresh.Coordinator.State.Profile?.Created == true && !fresh.Coordinator.State.IsDirty,
            "Fresh saved Pixie did not reopen in Career: " + talent);
        VerifyPersistedPixie9115(saved, resolver, queries);
        Require(PixieCurrentProfile9115(saved, resolver, queries, reportRefusal9298: true), "Actual current Career Profile refused " + talent);
        if ((extendedChecks10679 || profilesOnly10679) && talent == "Mundane") VerifyLifeModuleCurrentProfile9323(contentRoot, stateDirectory, saved, resolver, queries);
        var magic = ReadPixieMagic9115(saved, resolver);
        Require(magic.IsSupported && magic.Magic == 1 && magic.MagicMaximum == 6
            && magic.IsAdept == (talent == "Adept") && magic.IsMagician == (talent == "Magician"),
            "Current source-bound magic disagrees with innate MAG/talent: " + talent + ": " + string.Join(",", magic.Blockers));
        using (var magicServices = MagicCoreServices(fresh, owners))
        {
            var powers = magicServices.GetRequiredService<ICareerMagicTransactions>().Read(owners.Capture(), id);
            Require(powers is not null && powers.IsAdept == (talent == "Adept")
                && (talent == "Adept" ? powers.RemainingPowerPoints == 1 && powers.Choices.Count > 0
                    : powers.Choices.Count == 0 && powers.Blockers.Contains("power_requires_career_adept")),
                "Current power authority inferred an adept from innate MAG or lost the actual Adept: " + talent);
        }
        var spell = ReadPixieSpellQuote9115(saved, resolver, queries);
        Console.WriteLine("PIXIE10679_SPELL_QUOTE " + JsonSerializer.Serialize(spell));
        if (talent == "Magician" && spell is null) DiagnosePixieConsumers10679(saved, resolver, queries);
        Require(talent == "Magician" ? spell is { EffectiveAttribute: 1, AlreadyKnown: false } && spell.RuleKarmaCost > 0 : spell is null,
            "Current Heal quote must follow real Magician authority, not innate MAG: " + talent);
        if (talent == "Magician") VerifyPixieSpellAttributes10679(saved, resolver, queries);
        RequireSameRewardDocument(saved, Read());
        if (extendedChecks10679 && talent == "Mundane") VerifyPixieRefusals9115(saved, resolver, queries, Read);

        // Fund through the existing Career transaction, never by editing XML or
        // manufacturing an archive/receipt. Creation carryover need not buy MAG.
        VerifyPixieCheckpoint10679(saved, resolver);
        if (profilesOnly10679) return;
        var c = fresh.Coordinator;
        var income = (await c.PrepareCareerManualKarmaEditAsync())!;
        Require(income is not null, "Pixie Career award unavailable.");
        string? previousAwardState10679 = null;
        var awardClock10679 = System.Diagnostics.Stopwatch.StartNew();
        void ObserveAward10679(object? sender, EventArgs args)
        {
            var observed = fresh.Presenter.State;
            string facts = JsonSerializer.Serialize(new
            {
                workspaceSame = observed.WorkspaceId == id, observed.ContentRevision, observed.SavedRevision,
                hasProfile = observed.Profile is not null, hasOwner = observed.DisplayOwnerContext is not null,
                observed.IsBusy, observed.IsDirty, hasError = observed.Error is not null,
                hasConflict = observed.ConflictState is not null, observed.Notice, observed.Error
            });
            if (facts == previousAwardState10679) return;
            previousAwardState10679 = facts;
            Console.WriteLine("PIXIE10679_AWARD_STATE " + awardClock10679.ElapsedMilliseconds + " " + facts);
        }
        fresh.Presenter.StateChanged += ObserveAward10679;
        await c.ApplyCareerManualKarmaEditAsync(new CareerManualKarmaEditRequest(income.WorkspaceId, income.ContentRevision,
            income.Karma, CharacterCareerManualKarmaAction.Gain, 100, "Pixie regression Career award",
            new DateTime(2026, 11, 20, 12, 0, 0), false, false, false));
        fresh.Presenter.StateChanged -= ObserveAward10679;
        Require(c.State.Error is null && !c.State.IsDirty, "Career award failed: " + c.State.Error);
        var funded = Read();
        Console.WriteLine("PIXIE_CAREER_AWARD9334 " + JsonSerializer.Serialize(new
        {
            revisionAdvancedOnce = funded.ContentRevision == saved.ContentRevision + 1,
            checkpointMatches = funded.SavedRevision == funded.ContentRevision,
            karmaGainExact = decimal.Parse(XElement.Parse(funded.Document.Content).Element("karma")!.Value, CultureInfo.InvariantCulture)
                == decimal.Parse(XElement.Parse(saved.Document.Content).Element("karma")!.Value, CultureInfo.InvariantCulture) + 100,
            currentWorkspaceSame = c.State.WorkspaceId == id,
            stateHasProfile = c.State.Profile is not null,
            stateHasError = c.State.Error is not null,
            stateIsDirty = c.State.IsDirty,
            stateHasConflict = c.State.ConflictState is not null
        }));
        Require(funded.ContentRevision == saved.ContentRevision + 1 && funded.SavedRevision == funded.ContentRevision
            && decimal.Parse(XElement.Parse(funded.Document.Content).Element("karma")!.Value, CultureInfo.InvariantCulture)
                == decimal.Parse(XElement.Parse(saved.Document.Content).Element("karma")!.Value, CultureInfo.InvariantCulture) + 100,
            "Career award did not persist the exact debit-free gain.");
        if (extendedChecks10679) VerifyPixieSavedAuthority9150(contentRoot, fresh, owners, funded, talent);
        var editor = (await c.PrepareCareerAttributeAdvanceAsync())!;
        Require(editor is not null, "Current Pixie attribute editor unavailable: " + talent);
        Console.WriteLine("PIXIE10679_FUNDED_ATTRIBUTES " + JsonSerializer.Serialize(editor.Attributes));
        var mag = editor.Attributes.Single(row => row.Identity.Abbreviation == "MAG");
        Require(mag.EffectiveValue == 1 && mag.NaturalMaximum == 6 && mag.KarmaPoints == 0 && mag.KarmaCost == 10 && mag.CanAdvance,
            "Current MAG quote lost innate 1 or charged it as a purchase: " + talent);
        var request = new CareerAttributeAdvanceRequest(editor.WorkspaceId, editor.ContentRevision, mag,
            mag.LogicalRevision, mag.SourceRevision, mag.RuleDigest, true, Guid.NewGuid(), new DateTime(2026, 11, 20, 12, 1, 0));
        if (extendedChecks10679 && talent == "Mundane") await VerifyPixieCareerSourceDrift9115(contentRoot, fresh, id, request);
        bool magApplied10679 = await c.ApplyCareerAttributeAdvanceAsync(request);
        Console.WriteLine("PIXIE10679_MAG_RESULT " + JsonSerializer.Serialize(new {
            applied = magApplied10679, c.State.ContentRevision, c.State.SavedRevision,
            c.State.IsDirty, c.State.Error, c.State.Notice, c.State.ConflictState,
            owner = c.State.DisplayOwnerContext is not null, storedRevision = Read().ContentRevision,
            storedCheckpoint = Read().SavedRevision, storedKarma = XElement.Parse(Read().Document.Content).Element("karma")?.Value }));
        Require(magApplied10679, "Career MAG confirmation did not save: " + c.State.Error);
        var advanced = Read();
        Require(advanced.ContentRevision == funded.ContentRevision + 1 && advanced.SavedRevision == advanced.ContentRevision
            && decimal.Parse(XElement.Parse(advanced.Document.Content).Element("karma")!.Value, CultureInfo.InvariantCulture) == mag.AvailableKarma - 10
            && XNode.DeepEquals(XElement.Parse(funded.Document.Content).Element("improvements"), XElement.Parse(advanced.Document.Content).Element("improvements")),
            "MAG advance changed racial grants, charged the wrong amount or failed to checkpoint.");
        await fresh.Presenter.LoadAsync(id, default);
        var reopened = (await c.PrepareCareerAttributeAdvanceAsync())!;
        Console.WriteLine("PIXIE10679_ADVANCED_ATTRIBUTES " + JsonSerializer.Serialize(reopened.Attributes));
        var paid = reopened.Attributes.Single(row => row.Identity.Abbreviation == "MAG");
        Require(paid.EffectiveValue == 2 && paid.KarmaPoints == 1
            && reopened.RecoverableReceipts.Any(row => row.ExpenseId == request.ExpenseId)
            && ReadPixieSheet10679(Read(), resolver, queries).Attributes.Single(row => row.Name == "MAG").Total == 2
            && ReadPixieMagic9115(Read(), resolver) is { IsSupported: true, Magic: 2, MagicMaximum: 6 },
            "Saved current MAG/receipt/sheet failed to reopen: " + talent);
        bool replayed = false;
        try { replayed = await c.ApplyCareerAttributeAdvanceAsync(request); } catch (InvalidOperationException) { }
        Require(!replayed, "Stale MAG request wrote twice.");
        RequireSameRewardDocument(advanced, Read());
        await fresh.Presenter.LoadAsync(id, default);
        if (talent == "Mundane") await VerifyPixieUneducatedCareer9115(fresh, id);
        Require(owners.ActiveLeases == 0, "Pixie Career fixture retained an owner lease.");
    }

    private static void VerifyLifeModuleCurrentProfile9323(string contentRoot, string stateDirectory,
        WorkspaceStoredDocument saved, ICharacterSourceDataResolver resolver, ICharacterFileQueries queries)
    {
        string file = Path.Combine(contentRoot, "data", "settings-native-sr5.xml");
        byte[] original = File.ReadAllBytes(file);
        foreach (string change in new[] { "unknown-field", "duplicate-field", "invalid-magic-cost",
            "unsupported-mechanic", "invalid-career-cap", "duplicate-career-cap",
            "unadopted-magic-cost", "unadopted-dice-cap", "unadopted-career-cap" })
        {
            try
            {
                var xml = XDocument.Load(file);
                var profile = xml.Descendants("setting").Single(row =>
                    row.Element("buildmethod")?.Value == CharacterCreationBuildMethods.LifeModules);
                switch (change)
                {
                    case "unknown-field": profile.Add(new XElement("unknownProfileRule9323", "1")); break;
                    case "duplicate-field": profile.Add(new XElement(profile.Element("dicepenaltysustaining")!)); break;
                    case "invalid-magic-cost": profile.Element("karmacost")!.SetElementValue("karmaspell", "-1"); break;
                    case "unsupported-mechanic": profile.SetElementValue("morelethalgameplay", "True"); break;
                    case "invalid-career-cap": profile.SetElementValue("maxskillrating", "-1"); break;
                    case "duplicate-career-cap": profile.Add(new XElement("maxskillrating", "12"), new XElement("maxskillrating", "12")); break;
                    case "unadopted-magic-cost": profile.Element("karmacost")!.SetElementValue("karmaspell", "6"); break;
                    case "unadopted-dice-cap": profile.SetElementValue("maxinitiativedice", "6"); break;
                    case "unadopted-career-cap": profile.SetElementValue("maxskillrating", "13"); break;
                }
                xml.Save(file);
                // This edits live files beneath an already finalized character. Even
                // valid changed values must not rewrite its historical module binding.
                // Successful amendment adoption is a separate persisted transaction.
                Require(!PixieCurrentProfile9115(saved, resolver, queries),
                    "Current Life Modules profile accepted unsupported or unadopted source drift: " + change);
                RequireSameRewardDocument(saved, new FileWorkspaceStore(stateDirectory).Get(saved.Id).Value!);
            }
            finally { File.WriteAllBytes(file, original); }
            Require(File.ReadAllBytes(file).SequenceEqual(original)
                && PixieCurrentProfile9115(saved, resolver, queries),
                "Exact profile restoration failed after " + change);
            Console.WriteLine("LIFE_PROFILE9323 " + JsonSerializer.Serialize(new
                { scenario = change, accepted = false, restored = true }));
        }
    }

    private static async Task VerifyPixieCareerSourceDrift9115(string contentRoot, NativeRewardRuntime runtime,
        CharacterWorkspaceId id, CareerAttributeAdvanceRequest request)
    {
        WorkspaceStoredDocument Read() => new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
        var before = Read();
        var resolver = runtime.Services.GetRequiredService<ICharacterSourceDataResolver>();
        var queries = runtime.Services.GetRequiredService<ICharacterFileQueries>();
        foreach (string mutation in new[] { "power-changed", "power-missing", "HS-disabled" })
        {
            string file = Path.Combine(contentRoot, "data", mutation == "HS-disabled" ? "settings-native-sr5.xml" : "critterpowers.xml");
            byte[] bytes = File.ReadAllBytes(file);
            try
            {
                if (mutation == "power-missing") File.Delete(file);
                else
                {
                    var xml = XDocument.Load(file);
                    if (mutation == "power-changed") xml.Descendants("power").First(row => row.Element("name")?.Value == "Vanishing")
                        .SetElementValue("page", "999");
                    else xml.Descendants("setting").Single(row => row.Element("buildmethod")?.Value == CharacterCreationBuildMethods.LifeModules)
                        .Element("books")!.Elements("book").Where(row => row.Value == "HS").Remove();
                    xml.Save(file);
                }
                Require(!PixieCurrentProfile9115(before, resolver, queries)
                    && ReadPixieSheet10679(before, resolver, queries).UnavailableReason is not null,
                    "Fresh Career/sheet accepted stale or missing Pixie source: " + mutation);
                bool wrote = false;
                try { wrote = await runtime.Coordinator.ApplyCareerAttributeAdvanceAsync(request); }
                catch (InvalidOperationException) { }
                Require(!wrote, "Retained Career MAG quote wrote across source drift: " + mutation);
                RequireSameRewardDocument(before, Read());
            }
            finally { File.WriteAllBytes(file, bytes); }
            Require(File.ReadAllBytes(file).SequenceEqual(bytes), "Failed exact source restoration: " + mutation);
            await runtime.Presenter.LoadAsync(id, default);
            Require(PixieCurrentProfile9115(Read(), resolver, queries)
                && ReadPixieSheet10679(Read(), resolver, queries).UnavailableReason is null
                && (await runtime.Coordinator.PrepareCareerAttributeAdvanceAsync())!.Attributes.Any(row => row.Identity.Abbreviation == "MAG" && row.CanAdvance),
                "Restored exact sources did not restore current Career: " + mutation);
            RequireSameRewardDocument(before, Read());
        }
    }

    private static async Task VerifyPixieUneducatedCareer9115(NativeRewardRuntime runtime, CharacterWorkspaceId id)
    {
        WorkspaceStoredDocument Read() => new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
        var before = Read();
        var resolver = runtime.Services.GetRequiredService<ICharacterSourceDataResolver>();
        var queries = runtime.Services.GetRequiredService<ICharacterFileQueries>();
        VerifyPixieQualitySource10679(before.Document.Content, resolver);
        var sheetBefore = ReadPixieSheet10679(before, resolver, queries);
        var costsBefore = (await runtime.Coordinator.PrepareCareerActiveSkillAdvanceAsync())!;
        var skillContext = resolver.TryCreateContext(before.Document.Content)!;
        Console.WriteLine("PIXIE10679_UNEDUCATED_QUOTES " + JsonSerializer.Serialize(costsBefore.Skills
            .Where(row => skillContext.TryResolveActiveSkillSource(row.Identity.SourceSkillId.ToString("D"), out var source)
                && source.SkillCategory == "Technical Active")
            .Select(row => new { row.Name, row.TotalBaseRating, row.KarmaCost, row.CanAdvance,
                Sheet = sheetBefore.Skills.Where(skill => skill.Name == row.Name).Select(skill => new {
                    skill.LearnedRating, skill.DicePool, skill.UnavailableReason }) })));
        Console.WriteLine("PIXIE10679_UNEDUCATED_EFFECTS " + JsonSerializer.Serialize(sheetBefore.RuleModifiers));
        var costBefore = costsBefore.Skills.First(row => row.TotalBaseRating == 0
            && skillContext.TryResolveActiveSkillSource(row.Identity.SourceSkillId.ToString("D"), out var source)
            && source.SkillCategory == "Technical Active"
            && bool.TryParse(XElement.Parse(source.RawSourceXml).Element("default")?.Value, out bool canDefault) && canDefault
            && sheetBefore.Skills.Any(skill => skill.Name == row.Name && skill.LearnedRating == 0 && skill.DicePool is null
                && skill.UnavailableReason == "The source-owned quality blocks defaulting in this skill category."));
        var technical = sheetBefore.Skills.Single(row => row.Name == costBefore.Name);
        Require(costBefore.KarmaCost == 4 && costBefore.CanAdvance, "Uneducated did not double current first-rank skill cost.");
        var presenter = new RunnerSessionSr5CareerQualityPresenter(runtime.Coordinator);
        var editor = (await presenter.LoadAsync(default))!;
        Require(editor is not null, "Current Pixie quality authority unavailable for Uneducated buy-off.");
        var quote = editor.Quotes.Single(row => row.Definition.Name == "Uneducated" && row.Operation == CharacterCareerQualityOperation.RemoveLevel);
        Require(quote.CanApply && quote.RuleKarmaCost == 16 && quote.CharacterKarmaDelta == -16,
            "Source-bound Uneducated buy-off quote must debit 16 Karma.");
        Require(!CharacterCareerQualityRules.TryCalculateOrdinaryCurrentPrice(CharacterCareerQualityOperation.RemoveLevel,
            quote.Definition with { Type = CharacterCareerQualityType.LifeModule }, new(1, false, false), 1, out _, out _),
            "Native module rows must not become purchasable/removable quality definitions.");
        var review = await presenter.ReviewAsync(CareerQualityWorkflow.CreateDraft(editor, quote), default);
        RequireSameRewardDocument(before, Read());
        var confirmation = await presenter.ConfirmAndRefreshAsync(review, Guid.NewGuid(), new DateTime(2026, 11, 20, 12, 2, 0), default);
        var removed = Read();
        Require(removed.ContentRevision == before.ContentRevision + 1 && removed.SavedRevision == removed.ContentRevision
            && CharacterCareerQualityTransaction.IsValidHistory(removed)
            && decimal.Parse(XElement.Parse(removed.Document.Content).Element("karma")!.Value, CultureInfo.InvariantCulture)
                == decimal.Parse(XElement.Parse(before.Document.Content).Element("karma")!.Value, CultureInfo.InvariantCulture) - 16
            && !XElement.Parse(removed.Document.Content).Element("qualities")!.Elements().Any(row => row.Element("name")?.Value == "Uneducated"),
            "Authoritative buy-off did not persist removal/history.");
        var priorModules = XElement.Parse(before.Document.Content).Element("qualities")!.Elements("quality")
            .Where(row => row.Element("qualitysource")?.Value == "LifeModule").Select(row => row.ToString(SaveOptions.DisableFormatting));
        var retainedModules = XElement.Parse(removed.Document.Content).Element("qualities")!.Elements("quality")
            .Where(row => row.Element("qualitysource")?.Value == "LifeModule").Select(row => row.ToString(SaveOptions.DisableFormatting));
        Require(priorModules.SequenceEqual(retainedModules), "Uneducated buy-off must preserve every native module row exactly.");
        await runtime.Presenter.LoadAsync(id, default);
        var after = ReadPixieSheet10679(Read(), resolver, queries);
        var released = after.Skills.Single(row => row.Guid == technical.Guid);
        var costsAfter = (await runtime.Coordinator.PrepareCareerActiveSkillAdvanceAsync())!;
        Console.WriteLine("PIXIE10679_BUYOFF_SHEET " + JsonSerializer.Serialize(new {
            available = after.UnavailableReason is null, defenseAvailable = after.DefenseUnavailableReason is null,
            modifiersAbsent = after.RuleModifiers is null, modifierCount = after.RuleModifiers?.Count ?? 0,
            savedRevision = Read().SavedRevision, contentRevision = Read().ContentRevision }));
        Require(after.UnavailableReason is null && after.DefenseUnavailableReason is null
            && !(after.RuleModifiers ?? []).Any(row => row.Kind == CharacterSheetRuleModifierKind.SkillCategoryDefaultBlocked)
            && after.OtherPoolsAndModifiers.GetValueOrDefault("NotorietyModifier") == 0
            && released.LearnedRating == 0 && released.UnavailableReason is null && released.DicePool is not null
            && costsAfter.Skills.Single(row => row.Identity == costBefore.Identity).KarmaCost == 2,
            "Reopened buy-off did not release defaulting, notoriety and actual current skill cost.");
        var reopened = new RunnerSessionSr5CareerQualityPresenter(runtime.Coordinator);
        var current = (await reopened.LoadAsync(default))!;
        Require(current.RecoverableReceipts.Any(row => row.TransactionId == confirmation.Receipt.TransactionId), "Buy-off receipt did not reopen.");
        RequireSameRewardDocument(removed, Read());
        var correction = await reopened.CorrectAndRefreshAsync(new CareerQualityCorrectionRequest(current.WorkspaceId, current.OwnerId,
            current.WorkspaceRevision, current.SavedRevision, current.RulesetId, confirmation.Receipt, confirmation.Receipt.ReceiptDigest,
            true, Guid.NewGuid(), "Regression correction of Uneducated buy-off"), default);
        await runtime.Presenter.LoadAsync(id, default);
        var restored = Read();
        var restoredXml = XElement.Parse(restored.Document.Content);
        var originalXml = XElement.Parse(before.Document.Content);
        Require(restored.ContentRevision == removed.ContentRevision + 1 && restored.SavedRevision == restored.ContentRevision
            && CharacterCareerQualityTransaction.IsValidHistory(restored)
            && restored.Document.AuxiliaryState.CharacterCareerQualityCorrections!.Any(row => row.Correction.CorrectionId == correction.Correction.CorrectionId)
            && restoredXml.Element("karma")!.Value == originalXml.Element("karma")!.Value
            && XNode.DeepEquals(restoredXml.Element("qualities"), originalXml.Element("qualities"))
            && XNode.DeepEquals(restoredXml.Element("improvements"), originalXml.Element("improvements")),
            "Authoritative correction failed to restore the exact racial owner/effects and Karma.");
        var corrected = ReadPixieSheet10679(restored, resolver, queries);
        Require(corrected.UnavailableReason is null && corrected.OtherPoolsAndModifiers["NotorietyModifier"] == 1
            && corrected.RuleModifiers!.Count(row => row.Kind == CharacterSheetRuleModifierKind.SkillCategoryDefaultBlocked) == 3
            && corrected.Skills.Single(row => row.Guid == technical.Guid) is { LearnedRating: 0, DicePool: null } blocked
            && blocked.UnavailableReason == technical.UnavailableReason
            && (await runtime.Coordinator.PrepareCareerActiveSkillAdvanceAsync())!.Skills.Single(row => row.Identity == costBefore.Identity).KarmaCost == 4,
            "Correction did not restore current defaulting/notoriety/skill prices.");
        Require(PixieCurrentProfile9115(restored, resolver, runtime.Services.GetRequiredService<ICharacterFileQueries>()),
            "Corrected Uneducated history lost current Career authority.");
        RequireSameRewardDocument(restored, Read());
    }


    private static void VerifyPixieSpellAttributes10679(WorkspaceStoredDocument saved,
        ICharacterSourceDataResolver resolver, ICharacterFileQueries queries)
    {
        bool Quotes(XElement graph) => PixieNativeMagicQuote9150(PixieObservation9150(saved, graph),
            resolver, queries, CharacterCurrentRuleDomain.Spells, "Heal");
        var original = XElement.Parse(saved.Document.Content);
        Require(Quotes(original), "Magician spell positive control must retain current source authority.");
        var portableAliases = new XElement(original);
        portableAliases.SetElementValue("metatypeguid", CharacterCreationLifeModulePixie9115.SourceId);
        portableAliases.SetElementValue("metavariantguid", Guid.Empty.ToString("D"));
        Require(Quotes(portableAliases), "Compatible native metatype/variant aliases must retain current spell authority.");
        portableAliases.SetElementValue("metatypeguid", Guid.NewGuid().ToString("D"));
        Require(!Quotes(portableAliases), "Foreign saved metatype alias must not retain current spell authority.");
        foreach (string kind in new[] { "range", "duplicate-attribute", "module-effect", "unreceipted-quality-removal" })
        {
            var graph = new XElement(original);
            var logic = graph.Element("attributes")!.Elements().Single(row => row.Element("name")?.Value == "LOG");
            if (kind == "range") logic.SetElementValue("metatypemax", "99");
            if (kind == "duplicate-attribute") logic.AddAfterSelf(new XElement(logic));
            if (kind == "module-effect") graph.Element("improvements")!.Elements()
                .First(row => row.Element("improvementttype")?.Value == "Attributelevel").SetElementValue("val", "99");
            if (kind == "unreceipted-quality-removal") graph.Element("qualities")!.Elements()
                .Single(row => row.Element("name")?.Value == "Uneducated").Remove();
            Require(!Quotes(graph), "Current Pixie spell attribute/source guard admitted " + kind);
        }
        Console.WriteLine("PASS Pixie10679 spell authority; rejects changed ranges, duplicate attributes, forged module effects and unreceipted Uneducated removal.");
    }

    internal static async Task RunPixieQualitySourceProbe10679Async(string contentRoot, string observation)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true);
        using var json = JsonDocument.Parse(File.ReadAllText(observation));
        string xml = json.RootElement.GetProperty("Document").GetProperty("Content").GetString()!;
        VerifyPixieQualitySource10679(xml, runtime.Services.GetRequiredService<ICharacterSourceDataResolver>());
    }

    private static void VerifyPixieQualitySource10679(string xml, ICharacterSourceDataResolver resolver)
    {
        var root = XElement.Parse(xml);
        var actual = root.Element("qualities")!.Elements("quality").Single(row => row.Element("name")?.Value == "Uneducated");
        var identity = new CharacterCareerQualityIdentity(Guid.Parse(actual.Element("guid")!.Value), Guid.Parse(actual.Element("sourceid")!.Value));
        var context = resolver.TryCreateContext(xml)!;
        Require(context.TryResolveCareerQualitySource(identity.SourceId, out var source) && source is not null, "Real Uneducated source unavailable.");
        Require(!CharacterCreationLegacySourceProjector.IsQualitySourceProjectable(source!.RawSourceXml),
            "Career support must not widen Creation's selectable-quality filter.");
        var graph = typeof(CharacterCareerQualityTransaction).Assembly.GetType("Chummer.Application.Characters.CharacterCareerQualityGraph")!;
        var project = graph.GetMethod("TryProject", BindingFlags.NonPublic | BindingFlags.Static)!;
        object?[] args = [xml, source, identity, CharacterCareerQualityOperation.RemoveLevel, null, null, false];
        bool projected = (bool)project.Invoke(null, args)!;
        if (!projected)
        {
            object?[] build = [source.RawSourceXml, identity.SourceId, identity.InternalId, null, false, null, null, null, false];
            bool built = (bool)typeof(CharacterCreationLegacySourceProjector).GetMethod("TryBuildCareerQualityInstance",
                BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, build)!;
            var expected = build[6] as XElement;
            var differences = expected?.Elements().Where(node => node.Name.LocalName is not
                ("guid" or "notes" or "notesColor" or "print" or "qualitysource" or "contributetolimit"))
                .Where(node => !XNode.DeepEquals(actual.Element(node.Name), node))
                .Select(node => new { Field = node.Name.ToString(), Actual = actual.Element(node.Name)?.Value, Expected = node.Value }).ToArray();
            var owned = root.Element("improvements")!.Elements().Where(row => row.Element("sourcename")?.Value == identity.InternalId.ToString("D")).ToArray();
            bool? effectsMatch = built ? (bool)graph.GetMethod("SameEffects", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object?[] { owned, build[7] })! : null;
            Console.WriteLine("PIXIE10679_QUALITY_GRAPH " + JsonSerializer.Serialize(new { built, differences, effectsMatch,
                ActualEffects = owned.Length, ExpectedEffects = (build[7] as XElement[])?.Length }));
            if (built && effectsMatch != true)
                Console.WriteLine("PIXIE10679_QUALITY_EFFECT_DIFF " + JsonSerializer.Serialize(new {
                    Actual = owned.Select(row => row.ToString(SaveOptions.DisableFormatting)),
                    Expected = ((XElement[])build[7]!).Select(row => row.ToString(SaveOptions.DisableFormatting)) }));
        }
        Require(projected, "Career graph must retain the real source-owned Uneducated buy-off.");
        var definition = (CharacterCareerQualityDefinition)args[5]!.GetType().GetProperty("Definition")!.GetValue(args[5])!;
        Require(context.TryResolveCareerQualitySettings(out var settings, out _)
            && CharacterCareerQualityRules.TryCalculateOrdinaryCurrentPrice(CharacterCareerQualityOperation.RemoveLevel,
                definition, settings, 1, out int cost, out int delta) && cost == 16 && delta == -16,
            "Source-owned Uneducated price must be 16 Karma, with an exact negative delta.");
        Require(!CharacterCareerQualityRules.TryCalculateOrdinaryCurrentPrice(CharacterCareerQualityOperation.RemoveLevel,
            definition with { Type = CharacterCareerQualityType.LifeModule }, settings, 1, out _, out _),
            "Native modules must remain outside ordinary quality pricing.");
        foreach (string mutation in new[] { "unknown-source-effect", "duplicate-defaulting", "owned-effect-change", "empty-cdata", "scalar-space" })
        {
            var changedSource = XElement.Parse(source.RawSourceXml);
            var changedGraph = XElement.Parse(xml);
            if (mutation == "unknown-source-effect") changedSource.Element("bonus")!.Add(new XElement("unknown10679", "1"));
            if (mutation == "duplicate-defaulting") changedSource.Element("bonus")!.Add(new XElement(changedSource.Element("bonus")!.Element("blockskillcategorydefaulting")!));
            if (mutation == "owned-effect-change") changedGraph.Element("improvements")!.Elements()
                .Single(row => row.Element("sourcename")?.Value == identity.InternalId.ToString("D")
                    && row.Element("improvementttype")?.Value == "Notoriety").SetElementValue("val", "2");
            if (mutation is "empty-cdata" or "scalar-space")
            {
                var target = changedGraph.Element("improvements")!.Elements()
                    .First(row => row.Element("sourcename")?.Value == identity.InternalId.ToString("D")).Element("target")!;
                target.RemoveNodes();
                if (mutation == "empty-cdata") target.Add(new XCData(""));
                else target.Value = " ";
            }
            object?[] invalid = [changedGraph.ToString(SaveOptions.DisableFormatting),
                source with { RawSourceXml = changedSource.ToString(SaveOptions.DisableFormatting) },
                identity, CharacterCareerQualityOperation.RemoveLevel, null, null, false];
            Require(!(bool)project.Invoke(null, invalid)!, "Career source/owner compiler admitted " + mutation);
        }
        Console.WriteLine("PASS Pixie10679 source-owned Uneducated graph/16-Karma debit; Creation filter unchanged; malformed source/owner effects and module pricing refused.");
    }

    private static void DiagnosePixieConsumers10679(WorkspaceStoredDocument saved,
        ICharacterSourceDataResolver resolver, ICharacterFileQueries queries)
    {
        using var scope = (resolver as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
        var captures = (ICharacterCreationRuleSourceCapture)(scope ?? resolver);
        Require(captures.TryCaptureChummer5aRuleSources(saved.Document.Content, out var capture, out _) && capture is not null, "Probe capture");
        var current = CharacterCurrentRuleEnvironmentAdmission.CreateCurrentEnvironmentContext(saved, capture!, queries)!;
        var resolution = capture!.CreateCurrentEnvironmentResolution(current.SemanticsProfile, current.SemanticsFingerprint)!;
        var context = resolution.Resolver.TryCreateContext(saved.Document.Content)!;
        bool qualitySettings = context.TryResolveCareerQualitySettings(out _, out _);
        bool qualityMetatype = context.TryResolveCareerQualityMetatype(out _, out _);
        bool qualityCatalog = context.TryResolveCareerQualityCatalog(out var qualities);
        object?[] authorityArgs = [context, saved.Document.Content, null, null, null, null, null, null, null];
        bool qualityAuthority = (bool)typeof(OwnerManagedCareerQualityAuthorityResolver)
            .GetMethod("TryReadAuthority", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, authorityArgs)!;
        var graph = typeof(CharacterCareerQualityTransaction).Assembly.GetType("Chummer.Application.Characters.CharacterCareerQualityGraph")!;
        bool qualityIdentities = (bool)graph.GetMethod("TryReadIdentities", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object?[] { saved.Document.Content, null })!;
        var catalog = resolution.ValidateCurrentRuleCatalog(current, CharacterCurrentRuleDomain.Spells)!;
        var execution = resolution.ExecuteCurrentRuleDomain(current, catalog);
        var direct = CharacterCurrentRuleEnvironmentConsumers.ExecuteTalentsLoadout(current, catalog, context);
        Console.WriteLine("PIXIE10679_CONSUMERS " + JsonSerializer.Serialize(new { qualitySettings, qualityMetatype,
            qualityCatalog, QualityCount = qualities.Count, qualityAuthority, qualityIdentities,
            SpellCatalog = catalog.IsComplete, SpellExecution = execution?.IsComplete,
            SpellBlockers = execution?.Blockers, DirectSpellComplete = direct?.IsComplete, DirectSpellBlockers = direct?.Blockers }));
    }

    internal static async Task RunLifeModulePixieRoute10679Async(string contentRoot, string talent, bool profilesOnly10679 = false)
    {
        Require(talent is "Mundane" or "Adept" or "Magician", "Choose an exact supported Pixie talent.");
        string isolated = CopyRacialContent8590(contentRoot);
        try
        {
            await RunLifeModuleMetatypeCoverageAsync(isolated, caseFilter: "Pixie", pixieTalent9115: talent,
                pixieCareer9115: true, pixieExtendedChecks10679: false, pixieProfilesOnly10679: profilesOnly10679);
        }
        finally { Directory.Delete(isolated, recursive: true); }
        Console.WriteLine((profilesOnly10679 ? "PASS focused Pixie10679 selected-profile refusals/restoration: " : "PASS focused Pixie10679 creation/Career award/MAG debit/reopen: ") + talent
            + "; extended source/owner mutation matrix and native device acceptance are separate.");
    }
    private static object DiagnoseLifeModulePixieProjection9226(ICharacterSourceDataContext context,
        CharacterCreationMetatypeCatalogAuthority catalog)
    {
        // Failure-only: inspect this resolver's exact snapshot and projection path.
        // Do not infer the effective input from a separate stock-file parse.
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        var type = context.GetType();
        var inputs = type.GetField("_sourceInputs", instance)!.GetValue(context)!;
        string? buildMethod = (string?)type.GetField("_buildMethod", instance)!.GetValue(context);
        string? schema = (string?)inputs.GetType().GetProperty("CreationSourceExecutionSchema", instance)!.GetValue(inputs);
        using var scope = (IDisposable)inputs.GetType().GetMethod("Enter", instance)!.Invoke(inputs, null)!;
        object?[] loadArgs = [type.GetField("_catalog", instance)!.GetValue(context), "metatypes.xml", null];
        bool loaded = (bool)typeof(FileSystemCharacterSourceDataResolver)
            .GetMethod("TryLoadEffectiveDocument", statics)!.Invoke(null, loadArgs)!;
        object?[] documentArgs = ["metatypes.xml", new[] { ("metatypes", "metatype") }, loadArgs[2]];
        bool documentProjected = loaded && (bool)type.GetMethod("TryProjectCurrentSourceDocument", instance)!
            .Invoke(context, documentArgs)!;
        var document = documentArgs[2] as XDocument;
        var rows = documentProjected ? document?.Root?.Elements("metatypes").Elements("metatype")
            .Where(row => row.Element("id")?.Value == CharacterCreationLifeModulePixie9115.SourceId
                || row.Element("name")?.Value == "Pixie").ToArray() ?? [] : [];
        object?[] shapeArgs = [rows.Length == 1 ? rows[0] : null, catalog.SourceContext, schema, null];
        bool? shapeRecognized = rows.Length == 1 ? (bool)typeof(FileSystemCharacterSourceDataResolver).Assembly
            .GetType("Chummer.Infrastructure.Xml.CharacterCreationMetatypeCatalogProjector")!
            .GetMethod("TryProjectPixie9115", statics)!.Invoke(null, shapeArgs)! : null;
        var reprojected = documentProjected ? (CharacterCreationMetatypeCatalogAuthority)type
            .GetMethod("ProjectLifeModulePixieCatalog9115", instance)!.Invoke(context, [document, catalog])! : null;
        object? Summary(CharacterCreationMetatypeOptionProjection? option) => option is null ? null : new
        {
            option.OptionId, option.Label, option.IsEnabled, Blockers = option.Blockers.Take(8),
            option.MetatypeIdentity, option.BaseBonuses,
            GrantedQualityCount = option.GrantedQualities.Count,
            GrantedQualities = option.GrantedQualities.Take(3).Select(row => new { row.Name, row.Polarity, row.Removable9115 }),
            PowerCount = option.CritterPowers9115?.Count
        };
        return new
        {
            BuildMethod = buildMethod, IsLifeModules = buildMethod == CharacterCreationBuildMethods.LifeModules,
            UsesCurrentCatalogSemantics = type.GetProperty("UsesCurrentCatalogSemantics", instance)!.GetValue(context),
            SourceExecutionSchema = schema, catalog.IsAuthoritative,
            catalog.SourceContext.MetatypeKarmaMultiplier, catalog.SourceContext.MinimumInitiativeDiceFallback,
            DocumentLoaded = loaded, DocumentProjected = documentProjected, PixieSourceRowCount = rows.Length,
            SourceRows = rows.Take(2).Select(row => new
            {
                Id = row.Element("id")?.Value, Name = row.Element("name")?.Value, row.HasAttributes,
                FieldCount = row.Elements().Count(), Fields = row.Elements().Take(64).Select(field => field.Name.ToString())
            }),
            SourceShapeRecognized = shapeRecognized,
            ShapeOption = Summary(shapeArgs[3] as CharacterCreationMetatypeOptionProjection),
            ReprojectedPixie = reprojected?.Options.Where(row => row.OptionId == CharacterCreationLifeModulePixie9115.SourceId
                || row.Label == "Pixie").Take(2).Select(row => Summary(row))
        };
    }

}
