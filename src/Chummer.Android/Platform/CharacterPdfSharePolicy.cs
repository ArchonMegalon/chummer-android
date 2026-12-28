using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Platform;

public static class CharacterPdfSharePolicy
{
    public const int MaximumHtmlBytes = 4 * 1024 * 1024;
    public const int MaximumPdfBytes = 16 * 1024 * 1024;
    public const int MaximumPendingFiles = 8;
    public const long MaximumCacheBytes = 64L * 1024 * 1024;
    public static readonly TimeSpan ShareRetention = TimeSpan.FromDays(7);
    public const string RetentionNotice = "Temporary PDF copies can be removed after 7 days. "
        + "Unopened links may then stop working; share again to generate a new PDF.";
    public const string CapacityNotice = "PDF share storage is full. Temporary copies are kept for 7 days; "
        + "try again after older copies expire. Expired copies are removed automatically "
        + "on app startup or your next share attempt.";

    public static bool HasCapacity(int count, long bytes)
        => count >= 0 && count < MaximumPendingFiles && bytes >= 0
           && bytes <= MaximumCacheBytes - MaximumPdfBytes;

    public static CharacterPdfShareFailure ClassifyFailure(Exception error)
    {
        if (error is CharacterPdfShareException known) return known.Failure;
        // FileStream reports ENOSPC on Unix; retain the two .NET disk-full HRESULTs.
        // Never infer a category from OS/provider exception text.
        for (Exception? current = error; current is not null; current = current.InnerException)
            if (current is IOException && current.HResult is 28
                or unchecked((int)0x80070070) or unchecked((int)0x80070027))
                return CharacterPdfShareFailure.StorageFull;
        return CharacterPdfShareFailure.PreparationFailed;
    }

    // The native adapter translates ActivityNotFoundException to ChooserUnavailable.
    // That refusal proves no handoff occurred; every other dispatch failure remains
    // uncertain and must preserve the immutable publication for a possible reader.
    public static void DispatchChooser(Action startActivity, ref bool uncertainOrDispatched)
    {
        uncertainOrDispatched = true;
        try { startActivity(); }
        catch (CharacterPdfShareException error) when (error.Failure == CharacterPdfShareFailure.ChooserUnavailable)
        {
            uncertainOrDispatched = false;
            throw;
        }
    }

    // Work cleanup may fail independently of publication cleanup. A canceled or
    // stale-context export never received the seven-day share grace period.
    // Keep an uncertain/dispatched handoff intact even when work cleanup fails.
    public static void CleanupFinishedExport(Action removeWorkDirectory, string publishedPath,
        bool uncertainOrDispatched)
    {
        try { removeWorkDirectory(); }
        finally
        {
            if (!uncertainOrDispatched) File.Delete(publishedPath);
        }
    }

    // UTC wall-clock time survives process/device restarts. The file's mtime is
    // stamped at publication; reads, retries and chooser returns do not renew it.
    // An unset/future timestamp (including a clock rollback) starts a fresh grace
    // period once, persisted by cleanup, rather than pinning the file forever.
    public static DateTimeOffset NormalizeRetentionStartUtc(DateTimeOffset retainedAtUtc, DateTimeOffset nowUtc)
    {
        if (nowUtc < DateTimeOffset.UnixEpoch)
            throw new InvalidOperationException("The device date must be corrected before sharing a PDF.");
        return retainedAtUtc < DateTimeOffset.UnixEpoch || retainedAtUtc > nowUtc
            ? nowUtc.ToUniversalTime() : retainedAtUtc.ToUniversalTime();
    }

    // Caller must hold the same gate as generation/handoff for the entire scan
    // and removal. Explicit exclusions also protect callers already holding it.
    public static void CleanupExpiredFiles(string directory, DateTimeOffset nowUtc,
        Action<string> retireFile, string? activeGenerationPath = null, string? currentHandoffPath = null)
    {
        _ = NormalizeRetentionStartUtc(nowUtc, nowUtc); // Validate even an empty cache.
        foreach (string path in Directory.EnumerateFiles(directory))
        {
            if (string.Equals(path, activeGenerationPath, StringComparison.Ordinal)
                || string.Equals(path, currentHandoffPath, StringComparison.Ordinal)) continue;
            var file = new FileInfo(path);
            DateTimeOffset retainedAtUtc = file.LastWriteTimeUtc;
            DateTimeOffset normalized = NormalizeRetentionStartUtc(retainedAtUtc, nowUtc);
            if (normalized != retainedAtUtc) file.LastWriteTimeUtc = normalized.UtcDateTime;
            if (nowUtc - normalized >= ShareRetention) retireFile(path);
        }
    }

    public static string DecodeHtml(WorkspacePrintReceipt receipt)
    {
        if (!string.Equals(receipt.MimeType, "text/html", StringComparison.OrdinalIgnoreCase)
            || receipt.DocumentLength <= 0 || receipt.DocumentLength > MaximumHtmlBytes
            || receipt.ContentBase64.Length > ((MaximumHtmlBytes + 2) / 3) * 4)
            throw new InvalidDataException("The character sheet did not contain supported HTML.");
        byte[] bytes = Convert.FromBase64String(receipt.ContentBase64);
        try
        {
            if (bytes.Length != receipt.DocumentLength)
                throw new InvalidDataException("The character sheet was incomplete.");
            string html = new UTF8Encoding(false, true).GetString(bytes);
            var head = Regex.Match(html, @"<head\s*>", RegexOptions.IgnoreCase,
                TimeSpan.FromSeconds(1));
            if (!head.Success) throw new InvalidDataException("The character sheet has no document head.");
            // First policy in the document; later policies cannot loosen it. No images,
            // fonts, frames, scripts, forms, connections or other external resources.
            return html.Insert(head.Index + head.Length,
                "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; "
                + "style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-src 'none'\">"
                + "<style>@page{size:A4;margin:14mm}"
                + "html,body{width:auto!important;max-width:100%!important;overflow:visible!important}"
                + "*{box-sizing:border-box;overflow-wrap:anywhere!important;word-wrap:break-word!important}"
                + "table{width:100%!important;table-layout:fixed!important}"
                + "td,th{white-space:normal!important}pre{white-space:pre-wrap!important}"
                + "h1,h2,h3{break-after:avoid}thead{display:table-header-group}"
                + "dt{break-after:avoid;page-break-after:avoid}dd{break-before:avoid;page-break-before:avoid}"
                + "tr,section,article{break-inside:auto!important}</style>");
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static void ValidatePdf(Stream stream)
    {
        if (!stream.CanSeek || stream.Length < 256 || stream.Length > MaximumPdfBytes)
            throw new InvalidDataException("The PDF was empty or exceeded the share limit.");
        Span<byte> header = stackalloc byte[5];
        stream.Position = 0;
        stream.ReadExactly(header);
        if (!header.SequenceEqual("%PDF-"u8))
            throw new InvalidDataException("The local renderer did not produce a PDF.");
        int tailSize = (int)Math.Min(1024, stream.Length);
        byte[] tail = new byte[tailSize];
        stream.Position = stream.Length - tailSize;
        stream.ReadExactly(tail);
        if (!Encoding.ASCII.GetString(tail).TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal))
            throw new InvalidDataException("The local PDF was incomplete.");
        stream.Position = 0;
    }
}
