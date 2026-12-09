using System.Globalization;

namespace Chummer.Android.Platform;

// Presentation limits only. No rules, sheet values, or canonical DTOs live here.
public static class CanonicalPdfLimits
{
    public const int InputCharacters = 4 * 1024 * 1024 + 4096; // Includes the existing local policy prelude.
    public const int XmlNodes = 65536;
    public const int XmlDepth = 16;
    public const int Blocks = 16000;
    public const int Columns = 16;
    public const int HeaderCharacters = 128;
    public const int ChunkCharacters = 2048;
    public const int Lines = 32000;
    public const int Pages = 256;
    public const int OutputBytes = 16 * 1024 * 1024;
}

public enum CanonicalPdfBlockKind { Title, Heading, Subheading, Text, Field, ListItem, TableHeader, RowStart, ColumnHeading }

public sealed record CanonicalPdfRow(int TableNumber, int RowNumber, IReadOnlyList<string> Headers);

public sealed record CanonicalPdfBlock(CanonicalPdfBlockKind Kind, string Text,
    string? Label = null, CanonicalPdfRow? Row = null)
{
    public string DisplayText => Kind switch
    {
        CanonicalPdfBlockKind.Field => Label + ": " + Text,
        CanonicalPdfBlockKind.ListItem => "• " + Text,
        CanonicalPdfBlockKind.RowStart => "Row " + Row!.RowNumber.ToString(CultureInfo.InvariantCulture),
        _ => Text
    };
}

public static class CanonicalPdfLayout
{
    // StaticLayout uses LF paragraph boundaries. Keep source text intact in the
    // blocks, but represent CR and CRLF as the same visible line breaks when drawn.
    public static string NormalizeLineBreaks(string text)
        => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    // A pending RowStart paints its own label. Both page-break paths must use
    // the same progress state, including a fragment that has not yet been drawn.
    public static string? PageHeading(CanonicalPdfBlock block, bool firstChunk, int firstLine)
    {
        CanonicalPdfRow? row = block.Row;
        if (row is null || row.RowNumber == 0) return null;
        string heading = NormalizeLineBreaks(string.Join(" | ", row.Headers));
        bool pendingRowStart = block.Kind == CanonicalPdfBlockKind.RowStart && firstChunk && firstLine == 0;
        return pendingRowStart ? heading
            : heading + "\nRow " + row.RowNumber.ToString(CultureInfo.InvariantCulture) + " (continued)";
    }

    // Chunks bound every native shaping operation. Preserve all UTF-16, including
    // whitespace, and never split a surrogate pair or a grapheme cluster.
    public static IEnumerable<string> Chunks(string text, CancellationToken token)
    {
        int start = 0;
        while (start < text.Length)
        {
            token.ThrowIfCancellationRequested();
            int end = start;
            int boundary = start;
            while (end < text.Length)
            {
                token.ThrowIfCancellationRequested();
                int length = StringInfo.GetNextTextElementLength(text.AsSpan(end));
                if (length > CanonicalPdfLimits.ChunkCharacters)
                    throw new InvalidDataException("A PDF text cluster exceeds the layout limit.");
                if (end - start + length > CanonicalPdfLimits.ChunkCharacters) break;
                if (char.IsWhiteSpace(text[end])) boundary = end + length;
                end += length;
            }
            if (end < text.Length && boundary > start) end = boundary;
            yield return text.Substring(start, end - start);
            start = end;
        }
        if (text.Length == 0)
        {
            token.ThrowIfCancellationRequested();
            yield return string.Empty;
        }
    }

    // Receives measured native line edges; returns whole lines, never a clipped
    // final line. Returning zero asks the renderer for a fresh page.
    public static int FittingLineCount(IReadOnlyList<int> edges, int first, int availableHeight,
        CancellationToken token)
    {
        if (first < 0 || first >= edges.Count - 1 || availableHeight < 0)
            throw new ArgumentOutOfRangeException(nameof(first));
        int end = first;
        while (end + 1 < edges.Count)
        {
            token.ThrowIfCancellationRequested();
            if (edges[end + 1] <= edges[end]) throw new InvalidDataException("Invalid PDF line metrics.");
            if (edges[end + 1] - edges[first] > availableHeight) break;
            end++;
        }
        return end - first;
    }
}

public sealed class CanonicalPdfRenderBudget(CancellationToken token)
{
    public int PageCount { get; private set; }
    public int LineCount { get; private set; }

    public int NextPage()
    {
        token.ThrowIfCancellationRequested();
        if (PageCount >= CanonicalPdfLimits.Pages) throw new InvalidDataException("The PDF exceeds the page limit.");
        return ++PageCount;
    }

    public void AddLines(int count)
    {
        token.ThrowIfCancellationRequested();
        if (count < 0 || count > CanonicalPdfLimits.Lines - LineCount)
            throw new InvalidDataException("The PDF exceeds the line limit.");
        LineCount += count;
    }
}
