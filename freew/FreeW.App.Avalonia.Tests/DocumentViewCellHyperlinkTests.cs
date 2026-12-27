using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewCellHyperlinkTests
{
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
