using FluentAssertions;
using FreeX.App.Presentation.FormatCells;
using FreeX.App.Services;
using FreeX.Core.Model;
using CellHAlign = FreeX.Core.Model.HorizontalAlignment;
using CellVAlign = FreeX.Core.Model.VerticalAlignment;

namespace FreeX.App.Services.Tests;

public sealed class FormatCellsDialogPlannerTests
{
    [Fact]
    public void AlignmentLayout_UsesWpfDialogSpacingContract()
    {
        FormatCellsDialogAlignmentLayout.ContentInset.Should().Be(8);
        FormatCellsDialogAlignmentLayout.TabHeaderHeight.Should().Be(20);
        FormatCellsDialogAlignmentLayout.LabelTopMargin.Should().Be(4);
        FormatCellsDialogAlignmentLayout.LabelBottomMargin.Should().Be(2);
        FormatCellsDialogAlignmentLayout.FollowupLabelTopMargin.Should().Be(8);
        FormatCellsDialogAlignmentLayout.CheckBoxTopMargin.Should().Be(8);
        FormatCellsDialogAlignmentLayout.FollowupCheckBoxTopMargin.Should().Be(6);
        FormatCellsDialogAlignmentLayout.CheckBoxHeight.Should().Be(16);
        FormatCellsDialogAlignmentLayout.ControlHeight.Should().Be(24);
    }

    [Fact]
    public void TryCreateResult_BuildsStyleDiffBorderSelectionAndMergeDecision()
    {
        var input = ValidInput() with
        {
            Border = ValidInput().Border with
            {
                ClearPresetRequested = false,
                OutlinePreset = new CellBorder(BorderStyle.Thick, new CellColor(1, 2, 3)),
                InsidePreset = new CellBorder(BorderStyle.Dashed, new CellColor(4, 5, 6))
            }
        };

        FormatCellsDialogPlanner.TryCreateResult(new CellStyle(), input, WorkbookTheme.Office, out var result, out var validation)
            .Should()
            .BeTrue();

        validation.Should().BeNull();
        result.Should().NotBeNull();
        result!.Diff.NumberFormat.Should().Be("EUR#,##0.000;(EUR#,##0.000)");
        result.Diff.FontName.Should().Be("Verdana");
        result.Diff.FontSize.Should().Be(13.5);
        result.Diff.Bold.Should().BeTrue();
        result.Diff.Italic.Should().BeTrue();
        result.Diff.Underline.Should().BeFalse();
        result.Diff.DoubleUnderline.Should().BeTrue();
        result.Diff.FontColor.Should().Be(new CellColor(192, 0, 0));
        result.Diff.FillColor.Should().Be(new CellColor(0, 176, 80));
        result.Diff.FillPatternStyle.Should().Be(CellFillPatternStyle.DarkGrid);
        result.Diff.FillPatternColor.Should().Be(new CellColor(91, 155, 213));
        result.Diff.HAlign.Should().Be(CellHAlign.Right);
        result.Diff.VAlign.Should().Be(CellVAlign.Center);
        result.Diff.WrapText.Should().BeTrue();
        result.Diff.ShrinkToFit.Should().BeTrue();
        result.Diff.IndentLevel.Should().Be(7);
        result.Diff.TextRotation.Should().Be(-45);
        result.Diff.ReadingOrder.Should().Be(CellReadingOrder.RightToLeft);
        result.Diff.BorderTop.Should().Be(new CellBorder(BorderStyle.Thin, new CellColor(255, 192, 0)));
        result.Diff.BorderRight.Should().Be(new CellBorder(BorderStyle.Medium, new CellColor(68, 114, 196)));
        result.Diff.BorderBottom.Should().Be(new CellBorder(BorderStyle.Dashed, new CellColor(112, 173, 71)));
        result.Diff.BorderLeft.Should().Be(new CellBorder(BorderStyle.Double, new CellColor(237, 125, 49)));
        result.Diff.Locked.Should().BeFalse();
        result.Diff.Hidden.Should().BeTrue();
        result.BorderSelection.Outline.Should().Be(new CellBorder(BorderStyle.Thick, new CellColor(1, 2, 3)));
        result.BorderSelection.Inside.Should().Be(new CellBorder(BorderStyle.Dashed, new CellColor(4, 5, 6)));
        result.MergeCells.Should().BeTrue();
    }

