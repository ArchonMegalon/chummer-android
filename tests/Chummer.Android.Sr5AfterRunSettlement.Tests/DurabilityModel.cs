// Managed failure model only. These are not Android bindings or device evidence.
// Apply changes memory immediately; Commit also changes memory on failure.
using System.Text.Json;

namespace Android.App
{
    public static class Application { public static object Context { get; } = new(); }
}

namespace Android.Preferences
{
    public static class PreferenceManager
    {
        public static Content.PreferenceMemoryModel Store { get; } = new();
        public static Content.ISharedPreferences GetDefaultSharedPreferences(object context)
        {
            if (!ReferenceEquals(context, App.Application.Context)) throw new InvalidOperationException();
            return Store;
        }
    }
}

namespace Android.Content
{
    public interface ISharedPreferences
    {
        string? GetString(string key, string fallback);
        PreferenceMemoryModel.Editor Edit();
    }

    public sealed class PreferenceMemoryModel : ISharedPreferences
    {
        public Dictionary<string, string> Memory { get; private set; } = new();
        public Dictionary<string, string> Disk { get; private set; } = new();
        public string? Path { get; private set; }
        public Func<string, bool, bool>? BeforeCommit { get; set; }
        public int CommitCount { get; private set; }
        public int ApplyCount { get; private set; }

        public void Open(string path)
        {
            Path = path;
            Disk = File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!
                : new();
            Memory = new(Disk);
        }

        public void PersistSetup()
        {
            Disk = new(Memory);
            if (Path is not null)
            {
                using var file = new FileStream(Path, FileMode.Create, FileAccess.Write);
                JsonSerializer.Serialize(file, Disk);
                file.Flush(flushToDisk: true);
            }
        }

        public string? GetString(string key, string fallback) => Memory.GetValueOrDefault(key, fallback);
        public Editor Edit() => new(this);

        public sealed class Editor(PreferenceMemoryModel store) : IDisposable
        {
            private string _key = string.Empty;
            private string? _value;
            public Editor PutString(string key, string value) { _key = key; _value = value; return this; }
            public Editor Remove(string key) { _key = key; _value = null; return this; }
            private void ChangeMemory()
            {
                if (_value is null) store.Memory.Remove(_key);
                else store.Memory[_key] = _value;
            }
            public void Apply() { ChangeMemory(); store.ApplyCount++; }
            public bool Commit()
            {
                ChangeMemory();
                store.CommitCount++;
                if (store.BeforeCommit?.Invoke(_key, _value is null) == false) return false;
                store.PersistSetup();
                return true;
            }
            public void Dispose() { }
        }

        public sealed class MauiAdapter : Microsoft.Maui.Storage.IPreferences
        {
            private static PreferenceMemoryModel Store => Preferences.PreferenceManager.Store;
            public string Get(string key, string fallback) => Store.GetString(key, fallback)!;
            public void Set(string key, string value) { using var e = Store.Edit(); e.PutString(key, value).Apply(); }
            public void Remove(string key) { using var e = Store.Edit(); e.Remove(key).Apply(); }
        }
    }
}
