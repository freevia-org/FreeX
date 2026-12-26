using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class BodyNestedTextDragTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Body_selection_can_move_or_copy_into_nested_cell(bool copy, bool tracked)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("XYZ");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("abc"));
            document.Blocks.Add(new Paragraph("def"));
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 3000));
            view.MoveCaretToBlockForTest(0, 2);
            var rect = view.CaretRectForTest!.Value;
            var press = new Point(rect.X, rect.Y + rect.Height / 2);
            var drop = view.NestedCaretStopsForTest.Single(s => s.Text == "XYZ" && s.Offset == 1).Point;
            if (tracked) view.ToggleTrackChanges();
            view.SetBodySelectionForTest(0, 1, 1, 2);
            view.TryArmBodyTextDragForTest(press).Should().BeTrue();
            view.UpdateBodyTextDragForTest(drop, copy);
            view.CommitBodyTextDragForTest(drop, copy);
            if (tracked) view.AcceptAllRevisions().Should().BeTrue();
            inner.Rows[0].Cells[0].Paragraphs.Select(p => p.PlainText).Should().Equal("Xbc", "deYZ");
            document.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal(copy ? ["abc", "def"] : ["af"]);
            if (!tracked)
            {
                view.Undo();
                inner.Rows[0].Cells[0].PlainText.Should().Be("XYZ");
                document.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal("abc", "def");
            }
        });
        ran.Should().BeTrue();
    }
}
