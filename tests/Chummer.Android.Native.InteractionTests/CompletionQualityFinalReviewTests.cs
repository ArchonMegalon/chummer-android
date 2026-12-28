using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;
using Chummer.Run.Contracts.Completion;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCompletionQualityFinal8535Async(string contentRoot)
    {
        AssertCompletionVehicleOfferIdentity();
        // Real Core character, policy, quote and planner; synthetic authenticated
        // transport inputs. SkillLimits proves this review boundary only. It is
        // explicitly not all-domain Complete or native linked-account acceptance.
        using var source = new NativeCompletionPolicySource(contentRoot);
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(source.ContentRoot, linkedOwners: owners,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true);
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        await HydrateFinalizationOwnerAsync(runtime, owners, before);
        var files = CompletionFiles(runtime);
        var loaded = await runtime.Coordinator.LoadCreationCompletionConsumerPolicyInputsAsync();
        Require(loaded.Value is not null, "SETUP real scoped inputs unavailable: " + string.Join(",", loaded.Blockers));
        var inputs = loaded.Value!;
        var intent = CompletionIntent(owners.Capture(), inputs);
        var setup = CompletionOodaPreparation.PrepareMissingOnly(inputs, intent,
            CharacterCreationPolicyRequirement.SkillLimits, inputs.EffectivePolicy!.PolicyDigest);
        Require(setup.Value is not null, "SETUP shared scoped preparation unavailable: " + string.Join(",", setup.Blockers));
        var prepared = setup.Value!;
        var baseline = prepared.AuthorizedBaseline;
        // Fixture only: turn a real Core example into explicit synthetic advice.
        // The production review has no fill, fallback or provider-generation path.
        var example = CharacterCreationCompletionPlanner.Plan(inputs, baseline with
        {
            Attributes = baseline.Attributes with { FillRemainingPoints = true },
            Skills = baseline.Skills with { FillRemainingPoints = true }
        });
        Require(example.Value is not null, "SETUP Core example unavailable.");
        var plan = example.Value!;
        // The final review and the Skip action must agree about the existing
        // choices, even if the ordinary stage has a stale or empty draft.
        string guts = inputs.Lifestyles.Qualities.Authority.Options.Single(q => q.Name == "Guts").OptionId;
        var saved = new CharacterCreationCompositeBaseline(inputs.SnapshotDigest, 1,
            plan.Selections with { QualityOptionIds = [guts] });
        var prior = inputs.Lifestyles.Qualities.SelectedOptionIds;
        var reopened = inputs with
        {
            Skills = inputs.Skills with { Attributes = inputs.Skills.Attributes with { CompositeBaseline = saved } }
        };
        Require(RunnerSessionCoordinator.RetainedCompletionQualityIds(inputs).SequenceEqual(prior)
            && RunnerSessionCoordinator.RetainedCompletionQualityIds(reopened).SequenceEqual(new[] { guts }),
            "The reviewed Guts selection was replaced by the ordinary stage.");
        var cleared = reopened with
        {
            Skills = reopened.Skills with
            {
                Attributes = reopened.Skills.Attributes with
                {
                    CompositeBaseline = saved with { Selections = saved.Selections with { QualityOptionIds = [] } }
                }
            },
            Lifestyles = reopened.Lifestyles with
            {
                Qualities = reopened.Lifestyles.Qualities with { SelectedOptionIds = [guts] }
            }
        };
        Require(RunnerSessionCoordinator.RetainedCompletionQualityIds(cleared).Count == 0,
            "An explicitly empty reviewed selection restored a stale ordinary quality.");
        var request = baseline with
        {
            Attributes = baseline.Attributes with { Targets = plan.Attributes!.Preview.Attributes
                .Where(a => baseline.Attributes.PermittedAttributeOrder.Contains(a.AttributeId))
                .Select(a => new CharacterCreationAttributeCompletionTarget(a.AttributeId, a.UnaugmentedCurrent)).ToArray() },
            Skills = baseline.Skills with { Targets = plan.Selections.GroupAllocations
                .Select(a => new CharacterCreationSkillCompletionRatingTarget(CharacterCreationSkillCompletionKinds.Group, a.GroupId, a.Rating))
                .Concat(plan.Selections.SkillAllocations.Where(a => !a.IsNativeLanguage && a.Rating is not null)
                    .Select(a => new CharacterCreationSkillCompletionRatingTarget(a.Kind, a.SourceSkillId, a.Rating!.Value))).ToArray() }
        };
        var scope = Enum.GetValues<CompletionOodaAspect>().Select(aspect => new CompletionOodaScope(aspect,
            aspect is CompletionOodaAspect.Weapons or CompletionOodaAspect.Armor or CompletionOodaAspect.Ammunition
                or CompletionOodaAspect.Augmentations or CompletionOodaAspect.VehiclesAndDrones or CompletionOodaAspect.Identity
                ? CompletionOodaRequirement.Preserved : CompletionOodaRequirement.Evaluate)).ToArray();
        string scopeDigest = CompletionOodaScopeIdentity.Compute(inputs, prepared.Intent, baseline, scope);
        string decision = QualityDecision8535(request, scopeDigest, scope);
        var observation = new CompletionOodaObservation(scopeDigest, 1, inputs.SnapshotDigest,
            prepared.Intent.ArchetypeId, prepared.Intent.Concept, prepared.Intent.SecondaryRole, prepared.Intent.PlayStyle, scope, [])
            { Inputs = inputs, AuthorizedBaseline = baseline };
        Require(CompletionOodaDecisionReader.TryReadCandidateAdvice(System.Text.Encoding.UTF8.GetBytes(decision), observation,
            "candidate-1", out var parsed, out var issue), "SETUP candidate grammar invalid: " + issue);
        request = parsed!.Request;
        Require(CompletionOodaRuntime.ValidateAdviceCandidate(inputs, prepared.Intent, baseline, scope, parsed) is null,
            "SETUP explicit candidate lacks original permissions.");
        var i = prepared.Intent;
        var open = new CompletionRoundRequest("chummer.completion-round/v1", "quality-final-test", Guid.NewGuid().ToString("N"),
            new(new(runtime.Id.Value, 7, new string('a', 64), new string('b', 64)), "skill-limits-review",
                new(i.ArchetypeId, i.Concept, i.SecondaryRole, i.PlayStyle, i.Reserves.Karma, i.Reserves.Nuyen,
                    i.MaximumAdditionalPurchaseSpend ?? 0, i.MaximumAdditionalPowerPointKarmaSpend ?? 0)
                    { NativeLanguageSourceId = i.NativeLanguageSourceId, PreferredTradition = i.PreferredTradition,
                        PreferredStream = i.PreferredStream, StartingLifestyleId = i.StartingLifestyleId }, new(4, 3, 600))
                { QualityReviewSchema = CompletionQualityBundleQuote.SchemaV1 });
        var paid = open with { Open = null, Round = 2, ExpectedVersion = 3 };
        var choice = new CompletionQualityBundleSelection("skip", inputs.SnapshotDigest,
            CompletionQualityBundleReview.CandidateDigest(request), inputs.Lifestyles.Qualities.SelectedOptionIds.ToArray(), [], []);
        var quoted = CompletionQualityBundleReview.Prepare(prepared, request, choice);
        Require(quoted.Quote?.CanConfirm == true && quoted.Plan is not null,
            "SETUP Core skip quote cannot confirm: " + string.Join(",", quoted.Blockers));
        var (command, response) = QualityFinalWire8535(open, choice, quoted.Quote!, decision);
        AssertQualityChoice8537(inputs, choice, quoted.Quote!, open, paid, command, response);
        bool current = true;
        int generation = 0;
        CompletionOodaReviewResult Review(CompletionRoundRequest saved, CompletionRoundResponse reply)
        {
            int captured = ++generation;
            return CompletionQualityFinalReview.Create(prepared, scope, open, paid, saved, reply,
                () => open.Open!.Selection, () => current && captured == generation);
        }
        var first = Review(command, response);
        Require(first.Outcome == CompletionOodaOutcome.ReadyForReview && first.Proposal is not null && first.Session is not null,
            "Fresh confirmed skip did not produce scoped Core review: " + string.Join(",", first.Blockers));
        Require(first.Proposal.RemoteAdvice is null && first.Proposal.Ooda is null
            && first.Proposal.RemoteQualityAdvice is { RetainedCandidateRound: 1, SelectionRound: 2 }
            && first.Proposal.Request.QualityOptionIds.SequenceEqual(choice.SelectedOptionIds)
            && first.Session.CreateReviewRequest().Value is not null,
            "Confirmed review fabricated local history or changed the accepted selection.");
        first.Session.Invalidate();
        var coldCommand = JsonSerializer.Deserialize<CompletionRoundRequest>(JsonSerializer.Serialize(command, RoundTestJson), RoundTestJson)!;
        var coldResponse = JsonSerializer.Deserialize<CompletionRoundResponse>(JsonSerializer.Serialize(response, RoundTestJson), RoundTestJson)!;
        var cold = Review(coldCommand, coldResponse);
        Require(cold.Outcome == CompletionOodaOutcome.ReadyForReview && cold.Session?.CreateReviewRequest().Value is not null,
            "Fresh Core review could not recover solely from original selectors and authenticated confirmation.");
        current = false;
        Require(cold.Session!.CreateReviewRequest().Value is null, "Changed host owner/source guard retained a review session.");
        current = true;
        Require(cold.Session.CreateReviewRequest().Value is null, "Restored host guard revived an invalidated session.");
        Console.WriteLine("PASS confirmed skip, cold comparison-data recovery, distinct provenance and monotonic host invalidation");

        foreach (var invalid in new[]
        {
            response with { CandidateAdvice = response.CandidateAdvice! with { CandidateRound = null } },
            response with { CandidateAdvice = response.CandidateAdvice! with { CandidateRound = 2 } },
            response with { Version = 7 },
            response with { QualityBundle = response.QualityBundle! with { LastOperation = response.QualityBundle.LastOperation! with
                { OperationId = "44444444444444444444444444444444" } } },
            response with { QualityBundle = response.QualityBundle! with { State = "awaiting-confirmation" } },
            response with { CandidateAdvice = response.CandidateAdvice! with { AcceptedQualities = choice with { Mode = "custom" } } }
        }) Require(Review(command, invalid).Proposal is null, "Unconfirmed/foreign retained metadata granted final review.");
        Require(Review(command with { Quality = command.Quality! with { ExplicitlyConfirmed = false } }, response).Proposal is null,
            "Missing player confirmation granted final review.");
        // A self-consistent server quote is insufficient if today's Core price differs.
        var changedQuote = quoted.Quote! with { PositiveBudget = quoted.Quote!.PositiveBudget with
            { Used = quoted.Quote.PositiveBudget.Used + 1 }, ReviewDigest = string.Empty };
        changedQuote = changedQuote with { ReviewDigest = CharacterCreationFinalizationDigest.Compute(changedQuote) };
        var changed = QualityFinalWire8535(open, choice, changedQuote, decision);
        var refused = Review(changed.Command, changed.Response);
        Require(refused.Proposal is null && refused.Blockers.Contains(CompletionQualityFinalReview.ReviewChanged),
            "An authenticated but changed quote bypassed fresh Core recomputation.");
        Console.WriteLine("PASS exact confirmation, retained candidate round, command receipt and freshly recomputed quote refusals");

        foreach (var type in new[] { CharacterCreationQualityType.Positive, CharacterCreationQualityType.Negative })
        {
            var option = inputs.Lifestyles.Qualities.Authority.Options.First(q => q.Type == type && q.IsSelectable
                && q.EligibilityIsExact && q.CountsAgainstKarma && !q.IsFreeOrGranted && !q.IsMetagenic
                && Math.Abs((long)q.KarmaCost) is > 0 and <= 6 && !choice.SelectedOptionIds.Contains(q.OptionId));
            var edited = choice with { Mode = "custom", SelectedOptionIds = choice.SelectedOptionIds.Append(option.OptionId).ToArray(),
                AcceptedNegativeOptionIds = type == CharacterCreationQualityType.Negative ? new[] { option.OptionId } : [] };
            var priced = CompletionQualityBundleReview.Prepare(prepared, request, edited);
            Require(priced.Quote?.CanConfirm == true, "SETUP edited Core quote cannot confirm: " + string.Join(",", priced.Blockers));
            var wire = QualityFinalWire8535(open, edited, priced.Quote!, decision);
            var reviewed = Review(wire.Command, wire.Response);
            Require(reviewed.Outcome == CompletionOodaOutcome.ReadyForReview && reviewed.Proposal is not null
                && reviewed.Proposal.Request.QualityOptionIds.SequenceEqual(edited.SelectedOptionIds)
                && reviewed.Proposal.Request.PermitNegativeQualityAdditions == (type == CharacterCreationQualityType.Negative)
                && reviewed.Proposal.RemoteQualityAdvice!.QualityReviewDigest == priced.Quote.ReviewDigest,
                "Explicit edited qualities did not reach the final Core request: " + string.Join(",", reviewed.Blockers));
            if (type == CharacterCreationQualityType.Negative)
            {
                Require(CompletionOodaRuntime.ValidateAdviceCandidate(inputs, prepared.Intent, baseline, scope,
                    parsed with { Request = reviewed.Proposal.Request }) is not null,
                    "Provider permission checks were loosened to accept player-only negative consent.");
            }
            var mutable = (string[])edited.SelectedOptionIds;
            mutable[^1] = "changed-after-confirmation";
            Require(reviewed.Session!.CreateReviewRequest().Value is null, "Mutable confirmed choice escaped the captured guard.");
            Console.WriteLine("PASS fresh scoped Core review applies exact player-confirmed " + type + " choice and refuses later mutation");
        }
        AssertCompletionFilesUnchanged(runtime, files);
        Console.WriteLine("PASS final Quality review leaves actual retained character/workspace files unchanged; no provider or Apply dispatched");
    }

    private static void AssertCompletionVehicleOfferIdentity()
    {
        // Synthetic quote rows exercise control identity only, not Core eligibility.
        // A purchase source alone does not identify the reviewed requirements.
        var source = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var offers = new[] { 2, 4 }.Select(seats =>
        {
            var needs = new CharacterCreationVehicleRequirements(CharacterCreationMobilityRequirement.OwnedTransport,
                CharacterCreationDroneRequirement.NotRequired, seats, 0, true);
            return new CompletionEquipmentVehicleOption(CharacterCreationFinalizationDigest.Compute(needs),
                "Synthetic transport offer", needs, [source], 9000m, 4, 0, 0);
        }).ToArray();
        Require(offers.Select(CreationCompletionPage.VehicleActionId).Distinct(StringComparer.Ordinal).Count() == 2,
            "Single-purchase offers sharing a source need distinct controls for their reviewed requirements.");
        var equipment = new CompletionEquipmentQuote(CharacterCreationFinalizationDigest.Compute(offers), [], offers, []);
        var first = CompletionEquipmentChoices.Choose(equipment, null, offers[0].Id);
        var next = CompletionEquipmentChoices.Choose(equipment, first, offers[1].Id);
        Require(CompletionEquipmentChoices.IsValid(next) && next.VehicleOptionId == offers[1].Id
            && first.VehicleOptionId == offers[0].Id && next.ChoicesDigest == equipment.ChoicesDigest,
            "Selecting the other control must retain its exact offered identity and quote binding.");
    }

    private static (CompletionRoundRequest Command, CompletionRoundResponse Response) QualityFinalWire8535(
        CompletionRoundRequest open, CompletionQualityBundleSelection choice, CompletionQualityBundleQuote quote, string decision)
    {
        var command = open with { Open = null, Quality = new("33333333333333333333333333333333", 1, choice, quote.ReviewDigest, true) };
        var response = QualityReply8532(open with { Open = null }, choice, 2, true);
        return (command, response with
        {
            QualityBundle = response.QualityBundle! with { Quote = quote, LastOperation = new(command.Quality!.OperationId,
                "quality-confirm", AndroidAccountLinkService.CompletionQualityCommandDigest(command.Quality), 2) },
            CandidateAdvice = response.CandidateAdvice! with { DecisionJson = decision, QualityReviewDigest = quote.ReviewDigest }
        });
    }

    private static string QualityDecision8535(CharacterCreationCompletionPlanRequest r, string scopeDigest,
        IReadOnlyList<CompletionOodaScope> scope)
        => new JsonObject
        {
            ["schema"] = CompletionOodaDecisionReader.Schema, ["scopeDigest"] = scopeDigest, ["round"] = 1,
            ["kind"] = "candidate", ["reason"] = "Synthetic scoped Core review fixture; no provider evidence.", ["candidateId"] = "candidate-1",
            ["coverage"] = JsonSerializer.SerializeToNode(scope.Select(row => new { aspect = row.Aspect.ToString(),
                disposition = row.Requirement == CompletionOodaRequirement.Evaluate ? "Evaluated" : "Preserved", reason = "Scoped fixture." })),
            ["choices"] = JsonSerializer.SerializeToNode(new
            {
                attributeTargets = r.Attributes.Targets, attributeKarmaTargets = r.Attributes.KarmaTargets ?? [],
                skillTargets = r.Skills.Targets, nativeLanguageSourceId = r.Skills.NativeLanguageSourceId,
                additionalSkillKarmaPurchases = Array.Empty<object>(), rankedTraditions = r.Magic.RankedTraditions,
                rankedStreams = r.Magic.RankedStreams, rankedSpells = r.Magic.RankedSpells,
                rankedComplexForms = r.Magic.RankedComplexForms, rankedAdeptPowers = r.Magic.RankedAdeptPowers,
                desiredTotalMysticAdeptPowerPoints = r.Magic.DesiredTotalMysticAdeptPowerPoints,
                additionalQualityOptionIds = Array.Empty<string>(), additionalContacts = Array.Empty<object>(),
                totalKarmaInvestment = r.TotalKarmaInvestment, purchaseTargets = Array.Empty<object>(), startingLifestyleId = r.StartingLifestyleId
            }, RoundTestJson)
        }.ToJsonString();
}
