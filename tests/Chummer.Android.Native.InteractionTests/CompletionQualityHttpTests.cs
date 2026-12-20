using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Platform;
using Chummer.Contracts.Characters;
using Chummer.Run.Contracts.Completion;

internal static partial class AfterRunAuthorityHarness
{
    private static CompletionQualityBundleSelection QualityChoice8532(string[]? ids = null)
        => new("custom", "sha256:" + new string('a', 64), "sha256:" + new string('b', 64), ids ?? ["quality-A"], [], []);

    private static CompletionQualityBundleQuote QualityQuote8532(CompletionQualityBundleSelection selection)
    {
        // Synthetic transport data only: these prices confer no Core authority.
        var quote = new CompletionQualityBundleQuote(CompletionQualityBundleQuote.SchemaV1,
            selection.InputsSnapshotDigest, selection.CandidateDigest,
            CharacterCreationFinalizationDigest.Compute(selection),
            [new("quality-A", "Synthetic Quality", "Positive", 1, 5, "added", null, null, ["synthetic-source"])],
            new(25, 5, 20, false, []), new(25, 0, 25, false, []),
            new(25, 20, 0, 0, 0, 0, 20, 0, 100m, 0m, 0m, 100m, 0m), [], true, string.Empty);
        return quote with { ReviewDigest = CharacterCreationFinalizationDigest.Compute(quote) };
    }

    private static CompletionRoundResponse QualityReply8532(CompletionRoundRequest key,
        CompletionQualityBundleSelection selection, long revision, bool confirmed = false)
    {
        var quote = QualityQuote8532(selection);
        var deadline = DateTimeOffset.UtcNow.AddMinutes(10);
        var command = new CompletionQualityBundleCommand(confirmed
            ? "33333333333333333333333333333333" : "22222222222222222222222222222222",
            Math.Max(0, revision - 1), selection, confirmed ? quote.ReviewDigest : null, confirmed);
        return CompletionObservation(key, 5, 2) with
        {
            State = confirmed ? "ReadyForReview" : "AwaitingQualities", CanDispatch = false,
            Progress = confirmed ? "review-ready" : "quality-review-required",
            Limits = new(4, 3, CompletionRoundLimits.MaximumSupportedSeconds), DeadlineUtc = deadline,
            Feedback = [new("candidate-1", "success", [], new string('c', 64))],
            QualityBundle = new(revision, confirmed ? "confirmed" : "awaiting-confirmation",
                deadline.AddHours(24).AddSeconds(-CompletionRoundLimits.MaximumSupportedSeconds), selection, quote)
            { LastOperation = revision == 0 ? null : new(command.OperationId,
                confirmed ? "quality-confirm" : "quality-review", AndroidAccountLinkService.CompletionQualityCommandDigest(command), revision) },
            CandidateAdvice = confirmed ? new("candidate-1", "{\"candidateId\":\"candidate-1\",\"round\":1}")
                { CandidateRound = 1, AcceptedQualities = selection, QualityReviewDigest = quote.ReviewDigest } : null
        };
    }

