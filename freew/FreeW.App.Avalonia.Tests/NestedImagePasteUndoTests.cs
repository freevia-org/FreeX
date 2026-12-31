using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NestedImagePasteUndoTests
{
    [Theory]
    [InlineData("path.png", false)]
    [InlineData("one\ntwo", false)]
    [InlineData("path.png", true)]
    [InlineData("one\ntwo", true)]
    public async Task SynthesizedImageAndTextPasteIntoNestedCellAsOneUndo(string text, bool callerOwnsGroup)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("AB");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            var caret = view.NestedCaretStopsForTest.Single(stop => stop.Text == "AB" && stop.Offset == 1).Point;
            Assert.True(view.PlaceNestedCaretForTest(caret));

            var imageDocument = TextDocument.CreateEmpty();
            imageDocument.Blocks.Clear();
            var imageParagraph = new Paragraph();
            imageParagraph.Runs.Add(new Run(string.Empty, RunFormatting.Default)
            {
                Image = new InlineImage([1, 2, 3, 4], 72, 54) { Wrapping = ImageWrapping.Inline }
            });
            imageDocument.Blocks.Add(imageParagraph);
            if (callerOwnsGroup) view.BeginFontUndoGroup();
            Assert.True(view.ApplyClipboardPastePlan(new FreeWClipboardPastePlan(
                DocumentPasteTextKind.MergeFormatting, text, imageDocument,
                RichDocumentIsSynthesizedImage: true)));
            if (callerOwnsGroup) view.CommitFontUndoGroup("Caller");

            var cell = inner.Rows[0].Cells[0];
            var expected = text == "path.png" ? new[] { "Apath.pngB" } : new[] { "Aone", "twoB" };
            Assert.Equal(expected, cell.Paragraphs.Select(p => p.PlainText));
            var runs = cell.Paragraphs[0].Runs;
            var imageIndex = runs.FindIndex(run => run.Image is not null);
            Assert.True(imageIndex > 0);
            Assert.Equal("A", string.Concat(runs.Take(imageIndex).Select(run => run.Text)));
            Assert.Equal(text.Split('\n')[0] + (text.Contains('\n') ? "" : "B"),
                string.Concat(runs.Skip(imageIndex + 1).Select(run => run.Text)));

            view.Undo();
            Assert.Equal("AB", cell.Paragraphs.Single().PlainText);
            Assert.DoesNotContain(cell.Paragraphs.Single().Runs, run => run.Image is not null);
            view.Redo();
            Assert.Equal(expected, cell.Paragraphs.Select(p => p.PlainText));
            Assert.Single(cell.Paragraphs.SelectMany(p => p.Runs).Where(run => run.Image is not null));
        });
        Assert.True(ran);
    }
}
