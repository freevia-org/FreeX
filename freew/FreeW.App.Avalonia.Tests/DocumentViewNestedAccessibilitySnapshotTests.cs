using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewNestedAccessibilitySnapshotTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nested_cell_caret_and_selection_are_reported_in_the_nested_table(bool backwards)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(2, 2);
            inner.Rows[0].Cells[0] = new TableCell("first");
            inner.Rows[0].Cells[1] = new TableCell("second");
            inner.Rows[1].Cells[0] = new TableCell("third");
            inner.Rows[1].Cells[1] = new TableCell("target text");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = new TableCell("outer cell");
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("body text"));
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));

            var start = view.NestedCaretStopsForTest.First(stop => stop.Text == "target text" && stop.Offset == 3);
            Assert.True(view.PlaceNestedCaretForTest(start.Point));
            var collapsed = view.AutomationSnapshot();
            Assert.StartsWith("Nested table;", collapsed.Status);
            Assert.Equal("target text", collapsed.GetText(collapsed.Paragraph));
            Assert.Equal(collapsed.Text.IndexOf("target text", StringComparison.Ordinal) + 3, collapsed.CaretOffset);
            Assert.Null(collapsed.Selection);

            view.SimulateKeyForTest(backwards ? Key.Left : Key.Right, shift: true);
            var selected = view.AutomationSnapshot();
            Assert.NotNull(selected.Selection);
            Assert.Equal(backwards ? "r" : "g", selected.GetText(selected.Selection!));
            Assert.Equal(view.SelectedText, selected.GetText(selected.Selection!));
            Assert.Contains("selected", selected.Status, StringComparison.OrdinalIgnoreCase);
        });
        Assert.True(ran);
    }
}
