using System.Text.Json;

namespace Chummer.Android.Platform;

// NoBackup only; never character/export data. Tombstones survive revocation and
// each grant has its own identity, even when the story/preference is unchanged.
internal sealed class LifeModuleSuggestionConsentStore(string directory)
{
    internal const string DisclosureVersion = "life-suggestions-1minai/v1";
    private static readonly object Gate = new();
    private const int MaximumEntries = 256;
    private const int MaximumBytes = 128 * 1024;
    private readonly string _path = Path.IsPathFullyQualified(directory)
        ? Path.Combine(directory, "life-module-suggestion-consent-v1.json")
        : throw new ArgumentException("An absolute app-private directory is required.", nameof(directory));
    private bool _unresolved;
    internal sealed record Intent(Guid Epoch, long Revision);
    internal sealed record Grant(Guid Epoch, long Revision, Guid Id);
    private sealed record Entry(string Key, long Revision, string? Binding, Guid? GrantId);
    private sealed record Document(int Version, string Disclosure, string? Account, Guid Epoch, Entry[] Entries);
    private sealed record LegacyEntry(string Key, string Binding);
    private sealed record LegacyDocument(int Version, string Disclosure, string? Account, LegacyEntry[] Entries);
    private static Document Empty(string? account) => new(2, DisclosureVersion, account, Guid.NewGuid(), []);

    // Optional consent storage cannot throw into account credential cleanup.
    // A failed transition latches denial. A later transition or explicit local
    // revoke can reconcile it only by durably replacing ALL previous grants.
    internal bool BindAccount(string? account)
    {
        lock (Gate)
        {
            bool reset = _unresolved;
            _unresolved = true;
            try
            {
                if (account is not null && !AndroidLifeModuleSuggestions.Digest(account)) throw new InvalidDataException();
                var document = reset ? Empty(account) : Load();
                if (reset || document.Version != 2 || document.Account != account || document.Disclosure != DisclosureVersion)
                    Save(Empty(account));
                _unresolved = false;
                return true;
            }
            catch (Exception error) when (StorageFailure(error)) { return false; }
        }
    }

    internal Intent CaptureIntent(string account, string key) => Guard(() =>
    {
        var document = RequireDocument(account, key);
        return new Intent(document.Epoch, Find(document, key)?.Revision ?? 0);
    });

    // The token was captured synchronously before any preference await. Reads
    // also use CAS: an older read cannot invalidate or adopt a newer grant.
    internal bool TryResolve(string account, string key, string binding, Intent intent,
        bool acknowledge, bool enabled, out Grant? grant)
    {
        Grant? resolved = null;
        bool current = Guard(() =>
        {
            if (!AndroidLifeModuleSuggestions.Digest(binding)) throw new InvalidDataException();
            var document = RequireDocument(account, key);
            var entry = Find(document, key);
            if (document.Epoch != intent.Epoch || (entry?.Revision ?? 0) != intent.Revision) return false;
            if (enabled && acknowledge)
            {
                entry = new(key, Next(entry), binding, Guid.NewGuid());
                Replace(document, entry);
            }
            else if (!enabled || entry?.Binding is { } previous && previous != binding)
            {
                Replace(document, new(key, Next(entry), null, null));
                return true;
            }
            if (entry is { GrantId: { } id } && entry.Binding == binding)
                resolved = new(document.Epoch, entry.Revision, id);
            return true;
        });
        grant = resolved;
        return current;
    }

    internal void Revoke(string account, string key) => Guard(() =>
    {
        Validate(account, key);
        bool reset = _unresolved;
        _unresolved = true; // Deny in this process even if reading/saving fails.
        var document = reset ? Empty(account) : Load();
        if (document.Account != account) throw new InvalidDataException("Suggestion account changed.");
        if (document.Version != 2 || document.Disclosure != DisclosureVersion) document = Empty(account);
        Replace(document, new(key, Next(Find(document, key)), null, null));
        _unresolved = false;
        return true;
    });

