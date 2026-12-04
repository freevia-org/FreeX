using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class DocxNoteOrderedTableRoundtripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private const int NoteId = 47;
    private const string Before = "NOTE_BEFORE_TABLE";
    private const string After = "NOTE_AFTER_TABLE";
    private const string Edited = "NOTE_AFTER_EDITED";
    private static readonly string[] CellTexts = ["NOTE_CELL_LEFT", "NOTE_CELL_RIGHT"];

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OrderedTableAndCellTextSurviveSaveAndAnEditToTheTrailingNoteParagraph(bool endnote, bool editParagraph)
    {
        using var input = Package(endnote, includeTable: true);
        using (var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true))
        {
            var authored = Note(archive, endnote);
            authored.Elements().Select(element => element.Name.LocalName).Should().Equal("p", "tbl", "p");
            authored.Element(W + "tbl")!.Elements(W + "tr").Single().Elements(W + "tc")
                .Select(Text).Should().Equal(CellTexts);
            AssertParagraphsAndRawMarker(authored, endnote, After);
        }
        input.Position = 0;
        var model = DocxReader.Read(input);
        var content = Content(model, endnote);
        AssertRawModelMarker(content, endnote);
        // Use the existing paragraph API, locating the intended literal independently of any
        // table representation. A missing table API must not make this a compilation/setup failure.
        var trailing = content.Should().ContainSingle(paragraph => paragraph.PlainText == After).Which;
        if (editParagraph) trailing.Runs.Should().ContainSingle(run => run.Text == After).Which.Text = Edited;
        trailing.PlainText.Should().Be(editParagraph ? Edited : After);
        AssertRawModelMarker(content, endnote);

        using var output = new MemoryStream(); DocxWriter.Write(model, output); output.Position = 0;
        using var saved = new ZipArchive(output, ZipArchiveMode.Read);
        var rewritten = Note(saved, endnote);
        rewritten.Elements().Select(element => element.Name.LocalName).Should().Equal(new[] { "p", "tbl", "p" },
            "saving a note, including an edit outside its table, must retain ordered paragraph/table ownership");
        var table = rewritten.Elements(W + "tbl").Should().ContainSingle().Which;
        table.Elements(W + "tr").Should().ContainSingle().Which.Elements(W + "tc")
            .Select(Text).Should().Equal(CellTexts, "cell text must remain inside the original table cells");
        AssertParagraphsAndRawMarker(rewritten, endnote, editParagraph ? Edited : After);
        var body = Part(saved, "word/document.xml");
        body.Descendants(W + BodyReference(endnote)).Should().ContainSingle()
            .Which.Attribute(W + "id")!.Value.Should().Be(NoteId.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ParagraphOnlyNoteStillPreservesItsRawMarkerAndIntendedLiteralEdit(bool endnote)
    {
        using var input = Package(endnote, includeTable: false);
        var model = DocxReader.Read(input); var content = Content(model, endnote);
        content.Select(paragraph => paragraph.PlainText).Should().Equal(Before, After);
        AssertRawModelMarker(content, endnote);
        content[1].Runs.Should().ContainSingle(run => run.Text == After).Which.Text = Edited;
        using var output = new MemoryStream(); DocxWriter.Write(model, output); output.Position = 0;
        using var saved = new ZipArchive(output, ZipArchiveMode.Read);
        var rewritten = Note(saved, endnote);
        rewritten.Elements().Select(element => element.Name.LocalName).Should().Equal("p", "p");
        AssertParagraphsAndRawMarker(rewritten, endnote, Edited);
    }

    private static void AssertRawModelMarker(IReadOnlyList<Paragraph> content, bool endnote)
    {
        var marker = content.SelectMany(paragraph => paragraph.Runs).Should()
            .ContainSingle(run => run.NoteReferenceMark != null).Which;
        marker.NoteReferenceMark.Should().Be(endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote);
        marker.Text.Should().BeEmpty("the automatic note mark must not be rewritten into a numeric text cache");
        marker.Formatting.FontSizePt.Should().Be(7);
        marker.Formatting.VerticalAlign.Should().Be(VerticalAlign.Superscript);
        marker.Formatting.ColorHex.Should().Be("#814488");
    }

    private static void AssertParagraphsAndRawMarker(XElement note, bool endnote, string after)
    {
        var paragraphs = note.Elements(W + "p").ToArray();
        paragraphs.Select(Text).Should().Equal(Before, after);
        var marker = note.Descendants(W + AutomaticMark(endnote)).Should().ContainSingle().Which;
        marker.Ancestors(W + "p").Single().Should().BeSameAs(paragraphs[0]);
        var run = marker.Parent!; run.Elements(W + "t").Should().BeEmpty();
        var properties = run.Element(W + "rPr")!;
        properties.Element(W + "sz")!.Attribute(W + "val")!.Value.Should().Be("14");
        properties.Element(W + "vertAlign")!.Attribute(W + "val")!.Value.Should().Be("superscript");
        properties.Element(W + "color")!.Attribute(W + "val")!.Value.Should().Be("814488");
    }

    private static MemoryStream Package(bool endnote, bool includeTable)
    {
        // Synthetic fixture built only in memory. There are no document properties, personal data,
        // external relationships, binaries, or machine paths to carry into a committed fixture.
        var note = new XElement(W + NoteName(endnote), new XAttribute(W + "id", NoteId),
            new XElement(W + "p", new XElement(W + "r",
                new XElement(W + "rPr", new XElement(W + "sz", new XAttribute(W + "val", "14")),
                    new XElement(W + "vertAlign", new XAttribute(W + "val", "superscript")),
                    new XElement(W + "color", new XAttribute(W + "val", "814488"))),
                new XElement(W + AutomaticMark(endnote))), TextRun(Before)),
            includeTable ? new XElement(W + "tbl",
                new XElement(W + "tblPr", new XElement(W + "tblW", new XAttribute(W + "w", "2880"), new XAttribute(W + "type", "dxa"))),
                new XElement(W + "tblGrid", CellTexts.Select(_ => new XElement(W + "gridCol", new XAttribute(W + "w", "1440")))),
                new XElement(W + "tr", CellTexts.Select(text => new XElement(W + "tc",
                    new XElement(W + "tcPr", new XElement(W + "tcW", new XAttribute(W + "w", "1440"), new XAttribute(W + "type", "dxa"))),
                    new XElement(W + "p", TextRun(text)))))) : null,
            new XElement(W + "p", TextRun(After)));
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "[Content_Types].xml", new XElement(Types + "Types",
                new XElement(Types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(Types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                ContentType("word/document.xml", "document.main"), ContentType(NotePart(endnote), endnote ? "endnotes" : "footnotes")));
            Add(archive, "_rels/.rels", new XElement(Rel + "Relationships", Relationship("rIdDocument", "officeDocument", "word/document.xml")));
            Add(archive, "word/_rels/document.xml.rels", new XElement(Rel + "Relationships",
                Relationship("rIdNote", endnote ? "endnotes" : "footnotes", endnote ? "endnotes.xml" : "footnotes.xml")));
            Add(archive, "word/document.xml", new XElement(W + "document", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                new XElement(W + "body", new XElement(W + "p", TextRun("BODY_REFERENCE"),
                    new XElement(W + "r", new XElement(W + BodyReference(endnote), new XAttribute(W + "id", NoteId)))), new XElement(W + "sectPr"))));
            Add(archive, NotePart(endnote), new XElement(W + (endnote ? "endnotes" : "footnotes"),
                new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName), note));
        }
        stream.Position = 0;
        using (var privacyAudit = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
            privacyAudit.Entries.Select(entry => entry.FullName).Should().HaveCount(5)
                .And.NotContain(name => name.StartsWith("docProps/", StringComparison.OrdinalIgnoreCase));
        stream.Position = 0; return stream;
    }

    private static IReadOnlyList<Paragraph> Content(TextDocument document, bool endnote) =>
        endnote ? document.Endnotes[NoteId].Content : document.Footnotes[NoteId].Content;
    private static string NoteName(bool endnote) => endnote ? "endnote" : "footnote";
    private static string NotePart(bool endnote) => endnote ? "word/endnotes.xml" : "word/footnotes.xml";
    private static string AutomaticMark(bool endnote) => endnote ? "endnoteRef" : "footnoteRef";
    private static string BodyReference(bool endnote) => endnote ? "endnoteReference" : "footnoteReference";
    private static string Text(XElement element) => string.Concat(element.Descendants(W + "t").Select(text => text.Value));
    private static XElement TextRun(string text) => new(W + "r", new XElement(W + "t", text));
    private static XElement ContentType(string part, string kind) => new(Types + "Override", new XAttribute("PartName", "/" + part),
        new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml." + kind + "+xml"));
    private static XElement Relationship(string id, string kind, string target) => new(Rel + "Relationship",
        new XAttribute("Id", id), new XAttribute("Type", OfficeRel + kind), new XAttribute("Target", target));
    private static XElement Note(ZipArchive archive, bool endnote) => Part(archive, NotePart(endnote)).Root!
        .Elements(W + NoteName(endnote)).Single(note => (string?)note.Attribute(W + "id") == NoteId.ToString());
    private static XDocument Part(ZipArchive archive, string name)
    {
        using var input = archive.GetEntry(name)!.Open(); return XDocument.Load(input);
    }
    private static void Add(ZipArchive archive, string name, XElement root)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open()); root.Save(writer);
    }
}
