using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacStoryNavigationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task OptionWordAndCommandLineGesturesStayInActiveStory(int storyKind)
    {
        if (!OperatingSystem.IsMacOS()) return;
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            var story = new HeaderFooter("alpha beta");
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("alpha beta"));
            if (storyKind == 0) document.Blocks.Insert(0, table);
            else if (storyKind == 1) document.FinalSectionHeadersFooters.Header = story;
            else document.FinalSectionHeadersFooters.Footer = story;

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            void Place(int offset)
            {
                if (storyKind == 0) view.PlaceCaretInCell(0, 0, 0, 0, offset);
                else view.PlaceCaretInHeaderFooter(storyKind == 2, 0, offset);
            }
            string LiveText() => storyKind == 0
                ? ((Table)document.Blocks[0]).Rows[0].Cells[0].Paragraphs[0].PlainText
                : story.PlainText;

            Place(0);
            Press(view, Key.Right, KeyModifiers.Alt | KeyModifiers.Shift);
            Assert.Equal("alpha ", view.SelectedText);
            Place(10);
            Press(view, Key.Back, KeyModifiers.Alt);
            Assert.Equal("alpha ", LiveText());
            view.Undo();
            Assert.Equal("alpha beta", LiveText());

            Place(5);
            Press(view, Key.Left, KeyModifiers.Meta | KeyModifiers.Shift);
            Assert.Equal("alpha", view.SelectedText);
            Place(5);
            Press(view, Key.Right, KeyModifiers.Meta | KeyModifiers.Shift);
            Assert.Equal(" beta", view.SelectedText);

            Place(0);
            view.SetProtection(ProtectionMode.CommentsOnly);
            Press(view, Key.Delete, KeyModifiers.Alt);
            Assert.Equal("alpha beta", LiveText());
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
