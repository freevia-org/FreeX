using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NestedTableRenderingTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Nested_table_renders_at_its_authored_paragraph_offset(int offset)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("Z");
            var middleCell = new TableCell("A");
            middleCell.Paragraphs.Add(new Paragraph("B"));
            middleCell.NestedTables.Add(inner);
            middleCell.NestedTableParagraphOffsets.Add(offset);
            var middle = Table.Create(1, 1);
            middle.Rows[0].Cells[0] = middleCell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(middle);
            outerCell.NestedTableParagraphOffsets.Add(0);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));

            var marker = view.LayoutMarkersForTest.Single(item => item.Text == "Z");
            var a = view.LayoutMarkersForTest.Single(item => item.Text == "A");
            var b = view.LayoutMarkersForTest.Single(item => item.Text == "B");
            (marker.Y < a.Y).Should().Be(offset == 0);
            (marker.Y < b.Y).Should().Be(offset < 2);
            var rect = view.TableCellRects.Single().Rect;
            marker.Y.Should().BeGreaterThanOrEqualTo(rect.Top);
            marker.Y.Should().BeLessThan(rect.Bottom);
        });
        ran.Should().BeTrue();
    }
}
