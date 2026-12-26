using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal static NativeQualityPlanningReads CreateNativeQualityPlanningScope(
        AndroidAccountLinkService account, OwnerContextStamp owner, CompletionRoundSelection selection,
        CharacterCreationCampaignBinding binding, IOwnerContextLeaseAccessor owners, Func<bool> current,
        CharacterCreationCampaignObservation? previousObservation, string? schema, bool sourcebooks,
        string? resultSchema, TimeProvider? clock = null)
        => new(owner, binding, owners, current, previousObservation,
            (phase, token) => account.AdmitNativeCampaignOperationAsync(owner, selection, binding.RetainedIdentity,
                current, token, admittedPhase: phase,
                purchaseExecution: schema != CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV1,
                sourcebookSelection: sourcebooks, nativeResultSchema: resultSchema,
                clock: clock, singleObservation: true).GetAwaiter().GetResult());

    // Read-only planning composition. Never used by Apply or persisted in a
    // proposal. The sequence retains comparison evidence, not a live operation.
    internal sealed class NativeQualityPlanningReads(
        OwnerContextStamp owner, CharacterCreationCampaignBinding binding,
        IOwnerContextLeaseAccessor owners, Func<bool> current,
        CharacterCreationCampaignObservation? previousObservation,
        Func<CharacterCreationCampaignPhase, CancellationToken, AndroidAccountLinkService.NativeCampaignOperation?> admit)
        : ICharacterCreationCampaignAuthority, IDisposable
    {
        private int busy, failed, expired, disposed, observations;
        internal bool HasFailed => Volatile.Read(ref failed) != 0;
        internal bool HasExpired => Volatile.Read(ref expired) != 0;
        internal CharacterCreationCampaignObservation? InitialObservation { get; private set; }

        public CharacterCreationCampaignObservation Observe(CharacterCreationCampaignPhase phase, CancellationToken ct)
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return Fail();
            try
            {
                ct.ThrowIfCancellationRequested();
                // Preserve the per-evaluation phase and observation bound, even
                // though no one admission spans detached planning computation.
                if (HasFailed || Volatile.Read(ref disposed) != 0 || !current()
                    || phase != CharacterCreationCampaignPhase.Preparation
                    || observations++ >= AndroidAccountLinkService.NativeCampaignOperation.ObservationsPerPhase)
                    return Fail();
                // Signing precedes the non-reentrant owner lease. This operation
                // serves exactly this read; it is never refreshed or retried.
                using var operation = admit(phase, ct);
                if (operation is null || !current() || !owners.TryAcquire(owner, out var lease)) return Fail();
                using (lease)
                {
                    if (lease.Stamp != owner || !current()) return Fail();
                    var observed = operation.Observe(phase, ct);
                    if (operation.HasExpired) Interlocked.Exchange(ref expired, 1);
                    if (operation.HasFailed || HasFailed || !current() || lease.Stamp != owner
                        || observed.Failure != CharacterCreationCampaignFailure.None
                        || observed.State is not (CharacterCreationCampaignState.AuthenticatedAbsence
                            or CharacterCreationCampaignState.AdmittedUnchangedPolicy)
                        || observed.Binding != binding
                        || previousObservation is not null && previousObservation != observed
                        || InitialObservation is not null && InitialObservation != observed)
                        return Fail();
                    InitialObservation ??= observed;
                    return observed;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                Fail();
                throw;
            }
            catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
            {
                return Fail();
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private CharacterCreationCampaignObservation Fail()
        {
            Interlocked.Exchange(ref failed, 1);
            return new(CharacterCreationCampaignState.Unavailable, null, CharacterCreationCampaignFailure.Unavailable);
        }
        public void Dispose() => Interlocked.Exchange(ref disposed, 1);
    }

    private sealed record NativeCompletionQualityReview(CharacterOverviewState Display,
        CompletionOodaPreparedContext Prepared, CompletionRoundCustody Custody,
        CompletionRoundResponse Response, RemoteCompletionAdvice Lifetime);
    private NativeCompletionQualityReview? _completionQualityReview;
    internal const string QualityReviewRequired = "completion.quality-bundle.review-required";
    internal const string QualityReviewExpired = "completion.quality-bundle.expired";

    // Read-only settlement survives quote expiry and local revision changes.
    // Reconcile the authenticated original decision under the current owner
    // lease; this path never reconstructs a plan or admits a campaign operation.
    private CompletionRoundCustody? ObserveRecoveredCompletionQuality(CompletionRoundCustody row,
        OwnerContextStamp owner, AndroidCompletionRoundResult result, Func<bool> current)
    {
        if (_completionCustody is null || State.WorkspaceId is not { } workspace || !current()
            || !TryAcquireDamageJournalOwner(owner, workspace, out var lease)) return null;
        using (lease)
            return current() && _completionCustody.ObserveQualityRound(row, owner, result, out var observed)
                && current() ? observed : null;
    }

    // Display a retained acceptance after process restart without reconstructing a
    // plan or spending a campaign admission merely to offer read-only recovery.
    // This boolean grants neither proposal nor Apply authority; recovery rechecks
    // the journal, signed status, owner, revisions and current rules independently.
    internal Task<bool> HasConfirmedCreationCompletionQualityAsync(CancellationToken ct = default)
        => Task.Run(() =>
        {
            try
            {
                var display = State;
                if (_completionCustody is null || display.DisplayOwnerContext is not { } owner
                    || !CompletionDisplayCurrent(display)) return false;
                var rows = _completionCustody.ReadActiveRounds().Where(row => row.SameOwner(owner)
                    && row.Workspace == display.WorkspaceId?.Value).ToArray();
                return rows is [var row] && row.CanRead(owner)
                    && row.ContentRevision == display.ContentRevision && row.SavedRevision == display.SavedRevision
                    && CreationCompletionCustodyJournal.ConfirmedQualityCommand(row) is not null
                    && CompletionDisplayCurrent(display);
            }
            catch (Exception error) when (error is not OutOfMemoryException) { return false; }
        }, ct);

    internal bool IsCreationCompletionQualityCurrent(string identity)
    {
        var state = Volatile.Read(ref _completionQualityReview);
        return state is not null && state.Lifetime.Current() && CompletionDisplayCurrent(state.Display)
            && CharacterCreationFinalizationDigest.Compute(state.Custody) == identity;
    }

    // A saved suggestion replaces the ordinary stage selection, even when
    // the player deliberately kept no qualities. The old draft is history.
    internal static IReadOnlyList<string> RetainedCompletionQualityIds(CharacterCreationCompletionReviewInputs inputs)
        => inputs.CompositeBaseline?.Selections.QualityOptionIds ?? inputs.Lifestyles.Qualities.SelectedOptionIds;

    internal NativeCompletionQualitySnapshot? CreationCompletionQualitySnapshot()
    {
        var state = Volatile.Read(ref _completionQualityReview);
        if (state is null || !state.Lifetime.Current() || !CompletionDisplayCurrent(state.Display)
            || state.Response.QualityBundle is not { Selection: not null, Quote: not null } status) return null;
        var originals = RetainedCompletionQualityIds(state.Prepared.Inputs).ToHashSet(StringComparer.Ordinal);
        var options = state.Prepared.Inputs.Lifestyles.Qualities.Authority.Options.Select(q =>
            new CompletionQualityChoiceOption(q.OptionId, q.Name, q.Type.ToString(), q.Rating, q.KarmaCost,
                q.FollowUpChoiceLabel, originals.Contains(q.OptionId), q.IsSelectable && q.EligibilityIsExact)).ToArray();
        return new(CharacterCreationFinalizationDigest.Compute(state.Custody),
            FreezeCompletionValue(status), options, state.Custody.Quality?.PendingCommand is not null);
    }

    private bool ObserveNativeQuality(NativeCompletionQualityReview state, AndroidCompletionRoundResult result,
        out NativeCompletionQualityReview? observed)
    {
        observed = null;
        if (_completionCustody is null || state.Display.DisplayOwnerContext is not { } owner
            || state.Display.WorkspaceId is not { } workspace || !state.Lifetime.Current()
            || !TryAcquireDamageJournalOwner(owner, workspace, out var lease)) return false;
        using (lease)
        {
            if (!state.Lifetime.Current() || !_completionCustody.ObserveQualityRound(state.Custody, owner,
                    result, out var custody) || custody is null || result.Response is null) return false;
            observed = state with { Custody = custody, Response = result.Response };
            Volatile.Write(ref _completionQualityReview, observed);
            return state.Lifetime.Current();
        }
    }

    internal Task<CharacterCreationFoundationResult<CompletionAssistantProposal>> SubmitCreationCompletionQualityAsync(
        string snapshotIdentity, CompletionQualityBundleSelection selection, bool confirm,
        Func<bool> isCurrentPage, CancellationToken ct = default)
    {
        var retained = Volatile.Read(ref _completionQualityReview);
        // Snapshot UI data before queueing. Commands are also detached and bounded
        // by the journal before any signing or transport occurs.
        var requested = FreezeCompletionValue(selection);
        return Task.Run(() => WithWorkspaceActivationGateAsync(async () =>
        {
            try
            {
                if (retained is null || !ReferenceEquals(Volatile.Read(ref _completionQualityReview), retained)
                    || CharacterCreationFinalizationDigest.Compute(retained.Custody) != snapshotIdentity
                    || retained.Display.DisplayOwnerContext is not { } owner
                    || retained.Display.WorkspaceId is not { } workspace
                    || retained.Custody.Quality is not { Confirmed: false, PendingCommand: null } quality
                    || requested.SupportsQualityContactReviewV1 != retained.Custody.Original.SupportsQualityContactReviewV1
                    || requested.SupportsQualityContactReviewV1 != quality.Selection.SupportsQualityContactReviewV1
                    || _account is not AndroidAccountLinkService account || _completionCustody is null)
                    return AiBlocked("completion.android.original-recovery-required");
                bool Current() => !ct.IsCancellationRequested && isCurrentPage() && retained.Lifetime.Current()
                    && CompletionDisplayCurrent(retained.Display);
                if (!Current()) return AiBlocked("completion.ooda.stale");
                var command = retained.Custody.Original with { Open = null, Round = null, ExpectedVersion = null,
                    Quality = new(Guid.NewGuid().ToString("N"), quality.Revision, requested,
                        confirm ? quality.ReviewDigest : null, confirm) };
                if (!TryAcquireDamageJournalOwner(owner, workspace, out var lease)) return AiBlocked("completion.ooda.stale");
                CompletionRoundCustody? pending;
                using (lease)
                {
                    if (!Current() || !_completionCustody.BeginQualityCommand(retained.Custody, owner, command, out pending)
                        || pending is null) return AiBlocked("completion.android.original-recovery-required");
                }
                var active = retained with { Custody = pending };
                Volatile.Write(ref _completionQualityReview, active);
                if (!Current()) return AiBlocked("completion.android.original-recovery-required");
                var response = confirm
                    ? await account.ConfirmCompletionQualityBundleAsync(owner, command, true, ct).ConfigureAwait(false)
                    : await account.ReviewCompletionQualityBundleAsync(owner, command, true, ct).ConfigureAwait(false);
                if (!Current()) return AiBlocked("completion.ooda.stale");
                if (!ObserveNativeQuality(active, response, out var observed) || observed is null)
                    return AiTransportBlocked(response);
                return confirm
                    ? await FinishNativeQualityAsync(account, observed, Current, ct).ConfigureAwait(false)
                    : AiBlocked(QualityReviewRequired);
            }
            catch (OperationCanceledException) { return AiBlocked("completion.android.original-recovery-required"); }
            catch (Exception error) when (error is not OutOfMemoryException)
            { return AiBlocked("completion.android.original-recovery-required"); }
        }, ct), ct);
    }

    private async Task<CharacterCreationFoundationResult<CompletionAssistantProposal>> FinishNativeQualityAsync(
        AndroidAccountLinkService account, NativeCompletionQualityReview state, Func<bool> current, CancellationToken ct)
    {
        if (!NativeCompletionQualityCurrent(state.Custody))
            return AiBlocked(QualityReviewExpired);
        var prepared = state.Prepared;
        if (state.Display.DisplayOwnerContext is not { } owner
            || prepared.AuthorizedBaseline.CampaignAuthority is not { } binding
            || prepared.RequestSemantics is not { } semantics
            || !TrySelectNativeCompletionExecution(semantics, out var schema, out var sourcebooks, out var resultSchema)
            || CreationCompletionCustodyJournal.ConfirmedQualityCommand(state.Custody) is not { } confirmed
            || !current()) return AiBlocked("completion.ooda.stale");
        var selection = state.Custody.Original.Open!.Selection;
        // Reconcile before admitting a fresh local observation. Never dispatch a
        // paid round or repeat the confirmed quality command during final review.
        var status = await account.ReadCompletionQualityBundleAsync(owner, confirmed, ct).ConfigureAwait(false);
        if (!current() || !ObserveNativeQuality(state, status, out var observed) || observed is null
            || CompletionRoundSettlement.Observe(observed.Custody, owner, status) is not { } settled)
            return AiBlocked("completion.android.original-recovery-required");
        if (!NativeCompletionQualityCurrent(settled.Custody))
            return AiBlocked(QualityReviewExpired);
        // Keep expiry live throughout preparation and in every predicate kept
        // by the session, displayed proposal and later Review/Apply admissions.
        var callerCurrent = current;
        current = () => callerCurrent() && NativeCompletionQualityCurrent(settled.Custody);
        // Match normal preparation: finish source/history reconstruction before
        // admitting the short-lived campaign operation. This is comparison data,
        // not a retained campaign capability or permission to renew an admission.
        var captured = await Task.Run(() => EvaluateNativeCompletion(owner, binding.RetainedIdentity, current,
            (fresh, sources) => (Inputs: fresh.Inputs, Sources: (CharacterCreationRuleSourceExecutionContext?)sources),
            () => (Inputs: (CharacterCreationCompletionReviewInputs?)null,
                Sources: (CharacterCreationRuleSourceExecutionContext?)null), ct, schema, sourcebooks), ct)
            .ConfigureAwait(false);
        if (captured.Inputs is null || captured.Sources is null || !current())
            return AiBlocked(CharacterCreationCampaignExecutionContext.Blocker);
        var scope = Enum.GetValues<CompletionOodaAspect>().Select(a => new CompletionOodaScope(a, CompletionOodaRequirement.Evaluate)).ToArray();
        var owners = new AndroidAccountOwnerContextAccessor(account);
        string? evaluationFailure = null;
        var reviewed = await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (!current()) return Unavailable();
            NativeQualityPlanningReads? activeReads = null;
            CharacterCreationCampaignObservation? previousObservation = null;
            var execution = new CompletionOodaCampaignExecution(binding,
                (phase, token) => CharacterCreationCampaignExecutionContext.Capture(
                    activeReads ?? throw new InvalidOperationException(CharacterCreationCampaignExecutionContext.Blocker), phase, token));
            NativeQualityPlanningReads ReadScope() => CreateNativeQualityPlanningScope(account, owner, selection,
                binding, owners, current, previousObservation, schema, sourcebooks, resultSchema);
            void FinishReads(NativeQualityPlanningReads reads)
            {
                if (reads.HasFailed || reads.InitialObservation is null || !current())
                    evaluationFailure = reads.HasExpired ? CompletionQualityFinalReview.AuthorityExpired
                        : CharacterCreationCampaignExecutionContext.Blocker;
                previousObservation ??= reads.InitialObservation;
            }
            var evaluation = new CompletionOodaFreshEvaluation((run, token) =>
            {
                token.ThrowIfCancellationRequested();
                if (!current() || evaluationFailure is not null)
                    throw new InvalidOperationException(CharacterCreationCampaignExecutionContext.Blocker);
                // Detached computation holds no live grant or owner lease. Each
                // existing Core authority read admits, uses and disposes its own
                // signed operation. A failed read permanently stops this review.
                using var reads = ReadScope();
                using (CharacterCreationCompletionDraftTransaction.EnterValidationOperation())
                {
                    try
                    {
                        activeReads = reads;
                        run(captured.Inputs, captured.Sources);
                        // Vehicle projection and digest work can follow Core's
                        // last read. Recheck before releasing this computed plan.
                        reads.Observe(CharacterCreationCampaignPhase.Preparation, token);
                    }
                    finally
                    {
                        activeReads = null;
                        FinishReads(reads);
                    }
                    if (evaluationFailure is not null) throw new InvalidOperationException(evaluationFailure);
                }
            });
            var result = CompletionQualityFinalReview.Create(prepared with { Inputs = captured.Inputs, RuleSources = captured.Sources,
                    Campaign = execution, FreshEvaluation = evaluation }, scope, observed.Custody.Original,
                observed.Custody.LastCommand, confirmed, observed.Response,
                () => current() ? selection : null, current, ct);
            ct.ThrowIfCancellationRequested();
            if (result.Outcome == CompletionOodaOutcome.ReadyForReview && evaluationFailure is null)
            {
                // Final quote comparisons are pure too. A proposal is released
                // for display only after another current, pinned authority read.
                using var reads = ReadScope();
                reads.Observe(CharacterCreationCampaignPhase.Preparation, ct);
                FinishReads(reads);
            }
            return current() ? result : Unavailable();
        }, ct).ConfigureAwait(false);
        if (!NativeCompletionQualityCurrent(settled.Custody))
            return AiBlocked(QualityReviewExpired);
        if (!current()) return AiBlocked("completion.ooda.stale");
        if (evaluationFailure is not null) return AiBlocked(evaluationFailure);
        if (reviewed.Outcome != CompletionOodaOutcome.ReadyForReview
            || reviewed.Proposal is not { } proposal || reviewed.Session is not { } session
            || session.CreateReviewRequest(ct).Value is null)
            return new(CharacterCreationFoundationOutcomes.Blocked, null,
                reviewed.Blockers.Count > 0 ? reviewed.Blockers : ["completion.ooda.stale"]);
        var originalGroups = StarterBaseline.Capture(prepared.Inputs);
        var issued = new CompletionProposalDisplay(state.Display, proposal.ProposalDigest, session)
        {
            Baseline = originalGroups, ChangedGroups = originalGroups.Changes(proposal.Evaluation.Value!.Review.Request),
            RemoteCurrent = current, RetireRemote = state.Lifetime.Retire, Settlement = settled,
            NativeExecution = new(selection, binding, CharacterCreationFinalizationDigest.Compute(observed.Response.CandidateAdvice),
                current, semantics)
        };
        if (!NativeCompletionQualityCurrent(settled.Custody)) return AiBlocked(QualityReviewExpired);
        if (!current()) return AiBlocked("completion.ooda.stale");
        _completionProposals.Add(proposal, issued);
        Interlocked.CompareExchange(ref _completionQualityReview, null, observed);
        return new(CharacterCreationFoundationOutcomes.Success, proposal, reviewed.Blockers);

        static CompletionOodaReviewResult Unavailable() => new(CompletionOodaOutcome.Unavailable, null, [],
            [CharacterCreationCampaignExecutionContext.Blocker], [], null, string.Empty);
    }

    private async Task<CharacterCreationFoundationResult<CompletionAssistantProposal>> RestoreNativeQualityAsync(
        AndroidAccountLinkService account, CharacterOverviewState display, CompletionRoundCustody custody,
        AndroidCompletionRoundResult status, Func<bool> callerCurrent, CancellationToken ct)
    {
        if (display.DisplayOwnerContext is not { } owner || _completionContinuationExporter is null
            || _nativeCompletionReader is null || custody.Original.Open is not { } open
            || custody.RequestSemantics is not { } retainedSemantics
            || display.WorkspaceId is not { } workspace || custody.Workspace != workspace.Value
            || open.Selection.WorkspaceId != custody.Workspace
            || display.ContentRevision != custody.ContentRevision || display.SavedRevision != custody.SavedRevision
            || !callerCurrent()) return AiBlocked("completion.ooda.stale");
        var credential = account.OwnerAuthority.Capture();
        bool DisplayCurrent() => !_disposed && !ct.IsCancellationRequested && callerCurrent()
            && CompletionDisplayCurrent(display) && account.Snapshot.IsLinked
            && ReferenceEquals(account.OwnerAuthority.Capture(), credential);
        if (credential is null || !DisplayCurrent()) return AiBlocked("completion.ooda.stale");
        await RefreshContinuationCatalogAsync(ct, includeCampaigns: false).ConfigureAwait(false);
        if (!DisplayCurrent()) return AiBlocked("completion.ooda.stale");
        var catalog = Volatile.Read(ref _continuationCatalog);
        long generation = Volatile.Read(ref _continuationCatalogGeneration);
        var matches = catalog?.Items.Where(x => x.Character.WorkspaceId == custody.Workspace).ToArray();
        if (catalog?.Owner != owner || matches is not { Length: 1 }
            || matches[0] is not { RemoteRevision: >= 1, ServerToken: { Length: > 0 } } selected
            || selected.UnavailableReason is not null
            || selected.RemoteRevision != open.Selection.RemoteRevision
            || selected.ServerToken != open.Selection.ServerToken
            || selected.Continuation is not null && selected.RuleEnvironment is not null)
            return AiBlocked("completion.android.selection-unavailable");
        bool Current() => DisplayCurrent()
            && ReferenceEquals(Volatile.Read(ref _continuationCatalog), catalog)
            && Volatile.Read(ref _continuationCatalogGeneration) == generation;
        if (!Current()) return AiBlocked("completion.android.original-recovery-required");
        var pending = await ReadNativePendingCompletionAsync(owner, ct).ConfigureAwait(false);
        if (!Current()) return AiBlocked("completion.ooda.stale");
        if (pending) return AiBlocked("completion.android.original-recovery-required");
        var remote = selected.Continuation;
        if (remote is null)
        {
            if (selected.RuleEnvironment is null) return AiBlocked("completion.android.selection-unavailable");
            // A signed synchronized pointer has no inline continuation. Verify its
            // exact local rules/bytes before comparing it with the retained selection.
            if (!Current()) return AiBlocked("completion.ooda.stale");
            remote = await ReadSynchronizedCompletionAsync(owner, workspace, selected, ct).ConfigureAwait(false);
            if (!Current()) return AiBlocked("completion.ooda.stale");
            if (remote is null) return AiBlocked("completion.android.source-sync-required");
        }
        if (remote.SnapshotDigest != open.Selection.ContinuationDigest
            || remote.Snapshot.Workspace.Id != workspace
            || remote.Snapshot.Workspace.ContentRevision != display.ContentRevision
            || remote.Snapshot.Workspace.SavedRevision != display.SavedRevision || !Current())
            return AiBlocked("completion.android.selection-unavailable");
        var exported = _completionContinuationExporter.Export(owner, workspace);
        if (!exported.Success || exported.Value is not { } continuation
            || continuation.SnapshotDigest != open.Selection.ContinuationDigest
            || continuation.Snapshot.Workspace.Id != workspace
            || continuation.Snapshot.Workspace.ContentRevision != display.ContentRevision
            || continuation.Snapshot.Workspace.SavedRevision != display.SavedRevision || !Current())
            return AiBlocked("completion.android.selection-unavailable");
        // Local canonical export: use the bounded reconstruction budget without a wire round trip.
        byte[] bytes = WorkspaceContinuationCodec.Encode(continuation, WorkspaceContinuationTransport.MaximumCanonicalBytes);
        WorkspaceContinuationCompletionResult loaded;
        try
        {
            loaded = _nativeCompletionReader.EvaluateCompletionInputs(owner, bytes, WorkspaceContinuationTransport.MaximumCanonicalBytes,
                custody.RequestSemantics?.RuleSourceExecutionSchema, (fresh, _) => fresh, ct,
                sourcebookSelection: custody.RequestSemantics?.Schema is CompletionOodaRequestSemantics.SourcebookExecutionV4
                    or CompletionOodaRequestSemantics.ResultExecutionV5);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
        if (!loaded.Success || loaded.Inputs is not { } inputs || inputs.SnapshotDigest != custody.InputsDigest || !Current())
            return AiBlocked("completion.ooda.stale");
        var wire = open.Intent;
        var intent = new CompletionAssistantIntent(owner, inputs.SnapshotDigest, wire.ArchetypeId,
            new([], []), new(Karma: wire.KarmaReserve, Nuyen: wire.NuyenReserve))
        {
            RolePriority = wire.RolePriority,
            VehicleRequirements = wire.VehicleRequirements,
            Concept = wire.Concept, SecondaryRole = wire.SecondaryRole, PlayStyle = wire.PlayStyle,
            MaximumAdditionalPurchaseSpend = wire.MaximumAdditionalPurchaseSpend,
            MaximumAdditionalPowerPointKarmaSpend = wire.MaximumAdditionalPowerPointKarmaSpend,
            NativeLanguageSourceId = wire.NativeLanguageSourceId, PreferredTradition = wire.PreferredTradition,
            PreferredStream = wire.PreferredStream, StartingLifestyleId = wire.StartingLifestyleId
        };
        // These fresh admissions never reuse the old live campaign/source context.
        if (!Current()) return AiBlocked("completion.ooda.stale");
        var preparation = await PrepareNativeCompletionCampaignAsync(account, owner, open.Selection,
            continuation, inputs, intent, Current, ct, recovery: (retainedSemantics, loaded)).ConfigureAwait(false);
        if (!Current()) return AiBlocked("completion.ooda.stale");
        if (preparation.Value is not { } prepared)
            return new(preparation.Outcome, null, preparation.Blockers);
        if (prepared.RequestSemantics != retainedSemantics) return AiBlocked("completion.ooda.stale");
        var scope = Enum.GetValues<CompletionOodaAspect>().Select(a => new CompletionOodaScope(a, CompletionOodaRequirement.Evaluate)).ToArray();
        if (CompletionOodaScopeIdentity.Compute(prepared.Inputs, prepared.Intent, prepared.AuthorizedBaseline,
                scope, prepared.RequestSemantics) != custody.ScopeDigest || !Current()) return AiBlocked("completion.ooda.stale");
        var lifetime = new RemoteCompletionAdvice(Current);
        Interlocked.Exchange(ref _completionRoundAdvice, lifetime)?.Retire();
        if (!ObserveNativeQuality(new(display, prepared, custody, status.Response!, lifetime), status, out var observed)
            || observed is null) { lifetime.Retire(); return AiBlocked("completion.android.original-recovery-required"); }
        if (observed.Custody.Quality is not { Confirmed: true, PendingCommand: null })
            return AiBlocked(QualityReviewRequired);
        if (!lifetime.Current()) { lifetime.Retire(); return AiBlocked("completion.ooda.stale"); }
        var finished = await FinishNativeQualityAsync(account, observed, lifetime.Current, ct).ConfigureAwait(false);
        if (!lifetime.Current()) { lifetime.Retire(); return AiBlocked("completion.ooda.stale"); }
        return finished;
    }
}
