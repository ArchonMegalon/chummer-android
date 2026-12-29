using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.LifeModules;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Creation;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    internal static Task RunCreationCompletionRecoveryAsync(string contentRoot)
        => CompletionCommittedReplyIsRecoveredAsync(contentRoot);

    internal static async Task RunCreationCompletionCoordinatorAsync(string contentRoot)
    {
        if (!Path.IsPathFullyQualified(contentRoot) || !Directory.Exists(Path.Combine(contentRoot, "data")))
            throw new ArgumentException("Supply the explicit canonical Core content root.", nameof(contentRoot));

        await CompletionPreparationDoesNotSaveAsync(contentRoot);
        await CompletionSelectedPolicyForwardedAsync(contentRoot);
        await CompletionExplicitApplySavesOnceAsync(contentRoot);
        await CompletionCommittedReplyIsRecoveredAsync(contentRoot);
        await CompletionQueuedOwnerAbaIsRejectedAsync(contentRoot);
        await CompletionUnknownApplyIsNotRepeatedAsync(contentRoot);
    }

    // Scoped fixture only: SkillLimits is not Complete coverage or a production
    // Finish Character mode. Real Core reads/planning/review/Apply run throughout;
    // the advisor supplies explicit fixture choices and never decides legality.
    private static async Task CompletionSelectedPolicyForwardedAsync(string contentRoot)
    {
        using var source = new NativeCompletionPolicySource(contentRoot);
        var owners = new ControlledLinkedOwner();
        var ui = new SynchronizationContext();
        CompletionServiceProbe? service = null;
        await using var runtime = new NativeRewardRuntime(source.ContentRoot, linkedOwners: owners,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true,
            completionServiceDecorator: actual => service = new(actual, ui) { ThrowAfterApply = true });
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        await HydrateFinalizationOwnerAsync(runtime, owners, before);
        var files = CompletionFiles(runtime);
        var legacyInputs = (await runtime.Coordinator.LoadCreationCompletionInputsAsync()).Value!;
        var legacyIntent = CompletionIntent(owners.Capture(), legacyInputs);
        var languages = legacyInputs.Skills.Authority.KnowledgeSkills.Where(row => row.CanBeNativeLanguage
            && row.SourceSkillId != legacyIntent.NativeLanguageSourceId)
            .OrderBy(row => row.SourceSkillId, StringComparer.Ordinal).ToArray();
        Require(languages.Length > 0, "SETUP: a distinct source-backed native language is required.");
        string nativeLanguageSourceId = languages[0].SourceSkillId;
        legacyIntent = legacyIntent with { NativeLanguageSourceId = nativeLanguageSourceId };
        var legacy = (await runtime.Coordinator.BuildCreationCompletionProposalAsync(legacyInputs, legacyIntent)).Value!;
        Require(legacy.Evaluation.Value is not null, "SETUP: real legacy fixture plan unavailable.");
        var loaded = await StartFromUiContext(ui, () => runtime.Coordinator.LoadCreationCompletionConsumerPolicyInputsAsync());
        Require(loaded.Outcome == CharacterCreationFoundationOutcomes.Success && loaded.Value?.EffectivePolicy?.Consumers is not null,
            "SETUP: Core04 consumer-policy observation unavailable: " + string.Join(",", loaded.Blockers));
        var inputs = loaded.Value!;
        Require(inputs.OriginalCharacter is null && inputs.RuleSourceExecutionSchema is null
            && inputs.RuleSourceCaptureDigest is null && inputs.SourcebookSelection is null,
            "SETUP: scoped consumer-policy fixture unexpectedly acquired execution pins.");
        var intent = CompletionIntent(owners.Capture(), inputs) with { NativeLanguageSourceId = nativeLanguageSourceId };
        var preparation = CompletionOodaPreparation.PrepareMissingOnly(inputs, intent,
            CharacterCreationPolicyRequirement.SkillLimits, inputs.EffectivePolicy!.PolicyDigest);
        var prepared = preparation.Value;
        Require(prepared is not null, "SETUP: scoped shared preparation unavailable: "
            + preparation.Outcome + ":" + string.Join(",", preparation.Blockers));
        var baseline = prepared!.AuthorizedBaseline;
        Require(baseline.Skills.NativeLanguageSourceId == nativeLanguageSourceId,
            "Shared preparation lost the explicit native-language source identity.");
        var legacyPlan = legacy.Evaluation.Value!;
        var candidate = legacy.Request with
        {
            InputsSnapshotDigest = inputs.SnapshotDigest,
            Attributes = baseline.Attributes with
            {
                Targets = legacyPlan.Attributes!.Preview.Attributes
                    .Where(row => baseline.Attributes.PermittedAttributeOrder.Contains(row.AttributeId))
                    .Select(row => new CharacterCreationAttributeCompletionTarget(row.AttributeId, row.UnaugmentedCurrent)).ToArray()
            },
            Skills = baseline.Skills with
            {
                Targets = legacyPlan.Selections.GroupAllocations.Select(row => new CharacterCreationSkillCompletionRatingTarget(
                    CharacterCreationSkillCompletionKinds.Group, row.GroupId, row.Rating))
                    .Concat(legacyPlan.Selections.SkillAllocations.Where(row => !row.IsNativeLanguage && row.Rating is not null)
                        .Select(row => new CharacterCreationSkillCompletionRatingTarget(row.Kind, row.SourceSkillId, row.Rating!.Value)))
                    .ToArray()
            },
            Magic = baseline.Magic,
            SkillKarmaPurchases = baseline.SkillKarmaPurchases,
            PolicyRequirement = baseline.PolicyRequirement,
            EffectivePolicyDigest = baseline.EffectivePolicyDigest
        };
        var scope = Enum.GetValues<CompletionOodaAspect>().Select(aspect => new CompletionOodaScope(aspect,
            aspect is CompletionOodaAspect.Weapons or CompletionOodaAspect.Armor or CompletionOodaAspect.Ammunition
                or CompletionOodaAspect.Augmentations or CompletionOodaAspect.VehiclesAndDrones or CompletionOodaAspect.Identity
                ? CompletionOodaRequirement.Preserved : CompletionOodaRequirement.Evaluate)).ToArray();
        bool current = true;
        var selected = await CompletionOodaPlanner.RunAsync(inputs, prepared.Intent, baseline, scope,
            new(3, 2, TimeSpan.FromSeconds(90)), new NativePolicyAdvisor(candidate), () => current);
        Require(selected.Outcome == CompletionOodaOutcome.ReadyForReview,
            "SETUP: canonical scoped candidate evaluation failed: " + selected.Reason);
        var unissuedInputs = runtime.Coordinator.RegisterCreationCompletionOodaResult(inputs with { }, prepared.Intent,
            baseline, scope, selected, () => current);
        Require(unissuedInputs.Proposal is null, "A copied observation acquired native issuance.");
        var handoff = await Task.Run(() => runtime.Coordinator.RegisterCreationCompletionOodaResult(inputs, prepared.Intent,
            baseline, scope, selected, () => current));
        Require(handoff.Outcome == CompletionOodaOutcome.ReadyForReview && handoff.Proposal is not null && handoff.Session is not null,
            "SETUP: shared selected-policy handoff unavailable: " + string.Join(",", handoff.Blockers));
        var proposal = handoff.Proposal!;
        AssertCreationOnlyCompletionPolicy(inputs, handoff);
        Require(CompletionOodaPreparation.PrepareMissingOnly(inputs, intent,
            CharacterCreationPolicyRequirement.Complete, inputs.EffectivePolicy!.PolicyDigest).Value is null,
            "Creation-only career coverage must not grant Complete authority.");

        var expected = selected.SelectedPlan!.Review.Request;
        Require(expected.Selections.SkillAllocations.Count > 1
            && expected.Selections.SkillAllocations.Count(row => row.IsNativeLanguage) == 1
            && expected.Selections.SkillAllocations.Any(row => row.SourceSkillId == nativeLanguageSourceId
                && row.Kind == CharacterCreationSkillKinds.Knowledge && row.IsNativeLanguage
                && row.Rating is null && row.SpecializationOptionId is null)
            && expected.Selections.SkillAllocations.Any(row => !row.IsNativeLanguage && row.Rating > 0)
            && expected.Selections.GroupAllocations.Any(row => row.Rating > 0)
            && expected.Selections.ChangeableSkillTargets.Count > 1,
            "SETUP: canonical selections must contain the requested native identity, rated skills, groups and ordered permissions.");
        string expectedBytes = JsonSerializer.Serialize(expected);
        Require(expected.EssenceResultSchema is null && expected.LifecycleResultSchema is null
            && JsonSerializer.Serialize(JsonSerializer.Deserialize<CharacterCreationCompletionReviewRequest>(expectedBytes))
                == expectedBytes,
            "Historical review acquired result versions or changed on serialization reopen.");
        using (var historicalWire = JsonDocument.Parse(expectedBytes))
            Require(!historicalWire.RootElement.TryGetProperty(nameof(expected.EssenceResultSchema), out _)
                && !historicalWire.RootElement.TryGetProperty(nameof(expected.LifecycleResultSchema), out _),
                "Historical review no longer omits unrequested result versions.");
        Require(expected.PolicyRequirement == CharacterCreationPolicyRequirement.SkillLimits
            && expected.EffectivePolicyDigest == inputs.EffectivePolicy.PolicyDigest,
            "SETUP: fixture did not retain a nonempty real policy binding.");
        var copiedCash = await runtime.Coordinator.LoadCreationCompletionStartingCashAsync(proposal with { });
        var copiedReview = await runtime.Coordinator.ReviewCreationCompletionAsync(proposal with { }, CompletionCash(runtime, before));
        Require(copiedCash.Value is null && copiedReview.Value is null && service!.CashCalls == 0 && service.ReviewCalls == 0,
            "An identical but unissued proposal reached cash or Review.");
        var cash = await StartFromUiContext(ui, () => runtime.Coordinator.LoadCreationCompletionStartingCashAsync(proposal));
        Require(cash.Outcome == CharacterCreationFoundationOutcomes.Success && cash.Value is not null,
            "Real selected-policy starting cash failed: " + string.Join(",", cash.Blockers));
        var choice = new CharacterCreationStartingCashChoice(cash.Value!.AuthorityDigest, cash.Value.Dice * 3);
        var final = await StartFromUiContext(ui, () => runtime.Coordinator.ReviewCreationCompletionAsync(proposal, choice));
        Require(final.Outcome == CharacterCreationFoundationOutcomes.Success && final.Value is not null,
            "Real selected-policy final review failed: " + string.Join(",", final.Blockers));
        AssertCompletionSkillRequest(expected, service!.LastCashProposal, "starting cash");
        AssertCompletionSkillRequest(expected, service.LastReviewProposal, "final review");
        AssertCompletionSkillRequest(expected, final.Value!.Proposal, "issued review");
        Require(JsonSerializer.Serialize(service!.LastCashProposal) == expectedBytes
            && JsonSerializer.Serialize(service.LastReviewProposal) == expectedBytes
            && JsonSerializer.Serialize(final.Value!.Proposal) == expectedBytes
            && final.Value.Projection.ReviewDigest == selected.SelectedPlan.Review.ReviewDigest
            && !ReferenceEquals(service.LastCashProposal!.Selections, proposal.Evaluation.Value!.Review.Request.Selections)
            && !ReferenceEquals(service.LastReviewProposal!.Selections, service.LastCashProposal.Selections),
            "Native cash/final Review dropped policy identity or aliased mutable selected choices.");

        var mutable = proposal.Evaluation.Value!.Review.Request.Selections.ChangeableAttributeIds as IList<string>;
        Require(mutable is { Count: > 0 }, "SETUP: selected proposal must expose a mutable caller collection.");
        string original = mutable![0];
        var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        Task<CharacterCreationFoundationResult<CharacterCreationStartingNuyenSource>> pendingCash;
        Task<CharacterCreationFoundationResult<CharacterCreationCompletionApplyReview>> pendingReview;
        int cashCalls = service.CashCalls, reviewCalls = service.ReviewCalls;
        await gate.WaitAsync();
        try
        {
            pendingCash = runtime.Coordinator.LoadCreationCompletionStartingCashAsync(proposal);
            pendingReview = runtime.Coordinator.ReviewCreationCompletionAsync(proposal, choice);
            Require(!pendingCash.IsCompleted && !pendingReview.IsCompleted, "SETUP: requests did not queue behind the workspace gate.");
            mutable[0] = "changed-after-queue";
        }
        finally { gate.Release(); }
        try
        {
            var rejectedCash = await pendingCash;
            var rejectedReview = await pendingReview;
            Require(rejectedCash.Value is null && rejectedReview.Value is null
                && service.CashCalls == cashCalls && service.ReviewCalls == reviewCalls,
                "A queued caller mutation reached Core cash or Review.");
        }
        finally { mutable[0] = original; }
        service.AfterReview = () => mutable[0] = "changed-during-review";
        try
        {
            var changed = await runtime.Coordinator.ReviewCreationCompletionAsync(proposal, choice);
            Require(changed.Value is null, "A proposal mutated during real Core review acquired native review issuance.");
        }
        finally { service.AfterReview = null; mutable[0] = original; }
        current = false;
        cashCalls = service.CashCalls;
        reviewCalls = service.ReviewCalls;
        Require((await runtime.Coordinator.LoadCreationCompletionStartingCashAsync(proposal)).Value is null
            && (await runtime.Coordinator.ReviewCreationCompletionAsync(proposal, choice)).Value is null
            && (await runtime.Coordinator.ApplyCreationCompletionAsync(final.Value!, "stale-policy-page", true)).Value is null
            && service.CashCalls == cashCalls && service.ReviewCalls == reviewCalls && service.ApplyCalls == 0,
            "The shared handoff lost its original page/input currentness guard.");
        current = true; // Test-controlled guard only; real callers retain a monotonic page generation.
        AssertCompletionFilesUnchanged(runtime, files);
        const string key = "native-selected-policy-lost-reply";
        var applied = await StartFromUiContext(ui, () => runtime.Coordinator.ApplyCreationCompletionAsync(final.Value!, key, true));
        Require(applied.Outcome == CharacterCreationFoundationOutcomes.Success && applied.Value is not null
            && service.ApplyCalls == 1 && JsonSerializer.Serialize(service.LastApplyRequest!.Proposal) == expectedBytes,
            "Selected policy did not survive real Apply and lost-reply receipt recovery.");
        AssertCompletionSkillRequest(expected, service.LastApplyRequest!.Proposal, "Apply");
        var repeat = await runtime.Coordinator.ApplyCreationCompletionAsync(final.Value!, key, true);
        var changedKey = await runtime.Coordinator.ApplyCreationCompletionAsync(final.Value!, key + "-other", true);
        Require(repeat.Value?.ReceiptDigest == applied.Value!.ReceiptDigest && changedKey.Value is null && service.ApplyCalls == 1,
            "Selected-policy receipt recovery redispatched Apply or accepted another key.");
        Require(JsonSerializer.Serialize(service.LastApplyRequest!.Proposal) == expectedBytes
            && service.LastApplyRequest.Proposal.EssenceResultSchema is null
            && service.LastApplyRequest.Proposal.LifecycleResultSchema is null
            && service.LastApplyRequest.Proposal.RuleSourceExecutionSchema == expected.RuleSourceExecutionSchema,
            "Historical lost-reply/retry replaced omitted results or changed the frozen request.");
        Require(owners.ActiveLeases == 0, "Selected-policy handoff retained an owner lease.");
        Console.WriteLine("PASS native selected policy survives cash, Review, Apply and receipt-only recovery; clones and stale inputs refuse");
    }

    private static void AssertCompletionSkillRequest(CharacterCreationCompletionReviewRequest expected,
        CharacterCreationCompletionReviewRequest? actual, string boundary)
    {
        Require(actual is not null
            && actual.Selections.SkillAllocations.SequenceEqual(expected.Selections.SkillAllocations)
            && actual.Selections.GroupAllocations.SequenceEqual(expected.Selections.GroupAllocations)
            && actual.Selections.ChangeableSkillTargets.SequenceEqual(expected.Selections.ChangeableSkillTargets),
            $"Native {boundary} changed ordered skill identities, native/rating/specialization values, groups or permissions.");
    }

    private static void AssertCreationOnlyCompletionPolicy(CharacterCreationCompletionReviewInputs inputs,
        CompletionOodaReviewResult handoff)
    {
        var policy = inputs.EffectivePolicy!;
        var legality = inputs.LoadoutLegalityPolicy;
        Require(legality is { MultiplyRestrictedCost: true, MultiplyForbiddenCost: true }
            && legality.HasCreationLifecycle(inputs.Skills.Binding.RawCharacterXmlDigest)
            && legality.SettingsProfileId == policy.SettingsProfileId
            && legality.RawProfileInputsDigest == policy.ProfileInputsDigest
            && legality.PolicyDigest == CharacterCreationLoadoutLegalityPolicy.ComputeDigest(legality)
            && JsonSerializer.Serialize(legality) == JsonSerializer.Serialize(policy.Consumers!.Domains!.Loadout!.LoadoutLegality),
            "SETUP: configured career switches lack actual Creation XML/profile binding.");
        Require(JsonSerializer.Serialize(policy) == JsonSerializer.Serialize(handoff.EffectivePolicy)
            && JsonSerializer.Serialize(policy) == JsonSerializer.Serialize(handoff.Proposal!.Ooda!.EffectivePolicy),
            "Native handoff changed the source-bound consumer policy.");

        CharacterCreationConsumerPolicyOperation[] careerOnly =
        [
            CharacterCreationConsumerPolicyOperation.LoadoutLegalityExclusions,
            CharacterCreationConsumerPolicyOperation.LoadoutLegalityMultiplierPricing
        ];
        foreach (var operation in careerOnly)
        {
            var row = handoff.EffectivePolicy!.Consumers!.Coverage.Single(row => row.Operation == operation);
            Require(row.Disposition == CharacterCreationConsumerPolicyDisposition.NotApplicable
                && row.Reason == CharacterCreationConsumerPolicyReason.CareerPurchaseOnly
                && !HasRemainingTask(operation),
                $"Creation-only {operation} was promoted to admission or retained as a false policy gap.");
        }
        var remaining = policy.Consumers!.Coverage.Where(row => !careerOnly.Contains(row.Operation)
            && row.Disposition != CharacterCreationConsumerPolicyDisposition.Admitted).ToArray();
        Require(remaining.Length > 0 && remaining.All(row => HasRemainingTask(row.Operation)),
            "The career-only exception hid an unrelated consumer policy gap.");

        bool HasRemainingTask(CharacterCreationConsumerPolicyOperation operation)
            => handoff.Proposal!.RemainingTasks.Any(task => task.StartsWith(
                $"completion.ooda.policy.consumer.{operation.ToString().ToLowerInvariant()}.", StringComparison.Ordinal));
    }

    private sealed class NativeCompletionPolicySource : IDisposable
    {
        public string ContentRoot { get; } = Directory.CreateTempSubdirectory("chummer-native-completion-policy-").FullName;

        public NativeCompletionPolicySource(string contentRoot)
        {
            try
            {
                string data = Directory.CreateDirectory(Path.Combine(ContentRoot, "data")).FullName;
                foreach (string path in Directory.EnumerateFiles(Path.Combine(contentRoot, "data"), "*.xml"))
                    File.Copy(path, Path.Combine(data, Path.GetFileName(path)));
                Require(CharacterCreationBootstrapProfiles.TryResolveCanonicalSettingsProfileId(
                    CharacterCreationBuildMethods.Priority, out string profileId), "SETUP: canonical settings profile unavailable.");
                string settingsPath = Path.Combine(data, CharacterCreationBootstrapProfiles.SettingsSourceFile(profileId));
                var document = XDocument.Load(settingsPath);
                var profile = document.Root!.Element("settings")!.Elements("setting")
                    .Single(row => (string?)row.Element("id") == profileId);
                // Amend the actual copied source before runtime/bootstrap. Core alone
                // issues authorities, lifecycle/profile digests and coverage from it.
                profile.SetElementValue("multiplyrestrictedcost", true);
                profile.SetElementValue("multiplyforbiddencost", true);
                document.Save(settingsPath);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose() => Directory.Delete(ContentRoot, recursive: true);
    }

    private sealed class NativePolicyAdvisor(CharacterCreationCompletionPlanRequest candidate) : ICompletionOodaAdvisor
    {
        public Task<CompletionOodaReply> NextAsync(CompletionOodaObservation observation, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var call = new CompletionOodaProviderCall("native-fixture", "no-provider", $"native-policy-{observation.Round}");
            return Task.FromResult(observation.Round == 1
                ? new CompletionOodaReply(observation.ScopeDigest, observation.Round, CompletionOodaReplyKind.Candidate, call,
                    new("scoped-native", candidate, observation.Scope.Select(row => new CompletionOodaCoverage(row.Aspect,
                        row.Requirement == CompletionOodaRequirement.Preserved ? CompletionOodaDisposition.Preserved : CompletionOodaDisposition.Evaluated,
                        "Fixture assertion; Core must evaluate.")).ToArray(), "Explicit fixture choices."))
                : new CompletionOodaReply(observation.ScopeDigest, observation.Round, CompletionOodaReplyKind.Select, call,
                    SelectedCandidateId: "scoped-native", ComparisonReason: "Scoped fixture, not Complete coverage."));
        }
    }

    private static async Task CompletionPreparationDoesNotSaveAsync(string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        var ui = new SynchronizationContext();
        CompletionReadProbe? reader = null;
        CompletionServiceProbe? service = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true,
            completionReaderDecorator: actual => reader = new(actual, ui),
            completionServiceDecorator: actual => service = new(actual, ui));
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        await HydrateFinalizationOwnerAsync(runtime, owners, before);
        var files = CompletionFiles(runtime);

        var loaded = await StartFromUiContext(ui, () => runtime.Coordinator.LoadCreationCompletionInputsAsync());
        Require(loaded.Outcome == CharacterCreationFoundationOutcomes.Success && loaded.Value is not null,
            "An actual unfinished runner could not load completion inputs: " + string.Join(",", loaded.Blockers));
        var inputs = loaded.Value!;
        Require(runtime.Coordinator.IsCreationCompletionInputsCurrent(inputs),
            "Completion did not retain the original owner-bound input read.");
        var intent = CompletionIntent(owners.Capture(), inputs);
        string inputBytes = JsonSerializer.Serialize(inputs);
        string intentBytes = JsonSerializer.Serialize(intent);
        var analysis = new List<CompletionAnalysisProgress>();
        var built = await StartFromUiContext(ui,
            () => runtime.Coordinator.BuildCreationCompletionProposalAsync(inputs, intent, progress: status =>
            {
                Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                    "Builder progress must originate from the background analysis, not a UI timer.");
                analysis.Add(status);
            }));
        AssertCompletionAnalysisSequence(analysis,
            [CompletionAnalysisStage.PreparingChoices, CompletionAnalysisStage.Skills, CompletionAnalysisStage.Magic,
                CompletionAnalysisStage.Attributes, CompletionAnalysisStage.Contacts, CompletionAnalysisStage.Karma,
                CompletionAnalysisStage.FinalBudgets, CompletionAnalysisStage.PreparingReview], completed: true);
        var withoutProgress = await runtime.Coordinator.BuildCreationCompletionProposalAsync(inputs, intent);
        Require(built.Value?.ProposalDigest == withoutProgress.Value?.ProposalDigest,
            "Ephemeral progress changed the proposal digest or recommendation.");
        await AssertCompletionAnalysisCancellationAsync(runtime, inputs, intent);
        Require(built.Value is { CanReview: true } proposal
            && runtime.Coordinator.IsCreationCompletionProposalCurrent(proposal)
            && proposal.AllocationPolicy == CompletionAllocationPolicy.MissingOnly
            && proposal.Intent.OwnerContext == owners.Capture()
            && proposal.Intent.InputsSnapshotDigest == inputs.SnapshotDigest,
            "The starter proposal lost its exact original input or owner: " + string.Join(",", built.Blockers));
        Require(JsonSerializer.Serialize(inputs) == inputBytes && JsonSerializer.Serialize(intent) == intentBytes,
            "Preparing a proposal mutated the caller's original inputs or intent.");
        int unavailableProgress = 0;
        var wrongSnapshot = await runtime.Coordinator.BuildCreationCompletionProposalAsync(
            inputs, intent with { InputsSnapshotDigest = new string('0', 64) }, progress: _ => unavailableProgress++);
        Require(wrongSnapshot.Value is null && wrongSnapshot.Outcome != CharacterCreationFoundationOutcomes.Success && unavailableProgress == 0,
            "Missing-only suggestions accepted intent for a different source-bound input snapshot.");
        Require(reader!.Calls > 0 && service!.ApplyCalls == 0,
            "Preparing a proposal must use the real reader without dispatching an Apply.");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        int readsBeforeCancellation = reader.Calls;
        Func<Task>[] canceledWork =
        [
            () => runtime.Coordinator.LoadCreationCompletionInputsAsync(canceled.Token),
            () => runtime.Coordinator.BuildCreationCompletionProposalAsync(inputs, intent, canceled.Token, _ => unavailableProgress++)
        ];
        foreach (var start in canceledWork)
        {
            try
            {
                await start();
                throw new InvalidOperationException("Already-canceled completion preparation was not canceled.");
            }
            catch (OperationCanceledException) when (canceled.IsCancellationRequested) { }
        }
        Require(reader.Calls == readsBeforeCancellation && unavailableProgress == 0,
            "Already-canceled completion preparation reached the Core reader.");
        AssertCompletionFilesUnchanged(runtime, files);
        Require(FinalizationDocumentDigest(new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!)
            == FinalizationDocumentDigest(before) && owners.ActiveLeases == 0,
            "Completion preparation changed the saved unfinished runner or retained an owner lease.");
        Console.WriteLine("PASS completion preparation keeps actual unfinished runner unchanged");
    }

    private static void AssertCompletionAnalysisSequence(IReadOnlyList<CompletionAnalysisProgress> events,
        CompletionAnalysisStage[] stages, bool completed)
    {
        Require(events.Select(row => row.Stage).Distinct().SequenceEqual(stages)
            && events[0].CompletedStages == 0
            && events.All(row => row.TotalStages == CompletionAnalysisProgress.MissingOnlyStageCount)
            && events.Zip(events.Skip(1)).All(pair => pair.Second.CompletedStages >= pair.First.CompletedStages
                && pair.Second.CompletedStages <= pair.First.CompletedStages + 1)
            && (events[^1].CompletedStages == CompletionAnalysisProgress.MissingOnlyStageCount) == completed,
            "Progress must follow real ordered phases, completing only after work returns.");
        var resources = events.Where(row => row.Stage is CompletionAnalysisStage.Attributes
            or CompletionAnalysisStage.Contacts or CompletionAnalysisStage.RulesAndBudgets or CompletionAnalysisStage.Equipment);
        Require(resources.Where(row => row.CompletedStages < 4).All(row => row.CompletedStages == 3),
            "Resource details must not invent within-phase progress or separate opaque Core completions.");
    }

    private static async Task AssertCompletionAnalysisCancellationAsync(NativeRewardRuntime runtime,
        CharacterCreationCompletionReviewInputs inputs, CompletionAssistantIntent intent)
    {
        // Cancellation/failure at the actual equipment boundary needs no timer
        // and must not publish resource completion, final budgets or a result.
        foreach (bool fail in new[] { false, true })
        {
            using var cancellation = new CancellationTokenSource();
            var events = new List<CompletionAnalysisProgress>();
            try
            {
                await runtime.Coordinator.BuildCreationCompletionProposalAsync(inputs,
                    intent with { MaximumAdditionalPurchaseSpend = decimal.MaxValue }, cancellation.Token, status =>
                    {
                        events.Add(status);
                        if (status.Stage != CompletionAnalysisStage.Equipment) return;
                        if (fail) throw new IOException("Synthetic analysis observer failure.");
                        cancellation.Cancel();
                    });
                throw new InvalidOperationException("Interrupted analysis returned a proposal.");
            }
            catch (OperationCanceledException) when (!fail && cancellation.IsCancellationRequested) { }
            catch (IOException) when (fail) { }
            AssertCompletionAnalysisSequence(events,
                [CompletionAnalysisStage.PreparingChoices, CompletionAnalysisStage.Skills, CompletionAnalysisStage.Magic,
                    CompletionAnalysisStage.Attributes, CompletionAnalysisStage.Contacts,
                    CompletionAnalysisStage.RulesAndBudgets, CompletionAnalysisStage.Equipment], completed: false);
            Require(events[^1].CompletedStages == 3,
                "A canceled or failed equipment phase was falsely counted as complete.");
        }
    }

    private static async Task CompletionExplicitApplySavesOnceAsync(string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        var ui = new SynchronizationContext();
        CompletionServiceProbe? service = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true,
            completionServiceDecorator: actual => service = new(actual, ui));
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        CloneFinalizationRecordFixture(runtime, ContactsOwnerA, before);
        owners.Set(ContactsOwnerA);
        await HydrateFinalizationOwnerAsync(runtime, owners, before);
        var files = CompletionFiles(runtime);
        var (inputs, proposal, review) = await PrepareCompletionReviewAsync(runtime, owners, ui, includePurchases: true);
        var plan = proposal.Evaluation.Value!;
        // Priority C gives this fresh mundane runner 28 active points. The
        // concentrated plan buys full ratings first. A single rank is useful
        // only for a trained-only skill, so two points stay available to edit.
        var active = plan.Skills!.Allocations.Where(row =>
            row.Kind == CharacterCreationSkillKinds.Active && row.Rating > 0).ToArray();
        var skillAuthority = inputs.Skills.Authority;
        Require(plan.Request.Skills.ConcentrateActiveSkills && plan.Request.Skills.ActivePointsToReserve == 0
            && active.Length == 6 && active.Count(row => row.Rating == skillAuthority.MaxActiveSkillRatingCreate) == 4
            && active.Count(row => row.Rating == 1 && !skillAuthority.ActiveSkills.Single(
                skill => skill.SourceSkillId == row.SourceSkillId).CanDefault) == 2,
            "The concentrated starter plan did not buy full ratings and trained-only unlocks.");
        Require(proposal.FillsRemainingResources && plan.Request.Attributes.FillRemainingPoints
            && plan.Request.Skills.FillRemainingPoints
            && plan.Attributes?.Preview.NormalPointBudget.Remaining == 0
            && plan.Attributes.Preview.SpecialPointBudget.Used > 0
            && plan.Skills.Preview.ActiveSkillPointBudget.Remaining == 2
            && plan.Skills.Preview.SkillGroupPointBudget.Remaining == 0
            && plan.Skills.Preview.KnowledgeSkillPointBudget.Remaining == 0,
            "The actual resource proposal did not preserve the expected independent point balances.");
        // Human Heritage A has more special points than Edge can legally use.
        // Do not claim every special point was spent or weaken its source cap.
        Require(plan.Selections.GroupAllocations.Any(row => row.Rating > 0)
            && plan.Selections.SkillAllocations.Any(row => row.IsNativeLanguage && row.Rating is null)
            && plan.Selections.Contacts.Count > 0 && plan.Selections.Gear.Count > 0
            && plan.Selections.Lifestyles.Count > 0 && plan.Selections.StartingLifestyleId is not null
            && plan.Review.Balances.RemainingNuyen >= 0 && plan.Review.Balances.RemainingCreationKarma >= 0,
            "The wire fixture must contain the real native-language, contact, home and gear proposal, not an empty starter.");
        AssertCompletionFilesUnchanged(runtime, files);

        const string key = "native-completion-explicit-once";
        var refused = await StartFromUiContext(ui,
            () => runtime.Coordinator.ApplyCreationCompletionAsync(review, key, explicitlyConfirmed: false));
        Require(refused.Value is null
            && refused.Blockers.Contains(CharacterCreationFinalizationBlockers.ExplicitConfirmationRequired)
            && service!.ApplyCalls == 0 && runtime.Coordinator.IsCreationCompletionReviewCurrent(review),
            "An unconfirmed completion reached Core or consumed the still-unconfirmed review.");
        AssertCompletionFilesUnchanged(runtime, files);

        var applied = await StartFromUiContext(ui,
            () => runtime.Coordinator.ApplyCreationCompletionAsync(review, key, explicitlyConfirmed: true));
        Require(applied.Outcome == CharacterCreationFoundationOutcomes.Success && applied.Value is not null,
            "Confirmed completion did not produce a durable receipt: " + string.Join(",", applied.Blockers));
        var receipt = applied.Value!;
        var coldStore = new FileWorkspaceStore(runtime.StateDirectory);
        var cold = coldStore.Get(ContactsOwnerA, runtime.Id).Value!;
        Require(service!.ApplyCalls == 1 && cold.ContentRevision == before.ContentRevision + 1
            && cold.SavedRevision == cold.ContentRevision
            && cold.Document.Content == review.Projection.CharacterXml
            && cold.Document.AuxiliaryState.CharacterCreationFinalizationReceipts?.Single().Receipt.ReceiptDigest
                == receipt.ReceiptDigest
            && receipt.ContentRevision == cold.ContentRevision && receipt.SavedRevision == cold.SavedRevision,
            "Completion did not atomically persist the reviewed character and one receipt at one new revision.");
        Require(runtime.Coordinator.State.Profile?.Created == true
            && runtime.Coordinator.IsCreationFinalizationReceiptCurrent(receipt),
            "A known completion receipt did not reopen the exact saved Career runner.");

        var committed = CompletionFiles(runtime);
        var repeat = await runtime.Coordinator.ApplyCreationCompletionAsync(review, key, explicitlyConfirmed: true);
        Require(service.ApplyCalls == 1
            && (repeat.Value is null || repeat.Value.ReceiptDigest == receipt.ReceiptDigest),
            "Reusing a consumed completion review dispatched another Apply or returned a different receipt.");
        AssertCompletionFilesUnchanged(runtime, committed);

        const int maximumBytes = 512 * 1024;
        var exported = new WorkspaceContinuationExportService(coldStore, owners).Export(owners.Capture(), runtime.Id);
        Require(exported.Success && exported.Value is not null,
            "The completed linked runner could not be exported: " + exported.Error);
        byte[] wire = WorkspaceContinuationCodec.Encode(exported.Value!, maximumBytes);
        Console.WriteLine($"Completion rich native proposal wire: bytes={wire.Length}, limit={maximumBytes}, "
            + $"attributes={plan.Selections.AttributeAllocations.Count}, skills={plan.Selections.SkillAllocations.Count}, "
            + $"groups={plan.Selections.GroupAllocations.Count}, contacts={plan.Selections.Contacts.Count}, "
            + $"homes={plan.Selections.Lifestyles.Count}, gear={plan.Selections.Gear.Count}.");
        Require(wire.Length <= maximumBytes
            && WorkspaceContinuationCodec.TryDecodeCandidate(wire, maximumBytes, out var decoded)
            && wire.SequenceEqual(WorkspaceContinuationCodec.Encode(decoded!, maximumBytes)),
            "The actual richer completion did not round-trip through the unchanged 512 KiB transport.");
        var authority = cold.Document.AuxiliaryState.CharacterCreationFinalizationArchive?.CompletionAuthority;
        Require(authority is { Schema: CharacterCreationCompletionAuthority.SchemaV3, SelectedReplay: not null,
                Inputs: null, BootstrapSourceSnapshot: null },
            "The richer completion did not retain its selected V3 replay authority.");

        var targetOwners = new ControlledLinkedOwner();
        targetOwners.Set(ContactsOwnerA);
        Require(targetOwners.Capture() != owners.Capture(), "The cold target must have a new owner lifetime.");
        var targetDirectory = Directory.CreateTempSubdirectory("chummer-completion-rich-continuation-");
        try
        {
            var targetStore = new FileWorkspaceStore(targetDirectory.FullName);
            var restore = new WorkspaceContinuationRestoreService(targetStore, targetOwners,
                runtime.Services.GetRequiredService<ICharacterSourceDataResolver>(),
                runtime.Services.GetRequiredService<ICharacterFileQueries>(),
                runtime.Services.GetRequiredService<ILifeModulesCatalogService>(), maximumBytes);
            using var restoreReview = restore.Review(targetOwners.Capture(), wire);
            Require(restoreReview.Result.Outcome == WorkspaceContinuationRestoreOutcome.Available
                && restoreReview.Result.Target is { Exists: false },
                "Rich continuation was not admitted for the fresh same-account store: "
                + JsonSerializer.Serialize(restoreReview.Result));
            var restored = restore.Confirm(restoreReview, explicitlyConfirmed: true);
            Require(restored.Outcome == WorkspaceContinuationRestoreOutcome.Applied && restored.Receipt is not null,
                "Rich continuation did not restore atomically: " + JsonSerializer.Serialize(restored));
            var reopenedStore = new FileWorkspaceStore(targetDirectory.FullName);
            var reopened = reopenedStore.Get(ContactsOwnerA, runtime.Id);
            Require(reopened.Success && reopened.Value is { } saved
                && saved.Document.Content == cold.Document.Content
                && saved.Document.AuxiliaryStateDigest == cold.Document.AuxiliaryStateDigest
                && saved.ContentRevision == cold.ContentRevision && saved.SavedRevision == cold.SavedRevision
                && saved.LocalHistory?.ImportedSnapshotDigest == exported.Value!.SnapshotDigest
                && saved.LocalHistory.LastRestore == restored.Receipt
                && !saved.CanReplayReceipt(receipt.ContentRevision)
                && !reopenedStore.Get(runtime.Id).Success
                && !reopenedStore.Get(ContactsOwnerB, runtime.Id).Success,
                "Cold linked recovery changed accepted choices or borrowed local/other-account replay authority.");
            var reexported = new WorkspaceContinuationExportService(reopenedStore, targetOwners)
                .Export(targetOwners.Capture(), runtime.Id);
            Require(reexported.Success && reexported.Value is not null
                && wire.SequenceEqual(WorkspaceContinuationCodec.Encode(reexported.Value, maximumBytes)),
                "Cold restored completion did not retain the exact exported bytes.");
            Require(targetOwners.ActiveLeases == 0, "Cold continuation restore retained an owner lease.");
        }
        finally { targetDirectory.Delete(recursive: true); }
        AssertCompletionFilesUnchanged(runtime, committed);
        Require(owners.ActiveLeases == 0, "Completion Apply retained an owner lease.");
        Console.WriteLine("PASS explicit rich completion saves once and cold-restores its linked 512 KiB continuation");
    }

    private static async Task CompletionCommittedReplyIsRecoveredAsync(string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        var ui = new SynchronizationContext();
        using var canceledAfterCommit = new CancellationTokenSource();
        CompletionServiceProbe? service = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true,
            completionServiceDecorator: actual => service = new(actual, ui)
            {
                ThrowAfterApply = true,
                CancelAfterCommit = canceledAfterCommit
            });
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        CloneFinalizationRecordFixture(runtime, ContactsOwnerA, before);
        owners.Set(ContactsOwnerA);
        await HydrateFinalizationOwnerAsync(runtime, owners, before);
        var (_, _, review) = await PrepareCompletionReviewAsync(runtime, owners, ui);
        const string key = "native-completion-committed-reply-lost";

        var recovered = await StartFromUiContext(ui,
            () => runtime.Coordinator.ApplyCreationCompletionAsync(review, key,
                explicitlyConfirmed: true, cancellationToken: canceledAfterCommit.Token));
        Require(canceledAfterCommit.IsCancellationRequested && service!.ApplyCalls == 1
            && recovered.Outcome == CharacterCreationFoundationOutcomes.Success && recovered.Value is not null,
            "A lost reply and post-commit cancellation hid the actual saved completion receipt.");
        var receipt = recovered.Value!;
        var coldRead = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id);
        Require(coldRead.Success && coldRead.Value is { } cold
            && cold.ContentRevision == before.ContentRevision + 1 && cold.SavedRevision == cold.ContentRevision
            && cold.Document.Content == review.Projection.CharacterXml
            && cold.Document.AuxiliaryState.CharacterCreationFinalizationReceipts?.Single().Receipt.ReceiptDigest
                == receipt.ReceiptDigest,
            "Receipt recovery did not match the one durable commit in the original linked owner partition.");
        var committed = CompletionFiles(runtime);

        // The first caller stopped waiting, but this is recovery of the exact
        // operation, not permission to allocate/finalize the character again.
        var reopened = await runtime.Coordinator.ApplyCreationCompletionAsync(review, key,
            explicitlyConfirmed: true);
        Require(reopened.Outcome == CharacterCreationFoundationOutcomes.Success
            && reopened.Value?.ReceiptDigest == receipt.ReceiptDigest && service.ApplyCalls == 1
            && runtime.Coordinator.State.Profile?.Created == true
            && runtime.Coordinator.IsCreationFinalizationReceiptCurrent(receipt),
            $"Recovering a committed completion did not reopen its exact Career state without replay: outcome={reopened.Outcome}; "
            + $"sameReceipt={reopened.Value?.ReceiptDigest == receipt.ReceiptDigest}; applies={service!.ApplyCalls}; "
            + $"created={runtime.Coordinator.State.Profile?.Created}; currentReceipt={runtime.Coordinator.IsCreationFinalizationReceiptCurrent(receipt)}; "
            + $"blockers={string.Join(',', reopened.Blockers)}; displayOwnerCurrent={runtime.Coordinator.State.DisplayOwnerContext == owners.Capture()}; "
            + $"sessionOwnerCurrent={runtime.Coordinator.State.Session.OwnerContext == owners.Capture()}; "
            + $"workspaceCurrent={runtime.Coordinator.State.WorkspaceId == receipt.WorkspaceId}; busy={runtime.Coordinator.State.IsBusy}");
        AssertCompletionFilesUnchanged(runtime, committed);
        Require(owners.ActiveLeases == 0, "Lost-reply completion recovery retained an owner lease.");
        Console.WriteLine("PASS committed completion survives lost reply and cancellation without replay");
    }

    private static async Task CompletionQueuedOwnerAbaIsRejectedAsync(string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        var ui = new SynchronizationContext();
        CompletionServiceProbe? service = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true,
            completionServiceDecorator: actual => service = new(actual, ui));
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        CloneFinalizationRecordFixture(runtime, ContactsOwnerA, before);
        CloneFinalizationRecordFixture(runtime, ContactsOwnerB, before);
        owners.Set(ContactsOwnerA);
        await HydrateFinalizationOwnerAsync(runtime, owners, before);
        var originalOwner = owners.Capture();
        var (inputs, proposal, review) = await PrepareCompletionReviewAsync(runtime, owners, ui);
        var files = CompletionFiles(runtime);
        var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        Task<CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>>? pending = null;
        bool queued = false;
        await gate.WaitAsync();
        try
        {
            pending = runtime.Coordinator.ApplyCreationCompletionAsync(review,
                "native-completion-owner-aba", explicitlyConfirmed: true);
            queued = !pending.IsCompleted;
            owners.Set(ContactsOwnerB);
            owners.Set(ContactsOwnerA);
        }
        finally { gate.Release(); }
        var rejected = await pending!.WaitAsync(TimeSpan.FromSeconds(30));
        Require(queued && owners.Capture() != originalOwner,
            "The completion regression did not queue across a real A->B->A owner generation change.");
        Require(rejected.Value is null && rejected.Outcome != CharacterCreationFoundationOutcomes.Success
            && service!.ApplyCalls == 0,
            "A queued completion borrowed the replacement owner generation and reached Core Apply.");
        Require(!runtime.Coordinator.IsCreationCompletionInputsCurrent(inputs)
            && !runtime.Coordinator.IsCreationCompletionProposalCurrent(proposal)
            && !runtime.Coordinator.IsCreationCompletionReviewCurrent(review),
            "Retained completion authority became current again after owner ABA.");
        int reviews = service.ReviewCalls;
        int cashReads = service.CashCalls;
        var staleCash = await runtime.Coordinator.LoadCreationCompletionStartingCashAsync(proposal);
        int staleProgress = 0;
        var staleBuild = await runtime.Coordinator.BuildCreationCompletionProposalAsync(inputs, proposal.Intent,
            progress: _ => staleProgress++);
        var staleReview = await runtime.Coordinator.ReviewCreationCompletionAsync(proposal,
            CompletionCash(runtime, before));
        Require(staleBuild.Value is null && staleReview.Value is null && staleCash.Value is null
            && service.ReviewCalls == reviews && service.CashCalls == cashReads && staleProgress == 0,
            "An old input or proposal was rebound into fresh authority after owner ABA.");
        AssertCompletionFilesUnchanged(runtime, files);
        Require(owners.ActiveLeases == 0, "Rejected completion retained an owner lease.");
        Console.WriteLine("PASS queued completion rejects original-owner ABA without touching any partition");
    }

    private static async Task CompletionUnknownApplyIsNotRepeatedAsync(string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        var ui = new SynchronizationContext();
        CompletionServiceProbe? service = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true,
            completionServiceDecorator: actual => service = new(actual, ui) { ThrowBeforeApply = true });
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        await HydrateFinalizationOwnerAsync(runtime, owners, before);
        var (_, _, review) = await PrepareCompletionReviewAsync(runtime, owners, ui);
        var files = CompletionFiles(runtime);
        const string key = "native-completion-unknown-once";
        var unknown = await StartFromUiContext(ui,
            () => runtime.Coordinator.ApplyCreationCompletionAsync(review, key, explicitlyConfirmed: true));
        Require(unknown.Outcome == "outcome-unknown" && unknown.Value is null
            && unknown.Blockers.Contains("creation-completion-apply-outcome-unknown") && service!.ApplyCalls == 1,
            "An ambiguous completion dispatch was not retained as an unknown outcome.");
        Require(!runtime.Coordinator.IsCreationCompletionReviewCurrent(review),
            "An ambiguously dispatched completion review remained an available mutation action.");

        var sameKey = await runtime.Coordinator.ApplyCreationCompletionAsync(review, key, explicitlyConfirmed: true);
        var otherKey = await runtime.Coordinator.ApplyCreationCompletionAsync(review, key + "-changed", explicitlyConfirmed: true);
        Require(sameKey.Value is null && otherKey.Value is null && service.ApplyCalls == 1,
            "A missing receipt or changed idempotency key replayed an uncertain mutation.");
        AssertCompletionFilesUnchanged(runtime, files);
        Require(owners.ActiveLeases == 0, "Unknown completion outcome retained an owner lease.");
        Console.WriteLine("PASS unknown completion dispatch cannot be replayed with the same or a new key");
    }

    private static async Task<(CharacterCreationCompletionReviewInputs Inputs, CompletionAssistantProposal Proposal,
        CharacterCreationCompletionApplyReview Review)> PrepareCompletionReviewAsync(
        NativeRewardRuntime runtime, ControlledLinkedOwner owners, SynchronizationContext ui, bool includePurchases = false)
    {
        var loaded = await StartFromUiContext(ui, () => runtime.Coordinator.LoadCreationCompletionInputsAsync());
        Require(loaded.Outcome == CharacterCreationFoundationOutcomes.Success && loaded.Value is not null,
            "SETUP: real unfinished completion inputs unavailable: " + string.Join(",", loaded.Blockers));
        var inputs = loaded.Value!;
        var intent = CompletionIntent(owners.Capture(), inputs);
        if (includePurchases) intent = intent with { MaximumAdditionalPurchaseSpend = decimal.MaxValue };
        var built = await StartFromUiContext(ui, () => runtime.Coordinator.BuildCreationCompletionProposalAsync(
            inputs, intent));
        Require(built.Value is { CanReview: true },
            "SETUP: actual starter proposal unavailable: " + string.Join(",", built.Blockers));
        var proposal = built.Value!;
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var read = owners.Current.IsLocalSingleUser ? store.Get(runtime.Id) : store.Get(owners.Current, runtime.Id);
        Require(read.Success && read.Value is not null,
            "SETUP: actual completion workspace unavailable from its original owner partition.");
        var cash = await StartFromUiContext(ui,
            () => runtime.Coordinator.LoadCreationCompletionStartingCashAsync(proposal));
        Require(cash.Outcome == CharacterCreationFoundationOutcomes.Success && cash.Value is not null,
            "SETUP: proposed lifestyle starting-cash authority unavailable: " + string.Join(",", cash.Blockers));
        var reviewed = await StartFromUiContext(ui,
            () => runtime.Coordinator.ReviewCreationCompletionAsync(proposal,
                new(cash.Value!.AuthorityDigest, cash.Value.Dice * 3)));
        Require(reviewed.Outcome == CharacterCreationFoundationOutcomes.Success && reviewed.Value is not null,
            "SETUP: Core did not admit the real starter proposal: " + string.Join(",", reviewed.Blockers));
        Require(runtime.Coordinator.IsCreationCompletionReviewCurrent(reviewed.Value!),
            "SETUP: Core review was not issued to the original native display.");
        return (inputs, proposal, reviewed.Value!);
    }

    private static CompletionAssistantIntent CompletionIntent(OwnerContextStamp owner,
        CharacterCreationCompletionReviewInputs inputs)
    {
        return new(owner, inputs.SnapshotDigest, CompletionAssistantRules.GeneralSurvivor,
            new([], []), new())
        {
            NativeLanguageSourceId = inputs.Skills.Authority.KnowledgeSkills
                .First(row => row.CanBeNativeLanguage).SourceSkillId
        };
    }

    private static CharacterCreationStartingCashChoice CompletionCash(NativeRewardRuntime runtime,
        WorkspaceStoredDocument stored)
    {
        var source = runtime.Services.GetRequiredService<ICharacterSourceDataResolver>()
            .TryCreateContext(stored.Document.Content);
        Require(source is not null, "SETUP: actual completion source context unavailable.");
        Require(source!.TryResolveCreationDefaultStartingNuyen(out var cash) && cash is not null,
            "SETUP: actual default starting-cash authority unavailable.");
        return new(cash!.AuthorityDigest, cash.Dice * 3);
    }

    private static Dictionary<string, string> CompletionFiles(NativeRewardRuntime runtime)
        => Directory.EnumerateFiles(runtime.StateDirectory, "*", SearchOption.AllDirectories)
            // FileWorkspaceStore takes an exclusive lease even for some reads.
            // Its temporary lock file is not part of the persisted runner.
            .Where(path => path != Path.Combine(runtime.StateDirectory, "workspaces", runtime.Id.Value + ".json.lock"))
            // Workspace invariance is separate from intentional host custody writes.
            .Where(path => !Path.GetRelativePath(runtime.StateDirectory, path)
                .StartsWith("completion-private" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .ToDictionary(path => Path.GetRelativePath(runtime.StateDirectory, path),
                path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);

    private static void AssertCompletionFilesUnchanged(NativeRewardRuntime runtime,
        IReadOnlyDictionary<string, string> expected)
    {
        var actual = CompletionFiles(runtime);
        Require(actual.Count == expected.Count && expected.All(pair =>
                actual.TryGetValue(pair.Key, out string? digest) && digest == pair.Value),
            "Completion changed saved files during a read, rejected action or receipt-only recovery.");
    }

    private sealed class CompletionReadProbe(IOwnerBoundCharacterCreationCompletionReader actual,
        SynchronizationContext ui) : IOwnerBoundCharacterCreationCompletionReader
    {
        public int Calls { get; private set; }

        public CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs> LoadCompletionInputs(
            OwnerContextStamp owner, CharacterCreationSkillsLoadRequest request, CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                "Completion inputs were read on the caller's UI context.");
            Calls++;
            return actual.LoadCompletionInputs(owner, request, cancellationToken);
        }

        public CharacterCreationFoundationResult<CharacterCreationRuleSourcePreparation> LoadCompletionInputsWithInitiativeSourceExecution(
            OwnerContextStamp owner, CharacterCreationSkillsLoadRequest request,
            bool includeLoadout = false, bool includeSourcebooks = false, CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                "Completion initiative inputs were read on the caller's UI context.");
            Calls++;
            return actual.LoadCompletionInputsWithInitiativeSourceExecution(
                owner, request, includeLoadout, includeSourcebooks, cancellationToken);
        }

        public CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs> LoadCompletionInputsWithLoadout(
            OwnerContextStamp owner, CharacterCreationSkillsLoadRequest request, CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                "Completion loadout inputs were read on the caller's UI context.");
            Calls++;
            return actual.LoadCompletionInputsWithLoadout(owner, request, cancellationToken);
        }
    }

    private class CompletionServiceProbe(IOwnerBoundCharacterCreationCompletionService actual,
        SynchronizationContext ui) : IOwnerBoundCharacterCreationCompletionService
    {
        public int DraftReviewCalls, DraftApplyCalls, DraftLookupCalls;
        public int CampaignDraftPreparations, CampaignApplyPreparations;
        public Action? BeforeCampaignDraftReview, AfterCampaignDraftReview;
        public bool ThrowBeforeDraftApply, ThrowAfterDraftApply, DraftLookupUnavailable, TamperDraftReceipt, TamperDraftLookup;
        public Action? AfterDraftApply, BeforeDraftLookup;
        public CharacterCreationCompletionDraftApplyRequest? LastDraftCommand;
        public CharacterCreationCompletionDraftReceiptLookup? LastDraftLookup;
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReview> ReviewDraft(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CharacterCreationCompletionReviewRequest proposal,
            CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Draft review ran on the UI context.");
            DraftReviewCalls++;
            return actual.ReviewDraft(owner, workspaceId, proposal, cancellationToken);
        }

        // The linked flow needs separate live admissions for preparation and completion.
        // Keep both phases on the actual owner-bound service and count only the final call as a write.
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftComputation> PrepareDraftReviewWithCampaign(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            CharacterCreationCompletionReviewRequest proposal, CharacterCreationCampaignExecutionContext campaign,
            CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Campaign draft work ran on the UI context.");
            CampaignDraftPreparations++;
            BeforeCampaignDraftReview?.Invoke();
            var result = actual.PrepareDraftReviewWithCampaign(owner, workspaceId, proposal, campaign, cancellationToken);
            AfterCampaignDraftReview?.Invoke();
            return result;
        }

        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReview> CompleteDraftReviewWithCampaign(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            CharacterCreationCompletionReviewRequest proposal, CharacterCreationCompletionDraftComputation computation,
            CharacterCreationCampaignExecutionContext campaign, CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Campaign draft work ran on the UI context.");
            DraftReviewCalls++;
            return actual.CompleteDraftReviewWithCampaign(owner, workspaceId, proposal, computation, campaign, cancellationToken);
        }

        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftApplyComputation> PrepareDraftApplyWithCampaign(
            OwnerContextStamp owner, CharacterCreationCompletionDraftApplyRequest request,
            CharacterCreationCampaignExecutionContext campaign, CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Campaign draft work ran on the UI context.");
            CampaignApplyPreparations++;
            return actual.PrepareDraftApplyWithCampaign(owner, request, campaign, cancellationToken);
        }

        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt> ApplyCalculatedDraftWithCampaign(
            OwnerContextStamp owner, CharacterCreationCompletionDraftApplyRequest request,
            CharacterCreationCompletionDraftApplyComputation computation,
            CharacterCreationCampaignExecutionContext campaign, CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Campaign draft work ran on the UI context.");
            DraftApplyCalls++;
            LastDraftCommand = request;
            return actual.ApplyCalculatedDraftWithCampaign(owner, request, computation, campaign, cancellationToken);
        }

        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt> ApplyDraft(
            OwnerContextStamp owner, CharacterCreationCompletionDraftApplyRequest request, CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Draft apply ran on the UI context.");
            DraftApplyCalls++;
            LastDraftCommand = request;
            if (ThrowBeforeDraftApply) throw new IOException("Injected uncertain draft dispatch without commit.");
            var result = actual.ApplyDraft(owner, request, cancellationToken);
            Require(result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null },
                "SETUP: the actual Core draft did not save: " + string.Join(",", result.Blockers));
            AfterDraftApply?.Invoke();
            if (ThrowAfterDraftApply) throw new IOException("Synthetic lost draft acknowledgement.");
            if (TamperDraftReceipt)
            {
                var changed = result.Value! with { CommandDigest = new string('a', 64) };
                changed = changed with { ReceiptDigest = CharacterCreationCompletionDraftRules.ReceiptDigest(changed) };
                return result with { Value = changed };
            }
            return result;
        }
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt> LookupDraft(
            OwnerContextStamp owner, CharacterCreationCompletionDraftReceiptLookup request, CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Draft lookup ran on the UI context.");
            DraftLookupCalls++;
            LastDraftLookup = request;
            BeforeDraftLookup?.Invoke();
            if (DraftLookupUnavailable) throw new IOException("Synthetic draft lookup outage.");
            var result = actual.LookupDraft(owner, request, cancellationToken);
            if (TamperDraftLookup && result.Value is { } receipt)
            {
                receipt = receipt with { CommandDigest = new string('a', 64) };
                return result with { Value = receipt with { ReceiptDigest = CharacterCreationCompletionDraftRules.ReceiptDigest(receipt) } };
            }
            return result;
        }

        public int CashCalls { get; protected set; }
        public CharacterCreationCompletionReviewRequest? LastCashProposal { get; protected set; }
        public CharacterCreationCompletionApplyRequest? LastApplyRequest { get; private set; }
        public Action? AfterReview { get; set; }
        public int ReviewCalls { get; protected set; }
        public CharacterCreationCompletionReviewRequest? LastReviewProposal { get; protected set; }
        public CharacterCreationStartingCashChoice? LastStartingCashChoice { get; protected set; }
        public int ApplyCalls { get; private set; }
        public bool ThrowBeforeApply { get; init; }
        public bool ThrowAfterApply { get; init; }
        public CancellationTokenSource? CancelAfterCommit { get; init; }

        public CharacterCreationFoundationResult<CharacterCreationStartingNuyenSource> LoadStartingCash(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CharacterCreationCompletionReviewRequest proposal,
            CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                "Completion starting-cash source read ran on the caller's UI context.");
            CashCalls++;
            LastCashProposal = proposal;
            return actual.LoadStartingCash(owner, workspaceId, proposal, cancellationToken);
        }

        public CharacterCreationFoundationResult<CharacterCreationStartingNuyenSource> LoadStartingCashWithCampaign(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CharacterCreationCompletionReviewRequest proposal,
            CharacterCreationCampaignExecutionContext campaign, CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                "Campaign starting-cash source read ran on the caller's UI context.");
            CashCalls++;
            LastCashProposal = proposal;
            return actual.LoadStartingCashWithCampaign(owner, workspaceId, proposal, campaign, cancellationToken);
        }

        public CharacterCreationFoundationResult<CharacterCreationCompletionApplyReview> Review(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CharacterCreationCompletionReviewRequest proposal,
            CharacterCreationStartingCashChoice startingCash, CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                "Completion Core review ran on the caller's UI context.");
            ReviewCalls++;
            LastReviewProposal = proposal;
            LastStartingCashChoice = startingCash;
            var result = actual.Review(owner, workspaceId, proposal, startingCash, cancellationToken);
            AfterReview?.Invoke();
            return result;
        }

        public CharacterCreationFoundationResult<CharacterCreationCompletionApplyReview> ReviewWithCampaign(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CharacterCreationCompletionReviewRequest proposal,
            CharacterCreationStartingCashChoice startingCash, CharacterCreationCampaignExecutionContext campaign,
            CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Campaign Core review ran on the UI context.");
            ReviewCalls++;
            LastReviewProposal = proposal;
            LastStartingCashChoice = startingCash;
            var result = actual.ReviewWithCampaign(owner, workspaceId, proposal, startingCash, campaign, cancellationToken);
            AfterReview?.Invoke();
            return result;
        }

        public CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt> Apply(
            OwnerContextStamp owner, CharacterCreationCompletionApplyRequest request,
            CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                "Completion Core Apply ran on the caller's UI context.");
            ApplyCalls++;
            LastApplyRequest = request;
            // The caller cannot infer whether a transport-style failure occurred
            // before or after storage. This fixture deliberately leaves no receipt.
            if (ThrowBeforeApply) throw new IOException("Injected uncertain completion dispatch.");
            var result = actual.Apply(owner, request, cancellationToken);
            if (ThrowAfterApply)
            {
                Require(result.Outcome == CharacterCreationFoundationOutcomes.Success && result.Value is not null,
                    "SETUP: the lost-reply fixture must commit successfully before losing its response.");
                CancelAfterCommit?.Cancel();
                throw new IOException("Injected response loss after durable completion.");
            }
            return result;
        }
    }

    private sealed class HostedCampaignServiceProbe : CompletionServiceProbe,
        ICharacterCreationCampaignReviewCalculation, ICharacterCreationCampaignCashCalculation
    {
        private readonly ICharacterCreationCampaignReviewCalculation reviewCalculation;
        private readonly ICharacterCreationCampaignCashCalculation cashCalculation;
        private readonly SynchronizationContext ui;

        public HostedCampaignServiceProbe(IOwnerBoundCharacterCreationCompletionService actual,
            SynchronizationContext ui) : base(actual, ui)
        {
            reviewCalculation = (ICharacterCreationCampaignReviewCalculation)actual;
            cashCalculation = (ICharacterCreationCampaignCashCalculation)actual;
            this.ui = ui;
        }

        public int CampaignReviewPreparations { get; private set; }

        public CharacterCreationFoundationResult<CharacterCreationCompletionReviewComputation> PrepareCompletionReviewWithCampaign(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            CharacterCreationCompletionReviewRequest proposal, CharacterCreationStartingCashChoice startingCash,
            CharacterCreationCampaignExecutionContext campaign, CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Campaign Core review preparation ran on the UI context.");
            CampaignReviewPreparations++;
            return reviewCalculation.PrepareCompletionReviewWithCampaign(owner, workspaceId, proposal, startingCash,
                campaign, cancellationToken);
        }

        public CharacterCreationFoundationResult<CharacterCreationCompletionApplyReview> CompleteCompletionReviewWithCampaign(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            CharacterCreationCompletionReviewRequest proposal, CharacterCreationStartingCashChoice startingCash,
            CharacterCreationCompletionReviewComputation computation,
            CharacterCreationCampaignExecutionContext campaign, CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Campaign Core review ran on the UI context.");
            ReviewCalls++;
            LastReviewProposal = proposal;
            LastStartingCashChoice = startingCash;
            var result = reviewCalculation.CompleteCompletionReviewWithCampaign(owner, workspaceId, proposal,
                startingCash, computation, campaign, cancellationToken);
            AfterReview?.Invoke();
            return result;
        }

        public CharacterCreationFoundationResult<CharacterCreationStartingCashComputation> PrepareStartingCashWithCampaign(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            CharacterCreationCompletionReviewRequest proposal, CharacterCreationCampaignExecutionContext campaign,
            CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                "Campaign starting-cash preparation ran on the caller's UI context.");
            CashCalls++;
            LastCashProposal = proposal;
            return cashCalculation.PrepareStartingCashWithCampaign(owner, workspaceId, proposal, campaign, cancellationToken);
        }

        public CharacterCreationFoundationResult<CharacterCreationStartingNuyenSource> CompleteStartingCashWithCampaign(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            CharacterCreationStartingCashComputation computation, CharacterCreationCampaignExecutionContext campaign,
            CancellationToken cancellationToken = default)
        {
            Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                "Campaign starting-cash completion ran on the caller's UI context.");
            return cashCalculation.CompleteStartingCashWithCampaign(owner, workspaceId, computation, campaign, cancellationToken);
        }
    }
}
