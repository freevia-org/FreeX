using Free.Shared.Shell.Wpf;
using Free.Shared.Shell;
using Free.Shared.AppServices;
using System.IO;
using System.Windows.Input;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Shell;
using FreeW.Core.Model;

namespace FreeW.App.Host.Tests;

public sealed class FreeWKeyboardShortcutIntegrationTests
{
    [StaFact]
    public void WpfWindowInstallsEverySharedCatalogGesture()
    {
        ReusableFreeWMainWindowSession.Run(window =>
        {
            var actual = window.InputBindings
                .OfType<KeyBinding>()
                .Where(binding => binding.Command is RoutedUICommand command &&
                                  command.Name.StartsWith("FreeW", StringComparison.Ordinal))
                .Select(binding => (KeyGesture)binding.Gesture)
                .Select(gesture => (gesture.Key, gesture.Modifiers))
                .ToArray();

            var expected = FreeWKeyboardShortcutCatalog.All
                .Select(shortcut => (ToWpfKey(shortcut.Key), WpfKeyModifiersMapper.ToWpf(shortcut.Modifiers)))
                .ToArray();

            actual.Should().HaveCount(expected.Length);
            actual.Should().BeEquivalentTo(expected);
        });
    }

    [StaFact]
    public void CtrlKBindingRoutesToExistingDialogAndCancellationPreservesSelection()
    {
        // Modal dialog and focus tests own a fresh, shown shell rather than a shared state-test shell.
        var window = new MainWindow(new FreeWOptions(), messageService: new NoUiMessageService())
        {
            WindowState = WindowState.Normal,
            Left = -32000,
            Top = -32000,
            ShowInTaskbar = false,
            ShowActivated = false
        };
        try
        {
            window.Show();
            // Print Layout uses page editors and detaches the continuous model editor. This test
            // routes from the continuous editing surface, so attach it by selecting Draft first.
            window.SetViewModeForTests(FreeW.App.Presentation.DocumentView.DocumentViewMode.Draft);
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
            window.IsVisible.Should().BeTrue();
            var editor = window.BodyEditorForTests;
            var document = TextDocument.CreateEmpty();
            ((Paragraph)document.Blocks[0]).Runs.Add(new Run("selected text"));
            editor.LoadModel(document);
            editor.Focus();
            editor.SelectAll();
            Window.GetWindow(editor).Should().BeSameAs(window);
            editor.IsVisible.Should().BeTrue(
                $"Draft must expose its command target (editor Visibility={editor.Visibility}, " +
                $"workspace visible={window.WorkspaceScrollerForTests.IsVisible}, " +
                $"paged surface active={window.PrintLayoutPagesForTests is not null})");
            var selected = editor.Selection.Text;
            var before = editor.Model.PlainText;
            var binding = window.InputBindings.OfType<KeyBinding>()
                .Single(item => item.Key == Key.K && item.Modifiers == ModifierKeys.Control);
            var command = binding.Command.Should().BeOfType<RoutedUICommand>().Subject;
            string? dialogSeed = null;
            var inspect = window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
            {
                var dialog = window.OwnedWindows.OfType<HyperlinkDialog>().SingleOrDefault();
                if (dialog is null)
                    return;
                try
                {
                    var grid = ((StackPanel)dialog.Content).Children.OfType<Grid>().Single();
                    dialogSeed = grid.Children.OfType<TextBox>().Single(box => Grid.GetRow(box) == 0).Text;
                }
                finally
                {
                    dialog.Close();
                }
            }));
            try
            {
                command.CanExecute(null, editor).Should().BeTrue();
                command.Execute(null, editor);
                dialogSeed.Should().Be(selected);
                editor.Model.PlainText.Should().Be(before);
                editor.Selection.Text.Should().Be(selected);
            }
            finally
            {
                inspect.Abort();
            }
        }
        finally
        {
            window.Close();
        }
    }

    [StaFact]
    public void CurrentFieldCommandsResolveTheFocusedStoryEditor()
    {
        var bodyField = new ComplexField(" TITLE ");
        var storyField = new ComplexField(" SUBJECT ");
        var bodyEditor = BuildFieldEditor(bodyField, "body result");
        var storyEditor = BuildFieldEditor(storyField, "story result");

        var resolved = MainWindow.ResolveFieldCommandEditor(storyEditor, bodyEditor);

        MainWindow.ExecuteCurrentFieldCommand(FreeWKeyboardCommand.ToggleCurrentFieldCode, resolved);
        storyEditor.Model.Blocks.OfType<Paragraph>().Single().Runs.Single()
            .ComplexField!.ShowCode.Should().BeTrue();
        bodyEditor.Model.Blocks.OfType<Paragraph>().Single().Runs.Single()
            .ComplexField!.ShowCode.Should().BeFalse();

        MainWindow.ExecuteCurrentFieldCommand(FreeWKeyboardCommand.LockCurrentField, resolved);
        storyEditor.Model.Blocks.OfType<Paragraph>().Single().Runs.Single()
            .ComplexField!.IsLocked.Should().BeTrue();
        bodyEditor.Model.Blocks.OfType<Paragraph>().Single().Runs.Single()
            .ComplexField!.IsLocked.Should().BeFalse();

        MainWindow.ExecuteCurrentFieldCommand(FreeWKeyboardCommand.UnlockCurrentField, resolved);
        storyEditor.Model.Properties.Subject = "Current subject";
        bodyEditor.Model.Properties.Title = "Current title";
        MainWindow.ExecuteCurrentFieldCommand(FreeWKeyboardCommand.UpdateCurrentField, resolved);
        storyEditor.Model.Blocks.OfType<Paragraph>().Single().Runs.Single().Text
            .Should().Be("Current subject");
        bodyEditor.Model.Blocks.OfType<Paragraph>().Single().Runs.Single().Text
            .Should().Be("body result");

        MainWindow.ExecuteCurrentFieldCommand(FreeWKeyboardCommand.UnlinkCurrentField, resolved);
        storyEditor.Model.Blocks.OfType<Paragraph>().Single().Runs.Single()
            .ComplexField.Should().BeNull();
        bodyEditor.Model.Blocks.OfType<Paragraph>().Single().Runs.Single()
            .ComplexField.Should().NotBeNull();

        MainWindow.ResolveFieldCommandEditor(focusedElement: null, bodyEditor)
            .Should().BeSameAs(bodyEditor);

        MainWindow.ResolveFieldCommandEditor(
                focusedElement: null,
                bodyEditor,
                lastFocused: storyEditor,
                lastFocusedAvailable: true)
            .Should().BeSameAs(storyEditor, "ribbon focus should retain the last active story editor");
        MainWindow.ResolveFieldCommandEditor(
                focusedElement: null,
                bodyEditor,
                lastFocused: storyEditor,
                lastFocusedAvailable: false)
            .Should().BeSameAs(bodyEditor, "a hidden or disabled story editor must fall back to the body");
    }

    [StaFact]
    public void FindReplaceDialog_reuse_updates_open_mode_for_both_shortcuts()
    {
        var dialog = new FindReplaceDialog(null!, new FreeW.App.Host.Editing.DocumentView(), FindReplaceOpenMode.Find);
        try
        {
            dialog.Show();
            dialog.Activate();
            dialog.ActivateFor(FindReplaceOpenMode.Find);
            dialog.FocusedFieldForTest.Should().Be(FindReplaceOpenMode.Find);

            dialog.Show();
            dialog.Activate();
            dialog.ActivateFor(FindReplaceOpenMode.Replace);
            dialog.FocusedFieldForTest.Should().Be(FindReplaceOpenMode.Replace);

            dialog.Show();
            dialog.Activate();
            dialog.ActivateFor(FindReplaceOpenMode.Find);
            dialog.FocusedFieldForTest.Should().Be(FindReplaceOpenMode.Find);
            dialog.OpenModeForTest.Should().Be(FindReplaceOpenMode.Find);
        }
        finally
        {
            dialog.Close();
        }
    }

    [Fact]
    public void WpfPrintDocument_uses_the_shared_application_command_router()
    {
        var source = File.ReadAllText(
            Path.Combine(TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx"),
                "freew", "FreeW.App.Host", "MainWindow.cs"));

        source.Should().Contain("PrintDocument: Print");
        source.Should().Contain("_applicationCommands.Shortcuts");
        source.Should().Contain("_applicationCommands.Execute(command)");
        source.Should().NotContain("FreeWKeyboardShortcutCatalog.All");
    }

    [Fact]
    public void WpfPrintDocument_enables_and_applies_native_user_page_ranges()
    {
        var source = File.ReadAllText(
            Path.Combine(TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx"),
                "freew", "FreeW.App.Host", "MainWindow.cs"));

        source.Should().Contain("var plan = FreeWPrintRequestPlanner.Create(");
        source.Should().Contain("WpfPaginatorPrintWorkflow.Execute(");
        source.Should().Contain("new WpfPaginatorPageRangeOptions(");
        source.Should().Contain("FreeWPrintRequestPlanner.FromOneBasedRange(");
        source.Should().NotContain("new PrintDialog()");
    }

    private static Key ToWpfKey(FreeWKeyboardKey key) =>
        Enum.Parse<Key>(key.ToString());

    private sealed class NoUiMessageService : IUserMessageService
    {
        public void ShowError(string message, string title = "Error") { }
        public void ShowWarning(string message, string title = "Warning") { }
        public void ShowInfo(string message, string title = "Information") { }
        public bool AskYesNo(string message, string title = "Confirm") => false;
        public UserMessageResult ShowMessage(string message, string title, UserMessageButtons buttons, UserMessageIcon icon) =>
            UserMessageResult.No;
    }

    private static DocumentView BuildFieldEditor(ComplexField field, string cachedResult)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph
        {
            Runs =
            {
                new Run(cachedResult) { ComplexField = field }
            }
        });

        var editor = new DocumentView();
        editor.LoadModel(document);
        editor.CaretPosition = editor.Document.ContentStart.GetPositionAtOffset(2)
            ?? editor.Document.ContentStart;
        return editor;
    }

}
