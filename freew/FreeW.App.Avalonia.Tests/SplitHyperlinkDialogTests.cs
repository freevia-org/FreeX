using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon;
using FreeW.App.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class SplitHyperlinkDialogTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(RawInputModifiers.Control, false)]
    [InlineData(RawInputModifiers.Meta, false)]
    [InlineData(RawInputModifiers.Control, true)]
    [InlineData(RawInputModifiers.Meta, true)]
    public Task HyperlinkDialogTargetsTheSelectedSplitPaneAndPreservesCancellation(
        RawInputModifiers modifier, bool accept) => Session.Dispatch(() =>
    {
        const string original = "Alpha beta gamma";
        var window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
            promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
            suppressStartupRecoveryOffer: true);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.Editor.InsertText(original);
            window.Editor.Focus().Should().BeTrue();
            Press(window, Key.Home, PhysicalKey.Home);
            for (var index = 0; index < 5; index++)
                Press(window, Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
            window.Editor.SelectedText.Should().Be("Alpha");

            window.ToggleSplit();
            Dispatcher.UIThread.RunJobs();
            var secondary = window.SplitEditorForTests!;
            secondary.Should().NotBeNull();
            secondary.Document.Should().BeSameAs(window.Editor.Document);
            secondary.Focus().Should().BeTrue();
            Press(window, Key.Home, PhysicalKey.Home);
            for (var index = 0; index < 6; index++) Press(window, Key.Right, PhysicalKey.ArrowRight);
            for (var index = 0; index < 4; index++)
                Press(window, Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
            secondary.SelectedText.Should().Be("beta");
            window.Editor.SelectedText.Should().Be("Alpha");
            var secondaryUndo = secondary.CanUndo;
            var primaryUndo = window.Editor.CanUndo;

            Press(window, Key.K, PhysicalKey.K, modifier);
            var dialog = window.OwnedWindows.OfType<HyperlinkDialog>().Should().ContainSingle().Which;
            var display = dialog.GetVisualDescendants().OfType<TextBox>()
                .Single(box => box.Parent is Grid && Grid.GetRow(box) == 0 && Grid.GetColumn(box) == 1);
            display.Text.Should().Be("beta", "the dialog belongs to the focused split pane");
            if (accept)
            {
                display.Text = "linked";
                var address = dialog.GetVisualDescendants().OfType<TextBox>()
                    .Single(box => box.Parent is Grid && Grid.GetRow(box) == 1 && Grid.GetColumn(box) == 1);
                address.Text = "https://example.invalid/link";
                address.Focus().Should().BeTrue();
                Press(dialog, Key.Enter, PhysicalKey.Enter);
                window.OwnedWindows.Should().BeEmpty();
                secondary.Document.PlainText.Should().Be("Alpha linked gamma");
                ((Paragraph)secondary.Document.Blocks[0]).Runs
                    .Single(run => run.HyperlinkUrl == "https://example.invalid/link").Text.Should().Be("linked");
                secondary.Undo();
                secondary.Document.PlainText.Should().Be(original);
                secondary.Redo();
                secondary.Document.PlainText.Should().Be("Alpha linked gamma");
            }
            else
            {
                dialog.Close();
                Dispatcher.UIThread.RunJobs();
                secondary.Document.PlainText.Should().Be(original);
                secondary.SelectedText.Should().Be("beta");
                window.Editor.SelectedText.Should().Be("Alpha");
                secondary.CanUndo.Should().Be(secondaryUndo);
                window.Editor.CanUndo.Should().Be(primaryUndo);
            }
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task EditAndScreenTipDialogsUseTheSecondaryLink(bool screenTip, bool accept) => Session.Dispatch(() =>
    {
        var window = ShowLinkedSplitWindow();
        try
        {
            var secondary = window.SplitEditorForTests!;
            var primary = window.Editor;
            var beforeUndo = secondary.CanUndo;
            Execute(window, screenTip ? "freew.hyperlink-tooltip" : "freew.edit-hyperlink");
            var dialog = window.OwnedWindows.Should().ContainSingle().Which;
            if (screenTip)
            {
                dialog.Should().BeOfType<ScreenTipDialog>();
                var tip = dialog.GetVisualDescendants().OfType<TextBox>().Single();
                tip.Text.Should().Be("Secondary tip");
                if (accept)
                {
                    tip.Text = "Updated tip";
                    tip.Focus().Should().BeTrue();
                    Press(dialog, Key.Enter, PhysicalKey.Enter);
                }
                else dialog.Close();
            }
            else
            {
                dialog.Should().BeOfType<HyperlinkDialog>();
                Field(dialog, 0).Text.Should().Be("beta");
                var address = Field(dialog, 1);
                address.Text.Should().Be("https://example.invalid/secondary");
                if (accept)
                {
                    address.Text = "https://example.invalid/updated";
                    address.Focus().Should().BeTrue();
                    Press(dialog, Key.Enter, PhysicalKey.Enter);
                }
                else dialog.Close();
            }
            Dispatcher.UIThread.RunJobs();
            secondary.IsFocused.Should().BeTrue();
            primary.CaretPositionForTest.Should().Be((0, 2));
            primary.HyperlinkUrlAtCaret().Should().Be("https://example.invalid/primary");
            primary.HyperlinkTooltipAtCaret().Should().Be("Primary tip");
            secondary.Document.PlainText.Should().Be("Alpha beta gamma");
            secondary.HyperlinkUrlAtCaret().Should().Be(
                accept && !screenTip ? "https://example.invalid/updated" : "https://example.invalid/secondary");
            secondary.HyperlinkTooltipAtCaret().Should().Be(accept && screenTip ? "Updated tip" : "Secondary tip");
            if (accept)
            {
                secondary.Undo();
                secondary.HyperlinkUrlAtCaret().Should().Be("https://example.invalid/secondary");
                secondary.HyperlinkTooltipAtCaret().Should().Be("Secondary tip");
                secondary.Redo();
                secondary.HyperlinkUrlAtCaret().Should().Be(
                    screenTip ? "https://example.invalid/secondary" : "https://example.invalid/updated");
                secondary.HyperlinkTooltipAtCaret().Should().Be(screenTip ? "Updated tip" : "Secondary tip");
            }
            else secondary.CanUndo.Should().Be(beforeUndo);
        }
        finally { Close(window); }
    }, CancellationToken.None);

    [Fact]
    public Task RemoveHyperlinkCommandUsesTheSecondaryCaretAndUndoHistory() => Session.Dispatch(() =>
    {
        var window = ShowLinkedSplitWindow();
        try
        {
            var secondary = window.SplitEditorForTests!;
            Execute(window, "freew.remove-hyperlink");
            secondary.IsCaretOnHyperlink().Should().BeFalse();
            window.Editor.HyperlinkUrlAtCaret().Should().Be("https://example.invalid/primary");
            secondary.Document.PlainText.Should().Be("Alpha beta gamma");
            secondary.Undo();
            secondary.HyperlinkUrlAtCaret().Should().Be("https://example.invalid/secondary");
            secondary.HyperlinkTooltipAtCaret().Should().Be("Secondary tip");
            secondary.Redo();
            secondary.IsCaretOnHyperlink().Should().BeFalse();
            window.Editor.HyperlinkUrlAtCaret().Should().Be("https://example.invalid/primary");
        }
        finally { Close(window); }
    }, CancellationToken.None);

    [Fact]
    public Task BookmarkDialogAddsAtTheSecondaryParagraphAndUndoesThere() => Session.Dispatch(() =>
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("First pane"));
        document.Blocks.Add(new Paragraph("Second pane"));
        var window = ShowSplitWindow(document);
        try
        {
            var secondary = window.SplitEditorForTests!;
            secondary.MoveCaretToBlockForTest(1, 3);
            Execute(window, "freew.bookmark");
            var dialog = window.OwnedWindows.OfType<BookmarkDialog>().Should().ContainSingle().Which;
            Field(dialog, 0).Text = "SecondPane";
            var add = dialog.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Content as string == InsertDialogTextResources.Bookmark.AddButton);
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Bookmarks.FindLocation(document, "SecondPane")!.Value.BlockIndex.Should().Be(1);
            window.Editor.CaretPositionForTest.Block.Should().Be(0);
            secondary.IsFocused.Should().BeTrue();
            secondary.Undo();
            Bookmarks.FindLocation(document, "SecondPane").Should().BeNull();
            secondary.Redo();
            Bookmarks.FindLocation(document, "SecondPane")!.Value.BlockIndex.Should().Be(1);
        }
        finally { Close(window); }
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LinkBookmarkUsesTheSecondarySelection(bool accept) => Session.Dispatch(() =>
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Alpha beta gamma"));
        document.Blocks.Add(new Paragraph("Target") { BookmarkName = "Target" });
        var window = ShowSplitWindow(document);
        try
        {
            var secondary = window.SplitEditorForTests!;
            window.Editor.SetSelectionRangePublic(0, 0, 0, 5);
            secondary.SetSelectionRangePublic(0, 6, 0, 10);
            secondary.Focus().Should().BeTrue();
            Execute(window, "freew.link-bookmark");
            var dialog = window.OwnedWindows.OfType<LinkBookmarkDialog>().Should().ContainSingle().Which;
            if (accept)
                dialog.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else dialog.Close();
            Dispatcher.UIThread.RunJobs();
            secondary.IsFocused.Should().BeTrue();
            var paragraph = (Paragraph)document.Blocks[0];
            if (accept)
            {
                paragraph.Runs.Single(run => run.HyperlinkAnchor == "Target").Text.Should().Be("beta");
                secondary.Undo();
                paragraph.Runs.Should().OnlyContain(run => run.HyperlinkAnchor == null);
                secondary.Redo();
                paragraph.Runs.Single(run => run.HyperlinkAnchor == "Target").Text.Should().Be("beta");
            }
            else
            {
                secondary.SelectedText.Should().Be("beta");
                window.Editor.SelectedText.Should().Be("Alpha");
                secondary.CanUndo.Should().BeFalse();
                paragraph.Runs.Should().OnlyContain(run => run.HyperlinkAnchor == null);
            }
        }
        finally { Close(window); }
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BookmarkNavigationMovesOnlyTheSecondaryCaret(bool manager) => Session.Dispatch(() =>
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Start"));
        document.Blocks.Add(new Paragraph("Target") { BookmarkName = "Target" });
        var window = ShowSplitWindow(document);
        try
        {
            var secondary = window.SplitEditorForTests!;
            Execute(window, manager ? "freew.bookmark-manager" : "freew.bookmark");
            var dialog = window.OwnedWindows.Should().ContainSingle().Which;
            var goToLabel = manager
                ? BookmarkManagerDialogPlanner.Surface.Action(BookmarkManagerActionKind.GoTo).Label
                : InsertDialogTextResources.Bookmark.GoToButton;
            dialog.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Content as string == goToLabel)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            secondary.CaretPositionForTest.Block.Should().Be(1);
            window.Editor.CaretPositionForTest.Block.Should().Be(0);
            secondary.CanUndo.Should().BeFalse("navigation does not edit the document");
            if (dialog.IsVisible) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            secondary.IsFocused.Should().BeTrue();
        }
        finally { Close(window); }
    }, CancellationToken.None);

    private static MainWindow ShowLinkedSplitWindow()
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Alpha") { HyperlinkUrl = "https://example.invalid/primary", HyperlinkTooltip = "Primary tip" });
        paragraph.Runs.Add(new Run(" "));
        paragraph.Runs.Add(new Run("beta") { HyperlinkUrl = "https://example.invalid/secondary", HyperlinkTooltip = "Secondary tip" });
        paragraph.Runs.Add(new Run(" gamma"));
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(paragraph);
        var window = ShowSplitWindow(document);
        window.Editor.MoveCaretToBlockForTest(0, 2);
        window.SplitEditorForTests!.MoveCaretToBlockForTest(0, 8);
        return window;
    }

    private static MainWindow ShowSplitWindow(TextDocument document)
    {
        var window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
            promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
            suppressStartupRecoveryOffer: true);
        window.Show();
        window.Editor.LoadDocument(document);
        window.ToggleSplit();
        Dispatcher.UIThread.RunJobs();
        window.SplitEditorForTests!.Focus().Should().BeTrue();
        return window;
    }

    private static void Execute(MainWindow window, string command)
    {
        window.RibbonRegistryForTests!.TryGet(new RibbonCommandId(command), out var action).Should().BeTrue();
        action!.Execute(RibbonCommandContext.Empty);
        Dispatcher.UIThread.RunJobs();
    }

    private static TextBox Field(Window dialog, int row) => dialog.GetVisualDescendants().OfType<TextBox>()
        .Single(box => box.Parent is Grid && Grid.GetRow(box) == row && Grid.GetColumn(box) == 1);

    private static void Close(MainWindow window)
    {
        foreach (var child in window.OwnedWindows.ToArray()) child.Close();
        window.Close();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window window, Key key, PhysicalKey physical,
        RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, physical, null);
        if (window.IsVisible)
            window.KeyRelease(key, RawInputModifiers.None, physical, null);
        Dispatcher.UIThread.RunJobs();
    }
}
