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

    private static void Press(DocumentView view, Key key, KeyModifiers modifiers)
    {
        var args = new KeyEventArgs { Key = key, KeyModifiers = modifiers, RoutedEvent = DocumentView.KeyDownEvent };
        view.RaiseKeyDownForContextMenuTests(args);
        Assert.True(args.Handled);
    }
}
