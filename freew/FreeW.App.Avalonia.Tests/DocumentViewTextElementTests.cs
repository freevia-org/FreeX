using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTextElementTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Layout_measures_and_places_complete_text_elements(bool cell)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            const string text = "A\U0001F469\u200D\U0001F4BBe\u0301Z";
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell(text);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(cell ? table : new Paragraph(text));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var elements = view.TextElementPlacementsForTest();
            elements.Where(p => !p.Continuation).Select(p => p.Text)
                .Should().Equal("\U0001F469\u200D\U0001F4BB", "e\u0301");
            elements.Where(p => !p.Continuation).Should().OnlyContain(p => p.Width > 0);
            elements.Where(p => p.Continuation).Should().OnlyContain(p => p.Width == 0);
            elements.Count(p => p.Continuation).Should().Be(5);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pointer_hits_snap_to_whole_text_elements(bool cell)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            const string text = "A\U0001F469\u200D\U0001F4BBe\u0301Z";
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell(text);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(cell ? table : new Paragraph(text));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            Rect At(int offset)
            {
                if (cell) view.PlaceCaretInCell(0, 0, 0, 0, offset);
                else view.MoveCaretToBlockForTest(0, offset);
                return view.CaretRectForTest!.Value;
            }
            var start = At(1);
            var end = At(6);
            (end.X > start.X).Should().BeTrue();
            foreach (var (fraction, expected) in new[] { (0.25, 1), (0.75, 6) })
            {
                var hit = view.HitTextOffsetForTest(new Point(start.X + (end.X - start.X) * fraction,
                    start.Y + start.Height / 2))!.Value;
                (cell ? hit.CellOffset : hit.Offset).Should().Be(expected);
            }
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public async Task Delete_removes_a_whole_grapheme_in_body_and_cells(bool cell, bool forward, bool tracked)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            const string text = "A\U0001F469\u200D\U0001F4BBe\u0301Z";
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell(text);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(cell ? table : new Paragraph(text));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            if (tracked) view.ToggleTrackChanges();
            var offset = forward ? 1 : 6;
            if (cell) view.PlaceCaretInCell(0, 0, 0, 0, offset);
            else view.MoveCaretToBlockForTest(0, offset);
            if (forward)
                view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete });
            else view.Backspace();
            var actual = cell ? table.Rows[0].Cells[0].PlainText : ((Paragraph)document.Blocks[0]).PlainText;
            if (tracked)
            {
                var paragraph = cell ? table.Rows[0].Cells[0].Paragraphs[0] : (Paragraph)document.Blocks[0];
                string.Concat(paragraph.Runs.Where(r => r.Revision == RevisionKind.Deleted).Select(r => r.Text))
                    .Should().Be("\U0001F469\u200D\U0001F4BB");
            }
            else actual.Should().Be("Ae\u0301Z");
            view.Undo();
            actual = cell ? table.Rows[0].Cells[0].PlainText : ((Paragraph)document.Blocks[0]).PlainText;
            actual.Should().Be(text);
        });
        ran.Should().BeTrue();
    }
}
