using Free.Shared.Pdf;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private RunFormatting ResolveListMarkerFormatting(Paragraph paragraph, bool forceBold = false)
    {
        var formatting = paragraph.Runs.Count > 0
            ? ResolveRunFmt(paragraph.Runs[0], paragraph)
            : ResolveRunFmt(RunFormatting.Default, paragraph, runStyleId: null);
        return forceBold ? formatting with { Bold = true } : formatting;
    }

    private void AppendPdfListMarkers(List<List<PdfDrawOp>> pages, double pageHeightPt)
    {
        // This is the same stream Render paints: native/preserved body markers and table
        // markers are visual chrome, so none belongs to the authored/placed character stream.
        foreach (var marker in _markers)
        {
            var (x, y, text, formatting) = (marker.X, marker.Y, marker.Text, marker.Fmt);
            if (string.IsNullOrEmpty(text)) continue;
            var page = PageIndexFromPageSpaceY(y);
            if (page < 0) continue;
            while (pages.Count <= page) pages.Add([]);

            var face = (formatting.Bold, formatting.Italic) switch
            {
                (true, true) => PdfFontFace.BoldItalic,
                (true, false) => PdfFontFace.Bold,
                (false, true) => PdfFontFace.Italic,
                _ => PdfFontFace.Regular,
            };
            // The live marker is painted as a whole FormattedText independently of body glyphs.
            // Scalar body and table-cell markers use their own measured baseline; shaped
            // body markers retain the convention of their separate text emitter.
            var fontSizePt = formatting.FontSizePt ?? DefaultFontSizePt;
            var baselineDip = marker.OwnerKind is ListMarkerOwnerKind.ScalarBody or ListMarkerOwnerKind.BodyTableCell
                ? Build(text, formatting).Baseline : fontSizePt * PxPerPoint;
            pages[page].Add(new PdfText(
                Math.Max(0, (x - _contentLeft) / PxPerPoint + _doc.Page.MarginLeftPt),
                pageHeightPt - (y - _surfacePlan.PageTopDip(page) + baselineDip) / PxPerPoint,
                fontSizePt,
                face, ParseColor(formatting.ColorHex), text, formatting.FontFamily));
        }
    }
}
