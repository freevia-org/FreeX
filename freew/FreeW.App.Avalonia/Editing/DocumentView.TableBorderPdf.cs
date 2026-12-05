using Avalonia;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private void AppendPdfTableWaveEdge(List<PdfDrawOp> operations, TableCellBorderVisualEdge side,
        string colorHex, double widthDip, Rect source, Rect clipped, double pageTopDip, double pageHeightPt)
    {
        var edge = new TableCellBorderEdgeVisualPlan(side, true, BorderLineStyle.Wave, colorHex, widthDip, null);
        var color = ParseColor(colorHex);
        var strokes = new List<PdfDrawOp>();
        // Use the ORIGINAL full native path, including its endpoint registration and phase.
        // Ownership/page fragments clip this path rather than starting a fresh wave at a cut.
        foreach (var segment in TableCellBorderVisualPlanner.BuildStrokeSegments(edge,
            source.Left, source.Top, source.Right, source.Bottom, waveRegistrationDip: -4.0))
        {
            PdfDrawOp stroke = new PdfLine(X(segment.X1Dip), Y(segment.Y1Dip), X(segment.X2Dip), Y(segment.Y2Dip),
                color, edge.WidthDip / PxPerPoint);
            // Native DrawCellEdgeLine paints each segment with the wave brush's alpha.
            // Preserve that compositing boundary instead of flattening the whole edge opaque.
            strokes.Add(edge.StrokeOpacity == 1 ? stroke : new PdfOpacityGroup(edge.StrokeOpacity, [stroke]));
        }
        var horizontal = side is TableCellBorderVisualEdge.Top or TableCellBorderVisualEdge.Bottom;
        var cut = horizontal ? clipped.Left > source.Left || clipped.Right < source.Right
            : clipped.Top > source.Top || clipped.Bottom < source.Bottom;
        if (cut)
        {
            // Same owner-local clip margin as DrawBodyTablePositiveBorders. Uncut endpoints
            // retain the native flat-cap envelope; page media clips remain independently active.
            var margin = Math.Max(16, 3 * edge.WidthDip + 8);
            var clip = horizontal
                ? new Rect(clipped.Left, source.Top - margin, clipped.Width, source.Height + 2 * margin)
                : new Rect(source.Left - margin, clipped.Top, source.Width + 2 * margin, clipped.Height);
            operations.Add(new PdfClipGroup(X(clip.Left), Y(clip.Bottom), clip.Width / PxPerPoint,
                clip.Height / PxPerPoint, strokes));
        }
        else operations.AddRange(strokes);
        double X(double dip) => (dip - _contentLeft) / PxPerPoint + _doc.Page.MarginLeftPt;
        double Y(double dip) => pageHeightPt - (dip - pageTopDip) / PxPerPoint;
    }
}
