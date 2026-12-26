using FluentAssertions;

using FreeX.App.Presentation.Filtering;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Filtering;

/// <summary>
/// A column's dropdown lists values available after other columns' filters are applied.
/// Its own persisted selection must survive values being temporarily unavailable.
/// </summary>
public sealed class R45_AutoFilterDropdownOwnColumnChecklistTests
{
    [Fact]
    public void CreateMenuPlan_RetainsOwnSelectionWhenAnotherColumnHidesAValue()
    {
        // Range A1:B4 -- header row 1: A2=East/B2=10, A3=West/B3=20, A4=East/B4=10.
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(Address(sheet, 1, 1), new TextValue("Region"));
        sheet.SetCell(Address(sheet, 1, 2), new TextValue("Amount"));
        sheet.SetCell(Address(sheet, 2, 1), new TextValue("East"));
        sheet.SetCell(Address(sheet, 2, 2), new NumberValue(10));
        sheet.SetCell(Address(sheet, 3, 1), new TextValue("West"));
        sheet.SetCell(Address(sheet, 3, 2), new NumberValue(20));
        sheet.SetCell(Address(sheet, 4, 1), new TextValue("East"));
        sheet.SetCell(Address(sheet, 4, 2), new NumberValue(10));

        var range = new GridRange(Address(sheet, 1, 1), Address(sheet, 4, 2));
        var ctx = new FakeCommandContext(workbook);

        // Apply a value filter on column A (Region) allowing only ["East"] -> row 3 hidden.
        new FilterCommand(sheet.Id, range, filterColOffset: 0, allowedValues: ["East"]).Apply(ctx);
        sheet.FilterHiddenRows.Should().BeEquivalentTo([3u]);

        // Apply a value filter on column B (Amount) allowing BOTH "10" and "20".
        new FilterCommand(sheet.Id, range, filterColOffset: 1, allowedValues: ["10", "20"]).Apply(ctx);
        sheet.ActiveValueFilterColumns[2].Should().BeEquivalentTo(["10", "20"]);
        // Row 3 stays hidden -- but only because of column A's Region filter.
        sheet.FilterHiddenRows.Should().BeEquivalentTo([3u]);

        // Reopen the AutoFilter dropdown for column B (Amount, offset 1).
        var plan = new AutoFilterDropdownPlan(range, FilterColumnOffset: 1);
        var menu = AutoFilterDropdownMenuPlanner.CreateMenuPlan(sheet, plan, TextProvider, "(Blanks)");

        var checklist = menu.Entries
            .Where(entry => entry.Kind == AutoFilterMenuEntryKind.ChecklistItem)
            .ToDictionary(entry => entry.Value, entry => entry.IsChecked);

        // The value is unavailable in this dropdown, while the stored selection remains intact.
        checklist.Should().BeEquivalentTo(new Dictionary<string, bool?>
        {
            ["10"] = true
        });
        sheet.ActiveValueFilterColumns[2].Should().BeEquivalentTo(["10", "20"]);
    }

    [Fact]
    public void CreateMenuPlan_UnchecksOwnColumnValue_WhenOwnFilterExcludesIt()
    {
        // Sibling/no-regression case: column B's OWN filter genuinely excludes "20" -- that must
        // still render unchecked (the fix must not make every value checked unconditionally).
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(Address(sheet, 1, 1), new TextValue("Region"));
        sheet.SetCell(Address(sheet, 1, 2), new TextValue("Amount"));
        sheet.SetCell(Address(sheet, 2, 1), new TextValue("East"));
        sheet.SetCell(Address(sheet, 2, 2), new NumberValue(10));
        sheet.SetCell(Address(sheet, 3, 1), new TextValue("West"));
        sheet.SetCell(Address(sheet, 3, 2), new NumberValue(20));
        sheet.SetCell(Address(sheet, 4, 1), new TextValue("East"));
        sheet.SetCell(Address(sheet, 4, 2), new NumberValue(10));

        var range = new GridRange(Address(sheet, 1, 1), Address(sheet, 4, 2));
        var ctx = new FakeCommandContext(workbook);

        // Column B (Amount) filtered to allow only "10" -- "20" is genuinely excluded.
        new FilterCommand(sheet.Id, range, filterColOffset: 1, allowedValues: ["10"]).Apply(ctx);

        var plan = new AutoFilterDropdownPlan(range, FilterColumnOffset: 1);
        var menu = AutoFilterDropdownMenuPlanner.CreateMenuPlan(sheet, plan, TextProvider, "(Blanks)");

        var checklist = menu.Entries
            .Where(entry => entry.Kind == AutoFilterMenuEntryKind.ChecklistItem)
            .ToDictionary(entry => entry.Value, entry => entry.IsChecked);

        checklist.Should().BeEquivalentTo(new Dictionary<string, bool?>
        {
            ["10"] = true,
            ["20"] = false
        });
    }

    [Fact]
    public void CreateMenuPlan_OnlyOffersVisibleValues_ForUnfilteredColumnWhileAnotherColumnFilters()
    {
        // An unfiltered column offers the values visible after the other column's filter.
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(Address(sheet, 1, 1), new TextValue("Region"));
        sheet.SetCell(Address(sheet, 1, 2), new TextValue("Amount"));
        sheet.SetCell(Address(sheet, 2, 1), new TextValue("East"));
        sheet.SetCell(Address(sheet, 2, 2), new NumberValue(10));
        sheet.SetCell(Address(sheet, 3, 1), new TextValue("West"));
        sheet.SetCell(Address(sheet, 3, 2), new NumberValue(20));
        sheet.SetCell(Address(sheet, 4, 1), new TextValue("East"));
        sheet.SetCell(Address(sheet, 4, 2), new NumberValue(10));

        var range = new GridRange(Address(sheet, 1, 1), Address(sheet, 4, 2));
        var ctx = new FakeCommandContext(workbook);

        // Only column A (Region) is filtered; column B (Amount) has no filter mechanism of its own.
        new FilterCommand(sheet.Id, range, filterColOffset: 0, allowedValues: ["East"]).Apply(ctx);
        sheet.FilterHiddenRows.Should().BeEquivalentTo([3u]);

        var plan = new AutoFilterDropdownPlan(range, FilterColumnOffset: 1);
        var menu = AutoFilterDropdownMenuPlanner.CreateMenuPlan(sheet, plan, TextProvider, "(Blanks)");

        var checklist = menu.Entries
            .Where(entry => entry.Kind == AutoFilterMenuEntryKind.ChecklistItem)
            .ToDictionary(entry => entry.Value, entry => entry.IsChecked);

        checklist.Should().BeEquivalentTo(new Dictionary<string, bool?>
        {
            ["10"] = true
        });
    }

    private static CellAddress Address(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    private static readonly TestTextProvider TextProvider = new();

    private sealed class FakeCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }

    private sealed class TestTextProvider : IAutoFilterMenuTextProvider
    {
        public string Get(string resourceKey) => resourceKey;

        public string Format(string resourceKey, string value) => $"{resourceKey}: {value}";
    }
}
