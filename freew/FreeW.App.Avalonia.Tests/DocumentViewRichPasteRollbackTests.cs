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
}