    private static async Task RunCompletionQualityHttpCasesAsync()
    {
        using (var historical = JsonDocument.Parse(JsonSerializer.Serialize(new CompletionRoundCandidateAdvice("legacy", "{}"), RoundTestJson)))
            Require(!historical.RootElement.TryGetProperty("candidateRound", out _), "New retained-round metadata changed historical omitted fields.");
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "quality8532");
        var owner = fixture.Owner.Capture();
        var old = CompletionOpen(fixture);
        var open = old with { Open = old.Open! with { QualityReviewSchema = CompletionQualityBundleQuote.SchemaV1,
            Limits = new(4, 3, CompletionRoundLimits.MaximumSupportedSeconds) } };
        var key = open with { Open = null };
        var selection = QualityChoice8532();
        var quote = QualityQuote8532(selection);
        var review = key with { Quality = new("22222222222222222222222222222222", 0, selection, null, false) };
        var confirm = key with { Quality = new("33333333333333333333333333333333", 1, selection, quote.ReviewDigest, true) };
        // Independent UTF-8/Web JSON fixture: receipt construction below must
        // not hide a client/server command-digest serialization disagreement.
        Require(AndroidAccountLinkService.CompletionQualityCommandDigest(review.Quality!)
            == "b99930c9a60222904927054de3257038eb407db52bcd0ceb4a08bfa276f6843a",
            "Quality command digest differs from the shared wire fixture.");
        var sent = new List<(string Path, JsonObject Body)>();
        bool confirmed = false;
        fixture.CompletionResponse = (path, body) =>
        {
            sent.Add((path, (JsonObject)body.DeepClone()));
            if (path.EndsWith("/quality-confirm", StringComparison.Ordinal)) confirmed = true;
            return CompletionReply(QualityReply8532(key, selection,
                confirmed ? 2 : path.EndsWith("/quality-review", StringComparison.Ordinal) ? 1 : 0, confirmed));
        };
        var initial = await fixture.Account.ReadCompletionQualityBundleAsync(owner, open);
        Require(initial.Outcome == AndroidCompletionRoundOutcome.Response && !initial.RequiresStatusReconciliation
            && initial.Response?.QualityBundle?.Revision == 0,
            "Initial signed Quality quote was not admitted.");
        Require((await fixture.Account.ReviewCompletionQualityBundleAsync(owner, review, true)).Response?.CandidateAdvice is null,
            "Quality review exposed final advice.");
        Require((await fixture.Account.ConfirmCompletionQualityBundleAsync(owner, confirm, true)).Response?.QualityBundle?.State == "confirmed",
            "Explicit Quality confirmation was not admitted.");
        Require((await fixture.Account.ReadCompletionQualityBundleAsync(owner, confirm)).Response?.CandidateAdvice?.QualityReviewDigest == quote.ReviewDigest,
            "Exact confirmation observation lost its reviewed choice.");
        Require(sent.Select(x => x.Path).SequenceEqual(new[] { "quality-status", "quality-review", "quality-confirm", "quality-status" }
            .Select(x => RoundRoute + "/" + x)), "Quality transport changed routes or replayed a command.");
        Require(JsonNode.DeepEquals(sent[1].Body, JsonSerializer.SerializeToNode(review, RoundTestJson))
            && JsonNode.DeepEquals(sent[2].Body, JsonSerializer.SerializeToNode(confirm, RoundTestJson)),
            "Quality command identity or exact signed body changed.");
        Require(sent[0].Body["quality"] is null && sent[3].Body["quality"] is null
            && sent[0].Body["open"] is null && sent[3].Body["round"] is null,
            "Read-only Quality observation sent command or Open fields.");

        int before = fixture.CompletionRequests;
        foreach (var invalid in new[]
        {
            confirm with { Quality = confirm.Quality! with { ExplicitlyConfirmed = false } },
            confirm with { Quality = confirm.Quality! with { ExpectedReviewDigest = null } },
            confirm with { Quality = confirm.Quality! with { OperationId = new string('0', 32) } },
            confirm with { Quality = confirm.Quality! with { ExpectedRevision = 64 } },
            confirm with { Quality = confirm.Quality! with { Selection = selection with { SelectedOptionIds = new[] { "A", "A" } } } },
            confirm with { Round = 2, ExpectedVersion = 3 },
            confirm with { Open = open.Open }
        })
        {
            Require((await fixture.Account.ConfirmCompletionQualityBundleAsync(owner, invalid, true)).Outcome == AndroidCompletionRoundOutcome.InvalidRequest,
                "Invalid Quality command reached signing.");
            var invalidStatus = await fixture.Account.ReadCompletionQualityBundleAsync(owner, invalid);
            Require(invalidStatus.Outcome == AndroidCompletionRoundOutcome.InvalidRequest && invalidStatus.RequiresStatusReconciliation,
                "Quality status discarded original command validation or pending reconciliation.");
        }
        Require(fixture.CompletionRequests == before, "Invalid Quality commands dispatched HTTP.");

