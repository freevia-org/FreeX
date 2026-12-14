using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

public sealed class IconFilterCommandTests
{
    [Fact]
    public void Apply_NoIconsFiltersByEffectiveIconAndUndoRedoRestoresTypedMetadata()
    {
        var (_, sheet, context) = TestWorkbookFixture.CreateContext("icon-filter");
        var sheetId = sheet.Id;
        var range = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 4, 1));
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        sheet.SetCell(new CellAddress(sheetId, 1, 1), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheetId, 2, 1), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheetId, 3, 1), new NumberValue(50));
        sheet.SetCell(new CellAddress(sheetId, 4, 1), new NumberValue(90));

        var rule = new ConditionalFormat
        {
            AppliesTo = new GridRange(new CellAddress(sheetId, 2, 1), new CellAddress(sheetId, 4, 1)),
            Priority = 1,
            RuleType = CfRuleType.IconSet,
            IconSetStyle = "3TrafficLights1"
        };
        rule.IconSetThresholds.AddRange([
            new CfThresholdModel(CfThresholdType.Percent, "40"),
            new CfThresholdModel(CfThresholdType.Percent, "70")
        ]);
        rule.IconOverrides.AddRange([
            new CfIconOverride("3TrafficLights1", 0),
            new CfIconOverride("NoIcons", 0),
            new CfIconOverride("3TrafficLights1", 2)
        ]);
        sheet.ConditionalFormats.Add(rule);

        var filter = new WorksheetAutoFilterIconFilterModel("NoIcons", null);
        var command = new IconFilterCommand(sheetId, range, 0, filter);

        command.Apply(context).Success.Should().BeTrue();
        sheet.IsRowEffectivelyHidden(2).Should().BeTrue("the first row has an icon");
        sheet.IsRowEffectivelyHidden(3).Should().BeFalse("the middle bucket explicitly has no icon");
        sheet.IsRowEffectivelyHidden(4).Should().BeTrue("the last row has an icon");
        sheet.AutoFilter!.FilterColumns.Should().ContainSingle()
            .Which.IconFilter.Should().Be(filter);

        command.Revert(context);
        sheet.IsRowEffectivelyHidden(2).Should().BeFalse();
        sheet.IsRowEffectivelyHidden(3).Should().BeFalse();
        sheet.IsRowEffectivelyHidden(4).Should().BeFalse();
        sheet.AutoFilter!.FilterColumns.Should().BeEmpty();

        command.Apply(context).Success.Should().BeTrue("the same command can be reapplied after undo");
        sheet.IsRowEffectivelyHidden(2).Should().BeTrue();
        sheet.IsRowEffectivelyHidden(3).Should().BeFalse();
        sheet.IsRowEffectivelyHidden(4).Should().BeTrue();
        sheet.AutoFilter.FilterColumns.Single().IconFilter.Should().Be(filter);
    }

    [Fact]
    public void Apply_IconFilterSynchronizesWorksheetAndStructuredTableTypedMetadata()
    {
        var (_, sheet, context) = TestWorkbookFixture.CreateContext("table-icon-filter");
        var sheetId = sheet.Id;
        var range = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 3, 1));
        sheet.SetCell(new CellAddress(sheetId, 1, 1), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheetId, 2, 1), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheetId, 3, 1), new NumberValue(90));
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Values",
            DisplayName = "Values",
            Range = range,
            HasAutoFilter = true,
            Columns = { new StructuredTableColumnModel(1, "Value") }
        };
        sheet.StructuredTables.Add(table);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(new CellAddress(sheetId, 2, 1), new CellAddress(sheetId, 3, 1)),
            Priority = 1,
            RuleType = CfRuleType.IconSet,
            IconSetStyle = "3TrafficLights1"
        });

        var filter = new WorksheetAutoFilterIconFilterModel("3TrafficLights1", 2, "2");
        var outcome = new IconFilterCommand(sheetId, range, 0, filter).Apply(context);

        outcome.Success.Should().BeTrue();
        sheet.AutoFilter!.FilterColumns.Single().IconFilter.Should().Be(filter);
        sheet.StructuredTables.Single().FilterColumns.Should().ContainSingle()
            .Which.IconFilter.Should().Be(filter);
        sheet.IsRowEffectivelyHidden(2).Should().BeTrue();
        sheet.IsRowEffectivelyHidden(3).Should().BeFalse();
    }
}
