using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>Decodes shared strings (sharedStrings.bin) and comments (commentsN.bin) into SpreadsheetML.</summary>
internal static class XlsbSharedPartsReader
{
    private static readonly XNamespace XmlNs = XNamespace.Xml;

    public static XDocument ReadSharedStrings(byte[] bytes, XlsbStylesReader styles)
    {
        var sst = new XElement(M("sst"));
        var total = 0;
        foreach (var record in XlsbRecordReader.ReadAll(bytes))
        {
            var r = new XlsbPayloadReader(record.Data);
            if (record.Type == XlsbRecordType.BeginSst)
                total = r.I32();
            else if (record.Type == XlsbRecordType.SstItem)
                sst.Add(ReadRichString(r, styles, "si"));
        }
        var unique = sst.Elements().Count();
        sst.SetAttributeValue("count", Math.Max(total, unique));
        sst.SetAttributeValue("uniqueCount", unique);
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), sst);
    }

    /// <summary>RichStr: flags, text, formatting runs (fRichStr), phonetic data (fExtStr, skipped).</summary>
    public static XElement ReadRichString(XlsbPayloadReader r, XlsbStylesReader styles, string elementName)
    {
        var flags = r.U8();
        var text = r.WideString();
        var element = new XElement(M(elementName));
        var runs = new List<(int Start, int Font)>();
        if ((flags & 0x01) != 0 && r.Remaining >= 4)
        {
            var count = r.I32();
            for (var i = 0; i < count && r.Remaining >= 4; i++)
                runs.Add((r.U16(), r.U16()));
        }
        if (runs.Count == 0)
        {
            element.Add(Text(text));
            return element;
        }
        if (runs[0].Start > 0)
            runs.Insert(0, (0, -1));
        for (var i = 0; i < runs.Count; i++)
        {
            var start = Math.Min(runs[i].Start, text.Length);
            var end = i + 1 < runs.Count ? Math.Min(runs[i + 1].Start, text.Length) : text.Length;
            if (end <= start)
                continue;
            var run = new XElement(M("r"));
            if (runs[i].Font >= 0)
                run.Add(styles.RunProperties(runs[i].Font));
            run.Add(Text(text[start..end]));
            element.Add(run);
        }
        if (!element.HasElements)
            element.Add(Text(text));
        return element;
    }

    private static XElement Text(string value)
    {
        var t = new XElement(M("t"), value);
        if (value.Length > 0 && (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1]) || value.Contains('\n')))
            t.SetAttributeValue(XmlNs + "space", "preserve");
        return t;
    }

    public static XDocument ReadComments(byte[] bytes, XlsbStylesReader styles)
    {
        var authors = new XElement(M("authors"));
        var list = new XElement(M("commentList"));
        XElement? current = null;
        foreach (var record in XlsbRecordReader.ReadAll(bytes))
        {
            var r = new XlsbPayloadReader(record.Data);
            switch (record.Type)
            {
                case XlsbRecordType.CommentAuthor:
                    authors.Add(new XElement(M("author"), r.WideString()));
                    break;
                case XlsbRecordType.BeginComment:
                {
                    var author = r.I32();
                    var range = r.Range();
                    current = new XElement(M("comment"), new XAttribute("ref", range.ToString()), new XAttribute("authorId", author));
                    if (r.Remaining >= 16)
                    {
                        var guid = new Guid(r.Bytes(16));
                        if (guid != Guid.Empty)
                            current.SetAttributeValue("guid", guid.ToString("B").ToUpperInvariant());
                    }
                    break;
                }
                case XlsbRecordType.CommentText:
                    current?.Add(ReadRichString(r, styles, "text"));
                    break;
                case XlsbRecordType.EndComment:
                    if (current is not null)
                    {
                        if (current.Element(M("text")) is null)
                            current.Add(new XElement(M("text"), new XElement(M("t"))));
                        list.Add(current);
                    }
                    current = null;
                    break;
            }
        }
        if (!authors.HasElements)
            authors.Add(new XElement(M("author"), string.Empty));
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), new XElement(M("comments"), authors, list));
    }
}
