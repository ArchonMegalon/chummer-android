using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;

namespace Chummer.Android.Native;

[Flags]
internal enum StarterGroup { None = 0, Attributes = 1, Skills = 2, Qualities = 4, Spells = 8 }

// Captured once, with the original hosted proposal. Only the choice of groups crosses
// the control boundary. The UI cannot submit replacements, prices or new skill IDs.
internal sealed record StarterBaseline(
    IReadOnlyList<CharacterCreationAttributeAllocation> Attributes,
    IReadOnlyList<CharacterCreationSkillAllocation> Skills,
    IReadOnlyList<CharacterCreationSkillGroupAllocation> Groups,
    IReadOnlyList<CharacterCreationSkillKarmaPurchase>? Purchases,
    IReadOnlyList<string> Qualities,
    IReadOnlyList<CharacterCreationMagicResonanceOptionIdentity> Spells)
{
    internal static StarterBaseline Capture(CharacterCreationCompletionReviewInputs inputs)
    {
        var retained = inputs.CompositeBaseline?.Selections;
        return new(inputs.Skills.Attributes.Attributes.Select(row =>
                new CharacterCreationAttributeAllocation(row.AttributeId, row.PriorityPointsSpent, row.KarmaLevels)).ToArray(),
            inputs.Skills.Allocations.ToArray(), inputs.Skills.GroupAllocations.ToArray(),
            retained?.SkillKarmaPurchases?.ToArray() ?? (inputs.Skills.KarmaPurchasePolicy is null ? null : []),
            (retained?.QualityOptionIds ?? inputs.Lifestyles.Qualities.SelectedOptionIds).ToArray(),
            (retained?.MagicSelections ?? inputs.Magic.Selections).Spells.ToArray());
    }

    internal StarterGroup Changes(CharacterCreationCompletionReviewRequest request)
    {
        var proposed = request.Selections;
        var result = StarterGroup.None;
        if (request.AttributesReplacement is null && !Attributes.OrderBy(a => a.AttributeId, StringComparer.Ordinal).SequenceEqual(
                proposed.AttributeAllocations.OrderBy(a => a.AttributeId, StringComparer.Ordinal)))
            result |= StarterGroup.Attributes;
        if (!Skills.OrderBy(a => a.SourceSkillId, StringComparer.Ordinal).SequenceEqual(
                proposed.SkillAllocations.OrderBy(a => a.SourceSkillId, StringComparer.Ordinal))
            || !Groups.OrderBy(a => a.GroupId, StringComparer.Ordinal).SequenceEqual(
                proposed.GroupAllocations.OrderBy(a => a.GroupId, StringComparer.Ordinal))
            || !(Purchases ?? []).SequenceEqual(proposed.SkillKarmaPurchases ?? []))
            result |= StarterGroup.Skills;
        if (!Qualities.Order(StringComparer.Ordinal).SequenceEqual(proposed.QualityOptionIds.Order(StringComparer.Ordinal)))
            result |= StarterGroup.Qualities;
        if (!Spells.OrderBy(a => a.SourceId, StringComparer.Ordinal).SequenceEqual(
                proposed.MagicSelections.Spells.OrderBy(a => a.SourceId, StringComparer.Ordinal)))
            result |= StarterGroup.Spells;
        return result;
    }

    internal CharacterCreationCompletionReviewRequest? Select(
        CharacterCreationCompletionReviewRequest original, StarterGroup excluded)
    {
        var s = original.Selections;
        if (excluded == StarterGroup.None || (excluded & ~Changes(original)) != 0) return null;
        if (excluded.HasFlag(StarterGroup.Attributes))
        {
            if (original.AttributesReplacement is not null) return null;
            s = s with { AttributeAllocations = Attributes };
        }
        if (excluded.HasFlag(StarterGroup.Skills))
            s = s with { SkillAllocations = Skills, GroupAllocations = Groups, SkillKarmaPurchases = Purchases };
        if (excluded.HasFlag(StarterGroup.Qualities)) s = s with { QualityOptionIds = Qualities };
        if (excluded.HasFlag(StarterGroup.Spells)) s = s with { MagicSelections = s.MagicSelections with { Spells = Spells } };
        return original with { Selections = s };
    }
}

public sealed partial class RunnerSessionCoordinator
{
    internal StarterGroup ChangedStarterGroups(CompletionAssistantProposal proposal)
        => _completionProposals.TryGetValue(proposal, out var issued) && issued.Mode == CompletionOperationMode.None
            ? issued.ChangedGroups : StarterGroup.None;

    internal void RetireUnappliedDraftReview(CharacterCreationCompletionDraftReview? review)
    {
        if (review is not null && _completionDraftReviews.TryGetValue(review, out var issued))
            lock (issued.Proposal)
                if (issued.Command is null && issued.Proposal.Mode == CompletionOperationMode.None)
                    _completionDraftReviews.Remove(review);
    }

    // An edited draft is a new player decision. Re-derive it from the live parent
    // session before dispatch. Neither the provider result nor a UI copy is a command.
    private CharacterCreationCompletionDraftApplyRequest? SelectedDraftCommand(
        CompletionDraftReviewDisplay issued, string key, CancellationToken ct)
    {
        var parent = issued.Proposal;
        var review = issued.Frozen;
        if (parent.Session is null || parent.Settlement is null || parent.NativeExecution is null
            || parent.Baseline is null || parent.Mode != CompletionOperationMode.None
            || string.IsNullOrWhiteSpace(key) || !CompletionDisplayCurrent(issued.Display)
            || parent.Session.CreateReviewRequest(ct).Value is not { } original
            || parent.Baseline.Select(original, issued.Excluded) is not { } selected
            || CharacterCreationFinalizationDigest.Compute(original) != issued.ParentRequestDigest
            || CharacterCreationFinalizationDigest.Compute(selected) != CharacterCreationFinalizationDigest.Compute(review.Review.Request)
            || review.DraftReviewDigest != CharacterCreationCompletionDraftReviewRules.ComputeDigest(review)
            || review.Review.ReviewDigest != CharacterCreationCompletionReviewRules.ComputeReviewDigest(review.Review)
            || !CharacterCreationFinalizationDigest.IsCanonical(review.SelectedWitnessDigest))
            return null;
        return new(CharacterCreationCompletionDraftApplyRequest.SchemaV1, review, key, true);
    }
}
