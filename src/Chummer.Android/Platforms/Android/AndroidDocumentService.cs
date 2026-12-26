using Android.App;
using Android.Content;
using Android.Database;
using Android.Provider;
using Chummer.Android.Native;
using Microsoft.Maui.ApplicationModel;
using System.Buffers;
using System.Security.Cryptography;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
using Chummer.Android.Proof;
#endif

namespace Chummer.Android.Platform;

public sealed class AndroidDocumentService : IAndroidDocumentService
{
    public Task<AndroidDocument?> OpenAsync(CancellationToken cancellationToken)
        => OpenCoreAsync(false, cancellationToken);

    public Task<AndroidDocument?> OpenPortableRunnerAsync(CancellationToken cancellationToken)
        => OpenCoreAsync(true, cancellationToken);

    private async Task<AndroidDocument?> OpenCoreAsync(bool portable, CancellationToken cancellationToken)
    {
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        var proofOperation = Api36ProofStatePublisher.TryBeginDocumentImport();
#endif
        try
        {
            Activity activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity
                ?? throw new InvalidOperationException("No active Android activity is available.");
            Intent intent = new(Intent.ActionOpenDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("*/*");
            intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission);
            intent.PutExtra(Intent.ExtraMimeTypes, portable
                ? new[] { Chummer.Presentation.WorkspacePortableRunnerFile.MediaType, "application/octet-stream" }
                : new[] { "application/xml", "text/xml", "application/json", "application/octet-stream" });

            global::Android.Net.Uri? uri = await DocumentIntentBroker.LaunchAsync(
                activity,
                intent,
                DocumentIntentBroker.OpenRequestCode,
                cancellationToken);
            if (uri is null)
            {
                return null;
            }

            ContentResolver resolver = activity.ContentResolver
                ?? throw new IOException("Android did not provide a content resolver.");
            AndroidDocument document = await DocumentProviderWorkScheduler.RunAsync(
                token => OpenDocumentAsync(resolver, uri, portable, token),
                cancellationToken);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Api36ProofStatePublisher.TryRecordDocumentStream(proofOperation, document);
#endif
            return document;
        }
        catch (Exception error)
        {
            _ = error;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Api36ProofStatePublisher.TryRecordDocumentImportFailure(proofOperation,
                error is OperationCanceledException ? "document-open-canceled" : "document-open-failed");
#endif
            // Android providers can throw Java exceptions rather than their
            // .NET equivalents. Normalize only normal character-picker read
            // failures so the coordinator can give its allowlisted recovery.
            if (!portable && (error is Java.IO.IOException or Java.Lang.SecurityException))
                throw new IOException("Android could not read the selected character file.", error);
            throw;
        }
    }

    public Task<bool> SaveAsAsync(
        string suggestedName,
        string mediaType,
        Stream content,
        CancellationToken cancellationToken)
        => SaveAsAsync(suggestedName, mediaType, content, static () => true, cancellationToken);

    public Task<bool> SaveAsAsync(string suggestedName, string mediaType, Stream content,
        Func<bool> isOriginalContextCurrent, CancellationToken cancellationToken)
        => SaveCoreAsync(DocumentIntentBroker.CreateRequestCode, suggestedName, mediaType, content,
            isOriginalContextCurrent, cancellationToken);

    public Task<bool> SavePortableRunnerAsync(int requestCode, string suggestedName, string mediaType, Stream content,
        Func<bool> isOriginalContextCurrent, CancellationToken cancellationToken)
    {
        if (!PortableRunnerDocumentRequestCodes.Contains(requestCode)) throw new ArgumentOutOfRangeException(nameof(requestCode));
        return SaveCoreAsync(requestCode, suggestedName, mediaType, content, isOriginalContextCurrent, cancellationToken);
    }

