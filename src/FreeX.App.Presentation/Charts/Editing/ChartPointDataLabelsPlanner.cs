using FreeX.App.Presentation.Charts;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts.Editing;

/// <summary>Reads and edits one data label without replacing its series or other point overrides.</summary>
public static class ChartPointDataLabelsPlanner
{
    public static ChartDataLabelsInput Read(ChartModel chart, int seriesIndex, int pointIndex)
    {
        var defaults = ChartSeriesDataLabelsPlanner.Read(chart, seriesIndex);
        var point = chart.PointDataLabelFormats.LastOrDefault(f => f.SeriesIndex == seriesIndex && f.PointIndex == pointIndex);
        return defaults with
        {
            ShowDataLabels = ChartDataLabelTextPlanner.ShouldRenderLabel(chart, seriesIndex, pointIndex),
            Position = point?.Position ?? defaults.Position,
            ShowValue = point?.ShowValue ?? defaults.ShowValue,
            ShowCategoryName = point?.ShowCategoryName ?? defaults.ShowCategoryName,
            ShowSeriesName = point?.ShowSeriesName ?? defaults.ShowSeriesName,
            ShowPercentage = point?.ShowPercentage ?? defaults.ShowPercentage,
            ShowLegendKey = point?.ShowLegendKey ?? defaults.ShowLegendKey,
            FillColor = point?.FillColor ?? defaults.FillColor,
            BorderColor = point?.BorderColor ?? defaults.BorderColor,
            TextColor = point?.TextColor ?? defaults.TextColor,
            BorderThickness = point?.BorderThickness ?? defaults.BorderThickness,
            FontSize = point?.FontSize ?? defaults.FontSize,
            NumberFormatCode = point?.NumberFormatCode ?? defaults.NumberFormatCode,
            NumberFormatSourceLinked = point?.NumberFormatSourceLinked ?? (point?.NumberFormatCode is not null ? false : defaults.NumberFormatSourceLinked),
            NumberFormat = point?.NumberFormatCode switch
            {
                "0.00" => ChartDataLabelNumberFormat.Number,
                "$#,##0.00" => ChartDataLabelNumberFormat.Currency,
                "0%" => ChartDataLabelNumberFormat.Percent,
                _ => defaults.NumberFormat
            },
            Separator = point?.SeparatorText switch
            {
                ", " => ChartDataLabelSeparator.Comma,
                "; " => ChartDataLabelSeparator.Semicolon,
                "\n" => ChartDataLabelSeparator.NewLine,
                " " => ChartDataLabelSeparator.Space,
                _ => defaults.Separator
            }
        };
    }

    public static ChartLayoutOptions Plan(ChartModel chart, int seriesIndex, int pointIndex, ChartDataLabelsInput input)
    {
        var initial = Read(chart, seriesIndex, pointIndex);
        var edited = ChartDataLabelsPlanner.Normalize(input);
        var formats = chart.PointDataLabelFormats.ToList();
        var index = formats.FindIndex(f => f.SeriesIndex == seriesIndex && f.PointIndex == pointIndex);
        var current = index < 0 ? new ChartPointDataLabelFormat(seriesIndex, pointIndex) : formats[index];
        var updated = current with
        {
            IsDeleted = edited.ShowDataLabels != initial.ShowDataLabels ? !edited.ShowDataLabels : current.IsDeleted,
            Position = edited.Position != initial.Position ? edited.Position : current.Position,
            ShowValue = edited.ShowValue != initial.ShowValue ? edited.ShowValue : current.ShowValue,
            ShowCategoryName = edited.ShowCategoryName != initial.ShowCategoryName ? edited.ShowCategoryName : current.ShowCategoryName,
            ShowSeriesName = edited.ShowSeriesName != initial.ShowSeriesName ? edited.ShowSeriesName : current.ShowSeriesName,
            ShowPercentage = edited.ShowPercentage != initial.ShowPercentage ? edited.ShowPercentage : current.ShowPercentage,
            ShowLegendKey = edited.ShowLegendKey != initial.ShowLegendKey ? edited.ShowLegendKey : current.ShowLegendKey,
            FillColor = edited.FillColor != initial.FillColor ? edited.FillColor : current.FillColor,
            FillThemeColor = edited.FillColor != initial.FillColor ? null : current.FillThemeColor,
            BorderColor = edited.BorderColor != initial.BorderColor ? edited.BorderColor : current.BorderColor,
            BorderThemeColor = edited.BorderColor != initial.BorderColor ? null : current.BorderThemeColor,
            TextColor = edited.TextColor != initial.TextColor ? edited.TextColor : current.TextColor,
            TextThemeColor = edited.TextColor != initial.TextColor ? null : current.TextThemeColor,
            BorderThickness = edited.BorderThickness != initial.BorderThickness ? edited.BorderThickness : current.BorderThickness,
            FontSize = edited.FontSize != initial.FontSize ? edited.FontSize : current.FontSize,
            SeparatorText = edited.Separator != initial.Separator && edited.Separator is { } separator
                ? ChartDataLabelTextPlanner.GetDataLabelSeparatorText(separator) : current.SeparatorText,
            NumberFormatCode = edited.FormatEdit is { SourceLinked: true } ? null :
                edited.FormatEdit?.Code is { } code ? code :
                edited.FormatEdit is not null || edited.NumberFormat != initial.NumberFormat ? edited.NumberFormat switch
            {
                ChartDataLabelNumberFormat.Number => "0.00",
                ChartDataLabelNumberFormat.Currency => "$#,##0.00",
                ChartDataLabelNumberFormat.Percent => "0%",
                _ => "General"
            } : current.NumberFormatCode,
            NumberFormatSourceLinked = edited.FormatEdit is not null || edited.NumberFormat != initial.NumberFormat
                ? edited.FormatEdit?.SourceLinked ?? false : current.NumberFormatSourceLinked
        };
        if (index < 0)
            formats.Add(updated);
        else
            formats[index] = updated;
        return new ChartLayoutOptions(PointDataLabelFormats: formats);
    }
}
