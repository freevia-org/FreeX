using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedMultiParagraphSelectionTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RoutedSuffixToNextParagraphSelectionExposesAuthoredTextAndExactSourceRanges(bool nested) => InView(nested, false, (view, f) =>
    {
        var before = Snapshot(f.Document); SelectRange(view, f, false);
        view.SelectedText.Should().Be("LEFT\nRIGHT");
        var rich = view.GetSelectionRichSnapshot(); rich.Document.Should().BeSameAs(f.Document); rich.Ranges.Should().HaveCount(2);
        rich.Ranges[0].Paragraph.Should().BeSameAs(f.First); rich.Ranges[0].StartOffset.Should().Be(7);
        rich.Ranges[0].EndOffset.Should().Be(11); rich.Ranges[0].IncludesParagraphMark.Should().BeTrue();
        rich.Ranges[1].Paragraph.Should().BeSameAs(f.Last); rich.Ranges[1].StartOffset.Should().Be(0);
        rich.Ranges[1].EndOffset.Should().Be(5); rich.Ranges[1].IncludesParagraphMark.Should().BeFalse();
        Snapshot(f.Document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    });

    [Fact]
    public Task NativePaintHighlightsBothSelectedSourceSuffixesAndLeavesTheirNeighborsUnselected() => InView(true, false, (view, f) =>
    {
        SelectRange(view, f, false); var before = Snapshot(f.Document);
        var paint = BodyTableGlyphPdfSaveTests.Capture(view.Render);
        paint.Text.Should().Be("OUTERBEFOREbefore LEFTRIGHT afterOUTERAFTER");
        var drawing = new DrawingGroup(); using (var context = drawing.Open()) view.Render(context);
        var rectangles = SelectionRectangles(drawing, Matrix.Identity).ToArray();
        for (var index = 0; index < 4; index++) rectangles.Should().Contain(rect => rect.Contains(PaintedPoint(paint, "LEFT", index)));
        for (var index = 0; index < 5; index++) rectangles.Should().Contain(rect => rect.Contains(PaintedPoint(paint, "RIGHT", index)));
        rectangles.Should().NotContain(rect => rect.Contains(PaintedPoint(paint, "before ", 0)));
        rectangles.Should().NotContain(rect => rect.Contains(PaintedPoint(paint, " after", 1)));
        Snapshot(f.Document).Should().Be(before); view.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task BoldUsesBothCanonicalParagraphSlicesAndOneOwnedHistory() => InView(true, false, (view, f) =>
    {
        SelectRange(view, f, false); var before = Snapshot(f.Document); var outside = f.Outside(); view.ToggleBold();
        f.First.Runs.Should().ContainSingle(run => run.Text == "LEFT").Which.Formatting.Bold.Should().BeTrue();
        f.Last.Runs.Should().ContainSingle(run => run.Text == "RIGHT").Which.Formatting.Bold.Should().BeTrue();
        f.First.Runs.Should().ContainSingle(run => run.Text == "before ").Which.Formatting.Bold.Should().BeFalse();
        f.Last.Runs.Should().ContainSingle(run => run.Text == " after").Which.Formatting.Bold.Should().BeFalse();
        f.Outside().Should().Be(outside); AssertHistory(view, f.Document, before, Snapshot(f.Document));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ActualEnterOrPublicTypingReplacesTheContiguousCanonicalParagraphSelection(bool enter) => InView(true, false, (view, f) =>
    {
        SelectRange(view, f, false); var before = Snapshot(f.Document); var outside = f.Outside();
        var originalSources = JsonSerializer.Serialize(new[] { f.First, f.Last });
        if (enter) SendKey(view, Key.Enter); else view.InsertText("X");
        f.Cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal(enter ? new[] { "before ", " after" } : new[] { "before X after" });
        f.Outside().Should().Be(outside); JsonSerializer.Serialize(new[] { f.First, f.Last }).Should().Be(originalSources);
        var after = Snapshot(f.Document); AssertHistory(view, f.Document, before, after);
        view.Undo(); f.Cell.Paragraphs[0].Should().BeSameAs(f.First); f.Cell.Paragraphs[1].Should().BeSameAs(f.Last);
        view.Redo(); Snapshot(f.Document).Should().Be(after);
    });

    [Theory]
    [InlineData("enter")]
    [InlineData("literal")]
    [InlineData("bold")]
    public Task RetiredSelectionAnchorNeverRetargetsToItsSameTextForeignReplacement(string action) => InView(true, false, (view, f) =>
    {
        SelectRange(view, f, false); var foreign = P("before LEFT"); f.Cell.Paragraphs[0] = foreign; var before = Snapshot(f.Document);
        if (action == "enter") SendKey(view, Key.Enter); else if (action == "literal") view.InsertText("X"); else view.ToggleBold();
        Snapshot(f.Document).Should().Be(before); f.Cell.Paragraphs[0].Should().BeSameAs(foreign);
        f.First.PlainText.Should().Be("before LEFT"); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    });

    [Fact]
    public Task InterveningChildCannotBeClampedIntoAParentParagraphSplice() => InView(true, true, (view, f) =>
    {
        SelectRange(view, f, true); var before = Snapshot(f.Document); var originalChild = f.Cell.NestedTables[0];
        SendKey(view, Key.Enter); view.InsertText("X"); Snapshot(f.Document).Should().Be(before);
        f.Cell.NestedTables.Should().ContainSingle().Which.Should().BeSameAs(originalChild);
        f.Cell.NestedTableParagraphOffsets.Should().Equal(1); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    });

    private static void SelectRange(DocumentView view, Fixture f, bool child)
    {
        view.FindNext("LEFT").Should().BeTrue(); view.TryGetDisplaySelectionProjection(out var source, out _).Should().BeTrue(); source.Should().BeSameAs(f.First);
        SendKey(view, Key.Left); view.SelectedText.Should().BeEmpty();
        for (var index = 0; index < 4 + 1 + (child ? 5 + 1 : 0) + 5; index++) SendKey(view, Key.Right, KeyModifiers.Shift);
        view.CaretTableCell()!.Value.Table.Should().BeSameAs(f.Table);
    }
    private sealed record Fixture(TextDocument Document, Table Table, TableCell Cell, Paragraph First, Paragraph Last, Func<string> Outside);
    private static Task InView(bool nested, bool child, Action<DocumentView, Fixture> test) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); var first = P("before LEFT"); var last = P("RIGHT after");
        var table = TableOf(first, last); var cell = table.Rows[0].Cells[0];
        if (child) { cell.NestedTables.Add(TableOf(P("CHILD"))); cell.NestedTableParagraphOffsets.Add(1); }
        var root = table;
        if (nested) { root = TableOf(P("OUTERBEFORE"), P("OUTERAFTER")); root.Rows[0].Cells[0].NestedTables.Add(table); root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); }
        document.Blocks.Add(root);
        string Outside() => JsonSerializer.Serialize(new { outer = nested ? root.Rows[0].Cells[0].Paragraphs : new List<Paragraph>(), hints = root.Rows[0].Cells[0].NestedTableParagraphOffsets,
            children = cell.NestedTables });
        var fixture = new Fixture(document, table, cell, first, last, Outside); using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        var window = new Window { Width = 816, Height = 1200, WindowState = WindowState.Normal, ShowActivated = false, Content = view };
        try
        {
            window.Show(); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); Dispatcher.UIThread.RunJobs();
            view.IsVisible.Should().BeTrue(); view.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(view);
            test(view, fixture);
        }
        finally { window.Close(); }
    }, CancellationToken.None);
    private static void SendKey(DocumentView view, Key key, KeyModifiers modifiers = KeyModifiers.None)
    { var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers }; view.RaiseEvent(e); e.Handled.Should().BeTrue(); Dispatcher.UIThread.RunJobs(); }
    private static Paragraph P(string text)
    {
        var paragraph = new Paragraph { Formatting = new() { SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true } };
        paragraph.Runs.Add(new Run(text, DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" })); return paragraph;
    }
    private static Table TableOf(params Paragraph[] paragraphs)
    { var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table; }
    private static void AssertHistory(DocumentView view, TextDocument document, string before, string after)
    { view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse(); view.Undo(); Snapshot(document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); view.Redo(); Snapshot(document).Should().Be(after); view.CanRedo.Should().BeFalse(); }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private static Point PaintedPoint(BodyTableGlyphPdfSaveTests.PaintSnapshot paint, string token, int character)
    {
        var index = paint.Text.IndexOf(token, StringComparison.Ordinal); index.Should().BeGreaterThanOrEqualTo(0); index += character;
        var position = 0;
        foreach (var run in paint.Runs)
        {
            if (index < position + run.Text.Length)
            {
                run.Glyphs.Length.Should().Be(run.Text.Length); var local = index - position;
                return new(run.Baseline.X + run.Glyphs.Take(local).Sum(glyph => glyph.GlyphAdvance) + run.Glyphs[local].GlyphAdvance / 2,
                    run.Baseline.Y - run.EmSizeDip / 2);
            }
            position += run.Text.Length;
        }
        throw new InvalidOperationException("The selected source character was absent from the actual native glyph stream.");
    }
    private static IEnumerable<Rect> SelectionRectangles(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var item in group.Children)
            if (item is DrawingGroup nested) foreach (var rect in SelectionRectangles(nested, transform)) yield return rect;
            else if (item is GeometryDrawing { Brush: ISolidColorBrush brush, Geometry: { } geometry }
                && brush.Color == Color.FromArgb(0x55, 0x33, 0x99, 0xFF)) yield return geometry.Bounds.TransformToAABB(transform);
    }
}
