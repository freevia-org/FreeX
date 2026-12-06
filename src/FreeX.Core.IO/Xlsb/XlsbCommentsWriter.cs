using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>Encodes a comments part (commentsN.xml) as BIFF12 (commentsN.bin), [MS-XLSB] 2.1.7.8.</summary>
internal static class XlsbCommentsWriter
{
    public static byte[] Write(XDocument commentsXml, XlsbStylesWriter styles)
    {
        using var stream = new MemoryStream();
        var writer = new XlsbRecordWriter(stream);
        var b = new XlsbRecordBuilder();
        var root = commentsXml.Root;

        writer.Write(XlsbRecordType.BeginComments);
        writer.Write(XlsbRecordType.BeginCommentAuthors);
        var authors = root?.Element(M("authors"))?.Elements(M("author")).Select(a => a.Value).ToList() ?? [];
        if (authors.Count == 0)
            authors.Add(string.Empty);
        foreach (var author in authors)
            writer.Write(XlsbRecordType.CommentAuthor, b.Clear().WideString(author));
        writer.Write(XlsbRecordType.EndCommentAuthors);

        writer.Write(XlsbRecordType.BeginCommentList);
        foreach (var comment in root?.Element(M("commentList"))?.Elements(M("comment")) ?? [])
        {
            if (!XlsbCellRange.TryParse(comment.Attr("ref"), out var range))
                continue;
            var author = Math.Clamp(comment.IntAttr("authorId"), 0, authors.Count - 1);
            // BrtBeginComment: iauthor, rfx, guid.
            b.Clear().I32(author).Range(range);
            if (Guid.TryParse(comment.Attr("guid"), out var guid))
                b.Bytes(guid.ToByteArray());
            else
                b.Zeros(16);
            writer.Write(XlsbRecordType.BeginComment, b);

            var text = comment.Element(M("text")) is { } textElement
                ? XlsbSharedStringTable.ReadRichString(textElement, styles)
                : new XlsbRichString(string.Empty, []);
            XlsbSharedStringTable.WriteRichString(b.Clear(), text);
            writer.Write(XlsbRecordType.CommentText, b);
            writer.Write(XlsbRecordType.EndComment);
        }
        writer.Write(XlsbRecordType.EndCommentList);
        writer.Write(XlsbRecordType.EndComments);
        return stream.ToArray();
    }
}
