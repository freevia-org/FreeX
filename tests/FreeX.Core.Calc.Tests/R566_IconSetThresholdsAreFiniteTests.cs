using FluentAssertions;

using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>
/// r566: malformed and non-finite icon-set thresholds must not collapse the icon scale. The sort
/// path delegates to the viewport's shared conditional-format evaluator, so these checks protect
/// against reintroducing a separate threshold implementation.
///
/// <para>A non-finite threshold must not silently collapse the scale or produce a misleading sort
/// order. The viewport and Sort On: Cell Icon must agree on every resolved icon.</para>
/// </summary>
public sealed class R566_IconSetThresholdsAreFiniteTests
{
    private static (Workbook Workbook, Sheet Sheet) SheetWithIconRule(string secondThreshold)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");

        var rule = new ConditionalFormat
        {
            RuleType = CfRuleType.IconSet,
            IconSetStyle = "3TrafficLights1",
            Priority = 1,
            // The resolver skips any rule whose ranges do not contain the address. My first draft
            // omitted this, and the NON-VACUITY test is what caught it: every hostile case
            // "passed" by returning null for a reason unrelated to the threshold.
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 10, 10)),
        };
        rule.IconSetThresholds.Add(new CfThresholdModel(CfThresholdType.Number, "0"));
        rule.IconSetThresholds.Add(new CfThresholdModel(CfThresholdType.Number, secondThreshold));
        rule.IconSetThresholds.Add(new CfThresholdModel(CfThresholdType.Number, "100"));
        sheet.ConditionalFormats.Add(rule);

        return (workbook, sheet);
    }

    private static int? IconIdFor(string secondThreshold, double cellValue)
    {
        var (workbook, sheet) = SheetWithIconRule(secondThreshold);
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new NumberValue(cellValue));

        return SortCommand
            .GetEffectiveIcon(workbook, sheet, address, sheet.GetCell(address), null)
            ?.IconId;
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("1e400")]
    public void An_unusable_threshold_does_not_decide_the_icon(string hostile)
    {
        // A threshold that is not a finite number cannot place a value on the scale, so the rule
        // must not resolve an icon at all. The viewport and Sort On: Cell Icon must agree.
        var (workbook, sheet) = SheetWithIconRule(hostile);
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new NumberValue(50));

        new ConditionalFormatEvaluationSession(sheet, workbook, sheet.GetOccupiedCellMap())
            .EvaluateIcon(address, sheet.GetValue(address))
            .Should().BeNull();
        SortCommand.GetEffectiveIcon(workbook, sheet, address, sheet.GetCell(address))
            .Should().BeNull();
    }

    [Fact]
    public void Ordinary_thresholds_still_place_the_value_on_the_scale()
    {
        // Non-vacuity across the whole scale: a guard that rejected every threshold would satisfy
        // the assertions above while silently removing every icon in the workbook.
        IconIdFor("50", 10).Should().NotBeNull();
        IconIdFor("50", 75).Should().NotBeNull();

        // And the buckets must still differ, so the scale is genuinely being applied rather than
        // collapsed to a single icon.
        IconIdFor("50", 10).Should().NotBe(IconIdFor("50", 75));
    }

    [Fact]
    public void An_unparseable_threshold_was_already_rejected()
    {
        // Pins that an explicit but unreadable rule does not turn into a different interpolated one.
        var (workbook, sheet) = SheetWithIconRule("not a number");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new NumberValue(50));

        new ConditionalFormatEvaluationSession(sheet, workbook, sheet.GetOccupiedCellMap())
            .EvaluateIcon(address, sheet.GetValue(address))
            .Should().BeNull();
        SortCommand.GetEffectiveIcon(workbook, sheet, address, sheet.GetCell(address))
            .Should().BeNull();
    }

    [Fact]
    public void SortIcon_UsesTheSameRelativeFormulaThresholdsAsTheViewport()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(5));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(40));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new NumberValue(30));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(30));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(50));

        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 1));
        var rule = new ConditionalFormat
        {
            AppliesTo = range,
            Priority = 1,
            RuleType = CfRuleType.IconSet,
            IconSetStyle = "3TrafficLights1"
        };
        rule.IconSetThresholds.AddRange([
            new CfThresholdModel(CfThresholdType.Formula, "B1"),
            new CfThresholdModel(CfThresholdType.Formula, "C1")
        ]);
        sheet.ConditionalFormats.Add(rule);

        var address = new CellAddress(sheet.Id, 2, 1);
        var viewportIcon = new ConditionalFormatEvaluationSession(sheet, workbook, sheet.GetOccupiedCellMap())
            .EvaluateIcon(address, sheet.GetValue(address));
        var sortIcon = SortCommand.GetEffectiveIcon(workbook, sheet, address, sheet.GetCell(address));

        viewportIcon.Should().Be(new ConditionalFormatIcon("3TrafficLights1", 1, 3, true));
        sortIcon.Should().Be(new CfIconOverride("3TrafficLights1", 1));
    }
}
