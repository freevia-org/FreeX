using System.Globalization;
using FreeX.App.Presentation;
using FreeX.App.Presentation.FormatCells;
using FreeX.Core.Model;
using CellHAlign = FreeX.Core.Model.HorizontalAlignment;
using CellVAlign = FreeX.Core.Model.VerticalAlignment;

namespace FreeX.App.Services;

public enum FormatCellsDialogPlannerTab
{
    Number,
    Alignment,
    Font,
    Fill,
    Border,
    Protection
}

public enum FormatCellsDialogValidationTarget
{
    NumberDecimalPlaces,
    NumberFormat,
    FontSize,
    FontColor,
    FillColor,
    FillPatternColor,
    IndentLevel,
    TextRotation,
    BorderLineColor,
    BorderTopColor,
    BorderRightColor,
    BorderBottomColor,
    BorderLeftColor
}

public sealed record FormatCellsDialogValidation(
    FormatCellsDialogPlannerTab Tab,
    FormatCellsDialogValidationTarget Target,
    string MessageResourceKey);

public sealed record FormatCellsDialogFontLabels(
    string Regular,
    string Italic,
    string Bold,
    string BoldItalic,
    string UnderlineNone,
    string UnderlineSingle,
    string UnderlineDouble,
    string UnderlineSingleAccounting,
    string UnderlineDoubleAccounting);

public sealed record FormatCellsDialogNumberInput(
    string? Category,
    string? FormatText,
    int FormatSelectedIndex,
    string? DecimalPlacesText,
    string? Symbol,
    int NegativeIndex);

public sealed record FormatCellsDialogFontInput(
    FormatCellsDialogFontLabels Labels,
    string? FontNameText,
    string? SelectedFontName,
    string? FontSizeText,
    string? FontStyleLabel,
    string? UnderlineLabel,
    bool? DoubleUnderline,
    bool? Strikethrough,
    bool? Superscript,
    bool? Subscript,
    string? FontColorText,
    WorkbookThemeColorReference? SelectedFontThemeColor = null);

public sealed record FormatCellsDialogFillInput(
    string? FillColorText,
    string? FillPatternColorText,
    CellFillPatternStyle FillPatternStyle,
    bool ClearFill);

public sealed record FormatCellsDialogAlignmentInput(
    string? HorizontalAlignmentText,
    string? VerticalAlignmentText,
    bool? WrapText,
    bool? ShrinkToFit,
    string? IndentLevelText,
    string? TextRotationText,
    bool InitialMergeCells,
    bool? MergeCells,
    string? ReadingOrderText = null);

public sealed record FormatCellsDialogBorderSideInput(string? StyleText, string? ColorText);

public sealed record FormatCellsDialogBorderInput(
    string? LineColorText,
    FormatCellsDialogBorderSideInput Top,
    FormatCellsDialogBorderSideInput Right,
    FormatCellsDialogBorderSideInput Bottom,
    FormatCellsDialogBorderSideInput Left,
    bool ClearPresetRequested,
    CellBorder? OutlinePreset,
    CellBorder? InsidePreset);

public sealed record FormatCellsDialogProtectionInput(bool? Locked, bool? Hidden);

public sealed record FormatCellsDialogInput(
    FormatCellsDialogNumberInput Number,
    FormatCellsDialogFontInput Font,
    FormatCellsDialogFillInput Fill,
    FormatCellsDialogAlignmentInput Alignment,
    FormatCellsDialogBorderInput Border,
    FormatCellsDialogProtectionInput Protection);

public sealed record FormatCellsDialogBorderSelection(
    bool Clear,
    CellBorder? Outline,
    CellBorder? Inside)
{
    public static FormatCellsDialogBorderSelection None { get; } = new(false, null, null);

    public bool HasRangeOperations => Clear || Outline is not null || Inside is not null;
}

public sealed record FormatCellsDialogResult(
    StyleDiff Diff,
    FormatCellsDialogBorderSelection BorderSelection,
    bool? MergeCells);

