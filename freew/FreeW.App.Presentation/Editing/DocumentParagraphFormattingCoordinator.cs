using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>
/// Owns paragraph-formatting decisions after a renderer has projected its native selection to captured paragraph sources.
/// </summary>
public sealed class DocumentParagraphFormattingCoordinator
{
    private readonly DocumentEditingSession _session;

    internal DocumentParagraphFormattingCoordinator(DocumentEditingSession session)
    {
        _session = session;
    }

    public bool SetBorderTargets(IReadOnlyList<ParagraphFormattingTarget> paragraphTargets, ParagraphBorder? border) =>
        Format(paragraphTargets, (target, formatting) => border is not null
            ? formatting with { BorderDefinition = border }
            : DocumentParagraphFormattingResolver.Resolve(_session.Document, target.Paragraph).Border is null
                ? formatting : formatting with { BorderDefinition = ParagraphBorder.Cleared });

    public bool ToggleBorderTargets(
        IReadOnlyList<ParagraphFormattingTarget> paragraphTargets,
        string colorHex = "#000000",
        double widthPt = 0.5)
    {
        var targets = ResolveTargets(paragraphTargets);
        if (targets.Count == 0)
            return false;

        var enable = targets.Any(index => index.Paragraph.Formatting.Border is null);
        var border = enable ? new ParagraphBorder(colorHex, widthPt) : null;
        return SetBorderTargets(targets, border);
    }

    public bool SetShadingTargets(
        IReadOnlyList<ParagraphFormattingTarget> paragraphTargets,
        string? colorHex,
        ShadingPattern pattern = ShadingPattern.Clear)
    {
        var normalizedColor = string.IsNullOrWhiteSpace(colorHex) ? null : colorHex;
        return Format(paragraphTargets, (target, formatting) =>
        {
            var effective = DocumentParagraphFormattingResolver.Resolve(_session.Document, target.Paragraph);
            if (normalizedColor is null)
                return effective.Shading is null || effective.Shading.IsNil ? formatting
                    : formatting with { Shading = ParagraphShading.Nil };
            return formatting with
            {
                Shading = (formatting.Shading ?? effective.Shading ?? new ParagraphShading()) with
                {
                    Background = WordParagraphColor.Literal(normalizedColor),
                    PatternToken = ShadingPatterns.ToToken(pattern),
                },
            };
        });
    }

    public bool ToggleShadingTargets(
        IReadOnlyList<ParagraphFormattingTarget> paragraphTargets,
        string? colorHex = "#FFF2CC")
    {
        var targets = ResolveTargets(paragraphTargets);
        if (targets.Count == 0)
            return false;

        var normalizedColor = string.IsNullOrWhiteSpace(colorHex) ? null : colorHex;
        var clear = normalizedColor is null
            || targets.All(index => string.Equals(
                index.Paragraph.Formatting.ShadingColorHex,
                normalizedColor,
                StringComparison.OrdinalIgnoreCase));
        return SetShadingTargets(targets, clear ? null : normalizedColor);
    }

    public bool ToggleKeepWithNextTargets(IReadOnlyList<ParagraphFormattingTarget> paragraphTargets) =>
        Toggle(
            paragraphTargets,
            formatting => formatting.KeepWithNext,
            (formatting, value) => formatting with { KeepWithNext = value, KeepWithNextIsSet = true }, resolveEffective: true);

    public bool ToggleKeepLinesTogetherTargets(IReadOnlyList<ParagraphFormattingTarget> paragraphTargets) =>
        Toggle(
            paragraphTargets,
            formatting => formatting.KeepLinesTogether,
            (formatting, value) => formatting with { KeepLinesTogether = value, KeepLinesTogetherIsSet = true }, resolveEffective: true);

    public bool ToggleWidowControlTargets(IReadOnlyList<ParagraphFormattingTarget> paragraphTargets) =>
        Toggle(
            paragraphTargets,
            formatting => formatting.WidowControl,
            (formatting, value) => formatting with
            {
                WidowControl = value,
                WidowControlIsSet = true,
            });

    /// <summary>
    /// Toggles one list kind across the complete renderer-projected paragraph selection.
    /// A mixed selection becomes uniformly listed; a selection already using the requested
    /// kind becomes plain paragraphs. Removing list formatting also clears list-only state.
    /// </summary>
    public bool ToggleListKindTargets(IReadOnlyList<ParagraphFormattingTarget> paragraphTargets, ListKind kind)
    {
        if (kind is ListKind.None)
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "A concrete list kind is required.");

