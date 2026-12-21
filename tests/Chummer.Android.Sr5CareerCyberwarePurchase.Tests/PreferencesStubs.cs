using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// Test-only platform/owner-key seams. The actual production checkpoint codec
// and service are source-linked; this harness does not test owner admission.
public sealed class CareerCommerceOwnerAdmission
{
    public string CheckpointKey(string prefix, CharacterWorkspaceId workspace) => prefix + workspace.Value;
}

internal static class Preferences
{
    internal static MemoryPreferences Default { get; set; } = new();
}

internal sealed class MemoryPreferences
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    internal int Writes { get; private set; }
    internal int Removes { get; private set; }

    public bool ContainsKey(string key) => _values.ContainsKey(key);
    public string Get(string key, string fallback) => _values.GetValueOrDefault(key, fallback);
    public void Set(string key, string value)
    {
        _values[key] = value;
        Writes++;
    }
    public void Remove(string key)
    {
        _values.Remove(key);
        Removes++;
    }
}
