using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class AlignmentSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, TextAlignment.Center)]
    [InlineData(true, TextAlignment.Right)]
    [InlineData(false, TextAlignment.Justify)]
    [InlineData(true, TextAlignment.Left)]
    public void BodySelectionAlignsEveryParagraphAndUndoesOnce(bool reverse, TextAlignment alignment)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var first = new Paragraph("first") { Formatting = ParagraphFormatting.Default with
            { Alignment = TextAlignment.Center, AlignmentIsSet = true } };
        var second = new Paragraph("second") { Formatting = ParagraphFormatting.Default with
            { Alignment = TextAlignment.Left, AlignmentIsSet = false } };
        document.Blocks.Add(first);
        document.Blocks.Add(second);
        var originalFirst = first.Formatting;
        var originalSecond = second.Formatting;
        var view = new DocumentView();
        view.LoadDocument(document);
        if (reverse) view.SetSelectionRangePublic(1, 2, 0, 1);
        else view.SetSelectionRangePublic(0, 1, 1, 2);

        view.SetAlignment(alignment);
        Assert.Equal(alignment, first.Formatting.Alignment);
        Assert.Equal(alignment, second.Formatting.Alignment);
        Assert.True(first.Formatting.AlignmentIsSet);
        Assert.True(second.Formatting.AlignmentIsSet);
        view.Undo();
        Assert.Equal(originalFirst, first.Formatting);
        Assert.Equal(originalSecond, second.Formatting);
        Assert.False(view.CanUndo);
    }

    [Fact]
    public void CollapsedCaretMakesLeftAlignmentExplicit()
    {
        var document = TextDocument.CreateEmpty();
        var paragraph = (Paragraph)document.Blocks[0];
        paragraph.Formatting = paragraph.Formatting with { AlignmentIsSet = false };
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SetAlignment(TextAlignment.Left);
        Assert.Equal(TextAlignment.Left, paragraph.Formatting.Alignment);
        Assert.True(paragraph.Formatting.AlignmentIsSet);
        view.Undo();
        Assert.False(paragraph.Formatting.AlignmentIsSet);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task HeaderFooterSelectionKeepsStoryOwnership(bool footer) => Session.Dispatch(() =>
    {
        var document = TextDocument.CreateEmpty();
        var first = new Paragraph("text");
        var second = new Paragraph("text");
        var story = new HeaderFooter { Paragraphs = { first, second } };
        if (footer) document.Footer = story; else document.Header = story;
        var originalFirst = first.Formatting;
        var originalSecond = second.Formatting;
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 2000));
        view.PlaceCaretInHeaderFooter(footer, 0, 1);
        for (var i = 0; i < 5; i++)
        {
            var args = new KeyEventArgs { Key = Key.Right, KeyModifiers = KeyModifiers.Shift, RoutedEvent = DocumentView.KeyDownEvent };
            view.RaiseKeyDownForContextMenuTests(args);
        }
        view.SetAlignment(TextAlignment.Center);
        Assert.All(story.Paragraphs, p =>
        {
            Assert.Equal(TextAlignment.Center, p.Formatting.Alignment);
            Assert.True(p.Formatting.AlignmentIsSet);
        });
        view.Undo();
        Assert.Equal(originalFirst, first.Formatting);
        Assert.Equal(originalSecond, second.Formatting);
        Assert.False(view.CanUndo);
    }, CancellationToken.None);

    [Fact]
    public void LockedSelectionCannotChangeAlignment()
    {
        var document = TextDocument.CreateEmpty();
        var paragraph = (Paragraph)document.Blocks[0];
        var original = paragraph.Formatting;
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SetProtection(ProtectionMode.CommentsOnly);
        view.SetAlignment(TextAlignment.Center);
        Assert.Equal(original, paragraph.Formatting);
    }
}
