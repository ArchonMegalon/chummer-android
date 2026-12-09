using System.Text.Json;

namespace Chummer.Android.Platform;

internal enum SuggestionFenceState { Absent, Admitted, Conflict }

// Hashes only: no prose, answers, credentials or process-local owner epochs.
// Composition must use the existing app-private NoBackupFilesDir. Never evict
// admissions to make room; a full/corrupt/unwritable store disables generation.
internal sealed class LifeModuleSuggestionFenceStore(string directory)
{
    private static readonly object Gate = new();
    private const int MaximumEntries = 256;
    private const int MaximumBytes = 64 * 1024;
    private readonly string _path = Path.IsPathFullyQualified(directory)
        ? Path.Combine(directory, "life-module-suggestion-fences-v1.json")
        : throw new ArgumentException("An absolute app-private directory is required.", nameof(directory));
    private sealed record Entry(string Scope, string Binding);
    private sealed record Document(int Version, Entry[] Entries);

    internal SuggestionFenceState Read(string scope, string binding)
    {
        lock (Gate)
        {
            var entry = Load().Entries.SingleOrDefault(e => e.Scope == scope);
            return entry is null ? SuggestionFenceState.Absent : entry.Binding == binding
                ? SuggestionFenceState.Admitted : SuggestionFenceState.Conflict;
        }
    }

    internal bool Claim(string scope, string binding)
    {
        lock (Gate)
        {
            if (!AndroidLifeModuleSuggestions.Digest(scope) || !AndroidLifeModuleSuggestions.Digest(binding)) throw new InvalidDataException();
            var document = Load();
            var existing = document.Entries.SingleOrDefault(e => e.Scope == scope);
            if (existing is not null)
            {
                if (existing.Binding != binding) throw new InvalidDataException("Suggestion binding changed.");
                return false;
            }
            if (document.Entries.Length >= MaximumEntries) throw new InvalidDataException("Suggestion inventory is full.");
            Directory.CreateDirectory(directory);
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Document(1, [.. document.Entries, new(scope, binding)]), AndroidLifeModuleSuggestions.Json);
            if (bytes.Length > MaximumBytes) throw new InvalidDataException();
            string pending = _path + ".pending";
            using (var file = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None))
            { file.Write(bytes); file.Flush(flushToDisk: true); }
            File.Move(pending, _path, overwrite: true);
            AndroidPrivateFileDurability.SyncDirectory(directory);
            return true;
        }
    }

    private Document Load()
    {
        FileStream file;
        try { file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return new(1, []); }
        catch (DirectoryNotFoundException) { return new(1, []); }
        Document? document;
        using (file)
        {
            if (file.Length > MaximumBytes) throw new InvalidDataException();
            document = JsonSerializer.Deserialize<Document>(file, AndroidLifeModuleSuggestions.Json);
        }
        if (document is not { Version: 1, Entries.Length: <= MaximumEntries }
            || document.Entries.Any(e => e is null || !AndroidLifeModuleSuggestions.Digest(e.Scope) || !AndroidLifeModuleSuggestions.Digest(e.Binding))
            || document.Entries.Select(e => e.Scope).Distinct(StringComparer.Ordinal).Count() != document.Entries.Length)
            throw new InvalidDataException("Invalid suggestion inventory.");
        return document;
    }
}
