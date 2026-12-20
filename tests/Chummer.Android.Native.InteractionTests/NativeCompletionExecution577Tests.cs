using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Desktop.Runtime;
using Chummer.Infrastructure.Workspaces;
using Chummer.Infrastructure.Xml;
using Chummer.Presentation.Creation;
using Chummer.Run.Contracts.Completion;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    // AUTHORED, UNEXECUTED. Real admission, signer, owner leases and synchronous
    // adapter. Only the terminal HTTP response and monotonic clock are synthetic.
    internal static async Task RunNativeCompletionLifetime1494Async()
    {
        Console.WriteLine("START native1494:phase-lifetime");
        await Native1494PhaseBoundariesAsync();
        await Native1494LateCallbackExpiryAsync();
        foreach (string failure in new[] { "expiry", "unknown", "selection", "cancel", "binding", "transition" })
            await Native1494FailedPhaseAsync(failure);
        await Native564FreshLeaseAsync();
        await Native564CredentialAbaAsync();
        await Native564InvalidResponsesAsync();
        await Native564ExhaustionAsync();
        Console.WriteLine("PASS native1494:phase-lifetime");
    }

    private static async Task Native1494PhaseBoundariesAsync()
    {
        ContinuationAccountFixture? captured = null;
        int reads = 0, signatures = 0;
        var requests = new HashSet<string>();
        using var fixture = new ContinuationAccountFixture(() => new AndroidNativeCampaignHttpTransport(
            new Native1154SignedHandler(captured!, (request, _) =>
            {
                reads++;
                Require(requests.Add(request.RequestId), "A phase reused an earlier request identity.");
                return Native564Json(Native551Response(request) with { Schema = request.Schema });
            })));
        captured = fixture;
        await fixture.LinkAsync("subject", "native1494-phases");
        fixture.Keys.BeforeRelease = async () =>
        {
            Require(!fixture.Account.OwnerAuthority.IsLeaseHeldOnCurrentThread, "Signing started under an owner lease.");
            await Task.Yield();
            Require(!fixture.Account.OwnerAuthority.IsLeaseHeldOnCurrentThread, "Signing resumed under an owner lease.");
            Interlocked.Increment(ref signatures);
        };
        var owner = fixture.Owner.Capture();
        var clock = new Native1494Clock();
        var phases = new RunnerSessionCoordinator.NativeCompletionPreparationCampaign(fixture.Account, owner,
            CompletionOpen(fixture).Open!.Selection, Native551Identity(owner), static () => true, clock);
        var retained = new List<CharacterCreationCampaignExecutionContext>();
        CharacterCreationCampaignBinding? binding = null;
        foreach (var phase in new[] { CharacterCreationCampaignPhase.Preparation, CharacterCreationCampaignPhase.Review,
            CharacterCreationCampaignPhase.Preparation, CharacterCreationCampaignPhase.Review })
        {
            // Expensive source work and earlier phases exceed an authority lifetime.
            // No authority for the NEXT phase may have been admitted yet.
            clock.Advance(TimeSpan.FromSeconds(125));
            await phases.RunAsync(phase, campaign =>
            {
                Require(fixture.Account.OwnerAuthority.IsLeaseHeldOnCurrentThread, "Core phase lost its synchronous owner lease.");
                binding ??= campaign.Binding;
                Require(binding == campaign.Binding, "A phase changed the pinned authenticated binding.");
                var context = campaign.Capture(phase);
                Require(context.Revalidate(binding).Failure == CharacterCreationCampaignFailure.None,
                    "Time spent before phase admission expired fresh authority.");
                retained.Add(context);
            }, default);
            Require(!fixture.Account.OwnerAuthority.IsLeaseHeldOnCurrentThread, "Owner lease escaped a phase.");
        }
        Require(signatures == 4 * AndroidAccountLinkService.NativeCampaignOperation.ObservationsPerPhase,
            "A phase reused signed packets or replenished its observation budget.");
        int before = reads;
        foreach (var old in retained)
            Require(old.Revalidate(binding).Failure != CharacterCreationCampaignFailure.None,
                "Disposed phase authority remained usable.");
        bool refused = false;
        try { await phases.RunAsync(CharacterCreationCampaignPhase.Preparation, _ => { }, default); }
        catch (InvalidOperationException) { refused = true; }
        Require(refused && reads == before
            && signatures == 4 * AndroidAccountLinkService.NativeCampaignOperation.ObservationsPerPhase,
            "Finished preparation admitted a third pass or replayed disposed authority.");
    }

    private static async Task Native1494FailedPhaseAsync(string failure)
    {
        ContinuationAccountFixture? captured = null;
        bool failTransport = false, current = true, changedBinding = false;
        bool enteredPreparation = false, enteredChangedReview = false;
        int reads = 0, signatures = 0;
        using var cancellation = new CancellationTokenSource();
        using var fixture = new ContinuationAccountFixture(() => new AndroidNativeCampaignHttpTransport(
            new Native1154SignedHandler(captured!, (request, _) =>
            {
                reads++;
                if (failTransport) throw new IOException("Synthetic unknown observation.");
                var response = Native551Response(request) with { Schema = request.Schema };
                return Native564Json(changedBinding ? response with
                { AuthorityTransitionDigest = CharacterCreationFinalizationDigest.Compute("changed1494") } : response);
            })));
        captured = fixture;
        await fixture.LinkAsync("subject", "native1494-" + failure);
        fixture.Keys.BeforeRelease = () => { signatures++; return Task.CompletedTask; };
        var owner = fixture.Owner.Capture();
        var clock = new Native1494Clock();
        var phases = new RunnerSessionCoordinator.NativeCompletionPreparationCampaign(fixture.Account, owner,
            CompletionOpen(fixture).Open!.Selection, Native551Identity(owner), () => current, clock);
        bool refused = false;
        try
        {
            await phases.RunAsync(CharacterCreationCampaignPhase.Preparation, campaign =>
            {
                enteredPreparation = true;
                if (failure == "binding") return;
                var context = campaign.Capture(CharacterCreationCampaignPhase.Preparation);
                if (failure == "expiry")
                {
                    clock.Advance(TimeSpan.FromMilliseconds(59999));
                    Require(context.Revalidate(campaign.Binding).Failure == CharacterCreationCampaignFailure.None,
                        "Authority expired before 60 seconds.");
                    clock.Advance(TimeSpan.FromMilliseconds(1));
                }
                if (failure == "unknown") failTransport = true;
                if (failure == "transition") changedBinding = true;
                if (failure == "selection") current = false;
                if (failure == "cancel") cancellation.Cancel();
                // Deliberately ignore a returned refusal. The phase runner must still
                // poison the invocation when the adapter has latched an observed failure.
                context.Revalidate(campaign.Binding, cancellation.Token);
            }, cancellation.Token);
            if (failure == "binding")
            {
                changedBinding = true;
                await phases.RunAsync(CharacterCreationCampaignPhase.Review,
                    _ => enteredChangedReview = true, default);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or OperationCanceledException)
        { refused = true; }
        Require(refused && enteredPreparation && !enteredChangedReview,
            "A failed phase was accepted or the intended failure was not reached: " + failure);
        int previousReads = reads, previousSignatures = signatures;
        // Even removing the test trigger cannot revive this invocation.
        current = true; failTransport = false; changedBinding = false;
        refused = false;
        try { await phases.RunAsync(CharacterCreationCampaignPhase.Review, _ => { }, default); }
        catch (InvalidOperationException) { refused = true; }
        Require(refused && reads == previousReads && signatures == previousSignatures,
            "A failed/uncertain phase silently renewed or replayed: " + failure);
    }

    // AUTHORED, UNEXECUTED: an early successful check and a late expiry can
    // belong to the same callback. The virtual clock tests refusal, not performance.
    private static async Task Native1494LateCallbackExpiryAsync()
    {
        var clock = new Native1494Clock();
        ContinuationAccountFixture? captured = null;
        int signatures = 0, reads = 0;
        using var fixture = new ContinuationAccountFixture(() => new AndroidNativeCampaignHttpTransport(
            new Native1154SignedHandler(captured!, (request, _) =>
            {
                reads++;
                return Native564Json(Native551Response(request) with { Schema = request.Schema });
            })));
        captured = fixture;
        await fixture.LinkAsync("subject", "native1494-late-expiry");
        fixture.Keys.BeforeRelease = () =>
        {
            signatures++;
            clock.Advance(TimeSpan.FromMilliseconds(5));
            return Task.CompletedTask;
        };
        var owner = fixture.Owner.Capture();
        var phases = new RunnerSessionCoordinator.NativeCompletionPreparationCampaign(fixture.Account, owner,
            CompletionOpen(fixture).Open!.Selection, Native551Identity(owner), static () => true, clock);
        clock.Advance(TimeSpan.FromSeconds(125)); // Before admission; not authority age.
        bool callbackEntered = false, earlyCheckSucceeded = false;
        bool lateCheckCompleted = false, lateCheckRefused = false, callbackReturned = false;
        bool phaseReturned = false, refused = false;
        try
        {
            await phases.RunAsync(CharacterCreationCampaignPhase.Preparation, campaign =>
            {
                callbackEntered = true;
                var context = campaign.Capture(CharacterCreationCampaignPhase.Preparation);
                clock.Advance(TimeSpan.FromMilliseconds(2831));
                earlyCheckSucceeded = context.Revalidate(campaign.Binding).Failure == CharacterCreationCampaignFailure.None;
                clock.Advance(TimeSpan.FromMilliseconds(97052));
                lateCheckRefused = context.Revalidate(campaign.Binding).Failure != CharacterCreationCampaignFailure.None;
                lateCheckCompleted = true;
                // Ignore the refusal for control flow: the runner must reject even if this callback returns.
                callbackReturned = true;
            }, default);
            phaseReturned = true;
        }
        catch (InvalidOperationException) { refused = true; }
        Require(callbackEntered, "Late expiry never entered the callback.");
        Require(earlyCheckSucceeded, "The early callback observation unexpectedly expired.");
        Require(lateCheckCompleted && lateCheckRefused, "The late callback check did not complete with refusal.");
        Require(callbackReturned, "The callback did not return after ignoring the late refusal.");
        Require(refused && !phaseReturned, "Late expiry did not refuse the phase after the callback returned.");
        int previousReads = reads, previousSignatures = signatures;
        refused = false;
        try { await phases.RunAsync(CharacterCreationCampaignPhase.Review, _ => { }, default); }
        catch (InvalidOperationException) { refused = true; }
        Require(refused && reads == previousReads && signatures == previousSignatures,
            "Expired authority was renewed or replayed.");
    }
    private sealed class Native1494Clock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Volatile.Read(ref ticks);
        internal void Advance(TimeSpan duration) => Interlocked.Add(ref ticks, duration.Ticks);
    }

    private static readonly string[] Native577Dispositions =
    [
        "discard", "draft", "career", "deny-review", "deny-final", "wrong-digest", "wrong-version",
        "cancel", "unknown-paid", "owner-aba", "grant-replaced", "stale-selection", "stale-revision",
        "lost-draft-result", "history588"
    ];

    internal static async Task RunNativeCompletionCase577Async(string contentRoot, string disposition)
    {
        if (!Native577Dispositions.Contains(disposition, StringComparer.Ordinal))
            throw new ArgumentException("Expected one native577 disposition: "
                + string.Join(", ", Native577Dispositions) + ".", nameof(disposition));
        if (string.IsNullOrWhiteSpace(contentRoot))
            throw new ArgumentException("Expected an explicit Core content directory.", nameof(contentRoot));
        Console.WriteLine($"START native577:{disposition}");
        await Native577ActualHandlersAsync(contentRoot, disposition);
        Console.WriteLine($"PASS native577:{disposition}");
    }

    // AUTHORED, UNRUN. Real coordinator, signed account transport, Core source
    // reader/planner/transactions and custody journal. Only HTTP is synthetic.
    private static async Task RunNativeCompletionExecution577Async(string contentRoot)
    {
        await RunNativeCompletionLifetime1494Async();
        await RunNativeCompletionSourcebooks1408Async(contentRoot);
        await Native1349ResultTransportAsync();
        foreach (string disposition in Native577Dispositions)
            await Native577ActualHandlersAsync(contentRoot, disposition);
        await RunNativeCompletionHistorical577Async(contentRoot);
    }

    internal static async Task RunNativeCompletionHistorical577Async(string contentRoot)
    {
        // Run the existing two-runtime cold reopen/discard path under every
        // retained semantic identity as well as its existing null-identity case.
        foreach (string schema in new[] { CompletionOodaRequestSemantics.CurrentV1,
            CompletionOodaRequestSemantics.ExecutionV2, CompletionOodaRequestSemantics.ExecutionV3 })
        {
            var semantics = new CompletionOodaRequestSemantics(schema, CharacterCreationPolicyConsumption.SchemaV1,
                CharacterCreationCompleteAssessment.SchemaV4,
                CharacterCreationCompletionReviewSchemas.MaximumAttributesDefaultExecutionV1,
                CharacterCreationCompletionReviewSchemas.OriginalCharacterExecutionV1,
                schema == CompletionOodaRequestSemantics.ExecutionV3
                    ? CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV2
                    : CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV1,
                CharacterCreationFinalizationDigest.Compute("cold-comparison-only"))
            {
                AdditionalConsumerExecutionSchema = schema == CompletionOodaRequestSemantics.CurrentV1 ? null
                    : CharacterCreationCompletionReviewSchemas.AdditionalConsumerExecutionV1,
                CampaignAuthoritySchema = schema == CompletionOodaRequestSemantics.CurrentV1 ? null
                    : CharacterCreationCampaignBinding.SchemaV1
            };
            Require(RunnerSessionCoordinator.TrySelectNativeCompletionExecution(semantics,
                out var executionSchema, out var books, out var nativeResultSchema)
                && executionSchema == semantics.RuleSourceExecutionSchema && !books && nativeResultSchema is null,
                "Historical dispatch changed its recorded Core or transport version.");
            await RunNativeCompletionAiRecoveryAsync(contentRoot, semantics);
        }
    }

    // Use the production semantic-scope implementation to check equality and
    // reject each deliberate intent/sourcebook change without re-admission.
    private static (bool Equal, bool TamperRejected) Native1480ComparePreparedIntents(
        CompletionOodaPreparedContext local,
        CharacterCreationFoundationResult<CompletionOodaPreparedContext> transportResult)
    {
        var scope = Enum.GetValues<CompletionOodaAspect>()
            .Select(aspect => new CompletionOodaScope(aspect, CompletionOodaRequirement.Evaluate)).ToArray();
        string Scope(CompletionOodaPreparedContext value) => CompletionOodaScopeIdentity.Compute(
            value.Inputs, value.Intent, value.AuthorizedBaseline, scope, value.RequestSemantics);
        string original = Scope(local);
        bool Different(CompletionOodaPreparedContext changed)
        {
            try { return Scope(changed) != original; }
            catch (ArgumentException) { return true; } // strict refusal is also valid
        }
        // Pure rejection checks do not re-admit a campaign or call Core again.
        // Include omitted wire fields, unknown IDs/enums, null versus explicit zero,
        // and a selected-book authority change. No canonicalization of these inputs.
        var intent = local.Intent;
        CompletionAssistantIntent[] altered =
        [
            intent with { ArchetypeId = intent.ArchetypeId + "-tampered" },
            intent with { PermitImplants = !intent.PermitImplants },
            intent with { Reserves = intent.Reserves with { NormalAttributePoints = intent.Reserves.NormalAttributePoints + 1 } },
            intent with { Permissions = new(["unknown-attribute1480"], intent.Permissions.SkillTargets) },
            intent with { Provenance = [new(new(CompletionChoiceDomain.ActiveSkill, "unknown-skill1480"), CompletionChoiceOrigin.Unknown)] },
            intent with { ExcludedChoices = [new((CompletionChoiceDomain)int.MaxValue, "unknown-choice1480")] },
            intent with { MaximumAdditionalPurchaseSpend = intent.MaximumAdditionalPurchaseSpend is null ? 0m : null },
            intent with { MaximumAdditionalPowerPointKarmaSpend = intent.MaximumAdditionalPowerPointKarmaSpend is null ? 0 : null }
        ];
        bool tamperRejected = altered.All(changed => Different(local with { Intent = changed }));
        if (local.RequestSemantics is { SourcebookSelection: { } books } semantics)
            tamperRejected &= Different(local with { RequestSemantics = semantics with
            { SourcebookSelection = books with { FilterInputsDigest = CharacterCreationFinalizationDigest.ComputeUtf8("tampered1480") } } });
        else tamperRejected = false;
        if (transportResult.Value is not { } remote) return (false, tamperRejected);
        bool semanticsEqual = local.RequestSemantics == remote.RequestSemantics;
        bool scopeEqual = original == Scope(remote);
        return (semanticsEqual && scopeEqual, tamperRejected);
    }

    internal static async Task RunNativeIntentRoundtrip1480Async(string contentRoot)
    {
        if (string.IsNullOrWhiteSpace(contentRoot))
            throw new ArgumentException("Expected an explicit Core content directory.", nameof(contentRoot));
        Console.WriteLine("START native1480:intent-roundtrip");
        await Native577ActualHandlersAsync(contentRoot, "discard", intentRoundtripOnly: true);
        Console.WriteLine("PASS native1480:intent-roundtrip (comparison only; no candidate or Apply)");
    }

    private static async Task Native577ActualHandlersAsync(string contentRoot, string disposition,
        bool intentRoundtripOnly = false)
    {
        ContinuationAccountFixture? accountFixture = null;
        NativeRewardRuntime? activeRuntime = null;
        WorkspaceRuleEnvironmentClient? ruleEnvironments = null;
        Native577CompletionProxy? completionService = null;
        var phases = new List<CharacterCreationCampaignPhase>();
        var order = new List<string>();
        bool denyReview = false, sawFinalFlush = false;
        using var cancellation = new CancellationTokenSource();
        using var fixture = new ContinuationAccountFixture(() =>
            new AndroidNativeCampaignHttpTransport(new Native1154SignedHandler(accountFixture!, (request, _) =>
            {
                phases.Add(request.Phase);
                order.Add("observe:" + request.Phase);
                Require(request.CoreIdentity.InputsDigest.Length > 0, "Missing exact retained identity.");
                Require(CompletionNativeCampaignProtocol.ValidResultRequest(request)
                    && !CompletionNativeCampaignProtocol.ValidSourcebookRequest(request)
                    && !CompletionNativeCampaignProtocol.ValidPurchaseRequest(request),
                    "Fresh result comparison used a historical protocol identity.");
                bool denyFinal = disposition == "deny-final"
                    && request.Phase == CharacterCreationCampaignPhase.Apply
                    && Directory.EnumerateFiles(activeRuntime!.StateDirectory, "*.tmp.*",
                        SearchOption.AllDirectories).Any();
                sawFinalFlush |= denyFinal;
                return Native564Json(denyReview || denyFinal
                    ? Native551Response(request) with
                    {
                        Schema = CompletionNativeCampaignProtocol.ResultSchema,
                        State = CompletionNativeCampaignState.Denied,
                        Failure = CompletionNativeCampaignFailure.Denied,
                        AuthorityTransitionDigest = null
                    }
                    : Native551Response(request) with { Schema = CompletionNativeCampaignProtocol.ResultSchema });
            })), productionDeadlines: true);
        accountFixture = fixture;
        await fixture.LinkAsync("subject", "native577-" + disposition);
        await using var runtime = new NativeRewardRuntime(contentRoot,
            linkedOwners: fixture.Owner, accountService: fixture.Account, retainedRuleSources: true,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true,
            completionServiceDecorator: inner => completionService = new Native577CompletionProxy(inner,
                disposition == "lost-draft-result"),
            ruleEnvironmentsFactory: services => ruleEnvironments = new WorkspaceRuleEnvironmentClient(
                services.GetRequiredService<IWorkspaceStore>(),
                services.GetRequiredService<IOwnerContextAccessor>(),
                services.GetRequiredService<ICharacterSourceDataResolver>(),
                services.GetRequiredService<ICharacterFileQueries>()));
        activeRuntime = runtime;
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: false);
        CloneFinalizationRecordFixture(runtime, fixture.Owner.Capture().Owner, before);
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        var owner = fixture.Owner.Capture();
        var exported = new WorkspaceContinuationExportService(runtime.Services.GetRequiredService<IWorkspaceStore>(), fixture.Owner)
            .Export(owner, runtime.Id);
        Require(exported.Success && exported.Value is not null, "SETUP: real owner export is required.");
        async Task<JsonObject> RuleEnvironmentRowAsync(WorkspaceContinuationExport continuation)
        {
            using var bundle = await ruleEnvironments!.ExportAsync(owner, runtime.Id, default);
            Require(bundle.Continuation.SnapshotDigest == continuation.SnapshotDigest,
                "SETUP: rule environment changed the exported continuation.");
            var row = JsonSerializer.SerializeToNode(
                WorkspaceRoamingRuleEnvironmentSnapshot.From(bundle.Continuation, bundle.Transfer), RoundTestJson)!.AsObject();
            row["remoteRevision"] = 1;
            row["serverToken"] = new string('b', 64);
            return row;
        }
        fixture.ListRows = new JsonArray(await RuleEnvironmentRowAsync(exported.Value!));
        var loaded = await runtime.Coordinator.LoadCreationCompletionPolicyInputsAsync();
        Require(loaded.Value is { RuleSourceExecutionSchema: CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4,
                SourcebookSelection: not null },
            "SETUP: fresh Core V4 result inputs are required: " + string.Join(",", loaded.Blockers));
        var inputs = loaded.Value!;
        CompletionOodaRequestSemantics? historicalSourcebooks = null;
        if (disposition == "discard")
        {
            var inputFiles = CompletionFiles(runtime);
            var resultInputs = await runtime.Coordinator.LoadCreationCompletionResultInputsAsync();
            Require(resultInputs.Outcome == CharacterCreationFoundationOutcomes.Success
                && resultInputs.Value is
                { RuleSourceExecutionSchema: CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4,
                  OriginalCharacter: not null, SourcebookSelection: not null }
                && CharacterCreationFinalizationDigest.IsCanonical(resultInputs.Value.RuleSourceCaptureDigest)
                && resultInputs.Value.SourcebookSelection.IsValid()
                && JsonSerializer.Serialize(resultInputs.Value.SourcebookSelection)
                    == JsonSerializer.Serialize(inputs.SourcebookSelection),
                "Explicit V4 capture lost the selected books or original source inputs.");
            var historical = await Task.Run(() => runtime.Services
                .GetRequiredService<IOwnerBoundCharacterCreationCompletionReader>()
                .LoadCompletionInputsWithSourcebookSelectionExecution(owner,
                    new(runtime.Id) { IncludeKarmaPurchasePolicy = true }, includeLoadout: true));
            Require(historical.Value?.Inputs is
                { RuleSourceExecutionSchema: CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV2 },
                "Historical sourcebook capture was silently upgraded.");
            historicalSourcebooks = CompletionOodaRequestSemantics.ForSourcebookExecutionComplete(historical.Value!.Inputs);
            AssertNative1408SelectedSourceInputs(historical.Value.Inputs, inputs);
            Require(historicalSourcebooks.SourcebookSelection == historical.Value.Inputs.SourcebookSelection,
                "Historical dispatch changed its own sourcebook capture authority.");
            AssertCompletionFilesUnchanged(runtime, inputFiles);
        }
        // Author exact no-spend wire limits before local scope preparation.
        var intent = new CompletionAssistantIntent(owner, inputs.SnapshotDigest, "native577", new([], []), new())
        {
            MaximumAdditionalPurchaseSpend = 0m,
            MaximumAdditionalPowerPointKarmaSpend = 0
        };
        CompletionRoundRequest? open = null;
        CompletionRoundResponse? selected = null;
        CompletionOodaPreparedContext? prepared = null;
        CharacterCreationCompletionPlanRequest? candidate = null;
        string? decision = null;
        DateTimeOffset deadline = default;
        int paid = 0, statusCalls = 0, qualityReads = 0, reviews = 0, confirmations = 0;
        CompletionRoundResponse Observation(long version = 1, int next = 1)
            => CompletionObservation(open!, version, next) with
            { DeadlineUtc = deadline, Limits = open!.Open!.Limits };

        CompletionQualityBundleQuote Quote(CompletionQualityBundleSelection choice)
        {
            var binding = prepared!.AuthorizedBaseline.CampaignAuthority!;
            var reader = ActivatorUtilities.CreateInstance<WorkspaceContinuationCompletionReader>(runtime.Services);
            // This is the synthetic SERVER peer. The production server creates a
            // phase-specific campaign adapter under its request deadline; it does
            // not borrow one Android 60-second operation for the whole quote.
            // Native preparation/final review/Apply still use the real signed
            // Android operations with their unchanged lifetime and read budget.
            using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(open!.Open!.Limits.MaximumSeconds));
            var current = new WorkspaceContinuationExportService(
                runtime.Services.GetRequiredService<IWorkspaceStore>(), fixture.Owner).Export(owner, runtime.Id);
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
                        var quote = CompletionQualityBundleReview.Prepare(live, candidate!, choice, lifetime.Token);
                        Require(quote.Quote is not null, "SETUP real Complete quote unavailable: " + string.Join(",", quote.Blockers));
                        lifetime.Token.ThrowIfCancellationRequested();
                        Require(fixture.Owner.Capture() == owner, "SETUP quote owner changed.");
                        return quote.Quote!;
                    }, lifetime.Token, sourcebookSelection: true);
            }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
        }
        fixture.CompletionResponse = (path, body) =>
        {
            var command = body.Deserialize<CompletionRoundRequest>(RoundTestJson)!;
            string route = path.Split('/').Last();
            order.Add(route);
            if (route is "status" or "quality-status")
            {
                // Keep final advice reconciliation distinct from the initial quote read.
                if (route == "status" || selected?.QualityBundle?.State == "confirmed") statusCalls++;
                else qualityReads++;
                Require(command.OpenId == open!.OpenId && command.Open is null && command.Round is null,
                    "Readback changed the original operation.");
                Require(command.Quality is null, "Read-only observation repeated a Quality mutation.");
                if (selected?.QualityBundle is { Quote: null } bundle)
                {
                    var choice = new CompletionQualityBundleSelection("suggested", inputs.SnapshotDigest,
                        CompletionQualityBundleReview.CandidateDigest(candidate!), candidate!.QualityOptionIds.ToArray(), [], [])
                    { SupportsQualityContactReviewV1 = open.SupportsQualityContactReviewV1 };
                    var (completed, quoted) = QuoteNativeSimulatedQualityEquipment(choice, Quote);
                    selected = selected with { QualityBundle = bundle with
                    { State = quoted.CanConfirm ? "awaiting-confirmation" : "changes-required", Selection = completed, Quote = quoted } };
                }
                return CompletionReply(selected!);
            }
            if (path.EndsWith("/open", StringComparison.Ordinal))
            {
                open = command;
                deadline = DateTimeOffset.UtcNow.AddSeconds(open.Open!.Limits.MaximumSeconds);
                Require(open.Open.QualityReviewSchema == CompletionQualityBundleQuote.SchemaV1,
                    "Native Open omitted shared Quality protocol.");
                var retained = runtime.CompletionCustody.ReadActiveRounds().Single();
                Require(retained.RequestSemantics?.Schema == CompletionOodaRequestSemantics.ResultExecutionV5
                    && retained.RequestSemantics.RuleSourceExecutionSchema == CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4
                    && retained.RequestSemantics.EssenceResultSchema == CharacterCreationCompletionReviewSchemas.EssenceResultV1
                    && retained.RequestSemantics.LifecycleResultSchema == CharacterCreationCompletionReviewSchemas.LifecycleResultV1
                    && retained.RequestSemantics.SourcebookSelection == inputs.SourcebookSelection
                    && retained.RequestSemantics.ProfileSettingsExecutionSchema == CharacterCreationCompletionReviewSchemas.ProfileSettingsExecutionV1,
                    "New dispatch retained legacy or relabeled execution identity.");
                return CompletionReply(Observation());
            }
            if (route is "quality-review" or "quality-confirm")
            {
                var pending = runtime.CompletionCustody.ReadActiveRounds().Single().Quality?.PendingCommand;
                Require(JsonSerializer.Serialize(pending, RoundTestJson) == JsonSerializer.Serialize(command, RoundTestJson),
                    "Quality request preceded exact durable custody.");
                bool confirm = route == "quality-confirm";
                if (confirm) confirmations++; else reviews++;
                var quality = command.Quality!;
                var quoted = Quote(quality.Selection);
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
                    CandidateAdvice = confirm ? new("candidate-a", disposition == "wrong-digest"
                        ? Native577Decision(CharacterCreationFinalizationDigest.Compute("wrong"), inputs) : decision!)
                        { CandidateRound = 1, AcceptedQualities = quality.Selection, QualityReviewDigest = quoted.ReviewDigest } : null
                };
                Require(AndroidAccountLinkService.ValidCompletionQualityObservation(selected, command),
                    "SETUP synthetic Quality reply does not match the production wire contract.");
                return CompletionReply(selected);
            }
            Require(path.EndsWith("/round", StringComparison.Ordinal), "Unexpected mutation route.");
            paid++;
            Require(runtime.CompletionCustody.ReadActiveRounds().Single().LastCommand == command,
                "Paid dispatch preceded durable exact command custody.");
            if (disposition == "unknown-paid") throw new HttpRequestException("Synthetic interrupted result");
            var feedback = new CompletionRoundFeedback("candidate-a", "Success", [], new string('a', 64));
            if (command.Round == 1)
                return CompletionReply(Observation(3, 2) with { Feedback = [feedback] });
            Require(command.Round == 2 && paid == 2, "Unexpected replay or extra round.");
            var row = runtime.CompletionCustody.ReadActiveRounds().Single();
            decision = Native577Decision(row.ScopeDigest, inputs);
            var scope = Enum.GetValues<CompletionOodaAspect>()
                .Select(a => new CompletionOodaScope(a, CompletionOodaRequirement.Evaluate)).ToArray();
            var observation = new CompletionOodaObservation(row.ScopeDigest, 1, inputs.SnapshotDigest,
                intent.ArchetypeId, null, null, null, scope, [])
                { Inputs = inputs, AuthorizedBaseline = prepared!.AuthorizedBaseline };
            Require(CompletionOodaDecisionReader.TryReadCandidateAdvice(System.Text.Encoding.UTF8.GetBytes(decision),
                observation, "candidate-a", out var parsed, out var error), "SETUP explicit fixture advice invalid: " + error);
            candidate = parsed!.Request;
            // The paid result announces review; only a read obtains the fresh Core quote.
            selected = Observation(5, 2) with
            {
                State = "AwaitingQualities", CanDispatch = false,
                Progress = "quality-review-required", PaidStatus = "Completed", Feedback = [feedback],
                QualityBundle = new(0, "awaiting-review",
                    deadline.AddHours(24).AddSeconds(-open!.Open!.Limits.MaximumSeconds), null, null)
            };
            if (disposition == "wrong-version") selected = selected with { Version = 4 };
            if (disposition == "cancel") cancellation.Cancel();
            return CompletionReply(selected);
        };
        var files = CompletionFiles(runtime);
        var progress = new List<CompletionRoundProgress>();
        int comparisons1480 = 0;
        bool equal1480 = false, tamperRejected1480 = false;
        Exception? probeError1480 = null;
        // Observe the exact production local and transported preparations, not a
        // test copy of the converter or a separately read baseline. No raw values,
        // hashes, source XML, owner IDs, credentials or exception text are logged.
        runtime.Coordinator.ObserveNativeIntentRoundtrip1480 = (authored, transported, local, remote) =>
        {
            prepared = local with { Campaign = null, RuleSources = null, FreshEvaluation = null, OriginalReviewAdmission = null };
            if (!intentRoundtripOnly) return;
            try { (equal1480, tamperRejected1480) = Native1480ComparePreparedIntents(local, remote); }
            catch (Exception error) { probeError1480 = error; }
            finally { Interlocked.Increment(ref comparisons1480); }
        };
        var observePrepared = runtime.Coordinator.ObserveNativeIntentRoundtrip1480;
        async Task<CharacterCreationFoundationResult<CompletionAssistantProposal>> ConfirmQualitiesAsync(
            CharacterCreationFoundationResult<CompletionAssistantProposal> result)
        {
            Require(result.Value is null && result.Blockers.Contains(RunnerSessionCoordinator.QualityReviewRequired),
                $"Native Quality handoff failed (paid={paid}, reads={qualityReads}, reviews={reviews}, " +
                $"confirmations={confirmations}, quoted={selected?.QualityBundle?.Quote is not null}): " +
                string.Join(",", result.Blockers));
            var snapshot = runtime.Coordinator.CreationCompletionQualitySnapshot();
            Require(snapshot is { PendingCommand: false, Status.Quote: not null }
                && paid == 2 && qualityReads == 1 && reviews == 0 && confirmations == 0,
                "Initial unquoted reply did not become a read-only Quality review.");
            Require(snapshot!.Status.Quote!.CanConfirm,
                "SETUP Quality quote is not complete: " + string.Join(",", snapshot.Status.Quote.Blockers));
            AssertCompletionFilesUnchanged(runtime, files);
            var confirmed = await runtime.Coordinator.SubmitCreationCompletionQualityAsync(snapshot.Identity,
                snapshot.Status.Selection!, confirm: true, () => !cancellation.IsCancellationRequested, cancellation.Token);
            Require(paid == 2 && confirmations == 1 && reviews == 0,
                "Quality confirmation repeated paid work or skipped the explicit confirmation.");
            Require(confirmed.Value is not { CanReview: true }
                || runtime.Coordinator.CreationCompletionQualitySnapshot() is null,
                "Confirmed final review left obsolete Quality editor state.");
            AssertCompletionFilesUnchanged(runtime, files);
            return confirmed;
        }

        CharacterCreationFoundationResult<CompletionAssistantProposal> built;
        var intentPreparationClock1612 = System.Diagnostics.Stopwatch.StartNew();
        NativePreparationReturn1621? preparationTrace1621 = null;
        try
        {
            if (intentRoundtripOnly) preparationTrace1621 = new();
            built = await runtime.Coordinator.BuildCreationCompletionAiProposalAsync(inputs, intent,
                true, () => !cancellation.IsCancellationRequested
                    && (!intentRoundtripOnly || Volatile.Read(ref comparisons1480) == 0),
                progress.Add, cancellation.Token);
        }
        finally
        {
            preparationTrace1621?.Dispose();
            runtime.Coordinator.ObserveNativeIntentRoundtrip1480 = null;
        }
        AssertCompletionFilesUnchanged(runtime, files);
        if (intentRoundtripOnly)
        {
            // Retire the page immediately after the comparison callback. The actual
            // currentness guard must stop the comparison test before Open/Run or custody.
            Require(open is null && paid == 0 && statusCalls == 0
                && runtime.CompletionCustody.ReadActiveRounds().Length == 0 && built.Value is null,
                "Intent roundtrip test escaped into advice dispatch or custody.");
            if (probeError1480 is not null || comparisons1480 != 1)
                preparationTrace1621!.Write(built);
            Require(probeError1480 is null && comparisons1480 == 1,
                $"Intent roundtrip comparison was unavailable or failed; comparisons={comparisons1480}; " +
                $"probe_error={probeError1480 is not null}; " +
                $"campaign_blocker={built.Blockers.Contains(CharacterCreationCampaignExecutionContext.Blocker)}; " +
                $"fixed_authority={built.Blockers.Contains(CharacterCreationCompleteAssessment.FixedAuthorityUnavailable)}; " +
                $"prepare_elapsed_ms={intentPreparationClock1612.Elapsed.TotalMilliseconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}.");
            Require(equal1480, "Intent roundtrip changed request semantics or semantic scope.");
            Require(tamperRejected1480, "Intent roundtrip normalized a deliberate intent or sourcebook difference.");
            return;
        }
        if (disposition is not ("wrong-version" or "cancel" or "unknown-paid"))
            built = await ConfirmQualitiesAsync(built);
        if (disposition is "wrong-digest" or "wrong-version" or "cancel" or "unknown-paid")
        {
            Require(built.Value is null && runtime.CompletionCustody.ReadActiveRounds().Length == 1,
                "Rejected/interrupted advice lost the durable no-replay fence.");
            int requests = paid;
            selected ??= Observation(2, 1) with
            {
                State = "execution-unknown", PendingRound = 1, CanDispatch = false,
                PaidStatus = "AwaitingDispatch", Progress = "observing-retained-round", PollAfterMilliseconds = 1000
            };
            await runtime.Coordinator.RecoverCreationCompletionAiAsync(cancel: false);
            Require(paid == requests && statusCalls > 0, "Interrupted recovery dispatched a paid round.");
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(
                () => Path.Combine(runtime.StateDirectory, "completion-private"));
            Require(cold.ReadActiveRounds().Single() == runtime.CompletionCustody.ReadActiveRounds().Single(),
                "Cold journal lost the original V5 command or semantics.");
            return;
        }
        if (built.Value is not { CanReview: true }
            && built.Blockers.Contains(CharacterCreationCompleteAssessment.FixedAuthorityUnavailable))
        {
            // Failure-only source diagnostics. This separately recaptured, campaign-free
            // assessment cannot admit the real V5 proposal above. Campaign projection
            // changes only its two Campaign rows; report the other fixed obligations.
            string diagnostic = await Task.Run(() =>
            {
                var recaptured = runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationCompletionReader>()
                    .LoadCompletionInputsWithInitiativeSourceExecution(owner,
                        new(runtime.Id) { IncludeKarmaPurchasePolicy = true, IncludeVehicleCompletion = true }, includeLoadout: true,
                        includeSourcebooks: true);
                if (recaptured.Value is not { } capture
                    || JsonSerializer.Serialize(capture.Inputs) != JsonSerializer.Serialize(inputs))
                    return "exact-private-recapture-unavailable:" + string.Join(",", recaptured.Blockers);
                var retained = new CharacterCreationCompletionSelections(
                    inputs.Skills.Attributes.Attributes.Select(row => new CharacterCreationAttributeAllocation(
                        row.AttributeId, row.PriorityPointsSpent, row.KarmaLevels)).ToArray(),
                    inputs.Skills.Allocations, inputs.Skills.GroupAllocations, inputs.Magic.Selections,
                    inputs.Lifestyles.Qualities.SelectedOptionIds,
                    inputs.Lifestyles.Gear.Resources.PendingDraft?.KarmaInvestment ?? 0,
                    inputs.Lifestyles.Gear.State.PendingDraft?.Lines.Select(row =>
                        new CharacterCreationGearSelection(row.OptionId, row.Quantity)).ToArray() ?? [],
                    inputs.Contacts.Contacts, inputs.Lifestyles.Lifestyles, intent.StartingLifestyleId)
                {
                    Loadout = inputs.Loadout!.OriginalSelections,
                    SkillKarmaPurchases = inputs.Skills.CompositeBaseline?.Selections.SkillKarmaPurchases
                        ?? (inputs.Skills.KarmaPurchasePolicy is null ? null : []),
                    KarmaToReserve = intent.Reserves.Karma
                };
                var request = CompletionOodaRequestSemantics.ForResultExecutionComplete(inputs).Bind(
                    new CharacterCreationCompletionReviewRequest(inputs.SnapshotDigest, retained)
                    {
                        PolicyRequirement = CharacterCreationPolicyRequirement.Complete,
                        EffectivePolicyDigest = inputs.EffectivePolicy!.PolicyDigest
                    });
                var assessed = CharacterCreationCompleteAssessmentService.AssessAuthority(
                    inputs, request, ruleSources: capture.Execution);
                if (assessed.Value is not { } assessment)
                    return "fixed-assessment-unavailable:" + string.Join(",", assessed.Blockers);
                var fixedRows = assessment.Obligations.Where(row =>
                    row.Operation != CharacterCreationConsumerPolicyOperation.Campaign
                    && row.Evaluability is CharacterCreationCompleteEvaluability.Unsupported
                        or CharacterCreationCompleteEvaluability.AuthorityUnavailable).ToArray();
                var profile = XElement.Parse(inputs.Magic.Authority.MysticAdeptPowerPointPolicy!.CanonicalSourceXml,
                    LoadOptions.PreserveWhitespace);
                return JsonSerializer.Serialize(new
                {
                    Profile = inputs.EffectivePolicy.SettingsProfileId,
                    FixedObligationCount = fixedRows.Length,
                    FirstFixedObligations = fixedRows.Take(8).Select(row => new
                    {
                        row.Id, Evaluability = row.Evaluability.ToString(), Reason = row.Reason.ToString(),
                        SourceElement = row.Setting is null ? null : profile.Descendants().FirstOrDefault(node =>
                            !node.HasElements && CharacterCreationFinalizationDigest.Compute(
                                node.ToString(SaveOptions.DisableFormatting)) == row.Setting.SourceValueDigest)?.Name.LocalName
                    }).ToArray()
                });
            });
            Console.WriteLine("INFO native fixed authority1415 (diagnostic only): " + diagnostic);
            AssertCompletionFilesUnchanged(runtime, files);
        }
        Require(built.Value is { CanReview: true }, "SETUP: real V5 candidate review failed: " + string.Join(",", built.Blockers));
        var proposal = built.Value!;
        var reviewRequest = proposal.Evaluation.Value!.Review.Request;
        Require(reviewRequest.RuleSourceExecutionSchema == CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4
            && reviewRequest.EssenceResultSchema == CharacterCreationCompletionReviewSchemas.EssenceResultV1
            && reviewRequest.LifecycleResultSchema == CharacterCreationCompletionReviewSchemas.LifecycleResultV1,
            "Fresh selected review lost its explicit Core/result versions.");
        string selectedRequestBytes = JsonSerializer.Serialize(reviewRequest);
        Require(reviewRequest.PolicyRequirement == CharacterCreationPolicyRequirement.Complete
            && reviewRequest.SourcebookSelection == inputs.SourcebookSelection
            && reviewRequest.ProfileSettingsExecutionSchema == CharacterCreationCompletionReviewSchemas.ProfileSettingsExecutionV1,
            "Canonical native review lost full policy, sourcebook or profile-settings authority.");
        Require(JsonSerializer.Serialize(reviewRequest.Selections.AttributeAllocations)
                == JsonSerializer.Serialize(inputs.Skills.Attributes.Attributes.Select(row =>
                    new CharacterCreationAttributeAllocation(row.AttributeId, row.PriorityPointsSpent, row.KarmaLevels)).ToArray())
            && JsonSerializer.Serialize(reviewRequest.Selections.SkillAllocations) == JsonSerializer.Serialize(inputs.Skills.Allocations),
            "Full native completion changed existing player allocations without approval.");
        Require(paid == 2 && statusCalls == 1 && phases.Contains(CharacterCreationCampaignPhase.Preparation),
            "Selected advice bypassed exact readback or fresh Core evaluation.");
        if (disposition == "discard")
        {
            Require(await runtime.Coordinator.DiscardCreationCompletionExplicitAsync(proposal, () => true),
                "Explicit discard failed.");
            Require(runtime.CompletionCustody.ReadActiveRounds().Length == 0, "Discard retained settled active custody.");
            AssertCompletionFilesUnchanged(runtime, files);
            Native1349RetainedSelections(inputs, historicalSourcebooks!, reviewRequest);
            await RunNativeCompletionAiRecoveryAsync(contentRoot, historicalSourcebooks);
            await RunNativeCompletionAiRecoveryAsync(contentRoot,
                CompletionOodaRequestSemantics.ForResultExecutionComplete(inputs) with { EssenceResultSchema = null });
            return;
        }
        if (disposition == "owner-aba")
        {
            await fixture.LinkAsync("other", "native577-b");
            await fixture.LinkAsync("subject", "native577-a2");
        }
        if (disposition == "grant-replaced") await fixture.LinkAsync("subject", "native577-new-grant");
        if (disposition == "stale-selection") await runtime.Coordinator.RefreshOnlineRunnersAsync();
        if (disposition == "stale-revision")
        {
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(owner.Owner, runtime.Id).Value!;
            var changed = store.ReplaceWorkspaceDocument(owner.Owner, runtime.Id,
                original.ContentRevision, original.Document);
            Require(changed.Outcome == WorkspaceOperationOutcome.Success, "SETUP: revision change failed.");
            files = CompletionFiles(runtime);
        }
        denyReview = disposition == "deny-review";
        int priorReview = phases.Count;
        var review = await runtime.Coordinator.ReviewCreationCompletionDraftAsync(proposal);
        if (disposition is "deny-review" or "owner-aba" or "grant-replaced" or "stale-selection" or "stale-revision")
        {
            Require(review.Value is null && paid == 2, "Changed authority issued a new Draft review.");
            AssertCompletionFilesUnchanged(runtime, files);
            return;
        }
        Require(review.Value is not null && phases.Count > priorReview && phases.Last() == CharacterCreationCampaignPhase.Review,
            "Draft Review omitted fresh phase authority.");
        Require((await runtime.Coordinator.ApplyCreationCompletionDraftAsync(review.Value!, "native577", false)).Value is null,
            "Explicit confirmation was bypassed.");
        if (disposition == "career")
        {
            var source = await runtime.Coordinator.LoadCreationCompletionStartingCashAsync(proposal);
            Require(source.Value is not null, "SETUP: canonical starting-cash source unavailable.");
            var cash = new CharacterCreationStartingCashChoice(source.Value!.AuthorityDigest, source.Value.Dice * 3);
            var career = await runtime.Coordinator.ReviewCreationCompletionAsync(proposal, cash);
            Require(career.Value is not null, "SETUP: canonical Career review unavailable.");
            var result = await runtime.Coordinator.ApplyCreationCompletionAsync(career.Value!, "native577-career", true);
            Require(result.Value is { CharacterCreated: true } && runtime.Coordinator.State.Profile?.Created == true,
                "Career disposition did not commit and reopen through Core.");
        }
        else
        {
            int priorApply = phases.Count;
            var result = await runtime.Coordinator.ApplyCreationCompletionDraftAsync(review.Value!, "native577-draft", true);
            Require(phases.Count > priorApply && phases.Last() == CharacterCreationCampaignPhase.Apply,
                "Draft Apply reused Review authority.");
            if (disposition == "deny-final")
            {
                Require(sawFinalFlush && result.Value is null, "Final post-flush revocation did not refuse mutation.");
                AssertCompletionFilesUnchanged(runtime, files);
                return;
            }
            Require(result.Value is not null && runtime.Coordinator.State.Profile?.Created == false,
                "Draft disposition did not save and reopen Creation.");
            int observations = phases.Count, reads = statusCalls;
            string? frozenCommandBytes = completionService!.LastDraftCommandBytes;
            Require(frozenCommandBytes is not null && completionService.DraftApplyCalls == 1,
                "Original Draft Apply did not forward exactly one frozen command.");
            denyReview = true;
            var retry = await runtime.Coordinator.ApplyCreationCompletionDraftAsync(review.Value!, "native577-draft", true);
            Require(retry.Value?.ReceiptDigest == result.Value!.ReceiptDigest && phases.Count == observations
                && statusCalls == reads && paid == 2, "Committed retry acquired new authority or replayed dispatch.");
            Require(JsonSerializer.Serialize(reviewRequest) == selectedRequestBytes
                && completionService.LastDraftCommandBytes == frozenCommandBytes && completionService.DraftApplyCalls == 1,
                "Receipt-only retry changed the frozen result request or redispatched Core Apply.");
            if (disposition == "history588")
            {
                denyReview = false;
                var openIds = new HashSet<string>(StringComparer.Ordinal) { open!.OpenId };
                // Two fresh rounds after a real applied Draft: the first commits
                // a second Draft, the next independently reviews and enters Career.
                foreach (bool careerAfterDraft in new[] { false, true })
                {
                    var freshExport = new WorkspaceContinuationExportService(
                        runtime.Services.GetRequiredService<IWorkspaceStore>(),
                        runtime.Services.GetRequiredService<Chummer.Application.Owners.IOwnerContextAccessor>())
                        .Export(owner, runtime.Id);
                    Require(freshExport.Success && freshExport.Value is not null, "History588 private export failed.");
                    var freshRow = await RuleEnvironmentRowAsync(freshExport.Value!);
                    freshRow["remoteRevision"] = openIds.Count + 1;
                    freshRow["serverToken"] = new string(careerAfterDraft ? 'd' : 'c', 64);
                    fixture.ListRows = new JsonArray(freshRow);
                    await runtime.Coordinator.RefreshOnlineRunnersAsync();
                    var nextInputs = await runtime.Coordinator.LoadCreationCompletionPolicyInputsAsync();
                    Require(nextInputs.Value?.CompositeBaseline is not null, "History588 lost the applied Draft baseline.");
                    inputs = nextInputs.Value!;
                    intent = new CompletionAssistantIntent(owner, inputs.SnapshotDigest, "native577", new([], []), new())
                    {
                        MaximumAdditionalPurchaseSpend = 0m,
                        MaximumAdditionalPowerPointKarmaSpend = 0
                    };
                    open = null; selected = null; prepared = null; candidate = null; decision = null;
                    paid = 0; statusCalls = 0; qualityReads = 0; reviews = 0; confirmations = 0;
                    files = CompletionFiles(runtime);
                    runtime.Coordinator.ObserveNativeIntentRoundtrip1480 = observePrepared;
                    CharacterCreationFoundationResult<CompletionAssistantProposal> next;
                    try
                    {
                        next = await runtime.Coordinator.BuildCreationCompletionAiProposalAsync(inputs, intent,
                            true, () => true, null, default);
                    }
                    finally { runtime.Coordinator.ObserveNativeIntentRoundtrip1480 = null; }
                    next = await ConfirmQualitiesAsync(next);
                    Require(next.Value is { CanReview: true }, "History588 fresh preparation/advice failed: " + string.Join(",", next.Blockers));
                    Require(open is not null && openIds.Add(open.OpenId) && paid == 2 && statusCalls == 1,
                        "History588 reused a paid operation or omitted independent advice readback.");
                    if (!careerAfterDraft)
                    {
                        var second = await runtime.Coordinator.ReviewCreationCompletionDraftAsync(next.Value!);
                        Require(second.Value is not null, "History588 second Draft review failed.");
                        var applied = await runtime.Coordinator.ApplyCreationCompletionDraftAsync(second.Value!, "history588-second", true);
                        Require(applied.Value is not null && runtime.Coordinator.State.Profile?.Created == false,
                            "History588 second Draft did not commit and reopen Creation.");
                    }
                    else
                    {
                        var source = await runtime.Coordinator.LoadCreationCompletionStartingCashAsync(next.Value!);
                        Require(source.Value is not null, "History588 starting cash unavailable.");
                        var cash = new CharacterCreationStartingCashChoice(source.Value!.AuthorityDigest, source.Value.Dice * 3);
                        var career = await runtime.Coordinator.ReviewCreationCompletionAsync(next.Value!, cash);
                        Require(career.Value is not null, "History588 Career review failed.");
                        var applied = await runtime.Coordinator.ApplyCreationCompletionAsync(career.Value!, "history588-career", true);
                        Require(applied.Value is { CharacterCreated: true }, "History588 Career did not commit.");
                        var cold = FileWorkspaceStore.CreateWithRetainedRuleSources(runtime.StateDirectory,
                            runtime.Services.GetRequiredService<ICharacterFileQueries>()).Get(owner.Owner, runtime.Id);
                        Require(cold.Success && cold.Value!.Document.AuxiliaryState.CharacterCreationFinalizationArchive?.State.CharacterCreationCompletionDrafts?.Count == 2,
                            "History588 cold reopen lost the two actual Draft receipts.");
                        Require(runtime.Services.GetRequiredService<ICharacterFileQueries>()
                            .ParseSummary(new(cold.Value!.Document.Content)).Created, "History588 cold reopen lost Career state.");
                    }
                    Require(runtime.CompletionCustody.ReadActiveRounds().Length == 0, "History588 left settled paid custody active.");
                }
            }
        }
        Require(runtime.CompletionCustody.ReadActiveRounds().Length == 0 && paid == 2,
            "Settled apply failed to retire its original paid round.");
    }

    // AUTHORED, UNRUN. The selected books and house profile are fixed before
    // bootstrap. Both native and direct reads use the actual Core readers.
    internal static async Task RunNativeCompletionSourcebooks1408Async(string contentRoot)
    {
        using var source = new NativeCompletionPolicySource(contentRoot);
        Require(CharacterCreationBootstrapProfiles.TryResolveCanonicalSettingsProfileId(
            CharacterCreationBuildMethods.Priority, out string profileId), "SETUP: canonical profile unavailable.");
        string settingsPath = Path.Combine(source.ContentRoot, "data",
            CharacterCreationBootstrapProfiles.SettingsSourceFile(profileId));
        var document = XDocument.Load(settingsPath);
        var profile = document.Root!.Element("settings")!.Elements("setting")
            .Single(row => (string?)row.Element("id") == profileId);
        string[] selectedBooks = ["RG", "SR5"];
        profile.Element("books")!.ReplaceWith(new XElement("books",
            selectedBooks.Select(code => new XElement("book", code))));
        // The existing private fixture supplies these explicit house settings.
        Require((bool?)profile.Element("multiplyrestrictedcost") == true
            && (bool?)profile.Element("multiplyforbiddencost") == true,
            "SETUP: explicit house profile missing.");
        document.Save(settingsPath);

        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(source.ContentRoot, linkedOwners: owners,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true);
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        await HydrateFinalizationOwnerAsync(runtime, owners, before, contentFreeFailure: true);
        var files = CompletionFiles(runtime);
        string custody = JsonSerializer.Serialize(runtime.CompletionCustody.ReadRounds());
        var owner = owners.Capture();
        var reader = runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationCompletionReader>();
        var historical = await Task.Run(() => reader.LoadCompletionInputsWithSourcebookSelectionExecution(owner,
            new(runtime.Id) { IncludeKarmaPurchasePolicy = true }, includeLoadout: true));
        var current = await Task.Run(() => reader.LoadCompletionInputsWithInitiativeSourceExecution(owner,
            new(runtime.Id) { IncludeKarmaPurchasePolicy = true, IncludeVehicleCompletion = true }, includeLoadout: true, includeSourcebooks: true));
        Require(historical.Outcome == CharacterCreationFoundationOutcomes.Success && historical.Value is not null
            && current.Outcome == CharacterCreationFoundationOutcomes.Success && current.Value is not null,
            "SETUP: actual versioned sourcebook readers refused the explicit fixture.");
        var oldInputs = historical.Value!.Inputs;
        var newInputs = current.Value!.Inputs;
        AssertNative1408SelectedSourceInputs(oldInputs, newInputs);
        Require(newInputs.EffectivePolicy!.SettingsProfileId == profileId
            && newInputs.EffectivePolicy.EnabledSourcebooks.SequenceEqual(selectedBooks, StringComparer.Ordinal),
            "Result capture lost or added an explicitly selected book or changed the house profile.");
        // V4 includes the Essence dependency scopes; V2 keeps its historical
        // inventory. Different filter commitments must not be relabelled equal.
        Require(oldInputs.SourcebookSelection!.FilterInputsDigest != newInputs.SourcebookSelection!.FilterInputsDigest,
            "V4 failed to retain its distinct filter dependency commitment.");

        var native = await runtime.Coordinator.LoadCreationCompletionResultInputsAsync();
        Require(native.Outcome == CharacterCreationFoundationOutcomes.Success && native.Value is not null,
            "Actual native result capture refused the explicit sourcebook fixture.");
        AssertNative1408SelectedSourceInputs(oldInputs, native.Value!);
        Require(native.Value!.RuleSourceExecutionSchema == newInputs.RuleSourceExecutionSchema
            && native.Value.SourcebookSelection == newInputs.SourcebookSelection
            && native.Value.RuleSourceCaptureDigest == newInputs.RuleSourceCaptureDigest,
            "Native V4 capture changed the exact Core V4 authority or private capture identity.");
        var repeated = await Task.Run(() => reader.LoadCompletionInputsWithSourcebookSelectionExecution(owner,
            new(runtime.Id) { IncludeKarmaPurchasePolicy = true }, includeLoadout: true));
        Require(repeated.Outcome == CharacterCreationFoundationOutcomes.Success && repeated.Value is not null
            && repeated.Value.Inputs.SourcebookSelection == oldInputs.SourcebookSelection
            && repeated.Value.Inputs.RuleSourceCaptureDigest == oldInputs.RuleSourceCaptureDigest,
            "Current result capture changed a subsequent historical capture.");

        byte[] oldProof = historical.Value.Execution.ExportPrivateInputs();
        byte[] newProof = current.Value.Execution.ExportPrivateInputs();
        Require(oldProof.AsSpan().SequenceEqual(repeated.Value!.Execution.ExportPrivateInputs()),
            "Historical private proof changed after V4 capture.");
        // Delete only this fixture's copied source tree. Cold restore must use
        // each original private envelope, never the other version or live XML.
        Directory.Delete(Path.Combine(source.ContentRoot, "data"), recursive: true);
        foreach (var (inputs, proof) in new[] { (oldInputs, oldProof), (newInputs, newProof) })
        {
            Require(FileSystemCharacterSourceDataResolver.TryRestoreRuleSourceCapture(proof,
                inputs.RuleSourceCaptureDigest!, out var restored) && restored is not null,
                "Cold sourcebook proof restore failed without ambient source files.");
            Require(restored!.ExportPrivateInputs().AsSpan().SequenceEqual(proof)
                && restored.SourcebookSelection == inputs.SourcebookSelection
                && restored.MatchesOriginalCharacter(inputs.OriginalCharacter!.RawCharacterXml),
                "Cold restore changed its private proof, sourcebook authority or original character.");
            var replay = restored.CreateReplayResolver().TryCreateContext(inputs.OriginalCharacter!.RawCharacterXml);
            Require(replay is not null && replay.TryResolveCreationEffectivePolicy(out var replayPolicy)
                && replayPolicy is not null
                && replayPolicy.SettingsProfileId == inputs.EffectivePolicy!.SettingsProfileId
                && replayPolicy.ProfileInputsDigest == inputs.EffectivePolicy.ProfileInputsDigest
                && replayPolicy.BooksInputsDigest == inputs.EffectivePolicy.BooksInputsDigest
                && replayPolicy.EnabledSourcebooks.SequenceEqual(selectedBooks, StringComparer.Ordinal),
                "Cold private replay lost the explicit selected books or house profile.");
        }
        Require(!FileSystemCharacterSourceDataResolver.TryRestoreRuleSourceCapture(newProof,
            oldInputs.RuleSourceCaptureDigest!, out _), "V4 private proof was accepted under a historical identity.");
        AssertCompletionFilesUnchanged(runtime, files);
        Require(JsonSerializer.Serialize(runtime.CompletionCustody.ReadRounds()) == custody,
            "Sourcebook capture changed existing native custody.");
        Console.WriteLine("PASS native sourcebook capture: explicit books/profile preserved; distinct V2/V4 filters; exact private cold replay; no workspace/custody writes");
    }

    private static void AssertNative1408SelectedSourceInputs(
        CharacterCreationCompletionReviewInputs historical, CharacterCreationCompletionReviewInputs current)
    {
        Require(historical.RuleSourceExecutionSchema == CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV2
            && current.RuleSourceExecutionSchema == CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4,
            "Sourcebook comparison did not retain the requested V2/V4 schemas.");
        var expected = historical.EffectivePolicy;
        var actual = current.EffectivePolicy;
        Console.WriteLine("INFO native sourcebook capture: "
            + $"booksEqual={expected is not null && actual is not null && actual.EnabledSourcebooks.SequenceEqual(expected.EnabledSourcebooks, StringComparer.Ordinal)}; "
            + $"profileEqual={expected is not null && actual?.ProfileInputsDigest == expected.ProfileInputsDigest}; "
            + $"catalogueEqual={historical.SourcebookSelection is not null && current.SourcebookSelection?.CatalogueInputsDigest == historical.SourcebookSelection.CatalogueInputsDigest}; "
            + $"filterEqual={historical.SourcebookSelection is not null && current.SourcebookSelection?.FilterInputsDigest == historical.SourcebookSelection.FilterInputsDigest}");
        Require(expected is not null && actual is not null && expected.BooksInputsDigest is not null
            && actual.BooksInputsDigest == expected.BooksInputsDigest
            && actual.EnabledSourcebooks.SequenceEqual(expected.EnabledSourcebooks, StringComparer.Ordinal),
            "Result capture changed the exact selected books or their input commitment.");
        Require(actual!.RulesetId == expected!.RulesetId && actual.BuildMethod == expected.BuildMethod
            && actual.SettingsProfileId == expected.SettingsProfileId
            && actual.ProfileInputsDigest == expected.ProfileInputsDigest,
            "Result capture changed the original house profile.");
        Require(historical.OriginalCharacter is not null && current.OriginalCharacter is not null
            && JsonSerializer.Serialize(current.OriginalCharacter) == JsonSerializer.Serialize(historical.OriginalCharacter),
            "Result capture changed original character bytes, revisions or auxiliary state.");
        // SourcebookSelection commits to the catalogue AND filter inventory,
        // not just selected codes. Core's V4 Essence recipe appends cyberware
        // and bioware scopes to that inventory; exact equality belongs within
        // one recipe. Selected books/profile and catalogue remain equal here.
        var oldAuthority = historical.SourcebookSelection;
        var newAuthority = current.SourcebookSelection;
        Require(oldAuthority?.IsValid() == true && newAuthority?.IsValid() == true
            && oldAuthority.Schema == newAuthority.Schema
            && oldAuthority.CatalogueInputsDigest == newAuthority.CatalogueInputsDigest
            && oldAuthority.CatalogueXmlDigest == newAuthority.CatalogueXmlDigest,
            "Result capture lost sourcebook authority or changed the book catalogue.");
    }

    private static void Native1349RetainedSelections(CharacterCreationCompletionReviewInputs inputs,
        CompletionOodaRequestSemantics historical, CharacterCreationCompletionReviewRequest review)
    {
        var fresh = CompletionOodaRequestSemantics.ForResultExecutionComplete(inputs);
        Require(fresh.Matches(review), "Fresh canonical review differs from its admitted result recipe.");
        Require(RunnerSessionCoordinator.TrySelectNativeCompletionExecution(historical,
            out var oldSchema, out var oldBooks, out var oldTransport)
            && oldSchema == CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV2
            && oldBooks && oldTransport is null, "Historical sourcebook dispatch was upgraded.");
        string historicalBytes = JsonSerializer.Serialize(historical);
        var oldRequest = historical.Bind(review);
        Require(oldRequest.EssenceResultSchema is null && oldRequest.LifecycleResultSchema is null
            && !CharacterCreationCompletionReviewRules.HasValidRuleSourceExecution(oldRequest with
            {
                EssenceResultSchema = CharacterCreationCompletionReviewSchemas.EssenceResultV1,
                LifecycleResultSchema = CharacterCreationCompletionReviewSchemas.LifecycleResultV1
            }), "Historical sourcebook transport implied Core V4 result semantics.");

        // Independent retained nulls must survive projection and reopen verbatim.
        // These are comparison tests, not a claim of private execution authority.
        foreach (var retained in new[] { fresh, fresh with { EssenceResultSchema = null },
            fresh with { LifecycleResultSchema = null },
            fresh with { EssenceResultSchema = null, LifecycleResultSchema = null } })
        {
            string bytes = JsonSerializer.Serialize(retained);
            var reopened = JsonSerializer.Deserialize<CompletionOodaRequestSemantics>(bytes)!;
            Require(reopened == retained && JsonSerializer.Serialize(reopened) == bytes
                && RunnerSessionCoordinator.TrySelectNativeCompletionExecution(reopened,
                    out var schema, out var books, out var transport)
                && schema == CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4
                && books && transport == CompletionNativeCampaignProtocol.ResultSchema,
                "Retained result/null selection changed its exact dispatch recipe on reopen.");
            var projected = reopened.Bind(review);
            Require(projected.EssenceResultSchema == retained.EssenceResultSchema
                && projected.LifecycleResultSchema == retained.LifecycleResultSchema
                && reopened.Matches(projected), "Projection filled an independently omitted result selection.");
            using var wire = JsonDocument.Parse(bytes);
            Require(wire.RootElement.TryGetProperty(nameof(retained.EssenceResultSchema), out _)
                    == (retained.EssenceResultSchema is not null)
                && wire.RootElement.TryGetProperty(nameof(retained.LifecycleResultSchema), out _)
                    == (retained.LifecycleResultSchema is not null), "Retained null result was serialized as a new value.");
        }
        Require(!RunnerSessionCoordinator.TrySelectNativeCompletionExecution(null, out _, out _, out _),
            "Omitted historical semantics acquired a fresh execution recipe.");
        Require(!RunnerSessionCoordinator.TrySelectNativeCompletionExecution(fresh with
            { RuleSourceExecutionSchema = CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV2 }, out _, out _, out _)
            && !RunnerSessionCoordinator.TrySelectNativeCompletionExecution(historical with
            { EssenceResultSchema = CharacterCreationCompletionReviewSchemas.EssenceResultV1 }, out _, out _, out _)
            && !RunnerSessionCoordinator.TrySelectNativeCompletionExecution(fresh with
            { LifecycleResultSchema = "unsupported-result" }, out _, out _, out _),
            "Mismatched Core/result versions acquired native dispatch.");
        Require(!fresh.Matches(review with { EssenceResultSchema = null })
            && !fresh.Matches(review with { LifecycleResultSchema = null })
            && !fresh.Matches(review with { RuleSourceCaptureDigest = CharacterCreationFinalizationDigest.Compute("changed") }),
            "A changed result selection or source capture matched the frozen review.");
        Require(JsonSerializer.Serialize(historical) == historicalBytes
            && JsonSerializer.Serialize(JsonSerializer.Deserialize<CompletionOodaRequestSemantics>(historicalBytes)) == historicalBytes,
            "Fresh result selection changed historical request bytes.");
    }

    internal static async Task Native1349ResultTransportAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "native1349-results");
        var owner = fixture.Owner.Capture();
        var selection = CompletionOpen(fixture).Open!.Selection;
        var identity = Native551Identity(owner);
        // The existing signed endpoint retains both comparison identities. A
        // response for another schema/request cannot trigger a fallback or retry.
        await Check(CompletionNativeCampaignProtocol.ResultSchema, response => response, accepted: true);
        await Check(null, response => response, accepted: true);
        await Check(CompletionNativeCampaignProtocol.ResultSchema,
            response => response with { Schema = CompletionNativeCampaignProtocol.SourcebookSchema }, accepted: false);
        await Check(CompletionNativeCampaignProtocol.ResultSchema,
            response => response with { RequestDigest = CharacterCreationFinalizationDigest.Compute("different-request") }, accepted: false);
        await Check(CompletionNativeCampaignProtocol.ResultSchema,
            response => response with { RequestId = Guid.NewGuid().ToString("N") }, accepted: false);
        using var invalid = await fixture.Account.AdmitNativeCampaignOperationAsync(owner, selection, identity, () => true,
            purchaseExecution: true, sourcebookSelection: true,
            nativeResultSchema: CompletionNativeCampaignProtocol.SourcebookSchema);
        Require(invalid is null, "A historical transport name was accepted as an explicit result selector.");

        async Task Check(string? resultSchema,
            Func<CompletionNativeCampaignResponse, CompletionNativeCampaignResponse> transform, bool accepted)
        {
            int calls = 0;
            using var transport = new AndroidNativeCampaignHttpTransport(new Native1154SignedHandler(fixture, (request, _) =>
            {
                calls++;
                Require(request.Schema == (resultSchema ?? CompletionNativeCampaignProtocol.SourcebookSchema),
                    "Account signing changed the requested transport version.");
                Require(resultSchema is null
                    ? !CompletionNativeCampaignProtocol.ValidResultRequest(request)
                    : CompletionNativeCampaignProtocol.ValidResultRequest(request)
                        && !CompletionNativeCampaignProtocol.ValidSourcebookRequest(request),
                    "Transport validators accepted the wrong explicit request schema.");
                return Native564Json(transform(Native551Response(request) with { Schema = request.Schema }));
            }));
            using var operation = await fixture.Account.AdmitNativeCampaignOperationAsync(owner, selection, identity, () => true,
                transport: transport, purchaseExecution: true, sourcebookSelection: true, nativeResultSchema: resultSchema);
            Require(operation is not null, "SETUP: signed result/sourcebook operation unavailable.");
            var observed = await Task.Run(() => operation!.Observe(CharacterCreationCampaignPhase.Preparation, default));
            Require(calls == 1 && observed.Failure == (accepted
                    ? CharacterCreationCampaignFailure.None : CharacterCreationCampaignFailure.Unavailable),
                "Native transport accepted a mismatched result response or changed the signed route.");
            if (!accepted)
            {
                var repeated = await Task.Run(() => operation!.Observe(CharacterCreationCampaignPhase.Preparation, default));
                Require(repeated.Failure == CharacterCreationCampaignFailure.Unavailable && calls == 1,
                    "An uncertain result observation retried or fell back to a historical protocol.");
            }
        }
    }

    private static string Native577Decision(string digest, CharacterCreationCompletionReviewInputs inputs)
        => JsonSerializer.Serialize(new
        {
            schema = CompletionOodaDecisionReader.Schema, scopeDigest = digest, round = 1,
            kind = "candidate", reason = "Retain this ready fixture.", candidateId = "candidate-a",
            coverage = Enum.GetValues<CompletionOodaAspect>().Select(aspect =>
                new { aspect = aspect.ToString(), disposition = "Evaluated", reason = "Retained fixture choices." }),
            choices = new
            {
                attributeTargets = Array.Empty<object>(), attributeKarmaTargets = Array.Empty<object>(),
                skillTargets = Array.Empty<object>(), nativeLanguageSourceId = (string?)null,
                additionalSkillKarmaPurchases = Array.Empty<object>(), rankedTraditions = Array.Empty<object>(),
                rankedStreams = Array.Empty<object>(), rankedSpells = Array.Empty<object>(),
                rankedComplexForms = Array.Empty<object>(), rankedAdeptPowers = Array.Empty<object>(),
                desiredTotalMysticAdeptPowerPoints = (int?)null, additionalQualityOptionIds = Array.Empty<string>(),
                additionalContacts = Array.Empty<object>(),
                totalKarmaInvestment = inputs.Lifestyles.Gear.Resources.PendingDraft?.KarmaInvestment ?? 0,
                purchaseTargets = Array.Empty<object>(), startingLifestyleId = (Guid?)null
            }
        });

    // This version-specific synthetic transport verifies actual account signatures
    // without changing the historical V1/V2 handler or permitting network fallback.
    private sealed class Native1154SignedHandler(ContinuationAccountFixture fixture,
        Func<CompletionNativeCampaignRequest, CancellationToken, HttpResponseMessage> reply) : HttpMessageHandler
    {
        private readonly HashSet<string> requests = [], packets = [];
        protected override HttpResponseMessage Send(HttpRequestMessage message, CancellationToken ct)
        {
            using var output = new MemoryStream();
            message.Content!.CopyTo(output, null, ct);
            byte[] body = output.ToArray();
            var comparison = JsonSerializer.Deserialize<CompletionNativeCampaignRequest>(body,
                CompletionNativeCampaignProtocol.CreateJsonOptions())!;
            string Header(string key) => message.Headers.GetValues(key).Single();
            Require((CompletionNativeCampaignProtocol.ValidSourcebookRequest(comparison)
                    || CompletionNativeCampaignProtocol.ValidResultRequest(comparison))
                && message.RequestUri == new Uri("https://chummer.run" + CompletionNativeCampaignProtocol.PurchasePath)
                && message.Version == System.Net.HttpVersion.Version11
                && message.VersionPolicy == HttpVersionPolicy.RequestVersionExact
                && message.Headers.Authorization?.Parameter == "continuation-test-token",
                "Sourcebook observation changed the signed endpoint or transport.");
            Require(requests.Add(comparison.RequestId)
                && packets.Add(Header(AndroidAccountLinkRequestAuthority.PacketKeyHeader)),
                "Sourcebook observation reused a signed packet.");
            var payload = AndroidAccountLinkRequestAuthority.CreateCanonicalPayload(message.Method,
                message.RequestUri!.AbsolutePath, Header(AndroidAccountLinkRequestAuthority.InstallationHeader),
                Header(AndroidAccountLinkRequestAuthority.GrantHeader),
                long.Parse(Header(AndroidAccountLinkRequestAuthority.IssuedHeader)),
                Header(AndroidAccountLinkRequestAuthority.PacketKeyHeader), body);
            using var key = System.Security.Cryptography.RSA.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(fixture.Keys.PublicKey!), out _);
            Require(key.VerifyData(payload, Convert.FromBase64String(Header(AndroidAccountLinkRequestAuthority.SignatureHeader)),
                System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1),
                "Sourcebook observation did not carry the actual account proof.");
            return reply(comparison, ct);
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken ct)
            => throw new InvalidOperationException("Sourcebook proof transport must remain synchronous.");
    }

    // The shared account fixture must never fall through to real networking when
    // an older test unexpectedly reaches the new native execution path.
    private sealed class Native577NoNetworkHandler : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct)
            => throw new InvalidOperationException("This test must explicitly provide a synthetic native observation.");
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => throw new InvalidOperationException("Real networking is forbidden in the native harness.");
    }

    private sealed class Native577CompletionProxy(IOwnerBoundCharacterCreationCompletionService core, bool loseDraftReply)
        : IOwnerBoundCharacterCreationCompletionService
    {
        internal string? LastDraftCommandBytes { get; private set; }
        internal int DraftApplyCalls { get; private set; }
        public CharacterCreationFoundationResult<CharacterCreationCompletionApplyReview> Review(OwnerContextStamp owner,
            CharacterWorkspaceId workspace, CharacterCreationCompletionReviewRequest request, CharacterCreationStartingCashChoice cash,
            CancellationToken ct = default) => core.Review(owner, workspace, request, cash, ct);
        public CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt> Apply(OwnerContextStamp owner,
            CharacterCreationCompletionApplyRequest request, CancellationToken ct = default) => core.Apply(owner, request, ct);
        public CharacterCreationFoundationResult<CharacterCreationStartingNuyenSource> LoadStartingCashWithCampaign(OwnerContextStamp owner,
            CharacterWorkspaceId workspace, CharacterCreationCompletionReviewRequest request, CharacterCreationCampaignExecutionContext campaign,
            CancellationToken ct = default) => core.LoadStartingCashWithCampaign(owner, workspace, request, campaign, ct);
        public CharacterCreationFoundationResult<CharacterCreationCompletionApplyReview> ReviewWithCampaign(OwnerContextStamp owner,
            CharacterWorkspaceId workspace, CharacterCreationCompletionReviewRequest request, CharacterCreationStartingCashChoice cash,
            CharacterCreationCampaignExecutionContext campaign, CancellationToken ct = default)
            => core.ReviewWithCampaign(owner, workspace, request, cash, campaign, ct);
        public CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt> ApplyWithCampaign(OwnerContextStamp owner,
            CharacterCreationCompletionApplyRequest request, CharacterCreationCampaignExecutionContext campaign, CancellationToken ct = default)
            => core.ApplyWithCampaign(owner, request, campaign, ct);
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReview> ReviewDraftWithCampaign(OwnerContextStamp owner,
            CharacterWorkspaceId workspace, CharacterCreationCompletionReviewRequest request, CharacterCreationCampaignExecutionContext campaign,
            CancellationToken ct = default) => core.ReviewDraftWithCampaign(owner, workspace, request, campaign, ct);
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftComputation> PrepareDraftReviewWithCampaign(OwnerContextStamp owner,
            CharacterWorkspaceId workspace, CharacterCreationCompletionReviewRequest request, CharacterCreationCampaignExecutionContext campaign,
            CancellationToken ct = default) => core.PrepareDraftReviewWithCampaign(owner, workspace, request, campaign, ct);
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReview> CompleteDraftReviewWithCampaign(OwnerContextStamp owner,
            CharacterWorkspaceId workspace, CharacterCreationCompletionReviewRequest request, CharacterCreationCompletionDraftComputation computation,
            CharacterCreationCampaignExecutionContext campaign, CancellationToken ct = default)
            => core.CompleteDraftReviewWithCampaign(owner, workspace, request, computation, campaign, ct);
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftApplyComputation> PrepareDraftApplyWithCampaign(OwnerContextStamp owner,
            CharacterCreationCompletionDraftApplyRequest request, CharacterCreationCampaignExecutionContext campaign, CancellationToken ct = default)
            => core.PrepareDraftApplyWithCampaign(owner, request, campaign, ct);
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt> ApplyCalculatedDraftWithCampaign(OwnerContextStamp owner,
            CharacterCreationCompletionDraftApplyRequest request, CharacterCreationCompletionDraftApplyComputation calculation,
            CharacterCreationCampaignExecutionContext campaign, CancellationToken ct = default)
        {
            DraftApplyCalls++;
            LastDraftCommandBytes = JsonSerializer.Serialize(request);
            var result = core.ApplyCalculatedDraftWithCampaign(owner, request, calculation, campaign, ct);
            if (loseDraftReply && result.Value is not null) throw new IOException("Synthetic reply lost after durable Core commit");
            return result;
        }
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt> ApplyDraftWithCampaign(OwnerContextStamp owner,
            CharacterCreationCompletionDraftApplyRequest request, CharacterCreationCampaignExecutionContext campaign, CancellationToken ct = default)
        {
            DraftApplyCalls++;
            LastDraftCommandBytes = JsonSerializer.Serialize(request);
            var result = core.ApplyDraftWithCampaign(owner, request, campaign, ct);
            if (loseDraftReply && result.Value is not null) throw new IOException("Synthetic reply lost after durable Core commit");
            return result;
        }
        public CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt> LookupDraft(OwnerContextStamp owner,
            CharacterCreationCompletionDraftReceiptLookup request, CancellationToken ct = default) => core.LookupDraft(owner, request, ct);
    }

    // Harness-only, invocation-local metadata. First-chance observations are not
    // proof that an exception caused the returned result. Never read Message,
    // Data, ToString(), stack text, file paths, or any character/source payload.
    private sealed class NativePreparationReturn1621 : IDisposable
    {
        private static readonly AsyncLocal<NativePreparationReturn1621?> Active = new();
        private static long nextInvocation;
        [ThreadStatic] private static bool recording;
        private readonly long invocation = Interlocked.Increment(ref nextInvocation);
        private readonly NativePreparationReturn1621? previous = Active.Value;
        private readonly List<string> samples = [];
        private readonly Dictionary<string, int> currentFailures = new(StringComparer.Ordinal);
        private const int SampleLimit = 12;
        private int observed, stopped, observerErrors;
        private bool phaseRefusalSite, currentGateSite;

        internal NativePreparationReturn1621()
        {
            Active.Value = this;
            AppDomain.CurrentDomain.FirstChanceException += Observe;
        }

        private void Observe(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs args)
        {
            if (!ReferenceEquals(Active.Value, this) || recording || Volatile.Read(ref stopped) != 0) return;
            recording = true;
            try
            {
                var error = args.Exception;
                var method = error.TargetSite;
                var declaring = method?.DeclaringType;
                string type = error.GetType().FullName ?? error.GetType().Name;
                string site = (declaring?.FullName ?? "unavailable") + "." + (method?.Name ?? "unavailable");
                lock (samples)
                {
                    if (Volatile.Read(ref stopped) != 0) return;
                    observed++;
                    phaseRefusalSite |= error is InvalidOperationException
                        && (Within(declaring, typeof(RunnerSessionCoordinator.NativeCompletionPreparationCampaign))
                            || declaring == typeof(CompletionOodaCampaignExecution));
                    currentGateSite |= error is UnauthorizedAccessException
                        && declaring == typeof(AndroidAccountLinkService.NativeCampaignOperation)
                        && method?.Name == "Current";
                    if (error is AndroidAccountLinkService.NativeCampaignCurrentException refusal)
                    {
                        string reason = refusal.Failure.ToString();
                        currentFailures[reason] = currentFailures.GetValueOrDefault(reason) + 1;
                    }
                    // Retain the first eleven and the latest event; cap each metadata field.
                    string sample = type[..Math.Min(type.Length, 128)] + " @ " + site[..Math.Min(site.Length, 192)];
                    if (samples.Count < SampleLimit) samples.Add(sample);
                    else samples[SampleLimit - 1] = sample;
                }
            }
            catch { Interlocked.Increment(ref observerErrors); }
            finally { recording = false; }
        }

        private static bool Within(Type? candidate, Type expected)
        {
            for (; candidate is not null; candidate = candidate.DeclaringType)
                if (candidate == expected) return true;
            return false;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref stopped, 1);
            AppDomain.CurrentDomain.FirstChanceException -= Observe;
            Active.Value = previous;
        }

        internal void Write(CharacterCreationFoundationResult<CompletionAssistantProposal> result)
        {
            lock (samples)
            {
                Console.WriteLine("DIAG native1621:preparation-return " + JsonSerializer.Serialize(new
                {
                    invocation,
                    outcome = result.Outcome switch
                    {
                        CharacterCreationFoundationOutcomes.Success => "success",
                        CharacterCreationFoundationOutcomes.Blocked => "blocked",
                        CharacterCreationFoundationOutcomes.Invalid => "invalid",
                        _ => "other"
                    },
                    blockers = result.Blockers.Select(ClassifyBlocker).Distinct().ToArray(),
                    unknown_blockers = result.Blockers.Count(blocker => ClassifyBlocker(blocker) == "other"),
                    first_chance_events = observed,
                    omitted_events = Math.Max(0, observed - samples.Count),
                    observer_errors = Volatile.Read(ref observerErrors),
                    phase_refusal_site_seen = phaseRefusalSite,
                    current_gate_site_seen = currentGateSite,
                    current_failure_categories = currentFailures,
                    exception_type_and_method = samples.ToArray()
                }));
            }
        }

        // Every emitted blocker label is static and explicitly allowlisted.
        private static string ClassifyBlocker(string blocker) => blocker switch
        {
            "completion-assistant-intent-invalid" => "intent-invalid",
            "completion-assistant-archetype-baseline-unavailable" => "archetype-baseline-unavailable",
            "completion.android.original-recovery-required" => "recovery-required",
            "completion.ooda.stale" => "stale",
            "completion.android.selection-unavailable" => "selection-unavailable",
            "completion.android.link-required" => "link-required",
            "completion.android.storage-unavailable" => "storage-unavailable",
            "completion.android.canceled-local" => "canceled-local",
            "completion.ai-disabled" => "ai-disabled",
            "completion.android.execution-identity-invalid" => "execution-identity-invalid",
            "completion.android.intent-binding-unavailable" => "intent-binding-unavailable",
            "completion.ooda.rule-source-execution-unavailable" => "rule-source-execution-unavailable",
            CharacterCreationCampaignExecutionContext.Blocker => "campaign",
            CharacterCreationCompleteAssessment.FixedAuthorityUnavailable => "fixed-authority",
            CharacterCreationCompleteAssessment.Invalid => "assessment-invalid",
            CharacterCreationCompletionReviewSchemas.AuthorityUnavailable => "review-authority-unavailable",
            CharacterCreationSourcebookSelectionAuthority.Unavailable => "sourcebook-unavailable",
            CharacterCreationSourcebookSelectionAuthority.Invalid => "sourcebook-invalid",
            _ => "other"
        };
    }

}
