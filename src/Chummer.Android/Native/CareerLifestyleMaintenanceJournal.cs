using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// Recorded provenance is data, never an OwnerScope or a live owner lease. No character payload,
// balance, credentials, or serialized authority stamp is retained here. The private command includes the chosen lifestyle configuration and quality text.
public sealed record CareerLifestyleMaintenancePending(CharacterCareerLifestyleMaintenanceCommand Command,
    string CommandDigest, bool WasTrustedLocalSingleUser)
{
    public static bool Same(CareerLifestyleMaintenancePending? left, CareerLifestyleMaintenancePending? right)
        => left is null || right is null ? left is null && right is null
            : left.IsValid && right.IsValid && left.WasTrustedLocalSingleUser == right.WasTrustedLocalSingleUser
                && left.CommandDigest == right.CommandDigest;

    [JsonIgnore]
    public bool IsValid => CharacterCareerLifestyleMaintenanceTransaction.IsConfirmedCommand(Command)
        && CommandDigest == CharacterCareerLifestyleMaintenanceTransaction.CommandDigest(Command);
    public bool Matches(OwnerContextStamp owner, CharacterWorkspaceId workspace) => IsValid && owner.IsValid
        && Command.Binding.OwnerId == owner.Owner.NormalizedValue && Command.Request.WorkspaceId == workspace
        && WasTrustedLocalSingleUser == owner.Owner.IsLocalSingleUser;
}

public sealed class CareerLifestyleMaintenanceJournal(string directory)
{
    private const int MaximumBytes = 256 * 1024;
    private const int MaximumEntries = 1024;
    private readonly object _sync = new();
    private sealed record Envelope(int Version, CareerLifestyleMaintenancePending Pending, string Digest);
    private static readonly JsonSerializerOptions Json = new()
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };
    private static string Digest(CareerLifestyleMaintenancePending pending)
        => CharacterCareerLifestyleMaintenanceTransaction.Hash(JsonSerializer.Serialize(pending, Json));
    private string FileName(string owner, CharacterWorkspaceId workspace) => Path.Combine(directory,
        CharacterCareerLifestyleMaintenanceTransaction.Hash(owner + "\0" + workspace.Value) + ".json");

    public CareerLifestyleMaintenancePending? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        if (!owner.IsValid || !CharacterCareerLifestyleMaintenanceTransaction.IsValidOwner(owner.Owner))
            throw new InvalidDataException("Lifestyle recovery requires a current owner.");
        lock (_sync)
        {
            var pending = ReadPath(FileName(owner.Owner.NormalizedValue, workspace));
            if (pending is not null && !pending.Matches(owner, workspace))
                throw new InvalidDataException("Lifestyle recovery identity mismatch.");
            return pending;
        }
    }

    private static CareerLifestyleMaintenancePending? ReadPath(string path)
    {
        FileStream stream;
        try { stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        using (stream)
        {
            if (stream.Length is <= 0 or > MaximumBytes) throw new InvalidDataException("Invalid lifestyle recovery size.");
            byte[] bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("Lifestyle recovery changed.");
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var envelope = document.RootElement.Deserialize<Envelope>(Json);
            if (envelope is not { Version: 1, Pending.IsValid: true }
                || envelope.Digest != Digest(envelope.Pending)
                || !SameShape(document.RootElement, JsonSerializer.SerializeToElement(envelope, Json)))
                throw new InvalidDataException("Invalid lifestyle recovery record.");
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

    public void Create(CareerLifestyleMaintenancePending pending)
    {
        if (!pending.IsValid) throw new InvalidDataException("Invalid lifestyle payment command.");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, pending, Digest(pending)), Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Lifestyle recovery record is too large.");
        lock (_sync)
        {
            Directory.CreateDirectory(directory);
            AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
            // Never expire unresolved commands to reclaim space, including abandoned temp records.
            if (Directory.EnumerateFileSystemEntries(directory).Take(MaximumEntries).Count() >= MaximumEntries)
                throw new IOException("Lifestyle recovery storage is full.");
            string path = FileName(pending.Command.Binding.OwnerId, pending.Command.Request.WorkspaceId);
            if (ReadPath(path) is not null) throw new InvalidOperationException("Lifestyle recovery is pending.");
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                    Options = FileOptions.WriteThrough, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                })) { stream.Write(bytes); stream.Flush(flushToDisk: true); }
                File.Move(temp, path, overwrite: false);
                AndroidPrivateFileDurability.SyncDirectory(directory);
                if (!CareerLifestyleMaintenancePending.Same(ReadPath(path), pending)) throw new IOException("Lifestyle recovery readback failed.");
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    public void ClearResolved(CareerLifestyleMaintenancePending expected)
    {
        lock (_sync)
        {
            string path = FileName(expected.Command.Binding.OwnerId, expected.Command.Request.WorkspaceId);
            if (!CareerLifestyleMaintenancePending.Same(ReadPath(path), expected)) throw new InvalidOperationException("Lifestyle recovery changed.");
            File.Delete(path);
            AndroidPrivateFileDurability.SyncDirectory(directory);
        }
    }
}
