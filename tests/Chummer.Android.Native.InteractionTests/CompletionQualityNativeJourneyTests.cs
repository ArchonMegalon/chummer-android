using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Creation;
using Chummer.Run.Contracts.Completion;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCompletionQualityNative8539Async(string contentRoot, bool verifyDiagnostics = true,
        bool profileSources = false)
    {
        Console.WriteLine("START actual native Complete V5 Quality journey (synthetic peer/advice)");
        // Actual coordinator, account signing, Complete V5 Core, durable custody
        // and native save/reopen services. The HTTP peer and advice are synthetic;
        // this ready fixture does not qualify provider quality or a physical UI.
        ContinuationAccountFixture? accountFixture = null;
        var phases = new List<CharacterCreationCampaignPhase>();
        var campaignReads = new List<(CharacterCreationCampaignPhase Phase, long Milliseconds)>();
        var journeyClock = System.Diagnostics.Stopwatch.StartNew();
        using var fixture = new ContinuationAccountFixture(() =>
            new AndroidNativeCampaignHttpTransport(new Native1154SignedHandler(accountFixture!, (request, _) =>
            {
                Require(CompletionNativeCampaignProtocol.ValidResultRequest(request), "Unexpected campaign protocol.");
                phases.Add(request.Phase);
                campaignReads.Add((request.Phase, journeyClock.ElapsedMilliseconds));
                return Native564Json(Native551Response(request) with { Schema = CompletionNativeCampaignProtocol.ResultSchema });
            })), productionDeadlines: true);
        accountFixture = fixture;
        await fixture.LinkAsync("subject", "quality-native8539");
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: fixture.Owner,
            accountService: fixture.Account, creationCompletion: true, creationFinalization: true,
            productionCreationOverview: true);
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: false);
        CloneFinalizationRecordFixture(runtime, fixture.Owner.Capture().Owner, before);
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        var owner = fixture.Owner.Capture();
        var exporter = new WorkspaceContinuationExportService(new FileWorkspaceStore(runtime.StateDirectory), fixture.Owner);
        var exported = exporter.Export(owner, runtime.Id);
        Require(exported.Success && exported.Value is not null, "SETUP real owner export unavailable.");
        fixture.ListRows = new JsonArray(ContinuationRow(exported.Value!));
        var loaded = await runtime.Coordinator.LoadCreationCompletionPolicyInputsAsync();
        Require(loaded.Value?.RuleSourceExecutionSchema == CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4,
            "SETUP real result inputs unavailable: " + string.Join(",", loaded.Blockers));
        var inputs = loaded.Value!;
        Console.WriteLine("INFO native8539 real Core inputs loaded");
        var intent = new CompletionAssistantIntent(owner, inputs.SnapshotDigest, CompletionAssistantRules.GeneralSurvivor, new([], []), new())
        { MaximumAdditionalPurchaseSpend = 0m, MaximumAdditionalPowerPointKarmaSpend = 0 };
        var files = CompletionFiles(runtime);
        CompletionOodaPreparedContext? prepared = null;
        CompletionRoundRequest? open = null;
        CompletionRoundResponse? selected = null;
        CharacterCreationCompletionPlanRequest? candidate = null;
        string? decision = null;
        int paid = 0, qualityReads = 0, reviews = 0, confirmations = 0;
        DateTimeOffset deadline = default;
        var routes = new List<string>();
        runtime.Coordinator.ObserveNativeIntentRoundtrip1480 = (_, _, local, remote) =>
        {
            Require(remote.Value is not null, "Transported preparation failed.");
            if (verifyDiagnostics) VerifyCompletionDiagnosticReuse8541(local);
            prepared = local with { Campaign = null, RuleSources = null, FreshEvaluation = null, OriginalReviewAdmission = null };
            Console.WriteLine("INFO native8539 exact local/transported preparation ready");
        };

        CompletionQualityBundleQuote Quote(CompletionQualityBundleSelection choice)
        {
            var binding = prepared!.AuthorizedBaseline.CampaignAuthority!;
            var reader = ActivatorUtilities.CreateInstance<WorkspaceContinuationCompletionReader>(runtime.Services);
            // This is the synthetic SERVER peer. The production server creates a
            // phase-specific campaign adapter under its request deadline; it does
            // not borrow one Android 60-second operation for the whole quote.
            // Native preparation/final review/Apply still use the real signed
            // Android operations with their unchanged lifetime and read budget.
            using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(600));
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
                        var quote = CompletionQualityBundleReview.Prepare(live, candidate!, choice, lifetime.Token);
                        Require(quote.Quote is not null, "SETUP real Complete quote unavailable: " + string.Join(",", quote.Blockers));
                        lifetime.Token.ThrowIfCancellationRequested();
                        Require(fixture.Owner.Capture() == owner, "SETUP quote owner changed.");
                        return quote.Quote!;
                    }, lifetime.Token, sourcebookSelection: true);
            }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
        }

        using var costs = new NativeReviewCost8541();
        fixture.CompletionResponse = (path, body) =>
        {
            string route = path.Split('/').Last(); routes.Add(route);
            Console.WriteLine("INFO native8539 route=" + route + " elapsed_ms=" + journeyClock.ElapsedMilliseconds);
            var command = body.Deserialize<CompletionRoundRequest>(RoundTestJson)!;
            if (route == "open")
            {
                open = command; deadline = DateTimeOffset.UtcNow.AddSeconds(600);
                Require(command.Open?.QualityReviewSchema == CompletionQualityBundleQuote.SchemaV1,
                    "Native Open omitted shared Quality protocol.");
                return CompletionReply(CompletionObservation(open) with { DeadlineUtc = deadline, Limits = open.Open.Limits });
            }
            if (route == "round")
            {
                paid++;
                Require(runtime.CompletionCustody.ReadActiveRounds().Single().LastCommand == command,
                    "Paid request preceded exact durable custody.");
                var feedback = new CompletionRoundFeedback("candidate-a", "Success", [], new string('a', 64));
                if (command.Round == 1)
                    return CompletionReply(CompletionObservation(open!, 3, 2) with
                    { Feedback = [feedback], DeadlineUtc = deadline, Limits = open!.Open!.Limits });
                Require(command.Round == 2 && paid == 2, "Extra paid dispatch or replay.");
                var row = runtime.CompletionCustody.ReadActiveRounds().Single();
                decision = Native577Decision(row.ScopeDigest, inputs);
                var scope = Enum.GetValues<CompletionOodaAspect>().Select(a => new CompletionOodaScope(a, CompletionOodaRequirement.Evaluate)).ToArray();
                var observation = new CompletionOodaObservation(row.ScopeDigest, 1, inputs.SnapshotDigest,
                    intent.ArchetypeId, null, null, null, scope, [])
                    { Inputs = inputs, AuthorizedBaseline = prepared!.AuthorizedBaseline };
                Require(CompletionOodaDecisionReader.TryReadCandidateAdvice(Encoding.UTF8.GetBytes(decision), observation,
                    "candidate-a", out var parsed, out var error), "SETUP explicit fixture advice invalid: " + error);
                candidate = parsed!.Request;
                // Match the real server's first terminal projection: NO quote.
                selected = CompletionObservation(open!, 5, 2) with
                {
                    State = "AwaitingQualities", CanDispatch = false, PaidStatus = "Completed", Feedback = [feedback],
                    Progress = "quality-review-required", DeadlineUtc = deadline, Limits = open!.Open!.Limits,
                    QualityBundle = new(0, "awaiting-review", deadline.AddHours(24).AddSeconds(-600), null, null)
                };
                return CompletionReply(selected);
            }
            if (route is "quality-status" or "status")
            {
                if (profileSources && selected?.QualityBundle?.Quote is null) costs.Reset();
                if (selected?.QualityBundle?.State == "confirmed") costs.Reset();
                qualityReads++;
                Require(command.Open is null && command.Round is null && command.Quality is null,
                    "Read-only observation repeated a mutation.");
                if (selected!.QualityBundle!.Quote is null)
                {
                    var choice = new CompletionQualityBundleSelection("suggested", inputs.SnapshotDigest,
                        CompletionQualityBundleReview.CandidateDigest(candidate!), candidate!.QualityOptionIds.ToArray(), [], []);
                    var quote = Quote(choice);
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
                CandidateAdvice = confirm ? new("candidate-a", decision!)
                    { CandidateRound = 1, AcceptedQualities = quality.Selection, QualityReviewDigest = quoted.ReviewDigest } : null
            };
            Require(AndroidAccountLinkService.ValidCompletionQualityObservation(selected, command),
                "SETUP synthetic Quality reply does not match the production wire contract.");
            Console.WriteLine("INFO native8539 validated Quality reply confirmed=" + confirm
                + " elapsed_ms=" + journeyClock.ElapsedMilliseconds);
            return CompletionReply(selected);
        };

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
            && paid == 2 && qualityReads == 1 && reviews == 0 && confirmations == 0,
            "Initial unquoted reply did not become a read-only editable Quality review.");
        AssertCompletionFilesUnchanged(runtime, files);
        Console.WriteLine("PASS actual Complete V5 native handoff fetches initial quote once without paid replay or character mutation");
        Require(snapshot!.Status.Quote!.CanConfirm, "Fixture is not complete: " + string.Join(",", snapshot.Status.Quote.Blockers));
        if (profileSources)
        {
            costs.Write();
            Console.WriteLine("PROFILE ONLY: source-accounting measurement; final review, Apply and reopen not exercised");
            return;
        }
        costs.Reset();
        var confirmed = await runtime.Coordinator.SubmitCreationCompletionQualityAsync(snapshot.Identity,
            snapshot.Status.Selection!, confirm: true, () => true);
        if (confirmed.Value is not { CanReview: true })
        {
            trace.Write(confirmed);
            costs.Write();
        }
        Require(confirmed.Value is { CanReview: true }, "Confirmed native final review failed: " + string.Join(",", confirmed.Blockers));
        Require(paid == 2 && confirmations == 1 && runtime.Coordinator.CreationCompletionQualitySnapshot() is null,
            "Confirmation repeated paid work or left obsolete editor state.");
        AssertCompletionFilesUnchanged(runtime, files);
        var proposal = confirmed.Value!;
        var cash = await runtime.Coordinator.LoadCreationCompletionStartingCashAsync(proposal);
        Require(cash.Value is not null, "Starting-cash Core source unavailable.");
        var career = await runtime.Coordinator.ReviewCreationCompletionAsync(proposal,
            new(cash.Value!.AuthorityDigest, cash.Value.Dice * 3));
        Require(career.Value is not null, "Complete Career review unavailable: " + string.Join(",", career.Blockers));
        var applied = await runtime.Coordinator.ApplyCreationCompletionAsync(career.Value!, "quality-native8539", true);
        Require(applied.Value is { CharacterCreated: true } && runtime.Coordinator.State.Profile?.Created == true,
            "Confirmed Complete proposal did not atomically save and reopen Career: " + string.Join(",", applied.Blockers));
        Require(paid == 2 && confirmations == 1 && phases.Contains(CharacterCreationCampaignPhase.Review)
            && phases.Contains(CharacterCreationCampaignPhase.Apply) && runtime.CompletionCustody.ReadActiveRounds().Length == 0,
            "Career Apply bypassed fresh phases, replayed requests, or retained settled custody.");
        var cold = FileWorkspaceStore.CreateWithRetainedRuleSources(runtime.StateDirectory,
            runtime.Services.GetRequiredService<ICharacterFileQueries>()).Get(owner.Owner, runtime.Id);
        Require(cold.Success && runtime.Services.GetRequiredService<ICharacterFileQueries>()
            .ParseSummary(new(cold.Value!.Document.Content)).Created, "Cold stored character lost Career state.");
        Console.WriteLine("PASS exact quality confirmation, fresh Complete native review, atomic Career save/reopen and cold stored Career state");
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
    private sealed class NativeReviewCost8541 : System.Diagnostics.Tracing.EventListener
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<object> rows = new();
        private readonly System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();
        private int count;
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "Chummer-Completion-Cost3340")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Informational);
        }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs args)
        {
            if (rows is null || timer is null || args.EventId is not (1 or 2 or 3 or 4)
                || args.Payload is null || args.Payload.Any(x => x is not (int or long))
                || Interlocked.Increment(ref count) > 2048) return;
            rows.Enqueue(new { elapsed_ms = timer.ElapsedMilliseconds, event_id = args.EventId,
                values = args.Payload.ToArray() });
        }
        internal void Write() => Console.WriteLine("DIAG native8541 existing Core cost events " + JsonSerializer.Serialize(new
        { frequency = System.Diagnostics.Stopwatch.Frequency, events = rows.ToArray(), omitted = Math.Max(0, count - 2048) }));
        internal void Reset()
        {
            rows.Clear();
            Interlocked.Exchange(ref count, 0);
            // Isolated test only: reset the existing first-three numeric cost
            // counter between quiescent phases, never any execution authority.
            var source = System.Diagnostics.Tracing.EventSource.GetSources()
                .SingleOrDefault(row => row.Name == "Chummer-Completion-Cost3340");
            source?.GetType().GetField("settingsInvocations3365",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(source, 0);
            timer.Restart();
        }
    }
}
