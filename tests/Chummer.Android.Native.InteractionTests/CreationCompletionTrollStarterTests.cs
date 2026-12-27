using Chummer.Android.Platform;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Desktop.Runtime;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Infrastructure.Xml;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;
using Chummer.Run.Contracts.Completion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // The hosted response is controlled. Core supplies the catalog, prices and saved state.
    internal static Task RunCreationStarterBuildAsync(string contentRoot, bool albinism)
    {
        Console.WriteLine("Troll Starter: Priority, Resources A, Heritage B, Attributes C, Skills D, Talent E; "
            + "STR natural maximum, BOD 9, primary Blades; authored Albinism=" + albinism);
        return RunCreationCompletionHostedDraftSelectionAsync(contentRoot,
            deselectOptionalQuality: false, trollAlbinism: albinism);
    }

    private sealed record TrollStarterBuild(WorkspaceStoredDocument Stored,
        CharacterCreationAttributesDraft Attributes, IReadOnlyList<CharacterCreationSkillAllocation> Skills,
        IReadOnlyList<string> QualityOptionIds, string BladesId);

    private static (CharacterCreationSkillAllocation[] Skills, string BladesId) PrepareTrollThroughSkills(
        NativeRewardRuntime runtime)
    {
        var services = runtime.Services;
        Require(CharacterCreationBootstrapProfiles.TryResolveCanonicalSettingsProfileId(
            CharacterCreationBuildMethods.Priority, out string profile), "Troll Starter: canonical Priority profile unavailable.");
        var created = services.GetRequiredService<ICharacterCreationBootstrapService>().Create(new(
            CharacterCreationBootstrapSchemas.RequestV1, CharacterCreationBootstrapStages.AwaitingFoundationSelection,
            "sr5", "Synthetic Troll Starter", "Synthetic Troll Starter", CharacterCreationBuildMethods.Priority, profile));
        Require(created.Outcome == CharacterCreationBootstrapOutcomes.Success && created.Value is not null,
            "Troll Starter bootstrap: " + created.Outcome);
        runtime.Id = created.Value!.WorkspaceId;

        // Resources A cannot share A with Heritage in Priority. Select the stock
        // Troll B leaf and distinct remaining ranks; never fabricate a metatype,
        // enable a disabled option, or substitute Sum-to-Ten/house rules.
        var prerequisites = services.GetRequiredService<ICharacterCreationPrerequisiteService>();
        var initial = prerequisites.Load(new(runtime.Id));
        Require(initial.Value is not null, "Troll Starter prerequisites: " + string.Join(",", initial.Blockers));
        var ranks = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [CharacterCreationPriorityCategoryIds.Resources] = "A",
            [CharacterCreationPriorityCategoryIds.Heritage] = "B",
            [CharacterCreationPriorityCategoryIds.Attributes] = "C",
            [CharacterCreationPriorityCategoryIds.Skills] = "D",
            [CharacterCreationPriorityCategoryIds.Talent] = "E"
        };
        var heritage = initial.Value!.Authority.Options.Single(row =>
            row.CategoryId == CharacterCreationPriorityCategoryIds.Heritage && row.Rank == "B")
            .HeritageOptions.SingleOrDefault(row => row.IsEnabled && row.MetatypeName == "Troll"
                && row.MetavariantSourceId is null && row.MetavariantName is null);
        Require(heritage is not null,
            "Troll Starter requires a stock Troll at Heritage B to retain Resources A; inspect stock prerequisite availability.");
        var talent = initial.Value.Authority.Options.Single(row =>
            row.CategoryId == CharacterCreationPriorityCategoryIds.Talent && row.Rank == "E")
            .TalentOptions.Single(row => row.IsEnabled
                && row.Value.Equals(CharacterCreationMagicResonanceKinds.Mundane, StringComparison.OrdinalIgnoreCase)
                && row.Magic is null && row.Resonance is null && row.Depth is null
                && row.ActiveSkillGrant is null && row.SkillGroupGrant is null);
        var prerequisitesPreview = prerequisites.Preview(new(initial.Value.Binding, ranks)
        { HeritageSelectionId = heritage!.SelectionId, TalentSelectionId = talent.SelectionId });
        Require(prerequisitesPreview.Value is { CanConfirm: true },
            "Troll Starter stock A/B/C/D/E prerequisites refused: " + string.Join(",", prerequisitesPreview.Blockers));
        var prerequisiteReceipt = prerequisites.Confirm(new(prerequisitesPreview.Value!.Binding, ranks,
            prerequisitesPreview.Value.PreviewDigest, ExplicitlyConfirmed: true)
        { HeritageSelectionId = heritage.SelectionId, TalentSelectionId = talent.SelectionId });
        Require(prerequisiteReceipt.Outcome == CharacterCreationFoundationOutcomes.Success,
            "Troll Starter prerequisite confirmation: " + string.Join(",", prerequisiteReceipt.Blockers));

        var attributes = services.GetRequiredService<ICharacterCreationAttributesService>();
        var attributeState = attributes.Load(new(runtime.Id));
        Require(attributeState.Value is not null, "Troll Starter attributes: " + string.Join(",", attributeState.Blockers));
        var strength = attributeState.Value!.Attributes.Single(row => row.AttributeId == "STR");
        var body = attributeState.Value.Attributes.Single(row => row.AttributeId == "BOD");
        Require(strength.Minimum == 5 && strength.Maximum == 10 && body.Minimum == 5 && body.Maximum == 10,
            "Troll Starter requires the stock unaugmented Troll ranges, not altered natural limits.");
        CharacterCreationAttributeAllocation[] allocations =
        [new("STR", strength.Maximum - strength.Minimum, 0), new("BOD", 9 - body.Minimum, 0)];
        string[] chosen = ["BOD", "STR"];
        var attributePreview = attributes.Preview(new(attributeState.Value.Binding, allocations)
        { PlayerChosenAttributeIds = chosen });
        Require(attributePreview.Value is { CanConfirm: true }
            && attributePreview.Value.NormalPointBudget.Used == 9,
            "Troll Starter STR 10/BOD 9 with nine player points refused: " + string.Join(",", attributePreview.Blockers));
        var attributeReceipt = attributes.Confirm(new(attributePreview.Value!.Binding, allocations,
            attributePreview.Value.PreviewDigest, true) { PlayerChosenAttributeIds = chosen });
        Require(attributeReceipt.Outcome == CharacterCreationFoundationOutcomes.Success,
            "Troll Starter attribute confirmation: " + string.Join(",", attributeReceipt.Blockers));

        var skills = services.GetRequiredService<ICharacterCreationSkillsService>();
        var skillState = skills.Load(new(runtime.Id));
        Require(skillState.Value is not null, "Troll Starter skills: " + string.Join(",", skillState.Blockers));
        var blades = CreationSkillsPhoneAuthority.AvailableActiveSkills(skillState.Value!).Single(row => row.Name == "Blades");
        var native = skillState.Value!.Authority.KnowledgeSkills.First(row => row.CanBeNativeLanguage);
        CharacterCreationSkillAllocation[] skillAllocations =
            [new(native.SourceSkillId, CharacterCreationSkillKinds.Knowledge, null, null, true)];
        var skillPreview = skills.Preview(new(skillState.Value.Binding, skillAllocations, []));
        Require(skillPreview.Value is { CanConfirm: true },
            "Troll Starter native language: " + string.Join(",", skillPreview.Blockers));
        var skillReceipt = skills.Confirm(new(skillPreview.Value!.Binding, skillAllocations, [],
            skillPreview.Value.PreviewDigest, "synthetic-troll-starter-skills", true));
        Require(skillReceipt.Outcome == CharacterCreationFoundationOutcomes.Success,
            "Troll Starter skill confirmation: " + string.Join(",", skillReceipt.Blockers));

        return (skillAllocations, blades.SourceSkillId);
    }

    // Albinism II has an additional cyberwarecontains predicate that cannot be
    // resolved by the current quality-only prerequisite grammar. Do not silently
    // substitute level I or treat the unsupported row as a successful preview.
    internal static async Task VerifyUnsupportedAlbinismPredicateAsync(string contentRoot)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true,
            creationPrerequisite: true, creationAttributes: true, creationSkills: true);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        PrepareTrollThroughSkills(runtime);
        var service = runtime.Services.GetRequiredService<ICharacterCreationQualitiesService>();
        var loaded = service.Load(new(runtime.Id));
        Require(loaded.Value is not null, "Troll quality catalog could not be loaded.");
        var state = loaded.Value!;
        var option = state.Authority.Options.Single(row =>
            row.SourceId == Guid.Parse("30eb56ed-b154-4748-a11f-415f03392113"));
        const string reason = "creation-qualities-requirement-projection-pending";
        Require(option is { Name: "Albinism II", Type: CharacterCreationQualityType.Negative,
                Rating: 1, KarmaCost: -8, EligibilityIsExact: false, IsSelectable: false, DisableReasonKey: reason },
            "Albinism II must disclose its unavailable Cybereyes prerequisite.");
        string ReadSaved()
        {
            var read = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id);
            Require(read.Success && read.Value is not null, "Troll draft unavailable after a fresh read.");
            return JsonSerializer.Serialize(read.Value);
        }
        var before = ReadSaved();
        var denied = service.Preview(new(state.Binding, [option.OptionId]));
        Require(denied.Outcome == CharacterCreationFoundationOutcomes.Blocked
            && denied.Value is { CanConfirm: false } && denied.Blockers.Contains(reason) && ReadSaved() == before,
            "An unverified Cybereyes prerequisite permitted preview or changed the saved runner.");
        Console.WriteLine("PASS unverified Albinism II prerequisite refused without changing the saved draft");
    }

    private static TrollStarterBuild PrepareTrollStarterBuild(NativeRewardRuntime runtime, bool albinism)
    {
        var (skillAllocations, bladesId) = PrepareTrollThroughSkills(runtime);
        var services = runtime.Services;
        var qualities = services.GetRequiredService<ICharacterCreationQualitiesService>();
        var qualityState = qualities.Load(new(runtime.Id));
        Require(qualityState.Value is not null, "Troll Starter qualities: " + string.Join(",", qualityState.Blockers));
        string[] qualityIds = [];
        if (albinism)
        {
            var sourceId = Guid.Parse("cb3afab7-03ab-400f-bb67-5a854b24418b");
            var option = qualityState.Value!.Authority.Options.Single(row => row.SourceId == sourceId);
            Require(option is { Name: "Albinism I", Type: CharacterCreationQualityType.Negative,
                    Rating: 1, KarmaCost: -4, IsSelectable: true, EligibilityIsExact: true,
                    CountsAgainstKarma: true, IsFreeOrGranted: false },
                "The real stock Albinism I selection is no longer available.");
            qualityIds = [option.OptionId];
        }
        var qualityPreview = qualities.Preview(new(qualityState.Value!.Binding, qualityIds));
        Require(qualityPreview.Value is { CanConfirm: true },
            "Troll Starter authored qualities refused (Albinism=" + albinism + "): " + string.Join(",", qualityPreview.Blockers));
        var qualityReceipt = qualities.Confirm(new(qualityPreview.Value!.Binding, qualityIds,
            qualityPreview.Value.PreviewDigest, "synthetic-troll-starter-qualities", Guid.NewGuid(), true));
        Require(qualityReceipt.Outcome == CharacterCreationFoundationOutcomes.Success,
            "Troll Starter quality confirmation: " + string.Join(",", qualityReceipt.Blockers));
        ConfirmActualFinalizationResources(runtime);
        var gear = services.GetRequiredService<ICharacterCreationGearService>();
        var gearState = gear.Load(new(runtime.Id));
        Require(gearState.Value is not null, "Troll Starter gear: " + string.Join(",", gearState.Blockers));
        var gearPreview = gear.Preview(new(gearState.Value!.Binding, []));
        Require(gearPreview.Value is not null, "Troll Starter empty gear: " + string.Join(",", gearPreview.Blockers));
        var gearReceipt = gear.Confirm(new(gearPreview.Value!.Binding, [], gearPreview.Value.PreviewDigest,
            "synthetic-troll-starter-gear", true));
        Require(gearReceipt.Outcome == CharacterCreationGearOutcomes.Applied,
            "Troll Starter gear confirmation: " + string.Join(",", gearReceipt.Blockers));
        var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id);
        Require(saved.Success && saved.Value is { } stored && stored.ContentRevision == stored.SavedRevision
            && stored.Document.AuxiliaryState.CharacterCreationAttributesDraft is not null,
            "Troll Starter requires a real saved Creation draft.");
        return new(saved.Value!, saved.Value!.Document.AuxiliaryState.CharacterCreationAttributesDraft!,
            skillAllocations, qualityIds, bladesId);
    }

    private static void SelectTrollStarterPrimarySkill(CreationCompletionPage page, TrollStarterBuild starter,
        CharacterCreationCompletionReviewInputs inputs)
    {
        var blades = inputs.Skills.Authority.ActiveSkills.Single(row => row.SourceSkillId == starter.BladesId);
        var picker = CompletionPageControl<Picker>(page, "creation-completion-primary-skill");
        int index = picker.ItemsSource.Cast<string>().ToList().IndexOf(
            SkillCatalogStrings.SkillName(blades.Kind, blades.SourceSkillId, blades.Name));
        Require(index > 0 && picker.IsEnabled && MinimalVisible(page).Contains(picker),
            "Troll Starter must offer primary Blades through the visible Street samurai picker.");
        picker.SelectedIndex = index;
        Require(!MinimalVisible(page).Any(row => row.AutomationId == "creation-completion-preview"),
            "The retired local Preview control returned; this target must use consented hosted Send.");
    }

    private static void AssertTrollStarterInputs(TrollStarterBuild starter,
        CharacterCreationCompletionReviewInputs inputs, string stage)
    {
        var prerequisite = inputs.Skills.Attributes.PrerequisiteDraft;
        Require(prerequisite is not null && prerequisite.BuildMethod == CharacterCreationBuildMethods.Priority
            && prerequisite.HeritageSelection?.MetatypeName == "Troll"
            && prerequisite.Assignments.Single(row => row.CategoryId == CharacterCreationPriorityCategoryIds.Resources).Rank == "A"
            && prerequisite.Assignments.Single(row => row.CategoryId == CharacterCreationPriorityCategoryIds.Heritage).Rank == "B",
            "Troll Starter lost its stock Priority/Troll B/Resources A prerequisites: " + stage);
        AssertTrollStarterAttributes(starter, inputs.Skills.Attributes.Attributes, stage);
        var selections = inputs.Skills.CompositeBaseline?.Selections;
        var retained = selections?.QualityOptionIds ?? inputs.Lifestyles.Qualities.SelectedOptionIds;
        Require(starter.QualityOptionIds.All(id => retained.Count(saved => saved == id) == 1)
            && retained.Where(id => inputs.Lifestyles.Qualities.Authority.Options.Single(row => row.OptionId == id)
                    .Type == CharacterCreationQualityType.Negative)
                .Order(StringComparer.Ordinal).SequenceEqual(starter.QualityOptionIds.Order(StringComparer.Ordinal)),
            "Troll Starter changed authored negative qualities: " + stage);
        var savedSkills = selections?.SkillAllocations ?? inputs.Skills.Allocations;
        Require(starter.Skills.All(skill => savedSkills.Count(row => row == skill) == 1),
            "Troll Starter changed the authored native language: " + stage);
        var chosen = selections?.PlayerChosenAttributeIds ?? inputs.Skills.Attributes.PendingDraft?.PlayerChosenAttributeIds;
        Require(chosen is not null && chosen.Contains("BOD") && chosen.Contains("STR"),
            "Troll Starter lost player-chosen attribute metadata: " + stage);
    }

    private static void AssertTrollStarterAttributes(TrollStarterBuild starter,
        IReadOnlyList<CharacterCreationAttributeProjection> attributes, string stage)
    {
        foreach (string id in new[] { "BOD", "STR" })
        {
            var original = starter.Attributes.Attributes.Single(row => row.AttributeId == id);
            var actual = attributes.Single(row => row.AttributeId == id);
            Require(actual.Current == original.Current && actual.Maximum == original.Maximum
                && actual.PriorityPointsSpent == original.PriorityPointsSpent && actual.KarmaLevels == original.KarmaLevels
                && actual.Current == (id == "STR" ? actual.Maximum : 9),
                "Troll Starter changed authored " + id + " rating, natural limit or point funding: " + stage);
        }
    }

    private static void AssertTrollStarterPrepared(TrollStarterBuild starter, CompletionOodaPreparedContext prepared)
    {
        Require(prepared.Intent.ArchetypeId == CompletionAssistantRules.StreetSamurai
            && prepared.Intent.RolePriority is { Kind: CompletionRolePriorityKind.PrimarySkill } priority
            && priority.SourceSkillId == starter.BladesId,
            "Troll Starter preparation lost the consented Street samurai/primary Blades intent.");
        AssertTrollStarterInputs(starter, prepared.Inputs, "hosted preparation");
        Require(!prepared.AuthorizedBaseline.Attributes.PermittedAttributeOrder.Contains("BOD")
            && !prepared.AuthorizedBaseline.Attributes.PermittedAttributeOrder.Contains("STR"),
            "Troll Starter authorized overwriting the user's Body/Strength allocation.");
    }

    private static void AssertTrollStarterReview(TrollStarterBuild starter, CreationCompletionPage page,
        CompletionAssistantProposal proposal, CharacterCreationCompletionDraftReview draft)
    {
        var plan = proposal.Evaluation.Value;
        Require(plan is not null && proposal.Evaluation.Blockers.Count == 0 && plan.Review.Blockers.Count == 0
            && draft.Review.Blockers.Count == 0 && draft.Review.Skills is not null
            && draft.Review.UpstreamBudget is not null,
            "Troll Starter must receive actual Core legal draft output before Apply: "
                + string.Join(",", proposal.Evaluation.Blockers.Concat(draft.Review.Blockers)));
        AssertTrollStarterAttributes(starter, draft.Review.Skills!.Attributes.Attributes, "Core draft review");
        foreach (string id in new[] { "BOD", "STR" })
            Require(plan!.Selections.AttributeAllocations.Single(row => row.AttributeId == id)
                == starter.Attributes.Allocations.Single(row => row.AttributeId == id),
                "Troll Starter candidate changed player-funded " + id + ".");
        Require(starter.QualityOptionIds.All(id =>
                draft.Review.UpstreamBudget!.Qualities.Qualities.Selections.Count(row => row.OptionId == id) == 1),
            "Troll Starter real legal review lost or duplicated authored Albinism.");
        var balances = plan!.Review.Balances;
        Require(balances is not null && balances.RemainingCreationKarma is >= 0 && balances.RemainingNuyen is >= 0,
            "Troll Starter requires actual nonnegative Core Karma/nuyen balances.");
        AssertMetric("KarmaBefore", "Creation Karma remaining", balances!.RemainingCreationKarma);
        AssertMetric("NuyenBefore", "Creation nuyen remaining", balances.RemainingNuyen);
        Require(CompletionPageControl<Button>(page, "creation-completion-apply-draft").IsEnabled,
            "Troll Starter legal review did not expose Apply starter suggestions.");

        void AssertMetric(string key, string fallback, decimal? amount)
        {
            string caption = CreationCompletionPage.Copy(key, fallback);
            string value = amount?.ToString("0.##", CultureInfo.CurrentCulture) ?? "—";
            var metrics = MinimalVisible(page).OfType<Grid>().Where(grid => grid.Children.OfType<Label>()
                .Any(label => Grid.GetColumn(label) == 0 && label.Text == caption)).ToArray();
            Require(metrics.Length == 1 && metrics[0].Children.OfType<Label>()
                .Any(label => Grid.GetColumn(label) == 1 && label.Text == value),
                "Troll Starter visible " + caption + " differs from real Core output.");
        }
    }

    private static string TrollStarterFailure(CreationCompletionPage page, NativeQualityPeerCounters peer,
        CompletionServiceProbe service, string stage)
        => "Troll Starter blocked at " + stage + "; page blockers="
            + string.Join(",", DraftPageField<IReadOnlyList<string>>(page, "_blockers"))
            + $"; synthetic Open={peer.OpenCalls}, rounds={peer.RoundCalls}, quality confirms={peer.QualityConfirmCalls}, "
            + $"Core draft reviews={service.DraftReviewCalls}, draft applies={service.DraftApplyCalls}. "
            + "Preview stages=" + JsonSerializer.Serialize(page.PreviewObservations) + ". "
            + "Inspect the reported Core/preparation boundary; retain stock prerequisites, consent and original-request custody.";
}
