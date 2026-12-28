using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellParagraphFormattingTests
{
    [Fact]
    public async Task AlignmentAndSpacingApplyToSelectedCellsAndUndoTogether()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0] = new TableCell("first");
        table.Rows[0].Cells[1] = new TableCell("second");
        var first = table.Rows[0].Cells[0].Paragraphs[0];
        var second = table.Rows[0].Cells[1].Paragraphs[0];
        var originalFirst = first.Formatting;
        var originalSecond = second.Formatting;
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SetCellBlockSelection(0, 0, 0, 0, 1);
        view.SetAlignment(TextAlignment.Center);
        view.SetSpaceBefore(12);
        Assert.All(new[] { first, second }, p =>
        {
            Assert.Equal(TextAlignment.Center, p.Formatting.Alignment);
            Assert.Equal(12, p.Formatting.SpaceBeforePt);
        });
        view.Undo();
        Assert.Equal(0, first.Formatting.SpaceBeforePt);
        view.Undo();
        Assert.Equal(originalFirst, first.Formatting);
        Assert.Equal(originalSecond, second.Formatting);
        Assert.False(view.CanUndo);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task EmptyCellCaretSupportsParagraphFormattingAndToggle()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
        var table = Table.Create(1, 1);
        var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.PlaceCaretInCell(0, 0, 0, 0, 0);
        view.SetIndents(leftPt: 15);
        view.ToggleKeepWithNext();
        Assert.Equal(15, paragraph.Formatting.IndentLeftPt);
        Assert.True(paragraph.Formatting.KeepWithNext);
        view.Undo();
        Assert.False(paragraph.Formatting.KeepWithNext);
        });
        Assert.True(ran);
    }
}
