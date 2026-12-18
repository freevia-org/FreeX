using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>Resolves live chart value data through the shared presentation layer.</summary>
public static class ChartSeriesValueResolver
{
    public static IReadOnlyDictionary<int, FreeX.App.Presentation.Charts.ChartSeriesValueData>? Create(Workbook workbook, ChartModel chart) =>
        FreeX.App.Presentation.Charts.LiveChartSeriesValueResolver.Create(workbook, chart);
}
