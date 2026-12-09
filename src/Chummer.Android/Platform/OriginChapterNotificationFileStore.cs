using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Run.Contracts.Community;

namespace Chummer.Android.Platform;

// The Android composition supplies Context.NoBackupFilesDir, never shared
// storage, preferences backup, or a character/export folder.
internal sealed class OriginChapterNotificationFileStore(string directory) : IOriginChapterNotificationStore
{
    private const int MaximumBytes = 5 * 1024 * 1024;
    private readonly string _path = Path.Combine(directory, "chapter-notifications-v1.json");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 24, PropertyNameCaseInsensitive = false, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
    };

    public OriginChapterNotificationDocument Load()
    {
        // File.Exists also returns false for access/IO failures. Only definite
        // absence is an empty queue; an unreadable durable queue is unknown.
        FileStream opened;
        try { opened = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return new(1, []); }
        catch (DirectoryNotFoundException) { return new(1, []); }
        using var stream = opened;
        if (stream.Length > MaximumBytes) throw new InvalidDataException("Notification queue is oversized.");
        var document = JsonSerializer.Deserialize<OriginChapterNotificationDocument>(stream, Json)
            ?? throw new InvalidDataException("Notification queue is unavailable.");
        Validate(document);
        return document;
    }

    public void Save(OriginChapterNotificationDocument document)
    {
        Validate(document);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(document, Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Notification queue is oversized.");
        Directory.CreateDirectory(directory);
        string pending = _path + ".pending";
        // One queue singleton owns the entire read/modify/write transaction.
        using (var stream = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None))
        { stream.Write(bytes); stream.Flush(flushToDisk: true); }
        File.Move(pending, _path, overwrite: true);
        AndroidPrivateFileDurability.SyncDirectory(directory);
    }

    private static void Validate(OriginChapterNotificationDocument document)
    {
        if (document.Version != 1 || document.Entries is null
            || document.Entries.Length > OriginChapterNotificationQueue.MaximumEntries)
            throw new InvalidDataException("Invalid notification queue.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in document.Entries)
        {
            if (entry is null || !OriginChapterNotificationQueue.IsToken(entry.Binding)
                || entry.OwnerKey is not { Length: > 0 and <= 256 }
                || !OriginChapterNotificationQueue.IsToken(entry.Token)
                || !tokens.Add(entry.Token) || !keys.Add(entry.OwnerKey + ":" + entry.Binding + ":" + entry.RequestId)
                || entry.CompletedTextDigest is not null && !OriginChapterNotificationQueue.IsToken(entry.CompletedTextDigest)
                || entry.DeliveredTextDigests is not { Length: <= 32 }
                || entry.DeliveredTextDigests.Any(d => !OriginChapterNotificationQueue.IsToken(d))
                || entry.DeliveredTextDigests.Distinct().Count() != entry.DeliveredTextDigests.Length
                || !OriginChapterNotificationQueue.MatchesSource(entry, OriginChapterSourceIdentity.Capture(entry.Source)))
                throw new InvalidDataException("Invalid notification registration.");
        }
    }
}
