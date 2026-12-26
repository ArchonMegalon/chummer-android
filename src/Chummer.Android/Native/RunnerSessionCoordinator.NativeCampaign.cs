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
    // Quote expiry is wall-clock authority, separate from a campaign operation's
    // monotonic lifetime. The interaction harness can advance it without sleeps.
    internal TimeProvider NativeCompletionQualityClock { get; set; } = TimeProvider.System;

    private bool NativeCompletionQualityCurrent(CompletionRoundCustody custody)
        => custody.Original.Open?.QualityReviewSchema is null
            || custody.Quality is { } quality && quality.ExpiresUtc > NativeCompletionQualityClock.GetUtcNow();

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

    // Only the fresh launcher with immutable, empty choice collections can share
    // preparation with its exact wire projection. Record equality also includes
    // every opt-in, reserve, selected identity and the owner stamp. Do not equate
    // null with zero, compare display strings or enumerate caller-owned lists.
    internal static bool CanShareFreshPreparation(CompletionAssistantIntent authored,
        CompletionAssistantIntent transported, CompletionOodaRequestSemantics? retained)
    {
        static bool EmptyChoices(CompletionAssistantIntent value) =>
            value.Permissions is
            {
                AttributeIds: string[] { Length: 0 },
                SkillTargets: CharacterCreationSkillCompletionTarget[] { Length: 0 }
            }
            && value.Provenance is CompletionChoiceProvenance[] { Length: 0 }
            && value.ExcludedChoices is CompletionChoiceIdentity[] { Length: 0 };

        return retained is null && EmptyChoices(authored) && EmptyChoices(transported)
            && authored == transported;
    }

    private async Task<CharacterCreationFoundationResult<CompletionOodaPreparedContext>> PrepareNativeCompletionCampaignAsync(
        AndroidAccountLinkService account, OwnerContextStamp owner, CompletionRoundSelection selection,
        WorkspaceContinuationExport exported, CharacterCreationCompletionReviewInputs inputs,
        CompletionAssistantIntent intent, Func<bool> current, CancellationToken ct,
        CompletionAssistantIntent? transportIntent = null,
        (CompletionOodaRequestSemantics Semantics, WorkspaceContinuationCompletionResult Observation)? recovery = null)
    {
        // Caller already recovered/refused active paid custody, matched the signed remote
        // selection to a real local export, and is off the UI thread under workspace gate.
        if (_nativeCompletionReader is null || !current()) return Unavailable();
        var retainedRequestSemantics = recovery?.Semantics;
        WorkspaceContinuationCompletionResult observed;
        if (recovery is { } retained)
        {
            // RestoreNativeQualityAsync just reconstructed this exact continuation on
            // this call stack. Require identical V5 options and the same detached inputs.
            // The fresh export and source capture below still have to match its identity.
            if (transportIntent is not null || retained.Semantics is not
                { Schema: CompletionOodaRequestSemantics.ResultExecutionV5, IsSupported: true }
                || retained.Semantics.RuleSourceExecutionSchema != CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4
                || !ReferenceEquals(retained.Observation.Inputs, inputs)) return Unavailable();
            observed = retained.Observation;
        }
        else
        {
            byte[] bytes = WorkspaceContinuationCodec.Encode(exported, WorkspaceContinuationTransport.MaximumCanonicalBytes);
            try
            {
                observed = _nativeCompletionReader.EvaluateCompletionInputs(owner, bytes, WorkspaceContinuationTransport.MaximumCanonicalBytes,
                    CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4,
                    static (loaded, _) => loaded, ct, sourcebookSelection: true);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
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
        var result = await phases.PrepareAsync(runPhase => retainedRequestSemantics is null
            ? CompletionOodaPreparation.PrepareMissingOnlyWithResultExecutionAsync(
                captured.Inputs, intent, captured.Sources, runPhase, ct)
            : CompletionOodaPreparation.PrepareMissingOnlyWithRetainedExecutionAsync(
                captured.Inputs, intent, retainedRequestSemantics, captured.Sources, runPhase, ct), ct).ConfigureAwait(false);
        if (result.Value is null) return result;
        if (!current()) return Unavailable("completion.ooda.stale");
        if (transportIntent is not null && result.Value is { } local)
        {
            // The first pass captured current sources and revalidated campaign
            // authority during both Preparation and Review. Identical values require
            // no second pair. Never reuse that work across requests or on recovery.
            var transportPrepared = CanShareFreshPreparation(intent, transportIntent, retainedRequestSemantics)
                ? result
                : await phases.PrepareAsync(runPhase =>
                    CompletionOodaPreparation.PrepareMissingOnlyWithResultExecutionAsync(
                        captured.Inputs, transportIntent, captured.Sources, runPhase, ct), ct).ConfigureAwait(false);
            ObserveNativeIntentRoundtrip1480?.Invoke(intent, transportIntent, local, transportPrepared);
            if (transportPrepared.Value is null) return transportPrepared;
            var scope = Enum.GetValues<CompletionOodaAspect>()
                .Select(aspect => new CompletionOodaScope(aspect, CompletionOodaRequirement.Evaluate)).ToArray();
            if (transportPrepared.Value is not { } remote || local.RequestSemantics != remote.RequestSemantics
                || CompletionOodaScopeIdentity.Compute(local.Inputs, local.Intent, local.AuthorizedBaseline, scope, local.RequestSemantics)
                    != CompletionOodaScopeIdentity.Compute(remote.Inputs, remote.Intent, remote.AuthorizedBaseline, scope, remote.RequestSemantics))
                return new(CharacterCreationFoundationOutcomes.Blocked, null, ["completion.android.intent-binding-unavailable"]);
        }
        ct.ThrowIfCancellationRequested();
        if (!current()) return Unavailable("completion.ooda.stale");
        // Every phase operation has already been disposed. Nothing portable grants
        // later review or Apply authority, even when preparation has readiness blockers.
        return result.Value is { } value
            ? result with { Value = value with { Campaign = null, RuleSources = null, FreshEvaluation = null } }
            : result;

        static CharacterCreationFoundationResult<CompletionOodaPreparedContext> Unavailable(
            string blocker = CharacterCreationCampaignExecutionContext.Blocker)
            => new(CharacterCreationFoundationOutcomes.Blocked, null, [blocker]);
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

        // The shared preparation catch collapses phase exceptions into intent-invalid.
        // Only a refusal escaping THIS call's phase delegate proves that attribution.
        // The poisoned-invocation flag alone also covers Core errors and cancellation.
        internal async Task<CharacterCreationFoundationResult<CompletionOodaPreparedContext>> PrepareAsync(
            Func<Func<CharacterCreationCampaignPhase, Action<CompletionOodaCampaignExecution>, CancellationToken, Task>,
                ValueTask<CharacterCreationFoundationResult<CompletionOodaPreparedContext>>> prepare,
            CancellationToken ct)
        {
            string? blocker = null;
            var result = await prepare(RunPhaseAsync).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return blocker is not null && result.Value is null
                && result.Outcome == CharacterCreationFoundationOutcomes.Invalid
                && result.Blockers.Count == 1 && result.Blockers[0] == "completion-assistant-intent-invalid"
                ? new(CharacterCreationFoundationOutcomes.Blocked, null, [blocker]) : result;

            async Task RunPhaseAsync(CharacterCreationCampaignPhase phase,
                Action<CompletionOodaCampaignExecution> evaluate, CancellationToken token)
            {
                try { await RunAsync(phase, evaluate, token).ConfigureAwait(false); }
                catch (PhaseRefusal refusal) { blocker = refusal.Blocker; throw; }
            }
        }

        private sealed class PhaseRefusal(string blocker) : InvalidOperationException
        {
            internal string Blocker { get; } = blocker;
        }

        internal async Task RunAsync(CharacterCreationCampaignPhase phase,
            Action<CompletionOodaCampaignExecution> evaluate, CancellationToken ct)
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                Interlocked.Exchange(ref failed, 1);
                ct.ThrowIfCancellationRequested();
                throw Refuse();
            }
            try
            {
                ct.ThrowIfCancellationRequested();
                if (Volatile.Read(ref failed) != 0 || completed >= 4)
                    throw Refuse();
                if (!current()) throw Refuse(stale: true);
                if (phase != (completed % 2 == 0 ? CharacterCreationCampaignPhase.Preparation : CharacterCreationCampaignPhase.Review)
                    || account.OwnerAuthority.IsLeaseHeldOnCurrentThread)
                    throw Refuse();
                // Credential I/O and asynchronous signing happen with no owner lease.
                var admission = await account.AdmitNativeCampaignOperationWithFailureAsync(owner, selection, identity, current, ct,
                    admittedPhase: phase, purchaseExecution: true, sourcebookSelection: true,
                    nativeResultSchema: CompletionNativeCampaignProtocol.ResultSchema, clock: clock).ConfigureAwait(false);
                using var operation = admission.Operation;
                ct.ThrowIfCancellationRequested();
                if (operation is null) throw Refuse(stale: !current(),
                    expired: admission.Failure == AndroidAccountLinkService.NativeCampaignCurrentFailure.Expired);
                if (!current()) throw Refuse(stale: true);
                await Task.Run(() =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (!current() || !owners.TryAcquire(owner, out var lease))
                        throw Refuse(stale: true);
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
                            throw Refuse(operation);
                        binding ??= observed;
                        var campaign = new CompletionOodaCampaignExecution(binding, (requested, token) =>
                        {
                            if (requested != phase)
                                throw Refuse(operation);
                            return CharacterCreationCampaignExecutionContext.Capture(operation, requested, token);
                        });
                        try { evaluate(campaign); } // synchronous Core only, including all revalidations
                        catch (InvalidOperationException error) when (operation.HasFailed
                            && error.TargetSite is { DeclaringType: var declaring, Name: nameof(CompletionOodaCampaignExecution.Capture) }
                            && declaring == typeof(CompletionOodaCampaignExecution))
                        {
                            // Capture's own rejection follows its live revalidation. A Core
                            // validation exception, even with the same message, is not proof.
                            throw Refuse(operation);
                        }
                        ct.ThrowIfCancellationRequested();
                        if (operation.HasFailed || Volatile.Read(ref failed) != 0 || !current() || lease.Stamp != owner)
                            throw Refuse(operation, lease.Stamp != owner);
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

            PhaseRefusal Refuse(AndroidAccountLinkService.NativeCampaignOperation? operation = null,
                bool stale = false, bool expired = false)
            {
                ct.ThrowIfCancellationRequested();
                return new(expired || operation?.HasExpired == true ? "completion.android.campaign-expired"
                    : stale || operation is not null && !current() ? "completion.ooda.stale"
                    : CharacterCreationCampaignExecutionContext.Blocker);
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
        => (await AdmitNativeProposalPhaseWithFailureAsync(issued, phase, ct, phaseCurrent).ConfigureAwait(false)).Operation;

    private async Task<AndroidAccountLinkService.NativeCampaignAdmissionResult> AdmitNativeProposalPhaseWithFailureAsync(
        CompletionProposalDisplay issued, CharacterCreationCampaignPhase phase, CancellationToken ct, Func<bool>? phaseCurrent = null)
    {
        if (issued.NativeExecution is not { } execution || issued.Settlement is not { } settled
            || issued.Display.DisplayOwnerContext is not { } owner
            || _account is not AndroidAccountLinkService account || !execution.Current()
            || settled.Custody.RequestSemantics != execution.RequestSemantics
            || !TrySelectNativeCompletionExecution(settled.Custody.RequestSemantics,
                out var executionSchema, out var sourcebooks, out var nativeResultSchema)) return default;
        // Settlement can authenticate an expired confirmation for read-only
        // recovery. Every live phase must still enforce its quote deadline,
        // including the predicate retained by the admitted operation.
        bool Current() => execution.Current() && phaseCurrent?.Invoke() != false
            && NativeCompletionQualityCurrent(settled.Custody);
        if (!Current() || await ReadNativePendingCompletionAsync(owner, ct).ConfigureAwait(false)) return default;
        // This is status only, never Open/Run. Existing local Apply commands take
        // their receipt-only recovery branch before reaching this method.
        // The paid round ended at AwaitingQualities. Its operation receipt
        // predates the player's selection. Recheck the confirmed bundle using
        // its exact acknowledged command, without replaying either operation.
        AndroidCompletionRoundResult status;
        if (settled.Custody.Original.Open?.QualityReviewSchema is not null)
        {
            if (CreationCompletionCustodyJournal.ConfirmedQualityCommand(settled.Custody) is not { } confirmed)
                return default;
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
            || !Current()) return default;
        return await account.AdmitNativeCampaignOperationWithFailureAsync(owner, execution.Selection,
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
        var admission = await AdmitNativeProposalPhaseWithFailureAsync(issued, CharacterCreationCampaignPhase.Review, ct, issued.RemoteCurrent)
            .ConfigureAwait(false);
        using var operation = admission.Operation;
        if (operation is null)
            return admission.Failure == AndroidAccountLinkService.NativeCampaignCurrentFailure.Expired
                && !ct.IsCancellationRequested && issued.NativeExecution.Current() && issued.RemoteCurrent?.Invoke() != false
                ? CompletionUnavailable<T>("completion.android.campaign-expired") : CompletionUnavailable<T>();
        return await Task.Run(() =>
        {
            var live = CharacterCreationCampaignExecutionContext.Capture(operation, CharacterCreationCampaignPhase.Review, ct);
            return live.Binding == request.CampaignAuthority ? execute(live) : CompletionUnavailable<T>();
        }, ct).ConfigureAwait(false);
    }

}