    [Fact]
    public void TryCreateResult_ReportsValidationTargetsForInvalidDialogInputs()
    {
        AssertValidation(
            ValidInput() with { Font = ValidInput().Font with { FontColorText = "not-a-color" } },
            FormatCellsDialogPlannerTab.Font,
            FormatCellsDialogValidationTarget.FontColor,
            "FormatCells_InvalidFontColorMessage");

        AssertValidation(
            ValidInput() with { Fill = ValidInput().Fill with { FillColorText = "not-a-color" } },
            FormatCellsDialogPlannerTab.Fill,
            FormatCellsDialogValidationTarget.FillColor,
            "FormatCells_InvalidFillColorMessage");

        AssertValidation(
            ValidInput() with { Number = ValidInput().Number with { DecimalPlacesText = "31" } },
            FormatCellsDialogPlannerTab.Number,
            FormatCellsDialogValidationTarget.NumberDecimalPlaces,
            "FormatCells_InvalidDecimalPlacesMessage");

        AssertValidation(
            ValidInput() with { Number = ValidInput().Number with { Category = "Custom", FormatText = "[bad" } },
            FormatCellsDialogPlannerTab.Number,
            FormatCellsDialogValidationTarget.NumberFormat,
            "FormatCells_InvalidCustomNumberFormatMessage");

        AssertValidation(
            ValidInput() with { Font = ValidInput().Font with { FontSizeText = "0" } },
            FormatCellsDialogPlannerTab.Font,
            FormatCellsDialogValidationTarget.FontSize,
            "FormatCells_InvalidFontSizeMessage");

        AssertValidation(
            ValidInput() with { Alignment = ValidInput().Alignment with { TextRotationText = "91" } },
            FormatCellsDialogPlannerTab.Alignment,
            FormatCellsDialogValidationTarget.TextRotation,
            "FormatCells_InvalidTextRotationMessage");

        AssertValidation(
            ValidInput() with
            {
                Border = ValidInput().Border with
                {
                    Right = ValidInput().Border.Right with { ColorText = "not-a-color" }
                }
            },
            FormatCellsDialogPlannerTab.Border,
            FormatCellsDialogValidationTarget.BorderRightColor,
            "FormatCells_InvalidRightBorderColorMessage");
    }

    [Fact]
    public void TryCreateResult_AcceptsExcelMaximumFontSize()
    {
        var input = ValidInput() with
        {
            Font = ValidInput().Font with { FontSizeText = "409" }
        };

        FormatCellsDialogPlanner.TryCreateResult(new CellStyle(), input, WorkbookTheme.Office, out var result, out var validation)
            .Should()
            .BeTrue();

        validation.Should().BeNull();
        result!.Diff.FontSize.Should().Be(FormatCellsInputParser.MaxFontSize);
    }

    [Theory]
    [InlineData("409.01")]
    [InlineData("410")]
    [InlineData("5000")]
    public void TryCreateResult_RejectsFontSizesAboveExcelMaximum(string fontSizeText)
    {
        var input = ValidInput() with
        {
            Font = ValidInput().Font with { FontSizeText = fontSizeText }
        };

        AssertValidation(
            input,
            FormatCellsDialogPlannerTab.Font,
            FormatCellsDialogValidationTarget.FontSize,
            "FormatCells_InvalidFontSizeMessage");
    }

