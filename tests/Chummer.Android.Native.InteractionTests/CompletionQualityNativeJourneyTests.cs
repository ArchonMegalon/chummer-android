using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Rulesets;
using Chummer.Contracts.Workspaces;
using Chummer.Desktop.Runtime;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Creation;
using Chummer.Run.Contracts.Completion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    private static bool SameCompletionDisplayRecord(
        Chummer.Presentation.Overview.CharacterOverviewState current,
        Chummer.Presentation.Overview.CharacterOverviewState previous)
    {
        // Presentation deliberately keeps record identity internal. Inspect both real
        // projections without exposing the fingerprint to the app or the test log.
        var fingerprint = typeof(Chummer.Presentation.Overview.CharacterOverviewState)
            .GetProperty("CurrentDisplayRecordFingerprint", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Missing display record identity property.");
        return fingerprint.PropertyType == typeof(string)
            && string.Equals((string?)fingerprint.GetValue(current),
                (string?)fingerprint.GetValue(previous), StringComparison.Ordinal);
    }

    internal const string CompletionQualityEquippedOnlyFlag = "--equipped-only";
    internal const string CompletionQualityEquippedSaveFlag = "--equipped-save";
    internal const string CompletionQualityApplyExpiryFlag = "--expire-before-apply";
    internal const string CompletionQualityPreparationExpiryFlag = "--expire-during-preparation";

    private sealed class NativeQualityExpiryClock(DateTimeOffset now) : TimeProvider
    {
        private long ticks = now.UtcTicks;
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref ticks), TimeSpan.Zero);
        internal void Advance(TimeSpan elapsed) => Interlocked.Add(ref ticks, elapsed.Ticks);
    }

    internal static async Task RunCompletionQualityNative8539Async(string contentRoot, bool verifyDiagnostics = true,
        bool profileSources = false, bool equippedOnly = false, string? singleEquippedCase = null)
    {
        if (singleEquippedCase is not null)
        {
            Require(!profileSources && !equippedOnly && singleEquippedCase is
                CompletionQualityEquippedSaveFlag or CompletionQualityApplyExpiryFlag or CompletionQualityPreparationExpiryFlag,
                "Choose one equipped Quality journey.");
            await RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics, profileSources: false,
                equipped: true, expireBeforeApply: singleEquippedCase == CompletionQualityApplyExpiryFlag,
                expireDuringPreparation: singleEquippedCase == CompletionQualityPreparationExpiryFlag);
            return;
        }
        Require(!equippedOnly || !profileSources, "Equipped-only must execute confirmation, review, save and cold reopen.");
        if (equippedOnly)
        {
            await RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics, profileSources: false,
                equipped: true);
            await RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics: false, profileSources: false,
                equipped: true, expireBeforeApply: true);
            await RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics: false, profileSources: false,
                equipped: true, expireDuringPreparation: true);
            return;
        }
        if (!profileSources) await RunCompletionQualitySynchronizedColdAsync(contentRoot);
        await RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics, profileSources, equipped: false);
        if (!profileSources)
        {
            await RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics: false, profileSources: false,
                equipped: true);
            await RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics: false, profileSources: false,
                equipped: true, expireBeforeApply: true);
            await RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics: false, profileSources: false,
                equipped: true, expireDuringPreparation: true);
        }
    }

    private static async Task RunCompletionQualitySynchronized8539Async(string contentRoot, bool verifyDiagnostics,
        bool profileSources, bool equipped, bool recoverDuringDraftHydration = false, bool expireBeforeApply = false,
        bool expireDuringPreparation = false)
    {
        Console.WriteLine("START actual native Complete V5 Quality " + (equipped ? "equipped" : "unarmed")
            + " journey (synthetic peer/advice)");
        // Actual coordinator, account signing, Complete V5 Core, durable custody
        // and native save/reopen services. The HTTP peer and advice are synthetic;
        // this ready fixture does not qualify provider quality or a physical UI.
        ContinuationAccountFixture? accountFixture = null;
        NativeQualityExpiryClock? expiryClock = null;
        var phases = new List<CharacterCreationCampaignPhase>();
        var campaignReads = new List<(CharacterCreationCampaignPhase Phase, long Milliseconds)>();
        var journeyClock = System.Diagnostics.Stopwatch.StartNew();
        string Phase(string phase, string state, string? outcome = null, IReadOnlyList<string>? blockers = null)
        {
            // Only fixed phase labels, timestamps and allowlisted result codes;
            // never include character data, source XML, request bodies or digests.
            string diagnostic = "native8539 phase=" + phase + " state=" + state
                + " utc=" + DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture)
                + " elapsed_ms=" + journeyClock.ElapsedMilliseconds
                + (outcome is null ? string.Empty : " " + CompletionQualityResult8539(outcome, blockers ?? []));
            Console.WriteLine("INFO " + diagnostic);
            return diagnostic;
        }
        using var recoveredDraftUi = recoverDuringDraftHydration ? new IssuedPageUiContext() : null;
        CompletionServiceProbe? recoveredDraftService = null;
        using var fixture = new ContinuationAccountFixture(() =>
            new AndroidNativeCampaignHttpTransport(new Native1154SignedHandler(accountFixture!, (request, _) =>
            {
                Require(CompletionNativeCampaignProtocol.ValidResultRequest(request), "Unexpected campaign protocol.");
                phases.Add(request.Phase);
                campaignReads.Add((request.Phase, journeyClock.ElapsedMilliseconds));
                if (expireDuringPreparation && request.Phase == CharacterCreationCampaignPhase.Preparation)
                    expiryClock?.Advance(TimeSpan.FromTicks(1));
                return Native564Json(Native551Response(request) with { Schema = CompletionNativeCampaignProtocol.ResultSchema });
            })), productionDeadlines: true) { EnableStarterAi = recoverDuringDraftHydration };
        accountFixture = fixture;
        await fixture.LinkAsync("subject", "quality-native8539");
        WorkspaceRuleEnvironmentClient? ruleEnvironments = null;
        int rosterReads = 0;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: fixture.Owner,
            beforeShellWorkspaceList: () => Interlocked.Increment(ref rosterReads),
            accountService: fixture.Account, retainedRuleSources: true, creationCompletion: true, creationFinalization: true,
            productionCreationOverview: true,
            completionServiceDecorator: recoverDuringDraftHydration
                ? actual => recoveredDraftService = new CompletionServiceProbe(actual, recoveredDraftUi!) : null,
            ruleEnvironmentsFactory: services => ruleEnvironments = new WorkspaceRuleEnvironmentClient(
                services.GetRequiredService<IWorkspaceStore>(), services.GetRequiredService<IOwnerContextAccessor>(),
                services.GetRequiredService<ICharacterSourceDataResolver>(), services.GetRequiredService<ICharacterFileQueries>()));
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: false);
        CloneFinalizationRecordFixture(runtime, fixture.Owner.Capture().Owner, before);
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        var owner = fixture.Owner.Capture();
        var exporter = new WorkspaceContinuationExportService(runtime.Services.GetRequiredService<IWorkspaceStore>(), fixture.Owner);
        var exported = exporter.Export(owner, runtime.Id);
        Require(exported.Success && exported.Value is not null, "SETUP real owner export unavailable.");
        using (var bundle = await ruleEnvironments!.ExportAsync(owner, runtime.Id, default))
        {
            Require(exported.Value!.SnapshotDigest == bundle.Continuation.SnapshotDigest,
                "SETUP synchronized sources must match the real owner export.");
            var row = JsonSerializer.SerializeToNode(
                WorkspaceRoamingRuleEnvironmentSnapshot.From(bundle.Continuation, bundle.Transfer), RoundTestJson)!.AsObject();
            row["remoteRevision"] = 1;
            row["serverToken"] = new string('b', 64);
            fixture.ListRows = new JsonArray(row);
            var selected = (await fixture.Transport.ListContinuationsAsync(owner)).Single();
            Require(selected.Continuation is null && RunnerSessionCoordinator.CompletionSourceMatches(owner, selected, bundle),
                "SETUP real synchronized pointer unavailable.");
        }
        var loaded = await runtime.Coordinator.LoadCreationCompletionPolicyInputsAsync();
        Require(loaded.Value is { RuleSourceExecutionSchema: CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4,
                SourcebookSelection: not null },
            "SETUP real result inputs unavailable: " + string.Join(",", loaded.Blockers));
        var inputs = loaded.Value!;
        Console.WriteLine("INFO native8539 real Core inputs loaded");
        // Authorize equipment before preparation, within the already confirmed resources.
        // The unarmed fixture deliberately retains its original zero-spend request.
        decimal purchaseLimit = equipped ? 5000m : 0m;
        if (equipped)
            Require(inputs.Lifestyles.Gear.Resources.PendingDraft is { KarmaInvestment: 0 } resourceDraft
                && resourceDraft.Budget.IsExact
                && resourceDraft.Budget.Blockers.Count == 0
                && resourceDraft.Budget.RemainingNuyen >= purchaseLimit,
                "SETUP equipped journey requires sufficient confirmed resources without more Karma investment.");
        var intent = new CompletionAssistantIntent(owner, inputs.SnapshotDigest, CompletionAssistantRules.GeneralSurvivor, new([], []), new())
        { MaximumAdditionalPurchaseSpend = purchaseLimit, MaximumAdditionalPowerPointKarmaSpend = 0 };
        var files = CompletionFiles(runtime);
        using var costs = new NativeReviewCost8541(journeyClock);
        string? confirmedCustodyDigest = null;
        var peer = InstallNativeQualityPeer(fixture, runtime, inputs, suggestNewQuality: false,
            onPrepared: local =>
            {
                if (verifyDiagnostics) VerifyCompletionDiagnosticReuse8541(local);
                Console.WriteLine("INFO native8539 exact local/transported preparation ready");
            },
            onRoute: (route, selected) =>
            {
                Console.WriteLine("INFO native8539 route=" + route + " elapsed_ms=" + journeyClock.ElapsedMilliseconds);
                if (route is "quality-status" or "status")
                {
                    if (profileSources && selected?.QualityBundle?.Quote is null) costs.Reset();
                    if (selected?.QualityBundle?.State == "confirmed")
                    {
                        confirmedCustodyDigest = CharacterCreationFinalizationDigest.Compute(
                            runtime.CompletionCustody.ReadActiveRounds().Single());
                        costs.Reset();
                    }
                }
            },
            onQualityMutation: confirm => Console.WriteLine("INFO native8539 validated Quality reply confirmed=" + confirm
                + " elapsed_ms=" + journeyClock.ElapsedMilliseconds), equipCandidate: equipped);

        CharacterCreationFoundationResult<CompletionAssistantProposal> built;
        using var trace = new NativePreparationReturn1621();
        try
        {
            built = await runtime.Coordinator.BuildCreationCompletionAiProposalAsync(inputs, intent, true, () => true);
            if (!built.Blockers.Contains(RunnerSessionCoordinator.QualityReviewRequired))
            {
                trace.Write(built);
                costs.Write();
                Console.WriteLine("DIAG native8541 signed campaign reads " + JsonSerializer.Serialize(new
                {
                    total_elapsed_ms = journeyClock.ElapsedMilliseconds,
                    phases = campaignReads.GroupBy(x => x.Phase).Select(g => new
                    { phase = g.Key.ToString(), reads = g.Count(), first_ms = g.First().Milliseconds,
                        last_ms = g.Last().Milliseconds })
                }));
            }
        }
        finally { runtime.Coordinator.ObserveNativeIntentRoundtrip1480 = null; }
        Require(built.Value is null && built.Blockers.Contains(RunnerSessionCoordinator.QualityReviewRequired),
            "Native handoff failed: " + string.Join(",", built.Blockers));
        var snapshot = runtime.Coordinator.CreationCompletionQualitySnapshot();
        Require(snapshot is { PendingCommand: false, Status.Quote: not null }
            && peer.RoundCalls == 2 && peer.QualityReads == 1 && peer.Reviews == 0 && peer.QualityConfirmCalls == 0,
            "Initial unquoted reply did not become a read-only editable Quality review.");
        AssertCompletionFilesUnchanged(runtime, files);
        Console.WriteLine("PASS actual Complete V5 native handoff fetches initial quote once without paid replay or character mutation");
        Require(snapshot!.Status.Quote!.CanConfirm, "Fixture is not complete: " + string.Join(",", snapshot.Status.Quote.Blockers));
        expiryClock = expireBeforeApply || expireDuringPreparation
            ? new NativeQualityExpiryClock(snapshot.Status.ExpiresUtc.AddTicks(-1)) : null;
        if (expiryClock is not null) runtime.Coordinator.NativeCompletionQualityClock = expiryClock;
        if (profileSources)
        {
            costs.Write();
            Console.WriteLine("PROFILE ONLY: source-accounting measurement; final review, Apply and reopen not exercised");
            return;
        }
        costs.Reset();
        var retained = runtime.CompletionCustody.ReadActiveRounds().Single();
        int completionRequests = fixture.CompletionRequests;
        int continuationRequests = fixture.ContinuationRequests;
        Phase("quality-confirm", "start");
        var confirmed = await runtime.Coordinator.SubmitCreationCompletionQualityAsync(snapshot.Identity,
            snapshot.Status.Selection!, confirm: true, () => true);
        string confirmationDiagnostic = Phase("quality-confirm", "returned", confirmed.Outcome, confirmed.Blockers);
        bool expectedUnarmedRefusal = !equipped && confirmed.Outcome == CharacterCreationFoundationOutcomes.Blocked
            && confirmed.Value is null && confirmed.Blockers.SequenceEqual(new[]
            {
                "completion.ooda.coverage.weapons.no-evaluated-line",
                "completion.ooda.coverage.armor.no-evaluated-line",
                "completion.ooda.coverage.ammunition.core-coverage-unavailable"
            });
        if (equipped ? confirmed.Value is not { CanReview: true } : !expectedUnarmedRefusal)
        {
            trace.Write(confirmed);
            costs.Write();
        }
        Require(peer.OpenCalls == 1 && peer.RoundCalls == 2 && peer.Reviews == 0
            && peer.QualityConfirmCalls == 1 && peer.QualityReads == 2 && peer.ConfirmedQualityReads == 1
            && fixture.CompletionRequests == completionRequests + 2
            && fixture.ContinuationRequests == continuationRequests,
            "Confirmation must send only its command and one status read, without new requests or paid replay.");
        AssertCompletionFilesUnchanged(runtime, files);
        if (expireDuringPreparation)
        {
            var active = runtime.CompletionCustody.ReadActiveRounds().Single();
            Require(expiryClock!.GetUtcNow() >= snapshot.Status.ExpiresUtc && confirmed.Value is null
                && confirmed.Outcome == CharacterCreationFoundationOutcomes.Blocked
                && confirmed.Blockers.Contains(RunnerSessionCoordinator.QualityReviewExpired)
                && active.Quality is { Confirmed: true, PendingCommand: null }
                && CreationCompletionCustodyJournal.ConfirmedQualityCommand(active) is not null
                && runtime.Coordinator.State.Profile?.Created == false
                && !runtime.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                && !phases.Contains(CharacterCreationCampaignPhase.Apply),
                "Expiry during final preparation issued a proposal, lost confirmed custody or started Apply.");
            Console.WriteLine("PASS Quality expiry during proposal preparation refuses issuance and retains confirmed recovery without paid replay");
            return;
        }
        if (!equipped)
        {
            Require(expectedUnarmedRefusal, "Unarmed final review must refuse exactly the missing equipment coverage: "
                + confirmationDiagnostic);
            var active = runtime.CompletionCustody.ReadActiveRounds().Single();
            Require(active.Quality is { Confirmed: true, PendingCommand: null }
                && CreationCompletionCustodyJournal.ConfirmedQualityCommand(active) is not null
                && CharacterCreationFinalizationDigest.Compute(active) == confirmedCustodyDigest
                && CharacterCreationFinalizationDigest.Compute(active)
                    == CharacterCreationFinalizationDigest.Compute(retained with { Quality = active.Quality })
                && CharacterCreationFinalizationDigest.Compute(active.Quality.Selection)
                    == CharacterCreationFinalizationDigest.Compute(snapshot.Status.Selection)
                && runtime.Coordinator.CreationCompletionQualitySnapshot() is { PendingCommand: false, Status.State: "confirmed" },
                "Unarmed refusal changed the confirmed selection, command custody or original round identity.");
            Require(!runtime.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                && runtime.Coordinator.State.Profile?.Created == false
                && !phases.Contains(CharacterCreationCampaignPhase.Apply),
                "Unarmed refusal exposed a proposal or applied an incomplete character.");
            Console.WriteLine("PASS unarmed confirmed Quality refuses exactly weapon/armor/ammunition coverage without new requests, Apply, custody loss or saved-file changes");
            return;
        }
        Require(confirmed is { Outcome: CharacterCreationFoundationOutcomes.Success, Value.CanReview: true, Blockers.Count: 0 },
            "Confirmed native final review failed: " + confirmationDiagnostic);
        Require(peer.RoundCalls == 2 && peer.QualityConfirmCalls == 1 && runtime.Coordinator.CreationCompletionQualitySnapshot() is null,
            "Confirmation repeated paid work or left obsolete editor state.");
        AssertCompletionFilesUnchanged(runtime, files);
        var proposal = confirmed.Value!;
        if (recoverDuringDraftHydration)
        {
            await AssertRecoveredQualityDraftHydrationAsync(runtime, fixture, peer, recoveredDraftService!, recoveredDraftUi!);
            AssertCompletionFilesUnchanged(runtime, files);
            Require(!phases.Contains(CharacterCreationCampaignPhase.Apply),
                "Recovered Quality hydration dispatched a final Apply.");
            return;
        }
        var plan = proposal.Evaluation.Value!;
        Require(plan.Review.Loadout?.Lines.Any(line => line.Kind == CharacterCreationLoadoutKinds.Weapon) == true
            && plan.Review.Loadout?.Lines.Any(line => line.Kind == CharacterCreationLoadoutKinds.Armor) == true
            && plan.Review.Ammunition is { IsReady: true }
            && plan.Review.Request.Selections.QualityOptionIds.OrderBy(id => id, StringComparer.Ordinal).SequenceEqual(
                RunnerSessionCoordinator.RetainedCompletionQualityIds(inputs).OrderBy(id => id, StringComparer.Ordinal)),
            "Equipped final review requires actual weapon/armor/ammunition evaluation without adding a quality.");
        // CreationCompletionPage.AdoptQualityProposalAsync first reviews the
        // draft and uses its computed cash. Require that first path; a failure
        // here must not fall through to a second, direct starting-cash review.
        Phase("draft-review", "start");
        var draft = await runtime.Coordinator.ReviewCreationCompletionDraftAsync(proposal);
        string draftDiagnostic = Phase("draft-review", "returned", draft.Outcome, draft.Blockers);
        Require(draft is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null, Blockers.Count: 0 }
            && runtime.Coordinator.IsCreationCompletionDraftReviewCurrent(draft.Value!),
            "Confirmed Quality draft review must succeed and remain current: " + draftDiagnostic);
        AssertCompletionFilesUnchanged(runtime, files);
        Phase("draft-cash", "start");
        var cash = runtime.Coordinator.GetCreationCompletionDraftStartingCash(draft.Value!);
        // This getter has no result envelope. Include the issuing draft's actual
        // outcome/blockers and report source availability separately.
        string cashDiagnostic = Phase("draft-cash", "returned", draft.Outcome, draft.Blockers)
            + " cash_available=" + (cash is not null);
        Require(cash is not null && CharacterCreationKarmaFinalizationBudgetRules.IsValidStartingCashSource(cash)
            && runtime.Coordinator.IsCreationCompletionDraftReviewCurrent(draft.Value!),
            "Starting cash from the current draft is unavailable or invalid; no fallback: " + cashDiagnostic);

        // Match CreationCompletionPage.ReviewAsync's proposal/review guards and
        // explicit dice input, then its projection-bound confirmed ApplyAsync.
        Require(runtime.Coordinator.IsCreationCompletionInputsCurrent(inputs)
            && runtime.Coordinator.IsCreationCompletionProposalCurrent(proposal),
            "Production completion review lost its current inputs/proposal: " + cashDiagnostic);
        Phase("career-review", "start");
        var career = await runtime.Coordinator.ReviewCreationCompletionAsync(proposal,
            new(cash!.AuthorityDigest, cash.Dice * 3));
        string reviewDiagnostic = Phase("career-review", "returned", career.Outcome, career.Blockers);
        Require(career is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null, Blockers.Count: 0 }
            && runtime.Coordinator.IsCreationCompletionReviewCurrent(career.Value!),
            "Complete Career review must succeed and remain current: " + reviewDiagnostic);
        var projection = career.Value!.Projection;
        Require(projection.NativeLoadout1432 is { Created: true,
                StockLoadout3478: { WeaponOwners: 1, ArmorOwners: 1, CapacityComplete: true } },
            "Career review lost the source-backed weapon/armor capacity: " + reviewDiagnostic);
        AssertCompletionFilesUnchanged(runtime, files);
        Require(runtime.Coordinator.State.Profile?.Created == false
            && !runtime.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
            && !phases.Contains(CharacterCreationCampaignPhase.Apply),
            "Review exposed an incomplete save or applied before confirmation: " + reviewDiagnostic);
        string key = $"creation-completion:{projection.Binding.WorkspaceId.Value}:{projection.Binding.ContentRevision}:{projection.ProjectionDigest}";
        if (expiryClock is not null)
        {
            // Exercise the real private admission boundary as well as the public
            // review/confirmation APIs. These observations cannot apply a plan.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var table = typeof(RunnerSessionCoordinator).GetField("_completionProposals", flags)!
                .GetValue(runtime.Coordinator)!;
            object?[] lookup = [proposal, null];
            Require((bool)table.GetType().GetMethod("TryGetValue")!.Invoke(table, lookup)!,
                "SETUP expiry regression requires the actual issued proposal.");
            var admit = typeof(RunnerSessionCoordinator).GetMethod("AdmitNativeProposalPhaseWithFailureAsync", flags)!;
            Task<AndroidAccountLinkService.NativeCampaignAdmissionResult> Admit(CharacterCreationCampaignPhase phase)
                => (Task<AndroidAccountLinkService.NativeCampaignAdmissionResult>)admit.Invoke(runtime.Coordinator,
                    [lookup[1], phase, CancellationToken.None, null])!;

            using var reviewOperation = (await Admit(CharacterCreationCampaignPhase.Review)).Operation;
            using var applyOperation = (await Admit(CharacterCreationCampaignPhase.Apply)).Operation;
            Require(reviewOperation is not null && applyOperation is not null,
                "SETUP unexpired issued Quality proposal must admit both phases.");
            await Task.Run(() =>
            {
                Require(reviewOperation!.Observe(CharacterCreationCampaignPhase.Review, default).Failure
                        == CharacterCreationCampaignFailure.None
                    && applyOperation!.Observe(CharacterCreationCampaignPhase.Apply, default).Failure
                        == CharacterCreationCampaignFailure.None,
                    "SETUP retained Review and Apply operations must work before quote expiry.");
            });

            // Advance exactly to the deadline while a new phase prepares its
            // signed packets, after issuance but before explicit Apply confirmation.
            var beforeSigning = fixture.Keys.BeforeRelease;
            fixture.Keys.BeforeRelease = () =>
            {
                expiryClock.Advance(TimeSpan.FromTicks(1));
                return Task.CompletedTask;
            };
            try
            {
                using var expiredAdmission = (await Admit(CharacterCreationCampaignPhase.Review)).Operation;
                Require(expiredAdmission is null, "Quote expiry during admission released live Review authority.");
            }
            finally { fixture.Keys.BeforeRelease = beforeSigning; }
            Require(expiryClock.GetUtcNow() >= snapshot.Status.ExpiresUtc
                && !runtime.Coordinator.IsCreationCompletionProposalCurrent(proposal)
                && !runtime.Coordinator.IsCreationCompletionDraftReviewCurrent(draft.Value!)
                && !runtime.Coordinator.IsCreationCompletionReviewCurrent(career.Value!),
                "An issued proposal or retained review stayed current at its Quality deadline.");

            int requestsAtExpiry = fixture.CompletionRequests;
            int continuationsAtExpiry = fixture.ContinuationRequests;
            int phasesAtExpiry = phases.Count;
            string custodyAtExpiry = CharacterCreationFinalizationDigest.Compute(runtime.CompletionCustody.ReadActiveRounds().Single());
            await Task.Run(() =>
            {
                Require(reviewOperation!.Observe(CharacterCreationCampaignPhase.Review, default).Failure
                        != CharacterCreationCampaignFailure.None
                    && applyOperation!.Observe(CharacterCreationCampaignPhase.Apply, default).Failure
                        != CharacterCreationCampaignFailure.None,
                    "Retained Review or Apply authority survived the Quality deadline.");
            });
            using var refusedReview = (await Admit(CharacterCreationCampaignPhase.Review)).Operation;
            using var refusedApply = (await Admit(CharacterCreationCampaignPhase.Apply)).Operation;
            var expiredDraft = await runtime.Coordinator.ReviewCreationCompletionDraftAsync(proposal);
            var expiredCareer = await runtime.Coordinator.ReviewCreationCompletionAsync(proposal,
                new(cash.AuthorityDigest, cash.Dice * 3));
            var expiredApply = await runtime.Coordinator.ApplyCreationCompletionAsync(career.Value!, key,
                explicitlyConfirmed: true, cancellationToken: default, isCurrentPage: () => true);
            Require(refusedReview is null && refusedApply is null
                && expiredDraft.Value is null && expiredCareer.Value is null && expiredApply.Value is null
                && expiredDraft.Outcome != CharacterCreationFoundationOutcomes.Success
                && expiredCareer.Outcome != CharacterCreationFoundationOutcomes.Success
                && expiredApply.Outcome != CharacterCreationFoundationOutcomes.Success,
                "An expired issued Quality proposal authorized Review or confirmed Apply.");
            Require(fixture.CompletionRequests == requestsAtExpiry
                && fixture.ContinuationRequests == continuationsAtExpiry && phases.Count == phasesAtExpiry
                && peer.OpenCalls == 1 && peer.RoundCalls == 2 && peer.Reviews == 0 && peer.QualityConfirmCalls == 1
                && runtime.Coordinator.State.Profile?.Created == false
                && !runtime.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                && custodyAtExpiry == CharacterCreationFinalizationDigest.Compute(runtime.CompletionCustody.ReadActiveRounds().Single()),
                "Expired proposal replayed work, changed custody or started a save.");
            AssertCompletionFilesUnchanged(runtime, files);
            Console.WriteLine("PASS Quality expiry after issuance and during phase admission rejects retained Review/Apply and explicit confirmation without replay or saved-file changes");
            return;
        }
        Phase("career-apply", "start");
        CompletionCareerRoundLink? savedRound = null;
        int saveNotices = 0;
        int readsAtSave = -1;
        bool stillInCreation = false;
        Dictionary<string, string>? confirmedFiles = null;
        var applied = await runtime.Coordinator.ApplyCreationCompletionAsync(career.Value!, key,
            explicitlyConfirmed: true, cancellationToken: default, isCurrentPage: () => true,
            onSaveConfirmed: async () =>
            {
                saveNotices++;
                stillInCreation = runtime.Coordinator.State.Profile?.Created == false;
                confirmedFiles = CompletionFiles(runtime);
                var pending = runtime.CompletionCustody.Read().Single();
                var active = runtime.CompletionCustody.ReadActiveRounds().Single();
                if (pending.Key == key && !pending.Draft && pending.Workspace == runtime.Id.Value
                    && pending.CareerRound is { } link && link.OpenId == active.Original.OpenId
                    && link.CustodyDigest == CharacterCreationFinalizationDigest.Compute(active))
                    savedRound = link;
                readsAtSave = Volatile.Read(ref rosterReads);
                Phase("career-apply", "saved-before-reopen");
                await Task.Yield();
                // A failed display callback must not lose the save or trigger another Apply.
                throw new InvalidOperationException("Synthetic notification failure.");
            });
        string applyDiagnostic = Phase("career-apply", "returned", applied.Outcome, applied.Blockers);
        Require(applied is { Outcome: CharacterCreationFoundationOutcomes.Success,
                Value.CharacterCreated: true, Blockers.Count: 0 } && runtime.Coordinator.State.Profile?.Created == true
            && runtime.Coordinator.CanDisplayCreationFinalizationReceipt(applied.Value!)
            && runtime.Coordinator.IsCreationFinalizationReceiptCurrent(applied.Value!),
            "Confirmed Complete proposal did not atomically save and reopen Career: " + applyDiagnostic);
        Require(readsAtSave >= 0 && Volatile.Read(ref rosterReads) == readsAtSave + 1,
            "The confirmed Career save must refresh the roster exactly once during reopen.");
        var receipt = applied.Value!;
        Require(receipt.PreviousContentRevision == projection.Binding.ContentRevision
            && receipt.ContentRevision == projection.Binding.ContentRevision + 1
            && receipt.SavedRevision == receipt.ContentRevision
            && receipt.RawCharacterXmlDigest == projection.ExpectedResultRawCharacterXmlDigest,
            "Career Apply did not save the exact reviewed equipment in one revision: " + applyDiagnostic);
        Require(peer.OpenCalls == 1 && peer.RoundCalls == 2 && peer.Reviews == 0 && peer.QualityConfirmCalls == 1
            && phases.Contains(CharacterCreationCampaignPhase.Review)
            && phases.Contains(CharacterCreationCampaignPhase.Apply) && runtime.CompletionCustody.ReadActiveRounds().Length == 0,
            "Career Apply bypassed fresh phases, replayed requests, or retained settled custody: " + applyDiagnostic);
        // The confirmation should already describe the final bytes, even though
        // the page was still showing the pre-reload runner. Assert outside the
        // callback because the coordinator isolates presentation failures.
        string record = files.Keys.Single(path =>
        {
            string[] parts = path.Split(Path.DirectorySeparatorChar);
            return parts.Length == 4 && parts[0] == "owners" && parts[2] == "workspaces"
                && parts[3] == runtime.Id.Value + ".json";
        });
        Require(saveNotices == 1 && stillInCreation && confirmedFiles is not null
            && confirmedFiles.TryGetValue(record, out var savedHash)
            && files.TryGetValue(record, out var previousHash) && savedHash != previousHash,
            "Expected one confirmed workspace replacement before Career reopened.");
        Require(savedRound is not null && runtime.CompletionCustody.ReadRounds().Single(round =>
                round.Original.OpenId == savedRound.OpenId).Retirement == new CompletionRoundRetirement(
                    CompletionRoundDisposition.AppliedCareer, savedRound.Version, savedRound.NextRound,
                    savedRound.ResponseDigest, savedRound.ObservedOwnerDigest),
            "The confirmed Career save and reopened runner did not settle the same paid round.");
        AssertCompletionFilesUnchanged(runtime, confirmedFiles!);
        var savedFiles = CompletionFiles(runtime);
        var resolver = runtime.Services.GetRequiredService<ICharacterSourceDataResolver>();
        var saved = runtime.Services.GetRequiredService<IWorkspaceStore>().Get(owner.Owner, runtime.Id);
        Require(saved.Success && saved.Value is not null, "Saved equipped Career character could not be read back.");
        VerifySavedEquipment8552(saved.Value!, resolver, receipt.RawCharacterXmlDigest);
        Phase("cold-reopen", "start");
        // A new store must reopen the installation's existing no-backup custody.
        // Using the default root here would provision a second identity during this read.
        var coldStore = FileWorkspaceStore.CreateWithRetainedRuleSources(runtime.StateDirectory,
            runtime.Services.GetRequiredService<ICharacterFileQueries>(),
            new FileWorkspaceStore.OriginTrustDomain(Path.Combine(
                runtime.StateDirectory, "app-no-backup", "workspace-origin-custody")));
        AssertCompletionFilesUnchanged(runtime, savedFiles);
        var cold = coldStore.Get(owner.Owner, runtime.Id);
        Require(cold.Success && cold.Value is not null && runtime.Services.GetRequiredService<ICharacterFileQueries>()
            .ParseSummary(new(cold.Value!.Document.Content)).Created, "Cold stored character lost Career state.");
        VerifySavedEquipment8552(cold.Value!, resolver, receipt.RawCharacterXmlDigest);
        Require(cold.Value!.ContentRevision == receipt.ContentRevision && cold.Value.SavedRevision == receipt.SavedRevision,
            "Cold equipment reopen lost the exact committed revision.");
        AssertCompletionFilesUnchanged(runtime, savedFiles);
        Phase("cold-reopen", "verified");
        Console.WriteLine("PASS equipped Quality confirmation, current draft cash without fallback, fresh Career review, confirmed atomic save and exact live/cold weapon, armor and ammunition custody");
    }

    private static string CompletionQualityResult8539(string outcome, IReadOnlyList<string> blockers)
    {
        // Exact codes only. Unknown codes (including exception/provider text)
        // are counted, never printed. Do not broaden this to prefix matching.
        static string Blocker(string code) => code switch
        {
            CharacterCreationCampaignExecutionContext.Blocker => "campaign-authority-unavailable",
            CharacterCreationCompleteAssessment.FixedAuthorityUnavailable => "fixed-authority-unavailable",
            CharacterCreationCompleteAssessment.Invalid => "assessment-invalid",
            CharacterCreationCompletionReviewSchemas.AuthorityUnavailable => "review-authority-unavailable",
            CharacterCreationCompletionReviewSchemas.SnapshotConflict => "snapshot-conflict",
            CharacterCreationCompletionReviewSchemas.RequestInvalid => "review-request-invalid",
            CharacterCreationSourcebookSelectionAuthority.Unavailable => "sourcebook-unavailable",
            CharacterCreationSourcebookSelectionAuthority.Invalid => "sourcebook-invalid",
            CharacterCreationAttributesBlockers.PersistenceAuthorityRequired => "persistence-authority-required",
            CharacterCreationFinalizationBlockers.WorkspaceUnavailable => "workspace-unavailable",
            CharacterCreationFinalizationBlockers.CharacterAlreadyCreated => "character-already-created",
            CharacterCreationFinalizationBlockers.DraftAuthorityInvalid => "draft-authority-invalid",
            CharacterCreationFinalizationBlockers.GlobalKarmaExceeded => "global-karma-exceeded",
            CharacterCreationFinalizationBlockers.StartingCashChoiceInvalid => "starting-cash-choice-invalid",
            CharacterCreationFinalizationBlockers.StaleWorkspaceRevision => "stale-workspace-revision",
            CharacterCreationFinalizationBlockers.ExplicitConfirmationRequired => "explicit-confirmation-required",
            CharacterCreationFinalizationBlockers.IdempotencyKeyInvalid => "idempotency-key-invalid",
            CharacterCreationFinalizationBlockers.IdempotencyConflict => "idempotency-conflict",
            CharacterCreationFinalizationBlockers.PostCommitReopenRequired => "post-commit-reopen-required",
            "completion.android.original-recovery-required" => "recovery-required",
            "completion.android.canceled-local" => "canceled-local",
            "completion.android.selection-unavailable" => "selection-unavailable",
            "completion.android.storage-unavailable" => "storage-unavailable",
            "completion.android.intent-binding-unavailable" => "intent-binding-unavailable",
            "completion.ooda.stale" => "stale",
            "completion.ooda.rule-source-execution-unavailable" => "rule-source-execution-unavailable",
            "completion.ooda.coverage.weapons.no-evaluated-line" => "weapon-coverage-unavailable",
            "completion.ooda.coverage.armor.no-evaluated-line" => "armor-coverage-unavailable",
            "completion.ooda.coverage.ammunition.core-coverage-unavailable" => "ammunition-coverage-unavailable",
            "creation-completion-apply-outcome-unknown" => "apply-outcome-unknown",
            _ => "other"
        };
        return JsonSerializer.Serialize(new
        {
            outcome = outcome switch
            {
                CharacterCreationFoundationOutcomes.Success => "success",
                CharacterCreationFoundationOutcomes.Blocked => "blocked",
                CharacterCreationFoundationOutcomes.Invalid => "invalid",
                "outcome-unknown" => "outcome-unknown",
                _ => "other"
            },
            blockers = blockers.Select(Blocker).Distinct().ToArray(),
            unknown_blockers = blockers.Count(code => Blocker(code) == "other")
        });
    }

    internal static async Task RunCompletionQualitySynchronizedColdAsync(string contentRoot)
    {
        Console.WriteLine("START cold native Quality recovery from synchronized rules (synthetic peer/advice)");
        string directory = Directory.CreateTempSubdirectory("chummer-quality-source-cold-").FullName;
        ContinuationAccountFixture? accountFixture = null;
        using var fixture = new ContinuationAccountFixture(() =>
            new AndroidNativeCampaignHttpTransport(new Native1154SignedHandler(accountFixture!, (request, _) =>
            {
                Require(CompletionNativeCampaignProtocol.ValidResultRequest(request), "Unexpected cold recovery campaign protocol.");
                return Native564Json(Native551Response(request) with { Schema = CompletionNativeCampaignProtocol.ResultSchema });
            })), productionDeadlines: true);
        accountFixture = fixture;
        await fixture.LinkAsync("subject", "quality-synchronized-cold");
        void AssertReadOnlyContinuationTraffic()
        {
            Require(fixture.LastWrite is null && fixture.ContinuationRequests > 0
                && fixture.BusinessPaths.Count == fixture.ContinuationRequests
                && fixture.BusinessPaths.All(path => path == "/api/v2/install-linking/continuation/workspaces/list"),
                "Cold Quality journey wrote a continuation or used an unexpected continuation route.");
        }
        WorkspaceRuleEnvironmentClient? ruleEnvironments = null;
        NativeRewardRuntime CreateRuntime() => new(contentRoot, linkedOwners: fixture.Owner,
            accountService: fixture.Account, retainedStateDirectory: directory, retainedRuleSources: true,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true,
            ruleEnvironmentsFactory: services => ruleEnvironments = new WorkspaceRuleEnvironmentClient(
                services.GetRequiredService<IWorkspaceStore>(), services.GetRequiredService<IOwnerContextAccessor>(),
                services.GetRequiredService<ICharacterSourceDataResolver>(), services.GetRequiredService<ICharacterFileQueries>()));
        try
        {
            CharacterWorkspaceId workspace;
            CompletionRoundCustody retained;
            NativeCompletionQualitySnapshot original;
            JsonObject synchronizedRow, staleRow;
            NativeQualityPeerCounters peer;
            await using (var first = CreateRuntime())
            {
                var before = PrepareActualFinalizationReadyContext(first, stopBeforeAttributes: false);
                CloneFinalizationRecordFixture(first, fixture.Owner.Capture().Owner, before);
                await first.Shell.InitializeAsync(default);
                await first.Presenter.InitializeAsync(default);
                await first.Presenter.LoadAsync(first.Id, default);
                workspace = first.Id;
                var owner = fixture.Owner.Capture();
                using (var bundle = await ruleEnvironments!.ExportAsync(owner, workspace, default))
                {
                    JsonObject Row(WorkspaceRuleEnvironmentTransfer transfer)
                    {
                        var row = JsonSerializer.SerializeToNode(
                            WorkspaceRoamingRuleEnvironmentSnapshot.From(bundle.Continuation, transfer), RoundTestJson)!.AsObject();
                        row["remoteRevision"] = 1;
                        row["serverToken"] = new string('b', 64);
                        return row;
                    }
                    synchronizedRow = Row(bundle.Transfer);
                    staleRow = Row(bundle.Transfer with { Binding = bundle.Transfer.Binding with
                        { CurrentEnvironmentDigest = CharacterCreationFinalizationDigest.Compute("stale-cold-source") } });
                    fixture.ListRows = new JsonArray(synchronizedRow.DeepClone());
                    var selected = (await fixture.Transport.ListContinuationsAsync(owner)).Single();
                    Require(selected.Continuation is null && RunnerSessionCoordinator.CompletionSourceMatches(owner, selected, bundle),
                        "SETUP cold recovery requires a genuine synchronized pointer without an inline continuation.");
                }
                var loaded = await first.Coordinator.LoadCreationCompletionPolicyInputsAsync();
                Require(loaded.Value is { RuleSourceExecutionSchema: CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4,
                        SourcebookSelection: not null }, "SETUP cold retained inputs unavailable: " + string.Join(",", loaded.Blockers));
                var inputs = loaded.Value!;
                var intent = new CompletionAssistantIntent(owner, inputs.SnapshotDigest, CompletionAssistantRules.GeneralSurvivor,
                    new([], []), new()) { MaximumAdditionalPurchaseSpend = 0m, MaximumAdditionalPowerPointKarmaSpend = 0 };
                var files = CompletionFiles(first);
                peer = InstallNativeQualityPeer(fixture, first, inputs, suggestNewQuality: false);
                try
                {
                    var built = await first.Coordinator.BuildCreationCompletionAiProposalAsync(inputs, intent, true, () => true);
                    Require(built.Value is null && built.Blockers.Contains(RunnerSessionCoordinator.QualityReviewRequired),
                        "SETUP synchronized Quality handoff failed: " + string.Join(",", built.Blockers));
                }
                finally { first.Coordinator.ObserveNativeIntentRoundtrip1480 = null; }
                original = first.Coordinator.CreationCompletionQualitySnapshot()
                    ?? throw new InvalidOperationException("SETUP synchronized Quality editor unavailable.");
                retained = first.CompletionCustody.ReadActiveRounds().Single();
                Require(original is { PendingCommand: false, Status.Quote.CanConfirm: true }
                    && retained.Quality is { Confirmed: false, PendingCommand: null }
                    && peer.OpenCalls == 1 && peer.RoundCalls == 2 && peer.QualityReads == 1
                    && peer.Reviews == 0 && peer.QualityConfirmCalls == 0,
                    "SETUP synchronized recovery requires an unconfirmed, settled Quality suggestion.");
                AssertCompletionFilesUnchanged(first, files);
                AssertReadOnlyContinuationTraffic();
            }

            // The original coordinator is disposed. Only the synthetic peer's
            // already quoted response survives; recovery may only read status.
            var respond = fixture.CompletionResponse!;
            fixture.CompletionResponse = (path, body) =>
            {
                Require(path == RoundRoute + "/quality-status", "Cold Quality recovery must read only the current quote.");
                var request = body.Deserialize<CompletionRoundRequest>(RoundTestJson);
                var expected = retained.LastCommand with { Open = null, Round = null, ExpectedVersion = null, Quality = null };
                Require(request is not null && JsonSerializer.Serialize(request, RoundTestJson) == JsonSerializer.Serialize(expected, RoundTestJson),
                    "Cold Quality read changed the original identity or repeated a command.");
                return respond(path, body);
            };
            async Task InitializeColdRuntimeAsync(NativeRewardRuntime runtime)
            {
                runtime.Id = workspace;
                await runtime.Coordinator.InitializeAsync(default);
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await runtime.Shell.InitializeAsync(default);
                await runtime.Presenter.InitializeAsync(default);
                await runtime.Presenter.LoadAsync(workspace, default);
                var coldDisplay = runtime.Coordinator.State;
                Require(runtime.Coordinator.Account.IsLinked
                    && coldDisplay.DisplayOwnerContext == fixture.Owner.Capture()
                    && coldDisplay.Session.OwnerContext == coldDisplay.DisplayOwnerContext
                    && coldDisplay.WorkspaceId == workspace
                    && coldDisplay.Session.ActiveWorkspaceId == workspace
                    && coldDisplay.Profile?.Created == false
                    && RulesetDefaults.NormalizeOptional(coldDisplay.Rules?.GameEdition) == RulesetDefaults.Sr5,
                    "SETUP cold Quality recovery requires the linked owner and intended incomplete SR5 workspace.");
            }

            Dictionary<string, string> unchanged;
            string retainedDigest = CharacterCreationFinalizationDigest.Compute(retained);
            (int Completion, int Continuations, int Reads) beforeColdPage;
            await using (var cold = CreateRuntime())
            {
                await InitializeColdRuntimeAsync(cold);
                unchanged = CompletionFiles(cold);
                Require(cold.Coordinator.CreationCompletionQualitySnapshot() is null
                    && CharacterCreationFinalizationDigest.Compute(cold.CompletionCustody.ReadActiveRounds().Single()) == retainedDigest,
                    "Cold coordinator reused a live editor or lost the original custody.");

                void CheckColdRefusal(CharacterCreationFoundationResult<CompletionAssistantProposal> result,
                    string expected, int completed, int continued, int statusReads)
                {
                    Require(result.Value is null, "A stale synchronized record yielded a proposal.");
                    Require(cold.Coordinator.CreationCompletionQualitySnapshot() is null,
                        "A stale synchronized record restored the editor.");
                    Require(CharacterCreationFinalizationDigest.Compute(cold.CompletionCustody.ReadActiveRounds().Single()) == retainedDigest,
                        "Refusing a stale synchronized record changed custody.");
                    Require(result.Blockers.SequenceEqual([expected]),
                        $"Expected {expected} for the stale synchronized record, got {string.Join(",", result.Blockers)}. "
                        + $"Status calls {fixture.CompletionRequests - completed}, roster reads {fixture.ContinuationRequests - continued}.");
                    Require(fixture.CompletionRequests == completed + 1 && peer.QualityReads == statusReads,
                        $"Expected one status read, got {fixture.CompletionRequests - completed} requests and {peer.QualityReads} total reads.");
                    Require(fixture.ContinuationRequests == continued + 1,
                        $"Expected one synchronized roster read, got {fixture.ContinuationRequests - continued}.");
                }

                var staleIdentity = synchronizedRow.DeepClone().AsObject();
                staleIdentity["serverToken"] = new string('c', 64);
                fixture.ListRows = new JsonArray(staleIdentity);
                int calls = fixture.CompletionRequests;
                int continuationCalls = fixture.ContinuationRequests;
                var refused = await cold.Coordinator.RecoverCreationCompletionAiAsync(cancel: false);
                CheckColdRefusal(refused, "completion.android.selection-unavailable", calls, continuationCalls, 2);
                AssertCompletionFilesUnchanged(cold, unchanged);
                AssertReadOnlyContinuationTraffic();

                fixture.ListRows = new JsonArray(staleRow.DeepClone());
                var coldOwner = fixture.Owner.Capture();
                var stale = (await fixture.Transport.ListContinuationsAsync(coldOwner)).Single();
                using (var local = await ruleEnvironments!.ExportAsync(coldOwner, workspace, default))
                    Require(stale.Continuation is null && stale.RuleEnvironment is not null
                        && stale.RemoteRevision == retained.Original.Open!.Selection.RemoteRevision
                        && stale.ServerToken == retained.Original.Open.Selection.ServerToken
                        && local.Continuation.SnapshotDigest == retained.Original.Open.Selection.ContinuationDigest
                        && !RunnerSessionCoordinator.CompletionSourceMatches(coldOwner, stale, local),
                        "SETUP stale source must retain the original runner/roster identity and differ only in rules.");
                calls = fixture.CompletionRequests;
                continuationCalls = fixture.ContinuationRequests;
                refused = await cold.Coordinator.RecoverCreationCompletionAiAsync(cancel: false);
                CheckColdRefusal(refused, "completion.android.source-sync-required", calls, continuationCalls, 3);
                AssertCompletionFilesUnchanged(cold, unchanged);
                AssertReadOnlyContinuationTraffic();

                fixture.ListRows = new JsonArray(synchronizedRow.DeepClone());
                calls = fixture.CompletionRequests;
                continuationCalls = fixture.ContinuationRequests;
                var recovered = await cold.Coordinator.RecoverCreationCompletionAiAsync(cancel: false);
                var restored = cold.Coordinator.CreationCompletionQualitySnapshot();
                Require(recovered.Value is null && recovered.Blockers.SequenceEqual([RunnerSessionCoordinator.QualityReviewRequired])
                    && restored is { PendingCommand: false } && restored.Identity == original.Identity
                    && CharacterCreationFinalizationDigest.Compute(restored.Status) == CharacterCreationFinalizationDigest.Compute(original.Status)
                    && cold.Coordinator.IsCreationCompletionQualityCurrent(restored.Identity)
                    && !cold.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                    && cold.Coordinator.State.Profile?.Created == false
                    && CharacterCreationFinalizationDigest.Compute(cold.CompletionCustody.ReadActiveRounds().Single()) == retainedDigest
                    && fixture.CompletionRequests == calls + 1 && peer.QualityReads == 4
                    && fixture.ContinuationRequests == continuationCalls + 1
                    && peer.OpenCalls == 1 && peer.RoundCalls == 2 && peer.Reviews == 0 && peer.QualityConfirmCalls == 0,
                    "Cold synchronized pointer did not restore the exact unconfirmed Quality editor without mutation/replay: "
                        + string.Join(",", recovered.Blockers));
                AssertCompletionFilesUnchanged(cold, unchanged);
                AssertReadOnlyContinuationTraffic();
                beforeColdPage = (fixture.CompletionRequests, fixture.ContinuationRequests, peer.QualityReads);
            }

            // Preserve the successful recovery above, then discard its live editor
            // by reopening the same durable state through a fresh runtime.
            await using var coldPage = CreateRuntime();
            await InitializeColdRuntimeAsync(coldPage);
            Require(coldPage.Coordinator.CreationCompletionQualitySnapshot() is null
                && !coldPage.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                && CharacterCreationFinalizationDigest.Compute(coldPage.CompletionCustody.ReadActiveRounds().Single()) == retainedDigest
                && fixture.CompletionRequests == beforeColdPage.Completion
                && fixture.ContinuationRequests == beforeColdPage.Continuations
                && peer.QualityReads == beforeColdPage.Reads
                && peer.OpenCalls == 1 && peer.RoundCalls == 2 && peer.Reviews == 0 && peer.QualityConfirmCalls == 0,
                "SETUP cold Quality page must reopen unchanged custody without a live editor, requests or replay.");
            AssertCompletionFilesUnchanged(coldPage, unchanged);
            AssertReadOnlyContinuationTraffic();
            await AssertColdQualityRecoveryAfterHydrationAsync(coldPage, fixture, peer, original, retainedDigest);
            AssertCompletionFilesUnchanged(coldPage, unchanged);
            AssertReadOnlyContinuationTraffic();
            Console.WriteLine("PASS cold native Quality recovery from real synchronized rules without inline continuation; stale roster/source refused; exact editor/custody retained without dispatch, retry or character writes");
        }
        finally { Directory.Delete(directory, recursive: true); }
        await RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics: false, profileSources: false,
            equipped: true, recoverDuringDraftHydration: true);
    }

    private static async Task AssertRecoveredQualityDraftHydrationAsync(NativeRewardRuntime runtime,
        ContinuationAccountFixture fixture, NativeQualityPeerCounters peer, CompletionServiceProbe service,
        IssuedPageUiContext ui)
    {
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            var page = new CreationCompletionPage(runtime.Coordinator);
            T Field<T>(string name) => (T)typeof(CreationCompletionPage)
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            var respond = fixture.CompletionResponse!;
            try
            {
                var root = new ContentPage();
                var shell = new Shell();
                shell.Items.Add(new ShellContent { Content = root });
                window.Page = shell;
                await ui.DrainDispatchedAsyncVoidAsync();
                var section = shell.CurrentItem?.CurrentItem
                    ?? throw new InvalidOperationException("SETUP recovered Quality draft requires the actual Shell section.");
                Require(ReferenceEquals(Shell.Current?.CurrentPage, root)
                    && section.Navigation.NavigationStack.Count == 1 && section.Navigation.NavigationStack[0] is null,
                    "SETUP recovered Quality draft requires the managed Shell root sentinel.");
                long departedAppearance = IssuedPageField<long>(page, "_appearanceGeneration");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(async () =>
                    await PushCompletionProgressPageAsync(section, page, departedAppearance)));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(ReferenceEquals(Shell.Current, shell)
                    && ReferenceEquals(Shell.Current?.CurrentPage, page)
                    && ReferenceEquals(shell.CurrentItem?.CurrentItem, section)
                    && section.Navigation.NavigationStack.Count == 2 && section.Navigation.NavigationStack[0] is null
                    && ReferenceEquals(section.Navigation.NavigationStack.Last(), page)
                    && page.Navigation.NavigationStack.SequenceEqual(section.Navigation.NavigationStack),
                    "Recovered Quality draft requires the actual completion page at the top of the Shell stack.");
                Require(page.Suggestions.Observed is not null
                    && Field<CharacterCreationCompletionReviewInputs?>("_inputs") is null
                    && Field<string>("_archetypeId") == string.Empty
                    && page.LoadObservations.Count == 0
                    && Field<CompletionAssistantProposal?>("_proposal") is null
                    && !MinimalVisible(page).Any(row => row.AutomationId?.StartsWith("completion-quality-", StringComparison.Ordinal) == true),
                    "SETUP retained confirmed Quality must defer all preparation behind explicit original-request status.");
                Require(CompletionPageControl<Button>(page, "creation-completion-ai-status").IsEnabled,
                    "SETUP retained confirmed Quality must expose the actual status-only recovery control.");
                var retained = runtime.CompletionCustody.ReadActiveRounds().Single();
                string retainedDigest = CharacterCreationFinalizationDigest.Compute(retained);
                var confirmedCommand = CreationCompletionCustodyJournal.ConfirmedQualityCommand(retained)
                    ?? throw new InvalidOperationException("SETUP recovered draft requires its acknowledged Quality confirmation.");
                var roundStatus = retained.LastCommand with { Open = null, Round = null, ExpectedVersion = null, Quality = null };
                var confirmedStatus = confirmedCommand with { Open = null, Round = null, ExpectedVersion = null, Quality = null };
                var files = CompletionFiles(runtime);
                int calls = fixture.CompletionRequests, reads = peer.QualityReads;
                int confirmedReads = peer.ConfirmedQualityReads;
                int preparations = service.CampaignDraftPreparations, reviews = service.DraftReviewCalls;
                int hydrations = 0;
                int statusReads = 0, requestsAtHydration = -1;
                bool hydratedSameRunner = false;
                CompletionAssistantProposal? assignedProposal = null;
                CharacterCreationCompletionReviewInputs? adoptedInputs = null;
                fixture.CompletionResponse = (path, body) =>
                {
                    Require(path == RoundRoute + "/quality-status",
                        "Recovered draft hydration may only read the original Quality status, never submit again.");
                    var command = body.Deserialize<CompletionRoundRequest>(RoundTestJson);
                    // Recover the original round, reconcile its confirmed selection,
                    // then admit that same confirmed command for the native draft phase.
                    int read = Interlocked.Increment(ref statusReads);
                    var expected = read == 1 ? roundStatus : confirmedStatus;
                    Require(read <= 3 && command is not null
                        && JsonSerializer.Serialize(command, RoundTestJson) == JsonSerializer.Serialize(expected, RoundTestJson),
                        "Recovered draft hydration changed the original request identity or replayed a command.");
                    return respond(path, body);
                };
                service.BeforeCampaignDraftReview = () =>
                {
                    // This real service callback runs inside ReviewCreationCompletionDraftAsync,
                    // after AdoptQualityProposalAsync assigns _proposal and before its await returns.
                    service.BeforeCampaignDraftReview = null;
                    assignedProposal = Field<CompletionAssistantProposal?>("_proposal");
                    adoptedInputs = Field<CharacterCreationCompletionReviewInputs?>("_inputs");
                    Require(++hydrations == 1 && page.Suggestions.Recovering
                        && assignedProposal is not null && adoptedInputs is not null
                        && runtime.Coordinator.IsCreationCompletionProposalCurrent(assignedProposal)
                        && runtime.Coordinator.IsCreationCompletionInputsCurrent(adoptedInputs)
                        && Field<object?>("_draftReview") is null,
                        "SETUP hydration must occur after recovered proposal assignment during its first draft review.");
                    Require(Field<string>("_archetypeId") == assignedProposal!.Intent.ArchetypeId,
                        "Recovered Quality must restore its original archetype before draft review; an empty style forces the player to discard the proposal by correcting it.");
                    requestsAtHydration = fixture.CompletionRequests;
                    var display = runtime.Coordinator.State;
                    // Draft work is off the UI context; complete the actual reload here,
                    // without a timer or a race against the page's await continuation.
                    runtime.Presenter.LoadAsync(runtime.Id, default).GetAwaiter().GetResult();
                    var hydrated = runtime.Coordinator.State;
                    hydratedSameRunner = !ReferenceEquals(display.Profile, hydrated.Profile)
                        && !ReferenceEquals(display.Session, hydrated.Session)
                        && !hydrated.IsBusy && hydrated.Error is null
                        && display.DisplayOwnerContext == fixture.Owner.Capture()
                        && hydrated.DisplayOwnerContext == display.DisplayOwnerContext
                        && hydrated.Session.OwnerContext == display.Session.OwnerContext
                        && hydrated.WorkspaceId == display.WorkspaceId && hydrated.WorkspaceId == runtime.Id
                        && hydrated.Session.ActiveWorkspaceId == display.Session.ActiveWorkspaceId
                        && hydrated.Session.ActiveWorkspaceId == runtime.Id
                        && hydrated.ContentRevision == display.ContentRevision && hydrated.SavedRevision == display.SavedRevision
                        && SameCompletionDisplayRecord(hydrated, display)
                        && !runtime.Coordinator.IsCreationCompletionInputsCurrent(adoptedInputs!)
                        && !runtime.Coordinator.IsCreationCompletionProposalCurrent(assignedProposal!);
                    Require(hydratedSameRunner,
                        "SETUP same-runner hydration must invalidate the assigned proposal through its profile-bound inputs.");
                };
                var checkOriginal = CompletionPageControl<Button>(page, "creation-completion-ai-status");
                Require(checkOriginal.IsEnabled, "SETUP confirmed Quality must expose explicit original-request recovery.");
                await ClickCompletionControlAsync(ui, checkOriginal);
                await ui.DrainDispatchedAsyncVoidAsync();

                Require(hydrations == 1 && hydratedSameRunner && assignedProposal is not null && adoptedInputs is not null
                    && !runtime.Coordinator.IsCreationCompletionInputsCurrent(adoptedInputs)
                    && !runtime.Coordinator.IsCreationCompletionProposalCurrent(assignedProposal)
                    && service.CampaignDraftPreparations == preparations + 1 && service.DraftReviewCalls == reviews,
                    "Recovered draft review did not return across the deterministic hydration boundary.");
                Require(CompletionPageControl<Button>(page, "creation-completion-ai-status").IsEnabled,
                    "Hydration during recovered draft review stranded explicit original-request recovery behind a stale proposal.");
                Require(!MinimalVisible(page).Any(row => row.AutomationId is "creation-completion-ai-request"
                        or "creation-completion-preview" or "creation-completion-review"
                        or "creation-completion-apply" or "creation-completion-apply-draft" or "completion-quality-confirm")
                    && Field<object?>("_draftReview") is null && Field<object?>("_review") is null
                    && !Field<bool>("_applyStarted") && service.DraftApplyCalls == 0 && service.CampaignApplyPreparations == 0
                    && !runtime.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                    && runtime.Coordinator.State.Profile?.Created == false,
                    "Invalidated recovered proposal exposed a new request or unsafe Apply.");
                Require(statusReads == 3 && requestsAtHydration == calls + 3
                    && fixture.CompletionRequests == requestsAtHydration && peer.QualityReads == reads + 3
                    && peer.ConfirmedQualityReads == confirmedReads + 3
                    && peer.OpenCalls == 1 && peer.RoundCalls == 2 && peer.Reviews == 0 && peer.QualityConfirmCalls == 1
                    && CharacterCreationFinalizationDigest.Compute(runtime.CompletionCustody.ReadActiveRounds().Single()) == retainedDigest
                    && fixture.LastWrite is null,
                    "Recovered draft hydration repeated Open/submit, changed confirmed custody or wrote a continuation.");
                AssertCompletionFilesUnchanged(runtime, files);
                Console.WriteLine("PASS recovered Quality proposal invalidated during draft review keeps explicit original recovery without replay or unsafe Apply");
            }
            finally
            {
                service.BeforeCampaignDraftReview = null;
                fixture.CompletionResponse = respond;
                try
                {
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                finally { app.CloseWindow(window); Application.Current = previousApp!; }
            }
        });
    }

    private static async Task AssertColdQualityRecoveryAfterHydrationAsync(NativeRewardRuntime runtime,
        ContinuationAccountFixture fixture, NativeQualityPeerCounters peer, NativeCompletionQualitySnapshot original,
        string retainedDigest)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            var page = new CreationCompletionPage(runtime.Coordinator);
            T Field<T>(string name) => (T)typeof(CreationCompletionPage)
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            async Task StageAsync(string stage, Func<Task> action)
            {
                var step = System.Diagnostics.Stopwatch.StartNew();
                void Observe(string state)
                {
                    // Fixed labels, counts and lifecycle flags only. Read existing page
                    // observations on its UI pump; never dump inputs, identities or errors.
                    var load = page.LoadObservations.LastOrDefault();
                    Console.WriteLine("INFO cold-quality-page " + JsonSerializer.Serialize(new
                    {
                        stage, state, elapsed_ms = clock.ElapsedMilliseconds, step_ms = step.ElapsedMilliseconds,
                        appearance = IssuedPageField<long>(page, "_appearanceGeneration"),
                        async_void_starts = ui.AsyncVoidStarts,
                        on_ui_pump = ReferenceEquals(SynchronizationContext.Current, ui),
                        appearance_active = IssuedPageField<int>(page, "_appearanceRefreshActive") != 0,
                        current_page = ReferenceEquals(Shell.Current?.CurrentPage, page),
                        navigation_top_page = ReferenceEquals(page.Navigation.NavigationStack.LastOrDefault(), page),
                        navigation_completed = Field<TaskCompletionSource<bool>?>("_appearanceNavigation")?.Task.IsCompleted == true,
                        custody_checked = page.Suggestions.Observed is not null,
                        custody_available = page.Suggestions.HasOriginal,
                        inputs_present = Field<CharacterCreationCompletionReviewInputs?>("_inputs") is not null,
                        load_observations = page.LoadObservations.Count,
                        load_stage = load?.Stage switch
                        {
                            null => "none",
                            "completion-inputs" or "completion-inputs-retry" or "prerequisite-fallback"
                                or "archetype" or "finalization-cash" or "choices-ready" => load!.Stage,
                            _ => "other"
                        },
                        load_returned = load?.Outcome is not null,
                        load_failed = load?.ExceptionType is not null,
                        http_response_hook = fixture.BeforeHttpResponse is not null,
                        completion_requests = fixture.CompletionRequests,
                        continuation_requests = fixture.ContinuationRequests,
                        quality_reads = peer.QualityReads
                    }));
                }
                Observe("start");
                try
                {
                    var callback = action();
                    Observe("callback-returned");
                    await callback;
                    Observe("joined");
                }
                catch (IssuedPageUnjoinedException) { Observe("unjoined"); throw; }
                catch { Observe("failed"); throw; }
            }
            bool CurrentInput() => (bool)typeof(CreationCompletionPage)
                .GetMethod("CurrentInput", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, [IssuedPageField<long>(page, "_appearanceGeneration"), Field<long>("_inputVersion")])!;
            void RequireNoNewRequestOrApply()
            {
                var visible = MinimalVisible(page);
                Require(!visible.Any(row => row.AutomationId is "creation-completion-ai-request"),
                    "Retained Quality recovery exposed a new suggestion request.");
                Require(!visible.Any(row => row.AutomationId is "creation-completion-preview"),
                    "Retained Quality recovery exposed a proposal preview.");
                Require(!visible.Any(row => row.AutomationId is "creation-completion-review"),
                    "Retained Quality recovery exposed a proposal review.");
                Require(!visible.Any(row => row.AutomationId is "creation-completion-apply"),
                    "Retained Quality recovery exposed incomplete-character Apply.");
                Require(!visible.Any(row => row.AutomationId is "creation-completion-apply-draft"),
                    "Retained Quality recovery exposed draft Apply.");
                Require(Field<CompletionAssistantProposal?>("_proposal") is null,
                    "Retained Quality recovery retained an unexpected proposal.");
                Require(Field<object?>("_draftReview") is null,
                    "Retained Quality recovery retained an unexpected draft review.");
                Require(Field<object?>("_review") is null,
                    "Retained Quality recovery retained an unexpected final review.");
                Require(!Field<bool>("_applyStarted"), "Retained Quality recovery started Apply.");
                Require(!runtime.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                    "Retained Quality recovery armed pending character completion.");
                Require(runtime.Coordinator.State.Profile?.Created == false,
                    "Retained Quality recovery lost the incomplete character profile.");
            }
            void RequireRetainedCustody(string phase)
            {
                var rounds = runtime.CompletionCustody.ReadActiveRounds().ToArray();
                Require(rounds.Length == 1, phase + " must retain exactly one original custody round.");
                Require(CharacterCreationFinalizationDigest.Compute(rounds[0]) == retainedDigest,
                    phase + " changed the original retained custody.");
            }
            try
            {
                var files = CompletionFiles(runtime);
                int calls = fixture.CompletionRequests, continuations = fixture.ContinuationRequests;
                int reads = peer.QualityReads;
                var root = new ContentPage();
                var shell = new Shell();
                shell.Items.Add(new ShellContent { Content = root });
                await StageAsync("shell-mount", () =>
                {
                    window.Page = shell;
                    return Task.CompletedTask;
                });
                await StageAsync("shell-mount-drain", ui.DrainDispatchedAsyncVoidAsync);
                var section = shell.CurrentItem?.CurrentItem
                    ?? throw new InvalidOperationException("SETUP cold Quality recovery requires the actual Shell section.");
                Require(ReferenceEquals(Shell.Current?.CurrentPage, root),
                    "SETUP cold Quality recovery requires the managed Shell root as the current page.");
                Require(section.Navigation.NavigationStack.Count == 1,
                    "SETUP cold Quality recovery requires a single Shell root stack entry.");
                Require(section.Navigation.NavigationStack[0] is null,
                    "SETUP cold Quality recovery requires the managed Shell root sentinel.");
                // A ShellContent root has a null stack sentinel. Push the real
                // completion page so its current-input guard sees the actual top.
                long departedAppearance = IssuedPageField<long>(page, "_appearanceGeneration");
                await StageAsync("appearance", () =>
                    JoinIssuedPageAsync(ui.BeginAsyncVoid(async () =>
                        await PushCompletionProgressPageAsync(section, page, departedAppearance))));
                await StageAsync("appearance-drain", ui.DrainDispatchedAsyncVoidAsync);
                void RequireActualTopPage()
                {
                    Require(ReferenceEquals(Shell.Current, shell),
                        "Cold Quality recovery lost the managed Shell.");
                    Require(ReferenceEquals(Shell.Current?.CurrentPage, page),
                        "Cold Quality recovery requires the completion page as the current Shell page.");
                    Require(ReferenceEquals(shell.CurrentItem?.CurrentItem, section),
                        "Cold Quality recovery changed the actual Shell section.");
                    Require(section.Navigation.NavigationStack.Count == 2,
                        "Cold Quality recovery requires the root and completion page stack entries.");
                    Require(section.Navigation.NavigationStack[0] is null,
                        "Cold Quality recovery lost the Shell root stack sentinel.");
                    Require(ReferenceEquals(section.Navigation.NavigationStack.Last(), page),
                        "Cold Quality recovery requires the completion page at the top of the Shell stack.");
                    Require(page.Navigation.NavigationStack.SequenceEqual(section.Navigation.NavigationStack),
                        "Cold Quality recovery requires matching page and Shell navigation stacks.");
                }
                RequireActualTopPage();
                Require(page.Suggestions.Observed is not null, "Cold retained Quality did not check recovery custody.");
                Require(page.Suggestions.HasOriginal, "Cold retained Quality did not expose retained recovery custody.");
                Require(runtime.Coordinator.CreationCompletionQualitySnapshot() is null,
                    "Cold retained Quality restored a live Quality snapshot before explicit recovery.");
                Require(Field<CharacterCreationCompletionReviewInputs?>("_inputs") is null,
                    "Cold retained Quality acquired speculative page inputs.");
                Require(!CurrentInput(), "Cold retained Quality granted input authority before explicit recovery.");
                Require(page.LoadObservations.Count == 0, "Cold retained Quality eagerly loaded completion inputs.");
                Require(!MinimalVisible(page).Any(row => row.AutomationId?.StartsWith("completion-quality-", StringComparison.Ordinal) == true),
                    "Cold retained Quality exposed Quality editor controls before explicit recovery.");
                Require(fixture.CompletionRequests == calls, "Cold retained Quality eagerly sent a completion request.");
                Require(fixture.ContinuationRequests == continuations, "Cold retained Quality eagerly read the continuation roster.");
                Require(peer.QualityReads == reads, "Cold retained Quality eagerly read the Quality quote.");
                Require(fixture.LastWrite is null, "Cold retained Quality wrote a continuation before explicit recovery.");
                RequireRetainedCustody("Cold retained Quality");
                AssertCompletionFilesUnchanged(runtime, files);
                RequireNoNewRequestOrApply();
                var initialStatus = CompletionPageControl<Button>(page, "creation-completion-ai-status");
                Require(initialStatus.IsEnabled, "Cold retained Quality lost its explicit original-request status control.");
                // Acquire inputs only through explicit recovery, then retain that
                // authority to prove that same-runner hydration invalidates it.
                await StageAsync("initial-original-status-recovery-click", () => ClickCompletionControlAsync(ui, initialStatus));
                await StageAsync("initial-original-status-recovery-drain", ui.DrainDispatchedAsyncVoidAsync);
                var inputs = Field<CharacterCreationCompletionReviewInputs?>("_inputs");
                var initialQuality = runtime.Coordinator.CreationCompletionQualitySnapshot();
                Require(inputs is not null, "Explicit cold recovery did not acquire page inputs.");
                Require(runtime.Coordinator.IsCreationCompletionInputsCurrent(inputs!),
                    "Explicit cold recovery acquired stale coordinator inputs.");
                Require(CurrentInput(), "Explicit cold recovery did not grant current page input authority.");
                Require(initialQuality is not null, "Explicit cold recovery did not restore a Quality snapshot.");
                Require(initialQuality is { PendingCommand: false }, "Explicit cold recovery restored a pending Quality command.");
                Require(initialQuality!.Identity == original.Identity, "Explicit cold recovery changed the original Quality identity.");
                Require(runtime.Coordinator.IsCreationCompletionQualityCurrent(initialQuality!.Identity),
                    "Explicit cold recovery restored a stale Quality identity.");
                Require(CharacterCreationFinalizationDigest.Compute(initialQuality!.Status) == CharacterCreationFinalizationDigest.Compute(original.Status),
                    "Explicit cold recovery changed the original Quality quote.");
                RequireRetainedCustody("Explicit cold recovery");
                Require(fixture.CompletionRequests == calls + 1,
                    "Explicit cold recovery must send exactly one original-request status call.");
                Require(peer.QualityReads == reads + 1, "Explicit cold recovery must read the original Quality quote exactly once.");
                Require(fixture.ContinuationRequests == continuations + 1,
                    "Explicit cold recovery must read the continuation roster exactly once.");
                Require(peer.OpenCalls == 1, "Explicit cold recovery changed the original Open call count.");
                Require(peer.RoundCalls == 2, "Explicit cold recovery changed the original round command count.");
                Require(peer.Reviews == 0, "Explicit cold recovery submitted a new review.");
                Require(peer.QualityConfirmCalls == 0, "Explicit cold recovery confirmed Quality.");
                Require(fixture.LastWrite is null, "Explicit cold recovery wrote a continuation.");
                var initialConfirm = CompletionPageControl<Button>(page, "completion-quality-confirm");
                Require(initialConfirm.IsEnabled,
                    "Explicit cold recovery exposed Quality choices without a current Confirm input guard.");
                RequireNoNewRequestOrApply();
                var display = runtime.Coordinator.State;
                calls = fixture.CompletionRequests;
                continuations = fixture.ContinuationRequests;
                reads = peer.QualityReads;

                // Reload the actual same saved runner: the profile is reprojected
                // and the session object is renewed, without an owner/workspace switch.
                await StageAsync("profile-hydration", () => runtime.Presenter.LoadAsync(runtime.Id, default));
                await StageAsync("profile-hydration-drain", ui.DrainDispatchedAsyncVoidAsync);
                var hydrated = runtime.Coordinator.State;
                Require(!ReferenceEquals(display.Profile, hydrated.Profile),
                    "SETUP same-runner hydration did not reproject the profile.");
                Require(!ReferenceEquals(display.Session, hydrated.Session),
                    "SETUP same-runner hydration did not renew the session.");
                Require(display.DisplayOwnerContext == fixture.Owner.Capture(),
                    "SETUP same-runner hydration lost the original linked owner.");
                Require(hydrated.DisplayOwnerContext == display.DisplayOwnerContext,
                    "SETUP same-runner hydration changed the display owner.");
                Require(hydrated.Session.OwnerContext == display.Session.OwnerContext,
                    "SETUP same-runner hydration changed the session owner.");
                Require(hydrated.WorkspaceId == display.WorkspaceId,
                    "SETUP same-runner hydration changed the displayed workspace.");
                Require(hydrated.WorkspaceId == runtime.Id,
                    "SETUP same-runner hydration selected an unexpected workspace.");
                Require(hydrated.Session.ActiveWorkspaceId == display.Session.ActiveWorkspaceId,
                    "SETUP same-runner hydration changed the active session workspace.");
                Require(hydrated.Session.ActiveWorkspaceId == runtime.Id,
                    "SETUP same-runner hydration activated an unexpected session workspace.");
                Require(hydrated.ContentRevision == display.ContentRevision,
                    "SETUP same-runner hydration changed the content revision.");
                Require(hydrated.SavedRevision == display.SavedRevision,
                    "SETUP same-runner hydration changed the saved revision.");
                Require(SameCompletionDisplayRecord(hydrated, display),
                    "SETUP same-runner hydration changed the character record.");
                Require(ReferenceEquals(inputs, Field<CharacterCreationCompletionReviewInputs?>("_inputs")),
                    "SETUP same-runner hydration replaced the original page inputs.");
                Require(!runtime.Coordinator.IsCreationCompletionInputsCurrent(inputs!),
                    "SETUP same-runner hydration retained stale coordinator input authority.");
                Require(!CurrentInput(), "SETUP same-runner hydration retained stale page input authority.");
                RequireNoNewRequestOrApply();
                // Retain the real rendered Confirm control to exercise a queued
                // callback even if hydration has already replaced its UI.
                await StageAsync("stale-confirm-click", () => ClickCompletionControlAsync(ui, initialConfirm));
                await StageAsync("stale-confirm-drain", ui.DrainDispatchedAsyncVoidAsync);
                var afterStaleConfirm = runtime.Coordinator.State;
                Require(!CurrentInput(), "Stale Confirm regained page input authority.");
                Require(ReferenceEquals(inputs, Field<CharacterCreationCompletionReviewInputs?>("_inputs")),
                    "Stale Confirm replaced the original page inputs.");
                Require(page.Suggestions.Observed is not null, "Stale Confirm lost the recovery custody check.");
                Require(page.Suggestions.HasOriginal, "Stale Confirm lost original-request recovery availability.");
                Require(fixture.CompletionRequests == calls, "Stale Confirm sent a completion request.");
                Require(fixture.ContinuationRequests == continuations, "Stale Confirm read the continuation roster.");
                Require(peer.QualityReads == reads, "Stale Confirm read the Quality quote.");
                Require(peer.OpenCalls == 1, "Stale Confirm changed the original Open call count.");
                Require(peer.RoundCalls == 2, "Stale Confirm changed the original round command count.");
                Require(peer.Reviews == 0, "Stale Confirm submitted a new review.");
                Require(peer.QualityConfirmCalls == 0, "Stale Confirm confirmed Quality.");
                Require(fixture.LastWrite is null, "Stale Confirm wrote a continuation.");
                RequireRetainedCustody("Stale Confirm");
                Require(ReferenceEquals(afterStaleConfirm.Profile, hydrated.Profile),
                    "Stale Confirm replaced the hydrated profile.");
                Require(ReferenceEquals(afterStaleConfirm.Session, hydrated.Session),
                    "Stale Confirm replaced the hydrated session.");
                Require(afterStaleConfirm.ContentRevision == hydrated.ContentRevision,
                    "Stale Confirm changed the content revision.");
                Require(afterStaleConfirm.SavedRevision == hydrated.SavedRevision,
                    "Stale Confirm changed the saved revision.");
                Require(SameCompletionDisplayRecord(afterStaleConfirm, hydrated),
                    "Stale Confirm changed the hydrated character record.");
                AssertCompletionFilesUnchanged(runtime, files);
                RequireNoNewRequestOrApply();
                RequireActualTopPage();
                var checkOriginal = MinimalVisible(page).OfType<Button>().Single(row =>
                    row.AutomationId is "creation-completion-ai-status" or "completion-quality-status");
                Require(checkOriginal.IsEnabled, "Same-runner session renewal stranded explicit original-request recovery.");
                await StageAsync("original-status-recovery-click", () => ClickCompletionControlAsync(ui, checkOriginal));
                await StageAsync("original-status-recovery-drain", ui.DrainDispatchedAsyncVoidAsync);

                var refreshed = Field<CharacterCreationCompletionReviewInputs?>("_inputs");
                var restored = runtime.Coordinator.CreationCompletionQualitySnapshot();
                Require(refreshed is not null, "Profile-only recovery did not acquire page inputs.");
                Require(!ReferenceEquals(inputs, refreshed), "Profile-only recovery reused the original stale page inputs.");
                Require(runtime.Coordinator.IsCreationCompletionInputsCurrent(refreshed!),
                    "Profile-only recovery acquired stale coordinator inputs.");
                Require(CurrentInput(), "Profile-only recovery did not grant current page input authority.");
                Require(!runtime.Coordinator.IsCreationCompletionInputsCurrent(inputs!),
                    "Profile-only recovery reauthorized the original stale inputs.");
                Require(restored is not null, "Profile-only recovery did not restore a Quality snapshot.");
                Require(restored is { PendingCommand: false }, "Profile-only recovery restored a pending Quality command.");
                Require(restored!.Identity == original.Identity, "Profile-only recovery changed the original Quality identity.");
                Require(runtime.Coordinator.IsCreationCompletionQualityCurrent(restored!.Identity),
                    "Profile-only recovery restored a stale Quality identity.");
                Require(CharacterCreationFinalizationDigest.Compute(restored!.Status) == CharacterCreationFinalizationDigest.Compute(original.Status),
                    "Profile-only recovery changed the original Quality quote.");
                RequireRetainedCustody("Profile-only recovery");
                Require(fixture.CompletionRequests == calls + 1,
                    "Profile-only recovery must send exactly one original-request status call.");
                Require(peer.QualityReads == reads + 1, "Profile-only recovery must read the original Quality quote exactly once.");
                Require(fixture.ContinuationRequests == continuations + 1,
                    "Profile-only recovery must read the continuation roster exactly once.");
                Require(peer.OpenCalls == 1, "Profile-only recovery changed the original Open call count.");
                Require(peer.RoundCalls == 2, "Profile-only recovery changed the original round command count.");
                Require(peer.Reviews == 0, "Profile-only recovery submitted a new review.");
                Require(peer.QualityConfirmCalls == 0, "Profile-only recovery confirmed Quality.");
                Require(fixture.LastWrite is null, "Profile-only recovery wrote a continuation.");
                // This unarmed fixture must still refuse final Apply while the
                // freshly recovered Quality choices regain a current Confirm guard.
                Require(CompletionPageControl<Button>(page, "completion-quality-confirm").IsEnabled,
                    "Recovered original Quality choices lost their Confirm action after profile hydration.");
                RequireNoNewRequestOrApply();
                AssertCompletionFilesUnchanged(runtime, files);
                Console.WriteLine("PASS cold Quality page recovery after same-runner profile hydration renews inputs and Confirm guard without new Open/provider work or Apply");
            }
            finally
            {
                try
                {
                    await StageAsync("disappearance-drain", async () =>
                    {
                        IssuedPageLifecycle(page, "OnDisappearing");
                        await ui.DrainDispatchedAsyncVoidAsync();
                    });
                }
                finally
                {
                    app.CloseWindow(window);
                    Application.Current = previousApp!;
                }
            }
        });
    }

    private sealed class NativeQualityPeerCounters
    {
        internal int OpenCalls, RoundCalls, QualityReads, Reviews, QualityConfirmCalls, ConfirmedQualityReads;
        internal IReadOnlyList<string> ConfirmedQualityOptionIds = [];
    }

    // Linked hosted-path simulation / simulated-only 1min.ai preview. These fixture
    // choices do not exercise equipment buttons or establish live provider success.
    private static (CompletionQualityBundleSelection Selection, CompletionQualityBundleQuote Quote)
        QuoteNativeSimulatedQualityEquipment(CompletionQualityBundleSelection selection,
            Func<CompletionQualityBundleSelection, CompletionQualityBundleQuote> quote,
            bool requireCanConfirm = true)
    {
        Require(selection.Equipment is null, "SETUP simulated fixture already selected equipment.");
        var initial = quote(selection);
        var offer = initial.Equipment ?? throw new InvalidOperationException("SETUP simulated fixture has no equipment offer.");
        // Hosted draft advice already specifies its initial load; the other journey has no weapon.
        Require(offer.Ammunition.Count == 0, "SETUP simulated fixture unexpectedly requires an ammunition choice.");
        var requirements = new CharacterCreationVehicleRequirements(
            CharacterCreationMobilityRequirement.ExternalTransport, CharacterCreationDroneRequirement.NotRequired,
            0, 0, false);
        var options = offer.Vehicles.Where(option => option.Requirements == requirements
            && option.Cost == 0m && option.PurchaseSourceIds.Count == 0).Take(2).ToArray();
        Require(options.Length == 1, "SETUP expected exactly one offered external-transport/no-drone/no-purchase choice.");
        var equipment = CompletionEquipmentChoices.Choose(offer, null, options[0].Id);
        Require(CompletionEquipmentChoices.IsValid(equipment) && equipment.ChoicesDigest == offer.ChoicesDigest
            && equipment.VehicleOptionId == options[0].Id && equipment.AmmunitionOptionIds.Count == 0,
            "SETUP simulated equipment selection lost its exact offered choice or digest.");
        var completed = selection with { Equipment = equipment };
        // Exactly one fresh Core quote after selection; no external request or retry.
        var reviewed = quote(completed);
        Require(reviewed.InputsSnapshotDigest == completed.InputsSnapshotDigest
            && reviewed.CandidateDigest == completed.CandidateDigest
            && reviewed.SelectionDigest == CharacterCreationFinalizationDigest.Compute(completed)
            && reviewed.Equipment is { } displayed && displayed.ChoicesDigest == equipment.ChoicesDigest
            && displayed.Ammunition.Count == 0 && displayed.Vehicles.Any(option => option.Id == equipment.VehicleOptionId
                && option.Requirements == requirements && option.Cost == 0m && option.PurchaseSourceIds.Count == 0),
            "SETUP fresh quote does not display the selected equipment with matching bindings.");
        Require(!reviewed.Blockers.Any(blocker => blocker.StartsWith("completion.equipment.", StringComparison.Ordinal)),
            "SETUP simulated equipment quote remains incomplete: " + string.Join(",", reviewed.Blockers));
        // The bounded suggested-quality search may reject an unaffordable candidate.
        // Every selection installed in the peer must have a complete quote.
        Require(!reviewed.CanConfirm || reviewed.Blockers.Count == 0,
            "SETUP confirmable simulated Quality quote still has blockers: " + string.Join(",", reviewed.Blockers));
        Require(!requireCanConfirm || reviewed.CanConfirm,
            "SETUP simulated Quality quote is not complete: " + string.Join(",", reviewed.Blockers));
        return (completed, reviewed);
    }

    // These journeys use this synthetic HTTP peer with real V5 preparation,
    // fresh Core quotes and the native durable command journal. The caller owns
    // linked/saved/source-synchronized setup and the enabled account preference.
    private static NativeQualityPeerCounters InstallNativeQualityPeer(ContinuationAccountFixture fixture,
        NativeRewardRuntime runtime, CharacterCreationCompletionReviewInputs inputs, bool suggestNewQuality,
        Action<CompletionOodaPreparedContext>? onPrepared = null,
        Action<string, CompletionRoundResponse?>? onRoute = null, Action<bool>? onQualityMutation = null,
        bool keepAnotherQuality = false, bool equipCandidate = false)
    {
        bool useHostedAdvice = suggestNewQuality || equipCandidate;
        var owner = fixture.Owner.Capture();
        var exporter = new WorkspaceContinuationExportService(runtime.Services.GetRequiredService<IWorkspaceStore>(), fixture.Owner);
        CompletionOodaPreparedContext? prepared = null;
        CompletionRoundRequest? open = null;
        CompletionRoundResponse? selected = null;
        CharacterCreationCompletionPlanRequest? candidate = null;
        string? decision = null;
        var counters = new NativeQualityPeerCounters();
        var scope = Enum.GetValues<CompletionOodaAspect>()
            .Select(a => new CompletionOodaScope(a, CompletionOodaRequirement.Evaluate)).ToArray();
        DateTimeOffset deadline = default;
        runtime.Coordinator.ObserveNativeIntentRoundtrip1480 = (_, _, local, remote) =>
        {
            Require(remote.Value is not null, "Transported preparation failed.");
            if (useHostedAdvice)
                Require(fixture.Owner.Capture() == owner && local.Intent.OwnerContext == owner
                    && local.Inputs.SnapshotDigest == inputs.SnapshotDigest
                    && local.Inputs.RuleSourceExecutionSchema == CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4
                    && local.RequestSemantics is { Schema: CompletionOodaRequestSemantics.ResultExecutionV5 } semantics
                    && semantics.Matches(local.Inputs, local.AuthorizedBaseline)
                    && local.BaselineReview.Value is { } reviewed && semantics.Matches(reviewed.Request),
                    "SETUP hosted draft peer requires the current owner's real V5 prepared review.");
            onPrepared?.Invoke(local);
            prepared = local with { Campaign = null, RuleSources = null, FreshEvaluation = null, OriginalReviewAdmission = null };
        };

        CharacterCreationCompletionPlanRequest ReadCandidate(string advice, string scopeDigest)
        {
            var intent = prepared!.Intent;
            var observation = new CompletionOodaObservation(scopeDigest, 1, inputs.SnapshotDigest,
                intent.ArchetypeId, intent.Concept, intent.SecondaryRole, intent.PlayStyle, scope, [])
                { Inputs = inputs, AuthorizedBaseline = prepared.AuthorizedBaseline };
            Require(CompletionOodaDecisionReader.TryReadCandidateAdvice(Encoding.UTF8.GetBytes(advice), observation,
                "candidate-a", out var parsed, out var error), "SETUP explicit fixture advice invalid: " + error);
            if (useHostedAdvice)
            {
                Require(CompletionOodaScopeIdentity.Compute(prepared.Inputs, intent, prepared.AuthorizedBaseline,
                    scope, prepared.RequestSemantics) == scopeDigest, "SETUP hosted advice lost the actual request scope.");
                Require(CompletionOodaRuntime.ValidateAdviceCandidate(inputs, intent, prepared.AuthorizedBaseline,
                    scope, parsed!) is null, "SETUP hosted advice exceeded the actual request's edit permissions.");
            }
            return parsed!.Request;
        }

        CompletionQualityBundleSelection Suggested(CharacterCreationCompletionPlanRequest plan)
            => new("suggested", inputs.SnapshotDigest, CompletionQualityBundleReview.CandidateDigest(plan),
                plan.QualityOptionIds.ToArray(), [], [])
            { SupportsQualityContactReviewV1 = open!.SupportsQualityContactReviewV1 };

        CompletionQualityBundleQuote Quote(CharacterCreationCompletionPlanRequest plan, CompletionQualityBundleSelection choice)
        {
            var binding = prepared!.AuthorizedBaseline.CampaignAuthority!;
            var reader = ActivatorUtilities.CreateInstance<WorkspaceContinuationCompletionReader>(runtime.Services);
            // This is the synthetic SERVER peer. The production server creates a
            // phase-specific campaign adapter under its request deadline; it does
            // not borrow one Android 60-second operation for the whole quote.
            // Native preparation/final review/Apply still use the real signed
            // Android operations with their unchanged lifetime and read budget.
            using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(open!.Open!.Limits.MaximumSeconds));
            var current = exporter.Export(owner, runtime.Id);
            Require(current.Success && current.Value?.SnapshotDigest == open!.Open!.Selection.ContinuationDigest,
                "SETUP quote source changed.");
            byte[] bytes = WorkspaceContinuationCodec.Encode(current.Value!, 512 * 1024);
            try
            {
                return reader.EvaluateCompletionInputs(owner, bytes, 512 * 1024,
                    CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4, (fresh, sources) =>
                    {
                        Require(fresh.Success && fresh.Identity == binding.RetainedIdentity && sources is not null,
                            "SETUP quote lost exact fresh Core/source identity.");
                        var evaluation = new CompletionOodaFreshEvaluation((run, token) =>
                        { token.ThrowIfCancellationRequested(); run(fresh.Inputs!, sources); });
                        var live = prepared with { Inputs = fresh.Inputs!, RuleSources = sources,
                            Campaign = new(binding, (phase, token) => CharacterCreationCampaignExecutionContext.Capture(
                                new NativeQualityPeerCampaign8539(binding, phase, () => fixture.Owner.Capture() == owner), phase, token)),
                            FreshEvaluation = evaluation };
                        var quote = CompletionQualityBundleReview.Prepare(live, plan, choice,
                            useHostedAdvice ? scope : [], lifetime.Token);
                        Require(quote.Quote is not null, "SETUP real Complete quote unavailable: " + string.Join(",", quote.Blockers));
                        lifetime.Token.ThrowIfCancellationRequested();
                        Require(fixture.Owner.Capture() == owner, "SETUP quote owner changed.");
                        return quote.Quote!;
                    }, lifetime.Token, sourcebookSelection: true);
            }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
        }

        (string Decision, CharacterCreationCompletionPlanRequest Candidate,
            CompletionQualityBundleSelection Selection, CompletionQualityBundleQuote Quote) HostedQualityAdvice()
        {
            string scopeDigest = runtime.CompletionCustody.ReadActiveRounds().Single().ScopeDigest;
            var originals = RunnerSessionCoordinator.RetainedCompletionQualityIds(inputs).ToHashSet(StringComparer.Ordinal);
            // Explicit synthetic server advice, never a local assistant fallback.
            // Prefer Guts, then bounded deterministic alternatives; only a fresh
            // Core quote decides whether the complete bundle is affordable.
            var options = inputs.Lifestyles.Qualities.Authority.Options
                .Where(q => q.Type == CharacterCreationQualityType.Positive && q.IsSelectable && q.EligibilityIsExact
                    && q.CountsAgainstKarma && !q.IsFreeOrGranted && !q.IsMetagenic && q.KarmaCost > 0
                    && !originals.Contains(q.OptionId) && !prepared!.AuthorizedBaseline.QualityOptionIds.Contains(q.OptionId))
                .OrderBy(q => q.Name == "Guts" ? 0 : 1).ThenBy(q => q.KarmaCost)
                .ThenBy(q => q.OptionId, StringComparer.Ordinal).Take(16).ToArray();
            IReadOnlyList<string> blockers = [];
            // The edit journey must have a second pick to keep even on an empty runner.
            int bundleSize = keepAnotherQuality && !prepared!.AuthorizedBaseline.QualityOptionIds.Any() ? 2 : 1;
            for (int i = 0; i + bundleSize <= options.Length; i++)
            {
                var picks = options.Skip(i).Take(bundleSize).Select(option => option.OptionId).ToArray();
                string advice = HostedDraftQualityDecision(prepared!, scopeDigest, picks);
                var plan = ReadCandidate(advice, scopeDigest);
                var (choice, quote) = QuoteNativeSimulatedQualityEquipment(Suggested(plan),
                    selection => Quote(plan, selection), requireCanConfirm: false);
                Require(picks.All(id => choice.SelectedOptionIds.Contains(id)) && originals.IsSubsetOf(choice.SelectedOptionIds),
                    "SETUP hosted advice lost its new quality or an existing selection.");
                if (quote.CanConfirm) return (advice, plan, choice, quote);
                blockers = quote.Blockers;
            }
            throw new InvalidOperationException("SETUP no exact affordable positive quality in the bounded hosted fixture: "
                + string.Join(",", blockers));
        }

        fixture.CompletionResponse = (path, body) =>
        {
            string route = path.Split('/').Last();
            onRoute?.Invoke(route, selected);
            var command = body.Deserialize<CompletionRoundRequest>(RoundTestJson)!;
            if (route == "open")
            {
                counters.OpenCalls++;
                if (useHostedAdvice)
                    Require(counters.OpenCalls == 1 && prepared is not null
                        && JsonSerializer.Serialize(runtime.CompletionCustody.ReadActiveRounds().Single().LastCommand, RoundTestJson)
                            == JsonSerializer.Serialize(command, RoundTestJson),
                        "Hosted Open repeated or preceded exact preparation/custody.");
                open = command; deadline = DateTimeOffset.UtcNow.AddSeconds(open.Open!.Limits.MaximumSeconds);
                Require(command.Open?.QualityReviewSchema == CompletionQualityBundleQuote.SchemaV1,
                    "Native Open omitted shared Quality protocol.");
                return CompletionReply(CompletionObservation(open) with { DeadlineUtc = deadline, Limits = open.Open.Limits });
            }
            if (route == "round")
            {
                counters.RoundCalls++;
                Require(runtime.CompletionCustody.ReadActiveRounds().Single().LastCommand == command,
                    "Paid request preceded exact durable custody.");
                var feedback = new CompletionRoundFeedback("candidate-a", "Success", [], new string('a', 64));
                if (command.Round == 1)
                    return CompletionReply(CompletionObservation(open!, 3, 2) with
                    { Feedback = [feedback], DeadlineUtc = deadline, Limits = open!.Open!.Limits });
                Require(command.Round == 2 && counters.RoundCalls == 2, "Extra paid dispatch or replay.");
                var row = runtime.CompletionCustody.ReadActiveRounds().Single();
                decision = useHostedAdvice
                    ? HostedDraftQualityDecision(prepared!, row.ScopeDigest, [])
                    : Native577Decision(row.ScopeDigest, inputs);
                candidate = ReadCandidate(decision, row.ScopeDigest);
                // Match the real server's first terminal projection: NO quote.
                selected = CompletionObservation(open!, 5, 2) with
                {
                    State = "AwaitingQualities", CanDispatch = false, PaidStatus = "Completed", Feedback = [feedback],
                    Progress = "quality-review-required", DeadlineUtc = deadline, Limits = open!.Open!.Limits,
                    QualityBundle = new(0, "awaiting-review", deadline.AddHours(24).AddSeconds(-open.Open.Limits.MaximumSeconds), null, null)
                };
                return CompletionReply(selected);
            }
            if (route is "quality-status" or "status")
            {
                counters.QualityReads++;
                if (route == "quality-status" && selected?.QualityBundle?.State == "confirmed")
                    counters.ConfirmedQualityReads++;
                Require(command.Open is null && command.Round is null && command.Quality is null,
                    "Read-only observation repeated a mutation.");
                if (selected!.QualityBundle!.Quote is null)
                {
                    CompletionQualityBundleSelection choice;
                    CompletionQualityBundleQuote quote;
                    if (suggestNewQuality)
                        (decision, candidate, choice, quote) = HostedQualityAdvice();
                    else
                    {
                        (choice, quote) = QuoteNativeSimulatedQualityEquipment(Suggested(candidate!),
                            selection => Quote(candidate!, selection));
                    }
                    selected = selected with { QualityBundle = selected.QualityBundle with
                    { State = quote.CanConfirm ? "awaiting-confirmation" : "changes-required", Selection = choice, Quote = quote } };
                }
                return CompletionReply(selected);
            }
            Require(route is "quality-review" or "quality-confirm", "Unexpected Quality mutation route.");
            var pending = runtime.CompletionCustody.ReadActiveRounds().Single().Quality?.PendingCommand;
            Require(JsonSerializer.Serialize(pending, RoundTestJson) == JsonSerializer.Serialize(command, RoundTestJson),
                "Quality request preceded exact durable custody.");
            bool confirm = route == "quality-confirm";
            if (confirm) counters.QualityConfirmCalls++; else counters.Reviews++;
            var quality = command.Quality!;
            var quoted = Quote(candidate!, quality.Selection);
            Require(!confirm || quoted.CanConfirm && quality.ExpectedReviewDigest == quoted.ReviewDigest,
                "SETUP fresh Core confirmation changed: " + string.Join(",", quoted.Blockers));
            selected = selected! with
            {
                State = confirm ? "ReadyForReview" : "AwaitingQualities",
                Progress = confirm ? "review-ready" : "quality-review-required",
                QualityBundle = new(quality.ExpectedRevision + 1, confirm ? "confirmed" : "awaiting-confirmation",
                    selected.QualityBundle!.ExpiresUtc, quality.Selection, quoted)
                { LastOperation = new(quality.OperationId, route,
                    AndroidAccountLinkService.CompletionQualityCommandDigest(quality), quality.ExpectedRevision + 1) },
                CandidateAdvice = confirm ? new("candidate-a", decision!)
                    { CandidateRound = 1, AcceptedQualities = quality.Selection, QualityReviewDigest = quoted.ReviewDigest } : null
            };
            Require(AndroidAccountLinkService.ValidCompletionQualityObservation(selected, command),
                "SETUP synthetic Quality reply does not match the production wire contract.");
            if (confirm) counters.ConfirmedQualityOptionIds = quality.Selection.SelectedOptionIds.ToArray();
            onQualityMutation?.Invoke(confirm);
            return CompletionReply(selected);
        };

        return counters;
    }

    private static string HostedDraftQualityDecision(CompletionOodaPreparedContext prepared,
        string scopeDigest, IReadOnlyList<string> additionalQualityOptionIds)
    {
        // Keep the observed request's selectors/defaults. In particular, do not
        // replace its language/lifestyle or invent targets for saved allocations
        // outside the authorized edit scopes. The reader binds these selectors
        // back to the real baseline; it does not deserialize review authority.
        var baseline = prepared.AuthorizedBaseline;
        var advice = JsonNode.Parse(Native577Decision(scopeDigest, prepared.Inputs))!.AsObject();
        advice["reason"] = "Synthetic hosted draft quality fixture; no provider evidence.";
        var choices = advice["choices"]!.AsObject();
        choices["attributeTargets"] = JsonSerializer.SerializeToNode(baseline.Attributes.Targets, RoundTestJson);
        choices["attributeKarmaTargets"] = JsonSerializer.SerializeToNode(baseline.Attributes.KarmaTargets ?? [], RoundTestJson);
        choices["skillTargets"] = JsonSerializer.SerializeToNode(baseline.Skills.Targets, RoundTestJson);
        choices["nativeLanguageSourceId"] = JsonSerializer.SerializeToNode(baseline.Skills.NativeLanguageSourceId, RoundTestJson);
        choices["rankedTraditions"] = JsonSerializer.SerializeToNode(baseline.Magic.RankedTraditions, RoundTestJson);
        choices["rankedStreams"] = JsonSerializer.SerializeToNode(baseline.Magic.RankedStreams, RoundTestJson);
        choices["rankedSpells"] = JsonSerializer.SerializeToNode(baseline.Magic.RankedSpells, RoundTestJson);
        choices["rankedComplexForms"] = JsonSerializer.SerializeToNode(baseline.Magic.RankedComplexForms, RoundTestJson);
        choices["rankedAdeptPowers"] = JsonSerializer.SerializeToNode(baseline.Magic.RankedAdeptPowers, RoundTestJson);
        choices["desiredTotalMysticAdeptPowerPoints"] = JsonSerializer.SerializeToNode(
            baseline.Magic.DesiredTotalMysticAdeptPowerPoints, RoundTestJson);
        choices["totalKarmaInvestment"] = baseline.TotalKarmaInvestment;
        choices["startingLifestyleId"] = JsonSerializer.SerializeToNode(baseline.StartingLifestyleId, RoundTestJson);
        choices["additionalQualityOptionIds"] = JsonSerializer.SerializeToNode(additionalQualityOptionIds, RoundTestJson);
        // Actual evaluated purchases and an explicit initial load establish equipment coverage.
        // The fresh full Core quote still decides affordability alongside the suggested quality.
        var loadout = (prepared.Inputs.Loadout
            ?? throw new InvalidOperationException("SETUP hosted draft has no loadout catalog.")).Authority.Options
            .Where(row => row.IsSelectable && CharacterCreationLoadoutRules.IsValidOption(row)
                && row.PricingIsExact && row.AvailabilityIsExact && row.Blockers.Count == 0 && row.UnitCost > 0m);
        var weapon = loadout.Where(row => row.Kind == CharacterCreationLoadoutKinds.Weapon
                && row.Category == "Light Pistols" && !XElement.Parse(row.SourceNodeXml).Elements("accessories").Any())
            .OrderBy(row => row.UnitCost).ThenBy(row => row.OptionId, StringComparer.Ordinal).FirstOrDefault()
            ?? throw new InvalidOperationException("SETUP hosted draft has no exact selectable light pistol without accessories.");
        var armor = loadout.Where(row => row.Kind == CharacterCreationLoadoutKinds.Armor
                && int.TryParse(XElement.Parse(row.SourceNodeXml).Element("armor")?.Value, out int rating) && rating >= 6)
            .OrderBy(row => row.UnitCost).ThenBy(row => row.OptionId, StringComparer.Ordinal).FirstOrDefault()
            ?? throw new InvalidOperationException("SETUP hosted draft has no exact selectable armor with rating at least six.");
        var ammunition = prepared.Inputs.Lifestyles.Gear.State.Authority.Options.Single(row => row.Name == "Ammo: Regular Ammo"
            && row.IsSelectable && row.PricingIsExact && row.AvailabilityIsExact && row.Blockers.Count == 0 && row.PackageCost > 0m);
        choices["purchaseTargets"] = JsonSerializer.SerializeToNode(new object[]
        {
            new { weapon = new { optionId = weapon.OptionId } },
            new { armor = new { optionId = armor.OptionId } },
            new { ammunition = new { optionId = ammunition.OptionId, cartridges = 30 } }
        }, RoundTestJson);
        choices["initialAmmunitionLoads"] = JsonSerializer.SerializeToNode(new[]
        {
            new { weaponOptionId = weapon.OptionId, ammunitionOptionId = ammunition.OptionId, rounds = 1 }
        }, RoundTestJson);
        // New negatives require separate player consent. This page driver
        // confirms the initial suggestion without toggling that consent control.
        return advice.ToJsonString();
    }

    // Test-only authority of the already synthetic HTTP peer. Real backend
    // authentication/retained selection checks are covered by its HTTP tests.
    private sealed class NativeQualityPeerCampaign8539(CharacterCreationCampaignBinding binding,
        CharacterCreationCampaignPhase phase, Func<bool> current) : ICharacterCreationCampaignAuthority
    {
        public CharacterCreationCampaignObservation Observe(CharacterCreationCampaignPhase requested,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (requested == CharacterCreationCampaignPhase.Replay || requested != phase)
                return new(CharacterCreationCampaignState.Denied, binding, CharacterCreationCampaignFailure.WrongPhase);
            return current()
                ? new(CharacterCreationCampaignState.AuthenticatedAbsence, binding, CharacterCreationCampaignFailure.None)
                : new(CharacterCreationCampaignState.Denied, binding, CharacterCreationCampaignFailure.BindingChanged);
        }
    }

    // Reuse Core's existing opt-in numeric cost events for this failing route.
    // Bounded test output only; no source/character/account data or production listener.
    private sealed class NativeReviewCost8541(System.Diagnostics.Stopwatch journeyClock) : System.Diagnostics.Tracing.EventListener
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<object> rows = new();
        private readonly System.Diagnostics.Stopwatch timer = journeyClock;
        // A stream of cache-hit markers must not crowd out later phase boundaries.
        // Keep the same monotonic time origin as the signed campaign observations.
        private const int PerStream = 512;
        private readonly int[] counts = new int[5];
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "Chummer-Completion-Cost3340")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Informational);
        }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs args)
        {
            if (rows is null || timer is null || counts is null || args.EventId is not (1 or 2 or 3 or 4)
                || args.Payload is null || args.Payload.Any(x => x is not (int or long))) return;
            int stream = args.EventId == 1 && args.Payload.Count > 0
                && args.Payload[0] is 108150 or 108151 or 108152 or 108153 or 8574 ? 0 : args.EventId;
            if (Interlocked.Increment(ref counts[stream]) > PerStream) return;
            rows.Enqueue(new { elapsed_ms = timer.ElapsedMilliseconds, event_id = args.EventId,
                values = args.Payload.ToArray() });
        }
        internal void Write() => Console.WriteLine("DIAG native8541 existing Core cost events " + JsonSerializer.Serialize(new
        { frequency = System.Diagnostics.Stopwatch.Frequency, events = rows.ToArray(),
            omitted = counts.Sum(n => Math.Max(0, n - PerStream)) }));
        internal void Reset()
        {
            rows.Clear();
            Array.Clear(counts);
            // Isolated test only: reset the existing first-three numeric cost
            // counter between quiescent phases, never any execution authority.
            var source = System.Diagnostics.Tracing.EventSource.GetSources()
                .SingleOrDefault(row => row.Name == "Chummer-Completion-Cost3340");
            source?.GetType().GetField("settingsInvocations3365",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(source, 0);
        }
    }
}
