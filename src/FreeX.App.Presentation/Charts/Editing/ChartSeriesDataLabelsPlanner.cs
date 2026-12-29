using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts.Editing;

/// <summary>Reads and edits the label settings for one series without changing chart-wide defaults.</summary>
public static class ChartSeriesDataLabelsPlanner
{
    public static ChartDataLabelsInput Read(ChartModel chart, int seriesIndex)
    {
        var series = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == seriesIndex);
        var defaults = ChartDataLabelsPlanner.Read(chart);
        return defaults with
        {
            ShowDataLabels = ChartFormatPanePlanner.IsSeriesDataLabelVisible(chart, seriesIndex),
            Position = series?.Position ?? defaults.Position,
            ShowValue = series?.ShowValue ?? defaults.ShowValue,
            ShowCategoryName = series?.ShowCategoryName ?? defaults.ShowCategoryName,
            ShowSeriesName = series?.ShowSeriesName ?? defaults.ShowSeriesName,
            ShowPercentage = series?.ShowPercentage ?? defaults.ShowPercentage,
            ShowLegendKey = series?.ShowLegendKey ?? defaults.ShowLegendKey,
            NumberFormat = series?.NumberFormatCode switch
            {
                "0.00" => ChartDataLabelNumberFormat.Number,
                "$#,##0.00" => ChartDataLabelNumberFormat.Currency,
                "0%" => ChartDataLabelNumberFormat.Percent,
                _ => defaults.NumberFormat
            },
            NumberFormatCode = series?.NumberFormatCode ?? defaults.NumberFormatCode,
            NumberFormatSourceLinked = series?.NumberFormatSourceLinked ?? (series?.NumberFormatCode is not null ? false : defaults.NumberFormatSourceLinked),
            Separator = series?.SeparatorText switch
            {
                ", " => ChartDataLabelSeparator.Comma,
                "; " => ChartDataLabelSeparator.Semicolon,
                "\n" => ChartDataLabelSeparator.NewLine,
                " " => ChartDataLabelSeparator.Space,
                _ => defaults.Separator
            },
            FillColor = series?.FillColor ?? defaults.FillColor,
            BorderColor = series?.BorderColor ?? defaults.BorderColor,
            TextColor = series?.TextColor ?? defaults.TextColor,
            BorderThickness = series?.BorderThickness ?? defaults.BorderThickness,
            FontSize = series?.FontSize ?? defaults.FontSize,
        };
    }

    public static ChartLayoutOptions Plan(ChartModel chart, int seriesIndex, ChartDataLabelsInput input)
    {
        var initial = Read(chart, seriesIndex);
        var edited = ChartDataLabelsPlanner.Normalize(input);
        var visibility = edited.ShowDataLabels != initial.ShowDataLabels
            ? ChartFormatPanePlanner.SetSeriesDataLabelVisibility(chart, seriesIndex, edited.ShowDataLabels)
            : new ChartLayoutOptions(SeriesDataLabelFormats: chart.SeriesDataLabelFormats.ToList());
        var formats = visibility.SeriesDataLabelFormats!.ToList();
        var index = formats.FindIndex(format => format.SeriesIndex == seriesIndex);
        if (index < 0)
        {
            index = formats.Count;
            formats.Add(new ChartSeriesDataLabelFormat(seriesIndex));
        }
        var current = formats[index];
        var updated = current with
        {
            IsDeleted = !edited.ShowDataLabels ? true : current.IsDeleted,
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
                ? edited.FormatEdit?.SourceLinked ?? false : current.NumberFormatSourceLinked,
        };
        formats[index] = updated;
        return visibility with { SeriesDataLabelFormats = formats };
    }
}
