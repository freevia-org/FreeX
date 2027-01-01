using System.Threading;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DeleteTableParagraphParityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DeleteTable_ReplacesWithEditableParagraph_AndUndoRedoPreservePosition(bool hasFollowingParagraph) =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var before = new Paragraph("Before");
            var table = Table.Create(2, 2);
            var after = new Paragraph("After");
            document.Blocks.Add(before);
            document.Blocks.Add(table);
            if (hasFollowingParagraph)
                document.Blocks.Add(after);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.PlaceCaretInCell(1, row: 0, col: 0, paraIdx: 0, offset: 0);

            view.DeleteTableBlock(1);
            Assert.Same(before, document.Blocks[0]);
            Assert.Equal(hasFollowingParagraph ? 3 : 2, document.Blocks.Count);
            Assert.Equal(string.Empty, Assert.IsType<Paragraph>(document.Blocks[1]).PlainText);
            if (hasFollowingParagraph)
                Assert.Same(after, document.Blocks[2]);
            Assert.Null(view.CellCaretInfo);
            Assert.Equal(1, view.CaretBlockForTest);
            Assert.Equal(0, view.CaretOffsetForTest);

            view.Undo();
            Assert.Same(table, document.Blocks[1]);
            view.Redo();
            Assert.Equal(string.Empty, Assert.IsType<Paragraph>(document.Blocks[1]).PlainText);

            // The replacement remains the insertion point after redo.
            view.InsertText("Typed");
            Assert.Equal("Typed", Assert.IsType<Paragraph>(document.Blocks[1]).PlainText);
            if (hasFollowingParagraph)
                Assert.Same(after, document.Blocks[2]);
        }, CancellationToken.None);
}
