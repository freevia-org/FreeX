using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using FreeP.Core.Model;

namespace FreeP.Core.IO;

// Keep the original DrawingML body, including extension data we do not own.
// FreeP's identity ranges use a namespaced DrawingML extension; they are not
// inferred from visible @ text or treated as Office notification requests.
public static class ModernCommentTextCodec
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace P = "http://schemas.microsoft.com/office/powerpoint/2018/8/main";
    private static readonly XNamespace F = "https://freex.local/freep/comment-mentions/2026";
    private const string ExtensionUri = "{35C64353-39F3-47D0-9C36-00F57DAF2794}";

    internal static string ReadText(XElement? body) =>
        string.Concat(body?.Descendants(A + "t").Select(t => t.Value) ?? []);

    internal static bool CanEdit(XElement? body)
    {
        if (body is null)
            return true;

        var paragraphs = body.Elements(A + "p").ToArray();
        return paragraphs.Length == 1 &&
            body.Elements().All(e => e.Name == A + "bodyPr" || e.Name == A + "lstStyle" || e.Name == A + "p") &&
            paragraphs[0].Elements().All(e => e.Name == A + "pPr" || e.Name == A + "r" || e.Name == A + "endParaRPr") &&
            paragraphs[0].Elements(A + "r").Any() &&
            paragraphs[0].Elements(A + "r").All(r =>
                r.Elements(A + "t").Count() == 1 &&
                r.Elements().All(e => e.Name == A + "t" || e.Name == A + "rPr") &&
                !r.Element(A + "t")!.HasElements) &&
            !body.Descendants(A + "fld").Any() && !body.Descendants(A + "br").Any() &&
            !body.Descendants(A + "hlinkClick").Any() && !body.Descendants(A + "hlinkMouseOver").Any() &&
            body.Descendants(A + "ext").All(e => (string?)e.Attribute("uri") == ExtensionUri);
    }

    // Validate against the same original body that will be rewritten on save.
    public static bool CanRewrite(string? originalXml, string text)
    {
        try
        {
            XmlConvert.VerifyXmlChars(text);
        }
        catch (XmlException)
        {
            return false;
        }
        if (string.IsNullOrEmpty(originalXml))
            return true;
        var body = XElement.Parse(originalXml);
        return ReadText(body) == text || TryRewrite(body, text);
    }

    private static bool TryRewrite(XElement body, string text)
    {
        if (!CanEdit(body))
            return false;
        var runs = body.Element(A + "p")!.Elements(A + "r").ToArray();
        var old = ReadText(body);
        if (runs.Length == 1)
        {
            runs[0].Element(A + "t")!.Value = text;
            return true;
        }

        int prefix = 0, suffix = 0;
        while (prefix < old.Length && prefix < text.Length && old[prefix] == text[prefix])
            prefix++;
        while (suffix < old.Length - prefix && suffix < text.Length - prefix &&
               old[old.Length - suffix - 1] == text[text.Length - suffix - 1])
            suffix++;
        int removed = old.Length - prefix - suffix;
        int inserted = text.Length - prefix - suffix;

        // A repeated substring can admit several equally small edits. Do not guess
        // which formatted run owns the change.
        int fullSuffix = suffix;
        while (fullSuffix < old.Length && fullSuffix < text.Length &&
               old[old.Length - fullSuffix - 1] == text[text.Length - fullSuffix - 1])
            fullSuffix++;
        int earliest = Math.Max(0, old.Length - removed - fullSuffix);
        if (earliest != prefix || SplitsSurrogate(old, prefix) || SplitsSurrogate(old, prefix + removed) ||
            SplitsSurrogate(text, prefix) || SplitsSurrogate(text, prefix + inserted))
            return false;

        int offset = 0;
        int target = -1;
        var values = runs.Select(r => r.Element(A + "t")!.Value).ToArray();
        for (int i = 0; i < values.Length; i++)
        {
            int end = offset + values[i].Length;
            if (prefix >= offset && prefix < end)
            {
                target = i;
                // Replacement across style boundaries has no unambiguous
                // formatting for the inserted text or unchanged interior runs.
                if (inserted > 0 && removed > 0 && prefix + removed > end)
                    return false;
            }
            if (removed == 0 && prefix == end && i < values.Length - 1)
                return false;
            offset = end;
        }
        if (target < 0)
            target = values.Length - 1;

        offset = 0;
        for (int i = 0; i < values.Length; i++)
        {
            var value = values[i];
            int start = Math.Clamp(prefix - offset, 0, value.Length);
            int end = Math.Clamp(prefix + removed - offset, 0, value.Length);
            var replacement = value[..start] + (i == target ? text.Substring(prefix, inserted) : "") + value[end..];
            runs[i].Element(A + "t")!.Value = replacement;
            offset += value.Length;
        }
        return true;
    }

    private static bool SplitsSurrogate(string value, int index) =>
        index > 0 && index < value.Length && char.IsHighSurrogate(value[index - 1]) && char.IsLowSurrogate(value[index]);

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
        if (!CanRewrite(originalXml, text))
            throw new InvalidOperationException("Cannot rewrite an unsupported modern comment text body.");
        XElement? body = string.IsNullOrEmpty(originalXml) ? null : XElement.Parse(originalXml);
        if (body is null)
            body = new XElement(P + "txBody", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"),
                new XElement(A + "p", new XElement(A + "r", new XElement(A + "t", text))));
        else if (ReadText(body) != text)
        {
            if (!TryRewrite(body, text))
                throw new InvalidOperationException("Cannot rewrite an unsupported modern comment text body.");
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
