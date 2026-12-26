using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewCellTextDragTests
{
    private static Point CellPoint(DocumentView view, int col, int offset, bool atEnd = false)
    {
        view.PlaceCaretInCell(0, 0, col, 0, offset);
        var start = view.CaretRectForTest!.Value;
        if (atEnd) return new Point(start.X, start.Y + start.Height / 2);
        view.PlaceCaretInCell(0, 0, col, 0, offset + 1);
        var end = view.CaretRectForTest!.Value;
        return new Point(start.X + (end.X - start.X) * 0.25, start.Y + start.Height / 2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Tracked_cell_move_keeps_deleted_text_and_marks_the_destination(int destination)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 2);
            table.Rows[0].Cells[0] = new TableCell("ABCDEFG");
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            document.Blocks.Add(new Paragraph("target"));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var press = CellPoint(view, 0, 3);
            Point drop;
            if (destination == 3)
            {
                view.MoveCaretToBlockForTest(1, 6);
                var rect = view.CaretRectForTest!.Value;
                drop = new Point(rect.X, rect.Y + rect.Height / 2);
            }
            else drop = destination switch
            {
                0 => CellPoint(view, 0, 0, true),
                1 => CellPoint(view, 0, 7, true),
                _ => CellPoint(view, 1, 0, true)
            };
            view.ToggleTrackChanges();
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 2, 0, 0, 0, 4);
            view.TryArmCellTextDragForTest(press).Should().BeTrue();
            view.UpdateCellTextDragForTest(drop, false);
            view.CommitCellTextDragForTest(drop, false);
            var runs = table.Rows[0].Cells.SelectMany(c => c.Paragraphs).SelectMany(p => p.Runs)
                .Concat(document.Blocks.OfType<Paragraph>().SelectMany(p => p.Runs)).ToArray();
            runs.Should().Contain(r => r.Text == "CD" && r.Revision == RevisionKind.Deleted);
            runs.Should().Contain(r => r.Text == "CD" && r.Revision == RevisionKind.Inserted);
            if (destination < 2)
                table.Rows[0].Cells[0].PlainText.Should().Be(destination == 0 ? "CDABCDEFG" : "ABCDEFGCD");
            view.Undo();
            table.Rows[0].Cells[0].PlainText.Should().Be("ABCDEFG");
            table.Rows[0].Cells[1].PlainText.Should().BeEmpty();
            document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("target");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Drag_cell_text_preserves_format_and_groups_undo(bool copy, bool otherCell)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 2);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("A"));
            paragraph.Runs.Add(new Run("BC") { Formatting = RunFormatting.Default with { Bold = true } });
            paragraph.Runs.Add(new Run("DEFG"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var press = CellPoint(view, 0, 2);
            var drop = otherCell ? CellPoint(view, 1, 0, true) : CellPoint(view, 0, 7, true);
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 0, 3);
            view.TryArmCellTextDragForTest(press).Should().BeTrue();
            view.UpdateCellTextDragForTest(drop, copy);
            view.CommitCellTextDragForTest(drop, copy);
            var source = table.Rows[0].Cells[0];
            var target = table.Rows[0].Cells[otherCell ? 1 : 0];
            source.PlainText.Should().Be(otherCell ? (copy ? "ABCDEFG" : "ADEFG") : (copy ? "ABCDEFGBC" : "ADEFGBC"));
            if (otherCell) target.PlainText.Should().Be("BC");
            target.Paragraphs.SelectMany(p => p.Runs).Should().Contain(r => r.Text == "BC" && r.Formatting.Bold);
            view.Undo();
            source.PlainText.Should().Be("ABCDEFG");
            if (otherCell) target.PlainText.Should().BeEmpty();
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Tracked_move_of_deleted_revision_is_refused_without_mutation()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 2);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("ABC") { Revision = RevisionKind.Deleted, RevisionAuthor = "FreeW User" });
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var press = CellPoint(view, 0, 1);
            var drop = CellPoint(view, 1, 0, true);
            view.ToggleTrackChanges();
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 0, 0, 0, 0, 2);
            view.TryArmCellTextDragForTest(press).Should().BeTrue();
            view.UpdateCellTextDragForTest(drop, false);
            view.CommitCellTextDragForTest(drop, false);
            paragraph.Runs.Should().ContainSingle(r => r.Text == "ABC" && r.Revision == RevisionKind.Deleted);
            table.Rows[0].Cells[1].PlainText.Should().BeEmpty();
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Tracked_move_of_own_insertion_reconciles_cell_drop(bool otherCell, bool accept)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 2);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("AB"));
            paragraph.Runs.Add(new Run("CD") { Revision = RevisionKind.Inserted, RevisionAuthor = "FreeW User" });
            paragraph.Runs.Add(new Run("EFG"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var press = CellPoint(view, 0, 3);
            var drop = otherCell ? CellPoint(view, 1, 0, true) : CellPoint(view, 0, 7, true);
            view.ToggleTrackChanges();
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 2, 0, 0, 0, 4);
            view.TryArmCellTextDragForTest(press).Should().BeTrue();
            view.UpdateCellTextDragForTest(drop, false);
            view.CommitCellTextDragForTest(drop, false);
            table.Rows[0].Cells[0].PlainText.Should().Be(otherCell ? "ABEFG" : "ABEFGCD");
            if (otherCell) table.Rows[0].Cells[1].PlainText.Should().Be("CD");
            if (accept) view.AcceptAllRevisions().Should().BeTrue();
            else view.RejectAllRevisions().Should().BeTrue();
            table.Rows[0].Cells[0].PlainText.Should().Be(accept ? (otherCell ? "ABEFG" : "ABEFGCD") : "ABEFG");
            if (otherCell) table.Rows[0].Cells[1].PlainText.Should().Be(accept ? "CD" : "");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Tracked_multi_paragraph_move_resolves_text_and_breaks(bool toBody, bool accept)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 2);
            var source = table.Rows[0].Cells[0];
            source.Paragraphs.Clear();
            foreach (var text in new[] { "one", "", "two" }) source.Paragraphs.Add(new Paragraph(text));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            document.Blocks.Add(new Paragraph("target"));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var press = CellPoint(view, 0, 1);
            Point drop;
            if (toBody)
            {
                view.MoveCaretToBlockForTest(1, 6);
                var rect = view.CaretRectForTest!.Value;
                drop = new Point(rect.X, rect.Y + rect.Height / 2);
            }
            else drop = CellPoint(view, 1, 0, true);
            view.ToggleTrackChanges();
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 2, 2);
            view.TryArmCellTextDragForTest(press).Should().BeTrue();
            view.UpdateCellTextDragForTest(drop, false);
            view.CommitCellTextDragForTest(drop, false);
            source.Paragraphs.Take(2).Should().OnlyContain(p => p.MarkRevision == RevisionKind.Deleted);
            if (accept) view.AcceptAllRevisions().Should().BeTrue();
            else view.RejectAllRevisions().Should().BeTrue();
            source.Paragraphs.Select(p => p.PlainText).Should().Equal(accept ? ["oo"] : ["one", "", "two"]);
            if (toBody)
                document.Blocks.OfType<Paragraph>().Select(p => p.PlainText)
                    .Should().Equal(accept ? ["targetne", "", "tw"] : ["target"]);
            else
                table.Rows[0].Cells[1].Paragraphs.Select(p => p.PlainText)
                    .Should().Equal(accept ? ["ne", "", "tw"] : [""]);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Dropping_inside_source_or_cancelling_preserves_selection()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("ABCDEFG");
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var press = CellPoint(view, 0, 2);
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 0, 4);
            view.TryArmCellTextDragForTest(press).Should().BeTrue();
            view.UpdateCellTextDragForTest(new Point(press.X + 20, press.Y));
            view.CommitCellTextDragForTest(press);
            view.SelectedText.Should().Be("BCD");
            view.TryArmCellTextDragForTest(press).Should().BeTrue();
            view.CancelCellTextDragForTest();
            view.SelectedText.Should().Be("BCD");
            table.Rows[0].Cells[0].PlainText.Should().Be("ABCDEFG");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tracked_cell_copy_marks_only_the_insertion(bool toBody)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 2);
            var source = table.Rows[0].Cells[0];
            source.Paragraphs[0].Runs.Clear();
            source.Paragraphs[0].Runs.Add(new Run("ABC") { Formatting = RunFormatting.Default with { Bold = true } });
            var body = new Paragraph("target");
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            document.Blocks.Add(body);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var press = CellPoint(view, 0, 1);
            Point drop;
            if (toBody)
            {
                view.MoveCaretToBlockForTest(1, 6);
                var rect = view.CaretRectForTest!.Value;
                drop = new Point(rect.X, rect.Y + rect.Height / 2);
            }
            else drop = CellPoint(view, 1, 0, true);
            view.ToggleTrackChanges();
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 0, 0, 0, 0, 2);
            view.TryArmCellTextDragForTest(press).Should().BeTrue();
            view.UpdateCellTextDragForTest(drop, true);
            view.CommitCellTextDragForTest(drop, true);
            source.PlainText.Should().Be("ABC");
            source.Paragraphs[0].Runs.Should().OnlyContain(r => r.Revision == RevisionKind.None);
            var target = toBody ? document.Blocks.OfType<Paragraph>().Single() : table.Rows[0].Cells[1].Paragraphs[0];
            target.Runs.Should().Contain(r => r.Text == "AB" && r.Revision == RevisionKind.Inserted && r.Formatting.Bold);
            view.Undo();
            source.PlainText.Should().Be("ABC");
            table.Rows[0].Cells[1].PlainText.Should().BeEmpty();
            document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("target");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Multi_paragraph_cell_text_can_be_dragged_to_body(bool copy)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            var cell = table.Rows[0].Cells[0];
            cell.Paragraphs.Clear();
            foreach (var text in new[] { "one", "", "two" }) cell.Paragraphs.Add(new Paragraph(text));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            document.Blocks.Add(new Paragraph("target"));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var press = CellPoint(view, 0, 1);
            view.MoveCaretToBlockForTest(1, 6);
            var rect = view.CaretRectForTest!.Value;
            var drop = new Point(rect.X, rect.Y + rect.Height / 2);
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 2, 2);
            view.TryArmCellTextDragForTest(press).Should().BeTrue();
            view.UpdateCellTextDragForTest(drop, copy);
            view.CommitCellTextDragForTest(drop, copy);
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal(copy ? ["one", "", "two"] : ["oo"]);
            document.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal("targetne", "", "tw");
            view.Undo();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("one", "", "two");
            document.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal("target");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Pointer_capture_completes_cell_drag_and_releases_capture()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 2);
            table.Rows[0].Cells[0] = new TableCell("ABCDEFG");
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            var window = new Window { Width = 900, Height = 700, Content = view };
            window.Show();
            try
            {
                var press = view.TranslatePoint(CellPoint(view, 0, 2), window)!.Value;
                var drop = view.TranslatePoint(CellPoint(view, 1, 0, true), window)!.Value;
                view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 0, 3);
                var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
                view.RaiseEvent(new PointerPressedEventArgs(view, pointer, window, press, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                    KeyModifiers.None));
                (pointer.Captured == view).Should().BeTrue($"press {press}, selection {view.SelectedText}");
                view.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, view, pointer, window, drop, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
                view.RaiseEvent(new PointerReleasedEventArgs(view, pointer, window, drop, 0,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                    KeyModifiers.None, MouseButton.Left));
                pointer.Captured.Should().BeNull();
                table.Rows[0].Cells[0].PlainText.Should().Be("ADEFG");
                table.Rows[0].Cells[1].PlainText.Should().Be("BC");
            }
            finally { window.Close(); }
        });
        ran.Should().BeTrue();
    }
}
