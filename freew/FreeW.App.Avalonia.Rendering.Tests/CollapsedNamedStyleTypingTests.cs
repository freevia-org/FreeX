using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using Free.Shared.AppServices.Printing;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>
/// Explicit insertion contract: choosing a character style at an empty caret is transient;
/// the next real text-input gesture authors its run style link and any missing definition together.
/// The paired selection control types first and then applies the same public style operation.
/// </summary>
public sealed class CollapsedNamedStyleTypingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const string Typed = "STYLE";
    public static IEnumerable<object[]> Cases =>
        from note in new[] { false, true }
        from existing in new[] { false, true }
        from collapsed in new[] { false, true }
        select new object[] { note, existing, collapsed };

    [Theory]
    [MemberData(nameof(Cases))]
    public Task CharacterStyleLinkSurvivesActualTypingSaveAndCanonicalReplay(bool note, bool existing, bool collapsed) =>
        Session.Dispatch<bool>(async () =>
        {
            await using var fixture = new Fixture(); var window = fixture.CreateWindow();
            await fixture.Open(window, existing); var document = window.Editor.Document;
            var owner = Field<OpenDocumentFileSession>(window, "_documentSession").Editing;
            window.Editor.FindNext("BODY_BASE").Should().BeTrue();
            var editor = window.Editor;
            if (note)
            {
                var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
                pane.ShowAndSelect(true, 47); fixture.Layout();
                editor = pane.GetVisualDescendants().OfType<DocumentView>().Single();
                editor.Document.Should().NotBeSameAs(document, "the ordinary note renderer is a projection over its canonical note");
                editor.FindNext("NOTE_BASE").Should().BeTrue();
                window.Editor.SelectedText.Should().Be("BODY_BASE", "the stale body selection is a negative target contrast");
            }
            var target = Target(document, note); var originalText = target.PlainText;
            editor.Focus().Should().BeTrue(); fixture.Layout();
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
            editor.IsEditingLocked.Should().BeFalse(); editor.TrackChangesEnabled.Should().BeFalse();
            document.Styles.ContainsKey("Strong").Should().Be(existing);
            editor.Document.Styles.ContainsKey("Strong").Should().Be(existing, "a missing style must be absent in BOTH source and note projection");
            Send(editor, Key.End); editor.SelectedText.Should().BeEmpty();
            var initial = Snapshot(document); var body = BodySnapshot(document); var initialState = owner.GetCommittedState();
            Workflow(window).IsDirty.Should().BeFalse(); window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeFalse();
            var initialFonts = document.EmbeddedFonts.ToArray();
            if (!collapsed)
            {
                Type(editor, Typed); fixture.Layout();
                target.PlainText.Should().Be(originalText + Typed, "the selected-text control is created through actual routed TextInput");
                editor.FindNext(Typed).Should().BeTrue(); editor.SelectedText.Should().Be(Typed);
            }
            var beforeApply = Snapshot(document); var beforeState = owner.GetCommittedState();
            beforeState.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
            var catalogBeforeApply = document.Styles.ToDictionary(pair => pair.Key, pair => pair.Value);
            var runsBeforeApply = target.Runs.ToArray();
            var beforeDirty = Workflow(window).IsDirty; var beforeUndo = window.Editor.CanUndo; var beforeRedo = window.Editor.CanRedo;
            var caret = editor.AutomationSnapshot(); var selection = editor.SelectedText;
            var receipts = new List<DocumentCommittedTransition>(); using var observe = owner.ObserveCommittedTransitions(receipts.Add, _ => { });
            var intent = editor.CaptureNamedStyleTarget(); intent.Should().NotBeNull();
            editor.CanApplyNamedStyle(intent!, "Strong").Should().BeTrue();
            editor.ApplyNamedStyle(intent!, "Strong").Should().Be("Strong");
            fixture.Layout();
            if (collapsed)
            {
                Snapshot(document).Should().Be(beforeApply, "an empty-caret style choice must not write text, mark, or catalog");
                Target(document, note).Should().BeSameAs(target); target.Runs.Should().Equal(runsBeforeApply);
                document.Styles.Should().HaveCount(catalogBeforeApply.Count);
                foreach (var pair in catalogBeforeApply) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
                owner.GetCommittedState().Should().Be(beforeState); receipts.Should().BeEmpty();
                Workflow(window).IsDirty.Should().Be(beforeDirty); window.Editor.CanUndo.Should().Be(beforeUndo); window.Editor.CanRedo.Should().Be(beforeRedo);
                editor.AutomationSnapshot().Should().BeEquivalentTo(caret); editor.SelectedText.Should().Be(selection);
                document.Styles.ContainsKey("Strong").Should().Be(existing);
                Type(editor, Typed); fixture.Layout();
            }
            target.PlainText.Should().Be(originalText + Typed, "the real typed source text must exist before testing its style transport");
            AssertLink(document, target);
            target.StyleId.Should().Be("Original");
            receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit,
                "the actual source gesture must couple the run link and missing definition in one accepted history entry");
            Workflow(window).IsDirty.Should().BeTrue(); document.EmbeddedFonts.Should().Equal(initialFonts);
            if (note) { BodySnapshot(document).Should().Be(body); window.Editor.SelectedText.Should().Be("BODY_BASE"); }
            AssertPaint(editor, document, target);
            var accepted = Snapshot(document); var acceptedState = owner.GetCommittedState();
            window.Editor.Undo(); fixture.Layout(); Snapshot(document).Should().Be(beforeApply);
            owner.GetCommittedState().Identity.Should().Be(beforeState.Identity); Workflow(window).IsDirty.Should().Be(beforeDirty);
            window.Editor.Redo(); fixture.Layout(); Snapshot(document).Should().Be(accepted);
            owner.GetCommittedState().Identity.Should().Be(acceptedState.Identity); AssertLink(document, Target(document, note));
            var output = Path.Combine(fixture.DirectoryPath, "typed-style.docx");
            (await window.SaveCopyToPathAsync(output)).Should().BeTrue();
            Snapshot(document).Should().Be(accepted, "public Save Copy must not rewrite the authored style/catalog graph");
            var reopened = DocxReader.Read(output); AssertLink(reopened, Target(reopened, note));
            Target(reopened, note).PlainText.Should().Be(originalText + Typed);
            if (note) SavedBodyStructure(reopened).Should().Be(SavedBodyStructure(document));
            window.Editor.Undo(); fixture.Layout(); Snapshot(document).Should().Be(beforeApply);
            if (!collapsed) { window.Editor.Undo(); fixture.Layout(); Snapshot(document).Should().Be(initial); owner.GetCommittedState().Identity.Should().Be(initialState.Identity); }
            window.Editor.Redo(); if (!collapsed) window.Editor.Redo(); fixture.Layout(); Snapshot(document).Should().Be(accepted);
            return true;
        }, CancellationToken.None);

    private static void AssertLink(TextDocument document, Paragraph paragraph)
    {
        document.Styles.TryGetValue("Strong", out var style).Should().BeTrue("the typed rStyle must resolve in the canonical catalog");
        style!.Type.Should().Be(StyleType.Character);
        var start = paragraph.PlainText.IndexOf(Typed, StringComparison.Ordinal); start.Should().BeGreaterThanOrEqualTo(0);
        var offset = 0; var selected = new List<Run>();
        foreach (var run in paragraph.Runs)
        {
            if (run.Text.Length > 0 && offset < start + Typed.Length && offset + run.Text.Length > start) selected.Add(run);
            offset += run.Text.Length;
        }
        selected.Should().NotBeEmpty();
        foreach (var run in selected)
        {
            run.StyleId.Should().Be("Strong", "represented bold formatting cannot substitute for a live character-style link");
            DocumentRunFormattingResolver.Resolve(document, paragraph, run).Bold.Should().BeTrue();
        }
    }
    private static void AssertPaint(DocumentView editor, TextDocument document, Paragraph target)
    {
        var run = target.Runs.First(r => r.Text.Contains(Typed, StringComparison.Ordinal));
        var format = DocumentRunFormattingResolver.Resolve(document, target, run);
        var paint = BodyTableGlyphPdfSaveTests.Capture(editor.Render, Color.Parse(format.ColorHex ?? "#212121"));
        paint.Text.Should().Contain(Typed);
        var start = paint.Text.IndexOf(Typed, StringComparison.Ordinal); start.Should().BeGreaterThanOrEqualTo(0);
        var typed = new List<BodyTableGlyphPdfSaveTests.PaintedRun>(); var offset = 0; var covered = 0;
        foreach (var painted in paint.Runs)
        {
            var end = offset + painted.Text.Length;
            var overlap = Math.Max(0, Math.Min(end, start + Typed.Length) - Math.Max(offset, start));
            if (painted.Text.Length > 0 && overlap > 0) { typed.Add(painted); covered += overlap; }
            offset = end;
        }
        typed.Should().NotBeEmpty(); covered.Should().Be(Typed.Length, "every UTF16 unit of the painted STYLE interval needs font evidence");
        foreach (var painted in typed)
        {
            painted.Glyphs.Should().NotBeEmpty(); painted.Typeface.Weight.Should().Be(FontWeight.Bold);
            DocumentEmbeddedFontTests.Hash(painted.FontBytes).Should().Be(DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, true)));
        }
    }
    private static void Send(DocumentView editor, Key key)
    {
        var input = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key }; editor.RaiseEvent(input); input.Handled.Should().BeTrue();
    }
    private static void Type(DocumentView editor, string text)
    {
        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text }; editor.RaiseEvent(input); input.Handled.Should().BeTrue();
    }
    private static Paragraph Target(TextDocument document, bool note) => note ? document.Footnotes[47].Content[0] : (Paragraph)document.Blocks[0];
    private static string BodySnapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private static string SavedBodyStructure(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<Paragraph>()
        .Select(p => new { p.StyleId, Runs = p.Runs.Select(r => new { r.Text, r.StyleId, r.FootnoteId, r.EndnoteId }).ToArray() }).ToArray());
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new { Blocks = document.Blocks.Cast<object>().ToArray(), document.Footnotes,
        Styles = document.Styles.OrderBy(p => p.Key).ToArray(), document.DefaultRun, document.Header, document.Footer });
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static FileCommandWorkflow Workflow(MainWindow window) => Field<SisterAvaloniaFileCommandWorkflow>(window, "_fileWorkflow").Workflow;

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly TestTemporaryDirectory _directory = new("freew-collapsed-style-");
        private readonly FluentTheme _theme = new();
        private readonly List<FreeWAutosaveSession> _autosaves = [];
        private MainWindow? _window;
        public string DirectoryPath => _directory.Path;
        public Fixture() => global::Avalonia.Application.Current!.Styles.Add(_theme);
        public MainWindow CreateWindow()
        {
            var store = new AutosaveSnapshotStore(Path.Combine(DirectoryPath, "recovery"));
            Directory.CreateDirectory(Path.Combine(DirectoryPath, "recovery"));
            _window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                printService: new NoPrinterService(), suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(DirectoryPath, "recent.json")),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                createAutosaveSession: ports => { var session = new FreeWAutosaveSession(ports, store, "collapsed-style"); _autosaves.Add(session); return session; })
                { Width = 1920, Height = 1100 };
            _window.Show(); Layout(); return _window;
        }
        public async Task Open(MainWindow window, bool existing)
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Styles.Clear();
            document.DefaultRun = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#212121" }; document.UseWordApplicationDefaultRunFormatting = false;
            document.Styles["Original"] = new DocumentStyle { Id = "Original", Name = "Original", Run = document.DefaultRun };
            if (existing) document.Styles["Strong"] = new DocumentStyle { Id = "Strong", Name = "Strong", Type = StyleType.Character,
                Run = DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = 20, ColorHex = "#167A41" } };
            Paragraph Literal(string text) => new() { StyleId = "Original", Runs = { new Run(text, RunFormatting.Default with { FontFamily = "Carlito", FontSizePt = null, ColorHex = null }) } };
            document.Blocks.Add(Literal("BODY_BASE "));
            document.Blocks.Add(new Paragraph { Runs = { new Run("References "), Run.FootnoteReference(47) } });
            document.Styles["Marker"] = new DocumentStyle { Id = "Marker", Name = "Marker", Type = StyleType.Character,
                Run = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 7, ColorHex = "#666666", VerticalAlign = VerticalAlign.Superscript } };
            var note = Literal("NOTE_BASE "); note.Runs.Insert(0, new Run(string.Empty, document.Styles["Marker"].Run)
                { StyleId = "Marker", NoteReferenceMark = NoteReferenceMarkKind.Footnote });
            document.Footnotes[47] = new Footnote(47) { Content = { note } };
            document.Header = new HeaderFooter("Header sentinel"); document.Footer = new HeaderFooter("Footer sentinel");
            document.Properties.Title = "Synthetic collapsed style";
            var input = Path.Combine(DirectoryPath, "source.docx"); DocxSnapshotCodec.Write(document, input);
            var files = Field<FreeWDocumentFileWorkflow>(window, "_documentFileWorkflow");
            (await files.OpenPathAsync(input, suppressRecentFiles: true)).Succeeded.Should().BeTrue(); Layout();
        }
        public void Layout() { _window?.UpdateLayout(); Dispatcher.UIThread.RunJobs(); _window?.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }
        public async ValueTask DisposeAsync()
        {
            try
            {
                if (_window is { } window)
                {
                    foreach (var child in window.OwnedWindows.ToArray()) child.Close(); window.Close();
                    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                    while (window.IsVisible && DateTime.UtcNow < deadline) { Layout(); await Task.Delay(5); }
                    window.IsVisible.Should().BeFalse();
                }
            }
            finally { foreach (var session in _autosaves) session.Dispose(); global::Avalonia.Application.Current!.Styles.Remove(_theme); _directory.Dispose(); }
        }
    }
    private sealed class NoPrinterService : IPlatformPrintService
    {
        public bool IsSupported => false;
        public Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default) => Task.FromResult(new PrinterDiscoveryResult(PrinterDiscoveryStatus.NoPrinters, [], null));
        public Task<PrintSubmissionResult> SubmitAsync(string pdfPath, PrintSelection selection, CancellationToken cancellationToken = default) => throw new InvalidOperationException("No print operation in typing controls.");
    }
}
