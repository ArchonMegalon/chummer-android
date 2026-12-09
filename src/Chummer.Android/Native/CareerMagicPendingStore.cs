using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// Recorded provenance only. In particular, the local-user marker is DATA, never a
// capability. There is deliberately no conversion back to OwnerScope/OwnerContextStamp.
// Preserve the Version 1 wire shape/order so already-written recovery intents keep
// their exact digest and operation identity without a migration or a new dispatch.
public sealed record CareerMagicRecordedScope(
    [property: JsonPropertyOrder(0)] string Value,
    [property: JsonPropertyName("IsLocalSingleUser"), JsonPropertyOrder(3)] bool WasTrustedLocalSingleUser)
{
    [JsonPropertyOrder(1)]
    public string NormalizedValue => string.IsNullOrWhiteSpace(Value) ? "" : Value.Trim().ToLowerInvariant();
    [JsonPropertyOrder(2)]
    public bool UsesLocalSingleUserValue => NormalizedValue == OwnerScope.LocalSingleUser.NormalizedValue;
}

public sealed record CareerMagicRecordedOwner(
    CareerMagicRecordedScope Owner, string AuthorityInstanceId, long TransitionRevision)
{
    public bool IsValid => Owner is not null && !string.IsNullOrWhiteSpace(Owner.Value)
        && !string.IsNullOrWhiteSpace(AuthorityInstanceId) && TransitionRevision >= 0
        && (!Owner.WasTrustedLocalSingleUser || Owner.UsesLocalSingleUserValue);

    public static CareerMagicRecordedOwner Capture(OwnerContextStamp live) => new(
        new(live.Owner.Value, live.Owner.IsLocalSingleUser), live.AuthorityInstanceId, live.TransitionRevision);
}

// Recovery intent is durable BEFORE dispatch. Only canonical receipt lookup resolves it.
// This is not transaction authority and is never used to reconstruct or edit runner XML.
[method: JsonConstructor]
public sealed record CareerMagicPending(CareerMagicRecordedOwner IssuedOwner, CharacterCareerPowerPlan? Power,
    CharacterCareerInitiationPlan? Initiation)
{
    public CareerMagicPending(OwnerContextStamp issuedOwner, CharacterCareerPowerPlan? power,
        CharacterCareerInitiationPlan? initiation)
        : this(CareerMagicRecordedOwner.Capture(issuedOwner), power, initiation) { }

    public string OwnerId => Power?.OwnerId ?? Initiation?.OwnerId ?? "";
    public string WorkspaceId => Power?.WorkspaceId ?? Initiation?.WorkspaceId ?? "";
    public Guid Operation => Power?.Command.TransactionId ?? Initiation?.TransactionId ?? Guid.Empty;
    public long TargetRevision => Power?.TargetWorkspaceRevision ?? Initiation?.TargetWorkspaceRevision ?? 0;
    public bool IsValid => IssuedOwner is { IsValid: true } && IssuedOwner.Owner.NormalizedValue == OwnerId
        && ((Power is not null && Initiation is null && Chummer.Application.Characters.CharacterCareerPowerTransaction.IsValidPlan(Power))
            || (Power is null && Initiation is not null && CharacterCareerInitiationRules.IsValid(Initiation)));
}

public sealed class CareerMagicPendingStore(string directory)
{
    private readonly object _sync = new();
    private sealed record Envelope(int Version, CareerMagicPending Pending, string Digest);
    private string FileName(string owner, string workspace) => Path.Combine(directory,
        CharacterCareerInitiationRules.Hash(owner + "\0" + workspace) + ".json");

    public CareerMagicPending? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        lock (_sync) return ReadPath(FileName(owner.Owner.NormalizedValue, workspace.Value), owner.Owner.NormalizedValue, workspace.Value);
    }

    private static CareerMagicPending? ReadPath(string path, string owner, string workspace)
    {
        // Corruption or an unavailable directory blocks new spend. Never interpret it as no pending operation.
        string json;
        try { json = File.ReadAllText(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        // File.Exists also returns false for access errors; only an actual missing path is absence.
        using var document = JsonDocument.Parse(json);
        var envelope = document.RootElement.Deserialize<Envelope>();
        if (envelope is not { Version: 1, Pending.IsValid: true }
            || envelope.Pending.OwnerId != owner || envelope.Pending.WorkspaceId != workspace
            || CharacterCareerInitiationRules.Digest(envelope.Pending) != envelope.Digest
            || !MatchesWireShape(document.RootElement, JsonSerializer.SerializeToElement(envelope)))
            throw new InvalidDataException("Invalid Magic recovery record.");
        return envelope.Pending;
    }

    // Deserializers ignore computed properties and normally accept duplicate/unknown
    // members. Do not let contradictory aliases disappear before the digest check.
    // Property order and whitespace are not authority; exact values and member sets are.
    private static bool MatchesWireShape(JsonElement actual, JsonElement expected)
    {
        if (actual.ValueKind != expected.ValueKind) return false;
        if (actual.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in actual.EnumerateObject())
                if (!names.Add(property.Name) || !expected.TryGetProperty(property.Name, out var value)
                    || !MatchesWireShape(property.Value, value)) return false;
            return names.Count == expected.EnumerateObject().Count();
        }
        if (actual.ValueKind == JsonValueKind.Array)
        {
            if (actual.GetArrayLength() != expected.GetArrayLength()) return false;
            for (int i = 0; i < actual.GetArrayLength(); i++)
                if (!MatchesWireShape(actual[i], expected[i])) return false;
            return true;
        }
        return JsonElement.DeepEquals(actual, expected);
    }

    public void Create(CareerMagicPending pending)
    {
        if (!pending.IsValid) throw new InvalidDataException("Invalid Magic operation.");
        lock (_sync)
        {
            Directory.CreateDirectory(directory);
            AndroidPrivateFileDurability.SyncDirectory(Path.GetDirectoryName(Path.GetFullPath(directory))!);
            string path = FileName(pending.OwnerId, pending.WorkspaceId);
            if (File.Exists(path)) throw new InvalidOperationException("Magic recovery is already pending.");
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, pending, CharacterCareerInitiationRules.Digest(pending)));
                using (var stream = new FileStream(temp, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                    Options = FileOptions.WriteThrough, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                }))
                { stream.Write(bytes); stream.Flush(flushToDisk: true); }
                File.Move(temp, path, overwrite: false);
                AndroidPrivateFileDurability.SyncDirectory(directory);
                if (!CharacterCareerInitiationRules.Same(ReadPath(path, pending.OwnerId, pending.WorkspaceId), pending))
                    throw new IOException("Magic recovery readback failed.");
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    public void ClearResolved(CareerMagicPending expected)
    {
        lock (_sync)
        {
            string path = FileName(expected.OwnerId, expected.WorkspaceId);
            if (!CharacterCareerInitiationRules.Same(ReadPath(path, expected.OwnerId, expected.WorkspaceId), expected))
                throw new InvalidOperationException("Magic recovery changed.");
            File.Delete(path);
            AndroidPrivateFileDurability.SyncDirectory(directory);
        }
    }
}
