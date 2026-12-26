using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Application.Owners;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private sealed class CompletionDraftReviewDisplay(CharacterOverviewState display,
        CharacterCreationCompletionDraftReview frozen, CompletionProposalDisplay proposal)
    {
        public CharacterOverviewState Display { get; } = display;
        public CharacterCreationCompletionDraftReview Frozen { get; } = frozen;
        public CompletionProposalDisplay Proposal { get; } = proposal;
        public StarterGroup Excluded { get; init; }
        public string? ParentRequestDigest { get; init; }
        public CharacterCreationCompletionDraftApplyRequest? Command { get; set; }
        public string? CommandDigest { get; set; }
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>? Result { get; set; }
        public CharacterOverviewState? Reopened { get; set; }
    }

    private readonly ConditionalWeakTable<CharacterCreationCompletionDraftReview, CompletionDraftReviewDisplay> _completionDraftReviews = new();
    private readonly ConditionalWeakTable<CharacterCreationCompletionDraftReceipt, CompletionDraftReviewDisplay> _completionDraftReceipts = new();

    // Issued reviews live only in this process. Durable custody stores identity
    // separately and can only read receipts after fresh owner authentication.
    private sealed record PendingCompletionOperation(CharacterOverviewState Display,
        CompletionOperationMode Mode, object Review, string Key)
    {
        public CompletionCustody? Custody { get; init; }
    }
    // Aggregate bound across both modes, workspaces and owner transitions.
    // Durable admission also counts prior private rows. Unknown operations keep their identity;
    // capacity pressure must never evict them or rebind their owner stamp.
    internal const int PendingCreationCompletionCapacity = 8;
    private readonly object _completionPendingSync = new();
    private readonly List<PendingCompletionOperation> _completionPending = [];

    private bool RetainCompletionOperation(CharacterOverviewState display,
        CompletionOperationMode mode, object review, string key)
    {
        lock (_completionPendingSync)
        {
            if (_completionPending.Count >= PendingCreationCompletionCapacity) return false;
            if (_completionPending.Any(row => row.Display.DisplayOwnerContext == display.DisplayOwnerContext
                && row.Display.WorkspaceId == display.WorkspaceId)) return false;
            _completionPending.Add(new(display, mode, review, key));
            return true;
        }
    }

    internal bool TryGetPendingCreationCompletion(out CharacterCreationCompletionDraftReview? draft,
        out CharacterCreationCompletionApplyReview? career, out string? key)
    {
        draft = null; career = null; key = null;
        lock (_completionPendingSync)
        {
            var pending = _completionPending.LastOrDefault(row => CanReturnFromCreationCompletion(row.Display));
            if (pending is null) return false;
            draft = pending.Mode == CompletionOperationMode.Draft
                ? pending.Review as CharacterCreationCompletionDraftReview : null;
            career = pending.Mode == CompletionOperationMode.Career
                ? pending.Review as CharacterCreationCompletionApplyReview : null;
            key = pending.Key;
            return draft is not null || career is not null;
        }
    }

    internal CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>? RetainedDraftCompletion(
        CharacterCreationCompletionDraftReview review)
        => _completionDraftReviews.TryGetValue(review, out var issued) && CanReturnFromCreationCompletion(issued.Display)
            ? issued.Result : null;

    internal CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>? RetainedCareerCompletion(
        CharacterCreationCompletionApplyReview review)
        => _completionReviews.TryGetValue(review, out var issued) && CanReturnFromCreationCompletion(issued.Display)
            ? issued.Result : null;

    // PopToRoot can immediately start dashboard reads under the same Android owner.
    // Wait outside the pending lock and off the UI thread. The departed page's
    // read token has already been cancelled. Only an exact, reopened save qualifies.
    internal async Task CompleteSavedDraftNavigationAsync(CharacterCreationCompletionDraftReview review,
        CharacterCreationCompletionDraftReceipt receipt)
    {
        bool retired = await Task.Run(() => WithWorkspaceActivationGateAsync(async () =>
        {
            using var pause = await PauseCreationReadsForSaveAsync(CancellationToken.None);
            return !_disposed && _completionDraftReviews.TryGetValue(review, out var issued)
                && _completionDraftReceipts.TryGetValue(receipt, out var saved)
                && ReferenceEquals(issued, saved) && IsCreationCompletionDraftReceiptCurrent(receipt)
                && TryRetireCompletionNavigation(review);
        }, CancellationToken.None));
        // Repaint a dashboard that appeared while this receipt was still pending.
        if (retired) NotifyChanged();
    }

    internal void CompleteCreationCompletionNavigation(object review)
        => TryRetireCompletionNavigation(review);

    private bool TryRetireCompletionNavigation(object review)
    {
        lock (_completionPendingSync)
        {
            foreach (var row in _completionPending.Where(row => ReferenceEquals(row.Review, review)
                && CanReturnFromCreationCompletion(row.Display) && CanLeaveCompletionOperation(row)).ToArray())
            {
                try
                {
                    if (row.Custody is { } custody)
                    {
                        if (row.Display.DisplayOwnerContext is not { } owner
                            || _damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority
                            || !authority.TryAcquire(owner, out var lease)) continue;
                        using (lease)
                        {
                            if (lease is null || lease.Stamp != owner || !CanReturnFromCreationCompletion(row.Display)) continue;
                            _completionCustody!.Retire(custody);
                        }
                    }
                    return _completionPending.Remove(row);
                }
                catch (Exception error) when (error is not OutOfMemoryException) { }
            }
            return false;
        }
    }

    private bool CanLeaveCompletionOperation(PendingCompletionOperation operation)
    {
        if (operation.Review is CharacterCreationCompletionDraftReview draft
            && _completionDraftReviews.TryGetValue(draft, out var issuedDraft))
            return issuedDraft.Result is { } draftResult && draftResult.Outcome != "outcome-unknown"
                && (draftResult.Value is null || CompletionDraftReceiptMatches(issuedDraft, draftResult.Value));
        if (operation.Review is CharacterCreationCompletionApplyReview career
            && _completionReviews.TryGetValue(career, out var issuedCareer))
            return issuedCareer.Result is { } careerResult && careerResult.Outcome != "outcome-unknown"
                && (careerResult.Value is null || CompletionReceiptMatches(issuedCareer, careerResult.Value));
        return false;
    }

    internal bool IsCreationCompletionDraftReviewCurrent(CharacterCreationCompletionDraftReview review)
        => _completionDraftReviews.TryGetValue(review, out var issued)
            && issued.Command is null && issued.Proposal.Mode == CompletionOperationMode.None
            && CompletionDisplayCurrent(issued.Display)
            && review.OwnerScopeDigest == CharacterCreationFinalizationDigest.Compute(issued.Display.DisplayOwnerContext!.Value.Owner)
            && review.OwnerStampDigest == CharacterCreationFinalizationDigest.Compute(issued.Display.DisplayOwnerContext.Value)
            && CompletionSessionCurrentForDisplay(issued.Proposal)
            && issued.Proposal.Mode == CompletionOperationMode.None;

    public Task<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReview>>
        ReviewCreationCompletionDraftAsync(CompletionAssistantProposal proposal, CancellationToken cancellationToken = default)
        => ReviewSelectedDraftAsync(proposal, StarterGroup.None, cancellationToken);

    internal Task<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReview>>
        ReviewSelectedDraftAsync(CompletionAssistantProposal proposal, StarterGroup excluded, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        return WithWorkspaceActivationGateAsync(() => Task.Run(async () =>
        {
            if (!TryCaptureCompletionRequest(proposal, cancellationToken, out var issued, out var request, out var reviewDigest))
                return CompletionUnavailable<CharacterCreationCompletionDraftReview>();
            // Compare the full selected review, not only its totals or request.
            var selected = FreezeCompletionValue(proposal.Evaluation.Value!.Review);
            string? parentDigest = null;
            if (excluded != StarterGroup.None)
            {
                if (issued.Session is null || issued.NativeExecution is null || issued.Settlement is null
                    || issued.Baseline?.Select(request, excluded) is not { } adjusted)
                    return CompletionUnavailable<CharacterCreationCompletionDraftReview>();
                parentDigest = CharacterCreationFinalizationDigest.Compute(request);
                request = FreezeCompletionValue(adjusted);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (!CompletionProposalCurrent(proposal, issued)
                || issued.Display.DisplayOwnerContext is not { } owner || issued.Display.WorkspaceId is not { } workspace
                || _creationCompletionService is not { } service)
                return CompletionUnavailable<CharacterCreationCompletionDraftReview>();
            var result = await ReviewNativeDraftProposalAsync(issued, request, owner, workspace, service,
                () => CompletionProposalCurrent(proposal, issued), cancellationToken).ConfigureAwait(false);
            if (!CompletionProposalCurrent(proposal, issued))
                return CompletionUnavailable<CharacterCreationCompletionDraftReview>();
            if (result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } review, Blockers.Count: 0 })
            {
                var frozen = FreezeCompletionValue(review);
                if (frozen.Schema != CharacterCreationCompletionDraftReview.SchemaV1
                    || frozen.OwnerScopeDigest != CharacterCreationFinalizationDigest.Compute(owner.Owner)
                    || frozen.OwnerStampDigest != CharacterCreationFinalizationDigest.Compute(owner)
                    || frozen.Binding.WorkspaceId != workspace
                    || frozen.Binding.ContentRevision != issued.Display.ContentRevision
                    || frozen.Binding.SavedRevision != issued.Display.SavedRevision
                    || (excluded == StarterGroup.None && (frozen.Review.ReviewDigest != reviewDigest
                        || CharacterCreationFinalizationDigest.Compute(frozen.Review) != CharacterCreationFinalizationDigest.Compute(selected)))
                    || (excluded != StarterGroup.None && (issued.Session?.CreateReviewRequest(cancellationToken).Value is not { } parent
                        || CharacterCreationFinalizationDigest.Compute(parent) != parentDigest
                        || issued.Baseline?.Select(parent, excluded) is not { } expected
                        || CharacterCreationFinalizationDigest.Compute(expected) != CharacterCreationFinalizationDigest.Compute(request)))
                    || CharacterCreationFinalizationDigest.Compute(frozen.Review.Request) != CharacterCreationFinalizationDigest.Compute(request)
                    || frozen.Review.ReviewDigest != CharacterCreationCompletionReviewRules.ComputeReviewDigest(frozen.Review)
                    || !CharacterCreationFinalizationDigest.IsCanonical(frozen.SelectedWitnessDigest)
                    || !CharacterCreationFinalizationDigest.IsCanonical(frozen.Binding.RawCharacterXmlDigest)
                    || !CharacterCareerReputationTransaction.IsDigest(frozen.Binding.AuxiliaryStateDigest)
                    || !CharacterCreationFinalizationDigest.IsCanonical(frozen.Binding.AuthorityDigest)
                    || frozen.DraftReviewDigest != CharacterCreationCompletionDraftReviewRules.ComputeDigest(frozen)
                    || !CompletionProposalCurrent(proposal, issued))
                    return CompletionUnavailable<CharacterCreationCompletionDraftReview>();
                _completionDraftReviews.Add(review, new(issued.Display, frozen, issued)
                    { Excluded = excluded, ParentRequestDigest = parentDigest });
            }
            return result;
        }, cancellationToken), cancellationToken);
    }

    private readonly ConditionalWeakTable<CharacterCreationCompletionDraftReview, CharacterCreationStartingNuyenSource>
        _completionDraftCash = new();

    // Display-only projection from the exact published draft. Apply still has all
    // independent owner/source/campaign/store checks.
    public CharacterCreationStartingNuyenSource? GetCreationCompletionDraftStartingCash(CharacterCreationCompletionDraftReview review)
        => IsCreationCompletionDraftReviewCurrent(review) && _completionDraftCash.TryGetValue(review, out var cash)
            ? FreezeCompletionValue(cash) : null;

    private async Task<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReview>> ReviewNativeDraftProposalAsync(
        CompletionProposalDisplay issued, CharacterCreationCompletionReviewRequest request,
        OwnerContextStamp owner, CharacterWorkspaceId workspace, IOwnerBoundCharacterCreationCompletionService service,
        Func<bool> isCurrent, CancellationToken cancellationToken)
    {
        if (issued.NativeExecution is null)
        {
            return await ReviewNativeProposalAsync(issued, request,
                () => ReadCreationAuthority(issued.Display,
                    () => service.ReviewDraft(owner, workspace, request, cancellationToken), cancellationToken),
                live => service.ReviewDraftWithCampaign(owner, workspace, request, live, cancellationToken),
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var prepared = await ReviewNativeProposalAsync(issued, request,
                () => CompletionUnavailable<CharacterCreationCompletionDraftComputation>(),
                live => service.PrepareDraftReviewWithCampaign(owner, workspace, request, live, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            if (prepared.Outcome != CharacterCreationFoundationOutcomes.Success
                || prepared.Value is not { } computation || prepared.Blockers.Count != 0)
                return new(prepared.Outcome, null, prepared.Blockers);
            // The first operation and Core owner lease have ended. Re-admit
            // through normal status/current checks; never renew inside either
            // lease or substitute an already issued review as authority.
            if (!isCurrent())
                return CompletionUnavailable<CharacterCreationCompletionDraftReview>();
            var completed = await ReviewNativeProposalAsync(issued, request,
                () => CompletionUnavailable<CharacterCreationCompletionDraftReview>(),
                live => isCurrent()
                    ? service.CompleteDraftReviewWithCampaign(owner, workspace, request, computation, live, cancellationToken)
                    : CompletionUnavailable<CharacterCreationCompletionDraftReview>(),
                cancellationToken).ConfigureAwait(false);
            if (completed is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } review, Blockers.Count: 0 }
                && isCurrent() && computation.StartingCashFor(review) is { } cash)
                _completionDraftCash.Add(review, cash);
            return completed;
        }
    }

    public Task<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>> ApplyCreationCompletionDraftAsync(
        CharacterCreationCompletionDraftReview review, string idempotencyKey, bool explicitlyConfirmed,
        CancellationToken cancellationToken = default, Func<bool>? isCurrentPage = null)
    {
        ArgumentNullException.ThrowIfNull(review);
        if (!explicitlyConfirmed)
            return Task.FromResult(CompletionUnavailable<CharacterCreationCompletionDraftReceipt>(
                CharacterCreationFinalizationBlockers.ExplicitConfirmationRequired));
        if (!_completionDraftReviews.TryGetValue(review, out var issued))
            return Task.FromResult(CompletionUnavailable<CharacterCreationCompletionDraftReceipt>());
        return WithWorkspaceActivationGateAsync(
            () => ApplyIssuedCompletionDraftAsync(review, issued, idempotencyKey, cancellationToken, isCurrentPage), cancellationToken);
    }

    private async Task<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>> ApplyIssuedCompletionDraftAsync(
        CharacterCreationCompletionDraftReview review, CompletionDraftReviewDisplay issued, string key,
        CancellationToken cancellationToken, Func<bool>? isCurrentPage)
    {
        if (issued.Command is { } previous)
            return previous.IdempotencyKey == key && issued.Proposal.Mode == CompletionOperationMode.Draft
                ? await RecoverCompletionDraftAsync(issued, cancellationToken)
                : CompletionUnavailable<CharacterCreationCompletionDraftReceipt>(CharacterCreationFinalizationBlockers.IdempotencyConflict);
        if (issued.Display.DisplayOwnerContext is not { } owner || _creationCompletionService is not { } service
            || isCurrentPage?.Invoke() == false || !IsCreationCompletionDraftReviewCurrent(review)
            || !await Task.Run(() => CharacterCreationFinalizationDigest.Compute(review)
                == CharacterCreationFinalizationDigest.Compute(issued.Frozen), cancellationToken))
            return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>();
        var command = issued.Excluded != StarterGroup.None
            ? await Task.Run(() => SelectedDraftCommand(issued, key, cancellationToken), cancellationToken)
            : issued.Proposal.Session is { } session
            ? await Task.Run(() => session.CreateDraftApplyRequest(issued.Frozen, key, true, cancellationToken).Value, cancellationToken)
            : new CharacterCreationCompletionDraftApplyRequest(CharacterCreationCompletionDraftApplyRequest.SchemaV1,
                issued.Frozen, key, true);
        if (command is null || !CharacterCreationCompletionDraftTransaction.IsConfirmed(command))
            return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>();
        CharacterCreationCompletionDraftApplyComputation? calculation = null;
        if (issued.Proposal.NativeExecution is not null)
        {
            // Read-only, exact-command calculation may outlast a signed read
            // window. It holds no Apply permission and cannot write. Release its
            // operation/owner lease before admitting the actual save.
            var prepared = await ReviewNativeProposalAsync(issued.Proposal, command.Review.Review.Request,
                () => CompletionUnavailable<CharacterCreationCompletionDraftApplyComputation>(),
                live => service.PrepareDraftApplyWithCampaign(owner, command, live, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            if (prepared is not { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } ready, Blockers.Count: 0 })
                return prepared.Blockers.Contains(CharacterCreationCompletionReviewSchemas.SnapshotConflict)
                    ? new(CharacterCreationFoundationOutcomes.Conflict, null, ["creation-completion-review-refresh-required"])
                    : new(prepared.Outcome, null, prepared.Blockers);
            calculation = ready;
        }
        (string Digest, CompletionCustody Custody) retained;
        try
        {
            retained = await Task.Run(() => (
                CharacterCreationCompletionDraftRules.CommandDigest(command),
                CaptureCompletionCustody(owner, command).WithDraftRound(issued.Proposal.Settlement)), cancellationToken);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        { return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>(); }
        cancellationToken.ThrowIfCancellationRequested();
        using var campaignOperation = issued.Proposal.NativeExecution is null ? null
            : await AdmitNativeProposalPhaseAsync(issued.Proposal, CharacterCreationCampaignPhase.Apply, cancellationToken, isCurrentPage)
                .ConfigureAwait(false);
        if ((command.Review.Review.Request.CampaignAuthority is null) != (issued.Proposal.NativeExecution is null)
            || issued.Proposal.NativeExecution is not null && campaignOperation is null)
            return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>();
        lock (issued.Proposal)
        {
            if (isCurrentPage?.Invoke() == false || !IsCreationCompletionDraftReviewCurrent(review)
                || !RetainDurableCompletionOperation(issued.Display, CompletionOperationMode.Draft, review, key,
                    retained.Custody))
                return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>();
            // Retain mode, exact command and key before any dispatch can begin.
            issued.Command = command;
            issued.CommandDigest = retained.Digest;
            issued.Proposal.Mode = CompletionOperationMode.Draft;
        }
        int entered = 0;
        try
        {
            issued.Result = await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (isCurrentPage?.Invoke() == false || !CompletionDisplayCurrent(issued.Display)
                    || issued.Proposal.Session is { } currentSession
                        && currentSession.CreateReviewRequest(cancellationToken).Value is null)
                    return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>();
                var live = campaignOperation is null ? null : CharacterCreationCampaignExecutionContext.Capture(
                    campaignOperation, CharacterCreationCampaignPhase.Apply, cancellationToken);
                if (campaignOperation is not null && live?.Binding != command.Review.Review.Request.CampaignAuthority)
                    return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>();
                try { _completionCustody!.ValidateDraftDispatch(retained.Custody); }
                catch (Exception error) when (error is not OutOfMemoryException)
                { return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>(); }
                issued.Proposal.Session?.Invalidate();
                Interlocked.Exchange(ref entered, 1);
                // The retained command/mode already consumes this proposal. Its live
                // campaign predicate still owns the remote lifetime during Core's
                // revalidations (including the final write fence). Retire it only
                // after this synchronous dispatch, also on an uncertain failure.
                try
                {
                    return live is null ? service.ApplyDraft(owner, command, cancellationToken)
                        : calculation is not null
                            ? service.ApplyCalculatedDraftWithCampaign(owner, command, calculation, live, cancellationToken)
                            : CompletionUnavailable<CharacterCreationCompletionDraftReceipt>();
                }
                finally
                {
                    issued.Proposal.RetireRemote?.Invoke();
                }
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (Volatile.Read(ref entered) == 0)
        {
            issued.Result = CompletionUnavailable<CharacterCreationCompletionDraftReceipt>();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            issued.Result = DraftOutcomeUnknown();
        }
        if (issued.Result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } receipt }
            && CompletionDraftReceiptMatches(issued, receipt))
            return await ReopenCompletionDraftAsync(issued, receipt, cancellationToken);
        if (issued.Result is { Value: null } rejected && rejected.Outcome != "outcome-unknown") return rejected;
        issued.Result = DraftOutcomeUnknown();
        return await RecoverCompletionDraftAsync(issued, cancellationToken);
    }

    private async Task<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>> RecoverCompletionDraftAsync(
        CompletionDraftReviewDisplay issued, CancellationToken cancellationToken)
    {
        if (issued.Proposal.Mode != CompletionOperationMode.Draft || issued.Command is not { } command)
            return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>(CharacterCreationFinalizationBlockers.IdempotencyConflict);
        if (issued.Result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } known }
            && CompletionDraftReceiptMatches(issued, known))
            return await ReopenCompletionDraftAsync(issued, known, cancellationToken);
        if (issued.Result?.Outcome != "outcome-unknown")
            return issued.Result ?? CompletionUnavailable<CharacterCreationCompletionDraftReceipt>();
        if (issued.Display.DisplayOwnerContext is not { } owner || !IsNativePersistenceOwnerCurrent(owner)
            || _creationCompletionService is not { } service) return DraftOutcomeUnknown();
        try
        {
            // Never call ApplyDraft here, even when LookupDraft finds nothing.
            var lookup = new CharacterCreationCompletionDraftReceiptLookup(
                CharacterCreationCompletionDraftReceiptLookup.SchemaV1, command.Review.Binding.WorkspaceId,
                command.IdempotencyKey, issued.CommandDigest!);
            var result = await Task.Run(() => service.LookupDraft(owner, lookup, CancellationToken.None));
            if (result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } receipt }
                && CompletionDraftReceiptMatches(issued, receipt))
                return await ReopenCompletionDraftAsync(issued, receipt, cancellationToken);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { }
        return issued.Result = DraftOutcomeUnknown();
    }

    private static bool CompletionDraftReceiptMatches(CompletionDraftReviewDisplay issued,
        CharacterCreationCompletionDraftReceipt receipt)
    {
        if (issued.Command is not { } command) return false;
        var binding = command.Review.Binding;
        return receipt.Schema == CharacterCreationCompletionDraftReceipt.SchemaV1
            && receipt.WorkspaceId == binding.WorkspaceId
            && CharacterCreationFinalizationDigest.IsCanonical(receipt.ReceiptId)
            && receipt.PreviousContentRevision == binding.ContentRevision
            && receipt.ContentRevision == binding.ContentRevision + 1
            && receipt.PreviousSavedRevision == binding.SavedRevision && receipt.SavedRevision == receipt.ContentRevision
            && receipt.PreviousRawCharacterXmlDigest == binding.RawCharacterXmlDigest
            && receipt.RawCharacterXmlDigest == binding.RawCharacterXmlDigest
            && receipt.PreviousAuxiliaryStateDigest == binding.AuxiliaryStateDigest
            && receipt.DraftReviewDigest == command.Review.DraftReviewDigest
            && CharacterCreationFinalizationDigest.IsCanonical(receipt.BaselineDigest)
            && receipt.IdempotencyKeyDigest == CharacterCreationFinalizationDigest.ComputeIdempotencyKeyDigest(command.IdempotencyKey)
            && receipt.CommandDigest == issued.CommandDigest
            && receipt.CommandDigest == CharacterCreationCompletionDraftRules.CommandDigest(command)
            && receipt.ReceiptDigest == CharacterCreationCompletionDraftRules.ReceiptDigest(receipt);
    }

    private async Task<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>> ReopenCompletionDraftAsync(
        CompletionDraftReviewDisplay issued, CharacterCreationCompletionDraftReceipt receipt, CancellationToken cancellationToken)
    {
        var success = new CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>(
            CharacterCreationFoundationOutcomes.Success, receipt, []);
        issued.Result = success; // Confirmed durability survives every later UI failure.
        _completionDraftReceipts.GetValue(receipt, _ => issued);
        try
        {
            if (!CanReturnFromCreationCompletion(issued.Display)
                || issued.Display.DisplayOwnerContext is not { } owner
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter bound
                || _creationCompletionReader is not { } reader) return NeedsReopen();
            await bound.LoadAsync(owner, receipt.WorkspaceId, cancellationToken);
            if (!DraftRevisionCurrent(issued, receipt)) return NeedsReopen();
            var reopened = State;
            var fresh = await Task.Run(() => ReadCreationAuthority(reopened,
                () => reader.LoadCompletionInputsWithLoadout(owner,
                    new(receipt.WorkspaceId) { IncludeKarmaPurchasePolicy = true }, cancellationToken), cancellationToken), cancellationToken);
            if (!DraftRevisionCurrent(issued, receipt) || !CompletionDisplayCurrent(reopened)
                || fresh is not { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } inputs }
                || inputs.Skills.Binding.WorkspaceId != receipt.WorkspaceId
                || inputs.Skills.Binding.ContentRevision != receipt.ContentRevision
                || inputs.Skills.Binding.SavedRevision != receipt.SavedRevision) return NeedsReopen();
            await SyncShellAsync(cancellationToken);
            if (!DraftRevisionCurrent(issued, receipt)) return NeedsReopen();
            issued.Reopened = State;
            if (!await RetireCompletionRoundAfterDraftAsync(issued, receipt, cancellationToken))
            {
                _notice = CreationFlowStrings.Get("Completion.Draft.ReopenedAiPending",
                    "Your draft is saved. Check the earlier AI request before asking for new suggestions.");
                NotifyChanged();
                return issued.Result = new(CharacterCreationFoundationOutcomes.Success, receipt,
                    ["completion.android.original-recovery-required"]);
            }
            if (!DraftRevisionCurrent(issued, receipt)) return NeedsReopen();
            _notice = CreationFlowStrings.Get("Completion.Draft.Reopened", "Your saved draft has reopened in Creation.");
            NotifyChanged();
            return IsCreationCompletionDraftReceiptCurrent(receipt) ? success : NeedsReopen();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return NeedsReopen(); }

        CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt> NeedsReopen()
            => issued.Result = new(CharacterCreationFoundationOutcomes.Success, receipt,
                [CharacterCreationFinalizationBlockers.PostCommitReopenRequired]);
    }

    private bool DraftRevisionCurrent(CompletionDraftReviewDisplay issued, CharacterCreationCompletionDraftReceipt receipt)
        => CanReturnFromCreationCompletion(issued.Display) && State.Error is null && !State.IsBusy
            && State.ConflictState is null && State.Profile?.Created == false
            && State.WorkspaceId == receipt.WorkspaceId && State.ContentRevision == receipt.ContentRevision
            && State.SavedRevision == receipt.SavedRevision;

    internal bool CanDisplayCreationCompletionDraftReceipt(CharacterCreationCompletionDraftReceipt receipt)
        => _completionDraftReceipts.TryGetValue(receipt, out var issued) && CanReturnFromCreationCompletion(issued.Display);

    internal bool IsCreationCompletionDraftReceiptCurrent(CharacterCreationCompletionDraftReceipt receipt)
        => _completionDraftReceipts.TryGetValue(receipt, out var issued) && issued.Reopened is { } reopened
            && DraftRevisionCurrent(issued, receipt) && CompletionDisplayCurrent(reopened);

    private static CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt> DraftOutcomeUnknown()
        => new("outcome-unknown", null, [CompletionOutcomeUnknown]);
}
