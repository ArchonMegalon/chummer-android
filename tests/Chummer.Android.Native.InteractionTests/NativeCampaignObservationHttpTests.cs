using System.Net;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Run.Contracts.Completion;

// AUTHORED, UNRUN. Transport/owner tests with the existing signature-checking
// HTTP fixture. Synthetic responses are not proof of real campaign admission.
internal static partial class AfterRunAuthorityHarness
{
    private static async Task RunNativeCampaignObservationCasesAsync()
    {
        await NativeCampaignPacketBudgetsAsync();
        await NativeQualityPlanningCaptureRevalidateAsync();
        await NativeQualityPlanningOwnerExpiryAsync();
        await NativeQualityPlanningPacketBudgetAsync();
        await NativeCampaignSingleObservationReplayAsync();
        await NativeCampaignSingleObservationGuardsAsync();
        await Native564PrecommitCasesAsync();
        await Native551TransportAsync();
        await Native551LeaseAsync();
        await Native551OwnerRaceAsync();
        await Native551ResponseValidationAsync();
    }

    private static async Task NativeCampaignPacketBudgetsAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native-packet-budgets");
        var owner = f.Owner.Capture();
        int signatures = 0;
        f.Keys.BeforeRelease = () => { Interlocked.Increment(ref signatures); return Task.CompletedTask; };
        foreach (bool singleObservation in new[] { true, false })
        foreach (var phase in new[] { CharacterCreationCampaignPhase.Preparation,
            CharacterCreationCampaignPhase.Review, CharacterCreationCampaignPhase.Apply })
        {
            int before = signatures;
            int budget = singleObservation ? 1 : AndroidAccountLinkService.NativeCampaignOperation.ObservationsPerPhase;
            var handler = new Native564Handler(f, (request, _) => Native564Json(Native551Response(request)));
            using var transport = new AndroidNativeCampaignHttpTransport(handler);
            using var operation = await f.Account.AdmitNativeCampaignOperationAsync(owner,
                CompletionOpen(f).Open!.Selection, Native551Identity(owner), static () => true,
                transport: transport, admittedPhase: phase, singleObservation: singleObservation);
            Require(operation is not null && signatures == before + budget && handler.Calls == 0,
                "Admission prepared the wrong number of signed packets or performed I/O.");
            await Task.Run(() =>
            {
                Require(f.Owner.TryAcquire(owner, out var lease), "Packet budget fixture owner lease unavailable.");
                using (lease)
                {
                    for (int i = 0; i < budget; i++)
                        Require(operation!.Observe(phase, default).Failure == CharacterCreationCampaignFailure.None,
                            "An unused packet was refused within the admitted budget.");
                    Require(operation!.Observe(phase, default).Failure == CharacterCreationCampaignFailure.Unavailable
                        && operation.HasFailed, "Exhausted observation authority did not latch refusal.");
                    Require(operation.Observe(phase, default).Failure == CharacterCreationCampaignFailure.Unavailable,
                        "An exhausted operation recovered or replayed a packet.");
                }
            });
            Require(signatures == before + budget && handler.Calls == budget && handler.AsyncCalls == 0
                && handler.Ids.Count == budget && handler.PacketIds.Count == budget,
                "Observation replenished signatures, reused a proof or changed the request budget.");
        }
    }

    private static async Task NativeQualityPlanningCaptureRevalidateAsync()
    {
        foreach (bool purchase in new[] { false, true })
        {
            ContinuationAccountFixture? captured = null;
            var handlers = new List<Native564Handler>();
            var clock = new Native1494Clock();
            string requestSchema = purchase ? CompletionNativeCampaignProtocol.PurchaseSchema : CompletionNativeCampaignProtocol.Schema;
            using var f = new ContinuationAccountFixture(() =>
            {
                var handler = new Native564Handler(captured!, (request, _) =>
                {
                    Require(captured!.Account.OwnerAuthority.IsLeaseHeldOnCurrentThread
                        && request.Phase == CharacterCreationCampaignPhase.Preparation && request.Schema == requestSchema,
                        "Planning observation lost its owner lease, phase or execution schema.");
                    clock.Advance(TimeSpan.FromSeconds(59));
                    return Native564Json(Native551Response(request) with { Schema = request.Schema });
                });
                handlers.Add(handler);
                return new AndroidNativeCampaignHttpTransport(handler);
            });
            captured = f;
            await f.LinkAsync("subject", "native-planning-capture-revalidate");
            var owner = f.Owner.Capture();
            var identity = Native551Identity(owner);
            var binding = new CharacterCreationCampaignBinding(CharacterCreationCampaignBinding.SchemaV1, identity,
                CharacterCreationFinalizationDigest.ComputeUtf8("synthetic-transition"));
            int signatures = 0;
            f.Keys.BeforeRelease = async () =>
            {
                Require(!f.Account.OwnerAuthority.IsLeaseHeldOnCurrentThread, "Planning signed under an owner lease.");
                await Task.Yield();
                Require(!f.Account.OwnerAuthority.IsLeaseHeldOnCurrentThread, "Planning resumed signing under an owner lease.");
                Interlocked.Increment(ref signatures);
            };
            using var reads = RunnerSessionCoordinator.CreateNativeQualityPlanningScope(f.Account, owner,
                CompletionOpen(f).Open!.Selection, binding, f.Owner, static () => true, null,
                purchase ? CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV2
                    : CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV1,
                sourcebooks: false, resultSchema: null, clock: clock);
            Require(signatures == 0 && handlers.Count == 0, "Creating a planning scope admitted authority early.");
            clock.Advance(TimeSpan.FromSeconds(125));
            var context = CharacterCreationCampaignExecutionContext.Capture(reads, CharacterCreationCampaignPhase.Preparation);
            Require(context.Binding == binding && reads.InitialObservation?.Failure == CharacterCreationCampaignFailure.None
                && signatures == 1 && handlers.Count == 1 && handlers[0].Calls == 1
                && !f.Account.OwnerAuthority.IsLeaseHeldOnCurrentThread,
                "Capture did not consume exactly one fresh proof and release its owner lease.");
            // Detached computation may outlast the disposed Capture operation.
            clock.Advance(TimeSpan.FromSeconds(125));
            var observed = context.Revalidate(binding);
            Require(observed == reads.InitialObservation && observed.Failure == CharacterCreationCampaignFailure.None
                && !reads.HasFailed && !reads.HasExpired && signatures == 2 && handlers.Count == 2
                && handlers.All(h => h.Calls == 1 && h.AsyncCalls == 0)
                && handlers.SelectMany(h => h.Ids).Distinct().Count() == 2
                && handlers.SelectMany(h => h.PacketIds).Distinct().Count() == 2
                && !f.Account.OwnerAuthority.IsLeaseHeldOnCurrentThread,
                "Capture/Revalidate did not consume two distinct fresh proofs with precisely two signatures.");
            reads.Dispose();
            Require(context.Revalidate(binding).Failure == CharacterCreationCampaignFailure.Unavailable
                && reads.HasFailed && signatures == 2 && handlers.Count == 2 && handlers.Sum(h => h.Calls) == 2,
                "Disposed planning authority admitted or replayed another proof.");
        }
    }

    private static async Task NativeQualityPlanningOwnerExpiryAsync()
    {
        foreach (string fault in new[] { "owner", "expired" })
        {
            ContinuationAccountFixture? captured = null;
            var handlers = new List<Native564Handler>();
            var clock = new Native1494Clock();
            using var f = new ContinuationAccountFixture(() =>
            {
                var handler = new Native564Handler(captured!, (request, _) =>
                {
                    Require(captured!.Account.OwnerAuthority.IsLeaseHeldOnCurrentThread,
                        "Planning boundary observation lost its owner lease.");
                    if (fault == "expired" && handlers.Count == 2) clock.Advance(TimeSpan.FromSeconds(60));
                    return Native564Json(Native551Response(request));
                });
                handlers.Add(handler);
                return new AndroidNativeCampaignHttpTransport(handler);
            });
            captured = f;
            await f.LinkAsync("subject", "native-planning-boundary");
            var owner = f.Owner.Capture();
            var binding = new CharacterCreationCampaignBinding(CharacterCreationCampaignBinding.SchemaV1,
                Native551Identity(owner), CharacterCreationFinalizationDigest.ComputeUtf8("synthetic-transition"));
            int signatures = 0;
            Task CountSignature()
            {
                Require(!f.Account.OwnerAuthority.IsLeaseHeldOnCurrentThread, "Planning boundary signed under an owner lease.");
                Interlocked.Increment(ref signatures);
                return Task.CompletedTask;
            }
            f.Keys.BeforeRelease = CountSignature;
            using var reads = RunnerSessionCoordinator.CreateNativeQualityPlanningScope(f.Account, owner,
                CompletionOpen(f).Open!.Selection, binding, f.Owner, static () => true, null,
                CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV1,
                sourcebooks: false, resultSchema: null, clock: clock);
            var context = CharacterCreationCampaignExecutionContext.Capture(reads, CharacterCreationCampaignPhase.Preparation);
            Require(context.Binding == binding && signatures == 1 && handlers.Count == 1 && handlers[0].Calls == 1,
                "Planning boundary fixture did not capture one proof.");
            if (fault == "owner")
            {
                // Count campaign proofs separately from synthetic account linking.
                f.Keys.BeforeRelease = null;
                await f.LinkAsync("other-subject", "native-planning-other-owner");
                await f.LinkAsync("subject", "native-planning-owner-returned");
                f.Keys.BeforeRelease = CountSignature;
                Require(f.Owner.Capture() != owner, "Owner ABA did not advance the fixture authority.");
            }
            Require(context.Revalidate(binding).Failure == CharacterCreationCampaignFailure.Unavailable
                && reads.HasFailed && reads.HasExpired == (fault == "expired"),
                "Planning ignored the owner epoch or the exact admitted-operation expiry boundary: " + fault);
            int expected = fault == "owner" ? 1 : 2;
            Require(context.Revalidate(binding).Failure == CharacterCreationCampaignFailure.Unavailable
                && signatures == expected && handlers.Count == expected
                && handlers.All(h => h.Calls == 1 && h.AsyncCalls == 0)
                && handlers.SelectMany(h => h.Ids).Distinct().Count() == expected
                && handlers.SelectMany(h => h.PacketIds).Distinct().Count() == expected
                && !f.Account.OwnerAuthority.IsLeaseHeldOnCurrentThread,
                "Refused planning recovered, resigned, replayed or leaked its owner lease: " + fault);
        }
    }

    private static async Task NativeQualityPlanningPacketBudgetAsync()
    {
        ContinuationAccountFixture? captured = null;
        var handlers = new List<Native564Handler>();
        using var f = new ContinuationAccountFixture(() =>
        {
            var handler = new Native564Handler(captured!, (request, _) => Native564Json(Native551Response(request)));
            handlers.Add(handler);
            return new AndroidNativeCampaignHttpTransport(handler);
        });
        captured = f;
        await f.LinkAsync("subject", "native-planning-budget");
        var owner = f.Owner.Capture();
        var identity = Native551Identity(owner);
        var selection = CompletionOpen(f).Open!.Selection;
        var binding = new CharacterCreationCampaignBinding(CharacterCreationCampaignBinding.SchemaV1, identity,
            CharacterCreationFinalizationDigest.ComputeUtf8("synthetic-transition"));
        int signatures = 0;
        f.Keys.BeforeRelease = () => { Interlocked.Increment(ref signatures); return Task.CompletedTask; };
        using var reads = RunnerSessionCoordinator.CreateNativeQualityPlanningScope(f.Account, owner, selection,
            binding, f.Owner, static () => true, null, CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV1,
            sourcebooks: false, resultSchema: null);
        int budget = AndroidAccountLinkService.NativeCampaignOperation.ObservationsPerPhase;
        for (int i = 0; i < budget; i++)
        {
            var observed = reads.Observe(CharacterCreationCampaignPhase.Preparation, default);
            Require(observed.Failure == CharacterCreationCampaignFailure.None && observed.Binding == binding
                && signatures == i + 1 && handlers.Count == i + 1 && handlers[i].Calls == 1,
                "Planning did not prepare and consume exactly one signed packet per fresh admission.");
        }
        Require(reads.Observe(CharacterCreationCampaignPhase.Preparation, default).Failure
                == CharacterCreationCampaignFailure.Unavailable && reads.HasFailed
            && reads.Observe(CharacterCreationCampaignPhase.Preparation, default).Failure
                == CharacterCreationCampaignFailure.Unavailable,
            "Separate admissions bypassed the aggregate planning bound or its failure latch.");
        Require(signatures == budget && handlers.Count == budget && handlers.All(h => h.Calls == 1 && h.AsyncCalls == 0)
            && handlers.SelectMany(h => h.Ids).Distinct().Count() == budget
            && handlers.SelectMany(h => h.PacketIds).Distinct().Count() == budget,
            "Planning replenished its aggregate budget or reused a request/proof across admissions.");
    }

    private static async Task NativeCampaignSingleObservationReplayAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native-single-replay");
        var owner = f.Owner.Capture();
        var selection = CompletionOpen(f).Open!.Selection;
        var identity = Native551Identity(owner);
        CompletionNativeCampaignResponse? first = null;
        var requests = new HashSet<string>();
        var packets = new HashSet<string>();
        int signatures = 0;
        f.Keys.BeforeRelease = () => { Interlocked.Increment(ref signatures); return Task.CompletedTask; };
        foreach (string outcome in new[] { "success", "unknown", "cached" })
        {
            int before = signatures;
            var handler = new Native564Handler(f, (request, _) =>
            {
                if (outcome == "unknown") throw new HttpRequestException("Synthetic transport loss.");
                first ??= Native551Response(request);
                return Native564Json(first);
            });
            using var transport = new AndroidNativeCampaignHttpTransport(handler);
            using var operation = await f.Account.AdmitNativeCampaignOperationAsync(owner, selection, identity,
                static () => true, transport: transport, singleObservation: true);
            Require(operation is not null && signatures == before + 1 && handler.Calls == 0,
                "Single observation admission did not prepare exactly one proof.");
            var observed = operation!.Observe(CharacterCreationCampaignPhase.Preparation, default);
            Require(observed.Failure == (outcome == "success" ? CharacterCreationCampaignFailure.None
                    : CharacterCreationCampaignFailure.Unavailable),
                "Single observation accepted a lost or replayed response: " + outcome);
            Require(operation.Observe(CharacterCreationCampaignPhase.Preparation, default).Failure
                    == CharacterCreationCampaignFailure.Unavailable && operation.HasFailed
                && operation.Observe(CharacterCreationCampaignPhase.Review, default).Failure
                    == CharacterCreationCampaignFailure.Unavailable
                && signatures == before + 1 && handler.Calls == 1 && handler.AsyncCalls == 0,
                "A used or uncertain single observation was retried, resigned or changed phase.");
            Require(requests.Add(handler.Ids.Single()) && packets.Add(handler.PacketIds.Single()),
                "A new admission reused an earlier request or proof identity.");
        }
    }

    private static async Task NativeCampaignSingleObservationGuardsAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native-single-guards");
        foreach (string fault in new[] { "phase", "expired", "caller-cancel", "operation-cancel", "disposed",
            "host", "grant", "owner" })
        {
            var owner = f.Owner.Capture();
            var clock = new Native1494Clock();
            bool current = true;
            using var callerCancellation = new CancellationTokenSource();
            using var operationCancellation = new CancellationTokenSource();
            var handler = new Native564Handler(f, (request, _) => Native564Json(Native551Response(request)));
            using var transport = new AndroidNativeCampaignHttpTransport(handler);
            using var operation = await f.Account.AdmitNativeCampaignOperationAsync(owner,
                CompletionOpen(f).Open!.Selection, Native551Identity(owner), () => current,
                operationCancellation.Token, transport: transport, clock: clock, singleObservation: true);
            Require(operation is not null, "Single observation guard fixture admission failed.");
            switch (fault)
            {
                case "expired": clock.Advance(TimeSpan.FromSeconds(60)); break;
                case "caller-cancel": callerCancellation.Cancel(); break;
                case "operation-cancel": operationCancellation.Cancel(); break;
                case "disposed": operation!.Dispose(); break;
                case "host": current = false; break;
                case "grant": await f.LinkAsync("subject", "native-single-new-grant"); break;
                case "owner":
                    await f.LinkAsync("other-subject", "native-single-other-owner");
                    await f.LinkAsync("subject", "native-single-owner-returned");
                    break;
            }
            bool canceled = false;
            try
            {
                Require(operation!.Observe(fault == "phase" ? CharacterCreationCampaignPhase.Review
                        : CharacterCreationCampaignPhase.Preparation, callerCancellation.Token).Failure
                    == CharacterCreationCampaignFailure.Unavailable,
                    "Single observation bypassed its current authority guard: " + fault);
            }
            catch (OperationCanceledException) when (fault == "caller-cancel") { canceled = true; }
            Require(canceled == (fault == "caller-cancel") && operation!.HasFailed
                && operation.HasExpired == (fault == "expired")
                && operation.Observe(CharacterCreationCampaignPhase.Preparation, default).Failure
                    == CharacterCreationCampaignFailure.Unavailable && handler.Calls == 0,
                "A refused single observation lost cancellation/expiry evidence or reached I/O: " + fault);
        }
    }

    private static WorkspaceContinuationCompletionIdentity Native551Identity(OwnerContextStamp owner)
    {
        string digest = CharacterCreationFinalizationDigest.ComputeUtf8("native-observation-fixture");
        var value = new WorkspaceContinuationCompletionIdentity(owner.Owner.Value, new("runner"), 7, 7,
            new string('a', 64), digest, digest, new string('b', 64), digest, digest, string.Empty);
        // Synthetic transport comparison only; the Hub tests use actual Core.
        return value with { ObservationDigest = CharacterCreationFinalizationDigest.Compute(value) };
    }

    private static CompletionNativeCampaignResponse Native551Response(CompletionNativeCampaignRequest request)
        => new(CompletionNativeCampaignProtocol.Schema, request.RequestId,
            CompletionNativeCampaignProtocol.RequestDigest(request), CompletionNativeCampaignState.AuthenticatedAbsence,
            CompletionNativeCampaignFailure.None, CharacterCreationFinalizationDigest.ComputeUtf8("synthetic-transition"));

    private static async Task Native551TransportAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native551");
        var owner = f.Owner.Capture();
        var identity = Native551Identity(owner);
        var selection = CompletionOpen(f).Open!.Selection;
        CompletionNativeCampaignRequest? sent = null;
        f.CompletionResponse = (path, body) =>
        {
            Require(path == CompletionNativeCampaignProtocol.Path, "Native observation used the wrong signed route.");
            sent = body.Deserialize<CompletionNativeCampaignRequest>(CompletionNativeCampaignProtocol.CreateJsonOptions())!;
            return CompletionRaw(JsonSerializer.Serialize(Native551Response(sent), RoundTestJson));
        };
        var response = await f.Account.ReadNativeCampaignObservationAsync(owner, selection, identity, CharacterCreationCampaignPhase.Review);
        Require(response.Outcome == AndroidNativeCampaignObservationOutcome.Response && f.CompletionRequests == 1
            && sent?.Owner == new CompletionNativeOwnerIdentity(owner.Owner.Value, owner.AuthorityInstanceId, owner.TransitionRevision)
            && sent.CoreIdentity == identity && sent.Selection == selection, "Native observation lost captured identity.");
        // It remains detached data; a second operation receives a fresh request ID.
        var previous = response.Observation!;
        f.CompletionResponse = (_, _) => CompletionRaw(JsonSerializer.Serialize(previous, RoundTestJson));
        response = await f.Account.ReadNativeCampaignObservationAsync(owner, selection, identity, CharacterCreationCampaignPhase.Review);
        Require(response.Outcome == AndroidNativeCampaignObservationOutcome.InvalidResponse && response.Observation is null,
            "A cached observation was accepted for another request.");
        f.CompletionResponse = (_, _) => throw new HttpRequestException("Synthetic transport loss.");
        int before = f.CompletionRequests;
        response = await f.Account.ReadNativeCampaignObservationAsync(owner, selection, identity, CharacterCreationCampaignPhase.Apply);
        Require(response.Outcome == AndroidNativeCampaignObservationOutcome.Unavailable
            && f.CompletionRequests == before + 1, "Observation loss replayed a request.");
    }

    private static async Task Native551LeaseAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native551-lease");
        var owner = f.Owner.Capture();
        Require(f.Owner.TryAcquire(owner, out var lease), "Fixture owner lease unavailable.");
        using (lease)
        {
            // Deliberately do not await while holding the thread-affine lease.
            var refused = f.Account.ReadNativeCampaignObservationAsync(owner, CompletionOpen(f).Open!.Selection,
                Native551Identity(owner), CharacterCreationCampaignPhase.Apply);
            Require(refused.IsCompletedSuccessfully
                && refused.Result.Outcome == AndroidNativeCampaignObservationOutcome.OwnerLeaseHeld
                && f.CompletionRequests == 0, "Native observation reentered credentials under a Core owner lease.");
        }
        f.CompletionResponse = (_, body) => CompletionRaw(JsonSerializer.Serialize(Native551Response(
            body.Deserialize<CompletionNativeCampaignRequest>(CompletionNativeCampaignProtocol.CreateJsonOptions())!), RoundTestJson));
        Require((await f.Account.ReadNativeCampaignObservationAsync(owner, CompletionOpen(f).Open!.Selection,
            Native551Identity(owner), CharacterCreationCampaignPhase.Apply)).Outcome == AndroidNativeCampaignObservationOutcome.Response,
            "Disposed owner lease permanently blocked observations.");
    }

    private static async Task Native551OwnerRaceAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native551-race-a");
        var owner = f.Owner.Capture();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.BeforeHttpResponse = async () => { started.TrySetResult(); await release.Task; };
        f.CompletionResponse = (_, body) => CompletionRaw(JsonSerializer.Serialize(Native551Response(
            body.Deserialize<CompletionNativeCampaignRequest>(CompletionNativeCampaignProtocol.CreateJsonOptions())!), RoundTestJson));
        var pending = f.Account.ReadNativeCampaignObservationAsync(owner, CompletionOpen(f).Open!.Selection,
            Native551Identity(owner), CharacterCreationCampaignPhase.Review);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            await f.LinkAsync("other-subject", "native551-race-b").WaitAsync(TimeSpan.FromSeconds(5));
            await f.LinkAsync("subject", "native551-race-a2").WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { release.TrySetResult(); }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Require(result.Outcome == AndroidNativeCampaignObservationOutcome.OwnerChanged && result.Observation is null
            && f.CompletionRequests == 1, "Owner/grant ABA released an old native observation.");
    }

    private static async Task Native551ResponseValidationAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native551-response");
        var owner = f.Owner.Capture();
        foreach (string change in new[] { "duplicate", "unknown", "digest", "state", "oversize", "missing", "redirect" })
        {
            f.CompletionResponse = (_, body) =>
            {
                var request = body.Deserialize<CompletionNativeCampaignRequest>(CompletionNativeCampaignProtocol.CreateJsonOptions())!;
                var response = Native551Response(request);
                if (change == "digest") response = response with { RequestDigest = CharacterCreationFinalizationDigest.ComputeUtf8("wrong") };
                if (change == "state") response = response with { State = (CompletionNativeCampaignState)99 };
                string json = JsonSerializer.Serialize(response, RoundTestJson);
                if (change == "duplicate") json = json.Insert(1, "\"schema\":\"wrong\",");
                if (change == "unknown") json = json.Insert(1, "\"hasAuthority\":true,");
                if (change == "oversize") json += new string(' ', CompletionNativeCampaignProtocol.MaximumResponseBytes);
                if (change == "missing") json = "{}";
                var reply = CompletionRaw(json, change == "redirect" ? HttpStatusCode.TemporaryRedirect : HttpStatusCode.OK);
                if (change == "redirect") reply.Headers.Location = new Uri("https://example.invalid/");
                return reply;
            };
            int before = f.CompletionRequests;
            var result = await f.Account.ReadNativeCampaignObservationAsync(owner, CompletionOpen(f).Open!.Selection,
                Native551Identity(owner), CharacterCreationCampaignPhase.Preparation);
            Require(result.Observation is null && result.Outcome != AndroidNativeCampaignObservationOutcome.Response
                && f.CompletionRequests == before + 1, "Malformed/redirect observation escaped: " + change);
        }
    }
}
