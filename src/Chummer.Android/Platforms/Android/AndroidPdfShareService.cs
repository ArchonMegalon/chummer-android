using Android.Content;
using Android.OS;
using AndroidX.Core.Content;
using Microsoft.Maui.ApplicationModel;
using Chummer.Android.Native;
using File = System.IO.File;
using FileProvider = AndroidX.Core.Content.FileProvider;
using OperationCanceledException = System.OperationCanceledException;

namespace Chummer.Android.Platform;

public sealed class AndroidPdfShareService : IAndroidPdfShareService
{
    // One lease owns rendering, publication, handoff and cleanup. The native
    // document is completed/disposed before this lease can be released.
    private static readonly SemaphoreSlim Admission = new(1, 1);
    private static Context Context => global::Android.App.Application.Context;
    private static string Root => Path.Combine(Context.FilesDir!.AbsolutePath, "character-pdf-share");
    private static string Work => Path.Combine(Root, "work");
    private static string Published => Path.Combine(Root, "published");
    private static string Evidence => Path.Combine(Context.FilesDir!.AbsolutePath, "character-pdf-undispatched-v1");
    internal static string Authority => Context.PackageName + ".characterpdf";

    // Resolved with the startup coordinator. No resume/chooser-return cleanup.
    public AndroidPdfShareService() => _ = CleanupOnStartupAsync();

    private static async Task CleanupOnStartupAsync()
    {
        // If export already holds the gate, its admission performs the cleanup.
        // Never queue cleanup behind a living writer or the current handoff.
        if (!await Admission.WaitAsync(0)) return;
        try
        {
            await Task.Run(CleanupCache);
        }
        catch (Exception) { /* Export retries cleanup and reports failure without admitting new bytes. */ }
        finally { Admission.Release(); }
    }

