using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;
using Chummer.Run.Contracts.Completion;

internal static partial class AfterRunAuthorityHarness
{
    private const string RoundRoute = "/api/v2/android/linked/characters/completion-rounds";
    private static readonly JsonSerializerOptions RoundTestJson = new(JsonSerializerDefaults.Web);

    public static async Task RunCompletionRoundHttpCasesAsync()
    {
        CompletionRequestBudgets8541();
        await RunNativeCampaignObservationCasesAsync();
        await CompletionRoutesAsync();
        await CompletionPreferences589Async();
        await CompletionInvalidResponsesAsync();
        await CompletionTerminalFailureHandoffAsync();
        await CompletionOriginalFailureStatusAsync();
        await CompletionBoundsAsync();
        await CompletionRedirectsAsync();
        await CompletionAuthorityRefusalAsync();
        await CompletionErrorEnvelopesAsync();
        await CompletionInvalidErrorEnvelopesAsync();
        await CompletionUnavailableStatusFallbackAsync();
        await CompletionForegroundObservationAsync();
        await CompletionForegroundCancellationAsync();
        await CompletionErrorRecoveryAsync();
        await CompletionOwnerAdmissionAsync();
        await CompletionSigningRaceAsync();
        await CompletionResponseRacesAsync();
        await CompletionNoReplayAsync();
        await RunCompletionQualityHttpCasesAsync();
    }

    private static void CompletionRequestBudgets8541()
    {
        using var transport = new AndroidAccountLinkHttpTransport(new AccountHandler((_, _) =>
            throw new InvalidOperationException("Budget classification must not send HTTP.")));
        using var bounded = new AndroidAccountLinkHttpTransport(new AccountHandler((_, _) =>
            throw new InvalidOperationException("Budget classification must not send HTTP.")), TimeSpan.FromMilliseconds(50));
        foreach (string action in new[] { "open", "round", "status", "quality-status", "quality-review", "quality-confirm" })
        {
            string path = RoundRoute + "/" + action;
            Require(transport.ResolveRequestTimeout(path) == TimeSpan.FromSeconds(CompletionRoundLimits.MaximumSupportedSeconds)
                && bounded.ResolveRequestTimeout(path) == TimeSpan.FromMilliseconds(50),
                "Finish lost its finite protocol budget or explicit test deadline.");
            Require(transport.ResolveRequestTimeout(path + "/extra") == AndroidAccountLinkHttpTransport.RequestTimeout,
                "Finish budget leaked into a different path.");
        }
        foreach (string path in new[] { RoundRoute + "/cancel", RoundRoute + "/STATUS", "/api/v2/android/linked/account" })
            Require(transport.ResolveRequestTimeout(path) == AndroidAccountLinkHttpTransport.RequestTimeout,
                "Finish budget changed cancellation or ordinary account requests.");
        Console.WriteLine("PASS exact Finish routes use finite protocol budget; cancellation/account/near paths and explicit deadlines stay bounded");
    }

    private static CompletionRoundRequest CompletionOpen(ContinuationAccountFixture fixture)
        => new("chummer.completion-round/v1",
            fixture.Metadata.Inner.Rows["chummer.account.installation-id.v1"],
            "11111111111111111111111111111111",
            new(new("runner", 7, new string('b', 64), new string('a', 64)), "complete",
                new("street-samurai", "A careful runner", null, null, 2, 10m, 20m, 0), new(4, 3, 120)));

    private static CompletionRoundRequest CompletionAttempt(CompletionRoundRequest open)
        => open with { Open = null, Round = 1, ExpectedVersion = 1 };

    private static CompletionRoundResponse CompletionObservation(CompletionRoundRequest original,
        long version = 1, int next = 1)
        => new(original.Schema, original.OpenId, version, "open", next, null, false, true,
            "awaiting-round", "not-queued", 0, DateTimeOffset.UtcNow.AddMinutes(2),
            new(4, 3, 120), [], null);

