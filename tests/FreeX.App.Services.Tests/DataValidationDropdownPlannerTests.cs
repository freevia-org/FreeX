using FluentAssertions;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class DataValidationDropdownPlannerTests
{
    [Fact]
    public void TryPlan_ReturnsItemsSelectionAndBoundedCellChrome()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var target = new CellAddress(sheet.Id, 2, 2);
        sheet.SetCell(target, new TextValue("Closed"));
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(target, target),
            Type = DvType.List,
            Formula1 = "Open,Closed,Blocked",
            ShowDropdown = true
        });

        var planned = DataValidationDropdownPlanner.TryPlan(
            workbook,
            sheet,
            target,
            new DataValidationDropdownCellBounds(20, 30, 240, 12),
            out var plan);

        planned.Should().BeTrue();
        plan.Items.Should().Equal("Open", "Closed", "Blocked");
        plan.SelectedItem.Should().Be("Closed");
        plan.Bounds.Should().Be(new DataValidationDropdownBounds(100, 30, 160, 18));
    }

    [Fact]
    public void TryPlan_UsesCellWidthWhenItIsNarrowerThanMaximum()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var target = new CellAddress(sheet.Id, 1, 1);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(target, target),
            Type = DvType.List,
            Formula1 = "Yes,No",
            ShowDropdown = true
        });

        DataValidationDropdownPlanner.TryPlan(
                workbook,
                sheet,
                target,
                new DataValidationDropdownCellBounds(10, 10, 72, 20),
                out var plan)
            .Should()
            .BeTrue();

        plan.Bounds.Should().Be(new DataValidationDropdownBounds(10, 10, 72, 20));
    }

    [Theory]
    [InlineData(DvType.WholeNumber, true, "1,2")]
    [InlineData(DvType.List, false, "1,2")]
    [InlineData(DvType.List, true, "")]
    public void TryPlan_RejectsCellsWithoutUsableDropdownRule(DvType type, bool showDropdown, string? formula)
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var target = new CellAddress(sheet.Id, 1, 1);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(target, target),
            Type = type,
            Formula1 = formula,
            ShowDropdown = showDropdown
        });

        DataValidationDropdownPlanner.TryPlan(
                workbook,
                sheet,
                target,
                new DataValidationDropdownCellBounds(0, 0, 64, 20),
                out _)
            .Should()
            .BeFalse();
    }

    [Fact]
    public void TryPlan_RejectsAddressesFromAnotherSheet()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();

        DataValidationDropdownPlanner.TryPlan(
                workbook,
                sheet,
                new CellAddress(SheetId.New(), 1, 1),
                new DataValidationDropdownCellBounds(0, 0, 64, 20),
                out _)
            .Should()
            .BeFalse();
    }

    [Fact]
    public void TryPlan_UsesExcelMaximumForWorksheetBackedValidationLists()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var target = new CellAddress(sheet.Id, 1, 2);
        var firstItem = new CellAddress(sheet.Id, 1, 1);
        var lastItem = new CellAddress(sheet.Id, DataValidationDropdownPlanner.MaximumValidationDropdownItems, 1);
        sheet.SetCell(firstItem, new TextValue("First"));
        sheet.SetCell(lastItem, new TextValue("Last"));
        sheet.SetCell(target, new TextValue("Last"));
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(target, target),
            Type = DvType.List,
            Formula1 = "=$A$1:$A$32767",
            ShowDropdown = true
        });

        DataValidationDropdownPlanner.HasDropdownList(workbook, sheet, target).Should().BeTrue();

        DataValidationDropdownPlanner.TryPlan(
                workbook,
                sheet,
                target,
                new DataValidationDropdownCellBounds(0, 0, 64, 20),
                out var plan)
            .Should().BeTrue();

        plan.Items.Count.Should().Be(32_767);
        plan.Items[0].Should().Be("First");
        plan.Items[32_766].Should().Be("Last");
        plan.SelectedItem.Should().Be("Last");
    }

    [Fact]
    public void TryPlan_ShowsExcelMaximumForLongerValidationSource()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var target = new CellAddress(sheet.Id, 1, 2);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(target, target),
            Type = DvType.List,
            Formula1 = "=$A$1:$A$32768",
            ShowDropdown = true
        });

        sheet.SetCell(new CellAddress(sheet.Id, 32767, 1), new TextValue("Last shown"));
        sheet.SetCell(new CellAddress(sheet.Id, 32768, 1), new TextValue("Beyond limit"));
        sheet.SetCell(target, new TextValue("Last shown"));
        DataValidationDropdownPlanner.HasDropdownList(workbook, sheet, target).Should().BeTrue();
        DataValidationDropdownPlanner.TryPlan(
                workbook,
                sheet,
                target,
                new DataValidationDropdownCellBounds(0, 0, 64, 20),
                out var plan)
            .Should().BeTrue();
        plan.Items.Count.Should().Be(32767);
        var indexed = plan.Items.Should().BeAssignableTo<System.Collections.IList>().Subject;
        indexed.IsReadOnly.Should().BeTrue();
        indexed[32766].Should().Be("Last shown");
        plan.Items[32766].Should().Be("Last shown");
        plan.SelectedItem.Should().Be("Last shown");
        FreeX.Core.Commands.DataValidationService.GetListItems(sheet.DataValidations.Single(), sheet, target, workbook)[32767]
            .Should().Be("Beyond limit");
        FreeX.Core.Commands.DataValidationService.Validate(sheet.DataValidations.Single(), new TextValue("Beyond limit"), sheet, target, workbook)
            .Should().BeNull();
    }

    [Fact]
    public void TryPlan_RejectsHugeDropdownSourceWithoutThrowing()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var target = new CellAddress(sheet.Id, 1, 2);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(target, target),
            Type = DvType.List,
            Formula1 = "=$A$1:$XFD$1048576",
            ShowDropdown = true
        });

        var act = () => DataValidationDropdownPlanner.TryPlan(
            workbook,
            sheet,
            target,
            new DataValidationDropdownCellBounds(0, 0, 64, 20),
            out _);

        act.Should().NotThrow().Which.Should().BeFalse();
    }

    [Fact]
    public void HasDropdownList_IsTrue_ForCellWithListValidation()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var target = new CellAddress(sheet.Id, 3, 4);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(target, target),
            Type = DvType.List,
            Formula1 = "A,B,C",
            ShowDropdown = true
        });

        DataValidationDropdownPlanner.HasDropdownList(workbook, sheet, target).Should().BeTrue();
    }

    [Fact]
    public void HasDropdownList_IsFalse_ForCellWithoutListValidation()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var target = new CellAddress(sheet.Id, 3, 4);

        DataValidationDropdownPlanner.HasDropdownList(workbook, sheet, target).Should().BeFalse();
    }

    [Fact]
    public void HasDropdownList_IsFalse_WhenDropdownSuppressed()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var target = new CellAddress(sheet.Id, 1, 1);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(target, target),
            Type = DvType.List,
            Formula1 = "A,B",
            ShowDropdown = false
        });

        DataValidationDropdownPlanner.HasDropdownList(workbook, sheet, target).Should().BeFalse();
    }

    [Fact]
    public void HasDropdownList_IsTrue_ForContiguousTextColumnWithoutDataValidation()
    {
        // Excel's "Pick From Drop-down List" works on any plain text column, independent of Data
        // Validation — the most common real-world use of the command.
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Apple"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Banana"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Cherry"));
        var target = new CellAddress(sheet.Id, 4, 1);

        DataValidationDropdownPlanner.HasDropdownList(workbook, sheet, target).Should().BeTrue();
    }

    [Fact]
    public void GetTextEntryPickListItems_ReturnsDistinctContiguousColumnTextValues_WhenNoDataValidationExists()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Apple"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Banana"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("apple")); // dup, different case
        var target = new CellAddress(sheet.Id, 4, 1);

        DataValidationDropdownPlanner.TryPlan(
                workbook,
                sheet,
                target,
                new DataValidationDropdownCellBounds(0, 0, 64, 20),
                out _)
            .Should()
            .BeFalse("plain text pick lists must not render as persistent validation arrows");

        DataValidationDropdownPlanner.GetTextEntryPickListItems(sheet, target)
            .Should()
            .Equal("apple", "Banana");
    }

    [Fact]
    public void GetTextEntryPickListItems_SortsDistinctEntriesAlphabetically()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Zulu"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("beta"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("ALPHA"));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("Beta"));
        var target = new CellAddress(sheet.Id, 5, 1);

        DataValidationDropdownPlanner.GetTextEntryPickListItems(sheet, target)
            .Should().Equal("ALPHA", "Beta", "Zulu");
    }

    [Fact]
    public void HasDropdownList_IsFalse_WhenBlankCellSeparatesColumnFromActiveCell()
    {
        // No-regression sibling: the contiguous-column fallback must stop at the first blank cell
        // rather than reaching across it to unrelated data further away in the column.
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Apple"));
        // Row 2 intentionally left blank, separating "Apple" from the active cell.
        var target = new CellAddress(sheet.Id, 3, 1);

        DataValidationDropdownPlanner.HasDropdownList(workbook, sheet, target).Should().BeFalse();
    }

    [Fact]
    public void HasDropdownList_UsesSeparateTextEntryPickerLimit()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        for (var row = 1; row <= DataValidationDropdownPlanner.MaximumTextEntryPickListItems + 1; row++)
            sheet.SetCell(new CellAddress(sheet.Id, (uint)row, 1), new TextValue($"Entry {row}"));
        var target = new CellAddress(
            sheet.Id,
            (uint)(DataValidationDropdownPlanner.MaximumTextEntryPickListItems + 2),
            1);

        DataValidationDropdownPlanner.HasDropdownList(workbook, sheet, target).Should().BeFalse();
    }

    private static Workbook CreateWorkbook()
    {
        var workbook = new Workbook("Book");
        workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        return workbook;
    }
}
