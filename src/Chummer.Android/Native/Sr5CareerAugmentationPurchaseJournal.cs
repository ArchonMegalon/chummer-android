using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Android.Platform;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

/// <summary>Private full-command journal. Call under the shared workspace gate and live owner lease.</summary>
public sealed class Sr5CareerAugmentationPurchaseJournal(string directory) : ISr5CareerAugmentationPurchaseJournal
{
    private const int MaximumBytes = 64 * 1024;
    private const int MaximumEntries = 1024;
    private sealed record Envelope(int Version, Sr5CareerAugmentationPending Pending, string Digest);
    private static readonly JsonSerializerOptions Json = new()
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 24 };

    // Admission spans owners and kinds; only the original owner may recover a command.
    public IReadOnlyList<Sr5CareerAugmentationPending> ReadWorkspace(CharacterWorkspaceId workspace)
    {
        if (!Directory.Exists(directory)) return [];
        var files = Directory.EnumerateFiles(directory, "*.json").Take(MaximumEntries + 1).ToArray();
        if (files.Length > MaximumEntries) throw new InvalidDataException("Implant recovery requires attention.");
        return files.Select(ReadPath).Where(pending => pending?.Command.Binding.WorkspaceId == workspace.Value)
            .Select(pending => pending!).ToArray();
    }

    public Sr5CareerAugmentationPending? Read(Sr5CareerAugmentationOwner owner, CharacterWorkspaceId workspace)
    {
        var pending = ReadPath(PathFor(owner, workspace));
        if (pending is not null && !pending.Matches(owner, workspace))
            throw new InvalidDataException("Implant recovery belongs to a different owner or runner.");
        return pending;
    }

    public void Create(Sr5CareerAugmentationPending pending)
    {
        var (owner, workspace) = Identity(pending);
        if (pending.Rejection is not null || ReadWorkspace(workspace).Count != 0)
            throw new InvalidOperationException("A Implant purchase is already awaiting recovery.");
        Persist(pending, overwrite: false);
    }

    public void MarkRejected(Sr5CareerAugmentationPending expected, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        RequireExact(expected);
        Persist(expected with { Rejection = reason }, overwrite: true);
    }

    // Only the service may request this after a fresh saved receipt lookup or recorded pre-save rejection.
    public void ClearResolved(Sr5CareerAugmentationPending expected)
    {
        RequireExact(expected);
        var (owner, workspace) = Identity(expected);
        File.Delete(PathFor(owner, workspace));
        AndroidPrivateFileDurability.SyncDirectory(directory);
    }

    private void Persist(Sr5CareerAugmentationPending pending, bool overwrite)
    {
        var (owner, workspace) = Identity(pending);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, pending, Digest(pending)), Json);
        if (bytes.Length > MaximumBytes) throw new IOException("The Implant recovery command is too large.");
        Directory.CreateDirectory(directory);
        AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
        if (!overwrite && Directory.EnumerateFileSystemEntries(directory).Take(MaximumEntries).Count() >= MaximumEntries)
            throw new IOException("Implant recovery storage is full. Pending purchases have been retained.");
        var path = PathFor(owner, workspace);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                Options = FileOptions.WriteThrough, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            }))
            { stream.Write(bytes); stream.Flush(flushToDisk: true); }
            File.Move(temp, path, overwrite);
            AndroidPrivateFileDurability.SyncDirectory(directory);
            if (!Sr5CareerAugmentationIdentity.Same(Read(owner, workspace), pending))
                throw new IOException("Implant recovery readback failed. Reopen recovery before continuing.");
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private void RequireExact(Sr5CareerAugmentationPending expected)
    {
        var (owner, workspace) = Identity(expected);
        if (!Sr5CareerAugmentationIdentity.Same(Read(owner, workspace), expected))
            throw new InvalidOperationException("The Implant recovery record changed.");
    }

    private static Sr5CareerAugmentationPending? ReadPath(string path)
    {
        FileStream stream;
        try { stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        using (stream)
        {
            if (stream.Length is <= 0 or > MaximumBytes) throw new InvalidDataException("Invalid Implant recovery size.");
            byte[] bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("The Implant recovery record changed.");
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 24 });
            var envelope = document.RootElement.Deserialize<Envelope>(Json);
            if (envelope is not { Version: 1, Pending: not null }
                || envelope.Digest != Digest(envelope.Pending)
                || !SameShape(document.RootElement, JsonSerializer.SerializeToElement(envelope, Json)))
                throw new InvalidDataException("Invalid Implant recovery record. It has been retained.");
            _ = Identity(envelope.Pending);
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

    private static (Sr5CareerAugmentationOwner Owner, CharacterWorkspaceId Workspace) Identity(Sr5CareerAugmentationPending pending)
    {
        if (pending?.Command?.Binding is not { } binding) throw new InvalidDataException("Missing Implant command identity.");
        var owner = new Sr5CareerAugmentationOwner(binding.OwnerId, pending.WasTrustedLocalSingleUser);
        var workspace = new CharacterWorkspaceId(binding.WorkspaceId);
        if (string.IsNullOrWhiteSpace(owner.OwnerId) || string.IsNullOrWhiteSpace(workspace.Value)
            || !pending.Matches(owner, workspace)) throw new InvalidDataException("Invalid Implant command identity.");
        return (owner, workspace);
    }

    private string PathFor(Sr5CareerAugmentationOwner owner, CharacterWorkspaceId workspace)
        => Path.Combine(directory, Sr5CareerAugmentationIdentity.Hash(
            owner.OwnerId + "\0" + owner.IsLocalSingleUser + "\0" + workspace.Value) + ".json");
    private static string Digest(Sr5CareerAugmentationPending pending)
        => Sr5CareerAugmentationIdentity.Hash(JsonSerializer.Serialize(pending, Json));
}

