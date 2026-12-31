using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewCellHyperlinkTests
{
    [Theory]
    [InlineData(ContentControlLockMode.ContentLocked)]
    [InlineData(ContentControlLockMode.ControlAndContentLocked)]
    public async Task Locked_table_rejects_link_insertion_and_existing_link_changes(ContentControlLockMode lockMode)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var locked = new BlockContentControl(BlockContentControlKind.Group, LockMode: lockMode);
            table.BlockContentControl = new(BlockContentControlKind.Group, Parent: locked);
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 0, 4);
            view.InsertHyperlink("bcd", "https://example.test/");
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            Assert.Equal("abcdef", paragraph.PlainText);
            Assert.DoesNotContain(paragraph.Runs, run => run.HyperlinkUrl is not null);
            Assert.False(view.CanUndo);

            table.BlockContentControl = null;
            view.InsertHyperlink("bcd", "https://example.test/");
            table.BlockContentControl = new(BlockContentControlKind.Group, Parent: locked);
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 2, 0, 0, 0, 2);
            view.EditHyperlink("https://other.test/", "changed");
            view.SetHyperlinkTooltip("changed tip");
            view.RemoveHyperlink();
            Assert.Equal("abcdef", paragraph.PlainText);
            var link = Assert.Single(paragraph.Runs, run => run.HyperlinkUrl is not null);
            Assert.Equal("https://example.test/", link.HyperlinkUrl);
            Assert.Null(link.HyperlinkTooltip);
            table.BlockContentControl = null;
            view.Undo();
            Assert.False(view.CanUndo);
            Assert.DoesNotContain(paragraph.Runs, run => run.HyperlinkUrl is not null);
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Selected_cell_text_retains_target_and_undo_redo(bool reverse, bool replaceDisplay)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            view.SetCellTextSelectionForTest(0, 0, 0, 0, reverse ? 4 : 1,
                0, 0, 0, reverse ? 1 : 4);
            view.SelectedText.Should().Be("bcd");

            view.InsertHyperlink(replaceDisplay ? "link" : "bcd", "https://example.test/");

            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.PlainText.Should().Be(replaceDisplay ? "alinkef" : "abcdef");
            paragraph.Runs.Should().Contain(run => run.Text == (replaceDisplay ? "link" : "bcd")
                && run.HyperlinkUrl == "https://example.test/");
            table.Rows[0].Cells[1].PlainText.Should().Be("other");

            view.Undo();
            table.Rows[0].Cells[0].PlainText.Should().Be("abcdef");
            table.Rows[0].Cells[0].Paragraphs[0].Runs.Should().NotContain(run => run.HyperlinkUrl != null);
            view.Redo();
            table.Rows[0].Cells[0].Paragraphs[0].Runs.Should().Contain(run =>
                run.HyperlinkUrl == "https://example.test/");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Collapsed_cell_caret_inserts_a_link_and_cross_cell_selection_is_rejected()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 2, 0, 0, 0, 2);
            view.InsertHyperlink("X", "https://example.test/");
            table.Rows[0].Cells[0].PlainText.Should().Be("abXcdef");
            table.Rows[0].Cells[0].Paragraphs[0].Runs.Should().Contain(run =>
                run.Text == "X" && run.HyperlinkUrl == "https://example.test/");
            view.Undo();

            view.SetCellTextSelectionForTest(0, 0, 0, 0, 2, 0, 0, 1, 2);
            view.InsertHyperlink("bad", "https://example.test/");
            table.Rows[0].Cells[0].PlainText.Should().Be("abcdef");
            table.Rows[0].Cells[1].PlainText.Should().Be("other");
            table.Rows[0].Cells.SelectMany(cell => cell.Paragraphs).SelectMany(p => p.Runs)
                .Should().NotContain(run => run.HyperlinkUrl != null);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Inline_drawing_cell_rejects_link_without_losing_drawing_or_undo(bool selected)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("abc"));
            var shape = new Shape(ShapeKind.Rectangle, 60, 60);
            paragraph.Runs.Add(Run.FromShape(shape));
            paragraph.Runs.Add(new Run("def"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            document.Blocks.Add(new Paragraph("tail"));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));

            // Keep a prior edit on the undo stack to detect a spurious link command.
            view.MoveCaretToBlockForTest(1, 4);
            view.InsertText("X");
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 0, selected ? 2 : 1);
            view.InsertHyperlink("link", "https://example.test/");

            Assert.Equal("abcdef", paragraph.PlainText);
            Assert.Same(shape, Assert.Single(paragraph.Runs, run => run.Shape is not null).Shape);
            Assert.DoesNotContain(paragraph.Runs, run => run.HyperlinkUrl is not null);
            view.Undo();
            Assert.Equal("tail", ((Paragraph)document.Blocks[1]).PlainText);
            Assert.Same(shape, Assert.Single(paragraph.Runs, run => run.Shape is not null).Shape);
        }));
    }

    private static (DocumentView View, Table Table) CreateView()
    {
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0] = new TableCell("abcdef");
        table.Rows[0].Cells[1] = new TableCell("other");
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(table);
        document.Blocks.Add(new Paragraph("tail"));
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(800, 2000));
        return (view, table);
    }
}
