using System.Net;
using Chummer.Presentation;
using System.Security.Cryptography;
using System.Text.Json;
using Chummer.Application.Owners;
using Chummer.Infrastructure.Workspaces;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Platform;

public sealed partial class AndroidAccountLinkService
{
    private AndroidRuleEnvironmentTransferJournal? _ruleEnvironmentJournal;
    private Func<FileWorkspaceStore>? _originStore;
    private Func<IOwnerContextLeaseAccessor>? _originOwners;
    internal void ConfigureRuleEnvironmentTransfers(string statePath, Func<FileWorkspaceStore>? store = null,
        Func<IOwnerContextLeaseAccessor>? owners = null)
    { _ruleEnvironmentJournal = new(statePath); _originStore = store; _originOwners = owners; }
    public Task<AndroidWorkspaceContinuationWriteResult> UpsertContinuationAsync(OwnerContextStamp owner,
        WorkspaceContinuationExport continuation, long expectedRemoteRevision, string? expectedServerToken, CancellationToken ct = default)
        => PublishContinuationAsync(owner, continuation, expectedRemoteRevision, expectedServerToken, ct);

    public Task<AndroidWorkspaceContinuationWriteResult> UpsertRuleEnvironmentAsync(OwnerContextStamp owner,
        WorkspaceContinuationExport continuation, WorkspaceRuleEnvironmentTransfer transfer, ReadOnlyMemory<byte> bytes,
        long expectedRemoteRevision, string? expectedServerToken, CancellationToken ct = default)
        => UpsertRuleEnvironmentCoreAsync(owner, continuation, transfer, bytes, expectedRemoteRevision, expectedServerToken, ct);

