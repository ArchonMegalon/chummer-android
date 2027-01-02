using System.Net;
using Chummer.Presentation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Application.Owners;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Platform;

public sealed partial class AndroidAccountLinkService : IAndroidWorkspaceContinuationTransport
{
    private const int MaximumContinuationBytes = 512 * 1024;
    private const int MaximumContinuationRequestBytes = AndroidAccountLinkHttpTransport.MaxContinuationRequestBodyBytes;
    private const int MaximumContinuationRows = 200;
    private const string ContinuationUnavailable = "complete-continuation-unavailable";
    private static readonly UTF8Encoding ContinuationUtf8 = new(false, true);
    // Match the existing signed account transport's depth/escaping; the opaque
    // Core envelope keeps PascalCase even inside the camelCase Hub carrier.
    private static readonly JsonSerializerOptions ContinuationWireOptions = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 64
    };
    private static readonly JsonSerializerOptions ContinuationProjectionOptions = new(ContinuationWireOptions)
    {
        IgnoreReadOnlyProperties = true
    };

    public async Task<IReadOnlyList<AndroidWorkspaceContinuationItem>> ListContinuationsAsync(
        OwnerContextStamp originalOwner, CancellationToken cancellationToken = default)
    {
        AndroidAccountOwnerState expected = RequireContinuationOwner(originalOwner);
        StoredGrant grant = await ReadContinuationGrantAsync(expected, cancellationToken);
        using HttpResponseMessage response = await PostWorkspaceTransferAsync(expected, grant,
            "/api/v2/install-linking/continuation/workspaces/list",
            new InstallationGrantRequest(grant.InstallationId), cancellationToken);
        RequireContinuationOwnerCurrent(expected);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            // The signed roster is the fresh grant check. Clear only its exact
            // rejected generation, never a concurrently replaced/rotated grant.
            await SetSnapshotAfterRejectedGrantAsync(await TryClearGrantIfCurrentAsync(grant));
            throw new UnauthorizedAccessException("The original linked account cannot read continuations.");
        }
        if (response.StatusCode == HttpStatusCode.Forbidden)
            // A gateway can deny this request too. Keep the denial and grant;
            // the status alone does not establish an account problem.
            throw new UnauthorizedAccessException("Online runner access was denied. Check your connection and try again later. Your saved runners remain on this device.");
        if (!response.IsSuccessStatusCode)
            throw new InvalidDataException("The complete online workspace list is unavailable.");
        JsonElement body = await _httpTransport.ReadJsonAsync<JsonElement>(response, cancellationToken);
        RequireContinuationOwnerCurrent(expected);
        try
        {
            RejectContinuationWireDuplicates(body);
            JsonElement rows = body.GetProperty("snapshots");
            if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > MaximumContinuationRows)
                throw new JsonException();
            List<AndroidWorkspaceContinuationItem> items = new(rows.GetArrayLength());
            HashSet<string> ids = new(StringComparer.Ordinal);
            foreach (JsonElement row in rows.EnumerateArray())
            {
                AndroidWorkspaceContinuationItem item = ReadContinuationRow(row, originalOwner.Owner.NormalizedValue);
                if (!ids.Add(item.Character.WorkspaceId)) throw new JsonException();
                items.Add(item);
            }
            RequireContinuationOwnerCurrent(expected);
            return items.OrderByDescending(item => item.Character.UpdatedAtUtc).ToArray();
        }
        catch (Exception error) when (IsContinuationDataError(error))
        {
            // Do not echo a hostile/private payload or partially return a list.
            throw new InvalidDataException("The complete online workspace list is invalid or exceeds its bounds.");
        }
    }

    private async Task<AndroidWorkspaceContinuationWriteResult> PublishContinuationAsync(
        OwnerContextStamp originalOwner, WorkspaceContinuationExport continuation,
        long expectedRemoteRevision, string? expectedServerToken,
        CancellationToken cancellationToken = default, WorkspaceRuleEnvironmentTransfer? ruleEnvironment = null, Guid? originalOperation = null)
    {
        bool proofReleased = false;
        bool knownRejected = false;
        AndroidAccountOwnerState? expected = null;
        byte[]? encoded = null;
        try
        {
            expected = RequireContinuationOwner(originalOwner);
            if (expectedRemoteRevision < 0 || expectedRemoteRevision == long.MaxValue
                || (expectedServerToken is not null && !IsContinuationToken(expectedServerToken))
                || (expectedRemoteRevision > 0 && expectedServerToken is null))
                return new(AndroidWorkspaceContinuationWriteOutcome.Conflict);

            // Capture once before any await. Never reread a caller-owned list or
            // object when constructing the projection, digest or signed body.
            encoded = WorkspaceContinuationTransport.Encode(continuation, MaximumContinuationBytes);
            if (!WorkspaceContinuationTransport.TryDecodeCandidate(encoded, MaximumContinuationBytes, out var captured)
                || captured.Snapshot.OwnerId != originalOwner.Owner.NormalizedValue)
                return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable);
            using JsonDocument envelope = JsonDocument.Parse(encoded, new JsonDocumentOptions { MaxDepth = 128 });
            WorkspaceDocumentSnapshot workspace = captured.Snapshot.Workspace;
            if (ruleEnvironment is not null && (!ruleEnvironment.IsValid(originalOwner.Owner.NormalizedValue, workspace.Id.Value, captured.SnapshotDigest)
                || ruleEnvironment.Binding.ContentRevision != workspace.ContentRevision || ruleEnvironment.Binding.SavedRevision != workspace.SavedRevision))
                return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable);
            // Compression only expands the full-envelope budget. Hub's public
            // payload limit is independent; larger characters use the separate
            // private rule-environment pointer lane, which has an empty payload.
            if (workspace.Document.Content.Length > MaximumContinuationBytes || workspace.LastUpdatedUtc == default)
                return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable);

            StoredGrant grant = await ReadContinuationGrantAsync(expected, cancellationToken);
            JsonElement request = CaptureContinuationRequest(new
            {
                installationId = grant.InstallationId,
                workspaceId = workspace.Id.Value,
                rulesetId = workspace.Document.RulesetId,
                format = workspace.Document.Format.ToString(),
                schemaVersion = workspace.Document.SchemaVersion,
                payloadKind = workspace.Document.PayloadKind,
                payload = workspace.Document.Content,
                updatedAtUtc = workspace.LastUpdatedUtc,
                originInstallationId = grant.InstallationId,
                // Display summaries are not continuation authority. No XML/rule
                // projection is reconstructed in this transport-only adapter.
                name = (string?)null, alias = (string?)null, metatype = (string?)null,
                buildMethod = (string?)null, createdVersion = (string?)null, appVersion = (string?)null,
                karma = 0m, nuyen = 0m, created = false,
                expectedRemoteRevision,
                expectedServerToken,
                workspaceSnapshot = (JsonElement?)null,
                workspaceSnapshotDigest = (string?)null,
                workspaceContinuation = envelope.RootElement,
                workspaceContinuationDigest = captured.SnapshotDigest,
                ruleEnvironment
            });
            if (originalOperation is { } operation)
            {
                if (_ruleEnvironmentJournal is null) return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable);
                using var writer = _ruleEnvironmentJournal.Enter();
                var original = _ruleEnvironmentJournal.CaptureOriginalPublication(originalOwner, workspace.Id, operation,
                    AndroidRuleEnvironmentTransferJournal.RoamingSnapshot.From(captured, ruleEnvironment),
                    expectedRemoteRevision, expectedServerToken, request.GetRawText());
                return await SendOriginalPublicationAsync(originalOwner, expected, grant, original, recover: false, cancellationToken);
            }
            using HttpResponseMessage response = await PostWorkspaceTransferAsync(expected, grant,
                "/api/v2/install-linking/continuation/workspaces/upsert", request, cancellationToken,
                () => proofReleased = true);
            knownRejected = (int)response.StatusCode is >= 400 and < 500;
            RequireContinuationOwnerCurrent(expected);
            // Deliberately do not use SendLinkedAsync: 409 is a data CAS conflict,
            // not account revocation, and must never clear or rotate credentials.
            if (response.StatusCode == HttpStatusCode.Conflict || (int)response.StatusCode == 428)
                return new(AndroidWorkspaceContinuationWriteOutcome.Conflict);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new(AndroidWorkspaceContinuationWriteOutcome.Unauthorized);
            if (!response.IsSuccessStatusCode)
                return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable,
                    UnknownRemoteOutcome: !knownRejected);

            JsonElement body = await _httpTransport.ReadJsonAsync<JsonElement>(response, cancellationToken);
            RequireContinuationOwnerCurrent(expected);
            RejectContinuationWireDuplicates(body);
            AndroidWorkspaceContinuationItem stored = ReadContinuationRow(body.GetProperty("snapshot"),
                originalOwner.Owner.NormalizedValue);
            if ((ruleEnvironment is null
                    ? stored.Continuation?.SnapshotDigest != captured.SnapshotDigest || stored.RuleEnvironment is not null
                    : stored.RuleEnvironment != ruleEnvironment)
                || stored.Character.WorkspaceId != workspace.Id.Value)
                throw new JsonException();
            AndroidWorkspaceContinuationWriteOutcome outcome;
            if (stored.RemoteRevision == expectedRemoteRevision && stored.ServerToken == expectedServerToken)
                outcome = AndroidWorkspaceContinuationWriteOutcome.AlreadyCurrent;
            else if (stored.RemoteRevision == expectedRemoteRevision + 1 && stored.ServerToken != expectedServerToken)
                outcome = AndroidWorkspaceContinuationWriteOutcome.Applied;
            else
                throw new JsonException();
            RequireContinuationOwnerCurrent(expected);
            return new(outcome, stored.RemoteRevision, stored.ServerToken);
        }
        catch (UnauthorizedAccessException)
        {
            return new(AndroidWorkspaceContinuationWriteOutcome.Unauthorized,
                UnknownRemoteOutcome: proofReleased && !knownRejected);
        }
        catch (Exception error) when (IsContinuationDataError(error) || error is HttpRequestException
            or IOException or OperationCanceledException or CryptographicException)
        {
            // Signing/dispatch may already have happened. This result is not a
            // retry grant; the caller must list and review before a new mutation.
            return new(expected is not null && !ReferenceEquals(OwnerAuthority.Capture(), expected)
                    ? AndroidWorkspaceContinuationWriteOutcome.Unauthorized
                    : AndroidWorkspaceContinuationWriteOutcome.Unavailable,
                UnknownRemoteOutcome: proofReleased && !knownRejected);
        }
        finally { if (encoded is not null) CryptographicOperations.ZeroMemory(encoded); }
    }

    public Task<AndroidWorkspaceContinuationWriteResult> PublishOriginalContinuationAsync(OwnerContextStamp owner,
        Guid operationId, WorkspaceContinuationExport continuation, WorkspaceRuleEnvironmentTransfer? transfer,
        ReadOnlyMemory<byte> bytes, long expectedRemoteRevision, string? expectedServerToken, CancellationToken ct = default)
        => PublishOriginalContinuationAsync(owner, operationId, continuation, transfer, bytes,
            expectedRemoteRevision, expectedServerToken, ct, null);

    public async Task<AndroidWorkspaceContinuationWriteResult> PublishOriginalContinuationAsync(OwnerContextStamp owner,
        Guid operationId, WorkspaceContinuationExport continuation, WorkspaceRuleEnvironmentTransfer? transfer,
        ReadOnlyMemory<byte> bytes, long expectedRemoteRevision, string? expectedServerToken, CancellationToken ct,
        IProgress<AndroidRuleEnvironmentUploadProgress>? progress)
    {
        try
        {
            RequireContinuationOwner(owner);
            if (operationId == Guid.Empty) return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable);
            // Newly admitted roaming operations consume their durable preparation,
            // never today's caller-owned export. Older direct transport callers retain
            // their existing initial-publication path, but cannot resume missing wire.
            if (_ruleEnvironmentJournal?.ReadRoamingWrite(owner, continuation.Snapshot.Workspace.Id) is { PreparationVersion: 1 } pending)
            {
                if (pending.OperationId != operationId || pending.Submitted != AndroidRuleEnvironmentTransferJournal.RoamingSnapshot.From(continuation, transfer)
                    || (pending.Expected?.Revision ?? 0) != expectedRemoteRevision || pending.Expected?.Token != expectedServerToken)
                    return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable);
                return await RecoverOriginalContinuationAsync(owner, continuation.Snapshot.Workspace.Id, operationId, ct, progress);
            }
            if (transfer is null)
                ReportRuleEnvironmentUploadProgress(RequireContinuationOwner(owner), ct, progress,
                    new(AndroidRuleEnvironmentUploadPhase.PublishingRunner, 0, 0));
            return transfer is null
                ? await PublishContinuationAsync(owner, continuation, expectedRemoteRevision, expectedServerToken, ct, originalOperation: operationId)
                : await UpsertRuleEnvironmentCoreAsync(owner, continuation, transfer, bytes, expectedRemoteRevision, expectedServerToken, ct, operationId, progress);
        }
        catch (UnauthorizedAccessException) { return new(AndroidWorkspaceContinuationWriteOutcome.Unauthorized, UnknownRemoteOutcome: true); }
        catch (Exception error) when (error is not OutOfMemoryException)
        { return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable, UnknownRemoteOutcome: true); }
    }

    public Task<AndroidWorkspaceContinuationWriteResult> RecoverOriginalContinuationAsync(OwnerContextStamp owner,
        CharacterWorkspaceId workspaceId, Guid operationId, CancellationToken ct = default)
        => RecoverOriginalContinuationAsync(owner, workspaceId, operationId, ct, null);

    public async Task<AndroidWorkspaceContinuationWriteResult> RecoverOriginalContinuationAsync(OwnerContextStamp owner,
        CharacterWorkspaceId workspaceId, Guid operationId, CancellationToken ct,
        IProgress<AndroidRuleEnvironmentUploadProgress>? progress)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(WorkspaceTransferHttpRetry.TransferBudget);
        ct = deadline.Token;
        bool unknownPublication = true;
        try
        {
            var expected = RequireContinuationOwner(owner);
            if (_ruleEnvironmentJournal is null) return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable, UnknownRemoteOutcome: true);
            using var writer = _ruleEnvironmentJournal.Enter();
            var original = _ruleEnvironmentJournal.ReadOriginalPublication(owner, workspaceId, operationId);
            bool dispatched = _ruleEnvironmentJournal.OriginalWasDispatched(owner, operationId);
            if (dispatched)
            {
                if (original is null) return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable, UnknownRemoteOutcome: true);
                var currentGrant = await ReadContinuationGrantAsync(expected, ct);
                return await SendOriginalPublicationAsync(owner, expected, currentGrant, original, recover: true, ct);
            }
            var intent = _ruleEnvironmentJournal.ReadPreparation(owner, workspaceId, operationId);
            if (intent is null) return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable, UnknownRemoteOutcome: true);
            unknownPublication = false; // Explicit preparation plus no durable publication dispatch.
            var grant = await ReadContinuationGrantAsync(expected, ct);
            // Retained original JSON stays immutable, including after a grant/
            // installation rotation. New wire is captured only after authorization.
            WorkspaceOriginPublicationProof? originProof = null;
            AndroidRuleEnvironmentTransferJournal.PendingUpload? upload = null;
            if (intent.Submitted.Environment is { } transfer)
            {
                upload = _ruleEnvironmentJournal.Uploads(owner.Owner.NormalizedValue).Single(p => p.Identity.Transfer == transfer);
                if (upload.Identity.Operation != intent.TransferOperationId || upload.Publication is not null)
                    throw InvalidEnvironment();
                // A pointer marker with no original dispatch is allowed only for
                // this explicit stage and exact CAS: a crash can separate the two
                // local markers, but HTTP starts only after OriginalWasDispatched.
                if (upload.WasDispatched("pointer") && (!upload.HasExactPointerDispatch()
                    || upload.PointerCas != new AndroidRuleEnvironmentTransferJournal.PointerExpectation(intent.ExpectedRevision, intent.ExpectedToken)))
                    throw InvalidEnvironment();
                var roster = await ListContinuationsAsync(owner, ct);
                try { await MaintainRuleEnvironmentTransfersAsync(owner, expected, grant, roster, ct); }
                catch (Exception error) when (error is not OutOfMemoryException) { /* Retain unrelated uncertain custody. */ }
                RequireContinuationOwnerCurrent(expected); ct.ThrowIfCancellationRequested();
                byte[] archive = upload.ReadOriginal();
                try
                {
                    originProof = await PrepareAuthorizedRuleEnvironmentUploadAsync(owner, operationId,
                        expected, grant, upload, archive, original, ct, progress);
                }
                finally { CryptographicOperations.ZeroMemory(archive); }
                RequireContinuationOwnerCurrent(expected); ct.ThrowIfCancellationRequested();
            }
            if (original is null)
            {
                var projection = JsonNode.Parse(intent.ProjectionJson)!.AsObject();
                projection["installationId"] = grant.InstallationId;
                projection["originInstallationId"] = grant.InstallationId;
                if (originProof is not null)
                    projection["originPublication"] = JsonSerializer.SerializeToNode(originProof, WorkspaceOriginProtocol.Json);
                var request = CaptureContinuationRequest(projection);
                original = _ruleEnvironmentJournal.CaptureOriginalPublication(owner, workspaceId, operationId,
                    intent.Submitted, intent.ExpectedRevision, intent.ExpectedToken, request.GetRawText());
            }
            if (progress is not null)
                ReportRuleEnvironmentUploadProgress(expected, ct, progress,
                    new(AndroidRuleEnvironmentUploadPhase.PublishingRunner, upload?.NextChunk ?? 0, upload?.Identity.Transfer.ChunkCount ?? 0));
            if (upload is not null && !upload.WasDispatched("pointer"))
                upload.MarkPointerDispatch(intent.ExpectedRevision, intent.ExpectedToken);
            unknownPublication = true; // Send durably fences publication before releasing HTTP.
            var result = await SendOriginalPublicationAsync(owner, expected, grant, original, recover: false, ct, prepared: true);
            if (upload is not null && result.OriginalOperationId == operationId
                && result.RemoteRevision is { } revision && result.ServerToken is { } token)
                upload.ConfirmPublication(revision, token, responseConfirmed: true);
            return result;
        }
        catch (UnauthorizedAccessException) { return new(AndroidWorkspaceContinuationWriteOutcome.Unauthorized, UnknownRemoteOutcome: unknownPublication); }
        catch (Exception error) when (error is not OutOfMemoryException)
        { return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable, UnknownRemoteOutcome: unknownPublication); }
    }

    // Exact raw original embedding is necessary: JsonElement serialization normalizes
    // whitespace/escaping. The existing HTTP transport still applies its credential
    // guard, signature, trusted origin, bounded response and redirect policy.
    internal sealed record OriginalPublicationEnvelope(string InstallationId, Guid OperationId, string Original, WorkspaceOriginPublicationProof? OriginAuthorization = null)
    {
        internal byte[] Encode()
        {
            using var buffer = new ContinuationWriteBuffer(MaximumContinuationRequestBytes);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("installationId", InstallationId);
                writer.WriteString("operationId", OperationId);
                writer.WritePropertyName("original");
                writer.WriteRawValue(Original, skipInputValidation: false);
                if (OriginAuthorization is not null)
                {
                    writer.WritePropertyName("originAuthorization");
                    JsonSerializer.Serialize(writer, OriginAuthorization, WorkspaceOriginProtocol.Json);
                }
                writer.WriteEndObject();
            }
            return buffer.ToArray();
        }
    }

    // Caller holds the existing private journal writer lease. Dispatched originals
    // use only receipt lookup; preparation never changes this retained wire.
    private async Task<AndroidWorkspaceContinuationWriteResult> SendOriginalPublicationAsync(OwnerContextStamp owner,
        AndroidAccountOwnerState expected, StoredGrant grant, AndroidRuleEnvironmentTransferJournal.OriginalPublication original,
        bool recover, CancellationToken ct, bool prepared = false)
    {
        bool unknownPublication = true;
        try
        {
            RequireContinuationOwnerCurrent(expected); ct.ThrowIfCancellationRequested();
            if (_ruleEnvironmentJournal!.ReadOriginalPublication(owner, new(original.Workspace), original.OperationId) != original)
                throw new JsonException();
            WorkspaceOriginPublicationProof? recoveryAuthority = null;
            if (recover && original.Submitted.Environment is { } originalTransfer)
            {
                var store = _originStore?.Invoke() ?? throw InvalidEnvironment();
                var owners = _originOwners?.Invoke() ?? throw InvalidEnvironment();
                var verified = await AuthorizeWorkspaceOriginHistoryAsync(store, owners, owner, Guid.NewGuid(), "", ct);
                recoveryAuthority = store.WorkspaceOriginTrust.CreatePublicationProof(owners, owner, verified,
                    original.OperationId, originalTransfer, "");
                RequireContinuationOwnerCurrent(expected);
            }
            var envelope = new OriginalPublicationEnvelope(grant.InstallationId, original.OperationId, original.Json, recoveryAuthority);
            // Validate bounds before leaving a dispatch fence. The HTTP transport encodes
            // the same immutable strings, and signs those exact final bytes.
            byte[] bounded = envelope.Encode(); CryptographicOperations.ZeroMemory(bounded);
            Action? beforeProofRelease = null;
            if (!recover)
            {
                if (_ruleEnvironmentJournal.OriginalWasDispatched(owner, original.OperationId))
                    return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable, UnknownRemoteOutcome: true);
                if (prepared)
                {
                    // A cancelled hardware signature cannot reach HTTP. Keep the exact
                    // preparation resumable until the signed request can leave the phone.
                    unknownPublication = false;
                    beforeProofRelease = () =>
                    {
                        unknownPublication = true;
                        _ruleEnvironmentJournal.MarkOriginalDispatch(owner, original);
                    };
                }
                else _ruleEnvironmentJournal.MarkOriginalDispatch(owner, original);
            }
            using var response = await PostWorkspaceTransferAsync(expected, grant,
                "/api/v2/install-linking/continuation/workspaces/publications/" + (recover ? "recover" : "publish"),
                envelope, ct, releaseProof: beforeProofRelease);
            RequireContinuationOwnerCurrent(expected);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new(AndroidWorkspaceContinuationWriteOutcome.Unauthorized, UnknownRemoteOutcome: true);
            // A bare 404/409/400/503 is not a receipt, including on an older server.
            var body = await _httpTransport.ReadJsonAsync<JsonElement>(response, ct);
            RequireContinuationOwnerCurrent(expected); RejectContinuationWireDuplicates(body);
            if (body.GetProperty("operationId").GetGuid() != original.OperationId
                || ContinuationString(body, "workspaceId") != original.Workspace
                || ContinuationString(body, "originalRequestDigest") != original.Digest) throw new JsonException();
            string requestDigest = ContinuationString(body, "requestDigest");
            if (!IsContinuationToken(requestDigest)) throw new JsonException();
            string status = ContinuationString(body, "status");
            long? revision = ContinuationOptional(body, "originalRemoteRevision")?.GetInt64();
            string? token = ContinuationOptional(body, "originalServerToken")?.GetString();
            int? rejected = ContinuationOptional(body, "rejectionStatusCode")?.GetInt32();
            var receipt = new AndroidRuleEnvironmentTransferJournal.OriginalPublicationOutcome(requestDigest, status, revision, token, rejected);
            var retained = _ruleEnvironmentJournal.ReadOriginalOutcome(owner, original);
            if (retained is not null && retained != receipt) throw new JsonException();
            if (status == "committed")
            {
                bool unchanged = revision == original.ExpectedRevision && token == original.ExpectedToken;
                if (response.StatusCode != HttpStatusCode.OK || rejected is not null || revision is not > 0 || !IsContinuationToken(token)
                    || !(unchanged || revision == original.ExpectedRevision + 1 && token != original.ExpectedToken)) throw new JsonException();
                _ruleEnvironmentJournal.PinOriginalRequestDigest(owner, original, requestDigest);
                _ruleEnvironmentJournal.RecordOriginalOutcome(owner, original, receipt);
                return new(unchanged ? AndroidWorkspaceContinuationWriteOutcome.AlreadyCurrent : AndroidWorkspaceContinuationWriteOutcome.Applied,
                    revision, token, OriginalOperationId: original.OperationId);
            }
            if (revision is not null || token is not null) throw new JsonException();
            if (status == "unresolved" && rejected is null && (response.StatusCode == HttpStatusCode.OK || !recover && (int)response.StatusCode == 503))
            {
                _ruleEnvironmentJournal.PinOriginalRequestDigest(owner, original, requestDigest);
                return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable, UnknownRemoteOutcome: true);
            }
            if (!(status == "conflicted" && rejected == 409 || status == "not_committed" && rejected is 400 or 428 or 507)
                || (recover ? response.StatusCode != HttpStatusCode.OK : (int)response.StatusCode != rejected)) throw new JsonException();
            _ruleEnvironmentJournal.PinOriginalRequestDigest(owner, original, requestDigest);
            _ruleEnvironmentJournal.RecordOriginalOutcome(owner, original, receipt);
            return new(status == "conflicted" ? AndroidWorkspaceContinuationWriteOutcome.Conflict : AndroidWorkspaceContinuationWriteOutcome.Unavailable,
                OriginalOperationId: original.OperationId, DefinitivePublicationRefusal: true);
        }
        catch (UnauthorizedAccessException) { return new(AndroidWorkspaceContinuationWriteOutcome.Unauthorized, UnknownRemoteOutcome: unknownPublication); }
        catch (Exception error) when (error is not OutOfMemoryException)
        { return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable, UnknownRemoteOutcome: unknownPublication); }
    }

    private AndroidAccountOwnerState RequireContinuationOwner(OwnerContextStamp stamp)
    {
        AndroidAccountOwnerState? current = OwnerAuthority.Capture();
        if (!stamp.IsValid || current is null || current.DeviceLocal
            || !AndroidAccountOwnerKey.TryCreate(current.SubjectId, out string ownerKey)
            || stamp != new OwnerContextStamp(new OwnerScope(ownerKey), current.Issuer, current.Revision))
            throw new UnauthorizedAccessException("The original linked account owner is no longer current.");
        return current;
    }

    private void RequireContinuationOwnerCurrent(AndroidAccountOwnerState expected)
    {
        if (!ReferenceEquals(OwnerAuthority.Capture(), expected))
            throw new UnauthorizedAccessException("The original linked account owner is no longer current.");
    }

    private async Task<StoredGrant> ReadContinuationGrantAsync(AndroidAccountOwnerState expected,
        CancellationToken cancellationToken)
    {
        RequireContinuationOwnerCurrent(expected);
        // ReadStoredGrantAsync owns the asynchronous credential writer gate.
        // Never retain the synchronous, non-reentrant Core owner lease here.
        StoredGrant? grant = await ReadStoredGrantAsync(cancellationToken);
        RequireContinuationOwnerCurrent(expected);
        if (grant is null || grant.InstallationId != expected.InstallationId
            || grant.GrantId != expected.GrantId || grant.SubjectId != expected.SubjectId)
            throw new UnauthorizedAccessException("The original linked account credentials are unavailable.");
        cancellationToken.ThrowIfCancellationRequested();
        return grant;
    }

    // Only the ordinary Hub's continuation/origin endpoints use this policy.
    // Every retry gets fresh request proof and owner checks, while its operation
    // and immutable payload stay fixed. Rule mutations fence each admitted attempt.
    private Task<HttpResponseMessage> PostWorkspaceTransferAsync(AndroidAccountOwnerState expected,
        StoredGrant grant, string path, object payload, CancellationToken ct, Action? releaseProof = null,
        Action<TimeSpan>? rejectedBeforeAdmission = null)
    {
        if (rejectedBeforeAdmission is not null && path is not
            ("/api/v2/install-linking/continuation/environments/chunk/put" or
             "/api/v2/install-linking/continuation/environments/chunks/put" or
             "/api/v2/install-linking/continuation/environments/seal"))
            throw new InvalidOperationException("Rate-limit recovery requires an exact rule mutation route.");
        bool released = false;
        return WorkspaceTransferHttpRetry.SendAsync(token =>
        {
            RequireContinuationOwnerCurrent(expected);
            token.ThrowIfCancellationRequested();
            return _httpTransport.PostJsonAsync(path, payload,
                CreateContinuationAuthority(expected, grant, () =>
                {
                    if (released) return;
                    releaseProof?.Invoke();
                    released = true;
                }), token);
        }, ct, waiting: null, timeProvider: null, rejectedBeforeAdmission: rejectedBeforeAdmission is null ? null : delay =>
        {
            RequireContinuationOwnerCurrent(expected);
            if (!released) throw new InvalidOperationException("Rule mutation was not dispatched.");
            rejectedBeforeAdmission(delay);
            released = false; // The next send must durably fence a new attempt.
        });
    }

    private AndroidAccountLinkRequestAuthority CreateContinuationAuthority(AndroidAccountOwnerState expected,
        StoredGrant grant, Action releaseProof)
        => new(grant.InstallationId, grant.GrantId, grant.AccessToken,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(), async (canonical, token) =>
            {
                RequireContinuationOwnerCurrent(expected);
                byte[] signature = await _keyAuthority.SignAsync(grant.Identity, canonical, token);
                try
                {
                    RequireContinuationOwnerCurrent(expected);
                    token.ThrowIfCancellationRequested();
                    releaseProof();
                    return signature;
                }
                catch
                {
                    CryptographicOperations.ZeroMemory(signature);
                    throw;
                }
            })
        {
            ObserveStarterLanguages = StarterLanguageObserver(expected, grant)
        };

    private static AndroidWorkspaceContinuationItem ReadContinuationRow(JsonElement row, string ownerId)
    {
        string id = ContinuationString(row, "workspaceId");
        string ruleset = ContinuationString(row, "rulesetId");
        string format = ContinuationString(row, "format");
        string payload = ContinuationString(row, "payload");
        DateTimeOffset updated = row.GetProperty("updatedAtUtc").GetDateTimeOffset();
        if (id.Length is 0 or > 128 || ruleset.Length is 0 or > 64 || format.Length is 0 or > 32
            || payload.Length > MaximumContinuationBytes || updated == default)
            throw new JsonException();
        JsonElement summary = row.TryGetProperty("summary", out var summaryValue) ? summaryValue : default;
        AndroidOnlineCharacter character = new(id, ruleset, format, payload, updated,
            ContinuationSummary(summary, "name"), ContinuationSummary(summary, "alias"),
            ContinuationSummary(summary, "metatype"));
        if (ContinuationOptional(row, "ruleEnvironment") is { } privateEnvironment)
        {
            var transfer = privateEnvironment.Deserialize<WorkspaceRuleEnvironmentTransfer>(ContinuationWireOptions);
            if (payload.Length != 0 || ContinuationOptional(row, "workspaceContinuation") is not null
                || ContinuationOptional(row, "workspaceSnapshot") is not null
                || privateEnvironment.GetRawText().Length > 4096 || transfer?.Binding is null
                || !transfer.IsValid(ownerId, id, transfer.Binding.ContinuationDigest)) throw new JsonException();
            long remoteRevision = row.GetProperty("remoteRevision").GetInt64();
            string token = ContinuationString(row, "serverToken");
            if (remoteRevision <= 0 || !IsContinuationToken(token)) throw new JsonException();
            // Bind the advertised pointer to the same digest/revision as the archive.
            // Never accept a row that silently substituted scalar-only source metadata.
            var sourceSnapshot = new WorkspaceRoamingRuleEnvironmentSnapshot(id, ruleset, format,
                row.GetProperty("schemaVersion").GetInt32(), ContinuationString(row, "payloadKind"),
                payload, updated, ContinuationString(row, "workspaceContinuationDigest"), transfer);
            if (!sourceSnapshot.IsValid(ownerId)) throw new JsonException();
            // Archive rows deliberately have no ordinary restore candidate. No ambient fallback.
            return new(character, null, remoteRevision, token, RuleEnvironment: transfer);
        }
        JsonElement? full = ContinuationOptional(row, "workspaceContinuation");
        JsonElement? digest = ContinuationOptional(row, "workspaceContinuationDigest");
        if (full is null && digest is null)
            return new(character, null, null, null, ContinuationUnavailable);
        if (full is not { ValueKind: JsonValueKind.Object } envelope || digest is null)
            throw new JsonException();
        string raw = envelope.GetRawText();
        long combinedBytes = ContinuationUtf8.GetByteCount(raw) + (long)ContinuationUtf8.GetByteCount(payload);
        if (ContinuationOptional(row, "workspaceSnapshot") is { } legacy)
            combinedBytes += ContinuationUtf8.GetByteCount(legacy.GetRawText());
        if (ContinuationUtf8.GetByteCount(raw) > MaximumContinuationBytes
            || combinedBytes > MaximumContinuationRequestBytes)
            throw new JsonException();
        byte[] wire = ContinuationUtf8.GetBytes(raw);
        WorkspaceContinuationExport candidate;
        try
        {
            if (!WorkspaceContinuationTransport.TryDecodeCandidate(wire, MaximumContinuationBytes, out var decoded)
                || decoded.Snapshot.OwnerId != ownerId || decoded.SnapshotDigest != digest.Value.GetString())
                throw new JsonException();
            candidate = decoded;
        }
        finally { CryptographicOperations.ZeroMemory(wire); }
        WorkspaceDocumentSnapshot workspace = candidate.Snapshot.Workspace;
        if (workspace.Id.Value != id || workspace.Document.RulesetId != ruleset
            || !Enum.TryParse(format, out WorkspaceDocumentFormat parsedFormat) || workspace.Document.Format != parsedFormat
            || workspace.Document.SchemaVersion != row.GetProperty("schemaVersion").GetInt32()
            || workspace.Document.PayloadKind != ContinuationString(row, "payloadKind")
            || workspace.Document.Content != payload || !workspace.LastUpdatedUtc.EqualsExact(updated))
            throw new JsonException();
        long revision = row.GetProperty("remoteRevision").GetInt64();
        string serverToken = ContinuationString(row, "serverToken");
        if (revision <= 0 || !IsContinuationToken(serverToken)) throw new JsonException();
        ValidateContinuationLegacyProjection(row, workspace);
        return new(character, candidate, revision, serverToken);
    }

    private static void ValidateContinuationLegacyProjection(JsonElement row, WorkspaceDocumentSnapshot workspace)
    {
        JsonElement? projection = ContinuationOptional(row, "workspaceSnapshot");
        JsonElement? digest = ContinuationOptional(row, "workspaceSnapshotDigest");
        if (projection is null && digest is null) return;
        // Compare Core's actual state, including both revisions and all auxiliary
        // history. This compatibility projection is never decoded into shadow DTOs.
        if (projection is null || digest is null
            || ContinuationUtf8.GetByteCount(projection.Value.GetRawText()) > MaximumContinuationBytes
            || !JsonElement.DeepEquals(JsonSerializer.SerializeToElement(workspace, ContinuationProjectionOptions), projection.Value)
            || digest.Value.GetString() != ComputeContinuationLegacyProjectionDigest(projection.Value))
            throw new JsonException();
    }

    private static string ComputeContinuationLegacyProjectionDigest(JsonElement projection)
    {
        // Existing Hub public-projection transport identity, not a rule validator.
        using ContinuationWriteBuffer buffer = new(MaximumContinuationBytes);
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("contract", "canonical-core-workspace-snapshot-json-sha256-v1");
            writer.WritePropertyName("snapshot");
            WriteContinuationCanonicalProjection(projection, writer);
            writer.WriteEndObject();
        }
        return Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
    }

    private static void WriteContinuationCanonicalProjection(JsonElement value, Utf8JsonWriter writer)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                writer.WritePropertyName(property.Name);
                WriteContinuationCanonicalProjection(property.Value, writer);
            }
            writer.WriteEndObject();
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray();
            foreach (JsonElement item in value.EnumerateArray()) WriteContinuationCanonicalProjection(item, writer);
            writer.WriteEndArray();
        }
        else value.WriteTo(writer);
    }

    private static JsonElement CaptureContinuationRequest(object payload)
    {
        using ContinuationWriteBuffer buffer = new(MaximumContinuationRequestBytes);
        JsonSerializer.Serialize(buffer, payload, ContinuationWireOptions);
        buffer.Position = 0;
        using JsonDocument document = JsonDocument.Parse(buffer, new JsonDocumentOptions { MaxDepth = 64 });
        return document.RootElement.Clone();
    }

    private static void RejectContinuationWireDuplicates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            foreach (JsonProperty property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new JsonException();
                RejectContinuationWireDuplicates(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (JsonElement item in value.EnumerateArray()) RejectContinuationWireDuplicates(item);
    }

    private static string ContinuationString(JsonElement value, string name)
        => value.GetProperty(name).GetString() ?? throw new JsonException();

    private static JsonElement? ContinuationOptional(JsonElement value, string name)
        => value.TryGetProperty(name, out var property) && property.ValueKind != JsonValueKind.Null ? property : null;

    private static string ContinuationSummary(JsonElement summary, string name)
    {
        if (summary.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return string.Empty;
        string value = ContinuationOptional(summary, name)?.GetString() ?? string.Empty;
        return value.Length <= 256 ? value : throw new JsonException();
    }

    private static bool IsContinuationToken(string? value) => value is { Length: 64 }
        && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool IsContinuationDataError(Exception error) => error is JsonException
        or InvalidOperationException or ArgumentException or FormatException or OverflowException
        or KeyNotFoundException or NotSupportedException;

    private sealed class ContinuationWriteBuffer(int maximumBytes) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (Position + count > maximumBytes) throw new JsonException("Continuation exceeds its byte bound.");
            base.Write(buffer, offset, count);
        }
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (Position + buffer.Length > maximumBytes) throw new JsonException("Continuation exceeds its byte bound.");
            base.Write(buffer);
        }
    }
}
