using System.Text;
using System.Xml.Linq;

namespace FreeW.Core.IO;

/// <summary>ODF 1.3 §6.1.2 literal whitespace processing across supported inline descendants.</summary>
internal static class OdtParagraphWhitespace
{
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";

    public static void Normalize(XElement paragraph)
    {
        var outputs = new List<(XText Node, StringBuilder Value)>();
        StringBuilder? pendingSpace = null;
        var hasContent = false;
        foreach (var node in InlineNodes(paragraph))
        {
            if (node is XText literal)
            {
                var value = new StringBuilder(); outputs.Add((literal, value));
                foreach (var character in literal.Value)
                {
                    // NBSP and other Unicode characters are literal content, never .Trim()/\s targets.
                    if (character is ' ' or '\t' or '\r' or '\n')
                    {
                        if (hasContent) pendingSpace ??= value;
                    }
                    else
                    {
                        pendingSpace?.Append(' '); pendingSpace = null;
                        value.Append(character); hasContent = true;
                    }
                }
            }
            else
            {
                // Explicit whitespace and supported inline objects are content tokens. Flush a
                // preceding separator, without descending into note bodies or image data.
                pendingSpace?.Append(' '); pendingSpace = null; hasContent = true;
            }
        }
        // A pending literal space at paragraph end is discarded. Every surviving separator is kept
        // in its original text node, so link/style formatting boundaries do not move with collapse.
        foreach (var (node, value) in outputs) node.Value = value.ToString();
    }

    private static IEnumerable<XNode> InlineNodes(XElement container)
    {
        foreach (var node in container.Nodes())
        {
            if (node is XText) yield return node;
            else if (node is XElement element)
            {
                if (element.Name == Text + "s" || element.Name == Text + "tab" || element.Name == Text + "line-break"
                    || element.Name == Text + "note" || element.Name == Draw + "frame")
                    yield return element;
                else if (element.Name == Text + "span" || element.Name == Text + "a")
                    foreach (var child in InlineNodes(element)) yield return child;
                // Note bodies/annotations have their own paragraphs; image payload and unsupported
                // inline containers do not contribute descendant literal character data here.
            }
        }
    }
}
