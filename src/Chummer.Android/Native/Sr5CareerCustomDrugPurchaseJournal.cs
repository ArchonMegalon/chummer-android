using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// Recorded provenance is data, never an OwnerScope or a live owner lease. No character payload,
// source name, balance, credentials, or serialized authority stamp is retained here.
public sealed record CareerCustomDrugPurchasePending(CharacterCareerCustomDrugPurchaseCommand Command,
    string CommandDigest, bool WasTrustedLocalSingleUser)
{
    [JsonIgnore]
    public bool IsValid => CharacterCareerCustomDrugPurchaseTransaction.IsConfirmedCommand(Command)
        && CommandDigest == CharacterCareerCustomDrugPurchaseTransaction.CommandDigest(Command);
    public bool Matches(OwnerContextStamp owner, CharacterWorkspaceId workspace) => IsValid && owner.IsValid
        && Command.Binding.OwnerId == owner.Owner.NormalizedValue && Command.Request.WorkspaceId == workspace
        && WasTrustedLocalSingleUser == owner.Owner.IsLocalSingleUser;
}

public sealed class CareerCustomDrugPurchaseJournal(string directory)
{
    private const int MaximumBytes = 16 * 1024;
    private const int MaximumEntries = 1024;
    private readonly object _sync = new();
    private sealed record Envelope(int Version, CareerCustomDrugPurchasePending Pending, string Digest);
    private static readonly JsonSerializerOptions Json = new()
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };
    private static string Digest(CareerCustomDrugPurchasePending pending)
        => CharacterCareerCustomDrugPurchaseTransaction.Hash(JsonSerializer.Serialize(pending, Json));
    private string FileName(string owner, CharacterWorkspaceId workspace) => Path.Combine(directory,
        CharacterCareerCustomDrugPurchaseTransaction.Hash(owner + "\0" + workspace.Value) + ".json");

    public CareerCustomDrugPurchasePending? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        if (!owner.IsValid || !CharacterCareerCustomDrugPurchaseTransaction.IsValidOwner(owner.Owner))
            throw new InvalidDataException("Custom-drug purchase recovery requires a current owner.");
        lock (_sync)
        {
            var pending = ReadPath(FileName(owner.Owner.NormalizedValue, workspace));
            if (pending is not null && !pending.Matches(owner, workspace))
                throw new InvalidDataException("Custom-drug purchase recovery identity mismatch.");
            return pending;
        }
    }

    private static CareerCustomDrugPurchasePending? ReadPath(string path)
    {
        FileStream stream;
        try { stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        using (stream)
        {
            if (stream.Length is <= 0 or > MaximumBytes) throw new InvalidDataException("Invalid custom-drug purchase recovery size.");
            byte[] bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("Custom-drug purchase recovery changed.");
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var envelope = document.RootElement.Deserialize<Envelope>(Json);
            if (envelope is not { Version: 1, Pending.IsValid: true }
                || envelope.Digest != Digest(envelope.Pending)
                || !SameShape(document.RootElement, JsonSerializer.SerializeToElement(envelope, Json)))
                throw new InvalidDataException("Invalid custom-drug purchase recovery record.");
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

    public void Create(CareerCustomDrugPurchasePending pending)
    {
        if (!pending.IsValid) throw new InvalidDataException("Invalid custom-drug purchase command.");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, pending, Digest(pending)), Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Custom-drug purchase recovery record is too large.");
        lock (_sync)
        {
            Directory.CreateDirectory(directory);
            AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
            // Never expire unresolved commands to reclaim space, including abandoned temp records.
            if (Directory.EnumerateFileSystemEntries(directory).Take(MaximumEntries).Count() >= MaximumEntries)
                throw new IOException("Custom-drug purchase recovery storage is full.");
            string path = FileName(pending.Command.Binding.OwnerId, pending.Command.Request.WorkspaceId);
            if (ReadPath(path) is not null) throw new InvalidOperationException("Custom-drug purchase recovery is pending.");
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
                if (ReadPath(path) != pending) throw new IOException("Custom-drug purchase recovery readback failed.");
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    public void ClearResolved(CareerCustomDrugPurchasePending expected)
    {
        lock (_sync)
        {
            string path = FileName(expected.Command.Binding.OwnerId, expected.Command.Request.WorkspaceId);
            if (ReadPath(path) != expected) throw new InvalidOperationException("Custom-drug purchase recovery changed.");
            File.Delete(path);
            AndroidPrivateFileDurability.SyncDirectory(directory);
            if (ReadPath(path) is not null) throw new IOException("Custom-drug purchase recovery completion failed.");
        }
    }
}
