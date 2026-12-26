using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewWordGestureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Word_selection_and_delete_work_in_body_and_cells(bool inCell)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("alpha beta"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            if (inCell)
            {
                var table = Table.Create(1, 1);
                table.Rows[0].Cells[0].Paragraphs.Clear();
                table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
                document.Blocks.Add(table);
            }
            else document.Blocks.Add(paragraph);
            var view = new DocumentView();
            string LiveText() => inCell ? ((Table)document.Blocks[0]).Rows[0].Cells[0].Paragraphs[0].PlainText
                : ((Paragraph)document.Blocks[0]).PlainText;
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            if (inCell) view.PlaceCaretInCell(0, 0, 0, 0, 0);
            view.SimulateKeyForTest(Key.Right, control: true, shift: true);
            Assert.Equal("alpha ", view.SelectedText);
            view.SimulateKeyForTest(Key.Left, control: true, shift: true);
            Assert.Equal(string.Empty, view.SelectedText);
            view.SimulateKeyForTest(Key.Delete, control: true);
            Assert.Equal("beta", LiveText());
            view.Undo();
            Assert.Equal("alpha beta", LiveText());
        });
        Assert.True(ran);
    }
}