public sealed record FormatCellsCompactDialogInput(
    CellStyle CurrentStyle,
    string CurrentNumberFormat,
    bool InitialMergeCells,
    FormatCellsDialogNumberInput Number,
    CellHAlign HorizontalAlignment,
    CellVAlign VerticalAlignment,
    bool WrapText,
    bool ShrinkToFit,
    bool MergeCells,
    string? IndentLevelText,
    string? TextRotationText,
    bool UseNormalFont,
    bool Bold,
    bool Italic,
    bool Underline,
    bool DoubleUnderline,
    bool Strikethrough,
    bool Superscript,
    bool Subscript,
    string? FontNameText,
    string? FontSizeText,
    CellColor? FontColor,
    string? FillColorText,
    bool ClearFill,
    CellFillPatternStyle FillPatternStyle,
    string? FillPatternColorText,
    bool Locked,
    bool Hidden,
    CellBorderPreset? BorderPreset,
    BorderStyle BorderStyle,
    CellColor? BorderColor,
    CellBorder? BorderTop,
    CellBorder? BorderRight,
    CellBorder? BorderBottom,
    CellBorder? BorderLeft,
    CellReadingOrder? ReadingOrder = null,
    string? UnderlineLabel = null,
    FormatCellsDialogFontLabels? UnderlineLabels = null,
    bool ClearFontColor = false,
    WorkbookThemeColorReference? SelectedFontThemeColor = null,
    WorkbookThemeColorReference? SelectedFillThemeColor = null,
    WorkbookThemeColorReference? SelectedFillPatternThemeColor = null,
    WorkbookThemeColorReference? SelectedBorderThemeColor = null);

public sealed record FormatCellsCompactDialogPlan(
    FormatCellsCompactRequest Request,
    CellBorderPreset? BorderPreset,
    BorderStyle BorderStyle,
    CellColor? BorderColor)
{
    public FormatCellsDialogBorderSelection BorderSelection { get; init; } = FormatCellsDialogBorderSelection.None;
    public WorkbookThemeColorReference? BorderThemeColor { get; init; }
}

/// <summary>
/// Shared WPF-authority measurements for the Format Cells Alignment tab.
/// Hosts consume these values instead of inventing platform-specific vertical spacing.
/// </summary>
public static class FormatCellsDialogAlignmentLayout
{
    public const double ContentInset = 8;
    public const double TabHeaderHeight = 20;
    public const double LabelTopMargin = 4;
    public const double LabelBottomMargin = 2;
    public const double FollowupLabelTopMargin = 8;
    public const double CheckBoxTopMargin = 8;
    public const double FollowupCheckBoxTopMargin = 6;
    public const double CheckBoxHeight = 16;
    public const double ControlHeight = 24;
}

public sealed record FormatCellsDialogFillPatternChoice(CellFillPatternStyle Style, string ResourceKey);

public sealed record FormatCellsDialogFillPatternDisplayChoice(CellFillPatternStyle Style, string Label);

public static class FormatCellsDialogPlanner
{
    public static IReadOnlyList<FormatCellsDialogFillPatternChoice> FillPatternChoices { get; } =
    [
        new(CellFillPatternStyle.None, "FormatCells_FillPatternNone"),
        new(CellFillPatternStyle.Solid, "FormatCells_FillPatternSolid"),
        new(CellFillPatternStyle.Gray0625, "FormatCells_FillPatternGray0625"),
        new(CellFillPatternStyle.Gray125, "FormatCells_FillPatternGray125"),
        new(CellFillPatternStyle.LightGray, "FormatCells_FillPatternLightGray"),
        new(CellFillPatternStyle.MediumGray, "FormatCells_FillPatternMediumGray"),
        new(CellFillPatternStyle.DarkGray, "FormatCells_FillPatternDarkGray"),
        new(CellFillPatternStyle.LightHorizontal, "FormatCells_FillPatternLightHorizontal"),
        new(CellFillPatternStyle.LightVertical, "FormatCells_FillPatternLightVertical"),
        new(CellFillPatternStyle.LightDown, "FormatCells_FillPatternLightDown"),
        new(CellFillPatternStyle.LightUp, "FormatCells_FillPatternLightUp"),
        new(CellFillPatternStyle.LightGrid, "FormatCells_FillPatternLightGrid"),
        new(CellFillPatternStyle.LightTrellis, "FormatCells_FillPatternLightTrellis"),
        new(CellFillPatternStyle.DarkHorizontal, "FormatCells_FillPatternDarkHorizontal"),
        new(CellFillPatternStyle.DarkVertical, "FormatCells_FillPatternDarkVertical"),
        new(CellFillPatternStyle.DarkDown, "FormatCells_FillPatternDarkDown"),
        new(CellFillPatternStyle.DarkUp, "FormatCells_FillPatternDarkUp"),
        new(CellFillPatternStyle.DarkGrid, "FormatCells_FillPatternDarkGrid"),
        new(CellFillPatternStyle.DarkTrellis, "FormatCells_FillPatternDarkTrellis")
    ];

