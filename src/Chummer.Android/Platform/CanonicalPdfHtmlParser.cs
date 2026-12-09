using System.Xml;
using System.Xml.Linq;

namespace Chummer.Android.Platform;

/// <summary>Strict local projection of Core's CharacterSheetHtmlFormatter body.</summary>
public sealed class CanonicalPdfHtmlParser
{
    // CharacterPdfSharePolicy.DecodeHtml currently inserts this HTML void tag.
    // Repair only this exact, known metadata tag, never body markup or arbitrary HTML.
    private const string PolicyMeta = "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; "
        + "style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-src 'none'\">";
    private readonly List<CanonicalPdfBlock> _blocks = [];
    private readonly CancellationToken _token;
    private int _tableNumber;

    private CanonicalPdfHtmlParser(CancellationToken token) => _token = token;

    public static IReadOnlyList<CanonicalPdfBlock> Parse(string html, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(html);
        token.ThrowIfCancellationRequested();
        if (html.Length == 0 || html.Length > CanonicalPdfLimits.InputCharacters)
            throw new InvalidDataException("The character sheet exceeds the native PDF input limit.");
        // HTML5's exact inert marker carries no DTD. Do not allow a subset, a
        // SYSTEM/PUBLIC identifier, or any other declaration through this exception.
        const string marker = "<!DOCTYPE html>";
        if (html.StartsWith(marker, StringComparison.Ordinal)) html = html[marker.Length..];
        int head = html.IndexOf("<head>", StringComparison.Ordinal);
        if (head >= 0 && html.AsSpan(head + 6).StartsWith(PolicyMeta, StringComparison.Ordinal))
            html = html.Insert(head + 6 + PolicyMeta.Length - 1, " /");

        try
        {
            var parser = new CanonicalPdfHtmlParser(token);
            XElement root = ReadBoundedXml(html, token);
            parser.Document(root);
            if (parser._blocks.Count == 0) throw Invalid("The body has no printable fields.");
            return parser._blocks.AsReadOnly();
        }
        catch (XmlException ex)
        {
            // Do not echo character contents or paths in exception messages.
            throw new InvalidDataException($"The character sheet is not supported well-formed XML (line {ex.LineNumber}, column {ex.LinePosition}).", ex);
        }
    }

