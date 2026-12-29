using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacBodyNavigationTests
{
    [Fact]
    public void PlannerLimitsMacOverridesToExactNavigationChords()
    {
        Assert.Equal(MacBodyNavigationIntent.Word,
            DocumentView.PlanMacBodyNavigation(true, Key.Left, KeyModifiers.Alt | KeyModifiers.Shift));
        Assert.Equal(MacBodyNavigationIntent.Word,
            DocumentView.PlanMacBodyNavigation(true, Key.Back, KeyModifiers.Alt));
        Assert.Equal(MacBodyNavigationIntent.LineStart,
            DocumentView.PlanMacBodyNavigation(true, Key.Left, KeyModifiers.Meta));
        Assert.Equal(MacBodyNavigationIntent.LineEnd,
            DocumentView.PlanMacBodyNavigation(true, Key.Right, KeyModifiers.Meta | KeyModifiers.Shift));
        Assert.Equal(MacBodyNavigationIntent.DocumentStart,
            DocumentView.PlanMacBodyNavigation(true, Key.Up, KeyModifiers.Meta | KeyModifiers.Shift));
        Assert.Equal(MacBodyNavigationIntent.DocumentEnd,
            DocumentView.PlanMacBodyNavigation(true, Key.Down, KeyModifiers.Meta));
        Assert.Equal(MacBodyNavigationIntent.None,
            DocumentView.PlanMacBodyNavigation(false, Key.Up, KeyModifiers.Meta));
        Assert.Equal(MacBodyNavigationIntent.None,
            DocumentView.PlanMacBodyNavigation(true, Key.Down, KeyModifiers.Control));
        Assert.Equal(MacBodyNavigationIntent.None,
            DocumentView.PlanMacBodyNavigation(true, Key.Down, KeyModifiers.Meta | KeyModifiers.Alt));
        Assert.Equal(MacBodyNavigationIntent.None,
            DocumentView.PlanMacBodyNavigation(false, Key.Left, KeyModifiers.Alt));
        Assert.Equal(MacBodyNavigationIntent.None,
            DocumentView.PlanMacBodyNavigation(false, Key.Left, KeyModifiers.Meta));
        Assert.Equal(MacBodyNavigationIntent.None,
            DocumentView.PlanMacBodyNavigation(true, Key.F4, KeyModifiers.Alt));
        Assert.Equal(MacBodyNavigationIntent.None,
            DocumentView.PlanMacBodyNavigation(true, Key.Left, KeyModifiers.Alt | KeyModifiers.Meta));
    }

    [Fact]
    public async Task OptionWordSelectionAndDeletionUndo()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph("alpha beta");
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            view.SetSelectionRangePublic(0, 0, 0, 0);
            Press(view, Key.Right, KeyModifiers.Alt | KeyModifiers.Shift);
            Assert.Equal("alpha ", view.SelectedText);
            view.SetSelectionRangePublic(0, 10, 0, 10);
            Press(view, Key.Back, KeyModifiers.Alt);
            Assert.Equal("alpha ", paragraph.PlainText);
            view.Undo();
            Assert.Equal("alpha beta", paragraph.PlainText);
            view.SetSelectionRangePublic(0, 0, 0, 0);
            Press(view, Key.Delete, KeyModifiers.Alt);
            Assert.Equal("beta", paragraph.PlainText);
            view.Undo();
            Assert.Equal("alpha beta", paragraph.PlainText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task CommandArrowSelectsToVisualLineEdge()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("alpha beta"));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            view.SetSelectionRangePublic(0, 5, 0, 5);
            Press(view, Key.Left, KeyModifiers.Meta | KeyModifiers.Shift);
            Assert.Equal("alpha", view.SelectedText);
            view.SetSelectionRangePublic(0, 5, 0, 5);
            Press(view, Key.Right, KeyModifiers.Meta | KeyModifiers.Shift);
            Assert.Equal(" beta", view.SelectedText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(Key.Up, "first\nmi")]
    [InlineData(Key.Down, "ddle\nlast")]
    public async Task CommandShiftVerticalArrowSelectsToDocumentEdge(Key key, string expected)
    {
        if (!OperatingSystem.IsMacOS()) return;
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("first"));
            document.Blocks.Add(new Paragraph("middle"));
            document.Blocks.Add(new Paragraph("last"));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            view.SetSelectionRangePublic(1, 2, 1, 2);

            Press(view, key, KeyModifiers.Meta | KeyModifiers.Shift);
            Assert.Equal(expected, view.SelectedText);
            Assert.Equal("first\nmiddle\nlast", document.PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(Key.Up, Key.Down)]
    [InlineData(Key.Down, Key.Up)]
    public async Task CommandVerticalArrowMovesToDocumentEdge(Key key, Key opposite)
    {
        if (!OperatingSystem.IsMacOS()) return;
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("first"));
            document.Blocks.Add(new Paragraph("middle"));
            document.Blocks.Add(new Paragraph("last"));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            view.SetSelectionRangePublic(1, 2, 1, 2);

            Press(view, key, KeyModifiers.Meta);
            Press(view, opposite, KeyModifiers.Meta | KeyModifiers.Shift);
            Assert.Equal("first\nmiddle\nlast", view.SelectedText);
            Assert.Equal("first\nmiddle\nlast", document.PlainText);
        });
        Assert.True(ran);
    }

    private static void Press(DocumentView view, Key key, KeyModifiers modifiers)
    {
        var args = new KeyEventArgs { Key = key, KeyModifiers = modifiers, RoutedEvent = DocumentView.KeyDownEvent };
        view.RaiseKeyDownForContextMenuTests(args);
        Assert.True(args.Handled);
    }
}
