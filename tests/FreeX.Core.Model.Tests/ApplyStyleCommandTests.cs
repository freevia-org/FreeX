using FreeX.Core.Commands;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Model.Tests;

public class ApplyStyleCommandTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UndoBlankCellFormat_RestoresInheritance(bool rowStyle)
    {
        var (wb, sheet, ctx) = Setup();
        var address = new CellAddress(sheet.Id, 2, 3);
        var bold = wb.RegisterStyle(new CellStyle { Bold = true });
        var italic = wb.RegisterStyle(new CellStyle { Italic = true });
        var defaults = rowStyle ? sheet.RowStyles : sheet.ColumnStyles;
        var index = rowStyle ? address.Row : address.Col;
        defaults[index] = bold;
        var command = new ApplyStyleCommand(sheet.Id, new GridRange(address, address),
            new StyleDiff(FillColor: new CellColor(255, 0, 0)));

        command.Apply(ctx).Success.Should().BeTrue();
        command.Revert(ctx);
        sheet.StyleOnlyCellCount.Should().Be(0);
        sheet.GetStyleOnly(address.Row, address.Col).Should().Be(bold);
        defaults[index] = italic;
        sheet.GetStyleOnly(address.Row, address.Col).Should().Be(italic);
    }

    [Fact]
    public void UndoBlankCellFormat_RestoresRunTombstoneAndProvenance()
    {
        var (wb, sheet, ctx) = Setup();
        var address = new CellAddress(sheet.Id, 2, 3);
        var bold = wb.RegisterStyle(new CellStyle { Bold = true });
        sheet.SetStyleOnlyRuns([new StyleOnlyRun(2, 2, 4, bold)]);
        sheet.ClearStyleOnly(2, 3);
        sheet.RowStyles[2] = bold;
        var command = new ApplyStyleCommand(sheet.Id, new GridRange(address, address),
            new StyleDiff(FillColor: new CellColor(255, 0, 0)));
        command.Apply(ctx).Success.Should().BeTrue();
        command.Revert(ctx);
        sheet.GetStyleOnly(2, 3).Should().BeNull();
        sheet.StyleOnlyCellCount.Should().Be(2);
        sheet.GetStyleOnly(2, 2).Should().Be(bold);

        sheet.SetStyleOnly(2, 3, wb.RegisterStyle(new CellStyle { Italic = true }));
        sheet.SetStyleOnlySource(2, 3, StyleOnlySource.Row);
        var before = sheet.CaptureStyleOnlyState(2, 3);
        command.Apply(ctx).Success.Should().BeTrue();
        command.Revert(ctx);
        sheet.CaptureStyleOnlyState(2, 3).Should().Be(before);
    }

    private static (Workbook wb, Sheet sheet, ICommandContext ctx) Setup()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        return (wb, sheet, ctx);
    }

    [Fact]
    public void ApplyBold_SetsBoldOnTargetCell()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new NumberValue(1));

        var range = new GridRange(addr, addr);
        var cmd = new ApplyStyleCommand(sheet.Id, range, new StyleDiff(Bold: true));
        cmd.Apply(ctx);

        var style = wb.GetStyle(sheet.GetCell(addr)!.StyleId);
        style.Bold.Should().BeTrue();
    }

    [Fact]
    public void ApplyBold_DoesNotChangeFontColor()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        var baseStyle = new CellStyle { FontColor = new CellColor(255, 0, 0) };
        var cell = Cell.FromValue(new NumberValue(1));
        cell.StyleId = wb.RegisterStyle(baseStyle);
        sheet.SetCell(addr, cell);

        var range = new GridRange(addr, addr);
        var cmd = new ApplyStyleCommand(sheet.Id, range, new StyleDiff(Bold: true));
        cmd.Apply(ctx);

        var style = wb.GetStyle(sheet.GetCell(addr)!.StyleId);
        style.Bold.Should().BeTrue();
        style.FontColor.Should().Be(new CellColor(255, 0, 0));
    }

    [Fact]
    public void ApplyFillPattern_SetsPatternStyleAndColor()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new NumberValue(1));

        var cmd = new ApplyStyleCommand(
            sheet.Id,
            new GridRange(addr, addr),
            new StyleDiff(
                FillColor: new CellColor(255, 255, 0),
                FillPatternStyle: CellFillPatternStyle.DarkGrid,
                FillPatternColor: new CellColor(0, 112, 192)));

        cmd.Apply(ctx);

        var style = wb.GetStyle(sheet.GetCell(addr)!.StyleId);
        style.FillColor.Should().Be(new CellColor(255, 255, 0));
        style.FillPatternStyle.Should().Be(CellFillPatternStyle.DarkGrid);
        style.FillPatternColor.Should().Be(new CellColor(0, 112, 192));
    }

    [Fact]
    public void ApplyBold_PreservesThemeColorReferences()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new NumberValue(1));
        cell.StyleId = wb.RegisterStyle(new CellStyle
        {
            FontThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1, 0.2),
            FillThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2, -0.2),
            FillPatternThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent3, 0.4)
        });
        sheet.SetCell(addr, cell);

        var cmd = new ApplyStyleCommand(sheet.Id, new GridRange(addr, addr), new StyleDiff(Bold: true));
        cmd.Apply(ctx);

        var style = wb.GetStyle(sheet.GetCell(addr)!.StyleId);
        style.Bold.Should().BeTrue();
        style.FontThemeColor.Should().Be(new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1, 0.2));
        style.FillThemeColor.Should().Be(new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2, -0.2));
        style.FillPatternThemeColor.Should().Be(new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent3, 0.4));
    }

    [Fact]
    public void ApplyExplicitColors_ClearThemeColorReferences()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new NumberValue(1));
        cell.StyleId = wb.RegisterStyle(new CellStyle
        {
            FontThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1),
            FillThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2),
            FillPatternThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent3)
        });
        sheet.SetCell(addr, cell);

        var cmd = new ApplyStyleCommand(
            sheet.Id,
            new GridRange(addr, addr),
            new StyleDiff(
                FontColor: new CellColor(10, 20, 30),
                FillColor: new CellColor(40, 50, 60),
                FillPatternColor: new CellColor(70, 80, 90)));
        cmd.Apply(ctx);

        var style = wb.GetStyle(sheet.GetCell(addr)!.StyleId);
        style.FontThemeColor.Should().BeNull();
        style.FillThemeColor.Should().BeNull();
        style.FillPatternThemeColor.Should().BeNull();
    }

    [Fact]
    public void ClearFill_RemovesPatternState()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new NumberValue(1));
        cell.StyleId = wb.RegisterStyle(new CellStyle
        {
            FillColor = new CellColor(255, 255, 0),
            FillPatternStyle = CellFillPatternStyle.DarkGrid,
            FillPatternColor = new CellColor(0, 112, 192)
        });
        sheet.SetCell(addr, cell);

        var cmd = new ApplyStyleCommand(sheet.Id, new GridRange(addr, addr), new StyleDiff(ClearFill: true));
        cmd.Apply(ctx);

        var style = wb.GetStyle(sheet.GetCell(addr)!.StyleId);
        style.FillColor.Should().BeNull();
        style.FillPatternStyle.Should().Be(CellFillPatternStyle.None);
        style.FillPatternColor.Should().BeNull();
    }

    [Fact]
    public void ApplyToRange_AllCellsUpdated()
    {
        var (wb, sheet, ctx) = Setup();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b2 = new CellAddress(sheet.Id, 2, 2);
        sheet.SetCell(a1, new NumberValue(1));
        sheet.SetCell(b2, new NumberValue(2));

        var range = new GridRange(a1, b2);
        var cmd = new ApplyStyleCommand(sheet.Id, range, new StyleDiff(Italic: true));
        cmd.Apply(ctx);

        wb.GetStyle(sheet.GetCell(a1)!.StyleId).Italic.Should().BeTrue();
        wb.GetStyle(sheet.GetCell(b2)!.StyleId).Italic.Should().BeTrue();
    }

    [Fact]
    public void Revert_RestoresOriginalStyles()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        var original = new CellStyle { Bold = true };
        var cell = Cell.FromValue(new NumberValue(1));
        cell.StyleId = wb.RegisterStyle(original);
        sheet.SetCell(addr, cell);
        var originalStyleId = cell.StyleId;

        var range = new GridRange(addr, addr);
        var cmd = new ApplyStyleCommand(sheet.Id, range, new StyleDiff(Italic: true));
        cmd.Apply(ctx);
        cmd.Revert(ctx);

        sheet.GetCell(addr)!.StyleId.Should().Be(originalStyleId);
    }

    [Fact]
    public void Apply_EmptyCellGetsStyleOnly_NotMaterialised()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 5, 5);

        var range = new GridRange(addr, addr);
        var cmd = new ApplyStyleCommand(sheet.Id, range, new StyleDiff(Bold: true));
        cmd.Apply(ctx);

        // Must NOT materialise a blank cell in the sparse dictionary
        sheet.GetCell(addr).Should().BeNull();
        // Style must be retrievable via the style-only path
        var styleOnlyId = sheet.GetStyleOnly(addr.Row, addr.Col);
        styleOnlyId.Should().NotBeNull();
        wb.GetStyle(styleOnlyId!.Value).Bold.Should().BeTrue();
    }

    [Fact]
    public void Apply_EmptyCellWithExistingStyleOnly_PreservesUnchangedProperties()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 5, 5);
        var originalStyleId = wb.RegisterStyle(new CellStyle { Bold = true });
        sheet.SetStyleOnly(addr.Row, addr.Col, originalStyleId);

        var cmd = new ApplyStyleCommand(
            sheet.Id,
            new GridRange(addr, addr),
            new StyleDiff(FillColor: new CellColor(255, 255, 0)));
        cmd.Apply(ctx);

        sheet.GetCell(addr).Should().BeNull();
        var styleOnlyId = sheet.GetStyleOnly(addr.Row, addr.Col);
        styleOnlyId.Should().NotBeNull();
        var style = wb.GetStyle(styleOnlyId!.Value);
        style.Bold.Should().BeTrue();
        style.FillColor.Should().Be(new CellColor(255, 255, 0));

        cmd.Revert(ctx);

        sheet.GetStyleOnly(addr.Row, addr.Col).Should().Be(originalStyleId);
    }

    [Fact]
    public void Revert_RemovesStyleOnlyEntryCreatedOnlyForFormatting()
    {
        var (_, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 5, 5);

        var cmd = new ApplyStyleCommand(
            sheet.Id,
            new GridRange(addr, addr),
            new StyleDiff(Bold: true));
        cmd.Apply(ctx);
        cmd.Revert(ctx);

        sheet.GetCell(addr).Should().BeNull();
        sheet.GetStyleOnly(addr.Row, addr.Col).Should().BeNull();
    }

    [Fact]
    public void ApplyStyle_ToEmptyRange_DoesNotCreateBlankCells()
    {
        var (wb, sheet, ctx) = Setup();
        var range = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 100, 26)); // 2600 empty cells

        var cmd = new ApplyStyleCommand(sheet.Id, range,
            new StyleDiff(FillColor: new CellColor(255, 0, 0)));
        cmd.Apply(ctx);

        sheet.CellCount.Should().Be(0,
            "styling empty cells must not materialise blank entries in the sparse cell dictionary");
    }

    [Fact]
    public void ApplyStyle_ToEmptyRange_ThenUndo_LeavesNoTrace()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        var range = new GridRange(addr, addr);

        var cmd = new ApplyStyleCommand(sheet.Id, range,
            new StyleDiff(FillColor: new CellColor(255, 0, 0)));
        cmd.Apply(ctx);
        cmd.Revert(ctx);

        sheet.CellCount.Should().Be(0);
        sheet.GetStyleOnly(addr.Row, addr.Col).Should().BeNull(
            "undo must remove the style-only entry");
    }

    [Fact]
    public void ApplyLockedFalse_UnlocksCellForSheetProtection()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new TextValue("editable"));

        new ApplyStyleCommand(
            sheet.Id,
            new GridRange(addr, addr),
            new StyleDiff(Locked: false)).Apply(ctx);

        wb.GetStyle(sheet.GetCell(addr)!.StyleId).Locked.Should().BeFalse();
    }

    [Fact]
    public void ApplyHiddenTrue_HidesFormulaForSheetProtection()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetFormula(addr, "A2*2");

        new ApplyStyleCommand(
            sheet.Id,
            new GridRange(addr, addr),
            new StyleDiff(Hidden: true)).Apply(ctx);

        wb.GetStyle(sheet.GetCell(addr)!.StyleId).Hidden.Should().BeTrue();
    }

    [Fact]
    public void ApplyStyleCommand_AppliesDistributedJustifyAndShrinkToFit_AndUndoRestoresOriginalStyle()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        var original = new CellStyle
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            ShrinkToFit = false
        };
        var cell = Cell.FromValue(new TextValue("aligned"));
        cell.StyleId = wb.RegisterStyle(original);
        sheet.SetCell(addr, cell);
        var originalStyleId = cell.StyleId;

        var command = new ApplyStyleCommand(
            sheet.Id,
            new GridRange(addr, addr),
            new StyleDiff(
                HAlign: HorizontalAlignment.Distributed,
                VAlign: VerticalAlignment.Justify,
                ShrinkToFit: true));

        var outcome = command.Apply(ctx);

        outcome.Success.Should().BeTrue();
        var appliedStyle = wb.GetStyle(sheet.GetCell(addr)!.StyleId);
        appliedStyle.HorizontalAlignment.Should().Be(HorizontalAlignment.Distributed);
        appliedStyle.VerticalAlignment.Should().Be(VerticalAlignment.Justify);
        appliedStyle.ShrinkToFit.Should().BeTrue();

        command.Revert(ctx);

        sheet.GetCell(addr)!.StyleId.Should().Be(originalStyleId);
        wb.GetStyle(sheet.GetCell(addr)!.StyleId).Should().Be(original);
    }

    [Fact]
    public void ApplyStyleCommand_AppliesSuperscriptAndSubscriptAsMutuallyExclusiveEffects_AndUndoRestoresOriginalStyle()
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        var original = new CellStyle { Superscript = false, Subscript = false };
        var cell = Cell.FromValue(new TextValue("x2"));
        cell.StyleId = wb.RegisterStyle(original);
        sheet.SetCell(addr, cell);
        var originalStyleId = cell.StyleId;

        var command = new ApplyStyleCommand(
            sheet.Id,
            new GridRange(addr, addr),
            new StyleDiff(Superscript: true));

        var outcome = command.Apply(ctx);

        outcome.Success.Should().BeTrue();
        var appliedStyle = wb.GetStyle(sheet.GetCell(addr)!.StyleId);
        appliedStyle.Superscript.Should().BeTrue();
        appliedStyle.Subscript.Should().BeFalse();

        var subscriptCommand = new ApplyStyleCommand(
            sheet.Id,
            new GridRange(addr, addr),
            new StyleDiff(Subscript: true));

        subscriptCommand.Apply(ctx).Success.Should().BeTrue();
        var subscriptStyle = wb.GetStyle(sheet.GetCell(addr)!.StyleId);
        subscriptStyle.Superscript.Should().BeFalse();
        subscriptStyle.Subscript.Should().BeTrue();

        subscriptCommand.Revert(ctx);
        command.Revert(ctx);

        sheet.GetCell(addr)!.StyleId.Should().Be(originalStyleId);
        wb.GetStyle(sheet.GetCell(addr)!.StyleId).Should().Be(original);
    }

    [Fact]
    public void ApplyStyleCommand_RejectsInvalidStyleChoices()
    {
        var (_, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new TextValue("kept"));
        var range = new GridRange(addr, addr);
        var original = sheet.GetCell(addr)!.Clone();
        var invalidDiffs = new[]
        {
            new StyleDiff(HAlign: (HorizontalAlignment)99),
            new StyleDiff(VAlign: (VerticalAlignment)99),
            new StyleDiff(BorderTop: new CellBorder((BorderStyle)99)),
            new StyleDiff(BorderRight: new CellBorder((BorderStyle)99)),
            new StyleDiff(BorderBottom: new CellBorder((BorderStyle)99)),
            new StyleDiff(BorderLeft: new CellBorder((BorderStyle)99))
        };

        foreach (var diff in invalidDiffs)
        {
            var outcome = new ApplyStyleCommand(sheet.Id, range, diff).Apply(ctx);

            outcome.Success.Should().BeFalse();
            sheet.GetCell(addr)!.Should().BeEquivalentTo(original);
        }
    }

    [Theory]
    [InlineData(-91)]
    [InlineData(91)]
    [InlineData(256)]
    public void ApplyStyleCommand_RejectsUnsupportedTextRotation(int rotation)
    {
        var (_, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new TextValue("kept"));
        var range = new GridRange(addr, addr);
        var originalStyleId = sheet.GetCell(addr)!.StyleId;

        var outcome = new ApplyStyleCommand(sheet.Id, range, new StyleDiff(TextRotation: rotation)).Apply(ctx);

        outcome.Success.Should().BeFalse();
        sheet.GetCell(addr)!.StyleId.Should().Be(originalStyleId);
    }

    [Theory]
    [InlineData(-90)]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(255)]
    public void ApplyStyleCommand_AcceptsSupportedTextRotation(int rotation)
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new TextValue("rotated"));
        var range = new GridRange(addr, addr);

        var outcome = new ApplyStyleCommand(sheet.Id, range, new StyleDiff(TextRotation: rotation)).Apply(ctx);

        outcome.Success.Should().BeTrue();
        wb.GetStyle(sheet.GetCell(addr)!.StyleId).TextRotation.Should().Be(rotation);
    }

    public static TheoryData<double> UnsupportedFontSizes => new()
    {
        0,
        -1,
        410,
        double.NaN,
        double.PositiveInfinity,
        double.NegativeInfinity
    };

    [Theory]
    [MemberData(nameof(UnsupportedFontSizes))]
    public void ApplyStyleCommand_RejectsUnsupportedFontSize(double fontSize)
    {
        var (_, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new TextValue("kept"));
        var originalStyleId = sheet.GetCell(addr)!.StyleId;

        var outcome = new ApplyStyleCommand(
            sheet.Id,
            new GridRange(addr, addr),
            new StyleDiff(FontSize: fontSize)).Apply(ctx);

        outcome.Success.Should().BeFalse();
        sheet.GetCell(addr)!.StyleId.Should().Be(originalStyleId);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(11)]
    [InlineData(409)]
    public void ApplyStyleCommand_AcceptsSupportedFontSize(double fontSize)
    {
        var (wb, sheet, ctx) = Setup();
        var addr = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(addr, new TextValue("resized"));

        var outcome = new ApplyStyleCommand(
            sheet.Id,
            new GridRange(addr, addr),
            new StyleDiff(FontSize: fontSize)).Apply(ctx);

        outcome.Success.Should().BeTrue();
        wb.GetStyle(sheet.GetCell(addr)!.StyleId).FontSize.Should().Be(fontSize);
    }

    [Fact]
    public void ClearConditionalFormatsCommand_RemovesRulesInRangeAndUndoRestores()
    {
        var (_, sheet, ctx) = Setup();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b2 = new CellAddress(sheet.Id, 2, 2);
        var inRange = new ConditionalFormat
        {
            AppliesTo = new GridRange(a1, a1),
            RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan,
            Value1 = "1"
        };
        var outsideRange = new ConditionalFormat
        {
            AppliesTo = new GridRange(b2, b2),
            RuleType = CfRuleType.CellValue,
            Operator = CfOperator.LessThan,
            Value1 = "10"
        };
        sheet.ConditionalFormats.Add(inRange);
        sheet.ConditionalFormats.Add(outsideRange);

        var command = new ClearConditionalFormatsCommand(sheet.Id, new GridRange(a1, a1));

        command.Apply(ctx).Success.Should().BeTrue();

        sheet.ConditionalFormats.Should().Equal(outsideRange);

        command.Revert(ctx);

        sheet.ConditionalFormats.Should().Equal(inRange, outsideRange);
    }

    [Fact]
    public void ClearConditionalFormatsCommand_RejectsProtectedSheet()
    {
        var (_, sheet, ctx) = Setup();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(a1, a1),
            RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan,
            Value1 = "1"
        });
        sheet.IsProtected = true;

        var outcome = new ClearConditionalFormatsCommand(sheet.Id, new GridRange(a1, a1)).Apply(ctx);

        outcome.Success.Should().BeFalse();
        sheet.ConditionalFormats.Should().HaveCount(1);
    }

    [Fact]
    public void GroupedApplyStyle_ToEmptyRange_DoesNotCreateBlankCells()
    {
        var wb = new Workbook("T");
        var sheet1 = wb.AddSheet("S1");
        var sheet2 = wb.AddSheet("S2");
        var ctx = new TestCommandContext(wb);

        var range = new GridRange(
            new CellAddress(sheet1.Id, 1, 1),
            new CellAddress(sheet1.Id, 10, 5));

        var cmd = new GroupedApplyStyleCommand(
            [sheet1.Id, sheet2.Id],
            range,
            new StyleDiff(Bold: true));
        cmd.Apply(ctx);

        sheet1.CellCount.Should().Be(0, "styling empty cells must not materialise blank entries");
        sheet2.CellCount.Should().Be(0, "styling empty cells must not materialise blank entries");
    }

    [Fact]
    public void GroupedApplyStyle_ToEmptyRange_ThenUndo_LeavesNoTrace()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);
        var range = new GridRange(addr, addr);

        var cmd = new GroupedApplyStyleCommand(
            [sheet.Id],
            range,
            new StyleDiff(Bold: true));
        cmd.Apply(ctx);
        cmd.Revert(ctx);

        sheet.CellCount.Should().Be(0);
        sheet.GetStyleOnly(1, 1).Should().BeNull("undo must remove the style-only entry");
    }
}
