using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTableEdgeSelectionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Control_shift_document_edge_selects_copies_and_deletes_boundary_table(bool leading)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("cell");
            var paragraph = new Paragraph("body");
            if (leading)
            {
                doc.Blocks.Add(table);
                doc.Blocks.Add(paragraph);
            }
            else
            {
                doc.Blocks.Add(paragraph);
                doc.Blocks.Add(table);
            }
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetBodySelectionForTest(leading ? 1 : 0, 2, leading ? 1 : 0, 2);
            view.SimulateKeyForTest(leading ? Key.Home : Key.End, shift: true, control: true);

            Assert.Equal(leading ? "cell\nbo" : "dy\ncell", view.SelectedText);
            var (source, ranges) = view.GetSelectionRichSnapshot();
            var copied = Assert.IsType<TextDocument>(
                FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(source, ranges));
            Assert.Contains(copied.Blocks, block => block is Table);

            Assert.True(view.TryDeleteSelection());
            Assert.Equal(leading ? "dy" : "bo", Assert.IsType<Paragraph>(Assert.Single(doc.Blocks)).PlainText);
            view.Undo();
            Assert.Equal(2, doc.Blocks.Count);
            Assert.IsType<Table>(doc.Blocks[leading ? 0 : 1]);
            Assert.Same(paragraph, doc.Blocks[leading ? 1 : 0]);
        });
        Assert.True(ran);
    }
}
