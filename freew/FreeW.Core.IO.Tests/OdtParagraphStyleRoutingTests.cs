using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class OdtParagraphStyleRoutingTests
{
    [Fact]
    public void EqualDirectOverlaysKeepDifferentParentsAndDoNotCollideWithCommonNames()
    {
        var source = new TextDocument();
        source.Styles.Add("P1", Style("P1", true)); source.Styles.Add("Other", Style("Other", false));
        source.Styles.Add("T1", Style("T1", false)); // An unused common name also reserves its identity.
        var left = Paragraph("left", "P1"); var right = Paragraph("right", "Other");
        left.Formatting = right.Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 4, SpaceBeforeIsSet = true };
        source.Blocks.Add(left); source.Blocks.Add(right);
        var before = Snapshot(source); var bytes = Save(source);
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        using (var stream = zip.GetEntry("content.xml")!.Open())
        {
            var content = XDocument.Load(stream);
            var automatic = content.Root!.Element(office + "automatic-styles")!.Elements(style + "style").ToArray();
            automatic.Select(s => (string?)s.Attribute(style + "name")).Should().NotContain("P1").And.NotContain("T1");
            var names = content.Descendants(text + "p").Select(p => (string?)p.Attribute(text + "style-name")).ToArray();
            names.Should().OnlyHaveUniqueItems();
            automatic.Where(s => (string?)s.Attribute(style + "family") == "paragraph")
                .Select(s => (string?)s.Attribute(style + "parent-style-name")).Should().BeEquivalentTo("P1", "Other");
        }
        var read = Load(bytes); read.Styles.Should().ContainKey("T1");
        var first = read.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "left");
        var second = read.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "right");
        first.StyleId.Should().Be("P1"); second.StyleId.Should().Be("Other");
        first.Formatting.KeepWithNextIsSet.Should().BeFalse(); second.Formatting.KeepWithNextIsSet.Should().BeFalse();
        ParagraphStyleCascade.Resolve(read, first).KeepWithNext.Should().BeTrue();
        ParagraphStyleCascade.Resolve(read, second).KeepWithNext.Should().BeFalse();
        read.Styles["P1"].Paragraph = read.Styles["P1"].Paragraph with { KeepWithNext = false, KeepWithNextIsSet = true };
        read.Styles["Other"].Paragraph = read.Styles["Other"].Paragraph with { KeepWithNext = true, KeepWithNextIsSet = true };
        ParagraphStyleCascade.Resolve(read, first).KeepWithNext.Should().BeFalse();
        ParagraphStyleCascade.Resolve(read, second).KeepWithNext.Should().BeTrue();
        Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData("list")]
    [InlineData("footnote")]
    [InlineData("endnote")]
    [InlineData("comment")]
    public void ListAndSecondaryParagraphPathsRetainLiveStyleReference(string path)
    {
        var source = new TextDocument(); source.Styles.Add("Route", Style("Route", true));
        var target = Paragraph("ROUTE_TARGET", "Route"); var anchor = new Paragraph("anchor");
        source.Blocks.Add(anchor);
        switch (path)
        {
            case "list":
                target.Formatting = target.Formatting with { ListKind = ListKind.Number }; source.Blocks.Add(target); break;
            case "footnote":
                var footnote = new Footnote(47); footnote.Content.Add(target); source.Footnotes[47] = footnote;
                anchor.Runs.Add(Run.FootnoteReference(47)); break;
            case "endnote":
                var endnote = new Endnote(49); endnote.Content.Add(target); source.Endnotes[49] = endnote;
                anchor.Runs.Add(Run.EndnoteReference(49)); break;
            case "comment":
                var comment = new Comment(51); comment.Content.Add(target); source.Comments[51] = comment;
                anchor.Runs.Add(Run.CommentReference(51)); break;
            default: throw new ArgumentOutOfRangeException(nameof(path));
        }
        ParagraphStyleCascade.Resolve(source, target).KeepWithNext.Should().BeTrue();
        var before = Snapshot(source); var read = Load(Save(source));
        var candidates = path switch
        {
            "list" => read.Blocks.OfType<Paragraph>(),
            "footnote" => read.Footnotes.Values.SelectMany(n => n.Content),
            "endnote" => read.Endnotes.Values.SelectMany(n => n.Content),
            "comment" => read.Comments.Values.SelectMany(n => n.Content),
            _ => throw new ArgumentOutOfRangeException(nameof(path)),
        };
        var actual = candidates.Single(p => p.PlainText == "ROUTE_TARGET");
        actual.StyleId.Should().Be("Route"); actual.Formatting.KeepWithNextIsSet.Should().BeFalse();
        ParagraphStyleCascade.Resolve(read, actual).KeepWithNext.Should().BeTrue();
        read.Styles["Route"].Paragraph = read.Styles["Route"].Paragraph with { KeepWithNext = false, KeepWithNextIsSet = true };
        ParagraphStyleCascade.Resolve(read, actual).KeepWithNext.Should().BeFalse();
        Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void LegalNativeNameThatResemblesAnEscapeIsNotDecodedIntoAnotherIdentity()
    {
        var source = new TextDocument(); source.Styles.Add("_x0020_", Style("_x0020_", true));
        source.Blocks.Add(Paragraph("literal native ID", "_x0020_"));
        var read = Load(Save(source)); read.Styles.Should().ContainKey("_x0020_");
        read.Blocks.OfType<Paragraph>().Single().StyleId.Should().Be("_x0020_");
        ParagraphStyleCascade.Resolve(read, read.Blocks.OfType<Paragraph>().Single()).KeepWithNext.Should().BeTrue();
    }

    private static DocumentStyle Style(string id, bool keep) => new() { Id = id, Name = "Named " + id,
        Paragraph = ParagraphFormatting.Default with { KeepWithNext = keep, KeepWithNextIsSet = true } };
    private static Paragraph Paragraph(string text, string style)
    { var p = new Paragraph(text) { StyleId = style }; p.Runs[0].Formatting = RunFormatting.Default with { Bold = true }; return p; }
    private static byte[] Save(TextDocument document)
    { using var stream = new MemoryStream(); new OdtFileAdapter().Save(document, stream); return stream.ToArray(); }
    private static TextDocument Load(byte[] bytes)
    { using var stream = new MemoryStream(bytes); return new OdtFileAdapter().Load(stream); }
    private static string Snapshot(TextDocument d) => JsonSerializer.Serialize(new
        { Blocks = d.Blocks.Cast<object>().ToArray(), d.DefaultRun, d.DefaultParagraph, d.Styles, d.Footnotes, d.Endnotes, d.Comments });
}
