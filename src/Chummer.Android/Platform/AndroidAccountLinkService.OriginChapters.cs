using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Application.Owners;
using Chummer.Run.Contracts.Community;

namespace Chummer.Android.Platform;

public sealed partial class AndroidAccountLinkService : IAndroidOriginChapterTransport
{
    private static readonly JsonSerializerOptions ChapterWireJson = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 16, PropertyNameCaseInsensitive = false, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
    };

    public Task<AndroidOriginChapterResult> RequestChapterAsync(OwnerContextStamp owner,
        OriginChapterSource approvedSource, bool externalProcessingConsent, CancellationToken ct = default,
        OriginChapterPredecessor? previous = null)
        => externalProcessingConsent ? ObserveChapterNotificationAsync(owner, approvedSource,
            captured => ChapterRequestAsync(owner, captured, create: true, ct, previous: previous))
            : Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Unavailable));

    public Task<AndroidOriginChapterResult> ReadChapterAsync(OwnerContextStamp owner,
        OriginChapterSource originalSource, CancellationToken ct = default)
        => ObserveChapterNotificationAsync(owner, originalSource, async captured =>
        {
            try
            {
                return await ReadChapterStatusForNotificationAsync(owner, captured, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Preserve the public read result contract while detaching only
                // this caller from the shared notification/UI status request.
                return new(AndroidOriginChapterOutcome.Unavailable);
            }
        });

    private sealed record ReaderAcceptance(string ProviderReceiptDigest, string TextDigest);
    private static string ChapterTextDigest(string text)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    private static bool ChapterHex(string? value) => value is { Length: 64 }
        && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public Task<AndroidOriginChapterResult> AcceptChapterAsync(OwnerContextStamp owner, OriginChapterSource originalSource,
        string providerReceiptDigest, string draftText, bool explicitlyConfirmed, CancellationToken ct = default)
        => explicitlyConfirmed && ChapterHex(providerReceiptDigest) && !string.IsNullOrWhiteSpace(draftText)
            && Encoding.UTF8.GetByteCount(draftText) <= 64 * 1024
            ? ObserveChapterNotificationAsync(owner, originalSource,
                captured => ChapterRequestAsync(owner, captured, create: false, ct,
                    new(providerReceiptDigest, ChapterTextDigest(draftText))))
            : Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Unavailable));

    private Task<AndroidOriginChapterResult> ChapterRequestAsync(OwnerContextStamp owner,
        OriginChapterSource source, bool create, CancellationToken ct, ReaderAcceptance? acceptance = null,
        OriginChapterPredecessor? previous = null)
    {
        try
        {
            // Capture mutable caller facts before scheduling. Android's native
            // HTTP stream can do synchronous network work even when disposing
            // an unread 404 response. Keep the entire request/body/disposal
            // lifetime off the UI thread, not just SendAsync.
            var captured = OriginChapterSourceIdentity.Capture(source);
            var predecessor = OriginChapterSourceIdentity.CapturePredecessor(previous);
            return Task.Run(() => ChapterRequestCoreAsync(owner, captured, create, ct, acceptance, predecessor));
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Unavailable));
        }
    }

    private async Task<AndroidOriginChapterResult> ChapterRequestCoreAsync(OwnerContextStamp owner,
        OriginChapterSource source, bool create, CancellationToken ct, ReaderAcceptance? acceptance = null,
        OriginChapterPredecessor? previous = null)
    {
        bool proofReleased = false, knownRejected = false;
        bool changesRemote = create || acceptance is not null;
        AndroidAccountOwnerState? expected = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            expected = RequireContinuationOwner(owner);
            // Snapshot before awaiting credentials, including the caller's fact
            // collection. The same source always addresses the same private job.
            var captured = OriginChapterSourceIdentity.Capture(source);
            string digest = OriginChapterSourceIdentity.Digest(captured);
            string requestId = OriginChapterSourceIdentity.RequestId(captured);
            previous = OriginChapterSourceIdentity.CapturePredecessor(previous);
            if (previous?.RequestId == requestId) throw new ArgumentException("A chapter cannot precede itself.");
            StoredGrant grant = await ReadContinuationGrantAsync(expected, ct);
            object payload = create
                ? new { installationId = grant.InstallationId,
                    authoring = new OriginChapterAuthoringRequest(requestId, captured, true) { Previous = previous } }
                : acceptance is not null
                    ? new { installationId = grant.InstallationId, requestId, sourceDigest = digest,
                        providerReceiptDigest = acceptance.ProviderReceiptDigest, textDigest = acceptance.TextDigest,
                        explicitlyConfirmed = true }
                    : new { installationId = grant.InstallationId, requestId };
            // Save and schedule read-only recovery before any generation proof
            // can leave this process. A failed/full store must prevent dispatch.
            if (create && ChapterNotificationPreparing is { } prepare
                && (NotificationOwner(expected) is not { } notificationOwner
                    || !await prepare(notificationOwner, captured, ct)))
                return new(AndroidOriginChapterOutcome.Unavailable);
            var authority = CreateContinuationAuthority(expected, grant, () => proofReleased = true);
            using var response = await _httpTransport.PostJsonAsync(
                "/api/v2/android/linked/origin/chapters/" + (create ? "request" : acceptance is not null ? "accept" : "read"), payload, authority, ct);
            knownRejected = (int)response.StatusCode is >= 400 and < 500;
            RequireContinuationOwnerCurrent(expected);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new(AndroidOriginChapterOutcome.Unauthorized);
            if (response.StatusCode == HttpStatusCode.Conflict) return new(AndroidOriginChapterOutcome.Conflict);
            if (!create && response.StatusCode == HttpStatusCode.NotFound)
            {
                bool confirmed = false;
                if (acceptance is null && response.Content.Headers.ContentType?.MediaType == "application/json"
                    && response.Content.Headers.ContentLength != 0)
                {
                    try
                    {
                        var missing = await _httpTransport.ReadJsonAsync<JsonElement>(response, ct, 4096);
                        RequireContinuationOwnerCurrent(expected);
                        RejectContinuationWireDuplicates(missing);
                        confirmed = missing.ValueKind == JsonValueKind.Object && missing.EnumerateObject().Count() == 3
                            && missing.TryGetProperty("schema", out var schema) && schema.ValueKind == JsonValueKind.String
                            && schema.GetString() == "chummer.origin.chapter-missing/v1"
                            && missing.TryGetProperty("requestId", out var missingId) && missingId.ValueKind == JsonValueKind.String
                            && missingId.GetString() == requestId
                            && missing.TryGetProperty("canRegisterSameRequest", out var canRegister)
                            && canRegister.ValueKind == JsonValueKind.True;
                    }
                    catch (Exception error) when (error is JsonException or InvalidDataException)
                    { /* A legacy, proxy or malformed 404 never permits frozen registration recovery. */ }
                }
                RequireContinuationOwnerCurrent(expected);
                return new(AndroidOriginChapterOutcome.NotFound, MissingRegistrationConfirmed: confirmed);
            }
            if (!response.IsSuccessStatusCode)
                return new(AndroidOriginChapterOutcome.Unavailable, UnknownRemoteOutcome: changesRemote && !knownRejected,
                    RetryableReadFailure: !changesRemote && !ct.IsCancellationRequested && response.StatusCode is
                        HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout);
            JsonElement body = await _httpTransport.ReadJsonAsync<JsonElement>(response, ct, 512 * 1024);
            RequireContinuationOwnerCurrent(expected);
            RejectContinuationWireDuplicates(body);
            // Read the wire flags explicitly: read-only DTO getters must not hide
            // a server response which attempted to grant mechanics/publication.
            if (!body.GetProperty("requiresReaderReview").GetBoolean()
                || body.GetProperty("affectsMechanics").GetBoolean()
                || body.GetProperty("publicationAuthorized").GetBoolean()) throw new JsonException();
            var job = body.Deserialize<OriginChapterAuthoringJob>(ChapterWireJson) ?? throw new JsonException();
            var returnedSource = OriginChapterSourceIdentity.Capture(job.Source);
            OriginChapterSourceIdentity.CapturePredecessor(job.Previous);
            if (job.Previous?.RequestId == requestId || create && job.Previous != previous) throw new JsonException();
            // Read-only discovery can recover the already consented optional
            // context from another device. The history/lookup key must match;
            // all mutations still bind the entire exact approved input digest.
            if (job.RequestId != requestId || OriginChapterSourceIdentity.RequestId(returnedSource) != requestId
                || changesRemote && job.SourceDigest != digest
                || OriginChapterSourceIdentity.Digest(returnedSource) != job.SourceDigest || job.Provider != "first_book_ai"
                || job.State is not (OriginChapterAuthoringStates.AwaitingAuthoring
                    or OriginChapterAuthoringStates.ReconciliationRequired or OriginChapterAuthoringStates.ReviewRequired))
                throw new JsonException();
            if (job.State == OriginChapterAuthoringStates.ReviewRequired)
            {
                if (string.IsNullOrWhiteSpace(job.DraftText) || Encoding.UTF8.GetByteCount(job.DraftText) > 64 * 1024
                    || job.ProviderReceiptDigest is not { Length: 64 }
                    || !job.ProviderReceiptDigest.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                    throw new JsonException();
            }
            else if (job.DraftText is not null || job.ProviderReceiptDigest is not null) throw new JsonException();
            if (job.ReaderAcceptedTextDigest is not null && (job.DraftText is null
                || job.ReaderAcceptedTextDigest != ChapterTextDigest(job.DraftText))) throw new JsonException();
            if (acceptance is not null && (job.ReaderAcceptedTextDigest != acceptance.TextDigest
                || job.ProviderReceiptDigest != acceptance.ProviderReceiptDigest)) throw new JsonException();
            RequireContinuationOwnerCurrent(expected);
            return new(AndroidOriginChapterOutcome.Available, job with { Source = returnedSource });
        }
        catch (UnauthorizedAccessException)
        { return new(AndroidOriginChapterOutcome.Unauthorized, UnknownRemoteOutcome: changesRemote && proofReleased && !knownRejected); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or KeyNotFoundException
            or JsonException or InvalidDataException or IOException or HttpRequestException or OperationCanceledException or CryptographicException)
        {
            bool ownerChanged = expected is not null && !ReferenceEquals(OwnerAuthority.Capture(), expected);
            // Classify only dispatched, read-only transport failures. This layer
            // never retries. Generic HTTP failures also include rejected redirects
            // and untrusted origins; TLS, invalid content, storage and signing
            // failures must not enter the page's bounded observation reserve.
            bool transientRead = !changesRemote && proofReleased && !ownerChanged && !ct.IsCancellationRequested
                && (error is OperationCanceledException or AndroidAccountLinkHttpTransport.InterruptedException
                    || error is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError
                        or HttpRequestError.ConnectionError or HttpRequestError.ResponseEnded }
#if ANDROID
                    // AndroidMessageHandler reports DNS failure as Unknown with
                    // a typed Java cause, not NameResolutionError. Admit only
                    // this observed cause; never infer transport safety from
                    // exception text or accept every Unknown/Java I/O failure.
                    || error is HttpRequestException { HttpRequestError: HttpRequestError.Unknown,
                        InnerException: global::Java.Net.UnknownHostException }
#endif
                    );
            return new(ownerChanged ? AndroidOriginChapterOutcome.Unauthorized : AndroidOriginChapterOutcome.Unavailable,
                UnknownRemoteOutcome: changesRemote && proofReleased && !knownRejected,
                RetryableReadFailure: transientRead);
        }
    }
}
