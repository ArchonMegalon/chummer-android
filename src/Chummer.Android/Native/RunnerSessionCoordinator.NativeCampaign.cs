using System.Security.Cryptography;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Creation;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly WorkspaceContinuationCompletionReader? _nativeCompletionReader;
    // Test seam for authored/transported intent equality and tamper rejection.
    // Installed only by the interaction harness and cleared in finally.
    internal Action<CompletionAssistantIntent, CompletionAssistantIntent,
        CompletionOodaPreparedContext, CharacterCreationFoundationResult<CompletionOodaPreparedContext>>?
        ObserveNativeIntentRoundtrip1480 { get; set; }

    private static CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs> LoadNativeCompletionExecutionInputs(
        IOwnerBoundCharacterCreationCompletionReader reader, OwnerContextStamp owner,
        CharacterWorkspaceId workspace, CancellationToken ct)
    {
        var result = reader.LoadCompletionInputsWithSourcebookSelectionExecution(owner,
            new(workspace) { IncludeKarmaPurchasePolicy = true }, includeLoadout: true, ct);
        return new(result.Outcome, result.Value?.Inputs, result.Blockers);
    }

    // Fresh result capture uses the existing Core reader. Historical readers and
    // retained requests keep their exact recorded versions.
    private static CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs> LoadNativeCompletionResultInputs(
        IOwnerBoundCharacterCreationCompletionReader reader, OwnerContextStamp owner,
        CharacterWorkspaceId workspace, CancellationToken ct)
    {
        // Fresh V4 continuation capture includes the vehicle catalogue, even
        // when this runner does not own vehicles. Capture the same sources here
        // so the signed request binds the exact same input/source digest.
        var result = reader.LoadCompletionInputsWithInitiativeSourceExecution(owner,
            new(workspace) { IncludeKarmaPurchasePolicy = true, IncludeVehicleCompletion = true }, includeLoadout: true,
            includeSourcebooks: true, cancellationToken: ct);
        return new(result.Outcome, result.Value?.Inputs, result.Blockers);
    }

    private async Task<CharacterCreationFoundationResult<CompletionOodaPreparedContext>> PrepareNativeCompletionCampaignAsync(
        AndroidAccountLinkService account, OwnerContextStamp owner, CompletionRoundSelection selection,
        WorkspaceContinuationExport exported, CharacterCreationCompletionReviewInputs inputs,
        CompletionAssistantIntent intent, Func<bool> current, CancellationToken ct,
        CompletionAssistantIntent? transportIntent = null,
        CompletionOodaRequestSemantics? retainedRequestSemantics = null)
    {
        // Caller already recovered/refused active paid custody, matched the signed remote
        // selection to a real local export, and is off the UI thread under workspace gate.
        if (_nativeCompletionReader is null || !current()) return Unavailable();
        // This preparation route admits Core V4/result phases. Preserve the saved
        // V5 option set on recovery; never upgrade it to fresh request defaults.
        if (retainedRequestSemantics is not null
            && (retainedRequestSemantics.Schema != CompletionOodaRequestSemantics.ResultExecutionV5
                || !retainedRequestSemantics.IsSupported)) return Unavailable();
        // Local canonical export: use the bounded reconstruction budget without a wire round trip.
        byte[] bytes = WorkspaceContinuationCodec.Encode(exported, WorkspaceContinuationTransport.MaximumCanonicalBytes);
        WorkspaceContinuationCompletionResult observed;
        try
        {
            observed = _nativeCompletionReader.EvaluateCompletionInputs(owner, bytes, WorkspaceContinuationTransport.MaximumCanonicalBytes,
                CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4,
                static (loaded, _) => loaded, ct, sourcebookSelection: true);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        if (!observed.Success || observed.Identity is not { } identity
            || observed.Inputs?.SnapshotDigest != inputs.SnapshotDigest
            || CharacterCreationCompletionReviewRules.ComputeInputsDigest(inputs) != identity.InputsDigest
            || exported.SnapshotDigest != selection.ContinuationDigest || !current()) return Unavailable();
        // Finish source/history capture before any short-lived campaign admission.
        // EvaluateCompletionInputs returns detached inputs and the exact private source
        // capture; its owner lease and thread-local validation scope end synchronously.
        var captured = await Task.Run(() => EvaluateNativeCompletion(owner, identity, current,
            (fresh, sources) => (Inputs: fresh.Inputs, Sources: (CharacterCreationRuleSourceExecutionContext?)sources),
            () => (Inputs: (CharacterCreationCompletionReviewInputs?)null,
                Sources: (CharacterCreationRuleSourceExecutionContext?)null),
            ct, CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4, sourcebookSelection: true), ct)
            .ConfigureAwait(false);
        if (captured.Inputs is null || captured.Sources is null || !current()) return Unavailable();
        var phases = new NativeCompletionPreparationCampaign(account, owner, selection, identity, current);
        var result = retainedRequestSemantics is null
            ? await CompletionOodaPreparation.PrepareMissingOnlyWithResultExecutionAsync(
                captured.Inputs, intent, captured.Sources, phases.RunAsync, ct).ConfigureAwait(false)
            : await CompletionOodaPreparation.PrepareMissingOnlyWithRetainedExecutionAsync(
                captured.Inputs, intent, retainedRequestSemantics, captured.Sources, phases.RunAsync, ct).ConfigureAwait(false);
        if (!current()) return Unavailable();
        if (transportIntent is not null && result.Value is { } local)
        {
            var transportPrepared = await CompletionOodaPreparation.PrepareMissingOnlyWithResultExecutionAsync(
                captured.Inputs, transportIntent, captured.Sources, phases.RunAsync, ct).ConfigureAwait(false);
            ObserveNativeIntentRoundtrip1480?.Invoke(intent, transportIntent, local, transportPrepared);
            var scope = Enum.GetValues<CompletionOodaAspect>()
                .Select(aspect => new CompletionOodaScope(aspect, CompletionOodaRequirement.Evaluate)).ToArray();
            if (transportPrepared.Value is not { } remote || local.RequestSemantics != remote.RequestSemantics
                || CompletionOodaScopeIdentity.Compute(local.Inputs, local.Intent, local.AuthorizedBaseline, scope, local.RequestSemantics)
                    != CompletionOodaScopeIdentity.Compute(remote.Inputs, remote.Intent, remote.AuthorizedBaseline, scope, remote.RequestSemantics))
                return new(CharacterCreationFoundationOutcomes.Blocked, null, ["completion.android.intent-binding-unavailable"]);
        }
        ct.ThrowIfCancellationRequested();
        if (!current()) return Unavailable();
        // Every phase operation has already been disposed. Nothing portable grants
        // later review or Apply authority, even when preparation has readiness blockers.
        return result.Value is { } value
            ? result with { Value = value with { Campaign = null, RuleSources = null, FreshEvaluation = null } }
            : result;

        static CharacterCreationFoundationResult<CompletionOodaPreparedContext> Unavailable()
            => new(CharacterCreationFoundationOutcomes.Blocked, null, [CharacterCreationCampaignExecutionContext.Blocker]);
    }

    // One invocation admits at most the authored and transported Preparation/Review
    // pairs. A refused or uncertain phase poisons the invocation; it is never renewed.
    internal sealed class NativeCompletionPreparationCampaign(
        AndroidAccountLinkService account, OwnerContextStamp owner, CompletionRoundSelection selection,
        WorkspaceContinuationCompletionIdentity identity, Func<bool> current, TimeProvider? clock = null)
    {
        private readonly AndroidAccountOwnerContextAccessor owners = new(account);
        private CharacterCreationCampaignBinding? binding;
        private int completed, busy, failed;

        internal async Task RunAsync(CharacterCreationCampaignPhase phase,
            Action<CompletionOodaCampaignExecution> evaluate, CancellationToken ct)
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                Interlocked.Exchange(ref failed, 1);
                throw new InvalidOperationException(CharacterCreationCampaignExecutionContext.Blocker);
            }
            try
            {
                ct.ThrowIfCancellationRequested();
                if (Volatile.Read(ref failed) != 0 || completed >= 4 || !current()
                    || phase != (completed % 2 == 0 ? CharacterCreationCampaignPhase.Preparation : CharacterCreationCampaignPhase.Review)
                    || account.OwnerAuthority.IsLeaseHeldOnCurrentThread)
                    throw new InvalidOperationException(CharacterCreationCampaignExecutionContext.Blocker);
                // Credential I/O and asynchronous signing happen with no owner lease.
                using var operation = await account.AdmitNativeCampaignOperationAsync(owner, selection, identity, current, ct,
                    admittedPhase: phase, purchaseExecution: true, sourcebookSelection: true,
                    nativeResultSchema: CompletionNativeCampaignProtocol.ResultSchema, clock: clock).ConfigureAwait(false);
                if (operation is null || !current())
                    throw new InvalidOperationException(CharacterCreationCampaignExecutionContext.Blocker);
                await Task.Run(() =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (!current() || !owners.TryAcquire(owner, out var lease))
                        throw new InvalidOperationException(CharacterCreationCampaignExecutionContext.Blocker);
                    using (lease)
                    using (CharacterCreationCompletionDraftTransaction.EnterValidationOperation())
                    {
                        var first = CharacterCreationCampaignExecutionContext.Capture(operation, phase, ct);
                        var admitted = first.Revalidate(first.Binding, ct);
                        if (first.Binding is not { } observed || admitted.Binding != observed
                            || admitted.Failure != CharacterCreationCampaignFailure.None
                            || admitted.State is not (CharacterCreationCampaignState.AuthenticatedAbsence
                                or CharacterCreationCampaignState.AdmittedUnchangedPolicy)
                            || binding is not null && binding != observed)
                            throw new InvalidOperationException(CharacterCreationCampaignExecutionContext.Blocker);
                        binding ??= observed;
                        var campaign = new CompletionOodaCampaignExecution(binding, (requested, token) =>
                        {
                            if (requested != phase)
                                throw new InvalidOperationException(CharacterCreationCampaignExecutionContext.Blocker);
                            return CharacterCreationCampaignExecutionContext.Capture(operation, requested, token);
                        });
                        evaluate(campaign); // synchronous Core only, including all revalidations
                        ct.ThrowIfCancellationRequested();
                        if (operation.HasFailed || Volatile.Read(ref failed) != 0 || !current() || lease.Stamp != owner)
                            throw new InvalidOperationException(CharacterCreationCampaignExecutionContext.Blocker);
                    }
                }, ct).ConfigureAwait(false);
                completed++;
            }
            catch
            {
                Interlocked.Exchange(ref failed, 1);
                throw;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }
    }

    // Comparison evidence only. No response, source archive or live capability is
    // persisted or treated as permission. Current binds the original credential
    // object, owner generation, local display and signed catalog generation.
    private sealed record NativeCompletionExecution(CompletionRoundSelection Selection,
        CharacterCreationCampaignBinding Binding, string AdviceDigest, Func<bool> Current,
        CompletionOodaRequestSemantics RequestSemantics)
    {
        public override string ToString() => nameof(NativeCompletionExecution);
    }

    private async Task<CompletionOodaReviewResult> ObserveNativeCompletionAdviceAsync(
        AndroidAccountLinkService account, OwnerContextStamp owner, CompletionRoundSelection selection,
        CompletionOodaPreparedContext prepared, CompletionOodaAdviceReview advice,
        CompletionRoundResponse response, CompletionRoundCustody custody, Func<bool> current, CancellationToken ct)
    {
        if (response.CandidateAdvice is null) return advice.Observe(response, ct);
        // Re-observe only the recorded recipe, including independently omitted
        // result selections. A missing recipe cannot mint new execution authority.
        if (!TrySelectNativeCompletionExecution(prepared.RequestSemantics,
                out var executionSchema, out var sourcebooks, out var nativeResultSchema)
            || prepared.RequestSemantics != custody.RequestSemantics
            || !prepared.RequestSemantics!.Matches(prepared.Inputs, prepared.AuthorizedBaseline)
            || prepared.BaselineReview.Value is not { } baselineReview
            || !prepared.RequestSemantics.Matches(baselineReview.Request)) return Unavailable();
        // Reconcile the exact paid operation before admitting a NEW observation.
        var status = await account.ReadCompletionRoundStatusAsync(owner,
            custody.LastCommand, ct)
            .ConfigureAwait(false);
        if (CompletionRoundSettlement.Observe(custody, owner, status) is null
            || !current() || status is not { Outcome: AndroidCompletionRoundOutcome.Response, Response: { } readback }
            || readback.OpenId != response.OpenId || readback.Version != response.Version
            || readback.State != response.State || readback.PendingRound is not null || readback.CancellationRequested
            || readback.CanDispatch || readback.NextRound != response.NextRound
            || CharacterCreationFinalizationDigest.Compute(readback.CandidateAdvice)
                != CharacterCreationFinalizationDigest.Compute(response.CandidateAdvice)) return Unavailable();
        if (_nativeCompletionReader is null || _completionContinuationExporter is null
            || prepared.AuthorizedBaseline.CampaignAuthority is not { } binding) return Unavailable();
        var exported = _completionContinuationExporter.Export(owner, binding.RetainedIdentity.WorkspaceId);
        if (!exported.Success || exported.Value?.SnapshotDigest != selection.ContinuationDigest) return Unavailable();
        // Local canonical export: use the bounded reconstruction budget without a wire round trip.
        byte[] bytes = WorkspaceContinuationCodec.Encode(exported.Value!, WorkspaceContinuationTransport.MaximumCanonicalBytes);
        WorkspaceContinuationCompletionResult observed;
        try
        {
            observed = _nativeCompletionReader.EvaluateCompletionInputs(owner, bytes, WorkspaceContinuationTransport.MaximumCanonicalBytes,
                executionSchema, static (loaded, _) => loaded, ct, sourcebookSelection: sourcebooks);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        if (!observed.Success || observed.Identity != binding.RetainedIdentity
            || observed.Inputs?.SnapshotDigest != prepared.Inputs.SnapshotDigest || !current()) return Unavailable();
        using var operation = await account.AdmitNativeCampaignOperationAsync(owner, selection, binding.RetainedIdentity,
            current, ct, admittedPhase: CharacterCreationCampaignPhase.Preparation,
            purchaseExecution: executionSchema != CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV1,
            sourcebookSelection: sourcebooks, nativeResultSchema: nativeResultSchema).ConfigureAwait(false);
        if (operation is null || !current()) return Unavailable();
        return await Task.Run(() => EvaluateNativeCompletion(owner, binding.RetainedIdentity, current,
            (fresh, freshSources) => advice.ObserveWithFreshExecution(response, fresh.Inputs!, freshSources,
                new(binding, (phase, token) => CharacterCreationCampaignExecutionContext.Capture(operation, phase, token)), ct),
            Unavailable, ct, executionSchema, sourcebookSelection: sourcebooks), ct).ConfigureAwait(false);

        static CompletionOodaReviewResult Unavailable() => new(CompletionOodaOutcome.Unavailable,
            null, [], [CharacterCreationCampaignExecutionContext.Blocker], [], null, string.Empty);
    }

    // Dispatch metadata only; the shared contract validates the exact retained
    // selections. No factory/default is used when re-observing a frozen command.
    internal static bool TrySelectNativeCompletionExecution(CompletionOodaRequestSemantics? semantics,
        out string? executionSchema, out bool sourcebookSelection, out string? nativeResultSchema)
    {
        executionSchema = null;
        sourcebookSelection = false;
        nativeResultSchema = null;
        if (semantics is not { IsSupported: true, RuleSourceExecutionSchema: not null }) return false;
        executionSchema = semantics.RuleSourceExecutionSchema;
        sourcebookSelection = semantics.Schema is CompletionOodaRequestSemantics.SourcebookExecutionV4
            or CompletionOodaRequestSemantics.ResultExecutionV5;
        nativeResultSchema = semantics.Schema == CompletionOodaRequestSemantics.ResultExecutionV5
            ? CompletionNativeCampaignProtocol.ResultSchema : null;
        return true;
    }

    // Called only after asynchronous account/campaign admission has finished.
    // Export again from the private store, then let Core own load/history/evaluate
    // on this call stack. Neither earlier bytes nor a source capture are custody.
    private T EvaluateNativeCompletion<T>(OwnerContextStamp owner,
        WorkspaceContinuationCompletionIdentity identity, Func<bool> current,
        Func<WorkspaceContinuationCompletionResult, CharacterCreationRuleSourceExecutionContext, T> evaluate,
        Func<T> unavailable, CancellationToken ct, string? executionSchema, bool sourcebookSelection = false)
    {
        if (_nativeCompletionReader is null || _completionContinuationExporter is null || !current())
            return unavailable();
        var exported = _completionContinuationExporter.Export(owner, identity.WorkspaceId);
        if (!exported.Success || exported.Value?.SnapshotDigest != identity.ContinuationDigest)
            return unavailable();
        // Local canonical export: use the bounded reconstruction budget without a wire round trip.
        byte[] bytes = WorkspaceContinuationCodec.Encode(exported.Value!, WorkspaceContinuationTransport.MaximumCanonicalBytes);
        try
        {
            return _nativeCompletionReader.EvaluateCompletionInputs(owner, bytes, WorkspaceContinuationTransport.MaximumCanonicalBytes,
                executionSchema, (fresh, sources) =>
                {
                    if (!fresh.Success || fresh.Identity != identity || sources is null || !current())
                        return unavailable();
                    var result = evaluate(fresh, sources);
                    ct.ThrowIfCancellationRequested();
                    return current() ? result : unavailable();
                }, ct, sourcebookSelection: sourcebookSelection);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private async Task<AndroidAccountLinkService.NativeCampaignOperation?> AdmitNativeProposalPhaseAsync(
        CompletionProposalDisplay issued, CharacterCreationCampaignPhase phase, CancellationToken ct, Func<bool>? phaseCurrent = null)
    {
        if (issued.NativeExecution is not { } execution || issued.Settlement is not { } settled
            || issued.Display.DisplayOwnerContext is not { } owner
            || _account is not AndroidAccountLinkService account || !execution.Current()
            || settled.Custody.RequestSemantics != execution.RequestSemantics
            || !TrySelectNativeCompletionExecution(settled.Custody.RequestSemantics,
                out var executionSchema, out var sourcebooks, out var nativeResultSchema)) return null;
        bool Current() => execution.Current() && phaseCurrent?.Invoke() != false;
        if (!Current() || await ReadNativePendingCompletionAsync(owner, ct).ConfigureAwait(false)) return null;
        // This is status only, never Open/Run. Existing local Apply commands take
        // their receipt-only recovery branch before reaching this method.
        // The paid round ended at AwaitingQualities. Its operation receipt
        // predates the player's selection. Recheck the confirmed bundle using
        // its exact acknowledged command, without replaying either operation.
        AndroidCompletionRoundResult status;
        if (settled.Custody.Original.Open?.QualityReviewSchema is not null)
        {
            if (CreationCompletionCustodyJournal.ConfirmedQualityCommand(settled.Custody) is not { } confirmed)
                return null;
            status = await account.ReadCompletionQualityBundleAsync(owner, confirmed, ct).ConfigureAwait(false);
        }
        else
        {
            status = await account.ReadCompletionRoundStatusAsync(owner, settled.Custody.LastCommand, ct)
                .ConfigureAwait(false);
        }
        var fresh = CompletionRoundSettlement.Observe(settled.Custody, owner, status);
        if (fresh is null || fresh.Version != settled.Version || fresh.NextRound != settled.NextRound
            || CharacterCreationFinalizationDigest.Compute(status.Response!.CandidateAdvice) != execution.AdviceDigest
            || !Current()) return null;
        return await account.AdmitNativeCampaignOperationAsync(owner, execution.Selection,
            execution.Binding.RetainedIdentity, Current, ct, admittedPhase: phase,
            purchaseExecution: executionSchema != CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV1,
            sourcebookSelection: sourcebooks, nativeResultSchema: nativeResultSchema)
            .ConfigureAwait(false);
    }

    private async Task<CharacterCreationFoundationResult<T>> ReviewNativeProposalAsync<T>(
        CompletionProposalDisplay issued, CharacterCreationCompletionReviewRequest request,
        Func<CharacterCreationFoundationResult<T>> historical,
        Func<CharacterCreationCampaignExecutionContext, CharacterCreationFoundationResult<T>> execute,
        CancellationToken ct) where T : class
    {
        if (issued.NativeExecution is null)
            return request.CampaignAuthority is null ? historical() : CompletionUnavailable<T>();
        if (request.CampaignAuthority != issued.NativeExecution.Binding
            || !issued.NativeExecution.RequestSemantics.Matches(request)) return CompletionUnavailable<T>();
        using var operation = await AdmitNativeProposalPhaseAsync(issued, CharacterCreationCampaignPhase.Review, ct, issued.RemoteCurrent)
            .ConfigureAwait(false);
        if (operation is null) return CompletionUnavailable<T>();
        return await Task.Run(() =>
        {
            var live = CharacterCreationCampaignExecutionContext.Capture(operation, CharacterCreationCampaignPhase.Review, ct);
            return live.Binding == request.CampaignAuthority ? execute(live) : CompletionUnavailable<T>();
        }, ct).ConfigureAwait(false);
    }

}
