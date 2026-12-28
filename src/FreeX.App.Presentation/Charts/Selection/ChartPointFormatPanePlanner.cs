using System.Globalization;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts.Selection;

/// <summary>Format controls for a selected chart data point.</summary>
public static class ChartPointFormatPanePlanner
{
    public const string Fill = "pointFill";
    public const string FillTransparency = "pointFillTransparency";
    public const string Border = "pointBorder";
    public const string BorderWidth = "pointBorderWidth";
    public const string BorderTransparency = "pointBorderTransparency";
    public const string NoBorder = "pointNoBorder";
    public const string MarkerFill = "pointMarkerFill";
    public const string MarkerFillTransparency = "pointMarkerFillTransparency";
    public const string MarkerBorder = "pointMarkerBorder";
    public const string MarkerBorderTransparency = "pointMarkerBorderTransparency";
    public const string MarkerWidth = "pointMarkerWidth";
    public const string MarkerStyle = "pointMarkerStyle";
    public const string MarkerSize = "pointMarkerSize";

    public static IReadOnlyList<ChartFormatPaneRow> Build(ChartModel chart, int series, int point, WorkbookTheme theme)
    {
        var input = ChartPointFormatPlanner.Read(chart, series, point, theme);
        static ChartFormatPaneRow Text(string id, string key, CellColor? color) =>
            new(id, key, ChartFormatRowKind.Text, color is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : "");
        static ChartFormatPaneRow Number(string id, string key, double? value) =>
            new(id, key, ChartFormatRowKind.Number, value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "");

        if (!ChartRenderPolicyPlanner.SupportsSeriesMarkers(chart, series))
            return [Text(Fill, "ChartPointFormat_Fill", input.FillColor),
                Number(FillTransparency, "ChartFormatPane_SeriesFillTransparency", input.FillTransparency),
                Text(Border, "ChartFormatPane_SeriesLineColor", input.BorderColor),
                Number(BorderWidth, "ChartSeriesFormat_LineWidthLabel", input.BorderThickness),
                Number(BorderTransparency, "ChartFormatPane_SeriesLineTransparency", input.BorderTransparency),
                new(NoBorder, "MainWindow_Header_NoBorder", ChartFormatRowKind.Toggle, input.NoBorder ? "true" : "false")];

        return [
            new(MarkerStyle, "ChartSeriesFormat_MarkerLabel", ChartFormatRowKind.Choice,
                input.MarkerStyle is { } style && style != ChartMarkerStyle.Auto ? style.ToString() : "", new[] { new ChartFormatPaneChoice("", "ChartFormatPane_StyleAutomatic") }
                    .Concat(Enum.GetValues<ChartMarkerStyle>().Where(s => s != ChartMarkerStyle.Auto)
                        .Select(s => new ChartFormatPaneChoice(s.ToString(), $"ChartFormatPane_Marker{s}"))).ToArray()),
            Number(MarkerSize, "ChartSeriesFormat_MarkerSizeLabel", input.MarkerSize),
            Text(MarkerFill, "ChartPointFormat_MarkerFill", input.MarkerFillColor),
            Number(MarkerFillTransparency, "ChartFormatPane_SeriesFillTransparency", input.MarkerFillTransparency),
            Text(MarkerBorder, "ChartPointFormat_MarkerBorder", input.MarkerBorderColor),
            Number(MarkerBorderTransparency, "ChartFormatPane_SeriesLineTransparency", input.MarkerBorderTransparency),
            Number(MarkerWidth, "ChartSeriesFormat_LineWidthLabel", input.MarkerBorderThickness)
        ];
    }

    public static SetChartPointFormatCommand? Plan(SheetId sheet, ChartModel chart, int series, int point,
        WorkbookTheme theme, string row, string value)
    {
        var input = ChartPointFormatPlanner.Read(chart, series, point, theme);
        return TryEdit(input, row, value, out var edited)
            ? ChartPointFormatPlanner.Plan(sheet, chart, series, point, theme, edited)
            : null;
    }

    public static bool TryEdit(ChartPointFormatInput input, string row, string value, out ChartPointFormatInput edited)
    {
        edited = input;
        value = value.Trim();
        if (row is Fill or Border or MarkerFill or MarkerBorder)
        {
            CellColor? color = null;
            if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out color))
                return false;
            input = row switch
            {
                Fill => input with { FillColor = color },
                Border => input with { BorderColor = color, NoBorder = color is null && input.NoBorder },
                MarkerFill => input with { MarkerFillColor = color },
                _ => input with { MarkerBorderColor = color }
            };
        }
        else if (row == NoBorder)
        {
            if (!bool.TryParse(value, out var noBorder))
                return false;
            input = input with { NoBorder = noBorder };
        }
        else if (row == MarkerStyle)
        {
            ChartMarkerStyle? style = null;
            if (value.Length > 0 && (!Enum.TryParse<ChartMarkerStyle>(value, out var parsed) || !Enum.IsDefined(parsed)))
                return false;
            else if (value.Length > 0)
                style = Enum.Parse<ChartMarkerStyle>(value);
            input = input with { MarkerStyle = style };
        }
        else
        {
            if (!ChartDialogValueParser.TryParseNullableDouble(value, out var number))
                return false;
            if (row is FillTransparency or BorderTransparency or MarkerFillTransparency or MarkerBorderTransparency)
            {
                if (!ChartPointFormatPlanner.IsValidTransparency(number))
                    return false;
            }
            else if (row is MarkerWidth or BorderWidth && number is < 0 || row == MarkerSize && number is <= 0)
                return false;

            ChartPointFormatInput? updated = row switch
            {
                FillTransparency => input with { FillTransparency = number },
                BorderWidth => input with { BorderThickness = number },
                BorderTransparency => input with { BorderTransparency = number },
                MarkerFillTransparency => input with { MarkerFillTransparency = number },
                MarkerBorderTransparency => input with { MarkerBorderTransparency = number },
                MarkerWidth => input with { MarkerBorderThickness = number },
                MarkerSize => input with { MarkerSize = number },
                _ => null
            };
            if (updated is null)
                return false;
            input = updated;
        }
        edited = input;
        return true;
    }
}
