using FluentAssertions;
using FreeX.App.Presentation.Filtering;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Filtering;

public sealed class AutoFilterCascadingChecklistTests
{
    [Fact]
    public void Checklist_ExcludesOtherColumnsFiltersButIncludesItsOwnDeselectedValues()
    {
        var workbook = new Workbook("Filters");
        var sheet = workbook.AddSheet("Data");
        var context = new TestContext(workbook);
        void Set(uint row, uint col, string text) =>
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new TextValue(text));
        Set(1, 1, "Region");
        Set(1, 2, "Product");
        Set(2, 1, "North"); Set(2, 2, "Apple");
        Set(3, 1, "North"); Set(3, 2, "Pear");
        Set(4, 1, "South"); Set(4, 2, "Plum");
        Set(5, 1, "South"); Set(5, 2, "Apple");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 2));

        new FilterCommand(sheet.Id, range, 0, ["North"]).Apply(context).Success.Should().BeTrue();
        new FilterCommand(sheet.Id, range, 1, ["Apple"]).Apply(context).Success.Should().BeTrue();

        AutoFilterChecklistPlanner.CreateItems(sheet, range, 1, "(Blanks)")
            .Select(item => item.Value).Should().Equal("Apple", "Pear");
        AutoFilterChecklistPlanner.DistinctColumnValues(sheet, range, 1).Should().Equal("Apple", "Pear");
        AutoFilterChecklistPlanner.CreateItems(sheet, range, 0, "(Blanks)")
            .Select(item => item.Value).Should().Equal("North", "South");
    }

    [Fact]
    public void Checklist_RespectsOtherColumnsCustomCriteria()
    {
        var workbook = new Workbook("Filters");
        var sheet = workbook.AddSheet("Data");
        var context = new TestContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Amount"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Product"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("Apple"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new TextValue("Pear"));
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2));
        new FilterConditionCommand(sheet.Id, range, 0, new NumberGreaterThanFilterCriterion(5))
            .Apply(context).Success.Should().BeTrue();

        AutoFilterChecklistPlanner.CreateItems(workbook, sheet, range, 1, "(Blanks)")
            .Select(item => item.Value).Should().Equal("Pear");
    }

    private sealed class TestContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId id) => Workbook.GetSheet(id) ?? throw new KeyNotFoundException();
    }
}
