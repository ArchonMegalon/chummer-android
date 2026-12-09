using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// App-private recovery data, never an owner lease. No payload, source XML, price or credentials.
public sealed record CareerComplexFormLearningPending(CharacterCareerComplexFormLearningCommand Command,
    string CommandDigest, bool WasTrustedLocalSingleUser)
{
    [JsonIgnore]
    public bool IsValid => CharacterCareerComplexFormLearningTransaction.IsConfirmedCommand(Command)
        && CommandDigest == CharacterCareerComplexFormLearningTransaction.CommandDigest(Command);

    public bool Matches(OwnerContextStamp owner, CharacterWorkspaceId workspace) => IsValid && owner.IsValid
        && Command.Binding.OwnerId == owner.Owner.NormalizedValue && Command.Request.WorkspaceId == workspace
        && WasTrustedLocalSingleUser == owner.Owner.IsLocalSingleUser;
}

public sealed class CareerComplexFormLearningJournal(string directory)
{
    private const int MaximumBytes = 16 * 1024;
    private const int MaximumEntries = 128;
    private readonly object _sync = new();
    private sealed record Envelope(int Version, CareerComplexFormLearningPending Pending, string Digest);
    private static readonly JsonSerializerOptions Json = new()
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };

    private static string Digest(CareerComplexFormLearningPending pending)
        => CharacterCareerComplexFormLearningTransaction.Hash(JsonSerializer.Serialize(pending, Json));
    private string FileName(string owner, CharacterWorkspaceId workspace) => Path.Combine(directory,
        CharacterCareerComplexFormLearningTransaction.Hash(owner + "\0" + workspace.Value) + ".json");

    public CareerComplexFormLearningPending? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        if (!owner.IsValid || !CharacterCareerComplexFormLearningTransaction.IsValidOwner(owner.Owner))
            throw new InvalidDataException("Complex form learning recovery requires a current owner.");
        lock (_sync)
        {
            var pending = ReadPath(FileName(owner.Owner.NormalizedValue, workspace));
            if (pending is not null && !pending.Matches(owner, workspace))
                throw new InvalidDataException("Complex form learning recovery identity mismatch.");
            return pending;
        }
    }

    private static CareerComplexFormLearningPending? ReadPath(string path)
    {
        FileStream stream;
        try { stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        using (stream)
        {
            if (stream.Length is <= 0 or > MaximumBytes) throw new InvalidDataException("Invalid complex form learning recovery size.");
            byte[] bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("Complex form learning recovery changed.");
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var envelope = document.RootElement.Deserialize<Envelope>(Json);
            if (envelope is not { Version: 1, Pending.IsValid: true }
                || envelope.Digest != Digest(envelope.Pending)
                || !SameShape(document.RootElement, JsonSerializer.SerializeToElement(envelope, Json)))
                throw new InvalidDataException("Invalid complex form learning recovery record.");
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

    public void Create(CareerComplexFormLearningPending pending)
    {
        if (!pending.IsValid) throw new InvalidDataException("Invalid complex form learning command.");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, pending, Digest(pending)), Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Complex form learning recovery record is too large.");
        lock (_sync)
        {
            Directory.CreateDirectory(directory);
            AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
            // Unresolved records (including interrupted writes) are never expired to reclaim space.
            if (Directory.EnumerateFileSystemEntries(directory).Take(MaximumEntries).Count() >= MaximumEntries)
                throw new IOException("Complex form learning recovery storage is full.");
            string path = FileName(pending.Command.Binding.OwnerId, pending.Command.Request.WorkspaceId);
            if (ReadPath(path) is not null) throw new InvalidOperationException("Complex form learning recovery is pending.");
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(temp, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                Options = FileOptions.WriteThrough,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            }))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: false);
            AndroidPrivateFileDurability.SyncDirectory(directory);
            if (ReadPath(path) != pending) throw new IOException("Complex form learning recovery readback failed.");
        }
    }

    // Only the coordinator's exact authoritative Lookup + saved reload may resolve this record.
    public void ClearResolved(CareerComplexFormLearningPending expected)
    {
        lock (_sync)
        {
            string path = FileName(expected.Command.Binding.OwnerId, expected.Command.Request.WorkspaceId);
            if (ReadPath(path) != expected) throw new InvalidOperationException("Complex form learning recovery changed.");
            File.Delete(path);
            AndroidPrivateFileDurability.SyncDirectory(directory);
        }
    }
}