    private static XElement ReadBoundedXml(string html, CancellationToken token)
    {
        using var input = new CancellationReader(html, token);
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = CanonicalPdfLimits.InputCharacters,
            MaxCharactersFromEntities = CanonicalPdfLimits.InputCharacters,
            IgnoreWhitespace = false,
            CheckCharacters = true
        });
        XElement? root = null;
        var parents = new Stack<XElement>();
        int nodes = 0;
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (++nodes > CanonicalPdfLimits.XmlNodes || reader.Depth > CanonicalPdfLimits.XmlDepth)
                throw Invalid("The character sheet exceeds the XML structure limit.");
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    if (reader.NamespaceURI.Length != 0 || reader.Prefix.Length != 0)
                        throw Invalid("Namespaced sheet markup is unsupported.");
                    var element = new XElement(reader.LocalName);
                    if (reader.HasAttributes)
                    {
                        while (reader.MoveToNextAttribute())
                        {
                            token.ThrowIfCancellationRequested();
                            if (++nodes > CanonicalPdfLimits.XmlNodes || reader.NamespaceURI.Length != 0 || reader.Prefix.Length != 0)
                                throw Invalid("Unsupported sheet attributes.");
                            element.Add(new XAttribute(reader.LocalName, reader.Value));
                        }
                        reader.MoveToElement();
                    }
                    if (parents.Count != 0) parents.Peek().Add(element);
                    else if (root is null) root = element;
                    else throw Invalid("Multiple sheet roots are unsupported.");
                    if (!reader.IsEmptyElement) parents.Push(element);
                    break;
                case XmlNodeType.EndElement:
                    parents.Pop();
                    break;
                case XmlNodeType.Text:
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                    if (parents.Count != 0) parents.Peek().Add(new XText(reader.Value));
                    else if (!string.IsNullOrWhiteSpace(reader.Value)) throw Invalid("Text outside the sheet.");
                    break;
                default:
                    // Includes DTD, processing instructions, comments and CDATA.
                    throw Invalid("Unsupported XML node in the character sheet.");
            }
        }
        return root ?? throw Invalid("The character sheet is empty.");
    }

    private void Document(XElement root)
    {
        Expect(root, "html");
        Attributes(root, ("lang", "en"));
        XElement[] parts = Children(root);
        if (parts.Length != 2 || parts[0].Name != "head" || parts[1].Name != "body")
            throw Invalid("Expected one head followed by one body.");
        Head(parts[0]);
        Attributes(parts[1]);
        foreach (XElement child in Children(parts[1])) Body(child);
    }

    private void Head(XElement head)
    {
        Attributes(head);
        foreach (XElement child in Children(head))
        {
            _token.ThrowIfCancellationRequested();
            switch (child.Name.LocalName)
            {
                case "title":
                    Attributes(child);
                    _ = Plain(child); // The authoritative title is the body's h1.
                    break;
                case "style":
                    Attributes(child);
                    string css = Plain(child);
                    if (css.Contains("url", StringComparison.OrdinalIgnoreCase)
                        || css.Contains("@import", StringComparison.OrdinalIgnoreCase)
                        || css.Contains("expression", StringComparison.OrdinalIgnoreCase))
                        throw Invalid("External or executable sheet styling is unsupported.");
                    break; // CSS is never executed and is never sheet authority.
                case "meta":
                    if (child.HasElements || child.Value.Length != 0) throw Invalid("Unsupported sheet metadata.");
                    if (child.Attribute("charset") is not null) Attributes(child, ("charset", "utf-8"));
                    else if ((string?)child.Attribute("name") == "viewport")
                        Attributes(child, ("name", "viewport"), ("content", "width=device-width, initial-scale=1"));
                    else if ((string?)child.Attribute("http-equiv") == "Content-Security-Policy")
                        Attributes(child, ("http-equiv", "Content-Security-Policy"),
                            ("content", "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-src 'none'"));
                    else throw Invalid("Unsupported sheet metadata.");
                    break;
                default: throw Invalid("Unsupported document head element: " + child.Name.LocalName);
            }
        }
    }

    private void Body(XElement element)
    {
        _token.ThrowIfCancellationRequested();
        switch (element.Name.LocalName)
        {
            case "section":
                Attributes(element);
                foreach (XElement child in Children(element)) Body(child);
                break;
            case "h1": case "h2": case "h3":
                Attributes(element);
                Add(new(element.Name.LocalName switch
                {
                    "h1" => CanonicalPdfBlockKind.Title,
                    "h2" => CanonicalPdfBlockKind.Heading,
                    _ => CanonicalPdfBlockKind.Subheading
                }, Plain(element)));
                break;
            case "p":
                Attributes(element, ("class", "text|availability"));
                Add(new(CanonicalPdfBlockKind.Text, Plain(element)));
                break;
            case "dl": Fields(element, null); break;
            case "table": Table(element); break;
            case "ul":
                Attributes(element);
                foreach (XElement item in Children(element))
                {
                    Expect(item, "li");
                    Attributes(item, ("class", "text"));
                    Add(new(CanonicalPdfBlockKind.ListItem, Plain(item)));
                }
                break;
            default: throw Invalid("Unsupported sheet body element: " + element.Name.LocalName);
        }
    }

    private void Fields(XElement dl, CanonicalPdfRow? row)
    {
        Attributes(dl);
        XElement[] fields = Children(dl);
        if (fields.Length % 2 != 0) throw Invalid("An unpaired definition would lose a sheet field.");
        for (int i = 0; i < fields.Length; i += 2)
        {
            _token.ThrowIfCancellationRequested();
            Expect(fields[i], "dt");
            Expect(fields[i + 1], "dd");
            Attributes(fields[i]);
            Attributes(fields[i + 1], ("class", "text"));
            Add(new(CanonicalPdfBlockKind.Field, Plain(fields[i + 1]), Plain(fields[i]), row));
        }
    }

    private void Table(XElement table)
    {
        Attributes(table, ("class", "items"));
        XElement[] parts = Children(table);
        if (parts.Length != 2 || parts[0].Name != "thead" || parts[1].Name != "tbody")
            throw Invalid("Unsupported table structure.");
        Attributes(parts[0]); Attributes(parts[1]);
        XElement[] heads = Children(parts[0]);
        if (heads.Length != 1) throw Invalid("Expected one table header row.");
        Expect(heads[0], "tr"); Attributes(heads[0]);
        XElement[] columns = Children(heads[0]);
        if (columns.Length == 0 || columns.Length > CanonicalPdfLimits.Columns)
            throw Invalid("The table exceeds the column limit.");
        var headers = new List<string>();
        foreach (XElement column in columns)
        {
            Expect(column, "th"); Attributes(column, ("scope", "col"));
            string text = Plain(column);
            if (text.Length > CanonicalPdfLimits.HeaderCharacters) throw Invalid("The table header exceeds the layout limit.");
            headers.Add(text);
        }
        IReadOnlyList<string> labels = headers.AsReadOnly();
        int number = ++_tableNumber;
        Add(new(CanonicalPdfBlockKind.TableHeader, string.Join(" | ", labels), Row: new(number, 0, labels)));
        int rowNumber = 0;
        foreach (XElement tr in Children(parts[1]))
        {
            _token.ThrowIfCancellationRequested();
            Expect(tr, "tr"); Attributes(tr);
            XElement[] cells = Children(tr);
            if (cells.Length != labels.Count) throw Invalid("Table header and cell counts differ.");
            var row = new CanonicalPdfRow(number, ++rowNumber, labels);
            Add(new(CanonicalPdfBlockKind.RowStart, string.Empty, Row: row));
            for (int c = 0; c < cells.Length; c++)
            {
                XElement cell = cells[c];
                if (cell.Name == "th") Attributes(cell, ("scope", "row"), ("class", "text"));
                else { Expect(cell, "td"); Attributes(cell, ("class", "text")); }
                Add(new(CanonicalPdfBlockKind.ColumnHeading, labels[c], Row: row));
                if (!cell.HasElements) Add(new(CanonicalPdfBlockKind.Text, Plain(cell), Row: row));
                else
                {
                    if (cell.Name != "td") throw Invalid("Unsupported row heading content.");
                    foreach (XElement content in Children(cell))
                    {
                        Expect(content, "dl");
                        Fields(content, row);
                    }
                }
            }
        }
    }

    private void Add(CanonicalPdfBlock block)
    {
        _token.ThrowIfCancellationRequested();
        if (_blocks.Count >= CanonicalPdfLimits.Blocks) throw Invalid("The sheet exceeds the PDF block limit.");
        _blocks.Add(block);
    }

    private static XElement[] Children(XElement parent)
    {
        foreach (XNode node in parent.Nodes())
            if (node is not XElement && (node is not XText text || !string.IsNullOrWhiteSpace(text.Value)))
                throw Invalid("Unexpected text between sheet elements.");
        return parent.Elements().ToArray();
    }

    private static string Plain(XElement element)
    {
        if (element.Nodes().Any(node => node is not XText))
            throw Invalid("Unsupported markup inside a sheet value.");
        return element.Value; // XML decodes references once; never HTML-decode a second time.
    }

    private static void Expect(XElement element, string name)
    {
        if (element.Name != name) throw Invalid("Expected sheet element " + name + ".");
    }

    private static void Attributes(XElement element, params (string Name, string Values)[] allowed)
    {
        foreach (XAttribute attribute in element.Attributes())
        {
            if (!allowed.Any(rule => attribute.Name == rule.Name
                && rule.Values.Split('|').Contains(attribute.Value, StringComparer.Ordinal)))
                throw Invalid("Unsupported attribute on sheet element " + element.Name.LocalName + ".");
        }
    }

    private static InvalidDataException Invalid(string message) => new(message);

    private sealed class CancellationReader(string value, CancellationToken token) : StringReader(value)
    {
        public override int Read(char[] buffer, int index, int count)
        {
            token.ThrowIfCancellationRequested();
            return base.Read(buffer, index, Math.Min(count, 4096));
        }
        public override int Read(Span<char> buffer)
        {
            token.ThrowIfCancellationRequested();
            return base.Read(buffer[..Math.Min(buffer.Length, 4096)]);
        }
    }
}
