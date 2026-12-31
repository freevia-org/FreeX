using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellChangeCaseTests
{
    [Theory]
    [InlineData(false, CaseKind.Upper, "ABCD")]
    [InlineData(true, CaseKind.Lower, "abcd")]
    [InlineData(false, CaseKind.Toggle, "aBcD")]
    public async Task Directed_selection_preserves_runs_and_undo(bool reverse, CaseKind kind, string expected)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("xAb") { StyleId = "Strong" });
            paragraph.Runs.Add(new Run("CdY") { HyperlinkUrl = "https://example.com" });
            if (reverse) view.SetCellTextSelectionForTest(1, 0, 0, 0, 5, 0, 0, 0, 1);
            else view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 0, 0, 5);
            view.ChangeSelectionCase(kind);
            Assert.Equal("x" + expected + "Y", paragraph.PlainText);
            Assert.Equal("Strong", paragraph.Runs[0].StyleId);
            Assert.Equal("https://example.com", paragraph.Runs[1].HyperlinkUrl);
            Assert.Equal("Other", table.Rows[0].Cells[1].PlainText);
            Assert.Equal("Body", ((Paragraph)view.Document.Blocks[0]).PlainText);
            view.Undo();
            Assert.Equal("xAbCdY", paragraph.PlainText);
            view.Redo();
            Assert.Equal("x" + expected + "Y", paragraph.PlainText);
        }));
    }

    [Fact]
    public async Task Cross_cell_selection_uses_each_paragraph_and_is_one_undo()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            table.Rows[0].Cells[0] = new TableCell("first");
            table.Rows[0].Cells[1] = new TableCell("second");
            view.LoadDocument(view.Document);
            view.SetCellTextSelectionForTest(1, 0, 1, 0, 3, 0, 0, 0, 2);
            view.ChangeSelectionCase(CaseKind.Upper);
            Assert.Equal("fiRST", table.Rows[0].Cells[0].PlainText);
            Assert.Equal("SECond", table.Rows[0].Cells[1].PlainText);
            view.Undo();
            Assert.Equal("first", table.Rows[0].Cells[0].PlainText);
            Assert.Equal("second", table.Rows[0].Cells[1].PlainText);
            Assert.False(view.CanUndo);
        }));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Nested_selection_respects_enclosing_table_locks(int lockedDepth)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("nested");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var tables = new[] { outer, inner };
            if (lockedDepth >= 0)
                tables[lockedDepth].BlockContentControl = BlockContentControl.GroupRegion() with
                    { LockMode = ContentControlLockMode.ContentLocked };
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new global::Avalonia.Size(900, 4000));
            var stops = view.NestedCaretStopsForTest.ToArray();
            Assert.True(view.PlaceNestedCaretForTest(stops.First(s => s.Text == "nested" && s.Offset == 1).Point));
            Assert.True(view.PlaceNestedCaretForTest(stops.First(s => s.Text == "nested" && s.Offset == 5).Point, true));
            view.ChangeSelectionCase(CaseKind.Upper);
            Assert.Equal(lockedDepth < 0 ? "nESTEd" : "nested", inner.Rows[0].Cells[0].PlainText);
            Assert.Equal(lockedDepth < 0, view.CanUndo);
            if (lockedDepth < 0)
            {
                view.Undo();
                Assert.Equal("nested", inner.Rows[0].Cells[0].PlainText);
            }
        }));
    }

    [Fact]
    public async Task Locked_paragraph_and_run_reject_whole_selection()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var p = table.Rows[0].Cells[1].Paragraphs[0];
            p.BlockContentControl = BlockContentControl.GroupRegion() with { LockMode = ContentControlLockMode.ContentLocked };
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 0, 0, 1, 0, 5);
            view.ChangeSelectionCase(CaseKind.Upper);
            Assert.Equal("xAbCdY", table.Rows[0].Cells[0].PlainText);
            Assert.Equal("Other", p.PlainText);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task Tracked_case_retains_deletion_and_insertion_and_undo()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var p = table.Rows[0].Cells[0].Paragraphs[0];
            view.ToggleTrackChanges();
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 0, 0, 5);
            view.ChangeSelectionCase(CaseKind.Upper);
            Assert.Contains(p.Runs, r => r.Revision == RevisionKind.Deleted);
            Assert.Contains(p.Runs, r => r.Revision == RevisionKind.Inserted);
            view.Undo();
            Assert.Equal("xAbCdY", p.PlainText);
            Assert.DoesNotContain(p.Runs, r => r.Revision != RevisionKind.None);
        }));
    }

    [Fact]
    public async Task Tracked_case_preserves_the_changed_run_at_a_style_boundary()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var p = table.Rows[0].Cells[0].Paragraphs[0];
            p.Runs.Clear();
            p.Runs.Add(new Run("prefix") { StyleId = "Strong", HyperlinkUrl = "https://example.com/first" });
            p.Runs.Add(new Run("second") { StyleId = "Emphasis", HyperlinkUrl = "https://example.com/second" });
            view.ToggleTrackChanges();
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 6, 0, 0, 0, 12);
            view.ChangeSelectionCase(CaseKind.Upper);
            var inserted = Assert.Single(p.Runs, r => r.Revision == RevisionKind.Inserted);
            Assert.Equal("SECOND", inserted.Text);
            Assert.Equal("Emphasis", inserted.StyleId);
            Assert.Equal("https://example.com/second", inserted.HyperlinkUrl);
            view.Undo();
            Assert.Equal("prefixsecond", p.PlainText);
            Assert.Equal("Emphasis", p.Runs[1].StyleId);
            view.Redo();
            inserted = Assert.Single(p.Runs, r => r.Revision == RevisionKind.Inserted);
            Assert.Equal("Emphasis", inserted.StyleId);
            Assert.Equal("https://example.com/second", inserted.HyperlinkUrl);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tracked_case_then_typing_replaces_the_whole_selection(bool reverse)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            view.ToggleTrackChanges();
            if (reverse) view.SetCellTextSelectionForTest(1, 0, 0, 0, 5, 0, 0, 0, 1);
            else view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 0, 0, 5);
            view.ChangeSelectionCase(CaseKind.Upper);
            view.InsertText("Z");
            Assert.Equal("xZY", string.Concat(paragraph.Runs.Where(r => r.Revision != RevisionKind.Deleted).Select(r => r.Text)));
            view.Undo();
            Assert.Equal("xABCDY", string.Concat(paragraph.Runs.Where(r => r.Revision != RevisionKind.Deleted).Select(r => r.Text)));
            view.Undo();
            Assert.Equal("xAbCdY", paragraph.PlainText);
            view.Redo();
            Assert.Equal("xABCDY", string.Concat(paragraph.Runs.Where(r => r.Revision != RevisionKind.Deleted).Select(r => r.Text)));
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tracked_nested_case_then_typing_replaces_the_whole_selection(bool reverse)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("nested");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new global::Avalonia.Size(900, 4000));
            var stops = view.NestedCaretStopsForTest.ToArray();
            Assert.True(view.PlaceNestedCaretForTest(stops.First(s => s.Text == "nested" && s.Offset == (reverse ? 5 : 1)).Point));
            Assert.True(view.PlaceNestedCaretForTest(stops.First(s => s.Text == "nested" && s.Offset == (reverse ? 1 : 5)).Point, true));
            view.ToggleTrackChanges();
            view.ChangeSelectionCase(CaseKind.Upper);
            view.InsertText("Z");
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            string Visible() => string.Concat(paragraph.Runs.Where(r => r.Revision != RevisionKind.Deleted).Select(r => r.Text));
            Assert.Equal("nZd", Visible());
            view.Undo();
            Assert.Equal("nESTEd", Visible());
            view.Undo();
            Assert.Equal("nested", paragraph.PlainText);
        }));
    }

    private static (DocumentView, Table) CreateView()
    {
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0] = new TableCell("xAbCdY");
        table.Rows[0].Cells[1] = new TableCell("Other");
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Body"));
        doc.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(doc);
        return (view, table);
    }
}
