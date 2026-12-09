using Android.Graphics;
using Android.Graphics.Pdf;
using Android.Text;

namespace Chummer.Android.Platform;

/// <summary>Synchronous, single-thread-owned native PDF generation; no WebView or callbacks.</summary>
internal sealed class AndroidNativePdfRenderer
{
    private const int PageWidth = 595; // A4, PDF points (72/inch).
    private const int PageHeight = 842;
    private const int Margin = 40;
    private const int Inset = 8; // Room for glyph overhang, independent of wrapping width.
    private const int ContentWidth = PageWidth - 2 * (Margin + Inset);
    private const int Bottom = PageHeight - Margin;
    private const int FragmentPad = 4;
    private readonly PdfDocument _document;
    private readonly CancellationToken _token;
    private readonly CanonicalPdfRenderBudget _budget;
    private PdfDocument.Page? _page;
    private int _y;

    private AndroidNativePdfRenderer(PdfDocument document, CancellationToken token)
    {
        _document = document;
        _token = token;
        _budget = new(token);
    }

    // The caller awaits this entire method on one worker thread, including cleanup.
    // Cancellation never abandons native work or grants admission to a successor.
    public static void Render(string html, string path, CancellationToken token)
    {
        IReadOnlyList<CanonicalPdfBlock> blocks = CanonicalPdfHtmlParser.Parse(html, token);
        token.ThrowIfCancellationRequested();
        using var document = new PdfDocument();
        var renderer = new AndroidNativePdfRenderer(document, token);
        try
        {
            foreach (CanonicalPdfBlock block in blocks)
            {
                token.ThrowIfCancellationRequested();
                renderer.DrawBlock(block);
            }
            renderer.FinishPage();
            token.ThrowIfCancellationRequested();
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var output = new BoundedPdfOutputStream(file, token);
            document.WriteTo(output);
            output.EnsureComplete();
            file.Flush(flushToDisk: true);
            token.ThrowIfCancellationRequested();
        }
        finally
        {
            // Finish the active page even on cancellation, then close on this same
            // thread. Do not check cancellation while releasing native resources.
            try { renderer.FinishPage(); }
            finally { document.Close(); }
        }
    }

    private void DrawBlock(CanonicalPdfBlock block)
    {
        bool bold = block.Kind is CanonicalPdfBlockKind.Title or CanonicalPdfBlockKind.Heading
            or CanonicalPdfBlockKind.Subheading or CanonicalPdfBlockKind.TableHeader
            or CanonicalPdfBlockKind.RowStart or CanonicalPdfBlockKind.ColumnHeading;
        float size = block.Kind switch
        {
            CanonicalPdfBlockKind.Title => 22,
            CanonicalPdfBlockKind.Heading => 16,
            CanonicalPdfBlockKind.Subheading => 12,
            _ => 10
        };
        using var paint = Paint(size, bold);
        bool firstChunk = true;
        foreach (string chunk in CanonicalPdfLayout.Chunks(CanonicalPdfLayout.NormalizeLineBreaks(block.DisplayText), _token))
        {
            _token.ThrowIfCancellationRequested();
            using var source = new Java.Lang.String(chunk);
            using var layout = Measure(source, paint);
            _budget.AddLines(layout.LineCount);
            int[] edges = LineEdges(layout);
            int first = 0;
            while (first < layout.LineCount)
            {
                _token.ThrowIfCancellationRequested();
                if (_page is null) StartPage(block, firstChunk, first);
                int remaining = Bottom - _y - 2 * FragmentPad;
                int count = CanonicalPdfLayout.FittingLineCount(edges, first, Math.Max(0, remaining), _token);
                // Keep short labels with following content when practical. Long
                // headings and values still flow across as many pages as required.
                if (firstChunk && first == 0 && bold && _y > Margin + 180
                    && remaining < Math.Min(edges[^1] + 36, 180)) count = 0;
                if (count == 0)
                {
                    FinishPage();
                    StartPage(block, firstChunk, first);
                    count = CanonicalPdfLayout.FittingLineCount(edges, first,
                        Bottom - _y - 2 * FragmentPad, _token);
                    if (count == 0) throw new InvalidDataException("A measured PDF line cannot fit on a page.");
                }
                // Re-measure the selected complete lines as a standalone fragment.
                // Drawing that fragment requires no clipping viewport and cannot
                // accidentally expose pieces of adjacent lines at a page boundary.
                for (int line = first + 1; line < first + count; line++)
                {
                    _token.ThrowIfCancellationRequested();
                    if (layout.GetParagraphDirection(line) != layout.GetParagraphDirection(first))
                    {
                        count = line - first;
                        break;
                    }
                }
                while (!TryDrawFragment(layout, chunk, paint, first, count))
                {
                    if (count > 1) { count = Math.Max(1, count / 2); continue; }
                    FinishPage();
                    StartPage(block, firstChunk, first);
                    if (!TryDrawFragment(layout, chunk, paint, first, count))
                        throw new InvalidDataException("A PDF text fragment cannot fit on a page.");
                    break;
                }
                first += count;
            }
            firstChunk = false;
        }
        _y += block.Kind is CanonicalPdfBlockKind.Heading or CanonicalPdfBlockKind.Title ? 10 : 3;
    }