    [Fact]
    public void ParsingHelpers_UseNeutralFormatCellsInputParserContract()
    {
        FormatCellsDialogPlanner.TryParseFontSize("409.01")
            .Should()
            .Be(FormatCellsInputParser.TryParseFontSize("409.01"));
        FormatCellsDialogPlanner.TryParseIndentLevel("99")
            .Should()
            .Be(FormatCellsInputParser.TryParseIndentLevel("99"));
        FormatCellsDialogPlanner.TryParseSupportedTextRotation("255")
            .Should()
            .Be(FormatCellsInputParser.TryParseSupportedTextRotation("255"));
        FormatCellsDialogPlanner.IsSupportedCustomNumberFormat("0;0;0;@;extra")
            .Should()
            .Be(FormatCellsInputParser.IsSupportedCustomNumberFormat("0;0;0;@;extra"));
    }

    [Fact]
    public void TryCreateResult_AllowsBlankSideColorsWhenBorderSideIsNone()
    {
        var current = new CellStyle
        {
            BorderTop = new CellBorder(BorderStyle.Thin, new CellColor(1, 2, 3))
        };
        var input = ValidInput() with
        {
            Border = ValidInput().Border with
            {
                Top = new FormatCellsDialogBorderSideInput(nameof(BorderStyle.None), "")
            }
        };

        FormatCellsDialogPlanner.TryCreateResult(current, input, WorkbookTheme.Office, out var result, out var validation)
            .Should()
            .BeTrue();

        validation.Should().BeNull();
        result!.Diff.BorderTop.Should().Be(new CellBorder(BorderStyle.None, new CellColor(1, 2, 3)));
    }

    [Fact]
    public void ChoiceHelpers_NormalizeFontFillAndBorderSelections()
    {
        var labels = Labels;
        FormatCellsDialogPlanner.FontStyleLabel(bold: true, italic: true, labels).Should().Be("Bold Italic");
        FormatCellsDialogPlanner.IsSingleUnderlineSelected("Single Accounting", labels).Should().BeTrue();
        FormatCellsDialogPlanner.IsDoubleUnderlineSelected("Double Accounting", labels).Should().BeTrue();
        FormatCellsDialogPlanner.ResolveSelectedFontName("  Typed Font  ", "Selected").Should().Be("Typed Font");

        var fillChoices = FormatCellsDialogPlanner.CreateFillPatternDisplayChoices(key =>
            key == "FormatCells_FillPatternDarkGrid" ? "Diagonal Crosshatch" : key);
        FormatCellsDialogPlanner.ResolveFillPatternStyle("Diagonal Crosshatch", fillChoices)
            .Should()
            .Be(CellFillPatternStyle.DarkGrid);
        FormatCellsDialogPlanner.GetFillPatternResourceKey(CellFillPatternStyle.DarkGrid)
            .Should()
            .Be("FormatCells_FillPatternDarkGrid");

        FormatCellsDialogPlanner.NextBorderSideStyle(nameof(BorderStyle.Thin), nameof(BorderStyle.Dashed))
            .Should()
            .Be(BorderStyle.None);
        FormatCellsDialogPlanner.NextBorderSideStyle(nameof(BorderStyle.None), nameof(BorderStyle.Dashed))
            .Should()
            .Be(BorderStyle.Dashed);
        FormatCellsDialogPlanner.CreateSelectedBorderLine("not-real", "#7030A0")
            .Should()
            .Be(new CellBorder(BorderStyle.Thin, new CellColor(112, 48, 160)));
    }

