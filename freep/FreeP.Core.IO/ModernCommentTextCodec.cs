using System.Globalization;
using System.Xml.Linq;
using FreeP.Core.Model;

namespace FreeP.Core.IO;

// Keep the original DrawingML body, including extension data we do not own.
// FreeP's identity ranges use a namespaced DrawingML extension; they are not
// inferred from visible @ text or treated as Office notification requests.
internal static class ModernCommentTextCodec
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace P = "http://schemas.microsoft.com/office/powerpoint/2018/8/main";
    private static readonly XNamespace F = "https://freex.local/freep/comment-mentions/2026";
    private const string ExtensionUri = "{35C64353-39F3-47D0-9C36-00F57DAF2794}";

    internal static string ReadText(XElement? body) =>
        string.Concat(body?.Descendants(A + "t").Select(t => t.Value) ?? []);

    internal static bool CanEdit(XElement? body) => body is null ||
        body.Descendants(A + "t").Count() == 1 &&
        !body.Descendants(A + "fld").Any() && !body.Descendants(A + "br").Any() &&
        !body.Descendants(A + "hlinkClick").Any() && !body.Descendants(A + "hlinkMouseOver").Any() &&
        body.Descendants(A + "ext").All(e => (string?)e.Attribute("uri") == ExtensionUri);

    internal static List<SlideCommentMention> ReadMentions(XElement? body)
    {
        var result = new List<SlideCommentMention>();
        var text = ReadText(body);
        foreach (var e in body?.Descendants(A + "ext").Where(e => (string?)e.Attribute("uri") == ExtensionUri)
                     .Elements(F + "mentions").Elements(F + "mention") ?? [])
        {
            if (!int.TryParse((string?)e.Attribute("start"), NumberStyles.None, CultureInfo.InvariantCulture, out int start) ||
                !int.TryParse((string?)e.Attribute("length"), NumberStyles.None, CultureInfo.InvariantCulture, out int length))
                continue;
            var mention = new SlideCommentMention(start, length, (string?)e.Attribute("authorId") ?? "",
                (string?)e.Attribute("name") ?? "", (string?)e.Attribute("initials") ?? "",
                (string?)e.Attribute("userId") ?? "", (string?)e.Attribute("providerId") ?? "");
            if (SlideCommentMentionEdits.IsValid(text, mention) &&
                result.All(m => m.Start + m.Length <= start || start + length <= m.Start))
                result.Add(mention);
        }
        return result;
    }

    internal static XElement Build(string text, string? originalXml, IReadOnlyList<SlideCommentMention> mentions)
    {
        XElement? body = string.IsNullOrEmpty(originalXml) ? null : XElement.Parse(originalXml);
        if (body is null)
            body = new XElement(P + "txBody", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"),
                new XElement(A + "p", new XElement(A + "r", new XElement(A + "t", text))));
        else if (ReadText(body) != text)
        {
            if (!CanEdit(body))
                throw new InvalidOperationException("Cannot rewrite an unsupported modern comment text body.");
            body.Descendants(A + "t").Single().Value = text;
        }

        var bodyPr = body.Element(A + "bodyPr") ?? new XElement(A + "bodyPr");
        if (bodyPr.Parent is null)
            body.AddFirst(bodyPr);
        var extList = bodyPr.Element(A + "extLst");
        extList?.Elements(A + "ext").Where(e => (string?)e.Attribute("uri") == ExtensionUri).Remove();
        var valid = mentions.Where(m => SlideCommentMentionEdits.IsValid(text, m)).ToArray();
        if (valid.Length > 0)
        {
            if (extList is null)
            {
                extList = new XElement(A + "extLst");
                bodyPr.Add(extList);
            }
            extList.Add(new XElement(A + "ext", new XAttribute("uri", ExtensionUri),
                new XElement(F + "mentions", valid.Select(m => new XElement(F + "mention",
                    new XAttribute("start", m.Start), new XAttribute("length", m.Length),
                    new XAttribute("authorId", m.AuthorId), new XAttribute("name", m.DisplayName),
                    new XAttribute("initials", m.Initials), new XAttribute("userId", m.UserId),
                    new XAttribute("providerId", m.ProviderId))))));
        }
        return body;
    }
}