    private static HttpResponseMessage CompletionReply(CompletionRoundResponse value)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(value, RoundTestJson), Encoding.UTF8, "application/json")
        };

    private static HttpResponseMessage CompletionRaw(string text, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    private static void CompletionNoAdvice(AndroidCompletionRoundResult result, string message)
        => Require(result.Response is null, message);

    private static string CompletionOperationPath(CompletionRoundRequest original)
        => RoundRoute + "/operations/" + (CompletionHostedIdentity.OperationId(original)
            ?? throw new InvalidOperationException("The original command has no hosted operation identity."));

    private static HttpResponseMessage CompletedOperationReply(CompletionRoundRequest original, CompletionRoundResponse result)
    {
        string path = CompletionOperationPath(original);
        var operation = new CompletionHostedOperation(CompletionHostedIdentity.OperationId(original)!,
            original.OpenId, "completed", path, 200, null, result);
        var reply = CompletionRaw(JsonSerializer.Serialize(operation, RoundTestJson));
        reply.Headers.Location = new Uri(path, UriKind.Relative);
        reply.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
        return reply;
    }

    private static async Task CompletionRoutesAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-routes");
        OwnerContextStamp owner = fixture.Owner.Capture();
        var open = CompletionOpen(fixture);
        var round = CompletionAttempt(open);
        var sent = new List<(string Path, JsonObject Body)>();
        fixture.CompletionResponse = (path, body) =>
        {
            sent.Add((path, (JsonObject)body.DeepClone()));
            // The older server has no hosted operation route. Only this miss permits a status fallback.
            if (path == CompletionOperationPath(round)) return new(HttpStatusCode.NotFound);
            return CompletionReply(path.EndsWith("/open", StringComparison.Ordinal)
                ? CompletionObservation(open) : path.EndsWith("/cancel", StringComparison.Ordinal)
                ? CompletionObservation(open, 4, 2) with { State = "canceled", CancellationRequested = true, CanDispatch = false }
                : CompletionObservation(open, 3, 2));
        };
        Require((await fixture.Account.OpenCompletionRoundAsync(owner, open, true)).Outcome == AndroidCompletionRoundOutcome.Response,
            "The canonical signed open failed.");
        Require((await fixture.Account.RunCompletionRoundAsync(owner, round, true)).Outcome == AndroidCompletionRoundOutcome.Response,
            "The canonical signed round failed.");
        Require((await fixture.Account.ReadCompletionRoundStatusAsync(owner, round)).Outcome == AndroidCompletionRoundOutcome.Response,
            "The canonical signed status failed.");
        Require((await fixture.Account.CancelCompletionRoundAsync(owner, round)).Response?.CancellationRequested == true,
            "The canonical signed cancel failed.");
        Require(sent.Select(row => row.Path).SequenceEqual(new[]
            { RoundRoute + "/open", RoundRoute + "/round", CompletionOperationPath(round), RoundRoute + "/status", RoundRoute + "/cancel" }), "The exact canonical POST routes changed.");
        Require(JsonNode.DeepEquals(sent[0].Body, JsonSerializer.SerializeToNode(open, RoundTestJson))
            && JsonNode.DeepEquals(sent[1].Body, JsonSerializer.SerializeToNode(round, RoundTestJson)),
            "Open selection, intent, installation, original ID, round or expected version changed.");
        foreach (var row in sent.Skip(2))
            Require(JsonNode.DeepEquals(row.Body, JsonSerializer.SerializeToNode(
                round with { Open = null, Round = null, ExpectedVersion = null }, RoundTestJson)),
                "Status/cancel changed identity or sent forbidden authority fields.");
        // The shared fixture verifies RSA over the exact POST path/body, bearer
        // isolation, origin, installation header/body and active grant binding.
        Require(fixture.CompletionRequests == 5 && fixture.Owner.Capture() == owner,
            "Transport retried or changed account generation.");

        // A successful HTTP status with a bare round is not an operation receipt.
        fixture.CompletionResponse = (path, _) =>
        {
            Require(path == CompletionOperationPath(round), "Malformed operation triggered an unexpected fallback.");
            return CompletionReply(CompletionObservation(round, 3, 2));
        };
        var malformed = await fixture.Account.ReadCompletionRoundStatusAsync(owner, round);
        Require(malformed.Outcome == AndroidCompletionRoundOutcome.InvalidResponse && malformed.Response is null
            && malformed.RequiresStatusReconciliation && fixture.CompletionRequests == 6 && fixture.Owner.Capture() == owner,
            "A bare response settled a hosted operation or caused another request.");
    }

    private static async Task CompletionInvalidResponsesAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-invalid");
        var original = CompletionAttempt(CompletionOpen(fixture));
        var valid = CompletionObservation(original, 3, 2);
        var planDigest = CharacterCreationFinalizationDigest.ComputeUtf8("starter proposal");
        var evaluated = valid with { Feedback = [new("candidate", "success", [], planDigest)] };
        fixture.CompletionResponse = (_, _) => CompletionReply(evaluated);
        var firstRound = await fixture.Account.RunCompletionRoundAsync(fixture.Owner.Capture(), original, true);
        Require(firstRound.Response?.Feedback.Single().PlanDigest == planDigest && fixture.CompletionRequests == 1,
            "The first round rejected or changed Core's plan digest.");

        string MalformedPlan(string digest) => JsonSerializer.Serialize(
            valid with { Feedback = [new("candidate", "success", [], digest)] }, RoundTestJson);
        string json = JsonSerializer.Serialize(valid, RoundTestJson);
        var invalid = new[]
        {
            "{", "null", "{\"code\":\"completion.round.complete-capability-unavailable\"}",
            MalformedPlan("sha512:" + planDigest[7..]),
            MalformedPlan("SHA256:" + planDigest[7..]),
            MalformedPlan(planDigest[..^1]),
            MalformedPlan(planDigest + "0"),
            MalformedPlan(planDigest[..^1] + "A"),
            MalformedPlan(planDigest[..^1] + "g"),
            JsonSerializer.Serialize(valid with { OpenId = "22222222222222222222222222222222" }, RoundTestJson),
            JsonSerializer.Serialize(valid with { Schema = "chummer.completion-round/v2" }, RoundTestJson),
            JsonSerializer.Serialize(valid with { Version = 0 }, RoundTestJson),
            JsonSerializer.Serialize(valid with { Version = 12 }, RoundTestJson),
            JsonSerializer.Serialize(valid with { Version = 2, NextRound = 1 }, RoundTestJson),
            JsonSerializer.Serialize(valid with { NextRound = 3 }, RoundTestJson),
            JsonSerializer.Serialize(valid with { State = "execution-unknown", PendingRound = 2,
                CanDispatch = false, Progress = "observing-retained-round", PollAfterMilliseconds = 1000 }, RoundTestJson),
            JsonSerializer.Serialize(valid with { State = "future-state" }, RoundTestJson),
            json.Insert(1, "\"openId\":\"22222222222222222222222222222222\","),
            json.Insert(1, "\"unexpected\":true,"),
            json.Replace("\"requiresFreshApplyReview\":true", "\"requiresFreshApplyReview\":false"),
            JsonSerializer.Serialize(valid with { CandidateAdvice = new("candidate", "{\"candidateId\":\"candidate\"}") }, RoundTestJson)
        };
        foreach (string body in invalid.Concat(CompletionRecoveryErrors().Select(row => row.Body)))
        {
            fixture.CompletionResponse = (_, _) => CompletionRaw(body);
            int before = fixture.CompletionRequests;
            var result = await fixture.Account.RunCompletionRoundAsync(fixture.Owner.Capture(), original, true);
            Require(result.Outcome == AndroidCompletionRoundOutcome.InvalidResponse && result.RequiresStatusReconciliation
                && fixture.CompletionRequests == before + 1, "An invalid success granted advice or a replay.");
            CompletionNoAdvice(result, "Invalid response exposed candidate advice.");
        }
        // Selected advice is still only a canonical wire value, never a plan.
        var selectionRound = original with { Round = 2, ExpectedVersion = 3 };
        var selected = valid with
        {
            Version = 5, State = "ReadyForReview", CanDispatch = false, Progress = "review-ready-or-closed",
            Feedback = [new("candidate", "success", [], new string('a', 64))],
            CandidateAdvice = new("candidate", "{\n  \"candidateId\": \"candidate\"\n}")
        };
        fixture.CompletionResponse = (_, _) => CompletionReply(selected);
        var accepted = await fixture.Account.RunCompletionRoundAsync(fixture.Owner.Capture(), selectionRound, true);
        Require(accepted.Response?.CandidateAdvice?.DecisionJson == selected.CandidateAdvice.DecisionJson
            && accepted.Response.RequiresFreshApplyReview && accepted.ToString() == nameof(AndroidCompletionRoundResult),
            "Matched opaque advice changed or leaked into result display.");
    }

    private static async Task CompletionTerminalFailureHandoffAsync()
    {
        const string confirmation = "completion.quality-bundle.confirmed-review-required";
        const string recovery = "completion.android.original-recovery-required";
        const string nextAction = "review-inputs-before-new-request";
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-terminal-failure");
        var owner = fixture.Owner.Capture();
        var open = CompletionOpen(fixture);
        open = open with { Open = open.Open! with { QualityReviewSchema = CompletionQualityBundleQuote.SchemaV1 },
            SupportsQualityContactReviewV1 = true };
        var original = CompletionAttempt(open);
        // The shared observer's failed Quality handoff, after its binding guards.
        // These are transport/classification controls, not a Core review fixture.
        var handoff = new CompletionOodaReviewResult(CompletionOodaOutcome.Invalid, null, [],
            [confirmation], [], null, new string('d', 64));
        var terminal = CompletionObservation(original, 3) with
        {
            State = nameof(CompletionOodaOutcome.Invalid), CanDispatch = false,
            Progress = "review-ready-or-closed", Failure = new("completion.round.invalid", nextAction)
        };
        (CompletionOodaOutcome State, string Code)[] admitted =
        [
            (CompletionOodaOutcome.Invalid, "completion.ooda.observation-not-admissible"),
            (CompletionOodaOutcome.Invalid, "completion.ooda.response-invalid"),
            (CompletionOodaOutcome.Invalid, "completion.ooda.unvalidated-selection"),
            (CompletionOodaOutcome.Invalid, "completion.round.invalid"),
            (CompletionOodaOutcome.Unavailable, "completion.ooda.no-candidate-proposed"),
            (CompletionOodaOutcome.Unavailable, "completion.ooda.no-reviewable-proposal"),
            (CompletionOodaOutcome.Unavailable, "completion.round.unavailable")
        ];
        foreach (var row in admitted)
        {
            var reply = terminal with { State = row.State.ToString(), Failure = new(row.Code, nextAction) };
            fixture.CompletionResponse = (path, body) =>
            {
                Require(path == RoundRoute + "/round"
                    && JsonNode.DeepEquals(body, JsonSerializer.SerializeToNode(original, RoundTestJson)),
                    "Terminal failure changed the original command or dispatched recovery/new work.");
                return CompletedOperationReply(original, reply);
            };
            int before = fixture.CompletionRequests;
            var result = await fixture.Account.RunCompletionRoundAsync(owner, original, true);
            Require(result.Outcome == AndroidCompletionRoundOutcome.Response && result.Response is not null,
                "A canonical terminal hosted failure was not admitted by transport.");
            var blocked = RunnerSessionCoordinator.AiCompletionHandoffBlocked(result.Response!, handoff);
            Require(blocked.Outcome == CharacterCreationFoundationOutcomes.Blocked && blocked.Value is null
                && blocked.Blockers.SequenceEqual([row.Code, recovery])
                && fixture.CompletionRequests == before + 1 && fixture.Owner.Capture() == owner
                && JsonSerializer.Serialize(result.Response, RoundTestJson) == JsonSerializer.Serialize(reply, RoundTestJson)
                && handoff.Blockers.SequenceEqual([confirmation]),
                "Terminal failure lost its canonical code/recovery fence, changed bindings or replayed work.");
        }

        // Hostile/contradictory shapes must never turn a failed handoff into advice
        // or project arbitrary Failure strings, even if passed to classification.
        CompletionRoundResponse[] refused =
        [
            terminal with { Failure = null },
            terminal with { Failure = new(null!, nextAction) },
            terminal with { Failure = new("completion.round.invalid", null!) },
            terminal with { Failure = new("private-server-detail", nextAction) },
            terminal with { Failure = new("completion.round.invalid ", nextAction) },
            terminal with { Failure = new("Completion.round.invalid", nextAction) },
            terminal with { Failure = new("completion.round.invalid", "private-next-action") },
            terminal with { Failure = new("completion.round.invalid", nextAction + " ") },
            terminal with { Failure = new("completion.round.unavailable", nextAction) },
            terminal with { Failure = new("completion.ooda.no-candidate-proposed", nextAction) },
            terminal with { State = nameof(CompletionOodaOutcome.Unavailable) },
            terminal with { State = "invalid" },
            terminal with { State = "private-server-state" },
            terminal with { State = "open" },
            terminal with { State = "AwaitingQualities" },
            terminal with { State = nameof(CompletionOodaOutcome.ReadyForReview) },
            terminal with { State = nameof(CompletionOodaOutcome.OutcomeUnknown) },
            terminal with { State = "canceled", CancellationRequested = true },
            terminal with { CancellationRequested = true },
            terminal with { CanDispatch = true },
            terminal with { PendingRound = 1 },
            terminal with { QualityBundle = new(0, "awaiting-review", DateTimeOffset.UtcNow, null, null) },
            terminal with { CandidateAdvice = new("candidate", "{}") },
            terminal with { PartialCandidateAdvice = new("candidate", "{}") }
        ];
        int requests = fixture.CompletionRequests;
        foreach (var reply in refused)
        {
            var blocked = RunnerSessionCoordinator.AiCompletionHandoffBlocked(reply, handoff);
            Require(blocked.Outcome == CharacterCreationFoundationOutcomes.Blocked && blocked.Value is null
                && blocked.Blockers.SequenceEqual([confirmation, recovery]),
                "An unproven failure changed the handoff or exposed hosted strings/advice.");
        }
        foreach (var guarded in new[]
        {
            handoff with { Outcome = CompletionOodaOutcome.Conflict, Blockers = ["completion.ooda.stale"] },
            handoff with { Outcome = CompletionOodaOutcome.Canceled },
            handoff with { Outcome = CompletionOodaOutcome.Unavailable },
            handoff with { Outcome = CompletionOodaOutcome.OutcomeUnknown },
            handoff with { UnresolvedRound = 1 },
            handoff with { Blockers = ["completion.ooda.advice.operation-conflict"] },
            handoff with { Blockers = ["completion.ooda.advice.history-conflict"] },
            handoff with { Blockers = ["completion.ooda.advice.data-invalid"] }
        })
        {
            var blocked = RunnerSessionCoordinator.AiCompletionHandoffBlocked(terminal, guarded);
            Require(blocked.Outcome == CharacterCreationFoundationOutcomes.Blocked && blocked.Value is null
                && blocked.Blockers.SequenceEqual(guarded.Blockers.Append(recovery)),
                "Terminal metadata bypassed the original handoff guard or suppressed its blockers.");
        }
        var mixed = handoff with { Blockers = ["completion.ooda.advice.history-conflict", confirmation,
            "completion.ooda.stale"] };
        var preserved = RunnerSessionCoordinator.AiCompletionHandoffBlocked(terminal, mixed);
        Require(preserved.Outcome == CharacterCreationFoundationOutcomes.Blocked && preserved.Value is null
            && preserved.Blockers.SequenceEqual(["completion.ooda.advice.history-conflict", "completion.round.invalid",
                "completion.ooda.stale", recovery]) && fixture.CompletionRequests == requests,
            "Failure classification suppressed unrelated blockers or performed more transport work.");
        Console.WriteLine("PASS terminal failure handoff uses exact canonical metadata; malformed/guarded replies stay blocked without replay");
    }

    private static IEnumerable<(string Name, CompletionRoundResponse? Response, string? Code, bool Admitted)>
        CompletionOriginalFailureStatusCases(CompletionRoundRequest original)
    {
        long fromVersion = original.ExpectedVersion ?? throw new InvalidOperationException("SETUP: original round version required.");
        int round = original.Round ?? throw new InvalidOperationException("SETUP: original round required.");
        var terminal = CompletionObservation(original, fromVersion + 2, round) with
        {
            State = nameof(CompletionOodaOutcome.Invalid), CanDispatch = false,
            Progress = "review-ready-or-closed", PaidStatus = "Completed",
            Failure = new("completion.round.invalid", "review-inputs-before-new-request")
        };
        foreach (var row in new (CompletionOodaOutcome State, string Code)[]
        {
            (CompletionOodaOutcome.Invalid, "completion.ooda.observation-not-admissible"),
            (CompletionOodaOutcome.Invalid, "completion.ooda.response-invalid"),
            (CompletionOodaOutcome.Invalid, "completion.ooda.unvalidated-selection"),
            (CompletionOodaOutcome.Invalid, "completion.round.invalid"),
            (CompletionOodaOutcome.Unavailable, "completion.ooda.no-candidate-proposed"),
            (CompletionOodaOutcome.Unavailable, "completion.ooda.no-reviewable-proposal"),
            (CompletionOodaOutcome.Unavailable, "completion.round.unavailable")
        })
            yield return (row.Code, terminal with
            {
                State = row.State.ToString(), Failure = new(row.Code, "review-inputs-before-new-request")
            }, row.Code, true);

        foreach (var row in new (string Name, CompletionRoundResponse Response, bool Admitted)[]
        {
            ("missing-failure", terminal with { Failure = null }, true),
            ("raw-code", terminal with { Failure = new("private-terminal-detail", "review-inputs-before-new-request") }, true),
            ("raw-action", terminal with { Failure = new("completion.round.invalid", "private-terminal-detail") }, true),
            ("padded-code", terminal with { Failure = new("completion.round.invalid ", "review-inputs-before-new-request") }, true),
            ("conflicting-reason", terminal with { State = nameof(CompletionOodaOutcome.Unavailable) }, true),
            ("foreign-open", terminal with { OpenId = new string('f', 32) }, false),
            ("foreign-schema", terminal with { Schema = "private-terminal-detail" }, false),
            ("raw-state", terminal with { State = "private-terminal-detail" }, false),
            ("stale-version", terminal with { Version = fromVersion - 1 }, false),
            ("conflicting-dispatch", terminal with { CanDispatch = true }, false),
            ("conflicting-cancellation", terminal with { CancellationRequested = true }, false),
            ("conflicting-pending", terminal with { PendingRound = round }, false),
            ("canceled", terminal with
            {
                State = "canceled", CancellationRequested = true, Version = fromVersion + 1,
                Progress = "awaiting-round"
            }, true)
        })
            yield return (row.Name, row.Response, null, row.Admitted);
        yield return ("malformed-json", null, null, false);
    }

    private static async Task CompletionOriginalFailureStatusAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-original-failure-status");
        var owner = fixture.Owner.Capture();
        var original = CompletionAttempt(CompletionOpen(fixture));
        var status = original with { Open = null, Round = null, ExpectedVersion = null };
        foreach (bool operationReply in new[] { false, true })
        foreach (var row in CompletionOriginalFailureStatusCases(original))
        {
            var paths = new List<string>();
            fixture.CompletionResponse = (path, body) =>
            {
                paths.Add(path);
                Require(JsonNode.DeepEquals(body, JsonSerializer.SerializeToNode(status, RoundTestJson)),
                    "Original failure status changed the signed identity or replayed a mutation.");
                if (path == CompletionOperationPath(original) && !operationReply) return new(HttpStatusCode.NotFound);
                Require(path == (operationReply ? CompletionOperationPath(original) : RoundRoute + "/status"),
                    "Original failure status reached Open/Run, cancel or another operation.");
                return row.Response is not { } response ? CompletionRaw("{\"private-terminal-detail\":")
                    : operationReply ? CompletedOperationReply(original, response) : CompletionReply(response);
            };
            int before = fixture.CompletionRequests;
            var result = await fixture.Account.ReadCompletionRoundStatusAsync(owner, original);
            Require(result.Outcome == (row.Admitted ? AndroidCompletionRoundOutcome.Response
                    : AndroidCompletionRoundOutcome.InvalidResponse)
                && (row.Admitted ? result.Response is not null
                        && JsonSerializer.Serialize(result.Response, RoundTestJson) == JsonSerializer.Serialize(row.Response, RoundTestJson)
                    : result.Response is null)
                && paths.SequenceEqual(operationReply ? new[] { CompletionOperationPath(original) }
                    : new[] { CompletionOperationPath(original), RoundRoute + "/status" })
                && fixture.CompletionRequests == before + paths.Count && fixture.ContinuationRequests == 0
                && fixture.Owner.Capture() == owner,
                $"Original failure status admission/binding changed for {row.Name} (operation={operationReply}).");
        }
        Console.WriteLine("PASS original terminal failure status: signed lookup/fallback, canonical replies, hostile binding/shape rejection and no replay");
    }

    private static async Task CompletionBoundsAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-bounds");
        var open = CompletionOpen(fixture);
        var tooLong = open with { Open = open.Open! with { Intent = open.Open.Intent with { Concept = new string('x', 1001) } } };
        Require((await fixture.Account.OpenCompletionRoundAsync(fixture.Owner.Capture(), tooLong, true)).Outcome
            == AndroidCompletionRoundOutcome.InvalidRequest && fixture.CompletionRequests == 0,
            "An overlong field reached signing/HTTP.");
        // Within character bounds, but escaped UTF-8 exceeds the exact 8192-byte
        // request bound. No bytes reach the shared signer/HTTP handler.
        var escaped = open with { Open = open.Open! with
        {
            Selection = open.Open.Selection with { ServerToken = new string('\u4e00', 512) },
            Intent = open.Open.Intent with { Concept = new string('\u4e00', 1000),
                SecondaryRole = new string('\u4e00', 200), PlayStyle = new string('\u4e00', 200) }
        } };
        Require((await fixture.Account.OpenCompletionRoundAsync(fixture.Owner.Capture(), escaped, true)).Outcome
            == AndroidCompletionRoundOutcome.InvalidRequest && fixture.CompletionRequests == 0,
            "Encoded request bytes exceeded the canonical cap.");
        foreach (bool streaming in new[] { false, true })
        {
            fixture.CompletionResponse = (_, _) =>
            {
                // The response is otherwise valid. Cross the hosted envelope limit by one byte
                // even when a chunked body supplies no Content-Length shortcut.
                const int envelopeLimit = 96 * 1024 + 4096;
                byte[] valid = JsonSerializer.SerializeToUtf8Bytes(CompletionObservation(open), RoundTestJson);
                byte[] bytes = new byte[envelopeLimit + 1];
                Array.Fill(bytes, (byte)' ');
                valid.CopyTo(bytes, bytes.Length - valid.Length);
                return new(HttpStatusCode.OK) { Content = streaming
                    ? new StreamContent(new SceneChunkStream(bytes)) : new ByteArrayContent(bytes) };
            };
            var result = await fixture.Account.OpenCompletionRoundAsync(fixture.Owner.Capture(), open, true);
            Require(result.Outcome == AndroidCompletionRoundOutcome.InvalidResponse && result.RequiresStatusReconciliation,
                "An oversized response bypassed the bounded shared materializer.");
            CompletionNoAdvice(result, "Oversized response exposed advice.");
        }
    }

    private static async Task CompletionRedirectsAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-redirects");
        var original = CompletionOpen(fixture);
        foreach (string destination in new[] { "https://chummer.run/other", "https://example.invalid/other" })
        {
            fixture.CompletionResponse = (_, _) =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
                response.Headers.Location = new Uri(destination);
                return response;
            };
            int before = fixture.CompletionRequests;
            var result = await fixture.Account.OpenCompletionRoundAsync(fixture.Owner.Capture(), original, true);
            Require(result.Outcome == AndroidCompletionRoundOutcome.Uncertain && result.RequiresStatusReconciliation
                && fixture.CompletionRequests == before + 1, "A redirect was followed or made an uncertain open retryable.");
            CompletionNoAdvice(result, "Redirect exposed advice.");
        }
    }

    private static async Task CompletionAuthorityRefusalAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-refusal");
        OwnerContextStamp owner = fixture.Owner.Capture();
        var open = CompletionOpen(fixture);
        fixture.CompletionResponse = (_, body) =>
        {
            Require(body["open"]!["purpose"]!.GetValue<string>() == "complete",
                "Complete was silently downgraded.");
            return CompletionRaw("{\"code\":\"completion.round.complete-capability-unavailable\"}", HttpStatusCode.Conflict);
        };
        var refused = await fixture.Account.OpenCompletionRoundAsync(owner, open, true);
        Require(refused.Outcome == AndroidCompletionRoundOutcome.CompleteAuthorityUnavailable
            && refused.Error == AndroidCompletionRoundError.CompleteCapabilityUnavailable
            && fixture.CompletionRequests == 1 && fixture.Owner.Capture() == owner && fixture.Account.Snapshot.IsLinked,
            "Fixed-authority refusal was lost, downgraded, retried or revoked the account.");
        CompletionNoAdvice(refused, "A non-null failure body was treated as advice.");
        fixture.CompletionResponse = (_, _) => CompletionRaw("{\"code\":\"unrecognized-private-detail\"}", HttpStatusCode.ServiceUnavailable);
        var unknown = await fixture.Account.OpenCompletionRoundAsync(owner, open, true);
        Require(unknown.Error == AndroidCompletionRoundError.ServerRejected && unknown.RequiresStatusReconciliation,
            "Unknown server error escaped the bounded typed code surface.");
        CompletionNoAdvice(unknown, "A failure body was accepted.");
    }

    private static (string Body, HttpStatusCode Status)[] CompletionRecoveryErrors()
        =>
        [
            ("""{"code":"completion.round.deadline","recoverOriginalIdentity":true}""", HttpStatusCode.Conflict),
            ("""{"recoverOriginalIdentity":true,"traceId":"00000000000000000000000000000001","code":"completion.round.composition-unconfigured"}""", HttpStatusCode.ServiceUnavailable),
            ("""{"code":"completion.round.primary-observation-unavailable","traceId":"0123456789abcdef0123456789abcdef","recoverOriginalIdentity":true}""", HttpStatusCode.ServiceUnavailable)
        ];

    private static Task<AndroidCompletionRoundResult> CompletionErrorRequestAsync(ContinuationAccountFixture fixture,
        OwnerContextStamp owner, CompletionRoundRequest open, string action)
        => action switch
        {
            "open" => fixture.Account.OpenCompletionRoundAsync(owner, open, true),
            "round" => fixture.Account.RunCompletionRoundAsync(owner, CompletionAttempt(open), true),
            "status" => fixture.Account.ReadCompletionRoundStatusAsync(owner, CompletionAttempt(open)),
            "cancel" => fixture.Account.CancelCompletionRoundAsync(owner, CompletionAttempt(open)),
            _ => throw new InvalidOperationException("Unexpected completion test action.")
        };

    private static async Task CompletionErrorEnvelopesAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-error-envelopes");
        var owner = fixture.Owner.Capture();
        var open = CompletionOpen(fixture);
        var cases = CompletionRecoveryErrors()
            .Select(row => (row.Body, row.Status, Error: AndroidCompletionRoundError.ServerRejected)).ToList();
        foreach (var (code, error) in new (string, AndroidCompletionRoundError)[]
        {
            ("completion.round.complete-capability-unavailable", AndroidCompletionRoundError.CompleteCapabilityUnavailable),
            ("completion.ai-disabled", AndroidCompletionRoundError.AiDisabled),
            ("completion.round.authority-changed", AndroidCompletionRoundError.AuthorityChanged),
            ("completion.round.owner-changed", AndroidCompletionRoundError.AuthorityChanged),
            ("completion.round.linked-authority-unavailable", AndroidCompletionRoundError.AuthorityChanged),
            ("completion.round.foreign-installation", AndroidCompletionRoundError.AuthorityChanged),
            ("completion.round.version-conflict", AndroidCompletionRoundError.VersionConflict),
            ("completion.round.open-identity-conflict", AndroidCompletionRoundError.OpenIdentityConflict),
            ("completion.round.original-recovery-required", AndroidCompletionRoundError.OriginalRecoveryRequired),
            ("completion.round.deadline", AndroidCompletionRoundError.ServerRejected),
            ("completion.round.composition-unconfigured", AndroidCompletionRoundError.ServerRejected),
            ("completion.round.primary-observation-unavailable", AndroidCompletionRoundError.ServerRejected),
            ("unrecognized-private-detail", AndroidCompletionRoundError.ServerRejected),
            (new string('x', 96), AndroidCompletionRoundError.ServerRejected)
        })
            cases.Add((JsonSerializer.Serialize(new { code }, RoundTestJson), HttpStatusCode.Conflict, error));
        foreach (var row in cases)
        foreach (string action in new[] { "open", "round", "status", "cancel" })
        {
            fixture.CompletionResponse = (path, _) =>
            {
                Require(path == (action == "status" ? CompletionOperationPath(CompletionAttempt(open)) : RoundRoute + "/" + action),
                    "Error handling changed the signed route.");
                return CompletionRaw(row.Body, row.Status);
            };
            int before = fixture.CompletionRequests;
            var result = await CompletionErrorRequestAsync(fixture, owner, open, action);
            var outcome = row.Error == AndroidCompletionRoundError.CompleteCapabilityUnavailable
                ? AndroidCompletionRoundOutcome.CompleteAuthorityUnavailable : AndroidCompletionRoundOutcome.Rejected;
            Require(result.Outcome == outcome && result.Error == row.Error
                && result.RequiresStatusReconciliation
                && fixture.CompletionRequests == before + 1 && fixture.Owner.Capture() == owner && fixture.Account.Snapshot.IsLinked,
                "A supported error envelope changed classification, proof-release recovery, dispatch count or linked owner.");
            CompletionNoAdvice(result, "An error envelope exposed advice or local authority.");
            Require(result.ToString() == nameof(AndroidCompletionRoundResult), "Private error metadata escaped result display.");
        }
    }

    private static async Task CompletionInvalidErrorEnvelopesAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-invalid-errors");
        var owner = fixture.Owner.Capture();
        var open = CompletionOpen(fixture);
        const string trace = "0123456789abcdef0123456789abcdef";
        var invalid = new List<string>
        {
            "", "{", "null", "[]", "\"error\"", "{}",
            """{"code":null}""", """{"code":1}""", """{"code":true}""",
            """{"code":{}}""", """{"code":[]}""", """{"code":""}""", """{"code":" "}""",
            """{"code":"private\nerror"}""",
            JsonSerializer.Serialize(new { code = new string('x', 97) }, RoundTestJson),
            """{"Code":"completion.round.deadline"}""",
            """{"code":"completion.round.deadline","RecoverOriginalIdentity":true}""",
            """{"code":"completion.round.deadline","unexpected":true}""",
            """{"code":"completion.round.deadline","candidateAdvice":{"decisionJson":"private"}}""",
            """{"code":"unknown-private-error","recoverOriginalIdentity":true}""",
            """{"code":"completion.round.original-recovery-required","recoverOriginalIdentity":true}""",
            """{"code":"completion.round.composition-unconfigured","recoverOriginalIdentity":true}""",
            """{"code":"completion.round.primary-observation-unavailable","recoverOriginalIdentity":true}""",
            JsonSerializer.Serialize(new { code = "completion.round.composition-unconfigured", traceId = trace }, RoundTestJson),
            JsonSerializer.Serialize(new { code = "completion.round.deadline", traceId = trace }, RoundTestJson),
            JsonSerializer.Serialize(new { code = "completion.round.deadline", traceId = trace, recoverOriginalIdentity = true }, RoundTestJson),
            JsonSerializer.Serialize(new { code = "unknown-private-error", traceId = trace, recoverOriginalIdentity = true }, RoundTestJson),
            """{"code":"completion.round.deadline","code":"completion.round.deadline"}""",
            """{"code":"completion.round.deadline","code":"completion.ai-disabled"}""",
            """{"code":"completion.round.deadline","\u0063ode":"completion.round.deadline"}""",
            """{"code":"completion.round.composition-unconfigured","traceId":{"private":"detail"},"recoverOriginalIdentity":true}""",
            """{"code":"completion.round.composition-unconfigured","traceId":[],"recoverOriginalIdentity":true}""",
            """{"code":"completion.round.composition-unconfigured","traceId":null,"recoverOriginalIdentity":true}""",
            """{"code":"completion.round.composition-unconfigured","traceId":1,"recoverOriginalIdentity":true}""",
            """{"code":"completion.round.composition-unconfigured","traceId":true,"recoverOriginalIdentity":true}"""
        };
        foreach (string badTrace in new[] { "", new string('0', 32), trace[..31], trace + "0", trace.ToUpperInvariant(),
            new string('g', 32), new string('x', 4096), trace[..31] + "\n", trace[..31] + " ",
            "00-" + trace + "-0123456789abcdef-01" })
            invalid.Add(JsonSerializer.Serialize(new { code = "completion.round.primary-observation-unavailable",
                traceId = badTrace, recoverOriginalIdentity = true }, RoundTestJson));
        foreach (var row in CompletionRecoveryErrors())
        {
            invalid.Add(row.Body.Insert(1, "\"unexpected\":true,"));
            invalid.Add(row.Body.Insert(1, "\"recoverOriginalIdentity\":true,"));
            foreach (string flag in new[] { "false", "\"true\"", "1", "null", "{}", "[]" })
                invalid.Add(row.Body.Replace("\"recoverOriginalIdentity\":true", "\"recoverOriginalIdentity\":" + flag));
        }
        invalid.Add(CompletionRecoveryErrors()[2].Body.Insert(1, "\"traceId\":\"" + trace + "\","));
        foreach (string body in invalid)
        foreach (string action in new[] { "open", "round", "status", "cancel" })
        {
            fixture.CompletionResponse = (_, _) => CompletionRaw(body, HttpStatusCode.ServiceUnavailable);
            int before = fixture.CompletionRequests;
            var result = await CompletionErrorRequestAsync(fixture, owner, open, action);
            Require(result.Outcome == AndroidCompletionRoundOutcome.InvalidResponse && result.Error == AndroidCompletionRoundError.None
                && result.RequiresStatusReconciliation && fixture.CompletionRequests == before + 1
                && fixture.Owner.Capture() == owner && fixture.Account.Snapshot.IsLinked,
                "An invalid error body bypassed validation, replayed work or changed owner/recovery state.");
            CompletionNoAdvice(result, "An invalid error body exposed advice.");
            Require(result.ToString() == nameof(AndroidCompletionRoundResult), "Invalid private error data escaped result display.");
        }
        // Valid envelope plus legal whitespace exceeds the error cap, including
        // chunked content with no Content-Length shortcut.
        foreach (bool streaming in new[] { false, true })
        foreach (string action in new[] { "open", "round", "status", "cancel" })
        {
            fixture.CompletionResponse = (_, _) =>
            {
                byte[] bytes = Encoding.UTF8.GetBytes(CompletionRecoveryErrors()[0].Body + new string(' ', 4096));
                return new(HttpStatusCode.Conflict) { Content = streaming
                    ? new StreamContent(new SceneChunkStream(bytes)) : new ByteArrayContent(bytes) };
            };
            int before = fixture.CompletionRequests;
            var result = await CompletionErrorRequestAsync(fixture, owner, open, action);
            Require(result.Outcome == AndroidCompletionRoundOutcome.InvalidResponse
                && result.RequiresStatusReconciliation && fixture.CompletionRequests == before + 1
                && fixture.Owner.Capture() == owner && fixture.Account.Snapshot.IsLinked,
                "An oversized error bypassed the shared materializer or changed recovery/owner state.");
            CompletionNoAdvice(result, "An oversized error exposed advice.");
        }
    }

    private static async Task CompletionUnavailableStatusFallbackAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-unavailable-status-fallback");
        var owner = fixture.Owner.Capture();
        var original = CompletionAttempt(CompletionOpen(fixture));
        var status = original with { Open = null, Round = null, ExpectedVersion = null, Quality = null };
        const string unavailable = """{"code":"completion.round.primary-observation-unavailable","recoverOriginalIdentity":true,"traceId":"1234567890abcdef1234567890abcdef"}""";
        var paths = new List<string>();
        fixture.CompletionResponse = (path, body) =>
        {
            paths.Add(path);
            Require(JsonNode.DeepEquals(body, JsonSerializer.SerializeToNode(status, RoundTestJson)),
                "Unavailable status fallback changed the original identity or replayed a payload.");
            if (path == CompletionOperationPath(original)) return new(HttpStatusCode.NotFound);
            Require(path == RoundRoute + "/status", "Unavailable status fallback reached a mutation or another route.");
            return CompletionRaw(unavailable, HttpStatusCode.ServiceUnavailable);
        };

        var result = await fixture.Account.ReadCompletionRoundStatusAsync(owner, original);
        Require(result.Outcome == AndroidCompletionRoundOutcome.Rejected
            && result.Error == AndroidCompletionRoundError.ServerRejected
            && result.RequiresStatusReconciliation && result.Response is null,
            "A valid unavailable status fallback lost its rejection, reconciliation fence or null response.");
        Require(paths.SequenceEqual(new[] { CompletionOperationPath(original), RoundRoute + "/status" })
            && fixture.CompletionRequests == 2 && fixture.ContinuationRequests == 0
            && fixture.Owner.Capture() == owner && fixture.Account.Snapshot.IsLinked,
            "Unavailable status fallback must make exactly the two original status reads without replay.");
        Console.WriteLine("PASS original status 404 fallback to valid 503: rejected, reconciliation required, no response or replay");
    }

    private static HttpResponseMessage RunningCompletionReply(CompletionRoundRequest original)
    {
        string path = CompletionOperationPath(original);
        var operation = new CompletionHostedOperation(CompletionHostedIdentity.OperationId(original)!,
            original.OpenId, "running", path, 202, null, null);
        var reply = CompletionRaw(JsonSerializer.Serialize(operation, RoundTestJson), HttpStatusCode.Accepted);
        reply.Headers.Location = new Uri(path, UriKind.Relative);
        reply.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(50));
        return reply;
    }

    private static HttpResponseMessage ThrottledCompletionReply()
    {
        var reply = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        reply.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(50));
        return reply;
    }

    private static void SetCompletionObservationClock(ContinuationAccountFixture fixture, TimeProvider clock)
        => typeof(AndroidAccountLinkService).GetField("_completionPollingTimeProvider",
            BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fixture.Account, clock);

    private static async Task CompletionForegroundObservationAsync()
    {
        foreach (bool running in new[] { true, false })
        {
            using var fixture = new ContinuationAccountFixture();
            await fixture.LinkAsync("subject", "round-foreground-observation");
            var owner = fixture.Owner.Capture();
            var original = CompletionAttempt(CompletionOpen(fixture));
            var status = original with { Open = null, Round = null, ExpectedVersion = null, Quality = null };
            var clock = new CompletionObservationClock();
            SetCompletionObservationClock(fixture, clock);
            var paths = new List<string>();
            fixture.CompletionResponse = (path, body) =>
            {
                paths.Add(path);
                bool dispatch = running && paths.Count == 1;
                Require(paths.Count <= 3 && path == (dispatch ? RoundRoute + "/round" : CompletionOperationPath(original))
                    && JsonNode.DeepEquals(body, JsonSerializer.SerializeToNode(dispatch ? original : status, RoundTestJson)),
                    "Foreground observation replayed a command, canceled it, changed identity or exceeded its read bound.");
                return running ? RunningCompletionReply(original) : ThrottledCompletionReply();
            };

            var expired = await (running ? fixture.Account.RunCompletionRoundAsync(owner, original, true)
                : fixture.Account.ReadCompletionRoundStatusAsync(owner, original)).WaitAsync(TimeSpan.FromSeconds(5));
            Require(expired.Outcome == (running ? AndroidCompletionRoundOutcome.Uncertain : AndroidCompletionRoundOutcome.Unavailable)
                && expired.Error == AndroidCompletionRoundError.None && expired.RequiresStatusReconciliation
                && expired.Response is null && fixture.CompletionRequests == 3
                && fixture.Owner.Capture() == owner && fixture.Account.Snapshot.IsLinked,
                "Observation expiry fabricated a response, cancellation or settlement, or lost original recovery custody.");
            Require(clock.Delays.SequenceEqual(new[] { TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(20) })
                && clock.GetElapsedTime(0) == TimeSpan.FromMinutes(2),
                "Foreground polling exceeded two minutes or retried before the server's Retry-After.");

            fixture.CompletionResponse = (path, body) =>
            {
                paths.Add(path);
                Require(path == CompletionOperationPath(original)
                    && JsonNode.DeepEquals(body, JsonSerializer.SerializeToNode(status, RoundTestJson)),
                    "Later recovery replaced the retained identity or dispatched another command.");
                return CompletedOperationReply(original, CompletionObservation(original, 3, 2));
            };
            var recovered = await fixture.Account.ReadCompletionRoundStatusAsync(owner, original).WaitAsync(TimeSpan.FromSeconds(5));
            Require(recovered.Outcome == AndroidCompletionRoundOutcome.Response && !recovered.RequiresStatusReconciliation
                && recovered.Response is { Version: 3, NextRound: 2, CancellationRequested: false }
                && fixture.CompletionRequests == 4 && paths.Count(path => path == RoundRoute + "/round") == (running ? 1 : 0)
                && clock.Delays.Count == 3 && fixture.Owner.Capture() == owner,
                "An expired observer prevented later authenticated original recovery or silently replayed work.");
        }
        Console.WriteLine("PASS running/throttled original observation expires into recovery; later original status succeeds without replay");
    }

    private static async Task CompletionForegroundCancellationAsync()
    {
        foreach (bool running in new[] { true, false })
        {
            using var fixture = new ContinuationAccountFixture();
            using var cancellation = new CancellationTokenSource();
            await fixture.LinkAsync("subject", "round-foreground-cancellation");
            var owner = fixture.Owner.Capture();
            var original = CompletionAttempt(CompletionOpen(fixture));
            var status = original with { Open = null, Round = null, ExpectedVersion = null, Quality = null };
            var clock = new CompletionObservationClock { OnDelay = cancellation.Cancel };
            SetCompletionObservationClock(fixture, clock);
            fixture.CompletionResponse = (path, body) =>
            {
                Require(fixture.CompletionRequests == 1
                    && path == (running ? RoundRoute + "/round" : CompletionOperationPath(original))
                    && JsonNode.DeepEquals(body, JsonSerializer.SerializeToNode(running ? original : status, RoundTestJson)),
                    "Page cancellation replayed work or sent a remote cancel.");
                return running ? RunningCompletionReply(original) : ThrottledCompletionReply();
            };
            var canceled = await (running ? fixture.Account.RunCompletionRoundAsync(owner, original, true, cancellation.Token)
                : fixture.Account.ReadCompletionRoundStatusAsync(owner, original, cancellation.Token)).WaitAsync(TimeSpan.FromSeconds(5));
            Require(canceled.Outcome == AndroidCompletionRoundOutcome.Canceled && canceled.RequiresStatusReconciliation
                && canceled.Response is null && fixture.CompletionRequests == 1 && clock.Delays.Count == 1,
                "App cancellation during observation became expiry or remote settlement.");

            clock.OnDelay = null;
            fixture.CompletionResponse = (path, body) =>
            {
                Require(path == RoundRoute + "/cancel"
                    && JsonNode.DeepEquals(body, JsonSerializer.SerializeToNode(status, RoundTestJson)),
                    "Explicit cancellation lost the original command binding.");
                // Expiry only ends polling; it never replaces an in-flight cancel's authenticated response.
                clock.Advance(TimeSpan.FromMinutes(3));
                return CompletionReply(CompletionObservation(original, 4, 2) with
                { State = "canceled", CancellationRequested = true, CanDispatch = false });
            };
            var remote = await fixture.Account.CancelCompletionRoundAsync(owner, original).WaitAsync(TimeSpan.FromSeconds(5));
            Require(remote.Outcome == AndroidCompletionRoundOutcome.Response && !remote.RequiresStatusReconciliation
                && remote.Response is { CancellationRequested: true, CanDispatch: false }
                && fixture.CompletionRequests == 2 && clock.Delays.Count == 1 && fixture.Owner.Capture() == owner,
                "The foreground observation window changed explicit remote cancellation.");
        }
    }

    // Complete delay timers inline while advancing monotonic time, without wall-clock polling.
    private sealed class CompletionObservationClock : TimeProvider
    {
        private long _ticks;
        internal readonly List<TimeSpan> Delays = [];
        internal Action? OnDelay;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Volatile.Read(ref _ticks);
        internal void Advance(TimeSpan duration) => Interlocked.Add(ref _ticks, duration.Ticks);
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Require(dueTime > TimeSpan.Zero && period == Timeout.InfiniteTimeSpan && Delays.Count < 3,
                "Foreground observation created an unexpected or unbounded timer.");
            Delays.Add(dueTime);
            Advance(dueTime);
            OnDelay?.Invoke();
            callback(state);
            return new CompletedTimer();
        }
        private sealed class CompletedTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private static async Task CompletionErrorRecoveryAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-error-recovery");
        var owner = fixture.Owner.Capture();
        var open = CompletionOpen(fixture);
        foreach (var row in CompletionRecoveryErrors())
        foreach (string action in new[] { "open", "round", "cancel" })
        {
            var original = action == "open" ? open : CompletionAttempt(open);
            fixture.CompletionResponse = (_, _) => CompletionRaw(row.Body, row.Status);
            int before = fixture.CompletionRequests;
            var failed = await CompletionErrorRequestAsync(fixture, owner, open, action);
            Require(failed.Outcome == AndroidCompletionRoundOutcome.Rejected && failed.RequiresStatusReconciliation
                && fixture.CompletionRequests == before + 1, "A recovery envelope lost the proof-released mutation fence.");
            CompletionNoAdvice(failed, "A recoverable failure exposed advice.");
            fixture.CompletionResponse = (path, body) =>
            {
                Require(path == CompletionOperationPath(original) && JsonNode.DeepEquals(body, JsonSerializer.SerializeToNode(
                    original with { Open = null, Round = null, ExpectedVersion = null }, RoundTestJson)),
                    "Error recovery replayed a mutation or replaced the original identity.");
                return CompletionRaw(row.Body, row.Status);
            };
            var unavailable = await fixture.Account.ReadCompletionRoundStatusAsync(owner, original);
            Require(unavailable.Outcome == AndroidCompletionRoundOutcome.Rejected && unavailable.RequiresStatusReconciliation
                && failed.RequiresStatusReconciliation && fixture.CompletionRequests == before + 2
                && fixture.Owner.Capture() == owner && fixture.Account.Snapshot.IsLinked,
                "A failed status became a mutation, cleared the prior result's fence or changed linked owner.");
            CompletionNoAdvice(unavailable, "A status error exposed advice.");
            fixture.CompletionResponse = (path, body) =>
            {
                Require(path == CompletionOperationPath(original) && JsonNode.DeepEquals(body, JsonSerializer.SerializeToNode(
                    original with { Open = null, Round = null, ExpectedVersion = null }, RoundTestJson)),
                    "Follow-up status replayed work or changed identity.");
                return CompletedOperationReply(original, action == "open"
                    ? CompletionObservation(original) with { State = "opening", CanDispatch = false }
                    : CompletionObservation(original, 2, 2) with
                    {
                        State = "execution-unknown", PendingRound = 1, CanDispatch = false,
                        Progress = "observing-retained-round", PollAfterMilliseconds = 1000, PaidStatus = "OutcomeUnknown"
                    });
            };
            var observed = await fixture.Account.ReadCompletionRoundStatusAsync(owner, original);
            Require(observed.Outcome == AndroidCompletionRoundOutcome.Response && observed.RequiresStatusReconciliation
                && observed.Response is { CanDispatch: false, CandidateAdvice: null }
                && fixture.CompletionRequests == before + 3 && fixture.Owner.Capture() == owner && fixture.Account.Snapshot.IsLinked,
                "Recovery metadata released a pending operation or prevented same-identity status reconciliation.");
        }
    }

    private static async Task CompletionOwnerAdmissionAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        using var foreign = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-owner-a");
        await foreign.LinkAsync("subject", "round-owner-foreign");
        var open = CompletionOpen(fixture);
        OwnerContextStamp stale = fixture.Owner.Capture();
        await fixture.LinkAsync("different-subject", "round-owner-b");
        await fixture.LinkAsync("subject", "round-owner-a2");
        foreach (var owner in new[] { stale, foreign.Owner.Capture() })
        {
            var result = await fixture.Account.OpenCompletionRoundAsync(owner, open, true);
            Require(result.Outcome == AndroidCompletionRoundOutcome.OwnerChanged
                && !result.RequiresStatusReconciliation && fixture.CompletionRequests == 0,
                "Stale or foreign owner generation reached HTTP.");
        }
        var wrongInstall = CompletionOpen(fixture) with { InstallationId = "foreign-installation" };
        var invalid = await fixture.Account.OpenCompletionRoundAsync(fixture.Owner.Capture(), wrongInstall, true);
        Require(invalid.Outcome == AndroidCompletionRoundOutcome.InvalidRequest && fixture.CompletionRequests == 0,
            "Caller installation was rebound instead of refused.");
    }

    private static async Task CompletionSigningRaceAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-sign-a");
        var owner = fixture.Owner.Capture();
        var open = CompletionOpen(fixture);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Keys.BeforeRelease = async () =>
        {
            fixture.Keys.BeforeRelease = null;
            started.SetResult();
            await release.Task;
        };
        Task<AndroidCompletionRoundResult> pending = fixture.Account.OpenCompletionRoundAsync(owner, open, true);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.LinkAsync("different-subject", "round-sign-b").WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { release.TrySetResult(); }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Require(result.Outcome == AndroidCompletionRoundOutcome.OwnerChanged && !result.RequiresStatusReconciliation
            && fixture.CompletionRequests == 0, "An old generation signature escaped after relinking.");
    }

    private static async Task CompletionResponseRacesAsync()
    {
        foreach (bool errorEnvelope in new[] { false, true })
        foreach (bool bodyRace in new[] { false, true })
        foreach (bool ownerRace in new[] { false, true })
        {
            using var fixture = new ContinuationAccountFixture();
            using var cancellation = new CancellationTokenSource();
            await fixture.LinkAsync("subject", "round-response-a");
            var owner = fixture.Owner.Capture();
            var original = CompletionAttempt(CompletionOpen(fixture));
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Gate()
            {
                started.TrySetResult();
                await release.Task;
            }
            string responseBody = errorEnvelope ? CompletionRecoveryErrors()[2].Body
                : JsonSerializer.Serialize(CompletionObservation(original, 3, 2), RoundTestJson);
            HttpStatusCode responseStatus = errorEnvelope ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK;
            fixture.CompletionResponse = (_, _) => bodyRace
                ? new(responseStatus) { Content = new StreamContent(new CompletionGatedStream(
                    Encoding.UTF8.GetBytes(responseBody), Gate)) }
                : CompletionRaw(responseBody, responseStatus);
            if (!bodyRace) fixture.BeforeHttpResponse = Gate;
            var pending = fixture.Account.RunCompletionRoundAsync(owner, original, true, cancellation.Token);
            try
            {
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (ownerRace) await fixture.LinkAsync("other-subject", "round-response-b").WaitAsync(TimeSpan.FromSeconds(5));
                else cancellation.Cancel();
            }
            finally { release.TrySetResult(); }
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Require(result.Outcome == (ownerRace ? AndroidCompletionRoundOutcome.OwnerChanged : AndroidCompletionRoundOutcome.Canceled)
                && result.RequiresStatusReconciliation && fixture.CompletionRequests == 1,
                "Owner/page cancellation lost a headers/body response race or silently replayed.");
            CompletionNoAdvice(result, "A late response crossed caller/owner cancellation.");
        }
    }

    private static async Task CompletionNoReplayAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "round-no-replay");
        var owner = fixture.Owner.Capture();
        var open = CompletionOpen(fixture);
        var round = CompletionAttempt(open);
        fixture.CompletionResponse = (_, _) => throw new HttpRequestException("Synthetic lost response.");
        Require((await fixture.Account.OpenCompletionRoundAsync(owner, open, false)).Outcome == AndroidCompletionRoundOutcome.OptedOut
            && (await fixture.Account.RunCompletionRoundAsync(owner, round, false)).Outcome == AndroidCompletionRoundOutcome.OptedOut
            && fixture.CompletionRequests == 0, "Caller opt-out dispatched paid work.");
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            var result = await fixture.Account.RunCompletionRoundAsync(owner, round, true, canceled.Token);
            Require(result.Outcome == AndroidCompletionRoundOutcome.Canceled && !result.RequiresStatusReconciliation
                && fixture.CompletionRequests == 0, "Pre-dispatch cancellation became remote cancellation or HTTP.");
        }
        foreach (bool opening in new[] { true, false })
        {
            fixture.CompletionResponse = (_, _) => throw new HttpRequestException("Synthetic lost response.");
            int before = fixture.CompletionRequests;
            var original = opening ? open : round;
            var unknown = opening ? await fixture.Account.OpenCompletionRoundAsync(owner, original, true)
                : await fixture.Account.RunCompletionRoundAsync(owner, original, true);
            Require(unknown.Outcome == AndroidCompletionRoundOutcome.Uncertain && unknown.RequiresStatusReconciliation
                && fixture.CompletionRequests == before + 1, "Uncertain open/round dispatched more than once.");
            CompletionNoAdvice(unknown, "Unknown execution was treated as advice.");
            fixture.CompletionResponse = (path, body) =>
            {
                Require(path == CompletionOperationPath(original) && body["openId"]!.GetValue<string>() == original.OpenId
                    && body["installationId"]!.GetValue<string>() == original.InstallationId
                    && body["round"] is null && body["expectedVersion"] is null && body["open"] is null,
                    "Reconciliation fabricated a new identity or replayed paid work.");
                return CompletedOperationReply(original, opening ? CompletionObservation(original) : CompletionObservation(original, 2, 2) with
                {
                    State = "execution-unknown", PendingRound = 1, CanDispatch = false,
                    Progress = "observing-retained-round", PollAfterMilliseconds = 1000, PaidStatus = "OutcomeUnknown"
                });
            };
            var observed = await fixture.Account.ReadCompletionRoundStatusAsync(owner, original);
            Require(observed.Outcome == AndroidCompletionRoundOutcome.Response
                && observed.RequiresStatusReconciliation == !opening
                && fixture.CompletionRequests == before + 2, "Same-identity status could not reconcile the retained operation.");
        }
        fixture.CompletionResponse = (path, _) =>
        {
            Require(path == RoundRoute + "/cancel", "Cancel silently replayed a round.");
            throw new OperationCanceledException("Synthetic transport deadline.");
        };
        int requests = fixture.CompletionRequests;
        var cancelUnknown = await fixture.Account.CancelCompletionRoundAsync(owner, round);
        Require(cancelUnknown.Outcome == AndroidCompletionRoundOutcome.Uncertain && cancelUnknown.RequiresStatusReconciliation
            && fixture.CompletionRequests == requests + 1 && cancelUnknown.Response is null,
            "A timeout was interpreted as remote cancellation.");
    }

    // Ignore cancellation in this fake to exercise the client's post-read check,
    // including when an HTTP implementation returns bytes after page dismissal.
    private sealed class CompletionGatedStream(byte[] bytes, Func<Task> gate) : MemoryStream(bytes, writable: false)
    {
        private bool _first = true;
        public override bool CanSeek => false;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_first) { _first = false; await gate(); }
            return await base.ReadAsync(buffer, CancellationToken.None);
        }
    }
}
