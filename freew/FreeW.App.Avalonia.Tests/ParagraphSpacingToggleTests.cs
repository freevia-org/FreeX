using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ParagraphSpacingToggleTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(true, false, 0, 6, 12)]
    [InlineData(true, true, 0, 6, 12)]
    [InlineData(false, false, 6, 0, 12)]
    [InlineData(false, true, 6, 0, 12)]
    [InlineData(true, false, 3, 6, 0)]
    [InlineData(false, true, 3, 6, 0)]
    [InlineData(true, true, 0, 0, 12)]
    [InlineData(false, false, 0, 0, 12)]
    public void BodySelectionUsesAllParagraphs(bool before, bool reverse, int first, int second, int expected)
    {
        var document = MakeDocument(first, second, before);
        var view = new DocumentView();
        view.LoadDocument(document);
        if (reverse) view.SetSelectionRangePublic(1, 2, 0, 1);
        else view.SetSelectionRangePublic(0, 1, 1, 2);
        if (before) view.ToggleSpaceBefore(); else view.ToggleSpaceAfter();
        Assert.All(document.Blocks.OfType<Paragraph>(), p =>
            Assert.Equal(expected, before ? p.Formatting.SpaceBeforePt : p.Formatting.SpaceAfterPt));
        view.Undo();
        Assert.Equal(first, Value((Paragraph)document.Blocks[0], before));
        Assert.Equal(second, Value((Paragraph)document.Blocks[1], before));
        Assert.False(view.CanUndo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task HeaderFooterSelectionUsesItsOwnParagraphs(bool footer) => Session.Dispatch(() =>
    {
        var document = MakeDocument(0, 6, true);
        var paragraphs = document.Blocks.OfType<Paragraph>().ToArray();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Body"));
        var story = new HeaderFooter { Paragraphs = { paragraphs[0], paragraphs[1] } };
        if (footer) document.Footer = story; else document.Header = story;
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 2000));
        view.PlaceCaretInHeaderFooter(footer, 0, 1);
        for (var i = 0; i < 5; i++)
        {
            var args = new KeyEventArgs { Key = Key.Right, KeyModifiers = KeyModifiers.Shift, RoutedEvent = DocumentView.KeyDownEvent };
            view.RaiseKeyDownForContextMenuTests(args);
        }
        view.ToggleSpaceBefore();
        Assert.All(story.Paragraphs, p => Assert.Equal(12, p.Formatting.SpaceBeforePt));
        view.Undo();
        Assert.Equal(0, Value(story.Paragraphs[0], true));
        Assert.Equal(6, Value(story.Paragraphs[1], true));
        Assert.False(view.CanUndo);
    }, CancellationToken.None);

    private static int Value(Paragraph p, bool before) =>
        (int)(before ? p.Formatting.SpaceBeforePt : p.Formatting.SpaceAfterPt);

    private static TextDocument MakeDocument(int first, int second, bool before)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        foreach (var value in new[] { first, second })
            document.Blocks.Add(new Paragraph("text") { Formatting = before
                ? ParagraphFormatting.Default with { SpaceBeforePt = value, BeforeAutoSpacing = true }
                : ParagraphFormatting.Default with { SpaceAfterPt = value, AfterAutoSpacing = true } });
        return document;
    }
}
