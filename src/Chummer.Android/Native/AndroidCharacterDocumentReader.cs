using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace Chummer.Android.Native;

/// <summary>Decode the file transport without rewriting the stored character text.</summary>
internal static class AndroidCharacterDocumentReader
{
    // Match AndroidDocumentService's normal document limit, including non-picker callers.
    internal const int MaxDocumentBytes = 8 * 1024 * 1024;

    internal static string Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0 || bytes.Length > MaxDocumentBytes)
            throw new InvalidDataException("The character document is empty or exceeds the import limit.");

        ReadOnlySpan<byte> body = bytes;
        Encoding encoding = new UTF8Encoding(false, true);
        if (body.StartsWith(new byte[] { 0xff, 0xfe, 0, 0 })
            || body.StartsWith(new byte[] { 0, 0, 0xfe, 0xff }))
            throw new InvalidDataException("Only UTF-8 and UTF-16 character documents are supported.");
        if (body.StartsWith(new byte[] { 0xef, 0xbb, 0xbf }))
            body = body[3..];
        else if (body.StartsWith(new byte[] { 0xff, 0xfe }))
        {
            encoding = new UnicodeEncoding(false, false, true);
            body = body[2..];
        }
        else if (body.StartsWith(new byte[] { 0xfe, 0xff }))
        {
            encoding = new UnicodeEncoding(true, false, true);
            body = body[2..];
        }
        else if (HasUtf16XmlPrefix(body, bigEndian: false))
            encoding = new UnicodeEncoding(false, false, true);
        else if (HasUtf16XmlPrefix(body, bigEndian: true))
            encoding = new UnicodeEncoding(true, false, true);

        string text = encoding.GetString(body); // Strict fallbacks: never replace malformed bytes.
        byte[] roundTrip = encoding.GetBytes(text);
        try
        {
            if (!body.SequenceEqual(roundTrip))
                throw new InvalidDataException("The selected character changed bytes during decoding.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(roundTrip);
        }

        // Consume exactly one transport BOM. A second leading BOM is not XML/JSON whitespace.
        if (text.Length == 0 || text[0] == '\uFEFF')
            throw new InvalidDataException("The character document has an invalid leading marker.");

        if (text.AsSpan().TrimStart().StartsWith("<", StringComparison.Ordinal))
        {
            // Core's StringWriter exports can declare UTF-16 while transported as UTF-8.
            // The bytes above determine transport encoding; a known Unicode declaration
            // describes the retained XML text. Validate that text once, without a catch/retry
            // path, reserialization, declaration replacement or newline normalization.
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxDocumentBytes,
                MaxCharactersFromEntities = MaxDocumentBytes
            });
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.XmlDeclaration
                    && reader.GetAttribute("encoding") is { } declaration
                    && !IsUnicodeDeclaration(declaration))
                    throw new InvalidDataException("The character document declares an unsupported encoding.");
            }
        }
        else if (encoding.CodePage != Encoding.UTF8.CodePage)
            throw new InvalidDataException("Projection JSON must use UTF-8.");

        // Core retains responsibility for character/projection schema and source admission.
        return text;
    }

    private static bool HasUtf16XmlPrefix(ReadOnlySpan<byte> bytes, bool bigEndian)
        => bytes.Length >= 2 && bytes[bigEndian ? 0 : 1] == 0
            && bytes[bigEndian ? 1 : 0] is (byte)'<' or (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';

    private static bool IsUnicodeDeclaration(string declaration)
        => declaration.Equals("utf-8", StringComparison.OrdinalIgnoreCase)
            || declaration.Equals("utf-16", StringComparison.OrdinalIgnoreCase)
            || declaration.Equals("utf-16LE", StringComparison.OrdinalIgnoreCase)
            || declaration.Equals("utf-16BE", StringComparison.OrdinalIgnoreCase);
}
