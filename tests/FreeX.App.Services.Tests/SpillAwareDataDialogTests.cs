using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class SpillAwareDataDialogTests
{
    [Fact]
    public void SortAndRemoveDuplicatesUseSpilledHeadersAndBodyValues()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("Region"));
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,]
        {
            { new TextValue("Region"), new TextValue("Amount") },
            { new TextValue("North"), new NumberValue(42) }
        }, 1, 1));
        var range = new GridRange(anchor, new CellAddress(sheet.Id, 2, 2));

        SortDialogPlanner.BuildColumnChoices(sheet, range, hasHeaders: true)
            .Select(c => c.Label).Should().Equal("Region", "Amount");
        RemoveDuplicatesPlanner.BuildColumnChoices(sheet, range, hasHeaders: true)
            .Select(c => c.Label).Should().Equal("Region", "Amount");
        RemoveDuplicatesPlanner.GuessHasHeaders(sheet, range).Should().BeTrue();
    }

    [Fact]
    public void ValidationDropdownSelectsCurrentSpilledValue()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        var target = new CellAddress(sheet.Id, 1, 2);
        sheet.SetCell(anchor, new TextValue("Open"));
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,] { { new TextValue("Open"), new TextValue("Closed") } }, 1, 1));
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(target, target), Type = DvType.List,
            Formula1 = "Open,Closed", ShowDropdown = true
        });

        DataValidationDropdownPlanner.TryPlan(workbook, sheet, target,
            new DataValidationDropdownCellBounds(0, 0, 100, 20), out var plan).Should().BeTrue();
        plan.SelectedItem.Should().Be("Closed");
    }
}
