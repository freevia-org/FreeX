using Avalonia;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task MarkedSpanUnderlineAndVirtualCaretAreVisibleAndRetireOnCancel(bool wrapped) => Run(() =>
    {
        var draft = new string('M', wrapped ? 24 : 8);
        var expected = AuthoredDecorationReference(draft, wrapped);
        expected.CanonicalDrawing.Strokes.Should().BeEmpty("the same literal text is not marked text");
        if (wrapped) expected.Spans.Length.Should().BeGreaterThan(1, "the independent literal control must really wrap");
        else expected.Spans.Should().ContainSingle();

        using var fixture = new Fixture(configure: document => DecorationPage(document, wrapped));
        var client = Client(fixture.View); var originalCaret = client.CursorRectangle;
        var originalPaint = Capture(fixture.View); var originalDrawing = CaptureDecorationDrawing(fixture.View);
        originalDrawing.Strokes.Should().BeEmpty();
        client.SetPreeditText(draft); Layout(fixture.View);
        AssertPaint(fixture.View, expected.Paint); AssertRectangle(client.CursorRectangle, expected.Caret);
        var marked = CaptureDecorationDrawing(fixture.View);
        AssertMarkedSpanCoverage(marked.Strokes, expected.Spans);
        marked.BlackFills.Should().Contain(rect => SameDecorationRect(rect, expected.Caret),
            "the visible composition must paint its actual virtual caret, independent of the normal blink phase");
        SameDecorationRect(expected.Caret, originalCaret).Should().BeFalse("the draft must actually move the caret");
        fixture.View.SelectedText.Should().Be("target"); fixture.AssertUntouched();

        client.SetPreeditText(null); Layout(fixture.View);
        AssertPaint(fixture.View, originalPaint); AssertRectangle(client.CursorRectangle, originalCaret);
        var canceled = CaptureDecorationDrawing(fixture.View);
        canceled.Strokes.Should().BeEmpty("cancel removes marked-span strokes, including all wrapped lines");
        canceled.BlackFills.Should().NotContain(rect => SameDecorationRect(rect, expected.Caret),
            "the previous virtual caret must disappear; the normal canonical caret may blink independently");
        fixture.View.SelectedText.Should().Be("target"); fixture.AssertUntouched();
    });

    private sealed record MarkedSpan(double Left, double Right, double Baseline, double LineBottom);
    private sealed record DecorationExpectation(Paint.PaintSnapshot Paint, Rect Caret, MarkedSpan[] Spans,
        DecorationDrawing CanonicalDrawing);
    private sealed record MarkedStroke(Point Start, Point End, double Thickness);
    private sealed record DecorationDrawing(MarkedStroke[] Strokes, Rect[] BlackFills);

    private static void DecorationPage(TextDocument document, bool wrapped)
    {
        if (wrapped) document.Page.MarginRightPt = 420;
    }

    private static DecorationExpectation AuthoredDecorationReference(string draft, bool wrapped)
    {
        var text = "LEFT" + draft + "RIGHT";
        using var literal = new Fixture(text, draft, document => DecorationPage(document, wrapped));
        var paint = Capture(literal.View); paint.Text.Should().Be(text);
        var glyphs = Paint.PhysicalGlyphs(paint);
        glyphs.Length.Should().Be(text.Length, "these ASCII fixture characters must have an unambiguous one-glyph source map");
        var client = Client(literal.View);
        var selected = glyphs.Select((glyph, index) => (Glyph: glyph, Index: index))
            .Where(item => item.Index >= 4 && item.Index < 4 + draft.Length).ToArray();
        var spans = new List<MarkedSpan>();
        foreach (var line in selected.GroupBy(item => item.Glyph.YDip))
        {
            var items = line.ToArray();
            // Read a real source caret inside this independently authored line. This supplies
            // the line box without consulting the production marked-text bounds algorithm.
            var interior = items[items.Length / 2].Index;
            client.Selection = new TextSelection(interior, interior); Layout(literal.View);
            var caret = client.CursorRectangle;
            caret.Top.Should().BeLessThan(line.Key); caret.Bottom.Should().BeGreaterThan(line.Key);
            spans.Add(new(items.Min(item => item.Glyph.XDip),
                items.Max(item => item.Glyph.XDip + item.Glyph.AdvanceDip), line.Key, caret.Bottom));
        }
        client.Selection = new TextSelection(4 + draft.Length, 4 + draft.Length); Layout(literal.View);
        return new(paint, client.CursorRectangle, spans.ToArray(), CaptureDecorationDrawing(literal.View));
    }

    private static void AssertMarkedSpanCoverage(MarkedStroke[] strokes, MarkedSpan[] spans)
    {
        strokes.Should().NotBeEmpty("actual black strokes must mark the visible draft, not just its glyphs");
        foreach (var stroke in strokes)
        {
            stroke.Thickness.Should().BeGreaterThan(0);
            stroke.Start.Y.Should().BeApproximately(stroke.End.Y, .001);
            stroke.End.X.Should().BeGreaterThan(stroke.Start.X);
            spans.Count(span => StrokeBelongsToSpan(stroke, span)).Should().Be(1,
                "every visible underline must belong to the independently measured draft, never LEFT or RIGHT");
        }
        foreach (var span in spans)
        {
            var pieces = strokes.Where(stroke => StrokeBelongsToSpan(stroke, span)).OrderBy(stroke => stroke.Start.X).ToArray();
            pieces.Should().NotBeEmpty();
            pieces[0].Start.X.Should().BeApproximately(span.Left, .001);
            var covered = span.Left;
            foreach (var piece in pieces)
            {
                piece.Start.X.Should().BeLessThanOrEqualTo(covered + .001, "the marked span must have no unexplained geometric gap");
                covered = Math.Max(covered, piece.End.X);
            }
            covered.Should().BeApproximately(span.Right, .001);
        }
    }

    private static bool StrokeBelongsToSpan(MarkedStroke stroke, MarkedSpan span) =>
        stroke.Start.X >= span.Left - .001 && stroke.End.X <= span.Right + .001
        && stroke.Start.Y >= span.Baseline && stroke.Start.Y <= span.LineBottom;

    // Observe the public drawing tree after Render has closed it. No private projection, glyph
    // cache or underline helper is consulted; positive-area rectangle clips remain effective.
    private static DecorationDrawing CaptureDecorationDrawing(DocumentView view)
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open()) view.Render(context);
        var strokes = new List<MarkedStroke>(); var fills = new List<Rect>();
        Visit(drawing, Matrix.Identity, null);
        return new(strokes.ToArray(), fills.ToArray());

        void Visit(Drawing node, Matrix parent, Rect? clip)
        {
            if (node is DrawingGroup group)
            {
                if (group.Opacity <= 0) return;
                group.OpacityMask.Should().BeNull("this literal fixture must have an observable unmasked drawing");
                var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
                transform.M11.Should().Be(1); transform.M22.Should().Be(1);
                transform.M12.Should().Be(0); transform.M21.Should().Be(0);
                if (group.ClipGeometry is { } geometry)
                {
                    geometry.Should().BeOfType<RectangleGeometry>("the recorder must not approximate an unknown clip by its bounds");
                    var bounds = geometry.Bounds.TransformToAABB(transform);
                    clip = clip is { } previous ? previous.Intersect(bounds) : bounds;
                    if (clip.Value.Width <= 0 || clip.Value.Height <= 0) return;
                }
                foreach (var child in group.Children) Visit(child, transform, clip);
                return;
            }
            if (node is not GeometryDrawing shape) return;
            if (shape.Geometry is LineGeometry line && shape.Pen is { Thickness: > 0 } pen
                && pen.Brush is ISolidColorBrush { Color: var strokeColor, Opacity: > 0 } && strokeColor == Colors.Black)
            {
                var start = line.StartPoint.Transform(parent); var end = line.EndPoint.Transform(parent);
                if (Math.Abs(start.Y - end.Y) > .001) return; // Normal vertical carets are not underlines.
                if (start.X > end.X) (start, end) = (end, start);
                if (clip is { } bounds)
                {
                    if (start.Y < bounds.Top || start.Y > bounds.Bottom) return;
                    start = new(Math.Max(start.X, bounds.Left), start.Y);
                    end = new(Math.Min(end.X, bounds.Right), end.Y);
                }
                if (end.X > start.X) strokes.Add(new(start, end, pen.Thickness));
            }
            if (shape.Geometry is RectangleGeometry rectangle
                && shape.Brush is ISolidColorBrush { Color: var fillColor, Opacity: > 0 } && fillColor == Colors.Black)
            {
                var bounds = rectangle.Rect.TransformToAABB(parent);
                if (clip is { } visible) bounds = bounds.Intersect(visible);
                if (bounds.Width > 0 && bounds.Height > 0) fills.Add(bounds);
            }
        }
    }

    private static bool SameDecorationRect(Rect left, Rect right) =>
        Math.Abs(left.X - right.X) < .001 && Math.Abs(left.Y - right.Y) < .001
        && Math.Abs(left.Width - right.Width) < .001 && Math.Abs(left.Height - right.Height) < .001;
}
