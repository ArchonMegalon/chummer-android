using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Platform;

public enum AndroidRuleEnvironmentReadPhase { Downloading, Verifying }

// Aggregate scalars only: no owner, runner, rules, token or archive contents.
public sealed record AndroidRuleEnvironmentReadProgress(AndroidRuleEnvironmentReadPhase Phase,
    long CompletedBytes, long TotalBytes, int CompletedChunks, int TotalChunks);

public enum AndroidRuleEnvironmentUploadPhase { Uploading, PublishingRunner }

// Acknowledged, durably journaled parts only. No account or archive contents.
public sealed record AndroidRuleEnvironmentUploadProgress(AndroidRuleEnvironmentUploadPhase Phase,
    int CompletedChunks, int TotalChunks);

/// <summary>Account-bound transport of untrusted Core candidates, never restore admission.</summary>
public interface IAndroidWorkspaceContinuationTransport
{
    // New originals only. Unsupported implementations fail closed; never use legacy upsert.
    Task<AndroidWorkspaceContinuationWriteResult> PublishOriginalContinuationAsync(OwnerContextStamp owner,
        Guid operationId, WorkspaceContinuationExport continuation, WorkspaceRuleEnvironmentTransfer? transfer,
        ReadOnlyMemory<byte> bytes, long expectedRemoteRevision, string? expectedServerToken, CancellationToken ct = default)
        => Task.FromResult(new AndroidWorkspaceContinuationWriteResult(AndroidWorkspaceContinuationWriteOutcome.Unavailable));
    Task<AndroidWorkspaceContinuationWriteResult> RecoverOriginalContinuationAsync(OwnerContextStamp owner,
        CharacterWorkspaceId workspaceId, Guid operationId, CancellationToken ct = default)
        => Task.FromResult(new AndroidWorkspaceContinuationWriteResult(AndroidWorkspaceContinuationWriteOutcome.Unavailable,
            UnknownRemoteOutcome: true));

    // Optional local observation. Existing transports/test doubles keep their original path.
    Task<AndroidWorkspaceContinuationWriteResult> PublishOriginalContinuationAsync(OwnerContextStamp owner,
        Guid operationId, WorkspaceContinuationExport continuation, WorkspaceRuleEnvironmentTransfer? transfer,
        ReadOnlyMemory<byte> bytes, long expectedRemoteRevision, string? expectedServerToken, CancellationToken ct,
        IProgress<AndroidRuleEnvironmentUploadProgress>? progress)
        => PublishOriginalContinuationAsync(owner, operationId, continuation, transfer, bytes,
            expectedRemoteRevision, expectedServerToken, ct);
    Task<AndroidWorkspaceContinuationWriteResult> RecoverOriginalContinuationAsync(OwnerContextStamp owner,
        CharacterWorkspaceId workspaceId, Guid operationId, CancellationToken ct,
        IProgress<AndroidRuleEnvironmentUploadProgress>? progress)
        => RecoverOriginalContinuationAsync(owner, workspaceId, operationId, ct);

    Task<AndroidWorkspaceContinuationWriteResult> UpsertRuleEnvironmentAsync(OwnerContextStamp owner,
        WorkspaceContinuationExport continuation, WorkspaceRuleEnvironmentTransfer transfer, ReadOnlyMemory<byte> bytes,
        long expectedRemoteRevision, string? expectedServerToken, CancellationToken ct = default)
        => Task.FromResult(new AndroidWorkspaceContinuationWriteResult(AndroidWorkspaceContinuationWriteOutcome.Unavailable));
    Task<byte[]> DownloadRuleEnvironmentAsync(OwnerContextStamp owner, AndroidWorkspaceContinuationItem selected, CancellationToken ct = default)
        => Task.FromException<byte[]>(new NotSupportedException("Selected rule environment transfer is unavailable."));

    // Keep older/in-process transports source and binary compatible. Progress is
    // local observation only; it does not change the transfer or admission API.
    Task<byte[]> DownloadRuleEnvironmentAsync(OwnerContextStamp owner, AndroidWorkspaceContinuationItem selected,
        CancellationToken ct, IProgress<AndroidRuleEnvironmentReadProgress>? progress)
        => DownloadRuleEnvironmentAsync(owner, selected, ct);

    // The complete response is bounded (16 MiB, 200 rows); there is no pagination
    // contract. An oversized response is unavailable, never a truncated list.
    Task<IReadOnlyList<AndroidWorkspaceContinuationItem>> ListContinuationsAsync(
        OwnerContextStamp originalOwner, CancellationToken cancellationToken = default);

    Task<AndroidWorkspaceContinuationWriteResult> UpsertContinuationAsync(
        OwnerContextStamp originalOwner, WorkspaceContinuationExport continuation,
        long expectedRemoteRevision, string? expectedServerToken,
        CancellationToken cancellationToken = default);
}

public sealed record AndroidWorkspaceContinuationItem(
    AndroidOnlineCharacter Character,
    WorkspaceContinuationExport? Continuation,
    long? RemoteRevision,
    string? ServerToken,
    string? UnavailableReason = null,
    WorkspaceRuleEnvironmentTransfer? RuleEnvironment = null);

public enum AndroidWorkspaceContinuationWriteOutcome
{
    Applied,
    AlreadyCurrent,
    Conflict,
    Unavailable,
    Unauthorized
}

public sealed record AndroidWorkspaceContinuationWriteResult(
    AndroidWorkspaceContinuationWriteOutcome Outcome,
    long? RemoteRevision = null,
    string? ServerToken = null,
    bool UnknownRemoteOutcome = false,
    Guid? OriginalOperationId = null,
    bool DefinitivePublicationRefusal = false);
