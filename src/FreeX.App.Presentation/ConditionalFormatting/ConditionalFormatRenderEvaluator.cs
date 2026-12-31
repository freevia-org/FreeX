using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.ConditionalFormatting;

/// <summary>
/// Portable differential style produced by matched conditional-format rules. Properties are already
/// stacked in rule-priority order, with the first rule to set a color winning.
/// </summary>
public readonly record struct ConditionalFormatStylePlan(
    CellColor? FillColor,
    CellColor? FontColor,
    bool Bold,
    bool Italic,
    bool Underline,
    string? NumberFormat,
    CellBorder BorderTop,
    CellBorder BorderRight,
    CellBorder BorderBottom,
    CellBorder BorderLeft)
{
    public CellBorder BorderDiagonalDown { get; init; }
    public CellBorder BorderDiagonalUp { get; init; }

    /// <summary>Explicit CF bold decision; null leaves the base cell's bold state unchanged.</summary>
    public bool? BoldOverride { get; init; }

    /// <summary>Explicit CF italic decision; null leaves the base cell's italic state unchanged.</summary>
    public bool? ItalicOverride { get; init; }

    /// <summary>Explicit CF underline decision; null leaves the base cell's underline unchanged.</summary>
    public bool? UnderlineOverride { get; init; }
    public bool? StrikethroughOverride { get; init; }
}

/// <summary>Renderer-neutral conditional-format result for one worksheet cell.</summary>
public readonly record struct ConditionalFormatCellPlan(
    ConditionalFormatStylePlan? Style,
    DataBarLayout? DataBar,
    IconSetResult? IconSet);

/// <summary>
/// Evaluates the portable subset of worksheet conditional formatting used by print preview and PDF.
/// One instance owns the priority ordering and lazy range-statistics cache for a sheet render pass.
/// </summary>
public sealed class ConditionalFormatRenderEvaluator
{
    private readonly Sheet _sheet;
    private readonly Workbook _workbook;
    private readonly IReadOnlyList<ConditionalFormat> _rulesByPriority;
    private readonly bool _hasDataBars;

    // Backs Formula/Top10/Duplicate/Unique/text/date/blank/error rule evaluation: these delegate to
    // ViewportConditionalFormatEvaluator.MatchesRuleCondition (the same condition logic the screen
    // renderer uses via ViewportService) instead of a second, independently-maintained
    // implementation. Built once per evaluator instance -- i.e. once per sheet render pass, matching
    // this evaluator's existing per-sheet statistics cache lifetime.
    private readonly CfEvaluationContext _cfContext;

    public ConditionalFormatRenderEvaluator(Sheet sheet, Workbook workbook)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(workbook);

