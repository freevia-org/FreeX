using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.QuickAnalysis;

/// <summary>Evaluates the same preset that Quick Analysis applies, using the full selected range.</summary>
public sealed class QuickAnalysisConditionalPreview
{
    private readonly ConditionalFormat _rule;
    private readonly ConditionalFormatStatistics _statistics;

    private QuickAnalysisConditionalPreview(ConditionalFormat rule, ConditionalFormatStatistics statistics)
    {
        _rule = rule;
        _statistics = statistics;
    }

    public static QuickAnalysisConditionalPreview? Create(
        QuickAnalysisPreviewVisualKind kind, Sheet sheet, GridRange range,
        QuickAnalysisConditionalFormatCommand? command = null)
    {
        ConditionalFormatPreset? preset = kind switch
        {
            QuickAnalysisPreviewVisualKind.DataBars => ConditionalFormatPreset.DataBar,
            QuickAnalysisPreviewVisualKind.ColorScale => ConditionalFormatPreset.ColorScale,
            QuickAnalysisPreviewVisualKind.IconSet => ConditionalFormatPreset.IconSet,
            QuickAnalysisPreviewVisualKind.Highlight when command == QuickAnalysisConditionalFormatCommand.AboveAverage =>
                ConditionalFormatPreset.AboveAverage,
            QuickAnalysisPreviewVisualKind.Highlight when command == QuickAnalysisConditionalFormatCommand.BelowAverage =>
                ConditionalFormatPreset.BelowAverage,
            _ => null
        };
        if (preset is null)
            return null;

        var values = sheet.EnumerateValueBearingCells()
            .Where(range.Contains)
            .Select(address => TryGetNumber(sheet.GetValue(address), out var value) ? (double?)value : null)
            .OfType<double>();
        return new QuickAnalysisConditionalPreview(ConditionalFormatPresetFactory.BuildRule(preset.Value, range),
            ConditionalFormatStatistics.FromValues(values));
    }

    public QuickAnalysisConditionalPreviewResult Evaluate(ScalarValue? value)
    {
        if (!TryGetNumber(value, out var number))
            return default;
        return _rule.RuleType switch
        {
            CfRuleType.DataBar => new(DataBar: ConditionalFormatEvaluator.EvaluateDataBar(_rule, number, _statistics)),
            CfRuleType.ColorScale => new(ColorScale: ConditionalFormatEvaluator.EvaluateColorScale(_rule, number, _statistics)),
            CfRuleType.IconSet => new(IconSet: ConditionalFormatEvaluator.EvaluateIconSet(_rule, number, _statistics)),
            CfRuleType.AboveAverage => new(HighlightMatches: ConditionalFormatEvaluator.MatchesAboveBelowAverage(_rule, number, _statistics)),
            _ => default
        };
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
