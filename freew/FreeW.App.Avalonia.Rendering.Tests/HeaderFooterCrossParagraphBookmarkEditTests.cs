using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterCrossParagraphBookmarkEditTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task ReplacingASelectionInsideACrossParagraphBookmarkKeepsTheRangeAndUndoHistory() => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        var body = new Paragraph("BODY_SENTINEL");
        document.Blocks.Add(body);

        var first = new Paragraph();
        first.Runs.Add(new Run("A"));
        first.Runs.Add(new Run("BXY"));
        first.BookmarkNames.Add("range");
        first.BookmarkBoundaries.Add(new BookmarkBoundary("range", BookmarkBoundaryKind.Start, 1, "range"));
        var second = new Paragraph("CDZW");
        second.Runs.Add(new Run(string.Empty) { CommentId = 17 });
        second.BookmarkBoundaries.Add(new BookmarkBoundary("range", BookmarkBoundaryKind.End, 1, "range"));
        var story = new HeaderFooter();
        story.Paragraphs.Add(first);
        story.Paragraphs.Add(second);
        document.Header = story;

        using var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(816, 4000));
        SelectCrossParagraphRange(view);

        var before = Snapshot(story);
        view.InsertText("Q");

        document.Header!.Paragraphs.Should().ContainSingle();
        var merged = document.Header.Paragraphs[0];
        merged.PlainText.Should().Be("ABXQZW");
        BoundaryOffset(merged, BookmarkBoundaryKind.Start).Should().Be(1);
        BoundaryOffset(merged, BookmarkBoundaryKind.End).Should().Be(6);
        merged.BookmarkNames.Should().ContainSingle().Which.Should().Be("range");
        merged.Runs.Should().Contain(run => run.Text.Length == 0 && run.CommentId == 17,
            "zero-width source anchors remain attached while text from several paragraphs is merged");
        document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(body);
        view.CanUndo.Should().BeTrue();
        var after = Snapshot(document.Header);

        view.Undo();
        Snapshot(document.Header!).Should().Be(before);
        view.CanUndo.Should().BeFalse();
        view.CanRedo.Should().BeTrue();
        view.Redo();
        Snapshot(document.Header!).Should().Be(after);
        view.CanRedo.Should().BeFalse();

        view.Undo();
        Snapshot(document.Header!).Should().Be(before);
        SelectCrossParagraphRange(view);
        view.TryDeleteSelection().Should().BeTrue("ordinary Word selection deletion remains editable when bookmark boundaries cross paragraphs");
        document.Header!.Paragraphs.Should().ContainSingle();
        document.Header.Paragraphs[0].PlainText.Should().Be("ABXZW");
        BoundaryOffset(document.Header.Paragraphs[0], BookmarkBoundaryKind.Start).Should().Be(1);
        BoundaryOffset(document.Header.Paragraphs[0], BookmarkBoundaryKind.End).Should().Be(5);
        var afterDelete = Snapshot(document.Header);
        view.Undo();
        Snapshot(document.Header!).Should().Be(before);
        view.Redo();
        Snapshot(document.Header!).Should().Be(afterDelete);
        view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);

    private static void SelectCrossParagraphRange(DocumentView view)
    {
        view.PlaceCaretInHeaderFooter(footer: false, paraIdx: 0, offset: 3);
        for (var index = 0; index < 4; index++)
        {
            var args = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Right,
                KeyModifiers = KeyModifiers.Shift,
            };
            view.RaiseEvent(args);
            args.Handled.Should().BeTrue();
        }
        view.SelectedText.Should().Be("Y\nCD");
    }

    private static string Snapshot(HeaderFooter story) => System.Text.Json.JsonSerializer.Serialize(
        story.Paragraphs.Select(paragraph => new
        {
            paragraph.PlainText,
            paragraph.BookmarkNames,
            Runs = paragraph.Runs.Select(run => new { run.Text, run.CommentId, run.StyleId }),
            Boundaries = paragraph.BookmarkBoundaries.Select(boundary => new
            {
                boundary.PairKey,
                boundary.Kind,
                Offset = BoundaryOffset(paragraph, boundary),
                boundary.Name,
            }),
        }));

    private static int BoundaryOffset(Paragraph paragraph, BookmarkBoundaryKind kind)
    {
        var boundary = paragraph.BookmarkBoundaries.Single(item => item.Kind == kind && item.PairKey == "range");
        return BoundaryOffset(paragraph, boundary);
    }

    private static int BoundaryOffset(Paragraph paragraph, BookmarkBoundary boundary) =>
        paragraph.Runs.Take(boundary.RunIndex).Sum(run => run.Text.Length);
}
