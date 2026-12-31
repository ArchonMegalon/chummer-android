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

    private enum NativeCompletionRole { Face, Mage, StreetSamurai, Adept, Technomancer }

    internal static Task RunCompletionQualityFaceAsync(string contentRoot)
        => RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics: false,
            profileSources: false, equipped: true, role: NativeCompletionRole.Face);

    internal static Task RunCompletionQualityMageAsync(string contentRoot)
        => RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics: false,
            profileSources: false, equipped: true, role: NativeCompletionRole.Mage);

    internal static Task RunCompletionQualitySamuraiAsync(string contentRoot)
        => RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics: false,
            profileSources: false, equipped: true, role: NativeCompletionRole.StreetSamurai);

    internal static Task RunCompletionQualityAdeptAsync(string contentRoot)
        => RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics: false,
            profileSources: false, equipped: true, role: NativeCompletionRole.Adept);

    internal static Task RunCompletionQualityTechnomancerAsync(string contentRoot)
        => RunCompletionQualitySynchronized8539Async(contentRoot, verifyDiagnostics: false,
            profileSources: false, equipped: true, role: NativeCompletionRole.Technomancer);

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
        bool expireDuringPreparation = false, NativeCompletionRole? role = null)
    {
        bool verifyFace = role == NativeCompletionRole.Face;
        bool verifyMage = role == NativeCompletionRole.Mage;
        bool verifySpecialist = role is NativeCompletionRole.Adept or NativeCompletionRole.Technomancer;
        Require(role is null || equipped && !profileSources && !recoverDuringDraftHydration
            && !expireBeforeApply && !expireDuringPreparation, "SETUP role requires the complete equipped Quality journey.");
        bool verifySavedIdentity = role is not null;
        Console.WriteLine("START actual native Complete V5 Quality " + (equipped ? "equipped" : "unarmed")
            + (role is null ? string.Empty : " " + role) + " journey (synthetic peer/advice)");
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
        NativeMageFoundation? mageFoundation = null;
        NativeCompletionMagicFoundation? specialistFoundation = null;
        var before = verifyMage ? PrepareNativeMageContext(runtime, out mageFoundation)
            : verifySpecialist ? PrepareNativeSpecialistContext(runtime,
                role == NativeCompletionRole.Adept ? "Adept" : "Technomancer", out specialistFoundation)
            : PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: false,
                stopBeforeGear: role is NativeCompletionRole.Face or NativeCompletionRole.StreetSamurai,
                omitSkillsBeforeGear: role is NativeCompletionRole.Face or NativeCompletionRole.StreetSamurai);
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
        var skillRequest = role is NativeCompletionRole.Face or NativeCompletionRole.StreetSamurai
            ? NativeSkillRoleRequestFromSources(inputs, role.Value) : null;
        var mageTradition = verifyMage ? NativeMageTraditionFromSources(inputs) : null;
        var specialistChoices = verifySpecialist ? NativeSpecialistChoicesFromSources(inputs, specialistFoundation!) : null;
        if (verifyMage)
            Require(inputs.Magic.Authority.PrerequisiteAuthorityDigest == mageFoundation!.AuthorityDigest,
                "Mage completion inputs lost the actual priorities source authority.");
        // Authorize equipment before preparation, within the already confirmed resources.
        // The unarmed fixture deliberately retains its original zero-spend request.
        decimal purchaseLimit = equipped ? 5000m : 0m;
        if (equipped)
            Require(inputs.Lifestyles.Gear.Resources.PendingDraft is { KarmaInvestment: 0 } resourceDraft
                && resourceDraft.Budget.IsExact
                && resourceDraft.Budget.Blockers.Count == 0
                && resourceDraft.Budget.RemainingNuyen >= purchaseLimit,
                "SETUP equipped journey requires sufficient confirmed resources without more Karma investment.");
        var intent = new CompletionAssistantIntent(owner, inputs.SnapshotDigest,
            skillRequest?.ArchetypeId ?? (verifyMage ? CompletionAssistantRules.Mage
                : verifySpecialist ? NativeSpecialistArchetype(specialistFoundation!)
                : CompletionAssistantRules.GeneralSurvivor), new([], []), new())
        { MaximumAdditionalPurchaseSpend = purchaseLimit, MaximumAdditionalPowerPointKarmaSpend = 0 };
        if (skillRequest is not null)
            intent = intent with
            {
                NativeLanguageSourceId = skillRequest.NativeLanguageSourceId,
                RolePriority = new(CompletionRolePriorityKind.PrimarySkill, skillRequest.SkillSourceId)
            };
        if (mageTradition is not null)
        {
            var language = inputs.Skills.Authority.KnowledgeSkills.Where(row => row.CanBeNativeLanguage)
                .OrderBy(row => row.SourceSkillId, StringComparer.Ordinal).First();
            // The input projection already includes both priority skill grants.
            // Neither is a purchased level or a choice of native language.
            Require(inputs.Skills.Allocations.Count == 2 && mageFoundation!.Grants.All(grant =>
                    inputs.Skills.Allocations.Count(row => row.Kind == CharacterCreationSkillKinds.Active
                        && row.SourceSkillId == grant.SourceId && row.Rating == grant.BaseRating
                        && !row.IsNativeLanguage && row.SpecializationOptionId is null) == 1)
                && inputs.Skills.Authority.KnowledgeSkills.Count(row => row.SourceSkillId == language.SourceSkillId) == 1,
                "SETUP Mage requires its two priority grants and an unambiguous, still missing native language.");
            intent = intent with { PreferredTradition = mageTradition.Identity, NativeLanguageSourceId = language.SourceSkillId };
        }
        if (specialistChoices is not null)
            intent = intent with
            {
                NativeLanguageSourceId = specialistChoices.NativeLanguageSourceId,
                PreferredStream = specialistChoices.Stream
            };
        var files = CompletionFiles(runtime);
        using var costs = new NativeReviewCost8541(journeyClock);
        string? confirmedCustodyDigest = null;
        var peer = InstallNativeQualityPeer(fixture, runtime, inputs, suggestNewQuality: false,
            onPrepared: local =>
            {
                if (skillRequest is not null) AssertNativeSkillRolePreparation(local, skillRequest);
                if (specialistChoices is not null)
                    AssertNativeSpecialistPreparation(local, specialistFoundation!, specialistChoices);
                if (mageTradition is not null)
                    Require(local.Intent.ArchetypeId == CompletionAssistantRules.Mage
                        && local.Intent.PreferredTradition == mageTradition.Identity
                        && local.Intent.NativeLanguageSourceId == intent.NativeLanguageSourceId
                        && local.AuthorizedBaseline.Skills.NativeLanguageSourceId == intent.NativeLanguageSourceId
                        && NativeMageTraditionFromSources(local.Inputs).Identity == mageTradition.Identity,
                        "Mage ResultExecutionV5 preparation lost its source-backed intent/tradition or empty original Magic.");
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
                + " elapsed_ms=" + journeyClock.ElapsedMilliseconds), equipCandidate: equipped, skillRequest: skillRequest,
            specialistChoices: specialistChoices);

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
            (skillRequest is not null ? "Role missing-Skills ResultExecutionV5 preparation/handoff failed: "
                : verifySpecialist ? "Specialist unfinished-Magic ResultExecutionV5 preparation/handoff failed: "
                : verifyMage ? "Mage unfinished-Magic ResultExecutionV5 preparation/handoff failed: " : "Native handoff failed: ")
                + string.Join(",", built.Blockers));
        var snapshot = runtime.Coordinator.CreationCompletionQualitySnapshot();
        Require(snapshot is { PendingCommand: false, Status.Quote: not null }
            && peer.RoundCalls == 2 && peer.QualityReads == 1 && peer.Reviews == 0 && peer.QualityConfirmCalls == 0,
            "Initial unquoted reply did not become a read-only editable Quality review.");
        AssertCompletionFilesUnchanged(runtime, files);
        Console.WriteLine("PASS actual Complete V5 native handoff fetches initial quote once without paid replay or character mutation");
        Require(snapshot!.Status.Quote!.CanConfirm,
            (skillRequest is not null ? "Role missing-Skills candidate failed fresh Complete Core quote: "
                : verifySpecialist ? "Specialist candidate failed fresh Complete Core quote: "
                : verifyMage ? "Mage candidate failed fresh Complete Core quote: " : "Fixture is not complete: ")
                + string.Join(",", snapshot.Status.Quote.Blockers));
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
        if (verifySpecialist)
        {
            var quote = snapshot.Status.Quote!;
            var accepted = proposal.RemoteQualityAdvice;
            var active = runtime.CompletionCustody.ReadActiveRounds().Single();
            Require(quote.Blockers.Count == 0 && CharacterCreationFinalizationDigest.IsCanonical(quote.ReviewDigest)
                && quote.ReviewDigest == CharacterCreationFinalizationDigest.Compute(quote with { ReviewDigest = string.Empty })
                && quote.InputsSnapshotDigest == inputs.SnapshotDigest
                && quote.CandidateDigest == snapshot.Status.Selection!.CandidateDigest
                && accepted is { RetainedCandidateRound: 1, SelectionRound: 2 } && accepted.QualityReviewDigest == quote.ReviewDigest
                && active.Quality is { Confirmed: true, PendingCommand: null }
                && CreationCompletionCustodyJournal.ConfirmedQualityCommand(active) is not null
                && CharacterCreationFinalizationDigest.Compute(active.Quality.Selection)
                    == CharacterCreationFinalizationDigest.Compute(snapshot.Status.Selection)
                && CharacterCreationFinalizationDigest.Compute(active) == confirmedCustodyDigest,
                "Specialist final proposal must retain the first confirmable Core quote and exact accepted selection.");
        }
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
        // Skill-role fixtures start without Skills. Require the requested active
        // allocation in the actual Core review and projected bytes before Apply.
        var roleSkills = skillRequest is not null
            ? ReviewedNativeRoleSkills(inputs, proposal, projection, skillRequest) : [];
        var mageSpells = mageTradition is not null
            ? ReviewedNativeMageSpells(inputs, proposal, projection, mageTradition, mageFoundation!) : [];
        if (specialistChoices is not null)
            AssertReviewedNativeSpecialist(inputs, proposal, projection, specialistFoundation!, specialistChoices);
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
        CharacterCreationFinalizationReceipt? receiptAtSave = null;
        int applyObservationsAtSave = -1;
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
                if (verifySavedIdentity)
                {
                    // Capture Core's durable receipt before interrupting the notification.
                    // Assertions stay outside this callback: production isolates its failures.
                    var committed = runtime.Services.GetRequiredService<IWorkspaceStore>().Get(owner.Owner, runtime.Id);
                    if (committed.Success && committed.Value?.Document.AuxiliaryState
                        .CharacterCreationFinalizationReceipts?.ToArray() is { Length: 1 } committedReceipts)
                        receiptAtSave = committedReceipts[0].Receipt;
                    applyObservationsAtSave = phases.Count(phase => phase == CharacterCreationCampaignPhase.Apply);
                }
                readsAtSave = Volatile.Read(ref rosterReads);
                Phase("career-apply", "saved-before-reopen");
                await Task.Yield();
                // A failed display callback must not lose the save or trigger another Apply.
                throw new InvalidOperationException("Synthetic notification failure.");
            });
        // Observe the first saved-character read after the failed notification;
        // never call Apply again to obtain a receipt or to repair this observation.
        WorkspaceStoredDocument? firstSavedRead = null;
        if (verifySavedIdentity)
        {
            var first = runtime.Services.GetRequiredService<IWorkspaceStore>().Get(owner.Owner, runtime.Id);
            Require(first.Success && first.Value is not null,
                "First read after interrupted notification failed; no Apply retry is permitted.");
            firstSavedRead = first.Value;
        }
        string applyDiagnostic = Phase("career-apply", "returned", applied.Outcome, applied.Blockers);
        Require(applied is { Outcome: CharacterCreationFoundationOutcomes.Success,
                Value.CharacterCreated: true, Blockers.Count: 0 } && runtime.Coordinator.State.Profile?.Created == true
            && runtime.Coordinator.CanDisplayCreationFinalizationReceipt(applied.Value!)
            && runtime.Coordinator.IsCreationFinalizationReceiptCurrent(applied.Value!),
            "Confirmed Complete proposal did not atomically save and reopen Career: " + applyDiagnostic);
        Require(readsAtSave >= 0 && Volatile.Read(ref rosterReads) == readsAtSave + 1,
            "The confirmed Career save must refresh the roster exactly once during reopen.");
        var receipt = applied.Value!;
        if (verifySavedIdentity)
        {
            Require(receiptAtSave is not null && receiptAtSave.ReceiptDigest == receipt.ReceiptDigest
                && receiptAtSave.IdempotencyKeyDigest == CharacterCreationFinalizationDigest.ComputeIdempotencyKeyDigest(key)
                && applyObservationsAtSave > 0
                && phases.Count(phase => phase == CharacterCreationCampaignPhase.Apply) == applyObservationsAtSave,
                "Notification recovery lost the original saved receipt/key or entered another Apply phase.");
            if (skillRequest is not null)
                AssertSavedNativeSkillRole(firstSavedRead!, projection.CharacterXml, roleSkills, key, receipt, skillRequest);
            if (role == NativeCompletionRole.StreetSamurai)
                VerifySavedEquipment8552(firstSavedRead!, runtime.Services.GetRequiredService<ICharacterSourceDataResolver>(),
                    receipt.RawCharacterXmlDigest);
            if (verifyMage) AssertSavedNativeMage(firstSavedRead!, projection.CharacterXml, mageSpells,
                mageTradition!, mageFoundation!, key, receipt);
            if (specialistChoices is not null)
                AssertSavedNativeSpecialist(firstSavedRead!, projection.CharacterXml, inputs,
                    specialistFoundation!, specialistChoices, key, receipt);
        }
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
        // This equipment entry point accepts Priority proof only. Specialist
        // abilities must still pass its real physical-sheet admission; do not
        // suppress missing-ability authority diagnostics or retry a saved Apply.
        VerifySavedEquipment8552(saved.Value!, resolver, receipt.RawCharacterXmlDigest,
            verifyMage || verifySpecialist ? CaptureSavedNativePriority((FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>(),
                owner, saved.Value!, resolver) : null);
        if (skillRequest is not null)
            AssertSavedNativeSkillRole(saved.Value!, projection.CharacterXml, roleSkills, key, receipt, skillRequest);
        if (verifyMage) AssertSavedNativeMage(saved.Value!, projection.CharacterXml, mageSpells,
            mageTradition!, mageFoundation!, key, receipt);
        if (specialistChoices is not null)
            AssertSavedNativeSpecialist(saved.Value!, projection.CharacterXml, inputs,
                specialistFoundation!, specialistChoices, key, receipt);
        Phase("cold-reopen", "start");
        int requestsBeforeCold = fixture.CompletionRequests;
        int continuationsBeforeCold = fixture.ContinuationRequests;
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
        VerifySavedEquipment8552(cold.Value!, resolver, receipt.RawCharacterXmlDigest,
            verifyMage || verifySpecialist ? CaptureSavedNativePriority(coldStore,
                owner, cold.Value!, resolver) : null);
        if (verifySavedIdentity)
        {
            if (skillRequest is not null)
                AssertSavedNativeSkillRole(cold.Value!, projection.CharacterXml, roleSkills, key, receipt, skillRequest);
            if (verifyMage) AssertSavedNativeMage(cold.Value!, projection.CharacterXml, mageSpells,
                mageTradition!, mageFoundation!, key, receipt);
            if (specialistChoices is not null)
                AssertSavedNativeSpecialist(cold.Value!, projection.CharacterXml, inputs,
                    specialistFoundation!, specialistChoices, key, receipt);
            Require(phases.Count(phase => phase == CharacterCreationCampaignPhase.Apply) == applyObservationsAtSave
                && saveNotices == 1 && fixture.CompletionRequests == requestsBeforeCold
                && fixture.ContinuationRequests == continuationsBeforeCold,
                "Cold recovery repeated Apply, the save notification or a remote request.");
        }
        if (verifyMage)
        {
            AssertNativeMageRetainedSources(coldStore, owner, cold.Value!, inputs,
                plan.Review.Request.RuleSourceCaptureDigest!, mageSpells, mageTradition!, mageFoundation!);
            Require(fixture.CompletionRequests == requestsBeforeCold && fixture.ContinuationRequests == continuationsBeforeCold,
                "Mage fresh retained-source reopen must be offline.");
        }
        if (specialistChoices is not null)
        {
            AssertNativeSpecialistRetainedSources(coldStore, owner, cold.Value!, inputs,
                plan.Review.Request.RuleSourceCaptureDigest!, specialistFoundation!, specialistChoices);
            Require(fixture.CompletionRequests == requestsBeforeCold && fixture.ContinuationRequests == continuationsBeforeCold,
                "Specialist fresh retained-source reopen must be offline.");
        }
        Require(cold.Value!.ContentRevision == receipt.ContentRevision && cold.Value.SavedRevision == receipt.SavedRevision,
            "Cold equipment reopen lost the exact committed revision.");
        AssertCompletionFilesUnchanged(runtime, savedFiles);
        Phase("cold-reopen", "verified");
        if (verifyFace)
            Console.WriteLine("PASS Face source-backed social allocation survives one reviewed Apply, interrupted notification, first saved read and cold reopen with the original receipt/key (synthetic peer/advice)");
        if (role == NativeCompletionRole.StreetSamurai)
            Console.WriteLine("PASS Street Samurai paid source-backed firearm skill, adequate weapon and conserved ammunition survive one reviewed Apply, interrupted notification and offline cold reopen with the original receipt/key (synthetic peer/advice)");
        if (verifyMage)
            Console.WriteLine("PASS Full Magician B: seven new source-backed spells and one tradition survive reviewed Apply, interrupted notification and offline cold reopen with the original receipt/key (synthetic peer/advice)");
        if (verifySpecialist)
            Console.WriteLine("PASS " + role + " C source-backed language, free grants and complete abilities survive one reviewed Apply, interrupted notification and offline cold reopen with the original receipt/key (synthetic peer/advice)");
        Console.WriteLine("PASS equipped Quality confirmation, current draft cash without fallback, fresh Career review, confirmed atomic save and exact live/cold weapon, armor and ammunition custody");
    }

    private sealed record NativeMageFoundation(string PrioritiesDigest, string AuthorityDigest,
        IReadOnlyList<CharacterCreationTalentActiveSkillGrantPlanEntry> Grants);

    private static WorkspaceStoredDocument PrepareNativeMageContext(NativeRewardRuntime runtime,
        out NativeMageFoundation foundation)
    {
        PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true,
            attributeTalent: "Magician", attributeTalentRank: "B", completionMagic: true);
        ConfirmActualFinalizationResources(runtime);
        var loaded = runtime.Services.GetRequiredService<ICharacterCreationPrerequisiteService>().Load(new(runtime.Id));
        Require(loaded.Value?.PendingDraft is not null,
            "SETUP Mage actual Priority draft unavailable: " + string.Join(",", loaded.Blockers));
        var state = loaded.Value!;
        var draft = state.PendingDraft!;
        var ranks = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [CharacterCreationPriorityCategoryIds.Heritage] = "E",
            [CharacterCreationPriorityCategoryIds.Talent] = "B",
            [CharacterCreationPriorityCategoryIds.Attributes] = "A",
            [CharacterCreationPriorityCategoryIds.Skills] = "C",
            [CharacterCreationPriorityCategoryIds.Resources] = "D"
        };
        Require(draft.BuildMethod == CharacterCreationBuildMethods.Priority
            && draft.Assignments.Count == ranks.Count
            && ranks.All(rank => draft.Assignments.Count(row => row.CategoryId == rank.Key && row.Rank == rank.Value) == 1)
            && draft.HeritageSelection is { MetatypeName: "Human", MetavariantSourceId: null }
            && draft.AuthorityDigest == state.Authority.AuthorityDigest
            && CharacterCreationPrerequisiteAuthorityDigest.IsCanonical(state.Authority.RawPrioritiesXmlDigest),
            "SETUP Mage requires real source-digested Human E / Talent B / Attributes A / Skills C / Resources D.");
        var rankB = state.Authority.Options.Single(row => row.CategoryId == CharacterCreationPriorityCategoryIds.Talent && row.Rank == "B");
        var talent = rankB.TalentOptions.Single(row => row.SelectionId == draft.TalentSelection!.SelectionId);
        Require(talent is { IsEnabled: true, Value: "Magician", Magic: 4, ActiveSkillGrant.Quantity: 2 }
            && draft.TalentSelection!.GrantPlan is { ActiveSkills.Count: 2, SkillGroups.Count: 0 }
            && CreationPrerequisitePhoneAuthority.TalentSelectionMatchesOption(draft.TalentSelection, talent, rankB.SourceId),
            "SETUP Mage requires source-backed Full Magician B, MAG 4 and its two genuine magical skill grants.");
        foundation = new(state.Authority.RawPrioritiesXmlDigest, state.Authority.AuthorityDigest,
            draft.TalentSelection!.GrantPlan!.ActiveSkills.ToArray());
        var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id);
        Require(stored.Success && stored.Value is not null, "SETUP Mage confirmed Resources checkpoint unavailable.");
        return stored.Value!;
    }

    private static CharacterCreationMagicResonanceCatalogOption NativeMageTraditionFromSources(
        CharacterCreationCompletionReviewInputs inputs)
    {
        var magic = inputs.Magic;
        Require(magic.SelectedTalent is { Kind: CharacterCreationMagicResonanceKinds.Magician, Magic: 4, SpellBudget: 7, IsEnabled: true }
            && magic.Authority.MysticAdeptPowerPointPolicy?.UsesSeparateMagicAttribute != true
            && magic.Selections.Tradition is null && magic.Selections.Stream is null
            && magic.Selections.Spells.Count == 0 && magic.Selections.ComplexForms.Count == 0
            && magic.Selections.AdeptPowers.Count == 0 && magic.Selections.MysticAdeptPowerPoints == 0,
            "SETUP Mage requires unfinished Full Magician B Magic: MAG 4, seven spells, no powers or split MAG.");
        var original = XElement.Parse(inputs.OriginalCharacter!.RawCharacterXml);
        Require(!original.Elements("spells").Elements("spell").Any()
            && !original.Elements("tradition").Elements("sourceid").Any(id => !string.IsNullOrWhiteSpace(id.Value))
            && !original.Elements("powers").Elements("power").Any(),
            "SETUP Mage original XML must not preseed the requested Magic changes.");
        var choices = CompletionRecommendationBuilder.GetMagicIdentityChoices(inputs, CharacterCreationMagicResonanceKinds.Tradition)
            .Select(row => row.Identity).ToHashSet();
        var tradition = magic.Authority.Traditions.Where(row => choices.Contains(row.Identity)
                && CharacterCreationMagicResonanceFinalizationRules.HasValidOptionPayload(row))
            .OrderBy(row => row.Identity.SourceId, StringComparer.Ordinal).FirstOrDefault();
        Require(tradition is not null && magic.Authority.Spells.Count(
                CharacterCreationMagicResonanceFinalizationRules.HasValidOptionPayload) >= 7,
            "SETUP Mage missing contract: an explicitly selectable source-backed tradition and seven available spells are required.");
        return tradition!;
    }

    // The request specifies a tradition and language. This synthetic peer
    // must supply actual spell advice for the missing part of the build.
    private static CharacterCreationMagicResonanceOptionIdentity[] NativeMageSpellAdvice(
        CharacterCreationCompletionReviewInputs inputs)
    {
        string[] names = ["Heal", "Stunbolt", "Improved Invisibility", "Levitate", "Physical Barrier",
            "Increase Reflexes", "Detect Life, Extended", "Mana Barrier", "Analyze Device", "Magic Fingers",
            "Armor", "Silence", "Combat Sense", "Clairvoyance"];
        var spells = inputs.Magic.Authority.Spells.Where(row => row.Identity.Kind == CharacterCreationMagicResonanceKinds.Spell
                && row.IsEnabled && row.Blockers is { Count: 0 } && row.SourceAnchorIds.Count > 0
                && CharacterCreationMagicResonanceFinalizationRules.HasValidOptionPayload(row))
            .GroupBy(row => row.Identity).Where(group => group.Count() == 1).Select(group => group.Single())
            .Where(row => names.Contains(row.Name, StringComparer.Ordinal))
            .OrderBy(row => Array.IndexOf(names, row.Name)).ThenBy(row => row.Identity.SourceId, StringComparer.Ordinal)
            .Select(row => row.Identity).Take(7).ToArray();
        Require(spells.Length == 7, "SETUP Mage requires seven distinct, admitted spells from the active sources.");
        return spells;
    }

    private static CharacterCreationMagicResonanceCatalogOption[] ReviewedNativeMageSpells(
        CharacterCreationCompletionReviewInputs inputs, CompletionAssistantProposal proposal,
        CharacterCreationCompletionFinalizationProjection projection, CharacterCreationMagicResonanceCatalogOption tradition,
        NativeMageFoundation foundation)
    {
        Require(proposal.Intent.ArchetypeId == CompletionAssistantRules.Mage
            && proposal.Intent.PreferredTradition == tradition.Identity
            && proposal.Evaluation is { Outcome: CharacterCreationFoundationOutcomes.Success, Blockers.Count: 0, Value: not null }
            && proposal.Evaluation.Value.Review.Blockers.Count == 0
            && proposal.Evaluation.Value.Magic is { IsMagicComplete: true },
            "Mage requires genuine Core evaluation/Complete with the explicit source-backed tradition; no Apply is allowed.");
        var selected = proposal.Evaluation.Value!.Selections.MagicSelections;
        foreach (var grant in foundation.Grants)
            Require(projection.OrderedDeltas.Count(delta => delta.Kind == CharacterCreationFinalizationDeltaKinds.Skill
                && delta.TargetId == grant.SourceId && delta.TargetName == grant.CanonicalName
                && delta.AfterValue == grant.BaseRating.ToString(System.Globalization.CultureInfo.InvariantCulture)) == 1,
                "Mage Career review lost a granted skill or counted it twice.");
        var languages = proposal.Evaluation.Value.Review.Request.Selections.SkillAllocations
            .Where(row => row.IsNativeLanguage).ToArray();
        Require(languages is [{ Kind: CharacterCreationSkillKinds.Knowledge, Rating: null, SpecializationOptionId: null }]
            && languages[0].SourceSkillId == proposal.Intent.NativeLanguageSourceId
            && NativeMageSpellAdvice(inputs).ToHashSet().SetEquals(selected.Spells),
            "Mage must review the same native language and all seven spells proposed by the peer.");
        Require(selected.Tradition == tradition.Identity && selected.Tradition != inputs.Magic.Selections.Tradition
            && selected.Spells.Count == 7 && selected.Spells.Distinct().Count() == 7
            && selected.Spells.All(identity => !inputs.Magic.Selections.Spells.Contains(identity))
            && selected.Stream is null && selected.ComplexForms.Count == 0
            && selected.AdeptPowers.Count == 0 && selected.MysticAdeptPowerPoints == 0,
            "Mage missing contract: Complete must create seven distinct new spells and one tradition, with zero adept powers or split MAG.");
        var spells = selected.Spells.Select(identity => inputs.Magic.Authority.Spells.Single(row => row.Identity == identity)).ToArray();
        foreach (var option in spells.Append(tradition))
        {
            // Catalog presence alone is insufficient: the real successful Core
            // evaluation above must admit these exact selections as complete.
            Require(!string.IsNullOrWhiteSpace(option.Name)
                && CharacterCreationMagicResonanceFinalizationRules.HasValidOptionPayload(option),
                "Mage Core review selected an invalid source identity/payload.");
            var source = XElement.Parse(option.CanonicalSourceXml);
            Require(string.Equals(source.Element("id")?.Value, option.Identity.SourceId, StringComparison.OrdinalIgnoreCase)
                && source.Element("name")?.Value == option.Name
                && projection.OrderedDeltas.Count(delta => delta.Kind == CharacterCreationFinalizationDeltaKinds.MagicResonance
                    && delta.TargetId == option.Identity.SourceId && delta.TargetName == option.Name
                    && delta.BeforeValue != delta.AfterValue) == 1,
                "Mage Career review must bind each newly changed spell/tradition identity and name to its actual source.");
        }
        AssertNativeMageXml(projection.CharacterXml, spells, tradition, foundation);
        return spells;
    }

    private static void AssertNativeMageXml(string xml, IReadOnlyList<CharacterCreationMagicResonanceCatalogOption> spells,
        CharacterCreationMagicResonanceCatalogOption tradition, NativeMageFoundation foundation)
    {
        var root = XElement.Parse(xml);
        var savedSpells = root.Elements("spells").Elements("spell").ToArray();
        Require(CharacterCreationPrerequisiteAuthorityDigest.IsCanonical(foundation.PrioritiesDigest)
            && bool.TryParse(root.Element("magician")?.Value, out bool magician) && magician
            && bool.TryParse(root.Element("magenabled")?.Value, out bool magicEnabled) && magicEnabled
            && (!bool.TryParse(root.Element("adept")?.Value, out bool adept) || !adept)
            && spells.Count == 7 && savedSpells.Length == 7
            && root.Elements("tradition").Count() == 1
            && !root.Elements("powers").Elements("power").Any()
            && !root.Elements("complexforms").Elements("complexform").Any()
            && ((int?)root.Element("magsplitadept") is null or 0),
            "Mage XML lost its seven spells/one tradition or gained adept/Resonance selections.");
        foreach (var option in spells.Append(tradition))
        {
            var nodes = option.Identity == tradition.Identity ? root.Elements("tradition") : savedSpells;
            Require(nodes.Count(node => node.Element("sourceid")?.Value == option.Identity.SourceId
                && node.Element("name")?.Value == option.Name) == 1,
                "Mage XML changed a reviewed spell/tradition source identity or canonical name.");
        }
        var attributes = root.Elements("attributes").Elements("attribute").ToArray();
        Require(attributes.Count(row => row.Element("name")?.Value == "MAG" && (int?)row.Element("totalvalue") == 4) == 1
            && !attributes.Any(row => row.Element("name")?.Value == "MAGAdept" && (int?)row.Element("totalvalue") is > 0),
            "Mage XML must retain MAG 4 without a split adept Magic attribute.");
        var skills = root.Elements("newskills").Elements("skills").Elements("skill").ToArray();
        Require(foundation.Grants.Count == 2 && foundation.Grants.Select(grant => grant.SourceId).Distinct().Count() == 2,
            "Mage persistence requires two distinct actual priority skill grants.");
        foreach (var grant in foundation.Grants)
        {
            // Active-skill base and Karma are personal levels. The actual
            // priority grant is the separate Heritage SkillBase improvement.
            var grantRows = root.Elements("improvements").Elements("improvement").Where(row =>
                row.Element("improvementttype")?.Value == "SkillBase"
                && row.Element("improvementsource")?.Value == "Heritage"
                && row.Element("improvedname")?.Value == grant.CanonicalName).ToArray();
            Require(grant.BaseRating > 0 && grantRows.Length == 1
                && (int?)grantRows[0].Element("val") == grant.BaseRating
                && (int?)grantRows[0].Element("enabled") == 1
                && skills.Count(skill => skill.Element("suid")?.Value == grant.SourceId
                    && skill.Element("skillcategory")?.Value == grant.Category
                    && (int?)skill.Element("base") == 0 && (int?)skill.Element("karma") == 0) == 1,
                "Mage XML lost or double-counted a source-backed magical skill grant.");
        }
    }

    private static void AssertSavedNativeMage(WorkspaceStoredDocument stored, string reviewedXml,
        IReadOnlyList<CharacterCreationMagicResonanceCatalogOption> spells, CharacterCreationMagicResonanceCatalogOption tradition,
        NativeMageFoundation foundation, string originalKey, CharacterCreationFinalizationReceipt receipt)
    {
        var receipts = stored.Document.AuxiliaryState.CharacterCreationFinalizationReceipts?.ToArray();
        Require(stored.Document.Content == reviewedXml && stored.ContentRevision == receipt.ContentRevision
            && stored.SavedRevision == receipt.SavedRevision && receipts is { Length: 1 }
            && receipts[0].Receipt.ReceiptDigest == receipt.ReceiptDigest
            && receipts[0].Receipt.IdempotencyKeyDigest == CharacterCreationFinalizationDigest.ComputeIdempotencyKeyDigest(originalKey)
            && receipt.IdempotencyKeyDigest == CharacterCreationFinalizationDigest.ComputeIdempotencyKeyDigest(originalKey),
            "Mage reopen lost exact reviewed XML, the single committed revision or the original receipt/key.");
        AssertNativeMageXml(stored.Document.Content, spells, tradition, foundation);
    }

    // XML alone cannot authorize a Priority talent's Magic range. Request
    // the same proof as CharacterSheetDerivedQuery.Parse(saved, ...), using
    // the original archive each time, including on cold reopen.
    private static object CaptureSavedNativePriority(FileWorkspaceStore store, OwnerContextStamp owner,
        WorkspaceStoredDocument saved, ICharacterSourceDataResolver resolver)
    {
        const BindingFlags files = BindingFlags.Instance | BindingFlags.NonPublic;
        var path = (string)typeof(FileWorkspaceStore).GetMethod("TryGetPath", files)!
            .Invoke(store, [owner.Owner, saved.Id])!;
        using var recovery = (IDisposable?)typeof(FileWorkspaceStore).GetMethod("OpenSavedRuleSources", files)!
            .Invoke(store, [owner.Owner, saved.Id, path, saved, false])
            ?? throw new InvalidOperationException("Saved talent has no retained rule source workspace.");
        var proof = typeof(CharacterCreationCompletionPlanner).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationPriorityGrantAuthority3563", true)!;
        return proof.GetMethod("Capture", BindingFlags.Static | BindingFlags.NonPublic, null,
            [typeof(WorkspaceStoredDocument), typeof(ICharacterSourceDataResolver), typeof(ICharacterCreationRuleSourceRecovery)], null)!
            .Invoke(null, [saved, resolver, recovery])
            ?? throw new InvalidOperationException("Saved talent has no confirmed Priority history.");
    }

    private static void AssertNativeMageRetainedSources(FileWorkspaceStore store, OwnerContextStamp owner,
        WorkspaceStoredDocument stored, CharacterCreationCompletionReviewInputs inputs, string captureDigest,
        IReadOnlyList<CharacterCreationMagicResonanceCatalogOption> spells, CharacterCreationMagicResonanceCatalogOption tradition,
        NativeMageFoundation foundation)
    {
        // Restore only the immutable capture retained by this exact Apply. No live
        // resolver, service request, source re-export or second Apply can repair it.
        Require(stored.LocalHistory is not null && CharacterCreationFinalizationDigest.IsCanonical(captureDigest),
            "Mage missing contract: reviewed Apply must retain its exact rule-source capture.");
        string path = (string)typeof(FileWorkspaceStore).GetMethod("TryGetPath", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(store, [owner.Owner, stored.Id])!;
        string artifact = Path.Combine(Path.GetDirectoryName(path)!, ".retained-rule-sources", stored.Id.Value,
            stored.LocalHistory!.IncarnationId, captureDigest[7..] + ".bin");
        Require(File.Exists(artifact), "Mage offline reopen is missing the reviewed immutable rule-source capture.");
        Require(Chummer.Infrastructure.Xml.FileSystemCharacterSourceDataResolver.TryRestoreRuleSourceCapture(
                File.ReadAllBytes(artifact), captureDigest, out var capture) && capture is not null && capture.IntegrityDigest == captureDigest,
            "Mage offline reopen could not restore the exact retained source bytes.");
        var resolution = capture!.CreateExecutionResolution(CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4)
            ?? throw new InvalidOperationException("Mage retained source execution contract unavailable.");
        Require(resolution.EnablePurchaseSourceExecution() && resolution.EnableCompleteSkillCapSourceExecution()
            && resolution.EnableCandidateSourcebookSelection(), "Mage retained source execution refused.");
        var context = resolution.Resolver.TryCreateContext(inputs.OriginalCharacter!.RawCharacterXml);
        if (context is null || !context.TryResolveCreationMagicResonanceAuthority(out var authority))
            throw new InvalidOperationException("Mage retained Magic source authority unavailable offline.");
        Require(authority.PrerequisiteAuthorityDigest == foundation.AuthorityDigest,
            "Mage offline sources changed the actual priorities authority.");
        foreach (var expected in spells.Append(tradition))
        {
            var options = expected.Identity == tradition.Identity ? authority.Traditions : authority.Spells;
            Require(options.Count(option => option.Identity == expected.Identity && option.Name == expected.Name
                && option.SourceNodeDigest == expected.SourceNodeDigest
                && option.CanonicalSourceXml == expected.CanonicalSourceXml
                && CharacterCreationMagicResonanceFinalizationRules.HasValidOptionPayload(option)) == 1,
                "Mage offline sources lost a reviewed spell/tradition identity or exact definition.");
        }
    }

    private static string NativeSpecialistArchetype(NativeCompletionMagicFoundation foundation)
        => foundation.Talent switch
        {
            "Adept" => CharacterCreationMagicResonanceKinds.Adept,
            "Technomancer" => CharacterCreationMagicResonanceKinds.Technomancer,
            _ => throw new InvalidOperationException("SETUP unsupported specialist talent.")
        };

    private static void AssertNativeSpecialistPreparation(CompletionOodaPreparedContext prepared,
        NativeCompletionMagicFoundation foundation, NativeSpecialistChoices choices)
    {
        Require(prepared.Intent.ArchetypeId == NativeSpecialistArchetype(foundation)
            && prepared.Intent.NativeLanguageSourceId == choices.NativeLanguageSourceId
            && prepared.Intent.PreferredStream == choices.Stream && prepared.Intent.PreferredTradition is null
            && prepared.Intent.MaximumAdditionalPowerPointKarmaSpend == 0
            && prepared.AuthorizedBaseline.Skills.NativeLanguageSourceId == choices.NativeLanguageSourceId
            && CharacterCreationFinalizationDigest.Compute(NativeSpecialistChoicesFromSources(prepared.Inputs, foundation))
                == CharacterCreationFinalizationDigest.Compute(choices),
            "Specialist V5 preparation changed the source-backed language, stream, talent, grants or ability choices.");
    }

    private static void AssertNativeSpecialistRequest(CharacterCreationCompletionPlanRequest request,
        NativeSpecialistChoices choices)
    {
        Require(request.Skills.NativeLanguageSourceId == choices.NativeLanguageSourceId
            && request.Magic.RankedTraditions.Count == 0 && request.Magic.RankedSpells.Count == 0
            && request.Magic.RankedStreams.SequenceEqual(choices.Stream is { } stream ? new[] { stream } : [])
            && request.Magic.RankedComplexForms.SequenceEqual(choices.ComplexForms)
            && request.Magic.RankedAdeptPowers.SequenceEqual(choices.AdeptPowers.Select(power => power.Identity))
            && request.Magic.DesiredTotalMysticAdeptPowerPoints == 0,
            "Specialist advice/request lost its explicit source identities or language, or crossed talent families.");
    }

    private static CharacterCreationMagicResonanceCatalogOption[] NativeSpecialistOptions(
        IEnumerable<CharacterCreationMagicResonanceCatalogOption> catalog, NativeSpecialistChoices choices)
        => choices.ComplexForms.Concat(choices.AdeptPowers.Select(power => power.Identity))
            .Concat(choices.Stream is { } stream ? new[] { stream } : [])
            .Select(identity => catalog.Single(row => row.Identity == identity)).ToArray();

    private static void AssertNativeSpecialistGrantReview(IReadOnlyList<CharacterCreationSkillProjection> reviewed,
        NativeCompletionMagicFoundation foundation)
    {
        Require(foundation.Grants.Count == (foundation.Talent == "Technomancer" ? 3 : 1)
            && foundation.Grants.Select(grant => grant.SourceId).Distinct(StringComparer.Ordinal).Count() == foundation.Grants.Count
            && reviewed.Count(row => row.GrantedRating > 0) == foundation.Grants.Count,
            "Specialist grant review requires the exact distinct confirmed Priority C grant identities.");
        foreach (var grant in foundation.Grants)
        {
            var matches = reviewed.Where(row => row.SourceSkillId == grant.SourceId).ToArray();
            Require(matches.Length == 1 && matches[0].Kind == CharacterCreationSkillKinds.Active
                && matches[0].Name == grant.CanonicalName && !matches[0].IsNativeLanguage
                && matches[0].Rating == grant.BaseRating && matches[0].GrantedRating == grant.BaseRating
                && matches[0].EffectiveRating == grant.BaseRating && matches[0].SpecializationOptionId is null
                && matches[0].PointCost == 0 && matches[0].KarmaCost == 0 && matches[0].KarmaLevels == 0,
                "Specialist Core review lost, duplicated, substituted or charged for a confirmed free skill.");
        }
    }

    private static void VerifyNativeSpecialistGrantReviewGuards(IReadOnlyList<CharacterCreationSkillProjection> reviewed,
        NativeCompletionMagicFoundation foundation)
    {
        var grant = reviewed.Single(row => row.SourceSkillId == foundation.Grants[0].SourceId);
        var others = reviewed.Where(row => row.SourceSkillId != grant.SourceSkillId).ToArray();
        List<IReadOnlyList<CharacterCreationSkillProjection>> corruptions =
        [
            others, [.. reviewed, grant], [.. reviewed, grant with { SourceSkillId = "invented-grant" }]
        ];
        foreach (var changed in new[]
        {
            grant with { SourceSkillId = "invented-skill" },
            grant with { Kind = CharacterCreationSkillKinds.Knowledge },
            grant with { GrantedRating = 0 },
            grant with { PointCost = 1 },
            grant with { KarmaCost = 1 }
        }) corruptions.Add([.. others, changed]);
        foreach (var corrupted in corruptions)
        {
            bool rejected = false;
            try { AssertNativeSpecialistGrantReview(corrupted, foundation); }
            catch (InvalidOperationException) { rejected = true; }
            Require(rejected, "Specialist regression accepted a missing/duplicate/substituted grant or a point/Karma charge.");
        }
    }

    private static void AssertReviewedNativeSpecialist(CharacterCreationCompletionReviewInputs inputs,
        CompletionAssistantProposal proposal, CharacterCreationCompletionFinalizationProjection projection,
        NativeCompletionMagicFoundation foundation, NativeSpecialistChoices choices)
    {
        Require(proposal.Intent.ArchetypeId == NativeSpecialistArchetype(foundation)
            && proposal.Intent.NativeLanguageSourceId == choices.NativeLanguageSourceId
            && proposal.Intent.PreferredStream == choices.Stream && proposal.Intent.PreferredTradition is null
            && proposal.Intent.MaximumAdditionalPowerPointKarmaSpend == 0
            && proposal.Evaluation is { Outcome: CharacterCreationFoundationOutcomes.Success, Blockers.Count: 0, Value: not null }
            && proposal.Evaluation.Value.Review.Blockers.Count == 0
            && proposal.Evaluation.Value.Review.Skills is not null
            && proposal.Evaluation.Value.Magic is { IsMagicComplete: true },
            "Specialist requires genuine successful Core review and complete Magic before the first Apply.");
        AssertNativeSpecialistRequest(proposal.Request, choices);
        var plan = proposal.Evaluation.Value!;
        var selected = plan.Selections.MagicSelections;
        Require(selected.Tradition is null && selected.Spells.Count == 0 && selected.MysticAdeptPowerPoints == 0
            && selected.Stream == choices.Stream
            && selected.ComplexForms.Count == choices.ComplexForms.Count
            && selected.ComplexForms.Distinct().Count() == choices.ComplexForms.Count
            && selected.ComplexForms.ToHashSet().SetEquals(choices.ComplexForms)
            && selected.AdeptPowers.Count == choices.AdeptPowers.Count
            && selected.AdeptPowers.Select(row => row.Identity).Distinct().Count() == choices.AdeptPowers.Count
            && selected.AdeptPowers.ToHashSet().SetEquals(choices.AdeptPowers)
            && CharacterCreationMagicResonanceDigest.Compute(selected)
                == CharacterCreationMagicResonanceDigest.Compute(plan.Review.Request.Selections.MagicSelections),
            "Specialist Complete must review every proposed ability/level and stream exactly once without cross-family selections.");
        var reviewedSkills = plan.Review.Skills!.Skills;
        AssertNativeSpecialistGrantReview(reviewedSkills, foundation);
        VerifyNativeSpecialistGrantReviewGuards(reviewedSkills, foundation);
        var allocations = plan.Review.Request.Selections.SkillAllocations;
        Require(CharacterCreationFinalizationDigest.Compute(allocations)
                == CharacterCreationFinalizationDigest.Compute(plan.Selections.SkillAllocations)
            && foundation.Grants.All(grant => allocations.Count(row => row.Kind == CharacterCreationSkillKinds.Active
                && row.SourceSkillId == grant.SourceId && row.Rating == grant.BaseRating
                && !row.IsNativeLanguage && row.SpecializationOptionId is null) == 1),
            "Specialist final selections lost the reviewed free skill identities or ratings.");
        var languages = allocations.Where(row => row.IsNativeLanguage).ToArray();
        Require(languages is [{ Kind: CharacterCreationSkillKinds.Knowledge, Rating: null, SpecializationOptionId: null }]
            && languages[0].SourceSkillId == choices.NativeLanguageSourceId
            && reviewedSkills.Count(row => row.IsNativeLanguage) == 1
            && reviewedSkills.Count(row => row.IsNativeLanguage && row.SourceSkillId == choices.NativeLanguageSourceId
                && row.Kind == CharacterCreationSkillKinds.Knowledge && row.PointCost == 0 && row.KarmaCost == 0) == 1,
            "Specialist review must select exactly the explicitly requested free native language.");
        foreach (var grant in foundation.Grants)
        {
            var changes = projection.OrderedDeltas.Where(delta => delta.Kind == CharacterCreationFinalizationDeltaKinds.Skill
                && delta.TargetId == grant.SourceId).ToArray();
            Require(changes.Length == 1 && changes[0].TargetName == grant.CanonicalName
                && changes[0].AfterValue == grant.BaseRating.ToString(System.Globalization.CultureInfo.InvariantCulture)
                && changes[0].KarmaCost == 0 && changes[0].NuyenCost == 0,
                "Specialist Career review lost, duplicated or charged for a free skill delta.");
        }
        var catalog = inputs.Magic.Authority;
        var options = NativeSpecialistOptions(catalog.Streams.Concat(catalog.ComplexForms).Concat(catalog.AdeptPowers), choices);
        Require(options.Length == 4 && options.Select(row => row.Identity).Distinct().Count() == 4
            && (foundation.Talent == "Technomancer"
                ? choices.Stream is not null && choices.ComplexForms.Count == 3 && choices.AdeptPowers.Count == 0
                : choices.Stream is null && choices.ComplexForms.Count == 0 && choices.AdeptPowers.Count == 4
                    && choices.AdeptPowers.Sum(power => options.Single(row => row.Identity == power.Identity).PointCost * power.Levels) == 4m),
            "Specialist review must fill its source RES 3 / three-form budget or exactly four pure-Adept PP without Karma purchase.");
        foreach (var option in options)
        {
            Require(option.IsEnabled && option.Blockers.Count == 0 && option.SourceAnchorIds.Count > 0
                && CharacterCreationMagicResonanceFinalizationRules.HasValidOptionPayload(option),
                "Specialist Core review selected an unavailable or invalid ability/stream source payload.");
            var source = XElement.Parse(option.CanonicalSourceXml);
            var changes = projection.OrderedDeltas.Where(delta => delta.Kind == CharacterCreationFinalizationDeltaKinds.MagicResonance
                && delta.TargetId == option.Identity.SourceId).ToArray();
            Require(string.Equals(source.Element("id")?.Value, option.Identity.SourceId, StringComparison.OrdinalIgnoreCase)
                && source.Element("name")?.Value == option.Name
                && changes.Length == 1 && changes[0].DeltaId == option.Identity.Kind + ":" + option.Identity.SourceId
                && changes[0].TargetName == option.Name && changes[0].BeforeValue != changes[0].AfterValue
                && changes[0].KarmaCost == 0 && changes[0].NuyenCost == 0
                && option.SourceAnchorIds.All(anchor => changes[0].SourceAnchorIds.Contains(anchor)),
                "Specialist Career review must bind each new ability/stream delta to its exact source, canonical name and zero Karma/nuyen cost.");
            if (option.Identity.Kind == CharacterCreationMagicResonanceKinds.AdeptPower)
            {
                int levels = choices.AdeptPowers.Single(power => power.Identity == option.Identity).Levels;
                // The review delta names the power. The XML checks below also verify its numeric rating.
                string expectedSelection = levels == 1
                    ? option.Name
                    : option.Name + " × " + levels.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Require(option.PointCost > 0 && levels > 0 && levels <= option.MaximumLevels && levels <= 4
                    && changes[0].BeforeValue is null && changes[0].AfterValue == expectedSelection,
                    "Pure Adept review changed a legal source-priced power level or used a split-Magic budget.");
            }
        }
        AssertNativeSpecialistXml(projection.CharacterXml, inputs, foundation, choices);
    }

    private static void AssertSavedNativeSpecialist(WorkspaceStoredDocument stored, string reviewedXml,
        CharacterCreationCompletionReviewInputs inputs, NativeCompletionMagicFoundation foundation,
        NativeSpecialistChoices choices, string originalKey, CharacterCreationFinalizationReceipt receipt)
    {
        var receipts = stored.Document.AuxiliaryState.CharacterCreationFinalizationReceipts?.ToArray();
        Require(stored.Document.Content == reviewedXml && stored.ContentRevision == receipt.ContentRevision
            && stored.SavedRevision == receipt.SavedRevision && receipts is { Length: 1 }
            && receipts[0].Receipt.ReceiptDigest == receipt.ReceiptDigest
            && receipts[0].Receipt.RawCharacterXmlDigest == receipt.RawCharacterXmlDigest
            && receipt.RawCharacterXmlDigest == CharacterCreationFinalizationProjector.ComputeRawCharacterXmlDigest(reviewedXml)
            && receipts[0].Receipt.IdempotencyKeyDigest == CharacterCreationFinalizationDigest.ComputeIdempotencyKeyDigest(originalKey)
            && receipt.IdempotencyKeyDigest == CharacterCreationFinalizationDigest.ComputeIdempotencyKeyDigest(originalKey),
            "Specialist reopen lost exact reviewed bytes, the single committed revision or the original receipt/key.");
        AssertNativeSpecialistXml(stored.Document.Content, inputs, foundation, choices);
    }

    private static void AssertNativeSpecialistRetainedSources(FileWorkspaceStore store, OwnerContextStamp owner,
        WorkspaceStoredDocument stored, CharacterCreationCompletionReviewInputs inputs, string captureDigest,
        NativeCompletionMagicFoundation foundation, NativeSpecialistChoices choices)
    {
        Require(stored.LocalHistory is not null && CharacterCreationFinalizationDigest.IsCanonical(captureDigest),
            "Specialist reviewed Apply must retain its exact rule-source capture.");
        string path = (string)typeof(FileWorkspaceStore).GetMethod("TryGetPath", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(store, [owner.Owner, stored.Id])!;
        string artifact = Path.Combine(Path.GetDirectoryName(path)!, ".retained-rule-sources", stored.Id.Value,
            stored.LocalHistory!.IncarnationId, captureDigest[7..] + ".bin");
        Require(File.Exists(artifact), "Specialist cold reopen is missing its immutable reviewed rule-source capture.");
        Require(Chummer.Infrastructure.Xml.FileSystemCharacterSourceDataResolver.TryRestoreRuleSourceCapture(
                File.ReadAllBytes(artifact), captureDigest, out var capture) && capture is not null && capture.IntegrityDigest == captureDigest,
            "Specialist offline reopen could not restore the exact retained source bytes.");
        var resolution = capture!.CreateExecutionResolution(CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4)
            ?? throw new InvalidOperationException("Specialist retained source execution contract unavailable.");
        Require(resolution.EnablePurchaseSourceExecution() && resolution.EnableCompleteSkillCapSourceExecution()
            && resolution.EnableCandidateSourcebookSelection(), "Specialist retained source execution refused.");
        var context = resolution.Resolver.TryCreateContext(inputs.OriginalCharacter!.RawCharacterXml);
        if (context is null || !context.TryResolveCreationMagicResonanceAuthority(out var authority))
            throw new InvalidOperationException("Specialist retained Magic source authority unavailable offline.");
        Require(authority.PrerequisiteAuthorityDigest == foundation.AuthorityDigest,
            "Specialist offline sources changed the confirmed talent/grant Priority authority.");
        var restored = NativeSpecialistOptions(authority.Streams.Concat(authority.ComplexForms).Concat(authority.AdeptPowers), choices);
        var original = inputs.Magic.Authority;
        foreach (var expected in NativeSpecialistOptions(original.Streams.Concat(original.ComplexForms).Concat(original.AdeptPowers), choices))
            Require(restored.Count(option => option.Identity == expected.Identity && option.Name == expected.Name
                && option.SourceNodeDigest == expected.SourceNodeDigest && option.CanonicalSourceXml == expected.CanonicalSourceXml
                && option.PointCost == expected.PointCost && option.MaximumLevels == expected.MaximumLevels
                && option.SourceAnchorIds.SequenceEqual(expected.SourceAnchorIds)
                && CharacterCreationMagicResonanceFinalizationRules.HasValidOptionPayload(option)) == 1,
                "Specialist offline sources lost a reviewed ability/stream identity, exact definition, cost or level cap.");
    }

    private sealed record NativePistolSource(string OptionId, string SourceId, string SourceNodeXml);
    private sealed record NativeSamuraiEquipment(NativePistolSource Weapon, string AmmunitionSourceId);

    private static bool NativeSamuraiPistolIsAdequate(string sourceXml)
    {
        var source = XElement.Parse(sourceXml);
        string damage = source.Element("damage")?.Value ?? string.Empty;
        return source.Element("category")?.Value == "Light Pistols"
            && (source.Element("useskill")?.Value is null or "" or "Pistols")
            && damage.EndsWith("P", StringComparison.Ordinal)
            && int.TryParse(damage[..^1], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int rating) && rating >= 6;
    }

    private static NativePistolSource NativeQualityPistolFromSources(CharacterCreationCompletionReviewInputs inputs,
        NativeCompletionRole? role)
    {
        var weapon = inputs.Loadout?.Authority.Options.Where(row => row.IsSelectable
                && CharacterCreationLoadoutRules.IsValidOption(row) && row.PricingIsExact && row.AvailabilityIsExact
                && row.Blockers.Count == 0 && row.UnitCost > 0m && row.Kind == CharacterCreationLoadoutKinds.Weapon
                && row.Category == "Light Pistols" && !XElement.Parse(row.SourceNodeXml).Elements("accessories").Any()
                && (role != NativeCompletionRole.StreetSamurai || NativeSamuraiPistolIsAdequate(row.SourceNodeXml)))
            .OrderBy(row => row.UnitCost).ThenBy(row => row.OptionId, StringComparer.Ordinal).FirstOrDefault();
        Require(weapon is not null, "SETUP no exact selectable light pistol; Samurai requires a compatible firearm with at least 6P damage.");
        return new(weapon!.OptionId, weapon.SourceId.ToString(), weapon.SourceNodeXml);
    }

    private sealed record NativeSkillRoleRequest(NativeCompletionRole Role, string NativeLanguageSourceId,
        string SkillSourceId, string SkillName, NativeSamuraiEquipment? Equipment)
    {
        internal string ArchetypeId => Role == NativeCompletionRole.Face
            ? CompletionAssistantRules.Face : CompletionAssistantRules.StreetSamurai;
        internal CharacterCreationSkillCompletionRatingTarget Target
            => new(CharacterCreationSkillKinds.Active, SkillSourceId, 1);
    }

    private static NativeSkillRoleRequest NativeSkillRoleRequestFromSources(CharacterCreationCompletionReviewInputs inputs,
        NativeCompletionRole role)
    {
        Require(role is NativeCompletionRole.Face or NativeCompletionRole.StreetSamurai, "SETUP unsupported skill role.");
        Require(inputs.Skills.Allocations.Count == 0 && inputs.Skills.GroupAllocations.Count == 0,
            "SETUP skill role requires missing Skills; no purchased skill or native language may be preseeded.");
        var native = inputs.Skills.Authority.KnowledgeSkills.Where(source => source.CanBeNativeLanguage)
            .OrderBy(source => source.SourceSkillId, StringComparer.Ordinal).FirstOrDefault();
        string archetype = role == NativeCompletionRole.Face ? CompletionAssistantRules.Face : CompletionAssistantRules.StreetSamurai;
        var equipment = role == NativeCompletionRole.StreetSamurai
            ? new NativeSamuraiEquipment(NativeQualityPistolFromSources(inputs, role),
                inputs.Lifestyles.Gear.State.Authority.Options.Single(row => row.Name == "Ammo: Regular Ammo"
                    && row.IsSelectable && row.PricingIsExact && row.AvailabilityIsExact
                    && row.Blockers.Count == 0 && row.PackageCost > 0m).SourceId.ToString()) : null;
        var roleIds = CompletionOodaRoleGoals.ForArchetype(archetype)
            .SelectMany(goal => goal.AlternativeSkillIds).ToHashSet(StringComparer.Ordinal);
        // Use the same role/source availability intersection as the native primary-skill picker.
        var skill = inputs.Skills.Authority.ActiveSkills.Where(source =>
                (role == NativeCompletionRole.Face ? source.Name is "Con" or "Etiquette" or "Negotiation"
                    : source.Name == "Pistols")
                && roleIds.Contains(source.SourceSkillId)
                && CharacterCreationSkillsAccessRules.IsSkillAvailable(inputs.Skills.Authority, source.SourceSkillId)
                && (!source.RequiresGroundMovement || inputs.Skills.MovementCapability.Ground)
                && (!source.RequiresSwimMovement || inputs.Skills.MovementCapability.Swim)
                && (!source.RequiresFlyMovement || inputs.Skills.MovementCapability.Fly))
            .OrderBy(source => source.Name == "Negotiation" ? 0 : 1)
            .ThenBy(source => source.SourceSkillId, StringComparer.Ordinal).FirstOrDefault();
        Require(native is not null && skill is not null,
            "SETUP role requires an offered language and available role-goal/source skill; Samurai requires Pistols for its light pistol.");
        Require(inputs.Skills.Authority.KnowledgeSkills.Count(source => source.SourceSkillId == native!.SourceSkillId) == 1
            && inputs.Skills.Authority.ActiveSkills.Count(source => source.SourceSkillId == skill!.SourceSkillId) == 1,
            "SETUP Role source identities must be unambiguous.");
        return new(role, native!.SourceSkillId, skill!.SourceSkillId, skill!.Name, equipment);
    }

    private static void AssertNativeSkillRolePreparation(CompletionOodaPreparedContext prepared, NativeSkillRoleRequest request)
    {
        Require(NativeSkillRoleRequestFromSources(prepared.Inputs, request.Role) == request
            && prepared.Intent.ArchetypeId == request.ArchetypeId
            && prepared.Intent.RolePriority is { Kind: CompletionRolePriorityKind.PrimarySkill } priority
            && priority.SourceSkillId == request.SkillSourceId
            && prepared.Intent.NativeLanguageSourceId == request.NativeLanguageSourceId
            && prepared.AuthorizedBaseline.Skills.NativeLanguageSourceId == request.NativeLanguageSourceId,
            "Role missing-only preparation lost the source-backed language or primary skill request.");
    }

    private sealed record NativeReviewedRoleSkill(string SourceSkillId, string Name, string Category, int Rating);

    private static NativeReviewedRoleSkill[] ReviewedNativeRoleSkills(CharacterCreationCompletionReviewInputs inputs,
        CompletionAssistantProposal proposal, CharacterCreationCompletionFinalizationProjection projection, NativeSkillRoleRequest request)
    {
        Require(proposal.Intent.ArchetypeId == request.ArchetypeId
            && proposal.Intent.RolePriority is { Kind: CompletionRolePriorityKind.PrimarySkill } priority
            && priority.SourceSkillId == request.SkillSourceId
            && proposal.Intent.NativeLanguageSourceId == request.NativeLanguageSourceId
            && proposal.Request.Skills.Targets.Contains(request.Target),
            "Role route lost its source-backed language, primary active skill or positive target before Core review.");
        Require(proposal.Evaluation is { Outcome: CharacterCreationFoundationOutcomes.Success, Blockers.Count: 0, Value: not null }
            && proposal.Evaluation.Value.Review.Blockers.Count == 0,
            "Role requires a successful real Core evaluation, not an archetype label or advice target.");
        var allocations = proposal.Evaluation.Value!.Review.Request.Selections.SkillAllocations;
        Require(allocations.Count(allocation => allocation.IsNativeLanguage) == 1
            && allocations.Any(allocation => allocation.SourceSkillId == request.NativeLanguageSourceId
                && allocation.Kind == CharacterCreationSkillKinds.Knowledge && allocation.IsNativeLanguage
                && allocation.Rating is null && allocation.SpecializationOptionId is null),
            "Role Core review lost the requested source-backed native language.");
        var skills = allocations
            .Where(allocation => allocation.Kind == CharacterCreationSkillKinds.Active && allocation.Rating > 0)
            .Join(inputs.Skills.Authority.ActiveSkills.Where(source => request.Role == NativeCompletionRole.Face
                    ? source.Name is "Con" or "Etiquette" or "Negotiation" : source.SourceSkillId == request.SkillSourceId),
                allocation => allocation.SourceSkillId, source => source.SourceSkillId,
                (allocation, source) => new NativeReviewedRoleSkill(source.SourceSkillId, source.Name, source.Category, allocation.Rating!.Value),
                StringComparer.Ordinal).ToArray();
        Require(skills.Any(skill => skill.SourceSkillId == request.SkillSourceId && skill.Name == request.SkillName),
            "Role regression: real Core review did not allocate the requested source-backed active skill. "
            + "Missing-only ResultExecutionV5 must authorize and evaluate the positive Skills advice target; no Apply is allowed.");
        Require(skills.Select(skill => skill.SourceSkillId).Distinct(StringComparer.Ordinal).Count() == skills.Length,
            "Role review contains ambiguous active skill source identities.");
        foreach (var skill in skills)
        {
            // Priority stores active skill identity by source GUID. Core binds
            // the name and final rating in the same reviewed skill delta.
            var changes = projection.OrderedDeltas.Where(delta => delta.Kind == CharacterCreationFinalizationDeltaKinds.Skill
                && delta.TargetId == skill.SourceSkillId).ToArray();
            Require(changes.Length == 1 && changes[0].TargetName == skill.Name
                && changes[0].AfterValue == skill.Rating.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "Role review must bind each requested active skill's canonical name, source and exact active rating.");
        }
        if (request.Role == NativeCompletionRole.StreetSamurai)
        {
            Require(proposal.Request.Skills.Targets.SequenceEqual(new[] { request.Target })
                && skills is [{ Rating: 1 }] && skills[0].SourceSkillId == request.SkillSourceId
                && allocations.Count(row => row.Kind == CharacterCreationSkillKinds.Active && row.Rating > 0) == 1,
                "Samurai requires exactly its positive paid firearm-skill target in real Core review.");
            AssertNativeSamuraiEquipment(projection.CharacterXml, request);
            var review = proposal.Evaluation.Value.Review;
            Require(review.Loadout?.Lines.Count(line => line.Kind == CharacterCreationLoadoutKinds.Weapon
                    && line.SourceId.ToString() == request.Equipment!.Weapon.SourceId) == 1
                && review.Ammunition is { IsReady: true } ammunition
                && ammunition.Weapons.Count == 1 && ammunition.Weapons[0].LoadedRounds == 1
                && ammunition.Ammunition.Count == 1 && ammunition.Ammunition[0].TotalRounds == 30
                && ammunition.Ammunition[0].AvailableRounds == 29
                && ammunition.Ammunition[0].DamageModifier == 0 && ammunition.Ammunition[0].ArmorPenetrationModifier == 0,
                "Samurai Core review must conserve 30 matching regular rounds: one loaded and 29 available.");
        }
        AssertNativeRoleSkills(projection.CharacterXml, skills);
        return skills;
    }

    private static void AssertNativeRoleSkills(string xml, IReadOnlyList<NativeReviewedRoleSkill> reviewed)
    {
        var skills = XElement.Parse(xml).Element("newskills")?.Element("skills")?.Elements("skill").ToArray() ?? [];
        Require(reviewed.Count > 0, "Role persistence requires a concrete reviewed active allocation.");
        foreach (var expected in reviewed)
        {
            Require(Guid.TryParseExact(expected.SourceSkillId, "D", out Guid source) && source != Guid.Empty,
                "Role review lacks a canonical source identity.");
            var matches = skills.Where(skill => skill.Elements("suid").Any(id =>
                Guid.TryParse(id.Value, out Guid candidate) && candidate == source)).ToArray();
            Require(matches.Length == 1
                && matches[0].Elements("suid").Single().Value == source.ToString("D")
                && matches[0].Elements("isknowledge").Single().Value == "false"
                && matches[0].Elements("skillcategory").Single().Value == expected.Category
                && !matches[0].Elements("name").Any()
                && matches[0].Elements("base").Count() == 1 && matches[0].Elements("karma").Count() == 1
                && int.TryParse(matches[0].Element("base")?.Value, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int baseRating) && baseRating >= 0
                && int.TryParse(matches[0].Element("karma")?.Value, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int karmaRating) && karmaRating >= 0
                && (long)baseRating + karmaRating == expected.Rating,
                "Role reviewed source identity and exact active rating are absent from the Career XML.");
        }
    }

    private static void AssertNativeSamuraiEquipment(string xml, NativeSkillRoleRequest request)
    {
        Require(request.Equipment is not null && request.SkillName == "Pistols",
            "Samurai requires the source-backed skill matching its committed firearm.");
        var equipment = request.Equipment!;
        var root = XElement.Parse(xml);
        var weapons = root.Element("weapons")?.Elements("weapon").ToArray() ?? [];
        var ammunition = root.Element("gears")?.Elements("gear").Where(row =>
            row.Element("sourceid")?.Value == equipment.AmmunitionSourceId).ToArray() ?? [];
        Require(weapons.Length == 1 && weapons[0].Element("sourceid")?.Value == equipment.Weapon.SourceId
            && weapons[0].Element("name")?.Value == XElement.Parse(equipment.Weapon.SourceNodeXml).Element("name")?.Value
            && NativeSamuraiPistolIsAdequate(weapons[0].ToString(SaveOptions.DisableFormatting))
            && ammunition.Length == 1 && ammunition[0].Element("name")?.Value == "Ammo: Regular Ammo",
            "Samurai review/reopen lost its adequate Pistols firearm or matching ammunition source identity.");
    }

    private static void AssertSavedNativeSkillRole(WorkspaceStoredDocument stored, string reviewedXml,
        IReadOnlyList<NativeReviewedRoleSkill> reviewed, string originalKey, CharacterCreationFinalizationReceipt receipt,
        NativeSkillRoleRequest request)
    {
        var receipts = stored.Document.AuxiliaryState.CharacterCreationFinalizationReceipts?.ToArray();
        Require(stored.Document.Content == reviewedXml && stored.ContentRevision == receipt.ContentRevision
            && stored.SavedRevision == receipt.SavedRevision && receipts is { Length: 1 }
            && receipts[0].Receipt.ReceiptDigest == receipt.ReceiptDigest
            && receipts[0].Receipt.IdempotencyKeyDigest == CharacterCreationFinalizationDigest.ComputeIdempotencyKeyDigest(originalKey)
            && receipt.IdempotencyKeyDigest == CharacterCreationFinalizationDigest.ComputeIdempotencyKeyDigest(originalKey),
            "Role reopen lost exact reviewed bytes, the single committed revision or the original receipt/key.");
        AssertNativeRoleSkills(stored.Document.Content, reviewed);
        if (request.Role == NativeCompletionRole.StreetSamurai)
            AssertNativeSamuraiEquipment(stored.Document.Content, request);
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
        bool keepAnotherQuality = false, bool equipCandidate = false, NativeSkillRoleRequest? skillRequest = null,
        NativeSpecialistChoices? specialistChoices = null)
    {
        Require(skillRequest is null || equipCandidate && !suggestNewQuality,
            "SETUP skill-role advice belongs only to the equipped missing-Skills journey.");
        Require(specialistChoices is null || equipCandidate && !suggestNewQuality && skillRequest is null,
            "SETUP specialist advice belongs only to its complete equipped Quality journey.");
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
                var refusal = CompletionOodaRuntime.ValidateAdviceCandidate(inputs, intent, prepared.AuthorizedBaseline,
                    scope, parsed!);
                Require(refusal is null, skillRequest is null
                    ? "SETUP hosted advice exceeded the actual request's edit permissions."
                    : "Role missing-Skills candidate failed ResultExecutionV5 ValidateAdviceCandidate permission validation.");
                if (skillRequest is not null)
                    Require(parsed!.Request.Skills.Targets.SequenceEqual(new[] { skillRequest.Target })
                        && parsed.Request.Skills.NativeLanguageSourceId == skillRequest.NativeLanguageSourceId,
                        "Role advice reader lost the positive active target or source-backed language.");
                if (specialistChoices is not null) AssertNativeSpecialistRequest(parsed!.Request, specialistChoices);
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
                    ? HostedDraftQualityDecision(prepared!, row.ScopeDigest, [], skillRequest, specialistChoices)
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
        string scopeDigest, IReadOnlyList<string> additionalQualityOptionIds, NativeSkillRoleRequest? skillRequest = null,
        NativeSpecialistChoices? specialistChoices = null)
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
        if (skillRequest is not null)
        {
            AssertNativeSkillRolePreparation(prepared, skillRequest);
            // Explicit synthetic advice for missing Skills, not a preseeded purchase.
            // ReadCandidate must authorize it; fresh Core quote/review must prove legality.
            choices["skillTargets"] = JsonSerializer.SerializeToNode(new[] { skillRequest.Target }, RoundTestJson);
        }
        choices["nativeLanguageSourceId"] = JsonSerializer.SerializeToNode(baseline.Skills.NativeLanguageSourceId, RoundTestJson);
        choices["rankedTraditions"] = JsonSerializer.SerializeToNode(baseline.Magic.RankedTraditions, RoundTestJson);
        choices["rankedStreams"] = JsonSerializer.SerializeToNode(baseline.Magic.RankedStreams, RoundTestJson);
        var rankedSpells = prepared.Intent.ArchetypeId == CompletionAssistantRules.Mage
            ? NativeMageSpellAdvice(prepared.Inputs) : baseline.Magic.RankedSpells;
        choices["rankedSpells"] = JsonSerializer.SerializeToNode(rankedSpells, RoundTestJson);
        choices["rankedComplexForms"] = JsonSerializer.SerializeToNode(baseline.Magic.RankedComplexForms, RoundTestJson);
        choices["rankedAdeptPowers"] = JsonSerializer.SerializeToNode(baseline.Magic.RankedAdeptPowers, RoundTestJson);
        choices["desiredTotalMysticAdeptPowerPoints"] = JsonSerializer.SerializeToNode(
            baseline.Magic.DesiredTotalMysticAdeptPowerPoints, RoundTestJson);
        if (specialistChoices is not null)
        {
            // Explicit synthetic advice from the confirmed C fixture's source choices.
            // The request reader, fresh Core quote and final review must each admit it.
            choices["nativeLanguageSourceId"] = JsonSerializer.SerializeToNode(specialistChoices.NativeLanguageSourceId, RoundTestJson);
            choices["rankedTraditions"] = new JsonArray();
            choices["rankedSpells"] = new JsonArray();
            choices["rankedStreams"] = JsonSerializer.SerializeToNode(
                specialistChoices.Stream is { } stream ? new[] { stream } : [], RoundTestJson);
            choices["rankedComplexForms"] = JsonSerializer.SerializeToNode(specialistChoices.ComplexForms, RoundTestJson);
            choices["rankedAdeptPowers"] = JsonSerializer.SerializeToNode(
                specialistChoices.AdeptPowers.Select(power => power.Identity).ToArray(), RoundTestJson);
            choices["desiredTotalMysticAdeptPowerPoints"] = 0;
        }
        choices["totalKarmaInvestment"] = baseline.TotalKarmaInvestment;
        choices["startingLifestyleId"] = JsonSerializer.SerializeToNode(baseline.StartingLifestyleId, RoundTestJson);
        choices["additionalQualityOptionIds"] = JsonSerializer.SerializeToNode(additionalQualityOptionIds, RoundTestJson);
        // Actual evaluated purchases and an explicit initial load establish equipment coverage.
        // The fresh full Core quote still decides affordability alongside the suggested quality.
        var loadout = (prepared.Inputs.Loadout
            ?? throw new InvalidOperationException("SETUP hosted draft has no loadout catalog.")).Authority.Options
            .Where(row => row.IsSelectable && CharacterCreationLoadoutRules.IsValidOption(row)
                && row.PricingIsExact && row.AvailabilityIsExact && row.Blockers.Count == 0 && row.UnitCost > 0m);
        var weapon = NativeQualityPistolFromSources(prepared.Inputs, skillRequest?.Role);
        var armor = loadout.Where(row => row.Kind == CharacterCreationLoadoutKinds.Armor
                && int.TryParse(XElement.Parse(row.SourceNodeXml).Element("armor")?.Value, out int rating) && rating >= 6)
            .OrderBy(row => row.UnitCost).ThenBy(row => row.OptionId, StringComparer.Ordinal).FirstOrDefault()
            ?? throw new InvalidOperationException("SETUP hosted draft has no exact selectable armor with rating at least six.");
        var ammunition = prepared.Inputs.Lifestyles.Gear.State.Authority.Options.Single(row => row.Name == "Ammo: Regular Ammo"
            && row.IsSelectable && row.PricingIsExact && row.AvailabilityIsExact && row.Blockers.Count == 0 && row.PackageCost > 0m);
        if (skillRequest?.Equipment is { } equipment)
            Require(weapon == equipment.Weapon && ammunition.SourceId.ToString() == equipment.AmmunitionSourceId,
                "Samurai advice changed the role-compatible firearm or ammunition source selected from actual inputs.");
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
