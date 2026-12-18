namespace FreeX.Core.Model;

public static class ChartFormatPresence
{
    public static bool HasSeriesFormatting(ChartSeriesFormat format) =>
        format.FillColor is not null
        || format.StrokeColor is not null
        || format.StrokeThickness is not null
        || format.DashStyle is not null
        || format.MarkerStyle is not null
        || format.MarkerSize is not null
        || format.FillThemeColor is not null
        || format.StrokeThemeColor is not null
        || format.Smooth is not null
        || format.MarkerBorderColor is not null
        || format.MarkerBorderThemeColor is not null
        || format.MarkerBorderThickness is not null
        || format.InvertIfNegative is not null
        || format.FillAlpha is not null
        || format.StrokeAlpha is not null
        || format.RawFillXml is not null
        || format.NoFill
        || format.NoLine;

    public static bool HasPointDataLabelFormatting(
        ChartPointDataLabelFormat format,
        bool includeLayoutAndCustomText = false) =>
        format.FillColor is not null
        || format.BorderColor is not null
        || format.BorderThickness is not null
        || format.TextColor is not null
        || format.FontSize is not null
        || format.FillThemeColor is not null
        || format.BorderThemeColor is not null
        || format.TextThemeColor is not null
        || format.IsDeleted is not null
        || format.Position is not null
        || format.ShowValue is not null
        || format.ShowCategoryName is not null
        || format.ShowSeriesName is not null
        || format.ShowLegendKey is not null
        || format.ShowPercentage is not null
        || format.ShowBubbleSize is not null
        || !string.IsNullOrEmpty(format.NumberFormatCode)
        || format.NumberFormatSourceLinked is not null
        || format.SeparatorText is not null
        || (includeLayoutAndCustomText &&
            (format.Layout is not null || !string.IsNullOrEmpty(format.CustomTextXml)));

    public static bool HasSeriesDataLabelFormatting(
        ChartSeriesDataLabelFormat format,
        bool includeDeletion = false) =>
        format.FillColor is not null
        || format.BorderColor is not null
        || format.BorderThickness is not null
        || format.TextColor is not null
        || format.FontSize is not null
        || format.FillThemeColor is not null
        || format.BorderThemeColor is not null
        || format.TextThemeColor is not null
        || (includeDeletion && format.IsDeleted is not null)
        || format.Position is not null
        || format.ShowValue is not null
        || format.ShowCategoryName is not null
        || format.ShowSeriesName is not null
        || format.ShowLegendKey is not null
        || format.ShowPercentage is not null
        || format.ShowBubbleSize is not null
        || !string.IsNullOrEmpty(format.NumberFormatCode)
        || format.NumberFormatSourceLinked is not null
        || format.SeparatorText is not null;
}
