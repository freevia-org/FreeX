using Free.Shared.Drawing;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Resolves an authored title box against the chart frame.</summary>
public static class ChartTitleLayoutGeometry
{
    public static bool HasSize(ChartManualLayoutModel? layout) =>
        layout is not null &&
        (layout.Width is { } w && double.IsFinite(w) && w > 0 ||
         layout.Height is { } h && double.IsFinite(h) && h > 0);

    public static LayoutRect Resolve(ChartManualLayoutModel layout, double chartWidth, double chartHeight,
        double textWidth, double textHeight, double top)
    {
        var automatic = new LayoutRect((chartWidth - textWidth) / 2, top, textWidth, textHeight);
        if (!ChartManualLayoutGeometry.TryResolveRect(layout, chartWidth, chartHeight, automatic, out var rect))
            return automatic;

        var width = Math.Clamp(rect.Width, 0, chartWidth);
        var height = Math.Clamp(rect.Height, 0, chartHeight);
        var x = layout.X is { } xValue && double.IsFinite(xValue) ? rect.Left : (chartWidth - width) / 2;
        return ChartManualLayoutGeometry.ClampInside(new LayoutRect(x, rect.Top, width, height), chartWidth, chartHeight);
    }
}
