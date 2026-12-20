using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.QuickAnalysis;

/// <summary>Evaluates the same preset that Quick Analysis applies, using the full selected range.</summary>
public sealed class QuickAnalysisConditionalPreview
{
    private readonly ConditionalFormat _rule;
    private readonly ConditionalFormatStatistics _statistics;
    private readonly Dictionary<string, ulong>? _valueCounts;
    private readonly bool _sheetRightToLeft;
    private readonly bool _uses1904DateSystem;

    private QuickAnalysisConditionalPreview(ConditionalFormat rule, ConditionalFormatStatistics statistics,
        Dictionary<string, ulong>? valueCounts, bool sheetRightToLeft, bool uses1904DateSystem)
    {
        _sheetRightToLeft = sheetRightToLeft;
        _uses1904DateSystem = uses1904DateSystem;
        _rule = rule;
        _statistics = statistics;
        _valueCounts = valueCounts;
    }

    public static QuickAnalysisConditionalPreview? Create(
        QuickAnalysisPreviewVisualKind kind, Sheet sheet, GridRange range,
        QuickAnalysisConditionalFormatCommand? command = null, bool uses1904DateSystem = false)
    {
        ConditionalFormatPreset? preset = kind switch
        {
            QuickAnalysisPreviewVisualKind.DataBars => ConditionalFormatPreset.DataBar,
            QuickAnalysisPreviewVisualKind.ColorScale => ConditionalFormatPreset.ColorScale,
            QuickAnalysisPreviewVisualKind.IconSet => ConditionalFormatPreset.IconSet,
            QuickAnalysisPreviewVisualKind.Highlight when command is { } highlight &&
                QuickAnalysisConditionalFormatPresetPlanner.TryResolve(highlight, out var highlightPreset) => highlightPreset,
            _ => null
        };
        if (preset is null)
            return null;

        var rule = ConditionalFormatPresetFactory.BuildRule(preset.Value, range);
        var values = new List<double>();
        Dictionary<string, ulong>? counts = rule.RuleType == CfRuleType.DuplicateValues
            ? new(StringComparer.OrdinalIgnoreCase) : null;
        ulong populated = 0;
        foreach (var address in sheet.EnumerateValueBearingCells().Where(range.Contains))
        {
            var value = sheet.GetValue(address);
            if (TryGetNumber(value, out var number))
                values.Add(number);
            if (counts is not null && value is not BlankValue)
            {
                var key = ViewportConditionalFormatEvaluator.GetDuplicateValueKey(value);
                counts[key] = counts.GetValueOrDefault(key) + 1;
                populated++;
            }
        }
        if (counts is not null)
        {
            // Empty cells contribute to the empty-text bucket, but are never highlighted themselves.
            var emptyCount = (ulong)range.RowCount * range.ColCount - populated;
            var key = ViewportConditionalFormatEvaluator.GetDuplicateValueKey(new TextValue(string.Empty));
            counts[key] = counts.GetValueOrDefault(key) + emptyCount;
        }
        return new QuickAnalysisConditionalPreview(rule, ConditionalFormatStatistics.FromValues(values), counts, sheet.IsRightToLeft, uses1904DateSystem);
    }

    /// <summary>The formatting applied to matching cells by the selected highlight preset.</summary>
    public CellStyle? HighlightStyle => _rule.FormatIfTrue?.Clone();

    public QuickAnalysisConditionalPreviewResult Evaluate(ScalarValue? value)
    {
        if (value is not null)
        {
            if (_rule.RuleType == CfRuleType.ContainsText)
                return new(HighlightMatches: ViewportConditionalFormatEvaluator.MatchesTextContains(_rule, value));
            if (_rule.RuleType == CfRuleType.DateOccurring)
                return new(HighlightMatches: ViewportConditionalFormatEvaluator.MatchesDateOccurring(_rule, value, DateTime.Today, _uses1904DateSystem));
            if (_rule.RuleType == CfRuleType.DuplicateValues && value is not BlankValue && _valueCounts is not null)
                return new(HighlightMatches: _valueCounts.GetValueOrDefault(
                    ViewportConditionalFormatEvaluator.GetDuplicateValueKey(value)) > 1);
        }
        if (!TryGetNumber(value, out var number))
            return default;
        return _rule.RuleType switch
        {
            CfRuleType.DataBar => new(DataBar: ConditionalFormatEvaluator.EvaluateDataBar(_rule, number, _statistics, sheetRightToLeft: _sheetRightToLeft)),
            CfRuleType.ColorScale => new(ColorScale: ConditionalFormatEvaluator.EvaluateColorScale(_rule, number, _statistics)),
            CfRuleType.IconSet => new(IconSet: ConditionalFormatEvaluator.EvaluateIconSet(_rule, number, _statistics)),
            CfRuleType.CellValue => new(HighlightMatches: ConditionalFormatEvaluator.MatchesCellValueNumeric(_rule, number)),
            CfRuleType.Top10 when _statistics.Count > 0 =>
                new(HighlightMatches: MatchesRank(number)),
            CfRuleType.AboveAverage => new(HighlightMatches: ConditionalFormatEvaluator.MatchesAboveBelowAverage(_rule, number, _statistics)),
            _ => default
        };
    }

    private bool MatchesRank(double number)
    {
        var count = _statistics.Count;
        var rank = _rule.TopBottomPercent ? (int)Math.Floor(count * Math.Max(1, _rule.TopBottomRank) / 100d) : _rule.TopBottomRank;
        rank = Math.Clamp(rank, 1, count);
        var cutoff = _statistics.SortedValues[_rule.AboveAverage ? count - rank : rank - 1];
        return _rule.AboveAverage ? number >= cutoff : number <= cutoff;
    }

    private static bool TryGetNumber(ScalarValue? value, out double number)
    {
        number = value switch
        {
            NumberValue numeric => numeric.Value,
            DateTimeValue date => date.Value,
            _ => double.NaN
        };
        return double.IsFinite(number);
    }
}

public readonly record struct QuickAnalysisConditionalPreviewResult(
    DataBarLayout? DataBar = null, ColorScaleResult? ColorScale = null, IconSetResult? IconSet = null, bool HighlightMatches = false);
