using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// Private app storage only. Contains contact identity; never log, export or place in diagnostics.
// Provenance is data, not a persisted owner lease. Unconfirmed records cannot be dispatched.
public sealed record CareerContactsPending(CharacterCareerContactsCommand Command,
    string CommandDigest, bool WasTrustedLocalSingleUser)
{
    [JsonIgnore]
    public bool IsValid => CharacterCareerContactsTransaction.IsBoundCommand(Command)
        && CharacterCareerContactsTransaction.IsDigest(Command.ExpectedPreviewDigest)
        && CommandDigest == CharacterCareerContactsTransaction.CommandDigest(Command);
    public bool Matches(OwnerContextStamp owner, CharacterWorkspaceId workspace) => IsValid && owner.IsValid
        && Command.Binding.OwnerId == owner.Owner.NormalizedValue && Command.Request.WorkspaceId == workspace
        && WasTrustedLocalSingleUser == owner.Owner.IsLocalSingleUser;
}

public sealed class CareerContactsJournal(string directory)
{
    private const int MaximumBytes = 256 * 1024;
    private const int MaximumEntries = 128;
    private readonly object _sync = new();
    private sealed record Envelope(int Version, CareerContactsPending Pending, string Digest);
    private static readonly JsonSerializerOptions Json = new()
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };
    private static string Digest(CareerContactsPending pending)
        => CharacterCareerContactsTransaction.Hash(JsonSerializer.Serialize(pending, Json));
    private string FileName(CareerContactsPending pending)
        => FileName(pending.Command.Binding.OwnerId, pending.Command.Request.WorkspaceId);
    private string FileName(string owner, CharacterWorkspaceId workspace) => Path.Combine(directory,
        CharacterCareerContactsTransaction.Hash(owner + "\0" + workspace.Value) + ".json");

    public CareerContactsPending? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        if (!owner.IsValid || !CharacterCareerContactsTransaction.IsValidOwner(owner.Owner))
            throw new InvalidDataException("Contact recovery requires a current owner.");
        lock (_sync)
        {
            var pending = ReadPath(FileName(owner.Owner.NormalizedValue, workspace));
            if (pending is not null && !pending.Matches(owner, workspace))
                throw new InvalidDataException("Contact recovery identity mismatch.");
            return pending;
        }
    }

    private static CareerContactsPending? ReadPath(string path)
    {
        FileStream stream;
        try { stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        using (stream)
        {
            if (stream.Length is <= 0 or > MaximumBytes) throw new InvalidDataException("Invalid contact recovery size.");
            byte[] bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("Contact recovery changed.");
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var envelope = document.RootElement.Deserialize<Envelope>(Json);
            if (envelope is not { Version: 1, Pending.IsValid: true }
                || envelope.Digest != Digest(envelope.Pending)
                || !SameShape(document.RootElement, JsonSerializer.SerializeToElement(envelope, Json)))
                throw new InvalidDataException("Invalid contact recovery record.");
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

    public void CreateReview(CareerContactsPending pending)
    {
        if (pending.Command.ExplicitlyConfirmed) throw new InvalidDataException("Contact review is already confirmed.");
        lock (_sync) Write(pending, expected: null);
    }

    public void Confirm(CareerContactsPending expected, CareerContactsPending confirmed)
    {
        if (expected.Command.ExplicitlyConfirmed || !confirmed.Command.ExplicitlyConfirmed
            || confirmed.Command != (expected.Command with { ExplicitlyConfirmed = true })
            || confirmed.WasTrustedLocalSingleUser != expected.WasTrustedLocalSingleUser)
            throw new InvalidDataException("Contact confirmation changed the review.");
        lock (_sync) Write(confirmed, expected);
    }

    private void Write(CareerContactsPending pending, CareerContactsPending? expected)
    {
        if (!pending.IsValid) throw new InvalidDataException("Invalid contact command.");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, pending, Digest(pending)), Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Contact recovery record is too large.");
        Directory.CreateDirectory(directory);
        AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
        string path = FileName(pending);
        if (ReadPath(path) != expected) throw new InvalidOperationException("Contact recovery changed.");
        // Never expire unresolved evidence. Abandoned temporary records count against the bound.
        // Only an exact validated replacement may stage one extra entry under the write lock.
        int entries = Directory.EnumerateFileSystemEntries(directory).Take(MaximumEntries + 1).Count();
        if (entries > MaximumEntries || (expected is null && entries >= MaximumEntries))
            throw new IOException("Contact recovery storage is full.");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                Options = FileOptions.WriteThrough, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            })) { stream.Write(bytes); stream.Flush(flushToDisk: true); }
            File.Move(temp, path, overwrite: expected is not null);
            AndroidPrivateFileDurability.SyncDirectory(directory);
            if (ReadPath(path) != pending) throw new IOException("Contact recovery readback failed.");
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    // Caller must establish no dispatch (unconfirmed), or authoritative exact-operation resolution.
    public void ClearResolved(CareerContactsPending expected)
    {
        lock (_sync)
        {
            string path = FileName(expected);
            if (ReadPath(path) != expected) throw new InvalidOperationException("Contact recovery changed.");
            File.Delete(path);
            AndroidPrivateFileDurability.SyncDirectory(directory);
        }
    }
}