        _sheet = sheet;
        _workbook = workbook;
        _rulesByPriority = OrderRulesByPriority(sheet.ConditionalFormats);
        _hasDataBars = _rulesByPriority.Any(rule => rule.RuleType == CfRuleType.DataBar);
        _cfContext = ViewportConditionalFormatEvaluator.BuildContext(sheet, workbook);
    }

    public bool HasRules => _rulesByPriority.Count > 0;

    /// <summary>
    /// Evaluates applicable rules in Excel priority order. Style properties stack with first-property-
    /// wins semantics; only the first data bar and icon set are retained. A matching StopIfTrue rule
    /// prevents all lower-priority rules from contributing.
    /// </summary>
    public ConditionalFormatCellPlan Evaluate(CellAddress address, ScalarValue value)
    {
        ArgumentNullException.ThrowIfNull(value);

        ConditionalFormatStylePlan? style = null;
        var dataBar = _hasDataBars ? ToDataBarLayout(ViewportConditionalFormatEvaluator.EvaluateDataBar(
            _sheet, address, value, _workbook, _cfContext, ViewportService.MatchesFormula)) : null;
        var iconSet = _cfContext.IconRulesByPriority.Count > 0 ? ToIconSetResult(ViewportService.EvaluateConditionalIcon(
            _sheet, address, value, _workbook, _cfContext)) : null;

        // Bold/Italic/Underline use "first (highest-priority) rule that explicitly decided this
        // attribute wins" -- the same tri-state semantics ViewportConditionalFormatEvaluator.
        // StackDifferentialStyle applies via its DxfBold/DxfItalic/DxfUnderline-aware EffectiveToggle
        // -- instead of naive OR-across-all-matching-rules, which would let a lower-priority rule's
        // explicit "on" silently override a higher-priority rule's explicit "off". Tracked separately
        // from `style` because ConditionalFormatStylePlan's Bold/Italic/Underline fields are plain
        // bool and can't themselves distinguish "explicitly off" from "not decided by this rule".
        bool? decidedBold = null;
        bool? decidedItalic = null;
        bool? decidedUnderline = null;
        bool? decidedStrikethrough = null;

        for (var i = 0; i < _rulesByPriority.Count; i++)
        {
            var rule = _rulesByPriority[i];
            if (!rule.Contains(address))
                continue;

            var conditionMet = ViewportConditionalFormatEvaluator.MatchesRuleCondition(
                rule, _sheet, address, value, _workbook, _cfContext, ViewportService.MatchesFormula,
                out var colorScaleStyle);
            if (!conditionMet)
                continue;

            var matchedStyle = rule.RuleType == CfRuleType.ColorScale ? colorScaleStyle : rule.FormatIfTrue;
            if (matchedStyle is not null)
            {
                var plan = ExtractStyle(matchedStyle, out var ruleBold, out var ruleItalic, out var ruleUnderline);
                style = style is { } accumulated ? StackStyle(accumulated, plan) : plan;
                decidedBold ??= ruleBold;
                decidedItalic ??= ruleItalic;
                decidedUnderline ??= ruleUnderline;
                decidedStrikethrough ??= EffectiveToggle(matchedStyle.DxfStrikethrough, matchedStyle.Strikethrough);
            }

            if (rule.StopIfTrue)
                break;
        }

        // Keep the legacy bool projection while retaining explicit Bold/Italic decisions for
        // consumers that merge this differential plan onto a base cell style. In particular, an
        // explicit false must clear the base attribute, while null leaves that attribute unchanged.
        if (style is { } finalStyle)
        {
            style = finalStyle with
            {
                Bold = decidedBold ?? false,
                Italic = decidedItalic ?? false,
                Underline = decidedUnderline ?? false,
                BoldOverride = decidedBold,
                ItalicOverride = decidedItalic,
                UnderlineOverride = decidedUnderline,
                StrikethroughOverride = decidedStrikethrough,
            };
        }

        return new ConditionalFormatCellPlan(style, dataBar, iconSet);
    }

    private static DataBarLayout? ToDataBarLayout(ConditionalFormatDataBar? bar) =>
        bar is { } b ? new DataBarLayout(
            b.StartFraction, b.EndFraction, b.AxisFraction, b.IsNegative,
            PresentationRgb.FromRgbColor(b.FillColor), b.Gradient, b.Border, b.ShowValue,
            b.AxisColor is { } axis ? PresentationRgb.FromRgbColor(axis) : null,
            b.BorderColor is { } border ? PresentationRgb.FromRgbColor(border) : null,
            b.IsRightToLeft) : null;

    private static IconSetResult? ToIconSetResult(ConditionalFormatIcon? icon) =>
        icon is { } i ? new IconSetResult(i.Style, i.IconIndex, i.IconCount, i.ShowValue) : null;

    private static IReadOnlyList<ConditionalFormat> OrderRulesByPriority(IReadOnlyList<ConditionalFormat> rules)
    {
        if (rules.Count == 0)
            return [];

        var indexed = new (ConditionalFormat Rule, int Index)[rules.Count];
        for (var i = 0; i < rules.Count; i++)
            indexed[i] = (rules[i], i);

        Array.Sort(indexed, static (left, right) =>
        {
            var priorityOrder = left.Rule.Priority.CompareTo(right.Rule.Priority);
            return priorityOrder != 0 ? priorityOrder : left.Index.CompareTo(right.Index);
        });

        var ordered = new ConditionalFormat[indexed.Length];
        for (var i = 0; i < indexed.Length; i++)
            ordered[i] = indexed[i].Rule;
        return ordered;
    }

    private ConditionalFormatStylePlan ExtractStyle(
        CellStyle style,
        out bool? decidedBold,
        out bool? decidedItalic,
        out bool? decidedUnderline)
    {
        // Resolve the dxf's tri-state Bold/Italic/Underline decision exactly like
        // ViewportConditionalFormatEvaluator.EffectiveToggle: style.DxfBold/DxfItalic/DxfUnderline
        // (populated by XlsxDifferentialStyleReader) win when the dxf explicitly set the attribute --
        // including an explicit "off" -- otherwise fall back to treating a plain `true` as an implicit
        // "on" and `false` as "not specified" (the convention every non-dxf CF style producer uses).
        decidedBold = EffectiveToggle(style.DxfBold, style.Bold);
        decidedItalic = EffectiveToggle(style.DxfItalic, style.Italic);
        decidedUnderline = EffectiveToggle(style.DxfUnderline, style.Underline);

        return new(
            style.FillColor,
            style.DxfFontColor ?? (style.FontThemeColor is not null || style.FontColor != CellColor.Black
                ? style.ResolveFontColor(_workbook.Theme)
                : null),
            decidedBold ?? false,
            decidedItalic ?? false,
            decidedUnderline ?? false,
            // Mirrors ViewportConditionalFormatEvaluator.MergeStyles: a dxf number format only counts
            // as an override when it's explicitly set to something other than "General".
            !string.IsNullOrEmpty(style.NumberFormat) &&
            !string.Equals(style.NumberFormat, "General", StringComparison.OrdinalIgnoreCase)
                ? style.NumberFormat
                : null,
            style.BorderTop,
            style.BorderRight,
            style.BorderBottom,
            style.BorderLeft)
        {
            BorderDiagonalDown = style.BorderDiagonalDown,
            BorderDiagonalUp = style.BorderDiagonalUp,
        };
    }

    /// <summary>
    /// Resolves a CF dxf's tri-state decision for one of the Bold/Italic/Underline toggles. Mirrors
    /// ViewportConditionalFormatEvaluator.EffectiveToggle so print/PDF and the on-screen grid can never
    /// drift apart on what counts as "explicitly decided" versus "not specified".
    /// </summary>
    private static bool? EffectiveToggle(bool? dxfValue, bool plainValue) =>
        dxfValue ?? (plainValue ? true : null);

    private static ConditionalFormatStylePlan StackStyle(
        ConditionalFormatStylePlan accumulated,
        ConditionalFormatStylePlan next) =>
        new(
            accumulated.FillColor ?? next.FillColor,
            accumulated.FontColor ?? next.FontColor,
            // Bold/Italic/Underline here are provisional placeholders: Evaluate() overwrites them
            // unconditionally after the rule loop using its own decidedBold/decidedItalic/
            // decidedUnderline tri-state accumulation (first rule to explicitly decide wins), because
            // this struct's plain bool fields can't carry "explicitly off" through the stack on their
            // own. Do not rely on the values produced here.
            false,
            false,
            false,
            // First matching (highest-priority) rule that specifies a number format wins, matching
            // ViewportConditionalFormatEvaluator.StackDifferentialStyle's "first matching rule wins"
            // semantics for the on-screen grid.
            accumulated.NumberFormat ?? next.NumberFormat,
            accumulated.BorderTop.Style != BorderStyle.None ? accumulated.BorderTop : next.BorderTop,
            accumulated.BorderRight.Style != BorderStyle.None ? accumulated.BorderRight : next.BorderRight,
            accumulated.BorderBottom.Style != BorderStyle.None ? accumulated.BorderBottom : next.BorderBottom,
            accumulated.BorderLeft.Style != BorderStyle.None ? accumulated.BorderLeft : next.BorderLeft)
        {
            BorderDiagonalDown = accumulated.BorderDiagonalDown.Style != BorderStyle.None ? accumulated.BorderDiagonalDown : next.BorderDiagonalDown,
            BorderDiagonalUp = accumulated.BorderDiagonalUp.Style != BorderStyle.None ? accumulated.BorderDiagonalUp : next.BorderDiagonalUp,
        };

}
