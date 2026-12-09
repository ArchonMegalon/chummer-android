// Test-only adapter: MAUI Apply and Android Commit have separate modeled effects.
namespace Microsoft.Maui.Storage
{
    public interface IPreferences
    {
        string Get(string key, string fallback);
        void Set(string key, string value);
        void Remove(string key);
    }
    public static class Preferences
    {
        public static IPreferences Default { get; } = new global::Android.Content.PreferenceMemoryModel.MauiAdapter();
    }
}
