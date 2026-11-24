using FreeX.Core.Formula;
using FreeX.Core.Model;
using System.Globalization;

namespace FreeX.App.Presentation.Charts;

/// <summary>Shared Excel-style value bands and colors for surface charts.</summary>
public static class SurfaceColorScalePlanner
{
    // The Office theme surface palette, sampled from a default Excel 3-D Surface chart rendered on
    // this host. Excel orders the bands from Accent 1 through Accent 6, then two lighter colors.
    private static readonly CellColor[] DefaultPalette =
    [
        new(0x11, 0x54, 0x72),
        new(0xCE, 0x63, 0x2B),
        new(0x15, 0x5E, 0x1F),
        new(0x0C, 0x8B, 0xBC),
        new(0x8D, 0x25, 0x82),
        new(0x44, 0x93, 0x28),
        new(0x85, 0x99, 0xAA),
        new(0xEE, 0xA1, 0x8A),
    ];

    public static IReadOnlyList<SurfaceColorBand> BuildBands(AxisScale scale, ChartModel chart)
    {
        ArgumentNullException.ThrowIfNull(scale);
        ArgumentNullException.ThrowIfNull(chart);
        return BuildBands(scale.Minimum, scale.Maximum, GetBandStep(scale), chart);
    }

    public static double GetBandStep(AxisScale scale)
    {
        ArgumentNullException.ThrowIfNull(scale);
        return double.IsFinite(scale.MajorStep) && scale.MajorStep > 0
            ? scale.MajorStep
            : (scale.Maximum - scale.Minimum) / DefaultPalette.Length;
    }

    public static IReadOnlyList<SurfaceColorBand> BuildBands(
        double minimum,
        double maximum,
        double step,
        ChartModel? chart = null)
    {
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum) || maximum <= minimum)
        {
            var color = DefaultPalette[0];
            return [new SurfaceColorBand(minimum, maximum, color, Format(minimum, chart)) { BandIndex = 0 }];
        }

        if (!double.IsFinite(step) || step <= 0)
            step = (maximum - minimum) / 8;

        var intervalCount = Math.Clamp((int)Math.Ceiling((maximum - minimum) / step - 1e-10), 1, 64);
        var bands = new SurfaceColorBand[intervalCount];
        for (var index = 0; index < intervalCount; index++)
        {
            var lower = minimum + index * step;
            var upper = index == intervalCount - 1
                ? maximum
                : Math.Min(maximum, minimum + (index + 1) * step);
            if (upper <= lower)
                upper = maximum;

            bands[index] = new SurfaceColorBand(
                lower,
                upper,
                DefaultPalette[index % DefaultPalette.Length],
                $"{Format(lower, chart)}-{Format(upper, chart)}") { BandIndex = index };
        }

        if (chart?.SurfaceBandFormats is { Count: > 0 })
        {
            foreach (var customBand in chart.SurfaceBandFormats)
            {
                if (customBand.BandIndex >= 0 && customBand.BandIndex < bands.Length)
                {
                    var fill = customBand.Format.FillColor;
                    if (fill is not null)
                        bands[customBand.BandIndex] = bands[customBand.BandIndex] with { Color = fill.Value };
                }
            }
        }

        return bands;
    }

    public static CellColor ResolveBandColor(int bandIndex, CellColor fallback, ChartModel chart, WorkbookTheme theme)
    {
        var format = chart.SurfaceBandFormats.FirstOrDefault(candidate => candidate.BandIndex == bandIndex)?.Format;
        return format?.FillThemeColor?.Resolve(theme) ?? format?.FillColor ?? fallback;
    }

    public static int GetBandIndex(double value, IReadOnlyList<SurfaceColorBand> bands)
    {
        ArgumentNullException.ThrowIfNull(bands);
        if (bands.Count <= 1 || !double.IsFinite(value))
            return 0;

        for (var index = 0; index < bands.Count - 1; index++)
        {
            if (value < bands[index].Maximum)
                return index;
        }

        return bands.Count - 1;
    }

    private static string Format(double value, ChartModel? chart)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(chart?.YAxisNumberFormatCode))
                return NumberFormatter.Format(new NumberValue(value), chart.YAxisNumberFormatCode);
        }
        catch (FormatException)
        {
            // Invalid or host-specific format codes fall back to the same numeric mode as the axis.
        }

        return chart is null
            ? value.ToString("G", System.Globalization.CultureInfo.InvariantCulture)
            : ChartDataLabelTextPlanner.FormatAxisValue(chart.YAxisNumberFormat, value);
    }
}

