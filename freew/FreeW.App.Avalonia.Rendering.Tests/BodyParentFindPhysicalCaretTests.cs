using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyParentFindPhysicalCaretTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public Task ParentFindEndpointPaintMatchesThePublicPointerEndpointDespiteChildAddressAliases(int paragraphIndex) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var format = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" };
            Paragraph P(string text)
            {
                var paragraph = new Paragraph { MarkFormatting = format, Formatting = new()
                    { LineRule = LineSpacingRule.Exact, LineHeightPt = 22, LineSpacingIsSet = true,
                        SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true } };
                paragraph.Runs.Add(new Run(text, format)); return paragraph;
            }
            var parents = new[] { P("PARENTZERO"), P("PARENTONE") };
            var child = CellTable(P("CHILDZERO"), P("CHILDONE")); var root = CellTable(parents);
            root.Rows[0].Cells[0].NestedTables.Add(child); root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
            document.Blocks.Add(root); var source = parents[paragraphIndex]; var before = Snapshot(document);
            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            var window = new Window { Width = 816, Height = 1200, Content = view };
            try
            {
                window.Show(); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
                view.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
                var paint = BodyTableGlyphPdfSaveTests.Capture(view.Render);
                var start = paint.Text.IndexOf(source.PlainText, StringComparison.Ordinal);
                start.Should().BeGreaterThanOrEqualTo(0);
                paint.Text.IndexOf(source.PlainText, start + source.PlainText.Length, StringComparison.Ordinal).Should().Be(-1);
                var tokenEnd = start + source.PlainText.Length;
                BodyTableGlyphPdfSaveTests.PaintedRun? endpointRun = null; var cursor = 0; var localEnd = 0;
                foreach (var item in paint.Runs)
                {
                    if (tokenEnd > cursor && tokenEnd <= cursor + item.Text.Length)
                    { endpointRun = item; localEnd = tokenEnd - cursor; break; }
                    cursor += item.Text.Length;
                }
                endpointRun.Should().NotBeNull(); var run = endpointRun!;
                run.Glyphs.Length.Should().Be(run.Text.Length, "the fixture uses unligated ASCII and the pointer oracle uses actual painted glyph advances");
                // Native draws may split a paragraph into several glyph runs. Locate the final
                // painted character in the concatenated stream, without assuming draw boundaries.
                // The expected endpoint then comes from a public pointer hit, independently of
                // Find's table-address/glyph-offset helpers.
                var x = run.Baseline.X + run.Glyphs.Take(localEnd).Sum(glyph => glyph.GlyphAdvance);
                var point = view.TranslatePoint(new Point(x - .1, run.Baseline.Y - run.EmSizeDip * .5), window);
                point.Should().NotBeNull();
                window.MouseDown(point!.Value, MouseButton.Left); window.MouseUp(point.Value, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                var pointerCaret = PaintedCaret(view.Render);
                var left = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left, KeyModifiers = KeyModifiers.Shift };
                view.RaiseEvent(left); left.Handled.Should().BeTrue();
                view.TryGetDisplaySelectionProjection(out var selected, out _).Should().BeTrue(); selected.Should().BeSameAs(source);
                view.SelectedText.Should().Be(source.PlainText[^1..]);
                view.FindNext(source.PlainText).Should().BeTrue();
                view.TryGetDisplaySelectionProjection(out selected, out _).Should().BeTrue(); selected.Should().BeSameAs(source);
                view.SelectedText.Should().Be(source.PlainText); view.CaretTableCell()!.Value.Table.Should().BeSameAs(root);
                var right = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right };
                view.RaiseEvent(right); right.Handled.Should().BeTrue(); view.SelectedText.Should().BeEmpty();
                var findCaret = PaintedCaret(view.Render);
                findCaret.X.Should().BeApproximately(pointerCaret.X, .01); findCaret.Y.Should().BeApproximately(pointerCaret.Y, .01);
                findCaret.Width.Should().BeApproximately(pointerCaret.Width, .01); findCaret.Height.Should().BeApproximately(pointerCaret.Height, .01);
                Snapshot(document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    private static Rect PaintedCaret(Action<DrawingContext> render)
    {
        var drawing = new DrawingGroup(); using (var context = drawing.Open()) render(context);
        var carets = Rectangles(drawing, Matrix.Identity).Where(rect => rect.Width >= 1 && rect.Width <= 2 && rect.Height >= 10).ToArray();
        carets.Should().ContainSingle(); return carets[0];
        static IEnumerable<Rect> Rectangles(DrawingGroup group, Matrix parent)
        {
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            foreach (var child in group.Children)
                if (child is DrawingGroup nested)
                    foreach (var rect in Rectangles(nested, transform)) yield return rect;
                else if (child is GeometryDrawing { Brush: ISolidColorBrush brush, Geometry: { } geometry } && brush.Color == Colors.Black)
                    yield return geometry.Bounds.TransformToAABB(transform);
        }
    }
    private static Table CellTable(params Paragraph[] paragraphs)
    {
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360);
        var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
