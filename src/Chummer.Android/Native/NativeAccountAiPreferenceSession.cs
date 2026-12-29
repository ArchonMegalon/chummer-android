using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Run.Contracts.Community;

namespace Chummer.Android.Native;

// The account preference is separate from per-question disclosure/AI consent.
// No constructor/read/recovery writes, no default-enabling client assumption.
internal sealed class NativeAccountAiPreferenceSession(IAndroidAccountAiPreferenceTransport transport,
    OwnerContextStamp owner, Func<bool> current,
    Func<NativeAccountAiPreferenceSession, AccountAiPreferenceDto, bool>? observe = null)
{
    private AccountAiPreferenceDto? _preference;
    private bool _busy;
    internal AccountAiPreferenceDto? Preference => IsCurrent ? _preference : null;
    internal bool IsCurrent
    {
        get
        {
            if (owner.IsValid && current()) return true;
            _preference = null;
            return false;
        }
    }

    internal async Task<AndroidAccountAiPreferenceResult> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (_busy || !IsCurrent) return new("stale");
        _busy = true; _preference = null;
        try { return await ReloadAsync(cancellationToken); }
        finally { _busy = false; }
    }

    internal async Task<AndroidAccountAiPreferenceResult> SetAsync(bool enabled)
    {
        if (_busy || !IsCurrent || _preference is not { } before) return new("stale");
        _busy = true; _preference = null;
        try
        {
            var result = await transport.UpdateAiPreferenceAsync(owner,
                new(enabled, before.Revision, before.RevisionId), () => IsCurrent);
            if (!IsCurrent) return new("stale");
            if (result.Status is "conflict" or "outcome-unknown")
            {
                // Observe the winner/possible commit. Never replay the toggle.
                var reloaded = await ReloadAsync();
                return reloaded.Status == "ready" ? reloaded with { Status = result.Status } : reloaded;
            }
            return Accept(result);
        }
        finally { _busy = false; }
    }

    private async Task<AndroidAccountAiPreferenceResult> ReloadAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return new("stale");
        var result = await transport.ReadAiPreferenceAsync(owner, () => IsCurrent, cancellationToken);
        if (cancellationToken.IsCancellationRequested || !IsCurrent) return new("stale");
        return Accept(result);
    }

    private AndroidAccountAiPreferenceResult Accept(AndroidAccountAiPreferenceResult result)
    {
        if (result.Status == "ready" && result.Preference is { } value)
        {
            if (observe?.Invoke(this, value) == false) return new("stale");
            _preference = value;
        }
        return result;
    }
}
