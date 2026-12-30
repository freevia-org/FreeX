using FreeW.Core.Model;
using System.IO;
using System.IO.Compression;

namespace FreeW.Core.IO.Tests;

public class NoteStoryTraversalTests
{
    [Fact]
    public void NoteReferences_WithoutRunPropertiesUseDefaultSuperscriptButExplicitBaselineIsPreserved()
    {
        using var input = BuildPackage();
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry("word/document.xml")!.Delete();
            Add(zip, "word/document.xml", """
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body><w:p>
                    <w:r><w:footnoteReference w:id="1"/></w:r>
                    <w:r><w:endnoteReference w:id="1"/></w:r>
                    <w:r><w:rPr><w:vertAlign w:val="baseline"/></w:rPr><w:footnoteReference w:id="2"/></w:r>
                    <w:r><w:rPr><w:vertAlign w:val="baseline"/></w:rPr><w:endnoteReference w:id="2"/></w:r>
                  </w:p><w:sectPr/></w:body>
                </w:document>
                """);
        }
        input.Position = 0;
        var paragraph = (Paragraph)DocxReader.Read(input).Blocks[0];
        paragraph.Runs.Select(run => run.Formatting.VerticalAlign).Should().Equal(
            VerticalAlign.Superscript, VerticalAlign.Superscript, VerticalAlign.Baseline, VerticalAlign.Baseline);
    }

    [Fact]
    public void NestedNoteAndCommentParagraphs_SurviveRoundTrip()
    {
        using var input = BuildPackage();
        var read = DocxReader.Read(input);

        read.Footnotes[1].Content.Select(paragraph => paragraph.PlainText)
            .Should().Equal("Footnote direct", "Footnote table");
        read.Endnotes[1].Content.Select(paragraph => paragraph.PlainText)
            .Should().Equal("Endnote control");
        read.Comments[0].Content.Select(paragraph => paragraph.PlainText)
            .Should().Equal("Comment table");

        byte[] rewritten;
        using (var output = new MemoryStream())
        {
            DocxWriter.Write(read, output);
            rewritten = output.ToArray();
        }

        var reread = DocxReader.Read(new MemoryStream(rewritten));
        reread.Footnotes[1].Content.Select(paragraph => paragraph.PlainText)
            .Should().Equal("Footnote direct", "Footnote table");
        reread.Endnotes[1].Content.Select(paragraph => paragraph.PlainText)
            .Should().Equal("Endnote control");
        reread.Comments[0].Content.Select(paragraph => paragraph.PlainText)
            .Should().Equal("Comment table");

        using var zip = new ZipArchive(new MemoryStream(rewritten), ZipArchiveMode.Read);
        ReadText(zip, "word/footnotes.xml").Should().Contain("Footnote table");
        ReadText(zip, "word/endnotes.xml").Should().Contain("Endnote control");
        ReadText(zip, "word/comments.xml").Should().Contain("Comment table");
    }

    [Fact]
    public void NoteTables_PreserveBlockCellOrderAndPartLocalLinksAcrossSaves()
    {
        using var input = BuildPackage();
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, leaveOpen: true))
        {
            foreach (var (part, kind) in new[] { ("footnotes", "footnote"), ("endnotes", "endnote") })
            {
                var old = zip.GetEntry($"word/{part}.xml")!;
                old.Delete();
                Add(zip, $"word/{part}.xml", $"""
                    <w:{part} xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
                      xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                      <w:{kind} w:id="1">
                        <w:p><w:r><w:{kind}Ref/><w:t>Before</w:t></w:r></w:p>
                        <w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w="2000"/><w:gridCol w:w="2000"/></w:tblGrid>
                          <w:tr>
                            <w:tc><w:tcPr/><w:p><w:hyperlink r:id="rIdLink"><w:r><w:t>Link</w:t></w:r></w:hyperlink></w:p>
                              <w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w="1000"/></w:tblGrid><w:tr><w:tc><w:p><w:r><w:t>Nested</w:t></w:r></w:p></w:tc></w:tr></w:tbl>
                              <w:p><w:r><w:t>Cell tail</w:t></w:r></w:p></w:tc>
                            <w:tc><w:p><w:r><w:t>Right</w:t></w:r></w:p></w:tc>
                          </w:tr>
                        </w:tbl>
                        <w:p><w:r><w:t>After</w:t></w:r></w:p>
                      </w:{kind}>
                    </w:{part}>
                    """);
                Add(zip, $"word/_rels/{part}.xml.rels", """
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Id="rIdLink" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink" Target="https://example.com/note" TargetMode="External"/>
                    </Relationships>
                    """);
            }
        }
        input.Position = 0;
        var document = DocxReader.Read(input);
        document.Footnotes[1].Content.Select(p => p.PlainText).Should().Equal("Before", "Link", "Nested", "Cell tail", "Right", "After");
        document.Endnotes[1].Content.Select(p => p.PlainText).Should().Equal("Before", "Link", "Nested", "Cell tail", "Right", "After");
        document.Footnotes[1].Content[1].Runs.Single().HyperlinkUrl.Should().Be("https://example.com/note");
        document.Endnotes[1].Content[1].Runs.Single().HyperlinkUrl.Should().Be("https://example.com/note");
        document.Footnotes[1].Content[3].Runs[0].Text = "Edited tail";

        for (var pass = 0; pass < 2; pass++)
        {
            using var output = new MemoryStream();
            DocxWriter.Write(document, output);
            output.Position = 0;
            using (var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true))
            {
                System.Xml.Linq.XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                foreach (var part in new[] { "footnotes", "endnotes" })
                {
                    var root = System.Xml.Linq.XDocument.Parse(ReadText(zip, $"word/{part}.xml")).Root!;
                    var note = root.Elements().Single(e => (string?)e.Attribute(w + "id") == "1");
                    note.Elements().Select(e => e.Name.LocalName).Should().Equal("p", "tbl", "p");
                    var cells = note.Element(w + "tbl")!.Element(w + "tr")!.Elements(w + "tc").ToArray();
                    cells.Should().HaveCount(2);
                    cells[0].Elements().Where(e => e.Name != w + "tcPr").Select(e => e.Name.LocalName)
                        .Should().Equal("p", "tbl", "p");
                    ReadText(zip, $"word/_rels/{part}.xml.rels").Should().Contain("https://example.com/note");
                }
            }
            output.Position = 0;
            document = DocxReader.Read(output);
            document.Footnotes[1].Content[3].PlainText.Should().Be("Edited tail");
        }
    }

    [Fact]
    public void WrappedNoteTable_IsRejectedRatherThanFlattened()
    {
        using var input = BuildPackage();
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry("word/footnotes.xml")!.Delete();
            Add(zip, "word/footnotes.xml", """
                <w:footnotes xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:footnote w:id="1"><w:sdt><w:sdtContent><w:tbl><w:tr><w:tc><w:p/></w:tc></w:tr></w:tbl></w:sdtContent></w:sdt></w:footnote>
                </w:footnotes>
                """);
        }
        input.Position = 0;
        var read = () => DocxReader.Read(input);
        read.Should().Throw<NotSupportedException>();
    }

    private sealed class NoteCommandContext(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }

    [Fact]
    public void NoteTableCloneAndEdit_UndoRedoSaveKeepSharedCellParagraphs()
    {
        using var input = BuildPackage();
        var document = DocxReader.Read(input);
        var original = document.Footnotes[1];
        var clone = DocumentModelCloner.CloneFootnote(original, RevisionClonePolicy.Preserve);
        clone.Content[1].Should().NotBeSameAs(original.Content[1]);
        var cloneTable = clone.StoryBlocks.OfType<Table>().Single();
        cloneTable.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(clone.Content[1]);
        clone.Content[1].Runs[0].Text = "Edited table";
        original.Content[1].PlainText.Should().Be("Footnote table");

        var bus = new DocumentCommandBus(new NoteCommandContext(document));
        bus.Execute(new ReplaceNoteContentCommand(1, true, NoteStory.GetBlocks(clone.Content, clone.StoryBlocks)));

        void AssertSaved(string expected)
        {
            using var output = new MemoryStream();
            DocxWriter.Write(document, output);
            output.Position = 0;
            var reread = DocxReader.Read(output).Footnotes[1];
            reread.Content[1].PlainText.Should().Be(expected);
            reread.StoryBlocks.OfType<Table>().Single().Rows[0].Cells[0].Paragraphs[0]
                .Should().BeSameAs(reread.Content[1]);
        }

        AssertSaved("Edited table");
        bus.Undo().Should().BeTrue();
        AssertSaved("Footnote table");
        bus.Redo().Should().BeTrue();
        AssertSaved("Edited table");
    }

    [Fact]
    public void EndnoteClone_PreservesTableAndIndependentParagraphOwnership()
    {
        using var input = BuildPackage();
        var document = DocxReader.Read(input);
        var source = document.Footnotes[1];
        var endnote = new Endnote(2);
        NoteStory.Copy(source.Content, source.StoryBlocks, endnote.Content, endnote.StoryBlocks,
            block => DocumentModelCloner.CloneBlock(block, RevisionClonePolicy.Preserve));
        var clone = DocumentModelCloner.CloneEndnote(endnote, RevisionClonePolicy.Strip);
        clone.StoryBlocks.OfType<Table>().Single().Rows[0].Cells[0].Paragraphs[0]
            .Should().BeSameAs(clone.Content[1]);
        clone.Content[1].Should().NotBeSameAs(endnote.Content[1]);
        document.Endnotes[2] = clone;
        using var output = new MemoryStream();
        DocxWriter.Write(document, output);
        output.Position = 0;
        var reread = DocxReader.Read(output).Endnotes[2];
        reread.StoryBlocks.OfType<Table>().Should().ContainSingle();
        reread.Content[1].PlainText.Should().Be("Footnote table");
    }

    [Fact]
    public void CompareNoteTables_SaveReopenPreservesCellOwnershipAndRevisions()
    {
        TextDocument MakeDocument(string text)
        {
            using var input = BuildPackage();
            var doc = DocxReader.Read(input);
            doc.Blocks.Clear();
            var body = new Paragraph();
            body.Runs.Add(Run.FootnoteReference(1));
            body.Runs.Add(Run.EndnoteReference(1));
            doc.Blocks.Add(body);
            var foot = doc.Footnotes[1];
            foot.Content[1].Runs[0].Text = text;
            var end = new Endnote(1);
            NoteStory.Copy(foot.Content, foot.StoryBlocks, end.Content, end.StoryBlocks,
                block => DocumentModelCloner.CloneBlock(block, RevisionClonePolicy.Preserve));
            doc.Endnotes[1] = end;
            return doc;
        }

        var original = MakeDocument("old cell");
        var revised = MakeDocument("new cell");
        var compared = DocumentCompare.Compare(original, revised, "Reviewer", "2026-01-16T00:00:00Z");
        foreach (var (content, blocks) in new[]
        {
            (compared.Footnotes[1].Content, compared.Footnotes[1].StoryBlocks),
            (compared.Endnotes[1].Content, compared.Endnotes[1].StoryBlocks)
        })
        {
            var cell = blocks.OfType<Table>().Single().Rows[0].Cells[0];
            cell.Paragraphs[0].Should().BeSameAs(content[1]);
            cell.Paragraphs[0].Runs.Should().Contain(run => run.Revision != RevisionKind.None);
        }

        using var output = new MemoryStream();
        DocxWriter.Write(compared, output);
        output.Position = 0;
        var reread = DocxReader.Read(output);
        foreach (var (content, blocks) in new[]
        {
            (reread.Footnotes[1].Content, reread.Footnotes[1].StoryBlocks),
            (reread.Endnotes[1].Content, reread.Endnotes[1].StoryBlocks)
        })
        {
            var cell = blocks.OfType<Table>().Single().Rows[0].Cells[0];
            cell.Paragraphs[0].Should().BeSameAs(content[1]);
            cell.Paragraphs[0].Runs.Should().Contain(run => run.Revision != RevisionKind.None);
        }
    }

    private static MemoryStream BuildPackage()
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
                  <Override PartName="/word/footnotes.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml"/>
                  <Override PartName="/word/endnotes.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.endnotes+xml"/>
                  <Override PartName="/word/comments.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.comments+xml"/>
                </Types>
                """);
            Add(zip, "_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
                </Relationships>
                """);
            Add(zip, "word/document.xml", """
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body><w:p><w:r><w:t>Body</w:t></w:r></w:p><w:sectPr/></w:body>
                </w:document>
                """);
            Add(zip, "word/footnotes.xml", """
                <w:footnotes xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:footnote w:id="1">
                    <w:p><w:r><w:t>Footnote direct</w:t></w:r></w:p>
                    <w:tbl><w:tr><w:tc><w:tcPr/><w:p><w:r><w:t>Footnote table</w:t></w:r></w:p></w:tc></w:tr></w:tbl>
                  </w:footnote>
                </w:footnotes>
                """);
            Add(zip, "word/endnotes.xml", """
                <w:endnotes xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:endnote w:id="1"><w:sdt><w:sdtPr/><w:sdtContent><w:p><w:r><w:t>Endnote control</w:t></w:r></w:p></w:sdtContent></w:sdt></w:endnote>
                </w:endnotes>
                """);
            Add(zip, "word/comments.xml", """
                <w:comments xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:comment w:id="0" w:author="A" w:initials="A">
                    <w:tbl><w:tr><w:tc><w:tcPr/><w:p><w:r><w:t>Comment table</w:t></w:r></w:p></w:tc></w:tr></w:tbl>
                  </w:comment>
                </w:comments>
                """);
        }
        stream.Position = 0;
        return stream;
    }

    private static void Add(ZipArchive zip, string path, string xml)
    {
        var entry = zip.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(xml);
    }

    private static string ReadText(ZipArchive zip, string path)
    {
        using var reader = new StreamReader(zip.GetEntry(path)!.Open());
        return reader.ReadToEnd();
    }
}