        var targets = ResolveTargets(paragraphTargets);
        if (targets.Count == 0)
            return false;

        var enable = targets.Any(index =>
            index.Paragraph.Formatting.ListKind != kind);

        // Turning a plain Number list on is the only gesture that ever creates one, so it is also
        // the only place that can tell a brand-new list apart from one being resumed. When the
        // paragraph immediately before this selection is not already a Number list, this is a new,
        // unrelated list and must restart its counter at 1 -- otherwise it silently keeps counting
        // from whatever earlier list last left off, with no UI anywhere to correct it (see
        // ListRestartCounter / DocumentListMarkerSequencePlanner, which already honor an explicit
        // ListStartOverride for Number lists once one is set). Only the first paragraph of the
        // newly-enabled run carries the restart marker: the planner reads ListStartOverride per
        // paragraph, so marking every paragraph would split the run into one-item lists.
        var restartTarget = enable && kind == ListKind.Number && !ContinuesAdjacentNumberList(targets)
            ? targets.OrderBy(target => target.Ordinal).First()
            : null;

        var pending = new Queue<ParagraphFormattingTarget>(targets);
        return Format(targets, formatting =>
        {
            var index = pending.Dequeue();
            // Imported flat markers can remain dormant while a paragraph uses a multilevel list.
            // Switching a listed paragraph to a different flat kind must not revive that metadata.
            // Keep compatible authored markers, plain-paragraph dormancy and toggle-off semantics.
            var convertFlatMarker = (formatting.ListKind is ListKind.Bullet or ListKind.Number or ListKind.MultiLevel)
                && (kind is ListKind.Bullet or ListKind.Number) && formatting.ListKind != kind;
            return enable
                ? formatting with
                {
                    ListKind = kind,
                    ListStartOverride = formatting.ListKind == kind
                        ? formatting.ListStartOverride
                        : index == restartTarget ? 1 : null,
                    ListMarkerText = convertFlatMarker ? null : formatting.ListMarkerText,
                    ListNumberFormat = convertFlatMarker ? ListNumberFormat.Decimal : formatting.ListNumberFormat,
                }
                : formatting with
                {
                    ListKind = ListKind.None,
                    ListLevel = 0,
                    ListStartOverride = null,
                };
        });
    }

    /// <summary>
    /// True when the paragraph immediately preceding this selection is already a Number list --
    /// i.e. this toggle extends that existing list rather than starting an unrelated new one.
    /// </summary>
    private bool ContinuesAdjacentNumberList(IReadOnlyList<ParagraphFormattingTarget> targets)
    {
        return targets.OrderBy(target => target.Ordinal).First().ContinuesNumberList;
    }

    public bool SetLineSpacingTargets(IReadOnlyList<ParagraphFormattingTarget> paragraphTargets, double multiplier) =>
        SetLineSpacingTargets(paragraphTargets, LineSpacingRule.Multiple, multiplier);

    public bool SetLineSpacingTargets(
        IReadOnlyList<ParagraphFormattingTarget> paragraphTargets,
        LineSpacingRule rule,
        double value) =>
        Format(paragraphTargets, formatting => rule == LineSpacingRule.Multiple
            ? formatting with
            {
                LineRule = rule,
                LineSpacing = Math.Max(0.5, value),
                LineSpacingIsSet = true,
            }
            : formatting with
            {
                LineRule = rule,
                LineHeightPt = Math.Max(1, value),
                LineSpacingIsSet = true,
            });

    public bool SetTabStopsTargets(IReadOnlyList<ParagraphFormattingTarget> paragraphTargets, IReadOnlyList<TabStop> tabStops)
    {
        ArgumentNullException.ThrowIfNull(tabStops);
        var normalized = tabStops.ToArray();
        return Format(paragraphTargets, formatting => formatting with { TabStops = normalized });
    }

    public bool ApplyDialogFormattingTargets(
        IReadOnlyList<ParagraphFormattingTarget> paragraphTargets,
        TextAlignment alignment,
        double indentLeftPt,
        double indentRightPt,
        double firstLineIndentPt,
        double spaceBeforePt,
        double spaceAfterPt,
        LineSpacingRule lineRule,
        double lineSpacingValue) =>
        Format(paragraphTargets, (target, formatting) =>
        {
            var updated = formatting with
            {
                Alignment = alignment,
                IndentLeftPt = Math.Max(0, indentLeftPt),
                IndentRightPt = Math.Max(0, indentRightPt),
                FirstLineIndentPt = firstLineIndentPt,
                IndentLeftIsSet = true,
                IndentRightIsSet = true,
                FirstLineIndentIsSet = true,
                SpaceBeforePt = Math.Max(0, spaceBeforePt),
                SpaceAfterPt = Math.Max(0, spaceAfterPt),
                SpaceBeforeIsSet = true,
                SpaceAfterIsSet = true,
                LineSpacingIsSet = true,
            };
            updated = MapDialogIndentation(target, updated, indentLeftPt, indentRightPt);
            return lineRule == LineSpacingRule.Multiple
                ? updated with
                {
                    LineRule = lineRule,
                    LineSpacing = Math.Max(0.5, lineSpacingValue),
                }
                : updated with
                {
                    LineRule = lineRule,
                    LineHeightPt = Math.Max(1, lineSpacingValue),
                };
        });

    public bool ApplyDialogFormattingTargets(
        IReadOnlyList<ParagraphFormattingTarget> paragraphTargets,
        double indentLeftPt,
        double indentRightPt,
        double firstLineIndentPt,
        double spaceBeforePt,
        double spaceAfterPt,
        double lineSpacing,
        bool keepWithNext,
        bool keepLinesTogether,
        bool widowControl,
        bool pageBreakBefore,
        bool suppressAutoHyphens,
        bool suppressLineNumbers,
        bool contextualSpacing,
        ParagraphBreaksDialogIntent? intent = null) =>
        Format(paragraphTargets, (target, formatting) => MapDialogIndentation(target,
            ParagraphBreaksDialogPlanner.ApplyResult(formatting,
                new ParagraphBreaksDialogResult(indentLeftPt, indentRightPt, firstLineIndentPt, spaceBeforePt,
                    spaceAfterPt, lineSpacing, keepWithNext, keepLinesTogether, widowControl, pageBreakBefore,
                    suppressAutoHyphens, suppressLineNumbers, contextualSpacing) { Intent = intent }), indentLeftPt, indentRightPt, intent));

    private ParagraphFormatting MapDialogIndentation(ParagraphFormattingTarget target, ParagraphFormatting updated, double left, double right, ParagraphBreaksDialogIntent? intent = null)
    {
        var setLeft = intent?.Applies(ParagraphBreaksDialogEdits.Left) ?? true;
        var setRight = intent?.Applies(ParagraphBreaksDialogEdits.Right) ?? true;
        if (!setLeft && !setRight) return updated;
        var effective = DocumentParagraphFormattingResolver.Resolve(_session.Document, target.Paragraph);
        return effective.LogicalIndents is null ? updated
            : ParagraphLogicalIndents.WithPhysicalEdit(updated, effective.Rtl, Math.Max(0, left), Math.Max(0, right), setLeft, setRight);
    }

    private bool Toggle(
        IReadOnlyList<ParagraphFormattingTarget> paragraphTargets,
        Func<ParagraphFormatting, bool> isSet,
        Func<ParagraphFormatting, bool, ParagraphFormatting> set, bool resolveEffective = false)
    {
        var targets = ResolveTargets(paragraphTargets);
        if (targets.Count == 0)
            return false;

        var value = targets.Any(target => !isSet(resolveEffective
            ? DocumentParagraphFormattingResolver.Resolve(_session.Document, target.Paragraph) : target.Paragraph.Formatting));
        return Format(targets, formatting => set(formatting, value));
    }

    private bool Format(
        IReadOnlyList<ParagraphFormattingTarget> paragraphTargets,
        Func<ParagraphFormatting, ParagraphFormatting> transform) =>
        _session.FormatParagraphTargets(ResolveTargets(paragraphTargets), transform);

    private bool Format(IReadOnlyList<ParagraphFormattingTarget> paragraphTargets,
        Func<ParagraphFormattingTarget, ParagraphFormatting, ParagraphFormatting> transform) =>
        _session.FormatParagraphTargets(ResolveTargets(paragraphTargets), transform);

    private static IReadOnlyList<ParagraphFormattingTarget> ResolveTargets(IReadOnlyList<ParagraphFormattingTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        return targets.Any(target => !target.CanFormat) ? [] : targets.DistinctBy(target => target.Paragraph).ToArray();
    }

    private IReadOnlyList<ParagraphFormattingTarget> ResolveBodyTargets(IReadOnlyList<int> paragraphTargets)
    {
        ArgumentNullException.ThrowIfNull(paragraphTargets);
        return paragraphTargets.Where(index => index >= 0 && index < _session.Document.Blocks.Count
                && _session.Document.Blocks[index] is Paragraph).Distinct()
            .Select(index => ParagraphFormattingTarget.ForBody(_session.Document, index,
                (Paragraph)_session.Document.Blocks[index])).ToArray();
    }

    // Keep the body/note index API for existing portable callers; nested renderers pass typed targets.
    public bool SetBorder(IReadOnlyList<int> blockIndices, ParagraphBorder? border) =>
        SetBorderTargets(ResolveBodyTargets(blockIndices), border);

    public bool ToggleBorder(
        IReadOnlyList<int> blockIndices,
        string colorHex = "#000000",
        double widthPt = 0.5) =>
        ToggleBorderTargets(ResolveBodyTargets(blockIndices), colorHex, widthPt);

    public bool SetShading(
        IReadOnlyList<int> blockIndices,
        string? colorHex,
        ShadingPattern pattern = ShadingPattern.Clear) =>
        SetShadingTargets(ResolveBodyTargets(blockIndices), colorHex, pattern);

    public bool ToggleShading(
        IReadOnlyList<int> blockIndices,
        string? colorHex = "#FFF2CC") =>
        ToggleShadingTargets(ResolveBodyTargets(blockIndices), colorHex);

    public bool ToggleKeepWithNext(IReadOnlyList<int> blockIndices) =>
        ToggleKeepWithNextTargets(ResolveBodyTargets(blockIndices));

    public bool ToggleKeepLinesTogether(IReadOnlyList<int> blockIndices) =>
        ToggleKeepLinesTogetherTargets(ResolveBodyTargets(blockIndices));

    public bool ToggleWidowControl(IReadOnlyList<int> blockIndices) =>
        ToggleWidowControlTargets(ResolveBodyTargets(blockIndices));

    public bool ToggleListKind(IReadOnlyList<int> blockIndices, ListKind kind) =>
        ToggleListKindTargets(ResolveBodyTargets(blockIndices), kind);

    public bool SetLineSpacing(IReadOnlyList<int> blockIndices, double multiplier) =>
        SetLineSpacingTargets(ResolveBodyTargets(blockIndices), multiplier);

    public bool SetLineSpacing(
        IReadOnlyList<int> blockIndices,
        LineSpacingRule rule,
        double value) =>
        SetLineSpacingTargets(ResolveBodyTargets(blockIndices), rule, value);

    public bool SetTabStops(IReadOnlyList<int> blockIndices, IReadOnlyList<TabStop> tabStops) =>
        SetTabStopsTargets(ResolveBodyTargets(blockIndices), tabStops);

    public bool ApplyDialogFormatting(
        IReadOnlyList<int> blockIndices,
        TextAlignment alignment,
        double indentLeftPt,
        double indentRightPt,
        double firstLineIndentPt,
        double spaceBeforePt,
        double spaceAfterPt,
        LineSpacingRule lineRule,
        double lineSpacingValue) =>
        ApplyDialogFormattingTargets(ResolveBodyTargets(blockIndices), alignment, indentLeftPt, indentRightPt, firstLineIndentPt, spaceBeforePt, spaceAfterPt, lineRule, lineSpacingValue);

    public bool ApplyDialogFormatting(
        IReadOnlyList<int> blockIndices,
        double indentLeftPt,
        double indentRightPt,
        double firstLineIndentPt,
        double spaceBeforePt,
        double spaceAfterPt,
        double lineSpacing,
        bool keepWithNext,
        bool keepLinesTogether,
        bool widowControl,
        bool pageBreakBefore,
        bool suppressAutoHyphens,
        bool suppressLineNumbers,
        bool contextualSpacing,
        ParagraphBreaksDialogIntent? intent = null) =>
        ApplyDialogFormattingTargets(ResolveBodyTargets(blockIndices), indentLeftPt, indentRightPt, firstLineIndentPt, spaceBeforePt, spaceAfterPt, lineSpacing, keepWithNext, keepLinesTogether, widowControl, pageBreakBefore, suppressAutoHyphens, suppressLineNumbers, contextualSpacing, intent);
}
