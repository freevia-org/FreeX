using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellSelectionImeTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Ime_maps_paragraphs_only_within_the_selected_cell(bool reverse, bool nested)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 2);
            var inner = nested ? Table.Create(1, 1) : table;
            inner.Rows[0].Cells[0] = new TableCell("alpha");
            inner.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("beta"));
            inner.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("gamma"));
            if (nested) table.Rows[0].Cells[0].NestedTables.Add(inner);
            else table.Rows[0].Cells[1] = new TableCell("private");
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 3000));
            if (nested)
            {
                var stops = view.NestedCaretStopsForTest.ToArray();
                var first = stops.First(s => s.Text == "alpha" && s.Offset == 1).Point;
                var last = stops.First(s => s.Text == "gamma" && s.Offset == 2).Point;
                view.PlaceNestedCaretForTest(reverse ? last : first).Should().BeTrue();
                view.PlaceNestedCaretForTest(reverse ? first : last, true).Should().BeTrue();
            }
            else if (reverse) view.SetCellTextSelectionForTest(0, 0, 0, 2, 2, 0, 0, 0, 1);
            else view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 2, 2);

            view.ImeContextForTest()!.Value.Should().Be(reverse
                ? ("alpha\nbeta\ngamma", 13, 1) : ("alpha\nbeta\ngamma", 1, 13));
            view.SetImeSelectionForTest(3, 8);
            view.ImeContextForTest()!.Value.Should().Be(("alpha\nbeta", 3, 8));
            view.InsertText("X");
            inner.Rows[0].Cells[0].PlainText.Should().Be("alpXta\ngamma");
        });
        ran.Should().BeTrue();
    }
}
