using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeW.App.Avalonia;
using FreeW.App.Presentation.Options;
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

    private static void Press(Window window, Key key, PhysicalKey physical,
        RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, physical, null);
        if (window.IsVisible)
            window.KeyRelease(key, RawInputModifiers.None, physical, null);
        Dispatcher.UIThread.RunJobs();
    }
}