    [Fact]
    public void TryCreateCompactPlan_BuildsOnlyChangedRendererNeutralValues()
    {
        var input = ValidCompactInput() with
        {
            WrapText = true,
            FontSizeText = "12",
            FillColorText = "#010203",
            BorderPreset = CellBorderPreset.Outside,
            BorderStyle = BorderStyle.Medium,
            BorderColor = new CellColor(4, 5, 6)
        };

        FormatCellsDialogPlanner.TryCreateCompactPlan(input, out var plan, out var validation)
            .Should()
            .BeTrue();

        validation.Should().BeNull();
        plan!.Request.WrapText.Should().BeTrue();
        plan.Request.FontSize.Should().Be(12);
        plan.Request.FillColor.Should().Be(new CellColor(1, 2, 3));
        plan.Request.Bold.Should().BeNull();
        plan.BorderPreset.Should().Be(CellBorderPreset.Outside);
        plan.BorderStyle.Should().Be(BorderStyle.Medium);
        plan.BorderColor.Should().Be(new CellColor(4, 5, 6));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void CompactFontColor_OnlyAutomaticOrNormalClearsTheThemeLink(bool automatic, bool normal)
    {
        var current = CellStyle.Default.Clone();
        current.FontColor = CellColor.Black;
        current.FontThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1);
        var input = ValidCompactInput() with
        {
            CurrentStyle = current,
            FontColor = null,
            ClearFontColor = automatic,
            UseNormalFont = normal
        };

        FormatCellsDialogPlanner.TryCreateCompactPlan(input, out var plan, out _).Should().BeTrue();
        var result = FormatCellsCompactPlanner.Plan(plan!.Request).ApplyTo(current);
        result.FontThemeColor.Should().Be(automatic || normal ? null : current.FontThemeColor);
        result.FontColor.Should().Be(CellColor.Black);
    }

    [Fact]
    public void CompactFontColor_PreservesSelectedThemeAndAllowsExplicitRgbToUnlinkIt()
    {
        var current = CellStyle.Default.Clone();
        var theme = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2, 0.6);
        var color = WorkbookTheme.Office.ResolveColor(theme.Slot, theme.Tint);
        var input = ValidCompactInput() with { CurrentStyle = current, FontColor = color, SelectedFontThemeColor = theme };

        FormatCellsDialogPlanner.TryCreateCompactPlan(input, out var plan, out _).Should().BeTrue();
        var linked = FormatCellsCompactPlanner.Plan(plan!.Request).ApplyTo(current);
        linked.FontThemeColor.Should().Be(theme);
        linked.ResolveFontColor(WorkbookTheme.Office.WithColor(theme.Slot, new CellColor(12, 34, 56)))
            .Should().Be(WorkbookTheme.Office.WithColor(theme.Slot, new CellColor(12, 34, 56)).ResolveColor(theme.Slot, theme.Tint));

