using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Rulesets;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Infrastructure.Xml;
using Chummer.Tests;

internal sealed class RetainedRunner
{
    internal readonly SyntheticOwner Owners = new();
    internal readonly XmlCharacterFileQueries Queries = new(new CharacterFileService());
    internal string Root { get; }
    internal string Sources => Path.Combine(Root, "sources");
    internal string State => Path.Combine(Root, "state");
    internal FileWorkspaceStore Store { get; }
    internal CharacterWorkspaceId Id { get; }
    internal FileSystemCharacterSourceDataResolver Resolver()
        => new(new FileSystemContentOverlayCatalogService(Sources, Sources, null));

    internal RetainedRunner(string root, CharacterWorkspaceId? existing = null)
    {
        Root = root;
        Store = FileWorkspaceStore.CreateWithRetainedRuleSources(State, Queries,
            new FileWorkspaceStore.OriginTrustDomain(Path.Combine(Root, "trust")));
        if (existing is { } id) { Id = id; return; }
        string baseline = AppliedAmendFixtureData.RequireBaseSources(Path.Combine(AppContext.BaseDirectory, "core-inputs", "base"));
        string amend = AppliedAmendFixtureData.RequireFixture(Path.Combine(AppContext.BaseDirectory, "core-inputs", "amend"));
        CopyXml(Path.Combine(baseline, "data"), Path.Combine(Sources, "data"));
        CopyXml(Path.Combine(baseline, "lang"), Path.Combine(Sources, "lang"));
        CopyXml(Path.Combine(amend, "initialize", "data"), Path.Combine(Sources, "data"));
        CopyXml(Path.Combine(amend, "baseline", "customdata"), Path.Combine(Sources, "customdata"));
        string xml = CreatePriorityImport(Sources, Path.Combine(Root, "bootstrap"));
        var created = Store.CreateWorkspaceDocument(Owners.Current, new WorkspaceDocument(xml, "sr5"));
        Verify.True(created.Success, created.Error);
        Id = created.Entry!.Value.Id;
        var saved = Store.SaveCheckpoint(Owners.Current, Id, created.Entry.Value.ContentRevision);
        Verify.True(saved.Success, saved.Error);
        var bridge = new WorkspaceRoamingRuleEnvironmentBridge(Store, Owners, Resolver(), Queries);
        using var exported = bridge.Export(Owners.Capture(), Id);
        using var review = bridge.ReviewLocalCapture(Owners.Capture(), exported);
        Verify.Equal(WorkspaceContinuationRestoreOutcome.Available, review.Result.Outcome,
            string.Join(",", review.Result.Blockers ?? []));
        var captured = bridge.ConfirmLocalCapture(review);
        Verify.Equal(WorkspaceContinuationRestoreOutcome.Applied, captured.Outcome,
            string.Join(",", captured.Blockers ?? []));
        Verify.Equal(xml, Read().Document.Content, "Source admission changed the imported runner.");
        Directory.Delete(Sources, recursive: true);
    }

    internal WorkspaceStoredDocument Read()
        => Store.WithCurrentRuleEnvironment(Owners, Owners.Capture(), Id, (saved, _) => saved);

    private static void CopyXml(string source, string destination)
    {
        foreach (string file in Directory.EnumerateFiles(source, "*.xml", SearchOption.AllDirectories))
        {
            string target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
            File.SetAttributes(target, FileAttributes.Normal);
        }
    }