    private static TextPaint Paint(float size, bool bold)
    {
        var paint = new TextPaint(global::Android.Graphics.PaintFlags.AntiAlias)
        {
            TextSize = size,
            Color = global::Android.Graphics.Color.Black
        };
        // Android's system sans family supplies script/font fallback and shaping.
        paint.SetTypeface(bold ? Typeface.DefaultBold : Typeface.Default);
        return paint;
    }

    private static StaticLayout Measure(Java.Lang.String source, TextPaint paint, bool? rightToLeft = null)
    {
        using var builder = StaticLayout.Builder.Obtain(source, 0, source.Length(), paint, ContentWidth);
        builder.SetAlignment(global::Android.Text.Layout.Alignment.AlignNormal);
        builder.SetTextDirection(rightToLeft is null ? TextDirectionHeuristics.FirststrongLtr
            : rightToLeft.Value ? TextDirectionHeuristics.Rtl : TextDirectionHeuristics.Ltr);
        builder.SetIncludePad(true);
        // API 24-27 have no fallback-font spacing switch. Keep generous spacing
        // there; actual multilingual glyph metrics still require device coverage.
        builder.SetLineSpacing(4, 1.25f);
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) builder.SetUseLineSpacingFromFallbacks(true);
        // No ellipsis and no max-lines setting: every measured line is consumed.
        StaticLayout layout = builder.Build();
        try
        {
            for (int line = 0; line < layout.LineCount; line++)
                if (!float.IsFinite(layout.GetLineMax(line)) || layout.GetLineMax(line) > ContentWidth + 1)
                    throw new InvalidDataException("A PDF text cluster cannot fit within the page width.");
            return layout;
        }
        catch { layout.Dispose(); throw; }
    }

    private int[] LineEdges(StaticLayout layout)
    {
        var edges = new int[layout.LineCount + 1];
        for (int i = 0; i < edges.Length; i++)
        {
            _token.ThrowIfCancellationRequested();
            edges[i] = layout.GetLineTop(i);
        }
        // Include the full native bottom padding on the final line.
        edges[^1] = Math.Max(edges[^1], layout.Height);
        return edges;
    }

    private bool TryDrawFragment(StaticLayout original, string chunk, TextPaint paint, int first, int count)
    {
        _token.ThrowIfCancellationRequested();
        int start = original.GetLineStart(first);
        int end = original.GetLineEnd(first + count - 1);
        // A newline terminating the last selected nonempty line is represented by
        // the line boundary itself. Keep explicit empty lines, including a final one.
        if (end > original.GetLineStart(first + count - 1) && chunk[end - 1] == '\n') end--;
        using var source = new Java.Lang.String(chunk.Substring(start, end - start));
        using var fragment = Measure(source, paint, original.GetParagraphDirection(first) < 0);
        if (fragment.Height + 2 * FragmentPad > Bottom - _y) return false;
        if (fragment.LineCount > count) _budget.AddLines(fragment.LineCount - count);
        DrawWhole(fragment);
        return true;
    }

    private void DrawWhole(StaticLayout layout)
    {
        Canvas canvas = _page!.Canvas!;
        int save = canvas.Save();
        try
        {
            // Entire measured fragments are drawn with native shaping, padding and
            // wrapping. No clip rectangle, bitmap conversion, or ellipsis is used.
            canvas.Translate(Margin + Inset, _y + FragmentPad);
            layout.Draw(canvas);
        }
        finally { canvas.RestoreToCount(save); }
        _y += layout.Height + 2 * FragmentPad;
    }

    private void StartPage(CanonicalPdfBlock block, bool firstChunk, int firstLine)
    {
        _token.ThrowIfCancellationRequested();
        using var infoBuilder = new PdfDocument.PageInfo.Builder(PageWidth, PageHeight, _budget.NextPage());
        using var info = infoBuilder.Create();
        _page = _document.StartPage(info);
        _y = Margin;
        string? heading = CanonicalPdfLayout.PageHeading(block, firstChunk, firstLine);
        if (heading is null) return;
        if (heading.Length > CanonicalPdfLimits.ChunkCharacters)
            throw new InvalidDataException("The repeated table header exceeds the text chunk limit.");
        using var paint = Paint(10, true);
        using var source = new Java.Lang.String(heading);
        using var layout = Measure(source, paint);
        _budget.AddLines(layout.LineCount); // Repeated headers also count toward the cap.
        if (layout.Height > 180) throw new InvalidDataException("The repeated table header cannot fit safely.");
        DrawWhole(layout);
        _y += 6;
    }

    private void FinishPage()
    {
        if (_page is null) return;
        PdfDocument.Page page = _page;
        _page = null;
        try { _document.FinishPage(page); }
        finally { page.Dispose(); }
    }
}
