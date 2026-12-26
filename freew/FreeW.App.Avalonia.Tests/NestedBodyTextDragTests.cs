using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NestedBodyTextDragTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Nested_selection_can_move_or_copy_to_body(bool copy, bool tracked)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var source = inner.Rows[0].Cells[0];
            source.Paragraphs.Clear();
            source.Paragraphs.Add(new Paragraph("abc"));
            source.Paragraphs.Add(new Paragraph("def"));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var body = new Paragraph("XYZ");
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            document.Blocks.Add(body);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 3000));
            view.MoveCaretToBlockForTest(1, 1);
            var rect = view.CaretRectForTest!.Value;
            var drop = new Point(rect.X, rect.Y + rect.Height / 2);
            var stops = view.NestedCaretStopsForTest.ToArray();
            if (tracked) view.ToggleTrackChanges();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "abc" && s.Offset == 1).Point).Should().BeTrue();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Text == "def" && s.Offset == 2).Point, true).Should().BeTrue();
            view.TryArmNestedTextDragForTest(stops.Single(s => s.Text == "abc" && s.Offset == 2).Point).Should().BeTrue();
            view.UpdateNestedTextDragForTest(drop, copy);
            view.CommitNestedTextDragForTest(drop, copy);
            if (tracked) view.AcceptAllRevisions().Should().BeTrue();
            document.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal("Xbc", "deYZ");
            source.Paragraphs.Select(p => p.PlainText).Should().Equal(copy ? ["abc", "def"] : ["af"]);
            if (!tracked)
            {
                view.Undo();
                document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("XYZ");
                source.Paragraphs.Select(p => p.PlainText).Should().Equal("abc", "def");
            }
        });
        ran.Should().BeTrue();
    }
}
