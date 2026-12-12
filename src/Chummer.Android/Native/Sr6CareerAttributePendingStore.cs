using System.Text.Json;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// Recovery data only: a cold reopen must capture a live owner stamp and use Lookup.
// The journal can never authorize a dispatch or manufacture a receipt.
public sealed class Sr6CareerAttributePendingStore(string directory)
{
    private readonly object _sync = new();
    private sealed record Envelope(int Version, Sr6CareerAttributeCommand Command, string Digest);
    private string PathFor(string owner, CharacterWorkspaceId workspace) => Path.Combine(directory,
        Sr6CareerAttributeIntegrity.Digest(new { owner, workspace }) + ".json");

    public Sr6CareerAttributeCommand? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        lock (_sync) return ReadPath(owner.Owner.NormalizedValue, workspace);
    }

    private Sr6CareerAttributeCommand? ReadPath(string owner, CharacterWorkspaceId workspace)
    {
        string json;
        try { json = File.ReadAllText(PathFor(owner, workspace)); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        // Access failure/corruption is never interpreted as an absent operation.
        using var wire = JsonDocument.Parse(json);
        var envelope = wire.RootElement.Deserialize<Envelope>();
        if (envelope is not { Version: 1 } || !Sr6CareerAttributeIntegrity.IsConfirmed(envelope.Command)
            || envelope.Command.Quote.OwnerId != owner || envelope.Command.Quote.WorkspaceId != workspace
            || envelope.Digest != Sr6CareerAttributeIntegrity.Digest(envelope.Command)
            || !SameWire(wire.RootElement, JsonSerializer.SerializeToElement(envelope)))
            throw new InvalidDataException("Invalid SR6 attribute recovery record.");
        return envelope.Command;
    }

    private static bool SameWire(JsonElement actual, JsonElement expected)
    {
        if (actual.ValueKind != expected.ValueKind) return false;
        if (actual.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in actual.EnumerateObject())
                if (!names.Add(member.Name) || !expected.TryGetProperty(member.Name, out var value)
                    || !SameWire(member.Value, value)) return false;
            return names.Count == expected.EnumerateObject().Count();
        }
        if (actual.ValueKind == JsonValueKind.Array)
            return actual.GetArrayLength() == expected.GetArrayLength()
                && actual.EnumerateArray().Zip(expected.EnumerateArray()).All(pair => SameWire(pair.First, pair.Second));
        return JsonElement.DeepEquals(actual, expected);
    }

    public void Create(Sr6CareerAttributeCommand command)
    {
        if (!Sr6CareerAttributeIntegrity.TryFreezeCommand(command, out command))
            throw new InvalidDataException("Invalid SR6 attribute command.");
        lock (_sync)
        {
            Directory.CreateDirectory(directory);
            AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
            string path = PathFor(command.Quote.OwnerId, command.Quote.WorkspaceId);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, command, Sr6CareerAttributeIntegrity.Digest(command)));
                using (var stream = new FileStream(temporary, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                    Options = FileOptions.WriteThrough, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                })) { stream.Write(bytes); stream.Flush(flushToDisk: true); }
                File.Move(temporary, path, overwrite: false);
                AndroidPrivateFileDurability.SyncDirectory(directory);
                if (Sr6CareerAttributeIntegrity.Digest(ReadPath(command.Quote.OwnerId, command.Quote.WorkspaceId))
                    != Sr6CareerAttributeIntegrity.Digest(command)) throw new IOException("SR6 recovery readback failed.");
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    internal void ClearResolved(Sr6CareerAttributeCommand command)
    {
        lock (_sync)
        {
            if (Sr6CareerAttributeIntegrity.Digest(ReadPath(command.Quote.OwnerId, command.Quote.WorkspaceId))
                != Sr6CareerAttributeIntegrity.Digest(command)) throw new IOException("SR6 recovery record changed.");
            File.Delete(PathFor(command.Quote.OwnerId, command.Quote.WorkspaceId));
            AndroidPrivateFileDurability.SyncDirectory(directory);
        }
    }
}
