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

    [Fact]
    public Task AtomicReferenceProgressPaintsOnlyTheReportedDisplayDigitWithoutEditingItsCache() => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.FootnoteNumbering.StartAt = 23;
        var paragraph = new Paragraph("AB"); var reference = Run.FootnoteReference(1); paragraph.Runs.Add(reference); paragraph.Runs.Add(new Run("CD"));
        document.Blocks.Add(paragraph); document.Footnotes[1] = new Footnote(1, "NOTE");
        window.Editor.LoadDocument(document); Pump(window); CaretAt(window.Editor, "AB");
        var session = ProductionSession(window); session.Start().Should().BeTrue(); engine.Text.Should().Be("AB23CD");
        var stamp = window.Editor.CaptureClipboardSelectionStamp();
        engine.Progress(new SpeechProgressRange(2, 2));
        var whole = window.Editor.ReadAloudHighlightRectangles; whole.Should().NotBeEmpty();
        var left = whole.Min(rectangle => rectangle.Left); var right = whole.Max(rectangle => rectangle.Right);
        engine.Progress(new SpeechProgressRange(3, 1));
        var lastDigit = window.Editor.ReadAloudHighlightRectangles; lastDigit.Should().NotBeEmpty();
        lastDigit.Min(rectangle => rectangle.Left).Should().BeGreaterThan(left + 1);
        lastDigit.Max(rectangle => rectangle.Right).Should().BeApproximately(right, 0.1);
        window.Editor.MatchesClipboardSelectionStamp(stamp).Should().BeTrue(); reference.Text.Should().Be("1");
        window.Editor.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task SegmentAndSettingsReplacementClearThePreviousWordUntilNewProgressArrives() => InWindow((window, engine) =>
    {
        Load(window, new Paragraph("FIRST SECOND"), new Paragraph("THIRD FOURTH"));
        var session = ProductionSession(window); session.Start().Should().BeTrue(); engine.Progress(new SpeechProgressRange(6, 6));
        window.Editor.ReadAloudHighlightRectangles.Should().NotBeEmpty();
        session.MoveNext(); engine.Text.Should().Be("THIRD FOURTH"); window.Editor.ReadAloudHighlightRectangles.Should().BeEmpty();
        engine.Progress(new SpeechProgressRange(0, 5)); window.Editor.ReadAloudHighlightRectangles.Should().NotBeEmpty();
        session.ApplySettingsAndContinue(new ReadAloudSettings(Rate: 2)).Should().BeTrue();
        window.Editor.ReadAloudHighlightRectangles.Should().BeEmpty();
        engine.Progress(new SpeechProgressRange(6, 6)); window.Editor.ReadAloudHighlightRectangles.Should().NotBeEmpty();
        session.Stop(); window.Editor.ReadAloudHighlightRectangles.Should().BeEmpty();
    });

    [Theory]
    [InlineData("body")]
    [InlineData("body-shaped")]
    [InlineData("cell")]
    [InlineData("cell-shaped")]
    [InlineData("nested")]
    [InlineData("note")]
    [InlineData("note-cell")]
    [InlineData("note-nested")]
    [InlineData("split")]
    public Task HighlightUsesTheAdmittedOccurrenceAcrossAllSupportedLiveEditors(string surface) => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var shaped = surface.EndsWith("shaped", StringComparison.Ordinal); var paragraph = new Paragraph(shaped ? "SKIP FIRST😀 SECOND" : "SKIP FIRST SECOND");
        var inNote = surface.StartsWith("note", StringComparison.Ordinal); var inCell = surface.Contains("cell", StringComparison.Ordinal) || surface.Contains("nested", StringComparison.Ordinal);
        var nested = surface.Contains("nested", StringComparison.Ordinal);
        Block root = paragraph;
        if (inCell)
        {
            var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph); root = table;
            if (nested)
            {
                var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.Add(new Paragraph("PARENT_BEFORE")); cell.Paragraphs.Add(new Paragraph("PARENT_AFTER"));
                cell.NestedTables.Add(table); cell.NestedTableParagraphOffsets.Add(1); root = outer;
            }
        }
        if (inNote)
        {
            var body = new Paragraph("BODY DECOY"); body.Runs.Add(Run.FootnoteReference(1)); document.Blocks.Add(body); document.MarkedAsFinal = true;
            if (inCell) document.Footnotes[1] = Footnote.FromOrderedBlocks(1, [root]); else document.Footnotes[1] = new Footnote(1) { Content = { paragraph } };
        }
        else document.Blocks.Add(root);
        window.Editor.LoadDocument(document); Pump(window); var editor = window.Editor;
        if (inNote)
        {
            var pane = Field<NotesPane>(window, "_notesPane"); pane.ShowAndSelect(true, 1); Pump(window); editor = pane.CurrentEditor!;
        }
        else if (surface == "split") { window.ToggleSplit(); Pump(window); editor = Field<DocumentView>(window, "_splitEditor"); }
        CaretAt(editor, "FIRST"); var session = ProductionSession(window); session.Start().Should().BeTrue();
        var stamp = editor.CaptureClipboardSelectionStamp(); var before = Frame(editor);
        if (!ReferenceEquals(editor, window.Editor)) window.Editor.Focus(); else window.Focus();
        var focused = window.FocusManager!.GetFocusedElement(); engine.Progress(new SpeechProgressRange(shaped ? 8 : 6, 6)); Dispatcher.UIThread.RunJobs();
        editor.ReadAloudHighlightRectangles.Should().NotBeEmpty(surface + " must paint from the retained canonical source");
        if (!ReferenceEquals(editor, window.Editor)) window.Editor.ReadAloudHighlightRectangles.Should().BeEmpty();
        Frame(editor).SequenceEqual(before).Should().BeFalse(); editor.MatchesClipboardSelectionStamp(stamp).Should().BeTrue();
        window.FocusManager.GetFocusedElement().Should().BeSameAs(focused); editor.CanUndo.Should().BeFalse();
        paragraph.PlainText.Should().Be(shaped ? "SKIP FIRST😀 SECOND" : "SKIP FIRST SECOND");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PaintedSharedParagraphNeverHighlightsTheOtherPhysicalCell(bool spannedNeighbor) => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); var shared = new Paragraph("SAME WORD");
        var table = Table.Create(1, 2); if (spannedNeighbor) { table.Rows[0].GridBefore = 1; table.Rows[0].Cells[0].GridSpan = 2; }
        foreach (var cell in table.Rows[0].Cells) { cell.Paragraphs.Clear(); cell.Paragraphs.Add(shared); }
        // Establish the physical four-column grid used by the normal table renderer. The
        // first row still has omitted leading grid1 and a two-column neighboring cell.
        if (spannedNeighbor) table.Rows.Add(Table.Create(1, 4).Rows[0]);
        table.ColumnWidthsPt.Clear(); for (var index = 0; index < (spannedNeighbor ? 4 : 2); index++) table.ColumnWidthsPt.Add(80);
        document.Blocks.Add(table); window.Editor.LoadDocument(document); Pump(window); window.Editor.Focus();
        window.Editor.PlaceCaretInCell(0, 0, spannedNeighbor ? 1 : 0, 0, 5);
        var session = ProductionSession(window); session.Start().Should().BeTrue(); engine.Progress(new SpeechProgressRange(0, 4));
        var firstRectangles = window.Editor.ReadAloudHighlightRectangles; firstRectangles.Should().NotBeEmpty();
        var first = firstRectangles.Min(rectangle => rectangle.Left);
        session.Stop();
        window.Editor.PlaceCaretInCell(0, 0, spannedNeighbor ? 3 : 1, 0, 5);
        session.Start().Should().BeTrue(); engine.Progress(new SpeechProgressRange(0, 4));
        var rectangles = window.Editor.ReadAloudHighlightRectangles;
        rectangles.Should().NotBeEmpty().And.OnlyContain(rectangle => rectangle.Left > first + 20,
            "source-reference equality must not paint the first cell's distinct physical occurrence");
        window.Editor.CellCaretInfo!.Value.Col.Should().Be(spannedNeighbor ? 3 : 1);
        shared.PlainText.Should().Be("SAME WORD");
    });

    [Fact]
    public Task ReentrantSameTextDifferentOwnerCannotReinterpretAnOldProgressPayload() => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("FIRST SECOND"));
        document.Footnotes[1] = new Footnote(1, "FIRST SECOND"); window.Editor.LoadDocument(document); Pump(window); window.Editor.Focus();
        var session = ProductionSession(window); DocumentView? note = null; var switched = false;
        // Subscribe before the source capture installs its own progress observer.
        session.SegmentProgress += _ =>
        {
            if (switched) return; switched = true;
            var pane = Field<NotesPane>(window, "_notesPane"); pane.ShowAndSelect(true, 1); Pump(window); note = pane.CurrentEditor!; note.Focus();
            session.Start().Should().BeTrue();
        };
        session.Start().Should().BeTrue(); engine.Progress(new SpeechProgressRange(6, 6));
        switched.Should().BeTrue(); note.Should().NotBeNull();
        window.Editor.ReadAloudHighlightRectangles.Should().BeEmpty(); note!.ReadAloudHighlightRectangles.Should().BeEmpty();
        engine.Progress(new SpeechProgressRange(0, 5)); note.ReadAloudHighlightRectangles.Should().NotBeEmpty();
        window.Editor.ReadAloudHighlightRectangles.Should().BeEmpty();
    });

    [Fact]
    public Task LongDocumentGuardAndProgressCostIsRecordedWithoutWeakeningDirectMutationChecks() => InWindow((window, engine) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        for (var index = 0; index < 600; index++) document.Blocks.Add(new Paragraph("FIRST SECOND short phrase for retained source validation."));
        window.Editor.LoadDocument(document); Pump(window); window.Editor.Focus(); var session = ProductionSession(window); session.Start().Should().BeTrue();
        window.Editor.TryCaptureReadAloudSource(out var capture).Should().BeTrue();
        var guard = System.Diagnostics.Stopwatch.StartNew(); for (var index = 0; index < 20; index++) capture.Scope.IsCurrent.Should().BeTrue(); guard.Stop();
        var progress = System.Diagnostics.Stopwatch.StartNew(); for (var index = 0; index < 20; index++) engine.Progress(new SpeechProgressRange(6, 6)); progress.Stop();
        var geometry = System.Diagnostics.Stopwatch.StartNew(); for (var index = 0; index < 20; index++) window.Editor.ReadAloudHighlightRectangles.Should().NotBeEmpty(); geometry.Stop();
        // A direct unnotified mutation still invalidates the complete admitted source; no epoch-only cache may hide it.
        ((Paragraph)document.Blocks[^1]).Runs[0] = new Run("FIRST SECOND short phrase for retained source validation.");
        capture.Scope.IsCurrent.Should().BeFalse(); engine.Progress(new SpeechProgressRange(0, 5)); window.Editor.ReadAloudHighlightRectangles.Should().BeEmpty();
        if (Environment.GetEnvironmentVariable("FREEX_SPEECH_HIGHLIGHT_EVIDENCE_DIRECTORY") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "long-document-cost.json"), System.Text.Json.JsonSerializer.Serialize(new
            { paragraphs = 600, iterations = 20, guardTotalMilliseconds = guard.Elapsed.TotalMilliseconds,
                progressTotalMilliseconds = progress.Elapsed.TotalMilliseconds, geometryTotalMilliseconds = geometry.Elapsed.TotalMilliseconds }));
        }
    });

    private static T Field<T>(MainWindow window, string name) => (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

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
