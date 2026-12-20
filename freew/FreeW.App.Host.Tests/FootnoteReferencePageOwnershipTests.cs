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
    public void RepeatedHeader_DoesNotClaimHostedOrNestedNotesAgain()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Page.WidthPt = 612;
        doc.Page.HeightPt = 300;
        doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 36;
        doc.Page.MarginTopPt = doc.Page.MarginBottomPt = 36;
        doc.Blocks.Clear();
        doc.Footnotes[1] = new Footnote(1, "Header note.");
        doc.Footnotes[2] = new Footnote(2, "Nested header note.");
        var table = Table.Create(17, 1);
        table.Formatting = new TableFormatting { HeaderRow = true, RepeatHeaderRow = true };
        table.Rows[0].HeightPt = 30;
        table.Rows[0].HeightRule = TableRowHeightRule.AtLeast;
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(1));
        var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(2));
        table.Rows[0].Cells[0].NestedTables.Add(nested);
        for (var i = 1; i < table.Rows.Count; i++)
            table.Rows[i].Cells[0] = new TableCell($"Body row {i}");
        doc.Blocks.Add(table);

        var editor = new DocumentView();
        editor.LoadModel(doc);
        var flow = PrintLayout.BuildPaginatedDocument(editor);
        flow.Blocks.OfType<System.Windows.Documents.Section>().Should().HaveCountGreaterThan(1,
            "the table must have repeated header copies");
        var markers = DocumentView.CollectFootnoteMarkers(flow.Blocks, includeAutomationIdMarks: true);
        markers.Select(marker => marker.FootnoteId).Should().BeEquivalentTo(new[] { 1, 2 });
        var paginator = (System.Windows.Documents.DynamicDocumentPaginator)
            ((System.Windows.Documents.IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.ComputePageCount();
        var owners = PaginationEngine.ComputeFootnotePageOwnership(flow, paginator);
        owners.Values.SelectMany(ids => ids).Should().BeEquivalentTo(new[] { 1, 2 });
    }

    [StaFact]
    public void MultipleHostedReferences_RetainEachIdentityAtTheHostPage()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        for (var id = 1; id <= 4; id++)
            doc.Footnotes[id] = new Footnote(id, $"Note {id}.");
        var outer = Table.Create(3, 1);
        outer.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(1));
        outer.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("word", 900))));
        var first = Table.Create(1, 1);
        first.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(2));
        first.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(3));
        outer.Rows[1].Cells[0].NestedTables.Add(first);
        var second = Table.Create(1, 1);
        second.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(4));
        outer.Rows[2].Cells[0].NestedTables.Add(second);
        doc.Blocks.Add(outer);

        var editor = new DocumentView();
        editor.LoadModel(doc);
        var flow = PrintLayout.BuildPaginatedDocument(editor);
        var paginator = (System.Windows.Documents.DynamicDocumentPaginator)
            ((System.Windows.Documents.IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.ComputePageCount();
        var markers = DocumentView.CollectFootnoteMarkers(flow.Blocks, includeAutomationIdMarks: true);
        markers.Select(marker => marker.FootnoteId).Should().BeEquivalentTo(new[] { 1, 2, 3, 4 });
        var byId = markers.ToDictionary(marker => marker.FootnoteId);
        byId[2].Position.CompareTo(byId[3].Position).Should().Be(0, "both notes share one hosted table");
        byId[2].Position.CompareTo(byId[4].Position).Should().BeNegative("the other table has its own host");
        var owners = PaginationEngine.ComputeFootnotePageOwnership(flow, paginator);
        owners[paginator.GetPageNumber(byId[2].Position)].Should().Contain(new[] { 2, 3 });
        owners[paginator.GetPageNumber(byId[4].Position)].Should().Contain(4);
        owners.Values.SelectMany(ids => ids).Should().BeEquivalentTo(new[] { 1, 2, 3, 4 });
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
    public void RepeatedHeader_DoesNotClaimHostedOrNestedNotesAgain()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Page.WidthPt = 612;
        doc.Page.HeightPt = 300;
        doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 36;
        doc.Page.MarginTopPt = doc.Page.MarginBottomPt = 36;
        doc.Blocks.Clear();
        doc.Footnotes[1] = new Footnote(1, "Header note.");
        doc.Footnotes[2] = new Footnote(2, "Nested header note.");
        var table = Table.Create(17, 1);
        table.Formatting = new TableFormatting { HeaderRow = true, RepeatHeaderRow = true };
        table.Rows[0].HeightPt = 30;
        table.Rows[0].HeightRule = TableRowHeightRule.AtLeast;
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(1));
        var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(2));
        table.Rows[0].Cells[0].NestedTables.Add(nested);
        for (var i = 1; i < table.Rows.Count; i++)
            table.Rows[i].Cells[0] = new TableCell($"Body row {i}");
        doc.Blocks.Add(table);

        var editor = new DocumentView();
        editor.LoadModel(doc);
        var flow = PrintLayout.BuildPaginatedDocument(editor);
        flow.Blocks.OfType<System.Windows.Documents.Section>().Should().HaveCountGreaterThan(1,
            "the table must have repeated header copies");
        var markers = DocumentView.CollectFootnoteMarkers(flow.Blocks, includeAutomationIdMarks: true);
        markers.Select(marker => marker.FootnoteId).Should().BeEquivalentTo(new[] { 1, 2 });
        var paginator = (System.Windows.Documents.DynamicDocumentPaginator)
            ((System.Windows.Documents.IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.ComputePageCount();
        var owners = PaginationEngine.ComputeFootnotePageOwnership(flow, paginator);
        owners.Values.SelectMany(ids => ids).Should().BeEquivalentTo(new[] { 1, 2 });
    }

    [StaFact]
    public void MultipleHostedReferences_RetainEachIdentityAtTheHostPage()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        for (var id = 1; id <= 4; id++)
            doc.Footnotes[id] = new Footnote(id, $"Note {id}.");
        var outer = Table.Create(3, 1);
        outer.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(1));
        outer.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("word", 900))));
        var first = Table.Create(1, 1);
        first.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(2));
        first.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(3));
        outer.Rows[1].Cells[0].NestedTables.Add(first);
        var second = Table.Create(1, 1);
        second.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(4));
        outer.Rows[2].Cells[0].NestedTables.Add(second);
        doc.Blocks.Add(outer);

        var editor = new DocumentView();
        editor.LoadModel(doc);
        var flow = PrintLayout.BuildPaginatedDocument(editor);
        var paginator = (System.Windows.Documents.DynamicDocumentPaginator)
            ((System.Windows.Documents.IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.ComputePageCount();
        var markers = DocumentView.CollectFootnoteMarkers(flow.Blocks, includeAutomationIdMarks: true);
        markers.Select(marker => marker.FootnoteId).Should().BeEquivalentTo(new[] { 1, 2, 3, 4 });
        var byId = markers.ToDictionary(marker => marker.FootnoteId);
        byId[2].Position.CompareTo(byId[3].Position).Should().Be(0, "both notes share one hosted table");
        byId[2].Position.CompareTo(byId[4].Position).Should().BeNegative("the other table has its own host");
        var owners = PaginationEngine.ComputeFootnotePageOwnership(flow, paginator);
        owners[paginator.GetPageNumber(byId[2].Position)].Should().Contain(new[] { 2, 3 });
        owners[paginator.GetPageNumber(byId[4].Position)].Should().Contain(4);
        owners.Values.SelectMany(ids => ids).Should().BeEquivalentTo(new[] { 1, 2, 3, 4 });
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