    public static IReadOnlyList<FormatCellsDialogFillPatternDisplayChoice> CreateFillPatternDisplayChoices(
        Func<string, string> getText)
    {
        ArgumentNullException.ThrowIfNull(getText);

        return FillPatternChoices
            .Select(choice => new FormatCellsDialogFillPatternDisplayChoice(choice.Style, getText(choice.ResourceKey)))
            .ToArray();
    }

    public static string GetFillPatternResourceKey(CellFillPatternStyle style)
    {
        foreach (var choice in FillPatternChoices)
        {
            if (choice.Style == style)
                return choice.ResourceKey;
        }

        return "FormatCells_FillPatternNone";
    }

    public static CellFillPatternStyle ResolveFillPatternStyle(
        string? selectedLabel,
        IReadOnlyList<FormatCellsDialogFillPatternDisplayChoice> choices)
    {
        if (!string.IsNullOrWhiteSpace(selectedLabel))
        {
            foreach (var choice in choices)
            {
                if (string.Equals(choice.Label, selectedLabel, StringComparison.Ordinal))
                    return choice.Style;
            }
        }

        return CellFillPatternStyle.None;
    }

    public static string FontStyleLabel(bool bold, bool italic, FormatCellsDialogFontLabels labels) => (bold, italic) switch
    {
        (true, true) => labels.BoldItalic,
        (true, false) => labels.Bold,
        (false, true) => labels.Italic,
        _ => labels.Regular
    };

    public static bool IsFontStyleBold(string? selectedStyle, FormatCellsDialogFontLabels labels) =>
        string.Equals(selectedStyle, labels.Bold, StringComparison.Ordinal) ||
        string.Equals(selectedStyle, labels.BoldItalic, StringComparison.Ordinal);

    public static bool IsFontStyleItalic(string? selectedStyle, FormatCellsDialogFontLabels labels) =>
        string.Equals(selectedStyle, labels.Italic, StringComparison.Ordinal) ||
        string.Equals(selectedStyle, labels.BoldItalic, StringComparison.Ordinal);

    public static bool IsSingleUnderlineSelected(string? selectedUnderline, FormatCellsDialogFontLabels labels) =>
        string.Equals(selectedUnderline, labels.UnderlineSingle, StringComparison.Ordinal) ||
        string.Equals(selectedUnderline, labels.UnderlineSingleAccounting, StringComparison.Ordinal);

    private static bool? ResolveAccountingUnderline(CellStyle current, bool underline, bool doubleUnderline, bool accounting) =>
        current.AccountingUnderline != accounting ||
        (accounting && (current.Underline != underline || current.DoubleUnderline != doubleUnderline))
            ? accounting
            : null;

    public static bool IsAccountingUnderlineSelected(string? selectedUnderline, FormatCellsDialogFontLabels labels) =>
        string.Equals(selectedUnderline, labels.UnderlineSingleAccounting, StringComparison.Ordinal) ||
        string.Equals(selectedUnderline, labels.UnderlineDoubleAccounting, StringComparison.Ordinal);

    public static bool IsDoubleUnderlineSelected(string? selectedUnderline, FormatCellsDialogFontLabels labels) =>
        string.Equals(selectedUnderline, labels.UnderlineDouble, StringComparison.Ordinal) ||
        string.Equals(selectedUnderline, labels.UnderlineDoubleAccounting, StringComparison.Ordinal);

    public static string? ResolveSelectedFontName(string? typedFontName, string? selectedFontName)
    {
        var typed = typedFontName?.Trim();
        return string.IsNullOrWhiteSpace(typed) ? selectedFontName : typed;
    }

    /// <param name="theme">
    /// freex-theme-border-color-F1 (dialog write-back half): the colour boxes carry RGB text only, so a
    /// cell whose font/fill/border follows a theme slot would come back as a literal RGB and
    /// StyleDiff.ApplyTo would drop the CellStyle.*ThemeColor / CellBorder.ThemeColor link — silently
    /// unlinking the cell from the theme on every OK, even when the user touched nothing. Each colour
    /// below therefore re-emits the ORIGINAL theme link whenever the submitted RGB still equals what
    /// that link resolves to under this theme; a genuinely edited colour still clears it, which is what
    /// picking an explicit RGB means.
    /// </param>
    public static bool TryCreateResult(
        CellStyle current,
        FormatCellsDialogInput input,
        WorkbookTheme theme,
        out FormatCellsDialogResult? result,
        out FormatCellsDialogValidation? validation)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(theme);

