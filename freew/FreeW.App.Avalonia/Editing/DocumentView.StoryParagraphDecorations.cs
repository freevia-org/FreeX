using Avalonia;
using Avalonia.Media;
using Free.Shared.Drawing;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private Rect StoryParagraphDecorationPdfBounds(Rect bounds, int page, double pageHeightPt) => new(
        (bounds.X - _surfacePlan.RenderedPageLeftDip(page)) / PxPerPoint,
        pageHeightPt - (bounds.Bottom - _surfacePlan.PageTopDip(page)) / PxPerPoint,
        bounds.Width / PxPerPoint, bounds.Height / PxPerPoint);

    private void DrawStoryParagraphDecorations(DrawingContext context, IEnumerable<(ParagraphDecorationGroup Group, Rect Clip)> groups)
    {
        foreach (var (group, bounds) in groups)
        {
            using var clip = context.PushClip(bounds);
            foreach (var item in group.Fragments)
            {
                if (item.Formatting.Shading is not { IsNil: false } shading) continue;
                var rect = new Rect(item.X, item.Y, item.Width, item.Height);
                if (shading.PatternToken is null or "clear")
                {
                    if (shading.Background?.ColorHex is { } fill) context.FillRectangle(BrushFor(fill), rect);
                }
                else if (shading.PatternToken == "solid")
                    context.FillRectangle(BrushFor(ParagraphPatternForeground(shading)), rect);
                else
                    context.FillRectangle(BuildAvaloniaPatternBrush(ShapeFill.Patterned(shading.PatternToken,
                        ParagraphPatternForeground(shading), ParagraphPatternBackground(shading)),
                        WordShadingPatternFillPlanner.Plan(shading.PatternToken)), rect);
            }
            foreach (var paint in ParagraphDecorationVisualPlanner.BuildStrokePlans(group, PxPerPoint))
            {
                var edge = paint.Edge;
                DashStyle? dash = edge.IsDashed ? new DashStyle([4, 3], 0) : edge.IsDotted ? new DashStyle([1, 2], 0) : null;
                var pen = new Pen(BrushFor(edge.ColorHex), edge.WidthDip, dash);
                foreach (var line in paint.Segments)
                    context.DrawLine(pen, new Point(line.X1Dip, line.Y1Dip), new Point(line.X2Dip, line.Y2Dip));
            }
        }
    }

    private IReadOnlyDictionary<int, IReadOnlyList<PdfDrawOp>> BuildStoryParagraphDecorationPdfOps(
        IEnumerable<(ParagraphDecorationGroup Group, Rect Clip)> groups, double pageHeightPt)
    {
        var pages = new Dictionary<int, List<PdfDrawOp>>();
        foreach (var (group, clip) in groups)
        {
            var page = group.Fragments[0].PageIndex;
            var operations = new List<PdfDrawOp>();
            foreach (var item in group.Fragments)
            {
                if (item.Formatting.Shading is not { IsNil: false } shading) continue;
                var rect = StoryParagraphDecorationPdfBounds(new Rect(item.X, item.Y, item.Width, item.Height), page, pageHeightPt);
                if (shading.PatternToken is null or "clear")
                {
                    if (shading.Background?.ColorHex is { } fill)
                        operations.Add(new PdfFillRect(rect.X, rect.Y, rect.Width, rect.Height, ParseColor(fill)));
                }
                else if (shading.PatternToken == "solid")
                    operations.Add(new PdfFillRect(rect.X, rect.Y, rect.Width, rect.Height, ParseColor(ParagraphPatternForeground(shading))));
                else operations.Add(new PdfFillRectPattern(rect.X, rect.Y, rect.Width, rect.Height,
                    new PdfPatternFill(PdfPatternKind.Dot, ParseColor(ParagraphPatternForeground(shading)),
                        ParseColor(ParagraphPatternBackground(shading)), 1 / PxPerPoint) { WordPatternToken = shading.PatternToken }));
            }
            foreach (var paint in ParagraphDecorationVisualPlanner.BuildStrokePlans(group, PxPerPoint))
            {
                var edge = paint.Edge;
                if (!edge.IsVisible) continue;
                PdfPathPoint Point(double x, double y) => new(
                    (x - _surfacePlan.RenderedPageLeftDip(page)) / PxPerPoint,
                    pageHeightPt - (y - _surfacePlan.PageTopDip(page)) / PxPerPoint);
                var contours = paint.Segments.Select(line => new PdfPathContour(Point(line.X1Dip, line.Y1Dip),
                    [PdfPathSegment.LineTo(Point(line.X2Dip, line.Y2Dip))], false)).ToArray();
                var width = edge.WidthDip / PxPerPoint;
                var dash = edge.IsDashed ? new PdfDashPattern([4 * width, 3 * width])
                    : edge.IsDotted ? new PdfDashPattern([width, 2 * width]) : null;
                operations.Add(new PdfPath(contours, null, ParseColor(edge.ColorHex), width, dash));
            }
            var bounds = StoryParagraphDecorationPdfBounds(clip, page, pageHeightPt);
            if (!pages.TryGetValue(page, out var output)) pages[page] = output = [];
            output.Add(new PdfClipGroup(bounds.X, bounds.Y, bounds.Width, bounds.Height, operations));
        }
        return pages.ToDictionary(item => item.Key, item => (IReadOnlyList<PdfDrawOp>)item.Value);
    }
}
