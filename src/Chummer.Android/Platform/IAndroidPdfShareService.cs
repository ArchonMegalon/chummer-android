namespace Chummer.Android.Platform;

public enum CharacterPdfShareFailure
{
    Unavailable,
    PreparationFailed,
    Busy,
    Capacity,
    StorageFull,
    ChooserUnavailable
}

// Typed failures cross the platform boundary; user-facing copy belongs to PhoneStrings.
public sealed class CharacterPdfShareException(CharacterPdfShareFailure failure, string message)
    : InvalidOperationException(message)
{
    public CharacterPdfShareFailure Failure { get; } = failure;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
    public string? PreparationRefusalProofMarker { get; init; }
#endif
}

public interface IAndroidPdfShareService
{
    // The guard is evaluated on the UI thread after every queued platform step,
    // including immediately before StartActivity. True means chooser opened only.
    Task<bool> ShareHtmlAsPdfAsync(string html, Func<bool> isOriginalContextCurrent,
        Func<IDisposable?> acquireOriginalOwnerLease,
        CancellationToken cancellationToken);

}
