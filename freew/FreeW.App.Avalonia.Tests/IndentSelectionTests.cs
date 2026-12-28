using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class IndentSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void MixedBodySelectionIndentsEachParagraphAndUndoesOnce(bool reverse, bool increase)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var normal = new Paragraph("normal")
        {
            Formatting = ParagraphFormatting.Default with { IndentLeftPt = 50 }
        };
        var list = new Paragraph("list")
        {
            Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Bullet, ListLevel = 2 }
        };
        document.Blocks.Add(normal);
        document.Blocks.Add(list);
        var originalNormal = normal.Formatting;
        var originalList = list.Formatting;
        var view = new DocumentView();
        view.LoadDocument(document);
        if (reverse) view.SetSelectionRangePublic(1, 2, 0, 1);
        else view.SetSelectionRangePublic(0, 1, 1, 2);

        if (increase) view.IncreaseIndent(); else view.DecreaseIndent();

        Assert.Equal(increase ? 86 : 14, normal.Formatting.IndentLeftPt);
        Assert.Equal(increase ? 3 : 1, list.Formatting.ListLevel);
        Assert.Equal(originalList.IndentLeftPt, list.Formatting.IndentLeftPt);
        view.Undo();
        Assert.Equal(originalNormal, normal.Formatting);
        Assert.Equal(originalList, list.Formatting);
        Assert.False(view.CanUndo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task HeaderFooterSelectionUsesItsOwnParagraphs(bool footer) => Session.Dispatch(() =>
    {
        var document = TextDocument.CreateEmpty();
        var first = new Paragraph("text") { Formatting = ParagraphFormatting.Default with { IndentLeftPt = 12 } };
        var second = new Paragraph("text") { Formatting = ParagraphFormatting.Default with { IndentLeftPt = 24 } };
        var story = new HeaderFooter { Paragraphs = { first, second } };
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
        view.IncreaseIndent();
        Assert.Equal(48, first.Formatting.IndentLeftPt);
        Assert.Equal(60, second.Formatting.IndentLeftPt);
        view.Undo();
        Assert.Equal(12, first.Formatting.IndentLeftPt);
        Assert.Equal(24, second.Formatting.IndentLeftPt);
        Assert.False(view.CanUndo);
    }, CancellationToken.None);

    [Fact]
    public void LockedSelectionDoesNotIndent()
    {
        var document = TextDocument.CreateEmpty();
        var paragraph = (Paragraph)document.Blocks[0];
        var original = paragraph.Formatting;
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SetProtection(ProtectionMode.CommentsOnly);
        view.IncreaseIndent();
        view.DecreaseIndent();
        Assert.Equal(original, paragraph.Formatting);
    }
}
