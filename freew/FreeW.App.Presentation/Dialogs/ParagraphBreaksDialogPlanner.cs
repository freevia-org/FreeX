using System.Globalization;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Dialogs;

public enum ParagraphBreaksDialogField
{
    Left,
    Right,
    SpecialAmount,
    SpaceBefore,
    SpaceAfter,
    LineSpacing,
    Special,
    ContextualSpacing,
    KeepWithNext,
    KeepLinesTogether,
    WidowControl,
    PageBreakBefore,
    SuppressAutoHyphens,
    SuppressLineNumbers,
    IndentsAndSpacingTab,
    LineAndPageBreaksTab,
    PaginationSection,
    FormattingExceptionsSection,
}

public sealed record ParagraphBreaksInitialState(
    string LeftText,
    string RightText,
    string SpaceBeforeText,
    string SpaceAfterText,
    string LineSpacingText,
    int SpecialIndex,
    string SpecialAmountText,
    bool SpecialAmountEnabled,
    bool KeepWithNext,
    bool KeepLinesTogether,
    bool WidowControl,
    bool PageBreakBefore,
    bool SuppressAutoHyphens,
    bool SuppressLineNumbers,
    bool ContextualSpacing);

[Flags]
public enum ParagraphBreaksDialogEdits
{
    None = 0, Left = 1, Right = 2, FirstLine = 4, SpaceBefore = 8, SpaceAfter = 16,
    LineSpacing = 32, KeepWithNext = 64, KeepLinesTogether = 128, WidowControl = 256,
    PageBreakBefore = 512, SuppressAutoHyphens = 1024, SuppressLineNumbers = 2048,
    ContextualSpacing = 4096,
}

/// <summary>A semantic delta from the effective dialog seed; absent fields keep their direct metadata.</summary>
public sealed record ParagraphBreaksDialogIntent(ParagraphBreaksDialogEdits Fields)
{
    public bool Applies(ParagraphBreaksDialogEdits field) => (Fields & field) != 0;
}

public sealed record ParagraphBreaksDialogInput(
    string? LeftText,
    string? RightText,
    int SpecialIndex,
    string? SpecialAmountText,
    string? SpaceBeforeText,
    string? SpaceAfterText,
    string? LineSpacingText,
    bool KeepWithNext,
    bool KeepLinesTogether,
    bool WidowControl,
    bool PageBreakBefore,
    bool SuppressAutoHyphens,
    bool SuppressLineNumbers,
    bool ContextualSpacing)
{
    // Native adapters provide their effective seed. Legacy callers omit it and remain explicit setters.
    public ParagraphBreaksInitialState? InitialState { get; init; }
}

public sealed record ParagraphBreaksValidation(
    ParagraphBreaksDialogField Field,
    string Message);

public sealed record ParagraphBreaksDialogResult(
    double LeftPt,
    double RightPt,
    double FirstLinePt,
    double SpaceBeforePt,
    double SpaceAfterPt,
    double LineSpacing,
    bool KeepWithNext,
    bool KeepLinesTogether,
    bool WidowControl,
    bool PageBreakBefore,
    bool SuppressAutoHyphens,
    bool SuppressLineNumbers,
    bool ContextualSpacing)
{
    // Null retains the legacy explicit-values contract for callers constructing results directly.
    public ParagraphBreaksDialogIntent? Intent { get; init; }
}

public readonly record struct ParagraphDialogThickness(
    double Left,
    double Top,
    double Right,
    double Bottom);

/// <summary>
/// WPF-authority layout metrics for the paired Paragraph dialogs. Avalonia-prefixed values are
/// native-template compensation required to reproduce that authority; renderers only translate
/// these neutral values into their toolkit geometry types.
/// </summary>
public sealed record ParagraphDialogVisualMetrics
{
    public double WindowWidth { get; init; } = 380;
    public double NumericFieldMinWidth { get; init; } = 120;
    public double ActionButtonWidth { get; init; } = 72;
    public ParagraphDialogThickness WpfRootMargin { get; init; } = new(12, 12, 12, 12);
    public ParagraphDialogThickness WpfTabContentMargin { get; init; } = new(10, 10, 10, 10);
    public ParagraphDialogThickness FieldLabelMargin { get; init; } = new(0, 4, 8, 4);
    public ParagraphDialogThickness FieldControlMargin { get; init; } = new(0, 4, 0, 4);
    public ParagraphDialogThickness WpfContextualSpacingMargin { get; init; } = new(0, 4, 0, 0);
    public ParagraphDialogThickness CheckBoxMargin { get; init; } = new(0, 0, 0, 6);
    public ParagraphDialogThickness SectionHeadingMargin { get; init; } = new(0, 0, 0, 8);
    public ParagraphDialogThickness SectionSeparatorMargin { get; init; } = new(0, 4, 0, 8);
    public ParagraphDialogThickness WpfActionRowMargin { get; init; } = new(0, 10, 0, 0);
    public ParagraphDialogThickness AvaloniaTabsMargin { get; init; } = new(12, 12, 13, 0);
    public ParagraphDialogThickness AvaloniaIndentsTabContentMargin { get; init; } = new(9, 12, 12, 10);
    public ParagraphDialogThickness AvaloniaContextualSpacingMargin { get; init; } = new(3, 4, 0, 0);
    public ParagraphDialogThickness AvaloniaTabPaneMargin { get; init; } = new(0, -1, 0, 0);
    public ParagraphDialogThickness AvaloniaValidationMargin { get; init; } = new(12, 8, 11, 0);
    public ParagraphDialogThickness AvaloniaActionRowMargin { get; init; } = new(12, 10, 11, 11);
    public double AvaloniaLabelColumnWidth { get; init; } = 104;
    public double AvaloniaIndentsTabHeight { get; init; } = 303;
    public double AvaloniaBreaksTabHeight { get; init; } = 235;
    public double AvaloniaIndentsTabHeaderWidth { get; init; } = 123;
    public double AvaloniaBreaksTabHeaderWidth { get; init; } = 122;
}

