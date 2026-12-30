using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests.Printing;

public sealed class PrintSelectionDocumentTests
{
    [Fact]
    public async Task Rectangular_table_selection_keeps_numbering_from_unselected_cells()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var source = TextDocument.CreateEmpty();
            source.Blocks.Clear();
            var table = Table.Create(1, 3);
            foreach (var cell in table.Rows[0].Cells)
                cell.Paragraphs[0].Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number };
            source.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(source);
            view.SetCellBlockSelection(0, 0, 1, 0, 2);

            var selected = view.CreateSelectionPrintDocument()!;
            var copied = selected.Blocks.Should().ContainSingle().Which.Should().BeOfType<Table>().Subject;
            var sequence = new DocumentListMarkerSequencePlanner();
            copied.Rows[0].Cells.Select(cell => sequence.Advance(cell.Paragraphs[0]).MarkerText)
                .Should().Equal("2.", "3.");
        });
        Assert.True(ran);
    }

    [Fact]
    public void Selection_print_keeps_multilevel_labels_from_unselected_ancestors()
    {
        var source = TextDocument.CreateEmpty();
        source.Blocks.Clear();
        foreach (var level in new[] { 0, 0, 1, 1 })
            source.Blocks.Add(new Paragraph("item")
            {
                Formatting = ParagraphFormatting.Default with { ListKind = ListKind.MultiLevel, ListLevel = level }
            });
        var view = new DocumentView();
        view.LoadDocument(source);
        view.SetSelectionRangePublic(3, 0, 3, 4);

        var selected = view.CreateSelectionPrintDocument()!;
        var paragraph = selected.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Subject;
        new DocumentListMarkerSequencePlanner().Advance(paragraph).MarkerText.Should().Be("2.2.");
        ((Paragraph)source.Blocks[3]).Formatting.ListKind.Should().Be(ListKind.MultiLevel);
    }

    [Fact]
    public void Selection_print_keeps_imported_numbering_after_omitted_items()
    {
        var source = TextDocument.CreateEmpty();
        source.Blocks.Clear();
        source.Preserved.OriginalNumbering = System.Xml.Linq.XElement.Parse("""
            <w:numbering xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:abstractNum w:abstractNumId="1"><w:lvl w:ilvl="0"><w:start w:val="4" />
                <w:numFmt w:val="upperRoman" /><w:lvlText w:val="%1." /></w:lvl></w:abstractNum>
              <w:num w:numId="7"><w:abstractNumId w:val="1" /></w:num>
            </w:numbering>
            """);
        for (var i = 0; i < 3; i++)
            source.Blocks.Add(new Paragraph("item") { PreservedNumbering = new PreservedNumbering(7, 0) });
        var view = new DocumentView();
        view.LoadDocument(source);
        view.SetSelectionRangePublic(2, 0, 2, 4);

        var selected = view.CreateSelectionPrintDocument()!;
        var paragraph = selected.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Subject;
        new DocumentListMarkerSequencePlanner().Advance(paragraph).MarkerText.Should().Be("VI.");
        PreservedNumberingMarkerPlanner.BuildByParagraph(source)[(Paragraph)source.Blocks[2]].Text.Should().Be("VI.");
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void Selection_print_preserves_paragraph_layout_only_when_its_start_is_selected(int start, bool includesStart)
    {
        var source = TextDocument.CreateEmpty();
        source.Blocks.Clear();
        var paragraph = new Paragraph("Drop cap text")
        {
            DropCap = new DropCapLayoutIntent(DropCapPosition.Dropped, 3, 42, 6),
            PreservedNumbering = new PreservedNumbering(42, 1)
        };
        source.Blocks.Add(paragraph);
        source.Preserved.OriginalNumbering = new System.Xml.Linq.XElement("numbering");
        var view = new DocumentView();
        view.LoadDocument(source);
        view.SetSelectionRangePublic(0, start, 0, 8);

        var selected = view.CreateSelectionPrintDocument()!;
        var printed = selected.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Subject;
        printed.DropCap.Should().Be(includesStart ? paragraph.DropCap : null);
        printed.PreservedNumbering.Should().Be(paragraph.PreservedNumbering);
        selected.Preserved.OriginalNumbering.Should().NotBeSameAs(source.Preserved.OriginalNumbering);
        selected.Preserved.OriginalNumbering!.Name.Should().Be(source.Preserved.OriginalNumbering!.Name);
    }

    [Fact]
    public async Task Selected_table_print_preserves_nested_note_stories()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var source = TextDocument.CreateEmpty();
            source.Blocks.Clear();
            var table = Table.Create(1, 3);
            var nested = Table.Create(1, 1);
            var paragraph = nested.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Add(Run.FootnoteReference(1));
            table.Rows[0].Cells[0].NestedTables.Add(nested);
            table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
            source.Blocks.Add(table);
            source.Footnotes[1] = new Footnote(1, "Nested note");
            source.Footnotes[2] = new Footnote(2, "Unselected note");
            var view = new DocumentView();
            view.LoadDocument(source);
            view.SetCellBlockSelection(0, 0, 0, 0, 1);

            var selected = view.CreateSelectionPrintDocument()!;
            selected.Footnotes.Should().ContainKey(1);
            selected.Footnotes.Should().NotContainKey(2);
            var printedTable = selected.Blocks.Should().ContainSingle().Which.Should().BeOfType<Table>().Subject;
            printedTable.Should().NotBeSameAs(table);
            printedTable.Rows[0].Cells[0].NestedTables.Should().ContainSingle();
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Selection_spanning_sections_preserves_their_page_geometry(bool reverse)
    {
        var source = TextDocument.CreateEmpty();
        source.Blocks.Clear();
        source.Page.WidthPt = 800;
        source.Blocks.Add(new Paragraph("first section")
        {
            SectionBreak = new Section(new PageSettings { WidthPt = 500 }, SectionBreakKind.NextPage)
        });
        source.Blocks.Add(new Paragraph("second section"));
        var view = new DocumentView();
        view.LoadDocument(source);
        if (reverse) view.SetSelectionRangePublic(1, 4, 0, 2);
        else view.SetSelectionRangePublic(0, 2, 1, 4);

        var selected = view.CreateSelectionPrintDocument()!;
        var paragraphs = selected.Blocks.OfType<Paragraph>().ToArray();
        paragraphs.Should().HaveCount(2);
        paragraphs[0].SectionBreak!.Page.WidthPt.Should().Be(500);
        paragraphs[0].SectionBreak.Should().NotBeSameAs(((Paragraph)source.Blocks[0]).SectionBreak);
        selected.Page.WidthPt.Should().Be(800);
        paragraphs[0].SectionBreak!.HeadersFooters.Header.Should().BeNull();
    }

    [Fact]
    public void Selection_print_snapshot_preserves_formatting_and_page_setup_without_mutating_source()
    {
        var source = TextDocument.CreateEmpty();
        source.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("before "));
        paragraph.Runs.Add(new Run("selected", RunFormatting.Default with { Bold = true }));
        paragraph.Runs.Add(new Run(" after"));
        source.Blocks.Add(paragraph);
        source.Page.MarginLeftPt = 91;
        source.Page.Landscape = true;
        source.CompatibilityMode = 12;
        source.DoNotFlipMirrorIndents = true;
        source.CompatibilityFlags.Add("usePrinterMetrics");
        source.DefaultParagraph = source.DefaultParagraph with { MirrorIndents = true };
        var view = new DocumentView();
        view.LoadDocument(source);
        view.CreateSelectionPrintDocument().Should().BeNull();
        view.SetSelectionRangePublic(0, 7, 0, 15);

        var selected = view.CreateSelectionPrintDocument();
        selected.Should().NotBeNull();
        var printed = selected!.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Subject;
        printed.PlainText.Should().Be("selected");
        printed.Runs.Single().Formatting.Bold.Should().BeTrue();
        selected.Page.MarginLeftPt.Should().Be(91);
        selected.Page.Landscape.Should().BeTrue();
        selected.CompatibilityMode.Should().Be(12);
        selected.DoNotFlipMirrorIndents.Should().BeTrue();
        selected.CompatibilityFlags.Should().Contain("usePrinterMetrics");
        selected.CompatibilityFlags.Should().NotBeSameAs(source.CompatibilityFlags);
        selected.DefaultParagraph.MirrorIndents.Should().BeTrue();
        paragraph.PlainText.Should().Be("before selected after");
        selected.Header.Should().BeNull();
    }
}
