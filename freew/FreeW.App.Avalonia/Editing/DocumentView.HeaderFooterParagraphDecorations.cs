using Avalonia;
using Avalonia.Media;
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

    private void DrawHeaderFooterParagraphDecorations(DrawingContext context) =>
        DrawStoryParagraphDecorations(context, HeaderFooterParagraphDecorationGroups());

    private IReadOnlyDictionary<int, IReadOnlyList<PdfDrawOp>> BuildHeaderFooterParagraphDecorationPdfOps(double pageHeightPt) =>
        BuildStoryParagraphDecorationPdfOps(HeaderFooterParagraphDecorationGroups(), pageHeightPt);
}
