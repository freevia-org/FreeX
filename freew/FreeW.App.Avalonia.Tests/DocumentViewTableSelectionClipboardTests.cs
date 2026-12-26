using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTableSelectionClipboardTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Body_selection_copies_enclosed_tables_with_structure(bool reversed)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("alpha"));
            var table = Table.Create(1, 2);
            table.Rows[0].Cells[0] = new TableCell("left");
            table.Rows[0].Cells[1] = new TableCell("right");
            var nested = Table.Create(1, 1);
            nested.Rows[0].Cells[0] = new TableCell("nested");
            table.Rows[0].Cells[0].NestedTables.Add(nested);
            table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
            doc.Blocks.Add(table);
            doc.Blocks.Add(new Paragraph("omega"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            if (reversed) view.SetBodySelectionForTest(2, 2, 0, 2);
            else view.SetBodySelectionForTest(0, 2, 2, 2);

            Assert.Equal("pha\nleft\nnested\tright\nom", view.SelectedText);
            var (source, ranges) = view.GetSelectionRichSnapshot();
            var copy = Assert.IsType<TextDocument>(
                FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(source, ranges));
            Assert.Equal("pha", Assert.IsType<Paragraph>(copy.Blocks[0]).PlainText);
            var copiedTable = Assert.IsType<Table>(copy.Blocks[1]);
            Assert.NotSame(table, copiedTable);
            Assert.Equal("nested", copiedTable.Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].PlainText);
            Assert.Equal("right", copiedTable.Rows[0].Cells[1].PlainText);
            Assert.Equal("om", Assert.IsType<Paragraph>(copy.Blocks[2]).PlainText);
        });
        Assert.True(ran);
    }
}
