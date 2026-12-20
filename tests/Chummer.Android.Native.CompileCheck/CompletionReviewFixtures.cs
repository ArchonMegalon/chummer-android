using System.Runtime.CompilerServices;
using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Test setup for historical save, recovery and draft fixtures. No app entry point.
    internal Task<CharacterCreationFoundationResult<CompletionAssistantProposal>> BuildCreationCompletionProposalAsync(
        CharacterCreationCompletionReviewInputs inputs, CompletionAssistantIntent intent,
        CancellationToken cancellationToken = default, Action<CompletionAnalysisProgress>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(intent);
        return WithWorkspaceActivationGateAsync(() => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_completionInputs.TryGetValue(inputs, out var issued) || !CompletionDisplayCurrent(issued.Display)
                || intent.OwnerContext != issued.Display.DisplayOwnerContext
                || intent.InputsSnapshotDigest != issued.SnapshotDigest || inputs.SnapshotDigest != issued.SnapshotDigest)
                return CompletionUnavailable<CompletionAssistantProposal>();
            // The shared builder detaches inputs and independently verifies their
            // digest. Android neither allocates points nor changes draft stages.
            var result = CompletionRecommendationBuilder.BuildMissingOnly(inputs, intent, cancellationToken, status =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (CompletionDisplayCurrent(issued.Display)
                    && intent.OwnerContext == issued.Display.DisplayOwnerContext
                    && intent.InputsSnapshotDigest == issued.SnapshotDigest && inputs.SnapshotDigest == issued.SnapshotDigest)
                    progress?.Invoke(status);
            });
            if (!CompletionDisplayCurrent(issued.Display)) return CompletionUnavailable<CompletionAssistantProposal>();
            if (result.Value is { } proposal)
                _completionProposals.GetValue(proposal, _ => new(issued.Display, proposal.ProposalDigest));
            return result;
        }, cancellationToken), cancellationToken);
    }

    // Call on the analysis worker after the admitted advisor returns. Only the
    // shared validator can mint the proposal/session; this is not a proposal or
    // digest registration API. The caller supplies its page/input generation guard.
    internal CompletionOodaReviewResult RegisterCreationCompletionOodaResult(
        CharacterCreationCompletionReviewInputs inputs, CompletionAssistantIntent intent,
        CharacterCreationCompletionPlanRequest authorizedBaseline, IReadOnlyList<CompletionOodaScope> scope,
        CompletionOodaResult result, Func<bool> isCurrent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(intent);
        ArgumentNullException.ThrowIfNull(authorizedBaseline);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(isCurrent);
        cancellationToken.ThrowIfCancellationRequested();
        if (!_completionInputs.TryGetValue(inputs, out var issued)) return Refuse();
        bool Current() => isCurrent() && CompletionDisplayCurrent(issued.Display)
            && intent.OwnerContext == issued.Display.DisplayOwnerContext
            && intent.InputsSnapshotDigest == issued.SnapshotDigest
            && inputs.SnapshotDigest == issued.SnapshotDigest
            && CharacterCreationCompletionReviewRules.ComputeInputsDigest(inputs) == issued.SnapshotDigest;
        var handoff = CompletionOodaReview.Create(inputs, intent, authorizedBaseline, scope, result,
            Current, cancellationToken);
        if (handoff.Outcome != CompletionOodaOutcome.ReadyForReview
            || handoff.Proposal is not { } proposal || handoff.Session is not { } session)
            return handoff;
        cancellationToken.ThrowIfCancellationRequested();
        if (session.CreateReviewRequest(cancellationToken).Value is null) return Refuse();
        _completionProposals.Add(proposal, new(issued.Display, proposal.ProposalDigest, session));
        return handoff;

        CompletionOodaReviewResult Refuse() => new(CompletionOodaOutcome.Conflict, null, [],
            [CharacterCreationFinalizationBlockers.StaleWorkspaceRevision], [], null, result.ScopeDigest);
    }
}
