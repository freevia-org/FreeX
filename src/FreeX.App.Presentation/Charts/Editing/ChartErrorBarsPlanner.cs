using FreeX.App.Presentation.Charts;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts.Editing;

/// <summary>An error-bar amount-kind choice for the "Error Bars" dialog: the value plus its English label.</summary>
public sealed record ChartErrorBarKindChoice(ChartErrorBarKind Kind, string DisplayName);

/// <summary>A direction choice (both / plus / minus) for the "Error Bars" dialog.</summary>
public sealed record ChartErrorBarDirectionChoice(ChartErrorBarDirection Direction, string DisplayName);

/// <summary>
/// The error-bar show/kind/direction/amount state read from a chart and edited back through the dialog.
/// The amount applies to fixed values, percentages and standard-deviation multiples.
/// It is ignored for the standard-error kind. Carries only the fields the cross-platform "Error Bars" dialog exposes.
/// </summary>
public readonly record struct ChartErrorBarsInput(
    bool ShowErrorBars,
    ChartErrorBarKind Kind,
    ChartErrorBarDirection Direction,
    double Value,
    bool EndCaps)
{
    public ChartErrorBarRanges? Ranges { get; init; }
}

public enum ChartErrorBarsDialogControlKind
{
    CheckBox,
    ComboBox,
    Number,
}

public enum ChartErrorBarsDialogFieldId
{
    ShowErrorBars,
    Kind,
    Direction,
    Value,
    EndCaps,
}

public sealed record ChartErrorBarsDialogFieldDescriptor(
    ChartErrorBarsDialogFieldId Id,
    ChartErrorBarsDialogControlKind ControlKind,
    string LabelResourceKey,
    string AutomationId,
    string? HelpResourceKey = null,
    string? AutomationNameResourceKey = null);

public sealed record ChartErrorBarsDialogSectionDescriptor(
    string HeaderResourceKey,
    IReadOnlyList<ChartErrorBarsDialogFieldDescriptor> Fields);

public enum ChartErrorBarsParseIssue
{
    None,
    Value,
}

/// <summary>
/// Portable (no UI) planner for the "Error Bars" editing dialog (standard-error / percentage / fixed-value /
/// custom amount, both/plus/minus direction, optional end caps). Single-sources the offered kinds and
/// directions, clamps the amount into Excel's range, and projects an edited <see cref="ChartErrorBarsInput"/>
/// into the <see cref="ChartLayoutOptions"/> the shell hands to the Core <see cref="SetChartLayoutCommand"/>.
/// Whether a chart can carry error bars at all is gated by <see cref="SupportsErrorBars"/> (the same
/// cartesian families that carry trendlines). Reused across every shell.
/// </summary>
public static class ChartErrorBarsPlanner
{
    /// <summary>Excel's smallest/largest fixed or percentage error-bar amount.</summary>
    public const double MinValue = 0;
    public const double MaxValue = 1000;

    private static readonly ChartErrorBarKindChoice[] KindCatalog =
    [
        new(ChartErrorBarKind.StandardError, "Standard error"),
        new(ChartErrorBarKind.StdDev, "Standard deviation"),
        new(ChartErrorBarKind.Percentage, "Percentage"),
        new(ChartErrorBarKind.FixedValue, "Fixed value"),
        new(ChartErrorBarKind.Custom, "Custom"),
    ];

    private static readonly ChartErrorBarDirectionChoice[] DirectionCatalog =
    [
        new(ChartErrorBarDirection.Both, "Both"),
        new(ChartErrorBarDirection.Plus, "Plus"),
        new(ChartErrorBarDirection.Minus, "Minus"),
    ];

