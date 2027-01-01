using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Contracts.Session;
using Chummer.Application.Session;

namespace Chummer.Android.Native;

// Recorded provenance is data, never a live owner lease. Only the original command is retained.
public sealed record Sr5NaturalRecoveryPending(Sr5RecoveryCommand Command,
    string CommandDigest, bool WasTrustedLocalSingleUser)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Sr5RecoveryReview? OriginalReview { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SessionNaturalRecoveryReview? SessionReview { get; init; }
    [JsonIgnore]
    public bool IsValid => CharacterSr5NaturalRecoveryTransaction.ValidCommand(Command)
        && CommandDigest == CharacterSr5NaturalRecoveryTransaction.Digest(Command)
        && (OriginalReview is null || (OriginalReview.Command with { ExplicitlyConfirmed = true }) == Command)
        && (SessionReview is null || OriginalReview is not null
            && SessionReview.OwnerId == Command.OwnerId
            && SessionReview.CharacterId == Command.Request.WorkspaceId.Value
            && (SessionReview.Recovery.Command with { ExplicitlyConfirmed = true }) == Command
            && SessionPlayEncoding.Digest(SessionReview.Recovery) == SessionPlayEncoding.Digest(OriginalReview)
            && SessionReview.Digest == SessionPlayEncoding.Digest(SessionReview with { Digest = "" }));
    public bool Equals(Sr5NaturalRecoveryPending? other) => other is not null
        && SessionPlayEncoding.Digest(this) == SessionPlayEncoding.Digest(other);
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(SessionPlayEncoding.Digest(this));
    public bool SameOriginal(Sr5NaturalRecoveryPending? other) => Equals(other);
    public bool Matches(OwnerContextStamp owner, CharacterWorkspaceId workspace) => IsValid && owner.IsValid
        && Command.OwnerId == owner.Owner.NormalizedValue && Command.Request.WorkspaceId == workspace
        && WasTrustedLocalSingleUser == owner.Owner.IsLocalSingleUser;
}

internal sealed class Sr5ConditionTransferNotDispatchedException(Exception innerException)
    : IOException("Condition-transfer review could not be retained before submission.", innerException) { }

public sealed class Sr5NaturalRecoveryJournal(string directory)
{
    // Full source-bound reviews contain authority, not just a small command. Still bounded and private.
    private const int MaximumBytes = SessionPlayLimits.MaxRecordBytes;
    private const int MaximumEntries = 1024;
    private readonly object _sync = new();
    private readonly Action<string> _syncDirectory = AndroidPrivateFileDurability.SyncDirectory;
    internal Sr5NaturalRecoveryJournal(string directory, Action<string> syncDirectory) : this(directory)
        => _syncDirectory = syncDirectory ?? throw new ArgumentNullException(nameof(syncDirectory));

