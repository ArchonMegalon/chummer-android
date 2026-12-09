using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;

namespace Chummer.Android.Native;

internal sealed record Sr5RccQuote(SessionRccConfigurationCommand Command,
    CharacterRccConfigurationReview Review, SessionRccConfigurationState? Before);
internal sealed record Sr5RccRead(SessionOverlaySnapshot? Snapshot, Sr5RccPending? Pending,
    SessionPlayOperationResult? Outcome, string? Message = null);

/// <summary>Single-use visible confirmation. Leaving the page never retries an uncertain write.</summary>
internal sealed class Sr5RccConfigurationFlow(SessionRccConfigurationContext context, Func<bool> current,
    Func<CancellationToken, Task<Sr5RccRead>> read,
    Func<CharacterRccConfigurationRequest, CancellationToken, Task<Sr5RccQuote>> quote,
    Func<Sr5RccQuote, Task<Sr5RccRead>> apply)
{
    internal SessionRccConfigurationContext Context => context;
    internal bool Live => context == SessionRccConfigurationContext.ManualAllocation;
    internal Sr5RccRead? State { get; private set; }
    internal Sr5RccQuote? Quote { get; private set; }
    internal bool Busy { get; private set; }
    private long _version;
    internal void CancelQuote() { _version++; Quote = null; }
    internal async Task LoadAsync(CancellationToken token)
    {
        if (Busy || !current()) return;
        CancelQuote(); long version = _version; Busy = true;
        try { var state = await read(token); if (current() && version == _version) State = state; }
        finally { Busy = false; }
    }
    internal async Task<CharacterRccConfigurationReview> ReviewAsync(CharacterRccConfigurationRequest request, CancellationToken token)
    {
        CancelQuote(); long version = _version;
        if (Busy || !current() || State?.Snapshot is null || State.Pending is not null)
            throw new InvalidOperationException("Read the saved RCC setup first.");
        var value = await quote(request, token);
        token.ThrowIfCancellationRequested();
        if (!current() || version != _version) throw new InvalidOperationException("The RCC review changed.");
        if (value.Review.CanConfigure) Quote = value;
        return value.Review;
    }
    internal async Task ConfirmAsync(Sr5RccQuote displayed)
    {
        if (Busy || !current() || !ReferenceEquals(Quote, displayed)) return;
        // Consume before awaiting. Retired controls and rapid double taps cannot dispatch again.
        CancelQuote(); Busy = true;
        try { var state = await apply(displayed); if (current()) State = state; }
        finally { Busy = false; }
    }
}
