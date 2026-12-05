using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedTableLayoutAndRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task ActualNativePaintAndPublicPdfKeepBeforeChildAfterOrderWithoutChangingTheSourceGraph(int depth) =>
        Session.Dispatch(() =>
        {
            var fixture = Create(depth);
            using var view = BodyTableGlyphPdfSaveTests.Layout(fixture.Document);
            var observed = BodyTableGlyphPdfSaveTests.Capture(view.Render);
            observed.Text.Should().Be(string.Concat(fixture.Flow.Select(paragraph => paragraph.PlainText)),
                "a nested table occupies its authored position between the parent's before and final paragraphs");
            foreach (var paragraph in fixture.Flow) _ = FirstNativeRun(observed, paragraph.PlainText);
            var font = DocumentEmbeddedFontTests.FontBytes(fixture.Document, bold: false).ToArray();
            observed.Runs.Should().OnlyContain(run => DocumentEmbeddedFontTests.Hash(run.FontBytes) == DocumentEmbeddedFontTests.Hash(font));
            var paired = Create(depth, alternateInk: true);
            using var pairedView = BodyTableGlyphPdfSaveTests.Layout(paired.Document);
            NativeGlyphPaintAttribution.AssertPlacement(view, pairedView, Pixels(view), font,
                BodyTableGlyphPdfSaveTests.TextColor, 1, "body-nested-" + depth, evidenceDirectory: null);
            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            using var pdf = PdfDocument.Open(output.ToArray()); pdf.NumberOfPages.Should().Be(1);
            var page = pdf.GetPage(1);
            string.Concat(page.Letters.Select(letter => letter.Value)).Should().Be(
                string.Concat(fixture.Flow.Select(paragraph => paragraph.PlainText)));
            var words = fixture.Flow.Select(paragraph => page.GetWords().Single(word => word.Text == paragraph.PlainText)).ToArray();
            for (var index = 1; index < words.Length; index++)
                words[index].Letters.Max(letter => letter.GlyphRectangle.Top).Should().BeLessThan(
                    words[index - 1].Letters.Min(letter => letter.GlyphRectangle.Bottom),
                    "the authored before/table/after blocks must have ordered, non-overlapping text ink");
            fixture.AssertGraph(fixture.OriginalTargetText);
            paired.AssertGraph(paired.OriginalTargetText);
        }, CancellationToken.None);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task FindSelectsTheActualNestedParagraphAndReplacementUsesOnlyItsOwnerHistory(int depth) =>
        Session.Dispatch(() =>
        {
            var fixture = Create(depth);
            using var view = BodyTableGlyphPdfSaveTests.Layout(fixture.Document);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            view.FindNext(fixture.OriginalTargetText).Should().BeTrue();
            view.SelectedText.Should().Be(fixture.OriginalTargetText);
            view.TryGetDisplaySelectionProjection(out var source, out var selection).Should().BeTrue();
            source.Should().BeSameAs(fixture.Target); selection.SelectedText.Should().Be(fixture.OriginalTargetText);
            view.CaretTableCell().Should().NotBeNull();
            view.CaretTableCell()!.Value.Table.Should().BeSameAs(fixture.TargetTable);
            view.InsertText("REPLACEMENT");
            fixture.AssertGraph("REPLACEMENT"); view.CanUndo.Should().BeTrue();
            view.Undo(); fixture.AssertGraph(fixture.OriginalTargetText);
            view.SelectedText.Should().Be(fixture.OriginalTargetText); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
            view.Redo(); fixture.AssertGraph("REPLACEMENT"); view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
        }, CancellationToken.None);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task PointerHitAndShiftSelectionKeepTheVisibleNestedParagraphAndOriginalOwner(int depth) =>
        Session.Dispatch(() =>
        {
            var fixture = Create(depth);
            using var view = BodyTableGlyphPdfSaveTests.Layout(fixture.Document);
            var window = new Window { Width = 816, Height = 1200, Content = view };
            try
            {
                window.Show(); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
                view.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
                view.IsEffectivelyVisible.Should().BeTrue(); view.IsFocused.Should().BeTrue();
                TopLevel.GetTopLevel(view).Should().BeSameAs(window);
                var paint = BodyTableGlyphPdfSaveTests.Capture(view.Render);
                var target = FirstNativeRun(paint, fixture.OriginalTargetText);
                target.Glyphs.Should().NotBeEmpty();
                var first = target.Glyphs[0]; first.GlyphAdvance.Should().BeGreaterThan(0);
                var point = new Point(target.Baseline.X + first.GlyphOffset.X + first.GlyphAdvance * .15,
                    target.Baseline.Y + first.GlyphOffset.Y - target.EmSizeDip * .5);
                var windowPoint = view.TranslatePoint(point, window); windowPoint.Should().NotBeNull();
                window.MouseDown(windowPoint!.Value, MouseButton.Left); window.MouseUp(windowPoint.Value, MouseButton.Left);
                Dispatcher.UIThread.RunJobs(); view.IsFocused.Should().BeTrue();
                view.SelectedText.Should().BeEmpty(); view.CaretTableCell().Should().NotBeNull();
                view.CaretTableCell()!.Value.Table.Should().BeSameAs(fixture.TargetTable);
                var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift };
                view.RaiseEvent(key); key.Handled.Should().BeTrue();
                view.SelectedText.Should().Be(fixture.OriginalTargetText[..1]);
                view.TryGetDisplaySelectionProjection(out var source, out var selection).Should().BeTrue();
                source.Should().BeSameAs(fixture.Target); selection.SelectedText.Should().Be(fixture.OriginalTargetText[..1]);
                view.InsertText("X"); fixture.AssertGraph("X" + fixture.OriginalTargetText[1..]);
                view.Undo(); fixture.AssertGraph(fixture.OriginalTargetText);
                view.SelectedText.Should().Be(fixture.OriginalTargetText[..1]); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
                view.Redo(); fixture.AssertGraph("X" + fixture.OriginalTargetText[1..]); view.CanRedo.Should().BeFalse();
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    private static BodyTableGlyphPdfSaveTests.PaintedRun FirstNativeRun(
        BodyTableGlyphPdfSaveTests.PaintSnapshot paint, string token)
    {
        var start = paint.Text.IndexOf(token, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the actual native glyph stream must contain the selected source token");
        paint.Text.IndexOf(token, start + token.Length, StringComparison.Ordinal).Should().Be(-1,
            "the fixture's selected source token has exactly one actual native occurrence");
        var cursor = 0;
        foreach (var run in paint.Runs)
        {
            if (start >= cursor && start < cursor + run.Text.Length)
            {
                (start - cursor).Should().Be(0, "this fixture token starts its own paragraph, with no list/reference prefix");
                run.Glyphs.Should().NotBeEmpty();
                return run;
            }
            cursor += run.Text.Length;
        }
        throw new InvalidOperationException("The native token has no owning glyph run.");
    }

    private sealed class Fixture(TextDocument document, Table outer, Table targetTable, Paragraph target,
        Paragraph[] flow, Table[] tables)
    {
        public TextDocument Document { get; } = document;
        public Table TargetTable { get; } = targetTable;
        public Paragraph Target { get; } = target;
        public Paragraph[] Flow { get; } = flow;
        public string OriginalTargetText { get; } = target.PlainText;
        private readonly ParagraphFormatting _format = target.Formatting;
        private readonly RunFormatting? _mark = target.MarkFormatting;
        private readonly BlockContentControl? _wrapper = target.BlockContentControl;
        private readonly RunFormatting _runFormat = target.Runs.Single().Formatting;
        private readonly TableRow[][] _rows = tables.Select(table => table.Rows.ToArray()).ToArray();
        private readonly TableCell[] _cells = tables.Select(table => table.Rows.Single().Cells.Single()).ToArray();
        private readonly Paragraph[][] _paragraphs = tables.Select(table => table.Rows.Single().Cells.Single().Paragraphs.ToArray()).ToArray();
        private readonly Table[][] _nested = tables.Select(table => table.Rows.Single().Cells.Single().NestedTables.ToArray()).ToArray();
        private readonly int[][] _offsets = tables.Select(table => table.Rows.Single().Cells.Single().NestedTableParagraphOffsets.ToArray()).ToArray();
        private readonly Dictionary<Paragraph, string> _decoys = flow.Where(paragraph => !ReferenceEquals(paragraph, target))
            .ToDictionary(paragraph => paragraph, paragraph => JsonSerializer.Serialize(paragraph));
        private readonly byte[] _font = DocumentEmbeddedFontTests.FontBytes(document, bold: false).ToArray();

        public void AssertGraph(string expectedTarget)
        {
            Target.PlainText.Should().Be(expectedTarget); Target.StyleId.Should().Be("NestedText");
            Target.Formatting.Should().BeSameAs(_format); Target.MarkFormatting.Should().BeSameAs(_mark);
            Target.BlockContentControl.Should().BeSameAs(_wrapper); Target.BookmarkNames.Should().Equal("nested_anchor");
            Target.Runs.Should().NotBeEmpty();
            Target.Runs.Should().OnlyContain(run => run.Formatting == _runFormat);
            Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(outer);
            for (var index = 0; index < tables.Length; index++)
            {
                tables[index].Rows.Should().Equal(_rows[index]);
                tables[index].Rows.Single().Cells.Should().ContainSingle().Which.Should().BeSameAs(_cells[index]);
                _cells[index].Paragraphs.Should().Equal(_paragraphs[index]);
                _cells[index].NestedTables.Should().Equal(_nested[index]);
                _cells[index].NestedTableParagraphOffsets.Should().Equal(_offsets[index]);
                _cells[index].Paragraphs.Should().NotBeEmpty("each cell has a genuine authored final paragraph");
                _cells[index].NestedTableParagraphOffsets.Should().OnlyContain(offset => offset < _cells[index].Paragraphs.Count);
            }
            foreach (var pair in _decoys) JsonSerializer.Serialize(pair.Key).Should().Be(pair.Value);
            DocumentEmbeddedFontTests.FontBytes(Document, bold: false).Should().Equal(_font);
        }
    }

    private static Fixture Create(int depth, bool alternateInk = false)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        document.Styles["NestedText"] = new DocumentStyle { Id = "NestedText", Name = "Nested text" };
        var ink = alternateInk ? NativeGlyphPaintAttribution.Alternate(BodyTableGlyphPdfSaveTests.TextColor)
            : BodyTableGlyphPdfSaveTests.TextColor;
        var format = DocumentEmbeddedFontTests.Formatting() with { ColorHex = $"#{ink.R:X2}{ink.G:X2}{ink.B:X2}" };
        Paragraph Authored(string value)
        {
            var paragraph = new Paragraph
            {
                Formatting = new() { SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
                    LineRule = LineSpacingRule.Exact, LineHeightPt = 18, LineSpacingIsSet = true },
                MarkFormatting = format
            };
            paragraph.Runs.Add(new Run(value, format)); return paragraph;
        }
        var outer = TableAt(360); var child = TableAt(240);
        var before = Authored("OUTERBEFORE"); var after = Authored("OUTERAFTER");
        var outerCell = outer.Rows[0].Cells[0]; outerCell.Paragraphs.Clear(); outerCell.Paragraphs.AddRange([before, after]);
        outerCell.NestedTables.Add(child); outerCell.NestedTableParagraphOffsets.Add(1);
        var targetTable = child; var flow = new List<Paragraph> { before }; var tables = new List<Table> { outer, child };
        var childCell = child.Rows[0].Cells[0]; childCell.Paragraphs.Clear();
        if (depth == 2)
        {
            var childBefore = Authored("CHILDBEFORE"); var childAfter = Authored("CHILDAFTER");
            var deep = TableAt(160); tables.Add(deep); targetTable = deep;
            childCell.Paragraphs.AddRange([childBefore, childAfter]); childCell.NestedTables.Add(deep); childCell.NestedTableParagraphOffsets.Add(1);
            flow.Add(childBefore);
        }
        var target = Authored(depth == 1 ? "CHILDTOKEN" : "DEEPTOKEN"); target.StyleId = "NestedText";
        target.BlockContentControl = new(BlockContentControlKind.Group, Tag: "nested-target", Alias: "Nested target");
        target.BookmarkNames.Add("nested_anchor");
        var targetCell = targetTable.Rows[0].Cells[0]; targetCell.Paragraphs.Clear(); targetCell.Paragraphs.Add(target);
        flow.Add(target);
        if (depth == 2) flow.Add(childCell.Paragraphs[1]);
        flow.Add(after); document.Blocks.Add(outer);
        var fixture = new Fixture(document, outer, targetTable, target, flow.ToArray(), tables.ToArray());
        fixture.AssertGraph(fixture.OriginalTargetText); return fixture;
    }

    private static Table TableAt(double width)
    {
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = width;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(width); table.DefaultCellMargins = new(4, 4, 4, 4);
        return table;
    }

    private static byte[] Pixels(DocumentView view)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(816, 1200), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext()) view.Render(context);
        using var output = new MemoryStream(); bitmap.Save(output); return output.ToArray();
    }
}
