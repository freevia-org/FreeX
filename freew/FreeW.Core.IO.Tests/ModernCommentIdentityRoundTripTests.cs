using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class ModernCommentIdentityRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private static readonly XNamespace W15 = "http://schemas.microsoft.com/office/word/2012/wordml";
    private static readonly XNamespace Cid = "http://schemas.microsoft.com/office/word/2016/wordml/cid";
    private static readonly XNamespace Cex = "http://schemas.microsoft.com/office/word/2018/wordml/cex";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";

    private static byte[] Write(TextDocument document)
    {
        using var stream = new MemoryStream();
        DocxWriter.Write(document, stream);
        return stream.ToArray();
    }

    private static TextDocument Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return DocxReader.Read(stream);
    }

    private static XDocument Xml(byte[] bytes, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var entry = zip.GetEntry(name)!.Open();
        return XDocument.Load(entry);
    }

    // Create a package with Word-style paragraph IDs and linked durable comment metadata.
    private static byte[] ModernPackage()
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("Reviewed text"));
        var parent = new Comment(0, "Question", "Reviewer", "R") { Resolved = true };
        parent.AddReply(1, "Answer", "Author", "A");
        document.Comments.Add(0, parent);
        var original = Write(document);
        using var stream = new MemoryStream();
        stream.Write(original);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            XDocument Load(string name)
            {
                using var input = zip.GetEntry(name)!.Open();
                return XDocument.Load(input);
            }
            void Replace(string name, XDocument xml)
            {
                zip.GetEntry(name)?.Delete();
                using var output = zip.CreateEntry(name).Open();
                xml.Save(output);
            }
            var comments = Load("word/comments.xml");
            var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var comment in comments.Root!.Elements(W + "comment"))
            {
                var paragraph = comment.Elements(W + "p").Last();
                var old = paragraph.Attribute(W14 + "paraId")!.Value;
                var id = comment.Attribute(W + "id")!.Value == "0" ? "a2222222" : "10000002";
                ids.Add(old, id);
                paragraph.SetAttributeValue(W14 + "paraId", id);
            }
            Replace("word/comments.xml", comments);
            var extended = Load("word/commentsExtended.xml");
            foreach (var entry in extended.Root!.Elements(W15 + "commentEx"))
            {
                foreach (var attribute in new[] { W15 + "paraId", W15 + "paraIdParent" })
                    if (entry.Attribute(attribute) is { } value)
                        value.Value = ids[value.Value].ToUpperInvariant();
            }
            Replace("word/commentsExtended.xml", extended);
            Replace("word/commentsIds.xml", new XDocument(new XElement(Cid + "commentsIds",
                new XElement(Cid + "commentId", new XAttribute(Cid + "paraId", "a2222222"), new XAttribute(Cid + "durableId", "00000011")),
                new XElement(Cid + "commentId", new XAttribute(Cid + "paraId", "10000002"), new XAttribute(Cid + "durableId", "00000012")),
                new XElement(Cid + "commentId", new XAttribute(Cid + "paraId", "10000003"), new XAttribute(Cid + "durableId", "00000013")))));
            Replace("word/commentsExtensible.xml", new XDocument(new XElement(Cex + "commentsExtensible",
                new XElement(Cex + "commentExtensible", new XAttribute(Cex + "durableId", "00000011"),
                    new XAttribute(Cex + "dateUtc", "2026-01-01T00:00:00Z")))));
            var rels = Load("word/_rels/document.xml.rels");
            rels.Root!.Add(
                new XElement(Rel + "Relationship", new XAttribute("Id", "rIdModernIds"),
                    new XAttribute("Type", "http://schemas.microsoft.com/office/2016/09/relationships/commentsIds"),
                    new XAttribute("Target", "commentsIds.xml")),
                new XElement(Rel + "Relationship", new XAttribute("Id", "rIdModernExtensible"),
                    new XAttribute("Type", "http://schemas.microsoft.com/office/2018/08/relationships/commentsExtensible"),
                    new XAttribute("Target", "commentsExtensible.xml")));
            Replace("word/_rels/document.xml.rels", rels);
            var types = Load("[Content_Types].xml");
            types.Root!.Add(
                new XElement(Ct + "Override", new XAttribute("PartName", "/word/commentsIds.xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.commentsIds+xml")),
                new XElement(Ct + "Override", new XAttribute("PartName", "/word/commentsExtensible.xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.commentsExtensible+xml")));
            Replace("[Content_Types].xml", types);
        }
        return stream.ToArray();
    }

    [Fact]
    public void ImportedThreadIdsAndDurableMetadataSurviveSavingWithNewComment()
    {
        var read = Read(ModernPackage());
        var parent = read.Comments[0];
        Assert.Equal("a2222222", parent.ParagraphId);
        Assert.Equal("10000002", Assert.Single(parent.Replies).ParagraphId);
        read.Comments.Add(2, new Comment(2, "New", "Reviewer", "R"));

        var saved = Write(read);
        var ids = Xml(saved, "word/comments.xml").Root!.Elements(W + "comment")
            .ToDictionary(c => (int)c.Attribute(W + "id")!, c => c.Elements(W + "p").Last().Attribute(W14 + "paraId")!.Value);
        Assert.Equal("a2222222", ids[0]);
        Assert.Equal("10000002", ids[1]);
        Assert.Equal("10000004", ids[2]); // Both the reply and orphaned metadata reserve IDs.
        Assert.Equal(3, ids.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        var extended = Xml(saved, "word/commentsExtended.xml").Root!.Elements(W15 + "commentEx")
            .ToDictionary(e => e.Attribute(W15 + "paraId")!.Value);
        Assert.Equal("a2222222", extended[ids[1]].Attribute(W15 + "paraIdParent")!.Value);
        Assert.Equal("1", extended[ids[0]].Attribute(W15 + "done")!.Value);
        var durable = Xml(saved, "word/commentsIds.xml").Root!.Elements(Cid + "commentId")
            .ToDictionary(e => e.Attribute(Cid + "paraId")!.Value, e => e.Attribute(Cid + "durableId")!.Value);
        Assert.Equal("00000011", durable[ids[0]]);
        Assert.Equal("00000012", durable[ids[1]]);
        Assert.Equal("00000011", Xml(saved, "word/commentsExtensible.xml").Root!
            .Element(Cex + "commentExtensible")!.Attribute(Cex + "durableId")!.Value);

        var reopened = Read(saved);
        Assert.True(reopened.Comments[0].Resolved);
        Assert.Equal("10000002", Assert.Single(reopened.Comments[0].Replies).ParagraphId);
        var savedAgain = Write(reopened);
        Assert.True(XNode.DeepEquals(Xml(saved, "word/comments.xml"), Xml(savedAgain, "word/comments.xml")));
        Assert.True(XNode.DeepEquals(Xml(saved, "word/commentsExtended.xml"), Xml(savedAgain, "word/commentsExtended.xml")));
        Assert.True(XNode.DeepEquals(Xml(saved, "word/commentsIds.xml"), Xml(savedAgain, "word/commentsIds.xml")));
    }
}
