using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>Resolves live chart name data through the shared presentation layer.</summary>
public static class ChartSeriesNameResolver
{
    public static Func<int, string?>? Create(Workbook workbook, ChartModel chart) =>
        FreeX.App.Presentation.Charts.LiveChartSeriesNameResolver.Create(workbook, chart);
}
