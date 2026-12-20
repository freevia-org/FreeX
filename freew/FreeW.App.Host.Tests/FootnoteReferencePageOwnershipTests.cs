using System.Collections.Generic;
using System.Linq;
using FreeW.App.Host.Editing;

namespace FreeW.App.Host.Tests;

/// <summary>
/// A footnote belongs to the page that carries its REFERENCE mark, which for a paragraph that splits
/// across pages is a later page than the one the paragraph starts on (Word).
/// </summary>
public sealed class FootnoteReferencePageOwnershipTests
{
    [Fact]
    public void ModelBlockFallback_IncludesNestedTableReferences()
    {
        var nested = new Table();
        var nestedRow = new TableRow();
        var nestedCell = new TableCell();
        nestedCell.Paragraphs.Add(new Paragraph { Runs = { Run.FootnoteReference(2) } });
        nestedRow.Cells.Add(nestedCell);
        nested.Rows.Add(nestedRow);
        var outer = new Table();
        var row = new TableRow();
        var cell = new TableCell();
        cell.Paragraphs.Add(new Paragraph { Runs = { Run.FootnoteReference(1) } });
        cell.NestedTables.Add(nested);
        row.Cells.Add(cell);
        outer.Rows.Add(row);

        PaginationEngine.FootnoteIdsInModelBlock(outer).Should().Equal(1, 2);
    }

    [StaFact]
    public void HostedNestedReference_UsesItsOuterPageAlongsideDirectReferences()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Footnotes[1] = new Footnote(1, "Direct note.");
        doc.Footnotes[2] = new Footnote(2, "Nested note.");
        var outer = Table.Create(2, 1);
        outer.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(1));
        outer.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("word", 900))));
        var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(2));
        outer.Rows[1].Cells[0].NestedTables.Add(nested);
        doc.Blocks.Add(outer);

        var editor = new DocumentView();
        editor.LoadModel(doc);
        var flow = PrintLayout.BuildPaginatedDocument(editor);
        var paginator = (System.Windows.Documents.DynamicDocumentPaginator)
            ((System.Windows.Documents.IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.ComputePageCount();
        var markers = DocumentView.CollectFootnoteMarkers(flow.Blocks, includeAutomationIdMarks: true);
        markers.Select(marker => marker.FootnoteId).Should().BeEquivalentTo(new[] { 1, 2 });
        markers.Single(marker => marker.FootnoteId == 1).Position.Parent
            .Should().BeOfType<System.Windows.Documents.Run>();
        markers.Single(marker => marker.FootnoteId == 2).Position.Parent
            .Should().BeOfType<System.Windows.Documents.BlockUIContainer>();
        var directPage = paginator.GetPageNumber(markers.Single(marker => marker.FootnoteId == 1).Position);
        var nestedPage = paginator.GetPageNumber(markers.Single(marker => marker.FootnoteId == 2).Position);
        nestedPage.Should().BeGreaterThan(directPage, "the nested host is in the later row");
        var owners = PaginationEngine.ComputeFootnotePageOwnership(flow, paginator);
        owners[directPage].Should().ContainSingle().Which.Should().Be(1);
        owners[nestedPage].Should().ContainSingle().Which.Should().Be(2);
    }

    [StaFact]
    public void NoteOfAReferenceInTheSplitOffTail_BelongsToThePageShowingTheReference()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Footnotes[1] = new Footnote(1, "Short note body.");
        doc.Blocks.Add(new Paragraph("Opening paragraph."));
        var long1 = new Paragraph();
        long1.Runs.Add(new Run(string.Join(" ", Enumerable.Range(1, 900).Select(i => $"word{i:0000}"))));
        long1.Runs.Add(Run.FootnoteReference(1));
        doc.Blocks.Add(long1);

        var editor = new DocumentView();
        editor.LoadModel(doc);
        var segments = new List<PaginationEngine.SegmentPagination>();
        PaginationEngine.ComputeBlockPageAssignment(editor, out var totalPages, segments);

        totalPages.Should().BeGreaterThan(1, "the paragraph must straddle a page boundary");
        var owners = segments.Where(s => s.PageFootnoteIds is { } ids && ids.Contains(1))
            .Select(s => s.PageOffset).ToList();
        owners.Should().Equal(new[] { totalPages - 1 }, "the reference is on the paragraph's last page");
        segments.Where(s => s.PageOffset < totalPages - 1).Select(s => s.FootnoteReserveDip)
            .Should().OnlyContain(reserve => reserve == 0);
    }
}
