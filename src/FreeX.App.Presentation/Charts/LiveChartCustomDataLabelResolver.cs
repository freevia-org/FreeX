using System.Xml;
using System.Xml.Linq;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Resolves individual chart labels linked to worksheet cells for rendering.</summary>
public static class LiveChartCustomDataLabelResolver
{
    public static ChartLayoutRequest Apply(Workbook workbook, ChartLayoutRequest request, SheetId? hostSheetId = null)
    {
        var chart = request.Chart;
        List<ChartPointDataLabelFormat>? formats = null;
        for (var index = 0; index < chart.PointDataLabelFormats.Count; index++)
        {
            var format = chart.PointDataLabelFormats[index];
            if (string.IsNullOrWhiteSpace(format.CustomTextXml) ||
                !format.CustomTextXml.Contains("strRef", StringComparison.Ordinal))
                continue;

            XElement? tx;
            try
            {
                tx = XElement.Parse(format.CustomTextXml);
            }
            catch (XmlException)
            {
                continue;
            }

            var reference = tx.Elements().FirstOrDefault(element => element.Name.LocalName == "strRef");
            var formula = reference?.Elements().FirstOrDefault(element => element.Name.LocalName == "f")?.Value
                .Trim().TrimStart('=');
            if (string.IsNullOrWhiteSpace(formula) || WorkbookRangeTextCodec.SplitReferences(formula).Count != 1 ||
                !ChartWorkbookReferenceResolver.TryParseReferenceRange(formula, hostSheetId ?? chart.DataRange.Start.Sheet,
                    name => workbook.GetSheet(name)?.Id, workbook.NamedRanges,
                    (name, sheet) => workbook.TryGetNamedRange(name, sheet, out var named) ? named : null,
                    out var range) || range.Start != range.End || workbook.GetSheet(range.Start.Sheet) is null)
                continue;

            var read = ViewportService.CreateChartDataCellReader(workbook,
                new ChartModel { DataRange = range }, includeHiddenCells: true);
            var (_, display) = read(range.Start.Row, range.Start.Col);
            // The projection is used only for layout. Keep the original formula and cache in the workbook.
            var resolved = new XElement(tx.Name, new XElement(tx.Name.Namespace + "v", display)).ToString(SaveOptions.DisableFormatting);
            formats ??= [.. chart.PointDataLabelFormats];
            formats[index] = format with { CustomTextXml = resolved };
        }

        if (formats is null)
            return request;
        var projection = chart.ShallowClone();
        projection.PointDataLabelFormats = formats;
        return request.WithChart(projection);
    }
}
