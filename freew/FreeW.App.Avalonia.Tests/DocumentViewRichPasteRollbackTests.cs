using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewRichPasteRollbackTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task RejectedRichPasteRestoresSelectionAndDoesNotAddUndoEntry()
    {
        await Session.Dispatch(() =>
        {
            var paragraph = new Paragraph("Head REPLACE tail");
            paragraph.BookmarkNames.Add("Marker");
            var document = new TextDocument();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));

            var source = new TextDocument();
            source.Blocks.Add(new Paragraph("paste"));
            view.SetSelectionRangePublic(0, 5, 0, 12);

            // The bookmark prevents rich insertion, even though deleting the text is permitted.
            view.PasteKeepSourceFormatting(source).Should().BeFalse();
            ((Paragraph)view.Document.Blocks[0]).PlainText.Should().Be("Head REPLACE tail");
            ((Paragraph)view.Document.Blocks[0]).BookmarkNames.Should().Contain("Marker");
            view.SelectedText.Should().Be("REPLACE");
            view.CanUndo.Should().BeFalse();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RichPasteOverCommentRestoresCommentOnUndoAndPrunesOnRedo()
    {
        await Session.Dispatch(() =>
        {
            var document = new TextDocument();
            document.Blocks.Add(new Paragraph("Hello world"));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            view.SetSelectionRangePublic(0, 6, 0, 11);
            var id = view.AddComment("Review", "Ann", "A");
            id.Should().NotBeNull();
            view.SetSelectionRangePublic(0, 6, 0, 11);

            var source = new TextDocument();
            source.Blocks.Add(new Paragraph("there"));
            view.PasteKeepSourceFormatting(source).Should().BeTrue();
            view.Document.Comments.Should().NotContainKey(id!.Value);
            view.Undo();
            ((Paragraph)view.Document.Blocks[0]).PlainText.Should().Be("Hello world");
            view.Document.Comments.Should().ContainKey(id.Value);
            view.Redo();
            view.Document.Comments.Should().NotContainKey(id.Value);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RejectedRichPasteKeepsCommentRecord()
    {
        await Session.Dispatch(() =>
        {
            var paragraph = new Paragraph("Hello world");
            paragraph.BookmarkNames.Add("Marker");
            var document = new TextDocument();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            view.SetSelectionRangePublic(0, 6, 0, 11);
            var id = view.AddComment("Review", "Ann", "A");
            id.Should().NotBeNull();
            view.SetSelectionRangePublic(0, 6, 0, 11);

            var source = new TextDocument();
            source.Blocks.Add(new Paragraph("there"));
            view.PasteKeepSourceFormatting(source).Should().BeFalse();
            ((Paragraph)view.Document.Blocks[0]).PlainText.Should().Be("Hello world");
            view.Document.Comments.Should().ContainKey(id!.Value);
        }, CancellationToken.None);
    }
}