    // Adapted from Core FileWorkspaceStoreAppliedAmend9976Tests.CreatePriorityImport10101:
    // use real creation authorities, then import the entire finalized XML into the owned store.
    internal static string CreatePriorityImport(string sources, string directory)
    {
        Directory.CreateDirectory(directory);
        try
        {
            var resolver = new FileSystemCharacterSourceDataResolver(new FileSystemContentOverlayCatalogService(sources, sources, null));
            var queries = new XmlCharacterFileQueries(new CharacterFileService());
            var store = new FileWorkspaceStore(directory);
            // ReadyContext.BootstrapPersistedShapeFixture is the established
            // selected-custom-source entry. Bind the pre-decision shape before
            // any draft exists; ordinary empty-profile bootstrap has no pack selection.
            var character = XElement.Parse($"""
                <character>
                  <name>Priority Runner</name><alias>Priority10101</alias><buildmethod>Priority</buildmethod>
                  <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                  <karma>0</karma><nuyen>0</nuyen><created>False</created><gameedition>SR5</gameedition>
                  <settings>{CharacterCreationBootstrapProfiles.PrioritySettingsProfileId}</settings>
                  <{CharacterCreationBootstrapXml.MarkerElement}>
                    <{CharacterCreationBootstrapXml.SchemaElement}>{CharacterCreationBootstrapSchemas.MarkerV1}</{CharacterCreationBootstrapXml.SchemaElement}>
                    <{CharacterCreationBootstrapXml.StageElement}>{CharacterCreationBootstrapStages.AwaitingFoundationSelection}</{CharacterCreationBootstrapXml.StageElement}>
                  </{CharacterCreationBootstrapXml.MarkerElement}>
                  <streetcred>0</streetcred><notoriety>0</notoriety><publicawareness>0</publicawareness><burntstreetcred>0</burntstreetcred>
                  <expenses /><improvements /><contacts />
                  <customdatadirectorynames><directoryname>Seed9967</directoryname><directoryname>First</directoryname><directoryname>Second</directoryname></customdatadirectorynames>
                </character>
                """);
            var id = new CharacterWorkspaceId(Guid.NewGuid().ToString("N"));
            var document = new WorkspaceDocument(new WorkspacePayloadEnvelope("sr5", 1,
                "sr5/chum5-xml", character.ToString(SaveOptions.DisableFormatting)));
            Verify.True(CharacterCreationBootstrapAuthority.TryPrepareBinding(id, document, resolver,
                out var binding, out _, out var blockers), string.Join(",", blockers));
            document = document with { State = document.State with
            { AuxiliaryState = new WorkspaceDocumentAuxiliaryState(CharacterCreationBootstrapBinding: binding) } };
            var created = ((ICharacterCreationBootstrapAtomicCreateCapability)store)
                .CreateCharacterCreationBootstrapWorkspaceDocument(id, document);
            Verify.True(created.Success, created.Error);
            var prerequisites = new CharacterCreationPrerequisiteService(store, queries, resolver);
            var prerequisite = prerequisites.Load(new(id)).Value!;
            var ranks = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [CharacterCreationPriorityCategoryIds.Heritage] = "A",
                [CharacterCreationPriorityCategoryIds.Attributes] = "B",
                [CharacterCreationPriorityCategoryIds.Skills] = "C",
                [CharacterCreationPriorityCategoryIds.Resources] = "D",
                [CharacterCreationPriorityCategoryIds.Talent] = "E"
            };
            var heritage = prerequisite.Authority.Options.Single(x => x.CategoryId == CharacterCreationPriorityCategoryIds.Heritage && x.Rank == "A")
                .HeritageOptions.First(x => x.IsEnabled && x.MetavariantSourceId is null && x.MetatypeName == "Human");
            var talent = prerequisite.Authority.Options.Single(x => x.CategoryId == CharacterCreationPriorityCategoryIds.Talent && x.Rank == "E")
                .TalentOptions.First(x => x.IsEnabled && string.Equals(x.Value, CharacterCreationMagicResonanceKinds.Mundane, StringComparison.OrdinalIgnoreCase)
                    && x.Magic is null && x.Resonance is null && x.Depth is null && x.ActiveSkillGrant is null && x.SkillGroupGrant is null);
            var foundation = prerequisites.Preview(new(prerequisite.Binding, ranks)
            { HeritageSelectionId = heritage.SelectionId, TalentSelectionId = talent.SelectionId }).Value!;
            Verify.Equal(CharacterCreationFoundationOutcomes.Success, prerequisites.Confirm(new(foundation.Binding,
                ranks, foundation.PreviewDigest, true) { HeritageSelectionId = heritage.SelectionId, TalentSelectionId = talent.SelectionId }).Outcome);
            var attributes = new CharacterCreationAttributesService(store, resolver);
            var attributePreview = attributes.Preview(new(attributes.Load(new(id)).Value!.Binding, [])).Value!;
            Verify.Equal(CharacterCreationFoundationOutcomes.Success, attributes.Confirm(new(attributePreview.Binding,
                [], attributePreview.PreviewDigest, true)).Outcome);
            var skills = new CharacterCreationSkillsService(store, resolver);
            var skillState = skills.Load(new(id)).Value!;
            var native = skillState.Authority.KnowledgeSkills.First(x => x.CanBeNativeLanguage);
            CharacterCreationSkillAllocation[] allocations = [new(native.SourceSkillId, CharacterCreationSkillKinds.Knowledge, null, null, true)];
            var athletics = skillState.Authority.SkillGroups.Single(group => group.Name == "Athletics");
            var stealth = skillState.Authority.SkillGroups.Single(group => group.Name == "Stealth");
            CharacterCreationSkillGroupAllocation[] groups = [new(athletics.GroupId, 1), new(stealth.GroupId, 1)];
            var skillPreview = skills.Preview(new(skillState.Binding, allocations, groups)).Value!;
            Verify.Equal(CharacterCreationFoundationOutcomes.Success, skills.Confirm(new(skillPreview.Binding,
                allocations, groups, skillPreview.PreviewDigest, "skills-import10101", true)).Outcome);
            var qualities = new CharacterCreationQualitiesService(store, resolver, prerequisites, attributes);
            var qualityPreview = qualities.Preview(new(qualities.Load(new(id)).Value!.Binding, [])).Value!;
            Verify.Equal(CharacterCreationFoundationOutcomes.Success, qualities.Confirm(new(qualityPreview.Binding,
                [], qualityPreview.PreviewDigest, "qualities-import10101", Guid.NewGuid(), true)).Outcome);
            var resources = new CharacterCreationResourcesService(store, resolver);
            var resourceState = resources.Load(new(id)).Value!;
            var zeroKarma = resourceState.Options.Single(x => x.IsEnabled && x.KarmaInvestment == 0);
            var resourcePreview = resources.Preview(new(resourceState.Binding, zeroKarma.OptionId)).Value!;
            Verify.Equal(CharacterCreationResourcesOutcomes.Applied, resources.Confirm(new(resourcePreview.Binding,
                zeroKarma.OptionId, resourcePreview.PreviewDigest, "resources-import10101", true)).Outcome);
            var gear = new CharacterCreationGearService(store, resolver);
            var gearPreview = gear.Preview(new(gear.Load(new(id)).Value!.Binding, [])).Value!;
            Verify.Equal(CharacterCreationGearOutcomes.Applied, gear.Confirm(new(gearPreview.Binding,
                [], gearPreview.PreviewDigest, "gear-import10101", true)).Outcome);
            var finalizer = new CharacterCreationFinalizationService(store, queries, prerequisites, attributes, skills, qualities,
                new CharacterCreationMagicResonanceService(store, resolver), resources, gear, resolver);
            var state = finalizer.Load(new(id)).Value!;
            Verify.True(state.CanReview, string.Join(",", state.Blockers));
            Verify.True(state.Steps.All(step => step.IsComplete));
            Verify.Equal(CharacterCreationBuildMethods.Priority, state.Binding.BuildMethod);
            var source = resolver.TryCreateContext(store.Get(id).Value!.Document.Content);
            Verify.NotNull(source);
            Verify.True(source!.TryResolveCreationDefaultStartingNuyen(out var cash));
            Verify.NotNull(cash);
            var reviewed = finalizer.Review(new(state.Binding) { StartingCash = new(cash!.AuthorityDigest, cash.Dice) });
            Verify.NotNull(reviewed.Value, string.Join(",", reviewed.Blockers));
            var review = reviewed.Value!;
            Verify.True(review.CanConfirm, string.Join(",", review.Blockers));
            Verify.NotNull(review.Plan);
            var applied = finalizer.Confirm(new(state.Binding, review.PreviewDigest,
                review.Plan!.PlanDigest, "priority-import10101", true) { StartingCash = review.Plan.StartingCash });
            Verify.Equal(CharacterCreationFinalizationOutcomes.Applied, applied.Outcome, string.Join(",", applied.Blockers));
            string xml = store.Get(id).Value!.Document.Content;
            character = XElement.Parse(xml);
            Verify.Equal("True", character.Element("created")!.Value);
            Verify.Equal(CharacterCreationBuildMethods.Priority, character.Element("buildmethod")!.Value);
            Verify.Equal(CharacterCreationBootstrapProfiles.PrioritySettingsProfileId, character.Element("settings")!.Value);
            Verify.True(character.Element("customdatadirectorynames")!.Elements("directoryname").Select(x => x.Value)
                .SequenceEqual(new[] { "Seed9967", "First", "Second" }), "Selected fixture sources changed.");
            // This complete finalized XML is a synthetic import, without native creation receipts.
            // Give the imported Career runner a budget before its first retained-source admission.
            character.Element("karma")!.Value = "40";
            return character.ToString(SaveOptions.DisableFormatting);
        }
        finally { Directory.Delete(directory, true); }
    }

}