        var blockedQuote = quote with { CanConfirm = false,
            Blockers = ["completion.quality-bundle.negative-consent-required"], ReviewDigest = string.Empty };
        blockedQuote = blockedQuote with { ReviewDigest = CharacterCreationFinalizationDigest.Compute(blockedQuote) };
        var blocked = QualityReply8532(key, selection, 0);
        blocked = blocked with { QualityBundle = blocked.QualityBundle! with { State = "changes-required", Quote = blockedQuote } };
        fixture.CompletionResponse = (_, _) => CompletionReply(blocked);
        var visibleBlocked = await fixture.Account.ReadCompletionQualityBundleAsync(owner, open);
        Require(visibleBlocked.Outcome == AndroidCompletionRoundOutcome.Response
            && visibleBlocked.Response?.QualityBundle?.Quote?.CanConfirm == false
            && visibleBlocked.Response.CandidateAdvice is null, "Unconfirmed quote could not be inspected without final advice.");

        var valid = QualityReply8532(key, selection, 2, confirmed: true);
        string bodyJson = JsonSerializer.Serialize(valid, RoundTestJson);
        foreach (string invalid in new[]
        {
            bodyJson.Replace("\"requiresExplicitConfirmation\":true", "\"requiresExplicitConfirmation\":false"),
            bodyJson.Replace("\"isFinalCompletionPreview\":false", "\"isFinalCompletionPreview\":true"),
            JsonSerializer.Serialize(valid with { QualityBundle = valid.QualityBundle! with { ExpiresUtc = valid.QualityBundle!.ExpiresUtc.AddSeconds(1) } }, RoundTestJson),
            JsonSerializer.Serialize(valid with { QualityBundle = valid.QualityBundle! with { Revision = 3 } }, RoundTestJson),
            JsonSerializer.Serialize(valid with { QualityBundle = valid.QualityBundle! with { LastOperation = null } }, RoundTestJson),
            JsonSerializer.Serialize(valid with { CandidateAdvice = valid.CandidateAdvice! with { CandidateRound = null } }, RoundTestJson),
            JsonSerializer.Serialize(valid with { CandidateAdvice = valid.CandidateAdvice! with { CandidateRound = 2 } }, RoundTestJson),
            JsonSerializer.Serialize(valid with { CandidateAdvice = valid.CandidateAdvice! with
                { DecisionJson = "{\"candidateId\":\"candidate-1\",\"round\":2}" } }, RoundTestJson),
            JsonSerializer.Serialize(valid with { QualityBundle = valid.QualityBundle! with
                { LastOperation = valid.QualityBundle.LastOperation! with { OperationId = "44444444444444444444444444444444" } } }, RoundTestJson),
            JsonSerializer.Serialize(valid with { QualityBundle = valid.QualityBundle! with
                { LastOperation = valid.QualityBundle.LastOperation! with { CommandDigest = new string('d', 64) } } }, RoundTestJson),
            JsonSerializer.Serialize(valid with { QualityBundle = valid.QualityBundle! with
                { LastOperation = valid.QualityBundle.LastOperation! with { Action = "quality-review" } } }, RoundTestJson),
            JsonSerializer.Serialize(valid with { QualityBundle = valid.QualityBundle! with
                { LastOperation = valid.QualityBundle.LastOperation! with { Revision = 1 } } }, RoundTestJson),
            JsonSerializer.Serialize(valid with { QualityBundle = valid.QualityBundle! with { Quote = blockedQuote },
                CandidateAdvice = valid.CandidateAdvice! with { QualityReviewDigest = blockedQuote.ReviewDigest } }, RoundTestJson),
            JsonSerializer.Serialize(valid with { CandidateAdvice = valid.CandidateAdvice! with { AcceptedQualities = selection with { SelectedOptionIds = [] } } }, RoundTestJson),
            JsonSerializer.Serialize(valid with { QualityBundle = valid.QualityBundle! with { Quote = quote with { ReviewDigest = "sha256:" + new string('f', 64) } } }, RoundTestJson)
        })
        {
            fixture.CompletionResponse = (_, _) => CompletionRaw(invalid);
            int count = fixture.CompletionRequests;
            var response = await fixture.Account.ConfirmCompletionQualityBundleAsync(owner, confirm, true);
            Require(response.Outcome == AndroidCompletionRoundOutcome.InvalidResponse && response.RequiresStatusReconciliation
                && fixture.CompletionRequests == count + 1 && response.Response is null,
                "Malformed Quality confirmation granted advice or caused replay.");
            var status = await fixture.Account.ReadCompletionQualityBundleAsync(owner, confirm);
            Require(status.Outcome == AndroidCompletionRoundOutcome.InvalidResponse && status.RequiresStatusReconciliation
                && fixture.CompletionRequests == count + 2 && status.Response is null,
                "Malformed Quality status acknowledged the retained command or caused replay.");
        }

