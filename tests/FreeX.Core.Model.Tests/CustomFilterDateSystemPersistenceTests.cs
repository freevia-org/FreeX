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
        sheet.AutoFilter.FilterColumns.Single().CustomFilters.Select(filter => filter.Value).Should().Equal("0", "1");
    }

    [Theory]
    [InlineData(false, 1462)]
    [InlineData(true, 0)]
    public void DateEquals_WritesAndReappliesWorkbookSerial(bool uses1904, int expectedSerial)
    {
        var date = new DateOnly(1904, 1, 1);
        var built = FilterCriterionAutoFilterModelBuilder.Build(new DateEqualsFilterCriterion(date), uses1904);
        built.Should().NotBeNull();
        built!.Value.Filters.Select(filter => filter.Value).Should().Equal(
            expectedSerial.ToString(CultureInfo.InvariantCulture), (expectedSerial + 1).ToString(CultureInfo.InvariantCulture));

        var reconstructed = CustomFilterModelReconstructor.Reconstruct(built.Value.Filters, built.Value.And);
        reconstructed.Should().NotBeNull();
        reconstructed!.Matches(new NumberValue(expectedSerial)).Should().BeTrue();
        reconstructed.Matches(new NumberValue(expectedSerial + 0.5)).Should().BeTrue();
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
            lower.ToString(CultureInfo.InvariantCulture), (upper + 1).ToString(CultureInfo.InvariantCulture));

        var reconstructed = CustomFilterModelReconstructor.Reconstruct(built.Value.Filters, built.Value.And);
        reconstructed.Should().NotBeNull();
        reconstructed!.Matches(new NumberValue(lower - 1)).Should().BeFalse();
        reconstructed.Matches(new NumberValue(lower)).Should().BeTrue();
        reconstructed.Matches(new NumberValue(upper + 0.5)).Should().BeTrue();
        reconstructed.Matches(new NumberValue(upper + 1)).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DateCriteria_ReapplyWholeDaysWithoutDiscardingNumericTime(bool uses1904)
    {
        var date = new DateOnly(2026, 5, 15);
        var serial = uses1904
            ? (date.ToDateTime(TimeOnly.MinValue) - new DateTime(1904, 1, 1)).TotalDays
            : DateTimeValue.FromDateTime(date.ToDateTime(TimeOnly.MinValue)).Value;
        var cases = new (IFilterCriterion Criterion, bool[] Expected)[]
        {
            (new DateEqualsFilterCriterion(date), [false, true, true, false]),
            (new DateNotEqualsFilterCriterion(date), [true, false, false, true]),
            (new DateAfterFilterCriterion(date), [false, false, false, true]),
            (new DateOnOrAfterFilterCriterion(date), [false, true, true, true]),
            (new DateBeforeFilterCriterion(date), [true, false, false, false]),
            (new DateOnOrBeforeFilterCriterion(date), [true, true, true, false]),
            (new DateBetweenFilterCriterion(date, date), [false, true, true, false])
        };
        foreach (var (criterion, expected) in cases)
        {
            var built = FilterCriterionAutoFilterModelBuilder.Build(criterion, uses1904);
            built.Should().NotBeNull();
            var reapplied = CustomFilterModelReconstructor.Reconstruct(built!.Value.Filters, built.Value.And);
            reapplied.Should().NotBeNull();
            var values = new[] { serial - 0.25, serial, serial + 0.75, serial + 1 };
            values.Select(value => reapplied!.Matches(new NumberValue(value))).Should().Equal(expected);
            values.Select(value => reapplied!.Matches(new DateTimeValue(value))).Should().Equal(expected);
        }
    }
}
