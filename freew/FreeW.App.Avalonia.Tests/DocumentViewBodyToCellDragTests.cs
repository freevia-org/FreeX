using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewBodyToCellDragTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Body_selection_can_be_dragged_into_a_cell(bool copy)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Paragraph();
            first.Runs.Add(new Run("alpha") { Formatting = RunFormatting.Default with { Bold = true } });
            doc.Blocks.Add(first);
            doc.Blocks.Add(new Paragraph("beta"));
            var table = Table.Create(1, 1);
            var cell = table.Rows[0].Cells[0];
            cell.Paragraphs[0].Runs.Add(new Run("target"));
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            view.PlaceCaretInCell(2, 0, 0, 0, 3);
            var cellRect = view.CaretRectForTest!.Value;
            var drop = new Point(cellRect.X, cellRect.Y + cellRect.Height / 2);
            view.MoveCaretToBlockForTest(0, 2);
            var bodyRect = view.CaretRectForTest!.Value;
            var press = new Point(bodyRect.X, bodyRect.Y + bodyRect.Height / 2);
            view.SetBodySelectionForTest(0, 1, 1, 2);
            view.TryArmBodyTextDragForTest(press).Should().BeTrue();
            view.UpdateBodyTextDragForTest(drop, copy);
            view.CommitBodyTextDragForTest(drop, copy);
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("tarlpha", "beget");
            cell.Paragraphs[0].Runs.Should().Contain(r => r.Text == "lpha" && r.Formatting.Bold);
            doc.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal(copy ? ["alpha", "beta"] : ["ata"]);
            view.Undo();
            cell.PlainText.Should().Be("target");
            doc.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal("alpha", "beta");
        });
        ran.Should().BeTrue();
    }
}
