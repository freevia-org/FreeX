using FluentAssertions;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class HeaderFooterPaneProjectionTests
{
    [Fact]
    public void Linked_table_edit_preserves_geometry_watermark_identity_and_undo()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("first") { SectionBreak = new Section(new PageSettings()) });
        document.Blocks.Add(new Paragraph("second"));
        var paragraph = new Paragraph("original");
        var cell = new TableCell { WidthPt = 120, GridSpan = 2, ShadingColorHex = "#123456" };
        cell.Paragraphs.Add(paragraph);
        var row = new TableRow { HeightPt = 35 };
        row.Cells.Add(cell);
        var table = new Table { PreferredWidthPt = 120, TableStyleId = "TableGrid" };
        table.ColumnWidthsPt.AddRange([60, 60]);
        table.Rows.Add(row);
        var original = new HeaderFooter { Table = table, WatermarkOptions = new WatermarkOptions("mark") { ImageBytes = [1, 2, 3] } };
        original.Paragraphs.Add(paragraph);
        document.Sections[0].HeadersFooters.Header = original;

        var pane = HeaderFooterPaneProjection.CreateDocument(original, document);
        var editedTable = pane.Blocks.OfType<Table>().Single();
        editedTable.Rows[0].Cells[0].Paragraphs[0].Runs[0].Text = "edited";
        HeaderFooterPaneProjection.TryCreateStory(pane, original, out var edited).Should().BeTrue();
        HeaderFooterTableParagraphMap.TryResolveAddress(edited, 0, out _).Should().BeTrue();
        edited.Table!.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(edited.Paragraphs[0]);
        edited.Table.ColumnWidthsPt.Should().Equal(60, 60);
        edited.Table.Rows[0].Cells[0].GridSpan.Should().Be(2);
        edited.WatermarkOptions!.ImageBytes.Should().Equal(1, 2, 3).And.NotBeSameAs(original.WatermarkOptions.ImageBytes);
        original.PlainText.Should().Be("original");

        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new CommitHeaderFooterPaneCommand(document.Sections, 1, HeaderFooterSlotKind.Header, edited));
        document.Sections[0].HeadersFooters.Header.Should().BeSameAs(edited);
        document.Sections[1].HeadersFooters.Header.Should().BeNull();
        bus.Undo().Should().BeTrue();
        document.Sections[0].HeadersFooters.Header.Should().BeSameAs(original);
        bus.Redo().Should().BeTrue();
        document.Sections[0].HeadersFooters.Header.Should().BeSameAs(edited);
    }

    [Fact]
    public void Clone_and_unlink_preserve_shared_table_paragraphs()
    {
        var paragraph = new Paragraph("cell");
        var cell = new TableCell();
        cell.Paragraphs.Add(paragraph);
        var nestedParagraph = new Paragraph("nested");
        var nestedCell = new TableCell();
        nestedCell.Paragraphs.Add(nestedParagraph);
        var nestedRow = new TableRow();
        nestedRow.Cells.Add(nestedCell);
        var nested = new Table();
        nested.Rows.Add(nestedRow);
        cell.NestedTables.Add(nested);
        var row = new TableRow();
        row.Cells.Add(cell);
        var table = new Table();
        table.Rows.Add(row);
        var story = new HeaderFooter { Table = table, WatermarkOptions = new WatermarkOptions("draft") };
        story.Paragraphs.Add(paragraph);
        story.Paragraphs.Add(nestedParagraph);
        var clone = DocumentModelCloner.CloneHeaderFooter(story, RevisionClonePolicy.Preserve)!;
        HeaderFooterTableParagraphMap.TryResolveAddress(clone, 0, out _).Should().BeTrue();
        clone.Paragraphs[0].Should().NotBeSameAs(paragraph);
        clone.Paragraphs[1].Should().BeSameAs(clone.Table!.Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].Paragraphs[0]);
        var pane = HeaderFooterPaneProjection.CreateDocument(story, TextDocument.CreateEmpty());
        pane.Blocks.Should().ContainSingle();
        HeaderFooterPaneProjection.TryCreateStory(pane, story, out var projected).Should().BeTrue();
        projected.Paragraphs.Should().HaveCount(2);
        projected.Paragraphs[1].Should().BeSameAs(projected.Table!.Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].Paragraphs[0]);
        clone.WatermarkOptions!.Text.Should().Be("draft");
    }

    [Fact]
    public void Unsupported_multiple_tables_are_not_silently_discarded()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Add(new Table());
        document.Blocks.Add(new Table());
        HeaderFooterPaneProjection.TryCreateStory(document, null, out _).Should().BeFalse();
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }
}