    private static readonly ChartErrorBarsDialogFieldDescriptor[] ErrorAmountFields =
    [
        new(ChartErrorBarsDialogFieldId.ShowErrorBars, ChartErrorBarsDialogControlKind.CheckBox, "ChartErrorBars_ShowErrorBars", "ChartErrorBarsShowCheck"),
        new(ChartErrorBarsDialogFieldId.Kind, ChartErrorBarsDialogControlKind.ComboBox, "ChartErrorBars_TypeLabel", "ChartErrorBarsKindCombo"),
        new(ChartErrorBarsDialogFieldId.Direction, ChartErrorBarsDialogControlKind.ComboBox, "ChartErrorBars_DirectionLabel", "ChartErrorBarsDirectionCombo"),
        new(ChartErrorBarsDialogFieldId.Value, ChartErrorBarsDialogControlKind.Number, "ChartErrorBars_ValueLabel", "ChartErrorBarsValueBox", "ChartErrorBars_ValueHelpText", "ChartErrorBars_ValueAutomationName"),
        new(ChartErrorBarsDialogFieldId.EndCaps, ChartErrorBarsDialogControlKind.CheckBox, "ChartErrorBars_EndCaps", "ChartErrorBarsEndCapsCheck"),
    ];

    private static readonly ChartErrorBarsDialogSectionDescriptor[] DialogSections =
    [
        new("ChartErrorBars_ErrorAmountGroup", ErrorAmountFields),
    ];

    /// <summary>The selectable error-amount kinds, in display order.</summary>
    public static IReadOnlyList<ChartErrorBarKindChoice> GetKindChoices() => KindCatalog;

    /// <summary>The selectable directions, in display order.</summary>
    public static IReadOnlyList<ChartErrorBarDirectionChoice> GetDirectionChoices() => DirectionCatalog;

    public static IReadOnlyList<ChartErrorBarsDialogSectionDescriptor> GetDialogSections() => DialogSections;

    public static ChartErrorBarsDialogSectionDescriptor GetErrorAmountSection() => DialogSections[0];

