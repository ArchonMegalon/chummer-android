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
    private readonly IOwnerBoundCharacterCreationCompletionReader? _creationCompletionReader;
    private readonly IOwnerBoundCharacterCreationCompletionService? _creationCompletionService;
    private const string CompletionOutcomeUnknown = "creation-completion-apply-outcome-unknown";

    private sealed record CompletionInputsDisplay(CharacterOverviewState Display, string SnapshotDigest, long Selection);
    private enum CompletionOperationMode { None, Draft, Career, Discarded }
    private sealed record CompletionProposalDisplay(CharacterOverviewState Display, string ProposalDigest,
        CompletionOodaReviewSession? Session = null)
    {
        public volatile CompletionOperationMode Mode;
        public Func<bool>? RemoteCurrent { get; init; }
        public Action? RetireRemote { get; init; }
        public CompletionRoundSettlement? Settlement { get; init; }
        public NativeCompletionExecution? NativeExecution { get; init; }
        public StarterBaseline? Baseline { get; init; }
        public StarterGroup ChangedGroups { get; init; }
    }
    private sealed class CompletionReviewDisplay(
        CharacterOverviewState display, CharacterCreationCompletionApplyReview frozen, string digest,
        CompletionOodaReviewSession? session, CompletionProposalDisplay proposal)
    {
        public CharacterOverviewState Display { get; } = display;
        public CharacterCreationCompletionApplyReview Frozen { get; } = frozen;
        public string Digest { get; } = digest;
        public CompletionOodaReviewSession? Session { get; } = session;
        public CompletionProposalDisplay Proposal { get; } = proposal;
        public volatile bool ApplyStarted;
        public CharacterCreationCompletionApplyRequest? Command { get; set; }
        public CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>? Result { get; set; }
    }

    private readonly ConditionalWeakTable<CharacterCreationCompletionReviewInputs, CompletionInputsDisplay> _completionInputs = new();
    private readonly ConditionalWeakTable<CompletionAssistantProposal, CompletionProposalDisplay> _completionProposals = new();
    private readonly ConditionalWeakTable<CharacterCreationCompletionApplyReview, CompletionReviewDisplay> _completionReviews = new();

    private bool CompletionDisplayCurrent(CharacterOverviewState original)
        => original.Profile?.Created == false
           && original.DisplayOwnerContext is { IsValid: true }
           && !State.IsBusy && State.ConflictState is null
           && IsCreationFinalizationDisplayCurrent(original);

    internal bool IsCreationCompletionInputsCurrent(CharacterCreationCompletionReviewInputs inputs)
        => _completionInputs.TryGetValue(inputs, out var issued) && CompletionDisplayCurrent(issued.Display);

    internal bool IsCreationCompletionProposalCurrent(CompletionAssistantProposal proposal)
        => _completionProposals.TryGetValue(proposal, out var issued)
            && (issued.RemoteCurrent is { } current
                ? issued.Mode == CompletionOperationMode.None && CompletionDisplayCurrent(issued.Display) && current()
                : CompletionProposalCurrent(proposal, issued));

    internal bool IsCreationCompletionReviewCurrent(CharacterCreationCompletionApplyReview review)
        => _completionReviews.TryGetValue(review, out var issued) && !issued.ApplyStarted && issued.Proposal.Mode == CompletionOperationMode.None
           && CompletionDisplayCurrent(issued.Display)
           && CompletionSessionCurrentForDisplay(issued.Proposal);

    public Task<CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs>>
        LoadCreationCompletionInputsAsync(CancellationToken cancellationToken = default)
        => LoadCreationCompletionInputsAsync(CompletionInputPolicy.Legacy, cancellationToken);

    // The normal screen selects saved display versus manual inputs from one
    // current owner-bound workspace observation. AI entry points stay explicit.
    internal Task<CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs>>
        LoadCreationCompletionDisplayInputsAsync(CancellationToken cancellationToken = default)
        => LoadCreationCompletionInputsAsync(CompletionInputPolicy.Display, cancellationToken);

    // The explicitly invoked AI action loads the current consumer-policy inputs.
    // Manual suggestions retain their historical observation.
    internal Task<CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs>>
        LoadCreationCompletionPolicyInputsAsync(CancellationToken cancellationToken = default)
        => LoadCreationCompletionResultInputsAsync(cancellationToken);

    // Explicit historical consumer-policy observation for scoped review. This
    // does not select Complete or acquire source/profile execution authority.
    internal Task<CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs>>
        LoadCreationCompletionConsumerPolicyInputsAsync(CancellationToken cancellationToken = default)
        => LoadCreationCompletionInputsAsync(CompletionInputPolicy.ConsumerPolicy, cancellationToken);

    // Fresh AI requests explicitly capture Core V4. Recovery keeps the original
    // frozen request and never calls this entry to replace retained semantics.
    internal Task<CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs>>
        LoadCreationCompletionResultInputsAsync(CancellationToken cancellationToken = default)
        => LoadCreationCompletionInputsAsync(CompletionInputPolicy.ResultExecutionV4, cancellationToken);

    private enum CompletionInputPolicy { Legacy, ConsumerPolicy, SourcebookExecution, ResultExecutionV4, Display }

    private Task<CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs>>
        LoadCreationCompletionInputsAsync(CompletionInputPolicy policy, CancellationToken cancellationToken)
    {
        long selection = SaveFeedbackContext.Selection;
        var original = State;
        return WithWorkspaceActivationGateAsync(() => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CompletionDisplayCurrent(original) || original.WorkspaceId is not { } workspaceId
                || original.DisplayOwnerContext is not { } owner || _creationCompletionReader is not { } reader)
                return CompletionUnavailable<CharacterCreationCompletionReviewInputs>();
            var result = ReadCreationAuthority(original,
                () => policy == CompletionInputPolicy.Display
                    ? reader.LoadCompletionDisplayInputs(owner,
                        new(workspaceId) { IncludeKarmaPurchasePolicy = true }, cancellationToken)
                    : policy == CompletionInputPolicy.ResultExecutionV4
                    ? LoadNativeCompletionResultInputs(reader, owner, workspaceId, cancellationToken)
                    : policy == CompletionInputPolicy.SourcebookExecution
                    ? LoadNativeCompletionExecutionInputs(reader, owner, workspaceId, cancellationToken)
                    : policy == CompletionInputPolicy.ConsumerPolicy
                        ? reader.LoadCompletionInputsWithConsumerPolicy(owner,
                            new(workspaceId) { IncludeKarmaPurchasePolicy = true }, includeLoadout: true, cancellationToken)
                    : reader.LoadCompletionInputsWithLoadout(owner,
                        new(workspaceId) { IncludeKarmaPurchasePolicy = true }, cancellationToken), cancellationToken);
            if (!CompletionDisplayCurrent(original)) return CompletionUnavailable<CharacterCreationCompletionReviewInputs>();
            if (result.Value is { } inputs)
            {
                if (result.Outcome != CharacterCreationFoundationOutcomes.Success
                    || inputs.Skills.Binding.WorkspaceId != workspaceId
                    || inputs.Skills.Binding.ContentRevision != original.ContentRevision
                    || inputs.Skills.Binding.SavedRevision != original.SavedRevision
                    || inputs.Loadout is not { } loadout
                    || loadout.Binding.WorkspaceId != workspaceId
                    || loadout.Binding.ContentRevision != original.ContentRevision
                    || loadout.Binding.SavedRevision != original.SavedRevision)
                    return CompletionUnavailable<CharacterCreationCompletionReviewInputs>();
                _completionInputs.GetValue(inputs, _ => new(original, inputs.SnapshotDigest, selection));
            }
            return result;
        }, cancellationToken), cancellationToken);
    }

    // Only the signed hosted response and its reviewed quality continuation
    // register proposals. Receipt lookup can still reconcile earlier saves.

    internal bool CanReturnFromCreationCompletion(CharacterOverviewState original)
        => IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext)
            && State.WorkspaceId == original.WorkspaceId
            && State.DisplayOwnerContext == original.DisplayOwnerContext
            && State.Session.OwnerContext == original.DisplayOwnerContext;

    internal bool DiscardCreationCompletion(CompletionAssistantProposal proposal)
    {
        if (!_completionProposals.TryGetValue(proposal, out var issued)) return false;
        lock (issued)
        {
            if (issued.Mode != CompletionOperationMode.None) return false;
            // Only retire advice. This never restores an earlier workspace.
            issued.Mode = CompletionOperationMode.Discarded;
            issued.RetireRemote?.Invoke();
            issued.Session?.Invalidate();
            return true;
        }
    }

    // UI hints never run the remote session's Core/digest currentness work.
    // Request capture and Apply still validate that session on a worker.
    private static bool CompletionSessionCurrentForDisplay(CompletionProposalDisplay issued)
        => issued.RemoteCurrent is { } current ? current()
            : issued.Session is null || issued.Session.CreateReviewRequest().Value is not null;

    private bool CompletionProposalCurrent(CompletionAssistantProposal proposal, CompletionProposalDisplay issued)
    {
        try
        {
            return issued.Mode == CompletionOperationMode.None && CompletionDisplayCurrent(issued.Display)
                && proposal.Intent.OwnerContext == issued.Display.DisplayOwnerContext
                && proposal.ProposalDigest == issued.ProposalDigest
                && CompletionAssistantRules.ComputeProposalDigest(proposal) == issued.ProposalDigest
                && (issued.Session is null || issued.Session.CreateReviewRequest().Value is not null);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or NullReferenceException)
        {
            return false;
        }
    }

    private bool TryCaptureCompletionRequest(CompletionAssistantProposal proposal, CancellationToken cancellationToken,
        out CompletionProposalDisplay issued, out CharacterCreationCompletionReviewRequest request,
        out string reviewDigest)
    {
        issued = null!;
        request = null!;
        reviewDigest = string.Empty;
        cancellationToken.ThrowIfCancellationRequested();
        if (!_completionProposals.TryGetValue(proposal, out issued!) || !CompletionProposalCurrent(proposal, issued))
            return false;
        try
        {
            // Capture on the worker under the workspace gate, keeping the original
            // owner stamp. The issued digest refuses changed caller-owned lists.
            var frozen = FreezeCompletionValue(proposal);
            frozen = frozen with { Intent = frozen.Intent with { OwnerContext = proposal.Intent.OwnerContext } };
            if (CompletionAssistantRules.ComputeProposalDigest(frozen) != issued.ProposalDigest
                || frozen.Evaluation.Value is not { } plan) return false;
            // Copy the entire canonical request: policy identity and future handoff
            // fields are part of the selected review, not inferred from selections.
            request = issued.Session is { } session
                ? session.CreateReviewRequest(cancellationToken).Value!
                : FreezeCompletionValue(plan.Review.Request);
            reviewDigest = plan.Review.ReviewDigest;
            return request is not null && request.InputsSnapshotDigest == frozen.Intent.InputsSnapshotDigest
                && CharacterCreationFinalizationDigest.Compute(request) == CharacterCreationFinalizationDigest.Compute(plan.Review.Request)
                && CompletionProposalCurrent(proposal, issued);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or NullReferenceException)
        {
            return false;
        }
    }

    // Never hold the owner lease across a new admission. The first call may
    // outlive its grant, but it can return only an opaque computation. The
    // second verifies the same confirmed proposal and current account again.
    private async Task<CharacterCreationFoundationResult<T>> ReviewWithFreshAdmissionAsync<TCalculation, T>(
        CompletionProposalDisplay issued, CharacterCreationCompletionReviewRequest request,
        Func<CharacterCreationCampaignExecutionContext, CharacterCreationFoundationResult<TCalculation>> calculate,
        Func<TCalculation, CharacterCreationCampaignExecutionContext, CharacterCreationFoundationResult<T>> publish,
        Func<bool> current, CancellationToken ct)
        where TCalculation : class where T : class
    {
        if (issued.NativeExecution is null || !current()) return CompletionUnavailable<T>();
        var prepared = await ReviewNativeProposalAsync(issued, request,
            () => CompletionUnavailable<TCalculation>(), calculate, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (!current()) return CompletionUnavailable<T>();
        if (prepared.Outcome != CharacterCreationFoundationOutcomes.Success)
            return new(prepared.Outcome, null, prepared.Blockers);
        if (prepared.Value is not { } computation || prepared.Blockers.Count != 0)
            return CompletionUnavailable<T>();
        return await ReviewNativeProposalAsync(issued, request,
            () => CompletionUnavailable<T>(),
            fresh => current() ? publish(computation, fresh) : CompletionUnavailable<T>(),
            ct).ConfigureAwait(false);
    }

    public Task<CharacterCreationFoundationResult<CharacterCreationStartingNuyenSource>> LoadCreationCompletionStartingCashAsync(
        CompletionAssistantProposal proposal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        return WithWorkspaceActivationGateAsync(() => Task.Run(async () =>
        {
            if (!TryCaptureCompletionRequest(proposal, cancellationToken, out var issued, out var request, out _))
                return CompletionUnavailable<CharacterCreationStartingNuyenSource>();
            cancellationToken.ThrowIfCancellationRequested();
            if (!CompletionProposalCurrent(proposal, issued)
                || issued.Display.DisplayOwnerContext is not { } owner || issued.Display.WorkspaceId is not { } workspaceId
                || _creationCompletionService is not { } service)
                return CompletionUnavailable<CharacterCreationStartingNuyenSource>();
            var result = issued.NativeExecution is not null && service is ICharacterCreationCampaignCashCalculation split
                ? await ReviewWithFreshAdmissionAsync<CharacterCreationStartingCashComputation, CharacterCreationStartingNuyenSource>(
                    issued, request,
                    live => split.PrepareStartingCashWithCampaign(owner, workspaceId, request, live, cancellationToken),
                    (computation, fresh) => split.CompleteStartingCashWithCampaign(owner, workspaceId, computation, fresh, cancellationToken),
                    () => CompletionProposalCurrent(proposal, issued), cancellationToken).ConfigureAwait(false)
                : await ReviewNativeProposalAsync(issued, request,
                    () => ReadCreationAuthority(issued.Display,
                        () => service.LoadStartingCash(owner, workspaceId, request, cancellationToken), cancellationToken),
                    live => service.LoadStartingCashWithCampaign(owner, workspaceId, request, live, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            if (!CompletionProposalCurrent(proposal, issued))
                return CompletionUnavailable<CharacterCreationStartingNuyenSource>();
            if (result.Value is { } source && (result.Outcome != CharacterCreationFoundationOutcomes.Success
                || !CharacterCreationKarmaFinalizationBudgetRules.IsValidStartingCashSource(source)))
                return CompletionUnavailable<CharacterCreationStartingNuyenSource>();
            return result;
        }, cancellationToken), cancellationToken);
    }

    public Task<CharacterCreationFoundationResult<CharacterCreationCompletionApplyReview>> ReviewCreationCompletionAsync(
        CompletionAssistantProposal proposal, CharacterCreationStartingCashChoice startingCash,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(startingCash);
        return WithWorkspaceActivationGateAsync(() => Task.Run(async () =>
        {
            if (!TryCaptureCompletionRequest(proposal, cancellationToken, out var issued, out var request, out var reviewDigest))
                return CompletionUnavailable<CharacterCreationCompletionApplyReview>();
            var cash = FreezeCompletionValue(startingCash);
            string requestDigest = CharacterCreationFinalizationDigest.Compute(request);
            cancellationToken.ThrowIfCancellationRequested();
            if (!CompletionProposalCurrent(proposal, issued)
                || issued.Display.DisplayOwnerContext is not { } owner || issued.Display.WorkspaceId is not { } workspaceId
                || _creationCompletionService is not { } service)
                return CompletionUnavailable<CharacterCreationCompletionApplyReview>();
            var result = issued.NativeExecution is not null && service is ICharacterCreationCampaignReviewCalculation split
                ? await ReviewWithFreshAdmissionAsync<CharacterCreationCompletionReviewComputation, CharacterCreationCompletionApplyReview>(
                    issued, request,
                    live => split.PrepareCompletionReviewWithCampaign(owner, workspaceId, request, cash, live, cancellationToken),
                    (computation, fresh) => split.CompleteCompletionReviewWithCampaign(owner, workspaceId, request, cash, computation, fresh, cancellationToken),
                    () => CompletionProposalCurrent(proposal, issued), cancellationToken).ConfigureAwait(false)
                : await ReviewNativeProposalAsync(issued, request,
                    () => ReadCreationAuthority(issued.Display,
                        () => service.Review(owner, workspaceId, request, cash, cancellationToken), cancellationToken),
                    live => service.ReviewWithCampaign(owner, workspaceId, request, cash, live, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            if (!CompletionProposalCurrent(proposal, issued)) return CompletionUnavailable<CharacterCreationCompletionApplyReview>();
            if (result.Value is { } review)
            {
                var retained = FreezeCompletionValue(review);
                var projection = retained.Projection;
                if (result.Outcome != CharacterCreationFoundationOutcomes.Success
                    || projection.Binding.WorkspaceId != workspaceId
                    || projection.Binding.ContentRevision != issued.Display.ContentRevision
                    || projection.Binding.SavedRevision != issued.Display.SavedRevision
                    || projection.InputsSnapshotDigest != request.InputsSnapshotDigest
                    || projection.ReviewDigest != reviewDigest
                    || projection.StartingCash.Choice != cash
                    || CharacterCreationFinalizationDigest.Compute(retained.Proposal) != requestDigest
                    || projection.ProjectionDigest != CharacterCreationCompletionFinalizationRules.ComputeProjectionDigest(projection))
                    return CompletionUnavailable<CharacterCreationCompletionApplyReview>();
                _completionReviews.GetValue(review, _ => new(issued.Display, retained,
                    CharacterCreationFinalizationDigest.Compute(retained), issued.Session, issued));
            }
            return result;
        }, cancellationToken), cancellationToken);
    }

    public Task<CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>> ApplyCreationCompletionAsync(
        CharacterCreationCompletionApplyReview review, string idempotencyKey, bool explicitlyConfirmed,
        CancellationToken cancellationToken = default, Func<bool>? isCurrentPage = null)
        => ApplyCreationCompletionAsync(review, idempotencyKey, explicitlyConfirmed, cancellationToken, isCurrentPage,
            onSaveConfirmed: null);

    // Keep the public signature usable by existing method-group callers. The
    // notification is awaited so a UI handoff finishes before presenter work.
    internal Task<CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>> ApplyCreationCompletionAsync(
        CharacterCreationCompletionApplyReview review, string idempotencyKey, bool explicitlyConfirmed,
        CancellationToken cancellationToken, Func<bool>? isCurrentPage, Func<Task>? onSaveConfirmed)
    {
        ArgumentNullException.ThrowIfNull(review);
        if (!explicitlyConfirmed)
            return Task.FromResult(CompletionUnavailable<CharacterCreationFinalizationReceipt>(
                CharacterCreationFinalizationBlockers.ExplicitConfirmationRequired));
        if (!_completionReviews.TryGetValue(review, out var issued))
            return Task.FromResult(CompletionUnavailable<CharacterCreationFinalizationReceipt>());
        return WithWorkspaceActivationGateAsync(
            () => ApplyIssuedCreationCompletionAsync(review, issued, idempotencyKey, cancellationToken, isCurrentPage,
                onSaveConfirmed), cancellationToken);
    }

    private async Task<CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>> ApplyIssuedCreationCompletionAsync(
        CharacterCreationCompletionApplyReview review, CompletionReviewDisplay issued,
        string idempotencyKey, CancellationToken cancellationToken, Func<bool>? isCurrentPage, Func<Task>? onSaveConfirmed)
    {
        if (issued.Display.DisplayOwnerContext is not { } owner || _creationCompletionService is not { } service)
            return CompletionUnavailable<CharacterCreationFinalizationReceipt>();
        if (issued.ApplyStarted)
        {
            if (issued.Command?.IdempotencyKey != idempotencyKey)
                return CompletionUnavailable<CharacterCreationFinalizationReceipt>(CharacterCreationFinalizationBlockers.IdempotencyConflict);
            // A dispatched review is consumed. Recovery observes the exact key;
            // it never calls Apply again, even if the first outcome was unknown.
            return await RecoverCreationCompletionAsync(issued, cancellationToken, onSaveConfirmed);
        }
        if (isCurrentPage?.Invoke() == false || issued.Proposal.Mode != CompletionOperationMode.None || !CompletionDisplayCurrent(issued.Display)
            || await Task.Run(() => CharacterCreationFinalizationDigest.Compute(review), cancellationToken) != issued.Digest
            || issued.Proposal.Mode != CompletionOperationMode.None || !CompletionDisplayCurrent(issued.Display))
            return CompletionUnavailable<CharacterCreationFinalizationReceipt>();
        var projection = issued.Frozen.Projection;
        var command = issued.Session is { } session
            ? await Task.Run(() => session.CreateApplyRequest(issued.Frozen, projection.StartingCash.Choice, idempotencyKey,
                explicitlyConfirmed: true, cancellationToken: cancellationToken).Value, cancellationToken)
            : new CharacterCreationCompletionApplyRequest(projection.Binding, issued.Frozen.Proposal,
                projection.ReviewDigest, projection.StartingCash.Choice, projection.ProjectionDigest,
                idempotencyKey, ExplicitlyConfirmed: true);
        if (command is null) return CompletionUnavailable<CharacterCreationFinalizationReceipt>();
        if (!CharacterCreationCompletionTransaction.IsConfirmed(command))
            return CompletionUnavailable<CharacterCreationFinalizationReceipt>(CharacterCreationFinalizationBlockers.IdempotencyKeyInvalid);
        // Receipt-only retry above and exact paid readback precede new admission.
        using var campaignOperation = issued.Proposal.NativeExecution is null ? null
            : await AdmitNativeProposalPhaseAsync(issued.Proposal, CharacterCreationCampaignPhase.Apply, cancellationToken, isCurrentPage)
                .ConfigureAwait(false);
        if ((command.Proposal.CampaignAuthority is null) != (issued.Proposal.NativeExecution is null)
            || issued.Proposal.NativeExecution is not null && campaignOperation is null)
            return CompletionUnavailable<CharacterCreationFinalizationReceipt>();
        CompletionCustody custody;
        try
        {
            custody = CaptureCompletionCustody(owner, command, issued.Frozen)
                .WithCareerRound(issued.Proposal.Settlement);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return CompletionUnavailable<CharacterCreationFinalizationReceipt>();
        }
        cancellationToken.ThrowIfCancellationRequested();
        lock (issued.Proposal)
        {
            if (isCurrentPage?.Invoke() == false || issued.Proposal.Mode != CompletionOperationMode.None
                || !RetainDurableCompletionOperation(issued.Display, CompletionOperationMode.Career, review, idempotencyKey,
                    custody))
                return CompletionUnavailable<CharacterCreationFinalizationReceipt>();
            issued.Command = command;
            issued.ApplyStarted = true;
            issued.Proposal.Mode = CompletionOperationMode.Career;
        }
        int entered = 0;
        try
        {
            issued.Result = await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (isCurrentPage?.Invoke() == false || !CompletionDisplayCurrent(issued.Display)
                    || issued.Session is { } currentSession && currentSession.CreateReviewRequest(cancellationToken).Value is null)
                    return CompletionUnavailable<CharacterCreationFinalizationReceipt>();
                var live = campaignOperation is null ? null : CharacterCreationCampaignExecutionContext.Capture(
                    campaignOperation, CharacterCreationCampaignPhase.Apply, cancellationToken);
                if (campaignOperation is not null && live?.Binding != command.Proposal.CampaignAuthority)
                    return CompletionUnavailable<CharacterCreationFinalizationReceipt>();
                if (custody.CareerRound is not null)
                {
                    try { _completionCustody!.ValidateCareerDispatch(custody); }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    { return CompletionUnavailable<CharacterCreationFinalizationReceipt>(); }
                }
                issued.Session?.Invalidate();
                Interlocked.Exchange(ref entered, 1);
                // Core acquires/releases its thread-affine owner lease inside
                // this single synchronous delegate; none crosses the await.
                // The retained command/mode already consumes this proposal. Its live
                // campaign predicate still owns the remote lifetime during Core's
                // revalidations (including the final write fence). Retire it only
                // after this synchronous dispatch, also on an uncertain failure.
                try
                {
                    return live is null ? service.Apply(owner, command, cancellationToken)
                        : service is ICharacterCreationCampaignReviewedApply reviewed
                            && service is ICharacterCreationCampaignReviewCalculation
                            && command.Proposal.PolicyRequirement == CharacterCreationPolicyRequirement.Complete
                            && command.Proposal.RuleSourceExecutionSchema == CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4
                                ? reviewed.ApplyReviewedWithCampaign(owner, review, command, live, cancellationToken)
                                : service.ApplyWithCampaign(owner, command, live, cancellationToken);
                }
                finally
                {
                    issued.Proposal.RetireRemote?.Invoke();
                }
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (Volatile.Read(ref entered) == 0)
        {
            // Dispatch did not enter Core. Keep the consumed mode and identity;
            // a canceled callback never becomes permission for a different save.
            issued.Result = CompletionUnavailable<CharacterCreationFinalizationReceipt>();
            return issued.Result;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            issued.Result = new("outcome-unknown", null, [CompletionOutcomeUnknown]);
        }
        if (issued.Result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } receipt }
            && CompletionReceiptMatches(issued, receipt))
            return await ReopenCreationCompletionAsync(issued, receipt, cancellationToken, onSaveConfirmed);
        if (issued.Result?.Outcome != "outcome-unknown" && issued.Result?.Value is null)
            return issued.Result ?? CompletionUnavailable<CharacterCreationFinalizationReceipt>();
        issued.Result = new("outcome-unknown", null, [CompletionOutcomeUnknown]);
        return await RecoverCreationCompletionAsync(issued, cancellationToken, onSaveConfirmed);
    }

    private async Task<CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>> RecoverCreationCompletionAsync(
        CompletionReviewDisplay issued, CancellationToken cancellationToken,
        Func<Task>? onSaveConfirmed = null)
    {
        if (issued.Proposal.Mode != CompletionOperationMode.Career)
            return CompletionUnavailable<CharacterCreationFinalizationReceipt>(CharacterCreationFinalizationBlockers.IdempotencyConflict);
        if (issued.Result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } known }
            && CompletionReceiptMatches(issued, known))
            return await ReopenCreationCompletionAsync(issued, known, cancellationToken, onSaveConfirmed);
        if (issued.Result?.Outcome != "outcome-unknown")
            return issued.Result ?? CompletionUnavailable<CharacterCreationFinalizationReceipt>();
        if (issued.Command is not { } command || issued.Display.DisplayOwnerContext is not { } owner
            || !IsNativePersistenceOwnerCurrent(owner) || _ownerBoundFinalizationService is not { } service)
            return issued.Result ?? new("outcome-unknown", null, [CompletionOutcomeUnknown]);
        try
        {
            // Caller cancellation cannot hide an already committed receipt.
            // Lookup is read-only and uses the original owner and exact key.
            var lookup = await Task.Run(() => service.LookupReceipt(owner,
                new(command.Binding.WorkspaceId, command.IdempotencyKey)));
            if (lookup.Outcome == CharacterCreationFinalizationOutcomes.Replayed && lookup.Value is { } receipt
                && CompletionReceiptMatches(issued, receipt))
            {
                issued.Result = new(CharacterCreationFoundationOutcomes.Success, receipt, []);
                return await ReopenCreationCompletionAsync(issued, receipt, cancellationToken, onSaveConfirmed);
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException) { }
        return issued.Result ?? new("outcome-unknown", null, [CompletionOutcomeUnknown]);
    }

    private async Task<CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>> ReopenCreationCompletionAsync(
        CompletionReviewDisplay issued, CharacterCreationFinalizationReceipt receipt, CancellationToken cancellationToken,
        Func<Task>? onSaveConfirmed = null)
    {
        var success = new CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>(
            CharacterCreationFoundationOutcomes.Success, receipt, []);
        issued.Result = success;
        _finalizationReceipts.GetValue(receipt, _ => issued.Display);
        try
        {
            if (issued.Display.DisplayOwnerContext is not { } owner || !IsNativePersistenceOwnerCurrent(owner)
                || State.WorkspaceId != receipt.WorkspaceId || State.DisplayOwnerContext != owner
                || State.Session.OwnerContext != owner || State.Session.ActiveWorkspaceId != receipt.WorkspaceId
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter bound)
                return NeedsReopen();
            if (onSaveConfirmed is not null && CompletionReceiptMatches(issued, receipt))
            {
                // This is display-only confirmation of Core's exact receipt.
                // A failed notification cannot erase it or enter Apply recovery.
                try { await onSaveConfirmed(); }
                catch (Exception error) when (error is not OutOfMemoryException) { }
                // The UI handoff yields. Recheck before any slow presenter I/O.
                if (!IsNativePersistenceOwnerCurrent(owner) || State.WorkspaceId != receipt.WorkspaceId
                    || State.DisplayOwnerContext != owner || State.Session.OwnerContext != owner
                    || State.Session.ActiveWorkspaceId != receipt.WorkspaceId
                    || !ReferenceEquals(_presenter, bound))
                    return NeedsReopen();
            }
            // Refresh the saved projection first. SyncShellAsync below lists the
            // roster once, after the owner and saved revision have been checked.
            await bound.LoadBeforeShellSyncAsync(owner, receipt.WorkspaceId, cancellationToken);
            if (!IsCreationFinalizationReceiptCurrent(receipt)) return NeedsReopen();
            await SyncShellAsync(cancellationToken);
            if (!IsCreationFinalizationReceiptCurrent(receipt)) return NeedsReopen();
            if (!await RetireCompletionRoundAfterCareerAsync(issued, receipt, cancellationToken))
                return new(CharacterCreationFoundationOutcomes.Success, receipt,
                    ["completion.android.original-recovery-required"]);
            _notice = CreationAllocationStrings.Get("Finalization.Reopened",
                "Your saved runner has reopened in Career mode.");
            NotifyChanged();
            return IsCreationFinalizationReceiptCurrent(receipt) ? success : NeedsReopen();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return NeedsReopen(); }

        CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt> NeedsReopen()
            => new(CharacterCreationFoundationOutcomes.Success, receipt,
                [CharacterCreationFinalizationBlockers.PostCommitReopenRequired]);
    }

    private static bool CompletionReceiptMatches(CompletionReviewDisplay issued, CharacterCreationFinalizationReceipt receipt)
    {
        if (issued.Command is not { } command) return false;
        var binding = command.Binding;
        var projection = issued.Frozen.Projection;
        return receipt.Schema == CharacterCreationFinalizationSchemas.ReceiptV1
            && receipt.WorkspaceId == binding.WorkspaceId && receipt.CharacterCreated && receipt.RequiresFreshCareerReopen
            && receipt.PreviousContentRevision == binding.ContentRevision && receipt.ContentRevision == binding.ContentRevision + 1
            && receipt.PreviousSavedRevision == binding.SavedRevision && receipt.SavedRevision == receipt.ContentRevision
            && receipt.PreviousRawCharacterXmlDigest == binding.RawCharacterXmlDigest
            && receipt.PreviousAuxiliaryStateDigest == binding.AuxiliaryStateDigest
            && receipt.RawCharacterXmlDigest == projection.ExpectedResultRawCharacterXmlDigest
            && receipt.AuthorityDigest == binding.AuthorityDigest && receipt.BuildMethod == binding.BuildMethod
            && receipt.PreviewDigest == command.CompletionReviewDigest && receipt.PlanDigest == command.ProjectionDigest
            && receipt.StartingCash == command.StartingCash
            && receipt.StartingCashAuthorityDigest == projection.StartingCash.AuthorityDigest
            && CharacterCreationFinalizationDigest.Compute(receipt.CarryoverPolicy)
                == CharacterCreationFinalizationDigest.Compute(projection.CarryoverPolicy)
            && CharacterCreationFinalizationDigest.IsCanonical(receipt.CompletionAuthorityDigest)
            && receipt.IdempotencyKeyDigest == CharacterCreationFinalizationDigest.ComputeIdempotencyKeyDigest(command.IdempotencyKey)
            && receipt.CommandDigest == CharacterCreationCompletionTransaction.CommandDigest(command)
            && receipt.ReceiptDigest == CharacterCreationFinalizationDigest.ComputeReceiptDigest(receipt);
    }

    private static T FreezeCompletionValue<T>(T value) where T : class
        => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))
           ?? throw new InvalidDataException("The completion review could not be detached.");

    private static CharacterCreationFoundationResult<T> CompletionUnavailable<T>(
        string blocker = CharacterCreationFinalizationBlockers.StaleWorkspaceRevision) where T : class
        => new(CharacterCreationFoundationOutcomes.Blocked, null, [blocker]);
}
