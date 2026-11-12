using System.Text;
using System.Xml;
using System.Xml.Linq;
using ModelContextProtocol;

namespace AmlMcp;

/// <summary>
/// A document opened for editing, together with the promise that the server can hand it back
/// unchanged. Editing says that everything it did not touch stays as it was, and the only way to
/// keep that promise rather than hope for it is to prove it before anything is changed: the
/// document is parsed with its whitespace intact, written out again, and compared with the bytes
/// that were read. A document that does not come back identical is refused, because editing it
/// would rewrite the whole file and nobody would see what the change really was.
///
/// What a document may bring along: a byte order mark, Windows line endings, comments, any
/// indentation, the xsi:schemaLocation the desktop editor writes. Those are restored. What it may
/// not: another encoding, a DOCTYPE (refused when it is parsed), and anything else the writer
/// cannot reproduce, such as attribute values in single quotes.
/// </summary>
public sealed class EditableDocument
{
    private const char Newline = '\n';
    private const string WindowsNewline = "\r\n";

    private readonly bool _byteOrderMark;
    private readonly bool _windowsLineEndings;

    private EditableDocument(string path, XDocument document, byte[] original, bool byteOrderMark,
        bool windowsLineEndings)
    {
        Path = path;
        Document = document;
        OriginalBytes = original;
        _byteOrderMark = byteOrderMark;
        _windowsLineEndings = windowsLineEndings;
    }

    public string Path { get; }

    public XDocument Document { get; }

    /// <summary>The bytes this document was opened from, for a caller that wants to compare.</summary>
    public byte[] OriginalBytes { get; }

    public XElement Root => Document.Root ?? throw new McpException($"'{Path}' has no root element.");

    public static EditableDocument Open(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var byteOrderMark = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = Utf8.GetString(byteOrderMark ? bytes.AsSpan(3) : bytes);

        XDocument document;
        try
        {
            using var reader = XmlReader.Create(new StringReader(text),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, CloseInput = true });
            document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException ex)
        {
            throw new McpException($"'{path}' is not well-formed XML: {ex.Message}");
        }

        // The writer emits UTF-8. Anything else would change the whole file by definition.
        if (document.Declaration?.Encoding is { Length: > 0 } declared &&
            !declared.Equals("utf-8", StringComparison.OrdinalIgnoreCase))
            throw new McpException(
                $"'{path}' declares the encoding '{declared}'. Editing writes UTF-8, so the whole file would " +
                "change. Save it as UTF-8 first.");

        var root = document.Root ?? throw new McpException($"'{path}' is empty.");
        if (root.Name.Namespace != AmlModel.C || (string?)root.Attribute("SchemaVersion") is not { } version ||
            !version.StartsWith("3.", StringComparison.Ordinal))
            throw new McpException(
                $"'{path}' is not a CAEX 3.0 document. Editing works on CAEX 3.0; a 2.15 document would have to " +
                "be converted first, and that is not a change this server makes.");

        var opened = new EditableDocument(path, document, bytes, byteOrderMark,
            text.Contains(WindowsNewline, StringComparison.Ordinal));

        var reproduced = opened.Serialize();
        if (!reproduced.AsSpan().SequenceEqual(bytes))
            throw new McpException(
                $"'{path}' cannot be reproduced byte for byte, so editing it would rewrite the whole file and the " +
                "change would be invisible in it. Nothing was written. " + Difference(bytes, reproduced) +
                " This happens with attribute values in single quotes, unusual character escapes and other " +
                "spellings the writer cannot give back.");

        return opened;
    }

    /// <summary>The document as it would be written: UTF-8, with the mark and line endings it came with.</summary>
    public byte[] Serialize()
    {
        var settings = new XmlWriterSettings
        {
            OmitXmlDeclaration = Document.Declaration is null,
            Indent = false,
            NewLineHandling = NewLineHandling.None,
            Encoding = Utf8,
        };
        // Into a stream, not a StringBuilder: a writer over text takes its declared encoding from
        // the text writer, and would announce utf-16 in a file that is UTF-8.
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, settings))
            Document.Save(writer);

        var text = Utf8.GetString(stream.ToArray());
        // A parser turns every line ending into a single newline; a document that came with Windows
        // endings gets them back, so the file is not rewritten from end to end over its line breaks.
        if (_windowsLineEndings)
            text = text.Replace(WindowsNewline, "\n", StringComparison.Ordinal)
                       .Replace("\n", WindowsNewline, StringComparison.Ordinal);

        var payload = Utf8.GetBytes(text);
        if (!_byteOrderMark) return payload;

        var withMark = new byte[payload.Length + 3];
        withMark[0] = 0xEF;
        withMark[1] = 0xBB;
        withMark[2] = 0xBF;
        payload.CopyTo(withMark, 3);
        return withMark;
    }

    /// <summary>
    /// Where two versions of the document part company, in words a person can act on. A refusal
    /// that only says "cannot be reproduced" leaves them guessing at a file of any size.
    /// </summary>
    private static string Difference(byte[] original, byte[] reproduced)
    {
        var shared = Math.Min(original.Length, reproduced.Length);
        var at = 0;
        while (at < shared && original[at] == reproduced[at]) at++;

        if (at == shared && original.Length != reproduced.Length)
            return $"The first {shared} bytes agree, then one of them ends: the file has {original.Length} " +
                   $"bytes, the document written out has {reproduced.Length}.";

        var line = 1;
        for (var i = 0; i < at; i++)
            if (original[i] == (byte)Newline) line++;

        // By far the most common reason, and the one worth naming: a document that spreads a start
        // tag over several lines. Nothing in XML keeps the whitespace between attributes, so the
        // writer puts them on one line and the tag would be reflowed.
        if (IsWhitespace(original[at]) && reproduced[at] == (byte)' ')
            return $"The file spreads a start tag over several lines, which begins on line {line}: the writer " +
                   "puts a tag's attributes on one line, so that tag would be reflowed and the change would not " +
                   "stand out. Join its attributes onto one line and try again.";

        return $"They part company at byte {at}, on line {line}: the file has {Excerpt(original, at)} and the " +
               $"document written out has {Excerpt(reproduced, at)}.";
    }

    private static bool IsWhitespace(byte value) =>
        value == (byte)' ' || value == (byte)Newline || value == (byte)'\r' || value == (byte)'\t';

    private static string Excerpt(byte[] bytes, int at)
    {
        var from = Math.Max(0, at - 12);
        var length = Math.Min(40, bytes.Length - from);
        var text = Utf8.GetString(bytes, from, length);
        return "'" + Printable(text) + "'";
    }

    /// <summary>Line breaks shown as their escapes, so an excerpt stays on one line.</summary>
    private static string Printable(string text)
    {
        var shown = new StringBuilder(text.Length);
        foreach (var character in text)
            shown.Append(character switch
            {
                '\r' => "\\r",
                '\n' => "\\n",
                '\t' => "\\t",
                _ => character.ToString(),
            });
        return shown.ToString();
    }

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
}