/// <summary>Builds positions for the custom surface value-band legend and reserves its plot gutter.</summary>
internal static class SurfaceColorLegendLayoutBuilder
{
    private const double SwatchSize = 12;
    private const double SwatchLabelGap = 4;
    private const double EntrySpacing = 6;
    private const double Padding = 6;
    private const double EdgeMargin = 4;

    public static SurfaceColorLegendLayout Build(
        ChartLayoutRequest request,
        IReadOnlyList<SurfaceColorBand> bands,
        ref PlotRect plot,
        bool wireframe = false)
    {
        var chart = request.Chart;
        if (!chart.ShowLegend || chart.LegendPosition == ChartLegendPosition.None || bands.Count == 0)
            return SurfaceColorLegendLayout.None;

        var measured = bands
            .Reverse()
            .Select(band =>
            {
                var size = request.TextMeasurer.Measure(band.Label, null, chart.LegendFontSize, false, false);
                return (Band: band, Width: size.Width, Height: size.Height);
            })
            .ToArray();
        var entryHeight = Math.Max(SwatchSize, measured.Max(entry => entry.Height));
        var swatchHeight = wireframe ? 2 : SwatchSize;
        var vertical = chart.LegendPosition is ChartLegendPosition.Left or ChartLegendPosition.Right or ChartLegendPosition.TopRight;
        if (vertical)
        {
            var width = Padding * 2 + SwatchSize + SwatchLabelGap + measured.Max(entry => entry.Width);
            var height = Padding * 2 + measured.Length * entryHeight + (measured.Length - 1) * EntrySpacing;
            var placedHeight = Math.Min(height, plot.Height);
            var top = chart.LegendPosition == ChartLegendPosition.TopRight
                ? plot.Y
                : plot.Y + (plot.Height - placedHeight) / 2;
            var left = chart.LegendPosition == ChartLegendPosition.Left ? plot.X : plot.Right - width;
            var bounds = new LayoutRect(left, top, width, placedHeight);

            if (!chart.LegendOverlay && request.ReserveLegendGutter)
            {
                if (chart.LegendPosition == ChartLegendPosition.Left)
                    plot = new PlotRect(plot.X + width, plot.Y, Math.Max(0, plot.Width - width), plot.Height);
                else
                    plot = new PlotRect(plot.X, plot.Y, Math.Max(0, plot.Width - width), plot.Height);
            }

            var entries = new SurfaceColorLegendEntry[measured.Length];
            var y = bounds.Y + Padding;
            for (var index = 0; index < measured.Length; index++)
            {
                var item = measured[index];
                var swatch = new LayoutRect(bounds.X + Padding, y + (entryHeight - swatchHeight) / 2, SwatchSize, swatchHeight);
                var label = new LayoutRect(swatch.Right + SwatchLabelGap, y + (entryHeight - item.Height) / 2, item.Width, item.Height);
                entries[index] = new SurfaceColorLegendEntry(item.Band, swatch, label);
                y += entryHeight + EntrySpacing;
            }

            return new SurfaceColorLegendLayout { Position = chart.LegendPosition, Bounds = bounds, Entries = entries };
        }

        var widths = measured.Select(entry => SwatchSize + SwatchLabelGap + entry.Width).ToArray();
        var rows = new List<List<int>> { new() };
        var currentWidth = 0d;
        var availableWidth = Math.Max(1, plot.Width - 2 * Padding);
        for (var index = 0; index < measured.Length; index++)
        {
            var width = widths[index] + (rows[^1].Count == 0 ? 0 : EntrySpacing);
            if (rows[^1].Count > 0 && currentWidth + width > availableWidth)
            {
                rows.Add(new());
                currentWidth = 0;
                width = widths[index];
            }

            rows[^1].Add(index);
            currentWidth += width;
        }

        var horizontalHeight = Padding * 2 + rows.Count * entryHeight + (rows.Count - 1) * EntrySpacing;
        var horizontalWidth = Math.Min(
            plot.Width,
            Padding * 2 + rows.Max(row => row.Sum(index => widths[index]) + Math.Max(0, row.Count - 1) * EntrySpacing));
        var horizontalLeft = plot.X + (plot.Width - horizontalWidth) / 2;
        var horizontalTop = chart.LegendPosition == ChartLegendPosition.Top
            ? plot.Y
            : request.ChartHeight > 0
                ? Math.Max(plot.Y, request.ChartHeight - horizontalHeight - EdgeMargin)
                : plot.Bottom - horizontalHeight;
        var horizontalBounds = new LayoutRect(horizontalLeft, horizontalTop, horizontalWidth, horizontalHeight);
        if (!chart.LegendOverlay && request.ReserveLegendGutter)
        {
            if (chart.LegendPosition == ChartLegendPosition.Top)
                plot = new PlotRect(plot.X, plot.Y + horizontalHeight, plot.Width, Math.Max(0, plot.Height - horizontalHeight));
            else
                plot = new PlotRect(plot.X, plot.Y, plot.Width, Math.Max(0, plot.Height - horizontalHeight));
        }

        var horizontalEntries = new SurfaceColorLegendEntry[measured.Length];
        var rowY = horizontalBounds.Y + Padding;
        foreach (var row in rows)
        {
            var rowWidth = row.Sum(index => widths[index]) + Math.Max(0, row.Count - 1) * EntrySpacing;
            var x = horizontalBounds.X + (horizontalBounds.Width - rowWidth) / 2;
            foreach (var index in row)
            {
                var item = measured[index];
                var swatch = new LayoutRect(x, rowY + (entryHeight - swatchHeight) / 2, SwatchSize, swatchHeight);
                var label = new LayoutRect(swatch.Right + SwatchLabelGap, rowY + (entryHeight - item.Height) / 2, item.Width, item.Height);
                horizontalEntries[index] = new SurfaceColorLegendEntry(item.Band, swatch, label);
                x = label.Right + EntrySpacing;
            }

            rowY += entryHeight + EntrySpacing;
        }

        return new SurfaceColorLegendLayout
        {
            Position = chart.LegendPosition,
            Bounds = horizontalBounds,
            Entries = horizontalEntries,
        };
    }

