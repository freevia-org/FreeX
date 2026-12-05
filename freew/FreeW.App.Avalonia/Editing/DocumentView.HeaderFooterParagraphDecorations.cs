using Avalonia;
using Avalonia.Media;
using Free.Shared.Drawing;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // The existing H/F item owns page/draft/footer transforms and cell clipping. Retain its identity,
    // not a second independently mutable copy of those coordinates.
    private sealed record HfParagraphDecoration(HfRenderItem Anchor, object Owner, Paragraph Source, int Ordinal,
        int PageIndex, ParagraphFormatting Formatting, double OffsetX, double OffsetY, double Width, double Height);
    private readonly List<HfParagraphDecoration> _headerFooterParagraphDecorations = [];

    private void CaptureHeaderFooterParagraphDecoration(object owner, Paragraph source, int ordinal,
        ParagraphFormatting formatting, int firstItem, double x, double y, double width, double height, int pageIndex)
    {
        if ((formatting.BorderDefinition is null && formatting.Shading is null)
            || firstItem >= _headerFooterItems.Count || height <= 0) return;
        var anchor = _headerFooterItems[firstItem];
        _headerFooterParagraphDecorations.Add(new(anchor, owner, source, ordinal, pageIndex, formatting,
            x - anchor.X - 2, y - anchor.Y, width + 4, height));
    }

    private IEnumerable<(ParagraphDecorationGroup Group, Rect Clip)> HeaderFooterParagraphDecorationGroups()
    {
        var fragments = _headerFooterParagraphDecorations.Select(item =>
        {
            var fragment = new ParagraphDecorationFragment(item.Owner, item.Source, item.Ordinal, item.PageIndex,
                0, 0, item.Anchor.X + item.OffsetX, item.Anchor.Y + item.OffsetY, item.Width, item.Height,
                item.Formatting, _doc.Page.MirrorMargins);
            var page = new Rect(_surfacePlan.RenderedPageLeftDip(item.PageIndex),
                _surfacePlan.PageTopDip(item.PageIndex), _pageWidth, _pageHeightPx);
            var clip = _headerFooterTableClips.TryGetValue(item.Anchor, out var cell) ? cell.Intersect(page) : page;
            return (Fragment: fragment, Clip: clip);
        }).ToArray();
        var clips = new Dictionary<ParagraphDecorationFragment, Rect>(ReferenceEqualityComparer.Instance);
        foreach (var item in fragments) clips.Add(item.Fragment, item.Clip);
        foreach (var group in ParagraphDecorationVisualPlanner.BuildGroups(fragments.Select(item => item.Fragment).ToArray(), PxPerPoint))
        {
            var clip = clips[group.Fragments[0]];
            foreach (var fragment in group.Fragments.Skip(1)) clip = clip.Intersect(clips[fragment]);
            if (clip.Width > 0 && clip.Height > 0) yield return (group, clip);
        }
    }

    private void DrawHeaderFooterParagraphDecorations(DrawingContext context)
    {
        foreach (var (group, bounds) in HeaderFooterParagraphDecorationGroups())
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

    private IReadOnlyDictionary<int, IReadOnlyList<PdfDrawOp>> BuildHeaderFooterParagraphDecorationPdfOps(double pageHeightPt)
    {
        var pages = new Dictionary<int, List<PdfDrawOp>>();
        foreach (var (group, clip) in HeaderFooterParagraphDecorationGroups())
        {
            var page = group.Fragments[0].PageIndex;
            var operations = new List<PdfDrawOp>();
            foreach (var item in group.Fragments)
            {
                if (item.Formatting.Shading is not { IsNil: false } shading) continue;
                var rect = HeaderFooterPdfBounds(new Rect(item.X, item.Y, item.Width, item.Height), page, pageHeightPt);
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
            var bounds = HeaderFooterPdfBounds(clip, page, pageHeightPt);
            if (!pages.TryGetValue(page, out var output)) pages[page] = output = [];
            output.Add(new PdfClipGroup(bounds.X, bounds.Y, bounds.Width, bounds.Height, operations));
        }
        return pages.ToDictionary(item => item.Key, item => (IReadOnlyList<PdfDrawOp>)item.Value);
    }
}
