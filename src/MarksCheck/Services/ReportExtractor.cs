using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using MarksCheck.Cli;
using UglyToad.PdfPig;

namespace MarksCheck.Services;

internal sealed class ExtractedText
{
    /// <summary>The main text, used for word counting.</summary>
    public string Body { get; init; } = "";

    /// <summary>Footnotes and endnotes, kept apart from the main text.</summary>
    public string Notes { get; init; } = "";

    public List<string> Warnings { get; } = new();

    public string FullText => string.IsNullOrWhiteSpace(Notes) ? Body : $"{Body.TrimEnd()}\n\n--- footnotes and endnotes ---\n{Notes}";
}

internal static partial class ReportExtractor
{
    public const string WordCountRule =
        "words are whitespace-separated tokens in the main text; headings count, while page markers, footnotes and everything from the last References or Bibliography heading onwards do not";

    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public static ExtractedText Extract(string path)
    {
        if (!File.Exists(path))
            throw MarksCheckException.MissingInput($"file not found: {path}");

        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".docx": return ExtractDocx(path);
            case ".pdf": return ExtractPdf(path);
            case ".md":
            case ".txt":
                return new ExtractedText { Body = File.ReadAllText(path, Encoding.UTF8) };
            default:
                throw MarksCheckException.Usage($"unsupported file type for {Path.GetFileName(path)}. Use .txt, .md, .docx or .pdf.");
        }
    }

    // ---- docx -------------------------------------------------------------------------------

    private static ExtractedText ExtractDocx(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var main = zip.GetEntry("word/document.xml")
                       ?? throw MarksCheckException.MissingInput($"{Path.GetFileName(path)} is not a valid .docx (no word/document.xml).");

            string body;
            using (var s = main.Open()) body = string.Join("\n", ReadParagraphs(s, "footnote", false));

            var notes = new StringBuilder();
            foreach (var (part, element) in new[] { ("word/footnotes.xml", "footnote"), ("word/endnotes.xml", "endnote") })
            {
                var entry = zip.GetEntry(part);
                if (entry is null) continue;
                using var s = entry.Open();
                foreach (var line in ReadParagraphs(s, element, true))
                    if (line.Length > 0) notes.AppendLine(line);
            }

            return new ExtractedText { Body = body, Notes = notes.ToString() };
        }
        catch (InvalidDataException)
        {
            throw MarksCheckException.MissingInput($"{Path.GetFileName(path)} could not be read as a .docx file.");
        }
    }

    /// <summary>
    /// Reads paragraphs from a WordprocessingML part with XmlReader. Heading styles become lines starting with #.
    /// When <paramref name="noteElement"/> is footnote or endnote and <paramref name="inNotes"/> is true, separator notes are skipped.
    /// </summary>
    internal static List<string> ReadParagraphs(Stream stream, string noteElement, bool inNotes)
    {
        var lines = new List<string>();
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = XmlReader.Create(stream, settings);

        var current = new StringBuilder();
        var headingLevel = 0;
        var inParagraph = false;
        var skipNote = false;

        var inText = false;

        while (reader.Read())
        {
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace)
            {
                if (inText && inParagraph) current.Append(reader.Value);
                continue;
            }

            if (reader.NamespaceURI != W) continue;

            if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "t")
            {
                inText = false;
            }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                switch (reader.LocalName)
                {
                    case "footnote" or "endnote" when inNotes && reader.LocalName == noteElement:
                        skipNote = reader.GetAttribute("type", W) is "separator" or "continuationSeparator" or "continuationNotice";
                        break;
                    case "p":
                        inParagraph = true;
                        current.Clear();
                        headingLevel = 0;
                        break;
                    case "pStyle":
                        if (inParagraph) headingLevel = HeadingLevel(reader.GetAttribute("val", W));
                        break;
                    case "t" when inParagraph:
                        inText = !reader.IsEmptyElement;
                        break;
                    case "tab" when inParagraph:
                        current.Append('\t');
                        break;
                    case "br" or "cr" when inParagraph:
                        current.Append('\n');
                        break;
                }
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "p" && inParagraph)
            {
                inParagraph = false;
                if (skipNote) continue;
                var text = current.ToString();
                lines.Add(headingLevel > 0 && text.Trim().Length > 0 ? new string('#', headingLevel) + " " + text.Trim() : text);
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == noteElement && inNotes)
            {
                skipNote = false;
            }
        }
        return lines;
    }

    private static int HeadingLevel(string? style)
    {
        if (string.IsNullOrEmpty(style)) return 0;
        if (style.Equals("Title", StringComparison.OrdinalIgnoreCase)) return 1;
        var m = HeadingStyle().Match(style);
        return m.Success ? Math.Clamp(int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 1, 6) : 0;
    }

    [GeneratedRegex(@"^heading\s*(\d)$", RegexOptions.IgnoreCase)]
    private static partial Regex HeadingStyle();

    // ---- pdf --------------------------------------------------------------------------------

    private static ExtractedText ExtractPdf(string path)
    {
        var sb = new StringBuilder();
        try
        {
            using var pdf = PdfDocument.Open(path);
            foreach (var page in pdf.GetPages())
            {
                if (page.Number > 1) sb.AppendLine();
                sb.AppendLine($"--- page {page.Number} ---");
                sb.AppendLine(page.Text);
            }
        }
        catch (Exception ex) when (ex is not MarksCheckException)
        {
            throw MarksCheckException.MissingInput($"{Path.GetFileName(path)} could not be read as a PDF ({ex.Message}).");
        }

        var result = new ExtractedText { Body = sb.ToString() };
        var letters = Regex.Replace(sb.ToString(), @"--- page \d+ ---|\s", "");
        if (letters.Length < 200)
            result.Warnings.Add("Very little text was found in this PDF. It may be a scanned image, which MarksCheck cannot read.");
        return result;
    }

    // ---- word count -------------------------------------------------------------------------

    [GeneratedRegex(@"^\s*#*\s*(\d+\.?\s*)?(references|bibliography)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ReferencesHeading();

    [GeneratedRegex(@"^\s*---.*---\s*$")]
    private static partial Regex Marker();

    public static int CountWords(string body)
    {
        var lines = body.Replace("\r\n", "\n").Split('\n');
        var end = lines.Length;
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            if (ReferencesHeading().IsMatch(lines[i])) { end = i; break; }
        }

        var count = 0;
        for (var i = 0; i < end; i++)
        {
            var line = lines[i];
            if (Marker().IsMatch(line)) continue;
            line = line.TrimStart().TrimStart('#');
            count += line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        }
        return count;
    }
}
