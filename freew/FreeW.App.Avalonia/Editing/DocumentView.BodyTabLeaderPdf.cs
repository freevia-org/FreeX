using Free.Shared.Pdf;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public partial class DocumentView
{
    // Tabs use scalar BODY layout. Their measured gap paint is separate from the
    // nonprinting tab glyph, so both public PDF content and Save must carry it explicitly.
    private void AppendPdfBodyTabLeaders(List<List<PdfDrawOp>> pages, double pageHeightPt)
    {
        foreach (var (x1, x2, y, lineHeight, leader, format) in _tabLeaderSpans)
        {
            if (leader == TabLeader.None || x2 <= x1 || IsTextHiddenInCurrentView(format)) continue;
            var page = Math.Max(0, (int)((y - _surfacePlan.DeskPaddingDip) / _surfacePlan.PageStrideDip));
            while (pages.Count <= page) pages.Add([]);
            var operations = pages[page];
            var pageLeft = _surfacePlan.RenderedPageLeftDip(page);
            var start = (x1 - pageLeft) / PxPerPoint;
            var end = (x2 - pageLeft) / PxPerPoint;
            var baseline = pageHeightPt - (y + lineHeight * .82 - _surfacePlan.PageTopDip(page)) / PxPerPoint;
            var thicknessDip = Math.Max(.8, FontSizePx(format) / 18);
            var thickness = thicknessDip / PxPerPoint;
            var color = ParseColor(format.ColorHex);
            switch (leader)
            {
                case TabLeader.Underline:
                    operations.Add(new PdfLine(start, baseline, end, baseline, color, thickness));
                    break;
                case TabLeader.Dashes:
                    // Avalonia dash lengths are multiples of pen thickness; PDF lengths are points.
                    operations.Add(new PdfPath(
                        [new PdfPathContour(new PdfPathPoint(start, baseline),
                            [PdfPathSegment.LineTo(new PdfPathPoint(end, baseline))], Closed: false)],
                        FillColor: null, StrokeColor: color, StrokeWidth: thickness,
                        StrokeDash: new PdfDashPattern([4 * thickness, 3 * thickness])));
                    break;
                case TabLeader.Dots:
                    // Match DrawTabLeader's actual filled rectangles and spacing without
                    // asking a PDF font to approximate them with punctuation glyphs.
                    var radiusDip = Math.Max(.7, thicknessDip * .6);
                    var stepDip = Math.Max(4, radiusDip * 5);
                    var radius = radiusDip / PxPerPoint;
                    for (var dot = x1 + stepDip / 2; dot < x2 - radiusDip; dot += stepDip)
                        operations.Add(new PdfFillRect((dot - radiusDip - pageLeft) / PxPerPoint,
                            baseline - radius, 2 * radius, 2 * radius, color));
                    break;
            }
        }
    }
}