        // Snapshot mutable UI lists before any asynchronous grant/signing work.
        var mutable = new[] { "quality-A" };
        var mutableReview = review with { Quality = review.Quality! with { Selection = QualityChoice8532(mutable) } };
        fixture.Keys.BeforeRelease = () => { mutable[0] = "changed-after-capture"; fixture.Keys.BeforeRelease = null; return Task.CompletedTask; };
        fixture.CompletionResponse = (_, body) =>
        {
            Require(body["quality"]?["selection"]?["selectedOptionIds"]?[0]?.GetValue<string>() == "quality-A",
                "Mutable caller list changed the signed Quality command.");
            return CompletionReply(QualityReply8532(key, selection, 1));
        };
        Require((await fixture.Account.ReviewCompletionQualityBundleAsync(owner, mutableReview, true)).Outcome == AndroidCompletionRoundOutcome.Response,
            "Captured Quality command did not survive caller mutation.");

        // An unknown confirmation outcome keeps its original identity; this
        // layer sends no replacement command and does not grant Apply authority.
        fixture.CompletionResponse = (_, _) => throw new HttpRequestException("synthetic-lost-ack");
        before = fixture.CompletionRequests;
        var lost = await fixture.Account.ConfirmCompletionQualityBundleAsync(owner, confirm, true);
        Require(lost.Outcome == AndroidCompletionRoundOutcome.Uncertain && lost.RequiresStatusReconciliation
            && fixture.CompletionRequests == before + 1, "Unknown Quality confirmation was replayed or treated as settled.");
        void RequireQualityRead(string path, JsonNode body)
            => Require(path == RoundRoute + "/quality-status"
                && JsonNode.DeepEquals(body, JsonSerializer.SerializeToNode(key, RoundTestJson)),
                "Quality reconciliation sent a mutation or changed the read identity.");
        fixture.CompletionResponse = (path, body) =>
        {
            RequireQualityRead(path, body);
            throw new HttpRequestException("synthetic-failed-status");
        };
        var failedStatus = await fixture.Account.ReadCompletionQualityBundleAsync(owner, confirm);
        Require(failedStatus.Outcome == AndroidCompletionRoundOutcome.Unavailable && failedStatus.Response is null
            && failedStatus.RequiresStatusReconciliation && fixture.CompletionRequests == before + 2,
            "Failed Quality status dropped pending reconciliation or replayed the command.");
        var ordinaryFailure = await fixture.Account.ReadCompletionQualityBundleAsync(owner, key);
        Require(ordinaryFailure.Outcome == AndroidCompletionRoundOutcome.Unavailable && !ordinaryFailure.RequiresStatusReconciliation
            && fixture.CompletionRequests == before + 3, "Ordinary Quality status invented a pending command.");

        var statusObservation = QualityReply8532(key, selection, 1);
        fixture.CompletionResponse = (path, body) =>
        {
            RequireQualityRead(path, body);
            return CompletionReply(statusObservation);
        };
        var prior = await fixture.Account.ReadCompletionQualityBundleAsync(owner, confirm);
        Require(prior.Outcome == AndroidCompletionRoundOutcome.Response && prior.RequiresStatusReconciliation
            && prior.Response?.QualityBundle?.Revision == 1 && prior.Response.CandidateAdvice is null
            && fixture.CompletionRequests == before + 4, "Valid predecessor settled the pending Quality confirmation.");
        statusObservation = statusObservation with { QualityBundle = statusObservation.QualityBundle! with
            { Revision = 0, State = "awaiting-review", Selection = null, Quote = null, LastOperation = null } };
        var staleZero = await fixture.Account.ReadCompletionQualityBundleAsync(owner, confirm);
        Require(staleZero.Outcome == AndroidCompletionRoundOutcome.InvalidResponse && staleZero.Response is null
            && staleZero.RequiresStatusReconciliation && fixture.CompletionRequests == before + 5,
            "Quote-less revision zero erased a later pending Quality command.");
        var initialPending = await fixture.Account.ReadCompletionQualityBundleAsync(owner, review);
        Require(initialPending.Outcome == AndroidCompletionRoundOutcome.Response && initialPending.RequiresStatusReconciliation
            && initialPending.Response?.QualityBundle is { Revision: 0, Quote: null }
            && fixture.CompletionRequests == before + 6, "Initial predecessor was rejected or acknowledged the pending review.");
        var ordinaryInitial = await fixture.Account.ReadCompletionQualityBundleAsync(owner, key);
        Require(ordinaryInitial.Outcome == AndroidCompletionRoundOutcome.Response && !ordinaryInitial.RequiresStatusReconciliation
            && ordinaryInitial.Response?.QualityBundle is { Revision: 0, Quote: null }
            && fixture.CompletionRequests == before + 7, "Ordinary initial Quality status required command reconciliation.");
        statusObservation = valid;
        var acknowledged = await fixture.Account.ReadCompletionQualityBundleAsync(owner, confirm);
        Require(acknowledged.Outcome == AndroidCompletionRoundOutcome.Response && !acknowledged.RequiresStatusReconciliation
            && acknowledged.Response?.QualityBundle is { Revision: 2, State: "confirmed" }
            && fixture.CompletionRequests == before + 8, "Exact Quality successor did not settle without another write.");