    private sealed record Envelope(int Version, Sr5NaturalRecoveryPending Pending, string Digest);
    private static readonly JsonSerializerOptions Json = new()
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 64 };
    private static string Digest(Sr5NaturalRecoveryPending pending)
        => CharacterSr5NaturalRecoveryTransaction.Hash(JsonSerializer.Serialize(pending, Json));
    private string FileName(string owner, CharacterWorkspaceId workspace) => Path.Combine(directory,
        CharacterSr5NaturalRecoveryTransaction.Hash(owner + "\0" + workspace.Value) + ".json");

    public Sr5NaturalRecoveryPending? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        if (!owner.IsValid || !CharacterSr5NaturalRecoveryTransaction.ValidOwner(owner.Owner))
            throw new InvalidDataException("Natural recovery recovery requires a current owner.");
        lock (_sync)
        {
            var pending = ReadPath(FileName(owner.Owner.NormalizedValue, workspace));
            if (pending is not null && !pending.Matches(owner, workspace))
                throw new InvalidDataException("Natural recovery recovery identity mismatch.");
            return pending;
        }
    }

    private static Sr5NaturalRecoveryPending? ReadPath(string path)
    {
        FileStream stream;
        try { stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        using (stream)
        {
            if (stream.Length is <= 0 or > MaximumBytes) throw new InvalidDataException("Invalid natural recovery recovery size.");
            byte[] bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("Natural recovery recovery changed.");
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 64 });
            var envelope = document.RootElement.Deserialize<Envelope>(Json);
            if (envelope is not { Version: 1, Pending.IsValid: true }
                || envelope.Digest != Digest(envelope.Pending)
                || !SameShape(document.RootElement, JsonSerializer.SerializeToElement(envelope, Json)))
                throw new InvalidDataException("Invalid natural recovery recovery record.");
            return envelope.Pending;
        }
    }

    private static bool SameShape(JsonElement actual, JsonElement expected)
    {
        if (actual.ValueKind != expected.ValueKind) return false;
        if (actual.ValueKind != JsonValueKind.Object) return JsonElement.DeepEquals(actual, expected);
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (var property in actual.EnumerateObject())
            if (!names.Add(property.Name) || !expected.TryGetProperty(property.Name, out var value)
                || !SameShape(property.Value, value)) return false;
        return names.Count == expected.EnumerateObject().Count();
    }

    public void Create(Sr5NaturalRecoveryPending pending)
    {
        if (!pending.IsValid) throw new InvalidDataException("Invalid natural recovery payment command.");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, pending, Digest(pending)), Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Natural recovery recovery record is too large.");
        lock (_sync)
        {
            Directory.CreateDirectory(directory);
            _syncDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
            // Never expire unresolved commands to reclaim space, including abandoned temp records.
            if (Directory.EnumerateFileSystemEntries(directory).Take(MaximumEntries).Count() >= MaximumEntries)
                throw new IOException("Natural recovery recovery storage is full.");
            string path = FileName(pending.Command.OwnerId, pending.Command.Request.WorkspaceId);
            if (ReadPath(path) is not null || ReadTransferPath(TransferFileName(pending.Command.OwnerId, pending.Command.Request.WorkspaceId)) is not null) throw new InvalidOperationException("Natural recovery recovery is pending.");
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                    Options = FileOptions.WriteThrough, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                })) { stream.Write(bytes); stream.Flush(flushToDisk: true); }
                File.Move(temp, path, overwrite: false);
                _syncDirectory(directory);
                if (!pending.SameOriginal(ReadPath(path))) throw new IOException("Natural recovery recovery readback failed.");
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    private sealed record TransferEnvelope(int Version, Sr5ConditionTransferPending Pending, string Digest);
    private string TransferFileName(string owner, CharacterWorkspaceId workspace) => FileName(owner, workspace) + ".condition";
    private static string TransferDigest(Sr5ConditionTransferPending pending)
        => CharacterSr5NaturalRecoveryTransaction.Hash(JsonSerializer.Serialize(pending, Json));
    public Sr5ConditionTransferPending? ReadTransfer(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        if (!owner.IsValid) throw new InvalidDataException("A current condition-transfer owner is required.");
        lock (_sync)
        {
            var pending = ReadTransferPath(TransferFileName(owner.Owner.NormalizedValue, workspace));
            if (pending is not null && !pending.Matches(owner, workspace)) throw new InvalidDataException("Condition-transfer identity mismatch.");
            return pending;
        }
    }
    private static Sr5ConditionTransferPending? ReadTransferPath(string path)
    {
        FileStream stream;
        try { stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        using (stream)
        {
            if (stream.Length is <= 0 or > MaximumBytes) throw new InvalidDataException("Invalid condition-transfer size.");
            byte[] bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("Condition transfer changed.");
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 64 });
            var envelope = document.RootElement.Deserialize<TransferEnvelope>(Json);
            if (envelope is not { Version: 1, Pending.IsValid: true } || envelope.Digest != TransferDigest(envelope.Pending)
                || !SameShape(document.RootElement, JsonSerializer.SerializeToElement(envelope, Json)))
                throw new InvalidDataException("Invalid original condition-transfer review.");
            return envelope.Pending;
        }
    }
    public void CreateTransfer(Sr5ConditionTransferPending pending)
    {
        if (!pending.IsValid) throw new InvalidDataException("Invalid condition-transfer review.");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new TransferEnvelope(1, pending, TransferDigest(pending)), Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Condition-transfer review is too large.");
        lock (_sync)
        {
            string path = TransferFileName(pending.Review.OwnerId, new(pending.Review.CharacterId));
            if (ReadTransferPath(path) is not null || ReadPath(FileName(pending.Review.OwnerId, new(pending.Review.CharacterId))) is not null)
                throw new InvalidOperationException("An original recovery action is pending.");
            // A collision or unreadable original above cannot prove non-dispatch.
            // Only classify a failed preparation. Once publication starts, even
            // an absent journal cannot disprove an earlier durable intent.
            bool publishing = false;
            try
            {
                Directory.CreateDirectory(directory);
                _syncDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
                if (Directory.EnumerateFileSystemEntries(directory).Take(MaximumEntries).Count() >= MaximumEntries)
                    throw new IOException("Recovery storage is full. Retain unresolved originals.");
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var stream = new FileStream(temp, new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                        Options = FileOptions.WriteThrough, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                    })) { stream.Write(bytes); stream.Flush(flushToDisk: true); }
                    publishing = true;
                    File.Move(temp, path, overwrite: false);
                    _syncDirectory(directory);
                    if (!pending.SameOriginal(ReadTransferPath(path))) throw new IOException("Condition-transfer readback failed.");
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            catch (Exception ex) when (!publishing && ex is (IOException or UnauthorizedAccessException))
            {
                // A competing original remains unresolved.
                // If either read fails, that uncertainty must also reach the caller.
                if (ReadTransferPath(path) is not null
                    || ReadPath(FileName(pending.Review.OwnerId, new(pending.Review.CharacterId))) is not null) throw;
                throw new Sr5ConditionTransferNotDispatchedException(ex);
            }
        }
    }
    public void ClearTransfer(Sr5ConditionTransferPending expected)
    {
        lock (_sync)
        {
            string path = TransferFileName(expected.Review.OwnerId, new(expected.Review.CharacterId));
            if (!expected.SameOriginal(ReadTransferPath(path))) throw new InvalidOperationException("Original condition transfer changed.");
            File.Delete(path); _syncDirectory(directory);
        }
    }

    public void ClearResolved(Sr5NaturalRecoveryPending expected)
    {
        lock (_sync)
        {
            string path = FileName(expected.Command.OwnerId, expected.Command.Request.WorkspaceId);
            if (!expected.SameOriginal(ReadPath(path))) throw new InvalidOperationException("Natural recovery recovery changed.");
            File.Delete(path);
            _syncDirectory(directory);
        }
    }
}

// Persisted owner provenance never substitutes for the fresh lease required on recovery.
public sealed record Sr5ConditionTransferPending(SessionConditionTransferReview Review, bool WasTrustedLocalSingleUser)
{
    [JsonIgnore]
    public bool IsValid => Review is not null && !string.IsNullOrWhiteSpace(Review.OperationId)
        && !string.IsNullOrWhiteSpace(Review.OwnerId) && !string.IsNullOrWhiteSpace(Review.CharacterId)
        && Review.Digest == SessionPlayEncoding.Digest(Review with { Digest = "" });
    public bool Matches(OwnerContextStamp owner, CharacterWorkspaceId workspace) => IsValid && owner.IsValid
        && Review.OwnerId == owner.Owner.NormalizedValue && Review.CharacterId == workspace.Value
        && WasTrustedLocalSingleUser == owner.Owner.IsLocalSingleUser;
    public bool SameOriginal(Sr5ConditionTransferPending? other) => other is not null
        && SessionPlayEncoding.Digest(this) == SessionPlayEncoding.Digest(other);
}
