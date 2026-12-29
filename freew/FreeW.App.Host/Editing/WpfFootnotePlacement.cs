using System;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Host.Editing;

internal static class WpfFootnotePlacement
{
    internal static FootnotePlacement? Resolve(TextDocument model, PageSettings page) =>
        page.FootnoteNumbering?.Placement ?? model.Page.FootnoteNumbering?.Placement
        ?? model.FootnoteNumbering.Placement;

    // Page-local layout rectangles include tables and empty paragraphs, unlike painted glyph bounds.
    internal static double BandTop(TextDocument model, PageSettings page, DocumentPaginator paginator,
        int localPage, double textTop, double textBottom, double bandHeight)
    {
        var placement = Resolve(model, page);
        double? bottom = null;
        if (placement == FootnotePlacement.BeneathText && paginator.Source is FlowDocument flow)
        {
            var sheet = paginator.GetPage(localPage);
            if (sheet is IContentHost host && !sheet.ContentBox.IsEmpty)
            {
                try
                {
                    var bounds = flow.Blocks.SelectMany(block => host.GetRectangles(block))
                        .Where(r => !r.IsEmpty && double.IsFinite(r.Bottom)).ToArray();
                    if (bounds.Length > 0)
                    {
                        var offset = WpfPageBodyAlignment.ResolveOffset(paginator, sheet, localPage, page.VerticalAlignment);
                        bottom = bounds.Max(r => r.Bottom) + offset;
                    }
                }
                catch (InvalidOperationException) { }
                catch (NotSupportedException) { }
                catch (ArgumentException) { }
            }
        }
        return FootnotePlacementPlanner.BandTop(placement, textTop, textBottom, bandHeight, bottom);
    }
}
