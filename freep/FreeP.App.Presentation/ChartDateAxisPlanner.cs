using System.Globalization;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public readonly record struct ChartDateAxisTick(DateTime Date, double Fraction);

public sealed record ChartDateAxisPlan(
    IReadOnlyList<double> CategoryFractions,
    IReadOnlyList<ChartDateAxisTick> MajorTicks,
    IReadOnlyList<ChartDateAxisTick> MinorTicks);

/// <summary>Calendar-aware coordinates for horizontal line, area and column date axes.</summary>
public static class ChartDateAxisPlanner
{
    private const int MaxTicks = 256;

    public static ChartDateAxisPlan? TryPlan(ChartShape chart)
    {
        if (!HasCompatibleCategoryGroups(chart))
            return null;
        return TryPlan(chart, chart.CategoryAxis);
    }

    public static ChartDateAxisPlan? TryPlan(ChartShape chart, ChartAxis axis, IReadOnlyList<string>? categories = null)
    {
        categories ??= chart.Categories;
        if (!axis.IsDateAxis || categories.Count == 0 ||
            chart.ChartType is not (ChartType.Line or ChartType.LineMarkers or ChartType.Area or ChartType.AreaStacked or ChartType.ColumnClustered
                or ChartType.ColumnStacked or ChartType.ColumnStacked100))
            return null;

        var dates = new DateTime[categories.Count];
        for (int i = 0; i < dates.Length; i++)
            if (!TryCategoryDate(categories[i], chart.ChartDate1904 == true, out dates[i]))
                return null;

        var unit = axis.BaseTimeUnit ?? ChartDateAxisTimeUnit.Days;
        double low = dates.Min(date => Coordinate(date, unit));
        double high = dates.Max(date => Coordinate(date, unit));
        bool columns = chart.ChartType is ChartType.ColumnClustered or ChartType.ColumnStacked or ChartType.ColumnStacked100;
        if (axis.Min is { } min)
        {
            if (!TrySerialDate(min, chart.ChartDate1904 == true, out var date)) return null;
            low = Coordinate(date, unit);
        }
        else if (columns) low -= 0.5;
        if (axis.Max is { } max)
        {
            if (!TrySerialDate(max, chart.ChartDate1904 == true, out var date)) return null;
            high = Coordinate(date, unit);
        }
        else if (columns) high += 0.5;
        if (!double.IsFinite(low) || !double.IsFinite(high) || high <= low)
            return null;

        double Fraction(double coordinate)
        {
            double fraction = (coordinate - low) / (high - low);
            return axis.ReverseOrder ? 1 - fraction : fraction;
        }

        var positions = dates.Select(date => Fraction(Coordinate(date, unit))).ToArray();
        var anchor = axis.Min.HasValue && TrySerialDate(axis.Min.Value, chart.ChartDate1904 == true, out var minDate)
            ? minDate : dates.Min();
        var majorUnit = axis.MajorTimeUnit ?? unit;
        double majorStep = axis.MajorUnit is > 0 and var explicitMajor && double.IsFinite(explicitMajor)
            ? explicitMajor : Math.Max(1, Math.Ceiling((high - low) / 8));
        // An automatic step is measured in base units, not an independently authored major unit.
        if (axis.MajorUnit is null) majorUnit = unit;
        var major = BuildTicks(anchor, majorUnit, majorStep, unit, low, high, Fraction);
        var minor = axis.MinorUnit is > 0 and var minorStep && double.IsFinite(minorStep)
            ? BuildTicks(anchor, axis.MinorTimeUnit ?? unit, minorStep, unit, low, high, Fraction)
            : Array.Empty<ChartDateAxisTick>();
        return new ChartDateAxisPlan(positions, major, minor);
    }

    private static bool HasCompatibleCategoryGroups(ChartShape chart)
    {
        if (chart.AdditionalPlotGroups.Count == 0 && !chart.Series.Any(series => series.OverrideChartType.HasValue))
            return true;

        // The current combo renderer supports column-primary charts with line overlays.
        // Independent line groups are projected using their own category axis.
        return chart.ChartType is ChartType.ColumnClustered or ChartType.ColumnStacked or ChartType.ColumnStacked100 &&
            chart.AdditionalPlotGroups.All(group => group.ChartType is ChartType.Line or ChartType.LineMarkers) &&
            chart.Series.All(series => series.OverrideChartType is null or ChartType.Line or ChartType.LineMarkers);
    }

    private static IReadOnlyList<ChartDateAxisTick> BuildTicks(
        DateTime anchor, ChartDateAxisTimeUnit tickUnit, double step, ChartDateAxisTimeUnit baseUnit,
        double low, double high, Func<double, double> fraction)
    {
        var ticks = new List<ChartDateAxisTick>();
        for (int i = 0; i < MaxTicks; i++)
        {
            if (!TryAdvance(anchor, tickUnit, step * i, out var date)) break;
            double coordinate = Coordinate(date, baseUnit);
            if (coordinate > high + 1e-9) break;
            if (coordinate >= low - 1e-9)
                ticks.Add(new ChartDateAxisTick(date, Math.Clamp(fraction(coordinate), 0, 1)));
        }
        return ticks;
    }

    private static bool TryAdvance(DateTime anchor, ChartDateAxisTimeUnit unit, double amount, out DateTime date)
    {
        date = default;
        if (!double.IsFinite(amount) || amount > 120000) return false;
        try
        {
            if (unit == ChartDateAxisTimeUnit.Days)
                date = anchor.AddDays(amount);
            else
            {
                double months = unit == ChartDateAxisTimeUnit.Years ? amount * 12 : amount;
                int whole = checked((int)Math.Floor(months));
                date = anchor.AddMonths(whole);
                date = date.AddDays((months - whole) * DateTime.DaysInMonth(date.Year, date.Month));
            }
            return true;
        }
        catch (ArgumentOutOfRangeException) { return false; }
        catch (OverflowException) { return false; }
    }

    private static double Coordinate(DateTime date, ChartDateAxisTimeUnit unit)
    {
        if (unit == ChartDateAxisTimeUnit.Days) return date.ToOADate();
        double months = date.Year * 12 + date.Month - 1 +
            (date.Day - 1 + date.TimeOfDay.TotalDays) / DateTime.DaysInMonth(date.Year, date.Month);
        return unit == ChartDateAxisTimeUnit.Years ? months / 12 : months;
    }

    private static bool TryCategoryDate(string text, bool date1904, out DateTime date)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial))
            return TrySerialDate(serial, date1904, out date);
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
            && date.Year >= 1900;
    }

    private static bool TrySerialDate(double serial, bool date1904, out DateTime date)
    {
        date = default;
        if (!double.IsFinite(serial) || serial < 0 || (!date1904 && serial >= 60 && serial < 61))
            return false; // Excel's fictitious 1900-02-29 has no calendar representation.
        double oa = date1904 ? serial + 1462 : serial < 60 ? serial + 1 : serial;
        try { date = DateTime.FromOADate(oa); return true; }
        catch (ArgumentException) { return false; }
    }
}