        result = null;
        validation = null;

        if (!TryParseRequiredColor(input.Font.FontColorText, out var fontColor))
            return Fail(FontColorValidation(), out validation);

        if (!TryParseOptionalColor(input.Fill.FillColorText, out var fillColor))
            return Fail(FillColorValidation(), out validation);

        if (!TryParseOptionalColor(input.Fill.FillPatternColorText, out var fillPatternColor))
            return Fail(FillPatternColorValidation(), out validation);

        var numberAvailability = FormatCellsNumberControlPlanner.Plan(input.Number.Category);
        if (numberAvailability.UsesDecimals && !IsValidDecimalPlaces(input.Number.DecimalPlacesText))
            return Fail(NumberDecimalPlacesValidation(), out validation);

        if (!numberAvailability.GeneratesFormat
            && !FormatCellsInputParser.IsSupportedCustomNumberFormat(input.Number.FormatText ?? string.Empty))
        {
            return Fail(NumberFormatValidation(), out validation);
        }

        var numberFormat = FormatCellsNumberFormatPlanner.ResolveSelectedNumberFormat(
            input.Number.Category,
            input.Number.FormatText ?? string.Empty,
            input.Number.FormatSelectedIndex,
            input.Number.DecimalPlacesText,
            input.Number.Symbol,
            input.Number.NegativeIndex);

        var fontSize = FormatCellsInputParser.TryParseFontSize(input.Font.FontSizeText ?? string.Empty);
        if (fontSize is null)
            return Fail(FontSizeValidation(), out validation);

        var indentLevel = FormatCellsInputParser.TryParseIndentLevel(input.Alignment.IndentLevelText ?? string.Empty);
        if (indentLevel is null)
            return Fail(IndentLevelValidation(), out validation);

        var textRotation = FormatCellsInputParser.TryParseSupportedTextRotation(input.Alignment.TextRotationText ?? string.Empty);
        if (textRotation is null)
            return Fail(TextRotationValidation(), out validation);
        if (!Enum.TryParse<CellReadingOrder>(input.Alignment.ReadingOrderText, out var readingOrder)
            || !Enum.IsDefined(readingOrder))
            readingOrder = current.ReadingOrder;

        if (!TryValidateBorder(input.Border, out validation))
            return false;

        var borderTop = ParseBorder(input.Border.Top, current.BorderTop, theme);
        var borderRight = ParseBorder(input.Border.Right, current.BorderRight, theme);
        var borderBottom = ParseBorder(input.Border.Bottom, current.BorderBottom, theme);
        var borderLeft = ParseBorder(input.Border.Left, current.BorderLeft, theme);

