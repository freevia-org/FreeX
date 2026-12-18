using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>Resolves cell-label references into a rendering-only chart projection.</summary>
public static class ChartRangeDataLabelResolver
{
    public static ChartLayoutRequest Apply(Workbook workbook, ChartLayoutRequest request, SheetId? hostSheetId = null) =>
        LiveChartRangeDataLabelResolver.Apply(workbook, request, hostSheetId);
}