    public static SurfaceColorLegendLayout ApplyManualLayout(
        ChartLayoutRequest request,
        SurfaceColorLegendLayout legend,
        ref PlotRect plot)
    {
        var chart = request.Chart;
        if (legend.Entries.Count == 0 || request.ChartWidth <= 0 || request.ChartHeight <= 0 ||
            !ChartManualLayoutGeometry.TryResolveOrigin(
                chart.LegendLayout,
                request.ChartWidth,
                request.ChartHeight,
                new LayoutPoint(legend.Bounds.Left, legend.Bounds.Top),
                out var origin))
            return legend;

        var moved = ChartManualLayoutGeometry.ClampInside(
            new LayoutRect(origin.X, origin.Y, legend.Bounds.Width, legend.Bounds.Height),
            request.ChartWidth,
            request.ChartHeight);
        var dx = moved.Left - legend.Bounds.Left;
        var dy = moved.Top - legend.Bounds.Top;
        plot = request.PlotArea;
        return new SurfaceColorLegendLayout
        {
            Position = legend.Position,
            Bounds = moved,
            Entries = legend.Entries.Select(entry => entry with
            {
                SwatchRect = Shift(entry.SwatchRect, dx, dy),
                LabelRect = Shift(entry.LabelRect, dx, dy),
            }).ToArray(),
        };
    }

    private static LayoutRect Shift(LayoutRect rect, double dx, double dy) =>
        new(rect.X + dx, rect.Y + dy, rect.Width, rect.Height);
}