        input = input with { CurrentStyle = linked, SelectedFontThemeColor = null };
        FormatCellsDialogPlanner.TryCreateCompactPlan(input, out plan, out _).Should().BeTrue();
        var explicitColor = FormatCellsCompactPlanner.Plan(plan!.Request).ApplyTo(linked);
        explicitColor.FontThemeColor.Should().BeNull();
        explicitColor.FontColor.Should().Be(color);
    }

    [Fact]
    public void CompactFillColors_PreserveSelectedThemeLinksAndClearThemForExplicitRgb()
    {
        var current = CellStyle.Default.Clone();
        var fillLink = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1, 0.6);
        var patternLink = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2, -0.25);
        var fill = fillLink.Resolve(WorkbookTheme.Office);
        var pattern = patternLink.Resolve(WorkbookTheme.Office);
        var input = ValidCompactInput() with
        {
            CurrentStyle = current,
            FillColorText = $"#{fill.R:X2}{fill.G:X2}{fill.B:X2}",
            FillPatternColorText = $"#{pattern.R:X2}{pattern.G:X2}{pattern.B:X2}",
            SelectedFillThemeColor = fillLink,
            SelectedFillPatternThemeColor = patternLink
        };
        FormatCellsDialogPlanner.TryCreateCompactPlan(input, out var plan, out _).Should().BeTrue();
        var linked = FormatCellsCompactPlanner.Plan(plan!.Request).ApplyTo(current);
        linked.FillThemeColor.Should().Be(fillLink);
        linked.FillPatternThemeColor.Should().Be(patternLink);

        input = input with { CurrentStyle = linked, SelectedFillThemeColor = null, SelectedFillPatternThemeColor = null };
        FormatCellsDialogPlanner.TryCreateCompactPlan(input, out plan, out _).Should().BeTrue();
        var explicitColors = FormatCellsCompactPlanner.Plan(plan!.Request).ApplyTo(linked);
        explicitColors.FillThemeColor.Should().BeNull();
        explicitColors.FillPatternThemeColor.Should().BeNull();
        explicitColors.FillColor.Should().Be(fill);
        explicitColors.FillPatternColor.Should().Be(pattern);
    }

    [Theory]
    [InlineData("Single Accounting", true, false)]
    [InlineData("Double Accounting", true, true)]
    [InlineData("Double", false, true)]
    public void CompactPlan_PreservesAccountingUnderlineVariant(string label, bool accounting, bool doubleLine)
    {
        var input = ValidCompactInput() with
        {
            Underline = !doubleLine,
            DoubleUnderline = doubleLine,
            UnderlineLabel = label,
            UnderlineLabels = Labels
        };
        FormatCellsDialogPlanner.TryCreateCompactPlan(input, out var plan, out _).Should().BeTrue();
        var diff = FormatCellsCompactPlanner.Plan(plan!.Request);
        var style = diff.ApplyTo(new CellStyle());
        style.AccountingUnderline.Should().Be(accounting);
        style.DoubleUnderline.Should().Be(doubleLine);
    }

    [Theory]
    [InlineData(false, "Double Accounting", true)]
    [InlineData(true, "Single Accounting", false)]
    public void CompactPlan_SwitchingAccountingVariantsKeepsAccounting(bool wasDouble, string label, bool isDouble)
    {
        var current = CellStyle.Default.Clone();
        current.Underline = !wasDouble;
        current.DoubleUnderline = wasDouble;
        current.AccountingUnderline = true;
        var input = ValidCompactInput() with
        {
            CurrentStyle = current,
            Underline = !isDouble,
            DoubleUnderline = isDouble,
            UnderlineLabel = label,
            UnderlineLabels = Labels
        };
        FormatCellsDialogPlanner.TryCreateCompactPlan(input, out var plan, out _).Should().BeTrue();
        var result = FormatCellsCompactPlanner.Plan(plan!.Request).ApplyTo(current);
        result.AccountingUnderline.Should().BeTrue();
        result.DoubleUnderline.Should().Be(isDouble);
    }

    [Fact]
    public void TryCreateCompactPlan_CarriesChangedTextDirectionOnly()
    {
        FormatCellsDialogPlanner.TryCreateCompactPlan(ValidCompactInput(), out var unchanged, out _).Should().BeTrue();
        unchanged!.Request.ReadingOrder.Should().BeNull();

        FormatCellsDialogPlanner.TryCreateCompactPlan(
            ValidCompactInput() with { ReadingOrder = CellReadingOrder.Context },
            out var same,
            out _).Should().BeTrue();
        same!.Request.ReadingOrder.Should().BeNull();

        FormatCellsDialogPlanner.TryCreateCompactPlan(
            ValidCompactInput() with { ReadingOrder = CellReadingOrder.RightToLeft },
            out var changed,
            out _).Should().BeTrue();
        changed!.Request.ReadingOrder.Should().Be(CellReadingOrder.RightToLeft);
        FormatCellsCompactPlanner.Plan(changed.Request).ReadingOrder.Should().Be(CellReadingOrder.RightToLeft);
    }

    [Fact]
    public void TryCreateCompactPlan_UsesExcelFontLimitAndSharedValidationDescriptor()
    {
        var input = ValidCompactInput() with { FontSizeText = "410" };

        FormatCellsDialogPlanner.TryCreateCompactPlan(input, out var plan, out var validation)
            .Should()
            .BeFalse();

        plan.Should().BeNull();
        validation.Should().Be(new FormatCellsDialogValidation(
            FormatCellsDialogPlannerTab.Font,
            FormatCellsDialogValidationTarget.FontSize,
            "FormatCells_InvalidFontSizeMessage"));
    }

    [Fact]
    public void AvaloniaFormatCells_DelegatesParsingAndRequestAssemblyToSharedPlanner()
    {
        var source = File.ReadAllText(RepositoryFileLocator.Find(
            "src",
            "FreeX.App.Avalonia",
            "MainWindow.cs"));

        source.Should().Contain("FormatCellsDialogPlanner.TryCreateCompactPlan(")
            .And.NotContain("TryReadFormatCellsFontSize")
            .And.NotContain("TryReadFormatCellsIndentLevel")
            .And.NotContain("TryReadFormatCellsTextRotation")
            .And.NotContain("new FormatCellsCompactRequest(");
    }

    [Fact]
    public void AvaloniaFormatCells_UsesSharedCompactDialogWindowPolicy()
    {
        var source = File.ReadAllText(RepositoryFileLocator.Find(
            "src",
            "FreeX.App.Avalonia",
            "MainWindow.cs"));

        source.Should().Contain("private sealed class FormatCellsDialogWindow : AvaloniaDialogWindow")
            .And.NotContain("private sealed class FormatCellsDialogWindow : Window");
    }

    private static void AssertValidation(
        FormatCellsDialogInput input,
        FormatCellsDialogPlannerTab expectedTab,
        FormatCellsDialogValidationTarget expectedTarget,
        string expectedMessageResourceKey)
    {
        FormatCellsDialogPlanner.TryCreateResult(new CellStyle(), input, WorkbookTheme.Office, out var result, out var validation)
            .Should()
            .BeFalse();

        result.Should().BeNull();
        validation.Should().Be(new FormatCellsDialogValidation(
            expectedTab,
            expectedTarget,
            expectedMessageResourceKey));
    }

    private static FormatCellsDialogInput ValidInput() =>
        new(
            Number: new FormatCellsDialogNumberInput(
                Category: "Currency",
                FormatText: "Currency ($#,##0.00)",
                FormatSelectedIndex: 0,
                DecimalPlacesText: "3",
                Symbol: "EUR",
                NegativeIndex: 2),
            Font: new FormatCellsDialogFontInput(
                Labels,
                FontNameText: "  Verdana  ",
                SelectedFontName: null,
                FontSizeText: "13.5",
                FontStyleLabel: "Bold Italic",
                UnderlineLabel: "Double Accounting",
                DoubleUnderline: false,
                Strikethrough: true,
                Superscript: true,
                Subscript: false,
                FontColorText: "#C00000"),
            Fill: new FormatCellsDialogFillInput(
                FillColorText: "#00B050",
                FillPatternColorText: "#5B9BD5",
                FillPatternStyle: CellFillPatternStyle.DarkGrid,
                ClearFill: false),
            Alignment: new FormatCellsDialogAlignmentInput(
                HorizontalAlignmentText: nameof(CellHAlign.Right),
                VerticalAlignmentText: nameof(CellVAlign.Center),
                WrapText: true,
                ShrinkToFit: true,
                IndentLevelText: "7",
                TextRotationText: "-45",
                InitialMergeCells: false,
                MergeCells: true,
                ReadingOrderText: nameof(CellReadingOrder.RightToLeft)),
            Border: new FormatCellsDialogBorderInput(
                LineColorText: "#7030A0",
                Top: new FormatCellsDialogBorderSideInput(nameof(BorderStyle.Thin), "#FFC000"),
                Right: new FormatCellsDialogBorderSideInput(nameof(BorderStyle.Medium), "#4472C4"),
                Bottom: new FormatCellsDialogBorderSideInput(nameof(BorderStyle.Dashed), "#70AD47"),
                Left: new FormatCellsDialogBorderSideInput(nameof(BorderStyle.Double), "#ED7D31"),
                ClearPresetRequested: false,
                OutlinePreset: null,
                InsidePreset: null),
            Protection: new FormatCellsDialogProtectionInput(
                Locked: false,
                Hidden: true));

    private static FormatCellsCompactDialogInput ValidCompactInput()
    {
        var current = CellStyle.Default.Clone();
        return new FormatCellsCompactDialogInput(
            CurrentStyle: current,
            CurrentNumberFormat: current.NumberFormat,
            InitialMergeCells: false,
            Number: new FormatCellsDialogNumberInput(
                Category: "General",
                FormatText: "General",
                FormatSelectedIndex: 0,
                DecimalPlacesText: "2",
                Symbol: "$",
                NegativeIndex: 0),
            HorizontalAlignment: current.HorizontalAlignment,
            VerticalAlignment: current.VerticalAlignment,
            WrapText: current.WrapText,
            ShrinkToFit: current.ShrinkToFit,
            MergeCells: false,
            IndentLevelText: current.IndentLevel.ToString(),
            TextRotationText: current.TextRotation.ToString(),
            UseNormalFont: false,
            Bold: current.Bold,
            Italic: current.Italic,
            Underline: current.Underline,
            DoubleUnderline: current.DoubleUnderline,
            Strikethrough: current.Strikethrough,
            Superscript: current.Superscript,
            Subscript: current.Subscript,
            FontNameText: current.FontName,
            FontSizeText: current.FontSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FontColor: current.FontColor,
            FillColorText: "",
            ClearFill: false,
            FillPatternStyle: current.FillPatternStyle,
            FillPatternColorText: "",
            Locked: current.Locked,
            Hidden: current.Hidden,
            BorderPreset: null,
            BorderStyle: BorderStyle.Thin,
            BorderColor: null,
            BorderTop: null,
            BorderRight: null,
            BorderBottom: null,
            BorderLeft: null);
    }

    private static FormatCellsDialogFontLabels Labels { get; } =
        new(
            Regular: "Regular",
            Italic: "Italic",
            Bold: "Bold",
            BoldItalic: "Bold Italic",
            UnderlineNone: "None",
            UnderlineSingle: "Single",
            UnderlineDouble: "Double",
            UnderlineSingleAccounting: "Single Accounting",
            UnderlineDoubleAccounting: "Double Accounting");

    // ── freex-theme-border-color-F1: dialog write-back ───────────────────────
    //
    // The colour boxes carry RGB text only. Before the fix, pressing OK submitted that RGB and
    // StyleDiff.ApplyTo cleared CellStyle.FontThemeColor / FillThemeColor / FillPatternThemeColor and
    // CellBorder.ThemeColor -- so merely OPENING Format Cells on a theme-styled cell and clicking OK
    // silently unlinked it from the theme, and it stopped following later Theme Colors swaps.

    private static WorkbookTheme ThemeWithAccent1(CellColor accent1) =>
        WorkbookTheme.Office.WithColor(WorkbookThemeColorSlot.Accent1, accent1);

    private static CellStyle ThemeLinkedStyle() =>
        new()
        {
            // Baked RGBs deliberately disagree with what Accent1 resolves to, as a stale load-time
            // bake would.
            FontColor = new CellColor(1, 2, 3),
            FontThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1),
            FillColor = new CellColor(4, 5, 6),
            FillThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1),
            FillPatternColor = new CellColor(7, 8, 9),
            FillPatternThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1),
            BorderTop = new CellBorder(
                BorderStyle.Thin,
                new CellColor(10, 11, 12),
                new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1)),
        };

    private static string Hex(CellColor c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Rebuilds the input exactly as the dialog seeds its boxes: from the RESOLVED colours.</summary>
    private static FormatCellsDialogInput UntouchedInputFor(CellStyle style, WorkbookTheme theme)
    {
        var baseInput = ValidInput();
        return baseInput with
        {
            Font = baseInput.Font with { FontColorText = Hex(style.ResolveFontColor(theme)) },
            Fill = baseInput.Fill with
            {
                FillColorText = Hex(style.ResolveFillColor(theme)!.Value),
                FillPatternColorText = Hex(style.ResolveFillPatternColor(theme)!.Value),
            },
            Border = baseInput.Border with
            {
                Top = new FormatCellsDialogBorderSideInput(
                    nameof(BorderStyle.Thin),
                    Hex(style.BorderTop.ResolveColor(theme))),
            },
        };
    }

    [Fact]
    public void TryCreateResult_UntouchedThemeColors_KeepTheirThemeLinks()
    {
        var theme = ThemeWithAccent1(new CellColor(200, 10, 20));
        var style = ThemeLinkedStyle();

        FormatCellsDialogPlanner.TryCreateResult(
                style, UntouchedInputFor(style, theme), theme, out var result, out var validation)
            .Should().BeTrue();
        validation.Should().BeNull();

        var applied = result!.Diff.ApplyTo(style);

        applied.FontThemeColor.Should().Be(style.FontThemeColor);
        applied.FillThemeColor.Should().Be(style.FillThemeColor);
        applied.FillPatternThemeColor.Should().Be(style.FillPatternThemeColor);
        applied.BorderTop.ThemeColor.Should().Be(style.BorderTop.ThemeColor);
    }

    [Fact]
    public void TryCreateResult_UntouchedThemeColors_StillFollowALaterThemeSwap()
    {
        // The point of keeping the link: the cell must re-resolve under a NEW theme after the OK.
        var theme = ThemeWithAccent1(new CellColor(200, 10, 20));
        var style = ThemeLinkedStyle();

        FormatCellsDialogPlanner.TryCreateResult(
                style, UntouchedInputFor(style, theme), theme, out var result, out _)
            .Should().BeTrue();
        var applied = result!.Diff.ApplyTo(style);

        var swapped = ThemeWithAccent1(new CellColor(20, 200, 10));
        applied.ResolveFontColor(swapped).Should().Be(new CellColor(20, 200, 10));
        applied.ResolveFillColor(swapped).Should().Be(new CellColor(20, 200, 10));
        applied.ResolveFillPatternColor(swapped).Should().Be(new CellColor(20, 200, 10));
        applied.BorderTop.ResolveColor(swapped).Should().Be(new CellColor(20, 200, 10));
    }

    [Fact]
    public void TryCreateResult_ExplicitlyRepickedColors_DropTheThemeLink()
    {
        // Picking a literal RGB is exactly what "unlink from the theme" means, so the link must go.
        var theme = ThemeWithAccent1(new CellColor(200, 10, 20));
        var style = ThemeLinkedStyle();
        var untouched = UntouchedInputFor(style, theme);
        var repicked = untouched with
        {
            Font = untouched.Font with { FontColorText = "#123456" },
            Fill = untouched.Fill with
            {
                FillColorText = "#654321",
                FillPatternColorText = "#ABCDEF",
            },
            Border = untouched.Border with
            {
                Top = new FormatCellsDialogBorderSideInput(nameof(BorderStyle.Thin), "#0F0F0F"),
            },
        };

        FormatCellsDialogPlanner.TryCreateResult(style, repicked, theme, out var result, out _)
            .Should().BeTrue();
        var applied = result!.Diff.ApplyTo(style);

        applied.FontThemeColor.Should().BeNull();
        applied.FillThemeColor.Should().BeNull();
        applied.FillPatternThemeColor.Should().BeNull();
        applied.BorderTop.ThemeColor.Should().BeNull();

        applied.FontColor.Should().Be(new CellColor(0x12, 0x34, 0x56));
        applied.BorderTop.Color.Should().Be(new CellColor(0x0F, 0x0F, 0x0F));
        // And a later theme swap must NOT move them any more.
        applied.ResolveFontColor(ThemeWithAccent1(new CellColor(20, 200, 10)))
            .Should().Be(new CellColor(0x12, 0x34, 0x56));
    }

    [Fact]
    public void TryCreateResult_PlainRgbStyle_IsUnaffectedByTheThemeArgument()
    {
        // No-regression: a style with no theme links must behave exactly as before.
        var style = new CellStyle { FontColor = new CellColor(0, 112, 192) };

        FormatCellsDialogPlanner.TryCreateResult(
                style, ValidInput(), ThemeWithAccent1(new CellColor(200, 10, 20)), out var result, out _)
            .Should().BeTrue();

        result!.Diff.FontThemeColor.Should().BeNull();
        result.Diff.FillThemeColor.Should().BeNull();
        result.Diff.FillPatternThemeColor.Should().BeNull();
        result.Diff.FontColor.Should().Be(new CellColor(192, 0, 0));
    }
}
