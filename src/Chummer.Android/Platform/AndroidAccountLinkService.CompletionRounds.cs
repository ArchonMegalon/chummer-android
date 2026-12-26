using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Platform;

// Local transport outcomes, not another HTTP DTO family or an Apply capability.
public enum AndroidCompletionRoundOutcome
{
    Response, OptedOut, Canceled, OwnerChanged, InvalidRequest, InvalidResponse,
    CompleteAuthorityUnavailable, Rejected, Unavailable, Uncertain
}

public enum AndroidCompletionRoundError
{
    None, CompleteCapabilityUnavailable, AiDisabled, AuthorityChanged, VersionConflict,
    OpenIdentityConflict, OriginalRecoveryRequired, QualityReviewRequired, ServerRejected, TimeBudgetUnsupported,
    HostedInterrupted, HostedSuperseded, SourceSynchronizationRequired
}

public sealed record AndroidCompletionRoundResult(AndroidCompletionRoundOutcome Outcome,
    CompletionRoundResponse? Response = null, AndroidCompletionRoundError Error = AndroidCompletionRoundError.None,
    bool RequiresStatusReconciliation = false)
{
    public override string ToString() => nameof(AndroidCompletionRoundResult);
}

public sealed partial class AndroidAccountLinkService
{
    private const string CompletionRoundSchema = "chummer.completion-round/v1";
    private const string CompletionRoundRoot = "/api/v2/android/linked/characters/completion-rounds";
    private const int CompletionRoundRequestBytes = 8192;
    private const int CompletionRoundResponseBytes = 96 * 1024;
    // Signed operation reads share the Hub write limiter with other phone work.
    private static readonly TimeSpan CompletionPollInterval = TimeSpan.FromSeconds(5);
    // Bound foreground observation, independently of hosted work and HTTP deadlines.
    private static readonly TimeSpan CompletionObservationWindow = TimeSpan.FromMinutes(2);
    private TimeProvider _completionPollingTimeProvider = TimeProvider.System;
    private static readonly JsonSerializerOptions CompletionRoundJson = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 64, PropertyNameCaseInsensitive = false, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true
    };

    public Task<AndroidCompletionRoundResult> OpenCompletionRoundAsync(OwnerContextStamp owner,
        CompletionRoundRequest request, bool externalProcessingConsent, CancellationToken ct = default)
        => StartCompletionRequest(owner, request, "open", externalProcessingConsent, ct);

    public Task<AndroidCompletionRoundResult> RunCompletionRoundAsync(OwnerContextStamp owner,
        CompletionRoundRequest request, bool externalProcessingConsent, CancellationToken ct = default)
        => StartCompletionRequest(owner, request, "round", externalProcessingConsent, ct);

    // Pass the ORIGINAL open/round request when reconciling an uncertain outcome.
    // Status/cancel omit open/round/version on the wire as required by v1, but
    // retain the original identity/version/round locally for response checks.
    public Task<AndroidCompletionRoundResult> ReadCompletionRoundStatusAsync(OwnerContextStamp owner,
        CompletionRoundRequest originalRequest, CancellationToken ct = default)
        => StartCompletionRequest(owner, originalRequest, "operation-status", true, ct);

    public Task<AndroidCompletionRoundResult> CancelCompletionRoundAsync(OwnerContextStamp owner,
        CompletionRoundRequest originalRequest, CancellationToken ct = default)
        => StartCompletionRequest(owner, originalRequest, "cancel", true, ct);

    private Task<AndroidCompletionRoundResult> StartCompletionRequest(OwnerContextStamp owner,
        CompletionRoundRequest original, string action, bool consent, CancellationToken ct)
    {
        if (!consent)
            return Task.FromResult(new AndroidCompletionRoundResult(AndroidCompletionRoundOutcome.OptedOut));
        // Own a bounded snapshot of Quality choices before leaving the caller.
        // No command identity or journal transition is created by transport.
        if (!TryCaptureCompletionQuality(original, out var captured))
            return Task.FromResult(new AndroidCompletionRoundResult(AndroidCompletionRoundOutcome.InvalidRequest,
                RequiresStatusReconciliation: action == "quality-status" && original?.Quality is not null));
        // Native HTTP disposal can block: keep the complete lifetime off the UI.
        return Task.Run(() => SendCompletionRequestAsync(owner, captured!, action, ct));
    }

    // Explicit recovery only. Re-observe the original hosted record first; an
    // absent, revoked, superseded or finished record can never start a command.
    public async Task<AndroidCompletionRoundResult> ResumeCompletionRoundAsync(OwnerContextStamp owner,
        CompletionRoundRequest original, CancellationToken ct = default)
    {
        if (!TryCaptureCompletionQuality(original, out var captured))
            return new(AndroidCompletionRoundOutcome.InvalidRequest);
        var status = await StartCompletionRequest(owner, captured!, "operation-status", true, ct).ConfigureAwait(false);
        if (status.Error != AndroidCompletionRoundError.HostedInterrupted) return status;
        return await StartCompletionRequest(owner, captured!, CompletionHostedIdentity.Action(captured!)!, true, ct)
            .ConfigureAwait(false);
    }

    private async Task<AndroidCompletionRoundResult> SendCompletionRequestAsync(OwnerContextStamp owner,
        CompletionRoundRequest original, string action, CancellationToken ct)
    {
        AndroidAccountOwnerState? expected = null;
        bool proofReleased = false, responseReceived = false, hostedObserved = false, readLimited = false;
        bool changesRemote = action is not ("status" or "operation-status" or "quality-status");
        bool reconcilingQuality = action == "quality-status" && original.Quality is not null;
        AndroidCompletionRoundResult Failure(AndroidCompletionRoundOutcome outcome,
            AndroidCompletionRoundError code = AndroidCompletionRoundError.None)
            => new(outcome, Error: code, RequiresStatusReconciliation: reconcilingQuality || hostedObserved || readLimited
                || action == "operation-status" || changesRemote && proofReleased);
        void CheckCurrent()
        {
            if (expected is not null) RequireContinuationOwnerCurrent(expected);
            ct.ThrowIfCancellationRequested();
        }
        try
        {
            ct.ThrowIfCancellationRequested();
            expected = RequireContinuationOwner(owner);
            string shape = action is "open" or "round" or "quality-review" or "quality-confirm"
                ? action : CompletionHostedIdentity.Action(original) ?? "status";
            if (!ValidCompletionRequest(original, shape) || original.InstallationId != expected.InstallationId)
                return Failure(AndroidCompletionRoundOutcome.InvalidRequest);
            string? operationId = CompletionHostedIdentity.OperationId(original);
            string wireAction = action == "operation-status" && operationId is null ? "status" : action;
            int limitedReads = 0;
            TimeProvider pollingClock = _completionPollingTimeProvider;
            long observationStarted = pollingClock.GetTimestamp();
            bool ObservationExpired()
                => pollingClock.GetElapsedTime(observationStarted) >= CompletionObservationWindow;
            AndroidCompletionRoundResult ObservationExpiredResult()
                => Failure(changesRemote && proofReleased
                    ? AndroidCompletionRoundOutcome.Uncertain : AndroidCompletionRoundOutcome.Unavailable);
            async Task<bool> WaitForObservationAsync(TimeSpan delay)
            {
                TimeSpan remaining = CompletionObservationWindow - pollingClock.GetElapsedTime(observationStarted);
                // Ending observation before Retry-After never permits an early read.
                if (remaining > TimeSpan.Zero)
                    await Task.Delay(delay < remaining ? delay : remaining, pollingClock, ct).ConfigureAwait(false);
                CheckCurrent();
                return !ObservationExpired();
            }
            while (true)
            {
                CheckCurrent();
                if (responseReceived && ObservationExpired()) return ObservationExpiredResult();
                bool poll = wireAction == "operation-status";
                bool preferAsync = wireAction is "open" or "round" or "quality-review" or "quality-confirm";
                // Old complete requests without the quality consent schema stay
                // on their documented synchronous contract.
                if (wireAction == "open" && original.Open is { Purpose: "complete", QualityReviewSchema: null })
                    preferAsync = false;
                CompletionRoundRequest request = poll || wireAction is "status" or "quality-status" or "cancel"
                    ? original with { Open = null, Round = null, ExpectedVersion = null, Quality = null } : original;
                JsonElement payload = CaptureCompletionRequest(request);
                // Every poll reads the current grant and signs a new request. No
                // bearer, proof, or captured owner authority survives a restart.
                StoredGrant grant = await ReadContinuationGrantAsync(expected, ct).ConfigureAwait(false);
                CheckCurrent();
                if (responseReceived && ObservationExpired()) return ObservationExpiredResult();
                var authority = CreateContinuationAuthority(expected, grant, () => proofReleased = true);
                string path = poll ? CompletionRoundRoot + "/operations/" + operationId : CompletionRoundRoot + "/" + wireAction;
                using var response = await _httpTransport.PostJsonAsync(path, payload, authority, ct, preferAsync).ConfigureAwait(false);
                responseReceived = true;
                CheckCurrent();
                // The global limiter can reject before the private endpoint runs,
                // with problem JSON, HTML, or no body at all. Never replay a mutation.
                if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                {
                    if (!poll && wireAction is not ("status" or "quality-status"))
                        return Failure(AndroidCompletionRoundOutcome.Unavailable);
                    readLimited = true; // Retain custody; a throttle is not a hosted acknowledgement.
                    limitedReads = Math.Min(limitedReads + 1, 5);
                    TimeSpan delay = CompletionLimitDelay(response, limitedReads);
                    response.Dispose();
                    if (!await WaitForObservationAsync(delay).ConfigureAwait(false)) return ObservationExpiredResult();
                    continue;
                }
                // An older synchronous server has no operation route. Fall back
                // only to a read, never to the original mutation.
                if (poll && !hostedObserved && response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    wireAction = "status";
                    continue;
                }
                JsonElement body = await _httpTransport.ReadJsonAsync<JsonElement>(response, ct,
                    response.IsSuccessStatusCode ? CompletionRoundResponseBytes + 4096 : 4096).ConfigureAwait(false);
                CheckCurrent();
                RejectContinuationWireDuplicates(body);
                if (!response.IsSuccessStatusCode)
                {
                    if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("code", out var errorCode)
                        || errorCode.ValueKind != JsonValueKind.String || !CompletionText(errorCode.GetString(), 96)
                        || !ValidCompletionErrorMetadata(body, errorCode.GetString()))
                        return Failure(AndroidCompletionRoundOutcome.InvalidResponse);
                    return FailureForCode(errorCode.GetString()!);
                }
                string validationAction = wireAction;
                if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("operationId", out _))
                {
                    if (!poll && !preferAsync) return Failure(AndroidCompletionRoundOutcome.InvalidResponse);
                    var hosted = body.Deserialize<CompletionHostedOperation>(CompletionRoundJson);
                    if (hosted is null || operationId is null || hosted.OperationId != operationId
                        || hosted.OpenId != original.OpenId || !hosted.RecoverOriginalIdentity
                        || !body.TryGetProperty("recoverOriginalIdentity", out var recovery) || recovery.ValueKind != JsonValueKind.True
                        || hosted.StatusPath != CompletionRoundRoot + "/operations/" + operationId
                        || response.Headers.Location?.OriginalString != hosted.StatusPath
                        || !TryCompletionRetryAfter(response, out var retryAfter)
                        || (int)response.StatusCode != (hosted.State == "running" ? 202 : 200))
                        return Failure(AndroidCompletionRoundOutcome.InvalidResponse);
                    hostedObserved = true;
                    limitedReads = 0;
                    if (hosted.State is "running" or "interrupted" or "superseded")
                    {
                        if (hosted.Result is not null || hosted.Code is not null
                            || (hosted.State == "superseded" ? hosted.ResultStatus != 200 : hosted.ResultStatus != 202))
                            return Failure(AndroidCompletionRoundOutcome.InvalidResponse);
                        if (hosted.State != "running")
                            return Failure(AndroidCompletionRoundOutcome.Rejected, hosted.State == "interrupted"
                                ? AndroidCompletionRoundError.HostedInterrupted : AndroidCompletionRoundError.HostedSuperseded);
                        // Dispose response before waiting; leaving the page stops
                        // observation, not the accepted hosted work.
                        response.Dispose();
                        if (!await WaitForObservationAsync(retryAfter).ConfigureAwait(false)) return ObservationExpiredResult();
                        wireAction = "operation-status";
                        continue;
                    }
                    if (hosted.State == "failed")
                    {
                        if (hosted.Result is not null || hosted.ResultStatus is < 400 or > 599
                            || !CompletionText(hosted.Code, 96)) return Failure(AndroidCompletionRoundOutcome.InvalidResponse);
                        return FailureForCode(hosted.Code!);
                    }
                    if (hosted.State != "completed" || hosted.ResultStatus != 200 || hosted.Code is not null
                        || hosted.Result is null) return Failure(AndroidCompletionRoundOutcome.InvalidResponse);
                    body = body.GetProperty("result");
                    validationAction = shape;
                }
                else if (poll || response.StatusCode != System.Net.HttpStatusCode.OK)
                    return Failure(AndroidCompletionRoundOutcome.InvalidResponse);
                if (body.ValueKind != JsonValueKind.Object || !ValidCompletionQualityWireMarkers(body)
                    || !body.TryGetProperty("requiresFreshApplyReview", out var review) || review.ValueKind != JsonValueKind.True)
                    return Failure(AndroidCompletionRoundOutcome.InvalidResponse);
                CompletionRoundResponse? observed = body.Deserialize<CompletionRoundResponse>(CompletionRoundJson);
                if (observed is null || !ValidCompletionResponse(observed, original, validationAction))
                    return Failure(AndroidCompletionRoundOutcome.InvalidResponse);
                CheckCurrent();
                return new(AndroidCompletionRoundOutcome.Response, observed,
                    RequiresStatusReconciliation: observed.State is "opening" or "execution-unknown" or "result-retained"
                        or nameof(CompletionOodaOutcome.OutcomeUnknown)
                        // Only the validated successor acknowledges the retained command.
                        || reconcilingQuality && observed.QualityBundle?.Revision != original.Quality!.ExpectedRevision + 1);
            }
        }
        catch (UnauthorizedAccessException) { return Failure(AndroidCompletionRoundOutcome.OwnerChanged); }
        catch (Exception error) when (IsContinuationDataError(error) || error is InvalidDataException
            or HttpRequestException or IOException or OperationCanceledException or CryptographicException)
        {
            if (expected is not null && !ReferenceEquals(OwnerAuthority.Capture(), expected))
                return Failure(AndroidCompletionRoundOutcome.OwnerChanged);
            if (ct.IsCancellationRequested) return Failure(AndroidCompletionRoundOutcome.Canceled);
            if (error is InvalidDataException || IsContinuationDataError(error))
                return Failure(responseReceived ? AndroidCompletionRoundOutcome.InvalidResponse
                    : proofReleased ? AndroidCompletionRoundOutcome.Uncertain : AndroidCompletionRoundOutcome.InvalidRequest);
            return Failure(changesRemote && proofReleased ? AndroidCompletionRoundOutcome.Uncertain : AndroidCompletionRoundOutcome.Unavailable);
        }

        AndroidCompletionRoundResult FailureForCode(string code)
        {
            var typed = code switch
            {
                "completion.round.time-budget-unsupported" => AndroidCompletionRoundError.TimeBudgetUnsupported,
                "completion.round.request-invalid" when original.Open is { Limits.MaximumSeconds: > CompletionRoundLimits.MaximumSupportedSeconds }
                    => AndroidCompletionRoundError.TimeBudgetUnsupported,
                "completion.round.complete-capability-unavailable" => AndroidCompletionRoundError.CompleteCapabilityUnavailable,
                "completion.ai-disabled" => AndroidCompletionRoundError.AiDisabled,
                "completion.round.authority-changed" or "completion.round.owner-changed"
                    or "completion.round.linked-authority-unavailable" or "completion.round.foreign-installation"
                    => AndroidCompletionRoundError.AuthorityChanged,
                "completion.round.version-conflict" => AndroidCompletionRoundError.VersionConflict,
                "completion.round.open-identity-conflict" => AndroidCompletionRoundError.OpenIdentityConflict,
                "completion.round.original-recovery-required" => AndroidCompletionRoundError.OriginalRecoveryRequired,
                "completion.round.quality-review-required" => AndroidCompletionRoundError.QualityReviewRequired,
                "completion.round.retained-inputs-changed" or "completion.round.retained-inputs-unavailable"
                    or "completion.round.rule-source-execution-unavailable" or "completion.quality-bundle.candidate-changed"
                    => AndroidCompletionRoundError.SourceSynchronizationRequired,
                _ => AndroidCompletionRoundError.ServerRejected
            };
            return Failure(typed == AndroidCompletionRoundError.CompleteCapabilityUnavailable
                ? AndroidCompletionRoundOutcome.CompleteAuthorityUnavailable : AndroidCompletionRoundOutcome.Rejected, typed);
        }
    }

    private bool TryCompletionRetryAfter(HttpResponseMessage response, out TimeSpan delay)
    {
        // Retry-After is mandatory even on terminal envelopes in this contract.
        delay = response.Headers.RetryAfter?.Delta
            ?? (response.Headers.RetryAfter?.Date is { } date ? date - _completionPollingTimeProvider.GetUtcNow() : TimeSpan.Zero);
        if (delay <= TimeSpan.Zero || delay > TimeSpan.FromMinutes(5)) return false;
        if (delay < CompletionPollInterval) delay = CompletionPollInterval;
        return true;
    }

    private TimeSpan CompletionLimitDelay(HttpResponseMessage response, int limitedReads)
    {
        if (response.Headers.TryGetValues("Retry-After", out var values)
            && values.ToArray() is { Length: 1 } headers
            && System.Net.Http.Headers.RetryConditionHeaderValue.TryParse(headers[0], out var retry))
        {
            TimeSpan delay = retry.Delta ?? (retry.Date!.Value - _completionPollingTimeProvider.GetUtcNow());
            if (delay > TimeSpan.FromDays(1))
                throw new HttpRequestException("Rate limit requires later status reconciliation.");
            if (delay > TimeSpan.Zero) return delay < CompletionPollInterval ? CompletionPollInterval : delay;
        }
        // Sliding-window limiters do not always supply an estimate. Bound only
        // the fallback, never shorten a valid server Retry-After.
        return TimeSpan.FromMilliseconds(Math.Min(60000, 5000 * (1 << (limitedReads - 1)))
            + RandomNumberGenerator.GetInt32(0, 1001));
    }

    private static bool ValidCompletionErrorMetadata(JsonElement error, string? code)
    {
        int fields = error.EnumerateObject().Count();
        if (fields == 1) return true;
        if (fields == 3 && code == "completion.round.runtime-capacity")
            return error.TryGetProperty("recoverOriginalIdentity", out var retained) && retained.ValueKind == JsonValueKind.True
                && error.TryGetProperty("queueState", out var queue) && queue.ValueKind == JsonValueKind.String && queue.GetString() == "not-queued";
        // Only the controller's exact recovery envelopes are accepted. Metadata
        // stays private and never changes the local proof-release recovery fence.
        if (!error.TryGetProperty("recoverOriginalIdentity", out var recover)
            || recover.ValueKind != JsonValueKind.True) return false;
        if (code == "completion.round.deadline") return fields == 2;
        return fields == 3
            && code is ("completion.round.composition-unconfigured" or "completion.round.primary-observation-unavailable")
            && error.TryGetProperty("traceId", out var trace) && trace.ValueKind == JsonValueKind.String
            && trace.GetString() is { Length: 32 } traceId
            && traceId.Any(c => c != '0')
            && traceId.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    }

    private static JsonElement CaptureCompletionRequest(CompletionRoundRequest request)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(request, CompletionRoundJson);
        try
        {
            if (bytes.Length > CompletionRoundRequestBytes) throw new InvalidDataException();
            using var document = JsonDocument.Parse(bytes);
            return document.RootElement.Clone();
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static bool ValidCompletionRequest(CompletionRoundRequest? request, string action)
    {
        if (request is null || request.Schema != CompletionRoundSchema
            || !CompletionText(request.InstallationId, 200)
            || !Guid.TryParseExact(request.OpenId, "N", out var id) || id == Guid.Empty
            || request.OpenId != id.ToString("N")) return false;
        if (action is "quality-review" or "quality-confirm")
            return request.Open is null && request.Round is null && request.ExpectedVersion is null
                && ValidCompletionQualityCommand(request.Quality, action == "quality-confirm")
                && request.Quality!.Selection.SupportsQualityContactReviewV1 == request.SupportsQualityContactReviewV1;
        if (request.Quality is not null) return false;
        if (action != "open")
            return request.Open is null && (action == "round"
                ? request.Round is >= 1 and <= 8 && request.ExpectedVersion is >= 1 and <= 32
                : request.Round is null && request.ExpectedVersion is null);
        if (request.Round is not null || request.ExpectedVersion is not null
            || request.Open is not { } open || open.Selection is not { } selection
            || !CompletionText(selection.WorkspaceId, 200) || selection.RemoteRevision < 1
            || !CompletionText(selection.ServerToken, 512) || !CompletionDigest(selection.ContinuationDigest)
            || open.Purpose is not ("complete" or "skill-limits-review")
            || request.SupportsQualityContactReviewV1 && (open.Purpose != "complete"
                || open.QualityReviewSchema != CompletionQualityBundleQuote.SchemaV1)
            || open.QualityReviewSchema is not null && open.QualityReviewSchema != CompletionQualityBundleQuote.SchemaV1 || !ValidCompletionLimits(open.Limits)
            || !CompletionRoundLimits.SupportsDuration(open.Purpose, open.Limits.MaximumSeconds)
            || open.Intent is not { } intent) return false;
        return CompletionText(intent.ArchetypeId, 80) && CompletionOptionalText(intent.Concept, 1000)
            && CompletionOptionalText(intent.SecondaryRole, 200) && CompletionOptionalText(intent.PlayStyle, 200)
            && intent.KarmaReserve >= 0 && intent.NuyenReserve >= 0
            && intent.MaximumAdditionalPurchaseSpend >= 0 && intent.MaximumAdditionalPowerPointKarmaSpend >= 0
            && CompletionRoundIntentRules.ValidPreferences(intent);
    }

    private static bool ValidCompletionResponse(CompletionRoundResponse value,
        CompletionRoundRequest original, string action)
    {
        if (value.Schema != CompletionRoundSchema || value.OpenId != original.OpenId
            || value.Version is < 0 or > 32 || value.NextRound is < 1 or > 9
            || value.QueueState != "not-queued" || value.Feedback is null
            || value.PaidStatus is not (null or "Unknown" or "AwaitingDispatch" or "OutcomeUnknown"
                or "NotDispatched" or "Completed" or "Unavailable")) return false;
        if (value.State == "not-found")
            return action is "status" or "quality-status" or "cancel" && original.ExpectedVersion is null && original.Quality is null
                && value.Version == 0 && value.NextRound == 1 && value.PendingRound is null
                && !value.CancellationRequested && !value.CanDispatch && value.Limits is null
                && value.DeadlineUtc is null && value.Progress == "original-identity-not-found"
                && value.PollAfterMilliseconds == 0 && value.Feedback.Count == 0
                && value.CandidateAdvice is null && value.PaidStatus is null && value.QualityBundle is null;
        bool terminal = Enum.GetNames<CompletionOodaOutcome>().Contains(value.State, StringComparer.Ordinal);
        bool pendingState = value.State is "execution-unknown" or "result-retained" or "not-dispatched";
        if (!terminal && !pendingState && value.State is not ("open" or "opening" or "canceled" or "deadline" or "AwaitingQualities"))
            return false;
        if (value.Version < 1 || !ValidCompletionLimits(value.Limits) || value.DeadlineUtc is null
            || value.DeadlineUtc == default(DateTimeOffset) || value.NextRound > value.Limits!.MaximumRounds + 1
            || original.Open is { } open && value.Limits != open.Limits
            || original.ExpectedVersion is { } version && value.Version < version
            || value.CancellationRequested != (value.State == "canceled")
            || value.CanDispatch && (value.State != "open" || value.PendingRound is not null
                || value.NextRound > value.Limits.MaximumRounds)
            || value.State == "not-dispatched" && value.PaidStatus != "NotDispatched"
            || action == "cancel" && value.State != "canceled") return false;
        if (original.Open is { } opened && value.Limits != opened.Limits) return false;
        if (value.State == "opening" && (value.Version != 1 || value.NextRound != 1 || value.CanDispatch))
            return false;
        if (value.PendingRound is { } pending)
        {
            if (pending < 1 || pending > value.Limits.MaximumRounds || value.NextRound < pending
                || value.NextRound > pending + 1 || value.CanDispatch || value.CandidateAdvice is not null
                || !pendingState && value.State is not ("canceled" or "deadline")
                || value.Progress != "observing-retained-round" || value.PollAfterMilliseconds != 1000)
                return false;
        }
        else if (pendingState || value.PollAfterMilliseconds != 0
            || value.Progress != (value.QualityBundle is { } bundle
                ? bundle.State == "confirmed" ? "review-ready" : "quality-review-required"
                : terminal ? "review-ready-or-closed" : "awaiting-round")) return false;
        if (original.Round is { } round)
        {
            long fromVersion = original.ExpectedVersion!.Value;
            // This is a response to the original operation, not a newer round
            // from a different page. A mismatched observation needs caller review.
            if (value.NextRound < round || value.NextRound > round + 1
                || value.PendingRound is { } pendingRound && pendingRound != round)
                return false;
            long advance = value.Version - fromVersion;
            // v1 reserves once (+1), then settles once (+1); durable cancel
            // adds one version. A read before dispatch may still be unchanged.
            bool matched = value.State == "canceled"
                ? value.PendingRound is not null
                    ? advance == 2 && value.NextRound == round + 1
                    : advance == 1 && value.NextRound == round
                        || advance == 3 && value.NextRound == round + 1
                : value.PendingRound is not null ? advance == 1
                : advance == 0 ? value.NextRound == round && (action == "status" || terminal)
                : advance == 2 && (value.State != "open" || value.NextRound == round + 1);
            if (!matched || value.CandidateAdvice is not null && advance != 2)
                return false;
        }
        if (value.Feedback.Count > value.Limits.MaximumCandidates
            || value.Feedback.Any(row => row is null || !CompletionText(row.CandidateId, 80)
                || !CompletionText(row.Outcome, 80) || row.Blockers is null || row.Blockers.Count > 32
                || row.Blockers.Any(blocker => !CompletionText(blocker, 256))
                // Plan feedback uses Core's tagged digest. Older hosts sent bare hex.
                || row.PlanDigest is not null && !CharacterCreationFinalizationDigest.IsCanonical(row.PlanDigest)
                    && !CompletionDigest(row.PlanDigest))
            || value.Feedback.Select(row => row.CandidateId).Distinct(StringComparer.Ordinal).Count()
                != value.Feedback.Count) return false;
        if (!ValidCompletionQualityProjection(value, original, action)) return false;
        if (value.CandidateAdvice is not { } advice) return true;
        if (value.State != nameof(CompletionOodaOutcome.ReadyForReview) || value.CanDispatch
            || value.PendingRound is not null || !CompletionText(advice.CandidateId, 80)
            || string.IsNullOrWhiteSpace(advice.DecisionJson) || advice.DecisionJson.Length > CompletionRoundResponseBytes
            || !value.Feedback.Any(row => row.CandidateId == advice.CandidateId && row.Blockers.Count == 0))
            return false;
        using var decision = JsonDocument.Parse(advice.DecisionJson, new JsonDocumentOptions { MaxDepth = 64 });
        RejectContinuationWireDuplicates(decision.RootElement);
        return decision.RootElement.ValueKind == JsonValueKind.Object
            && decision.RootElement.TryGetProperty("candidateId", out var candidate)
            && candidate.ValueKind == JsonValueKind.String && candidate.GetString() == advice.CandidateId
            && (advice.CandidateRound is null || decision.RootElement.TryGetProperty("round", out var candidateRound)
                && candidateRound.TryGetInt32(out int roundNumber) && roundNumber == advice.CandidateRound);
    }

    private static bool ValidCompletionLimits(CompletionRoundLimits? limits)
        => limits is { MaximumRounds: >= 2 and <= 8, MaximumCandidates: >= 1 and <= 7,
            MaximumSeconds: >= 1 and <= CompletionRoundLimits.MaximumCompleteSeconds } && limits.MaximumCandidates < limits.MaximumRounds;
    private static bool CompletionText(string? value, int maximum)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && !value.Any(char.IsControl);
    private static bool CompletionOptionalText(string? value, int maximum)
        => value is null || value.Length <= maximum && !value.Any(char.IsControl);
    private static bool CompletionDigest(string? value)
        => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
