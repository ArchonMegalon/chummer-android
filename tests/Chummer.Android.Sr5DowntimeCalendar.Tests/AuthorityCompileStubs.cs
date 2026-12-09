namespace Microsoft.Maui.Storage
{
    public interface IPreferences
    {
        string Get(string key, string fallback);
        void Set(string key, string value);
        void Remove(string key);
    }

    internal sealed class MemoryPreferences : IPreferences
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        public string Get(string key, string fallback)
            => _values.TryGetValue(key, out string? value) ? value : fallback;
        public void Set(string key, string value) => _values[key] = value;
        public void Remove(string key) => _values.Remove(key);
    }

    public static class Preferences
    {
#if DURABILITY_MODEL
        public static IPreferences Default { get; } = new global::Android.Content.PreferenceMemoryModel.MauiAdapter();
#else
        public static IPreferences Default { get; } = new MemoryPreferences();
#endif
    }
}

namespace Chummer.Android.Native
{
    // This small calendar suite exercises legacy journals, not Core receipt lookup.
    // Fail explicitly if a future case reaches the omitted coordinator binding.
    internal static class Sr5WizardReceiptRecovery
    {
        internal static bool Matches(Chummer.Contracts.Workspaces.WorkspaceWizardReceipt? receipt,
            Chummer.Contracts.Workspaces.WorkspaceWizardRequest? request, string? ownerId,
            Chummer.Contracts.Workspaces.CharacterWorkspaceId workspaceId, long currentRevision)
            => throw new NotSupportedException("Core receipt recovery requires the coordinator integration suite.");
    }

    public interface ISr5CareerCheckpointBackend
    {
        string Read();
        void Write(string payload);
        void Remove();
    }

    internal sealed class MemoryBackend : ISr5CareerCheckpointBackend
    {
        public string Payload { get; set; } = string.Empty;
        public string Read() => Payload;
        public void Write(string payload) => Payload = payload;
        public void Remove() => Payload = string.Empty;
    }

    internal sealed class FaultingRemoveBackend : ISr5CareerCheckpointBackend
    {
        public bool FailRemove { get; set; }
        public string Payload { get; private set; } = string.Empty;

        public string Read() => Payload;
        public void Write(string payload) => Payload = payload;
        public void Remove()
        {
            if (FailRemove)
                throw new InvalidOperationException("simulated durable owner release failure");
            Payload = string.Empty;
        }
    }
}
