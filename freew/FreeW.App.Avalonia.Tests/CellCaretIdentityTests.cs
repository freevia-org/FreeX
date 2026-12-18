using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellCaretIdentityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task SynchronousReplacement_DoesNotRebindCachedCaretAfterCommand() => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        var table = Table.Create(2, 2);
        doc.Blocks.Add(table);
        var block = doc.Blocks.IndexOf(table);
        var view = new DocumentView();
        view.LoadDocument(doc);
        view.PlaceCaretInCell(block, 1, 0, 0, 0);
        var replacement = Table.Create(2, 2);
        view.DocumentChanged += () => doc.Blocks[block] = replacement;

        view.InsertText("original");
        Assert.Null(view.CellCaretInfo);
        view.InsertText("wrong");
        view.SetCellShading("#FF0000");
        Assert.All(replacement.Rows.SelectMany(row => row.Cells), cell =>
        {
            Assert.Null(cell.ShadingColorHex);
            Assert.All(cell.Paragraphs, paragraph => Assert.Equal("", paragraph.PlainText));
        });
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SharedTableChange_InvalidatesCaretWithoutEditingAnotherCell(bool shiftRow) => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        var table = Table.Create(3, 2);
        doc.Blocks.Add(table);
        var block = doc.Blocks.IndexOf(table);
        var first = new DocumentView();
        var second = new DocumentView();
        first.LoadDocument(doc);
        second.LoadDocument(doc);
        first.PlaceCaretInCell(block, 1, 0, 0, 0);
        Assert.NotNull(first.CellCaretInfo);

        if (shiftRow)
        {
            second.PlaceCaretInCell(block, 0, 0, 0, 0);
            second.DeleteTableRow();
        }
        else
        {
            doc.Blocks[block] = Table.Create(3, 2);
        }

        Assert.Null(first.CellCaretInfo);
        var current = (Table)doc.Blocks[block];
        first.InsertText("wrong");
        first.SetCellShading("#FF0000");
        Assert.All(current.Rows.SelectMany(row => row.Cells), cell =>
        {
            Assert.Null(cell.ShadingColorHex);
            Assert.All(cell.Paragraphs, paragraph => Assert.DoesNotContain("wrong", paragraph.PlainText));
        });
        if (shiftRow)
        {
            second.Undo();
            Assert.Null(first.CellCaretInfo);
        }

        first.PlaceCaretInCell(block, 1, 0, 0, 0);
        Assert.NotNull(first.CellCaretInfo);
        first.InsertText("valid");
        Assert.Equal("valid", ((Table)doc.Blocks[block]).Rows[1].Cells[0].Paragraphs[0].PlainText);
        first.Undo();
        Assert.Equal("", ((Table)doc.Blocks[block]).Rows[1].Cells[0].Paragraphs[0].PlainText);
        first.Redo();
        Assert.Equal("valid", ((Table)doc.Blocks[block]).Rows[1].Cells[0].Paragraphs[0].PlainText);
        first.PlaceCaretInCell(block, 0, 1, 0, 0);
        Assert.Equal(0, first.CellCaretInfo!.Value.Row);
        Assert.Equal(1, first.CellCaretInfo!.Value.Col);
    }, CancellationToken.None);
}
