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
    bool? Bold,
    bool? Italic,
    bool? Underline,
    string? NumberFormat,
    CellBorder BorderTop,
    CellBorder BorderRight,
    CellBorder BorderBottom,
    CellBorder BorderLeft,
    bool? Strikethrough = null);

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
    private const long DenseScanLimit = 10_000;

    private readonly Sheet _sheet;
    private readonly Workbook _workbook;
    private readonly IReadOnlyList<ConditionalFormat> _rulesByPriority;
    private readonly Dictionary<ConditionalFormat, ConditionalFormatStatistics> _statisticsCache =
        new(ReferenceEqualityComparer.Instance);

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
        DataBarLayout? dataBar = null;
        IconSetResult? iconSet = null;
        var iconSetResolved = false;

        // Bold/Italic/Underline/Strikethrough use "first (highest-priority) rule that explicitly decided this
        // attribute wins" -- the same tri-state semantics ViewportConditionalFormatEvaluator.
        // StackDifferentialStyle applies via its DxfBold/DxfItalic/DxfUnderline-aware EffectiveToggle
        // -- instead of naive OR-across-all-matching-rules, which would let a lower-priority rule's
        // explicit "on" silently override a higher-priority rule's explicit "off". Tracked separately
        // retained as tri-state values in ConditionalFormatStylePlan so explicit false remains
        // distinct from an attribute no conditional format decided.
        bool? decidedBold = null;
        bool? decidedItalic = null;
        bool? decidedUnderline = null;
        bool? decidedStrikethrough = null;

        for (var i = 0; i < _rulesByPriority.Count; i++)
        {
            var rule = _rulesByPriority[i];
            if (!rule.Contains(address))
                continue;

            var conditionMet = EvaluateRule(
                rule, address, value, out var ruleStyle, out var ruleDataBar, out var ruleIconSet,
                out var ruleDecidedBold, out var ruleDecidedItalic, out var ruleDecidedUnderline,
                out var ruleDecidedStrikethrough);

            if (ruleStyle is { } matchedStyle)
                style = style is { } accumulated ? StackStyle(accumulated, matchedStyle) : matchedStyle;
            decidedBold ??= ruleDecidedBold;
            decidedItalic ??= ruleDecidedItalic;
            decidedUnderline ??= ruleDecidedUnderline;
            decidedStrikethrough ??= ruleDecidedStrikethrough;
            if (dataBar is null && ruleDataBar is { } matchedDataBar)
                dataBar = matchedDataBar;
            // The first applicable icon-set rule decides the icon slot even when its resolved
            // bucket is intentionally empty (No Cell Icon) or has an unusable threshold. Otherwise
            // a lower-priority icon rule could leak through when the interactive grid shows none.
            if (!iconSetResolved && rule.RuleType == CfRuleType.IconSet && conditionMet)
            {
                iconSet = ruleIconSet;
                iconSetResolved = true;
            }

            if (conditionMet && rule.StopIfTrue)
                break;
        }

        // Materialize the first explicit font-toggle decision onto the style plan. Keep null when no
        // matched rule decided an attribute so print/PDF renderers preserve the base cell formatting.
        if (style is { } finalStyle)
        {
            style = finalStyle with
            {
                Bold = decidedBold,
                Italic = decidedItalic,
                Underline = decidedUnderline,
                Strikethrough = decidedStrikethrough,
            };
        }

        return new ConditionalFormatCellPlan(style, dataBar, iconSet);
    }

    private bool EvaluateRule(
        ConditionalFormat rule,
        CellAddress address,
        ScalarValue value,
        out ConditionalFormatStylePlan? style,
        out DataBarLayout? dataBar,
        out IconSetResult? iconSet,
        out bool? decidedBold,
        out bool? decidedItalic,
        out bool? decidedUnderline,
        out bool? decidedStrikethrough)
    {
        style = null;
        dataBar = null;
        iconSet = null;
        decidedBold = null;
        decidedItalic = null;
        decidedUnderline = null;
        decidedStrikethrough = null;

        switch (rule.RuleType)
        {
            case CfRuleType.ColorScale:
            {
                if (!TryGetNumeric(value, out var numeric))
                    return false;

                TryGetColorScaleThresholds(rule, address, out var min, out var mid, out var max);
                var scale = ConditionalFormatEvaluator.EvaluateColorScale(
                    rule, numeric, GetStatistics(rule), min, mid, max);
                if (scale is null)
                    return false;

                style = new ConditionalFormatStylePlan(
                    scale.Value.Fill.ToCellColor(),
                    null,
                    null,
                    null,
                    null,
                    null,
                    default,
                    default,
                    default,
                    default);
                return true;
            }
            case CfRuleType.CellValue:
            {
                if (!TryGetNumeric(value, out var numeric) ||
                    !ConditionalFormatEvaluator.MatchesCellValueNumeric(rule, numeric))
                {
                    return false;
                }

                if (rule.FormatIfTrue is { } formatIfTrue)
                    style = ExtractStyle(formatIfTrue, out decidedBold, out decidedItalic, out decidedUnderline, out decidedStrikethrough);
                return true;
            }
            case CfRuleType.AboveAverage:
            {
                if (!TryGetNumeric(value, out var numeric) ||
                    !ConditionalFormatEvaluator.MatchesAboveBelowAverage(rule, numeric, GetStatistics(rule)))
                {
                    return false;
                }

                if (rule.FormatIfTrue is { } formatIfTrue)
                    style = ExtractStyle(formatIfTrue, out decidedBold, out decidedItalic, out decidedUnderline, out decidedStrikethrough);
                return true;
            }
            case CfRuleType.DataBar:
            {
                if (!TryGetNumeric(value, out var numeric))
                    return false;

                // A finite numeric value matches even when invalid thresholds produce no bar. This
                // matters for StopIfTrue and mirrors the interactive evaluator.
                TryGetDataBarThresholds(rule, address, out var min, out var max);
                dataBar = ConditionalFormatEvaluator.EvaluateDataBar(rule, numeric, GetStatistics(rule), min, max);
                if (dataBar is { } resolvedDataBar && IsRightToLeftDataBar(rule))
                {
                    // The screen evaluator mirrors data-bar fractions for an explicit RTL rule or
                    // Context on an RTL-authored sheet. Print/PDF use the same normalized fractions,
                    // so mirror the resolved geometry before it enters the renderer-neutral model.
                    dataBar = resolvedDataBar with
                    {
                        StartFraction = 1d - resolvedDataBar.EndFraction,
                        EndFraction = 1d - resolvedDataBar.StartFraction,
                        AxisFraction = resolvedDataBar.AxisFraction is > 0d and < 1d
                            ? 1d - resolvedDataBar.AxisFraction
                            : resolvedDataBar.AxisFraction,
                    };
                }
                return true;
            }
            case CfRuleType.IconSet:
            {
                if (!TryGetNumeric(value, out var numeric))
                    return false;

                TryGetIconSetThresholds(rule, address, out var thresholdOverrides);
                iconSet = ConditionalFormatEvaluator.EvaluateIconSet(
                    rule, numeric, GetStatistics(rule), thresholdOverrides);
                if (iconSet is { } resolved && rule.IconOverrides.Count == resolved.IconCount)
                {
                    // The grid resolves per-bucket custom icons after applying reverse order. The
                    // shared evaluator has already reversed BucketIndex, so the same bucket index
                    // selects the override. "NoIcons" is a deliberate empty result, not a fallback
                    // to the rule's original glyph.
                    var iconOverride = rule.IconOverrides[resolved.BucketIndex];
                    if (string.Equals(iconOverride.IconSet, "NoIcons", StringComparison.OrdinalIgnoreCase))
                    {
                        iconSet = null;
                    }
                    else
                    {
                        var overrideCount = ConditionalFormatEvaluationMath.GetIconSetCount(iconOverride.IconSet);
                        iconSet = new IconSetResult(
                            iconOverride.IconSet,
                            iconOverride.IconId,
                            overrideCount,
                            resolved.ShowValue);
                    }
                }
                return true;
            }
            // Formula, Top10, Duplicate/Unique Values, the four text rules, DateOccurring, and
            // Blanks/Errors/NoBlanks/NoErrors are all style-only (never icon set or data bar) rule
            // types. Rather than re-implementing their condition logic a second time here (which
            // previously fell into the `default: return false` branch below and silently dropped
            // these rule types from print/PDF), delegate the match to the same
            // ViewportConditionalFormatEvaluator.MatchesRuleCondition the screen renderer uses --
            // including its Formula-rule matcher (ViewportService.MatchesFormula) -- so print/PDF
            // and the on-screen grid can never drift apart on what these rules match.
            case CfRuleType.Formula:
            case CfRuleType.Top10:
            case CfRuleType.DuplicateValues:
            case CfRuleType.UniqueValues:
            case CfRuleType.ContainsText:
            case CfRuleType.NotContainsText:
            case CfRuleType.BeginsWith:
            case CfRuleType.EndsWith:
            case CfRuleType.DateOccurring:
            case CfRuleType.Blanks:
            case CfRuleType.NoBlanks:
            case CfRuleType.Errors:
            case CfRuleType.NoErrors:
            {
                var matched = ViewportConditionalFormatEvaluator.MatchesRuleCondition(
                    rule, _sheet, address, value, _workbook, _cfContext, ViewportService.MatchesFormula, out _);
                if (!matched)
                    return false;

                if (rule.FormatIfTrue is { } formatIfTrue)
                    style = ExtractStyle(formatIfTrue, out decidedBold, out decidedItalic, out decidedUnderline, out decidedStrikethrough);
                return true;
            }
            default:
                return false;
        }
    }

    private ConditionalFormatStatistics GetStatistics(ConditionalFormat rule)
    {
        if (_statisticsCache.TryGetValue(rule, out var cached))
            return cached;

        var statistics = ConditionalFormatStatistics.FromValues(EnumerateNumericValues(rule));
        _statisticsCache[rule] = statistics;
        return statistics;
    }

    private bool TryGetColorScaleThresholds(
        ConditionalFormat rule,
        CellAddress address,
        out double? min,
        out double? mid,
        out double? max)
    {
        min = null;
        mid = null;
        max = null;

        if (_cfContext.ColorScaleThresholds.TryGetValue(rule, out var cached))
        {
            min = cached.Min;
            max = cached.Max;
            mid = cached.Mid;
            return true;
        }

        if (!_cfContext.Aggregates.TryGetValue(rule, out var aggregate))
            return false;

        if (!TryResolveRenderThreshold(
                rule, address, aggregate, CfThresholdFormulaSlot.ColorScaleMin,
                rule.MinThresholdType, rule.MinThresholdValue, out var resolvedMin) ||
            !TryResolveRenderThreshold(
                rule, address, aggregate, CfThresholdFormulaSlot.ColorScaleMax,
                rule.MaxThresholdType, rule.MaxThresholdValue, out var resolvedMax))
        {
            return false;
        }

        min = resolvedMin;
        max = resolvedMax;
        if (rule.UseThreeColorScale &&
            TryResolveRenderThreshold(
                rule, address, aggregate, CfThresholdFormulaSlot.ColorScaleMid,
                rule.MidThresholdType, rule.MidThresholdValue, out var resolvedMid))
        {
            mid = Math.Clamp(resolvedMid, resolvedMin, resolvedMax);
        }

        return true;
    }

    private bool TryGetDataBarThresholds(
        ConditionalFormat rule,
        CellAddress address,
        out double? min,
        out double? max)
    {
        min = null;
        max = null;
        if (!_cfContext.Aggregates.TryGetValue(rule, out var aggregate) ||
            !TryResolveRenderThreshold(
                rule, address, aggregate, CfThresholdFormulaSlot.DataBarMin,
                rule.DataBarMinThresholdType, rule.DataBarMinThresholdValue, out var resolvedMin) ||
            !TryResolveRenderThreshold(
                rule, address, aggregate, CfThresholdFormulaSlot.DataBarMax,
                rule.DataBarMaxThresholdType, rule.DataBarMaxThresholdValue, out var resolvedMax))
        {
            return false;
        }

        min = resolvedMin;
        max = resolvedMax;
        return true;
    }

    private bool TryGetIconSetThresholds(
        ConditionalFormat rule,
        CellAddress address,
        out IReadOnlyList<double>? thresholds)
    {
        thresholds = null;
        if (_cfContext.IconSetThresholds.TryGetValue(rule, out var cached))
        {
            thresholds = cached.Values;
            return true;
        }

        var iconCount = ConditionalFormatEvaluationMath.GetIconSetCount(rule.IconSetStyle);
        var thresholdStartIndex = ConditionalFormatEvaluationMath.GetIconSetThresholdStartIndex(
            rule.IconSetThresholds.Count,
            iconCount);
        var thresholdCount = iconCount - 1;
        if (rule.IconSetThresholds.Count - thresholdStartIndex < thresholdCount ||
            !_cfContext.Aggregates.TryGetValue(rule, out var aggregate))
        {
            return false;
        }

        var resolvedThresholds = new double[thresholdCount];
        for (var i = 0; i < thresholdCount; i++)
        {
            var sourceIndex = thresholdStartIndex + i;
            var threshold = rule.IconSetThresholds[sourceIndex];
            if (!TryResolveRenderThreshold(
                    rule, address, aggregate, CfThresholdFormulaSlot.IconSet,
                    threshold.Type, threshold.Value, out resolvedThresholds[i], sourceIndex))
            {
                return false;
            }
        }

        thresholds = resolvedThresholds;
        return true;
    }

    private bool TryResolveRenderThreshold(
        ConditionalFormat rule,
        CellAddress address,
        CfAggregateCache aggregate,
        CfThresholdFormulaSlot slot,
        CfThresholdType type,
        string? text,
        out double value,
        int index = -1) =>
        ViewportConditionalFormatEvaluator.TryResolveThreshold(
            type,
            text,
            aggregate,
            _sheet,
            _workbook,
            address,
            rule.AppliesTo.Start,
            ViewportConditionalFormatEvaluator.GetStaticThresholdFormulaValue(_cfContext, rule, slot, index),
            ViewportConditionalFormatEvaluator.GetThresholdFormula(_cfContext, rule, slot, index),
            out value);

    private IEnumerable<double> EnumerateNumericValues(ConditionalFormat rule)
    {
        var ranges = rule.AllRanges.ToList();
        var seen = ranges.Count > 1 ? new HashSet<CellAddress>() : null;

        foreach (var range in ranges)
        {
            if (range.CellCount <= DenseScanLimit)
            {
                foreach (var address in range.AllCells())
                {
                    if (seen is not null && !seen.Add(address))
                        continue;
                    if (TryGetNumeric(_sheet.GetValue(address), out var numeric))
                        yield return numeric;
                }

                continue;
            }

            foreach (var (address, cell) in _sheet.EnumerateCells())
            {
                if (!range.Contains(address))
                    continue;
                if (seen is not null && !seen.Add(address))
                    continue;
                if (TryGetNumeric(cell.Value, out var numeric))
                    yield return numeric;
            }
        }
    }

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
        out bool? decidedUnderline,
        out bool? decidedStrikethrough)
    {
        // Resolve the dxf's tri-state Bold/Italic/Underline decision exactly like
        // ViewportConditionalFormatEvaluator.EffectiveToggle: style.DxfBold/DxfItalic/DxfUnderline
        // (populated by XlsxDifferentialStyleReader) win when the dxf explicitly set the attribute --
        // including an explicit "off" -- otherwise fall back to treating a plain `true` as an implicit
        // "on" and `false` as "not specified" (the convention every non-dxf CF style producer uses).
        decidedBold = EffectiveToggle(style.DxfBold, style.Bold);
        decidedItalic = EffectiveToggle(style.DxfItalic, style.Italic);
        decidedUnderline = EffectiveToggle(style.DxfUnderline, style.Underline);
        decidedStrikethrough = EffectiveToggle(style.DxfStrikethrough, style.Strikethrough);

        var fillColor = style.FillColor.HasValue || style.FillThemeColor is not null
            ? style.ResolveFillColor(_workbook.Theme)
            : (CellColor?)null;
        var fontColor = style.DxfFontColor.HasValue ||
            style.FontThemeColor is not null ||
            style.FontColor != CellColor.Black
                ? style.ResolveFontColor(_workbook.Theme)
                : (CellColor?)null;

        return new(
            fillColor,
            fontColor,
            decidedBold,
            decidedItalic,
            decidedUnderline,
            // Mirrors ViewportConditionalFormatEvaluator.MergeStyles: a dxf number format only counts
            // as an override when it's explicitly set to something other than "General".
            !string.IsNullOrEmpty(style.NumberFormat) &&
            !string.Equals(style.NumberFormat, "General", StringComparison.OrdinalIgnoreCase)
                ? style.NumberFormat
                : null,
            style.BorderTop,
            style.BorderRight,
            style.BorderBottom,
            style.BorderLeft,
            decidedStrikethrough);
    }

    /// <summary>
    /// Resolves a CF dxf's tri-state decision for one of the Bold/Italic/Underline toggles. Mirrors
    /// ViewportConditionalFormatEvaluator.EffectiveToggle so print/PDF and the on-screen grid can never
    /// drift apart on what counts as "explicitly decided" versus "not specified".
    /// </summary>
    private static bool? EffectiveToggle(bool? dxfValue, bool plainValue) =>
        dxfValue ?? (plainValue ? true : null);

    private bool IsRightToLeftDataBar(ConditionalFormat rule) =>
        string.Equals(rule.DataBarDirection, "rightToLeft", StringComparison.OrdinalIgnoreCase) ||
        (_sheet.IsRightToLeft && !string.Equals(rule.DataBarDirection, "leftToRight", StringComparison.OrdinalIgnoreCase));

    private static ConditionalFormatStylePlan StackStyle(
        ConditionalFormatStylePlan accumulated,
        ConditionalFormatStylePlan next) =>
        new(
            accumulated.FillColor ?? next.FillColor,
            accumulated.FontColor ?? next.FontColor,
            accumulated.Bold ?? next.Bold,
            accumulated.Italic ?? next.Italic,
            accumulated.Underline ?? next.Underline,
            // First matching (highest-priority) rule that specifies a number format wins, matching
            // ViewportConditionalFormatEvaluator.StackDifferentialStyle's "first matching rule wins"
            // semantics for the on-screen grid.
            accumulated.NumberFormat ?? next.NumberFormat,
            accumulated.BorderTop.Style != BorderStyle.None ? accumulated.BorderTop : next.BorderTop,
            accumulated.BorderRight.Style != BorderStyle.None ? accumulated.BorderRight : next.BorderRight,
            accumulated.BorderBottom.Style != BorderStyle.None ? accumulated.BorderBottom : next.BorderBottom,
            accumulated.BorderLeft.Style != BorderStyle.None ? accumulated.BorderLeft : next.BorderLeft,
            accumulated.Strikethrough ?? next.Strikethrough);

    private static bool TryGetNumeric(ScalarValue value, out double result)
    {
        switch (value)
        {
            case NumberValue number:
                result = number.Value;
                return double.IsFinite(result);
            case DateTimeValue date:
                result = date.Value;
                return double.IsFinite(result);
            default:
                result = 0;
                return false;
        }
    }
}
