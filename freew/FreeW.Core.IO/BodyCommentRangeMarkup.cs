using System.Xml.Linq;

namespace FreeW.Core.IO;

/// <summary>Bridges the paragraph-local run reader/writer and Word's body-level comment ranges.</summary>
internal static class BodyCommentRangeMarkup
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public static void ExpandForParagraphReader(XElement body)
    {
        string? active = null;
        foreach (var paragraph in body.Elements().ToList())
        {
            if (paragraph.Name != W + "p")
            {
                active = null;
                continue;
            }

            var inherited = active;
            foreach (var marker in paragraph.Elements().Where(e =>
                         e.Name == W + "commentRangeStart" || e.Name == W + "commentRangeEnd").ToList())
                active = marker.Name == W + "commentRangeStart" ? (string?)marker.Attribute(W + "id") : null;

            if (inherited is not null)
            {
                var start = new XElement(W + "commentRangeStart", new XAttribute(W + "id", inherited));
                if (paragraph.Element(W + "pPr") is { } properties)
                    properties.AddAfterSelf(start);
                else
                    paragraph.AddFirst(start);
            }
            if (active is not null)
                paragraph.Add(new XElement(W + "commentRangeEnd", new XAttribute(W + "id", active)));
        }
    }

    public static void JoinForBodyWriter(XElement body)
    {
        XElement? previous = null;
        foreach (var element in body.Elements())
        {
            if (element.Name != W + "p")
            {
                previous = null;
                continue;
            }

            var end = previous?.Elements().LastOrDefault();
            var start = element.Elements().FirstOrDefault(e => e.Name != W + "pPr");
            if (end?.Name == W + "commentRangeEnd" && start?.Name == W + "commentRangeStart"
                && (string?)end.Attribute(W + "id") is { } id && id == (string?)start.Attribute(W + "id"))
            {
                end.Remove();
                start.Remove();
            }
            previous = element;
        }
    }
}