// Non-Android hosts supply the same key enumeration as MAUI's Android preferences.
// Values are read only for the existing cyberware checkpoint namespace and runner.
public interface ISr5CareerCyberwareCheckpointKeys
{
    IEnumerable<string> CyberwareCheckpointKeys();
}

internal static class Sr5CareerCyberwareRecoveryAdmission
{
    internal const string Prefix = "chummer.android.sr5-career-cyberware-purchase.v1.";

    internal static string Key(Sr5CareerAugmentationOwner owner, CharacterWorkspaceId workspace)
        => Prefix + (owner.IsLocalSingleUser ? "" : "owner." + Hash(owner.OwnerId) + ".") + Hash(workspace.Value);

    internal static bool HasPending(CharacterWorkspaceId workspace, Sr5CareerAugmentationOwner? exceptOwner = null)
    {
        string suffix = Hash(workspace.Value);
        foreach (string key in Keys().Where(key => key == Prefix + suffix
            || key.StartsWith(Prefix + "owner.", StringComparison.Ordinal) && key.EndsWith("." + suffix, StringComparison.Ordinal)))
        {
            if (exceptOwner is not null && key == Key(exceptOwner, workspace)) continue;
            string payload = Preferences.Default.Get(key, string.Empty);
            // The key exists. An empty value cannot establish that the prior operation finished.
            if (string.IsNullOrEmpty(payload)) return true;
            var checkpoint = JsonSerializer.Deserialize<Sr5CareerCyberwarePurchaseCheckpoint>(payload);
            if (checkpoint?.BelongsTo(workspace) != true || !Enum.IsDefined(checkpoint.Phase))
                throw new InvalidDataException("The earlier implant purchase record needs recovery.");
            if (checkpoint.Phase is Sr5CareerCyberwarePurchasePhase.Applying
                or Sr5CareerCyberwarePurchasePhase.Applied or Sr5CareerCyberwarePurchasePhase.RecoveryUnknown)
                return true;
        }
        return false;
    }

    private static IEnumerable<string> Keys()
    {
        if (Preferences.Default is ISr5CareerCyberwareCheckpointKeys keys) return keys.CyberwareCheckpointKeys();
#if ANDROID
        var context = global::Android.App.Application.Context;
        using var preferences = context.GetSharedPreferences(
            context.PackageName + ".microsoft.maui.essentials.preferences", global::Android.Content.FileCreationMode.Private);
        return preferences?.All?.Keys.ToArray()
            ?? throw new IOException("The earlier implant purchase journal could not be checked.");
#else
        throw new PlatformNotSupportedException("The earlier implant purchase journal could not be checked.");
#endif
    }

    private static string Hash(string value) => Sr5CareerAugmentationIdentity.Hash(value).ToLowerInvariant();
}
