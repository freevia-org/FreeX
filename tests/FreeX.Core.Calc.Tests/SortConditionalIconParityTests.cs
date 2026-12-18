using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

public sealed class SortConditionalIconParityTests
{
    [Fact]
    public void SortRefreshesIconThresholdWhenAnotherSheetChanges()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var settings = workbook.AddSheet("Settings");
        var address = new CellAddress(sheet.Id, 1, 1);
        var threshold = new CellAddress(settings.Id, 1, 1);
        sheet.SetCell(address, new NumberValue(50));
        settings.SetCell(threshold, new NumberValue(40));
        var rule = new ConditionalFormat
        {
            AppliesTo = new GridRange(address, address), Priority = 1,
            RuleType = CfRuleType.IconSet, IconSetStyle = "3Arrows"
        };
        rule.IconSetThresholds.AddRange([
            new CfThresholdModel(CfThresholdType.Number, "10"),
            new CfThresholdModel(CfThresholdType.Formula, "Settings!$A$1")
        ]);
        sheet.ConditionalFormats.Add(rule);
        var viewport = new ViewportService();
        SortCommand.GetEffectiveIcon(workbook, sheet, address, sheet.GetCell(address))
            .Should().Be(new CfIconOverride("3Arrows", 2));
        viewport.GetEffectiveConditionalIcon(workbook, address)!.Value.IconIndex.Should().Be(2);
        var version = sheet.ContentVersion;
        settings.SetCell(threshold, new NumberValue(60));
        sheet.ContentVersion.Should().Be(version);
        SortCommand.GetEffectiveIcon(workbook, sheet, address, sheet.GetCell(address))
            .Should().Be(new CfIconOverride("3Arrows", 1));
        viewport.GetEffectiveConditionalIcon(workbook, address)!.Value.IconIndex.Should().Be(1);
    }

    [Fact]
    public void SortUsesViewportIconsWithRelativeFormulaThresholds()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        CellAddress At(uint row, uint col) => new(sheet.Id, row, col);
        sheet.SetCell(At(1, 1), new NumberValue(35));
        sheet.SetCell(At(2, 1), new NumberValue(40));
        sheet.SetCell(At(1, 2), new NumberValue(10));
        sheet.SetCell(At(1, 3), new NumberValue(30));
        sheet.SetCell(At(2, 2), new NumberValue(30));
        sheet.SetCell(At(2, 3), new NumberValue(50));
        var range = new GridRange(At(1, 1), At(2, 1));
        var rule = new ConditionalFormat
        {
            AppliesTo = range, Priority = 1, RuleType = CfRuleType.IconSet, IconSetStyle = "3TrafficLights1"
        };
        rule.IconSetThresholds.AddRange([
            new CfThresholdModel(CfThresholdType.Formula, "B1"),
            new CfThresholdModel(CfThresholdType.Formula, "C1")
        ]);
        sheet.ConditionalFormats.Add(rule);

        var viewport = new ViewportService();
        viewport.GetEffectiveConditionalIcon(workbook, At(1, 1))!.Value.IconIndex.Should().Be(2);
        viewport.GetEffectiveConditionalIcon(workbook, At(2, 1))!.Value.IconIndex.Should().Be(1);
        SortCommand.GetEffectiveIcon(workbook, sheet, At(1, 1), sheet.GetCell(At(1, 1)))
            .Should().Be(new CfIconOverride("3TrafficLights1", 2));
        SortCommand.GetEffectiveIcon(workbook, sheet, At(2, 1), sheet.GetCell(At(2, 1)))
            .Should().Be(new CfIconOverride("3TrafficLights1", 1));

        var command = new SortCommand(sheet.Id, range,
            [new SortKey(0, true, SortOn.CellIcon, TargetIcon: new CfIconOverride("3TrafficLights1", 1))]);
        var context = new TestCommandContext(workbook);
        command.Apply(context).Success.Should().BeTrue();
        sheet.GetValue(At(1, 1)).Should().Be(new NumberValue(40));
        command.Revert(context);
        sheet.GetValue(At(1, 1)).Should().Be(new NumberValue(35));
    }

    [Fact]
    public void SortHonorsFormulaStopAndNoIconOverride()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var first = new CellAddress(sheet.Id, 1, 1);
        var second = new CellAddress(sheet.Id, 2, 1);
        var range = new GridRange(first, second);
        sheet.SetCell(first, new NumberValue(10));
        sheet.SetCell(second, new NumberValue(50));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = range, Priority = 1, RuleType = CfRuleType.Formula,
            FormulaText = "A1>40", StopIfTrue = true
        });
        var rule = new ConditionalFormat
        {
            AppliesTo = range, Priority = 2, RuleType = CfRuleType.IconSet, IconSetStyle = "3Arrows"
        };
        rule.IconSetThresholds.AddRange([
            new CfThresholdModel(CfThresholdType.Number, "20"),
            new CfThresholdModel(CfThresholdType.Number, "40")
        ]);
        rule.IconOverrides.AddRange([
            new CfIconOverride("NoIcons", 0), new CfIconOverride("3Arrows", 1), new CfIconOverride("3Arrows", 2)
        ]);
        sheet.ConditionalFormats.Add(rule);
        SortCommand.GetEffectiveIcon(workbook, sheet, first, sheet.GetCell(first)).Should().BeNull();
        SortCommand.GetEffectiveIcon(workbook, sheet, second, sheet.GetCell(second)).Should().BeNull();
    }
}
