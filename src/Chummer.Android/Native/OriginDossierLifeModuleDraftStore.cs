using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chummer.Android.Platform;
using Chummer.Contracts.LifeModules;
using Chummer.Presentation.OriginBooks;

namespace Chummer.Android.Native;

// Deliberately omits filesystem paths, account identifiers, raw JSON and inner
// exceptions: callers may turn this into a localized recovery notice.
public sealed class OriginDossierDraftReadException : IOException
{
    public OriginDossierDraftReadException()
        : base("The saved Origin Dossier checkpoint is unreadable; preserve it.") { }
}

/// <summary>
/// Atomic, app-private persistence for the user's sealed Origin Dossier
/// timeline. Loading performs only storage identity checks; Core Restore must
/// still rebind the returned checkpoint to live rules authority.
/// </summary>
public sealed partial class FileOriginDossierDraftTimelineStore : IOriginDossierDraftTimelineStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly string _directory;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public FileOriginDossierDraftTimelineStore(string stateDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory);
        _directory = Path.Combine(stateDirectory, "origin-dossier-drafts");
    }

    public async Task<LifeModuleOriginDossierDraftCheckpoint?> LoadAsync(
        string ownerId,
        string workspaceId,
        CancellationToken cancellationToken = default)
    {
        ValidateIdentity(ownerId, workspaceId);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadCheckpointAsync(ownerId, workspaceId, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    // The gate is already held by Load/Save. Only absence means "start a draft";
    // an existing invalid/unreadable file must never be treated as a new runner.
    private async Task<LifeModuleOriginDossierDraftCheckpoint?> ReadCheckpointAsync(
        string ownerId, string workspaceId, CancellationToken cancellationToken)
    {
        LifeModuleOriginDossierDraftCheckpoint? checkpoint;
        try
        {
            string json = await File.ReadAllTextAsync(ResolvePath(ownerId, workspaceId),
                new UTF8Encoding(false, true), cancellationToken)
                .ConfigureAwait(false);
            checkpoint = JsonSerializer.Deserialize<LifeModuleOriginDossierDraftCheckpoint>(json, JsonOptions);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or JsonException or NotSupportedException or DecoderFallbackException)
        {
            throw new OriginDossierDraftReadException();
        }
        if (checkpoint is null
            || !string.Equals(checkpoint.OwnerId, ownerId, StringComparison.Ordinal)
            || !string.Equals(checkpoint.WorkspaceId, workspaceId, StringComparison.Ordinal)
            || !string.Equals(checkpoint.Schema, OriginDossierSchemas.DraftCheckpointV1, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(checkpoint.CheckpointDigest)
            || checkpoint.Projection?.CurrentTurn is null
            || checkpoint.TimelineChapterDigests is null
            || checkpoint.LtdProvenance is null)
        {
            throw new OriginDossierDraftReadException();
        }
        // Core still validates the complete checkpoint and live authority.
        return checkpoint;
    }

    public async Task SaveAsync(
        LifeModuleOriginDossierDraftCheckpoint checkpoint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        ValidateIdentity(checkpoint.OwnerId, checkpoint.WorkspaceId);
        if (!string.Equals(
                checkpoint.Schema,
                OriginDossierSchemas.DraftCheckpointV1,
                StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(checkpoint.CheckpointDigest)
            || checkpoint.Projection?.CurrentTurn is null
            || checkpoint.TimelineChapterDigests is null
            || checkpoint.LtdProvenance is null)
        {
            throw new InvalidOperationException(
                "Only a sealed Origin Dossier draft checkpoint can be persisted.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? temporaryPath = null;
        try
        {
            // Also protect callers that save directly. Never overwrite evidence
            // of a corrupt checkpoint, even with an otherwise valid new value.
            await ReadCheckpointAsync(checkpoint.OwnerId, checkpoint.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(checkpoint, JsonOptions);
            Directory.CreateDirectory(_directory);
            // Persist the child directory entry in the existing app state root.
            AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(_directory))!);
            string path = ResolvePath(checkpoint.OwnerId, checkpoint.WorkspaceId);
            temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var output = new FileStream(temporaryPath, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous | FileOptions.WriteThrough,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            }))
            {
                await output.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                output.Flush(flushToDisk: true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, path, overwrite: true);
            temporaryPath = null;
            // Rename is the publication point. A later sync error is an
            // uncertain durability acknowledgement: retain the published file,
            // propagate the failure, and never roll back or delete that file.
            AndroidPrivateFileDurability.SyncDirectory(_directory);
        }
        finally
        {
            if (temporaryPath is not null)
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // A leftover temp file is never considered a checkpoint.
                }
            }
            _gate.Release();
        }
    }

    public async Task DeleteAsync(
        string ownerId,
        string workspaceId,
        CancellationToken cancellationToken = default)
    {
        ValidateIdentity(ownerId, workspaceId);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            File.Delete(ResolvePath(ownerId, workspaceId));
        }
        finally
        {
            _gate.Release();
        }
    }

    private string ResolvePath(string ownerId, string workspaceId)
    {
        string identity = ownerId + "\0" + workspaceId;
        string digest = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
        return Path.Combine(_directory, digest + ".json");
    }

    private static void ValidateIdentity(string ownerId, string workspaceId)
    {
        if (string.IsNullOrWhiteSpace(ownerId)
            || !string.Equals(ownerId, ownerId.Trim(), StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(workspaceId)
            || !string.Equals(workspaceId, workspaceId.Trim(), StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Origin Dossier owner and workspace identities must be exact.");
        }
    }
}
