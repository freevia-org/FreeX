using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTableInsertionOwnerTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task GenericTableInsertionIsUnavailableForBodyCellOwners(bool rectangularSelection) =>
        Session.Dispatch(() =>
        {
            var (view, _) = View();
            EnterOwner(view, rectangularSelection);

            view.CanInsertTable.Should().BeFalse(
                "generic insertion has no nested-body-cell target and must not redirect to a body block");
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DirectInsertionPreservesTheUnsupportedOwnerSourceHistoryAndEvents(bool rectangularSelection) =>
        Session.Dispatch(() =>
        {
            var (view, document) = View();
            // Leave a real redo entry, so an unavailable gesture cannot silently replace history.
            view.InsertText("x");
            view.Undo();
            view.CanRedo.Should().BeTrue();
            EnterOwner(view, rectangularSelection);
            var blocks = document.Blocks.ToArray();
            var table = (Table)document.Blocks[1];
            var cells = table.Rows.SelectMany(row => row.Cells).ToArray();
            var paragraphs = cells.SelectMany(cell => cell.Paragraphs).ToArray();
            var cellText = cells.Select(cell => cell.PlainText).ToArray();
            var nested = table.Rows[0].Cells[0].NestedTables.Single();
            var bodyCaret = view.CaretPositionForTest;
            var cellCaret = view.CellCaretInfo;
            var selectedCells = view.SelectedCellRange;
            var canUndo = view.CanUndo;
            var canRedo = view.CanRedo;
            var text = document.PlainText;
            var changed = 0;
            var caretMoved = 0;
            view.DocumentChanged += () => changed++;
            view.CaretMoved += () => caretMoved++;

            // Exercise the command guard directly, independently of ribbon availability.
            view.InsertTable(2, 2);

            document.Blocks.Should().Equal(blocks);
            document.PlainText.Should().Be(text);
            table.Rows.SelectMany(row => row.Cells).Should().Equal(cells);
            cells.SelectMany(cell => cell.Paragraphs).Should().Equal(paragraphs);
            cells.Select(cell => cell.PlainText).Should().Equal(cellText);
            table.Rows[0].Cells[0].NestedTables.Should().ContainSingle().Which.Should().BeSameAs(nested);
            nested.Rows[0].Cells[0].PlainText.Should().Be("nested");
            view.CaretPositionForTest.Should().Be(bodyCaret);
            view.CellCaretInfo.Should().Be(cellCaret);
            view.SelectedCellRange.Should().Be(selectedCells);
            view.CanUndo.Should().Be(canUndo);
            view.CanRedo.Should().Be(canRedo);
            changed.Should().Be(0);
            caretMoved.Should().Be(0);
        }, CancellationToken.None);

    [Fact]
    public Task OrdinaryBodyInsertionStillUsesTheBodyBlockAndEntersItsNewFirstCell() => Session.Dispatch(() =>
    {
        var (view, document) = View();
        var originalTable = document.Blocks[1];
        view.CanInsertTable.Should().BeTrue();
        view.InsertTable(2, 3);
        document.Blocks.Should().HaveCount(4);
        document.Blocks[2].Should().BeSameAs(originalTable);
        var inserted = document.Blocks[1].Should().BeOfType<Table>().Subject;
        inserted.Rows.Should().HaveCount(2);
        inserted.ColumnCount.Should().Be(3);
        view.CellCaretInfo.Should().Be((1, 0, 0, 0, 0));
        view.InsertText("q");
        inserted.Rows[0].Cells[0].PlainText.Should().Be("q");
        ((Table)originalTable).Rows[0].Cells[0].PlainText.Should().Be("cell");
    }, CancellationToken.None);

    internal static (DocumentView View, TextDocument Document) View()
    {
        var document = CreateDocument();
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(816, 1600));
        view.Arrange(new Rect(0, 0, 816, 1600));
        view.MoveCaretToBlockForTest(0, 3);
        return (view, document);
    }

    internal static TextDocument CreateDocument()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("before"));
        var table = Table.Create(2, 2);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("cell"));
        var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("nested"));
        table.Rows[0].Cells[0].NestedTables.Add(nested);
        table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
        document.Blocks.Add(table);
        document.Blocks.Add(new Paragraph("after"));
        return document;
    }

    internal static void EnterOwner(DocumentView view, bool rectangularSelection)
    {
        if (rectangularSelection)
        {
            // The selected table deliberately differs from the retained body-caret block.
            view.MoveCaretToBlockForTest(0, 3);
            view.SetCellBlockSelection(1, 0, 0, 1, 1);
            view.SelectedCellRange.Should().NotBeNull();
            view.SelectedCellRange!.Value.TableBlock.Should().Be(1);
            view.CellCaretInfo.Should().BeNull();
            view.CaretPositionForTest.Should().Be((0, 3));
        }
        else
        {
            view.PlaceCaretInCell(1, 0, 0, 0, 2);
            view.CellCaretInfo.Should().Be((1, 0, 0, 0, 2));
            view.SelectedCellRange.Should().BeNull();
        }
    }
}
