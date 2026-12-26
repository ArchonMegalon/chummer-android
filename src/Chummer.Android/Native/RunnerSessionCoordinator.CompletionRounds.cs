using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal const string CompletionRoundCapacity = "completion-round-capacity";

    internal string? StarterLanguages => _account is AndroidAccountLinkService service && Account.IsLinked
        ? service.StarterLanguages : null;

    internal static CompletionRoundIntent CreateHostedCompletionWireIntent(CompletionAssistantIntent intent)
        => new CompletionRoundIntent(intent.ArchetypeId, intent.Concept, intent.SecondaryRole,
            intent.PlayStyle, intent.Reserves.Karma, intent.Reserves.Nuyen,
            intent.MaximumAdditionalPurchaseSpend ?? 0m, intent.MaximumAdditionalPowerPointKarmaSpend ?? 0)
        {
            RolePriority = intent.RolePriority,
            VehicleRequirements = intent.VehicleRequirements,
            NativeLanguageSourceId = intent.NativeLanguageSourceId,
            PreferredTradition = intent.PreferredTradition,
            PreferredStream = intent.PreferredStream,
            StartingLifestyleId = intent.StartingLifestyleId
        };

    private readonly WorkspaceContinuationExportService? _completionContinuationExporter;
    private RemoteCompletionAdvice? _completionRoundAdvice;
    private sealed record HostedInterrupted(Chummer.Application.Owners.OwnerContextStamp Owner, CompletionRoundCustody Custody);
    private HostedInterrupted? _completionHostedInterrupted;

    // Allocate before Send starts so Stop can name its original even when the
    // first custody observation precedes BeginRound. This grants no authority.
    internal sealed class CompletionAiAttempt
    {
        internal string OpenId { get; } = Guid.NewGuid().ToString("N");
    }

    internal bool CanResumeCreationCompletionAi()
        => Volatile.Read(ref _completionHostedInterrupted) is { } pending
            && State.DisplayOwnerContext == pending.Owner && IsNativePersistenceOwnerCurrent(pending.Owner)
            && State.WorkspaceId?.Value == pending.Custody.Workspace
            && State.ContentRevision == pending.Custody.ContentRevision && State.SavedRevision == pending.Custody.SavedRevision;

    private sealed class RemoteCompletionAdvice(Func<bool> current)
    {
        private int _retired;
        internal CompletionOodaAdviceReview? Review;
        internal bool Current() => Volatile.Read(ref _retired) == 0 && current();
        internal void Retire()
        {
            Interlocked.Exchange(ref _retired, 1);
            // Requires advice327's nonblocking Invalidate. No Core review lock on UI.
            Volatile.Read(ref Review)?.Invalidate();
        }
    }

    internal void RetireCreationCompletionAdvice()
        => Volatile.Read(ref _completionRoundAdvice)?.Retire();

    // All snapshot export, preparation, advice decoding and fresh Core evaluation
    // runs on this worker. The workspace gate serializes mutation/admission, but
    // is NOT an owner lease. Core/account acquire their leases synchronously.
    internal Task<CharacterCreationFoundationResult<CompletionAssistantProposal>>
        BuildCreationCompletionAiProposalAsync(CharacterCreationCompletionReviewInputs inputs,
            CompletionAssistantIntent intent, bool externalProcessingConsent, Func<bool> isCurrentPage,
            Action<CompletionRoundProgress>? progress = null, CancellationToken ct = default,
            CompletionAiAttempt? attempt = null)
        => Task.Run(async () =>
        {
            if (ct.IsCancellationRequested || !isCurrentPage()) return AiBlocked("completion.ooda.stale");
            // Receipt readback owns the workspace gate independently and must precede
            // new signing/permission admission, even when campaign access was revoked.
            if (HasColdCompletionCustody())
            {
                _ = await RecoverColdCompletionAsync(ct).ConfigureAwait(false);
                return AiBlocked("completion.android.original-recovery-required");
            }
            var custodyState = await ReadCreationCompletionAiCustodyAsync(ct).ConfigureAwait(false);
            // Full storage alone names no recoverable original. Recheck under
            // the workspace gate after giving pending Apply custody priority.
            if (custodyState is not (CompletionAiCustodyState.Empty or CompletionAiCustodyState.Capacity))
            {
                await RecoverCreationCompletionAiAsync(cancel: false, ct, recoveryCurrent: isCurrentPage).ConfigureAwait(false);
                return AiBlocked("completion.android.original-recovery-required");
            }
            return await WithWorkspaceActivationGateAsync(async () =>
        {
            if (!externalProcessingConsent) return AiBlocked("completion.ai-disabled");
            if (_account is not AndroidAccountLinkService account || !account.Snapshot.IsLinked)
                return AiBlocked("completion.android.link-required");
            if (!_completionInputs.TryGetValue(inputs, out var issued)
                || issued.Display.DisplayOwnerContext is not { } owner
                || owner.Owner.IsLocalSingleUser || !CompletionDisplayCurrent(issued.Display)
                || intent.OwnerContext != owner || intent.InputsSnapshotDigest != issued.SnapshotDigest
                || !isCurrentPage()) return AiBlocked("completion.ooda.stale");
            var display = issued.Display;
            // Profile hydration may recreate the session for the same selected
            // runner. Switching away and back retires the issued inputs.
            bool DisplayCurrent() => !_disposed && !ct.IsCancellationRequested && isCurrentPage()
                && SaveFeedbackContext.Selection == issued.Selection
                && CompletionDisplayCurrent(display) && IsCreationCompletionRecoveryOwnerCurrent(display)
                && display.Session.ActiveWorkspaceId == display.WorkspaceId
                && State.Session.ActiveWorkspaceId == display.WorkspaceId
                && inputs.SnapshotDigest == issued.SnapshotDigest;
            if (!DisplayCurrent()) return AiBlocked("completion.ooda.stale");
            string failureCode = "completion.android.original-recovery-required";
            try
            {
                if (_completionCustody is null) return AiBlocked("completion.android.storage-unavailable");
                // Includes in-process original commands. Never acquire new campaign
                // permission while their existing exact receipt/recovery lane is pending.
                if (await ReadNativePendingCompletionAsync(owner, ct).ConfigureAwait(false))
                    return AiBlocked("completion.android.original-recovery-required");
                var history = _completionCustody.ReadRoundsWithCapacity();
                if (history.Rounds.Any(row => row.Retirement is null && row.SameOwner(owner)
                    && row.Workspace == display.WorkspaceId!.Value.Value))
                    return AiBlocked("completion.android.original-recovery-required");
                if (history.AtCapacity) return AiBlocked(CompletionRoundCapacity);
                // Both prior-custody reads succeeded; no new journal write has begun.
                failureCode = "completion.android.selection-unavailable";
                if (_completionContinuationExporter is null)
                    return AiBlocked("completion.android.selection-unavailable");

                // Use the existing signed roster and a freshly owner-admitted Core
                // export. Equal workspace names/revisions alone are insufficient.
                await RefreshContinuationCatalogAsync(ct, includeCampaigns: false).ConfigureAwait(false);
                if (!DisplayCurrent()) return AiBlocked("completion.ooda.stale");
                var catalog = Volatile.Read(ref _continuationCatalog);
                long selectionGeneration = Volatile.Read(ref _continuationCatalogGeneration);
                var matches = catalog?.Items.Where(row => row.Character.WorkspaceId == display.WorkspaceId!.Value.Value).ToArray();
                if (catalog?.Owner != owner || matches is not { Length: 1 }
                    || matches[0] is not { RemoteRevision: >= 1, ServerToken: { } serverToken } selected)
                    return AiBlocked("completion.android.selection-unavailable");
                // A synchronized frozen bundle is a signed pointer, deliberately without
                // an inline Continuation. Match the current owner-bound Core export;
                // never substitute ambient hosted rules or manufacture linked identity.
                var remote = await ReadSynchronizedCompletionAsync(owner, display.WorkspaceId!.Value, selected, ct).ConfigureAwait(false);
                if (!DisplayCurrent()) return AiBlocked("completion.ooda.stale");
                if (remote is null)
                    return AiBlocked("completion.android.source-sync-required");
                var exported = _completionContinuationExporter.Export(owner, display.WorkspaceId!.Value);
                if (!exported.Success || exported.Value?.SnapshotDigest != remote.SnapshotDigest
                    || remote.Snapshot.Workspace.ContentRevision != display.ContentRevision
                    || remote.Snapshot.Workspace.SavedRevision != display.SavedRevision || !DisplayCurrent())
                    return AiBlocked("completion.android.selection-unavailable");
                var selection = new CompletionRoundSelection(selected.Character.WorkspaceId,
                    selected.RemoteRevision!.Value, serverToken, remote.SnapshotDigest);
                var credential = account.OwnerAuthority.Capture();
                if (credential?.InstallationId is not { } installation)
                    return AiBlocked("completion.android.link-required");

                var wireIntent = CreateHostedCompletionWireIntent(intent);
                var serverIntent = new CompletionAssistantIntent(owner, inputs.SnapshotDigest, wireIntent.ArchetypeId,
                    new([], []), new(Karma: wireIntent.KarmaReserve, Nuyen: wireIntent.NuyenReserve))
                {
                    RolePriority = wireIntent.RolePriority,
                    VehicleRequirements = wireIntent.VehicleRequirements,
                    Concept = wireIntent.Concept, SecondaryRole = wireIntent.SecondaryRole, PlayStyle = wireIntent.PlayStyle,
                    MaximumAdditionalPurchaseSpend = wireIntent.MaximumAdditionalPurchaseSpend,
                    MaximumAdditionalPowerPointKarmaSpend = wireIntent.MaximumAdditionalPowerPointKarmaSpend,
                    NativeLanguageSourceId = wireIntent.NativeLanguageSourceId,
                    PreferredTradition = wireIntent.PreferredTradition,
                    PreferredStream = wireIntent.PreferredStream,
                    StartingLifestyleId = wireIntent.StartingLifestyleId
                };
                failureCode = "completion.android.execution-identity-invalid";
                var prepared = await PrepareNativeCompletionCampaignAsync(account, owner, selection,
                    exported.Value!, inputs, intent, Current, ct, serverIntent).ConfigureAwait(false);
                if (prepared.Value is not { } local)
                    return new(prepared.Outcome, null, prepared.Blockers);
                if (local.RequestSemantics is not { Schema: CompletionOodaRequestSemantics.SourcebookExecutionV4
                        or CompletionOodaRequestSemantics.ResultExecutionV5 } semantics
                    || !semantics.Matches(local.Inputs, local.AuthorizedBaseline)
                    || local.BaselineReview.Value is not { } baselineReview
                    || !semantics.Matches(baselineReview.Request)
                    || local.AuthorizedBaseline.CampaignAuthority is null)
                    return AiBlocked("completion.android.execution-identity-invalid");
                var scope = Enum.GetValues<CompletionOodaAspect>()
                    .Select(aspect => new CompletionOodaScope(aspect, CompletionOodaRequirement.Evaluate)).ToArray();
                string digest = CompletionOodaScopeIdentity.Compute(local.Inputs, local.Intent,
                    local.AuthorizedBaseline, scope, local.RequestSemantics);

                bool Current() => DisplayCurrent()
                    && ReferenceEquals(account.OwnerAuthority.Capture(), credential)
                    && ReferenceEquals(Volatile.Read(ref _continuationCatalog), catalog)
                    && Volatile.Read(ref _continuationCatalogGeneration) == selectionGeneration;
                var operation = new CompletionRoundRequest(CompletionOodaAdviceReview.WireSchema, installation,
                    attempt?.OpenId ?? Guid.NewGuid().ToString("N"), new(selection, "complete", wireIntent, new(4, 3, CompletionRoundLimits.MaximumCompleteSeconds))
                        { QualityReviewSchema = CompletionQualityBundleQuote.SchemaV1 })
                    { SupportsQualityContactReviewV1 = true };
                var active = new RemoteCompletionAdvice(Current);
                Interlocked.Exchange(ref _completionRoundAdvice, active)?.Retire();
                var capture = CompletionOodaAdviceReview.Capture(local.Inputs, local.Intent, local.AuthorizedBaseline,
                    scope, operation, () => Current() ? selection : null, active.Current, ct, local.RequestSemantics);
                if (capture.Value is not { } advice) return new(capture.Outcome, null, capture.Blockers);
                Volatile.Write(ref active.Review, advice);
                using var canceled = ct.Register(active.Retire);
                if (!active.Current()) { active.Retire(); return AiBlocked("completion.ooda.stale"); }
                var custody = new CompletionRoundCustody(owner.Owner.Value, owner.AuthorityInstanceId, owner.TransitionRevision,
                    display.WorkspaceId!.Value.Value, display.ContentRevision, display.SavedRevision, inputs.SnapshotDigest,
                    digest, operation, operation) { RequestSemantics = local.RequestSemantics };
                // BeginRound may retain custody before throwing; never classify that as pre-custody.
                failureCode = "completion.android.original-recovery-required";
                if (!_completionCustody.BeginRound(custody, out bool atCapacity))
                {
                    active.Retire();
                    return AiBlocked(atCapacity ? CompletionRoundCapacity : "completion.android.original-recovery-required");
                }

                long sequence = 0;
                int round = 0;
                void Report(CompletionRoundPhase phase) => progress?.Invoke(new(phase, round, ++sequence));
                Report(CompletionRoundPhase.Waiting);
                var result = await SendCreationCompletionCommandAsync(owner, operation, cancel: false, status: false,
                    externalProcessingConsent, active.Current, ct).ConfigureAwait(false);
                while (true)
                {
                    if (!active.Current()) { active.Retire(); return AiBlocked("completion.ooda.stale"); }
                    if (result.Response is not { } response)
                    {
                        active.Retire();
                        return AiTransportBlocked(result);
                    }
                    // Observe even nonterminal admitted replies, in exact dispatch
                    // order. Missing round receipts cannot be reconstructed here.
                    if (response.CandidateAdvice is not null && round > 0) Report(CompletionRoundPhase.CoreEvaluate);
                    if (response.State == "AwaitingQualities")
                    {
                        var waiting = advice.Observe(response, ct);
                        if (waiting.Outcome != CompletionOodaOutcome.Incomplete
                            || !waiting.Blockers.Contains(QualityReviewRequired, StringComparer.Ordinal))
                        { active.Retire(); return AiBlocked("completion.android.original-recovery-required"); }
                        // The settled paid reply only announces the human review
                        // phase. Its initial projection deliberately has no quote.
                        // Read the retained operation once; never repeat a paid
                        // round to obtain the separately evaluated Quality costs.
                        if (response.QualityBundle is not { Selection: not null, Quote: not null })
                        {
                            result = await account.ReadCompletionQualityBundleAsync(owner, custody.LastCommand, ct)
                                .ConfigureAwait(false);
                            if (!active.Current()) { active.Retire(); return AiBlocked("completion.ooda.stale"); }
                            if (result.Response is not { } quoted)
                            { active.Retire(); return AiTransportBlocked(result); }
                            response = quoted;
                        }
                        if (!ObserveNativeQuality(new(display, local, custody, response, active), result, out _))
                        { active.Retire(); return AiBlocked("completion.android.original-recovery-required"); }
                        return AiBlocked(QualityReviewRequired);
                    }
                    var handoff = await ObserveNativeCompletionAdviceAsync(account, owner, selection, local, advice,
                        response, custody, active.Current, ct).ConfigureAwait(false);
                    if (handoff.Outcome == CompletionOodaOutcome.ReadyForReview
                        && handoff.Proposal is { } proposal && handoff.Session is { } session)
                    {
                        if (!active.Current() || session.CreateReviewRequest(ct).Value is null)
                        { active.Retire(); return AiBlocked("completion.ooda.stale"); }
                        var settlement = CompletionRoundSettlement.Observe(custody, owner, result);
                        if (settlement is null)
                        { active.Retire(); return AiBlocked("completion.android.original-recovery-required"); }
                        var originalGroups = StarterBaseline.Capture(local.Inputs);
                        _completionProposals.Add(proposal, new(display, proposal.ProposalDigest, session)
                        {
                            Baseline = originalGroups, ChangedGroups = originalGroups.Changes(proposal.Evaluation.Value!.Review.Request),
                            RemoteCurrent = active.Current,
                            RetireRemote = active.Retire,
                            Settlement = settlement,
                            NativeExecution = new(selection, local.AuthorizedBaseline.CampaignAuthority!,
                                CharacterCreationFinalizationDigest.Compute(response.CandidateAdvice), Current, semantics)
                        });
                        return new(CharacterCreationFoundationOutcomes.Success, proposal, handoff.Blockers);
                    }
                    if (response.State != "open" || !response.CanDispatch || response.PendingRound is not null)
                    {
                        active.Retire();
                        return AiCompletionHandoffBlocked(response, handoff);
                    }
                    round = response.NextRound;
                    var command = operation with { Open = null, Round = round, ExpectedVersion = response.Version };
                    if (advice.CaptureRound(command, ct) is { } issue)
                    { active.Retire(); return AiBlocked(issue); }
                    custody = _completionCustody.AdvanceRound(custody, command);
                    if (!active.Current()) { active.Retire(); return AiBlocked("completion.ooda.stale"); }
                    Report(CompletionRoundPhase.Propose);
                    // The provider's internal phases are unknown. This is only
                    // the actual signed dispatch/wait, never fabricated progress.
                    Report(CompletionRoundPhase.Waiting);
                    result = await SendCreationCompletionCommandAsync(owner, command, false, false,
                        externalProcessingConsent, active.Current, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                RetireCreationCompletionAdvice();
                return AiBlocked("completion.android.canceled-local");
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                RetireCreationCompletionAdvice();
                return AiBlocked(failureCode);
            }
        }, ct).ConfigureAwait(false);
        }, ct);

    internal static CharacterCreationFoundationResult<CompletionOodaPreparedContext> PrepareCreationCompletionAiContext(
        CharacterCreationCompletionReviewInputs inputs, CompletionAssistantIntent intent, CancellationToken ct = default)
    {
        var prepared = CompletionOodaPreparation.PrepareMissingOnlyWithCompleteAssessment(inputs, intent,
            CharacterCreationPolicyRequirement.Complete, inputs.EffectivePolicy?.PolicyDigest, ct);
        if (prepared.Value is not { } local)
            return new(prepared.Outcome, null, ["completion.round.complete-capability-unavailable", .. prepared.Blockers]);
        var assessment = CharacterCreationCompleteAssessmentService.AssessAuthority(
            local.Inputs, local.BaselineReview.Value!.Request, ct);
        return assessment.Outcome == CharacterCreationFoundationOutcomes.Success
            && assessment.Value?.MayRequestCompleteCandidate == true ? prepared
            : new(CharacterCreationFoundationOutcomes.Blocked, null,
                ["completion.round.complete-capability-unavailable", .. prepared.Blockers, .. assessment.Blockers]);
    }

    // Shared with focused managed transport/coordinator tests; it grants no owner
    // authority. The signed service re-admits the exact stamp and installation.
    internal Task<AndroidCompletionRoundResult> SendCreationCompletionCommandAsync(
        Chummer.Application.Owners.OwnerContextStamp owner, CompletionRoundRequest command,
        bool cancel, bool status, bool consent, Func<bool> current, CancellationToken ct = default)
    {
        if (!current()) return Task.FromResult(new AndroidCompletionRoundResult(AndroidCompletionRoundOutcome.OwnerChanged));
        if (_account is not AndroidAccountLinkService account || !account.Snapshot.IsLinked)
            return Task.FromResult(new AndroidCompletionRoundResult(AndroidCompletionRoundOutcome.Unavailable));
        return cancel ? account.CancelCompletionRoundAsync(owner, command, ct)
            : status ? account.ReadCompletionRoundStatusAsync(owner, command, ct)
            : command.Open is not null ? account.OpenCompletionRoundAsync(owner, command, consent, ct)
            : account.RunCompletionRoundAsync(owner, command, consent, ct);
    }

    internal enum CompletionAiCustodyState { Unavailable, Empty, Retained, Capacity }

    // Send stays fenced when local history cannot be read. Presentation must
    // distinguish that failure from a positively observed retained request.
    // A journal read fault is latched for this process; missing storage also
    // stays unavailable. Neither state offers an in-process retry in the UI.
    internal async Task<bool> HasCreationCompletionAiCustodyAsync(CancellationToken ct = default)
        => await ReadCreationCompletionAiCustodyAsync(ct).ConfigureAwait(false) != CompletionAiCustodyState.Empty;

    internal Task<CompletionAiCustodyState> ReadCreationCompletionAiCustodyAsync(CancellationToken ct = default)
        => Task.Run(() =>
        {
            try
            {
                var display = State;
                if (display.DisplayOwnerContext is not { } owner || _completionCustody is null)
                    return CompletionAiCustodyState.Unavailable;
                var history = _completionCustody.ReadRoundsWithCapacity();
                // A real original always wins over fullness; never hide Check/Stop.
                return history.Rounds.Any(row => row.Retirement is null && row.SameOwner(owner)
                    && row.Workspace == display.WorkspaceId?.Value)
                    ? CompletionAiCustodyState.Retained
                    : history.AtCapacity ? CompletionAiCustodyState.Capacity : CompletionAiCustodyState.Empty;
            }
            catch (Exception error) when (error is not OutOfMemoryException) { return CompletionAiCustodyState.Unavailable; }
        }, ct);

    // Read status by original identity, also after cold restart. Retain installation,
    // OpenId, command/version and paid fence. Never accept advice with lost history.
    internal Task<CharacterCreationFoundationResult<CompletionAssistantProposal>> RecoverCreationCompletionAiAsync(
        bool cancel, CancellationToken ct = default, bool resumeInterrupted = false,
        CompletionAiAttempt? cancelAttempt = null, Func<bool>? recoveryCurrent = null)
    {
        // Status and Continue can queue behind a runner switch just like Stop.
        // Reject stale callbacks before retiring anything owned by a newer page.
        long selection = SaveFeedbackContext.Selection;
        var display = State;
        bool RecoveryCurrent() => !_disposed && !ct.IsCancellationRequested
            && SaveFeedbackContext.Selection == selection && (recoveryCurrent?.Invoke() ?? true)
            && display.WorkspaceId is not null && display.Session.ActiveWorkspaceId == display.WorkspaceId
            && State.Session.ActiveWorkspaceId == display.WorkspaceId
            && IsCreationCompletionRecoveryOwnerCurrent(display);
        if (!RecoveryCurrent()) return Task.FromResult(AiBlocked("completion.ooda.stale"));
        var interrupted = Interlocked.Exchange(ref _completionHostedInterrupted, null);
        RetireCreationCompletionAdvice(); // synchronous, before any wait
        Interlocked.Exchange(ref _completionRecoveredSettlement, null);
        return Task.Run(() => WithWorkspaceActivationGateAsync(async () =>
        {
            try
            {
                if (!RecoveryCurrent() || _completionCustody is null || display.DisplayOwnerContext is not { } owner
                    || !IsNativePersistenceOwnerCurrent(owner) || State.Session.OwnerContext != owner)
                    return AiBlocked("completion.ooda.stale");
                var row = _completionCustody.ReadActiveRounds().SingleOrDefault(x => x.SameOwner(owner)
                    && x.Workspace == display.WorkspaceId?.Value);
                if (row is null) return AiBlocked("completion.android.no-operation");
                if (cancel && cancelAttempt is not null && row.Original.OpenId != cancelAttempt.OpenId)
                    return AiBlocked("completion.ooda.stale");
                bool originalRevision = display.ContentRevision == row.ContentRevision && display.SavedRevision == row.SavedRevision;
                if (!row.CanRead(owner) || resumeInterrupted && !originalRevision) return AiBlocked("completion.ooda.stale");
                bool Current() => IsNativePersistenceOwnerCurrent(owner)
                    && State.DisplayOwnerContext == owner && State.Session.OwnerContext == owner
                    && State.WorkspaceId == display.WorkspaceId && State.ContentRevision == display.ContentRevision
                    && State.SavedRevision == display.SavedRevision && RecoveryCurrent();
                var command = row.Quality?.PendingCommand
                    ?? (!cancel && !resumeInterrupted ? CreationCompletionCustodyJournal.ConfirmedQualityCommand(row) : null)
                    ?? row.LastCommand;
                bool originalStatusRead = false;
                AndroidCompletionRoundResult result;
                if (resumeInterrupted)
                {
                    if (cancel || interrupted?.Owner != owner || !Current()
                        || CharacterCreationFinalizationDigest.Compute(interrupted.Custody) != CharacterCreationFinalizationDigest.Compute(row)
                        || _account is not AndroidAccountLinkService resumeAccount)
                        return AiBlocked("completion.ooda.stale");
                    result = await resumeAccount.ResumeCompletionRoundAsync(owner, command, ct).ConfigureAwait(false);
                }
                // A settled Quality checkpoint needs its authenticated original status.
                // The original hosted round only recorded the transition to review.
                // Keep unresolved mutations on their original operation lookup.
                else if (!cancel && row.Quality is { PendingCommand: null }
                    && row.Original.Open?.QualityReviewSchema == CompletionQualityBundleQuote.SchemaV1
                    && _account is AndroidAccountLinkService linked && linked.Snapshot.IsLinked)
                {
                    if (!Current()) return AiBlocked("completion.ooda.stale");
                    result = await linked.ReadCompletionQualityBundleAsync(owner, command, ct).ConfigureAwait(false);
                }
                else
                {
                    originalStatusRead = !cancel;
                    result = await SendCreationCompletionCommandAsync(owner, command, cancel, !cancel,
                        consent: false, Current, ct).ConfigureAwait(false);
                }
                if (!Current()) return AiBlocked("completion.ooda.stale");
                if (result.Error == AndroidCompletionRoundError.HostedInterrupted)
                    Volatile.Write(ref _completionHostedInterrupted, new(owner, row));
                if (!Current()) { Interlocked.Exchange(ref _completionHostedInterrupted, null); return AiBlocked("completion.ooda.stale"); }
                if (result.Response is not { } response) return AiTransportBlocked(result);
                // Reconcile only the ORIGINAL identity after synchronization. Changed
                // revisions may observe/cancel it, never restore its old advice.
                if (CompletionRoundSettlement.ObserveCancellation(row, owner, result) is { } canceled)
                {
                    Volatile.Write(ref _completionRecoveredSettlement, canceled);
                    if (!Current())
                    {
                        Interlocked.CompareExchange(ref _completionRecoveredSettlement, null, canceled);
                        return AiBlocked("completion.ooda.stale");
                    }
                    return AiBlocked("completion.android.canceled-remote");
                }
                bool expiredQuality = response.QualityBundle?.ExpiresUtc <= DateTimeOffset.UtcNow;
                if (!cancel && row.Original.Open?.QualityReviewSchema == CompletionQualityBundleQuote.SchemaV1
                    && (!originalRevision || expiredQuality))
                {
                    // A terminal acknowledgement can release only its original
                    // fence after explicit discard. It cannot apply an expired
                    // quote or restore advice for a changed character revision.
                    var observed = ObserveRecoveredCompletionQuality(row, owner, result, Current);
                    if (observed is null) return AiBlocked("completion.android.original-recovery-required");
                    row = observed;
                }
                if (!cancel && row.Original.Open?.QualityReviewSchema == CompletionQualityBundleQuote.SchemaV1
                    && originalRevision && !expiredQuality
                    && response.QualityBundle is not null && _account is AndroidAccountLinkService qualityAccount)
                    return await RestoreNativeQualityAsync(qualityAccount, display, row, result, Current, ct).ConfigureAwait(false);
                // Only a fresh authenticated status can be witnessed after a cold
                // restart. It never reconstructs lost advice history or Apply.
                if (!cancel && CompletionRoundSettlement.Observe(row, owner, result) is { } settled)
                {
                    Volatile.Write(ref _completionRecoveredSettlement, settled);
                    if (!Current())
                    {
                        Interlocked.CompareExchange(ref _completionRecoveredSettlement, null, settled);
                        return AiBlocked("completion.ooda.stale");
                    }
                }
                if (!originalRevision) return AiBlocked("completion.ooda.stale");
                if (expiredQuality) return AiBlocked(QualityReviewExpired);
                // The journal validates the original selection and command binding;
                // the account transport authenticates the owner/installation and
                // admits this exact command's status, including round/version. Only
                // project a known failure after the original revision check above.
                if (originalStatusRead && row.Quality is null && command == row.LastCommand
                    && result is { Outcome: AndroidCompletionRoundOutcome.Response,
                        Error: AndroidCompletionRoundError.None, RequiresStatusReconciliation: false }
                    && row.Original.Open is { } original && original.Selection.WorkspaceId == row.Workspace
                    && response.Schema == row.Original.Schema && response.OpenId == row.Original.OpenId
                    && response.Limits == original.Limits && response.RequiresFreshApplyReview
                    && KnownCompletionFailure(response) is { } failure)
                {
                    if (!Current()) return AiBlocked("completion.ooda.stale");
                    return new(CharacterCreationFoundationOutcomes.Blocked, null,
                        [failure.Code, "completion.android.original-recovery-required"]);
                }
                return AiBlocked(response.CancellationRequested ? "completion.android.canceled-remote"
                    : response.State == "not-found" ? "completion.android.missing-original"
                    : response.PendingRound is not null ? "completion.android.pending-original"
                    : "completion.android.history-unavailable");
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            { return AiBlocked("completion.android.original-recovery-required"); }
        }, ct), ct);
    }

    internal static CharacterCreationFoundationResult<CompletionAssistantProposal> AiCompletionHandoffBlocked(
        CompletionRoundResponse response, CompletionOodaReviewResult handoff)
    {
        // Only classify after transport admission and the original advice Observe.
        var failure = KnownCompletionFailure(response);
        bool classified = handoff is { Outcome: CompletionOodaOutcome.Invalid, Proposal: null, Session: null,
                UnresolvedRound: null } && failure is not null;
        return new(CharacterCreationFoundationOutcomes.Blocked, null,
            [.. handoff.Blockers.Select(blocker => classified
                && blocker == "completion.quality-bundle.confirmed-review-required" ? failure!.Code : blocker),
                "completion.android.original-recovery-required"]);
    }

    private static CompletionRoundFailure? KnownCompletionFailure(CompletionRoundResponse response)
    {
        // Exact Describe equality rejects unknown codes and mismatched state/action;
        // project its canonical code, never arbitrary hosted strings. This helper
        // grants no admission, advice, settlement or release of retained custody.
        CompletionRoundFailure? failure = response.State switch
        {
            nameof(CompletionOodaOutcome.Invalid) => CompletionRoundFailure.Describe(
                CompletionOodaOutcome.Invalid, response.Failure?.Code),
            nameof(CompletionOodaOutcome.Unavailable) => CompletionRoundFailure.Describe(
                CompletionOodaOutcome.Unavailable, response.Failure?.Code),
            _ => null
        };
        return response is { CandidateAdvice: null, PartialCandidateAdvice: null, PendingRound: null,
                CanDispatch: false, CancellationRequested: false, QualityBundle: null, Failure: not null }
            && failure == response.Failure ? failure : null;
    }

    internal static CharacterCreationFoundationResult<CompletionAssistantProposal> AiTransportBlocked(AndroidCompletionRoundResult result)
        => AiBlocked(result.Error switch
        {
            AndroidCompletionRoundError.HostedInterrupted => "completion.android.hosted-interrupted",
            AndroidCompletionRoundError.HostedSuperseded => "completion.android.hosted-superseded",
            AndroidCompletionRoundError.TimeBudgetUnsupported => "completion.round.time-budget-unsupported",
            AndroidCompletionRoundError.CompleteCapabilityUnavailable => "completion.round.complete-capability-unavailable",
            AndroidCompletionRoundError.AiDisabled => "completion.ai-disabled",
            AndroidCompletionRoundError.AuthorityChanged => "completion.ooda.stale",
            AndroidCompletionRoundError.SourceSynchronizationRequired => "completion.android.source-sync-required",
            _ => result.Outcome switch
            {
                AndroidCompletionRoundOutcome.OptedOut => "completion.ai-disabled",
                AndroidCompletionRoundOutcome.OwnerChanged => "completion.ooda.stale",
                AndroidCompletionRoundOutcome.Canceled => "completion.android.canceled-local",
                _ => "completion.android.original-recovery-required"
            }
        });

    private static CharacterCreationFoundationResult<CompletionAssistantProposal> AiBlocked(string code)
        => new(CharacterCreationFoundationOutcomes.Blocked, null, [code]);
}