public static class ParagraphBreaksDialogPlanner
{
    public const string LeftIndentAutomationId = "paragraph-left-indent";
    public const string ValidationMessage =
        "Enter valid non-negative values in points; line spacing must be positive.";

    public static ParagraphDialogVisualMetrics VisualMetrics { get; } = new();

    public static DialogSurfaceSpec<ParagraphBreaksDialogField> Surface { get; } = new(
        Title: "Paragraph",
        AutomationId: "ParagraphDialog",
        AutomationName: "Paragraph",
        Fields:
        [
            new(ParagraphBreaksDialogField.Left, "Left indent (pt):", LeftIndentAutomationId, "Left indent"),
            new(ParagraphBreaksDialogField.Right, "Right indent (pt):", "paragraph-right-indent", "Right indent"),
            new(ParagraphBreaksDialogField.Special, "Special:", "paragraph-special-indent", "Special indent"),
            new(ParagraphBreaksDialogField.SpecialAmount, "By (pt):", "paragraph-special-indent-amount", "Special indent amount"),
            new(ParagraphBreaksDialogField.SpaceBefore, "Space before (pt):", "paragraph-space-before", "Space before"),
            new(ParagraphBreaksDialogField.SpaceAfter, "Space after (pt):", "paragraph-space-after", "Space after"),
            new(ParagraphBreaksDialogField.LineSpacing, "Line spacing (\u00d7):", "paragraph-line-spacing", "Line spacing"),
            new(ParagraphBreaksDialogField.ContextualSpacing, "Don't add space between paragraphs of the same style", "paragraph-contextual-spacing", "Contextual paragraph spacing"),
            new(ParagraphBreaksDialogField.KeepWithNext, "Keep with next", "paragraph-keep-with-next", "Keep with next"),
            new(ParagraphBreaksDialogField.KeepLinesTogether, "Keep lines together", "paragraph-keep-lines-together", "Keep lines together"),
            new(ParagraphBreaksDialogField.WidowControl, "Widow/orphan control", "paragraph-widow-control", "Widow or orphan control"),
            new(ParagraphBreaksDialogField.PageBreakBefore, "Page break before", "paragraph-page-break-before", "Page break before"),
            new(ParagraphBreaksDialogField.SuppressAutoHyphens, "Suppress auto-hyphenation", "paragraph-suppress-auto-hyphenation", "Suppress automatic hyphenation"),
            new(ParagraphBreaksDialogField.SuppressLineNumbers, "Suppress line numbers", "paragraph-suppress-line-numbers", "Suppress line numbers"),
            new(ParagraphBreaksDialogField.IndentsAndSpacingTab, "Indents and Spacing", "paragraph-indents-spacing-tab", "Indents and Spacing tab"),
            new(ParagraphBreaksDialogField.LineAndPageBreaksTab, "Line and Page Breaks", "paragraph-line-page-breaks-tab", "Line and Page Breaks tab"),
            new(ParagraphBreaksDialogField.PaginationSection, "Pagination", "paragraph-pagination-section", "Pagination"),
            new(ParagraphBreaksDialogField.FormattingExceptionsSection, "Formatting exceptions", "paragraph-formatting-exceptions-section", "Formatting exceptions"),
        ],
        ValidationAutomationId: "paragraph-validation-message");

