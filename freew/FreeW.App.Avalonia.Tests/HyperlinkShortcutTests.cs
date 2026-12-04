using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon;
using FreeW.App.Avalonia;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class HyperlinkShortcutTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(RawInputModifiers.Control, false)]
    [InlineData(RawInputModifiers.Meta, false)]
    [InlineData(RawInputModifiers.Control, true)]
    [InlineData(RawInputModifiers.Meta, true)]
    public Task PrimaryChordOpensDialogOnlyForEditableTextWithoutChangingTheDocument(
        RawInputModifiers modifier, bool protectedDocument) => InWindow(window =>
    {
        window.Editor.InsertText("selected text");
        if (protectedDocument)
            window.Editor.SetProtection(ProtectionMode.ReadOnly);
        window.Editor.Focus().Should().BeTrue();
        Press(window, Key.A, PhysicalKey.A, modifier);
        window.Editor.SelectedText.Should().Be("selected text");
        var changes = 0;
        window.Editor.DocumentChanged += () => changes++;
        var canUndo = window.Editor.CanUndo;
        foreach (var id in new[] { "freew.hyperlink", "freew.insert-hyperlink" })
        {
            window.RibbonRegistryForTests!.TryGet(new RibbonCommandId(id), out var command).Should().BeTrue();
            command.Should().BeAssignableTo<IRibbonStatefulCommand>().Which.GetState().IsEnabled
                .Should().Be(!protectedDocument, "hyperlink authoring requires an editable text target");
        }

        Press(window, Key.K, PhysicalKey.K, modifier);

        if (protectedDocument)
        {
            window.OwnedWindows.Should().BeEmpty("read-only text cannot open a hyperlink authoring dialog");
            window.Editor.Document.PlainText.Should().Be("selected text");
            window.Editor.SelectedText.Should().Be("selected text");
            window.Editor.CanUndo.Should().Be(canUndo);
            changes.Should().Be(0);
            return;
        }

        var dialog = window.OwnedWindows.OfType<HyperlinkDialog>().Should().ContainSingle().Which;
        dialog.GetVisualDescendants().OfType<TextBox>()
            .Single(box => box.Parent is Grid && Grid.GetRow(box) == 0 && Grid.GetColumn(box) == 1)
            .Text.Should().Be("selected text");
        window.Editor.Document.PlainText.Should().Be("selected text");
        changes.Should().Be(0);
        dialog.Close();
        Dispatcher.UIThread.RunJobs();
        window.Editor.SelectedText.Should().Be("selected text");
        window.Editor.CanUndo.Should().Be(canUndo);
        changes.Should().Be(0, "cancelling the existing dialog must not edit the document");
    });

    [Theory]
    [InlineData(RawInputModifiers.Control, DocumentViewMode.PrintLayout)]
    [InlineData(RawInputModifiers.Meta, DocumentViewMode.PrintLayout)]
    [InlineData(RawInputModifiers.Control, DocumentViewMode.Draft)]
    [InlineData(RawInputModifiers.Meta, DocumentViewMode.Draft)]
    public Task PartialKeyboardSelectionIsTheHyperlinkSeedAndSurvivesCancel(
        RawInputModifiers modifier, DocumentViewMode mode) => InWindow(window =>
    {
        var editor = window.Editor;
        const string text = "This ordinary paragraph has more text beyond its four-character selection.";
        editor.InsertText(text);
        editor.ViewMode = mode;
        editor.CreateAutomationPeerForTests();
        editor.Focus().Should().BeTrue();
        // Start at the document edge even when the current font wraps this paragraph.
        Press(window, Key.Home, PhysicalKey.Home, modifier);
        for (var index = 0; index < 4; index++)
            Press(window, Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        editor.SelectedText.Should().Be("This");
        var documentChanges = 0;
        editor.DocumentChanged += () => documentChanges++;
        var canUndo = editor.CanUndo;

        Press(window, Key.K, PhysicalKey.K, modifier);

        var dialog = window.OwnedWindows.OfType<HyperlinkDialog>().Should().ContainSingle().Which;
        dialog.GetVisualDescendants().OfType<TextBox>()
            .Single(box => box.Parent is Grid && Grid.GetRow(box) == 0 && Grid.GetColumn(box) == 1)
            .Text.Should().Be("This", "the shortcut must preserve a partial selection rather than select the whole document");
        editor.SelectedText.Should().Be("This");
        dialog.Close();
        Dispatcher.UIThread.RunJobs();
        editor.SelectedText.Should().Be("This");
        editor.Document.PlainText.Should().Be(text);
        editor.CanUndo.Should().Be(canUndo);
        documentChanges.Should().Be(0);
    });

    [Theory]
    [InlineData(RawInputModifiers.Control | RawInputModifiers.Shift)]
    [InlineData(RawInputModifiers.Meta | RawInputModifiers.Shift)]
    [InlineData(RawInputModifiers.Control | RawInputModifiers.Alt)]
    [InlineData(RawInputModifiers.Meta | RawInputModifiers.Alt)]
    [InlineData(RawInputModifiers.Control | RawInputModifiers.Shift | RawInputModifiers.Alt)]
    [InlineData(RawInputModifiers.Meta | RawInputModifiers.Shift | RawInputModifiers.Alt)]
    [InlineData(RawInputModifiers.Control | RawInputModifiers.Meta)]
    public Task ModifiedVariantsDoNotInvokeHyperlink(RawInputModifiers modifiers) => InWindow(window =>
    {
        var command = new CountingCommand(true);
        window.RibbonRegistryForTests!.Register("freew.hyperlink", command);
        window.Editor.Focus();
        Press(window, Key.K, PhysicalKey.K, modifiers);
        command.Executions.Should().Be(0);
        window.OwnedWindows.Should().BeEmpty();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ShortcutUsesTheExistingCommandAndHonorsItsLiveEnabledState(bool enabled) => InWindow(window =>
    {
        var command = new CountingCommand(enabled);
        window.RibbonRegistryForTests!.Register("freew.hyperlink", command);
        window.Editor.Focus();
        Press(window, Key.K, PhysicalKey.K, RawInputModifiers.Meta);
        command.Executions.Should().Be(enabled ? 1 : 0);
        window.OwnedWindows.Should().BeEmpty("the registered command is the authoritative action");
    });

    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
            promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
            suppressStartupRecoveryOffer: true);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            action(window);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray())
                child.Close();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }, CancellationToken.None);

    private static void Press(Window window, Key key, PhysicalKey physical, RawInputModifiers modifiers)
    {
        window.KeyPress(key, modifiers, physical, null);
        window.KeyRelease(key, RawInputModifiers.None, physical, null);
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class CountingCommand(bool enabled) : IRibbonStatefulCommand
    {
        public int Executions { get; private set; }
        public RibbonCommandState GetState() => new(IsEnabled: enabled);
        public void Execute(RibbonCommandContext context) => Executions++;
    }
}