    private async Task<AndroidWorkspaceContinuationWriteResult> UpsertRuleEnvironmentCoreAsync(OwnerContextStamp owner,
        WorkspaceContinuationExport continuation, WorkspaceRuleEnvironmentTransfer transfer, ReadOnlyMemory<byte> bytes,
        long expectedRemoteRevision, string? expectedServerToken, CancellationToken ct, Guid? originalOperation = null,
        IProgress<AndroidRuleEnvironmentUploadProgress>? progress = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(WorkspaceTransferHttpRetry.TransferBudget);
        ct = deadline.Token;
        var workspace = continuation.Snapshot.Workspace;
        if (!transfer.IsValid(owner.Owner.NormalizedValue, workspace.Id.Value, continuation.SnapshotDigest)
            || transfer.Binding.ContentRevision != workspace.ContentRevision || transfer.Binding.SavedRevision != workspace.SavedRevision
            || !transfer.MatchesBytes(bytes.Span) || _ruleEnvironmentJournal is null
            || expectedRemoteRevision < 0 || expectedRemoteRevision == long.MaxValue
            || expectedRemoteRevision > 0 && !IsContinuationToken(expectedServerToken))
            return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable);
        // Validates the complete character digest and both revisions before any
        // journal mutation or HTTP dispatch; transfer metadata alone is insufficient.
        WorkspaceRoamingRuleEnvironmentSnapshot sourceSnapshot;
        try { sourceSnapshot = WorkspaceRoamingRuleEnvironmentSnapshot.From(continuation, transfer); }
        catch (InvalidDataException) { return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable); }
        byte[] captured = bytes.ToArray();
        bool pointerDispatched = false;
        try
        {
            var expected = RequireContinuationOwner(owner);
            using var writer = _ruleEnvironmentJournal.Enter();
            var grant = await ReadContinuationGrantAsync(expected, ct);
            var roster = await ListContinuationsAsync(owner, ct);
            try { await MaintainRuleEnvironmentTransfersAsync(owner, expected, grant, roster, ct); }
            catch (Exception error) when (error is not OutOfMemoryException)
            { /* A remote pin or uncertain retirement retains old custody; it does not consume a new transfer's grant. */ }
            RequireContinuationOwnerCurrent(expected); ct.ThrowIfCancellationRequested();
            var pending = _ruleEnvironmentJournal.Capture(transfer, captured);
            pointerDispatched = pending.WasDispatched("pointer");
            var current = roster.SingleOrDefault(r => r.Character.WorkspaceId == workspace.Id.Value);
            // Stable exact readback reconciles a lost pointer response. Never re-dispatch it.
            if (originalOperation is null && current?.RuleEnvironment == transfer)
            {
                pending.ConfirmPublication(current.RemoteRevision!.Value, current.ServerToken!);
                RequireContinuationOwnerCurrent(expected);
                return new(AndroidWorkspaceContinuationWriteOutcome.AlreadyCurrent, current.RemoteRevision, current.ServerToken);
            }
            if (pending.WasDispatched("pointer") || pending.Publication is not null)
                return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable, UnknownRemoteOutcome: pending.Publication is null);
            Guid publicationOperation = originalOperation ?? pending.Identity.Operation;
            var retained = _ruleEnvironmentJournal.ReadOriginalPublication(owner, workspace.Id, publicationOperation);
            if (_ruleEnvironmentJournal.OriginalWasDispatched(owner, publicationOperation))
                return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable, UnknownRemoteOutcome: true);
            if (retained is not null && (retained.ExpectedRevision != expectedRemoteRevision
                || retained.ExpectedToken != expectedServerToken
                || retained.Submitted != AndroidRuleEnvironmentTransferJournal.RoamingSnapshot.From(continuation, transfer)))
                return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable);
            var originProof = await PrepareAuthorizedRuleEnvironmentUploadAsync(owner, publicationOperation,
                expected, grant, pending, captured, retained, ct, progress);
            // Pointer-only publication. The complete continuation remains in the original
            // closure (up to Core's bounds); it never traverses the ordinary 512 KiB envelope.
            var request = CaptureContinuationRequest(new
            {
                installationId = grant.InstallationId, workspaceId = sourceSnapshot.WorkspaceId,
                rulesetId = sourceSnapshot.RulesetId, format = sourceSnapshot.Format,
                schemaVersion = sourceSnapshot.SchemaVersion, payloadKind = sourceSnapshot.PayloadKind,
                payload = sourceSnapshot.Payload, updatedAtUtc = sourceSnapshot.UpdatedAtUtc, originInstallationId = grant.InstallationId,
                expectedRemoteRevision, expectedServerToken, workspaceSnapshot = (JsonElement?)null,
                workspaceSnapshotDigest = (string?)null, workspaceContinuation = (JsonElement?)null,
                workspaceContinuationDigest = sourceSnapshot.WorkspaceContinuationDigest, ruleEnvironment = sourceSnapshot.RuleEnvironment,
                originPublication = originProof
            });
            var original = retained ?? _ruleEnvironmentJournal.CaptureOriginalPublication(owner, workspace.Id, publicationOperation,
                AndroidRuleEnvironmentTransferJournal.RoamingSnapshot.From(continuation, transfer),
                expectedRemoteRevision, expectedServerToken, request.GetRawText());
            if (progress is not null)
                ReportRuleEnvironmentUploadProgress(expected, ct, progress,
                    new(AndroidRuleEnvironmentUploadPhase.PublishingRunner, pending.NextChunk, transfer.ChunkCount));
            pending.MarkPointerDispatch(expectedRemoteRevision, expectedServerToken); pointerDispatched = true;
            var result = await SendOriginalPublicationAsync(owner, expected, grant, original, recover: false, ct);
            if (result.OriginalOperationId == publicationOperation && result.RemoteRevision is { } revision && result.ServerToken is { } token)
                pending.ConfirmPublication(revision, token, responseConfirmed: true);
            return result;
        }
        catch (UnauthorizedAccessException) { return new(AndroidWorkspaceContinuationWriteOutcome.Unauthorized, UnknownRemoteOutcome: pointerDispatched); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { return new(AndroidWorkspaceContinuationWriteOutcome.Unavailable, UnknownRemoteOutcome: pointerDispatched); }
        finally { CryptographicOperations.ZeroMemory(captured); }
    }
    // Caller holds the transfer lease. Positive custody readback advances known
    // steps; absent/failed readback never licenses replay of a dispatched mutation.
    private async Task<WorkspaceOriginPublicationProof> PrepareAuthorizedRuleEnvironmentUploadAsync(
        OwnerContextStamp owner, Guid operation, AndroidAccountOwnerState expected, StoredGrant grant,
        AndroidRuleEnvironmentTransferJournal.PendingUpload pending, byte[] captured,
        AndroidRuleEnvironmentTransferJournal.OriginalPublication? original, CancellationToken ct,
        IProgress<AndroidRuleEnvironmentUploadProgress>? progress = null)
    {
        var store = _originStore?.Invoke() ?? throw InvalidEnvironment();
        var owners = _originOwners?.Invoke() ?? throw InvalidEnvironment();
        var transfer = pending.Identity.Transfer;
        // Enrollment and the exact history must be authorized before releasing any
        // new source bytes, including when resuming known-unsent preparation.
        var admitted = await PrepareWorkspaceOriginPublicationAsync(store, owners, owner, operation, captured, transfer, ct);
        if (original is not null)
        {
            using var document = JsonDocument.Parse(original.Json);
            if (!document.RootElement.TryGetProperty("originPublication", out var proof)
                || proof.Deserialize<WorkspaceOriginPublicationProof>(WorkspaceOriginProtocol.Json)?.Claims != admitted.Claims)
                throw InvalidEnvironment(); // Never rewrite a captured original or migrate its installation/epoch.
        }
        RequireContinuationOwnerCurrent(expected); ct.ThrowIfCancellationRequested();
        await PrepareRuleEnvironmentUploadAsync(expected, grant, pending, captured, ct, progress);
        RequireContinuationOwnerCurrent(expected); ct.ThrowIfCancellationRequested();
        // Core snapshots expire after 120 seconds; publication claims do not carry
        // that expiry. Refresh after a slow upload, preserving operation and epochs.
        // The API still checks live publisher authority at its atomic publication.
        var current = await PrepareWorkspaceOriginPublicationAsync(store, owners, owner, operation, captured, transfer, ct);
        RequireContinuationOwnerCurrent(expected); ct.ThrowIfCancellationRequested();
        if (current.Claims != admitted.Claims) throw InvalidEnvironment();
        return current;
    }

    private async Task PrepareRuleEnvironmentUploadAsync(AndroidAccountOwnerState expected, StoredGrant grant,
        AndroidRuleEnvironmentTransferJournal.PendingUpload pending, byte[] captured, CancellationToken ct,
        IProgress<AndroidRuleEnvironmentUploadProgress>? progress = null)
    {
        var transfer = pending.Identity.Transfer;
        int next = pending.NextChunk; // Range-checked durable resume position, never a dispatch count.
        int reported = next;
        int stride = Math.Max(1, (transfer.ChunkCount + 99) / 100);
        ReportRuleEnvironmentUploadProgress(expected, ct, progress,
            new(AndroidRuleEnvironmentUploadPhase.Uploading, next, transfer.ChunkCount));
        // Probe the same authenticated v2 route. Missing/zero capability means
        // the original per-chunk protocol, never a speculative batch mutation.
        int maxWriteChunks = 0;
        if (next < transfer.ChunkCount)
        {
            var capabilities = await RuleEnvironmentRequestAsync(expected, grant, "seal",
                new { installationId = grant.InstallationId, transfer, index = next, inspectOnly = true }, ct);
            if (capabilities.TryGetProperty("maxWriteChunks", out var maximum))
            {
                if (!maximum.TryGetInt32(out int advertised) || advertised < 0) throw InvalidEnvironment();
                // 256 KiB raw keeps signed JSON below the existing v2 proof body
                // cap. Do not widen the authentication/transport request limits.
                maxWriteChunks = Math.Min(advertised, 16);
            }
        }
        for (int index = next; index < transfer.ChunkCount; index++)
        {
            ct.ThrowIfCancellationRequested();
            // Every constituent put AND seal retains its original durable fence.
            // An uncertain range is reconciled by the legacy exact-byte/read-only
            // path below. Missing custody never licenses replay or fallback.
            int count = 0;
            while (count < maxWriteChunks && count < transfer.ChunkCount - index
                && !pending.RequiresInspection(index + count, seal: false)
                && !pending.RequiresInspection(index + count, seal: true)) count++;
            if (count > 0)
            {
                int end = index + count;
                byte[] batch = captured.AsSpan(index * WorkspaceRuleEnvironmentTransfer.ChunkBytes,
                    (count - 1) * WorkspaceRuleEnvironmentTransfer.ChunkBytes + transfer.ChunkLength(end - 1)).ToArray();
                try
                {
                    for (int part = index; part < end; part++)
                    {
                        await WaitForRuleEnvironmentAdmissionAsync(expected, pending, part, seal: false, ct);
                        await WaitForRuleEnvironmentAdmissionAsync(expected, pending, part, seal: true, ct);
                        pending.PrepareMutation(part, seal: false);
                        pending.PrepareMutation(part, seal: true);
                    }
                    var written = await RuleEnvironmentRequestAsync(expected, grant, "chunks/put",
                        new { installationId = grant.InstallationId, transfer, index, count, bytes = batch }, ct,
                        () =>
                        {
                            for (int part = index; part < end; part++)
                            {
                                pending.MarkPreparedDispatch(part, seal: false);
                                pending.MarkPreparedDispatch(part, seal: true);
                            }
                        }, delay =>
                        {
                            for (int part = index; part < end; part++)
                            {
                                pending.RecordRateLimitRejection(part, seal: false, delay);
                                pending.RecordRateLimitRejection(part, seal: true, delay);
                            }
                        });
                    if (!written.GetProperty("stored").GetBoolean()
                        || !written.GetProperty("completedStep").GetBoolean()
                        || written.GetProperty("nextIndex").GetInt32() != end
                        || end == transfer.ChunkCount && !written.GetProperty("sealedArchive").GetBoolean())
                        throw InvalidEnvironment();
                    RequireContinuationOwnerCurrent(expected); ct.ThrowIfCancellationRequested();
                    for (int part = index; part < end; part++) pending.ConfirmStep(part);
                    index = end - 1;
                    if (progress is not null)
                    {
                        ReportRuleEnvironmentUploadProgress(expected, ct, progress,
                            new(AndroidRuleEnvironmentUploadPhase.Uploading, pending.NextChunk, transfer.ChunkCount));
                        reported = pending.NextChunk;
                    }
                    continue;
                }
                finally { CryptographicOperations.ZeroMemory(batch); }
            }
            byte[] chunk = captured.AsSpan(index * WorkspaceRuleEnvironmentTransfer.ChunkBytes, transfer.ChunkLength(index)).ToArray();
            try
            {
                // A dispatched step (including a legacy fence) needs positive
                // custody readback. A fresh/known-unsent step can use the existing
                // mutation acknowledgement without a speculative round trip.
                if (pending.RequiresInspection(index, seal: false))
                {
                    var read = await RuleEnvironmentRequestAsync(expected, grant, "chunk/read", new { installationId = grant.InstallationId, transfer, index }, ct);
                    // Absence cannot settle an earlier in-flight write.
                    if (!read.GetProperty("found").GetBoolean()) throw InvalidEnvironment();
                    byte[] observed = read.GetProperty("bytes").GetBytesFromBase64();
                    try { if (!observed.AsSpan().SequenceEqual(chunk)) throw InvalidEnvironment(); }
                    finally { CryptographicOperations.ZeroMemory(observed); }
                }
                else
                {
                    await WaitForRuleEnvironmentAdmissionAsync(expected, pending, index, seal: false, ct);
                    pending.PrepareMutation(index, seal: false);
                    var written = await RuleEnvironmentRequestAsync(expected, grant, "chunk/put", new { installationId = grant.InstallationId, transfer, index, bytes = chunk }, ct,
                        () => pending.MarkPreparedDispatch(index, seal: false),
                        delay => pending.RecordRateLimitRejection(index, seal: false, delay));
                    if (!written.GetProperty("stored").GetBoolean()) throw InvalidEnvironment();
                }
                JsonElement step;
                if (pending.RequiresInspection(index, seal: true))
                {
                    step = await RuleEnvironmentRequestAsync(expected, grant, "seal", new { installationId = grant.InstallationId, transfer, index, inspectOnly = true }, ct);
                    // A negative/failed inspection never permits seal replay.
                }
                else
                {
                    await WaitForRuleEnvironmentAdmissionAsync(expected, pending, index, seal: true, ct);
                    pending.PrepareMutation(index, seal: true);
                    step = await RuleEnvironmentRequestAsync(expected, grant, "seal", new { installationId = grant.InstallationId, transfer, index }, ct,
                        () => pending.MarkPreparedDispatch(index, seal: true),
                        delay => pending.RecordRateLimitRejection(index, seal: true, delay));
                }
                if (!step.GetProperty("completedStep").GetBoolean() || step.GetProperty("nextIndex").GetInt32() != index + 1
                    || index == transfer.ChunkCount - 1 && !step.GetProperty("sealedArchive").GetBoolean()) throw InvalidEnvironment();
                pending.ConfirmStep(index); // Durable sender progress; never rescan the entire acknowledged prefix on resume.
                if (progress is not null)
                {
                    int completed = pending.NextChunk;
                    if (completed - reported >= stride || completed == transfer.ChunkCount)
                    {
                        ReportRuleEnvironmentUploadProgress(expected, ct, progress,
                            new(AndroidRuleEnvironmentUploadPhase.Uploading, completed, transfer.ChunkCount));
                        reported = completed;
                    }
                }
            }
            finally { CryptographicOperations.ZeroMemory(chunk); }
        }
    }
    private void ReportRuleEnvironmentUploadProgress(AndroidAccountOwnerState expected, CancellationToken ct,
        IProgress<AndroidRuleEnvironmentUploadProgress>? progress, AndroidRuleEnvironmentUploadProgress value)
    {
        if (progress is null) return;
        RequireContinuationOwnerCurrent(expected); ct.ThrowIfCancellationRequested();
        // Presentation failures cannot change an acknowledged mutation or its retry fence.
        try { progress.Report(value); }
        catch (Exception error) when (error is not OutOfMemoryException) { }
        RequireContinuationOwnerCurrent(expected); ct.ThrowIfCancellationRequested();
    }

    private async Task WaitForRuleEnvironmentAdmissionAsync(AndroidAccountOwnerState expected,
        AndroidRuleEnvironmentTransferJournal.PendingUpload pending, int index, bool seal, CancellationToken ct)
    {
        RequireContinuationOwnerCurrent(expected);
        if (pending.RejectedUntil(index, seal) is { } until)
        {
            TimeSpan delay = until - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
        }
        RequireContinuationOwnerCurrent(expected);
        ct.ThrowIfCancellationRequested();
    }

    private async Task<JsonElement> RuleEnvironmentRequestAsync(AndroidAccountOwnerState expected, StoredGrant grant,
        string action, object request, CancellationToken ct, Action? releaseProof = null,
        Action<TimeSpan>? rejectedBeforeAdmission = null)
    {
        RequireContinuationOwnerCurrent(expected);
        using var response = await PostWorkspaceTransferAsync(expected, grant,
            "/api/v2/install-linking/continuation/environments/" + action, request, ct, releaseProof, rejectedBeforeAdmission);
        RequireContinuationOwnerCurrent(expected);
        if (!response.IsSuccessStatusCode) throw InvalidEnvironment();
        var result = action == "chunks/read"
            ? await _httpTransport.ReadJsonAsync<JsonElement>(response, ct, WorkspaceRuleEnvironmentReadProtocol.MaxResponseBytes)
            : await _httpTransport.ReadJsonAsync<JsonElement>(response, ct);
        RequireContinuationOwnerCurrent(expected); RejectContinuationWireDuplicates(result); return result;
    }
    // Called under the journal lease. One superseded archive per pass, each HTTP request
    // does at most one retirement step. Cancellation resumes from the server's durable state.
    private async Task MaintainRuleEnvironmentTransfersAsync(OwnerContextStamp owner, AndroidAccountOwnerState expected,
        StoredGrant grant, IReadOnlyList<AndroidWorkspaceContinuationItem> roster, CancellationToken ct)
    {
        foreach (var selected in _ruleEnvironmentJournal!.ReleasableSelections(owner.Owner.NormalizedValue).ToArray())
        {
            var read = await RuleEnvironmentRequestAsync(expected, grant, "reference", new { installationId = grant.InstallationId,
                transfer = selected.Transfer, referenceId = selected.ReferenceId, remoteRevision = selected.Revision, serverToken = selected.Token, inspectOnly = true }, ct);
            if (read.GetProperty("retained").GetBoolean())
            {
                var released = await RuleEnvironmentRequestAsync(expected, grant, "reference", new { installationId = grant.InstallationId,
                    transfer = selected.Transfer, referenceId = selected.ReferenceId, remoteRevision = selected.Revision, serverToken = selected.Token, release = true }, ct);
                if (!released.GetProperty("released").GetBoolean()) throw InvalidEnvironment();
            }
            _ruleEnvironmentJournal.CompleteRelease(selected);
        }
        foreach (var upload in _ruleEnvironmentJournal.Uploads(owner.Owner.NormalizedValue))
        {
            var transfer = upload.Identity.Transfer;
            var published = upload.Publication;
            var current = roster.SingleOrDefault(r => r.Character.WorkspaceId == transfer.Binding.WorkspaceId.Value);
            if (published is null && !_ruleEnvironmentJournal.IsReferenced(transfer) && current?.RuleEnvironment == transfer)
            {
                upload.ConfirmPublication(current.RemoteRevision!.Value, current.ServerToken!);
                published = upload.Publication;
            }
            if (published is null || _ruleEnvironmentJournal.IsReferenced(transfer)) continue;
            if (current is null || current.RuleEnvironment == transfer || current.RemoteRevision is not { } currentRevision || currentRevision <= published.Revision) continue;
            for (int step = 0; step <= transfer.ChunkCount; step++)
            {
                var retired = await RuleEnvironmentRequestAsync(expected, grant, "retire", new { installationId = grant.InstallationId, transfer }, ct);
                if (!retired.GetProperty("retired").GetBoolean()) continue;
                RequireContinuationOwnerCurrent(expected);
                if (_ruleEnvironmentJournal.IsReferenced(transfer)) throw InvalidEnvironment();
                upload.CompleteRetirement(); return;
            }
            return;
        }
    }
    public Task<byte[]> DownloadRuleEnvironmentAsync(OwnerContextStamp owner, AndroidWorkspaceContinuationItem selected, CancellationToken ct = default)
        => DownloadRuleEnvironmentAsync(owner, selected, ct, null);

    public async Task<byte[]> DownloadRuleEnvironmentAsync(OwnerContextStamp owner, AndroidWorkspaceContinuationItem selected,
        CancellationToken ct, IProgress<AndroidRuleEnvironmentReadProgress>? progress)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(WorkspaceTransferHttpRetry.TransferBudget);
        ct = deadline.Token;
        var transfer = selected.RuleEnvironment;
        if (transfer?.Binding is null || !transfer.IsValid(owner.Owner.NormalizedValue, selected.Character.WorkspaceId, transfer.Binding.ContinuationDigest)
            || selected.RemoteRevision is not > 0 || !IsContinuationToken(selected.ServerToken) || _ruleEnvironmentJournal is null) throw InvalidEnvironment();
        var expected = RequireContinuationOwner(owner);
        using var writer = _ruleEnvironmentJournal.Enter();
        var grant = await ReadContinuationGrantAsync(expected, ct);
        var reference = _ruleEnvironmentJournal.Select(selected);
        var pin = await RuleEnvironmentRequestAsync(expected, grant, "reference", new { installationId = grant.InstallationId, transfer,
            referenceId = reference.ReferenceId, remoteRevision = reference.Revision, serverToken = reference.Token, inspectOnly = true }, ct);
        if (!pin.GetProperty("retained").GetBoolean())
        {
            _ruleEnvironmentJournal.MarkReferenceDispatch(reference);
            pin = await RuleEnvironmentRequestAsync(expected, grant, "reference", new { installationId = grant.InstallationId, transfer,
                referenceId = reference.ReferenceId, remoteRevision = reference.Revision, serverToken = reference.Token }, ct);
            if (!pin.GetProperty("retained").GetBoolean()) throw InvalidEnvironment();
        }
        // Capability comes only from the successful, authenticated retained reference response.
        int maxChunks = pin.TryGetProperty("maxReadChunks", out var capability) ? capability.GetInt32() : 0;
        byte[]? bytes = null;
        bool complete = false;
        try
        {
            using var downloads = CancellationTokenSource.CreateLinkedTokenSource(ct);
            object downloadGate = new();
            bool closed = false;
            Task cancellation = Task.CompletedTask;
            void OwnerChanging(AndroidAccountOwnerState next)
            {
                lock (downloadGate)
                {
                    // Do not run cancellation callbacks while IdentityChanging holds the credential gate.
                    if (!closed && !downloads.IsCancellationRequested) cancellation = downloads.CancelAsync();
                }
            }
            progress?.Report(new(AndroidRuleEnvironmentReadPhase.Downloading, 0, transfer.ByteLength, 0, transfer.ChunkCount));
            OwnerAuthority.IdentityChanging += OwnerChanging;
            try
            {
                bytes = await WorkspaceRuleEnvironmentReader.ReadAsync(transfer, maxChunks,
                    async (index, count, batch, token) =>
                    {
                        object request = batch
                            ? new { installationId = grant.InstallationId, transfer, index, count,
                                remoteRevision = selected.RemoteRevision, serverToken = selected.ServerToken,
                                referenceId = reference.ReferenceId }
                            : new { installationId = grant.InstallationId, transfer, index,
                                remoteRevision = selected.RemoteRevision, serverToken = selected.ServerToken,
                                referenceId = reference.ReferenceId };
                        var result = await RuleEnvironmentRequestAsync(expected, grant, batch ? "chunks/read" : "chunk/read", request, token);
                        bool found = result.GetProperty("found").GetBoolean();
                        int readIndex = batch ? result.GetProperty("readIndex").GetInt32() : index;
                        int readCount = batch ? result.GetProperty("readCount").GetInt32() : count;
                        return new(found, found ? result.GetProperty("bytes").GetBytesFromBase64() : null, readIndex, readCount);
                    }, () => RequireContinuationOwnerCurrent(expected), downloads.Token,
                    (readBytes, chunks) => progress?.Report(new(AndroidRuleEnvironmentReadPhase.Downloading,
                        readBytes, transfer.ByteLength, chunks, transfer.ChunkCount)));
            }
            catch
            {
                ct.ThrowIfCancellationRequested();
                RequireContinuationOwnerCurrent(expected);
                throw;
            }
            finally
            {
                OwnerAuthority.IdentityChanging -= OwnerChanging;
                Task pendingCancellation;
                lock (downloadGate) { closed = true; pendingCancellation = cancellation; }
                await pendingCancellation;
            }
            RequireContinuationOwnerCurrent(expected);
            ct.ThrowIfCancellationRequested();
            progress?.Report(new(AndroidRuleEnvironmentReadPhase.Verifying, bytes.Length, transfer.ByteLength,
                transfer.ChunkCount, transfer.ChunkCount));
            var originStore = _originStore?.Invoke() ?? throw InvalidEnvironment();
            WorkspaceOriginSnapshot? authority = null;
            if (originStore.InspectOriginHistoryDigest(bytes, transfer.Binding) is { } history)
                await AuthorizeWorkspaceOriginHistoryAsync(originStore, _originOwners?.Invoke() ?? throw InvalidEnvironment(),
                    owner, Guid.NewGuid(), history, snapshot => authority = snapshot, ct);
            _downloadedOriginReviews.Add(bytes, new(this, owner, expected, selected, originStore, authority));
            RequireContinuationOwnerCurrent(expected); ct.ThrowIfCancellationRequested(); complete = true; return bytes;
        }
        finally { if (!complete && bytes is not null) CryptographicOperations.ZeroMemory(bytes); }
    }
    private static InvalidDataException InvalidEnvironment() => new("The original private rule archive or its exact remote authority is unavailable.");
}