    public static ParagraphBreaksInitialState BuildInitialState(
        ParagraphFormatting current,
        CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(culture);

        var indentState = ParagraphIndentDialogPlanner.BuildInitialState(
            current.IndentLeftPt,
            current.IndentRightPt,
            current.FirstLineIndentPt,
            culture);

        return new ParagraphBreaksInitialState(
            LeftText: indentState.LeftText,
            RightText: indentState.RightText,
            SpaceBeforeText: DialogNumericTextPolicy.FormatPoints(current.SpaceBeforePt, culture),
            SpaceAfterText: DialogNumericTextPolicy.FormatPoints(current.SpaceAfterPt, culture),
            LineSpacingText: DialogNumericTextPolicy.FormatPoints(current.LineSpacing, culture),
            SpecialIndex: indentState.SpecialIndex,
            SpecialAmountText: indentState.SpecialAmountText,
            SpecialAmountEnabled: indentState.SpecialAmountEnabled,
            KeepWithNext: current.KeepWithNext,
            KeepLinesTogether: current.KeepLinesTogether,
            WidowControl: current.WidowControl,
            PageBreakBefore: current.PageBreakBefore,
            SuppressAutoHyphens: current.SuppressAutoHyphens,
            SuppressLineNumbers: current.SuppressLineNumbers,
            ContextualSpacing: current.ContextualSpacing is true);
    }

    public static bool IsSpecialAmountEnabled(int specialIndex) =>
        ParagraphIndentDialogPlanner.IsSpecialAmountEnabled(specialIndex);

    public static bool TryBuildResult(
        ParagraphBreaksDialogInput input,
        CultureInfo culture,
        out ParagraphBreaksDialogResult? result,
        out ParagraphBreaksValidation? validation)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(culture);

        result = null;
        validation = null;

        if (!DialogNumericTextPolicy.TryParseNonNegativeDouble(input.LeftText, culture, out var left))
        {
            validation = new ParagraphBreaksValidation(ParagraphBreaksDialogField.Left, ValidationMessage);
            return false;
        }

        if (!DialogNumericTextPolicy.TryParseNonNegativeDouble(input.RightText, culture, out var right))
        {
            validation = new ParagraphBreaksValidation(ParagraphBreaksDialogField.Right, ValidationMessage);
            return false;
        }

        if (!DialogNumericTextPolicy.TryParseNonNegativeDouble(input.SpecialAmountText, culture, out var specialAmount))
        {
            validation = new ParagraphBreaksValidation(ParagraphBreaksDialogField.SpecialAmount, ValidationMessage);
            return false;
        }

        if (!DialogNumericTextPolicy.TryParseNonNegativeDouble(input.SpaceBeforeText, culture, out var spaceBefore))
        {
            validation = new ParagraphBreaksValidation(ParagraphBreaksDialogField.SpaceBefore, ValidationMessage);
            return false;
        }

        if (!DialogNumericTextPolicy.TryParseNonNegativeDouble(input.SpaceAfterText, culture, out var spaceAfter))
        {
            validation = new ParagraphBreaksValidation(ParagraphBreaksDialogField.SpaceAfter, ValidationMessage);
            return false;
        }

        if (!DialogNumericTextPolicy.TryParsePositiveDouble(input.LineSpacingText, culture, out var lineSpacing))
        {
            validation = new ParagraphBreaksValidation(ParagraphBreaksDialogField.LineSpacing, ValidationMessage);
            return false;
        }