    // Continuations never mutate consent and must match the exact issued grant.
    internal bool Matches(string account, string key, string binding, Grant grant)
    {
        try
        {
            return Guard(() =>
            {
                var document = RequireDocument(account, key);
                var entry = Find(document, key);
                return document.Epoch == grant.Epoch && entry is not null && entry.Revision == grant.Revision
                    && entry.GrantId == grant.Id && entry.Binding == binding;
            });
        }
        catch (Exception error) when (StorageFailure(error)) { return false; }
    }

    private T Guard<T>(Func<T> action)
    {
        lock (Gate)
        {
            try { return action(); }
            catch (Exception error) when (StorageFailure(error)) { _unresolved = true; throw; }
        }
    }
    internal static bool StorageFailure(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidOperationException or ArgumentException or JsonException or NotSupportedException or System.Security.SecurityException;
    private Document RequireDocument(string account, string key)
    {
        Validate(account, key);
        if (_unresolved) throw new IOException("Suggestion consent needs local reconciliation.");
        var document = Load();
        if (document.Version != 2 || document.Account != account || document.Disclosure != DisclosureVersion)
            throw new InvalidDataException("Suggestion consent needs local reconciliation.");
        return document;
    }
    private static Entry? Find(Document document, string key) => document.Entries.SingleOrDefault(e => e.Key == key);
    private static long Next(Entry? entry)
    {
        if (entry?.Revision == long.MaxValue) throw new InvalidDataException("Consent revision exhausted.");
        return (entry?.Revision ?? 0) + 1;
    }
    private void Replace(Document document, Entry entry)
    {
        var retained = document.Entries.Where(e => e.Key != entry.Key).ToArray();
        if (retained.Length >= MaximumEntries) throw new InvalidDataException("Consent inventory is full.");
        Save(document with { Entries = [.. retained, entry] });
    }
    private static void Validate(string account, string key)
    {
        if (!AndroidLifeModuleSuggestions.Digest(account) || !AndroidLifeModuleSuggestions.Digest(key)) throw new InvalidDataException();
    }
    private Document Load()
    {
        FileStream file;
        try { file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return Empty(null); }
        catch (DirectoryNotFoundException) { return Empty(null); }
        using (file)
        {
            if (file.Length > MaximumBytes) throw new InvalidDataException();
            using var json = JsonDocument.Parse(file);
            if (!json.RootElement.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out int schemaVersion)) throw new InvalidDataException();
            // Old records contain neither tombstones nor grant identity. They
            // require a new explicit opt-in; no legacy grant is upgraded.
            if (schemaVersion == 1)
            {
                var legacy = json.RootElement.Deserialize<LegacyDocument>(AndroidLifeModuleSuggestions.Json);
                if (legacy is not { Entries.Length: <= MaximumEntries }
                    || legacy.Account is not null && !AndroidLifeModuleSuggestions.Digest(legacy.Account)) throw new InvalidDataException();
                return Empty(legacy.Account) with { Version = 1 };
            }
            var document = json.RootElement.Deserialize<Document>(AndroidLifeModuleSuggestions.Json);
            if (document is not { Version: 2, Entries.Length: <= MaximumEntries } || document.Epoch == Guid.Empty
                || document.Account is not null && !AndroidLifeModuleSuggestions.Digest(document.Account)
                || document.Entries.Any(e => e is null || !AndroidLifeModuleSuggestions.Digest(e.Key) || e.Revision <= 0
                    || (e.Binding is null) != (e.GrantId is null) || e.GrantId == Guid.Empty
                    || e.Binding is not null && !AndroidLifeModuleSuggestions.Digest(e.Binding))
                || document.Entries.Select(e => e.Key).Distinct(StringComparer.Ordinal).Count() != document.Entries.Length)
                throw new InvalidDataException("Invalid suggestion consent.");
            return document;
        }
    }
    private void Save(Document document)
    {
        Directory.CreateDirectory(directory);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(document, AndroidLifeModuleSuggestions.Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException();
        string pending = _path + ".pending";
        using (var file = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None))
        { file.Write(bytes); file.Flush(flushToDisk: true); }
        File.Move(pending, _path, overwrite: true);
        AndroidPrivateFileDurability.SyncDirectory(directory);
    }
}
