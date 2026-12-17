using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class AutoFilterFormulaDateCriteriaTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DateEquals_MatchesFormattedNumericSerialUsingWorkbookDateSystem(bool uses1904)
    {
        var (sheet, context, range) = CreateFixture(new DateOnly(2026, 5, 15), uses1904);
        var command = new FilterConditionCommand(sheet.Id, range, 0, new DateEqualsFilterCriterion(new DateOnly(2026, 5, 15)));

        command.Apply(context).Success.Should().BeTrue();
        sheet.FilterHiddenRows.Should().NotContain(2u);
        sheet.FilterHiddenRows.Should().Contain(3u);
        sheet.FilterHiddenRows.Should().Contain(4u);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DynamicToday_MatchesFormattedNumericSerialUsingWorkbookDateSystem(bool uses1904)
    {
        var (sheet, context, range) = CreateFixture(DateOnly.FromDateTime(DateTime.Today), uses1904);
        var command = new FilterConditionCommand(sheet.Id, range, 0, new DynamicDateFilterCriterion("today"));

        command.Apply(context).Success.Should().BeTrue();
        sheet.FilterHiddenRows.Should().NotContain(2u);
        sheet.FilterHiddenRows.Should().Contain(3u);
        sheet.FilterHiddenRows.Should().Contain(4u);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompositeDateBounds_ApplyToFormattedNumbersOnly(bool uses1904)
    {
        var date = new DateOnly(2026, 5, 15);
        var (sheet, context, range) = CreateFixture(date, uses1904);
        var criterion = new CompositeFilterCriterion(
            new DateOnOrAfterFilterCriterion(date), new DateOnOrBeforeFilterCriterion(date), true);
        var command = new FilterConditionCommand(sheet.Id, range, 0, criterion);

        command.Apply(context).Success.Should().BeTrue();
        sheet.FilterHiddenRows.Should().NotContain(2u);
        sheet.FilterHiddenRows.Should().Contain(3u);
        sheet.FilterHiddenRows.Should().Contain(4u);
    }

    private static (Sheet Sheet, TestCommandContext Context, GridRange Range) CreateFixture(DateOnly date, bool uses1904)
    {
        var workbook = new Workbook("Dates") { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("Sheet1");
        var serial = date.ToDateTime(TimeOnly.MinValue).ToOADate() - (uses1904 ? 1462 : 0);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(serial));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(serial + 1));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new NumberValue(serial));
        var dateStyle = CellStyle.Default.Clone();
        dateStyle.NumberFormat = "yyyy-mm-dd";
        var styleId = workbook.RegisterStyle(dateStyle);
        sheet.GetCell(2, 1)!.StyleId = styleId;
        sheet.GetCell(3, 1)!.StyleId = styleId;
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 1));
        return (sheet, new TestCommandContext(workbook), range);
    }
}
