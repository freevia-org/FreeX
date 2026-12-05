using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class DocxNoteOwnershipAndResourceTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a8mQAAAAASUVORK5CYII=");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyAndOrderedNotesCannotShareAnAuthoredParagraph(bool orderedFootnote)
    {
        var paragraph = new Paragraph("shared");
        var document = TextDocument.CreateEmpty();
        var foot = orderedFootnote ? Footnote.FromOrderedBlocks(47, [paragraph, Table.Create(1, 1)]) : new Footnote(47);
        var end = orderedFootnote ? new Endnote(48) : Endnote.FromOrderedBlocks(48, [paragraph, Table.Create(1, 1)]);
        if (orderedFootnote) end.Content.Add(paragraph); else foot.Content.Add(paragraph);
        document.Footnotes[47] = foot; document.Endnotes[48] = end;

        RefusesWithoutDestinationChanges<NoteStoryIntegrityException>(document);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StructuralControlEnvelopeCannotSpanDifferentNotes(bool rowControl)
    {
        var control = new TableContentControl(new ContentControl(ContentControlKind.RichText, Tag: "shared-envelope"));
        var first = Table.Create(1, 1); var second = Table.Create(1, 1);
        if (rowControl)
        {
            first.Rows[0].RowContentControl = control; second.Rows[0].RowContentControl = control;
        }
        else
        {
            first.Rows[0].Cells[0].CellContentControl = control; second.Rows[0].Cells[0].CellContentControl = control;
        }
        var document = TextDocument.CreateEmpty();
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [first]);
        document.Endnotes[48] = Endnote.FromOrderedBlocks(48, [second]);

        RefusesWithoutDestinationChanges<NoteStoryIntegrityException>(document);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockWrapperEnvelopeCannotSpanDifferentNotes(bool customXml)
    {
        var first = new Paragraph("first"); var second = new Paragraph("second");
        if (customXml)
            first.BlockCustomXml = second.BlockCustomXml = new BlockCustomXml("note", "urn:note");
        else
            first.BlockContentControl = second.BlockContentControl =
                new BlockContentControl(BlockContentControlKind.RichText, Tag: "shared-envelope");
        var document = TextDocument.CreateEmpty();
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [first, Table.Create(1, 1)]);
        document.Endnotes[48] = Endnote.FromOrderedBlocks(48, [second, Table.Create(1, 1)]);

        RefusesWithoutDestinationChanges<NoteStoryIntegrityException>(document);
    }

    [Fact]
    public void TextBoxParagraphCannotAlsoBelongToAnotherNote()
    {
        var paragraph = new Paragraph("shared text box");
        var shape = new Shape(); shape.TextParagraphs.Add(paragraph);
        var table = WithShape(shape); var document = TextDocument.CreateEmpty();
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
        document.Endnotes[48] = new Endnote(48); document.Endnotes[48].Content.Add(paragraph);

        RefusesWithoutDestinationChanges<NoteStoryIntegrityException>(document);
    }

    [Fact]
    public void TextBoxParagraphCycleRefusesBeforeDestinationAccess()
    {
        var table = Table.Create(1, 1); var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
        var shape = new Shape(); shape.TextParagraphs.Add(paragraph); paragraph.Runs.Add(Run.FromShape(shape));

        RefusesWithoutDestinationChanges<NoteStoryIntegrityException>(WithNote(false, table));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ContiguousMembersStillShareOneStructuralEnvelopeInsideTheirOwnContainer(bool rowControl)
    {
        var control = new TableContentControl(new ContentControl(ContentControlKind.RichText, Tag: "one-envelope"));
        var table = Table.Create(2, 2);
        if (rowControl)
            foreach (var row in table.Rows) row.RowContentControl = control;
        else
            foreach (var cell in table.Rows[0].Cells) cell.CellContentControl = control;
        var document = WithNote(false, table);

        using var output = Save(document); using var archive = new ZipArchive(output, ZipArchiveMode.Read);
        var note = ReadNote(archive, false);
        note.Descendants(W + "sdt").Should().ContainSingle();
        note.Descendants(W + "tag").Should().ContainSingle(item => (string?)item.Attribute(W + "val") == "one-envelope");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedTextBoxPngKeepsItsNoteLocalRelationshipAndBytesAcrossDocxReadback(bool endnote)
    {
        var paragraph = new Paragraph("box label"); paragraph.Runs.Add(Run.FromImage(new InlineImage(Png, 12, 12)));
        var shape = new Shape(); shape.TextParagraphs.Add(paragraph);
        var document = WithNote(endnote, WithShape(shape));

        using var first = Save(document); AssertNoteImage(first, endnote);
        first.Position = 0; var reopened = DocxReader.Read(first);
        (endnote ? reopened.Endnotes[47].HasOrderedBlocks : reopened.Footnotes[47].HasOrderedBlocks).Should().BeTrue();
        using var second = Save(reopened); AssertNoteImage(second, endnote);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnsupportedSmartArtInsideAnOrderedNoteTextBoxRefusesBeforeDestinationAccess(bool endnote)
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromSmartArt(SmartArt.Create(SmartArtKind.List, ["Note diagram"])));
        var shape = new Shape(); shape.TextParagraphs.Add(paragraph);

        RefusesWithoutDestinationChanges<NotSupportedException>(WithNote(endnote, WithShape(shape)));
    }

    [Fact]
    public void InvalidOrderedBlockControlXmlRefusesBeforeDestinationAccess()
    {
        var paragraph = new Paragraph("wrapped")
        {
            BlockContentControl = new BlockContentControl(BlockContentControlKind.RichText, Tag: "bad\u0001tag")
        };
        var document = TextDocument.CreateEmpty();
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [paragraph, Table.Create(1, 1)]);

        RefusesWithoutDestinationChanges<ArgumentException>(document);
    }

    private static Table WithShape(Shape shape)
    {
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FromShape(shape));
        return table;
    }

    private static TextDocument WithNote(bool endnote, Table table)
    {
        var document = TextDocument.CreateEmpty();
        if (endnote)
        {
            document.Endnotes[47] = Endnote.FromOrderedBlocks(47, [table]);
            document.Endnotes[47].HasAutomaticReferenceMark = false;
        }
        else
        {
            document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
            document.Footnotes[47].HasAutomaticReferenceMark = false;
        }
        return document;
    }

    private static void RefusesWithoutDestinationChanges<TException>(TextDocument document) where TException : Exception
    {
        using var destination = new MemoryStream(); destination.Write(new byte[] { 4, 3, 2, 1 }); destination.Position = 2;
        Action write = () => DocxWriter.Write(document, destination);
        write.Should().Throw<TException>();
        destination.ToArray().Should().Equal(new byte[] { 4, 3, 2, 1 }); destination.Position.Should().Be(2);
        using var temporary = new TestTemporaryDirectory("freew-note-ownership-destination-");
        var path = Path.Combine(temporary.Path, "existing.docx"); File.WriteAllBytes(path, new byte[] { 4, 3, 2, 1 });
        Action writePath = () => DocxWriter.Write(document, path);
        writePath.Should().Throw<TException>(); File.ReadAllBytes(path).Should().Equal(new byte[] { 4, 3, 2, 1 });
    }

    private static MemoryStream Save(TextDocument document)
    {
        var output = new MemoryStream(); DocxWriter.Write(document, output); output.Position = 0; return output;
    }

    private static XElement ReadNote(ZipArchive archive, bool endnote)
    {
        using var source = archive.GetEntry(endnote ? "word/endnotes.xml" : "word/footnotes.xml")!.Open();
        return XDocument.Load(source).Root!.Elements(W + (endnote ? "endnote" : "footnote"))
            .Single(note => (string?)note.Attribute(W + "id") == "47");
    }

    private static void AssertNoteImage(Stream output, bool endnote)
    {
        output.Position = 0;
        using var archive = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        var note = ReadNote(archive, endnote);
        var blip = note.Descendants(A + "blip").Should().ContainSingle().Which;
        blip.Ancestors(W + "txbxContent").Should().ContainSingle();
        using var relationshipSource = archive.GetEntry(endnote ? "word/_rels/endnotes.xml.rels" : "word/_rels/footnotes.xml.rels")!.Open();
        var relationships = XDocument.Load(relationshipSource);
        var relationship = relationships.Root!.Elements(Rel + "Relationship")
            .Single(item => (string?)item.Attribute("Id") == (string?)blip.Attribute(R + "embed"));
        var target = relationship.Attribute("Target")!.Value;
        relationship.Attribute("Type")!.Value.Should().Be("http://schemas.openxmlformats.org/officeDocument/2006/relationships/image");
        target.Should().StartWith("media/");
        using var imageSource = archive.GetEntry("word/" + target)!.Open(); using var image = new MemoryStream();
        imageSource.CopyTo(image); image.ToArray().Should().Equal(Png);
    }
}
