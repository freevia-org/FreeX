using System.Xml;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

/// <summary>Projects preserved text-based note separators for display without changing their OOXML.</summary>
public static class NoteSeparatorReader
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    // Null means use the standard rule. An empty list means an intentionally blank separator.
    public static IReadOnlyList<Paragraph>? ReadText(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        XElement root;
        try { root = XElement.Parse(xml); }
        catch (XmlException) { return null; }
        var paragraphs = new List<Paragraph>();
        var hasText = false;
        foreach (var element in root.Elements(W + "p"))
        {
            var paragraph = new Paragraph();
            if (element.Element(W + "pPr") is { } properties)
            {
                paragraph.Formatting = DocxReader.ReadParagraphFormatting(properties);
                paragraph.StyleId = properties.Element(W + "pStyle")?.Attribute(W + "val")?.Value;
            }
            foreach (var run in element.Descendants(W + "r"))
            {
                var text = string.Concat(run.Elements().Select(node => node.Name == W + "t" ? node.Value
                    : node.Name == W + "tab" ? "\t"
                    : node.Name == W + "br" || node.Name == W + "cr" ? "\n" : string.Empty));
                if (text.Length == 0) continue;
                hasText = true;
                var runProperties = run.Element(W + "rPr");
                paragraph.Runs.Add(new Run(text, DocxReader.ReadRunFormatting(runProperties))
                {
                    StyleId = runProperties?.Element(W + "rStyle")?.Attribute(W + "val")?.Value
                });
            }
            paragraphs.Add(paragraph);
        }
        if (!hasText && root.Descendants().Any(node => node.Name == W + "separator" || node.Name == W + "continuationSeparator"))
            return null;
        return hasText ? paragraphs : [];
    }
}
