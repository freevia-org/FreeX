using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Export actual physical HF occurrences, not BODY indices or a first-reference lookup. The
    // same local shape/group plan supplies text geometry; native page/table clipping remains outer.
    private IEnumerable<(int PageIndex, IReadOnlyList<PdfDrawOp> Operations)> BuildHeaderFooterShapePdfOps(
        bool behindText, double pageHeightPt)
    {
        foreach (var item in _headerFooterShapePaint.Where(item => item.BehindText == behindText).OrderBy(item => item.ZOrder))
        {
            EnsureCurrent();
            var anchor = item.Anchor;
            var page = anchor.PageIndex;
            var rect = item.Shape?.Rect ?? item.Group!.Rect;
            var placement = anchor.Group?.Placement ?? anchor.Shape?.Placement;
            var snapshot = new DocumentFloatingObjectSnapshot(
                anchor.Group is null ? DocumentFloatingObjectKind.Shape : DocumentFloatingObjectKind.Group,
                -1, -1, ToPlannerRect(rect), item.BehindText, item.ZOrder,
                placement?.Wrapping ?? ImageWrapping.Inline,
                anchor.Group?.RotationAngle ?? anchor.Shape!.RotationAngle,
                anchor.Group?.FlipH ?? anchor.Shape!.FlipH,
                anchor.Group?.FlipV ?? anchor.Shape!.FlipV,
                placement?.WrapTextSide ?? FloatingWrapTextSide.BothSides);
            var pageTop = _surfacePlan.PageTopDip(page);
            var operations = anchor.Group is { } group
                ? BuildPdfGroupOps(group, snapshot, pageTop, pageHeightPt)
                : BuildPdfShapeOps(anchor.Shape!, snapshot, rect, pageTop, pageHeightPt);
            var clip = HeaderFooterPdfBounds(item.Clip, page, pageHeightPt);
            EnsureCurrent();
            yield return (page, new PdfDrawOp[]
                { new PdfClipGroup(clip.X, clip.Y, clip.Width, clip.Height, operations) });

            void EnsureCurrent()
            {
                if (!ReferenceEquals(item.Anchor.Paragraph.Runs.ElementAtOrDefault(item.Anchor.RunIndex), item.Anchor.Run)
                    || !ReferenceEquals(item.Anchor.Run.Shape, item.Anchor.Shape)
                    || !ReferenceEquals(item.Anchor.Run.DrawingGroup, item.Anchor.Group)
                    || !item.Instances.All(HeaderFooterShapeSourceIsCurrent))
                    throw new InvalidOperationException("The header/footer drawing source changed during PDF export.");
            }
        }
    }
}
