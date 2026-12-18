using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using System.Reflection;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellCaretIdentityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    private static DocumentCommandBus Commands(DocumentView view) =>
        (DocumentCommandBus)typeof(DocumentView).GetProperty("_bus", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(view)!;

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task SelectedCellEdit_StopsAfterSynchronousReplacement(bool insertField, bool loadDocument) =>
        Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var table = Table.Create(1, 2);
            table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("needle"));
            doc.Blocks.Add(table);
            var block = doc.Blocks.IndexOf(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            Assert.True(view.FindNext("needle"));
            var replacementDoc = TextDocument.CreateEmpty();
            var replacement = Table.Create(1, 2);
            replacementDoc.Blocks.Add(replacement);
            var bus = Commands(view);
            bus.BeginUndoGroup(notifyOnEachExecute: true);
            var replaced = false;
            view.DocumentChanged += () =>
            {
                if (replaced) return;
                replaced = true;
                if (loadDocument)
                    view.LoadDocument(replacementDoc);
                else
                    doc.Blocks[block] = replacement;
            };
            if (insertField)
                view.InsertField(RunFieldKind.Date);
            else
                view.InsertParagraphBreakPublic();
            Assert.Null(view.CellCaretInfo);
            Assert.All(replacement.Rows.SelectMany(row => row.Cells), cell => Assert.Equal("", cell.PlainText));
            if (bus.IsUndoGroupOpen)
                bus.AbortUndoGroup();
        }, CancellationToken.None);

    [Fact]
    public Task DirectTyping_PreservesReentrantPlacement() => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        var table = Table.Create(1, 2);
        doc.Blocks.Add(table);
        var block = doc.Blocks.IndexOf(table);
        var view = new DocumentView();
        view.LoadDocument(doc);
        view.PlaceCaretInCell(block, 0, 0, 0, 0);
        var placed = false;
        view.DocumentChanged += () =>
        {
            if (placed) return;
            placed = true;
            view.PlaceCaretInCell(block, 0, 1, 0, 0);
        };
        view.InsertText("a");
        Assert.Equal(1, view.CellCaretInfo!.Value.Col);
        view.InsertText("b");
        Assert.Equal("a", table.Rows[0].Cells[0].PlainText);
        Assert.Equal("b", table.Rows[0].Cells[1].PlainText);
    }, CancellationToken.None);

    [Fact]
    public Task DirectTyping_DoesNotRebindAfterDocumentLoad() => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        var table = Table.Create(1, 1);
        doc.Blocks.Add(table);
        var block = doc.Blocks.IndexOf(table);
        var replacementDoc = TextDocument.CreateEmpty();
        var replacement = Table.Create(1, 1);
        replacementDoc.Blocks.Add(replacement);
        var view = new DocumentView();
        view.LoadDocument(doc);
        view.PlaceCaretInCell(block, 0, 0, 0, 0);
        var loaded = false;
        view.DocumentChanged += () =>
        {
            if (loaded) return;
            loaded = true;
            view.LoadDocument(replacementDoc);
        };
        view.InsertText("old");
        Assert.Null(view.CellCaretInfo);
        view.InsertText("new");
        Assert.Equal("", replacement.Rows[0].Cells[0].PlainText);
    }, CancellationToken.None);

    [Fact]
    public Task CellSplit_StillSupportsUndoAndRedo() => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        var table = Table.Create(1, 1);
        var cell = table.Rows[0].Cells[0];
        cell.Paragraphs[0].Runs.Add(new Run("abcd"));
        doc.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(doc);
        view.PlaceCaretInCell(doc.Blocks.IndexOf(table), 0, 0, 0, 2);
        view.InsertParagraphBreakPublic();
        Assert.Equal(new[] { "ab", "cd" }, cell.Paragraphs.Select(p => p.PlainText));
        view.Undo();
        Assert.Equal(new[] { "abcd" }, cell.Paragraphs.Select(p => p.PlainText));
        view.Redo();
        Assert.Equal(new[] { "ab", "cd" }, cell.Paragraphs.Select(p => p.PlainText));
    }, CancellationToken.None);

    [Fact]
    public Task BackspaceMerge_StatusReadDuringChangePreservesCaret() => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        var table = Table.Create(1, 1);
        var cell = table.Rows[0].Cells[0];
        cell.Paragraphs[0].Runs.Add(new Run("one"));
        cell.Paragraphs.Add(new Paragraph { Runs = { new Run("two") } });
        doc.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(doc);
        view.PlaceCaretInCell(doc.Blocks.IndexOf(table), 0, 0, 1, 0);
        var reads = 0;
        view.DocumentChanged += () =>
        {
            _ = view.SelectedText;
            reads++;
        };

        view.Backspace();
        Assert.True(reads > 0);
        Assert.Equal("onetwo", Assert.Single(cell.Paragraphs).PlainText);
        Assert.Equal(0, view.CellCaretInfo!.Value.ParaIdx);
        Assert.Equal(3, view.CellCaretInfo!.Value.Offset);
        view.InsertText("!");
        Assert.Equal("one!two", cell.PlainText);
    }, CancellationToken.None);

    [Fact]
    public Task SharedParagraphSplice_InvalidatesShiftedCaret() => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        var table = Table.Create(1, 1);
        var cell = table.Rows[0].Cells[0];
        cell.Paragraphs.Add(new Paragraph { Runs = { new Run("second") } });
        doc.Blocks.Add(table);
        var block = doc.Blocks.IndexOf(table);
        var view = new DocumentView();
        view.LoadDocument(doc);
        view.PlaceCaretInCell(block, 0, 0, 1, 0);
        cell.Paragraphs.RemoveAt(0);
        cell.Paragraphs.Add(new Paragraph());
        Assert.Null(view.CellCaretInfo);
        view.InsertText("wrong");
        Assert.Equal("second", cell.Paragraphs[0].PlainText);
        Assert.Equal("", cell.Paragraphs[1].PlainText);
    }, CancellationToken.None);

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