    private async Task<bool> SaveCoreAsync(int requestCode, string suggestedName, string mediaType, Stream content,
        Func<bool> isOriginalContextCurrent, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(suggestedName);
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(isOriginalContextCurrent);
        EnsureOutputCurrent(isOriginalContextCurrent, cancellationToken);

        Activity activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity
            ?? throw new InvalidOperationException("No active Android activity is available.");
        Intent intent = new(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType(mediaType);
        intent.PutExtra(Intent.ExtraTitle, suggestedName);
        intent.AddFlags(
            ActivityFlags.GrantReadUriPermission
            | ActivityFlags.GrantWriteUriPermission
            | ActivityFlags.GrantPersistableUriPermission);

        global::Android.Net.Uri? uri = await DocumentIntentBroker.LaunchAsync(
            activity,
            intent,
            requestCode,
            cancellationToken);
        if (uri is null)
        {
            return false;
        }

        EnsureOutputCurrent(isOriginalContextCurrent, cancellationToken);
        ContentResolver resolver = activity.ContentResolver
            ?? throw new IOException("Android did not provide a content resolver.");
        await DocumentProviderWorkScheduler.RunAsync(
            token => WriteDocumentAsync(resolver, uri, content, isOriginalContextCurrent, token),
            cancellationToken);
        return true;
    }

    private static async Task<AndroidDocument> OpenDocumentAsync(
        ContentResolver resolver,
        global::Android.Net.Uri uri,
        bool portable,
        CancellationToken cancellationToken)
    {
        TryPersistDocumentGrant(resolver, uri, ActivityFlags.GrantReadUriPermission);
        await using Stream source = resolver.OpenInputStream(uri)
            ?? throw new IOException("Android did not provide a readable document stream.");
        byte[] content = portable
            ? await ReadBoundedAsync(source, Chummer.Presentation.WorkspacePortableRunnerFile.MaximumFileBytes, cancellationToken).ConfigureAwait(false)
            : await AndroidCharacterDocumentReader.ReadAsync(source, cancellationToken).ConfigureAwait(false);
        return new AndroidDocument(
            ResolveDisplayName(resolver, uri) ?? "Chummer document",
            uri.ToString() ?? string.Empty,
            resolver.GetType(uri),
            content);
    }

    private static async Task WriteDocumentAsync(
        ContentResolver resolver,
        global::Android.Net.Uri uri,
        Stream content,
        Func<bool> isOriginalContextCurrent,
        CancellationToken cancellationToken)
    {
        // A canceled/stale picker must not even truncate the selected document.
        EnsureOutputCurrent(isOriginalContextCurrent, cancellationToken);
        TryPersistDocumentGrant(
            resolver,
            uri,
            ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        await using Stream destination = resolver.OpenOutputStream(uri, "wt")
            ?? throw new IOException("Android did not provide a writable document stream.");
        byte[] buffer = ArrayPool<byte>.Shared.Rent(32 * 1024);
        try
        {
            while (true)
            {
                EnsureOutputCurrent(isOriginalContextCurrent, cancellationToken);
                int read = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                EnsureOutputCurrent(isOriginalContextCurrent, cancellationToken);
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
            ArrayPool<byte>.Shared.Return(buffer, clearArray: false);
        }
        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void EnsureOutputCurrent(Func<bool> isCurrent, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!isCurrent()) throw new OperationCanceledException("The original output context changed.");
    }

    private static string? ResolveDisplayName(
        ContentResolver resolver,
        global::Android.Net.Uri uri)
    {
        using ICursor? cursor = resolver.Query(uri, [IOpenableColumns.DisplayName], null, null, null);
        if (cursor is null || !cursor.MoveToFirst())
        {
            return null;
        }

        int index = cursor.GetColumnIndex(IOpenableColumns.DisplayName);
        return index >= 0 ? cursor.GetString(index) : null;
    }

    private static void TryPersistDocumentGrant(
        ContentResolver resolver,
        global::Android.Net.Uri uri,
        ActivityFlags flags)
    {
        try
        {
            resolver.TakePersistableUriPermission(uri, flags);
        }
        catch (Java.Lang.SecurityException)
        {
            // Some conforming document providers grant access only for the active intent.
            // Import/save still succeeds through that temporary grant; persistence is optional.
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream source, int maximumBytes, CancellationToken cancellationToken)
    {
        using MemoryStream destination = new();
        byte[] buffer = ArrayPool<byte>.Shared.Rent(32 * 1024);
        try
        {
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                if (destination.Length + read > maximumBytes)
                {
                    throw new IOException("The selected file exceeds the size limit for this import format.");
                }

                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            return destination.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
            ArrayPool<byte>.Shared.Return(buffer, clearArray: false);
            if (destination.TryGetBuffer(out ArraySegment<byte> importedBytes))
            {
                CryptographicOperations.ZeroMemory(importedBytes.AsSpan(0, checked((int)destination.Length)));
            }
        }
    }
}