    public static ChartErrorBarsDialogFieldDescriptor GetDialogField(ChartErrorBarsDialogFieldId id)
    {
        foreach (var section in DialogSections)
        {
            foreach (var field in section.Fields)
            {
                if (field.Id == id)
                    return field;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(id), id, null);
    }

    /// <summary>The English display label for <paramref name="kind"/> (falls back to the enum name).</summary>
    public static string DisplayName(ChartErrorBarKind kind)
    {
        foreach (var choice in KindCatalog)
        {
            if (choice.Kind == kind)
                return choice.DisplayName;
        }

        return kind.ToString();
    }

    /// <summary>The English display label for <paramref name="direction"/> (falls back to the enum name).</summary>
    public static string DisplayName(ChartErrorBarDirection direction)
    {
        foreach (var choice in DirectionCatalog)
        {
            if (choice.Direction == direction)
                return choice.DisplayName;
        }

        return direction.ToString();
    }

    /// <summary>True when <paramref name="type"/> can carry error bars (column/line/bar/scatter/bubble/area).</summary>
    public static bool SupportsErrorBars(ChartType type) => ChartTypeSupport.SupportsErrorBars(type);

    /// <summary>Reads the chart's current error-bar state into the dialog input shape.</summary>
    public static ChartErrorBarsInput Read(ChartModel chart) =>
        Normalize(new ChartErrorBarsInput(
            chart.ShowErrorBars,
            chart.ErrorBarKind,
            chart.ErrorBarDirection,
            chart.ErrorBarValue,
            chart.ErrorBarEndCaps) with
        {
            Ranges = chart.ErrorBarPlusRangeFormula is null && chart.ErrorBarMinusRangeFormula is null &&
                chart.ErrorBarPlusRangeCacheXml is null && chart.ErrorBarMinusRangeCacheXml is null
                ? null
                : new(chart.ErrorBarPlusRangeFormula, chart.ErrorBarMinusRangeFormula,
                    chart.ErrorBarPlusRangeCacheXml, chart.ErrorBarMinusRangeCacheXml)
        });

    /// <summary>
    /// Reads the error-bar state of one series (Excel stores error bars per series). A series without
    /// error bars reads as "not shown" with the chart-wide settings as the starting point for new ones.
    /// A null/negative <paramref name="seriesIndex"/> reads the chart-wide state.
    /// </summary>
    public static ChartErrorBarsInput Read(ChartModel chart, int? seriesIndex)
    {
        if (seriesIndex is not >= 0)
            return Read(chart);

        return chart.ResolveErrorBars(seriesIndex.Value) is { } projection
            ? Read(projection)
            : Read(chart) with { ShowErrorBars = false };
    }

    /// <summary>Reads one axis without replacing the other error bars on the same series.</summary>
    public static ChartErrorBarsInput ReadAxis(ChartModel chart, int? seriesIndex, ChartErrorBarAxisDirection axis)
    {
        var index = seriesIndex is >= 0 ? seriesIndex.Value : chart.EnumerateSeriesIndexes().FirstOrDefault();
        var entry = chart.MaterializeErrorBars().FirstOrDefault(item => item.SeriesIndex == index && item.AxisDirection == axis)
            ?? chart.AdditionalSeriesErrorBarsXml.Where(item => item.SeriesIndex == index)
                .Select(item => ChartErrorBarXmlReader.Read(item.RawXml, index))
                .FirstOrDefault(item => item?.AxisDirection == axis);
        if (entry is null)
            return Read(chart) with { ShowErrorBars = false, Ranges = null };

        var projection = chart.ShallowClone();
        entry.ApplyTo(projection);
        projection.ShowErrorBars = true;
        return Read(projection);
    }

    /// <summary>Replaces one axis per target series while retaining the other axis and unrelated XML.</summary>
    public static ChartLayoutOptions PlanAxis(
        ChartModel chart, ChartErrorBarsInput input, int? seriesIndex, ChartErrorBarAxisDirection axis)
    {
        var entries = chart.MaterializeErrorBars();
        var raw = chart.AdditionalSeriesErrorBarsXml.ToList();
        var targets = seriesIndex is >= 0 ? new[] { seriesIndex.Value } : chart.EnumerateSeriesIndexes().ToArray();
        foreach (var target in targets)
        {
            var previous = entries.FirstOrDefault(item => item.SeriesIndex == target && item.AxisDirection == axis);
            var rawMatches = raw.Where(item => item.SeriesIndex == target &&
                ChartErrorBarXmlReader.Read(item.RawXml, target)?.AxisDirection == axis).ToArray();
            previous ??= rawMatches.Select(item => ChartErrorBarXmlReader.Read(item.RawXml, target)).FirstOrDefault();
            entries.RemoveAll(item => item.SeriesIndex == target && item.AxisDirection == axis);
            foreach (var item in rawMatches)
                raw.Remove(item);
            if (input.ShowErrorBars)
            {
                var projection = chart.ShallowClone();
                if (previous is not null)
                    previous.ApplyTo(projection);
                var options = Plan(input);
                projection.ErrorBarKind = options.ErrorBarKind!.Value;
                projection.ErrorBarDirection = options.ErrorBarDirection!.Value;
                projection.ErrorBarValue = options.ErrorBarValue!.Value;
                projection.ErrorBarEndCaps = options.ErrorBarEndCaps!.Value;
                if (input.Ranges is { } ranges)
                {
                    projection.ErrorBarPlusRangeFormula = ranges.PlusFormula;
                    projection.ErrorBarMinusRangeFormula = ranges.MinusFormula;
                    projection.ErrorBarPlusRangeCacheXml = ranges.PlusCacheXml;
                    projection.ErrorBarMinusRangeCacheXml = ranges.MinusCacheXml;
                }
                projection.ErrorBarAxisDirection = axis;
                entries.Add(ChartSeriesErrorBars.FromChart(projection, target) with { PreservedXml = previous?.PreservedXml });
            }

            // The first modeled entry is needed to render and write a series. Promote a
            // preserved counterpart if the original primary entry was removed.
            if (!entries.Any(item => item.SeriesIndex == target))
            {
                var counterpart = raw.Where(item => item.SeriesIndex == target)
                    .Select(item => (Raw: item, Entry: ChartErrorBarXmlReader.Read(item.RawXml, target)))
                    .FirstOrDefault(item => item.Entry is not null);
                if (counterpart.Entry is { } promoted)
                {
                    entries.Add(promoted);
                    raw.Remove(counterpart.Raw);
                }
            }
        }

        return new ChartLayoutOptions(ShowErrorBars: entries.Count > 0)
        {
            SeriesErrorBars = entries.OrderBy(item => item.SeriesIndex).ToArray(),
            AdditionalSeriesErrorBarsXml = raw,
        };
    }

    /// <summary>
    /// Like <see cref="Plan(ChartErrorBarsInput)"/> but addressed to one series' error bars. A null/negative
    /// index keeps the chart-wide meaning.
    /// </summary>
    public static ChartLayoutOptions Plan(ChartErrorBarsInput input, int? seriesIndex) =>
        seriesIndex is >= 0
            ? Plan(input) with { ErrorBarTargetSeriesIndex = seriesIndex }
            : Plan(input);

    /// <summary>
    /// Normalizes error-bar dialog state: unknown kind/direction values fall back to Excel defaults, and the
    /// amount is clamped into Excel's accepted range.
    /// </summary>
    public static ChartErrorBarsInput Normalize(ChartErrorBarsInput input) =>
        input with
        {
            Kind = IsKnownKind(input.Kind) ? input.Kind : ChartErrorBarKind.StandardError,
            Direction = IsKnownDirection(input.Direction) ? input.Direction : ChartErrorBarDirection.Both,
            Value = ClampValue(input.Value),
        };

    /// <summary>
    /// Builds the <see cref="ChartLayoutOptions"/> delta for the edited error-bar state. An invalid/unknown
    /// kind falls back to standard error and an unknown direction to both; the amount is clamped into Excel's
    /// range. The kind, direction, amount, and end-cap toggle are always set (even when hiding) so re-showing
    /// keeps the chosen configuration.
    /// </summary>
    public static ChartLayoutOptions Plan(ChartErrorBarsInput input)
    {
        var normalized = Normalize(input);
        return new ChartLayoutOptions(
            ShowErrorBars: normalized.ShowErrorBars,
            ErrorBarKind: normalized.Kind,
            ErrorBarDirection: normalized.Direction,
            ErrorBarValue: normalized.Value,
            ErrorBarEndCaps: normalized.EndCaps) { ErrorBarRanges = normalized.Ranges };
    }

    public static bool TryParseDialogInput(
        bool showErrorBars,
        ChartErrorBarKind? selectedKind,
        ChartErrorBarDirection? selectedDirection,
        string? valueText,
        bool endCaps,
        out ChartErrorBarsInput input,
        out ChartErrorBarsParseIssue issue)
    {
        input = default;

        if (!ChartDialogValueParser.TryParseClampedDouble(valueText ?? string.Empty, MinValue, MaxValue, out var value))
        {
            issue = ChartErrorBarsParseIssue.Value;
            return false;
        }

        input = Normalize(new ChartErrorBarsInput(
            showErrorBars,
            selectedKind is { } kind && IsKnownKind(kind) ? kind : ChartErrorBarKind.StandardError,
            selectedDirection is { } direction && IsKnownDirection(direction) ? direction : ChartErrorBarDirection.Both,
            value,
            endCaps));
        issue = ChartErrorBarsParseIssue.None;
        return true;
    }

    private static double ClampValue(double value) =>
        Math.Clamp(double.IsFinite(value) ? value : 5, MinValue, MaxValue);

    private static bool IsKnownKind(ChartErrorBarKind kind)
    {
        foreach (var choice in KindCatalog)
        {
            if (choice.Kind == kind)
                return true;
        }

        return false;
    }

    private static bool IsKnownDirection(ChartErrorBarDirection direction)
    {
        foreach (var choice in DirectionCatalog)
        {
            if (choice.Direction == direction)
                return true;
        }

        return false;
    }
}