        var mutableStatusIds = new[] { "quality-A" };
        var mutableStatus = confirm with { Quality = confirm.Quality! with { Selection = QualityChoice8532(mutableStatusIds) } };
        fixture.Keys.BeforeRelease = () =>
        {
            mutableStatusIds[0] = "changed-after-capture";
            fixture.Keys.BeforeRelease = null;
            return Task.CompletedTask;
        };
        var capturedStatus = await fixture.Account.ReadCompletionQualityBundleAsync(owner, mutableStatus);
        Require(capturedStatus.Outcome == AndroidCompletionRoundOutcome.Response && !capturedStatus.RequiresStatusReconciliation
            && fixture.CompletionRequests == before + 9, "Quality status validated mutable caller choices instead of its snapshot.");
        fixture.CompletionResponse = (_, _) => CompletionReply(valid with
        {
            QualityBundle = valid.QualityBundle! with { LastOperation = valid.QualityBundle.LastOperation! with
                { OperationId = "44444444444444444444444444444444" } }
        });
        before = fixture.CompletionRequests;
        var foreignDecision = await fixture.Account.ReadCompletionQualityBundleAsync(owner, confirm);
        Require(foreignDecision.Outcome == AndroidCompletionRoundOutcome.InvalidResponse
            && foreignDecision.Response is null && foreignDecision.RequiresStatusReconciliation && fixture.CompletionRequests == before + 1,
            "Matching revision and choices from a different command settled the retained confirmation.");

        fixture.CompletionResponse = (_, _) => CompletionReply(new(key.Schema, key.OpenId, 0, "not-found", 1, null,
            false, false, "original-identity-not-found", "not-queued", 0, null, null, [], null));
        var missing = await fixture.Account.ReadCompletionQualityBundleAsync(owner, confirm);
        Require(missing.Outcome == AndroidCompletionRoundOutcome.InvalidResponse && missing.RequiresStatusReconciliation,
            "A missing paid identity was accepted as an erased Quality command.");
        fixture.CompletionResponse = (_, _) => CompletionReply(valid);

        foreach (bool readOnly in new[] { false, true })
        {
            var currentOwner = fixture.Owner.Capture();
            fixture.BeforeHttpResponse = async () =>
            {
                fixture.BeforeHttpResponse = null;
                await fixture.LinkAsync("other-subject-" + readOnly, "quality8532-other-owner-" + readOnly);
            };
            before = fixture.CompletionRequests;
            var changedOwner = readOnly
                ? await fixture.Account.ReadCompletionQualityBundleAsync(currentOwner, confirm)
                : await fixture.Account.ConfirmCompletionQualityBundleAsync(currentOwner, confirm, true);
            Require(changedOwner.Outcome == AndroidCompletionRoundOutcome.OwnerChanged && changedOwner.Response is null
                && changedOwner.RequiresStatusReconciliation && fixture.CompletionRequests == before + 1,
                "Quality reply escaped an owner change or was automatically replayed.");
        }
    }
}