        result = new FormatCellsDialogResult(
            new StyleDiff(
                Bold: IsFontStyleBold(input.Font.FontStyleLabel, input.Font.Labels),
                Italic: IsFontStyleItalic(input.Font.FontStyleLabel, input.Font.Labels),
                Underline: IsSingleUnderlineSelected(input.Font.UnderlineLabel, input.Font.Labels),
                Strikethrough: input.Font.Strikethrough,
                Superscript: input.Font.Superscript,
                Subscript: input.Font.Subscript,
                FontName: ResolveSelectedFontName(input.Font.FontNameText, input.Font.SelectedFontName),
                FontSize: fontSize,
                FontColor: fontColor,
                FontThemeColor: input.Font.SelectedFontThemeColor ?? PreservedThemeLink(
                    current.FontThemeColor, current.ResolveFontColor(theme), fontColor),
                FillColor: input.Fill.ClearFill ? null : fillColor,
                FillThemeColor: input.Fill.ClearFill
                    ? null
                    : PreservedThemeLink(
                        current.FillThemeColor, current.ResolveFillColor(theme), fillColor),
                FillPatternStyle: input.Fill.ClearFill ? CellFillPatternStyle.None : input.Fill.FillPatternStyle,
                FillPatternColor: input.Fill.ClearFill ? null : fillPatternColor,
                FillPatternThemeColor: input.Fill.ClearFill
                    ? null
                    : PreservedThemeLink(
                        current.FillPatternThemeColor,
                        current.ResolveFillPatternColor(theme),
                        fillPatternColor),
                HAlign: TryParseEnum<CellHAlign>(input.Alignment.HorizontalAlignmentText),
                VAlign: TryParseEnum<CellVAlign>(input.Alignment.VerticalAlignmentText),
                WrapText: input.Alignment.WrapText,
                ShrinkToFit: input.Alignment.ShrinkToFit,
                NumberFormat: numberFormat,
                DoubleUnderline: input.Font.DoubleUnderline == true ||
                    IsDoubleUnderlineSelected(input.Font.UnderlineLabel, input.Font.Labels),
                AccountingUnderline: IsAccountingUnderlineSelected(input.Font.UnderlineLabel, input.Font.Labels),
                IndentLevel: indentLevel,
                TextRotation: textRotation,
                ReadingOrder: Changed(current.ReadingOrder, readingOrder),
                BorderTop: borderTop,
                BorderRight: borderRight,
                BorderBottom: borderBottom,
                BorderLeft: borderLeft,
                Locked: input.Protection.Locked,
                Hidden: input.Protection.Hidden,
                ClearFill: input.Fill.ClearFill ? true : null),
            new FormatCellsDialogBorderSelection(
                input.Border.ClearPresetRequested,
                input.Border.OutlinePreset,
                input.Border.InsidePreset),
            input.Alignment.MergeCells == input.Alignment.InitialMergeCells
                ? null
                : input.Alignment.MergeCells == true);
        return true;
    }

    public static bool TryCreateCompactPlan(
        FormatCellsCompactDialogInput input,
        out FormatCellsCompactDialogPlan? plan,
        out FormatCellsDialogValidation? validation)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.CurrentStyle);

        plan = null;
        validation = null;

        var numberAvailability = FormatCellsNumberControlPlanner.Plan(input.Number.Category);
        if (numberAvailability.UsesDecimals && !IsValidDecimalPlaces(input.Number.DecimalPlacesText))
            return Fail(NumberDecimalPlacesValidation(), out validation);

        if (!numberAvailability.GeneratesFormat
            && !FormatCellsInputParser.IsSupportedCustomNumberFormat(input.Number.FormatText ?? string.Empty))
        {
            return Fail(NumberFormatValidation(), out validation);
        }

        var resolvedNumberFormat = FormatCellsNumberFormatPlanner.ResolveSelectedNumberFormat(
            input.Number.Category,
            input.Number.FormatText ?? string.Empty,
            input.Number.FormatSelectedIndex,
            input.Number.DecimalPlacesText,
            input.Number.Symbol,
            input.Number.NegativeIndex);

        var normalStyle = CellStyle.Default;
        var fontSize = input.UseNormalFont
            ? normalStyle.FontSize
            : FormatCellsInputParser.TryParseFontSize(input.FontSizeText ?? string.Empty);
        if (fontSize is null)
            return Fail(FontSizeValidation(), out validation);

        var indentLevel = FormatCellsInputParser.TryParseIndentLevel(input.IndentLevelText ?? string.Empty);
        if (indentLevel is null)
            return Fail(IndentLevelValidation(), out validation);

        var textRotation = FormatCellsInputParser.TryParseSupportedTextRotation(input.TextRotationText ?? string.Empty);
        if (textRotation is null)
            return Fail(TextRotationValidation(), out validation);

        if (!TryParseOptionalColor(input.FillColorText, out var fillColor))
            return Fail(FillColorValidation(), out validation);

        if (!TryParseOptionalColor(input.FillPatternColorText, out var fillPatternColor))
            return Fail(FillPatternColorValidation(), out validation);

        var current = input.CurrentStyle;
        var fontName = input.UseNormalFont
            ? normalStyle.FontName
            : ResolveSelectedFontName(input.FontNameText, current.FontName) ?? current.FontName;
        var fontColor = input.UseNormalFont
            ? normalStyle.FontColor
            : input.FontColor ?? current.FontColor;
        var bold = input.UseNormalFont ? normalStyle.Bold : input.Bold;
        var italic = input.UseNormalFont ? normalStyle.Italic : input.Italic;
        var underline = input.UseNormalFont ? normalStyle.Underline : input.Underline;
        var doubleUnderline = input.UseNormalFont ? normalStyle.DoubleUnderline : input.DoubleUnderline;
        var strikethrough = input.UseNormalFont ? normalStyle.Strikethrough : input.Strikethrough;
        var superscript = input.UseNormalFont ? normalStyle.Superscript : input.Superscript;
        var subscript = input.UseNormalFont ? normalStyle.Subscript : input.Subscript;

        var request = new FormatCellsCompactRequest(
            NumberFormat: ChangedText(input.CurrentNumberFormat, resolvedNumberFormat),
            HorizontalAlignment: Changed(current.HorizontalAlignment, input.HorizontalAlignment),
            VerticalAlignment: Changed(current.VerticalAlignment, input.VerticalAlignment),
            WrapText: Changed(current.WrapText, input.WrapText),
            MergeCells: Changed(input.InitialMergeCells, input.MergeCells),
            Bold: Changed(current.Bold, bold),
            Italic: Changed(current.Italic, italic),
            Underline: Changed(current.Underline, underline),
            Strikethrough: Changed(current.Strikethrough, strikethrough),
            FontSize: Changed(current.FontSize, fontSize.Value),
            FillColor: input.ClearFill ? null : fillColor is not null && current.FillThemeColor is not null
                ? fillColor : ChangedOptional(current.FillColor, fillColor),
            FillThemeColor: input.ClearFill ? null : input.SelectedFillThemeColor,
            ClearFill: input.ClearFill,
            FontColor: input.ClearFontColor || input.UseNormalFont
                ? CellColor.Black
                : input.FontColor is not null && current.FontThemeColor is not null
                    ? fontColor
                    : Changed(current.FontColor, fontColor),
            FontThemeColor: input.ClearFontColor || input.UseNormalFont ? null : input.SelectedFontThemeColor,
            BorderTop: input.BorderTop,
            BorderRight: input.BorderRight,
            BorderBottom: input.BorderBottom,
            BorderLeft: input.BorderLeft,
            DoubleUnderline: Changed(current.DoubleUnderline, doubleUnderline),
            AccountingUnderline: input.UseNormalFont
                ? Changed(current.AccountingUnderline, false)
                : input.UnderlineLabels is { } labels
                    ? ResolveAccountingUnderline(current, underline, doubleUnderline, IsAccountingUnderlineSelected(input.UnderlineLabel, labels))
                    : null,
            ShrinkToFit: Changed(current.ShrinkToFit, input.ShrinkToFit),
            IndentLevel: Changed(current.IndentLevel, indentLevel.Value),
            TextRotation: Changed(current.TextRotation, textRotation.Value),
            ReadingOrder: input.ReadingOrder is { } readingOrder ? Changed(current.ReadingOrder, readingOrder) : null,
            FontName: ChangedText(current.FontName, fontName),
            Locked: Changed(current.Locked, input.Locked),
            Hidden: Changed(current.Hidden, input.Hidden),
            Superscript: Changed(current.Superscript, superscript),
            Subscript: Changed(current.Subscript, subscript),
            FillPatternStyle: input.ClearFill
                ? null
                : Changed(current.FillPatternStyle, input.FillPatternStyle),
            FillPatternColor: input.ClearFill
                ? null
                : fillPatternColor is not null && current.FillPatternThemeColor is not null
                    ? fillPatternColor : ChangedOptional(current.FillPatternColor, fillPatternColor),
            FillPatternThemeColor: input.ClearFill ? null : input.SelectedFillPatternThemeColor);

        plan = new FormatCellsCompactDialogPlan(
            request,
            input.BorderPreset,
            input.BorderStyle,
            input.BorderColor) { BorderThemeColor = input.SelectedBorderThemeColor };
        return true;
    }

    /// <summary>
    /// Legacy overload with no theme: cannot preserve a theme-backed edge, so it flattens
    /// <see cref="CellBorder.ThemeColor"/> exactly as before. Prefer the theme-taking overload.
    /// </summary>
    public static CellBorder ParseBorder(FormatCellsDialogBorderSideInput input, CellBorder current)
    {
        var style = TryParseEnum<BorderStyle>(input.StyleText) ?? current.Style;
        var color = TryParseColor(input.ColorText) ?? current.Color;
        return new CellBorder(style, color);
    }

    /// <summary>
    /// freex-theme-border-color-F1 (dialog write-back half): keeps a theme-backed edge linked when the
    /// submitted RGB still equals what <paramref name="current"/>'s theme link resolves to under
    /// <paramref name="theme"/> — which is what the Border tab seeds the box with, so simply pressing OK
    /// no longer unlinks the edge. A genuinely re-picked colour still drops the link.
    /// </summary>
    public static CellBorder ParseBorder(
        FormatCellsDialogBorderSideInput input,
        CellBorder current,
        WorkbookTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);

        var style = TryParseEnum<BorderStyle>(input.StyleText) ?? current.Style;
        var color = TryParseColor(input.ColorText) ?? current.ResolveColor(theme);
        return current.ThemeColor is { } link && color == current.ResolveColor(theme)
            ? new CellBorder(style, current.Color, link)
            : new CellBorder(style, color);
    }

    /// <summary>
    /// Returns <paramref name="link"/> when the colour the user is submitting still equals what that
    /// link resolves to, so an untouched theme-backed colour survives OK; null once the two diverge,
    /// letting StyleDiff.ApplyTo clear the link as an explicit RGB pick should.
    /// </summary>
    private static WorkbookThemeColorReference? PreservedThemeLink(
        WorkbookThemeColorReference? link,
        CellColor? resolvedCurrent,
        CellColor? submitted) =>
        link is { } value && submitted is { } chosen && resolvedCurrent == chosen ? value : null;

    public static BorderStyle ResolveBorderLineStyle(string? primaryStyleText, string? fallbackStyleText = null) =>
        TryParseEnum<BorderStyle>(primaryStyleText)
        ?? TryParseEnum<BorderStyle>(fallbackStyleText)
        ?? BorderStyle.Thin;

    public static CellBorder CreateSelectedBorderLine(string? styleText, string? colorText) =>
        new(ResolveBorderLineStyle(styleText), TryParseColor(colorText) ?? CellColor.Black);

    public static CellBorder CreateSelectedBorderLine(BorderStyle style, string? colorText) =>
        new(style, TryParseColor(colorText) ?? CellColor.Black);

    public static BorderStyle NextBorderSideStyle(string? currentSideStyleText, string? selectedLineStyleText) =>
        BorderSideNeedsColor(currentSideStyleText)
            ? BorderStyle.None
            : ResolveBorderLineStyle(selectedLineStyleText);

    public static BorderStyle NextBorderSideStyle(BorderStyle currentSideStyle, BorderStyle selectedLineStyle) =>
        currentSideStyle != BorderStyle.None ? BorderStyle.None : selectedLineStyle;

    public static bool BorderSideNeedsColor(string? styleText) =>
        !string.Equals(styleText, nameof(BorderStyle.None), StringComparison.Ordinal);

    public static double? TryParseFontSize(string text) =>
        FormatCellsInputParser.TryParseFontSize(text);

    public static int? TryParseIndentLevel(string text) =>
        FormatCellsInputParser.TryParseIndentLevel(text);

    public static int? TryParseSupportedTextRotation(string text) =>
        FormatCellsInputParser.TryParseSupportedTextRotation(text);

    public static bool IsSupportedCustomNumberFormat(string text) =>
        FormatCellsInputParser.IsSupportedCustomNumberFormat(text);

    private static bool TryValidateBorder(
        FormatCellsDialogBorderInput input,
        out FormatCellsDialogValidation? validation)
    {
        validation = null;

        if (!TryParseRequiredColor(input.LineColorText, out _))
            return Fail(BorderLineColorValidation(), out validation);

        if (BorderSideNeedsColor(input.Top.StyleText) && !TryParseRequiredColor(input.Top.ColorText, out _))
            return Fail(BorderTopColorValidation(), out validation);

        if (BorderSideNeedsColor(input.Right.StyleText) && !TryParseRequiredColor(input.Right.ColorText, out _))
            return Fail(BorderRightColorValidation(), out validation);

        if (BorderSideNeedsColor(input.Bottom.StyleText) && !TryParseRequiredColor(input.Bottom.ColorText, out _))
            return Fail(BorderBottomColorValidation(), out validation);

        if (BorderSideNeedsColor(input.Left.StyleText) && !TryParseRequiredColor(input.Left.ColorText, out _))
            return Fail(BorderLeftColorValidation(), out validation);

        return true;
    }

    private static bool IsValidDecimalPlaces(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var decimals)
        && decimals is >= 0 and <= 30;

    private static bool TryParseRequiredColor(string? text, out CellColor color) =>
        ColorInputParser.TryParseColorText(text ?? string.Empty, out color);

    private static bool TryParseOptionalColor(string? text, out CellColor? color)
    {
        color = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        if (!ColorInputParser.TryParseColorText(text, out var parsed))
            return false;

        color = parsed;
        return true;
    }

    private static CellColor? TryParseColor(string? text) =>
        ColorInputParser.TryParseColorText(text ?? string.Empty, out var color)
            ? color
            : null;

    private static TEnum? TryParseEnum<TEnum>(string? text)
        where TEnum : struct, Enum =>
        !string.IsNullOrWhiteSpace(text) &&
        Enum.TryParse<TEnum>(text, out var parsed) &&
        Enum.IsDefined(parsed)
            ? parsed
            : null;

    private static T? Changed<T>(T current, T selected)
        where T : struct =>
        EqualityComparer<T>.Default.Equals(current, selected) ? null : selected;

    private static T? ChangedOptional<T>(T? current, T? selected)
        where T : struct =>
        selected is { } value && !Nullable.Equals(current, selected) ? value : null;

    private static string? ChangedText(string? current, string? selected)
    {
        var normalized = selected?.Trim();
        return !string.IsNullOrWhiteSpace(normalized)
            && !string.Equals(current, normalized, StringComparison.Ordinal)
                ? normalized
                : null;
    }

    private static bool Fail(
        FormatCellsDialogValidation failure,
        out FormatCellsDialogValidation validation)
    {
        validation = failure;
        return false;
    }

    private static FormatCellsDialogValidation NumberDecimalPlacesValidation() =>
        new(FormatCellsDialogPlannerTab.Number, FormatCellsDialogValidationTarget.NumberDecimalPlaces, "FormatCells_InvalidDecimalPlacesMessage");

    private static FormatCellsDialogValidation NumberFormatValidation() =>
        new(FormatCellsDialogPlannerTab.Number, FormatCellsDialogValidationTarget.NumberFormat, "FormatCells_InvalidCustomNumberFormatMessage");

    private static FormatCellsDialogValidation FontSizeValidation() =>
        new(FormatCellsDialogPlannerTab.Font, FormatCellsDialogValidationTarget.FontSize, "FormatCells_InvalidFontSizeMessage");

    private static FormatCellsDialogValidation FontColorValidation() =>
        new(FormatCellsDialogPlannerTab.Font, FormatCellsDialogValidationTarget.FontColor, "FormatCells_InvalidFontColorMessage");

    private static FormatCellsDialogValidation FillColorValidation() =>
        new(FormatCellsDialogPlannerTab.Fill, FormatCellsDialogValidationTarget.FillColor, "FormatCells_InvalidFillColorMessage");

    private static FormatCellsDialogValidation FillPatternColorValidation() =>
        new(FormatCellsDialogPlannerTab.Fill, FormatCellsDialogValidationTarget.FillPatternColor, "FormatCells_InvalidPatternColorMessage");

    private static FormatCellsDialogValidation IndentLevelValidation() =>
        new(FormatCellsDialogPlannerTab.Alignment, FormatCellsDialogValidationTarget.IndentLevel, "FormatCells_InvalidIndentLevelMessage");

    private static FormatCellsDialogValidation TextRotationValidation() =>
        new(FormatCellsDialogPlannerTab.Alignment, FormatCellsDialogValidationTarget.TextRotation, "FormatCells_InvalidTextRotationMessage");

    private static FormatCellsDialogValidation BorderLineColorValidation() =>
        new(FormatCellsDialogPlannerTab.Border, FormatCellsDialogValidationTarget.BorderLineColor, "FormatCells_InvalidBorderColorMessage");

    private static FormatCellsDialogValidation BorderTopColorValidation() =>
        new(FormatCellsDialogPlannerTab.Border, FormatCellsDialogValidationTarget.BorderTopColor, "FormatCells_InvalidTopBorderColorMessage");

    private static FormatCellsDialogValidation BorderRightColorValidation() =>
        new(FormatCellsDialogPlannerTab.Border, FormatCellsDialogValidationTarget.BorderRightColor, "FormatCells_InvalidRightBorderColorMessage");

    private static FormatCellsDialogValidation BorderBottomColorValidation() =>
        new(FormatCellsDialogPlannerTab.Border, FormatCellsDialogValidationTarget.BorderBottomColor, "FormatCells_InvalidBottomBorderColorMessage");

    private static FormatCellsDialogValidation BorderLeftColorValidation() =>
        new(FormatCellsDialogPlannerTab.Border, FormatCellsDialogValidationTarget.BorderLeftColor, "FormatCells_InvalidLeftBorderColorMessage");
}
