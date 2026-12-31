using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ClipboardPasteUndoTests
{
    private static DocumentView EmptyView()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph());
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(800, 2000));
        return view;
    }

    private static TextDocument ImageDocument()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run(string.Empty, RunFormatting.Default)
        {
            Image = new InlineImage([1, 2, 3, 4], 72, 54) { Wrapping = ImageWrapping.Inline }
        });
        document.Blocks.Add(paragraph);
        return document;
    }

    private static (string Text, bool Image) Contents(DocumentView view)
    {
        var paragraph = view.Document.Paragraphs.Single();
        return (paragraph.PlainText, paragraph.Runs.Any(run => run.Image is not null));
    }

    [Fact]
    public async Task SynthesizedImageAndTextUndoAndRedoTogether()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var view = EmptyView();
            var plan = new FreeWClipboardPastePlan(
                DocumentPasteTextKind.MergeFormatting, "path.png", ImageDocument(),
                RichDocumentIsSynthesizedImage: true);
            Assert.True(view.ApplyClipboardPastePlan(plan));
            Assert.Equal(("path.png", true), Contents(view));
            view.Undo();
            Assert.Equal((string.Empty, false), Contents(view));
            view.Redo();
            Assert.Equal(("path.png", true), Contents(view));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task ImageOnlyAndRichDocumentDoNotDuplicateClipboardText()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var view = EmptyView();
            Assert.True(view.ApplyClipboardPastePlan(new FreeWClipboardPastePlan(
                DocumentPasteTextKind.MergeFormatting, null, ImageDocument(),
                RichDocumentIsSynthesizedImage: true)));
            Assert.Equal((string.Empty, true), Contents(view));
            view.Undo();
            Assert.Equal((string.Empty, false), Contents(view));

            var rich = TextDocument.CreateEmpty();
            rich.Blocks.Clear();
            rich.Blocks.Add(new Paragraph("rich text"));
            Assert.True(view.ApplyClipboardPastePlan(new FreeWClipboardPastePlan(
                DocumentPasteTextKind.MergeFormatting, "rich text", rich)));
            Assert.Equal(("rich text", false), Contents(view));
            view.Undo();
            Assert.Equal((string.Empty, false), Contents(view));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task PasteLeavesAnExistingUndoGroupOwnedByItsCaller()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var view = EmptyView();
            view.BeginFontUndoGroup();
            Assert.True(view.ApplyClipboardPastePlan(new FreeWClipboardPastePlan(
                DocumentPasteTextKind.MergeFormatting, "path.png", ImageDocument(),
                RichDocumentIsSynthesizedImage: true)));
            view.CommitFontUndoGroup("Caller");
            view.Undo();
            Assert.Equal((string.Empty, false), Contents(view));
            view.Redo();
            Assert.Equal(("path.png", true), Contents(view));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task FailedRichPasteFallsBackToTextWithoutLeavingAnOpenGroup()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var view = EmptyView();
            var emptyRich = TextDocument.CreateEmpty();
            emptyRich.Blocks.Clear();
            Assert.True(view.ApplyClipboardPastePlan(new FreeWClipboardPastePlan(
                DocumentPasteTextKind.MergeFormatting, "path.png", emptyRich,
                RichDocumentIsSynthesizedImage: true)));
            Assert.Equal(("path.png", false), Contents(view));
            view.Undo();
            Assert.Equal((string.Empty, false), Contents(view));
            view.Redo();
            Assert.Equal(("path.png", false), Contents(view));
        });
        Assert.True(ran);
    }
}
