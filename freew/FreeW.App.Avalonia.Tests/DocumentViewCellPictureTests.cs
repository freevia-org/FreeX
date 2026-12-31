using Avalonia;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewCellPictureTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Picture_targets_cell_and_undo_restores_selection_text(bool selection, bool reverse)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, table) = Create();
            var start = reverse ? 4 : 1;
            var end = reverse ? 1 : 4;
            if (selection)
                view.SetCellTextSelectionForTest(1, 0, 0, 0, start, 0, 0, 0, end);
            else
                view.PlaceCaretInCell(1, 0, 0, 0, 2);

            var image = Picture();
            view.InsertInlineImage(image);
            var cell = table.Rows[0].Cells[0].Paragraphs[0];
            Assert.Equal("body", ((Paragraph)document.Blocks[0]).PlainText);
            Assert.Equal(selection ? "aef" : "abcdef", cell.PlainText);
            Assert.Contains(cell.Runs, run => ReferenceEquals(run.Image, image));
            Assert.DoesNotContain(((Paragraph)document.Blocks[0]).Runs, run => run.Image is not null);
            view.Undo();
            Assert.Equal("abcdef", table.Rows[0].Cells[0].PlainText);
            Assert.DoesNotContain(table.Rows[0].Cells[0].Paragraphs[0].Runs, run => run.Image is not null);
            view.Redo();
            Assert.Contains(table.Rows[0].Cells[0].Paragraphs[0].Runs, run => run.Image is not null);
        }));
    }

    [Fact]
    public async Task Cross_cell_selection_and_protection_do_not_insert_in_body()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, table) = Create();
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 1, 0, 2);
            view.InsertInlineImage(Picture());
            view.SetProtection(ProtectionMode.ReadOnly);
            view.PlaceCaretInCell(1, 0, 0, 0, 1);
            view.InsertInlineImage(Picture());
            Assert.Equal("body", ((Paragraph)document.Blocks[0]).PlainText);
            Assert.Equal("abcdef", table.Rows[0].Cells[0].PlainText);
            Assert.Equal("other", table.Rows[0].Cells[1].PlainText);
            Assert.DoesNotContain(table.Rows[0].Cells.SelectMany(c => c.Paragraphs).SelectMany(p => p.Runs),
                run => run.Image is not null);
        }));
    }

    [Fact]
    public async Task Typing_and_deleting_around_picture_preserves_payload_and_undo()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, table) = Create();
            view.PlaceCaretInCell(1, 0, 0, 0, 2);
            var image = Picture();
            view.InsertInlineImage(image);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            view.InsertText("X");
            Assert.Equal("abXcdef", paragraph.PlainText);
            var pictureIndex = paragraph.Runs.FindIndex(run => ReferenceEquals(run.Image, image));
            Assert.True(pictureIndex >= 0);
            Assert.Equal("ab", string.Concat(paragraph.Runs.Take(pictureIndex).Select(run => run.Text)));
            view.BackspaceForTest();
            Assert.Equal("abcdef", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => ReferenceEquals(run.Image, image));
            view.Undo();
            Assert.Equal("abXcdef", paragraph.PlainText);
            view.PlaceCaretInCell(1, 0, 0, 0, 2);
            view.DeleteForwardForTest();
            Assert.Equal("abcdef", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => ReferenceEquals(run.Image, image));
            view.Undo();
            view.Undo();
            Assert.Equal("abcdef", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => ReferenceEquals(run.Image, image));
            view.Undo();
            Assert.DoesNotContain(paragraph.Runs, run => run.Image is not null);
            Assert.Equal("body", ((Paragraph)document.Blocks[0]).PlainText);
        }));
    }

    [Fact]
    public async Task Selection_replacement_keeps_picture_and_crossing_its_anchor_is_refused()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, _, table) = Create();
            view.PlaceCaretInCell(1, 0, 0, 0, 2);
            var image = Picture();
            view.InsertInlineImage(image);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 0, 0, 0, 0, 1);
            view.InsertText("Z");
            Assert.Equal("Zbcdef", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => ReferenceEquals(run.Image, image));
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 0, 0, 3);
            view.InsertText("bad");
            Assert.Equal("Zbcdef", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => ReferenceEquals(run.Image, image));
            view.Undo();
            Assert.Equal("abcdef", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => ReferenceEquals(run.Image, image));
        }));
    }

    [Fact]
    public async Task Inline_picture_reserves_cell_space_and_exports_between_text_runs()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, _, table) = Create();
            view.PlaceCaretInCell(1, 0, 0, 0, 3);
            view.InsertInlineImage(Picture());
            var pdf = view.BuildPdfContent();
            var ops = pdf.Pages.SelectMany(page => page.Ops).ToArray();
            var image = Assert.Single(ops.OfType<PdfImage>());
            Assert.InRange(image.Width, 23.9, 24.1);
            Assert.InRange(image.Height, 23.9, 24.1);
            var text = ops.OfType<PdfText>().ToArray();
            var before = Assert.Single(text, item => item.Text == "abc");
            var after = Assert.Single(text, item => item.Text == "def");
            Assert.True(before.X < image.X);
            Assert.True(image.X + image.Width <= after.X + 0.2);
            Assert.InRange(Math.Abs(before.Y - after.Y), 0, 0.2);
            Assert.Equal("abcdef", table.Rows[0].Cells[0].PlainText);
        }));
    }

    [Fact]
    public async Task Picture_in_a_continued_row_is_exported_once_on_its_fragment()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run(string.Concat(Enumerable.Repeat("Long table cell text. ", 500))));
            paragraph.Runs.Add(Run.FromImage(Picture()));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 12000));
            var pages = view.BuildPdfContent().Pages;
            var imagePages = Enumerable.Range(0, pages.Count)
                .Where(index => pages[index].Ops.OfType<PdfImage>().Any()).ToArray();
            Assert.True(pages.Count > 1);
            Assert.True(Assert.Single(imagePages) > 0);
            Assert.Single(pages.SelectMany(page => page.Ops).OfType<PdfImage>());
        }));
    }

    private static InlineImage Picture() => new(
        Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="), 24, 24);

    private static (DocumentView, TextDocument, Table) Create()
    {
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0] = new TableCell("abcdef");
        table.Rows[0].Cells[1] = new TableCell("other");
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("body"));
        document.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(800, 2000));
        return (view, document, table);
    }
}
