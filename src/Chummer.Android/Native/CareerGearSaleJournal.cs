using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// One exact-shape v1 journal for Sale and Remove. Core optional default/null fields keep old Sale
// bytes/digests unchanged; unknown kinds and mismatched witnesses fail Core validation, and
// SameShape rejects missing, duplicate, extra or noncanonical fields before any recovery.
// App-private recovery data only. The persisted process stamp never authorizes cold replay.
public sealed record CareerGearSalePending(CharacterCareerGearSaleCommand Command, string CommandDigest)
{
    [JsonIgnore]
    public bool IsValid => CharacterCareerGearSaleTransaction.IsConfirmedCommand(Command)
        && CommandDigest == CharacterCareerGearSaleTransaction.CommandDigest(Command);
    public bool Matches(OwnerContextStamp owner, CharacterWorkspaceId workspace) => IsValid && owner.IsValid
        && Command.Binding.OwnerId == owner.Owner.NormalizedValue && Command.Request.WorkspaceId == workspace
        && Command.Binding.TrustedLocalOwner == owner.Owner.IsLocalSingleUser;
}

public sealed class CareerGearSaleJournal(string directory)
{
    private const int MaximumBytes = 8 * 1024 * 1024;
    private const int MaximumFiles = 64;
    private readonly object _sync = new();
    private sealed record Envelope(int Version, CareerGearSalePending Pending, string Digest);
    private static readonly JsonSerializerOptions Json = new()
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };

    internal static bool Same(CareerGearSalePending? left, CareerGearSalePending? right)
        => left is null ? right is null : right is not null && left.IsValid && right.IsValid
            && left.CommandDigest == right.CommandDigest
            && CharacterCareerGearSaleTransaction.Same(left.Command, right.Command);

    private static string Digest(CareerGearSalePending pending)
        => CharacterCareerGearSaleTransaction.Hash(JsonSerializer.Serialize(pending, Json));
    internal static string Identity(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        => Identity(owner.Owner.NormalizedValue, owner.Owner.IsLocalSingleUser, workspace);
    private static string Identity(string owner, bool local, CharacterWorkspaceId workspace)
        => CharacterCareerGearSaleTransaction.Hash(owner + "\0" + local + "\0" + workspace.Value);
    private string FileName(string owner, bool local, CharacterWorkspaceId workspace)
        => Path.Combine(directory, Identity(owner, local, workspace) + ".json");

    public CareerGearSalePending? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        if (!owner.IsValid || string.IsNullOrWhiteSpace(owner.Owner.NormalizedValue) || (owner.Owner.UsesLocalSingleUserValue && !owner.Owner.IsLocalSingleUser))
            throw new InvalidDataException("Gear sale recovery requires a current owner.");
        lock (_sync)
        {
            var pending = ReadCopies(FileName(owner.Owner.NormalizedValue, owner.Owner.IsLocalSingleUser, workspace));
            if (pending is not null && !pending.Matches(owner, workspace))
                throw new InvalidDataException("Gear sale recovery identity mismatch.");
            return pending;
        }
    }

    // Either immutable copy retains the original intent after loss of one file. A corrupt or
    // interrupted copy blocks new work. No reconstruction, expiry or automatic replacement.
    private static CareerGearSalePending? ReadCopies(string path)
    {
        var primary = ReadPath(path);
        var retained = ReadPath(path + ".intent");
        if (primary is not null && retained is not null && !Same(primary, retained))
            throw new InvalidDataException("Gear sale recovery copies disagree.");
        return primary ?? retained;
    }

    private static CareerGearSalePending? ReadPath(string path)
    {
        FileStream stream;
        try { stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        using (stream)
        {
            if (stream.Length is <= 0 or > MaximumBytes) throw new InvalidDataException("Invalid gear sale recovery size.");
            byte[] bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("Gear sale recovery changed.");
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var envelope = document.RootElement.Deserialize<Envelope>(Json);
            if (envelope is not { Version: 1, Pending.IsValid: true }
                || envelope.Digest != Digest(envelope.Pending)
                || !SameShape(document.RootElement, JsonSerializer.SerializeToElement(envelope, Json)))
                throw new InvalidDataException("Invalid gear sale recovery record.");
            return envelope.Pending;
        }
    }

    private static bool SameShape(JsonElement actual, JsonElement expected)
    {
        if (actual.ValueKind != expected.ValueKind) return false;
        if (actual.ValueKind == JsonValueKind.Array)
            return actual.GetArrayLength() == expected.GetArrayLength()
                && actual.EnumerateArray().Zip(expected.EnumerateArray()).All(p => SameShape(p.First, p.Second));
        if (actual.ValueKind != JsonValueKind.Object) return JsonElement.DeepEquals(actual, expected);
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (var property in actual.EnumerateObject())
            if (!names.Add(property.Name) || !expected.TryGetProperty(property.Name, out var value)
                || !SameShape(property.Value, value)) return false;
        return names.Count == expected.EnumerateObject().Count();
    }

    public void Create(CareerGearSalePending pending)
    {
        if (CharacterCareerGearSaleTransaction.FreezeConfirmedCommand(pending.Command) is not { } frozen)
            throw new InvalidDataException("Invalid Gear sale command.");
        pending = new(frozen, pending.CommandDigest);
        if (!pending.IsValid) throw new InvalidDataException("Invalid gear sale command.");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, pending, Digest(pending)), Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Gear sale recovery record too large.");
        lock (_sync)
        {
            Directory.CreateDirectory(directory);
            AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
            // Each operation uses two files. Never expire unresolved work to reclaim capacity.
            if (Directory.EnumerateFileSystemEntries(directory).Take(MaximumFiles).Count() > MaximumFiles - 2)
                throw new IOException("Gear sale recovery storage full.");
            string path = FileName(pending.Command.Binding.OwnerId, pending.Command.Binding.TrustedLocalOwner,
                pending.Command.Request.WorkspaceId);
            if (ReadCopies(path) is not null) throw new InvalidOperationException("Gear sale recovery is pending.");
            WriteNew(path + ".intent", bytes);
            AndroidPrivateFileDurability.SyncDirectory(directory);
            WriteNew(path, bytes);
            AndroidPrivateFileDurability.SyncDirectory(directory);
            if (!Same(ReadCopies(path), pending)) throw new IOException("Gear sale recovery readback failed.");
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
    public void ClearResolved(CareerGearSalePending expected)
    {
        lock (_sync)
        {
            string path = FileName(expected.Command.Binding.OwnerId, expected.Command.Binding.TrustedLocalOwner,
                expected.Command.Request.WorkspaceId);
            if (!Same(ReadCopies(path), expected)) throw new InvalidOperationException("Gear sale recovery changed.");
            File.Delete(path);
            AndroidPrivateFileDurability.SyncDirectory(directory);
            File.Delete(path + ".intent");
            AndroidPrivateFileDurability.SyncDirectory(directory);
        }
    }
    private sealed record DraftEnvelope(int Version, CareerGearSaleDraft Draft, string Digest);
    private string DraftPath(CharacterCareerGearSaleBinding binding, CharacterCareerGearOperationKind kind)
    {
        if (!CareerGearSaleModel.IsSupported(kind)) throw new InvalidDataException("Unknown Gear operation.");
        // Retain the existing Sale path and bytes. Removal has independent draft custody.
        string suffix = kind == CharacterCareerGearOperationKind.Remove ? ".remove.json" : ".json";
        return Path.Combine(directory, "drafts", Identity(binding.OwnerId, binding.TrustedLocalOwner, binding.WorkspaceId) + suffix);
    }

    internal CareerGearSaleDraft? ReadDraft(CharacterCareerGearSaleBinding binding,
        CharacterCareerGearOperationKind kind = CharacterCareerGearOperationKind.Sale)
    {
        lock (_sync)
        {
            string path = DraftPath(binding, kind);
            byte[] bytes;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length is <= 0 or > 8192) return null;
                bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes);
                if (stream.ReadByte() != -1) throw new InvalidDataException("Gear sale draft changed.");
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            // Only the optional selection can be discarded. Pending operations go through
            // ReadCopies and must still block a new sale or removal if they cannot be verified.
            try
            {
                using var json = JsonDocument.Parse(bytes);
                var value = json.RootElement.Deserialize<DraftEnvelope>(Json);
                if (value is not { Version: 1, Draft.IsValid: true }
                    || value.Draft.OperationKind != kind
                    || !value.Draft.Matches(binding)
                    || value.Digest != CharacterCareerGearSaleTransaction.Hash(JsonSerializer.Serialize(value.Draft, Json))
                    || !SameShape(json.RootElement, JsonSerializer.SerializeToElement(value, Json)))
                    return null;
                return value.Draft;
            }
            catch (JsonException) { return null; }
        }
    }

    internal void SaveDraft(CharacterCareerGearSaleBinding binding, CareerGearSaleDraft draft)
    {
        if (!draft.Matches(binding) || !draft.IsValid)
            throw new InvalidDataException("Gear sale draft identity mismatch.");
        lock (_sync)
        {
            string path = DraftPath(binding, draft.OperationKind), parent = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(parent);
            AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
            AndroidPrivateFileDurability.SyncDirectory(directory);
            if (!File.Exists(path) && Directory.EnumerateFiles(parent).Take(MaximumFiles).Count() >= MaximumFiles)
                throw new IOException("Gear sale draft storage full.");
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new DraftEnvelope(1, draft,
                CharacterCareerGearSaleTransaction.Hash(JsonSerializer.Serialize(draft, Json))), Json);
            string temporary = path + ".tmp";
            // A stale draft temp contains no operation authority and may be replaced.
            using (var stream = new FileStream(temporary, new FileStreamOptions
            {
                Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None,
                Options = FileOptions.WriteThrough, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            })) { stream.Write(bytes); stream.Flush(flushToDisk: true); }
            File.Move(temporary, path, overwrite: true);
            AndroidPrivateFileDurability.SyncDirectory(parent);
            if (ReadDraft(binding, draft.OperationKind) != draft) throw new IOException("Gear sale draft readback failed.");
        }
    }

}
