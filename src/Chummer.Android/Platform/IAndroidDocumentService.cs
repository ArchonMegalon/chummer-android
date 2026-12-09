namespace Chummer.Android.Platform;

public sealed record AndroidDocument(string DisplayName, string ContentUri, string? MediaType, byte[] Content);

public interface IAndroidDocumentService
{
    Task<AndroidDocument?> OpenAsync(CancellationToken cancellationToken);
    Task<AndroidDocument?> OpenPortableRunnerAsync(CancellationToken cancellationToken)
        => Task.FromException<AndroidDocument?>(new NotSupportedException("Portable runner file selection is unavailable."));
    Task<bool> SaveAsAsync(string suggestedName, string mediaType, Stream content, CancellationToken cancellationToken);

    // Portable export uses a durable, never reused request code. A callback from
    // an earlier process must not be delivered to a later export writer.
    Task<bool> SavePortableRunnerAsync(int requestCode, string suggestedName, string mediaType, Stream content,
        Func<bool> isOriginalContextCurrent, CancellationToken cancellationToken)
        => Task.FromException<bool>(new NotSupportedException("Portable runner output is unavailable."));

    Task<bool> SaveAsAsync(string suggestedName, string mediaType, Stream content,
        Func<bool> isOriginalContextCurrent, CancellationToken cancellationToken)
        => Task.FromException<bool>(new InvalidOperationException("Context-bound document output is unavailable."));
}

public static class PortableRunnerDocumentRequestCodes
{
    public const int First = 16384;
    public const int Last = 32767;
    public static bool Contains(int code) => code is >= First and <= Last;
}
