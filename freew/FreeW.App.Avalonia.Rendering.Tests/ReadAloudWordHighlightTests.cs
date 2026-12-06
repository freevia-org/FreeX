using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Speech;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class ReadAloudWordHighlightTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task OneSpokenRangeMapsToDisjointOriginalRunsAroundHiddenAndDeletedText() => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var paragraph = new Paragraph("AB");
        var hidden = new Run("hidden", RunFormatting.Default with { Hidden = true }); paragraph.Runs.Add(hidden);
        var deleted = new Run("deleted") { Revision = RevisionKind.Deleted }; paragraph.Runs.Add(deleted);
        var field = new Run("cache") { FieldKind = RunFieldKind.PageNumber }; paragraph.Runs.Add(field);
        var reference = Run.FootnoteReference(1); paragraph.Runs.Add(reference); paragraph.Runs.Add(new Run("CD"));
        document.Blocks.Add(paragraph); document.Footnotes[1] = new Footnote(1, "NOTE"); document.FootnoteNumbering.StartAt = 23;
        window.Editor.LoadDocument(document); Pump(window); window.Editor.ApplyDisplayForReview(ReviewDisplayMode.NoMarkup);
        CaretAt(window.Editor, "AB"); window.Editor.TryCaptureReadAloudSource(out var capture).Should().BeTrue();
        capture.Scope.Segments.Single().Text.Should().Be("AB123CD");
        var mapped = window.Editor.MapReadAloudRange(capture, 0, new SpeechProgressRange(1, 5));
        mapped.Select(part => part.SourceRunIndex).Should().Equal(0, 3, 4, 5);
        mapped.Select(part => (part.DisplayStart, part.DisplayLength)).Should().Equal((1, 1), (15, 1), (16, 2), (18, 1));
        mapped.Should().OnlyContain(part => ReferenceEquals(part.Paragraph, paragraph));
        mapped.Select(part => part.SourceRun).Should().NotContain(hidden).And.NotContain(deleted);
        mapped[0].ModelRunStart.Should().Be(1); mapped[0].ModelRunLength.Should().Be(1);
        mapped[1].SourceRun.Should().BeSameAs(field); mapped[1].ModelRunStart.Should().BeNull();
        mapped[2].SourceRun.Should().BeSameAs(reference); mapped[2].ModelRunStart.Should().BeNull();
        field.Text.Should().Be("cache"); reference.Text.Should().Be("1");
    });

    [Fact]
    public Task PartialAtomicNumberMapsOnlyItsResolvedDisplayDigit() => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.FootnoteNumbering.StartAt = 23;
        var paragraph = new Paragraph("AB"); var reference = Run.FootnoteReference(1); paragraph.Runs.Add(reference); paragraph.Runs.Add(new Run("CD"));
        document.Blocks.Add(paragraph); document.Footnotes[1] = new Footnote(1, "NOTE");
        window.Editor.LoadDocument(document); Pump(window); CaretAt(window.Editor, "AB");
        window.Editor.TryCaptureReadAloudSource(out var capture).Should().BeTrue(); capture.Scope.Segments.Single().Text.Should().Be("AB23CD");
        var fragment = window.Editor.MapReadAloudRange(capture, 0, new SpeechProgressRange(3, 1)).Should().ContainSingle().Which;
        fragment.SourceRun.Should().BeSameAs(reference); fragment.DisplayStart.Should().Be(3); fragment.DisplayLength.Should().Be(1);
        fragment.ModelRunStart.Should().BeNull(); reference.Text.Should().Be("1");
    });

    [Fact]
    public Task ScalarAlignedUnicodeProgressIsExactAndSplitSurrogateRangesRefuse() => InWindow((window, engine) =>
    {
        Load(window, new Paragraph("A😀B")); window.Editor.Focus(); window.Editor.TryCaptureReadAloudSource(out var capture).Should().BeTrue();
        var fragment = window.Editor.MapReadAloudRange(capture, 0, new SpeechProgressRange(1, 2)).Should().ContainSingle().Which;
        fragment.DisplayStart.Should().Be(1); fragment.DisplayLength.Should().Be(2); fragment.ModelRunStart.Should().Be(1); fragment.ModelRunLength.Should().Be(2);
        window.Editor.MapReadAloudRange(capture, 0, new SpeechProgressRange(2, 1)).Should().BeEmpty();
        window.Editor.MapReadAloudRange(capture, 0, new SpeechProgressRange(-1, 2)).Should().BeEmpty();
        window.Editor.MapReadAloudRange(capture, 0, new SpeechProgressRange(3, 2)).Should().BeEmpty();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SharedParagraphInstancesRemainBoundToTheirPhysicalGridOccurrence(bool spannedNeighbor) => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); var shared = new Paragraph("SAME WORD");
        var table = Table.Create(1, 2); if (spannedNeighbor) { table.Rows[0].GridBefore = 1; table.Rows[0].Cells[0].GridSpan = 2; }
        foreach (var cell in table.Rows[0].Cells) { cell.Paragraphs.Clear(); cell.Paragraphs.Add(shared); }
        table.ColumnWidthsPt.Clear(); for (var index = 0; index < (spannedNeighbor ? 4 : 2); index++) table.ColumnWidthsPt.Add(80);
        document.Blocks.Add(table); window.Editor.LoadDocument(document); Pump(window); window.Editor.Focus();
        var column = spannedNeighbor ? 3 : 1; window.Editor.PlaceCaretInCell(0, 0, column, 0, 5);
        window.Editor.TryCaptureReadAloudSource(out var capture).Should().BeTrue(); capture.Scope.Segments[0].Text.Should().Be("WORD");
        var fragment = window.Editor.MapReadAloudRange(capture, 0, new SpeechProgressRange(0, 4)).Should().ContainSingle().Which;
        fragment.Paragraph.Should().BeSameAs(shared); fragment.RootBlock.Should().Be(0); fragment.Row.Should().Be(0);
        fragment.Column.Should().Be(column); fragment.DisplayStart.Should().Be(5); fragment.DisplayLength.Should().Be(4);
    });

    [Fact]
    public Task ProductionProgressPaintsTheWordWithoutMovingCaretSelectionFocusOrHistory() => InWindow((window, engine) =>
    {
        var paragraph = new Paragraph("FIRST SECOND"); Load(window, paragraph); CaretAt(window.Editor, "FIRST");
        var session = ProductionSession(window); session.Start().Should().BeTrue(); engine.Text.Should().Be("FIRST SECOND");
        var caret = window.Editor.AutomationSnapshot(); var stamp = window.Editor.CaptureClipboardSelectionStamp();
        var focused = window.FocusManager!.GetFocusedElement(); var runs = paragraph.Runs.ToArray(); var before = Frame(window.Editor);
        engine.Progress(new SpeechProgressRange(6, 6)); Dispatcher.UIThread.RunJobs();
        window.Editor.ReadAloudHighlightRectangles.Should().NotBeEmpty("the spoken word must have a visible transient cue");
        var after = Frame(window.Editor); before.SequenceEqual(after).Should().BeFalse("the normal Render path must actually paint progress");
        window.Editor.MatchesClipboardSelectionStamp(stamp).Should().BeTrue(); window.Editor.AutomationSnapshot().Should().BeEquivalentTo(caret);
        window.FocusManager.GetFocusedElement().Should().BeSameAs(focused); paragraph.Runs.Should().Equal(runs);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeFalse();
        session.Stop(); window.Editor.ReadAloudHighlightRectangles.Should().BeEmpty();
    });

    [Fact]
    public Task LateAndInvalidProgressNeverRepaintsARetiredSource() => InWindow((window, engine) =>
    {
        Load(window, new Paragraph("FIRST SECOND")); window.Editor.Focus(); var session = ProductionSession(window); session.Start().Should().BeTrue();
        var old = engine.ProgressCallback; engine.Progress(new SpeechProgressRange(0, 5));
        window.Editor.ReadAloudHighlightRectangles.Should().NotBeEmpty();
        Load(window, new Paragraph("REPLACEMENT")); old?.Invoke(new SpeechProgressRange(6, 6));
        window.Editor.ReadAloudHighlightRectangles.Should().BeEmpty();
        session.Start().Should().BeTrue(); engine.Progress(new SpeechProgressRange(99, 2));
        window.Editor.ReadAloudHighlightRectangles.Should().BeEmpty();
    });

    private static byte[] Frame(DocumentView editor)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(Math.Max(1, (int)editor.Bounds.Width), Math.Max(1, (int)editor.Bounds.Height)), new Vector(96, 96));
        bitmap.Render(editor); using var bytes = new MemoryStream(); bitmap.Save(bytes); return bytes.ToArray();
    }
    private static ReadAloudSession ProductionSession(MainWindow window) => (ReadAloudSession)typeof(MainWindow).GetMethod("EnsureReadAloudSession", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
    private static void CaretAt(DocumentView editor, string text) { editor.Focus().Should().BeTrue(); editor.FindNext(text).Should().BeTrue(); SendKey(editor, Key.Left); }
    private static void SendKey(DocumentView editor, Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers }; editor.RaiseEvent(args); args.Handled.Should().BeTrue();
    }
    private static void Load(MainWindow window, params Paragraph[] paragraphs)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Blocks.AddRange(paragraphs); window.Editor.LoadDocument(document); Pump(window); window.Editor.Focus();
    }
    private static void Pump(MainWindow window) { window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }
    private static Task InWindow(Action<MainWindow, ProgressEngine> action) => Session.Dispatch(() =>
    {
        var application = global::Avalonia.Application.Current!; var theme = new FluentTheme(); application.Styles.Add(theme); MainWindow? window = null;
        try
        {
            var engine = new ProgressEngine(); window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                printService: new NoPrinterService(), promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true,
                createReadAloudEngine: _ => engine) { Width = 1200, Height = 900 };
            window.Show(); Pump(window); action(window, engine);
        }
        finally
        {
            if (window is not null)
            {
                foreach (var owned in window.OwnedWindows.ToArray()) owned.Close(); var closed = false; window.Closed += (_, _) => closed = true; window.Close();
                var watch = System.Diagnostics.Stopwatch.StartNew(); while (!closed && watch.Elapsed < TimeSpan.FromSeconds(5)) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
                closed.Should().BeTrue();
            }
            application.Styles.Remove(theme).Should().BeTrue();
        }
    }, CancellationToken.None);
    private sealed class ProgressEngine : ISpeechProgressEngine
    {
        public string? Text { get; private set; } public Action<SpeechProgressRange>? ProgressCallback { get; private set; }
        public void SpeakAsync(string text, Action onCompleted) { Text = text; ProgressCallback = null; }
        public void SpeakAsync(string text, Action<SpeechProgressRange> onProgress, Action onCompleted) { Text = text; ProgressCallback = onProgress; }
        public void Progress(SpeechProgressRange range) => ProgressCallback?.Invoke(range);
        public void Stop() => ProgressCallback = null; public void Pause() { } public void Resume() { }
    }
    private sealed class NoPrinterService : IPlatformPrintService
    {
        public bool IsSupported => false;
        public Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default) => Task.FromResult(new PrinterDiscoveryResult(PrinterDiscoveryStatus.NoPrinters, [], null));
        public Task<PrintSubmissionResult> SubmitAsync(string pdfPath, PrintSelection selection, CancellationToken cancellationToken = default) => throw new InvalidOperationException("No print submission in highlight checks.");
    }
}
