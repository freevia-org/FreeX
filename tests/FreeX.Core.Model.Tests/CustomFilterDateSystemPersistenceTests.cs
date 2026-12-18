using System.Globalization;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class CustomFilterDateSystemPersistenceTests
{
    [Fact]
    public void AppliedFilter_PersistsTheWorkbookDateSystem()
    {
        var workbook = new Workbook("Dates") { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("Dates");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 1));
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(0));
        var command = new FilterConditionCommand(sheet.Id, range, 0, new DateEqualsFilterCriterion(new DateOnly(1904, 1, 1)));

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.AutoFilter.FilterColumns.Single().CustomFilters.Single().Value.Should().Be("0");
    }

    [Theory]
    [InlineData(false, 1462)]
    [InlineData(true, 0)]
    public void DateEquals_WritesAndReappliesWorkbookSerial(bool uses1904, int expectedSerial)
    {
        var date = new DateOnly(1904, 1, 1);
        var built = FilterCriterionAutoFilterModelBuilder.Build(new DateEqualsFilterCriterion(date), uses1904);
        built.Should().NotBeNull();
        built!.Value.Filters.Single().Value.Should().Be(expectedSerial.ToString(CultureInfo.InvariantCulture));

        var reconstructed = CustomFilterModelReconstructor.Reconstruct(built.Value.Filters, built.Value.And);
        reconstructed.Should().NotBeNull();
        reconstructed!.Matches(new NumberValue(expectedSerial)).Should().BeTrue();
        reconstructed.Matches(new NumberValue(expectedSerial + 1)).Should().BeFalse();
        reconstructed.Matches(new DateTimeValue(expectedSerial)).Should().BeTrue();
    }

    [Theory]
    [InlineData(false, 1462, 1464)]
    [InlineData(true, 0, 2)]
    public void DateBetween_WritesBothBoundsAndReappliesInclusively(bool uses1904, int lower, int upper)
    {
        var built = FilterCriterionAutoFilterModelBuilder.Build(
            new DateBetweenFilterCriterion(new DateOnly(1904, 1, 1), new DateOnly(1904, 1, 3)), uses1904);
        built.Should().NotBeNull();
        built!.Value.And.Should().BeTrue();
        built.Value.Filters.Select(filter => filter.Value).Should().Equal(
            lower.ToString(CultureInfo.InvariantCulture), upper.ToString(CultureInfo.InvariantCulture));

        var reconstructed = CustomFilterModelReconstructor.Reconstruct(built.Value.Filters, built.Value.And);
        reconstructed.Should().NotBeNull();
        reconstructed!.Matches(new NumberValue(lower - 1)).Should().BeFalse();
        reconstructed.Matches(new NumberValue(lower)).Should().BeTrue();
        reconstructed.Matches(new NumberValue(upper)).Should().BeTrue();
        reconstructed.Matches(new NumberValue(upper + 1)).Should().BeFalse();
    }
}