        result = new ParagraphBreaksDialogResult(
            LeftPt: left,
            RightPt: right,
            FirstLinePt: ParagraphIndentDialogPlanner.SignedFirstLineFromSpecial(input.SpecialIndex, specialAmount),
            SpaceBeforePt: spaceBefore,
            SpaceAfterPt: spaceAfter,
            LineSpacing: lineSpacing,
            KeepWithNext: input.KeepWithNext,
            KeepLinesTogether: input.KeepLinesTogether,
            WidowControl: input.WidowControl,
            PageBreakBefore: input.PageBreakBefore,
            SuppressAutoHyphens: input.SuppressAutoHyphens,
            SuppressLineNumbers: input.SuppressLineNumbers,
            ContextualSpacing: input.ContextualSpacing);
        if (input.InitialState is { } initial)
            result = result with { Intent = BuildIntent(initial, result, culture) };
        return true;
    }

    private static ParagraphBreaksDialogIntent BuildIntent(ParagraphBreaksInitialState initial,
        ParagraphBreaksDialogResult result, CultureInfo culture)
    {
        var fields = ParagraphBreaksDialogEdits.None;
        double Number(string value) => double.Parse(value, NumberStyles.Float | NumberStyles.AllowThousands, culture);
        void Numeric(ParagraphBreaksDialogEdits field, double before, double after)
        { if (before != after) fields |= field; }
        void Toggle(ParagraphBreaksDialogEdits field, bool before, bool after)
        { if (before != after) fields |= field; }
        Numeric(ParagraphBreaksDialogEdits.Left, Number(initial.LeftText), result.LeftPt);
        Numeric(ParagraphBreaksDialogEdits.Right, Number(initial.RightText), result.RightPt);
        Numeric(ParagraphBreaksDialogEdits.FirstLine,
            ParagraphIndentDialogPlanner.SignedFirstLineFromSpecial(initial.SpecialIndex, Number(initial.SpecialAmountText)), result.FirstLinePt);
        Numeric(ParagraphBreaksDialogEdits.SpaceBefore, Number(initial.SpaceBeforeText), result.SpaceBeforePt);
        Numeric(ParagraphBreaksDialogEdits.SpaceAfter, Number(initial.SpaceAfterText), result.SpaceAfterPt);
        Numeric(ParagraphBreaksDialogEdits.LineSpacing, Number(initial.LineSpacingText), result.LineSpacing);
        Toggle(ParagraphBreaksDialogEdits.KeepWithNext, initial.KeepWithNext, result.KeepWithNext);
        Toggle(ParagraphBreaksDialogEdits.KeepLinesTogether, initial.KeepLinesTogether, result.KeepLinesTogether);
        Toggle(ParagraphBreaksDialogEdits.WidowControl, initial.WidowControl, result.WidowControl);
        Toggle(ParagraphBreaksDialogEdits.PageBreakBefore, initial.PageBreakBefore, result.PageBreakBefore);
        Toggle(ParagraphBreaksDialogEdits.SuppressAutoHyphens, initial.SuppressAutoHyphens, result.SuppressAutoHyphens);
        Toggle(ParagraphBreaksDialogEdits.SuppressLineNumbers, initial.SuppressLineNumbers, result.SuppressLineNumbers);
        Toggle(ParagraphBreaksDialogEdits.ContextualSpacing, initial.ContextualSpacing, result.ContextualSpacing);
        return new(fields);
    }

    /// <summary>Apply only native-dialog edits to each target; null intent preserves the legacy full setter.</summary>
    public static ParagraphFormatting ApplyResult(ParagraphFormatting current, ParagraphBreaksDialogResult result)
    {
        ArgumentNullException.ThrowIfNull(current); ArgumentNullException.ThrowIfNull(result);
        bool Apply(ParagraphBreaksDialogEdits field) => result.Intent?.Applies(field) ?? true;
        if (Apply(ParagraphBreaksDialogEdits.Left))
            current = current with { IndentLeftPt = Math.Max(0, result.LeftPt), IndentLeftIsSet = true };
        if (Apply(ParagraphBreaksDialogEdits.Right))
            current = current with { IndentRightPt = Math.Max(0, result.RightPt), IndentRightIsSet = true };
        if (Apply(ParagraphBreaksDialogEdits.FirstLine))
            current = current with { FirstLineIndentPt = result.FirstLinePt, FirstLineIndentIsSet = true };
        if (Apply(ParagraphBreaksDialogEdits.SpaceBefore))
            current = current with { SpaceBeforePt = Math.Max(0, result.SpaceBeforePt), SpaceBeforeIsSet = true,
                BeforeAutoSpacing = result.Intent is null ? current.BeforeAutoSpacing : false };
        if (Apply(ParagraphBreaksDialogEdits.SpaceAfter))
            current = current with { SpaceAfterPt = Math.Max(0, result.SpaceAfterPt), SpaceAfterIsSet = true,
                AfterAutoSpacing = result.Intent is null ? current.AfterAutoSpacing : false };
        if (Apply(ParagraphBreaksDialogEdits.LineSpacing))
            current = current with { LineRule = LineSpacingRule.Multiple, LineSpacing = Math.Max(0.5, result.LineSpacing), LineSpacingIsSet = true };
        if (Apply(ParagraphBreaksDialogEdits.KeepWithNext)) current = current with { KeepWithNext = result.KeepWithNext, KeepWithNextIsSet = true };
        if (Apply(ParagraphBreaksDialogEdits.KeepLinesTogether)) current = current with { KeepLinesTogether = result.KeepLinesTogether, KeepLinesTogetherIsSet = true };
        if (Apply(ParagraphBreaksDialogEdits.WidowControl)) current = current with { WidowControl = result.WidowControl, WidowControlIsSet = true };
        if (Apply(ParagraphBreaksDialogEdits.PageBreakBefore)) current = current with { PageBreakBefore = result.PageBreakBefore, PageBreakBeforeIsSet = true };
        if (Apply(ParagraphBreaksDialogEdits.SuppressAutoHyphens)) current = current with { SuppressAutoHyphens = result.SuppressAutoHyphens, SuppressAutoHyphensIsSet = true };
        if (Apply(ParagraphBreaksDialogEdits.SuppressLineNumbers)) current = current with { SuppressLineNumbers = result.SuppressLineNumbers, SuppressLineNumbersIsSet = true };
        if (Apply(ParagraphBreaksDialogEdits.ContextualSpacing)) current = current with { ContextualSpacing = result.ContextualSpacing };
        return current;
    }

}
