using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// App-private recovery data only. The persisted process stamp never authorizes cold replay.
public sealed record CareerImplantCommercePending(CharacterCareerImplantCommerceCommand Command, string CommandDigest)
{
    [JsonIgnore]
    public bool IsValid => CharacterCareerImplantCommerceTransaction.IsCommand(Command)
        && CommandDigest == CharacterCareerImplantCommerceTransaction.CommandDigest(Command);
    public bool Matches(OwnerContextStamp owner, CharacterWorkspaceId workspace) => IsValid && owner.IsValid
        && Command.Binding.OwnerId == owner.Owner.NormalizedValue && Command.Request.WorkspaceId == workspace
        && Command.Binding.LocalSingleUser == owner.Owner.IsLocalSingleUser;
}

public sealed class CareerImplantCommerceJournal(string directory)
{
    private const int MaximumBytes = 16 * 1024;
    private const int MaximumFiles = 256;
    private readonly object _sync = new();
    private sealed record Envelope(int Version, CareerImplantCommercePending Pending, string Digest);
    private static readonly JsonSerializerOptions Json = new()
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };

    private static string Digest(CareerImplantCommercePending pending)
        => CharacterCareerImplantCommerceTransaction.Hash(JsonSerializer.Serialize(pending, Json));
    internal static string Identity(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        => Identity(owner.Owner.NormalizedValue, owner.Owner.IsLocalSingleUser, workspace);
    private static string Identity(string owner, bool local, CharacterWorkspaceId workspace)
        => CharacterCareerImplantCommerceTransaction.Hash(owner + "\0" + local + "\0" + workspace.Value);
    private string FileName(string owner, bool local, CharacterWorkspaceId workspace)
        => Path.Combine(directory, Identity(owner, local, workspace) + ".json");

    public CareerImplantCommercePending? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        if (!owner.IsValid || !CharacterCareerImplantCommerceTransaction.IsOwner(owner.Owner))
            throw new InvalidDataException("Implant commerce recovery requires a current owner.");
        lock (_sync)
        {
            var pending = ReadCopies(FileName(owner.Owner.NormalizedValue, owner.Owner.IsLocalSingleUser, workspace));
            if (pending is not null && !pending.Matches(owner, workspace))
                throw new InvalidDataException("Implant commerce recovery identity mismatch.");
            return pending;
        }
    }

    // Either immutable copy retains the original intent after loss of one file. A corrupt or
    // interrupted copy blocks new work. No reconstruction, expiry or automatic replacement.
    private static CareerImplantCommercePending? ReadCopies(string path)
    {
        var primary = ReadPath(path);
        var retained = ReadPath(path + ".intent");
        if (primary is not null && retained is not null && primary != retained)
            throw new InvalidDataException("Implant commerce recovery copies disagree.");
        return primary ?? retained;
    }

    private static CareerImplantCommercePending? ReadPath(string path)
    {
        FileStream stream;
        try { stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        using (stream)
        {
            if (stream.Length is <= 0 or > MaximumBytes) throw new InvalidDataException("Invalid implant commerce recovery size.");
            byte[] bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("Implant commerce recovery changed.");
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var envelope = document.RootElement.Deserialize<Envelope>(Json);
            if (envelope is not { Version: 1, Pending.IsValid: true }
                || envelope.Digest != Digest(envelope.Pending)
                || !SameShape(document.RootElement, JsonSerializer.SerializeToElement(envelope, Json)))
                throw new InvalidDataException("Invalid implant commerce recovery record.");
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

    public void Create(CareerImplantCommercePending pending)
    {
        if (!pending.IsValid) throw new InvalidDataException("Invalid implant commerce command.");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, pending, Digest(pending)), Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Implant commerce recovery record too large.");
        lock (_sync)
        {
            Directory.CreateDirectory(directory);
            AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
            // Each operation uses two files. Never expire unresolved work to reclaim capacity.
            if (Directory.EnumerateFileSystemEntries(directory).Take(MaximumFiles).Count() > MaximumFiles - 2)
                throw new IOException("Implant commerce recovery storage full.");
            string path = FileName(pending.Command.Binding.OwnerId, pending.Command.Binding.LocalSingleUser,
                pending.Command.Request.WorkspaceId);
            if (ReadCopies(path) is not null) throw new InvalidOperationException("Implant commerce recovery is pending.");
            WriteNew(path + ".intent", bytes);
            AndroidPrivateFileDurability.SyncDirectory(directory);
            WriteNew(path, bytes);
            AndroidPrivateFileDurability.SyncDirectory(directory);
            if (ReadCopies(path) != pending) throw new IOException("Implant commerce recovery readback failed.");
        }
    }

    private static void WriteNew(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
            Options = FileOptions.WriteThrough, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
        });
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    // Only the coordinator's exact authoritative Lookup and saved reload may resolve this record.
    public void ClearResolved(CareerImplantCommercePending expected)
    {
        lock (_sync)
        {
            string path = FileName(expected.Command.Binding.OwnerId, expected.Command.Binding.LocalSingleUser,
                expected.Command.Request.WorkspaceId);
            if (ReadCopies(path) != expected) throw new InvalidOperationException("Implant commerce recovery changed.");
            File.Delete(path);
            AndroidPrivateFileDurability.SyncDirectory(directory);
            File.Delete(path + ".intent");
            AndroidPrivateFileDurability.SyncDirectory(directory);
        }
    }
}
