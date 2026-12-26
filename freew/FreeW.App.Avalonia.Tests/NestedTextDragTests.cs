using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NestedTextDragTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Drag_between_separate_nested_tables_with_identical_cell_addresses(bool copy, bool tracked)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var first = Table.Create(1, 1);
            first.Rows[0].Cells[0] = new TableCell("ABCDE");
            var second = Table.Create(1, 1);
            second.Rows[0].Cells[0] = new TableCell("XYZ");
            var outerA = Table.Create(1, 1);
            var outerB = Table.Create(1, 1);
            outerA.Rows[0].Cells[0].NestedTables.Add(first);
            outerB.Rows[0].Cells[0].NestedTables.Add(second);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outerA);
            document.Blocks.Add(outerB);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 3000));
            var stops = view.NestedCaretStopsForTest.ToArray();
            if (tracked) view.ToggleTrackChanges();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "ABCDE" && s.Offset == 1).Point).Should().BeTrue();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "ABCDE" && s.Offset == 3).Point, true).Should().BeTrue();
            view.TryArmNestedTextDragForTest(stops.Single(s => s.Text == "ABCDE" && s.Offset == 2).Point).Should().BeTrue();
            var drop = stops.Single(s => s.Text == "XYZ" && s.Offset == 1).Point;
            view.UpdateNestedTextDragForTest(drop, copy);
            view.CommitNestedTextDragForTest(drop, copy);
            if (tracked) view.AcceptAllRevisions().Should().BeTrue();
            first.Rows[0].Cells[0].PlainText.Should().Be(copy ? "ABCDE" : "ADE");
            second.Rows[0].Cells[0].PlainText.Should().Be("XBCYZ");
            if (!tracked)
            {
                view.Undo();
                first.Rows[0].Cells[0].PlainText.Should().Be("ABCDE");
                second.Rows[0].Cells[0].PlainText.Should().Be("XYZ");
            }
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Cross_cell_multi_paragraph_drag_preserves_review_and_undo(bool copy, bool tracked)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 2);
            var source = inner.Rows[0].Cells[0];
            source.Paragraphs.Clear();
            source.Paragraphs.Add(new Paragraph("abc"));
            source.Paragraphs.Add(new Paragraph("def"));
            var destination = inner.Rows[0].Cells[1];
            destination.Paragraphs.Clear();
            destination.Paragraphs.Add(new Paragraph("XYZ"));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            var stops = view.NestedCaretStopsForTest.ToArray();
            if (tracked) view.ToggleTrackChanges();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "abc" && s.Offset == 1).Point).Should().BeTrue();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "def" && s.Offset == 2).Point, true).Should().BeTrue();
            view.TryArmNestedTextDragForTest(stops.Single(s => s.Text == "abc" && s.Offset == 2).Point).Should().BeTrue();
            var drop = stops.Single(s => s.Text == "XYZ" && s.Offset == 1).Point;
            view.UpdateNestedTextDragForTest(drop, copy);
            view.CommitNestedTextDragForTest(drop, copy);
            if (tracked) view.AcceptAllRevisions().Should().BeTrue();
            destination.Paragraphs.Select(p => p.PlainText).Should().Equal("Xbc", "deYZ");
            source.Paragraphs.Select(p => p.PlainText).Should().Equal(copy ? ["abc", "def"] : ["af"]);
            if (!tracked)
            {
                view.Undo();
                destination.PlainText.Should().Be("XYZ");
                source.Paragraphs.Select(p => p.PlainText).Should().Equal("abc", "def");
            }
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tracked_move_reconciles_insertions_removed_from_end_paragraph(bool accept)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = inner.Rows[0].Cells[0];
            cell.Paragraphs.Clear();
            cell.Paragraphs.Add(new Paragraph("abc"));
            var end = new Paragraph();
            end.Runs.Clear();
            end.Runs.Add(new Run("de") { Revision = RevisionKind.Inserted, RevisionAuthor = "FreeW User" });
            end.Runs.Add(new Run("fgh"));
            cell.Paragraphs.Add(end);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            var stops = view.NestedCaretStopsForTest.ToArray();
            view.ToggleTrackChanges();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "abc" && s.Offset == 1).Point).Should().BeTrue();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "defgh" && s.Offset == 2).Point, true).Should().BeTrue();
            view.TryArmNestedTextDragForTest(stops.Single(s => s.Text == "abc" && s.Offset == 2).Point).Should().BeTrue();
            var drop = stops.Single(s => s.Text == "defgh" && s.Offset == 5).Point;
            view.UpdateNestedTextDragForTest(drop, false);
            view.CommitNestedTextDragForTest(drop, false);
            if (accept) view.AcceptAllRevisions().Should().BeTrue();
            else view.RejectAllRevisions().Should().BeTrue();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal(accept ? ["afghbc", "de"] : ["abc", "fgh"]);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Tracked_multi_paragraph_move_preserves_review_boundaries(bool before, bool accept)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = inner.Rows[0].Cells[0];
            cell.Paragraphs.Clear();
            foreach (var text in new[] { "abc", "", "defgh" }) cell.Paragraphs.Add(new Paragraph(text));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            var stops = view.NestedCaretStopsForTest.ToArray();
            view.ToggleTrackChanges();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "abc" && s.Offset == 1).Point).Should().BeTrue();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "defgh" && s.Offset == 2).Point, true).Should().BeTrue();
            view.TryArmNestedTextDragForTest(stops.Single(s => s.Text == "abc" && s.Offset == 2).Point).Should().BeTrue();
            var drop = before ? stops.Single(s => s.Text == "abc" && s.Offset == 0).Point
                : stops.Single(s => s.Text == "defgh" && s.Offset == 5).Point;
            view.UpdateNestedTextDragForTest(drop, false);
            view.CommitNestedTextDragForTest(drop, false);
            if (accept) view.AcceptAllRevisions().Should().BeTrue();
            else view.RejectAllRevisions().Should().BeTrue();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal(!accept
                ? ["abc", "", "defgh"] : before ? ["bc", "", "deafgh"] : ["afghbc", "", "de"]);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Multi_paragraph_move_remaps_drop_and_preserves_empty_paragraphs(bool before)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = inner.Rows[0].Cells[0];
            cell.Paragraphs.Clear();
            foreach (var text in new[] { "abc", "", "defgh" }) cell.Paragraphs.Add(new Paragraph(text));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            var stops = view.NestedCaretStopsForTest.ToArray();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "abc" && s.Offset == 1).Point).Should().BeTrue();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "defgh" && s.Offset == 2).Point, true).Should().BeTrue();
            view.TryArmNestedTextDragForTest(stops.Single(s => s.Text == "abc" && s.Offset == 2).Point).Should().BeTrue();
            var drop = before ? stops.Single(s => s.Text == "abc" && s.Offset == 0).Point
                : stops.Single(s => s.Text == "defgh" && s.Offset == 5).Point;
            view.UpdateNestedTextDragForTest(drop, false);
            view.CommitNestedTextDragForTest(drop, false);
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal(before
                ? ["bc", "", "deafgh"] : ["afghbc", "", "de"]);
            view.Undo();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("abc", "", "defgh");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tracked_nested_move_can_be_accepted_or_rejected(bool accept)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("ABCDEFG");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            var stops = view.NestedCaretStopsForTest.Where(s => s.Text == "ABCDEFG").ToArray();
            view.ToggleTrackChanges();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Offset == 2).Point).Should().BeTrue();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Offset == 4).Point, true).Should().BeTrue();
            view.TryArmNestedTextDragForTest(stops.Single(s => s.Offset == 3).Point).Should().BeTrue();
            var drop = stops.Single(s => s.Offset == 7).Point;
            view.UpdateNestedTextDragForTest(drop, false);
            view.CommitNestedTextDragForTest(drop, false);
            var cell = inner.Rows[0].Cells[0];
            cell.PlainText.Should().Be("ABCDEFGCD");
            if (accept) view.AcceptAllRevisions().Should().BeTrue();
            else view.RejectAllRevisions().Should().BeTrue();
            cell.PlainText.Should().Be(accept ? "ABEFGCD" : "ABCDEFG");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Move_or_copy_nested_selection_preserves_format_and_undo(bool copy, bool before)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("AB"));
            paragraph.Runs.Add(new Run("CD") { Formatting = RunFormatting.Default with { Bold = true } });
            paragraph.Runs.Add(new Run("EFG"));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            var stops = view.NestedCaretStopsForTest.Where(s => s.Text == "ABCDEFG").ToArray();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Offset == 2).Point).Should().BeTrue();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Offset == 4).Point, true).Should().BeTrue();
            view.TryArmNestedTextDragForTest(stops.Single(s => s.Offset == 3).Point).Should().BeTrue();
            var drop = stops.Single(s => s.Offset == (before ? 0 : 7)).Point;
            view.UpdateNestedTextDragForTest(drop, copy);
            view.CommitNestedTextDragForTest(drop, copy);
            var cell = inner.Rows[0].Cells[0];
            cell.PlainText.Should().Be(copy
                ? (before ? "CDABCDEFG" : "ABCDEFGCD")
                : (before ? "CDABEFG" : "ABEFGCD"));
            cell.Paragraphs.SelectMany(p => p.Runs).Should().Contain(r => r.Text == "CD" && r.Formatting.Bold);
            view.Undo();
            cell.PlainText.Should().Be("ABCDEFG");
        });
        ran.Should().BeTrue();
    }
}
