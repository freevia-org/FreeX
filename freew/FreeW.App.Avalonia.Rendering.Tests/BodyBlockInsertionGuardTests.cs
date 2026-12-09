using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.ContextMenus;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.QuickParts;
using FreeW.App.Presentation.Shell;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyBlockInsertionGuardTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PublicAndRegisteredBlockInsertionCannotBorrowTheCaretBetweenSelectedTables(bool blankPage) => InShell(window =>
    {
        var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear();
        var first = Table.Create(1, 1); first.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("FIRST"));
        var second = Table.Create(1, 1); second.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("SECOND"));
        source.Blocks.AddRange([first, second]); using var owner = new OpenDocumentEditingSession(source);
        var view = window.Editor; view.AttachDocument(owner); window.UpdateLayout(); Pump(); view.Focus().Should().BeTrue();
        view.SelectAll(); view.HasBodyBlockSelection.Should().BeTrue(); view.SelectedText.Should().Be("FIRST\nSECOND");
        view.IsDocumentEditingLocked.Should().BeFalse(); view.IsEditingLocked.Should().BeTrue();
        view.CaptureBodyBlockClipboardDocument().Should().NotBeNull();
        var initial = owner.GetCommittedState();
        var registry = (IRibbonCommandRegistry)typeof(MainWindow).GetField("_ribbonRegistry", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        registry.TryGet(blankPage ? "freew.blank-page" : "freew.page-break", out var command).Should().BeTrue();
        command!.Execute(RibbonCommandContext.Empty); Pump();
        source.Blocks.Should().Equal(first, second); owner.GetCommittedState().Should().Be(initial);
        if (blankPage) view.InsertBlankPage(); else view.InsertPageBreak();
        source.Blocks.Should().Equal(first, second); owner.GetCommittedState().Should().Be(initial);
        first.Rows[0].Cells[0].PlainText.Should().Be("FIRST"); second.Rows[0].Cells[0].PlainText.Should().Be("SECOND");
        view.HasBodyBlockSelection.Should().BeTrue(); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    });

    [Fact]
    public Task DormantBodyBlockSelectionDoesNotBecomeASeparateNoteEditorsProtectionPolicy() => InShell(window =>
    {
        var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear(); var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("BODY"));
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(7)); source.Blocks.Add(table);
        var paragraph = new Paragraph(); paragraph.Runs.Add(new Run(string.Empty) { NoteReferenceMark = NoteReferenceMarkKind.Footnote });
        paragraph.Runs.Add(new Run("NOTE_TOKEN tail")); source.Footnotes.Add(7, new Footnote(7) { Content = { paragraph } });
        var primary = window.Editor; primary.LoadDocument(source); window.UpdateLayout(); Pump(); primary.Focus().Should().BeTrue();
        primary.SelectAll(); primary.HasBodyBlockSelection.Should().BeTrue(); primary.IsEditingLocked.Should().BeTrue();
        primary.IsDocumentEditingLocked.Should().BeFalse();
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        pane.ShowAndSelect(true, 7); window.UpdateLayout(); Pump();
        var note = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        note.FindNext("NOTE_TOKEN").Should().BeTrue(); note.SelectedText.Should().Be("NOTE_TOKEN"); note.Focus().Should().BeTrue(); Pump();
        primary.HasBodyBlockSelection.Should().BeTrue(); primary.IsDocumentEditingLocked.Should().BeFalse();
        note.IsEditingLocked.Should().BeFalse(); note.IsDocumentEditingLocked.Should().BeFalse();
        window.KeyPress(Key.F10, RawInputModifiers.Shift, PhysicalKey.F10, null);
        window.KeyRelease(Key.F10, RawInputModifiers.None, PhysicalKey.F10, null); Pump();
        var focused = window.FocusManager!.GetFocusedElement().Should().BeOfType<MenuItem>().Which;
        var menu = focused.GetLogicalAncestors().OfType<ContextMenu>().Single();
        try
        {
            menu.IsOpen.Should().BeTrue(); var paste = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, FreeWContextMenuPlanner.EditorPaste));
            paste.IsEnabled.Should().BeTrue(); paste.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump();
        }
        finally { menu.Close(); Pump(); }
        paragraph.PlainText.Should().Be("PASTED tail"); note.CanUndo.Should().BeTrue();
        source.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
        table.Rows[0].Cells[0].PlainText.Should().Be("BODY7");
        note.Undo(); paragraph.PlainText.Should().Be("NOTE_TOKEN tail"); note.CanRedo.Should().BeTrue();
        source.Blocks[0].Should().BeSameAs(table);
    });

    private static Task InShell(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        using var temporary = new TestTemporaryDirectory("freew-structural-insertion-guard-");
        var application = global::Avalonia.Application.Current!; var theme = new FluentTheme(); application.Styles.Add(theme);
        var autosaves = new List<FreeWAutosaveSession>(); var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery"));
        MainWindow? window = null;
        try
        {
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                platformClipboard: new MemoryClipboard(), promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true, quickPartLibrary: QuickPartLibrary.LoadFromPath(null),
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(temporary.Path, "recent.json")),
                createAutosaveSession: ports =>
                {
                    var autosave = new FreeWAutosaveSession(ports, store, "structural-guard-" + Guid.NewGuid().ToString("N"));
                    autosaves.Add(autosave); return autosave;
                }) { Width = 1400, Height = 1000 };
            window.Show(); Pump(); window.UpdateLayout(); Pump(); action(window);
        }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) child.Close();
                window.Close(); Pump();
            }
            foreach (var autosave in autosaves) autosave.Dispose();
            application.Styles.Remove(theme).Should().BeTrue();
        }
    }, CancellationToken.None);
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private sealed class MemoryClipboard : IPlatformClipboard
    {
        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(PlatformClipboardReadRequest request,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Success(new(Text: "PASTED")));
        public ValueTask<PlatformClipboardWriteResult> WriteAsync(PlatformClipboardContent content, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Success());
        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Success());
    }
}
