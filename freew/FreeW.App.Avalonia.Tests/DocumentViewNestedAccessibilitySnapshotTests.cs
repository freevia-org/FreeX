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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Document_edge_selection_reports_actual_cell_offsets(bool nested, bool end)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var targetTable = Table.Create(1, 1);
            targetTable.Rows[0].Cells[0] = new TableCell("target text");
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("before"));
            if (nested)
            {
                var outer = Table.Create(1, 1);
                outer.Rows[0].Cells[0] = new TableCell("outer");
                outer.Rows[0].Cells[0].NestedTables.Add(targetTable);
                document.Blocks.Add(outer);
            }
            else
                document.Blocks.Add(targetTable);
            document.Blocks.Add(new Paragraph("after"));

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            if (nested)
            {
                var stop = view.NestedCaretStopsForTest.First(s => s.Text == "target text" && s.Offset == 3);
                Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            }
            else
                view.PlaceCaretInCell(1, 0, 0, 0, 3);

            view.SimulateKeyForTest(end ? Key.End : Key.Home, control: true, shift: true);
            var snapshot = view.AutomationSnapshot();
            Assert.NotNull(snapshot.Selection);
            Assert.Equal(view.SelectedText, snapshot.GetText(snapshot.Selection!));
            Assert.Equal(end ? snapshot.Text.Length : 0, snapshot.CaretOffset);
            Assert.Contains("selected", snapshot.Status, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(snapshot.Text.IndexOf("target text", StringComparison.Ordinal) + 3,
                end ? snapshot.Selection!.Start : snapshot.Selection!.End);

            // Reverse the active end without changing the original cell anchor.
            view.SimulateKeyForTest(end ? Key.Left : Key.Right, shift: true);
            var reversed = view.AutomationSnapshot();
            Assert.NotNull(reversed.Selection);
            Assert.Equal(view.SelectedText, reversed.GetText(reversed.Selection!));
            Assert.Equal(end ? reversed.Text.Length - 1 : 1, reversed.CaretOffset);
            Assert.Equal(snapshot.Selection!.Length - 1, reversed.Selection!.Length);
        });
        Assert.True(ran);
    }

}
