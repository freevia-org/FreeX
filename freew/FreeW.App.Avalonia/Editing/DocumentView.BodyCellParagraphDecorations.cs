using Avalonia;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Table surfaces already follow body pagination, note reservation, and view projection. Their
    // stable index is the anchor for this layout lifetime, including separately painted header repeats.
    private sealed record BodyCellParagraphDecoration(int SurfaceIndex, TableCell Owner, Paragraph Source,
        int Ordinal, ParagraphFormatting Formatting, double OffsetX, double OffsetY, double Width, double Height);
    private readonly List<BodyCellParagraphDecoration> _bodyCellParagraphDecorations = [];

    private void CaptureBodyCellParagraphDecoration(int surfaceIndex, TableCell cell, int paragraphIndex,
        double x, double y, double width, double height, double followingSpaceDip)
    {
        if (paragraphIndex >= cell.Paragraphs.Count || height <= 0) return;
        var source = cell.Paragraphs[paragraphIndex];
        // The table's pPr/compatibility spacing resolver owns the actual following advance.
        // Carry it only in this detached paint projection; never reauthor the source paragraph.
        var formatting = ResolveParagraphFmt(source) with { SpaceAfterPt = followingSpaceDip / PxPerPoint };
        if (formatting.BorderDefinition is null && formatting.Shading is null) return;
        var surface = _rects[surfaceIndex].Rect;
        _bodyCellParagraphDecorations.Add(new(surfaceIndex, cell, source, paragraphIndex, formatting,
            x - surface.X - 2, y - surface.Y, width + 4, height));
    }

    private IEnumerable<(ParagraphDecorationGroup Group, Rect Clip)> BodyCellParagraphDecorationGroups()
    {
        var fragments = new List<ParagraphDecorationFragment>();
        var clips = new Dictionary<ParagraphDecorationFragment, Rect>(ReferenceEqualityComparer.Instance);
        foreach (var item in _bodyCellParagraphDecorations)
        {
            var surface = _rects[item.SurfaceIndex].Rect;
            var y = surface.Y + item.OffsetY;
            var page = PageIndexFromPageSpaceY(y + .01);
            if (page < 0) continue;
            var fragment = new ParagraphDecorationFragment(item.Owner, item.Source, item.Ordinal, page,
                ColumnIndexFor(surface.X), item.SurfaceIndex, surface.X + item.OffsetX, y, item.Width, item.Height,
                item.Formatting, _doc.Page.MirrorMargins);
            var pageBounds = new Rect(_surfacePlan.RenderedPageLeftDip(page), _surfacePlan.PageTopDip(page), _pageWidth, _pageHeightPx);
            fragments.Add(fragment); clips.Add(fragment, surface.Intersect(pageBounds));
        }
        foreach (var group in ParagraphDecorationVisualPlanner.BuildGroups(fragments, PxPerPoint))
        {
            var clip = clips[group.Fragments[0]];
            foreach (var fragment in group.Fragments.Skip(1)) clip = clip.Intersect(clips[fragment]);
            if (clip.Width > 0 && clip.Height > 0) yield return (group, clip);
        }
    }

    private void DrawBodyCellParagraphDecorations(DrawingContext context) =>
        DrawStoryParagraphDecorations(context, BodyCellParagraphDecorationGroups());

    private IReadOnlyDictionary<int, IReadOnlyList<PdfDrawOp>> BuildBodyCellParagraphDecorationPdfOps(double pageHeightPt) =>
        BuildStoryParagraphDecorationPdfOps(BodyCellParagraphDecorationGroups(), pageHeightPt);
}
