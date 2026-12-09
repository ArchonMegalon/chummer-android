using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Workspaces;
using Chummer.Infrastructure.Xml;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    // Same real local fixture as 8589; this file has no substitute resolver or
    // generated metatype. Execution belongs to the root's serialized harness slot.
    // Optional new-only selection retains every four-variant assertion and negative
    // control below; the default still runs the complete prior8589 suite first.
    internal static async Task RunLifeModuleRacialGrants8590Async(string stockContentRoot, string? selection = null)
    {
        if (selection is not null and not "new-only" and not "drift-only")
            throw new ArgumentException("Expected optional selection 'new-only' or 'drift-only'; omit it for prior8589 plus the four new routes.", nameof(selection));
        if (selection == "drift-only")
        {
            Console.WriteLine("SCOPE racial8590 drift-only: Giant metatype and Fomorian quality; no four-variant journeys, prior8589 or native acceptance.");
            await TestRacialDrift8590(stockContentRoot, "Giant", false);
            await TestRacialDrift8590(stockContentRoot, "Fomorian", true);
            Console.WriteLine("PASS racial8590 drift-only: Giant metatype and Fomorian quality; stale quotes refused; store unchanged.");
            return;
        }
        bool newOnly = selection == "new-only";
        Console.WriteLine(newOnly
            ? "SCOPE PARTIAL racial8590 new-only: Giant/Fomorian/Hanuman/Menehune routes and their existing planner/current-source negatives; prior8589 journeys are not run; not all17 or native acceptance."
            : "SCOPE FULL racial8590 entry: unfiltered prior8589 suite, then Giant/Fomorian/Hanuman/Menehune and their existing negatives; not all17 or native acceptance.");
        if (!newOnly) await RunLifeModuleVariantCoverage8589Async(stockContentRoot);
        string isolated = CopyRacialContent8590(stockContentRoot);
        try { await RunRacialGroup8590(isolated); }
        finally { Directory.Delete(isolated, recursive: true); }
        await TestRacialDrift8590(stockContentRoot, "Giant", false);
        await TestRacialDrift8590(stockContentRoot, "Fomorian", true);
        Console.WriteLine(newOnly
            ? "PASS PARTIAL Life Modules automatic racial grants8590 new-only: Giant/Fomorian/Hanuman/Menehune routes and existing planner/current-source negatives; prior8589 was not run; not all17 or native acceptance."
            : "PASS Life Modules automatic racial grants8590: Giant/Fomorian/Hanuman/Menehune.");
    }

    private static string CopyRacialContent8590(string contentRoot)
    {
        string isolated = Directory.CreateTempSubdirectory("chummer-life-racial8590-").FullName;
        string data = Directory.CreateDirectory(Path.Combine(isolated, "data")).FullName;
        foreach (string path in Directory.EnumerateFiles(Path.Combine(contentRoot, "data"), "*.xml"))
            File.Copy(path, Path.Combine(data, Path.GetFileName(path)));
        // Native Life Modules settings require this exact two-file package.
        // Keep production package identity/hash validation and omit unrelated packs.
        string package = Directory.CreateDirectory(Path.Combine(isolated, "customdata",
            NativeSr5CreationProfiles.PackageDirectory)).FullName;
        foreach (string asset in new[] { "manifest.xml", "amend_lifestyles.xml" })
            File.Copy(Path.Combine(contentRoot, "customdata", NativeSr5CreationProfiles.PackageDirectory, asset),
                Path.Combine(package, asset));
        return isolated;
    }

    private static async Task RunRacialGroup8590(string contentRoot)
    {
        var stock = XDocument.Load(Path.Combine(contentRoot, "data", "metatypes.xml"));
        var prices = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (label, parentName, price) in new[] { ("Giant", "Troll", 90), ("Fomorian", "Troll", 100),
            ("Hanuman", "Dwarf", 100), ("Menehune", "Dwarf", 50) })
        {
            await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                productionCreationOverview: true, lifeModuleInputDrafts: true, linkedOwners: new ControlledLinkedOwner(),
                lifeCompletionDecorator: actual => actual);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.Coordinator.CreateRunnerAsync();
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Racial grants8590 " + label, default);
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", CharacterCreationBuildMethods.LifeModules, default);
            await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            int workspaceCount = store.List().Count;
            Require(runtime.Coordinator.State.WorkspaceId is not null
                && runtime.Coordinator.State.Error is null
                && runtime.Coordinator.State.ActiveDialog is null
                && runtime.Coordinator.State.Profile?.Created == false
                && workspaceCount == 1,
                "Racial-grants fixture did not create exactly one authoritative Life Modules runner: "
                    + JsonSerializer.Serialize(new { label,
                        runtime.Coordinator.State.Error, runtime.Coordinator.State.Notice,
                        dialog = runtime.Coordinator.State.ActiveDialog?.Id,
                        runtime.Coordinator.State.WorkspaceId, runtime.Coordinator.State.Profile, workspaceCount }));
            var id = runtime.Coordinator.State.WorkspaceId!.Value;
            var before = store.Get(id).Value!;
            string beforeBytes = JsonSerializer.Serialize(before);
            var foundation = runtime.Services.GetRequiredService<CharacterCreationFoundationService>();
            var loaded = foundation.Load(new(id));
            Require(loaded.Value is { AuthorityBlockers.Count: 0 }, "Foundation load blocked: " + string.Join(",", loaded.Blockers));
            var state = loaded.Value!;
            var resolver = runtime.Services.GetRequiredService<ICharacterSourceDataResolver>();
            var context = resolver.TryCreateContext(before.Document.Content)!;
            Require(context.TryResolveCreationMetatypeCatalog(out var catalog) && catalog.IsAuthoritative,
                "Current metatype catalog unavailable.");
            var option = catalog.MetavariantOptions!.Single(row => row.Label == label);
            var parent = stock.Root!.Element("metatypes")!.Elements("metatype").Single(row => row.Element("name")?.Value == parentName);
            var child = parent.Element("metavariants")!.Elements("metavariant").Single(row => row.Element("name")?.Value == label);
            var pair = new CharacterCreationMetatypeSelectionIdentity(parent.Element("id")!.Value, child.Element("id")!.Value);
            Require(option.IsEnabled && option.Blockers.Count == 0 && option.MetatypeIdentity == pair
                && option.BaseKarma == price && price == (int)child.Element("karma")!
                && option.KarmaCost == price * catalog.SourceContext.MetatypeKarmaMultiplier,
                "Source identity/price was substituted for " + label);
            Require(context.TryResolveCreationLifeModuleMetatypeSources(pair, out var sources)
                && sources.Count == option.GrantedQualities.Count, "Full grant sources unavailable: " + label);
            VerifyRacialSource8590(catalog, option, child, sources);
            VerifyRacialGuards8590(option, sources, catalog.SourceContext.AuthorityDigest);
            VerifyRacialTalentReverse8614(before.Document.Content, context, catalog, option, sources);
            var nation = state.NationalityOptions.Single(row => row.Name == "United Canadian American States");
            var choices = nation.Versions.Count == 0 ? new[] { new CharacterCreationFoundationSelection(nation.ModuleId, null) }
                : nation.Versions.Select(version => new CharacterCreationFoundationSelection(nation.ModuleId, version.VersionId)).ToArray();
            // Supply the required module-level choice from the current source, as in 8589.
            // Versions needing additional unanswered prompts remain blocked.
            var nationalityAnswers = nation.FollowUps.Where(prompt => prompt.IsRequired)
                .ToDictionary(prompt => prompt.PromptId,
                    prompt => prompt.Options.First(row => row.IsEnabled).SourceValue, StringComparer.Ordinal);
            var previewRequests = choices.Select(choice =>
                new CharacterCreationFoundationPreviewRequest(state.Binding, option.OptionId, choice, nationalityAnswers)
                { MetatypeIdentity = pair }).ToArray();
            var previewAttempts = previewRequests.Select(request => foundation.Preview(request)).ToArray();
            var preview = previewAttempts.Select(result => result.Value)
                .FirstOrDefault(row => row is { CanConfirm: true });
            Require(preview is not null, "No confirmable racial-grants Foundation preview for " + label + ": "
                + JsonSerializer.Serialize(previewAttempts.Select((result, index) => new
                {
                    Request = previewRequests[index], result.Outcome,
                    CanConfirm = result.Value?.CanConfirm, CanApply = result.Value?.CanApply,
                    result.Blockers, AuthorityBlockers = result.Value?.AuthorityBlockers
                })));
            Require(preview is not null && preview.RequestedMetatype == label && preview.MetatypeIdentity == pair
                && preview.LifeModuleBudgetAfter.Used - preview.LifeModuleBudgetBefore.Used == option.KarmaCost + preview.SelectionCost.Delta,
                "Exact source price/identity missing from preview: " + label);
            var selected = preview!;
            var foreign = pair with { ParentMetatypeOptionId = expectedHuman8582 };
            Require(!context.TryResolveCreationLifeModuleMetatypeSources(foreign, out _)
                && !context.TryResolveCreationLifeModuleMetatypeSources(option.OptionId, out _)
                && foundation.Preview(new(state.Binding, option.OptionId, selected.Selection, selected.FollowUpValues) { MetatypeIdentity = foreign }).Value is not { CanConfirm: true }
                && foundation.Confirm(new(selected.Binding, label, selected.Selection, selected.PreviewDigest, true,
                    selected.FollowUpValues) { MetatypeIdentity = foreign }).Value is null
                && JsonSerializer.Serialize(store.Get(id).Value!) == beforeBytes,
                "Foreign parent/child authority was accepted or changed the workspace.");
            var confirmed = foundation.Confirm(new(selected.Binding, label, selected.Selection,
                selected.PreviewDigest, true, selected.FollowUpValues) { MetatypeIdentity = pair });
            Require(confirmed.Value is not null, "Foundation confirm failed: " + label);
            var draft = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
            Require(draft.Document.Content == before.Document.Content
                && draft.ContentRevision == before.ContentRevision + 1
                && draft.Document.AuxiliaryState.CharacterCreationFoundationDraft?.MetatypeIdentity == pair
                && foundation.Load(new(id)).Value?.PendingDraft?.MetatypeIdentity == pair,
                "Source-bound draft did not survive a fresh-store reopen.");
            foreach (string moduleId in new[] { "924ccfd0-136c-4385-94fe-a8d7be2eb7ed", "f0393b9e-2698-4955-bd31-112b619ac7b8",
                         "5a2eee69-cedb-403e-9649-fdc9a1377374", "47bf63cf-9a2a-4008-b455-c8ab68add581" })
            {
                var journey = foundation.LoadJourney(new(id)).Value!;
                var module = journey.Options.Single(row => row.ModuleId == moduleId);
                var answers = module.FollowUps.ToDictionary(prompt => prompt.PromptId,
                    prompt => prompt.Options.FirstOrDefault(row => row.IsEnabled)?.SourceValue ?? "Renraku");
                var proposed = foundation.PreviewModule(new(journey.Binding, journey.DraftRevision,
                    journey.DraftDigest, new(moduleId, null), answers));
                Require(proposed.Value is { CanConfirm: true }, "Module setup blocked: " + string.Join(",", proposed.Blockers));
                Require(foundation.ConfirmModule(new(proposed.Value!.Request, proposed.Value.PreviewDigest, true)).Value is not null,
                    "Module setup did not persist.");
            }
            var last = foundation.LoadJourney(new(id)).Value!;
            var finish = new CharacterCreationLifeModuleFinishRequest(last.Binding, last.DraftRevision, last.DraftDigest);
            var finishPreview = foundation.PreviewFinishSelection(finish).Value!;
            Require(foundation.ConfirmFinishSelection(new(finish, finishPreview.PreviewDigest, true)).Value is not null,
                "Source-backed sequence did not finish.");
            await runtime.Presenter.LoadAsync(id, default);
            var session = new LifeModuleCompletionSession(runtime.Coordinator, new(runtime.StateDirectory));
            await session.OpenAsync(default, () => true);
            Require(session.Ready && session.Preview?.ModuleSequence is not null, "Life Modules completion unavailable.");
            session.Change(session.Input! with
            {
                QualityInstanceValues = session.Preview!.ModuleSequence!.QualityLevels.Where(row => row.InstancePrompt is not null)
                    .ToDictionary(row => row.InstancePrompt!.PromptId, _ => "Renraku"),
                TalentSelection = new("mundane"), AttributePurchases = []
            });
            await session.ReviewAsync(default, () => true);
            Require(session.Preview is { TalentWriteSummary: not null, SkillsCatalog: not null },
                label + " talent/skills preview blocked: " + string.Join(",", session.Blockers));
            var language = session.Preview!.SkillsCatalog!.KnowledgeSkills.First(row => row.CanBeNativeLanguage);
            var gymnastics = session.Preview.SkillsCatalog.ActiveSkills.Single(row => row.Name == "Gymnastics");
            var swimming = session.Preview.SkillsCatalog.ActiveSkills.Single(row => row.Name == "Swimming");
            session.Change(session.Input! with
            {
                SkillSelection = new([new(language.SourceSkillId, language.Kind, 0, IsNativeLanguage: true),
                    new(gymnastics.SourceSkillId, gymnastics.Kind, 1), new(swimming.SourceSkillId, swimming.Kind, 1)], []),
                KarmaResourceInvestment = 0, GearSelection = [], LifestyleSelection = [], ContactSelection = [],
                MagicSelection = new(null, null, [], [], []), StartingNuyenDiceTotal = 6
            });
            await session.ReviewAsync(default, () => true);
            Require(session.CanConfirm, label + " full finalization blocked: " + string.Join(",", session.Blockers));
            foreach (var quoted in session.Preview!.SkillsQuote!.Skills.Where(row => row.Name is "Gymnastics" or "Swimming"))
            {
                Require(quoted.Allocation.KarmaLevels == 1 && quoted.KarmaCost > 0,
                    "Racial dice changed purchased skill levels.");
                if (prices.TryGetValue(quoted.Name, out int previous)) Require(previous == quoted.KarmaCost,
                    "Racial pool bonus changed the same skill's purchase price.");
                else prices.Add(quoted.Name, quoted.KarmaCost);
            }
            var budget = session.Preview.FinalizationBudget!;
            var beforeFinish = store.Get(id).Value!;
            await session.ConfirmAsync(default, () => true);
            var finished = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
            var root = XElement.Parse(finished.Document.Content);
            Require(session.Receipt is { CharacterCreated: true } && finished.ContentRevision == beforeFinish.ContentRevision + 1
                && finished.SavedRevision == finished.ContentRevision
                && decimal.Parse(root.Element("karma")!.Value, CultureInfo.InvariantCulture) == budget.KarmaCarried
                && decimal.Parse(root.Element("nuyen")!.Value, CultureInfo.InvariantCulture) == budget.CareerNuyen,
                "Whole-character atomic creation or reviewed funds were lost.");
            RequireSameRewardDocument(finished, new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!);
            VerifyRacialCurrent8590(finished, option, sources, resolver);
            if (label == "Menehune")
            {
                VerifyRacialMovementFailure8590(contentRoot, finished, option, resolver);
                VerifyRacialSkillTarget8590(contentRoot, finished, option, resolver);
            }
            // Source-current read must reject changed mechanics even when the save
            // and its cached improvement rows are unchanged. Only private XML moves.
            string qualityPath = Path.Combine(contentRoot, "data", "qualities.xml");
            byte[] originalSource = File.ReadAllBytes(qualityPath);
            try
            {
                var changed = XDocument.Load(qualityPath);
                var affected = changed.Root!.Element("qualities")!.Elements("quality")
                    .Single(row => row.Element("id")?.Value == sources.First(source => source.SourceBook == "RF").SourceId);
                affected.Element("bonus")!.Add(new XElement("spellresistance", 17));
                changed.Save(qualityPath);
                var observed = ReadRacialSheet8590(finished, resolver);
                Require(observed.UnavailableReason is not null, "Saved current read trusted stale racial source bytes.");
            }
            finally { File.WriteAllBytes(qualityPath, originalSource); }
            Console.WriteLine("PASS source preview/write/current fresh-store reopen8590: " + label);
        }
    }

    private static void VerifyRacialSource8590(CharacterCreationMetatypeCatalogAuthority catalog,
        CharacterCreationMetatypeOptionProjection option, XElement child, IReadOnlyList<CharacterCreationTalentQualitySource> sources)
    {
        Require(catalog.MetavariantOptions is { Count: 17 }
            && catalog.MetavariantOptions.Where(row => row.IsEnabled).Select(row => row.Label).Order(StringComparer.Ordinal)
                .SequenceEqual(new[] { "Cyclops", "Fomorian", "Giant", "Hanuman", "Menehune", "Oni" }),
            "Unsupported variants were made selectable or a complete source-backed variant was lost.");
        var grants = child.Element("qualities")!.Elements().SelectMany(category => category.Elements("quality")
            .Select(row => (Name: row.Value, Polarity: category.Name.LocalName))).ToArray();
        Require(grants.SequenceEqual(option.GrantedQualities.Select(row => (row.Name, row.Polarity)))
            && sources.Select(source => source.Name).SequenceEqual(grants.Select(row => row.Name)),
            "Incomplete or substituted source grant list.");
        foreach (var range in option.Attributes)
        {
            string field = range.AttributeId.ToLowerInvariant();
            Require(range.Minimum == (int)child.Element(field + "min")!
                && range.Maximum == (int)child.Element(field + "max")!
                && range.AugmentedMaximum == (int)child.Element(field + "aug")!, "Child attribute range was replaced.");
        }
        Require((option.BaseBonuses?.Armor ?? 0) == 0
            && (option.BaseBonuses?.Reach ?? 0) == (option.ParentMetatypeLabel == "Troll" ? 1 : 0)
            && (option.BaseBonuses?.LifestyleCostPercent ?? 0) == (option.ParentMetatypeLabel == "Troll" ? 100 : option.Label == "Hanuman" ? 20 : 0),
            "Parent armor/lifestyle leaked into the child bonus.");
        Require(sources.All(source => CharacterCreationTalentQualitySourceRules.IsValidSource(source)
            && catalog.SourceContext.EnabledSourcebooks.Contains(source.SourceBook)), "Grant source is invalid or disabled.");
    }

    private static CharacterCreationTalentQualitySource AlterRacialSource8590(CharacterCreationTalentQualitySource source,
        Action<XElement> change)
    {
        var row = XElement.Parse(source.CanonicalSourceXml); change(row);
        string canonical = row.ToString(SaveOptions.DisableFormatting);
        var altered = source with { CanonicalSourceXml = canonical,
            CanonicalSourceXmlDigest = CharacterCreationMagicResonanceDigest.ComputeUtf8(canonical),
            SourceNodeDigest = CharacterCreationTalentQualitySourceRules.ComputeSourceNodeDigest(
                source.EffectiveSourceDigest, source.SourceId, canonical) };
        Require(CharacterCreationTalentQualitySourceRules.IsValidSource(altered), "SETUP malformed source receipt.");
        return altered;
    }

    private static void VerifyRacialGuards8590(CharacterCreationMetatypeOptionProjection option,
        IReadOnlyList<CharacterCreationTalentQualitySource> sources, string seed)
    {
        string original = JsonSerializer.Serialize(sources);
        bool Accepts(CharacterCreationMetatypeOptionProjection candidate, IReadOnlyList<CharacterCreationTalentQualitySource> list)
            => CharacterCreationLifeModuleRacialGrants8590.TryProject(candidate, list, seed, out _, out _);
        Require(Accepts(option, sources), "Complete automatic racial graph rejected.");
        Require(!Accepts(option with { MetatypeIdentity = option.MetatypeIdentity! with { ParentMetatypeOptionId = expectedHuman8582 } }, sources)
            && !Accepts(option with { MetatypeIdentity = null }, sources)
            && !Accepts(option with { GrantedQualities = option.GrantedQualities.Select(row => row with { SourceAnchorIds = [] }).ToArray() }, sources)
            && !Accepts(option, sources.Skip(1).ToArray())
            && !Accepts(option, sources.Append(sources[0]).ToArray()), "Detached, partial or foreign grant authority accepted.");
        var surge = sources.First(source => XElement.Parse(source.CanonicalSourceXml).Element("required") is not null);
        foreach (Action<XElement> change in new Action<XElement>[]
        {
            row => row.Element("required")!.Element("oneof")!.Add(new XElement("quality", "Arbitrary Prerequisite")),
            row => row.Element("required")!.Element("oneof")!.Elements("quality").First().Value = "Arbitrary Prerequisite",
            row => row.Add(new XElement(row.Element("required")!)),
            row => row.Element("required")!.SetAttributeValue("ignore", "true"),
            row => row.Element("metagenic")!.Value = "False",
            row => row.Element("bonus")!.Add(new XElement("unsupported-racial-effect", 1)),
            row => row.Add(new XElement("firstlevelbonus", new XElement("notoriety", 1))),
            row => row.Add(new XElement("addweapon", "Fangs"))
        })
        {
            var altered = AlterRacialSource8590(surge, change);
            Require(!Accepts(option, sources.Select(source => source.SourceId == surge.SourceId ? altered : source).ToArray()),
                "A valid digest hid an unsupported source mechanic/prerequisite.");
        }
        Require(!Accepts(option, sources.Select(source => source.SourceId == surge.SourceId
            ? source with { ForcedSelection = "unreviewed" } : source).ToArray()), "Unbound forced choice accepted.");
        var mechanical = sources.First(source => XElement.Parse(source.CanonicalSourceXml).Element("bonus")?.Elements()
            .Any(node => node.Name.LocalName is "armor" or "spellresistance" or "specificskill") == true);
        var conditional = AlterRacialSource8590(mechanical, row => row.Element("bonus")!.Elements().Single().SetAttributeValue("condition", "career"));
        Require(!Accepts(option, sources.Select(source => source.SourceId == mechanical.SourceId ? conditional : source).ToArray()),
            "An unconditional racial effect silently ignored a new condition.");
        if (option.Label is "Hanuman" or "Menehune")
        {
            var rating = AlterRacialSource8590(mechanical, row => row.Element("bonus")!.Element("specificskill")!
                .Add(new XElement("applytorating", "True")));
            Require(!Accepts(option, sources.Select(source => source.SourceId == mechanical.SourceId ? rating : source).ToArray()),
                "A dice-only grant admitted a rating-changing source.");
        }
        // The normal selected-quality metadata and restriction entry points never
        // receive automatic-grant context. SURGE still has to be present there.
        var projector = typeof(CharacterCreationPriorityRacialQualities).Assembly;
        var builder = typeof(CharacterCreationLegacySourceProjector).GetMethod("TryBuildGrantedQualityInstance",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (string origin in new[] { "Selected", "Heritage", "Metatype" })
            Require(!(bool)builder.Invoke(null, new object?[] { surge, Guid.NewGuid().ToString("D"), "", origin, null })!,
                "Ordinary quality metadata admission silently removed SURGE.");
        var check = projector.GetType("Chummer.Application.Characters.CharacterCreationAwakenedLegacyProjector", true)!
            .GetMethod("CheckRestrictions", BindingFlags.Static | BindingFlags.NonPublic)!;
        var definition = XElement.Parse(surge.CanonicalSourceXml);
        bool Restricted(XElement root)
        {
            try { check.Invoke(null, new object[] { definition, root, Array.Empty<XElement>(), new HashSet<string>(), true }); return false; }
            catch (TargetInvocationException error) when (error.InnerException is InvalidDataException) { return true; }
        }
        Require(Restricted(new XElement("character", new XElement("qualities")))
            && !Restricted(new XElement("character", new XElement("qualities", new XElement("quality",
                new XElement("name", "Changeling (Class I SURGE)"))))),
            "Ordinary purchase prerequisite evaluation changed.");
        var racialCheck = typeof(CharacterCreationLifeModuleRacialGrants8590).GetMethod("CheckRestrictions",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var source in sources)
        {
            var forbidden = XElement.Parse(source.CanonicalSourceXml).Element("forbidden")?.Element("oneof")?.Elements("quality");
            foreach (var conflict in forbidden ?? [])
            {
                bool refused = false;
                try { racialCheck.Invoke(null, new object[] { option, source,
                    new XElement("character", new XElement("qualities", new XElement("quality", new XElement("name", conflict.Value)))),
                    Array.Empty<XElement>(), new HashSet<string>() }); }
                catch (TargetInvocationException error) when (error.InnerException is InvalidDataException) { refused = true; }
                Require(refused, "Automatic grant lost its exclusion: " + conflict.Value);
            }
        }
        Require(JsonSerializer.Serialize(sources) == original, "Racial exception mutated source XML or receipt digests.");
    }

    // Focused planner controls use the real current resolver/quality authority.
    // These digest-bound plans isolate the reverse loop; they do not claim
    // valid module acquisition or finalization of the intentionally altered rows.
    private static void VerifyRacialTalentReverse8614(string characterXml, ICharacterSourceDataContext context,
        CharacterCreationMetatypeCatalogAuthority catalog, CharacterCreationMetatypeOptionProjection option,
        IReadOnlyList<CharacterCreationTalentQualitySource> sources)
    {
        Require(context.TryResolveCreationFoundationEffectSources(out var effectSources) && effectSources is not null,
            "SETUP current effect sources unavailable for talent reverse check.");
        object?[] authorityArgs = [null, null, null, null];
        Require((bool)typeof(CharacterCreationFoundationEffectSources).GetMethod("TryCreateAuthorities",
                BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(effectSources, authorityArgs)!,
            "SETUP current quality authority unavailable.");
        string seed = catalog.SourceContext.AuthorityDigest;
        Require(CharacterCreationLifeModuleRacialGrants8590.TryProject(option, sources, seed,
            out var granted, out var owned), "SETUP racial projection unavailable.");
        var effects = new CharacterCreationFoundationSequenceWritePlan("life-module-full-effect-graph/v1",
            default, 0, seed, CharacterCreationMagicResonanceDigest.ComputeUtf8(characterXml),
            seed, seed, (string)authorityArgs[3]!, seed, [], [], [], [], 0, 0, 0, string.Empty);
        var racial = new CharacterCreationLifeModuleMetatypeWritePlan("life-module-racial-contribution/v1",
            seed, string.Empty, option, catalog.SourceContext, sources,
            granted.Select(row => row.ToString(SaveOptions.DisableFormatting)).ToArray(),
            owned.Select(row => row.ToString(SaveOptions.DisableFormatting)).ToArray(), [], [], string.Empty);
        var build = typeof(CharacterCreationPriorityRacialQualities).Assembly
            .GetType("Chummer.Application.Characters.CharacterCreationLifeModuleTalentWritePlanner", true)!
            .GetMethod("Build", BindingFlags.Static | BindingFlags.NonPublic)!;
        // As in fixture 8589, use the assembly's actual canonicalizer. These
        // adversarial planner inputs need valid digests to reach the reverse
        // restriction guard; this adapter does not admit or finalize a draft.
        var canonical = typeof(CharacterCreationFoundationService).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationFoundationDraftLedgerIntegrity", true)!
            .GetMethod("ComputeCanonicalDigest", BindingFlags.Static | BindingFlags.Public)!;
        string CanonicalPlanDigest<T>(T plan)
            => (string)canonical.MakeGenericMethod(typeof(T)).Invoke(null, new object?[] { plan })!;
        void Check(CharacterCreationFoundationSequenceWritePlan modulePlan,
            CharacterCreationLifeModuleMetatypeWritePlan racialPlan, bool allowed, string label)
        {
            modulePlan = modulePlan with { PlanDigest = CanonicalPlanDigest(modulePlan with { PlanDigest = string.Empty }) };
            racialPlan = racialPlan with { EffectPlanDigest = modulePlan.PlanDigest, PlanDigest = string.Empty };
            racialPlan = racialPlan with { PlanDigest = CanonicalPlanDigest(racialPlan) };
            var result = build.Invoke(null, new object[] { characterXml, modulePlan, racialPlan,
                new CharacterCreationLifeModuleTalentSelection("mundane"), context })!;
            var plan = result.GetType().GetProperty("Plan")!.GetValue(result);
            var blockers = (IReadOnlyList<string>)result.GetType().GetProperty("Blockers")!.GetValue(result)!;
            Require(allowed ? plan is not null && blockers.Count == 0
                : plan is null && blockers.Contains(CharacterCreationLifeModuleTalentCatalog.QualityConflict),
                option.Label + " talent reverse control " + label + ": " + string.Join(",", blockers));
        }
        Check(effects, racial, true, "exact automatic grant without Changeling");
        var surge = sources.First(source => XElement.Parse(source.CanonicalSourceXml).Element("required") is not null);
        string[] purchased = racial.QualityXml.Select(xml =>
        {
            var row = XElement.Parse(xml);
            if (row.Element("sourceid")?.Value == surge.SourceId) row.Element("qualitysource")!.Value = "Selected";
            return row.ToString(SaveOptions.DisableFormatting);
        }).ToArray();
        Check(effects, racial with { QualityXml = purchased }, false, "purchased quality cannot borrow the exemption");
        string misplaced = racial.QualityXml.Single(xml => XElement.Parse(xml).Element("sourceid")?.Value == surge.SourceId);
        Check(effects with { QualityXml = [misplaced] }, racial with { QualityXml = racial.QualityXml.Where(xml => xml != misplaced).ToArray() },
            false, "a Metatype label outside the exact racial plan cannot borrow the exemption");
        var differentPage = AlterRacialSource8590(surge with { Page = surge.Page + "-changed" },
            row => row.Element("page")!.Value += "-changed");
        Check(effects, racial with { Sources = sources.Select(source => source.SourceId == surge.SourceId ? differentPage : source).ToArray() },
            false, "complete canonical definition must match, including metadata");
        Check(effects, racial with { Metatype = option with { MetatypeIdentity = option.MetatypeIdentity! with
            { ParentMetatypeOptionId = expectedHuman8582 } } }, false, "foreign parent cannot borrow the exemption");
        if (option.Label == "Fomorian")
        {
            var conflict = XDocument.Parse(effectSources!.QualitiesXml).Root!.Element("qualities")!.Elements("quality")
                .Single(row => row.Element("name")?.Value == "Magic Resistance");
            // Mark only this isolated prior-row control LifeModule so the loop
            // cannot pass by checking the conflict's own reciprocal exclusions.
            // It must visit Arcane Arrester and retain that racial exclusion.
            var prior = new XElement("quality", new XElement("sourceid", conflict.Element("id")!.Value),
                new XElement("name", "Magic Resistance"), new XElement("qualitysource", "LifeModule"));
            Check(effects with { QualityXml = [prior.ToString(SaveOptions.DisableFormatting)] }, racial,
                false, "racial exclusion survives the talent reverse check");
        }
    }

    private static CharacterSheetDerivedSection ReadRacialSheet8590(WorkspaceStoredDocument saved, ICharacterSourceDataResolver resolver)
    {
        using var scope = (resolver as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
        return CharacterSheetDerivedQuery.Parse(saved, scope ?? resolver);
    }

    private static void VerifyRacialCurrent8590(WorkspaceStoredDocument saved, CharacterCreationMetatypeOptionProjection option,
        IReadOnlyList<CharacterCreationTalentQualitySource> sources, ICharacterSourceDataResolver resolver)
    {
        string originalContent = saved.Document.Content;
        var root = XElement.Parse(originalContent);
        var identity = option.MetatypeIdentity!;
        Require(root.Element("metatype")?.Value == option.ParentMetatypeLabel && root.Element("metavariant")?.Value == option.Label
            && new[] { "metatypeid", "metatypeguid" }.All(field => root.Element(field)?.Value == identity.ParentMetatypeOptionId)
            && new[] { "metavariantid", "metavariantguid" }.All(field => root.Element(field)?.Value == identity.MetavariantOptionId)
            && (int)root.Element("metatypebp")! == option.KarmaCost, "Saved source identity/price is wrong.");
        var racial = root.Element("qualities")!.Elements("quality").Where(row => row.Element("qualitysource")?.Value == "Metatype").ToArray();
        Require(racial.Length == sources.Count && !racial.Any(row => row.Element("name")!.Value.StartsWith("Changeling", StringComparison.Ordinal)),
            "Incomplete grants or fabricated SURGE purchase.");
        foreach (var source in sources)
        {
            var instance = racial.Single(row => row.Element("sourceid")?.Value == source.SourceId);
            var definition = XElement.Parse(source.CanonicalSourceXml);
            Require(instance.Element("name")?.Value == source.Name && instance.Element("source")?.Value == source.SourceBook
                && instance.Element("qualitytype")?.Value == definition.Element("category")?.Value
                && (int)instance.Element("bp")! == (int)definition.Element("karma")!
                && bool.Parse(instance.Element("contributetolimit")!.Value) == false
                && XNode.DeepEquals(instance.Element("bonus"), definition.Element("bonus")),
                "Saved racial source/polarity/removal price or complete bonus changed.");
        }
        var sheet = ReadRacialSheet8590(saved, resolver);
        Require(sheet.UnavailableReason is null && sheet.DefenseUnavailableReason is null,
            "Current racial sheet unavailable: " + sheet.UnavailableReason + sheet.DefenseUnavailableReason);
        foreach (var source in sources)
        {
            var owner = racial.Single(row => row.Element("sourceid")?.Value == source.SourceId);
            Require(sheet.GrantedTraits.Any(trait => trait.Kind == "Quality" && trait.SourceId == Guid.Parse(source.SourceId)
                && trait.OwnerId == Guid.Parse(owner.Element("guid")!.Value)
                && trait.ParentMetatypeId == Guid.Parse(identity.ParentMetatypeOptionId)
                && trait.SelectedMetatypeId == Guid.Parse(identity.MetavariantOptionId!)), "Current grant owner/parent/child mismatch.");
        }
        Require(sheet.OtherPoolsAndModifiers["ArmorModifier"] == (option.Label == "Giant" ? 2 : 0)
            && sheet.OtherPoolsAndModifiers["SpellResistance"] == (option.Label == "Fomorian" ? 2 : 0)
            && sheet.OtherPoolsAndModifiers["Reach"] == (option.BaseBonuses?.Reach ?? 0)
            && sheet.OtherPoolsAndModifiers["LifestyleCost"] == (option.BaseBonuses?.LifestyleCostPercent ?? 0),
            "Current armor/spell-resistance/base-bonus calculation lost or double-counted a grant.");
        foreach (string channel in new[] { "PathogenContactResist", "PathogenIngestionResist", "PathogenInhalationResist", "PathogenInjectionResist" })
            Require(sheet.OtherPoolsAndModifiers[channel] == (option.Label == "Menehune" ? 1 : 0), "Complete pathogen resistance lost.");
        foreach (string name in new[] { "Gymnastics", "Swimming" })
        {
            var skill = sheet.Skills.Single(row => row.Name == name);
            int bonus = option.Label == "Hanuman" && name == "Gymnastics" ? 1 : option.Label == "Menehune" && name == "Swimming" ? 2 : 0;
            Require(skill.UnavailableReason is null && skill.EffectiveRating == skill.LearnedRating
                && skill.LearnedRating > 0 && skill.DicePool == skill.LearnedRating + sheet.Attributes.Single(row => row.Name == skill.Attribute).Total + bonus,
                "Current specific-skill dice, movement availability or learned-rating separation is wrong: " + option.Label + "/" + name);
        }
        Require(sheet.Movement?.Swim.IsAvailable == true && saved.Document.Content == originalContent,
            "Current read lost swim availability or rewrote the stored document.");
        var specialOwner = racial.Single(row => row.Element("name")?.Value == (option.Label switch
        { "Giant" => "Dermal Alteration (Bark Skin)", "Fomorian" => "Arcane Arrester", "Hanuman" => "Functional Tail (Prehensile)", _ => "Webbed Digits" }));
        string ownerId = specialOwner.Element("guid")!.Value;
        var owned = root.Element("improvements")!.Elements("improvement").Where(row => row.Element("sourcename")?.Value == ownerId).ToArray();
        Require(owned is [var effect] && effect.Element("improvementsource")?.Value == "Quality"
            && effect.Element("addtorating")?.Value == "0"
            && effect.Element("val")?.Value == (option.Label == "Hanuman" ? "1" : "2")
            && effect.Element("improvementttype")?.Value == (option.Label == "Giant" ? "Armor" : option.Label == "Fomorian" ? "SpellResistance" : "Skill")
            && (option.Label != "Giant" || effect.Element("unique")?.Value == "group0"), "Wrong quality-owned output row.");
        foreach (Action<XElement> corrupt in new Action<XElement>[]
        {
            copy => copy.Element("qualities")!.Elements("quality").Single(row => row.Element("guid")?.Value == ownerId).SetElementValue("qualitysource", "Selected"),
            copy => copy.Element("qualities")!.Elements("quality").Single(row => row.Element("guid")?.Value == ownerId).SetElementValue("sourceid", Guid.NewGuid().ToString("D")),
            copy => copy.Element("qualities")!.Add(new XElement(specialOwner)),
            copy => copy.Element("improvements")!.Elements("improvement").Single(row => row.Element("sourcename")?.Value == ownerId).Remove(),
            copy => copy.Element("improvements")!.Elements("improvement").Single(row => row.Element("sourcename")?.Value == ownerId).SetElementValue("sourcename", Guid.NewGuid().ToString("D")),
            copy => copy.Element("improvements")!.Elements("improvement").Single(row => row.Element("sourcename")?.Value == ownerId).SetElementValue("val", "99"),
            copy => copy.SetElementValue("metatypeguid", expectedHuman8582),
            copy => copy.SetElementValue("metavariantguid", Guid.NewGuid().ToString("D"))
        })
        {
            var invalid = new XElement(root); corrupt(invalid);
            var observation = saved with
            {
                Document = saved.Document with
                {
                    State = saved.Document.State with { Payload = invalid.ToString(SaveOptions.DisableFormatting) }
                }
            };
            Require(ReadRacialSheet8590(observation, resolver).UnavailableReason is not null,
                "Current read trusted a forged/missing racial owner, effect or parent/child identity.");
        }
    }

    private static void VerifyRacialSkillTarget8590(string contentRoot, WorkspaceStoredDocument saved,
        CharacterCreationMetatypeOptionProjection option, ICharacterSourceDataResolver resolver)
    {
        string path = Path.Combine(contentRoot, "data", "qualities.xml");
        byte[] original = File.ReadAllBytes(path);
        try
        {
            var source = XDocument.Load(path);
            source.Root!.Element("qualities")!.Elements("quality").Single(row => row.Element("name")?.Value == "Webbed Digits")
                .Element("bonus")!.Element("specificskill")!.Element("name")!.Value = "Unindexed racial skill8590";
            source.Save(path);
            using var scope = (resolver as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
            var context = (scope ?? resolver).TryCreateContext(saved.Document.Content);
            Require(context is not null && context.TryResolveCreationMetatypeCatalog(out var catalog)
                && catalog.MetavariantOptions!.Single(row => row.OptionId == option.OptionId) is { IsEnabled: false, Blockers.Count: > 0 },
                "A source grant with an unknown current skill target remained selectable.");
        }
        finally { File.WriteAllBytes(path, original); }
    }

    private static void VerifyRacialMovementFailure8590(string contentRoot, WorkspaceStoredDocument saved,
        CharacterCreationMetatypeOptionProjection option, ICharacterSourceDataResolver resolver)
    {
        string path = Path.Combine(contentRoot, "data", "metatypes.xml");
        byte[] original = File.ReadAllBytes(path);
        try
        {
            foreach (bool malformed in new[] { false, true })
            {
                using var sourceStream = new MemoryStream(original);
                var source = XDocument.Load(sourceStream);
                var parent = source.Root!.Element("metatypes")!.Elements("metatype")
                    .Single(row => row.Element("id")?.Value == option.MetatypeIdentity!.ParentMetatypeOptionId);
                var child = parent.Element("metavariants")!.Elements("metavariant")
                    .Single(row => row.Element("id")?.Value == option.OptionId);
                foreach (string name in new[] { "walk", "run", "sprint" })
                {
                    string[] rates = (child.Element(name) ?? parent.Element(name))!.Value.Split('/');
                    rates[1] = malformed ? "unknown" : "0";
                    child.SetElementValue(name, string.Join('/', rates));
                }
                source.Save(path);
                var current = ReadRacialSheet8590(saved, resolver);
                Require(current.UnavailableReason is not null || current.Skills.Single(row => row.Name == "Swimming") is
                    { DicePool: null, UnavailableReason: not null },
                    "Zero/unknown current swim movement still exposed a usable Swimming pool.");
            }
        }
        finally { File.WriteAllBytes(path, original); }
    }

    private static async Task TestRacialDrift8590(string stockContentRoot, string label, bool qualityDrift)
    {
        string isolated = CopyRacialContent8590(stockContentRoot);
        try
        {
            await using var runtime = new NativeRewardRuntime(isolated, creationBootstrap: true,
                productionCreationOverview: true, lifeModuleInputDrafts: true, linkedOwners: new ControlledLinkedOwner());
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.Coordinator.CreateRunnerAsync();
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Racial drift8590", default);
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", CharacterCreationBuildMethods.LifeModules, default);
            await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            int workspaceCount = store.List().Count;
            Require(runtime.Coordinator.State.WorkspaceId is not null
                && runtime.Coordinator.State.Error is null
                && runtime.Coordinator.State.ActiveDialog is null
                && runtime.Coordinator.State.Profile?.Created == false
                && workspaceCount == 1,
                "Racial-drift fixture did not create exactly one authoritative Life Modules runner: "
                    + JsonSerializer.Serialize(new { label, qualityDrift,
                        runtime.Coordinator.State.Error, runtime.Coordinator.State.Notice,
                        dialog = runtime.Coordinator.State.ActiveDialog?.Id,
                        runtime.Coordinator.State.WorkspaceId, runtime.Coordinator.State.Profile, workspaceCount }));
            var id = runtime.Coordinator.State.WorkspaceId!.Value;
            string before = JsonSerializer.Serialize(store.Get(id).Value!);
            string workspacePath = Directory.EnumerateFiles(runtime.StateDirectory, id.Value + ".json",
                SearchOption.AllDirectories).Single();
            byte[] beforeStoreBytes = File.ReadAllBytes(workspacePath);
            var foundation = runtime.Services.GetRequiredService<CharacterCreationFoundationService>();
            var state = foundation.Load(new(id)).Value!;
            var option = state.MetatypeOptions.Single(row => row.Label == label);
            var nation = state.NationalityOptions.Single(row => row.Name == "United Canadian American States");
            var choices = nation.Versions.Count == 0 ? new[] { new CharacterCreationFoundationSelection(nation.ModuleId, null) }
                : nation.Versions.Select(version => new CharacterCreationFoundationSelection(nation.ModuleId, version.VersionId)).ToArray();
            // The drift control must first review a fully answered, current-source selection.
            var nationalityAnswers = nation.FollowUps.Where(prompt => prompt.IsRequired)
                .ToDictionary(prompt => prompt.PromptId,
                    prompt => prompt.Options.First(row => row.IsEnabled).SourceValue, StringComparer.Ordinal);
            var previewRequests = choices.Select(choice =>
                new CharacterCreationFoundationPreviewRequest(state.Binding, option.OptionId, choice, nationalityAnswers)
                { MetatypeIdentity = option.MetatypeIdentity }).ToArray();
            var previewAttempts = previewRequests.Select(request => foundation.Preview(request)).ToArray();
            var candidate = previewAttempts.Select(result => result.Value)
                .FirstOrDefault(row => row is { CanConfirm: true });
            Require(candidate is not null, "No confirmable racial-drift Foundation preview for " + label + ": "
                + JsonSerializer.Serialize(previewAttempts.Select((result, index) => new
                {
                    Request = previewRequests[index], result.Outcome,
                    CanConfirm = result.Value?.CanConfirm, CanApply = result.Value?.CanApply,
                    result.Blockers, AuthorityBlockers = result.Value?.AuthorityBlockers
                })));
            var preview = candidate!;
            Require(JsonSerializer.Serialize(store.Get(id).Value!) == before
                && File.ReadAllBytes(workspacePath).SequenceEqual(beforeStoreBytes),
                "Racial-drift load/preview mutated the baseline: " + label);
            string path = Path.Combine(isolated, "data", qualityDrift ? "qualities.xml" : "metatypes.xml");
            byte[] beforeSourceBytes = File.ReadAllBytes(path);
            var changed = XDocument.Load(path);
            if (qualityDrift)
                changed.Root!.Element("qualities")!.Elements("quality").Single(row => row.Element("name")?.Value == "Arcane Arrester")
                    .Element("bonus")!.Element("spellresistance")!.Value = "3";
            else changed.Root!.Element("metatypes")!.Elements("metatype").Single(row => row.Element("name")?.Value == option.ParentMetatypeLabel)
                .Element("metavariants")!.Elements("metavariant").Single(row => row.Element("name")?.Value == label).Element("karma")!.Value = "91";
            changed.Save(path);
            Require(!File.ReadAllBytes(path).SequenceEqual(beforeSourceBytes),
                "Racial-drift fixture did not change source bytes: " + label);
            var result = foundation.Confirm(new(preview.Binding, label, preview.Selection, preview.PreviewDigest,
                true, preview.FollowUpValues) { MetatypeIdentity = preview.MetatypeIdentity });
            // Confirm must observe the edit itself, before any explicit new preview.
            var refreshed = foundation.Preview(new(preview.Binding, label, preview.Selection, preview.FollowUpValues)
                { MetatypeIdentity = preview.MetatypeIdentity });
            bool storeUnchanged = JsonSerializer.Serialize(store.Get(id).Value!) == before;
            bool storeBytesUnchanged = File.ReadAllBytes(workspacePath).SequenceEqual(beforeStoreBytes);
            Require(result.Value is null && result.Blockers.Count > 0 && storeUnchanged && storeBytesUnchanged,
                "Changed quality/metatype source reused the old preview or mutated the workspace: "
                    + JsonSerializer.Serialize(new { label, qualityDrift, result.Outcome, result.Blockers,
                        HasReceipt = result.Value is not null, storeUnchanged, storeBytesUnchanged,
                        RefreshedOutcome = refreshed.Outcome, RefreshedBlockers = refreshed.Blockers,
                        RefreshedCanConfirm = refreshed.Value?.CanConfirm,
                        PreviewDigestChanged = refreshed.Value is { } current && current.PreviewDigest != preview.PreviewDigest }));
            Require(!qualityDrift || (refreshed.Value is { CanConfirm: true, CanApply: true, AuthorityBlockers.Count: 0 }
                && refreshed.Value.PreviewDigest != preview.PreviewDigest
                && result.Blockers.Contains(CharacterCreationFoundationBlockers.PreviewDigestMismatch)),
                "Supported Fomorian quality drift must produce a new confirmable quote and reject the old digest.");
            Console.WriteLine("PASS racial source drift8590: " + label + (qualityDrift ? " quality" : " metatype")
                + "; stale quote refused; serialized store and file bytes unchanged.");
        }
        finally { Directory.Delete(isolated, recursive: true); }
    }
}