    public async Task<bool> ShareHtmlAsPdfAsync(string html, Func<bool> isOriginalContextCurrent,
        Func<IDisposable?> acquireOriginalOwnerLease,
        CancellationToken cancellationToken)
    {
        if (!await Admission.WaitAsync(0, cancellationToken))
            throw new CharacterPdfShareException(CharacterPdfShareFailure.Busy,
                "Another PDF is still finishing. Please try again shortly.");
        string id = CharacterPdfSharePolicy.RecoverablePublicationPrefix + Guid.NewGuid().ToString("N");
        string jobDirectory = Path.Combine(Work, id);
        string partial = Path.Combine(jobDirectory, "sheet.part");
        string published = Path.Combine(Published, id + ".pdf");
        bool uncertainOrDispatched = false;
        bool publicationOwned = false;
        Action? restoreUndispatched = null;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        CancellationToken token = deadline.Token;
        async Task CheckAsync() => await MainThread.InvokeOnMainThreadAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            if (!isOriginalContextCurrent()) throw new OperationCanceledException();
        });
        try
        {
            await CheckAsync();
            await Task.Run(() => { PrepareCapacity(); Directory.CreateDirectory(jobDirectory); }, token);
            await CheckAsync();
            // No cancellation-raced wait: the gate remains held until the same
            // worker has finished or disposed every synchronous native resource.
            await Task.Run(() => AndroidNativePdfRenderer.Render(html, partial, token), token);
            await CheckAsync();
            await Task.Run(() =>
            {
                using (var stream = File.OpenRead(partial)) CharacterPdfSharePolicy.ValidatePdf(stream);
                // Header/EOF alone are insufficient: require the native PDF parser to
                // accept at least one page before ever exposing this file to a recipient.
                using var file = new Java.IO.File(partial);
                using var descriptor = ParcelFileDescriptor.Open(file, ParcelFileMode.ReadOnly)!;
                bool rendererOwnsDescriptor = false;
                try
                {
                    using var pdf = new global::Android.Graphics.Pdf.PdfRenderer(descriptor);
                    rendererOwnsDescriptor = true;
                    try
                    {
                        if (pdf.PageCount < 1 || pdf.PageCount > CanonicalPdfLimits.Pages)
                            throw new InvalidDataException("The PDF contained an invalid page count.");
                        for (int index = 0; index < pdf.PageCount; index++)
                        {
                            token.ThrowIfCancellationRequested();
                            using var page = pdf.OpenPage(index);
                            try
                            {
                                if (page.Width <= 0 || page.Height <= 0)
                                    throw new InvalidDataException("The PDF contained an invalid page.");
                            }
                            finally { page.Close(); }
                        }
                    }
                    finally { pdf.Close(); } // PdfRenderer owns/closes the descriptor on success.
                }
                finally { if (!rendererOwnsDescriptor) descriptor.Close(); }
            }, token);
            await CheckAsync();
            // Rename on the same filesystem is atomic. Published files are immutable;
            // their publication timestamp survives process death without a permanent pin.
            await Task.Run(() =>
            {
                File.SetLastWriteTimeUtc(partial, DateTime.UtcNow);
                restoreUndispatched = CharacterPdfSharePolicy.CreateUndispatchedPublicationEvidence(
                    Evidence, published, partial, AndroidPrivateFileDurability.SyncDirectory);
                File.Move(partial, published);
                publicationOwned = true;
                AndroidPrivateFileDurability.SyncDirectory(Published);
                AndroidPrivateFileDurability.SyncDirectory(jobDirectory);
            }, token);
            await CheckAsync();
            // The cache lease remains held. Never block the UI or owner lease on fsync.
            await Task.Run(() => CharacterPdfSharePolicy.DisarmUndispatchedPublicationEvidence(
                Evidence, published, AndroidPrivateFileDurability.SyncDirectory), token);
            return await MainThread.InvokeOnMainThreadAsync(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!isOriginalContextCurrent()) throw new OperationCanceledException();
                var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
                if (activity is null || activity.IsFinishing || activity.IsDestroyed)
                    throw new CharacterPdfShareException(CharacterPdfShareFailure.ChooserUnavailable,
                        "Return to the sheet and try sharing again.");
                using var file = new Java.IO.File(published);
                using var uri = FileProvider.GetUriForFile(Context, Authority, file);
                using var send = new Intent(Intent.ActionSend);
                send.SetType("application/pdf");
                send.PutExtra(Intent.ExtraStream, uri);
                send.ClipData = ClipData.NewRawUri(PhoneStrings.Get(
                    "CharacterPdfDocumentLabel", "Character sheet PDF"), uri);
                send.AddFlags(ActivityFlags.GrantReadUriPermission);
                using var chooser = Intent.CreateChooser(send, PhoneStrings.Get(
                    "CharacterPdfShareAction", "Share character sheet PDF"));
                chooser!.ClipData = send.ClipData;
                chooser.AddFlags(ActivityFlags.GrantReadUriPermission);
                // No await or queue between the final context check and native launch.
                using var ownerLease = acquireOriginalOwnerLease();
                if (ownerLease is null) throw new OperationCanceledException();
                CharacterPdfSharePolicy.DispatchChooser(() =>
                {
                    try { activity.StartActivity(chooser); }
                    catch (global::Android.Content.ActivityNotFoundException)
                    {
                        throw new CharacterPdfShareException(CharacterPdfShareFailure.ChooserUnavailable,
                            "Return to the sheet and try sharing again.");
                    }
                }, ref uncertainOrDispatched, () =>
                {
                    token.ThrowIfCancellationRequested();
                    if (!isOriginalContextCurrent()) throw new OperationCanceledException();
                });
                return true; // Chooser opened; delivery is neither observed nor claimed.
            });
        }
        finally
        {
            try
            {
                await Task.Run(() => CharacterPdfSharePolicy.CleanupFinishedExport(
                    () => RemoveJobDirectory(jobDirectory), published, uncertainOrDispatched || !publicationOwned,
                    () =>
                    {
                        restoreUndispatched!();
                        CharacterPdfSharePolicy.CleanupUndispatchedPublications(
                            Published, Evidence, AndroidPrivateFileDurability.SyncDirectory);
                    }));
            }
            catch (IOException) { /* Next admission retries cleanup before reserving bytes. */ }
            catch (UnauthorizedAccessException) { /* Capacity cleanup fails closed. */ }
            finally { Admission.Release(); }
        }
    }

    private static void RemoveJobDirectory(string directory)
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private static void PrepareCapacity()
    {
        CleanupCache();
        int count = 0;
        long bytes = 0;
        foreach (var file in new DirectoryInfo(Published).EnumerateFiles())
        {
            count++;
            // Fail before adding a value that could overflow; reserve the full
            // bounded render while this process-wide admission lease is held.
            if (file.Length > CharacterPdfSharePolicy.MaximumCacheBytes - bytes)
                throw new CharacterPdfShareException(CharacterPdfShareFailure.Capacity, CharacterPdfSharePolicy.CapacityNotice);
            bytes += file.Length;
            if (!CharacterPdfSharePolicy.HasCapacity(count, bytes))
                throw new CharacterPdfShareException(CharacterPdfShareFailure.Capacity, CharacterPdfSharePolicy.CapacityNotice);
        }
    }

    private static void CleanupCache()
    {
        Directory.CreateDirectory(Work);
        Directory.CreateDirectory(Published);
        // Only called with Admission held, before creating a new job. No active
        // generation/current handoff can overlap this scan, even during startup.
        // Interrupted work was never shared and needs no grace period.
        try
        {
            foreach (string file in Directory.EnumerateFiles(Work)) File.Delete(file);
            foreach (string directory in Directory.EnumerateDirectories(Work)) RemoveJobDirectory(directory);
        }
        finally
        {
            CharacterPdfSharePolicy.CleanupUndispatchedPublications(
                Published, Evidence, AndroidPrivateFileDurability.SyncDirectory);
        }
        CharacterPdfSharePolicy.CleanupExpiredFiles(Published, DateTimeOffset.UtcNow, RetireExpiredFile);
    }

    private static void RetireExpiredFile(string path)
    {
        using var file = new Java.IO.File(path);
        using var uri = FileProvider.GetUriForFile(Context, Authority, file);
        Context.RevokeUriPermission(uri, ActivityFlags.GrantReadUriPermission);
        // Expired unopened links may stop working. Unlink without truncation
        // preserves already-open reader FDs where Android supports that lifetime.
        File.Delete(path);
    }

}
