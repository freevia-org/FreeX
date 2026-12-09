using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.ContextMenus;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.QuickParts;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyBlockContextMenuTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task RightClickInsideTheOwnedTablePreservesRealCopyIncludingAnEmptyCell() => Session.Dispatch(() =>
    {
        foreach (var empty in new[] { false, true })
        {
            using var temporary = new TestTemporaryDirectory("freew-block-context-menu-");
            var application = global::Avalonia.Application.Current!; var theme = new FluentTheme(); application.Styles.Add(theme);
            var clipboard = new MemoryClipboard(); var autosaves = new List<FreeWAutosaveSession>();
            var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery"));
            MainWindow? window = null; ContextMenu? menu = null;
            try
            {
                window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                    platformClipboard: clipboard, promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                    suppressStartupRecoveryOffer: true, quickPartLibrary: QuickPartLibrary.LoadFromPath(null),
                    loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(temporary.Path, "recent.json")),
                    createAutosaveSession: ports =>
                    {
                        var autosave = new FreeWAutosaveSession(ports, store, "block-context-" + Guid.NewGuid().ToString("N"));
                        autosaves.Add(autosave); return autosave;
                    }) { Width = 1400, Height = 1000 };
                window.Show(); Pump();
                var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear(); var table = Table.Create(1, 1);
                table.ColumnWidthsPt.Add(180);
                if (!empty) table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("CELL"));
                source.Blocks.Add(table); var view = window.Editor; view.LoadDocument(source);
                window.UpdateLayout(); Pump(); view.Focus().Should().BeTrue(); Pump();
                view.SelectAll(); view.HasBodyBlockSelection.Should().BeTrue(); view.HasSelection.Should().BeTrue();
                view.SelectedText.Should().Be(empty ? string.Empty : "CELL");
                var selected = SelectionRectangles(view).Should().ContainSingle().Which;
                var point = view.TranslatePoint(selected.Center, window); point.Should().NotBeNull();
                window.MouseDown(point!.Value, MouseButton.Right); window.MouseUp(point.Value, MouseButton.Right); Pump();
                view.HasBodyBlockSelection.Should().BeTrue(); view.HasSelection.Should().BeTrue();
                menu = FocusedMenu(window); var copy = menu.Items.OfType<MenuItem>()
                    .Single(item => Equals(item.Tag, FreeWContextMenuPlanner.EditorCopy));
                copy.IsEnabled.Should().BeTrue("the real shell provider must recognize structural selection even with no plain text");
                copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(); menu.Close(); Pump();
                clipboard.WriteCalls.Should().Be(1); clipboard.Written.Should().NotBeNull();
                clipboard.Written!.Text.Should().Be(empty ? string.Empty : "CELL");
                var bytes = clipboard.Written.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat);
                bytes.Should().NotBeNullOrEmpty(); using var input = new MemoryStream(bytes!); var fresh = DocxReader.Read(input);
                fresh.Blocks.OfType<Table>().Should().ContainSingle().Which.Rows.Single().Cells.Single().PlainText
                    .Should().Be(empty ? string.Empty : "CELL");
                source.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
                view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();

                view.Focus().Should().BeTrue(); Pump();
                var outside = view.TranslatePoint(new Point(view.Bounds.Width - 2, selected.Center.Y), window);
                outside.Should().NotBeNull();
                window.MouseDown(outside!.Value, MouseButton.Right); window.MouseUp(outside.Value, MouseButton.Right); Pump();
                view.HasBodyBlockSelection.Should().BeFalse(); view.CaptureBodyBlockClipboardDocument().Should().BeNull();
                menu = FocusedMenu(window); menu.Close(); Pump();
                clipboard.WriteCalls.Should().Be(1); source.Blocks[0].Should().BeSameAs(table);
            }
            finally
            {
                menu?.Close();
                if (window is not null)
                {
                    foreach (var child in window.OwnedWindows.ToArray()) child.Close();
                    window.Close(); Pump();
                }
                foreach (var autosave in autosaves) autosave.Dispose();
                application.Styles.Remove(theme).Should().BeTrue();
            }
        }
    }, CancellationToken.None);

    private static ContextMenu FocusedMenu(MainWindow window)
    {
        var item = window.FocusManager!.GetFocusedElement().Should().BeOfType<MenuItem>().Which;
        var menu = item.GetLogicalAncestors().OfType<ContextMenu>().Single();
        menu.IsOpen.Should().BeTrue(); menu.IsVisible.Should().BeTrue(); return menu;
    }
    private static IReadOnlyList<Rect> SelectionRectangles(DocumentView view)
    {
        var group = new DrawingGroup(); using (var context = group.Open()) view.Render(context);
        var rectangles = new List<Rect>();
        void Walk(Drawing drawing, Matrix parent)
        {
            if (drawing is DrawingGroup nested)
            {
                var transform = (nested.Transform?.Value ?? Matrix.Identity) * parent;
                foreach (var child in nested.Children) Walk(child, transform);
            }
            else if (drawing is GeometryDrawing { Geometry: { } geometry, Brush: ISolidColorBrush brush }
                && brush.Color == Color.FromArgb(0x66, 0x33, 0x99, 0xFF))
                rectangles.Add(geometry.Bounds.TransformToAABB(parent));
        }
        Walk(group, Matrix.Identity); return rectangles;
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private sealed class MemoryClipboard : IPlatformClipboard
    {
        public int WriteCalls { get; private set; }
        public PlatformClipboardContent? Written { get; private set; }
        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(PlatformClipboardReadRequest request,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Empty());
        public ValueTask<PlatformClipboardWriteResult> WriteAsync(PlatformClipboardContent content, CancellationToken cancellationToken = default)
        { Written = content; WriteCalls++; return ValueTask.FromResult(PlatformClipboardWriteResult.Success()); }
        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Success());
    }
}
