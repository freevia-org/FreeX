using FluentAssertions;
using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PivotUI;

public sealed class GetPivotDataFormulaPlannerTests
{
    [Fact]
    public void Create_RowFieldValueCell_ComposesGetPivotDataFormula()
    {
        var (workbook, sheet, _) = CreateRowPivot();

        GetPivotDataFormulaPlanner.Create(workbook, sheet, sheet, CellAddress.Parse("F4", sheet.Id))
            .Should()
            .Be(new GetPivotDataFormulaPlan(
                "GETPIVOTDATA(\"Sum of Amount\",E2,\"Region\",\"West\")",
                "=GETPIVOTDATA(\"Sum of Amount\",E2,\"Region\",\"West\")"));
    }

    [Fact]
    public void CreatePointModeFunctionCall_OwnsOptionExternalAndSingleCellPolicy()
    {
        var (workbook, sheet, _) = CreateRowPivot();
        var formulaCell = CellAddress.Parse("A10", sheet.Id);
        var pivotCell = CellAddress.Parse("F4", sheet.Id);

        GetPivotDataFormulaPlanner.CreatePointModeFunctionCall(
                workbook,
                formulaCell,
                sheet.Id,
                new GridRange(pivotCell, pivotCell),
                generateGetPivotData: true,
                selectedWorkbookName: null)
            .Should()
            .Be("GETPIVOTDATA(\"Sum of Amount\",E2,\"Region\",\"West\")");

        GetPivotDataFormulaPlanner.CreatePointModeFunctionCall(
                workbook,
                formulaCell,
                sheet.Id,
                new GridRange(pivotCell, pivotCell),
                generateGetPivotData: false,
                selectedWorkbookName: null)
            .Should()
            .BeNull();
        GetPivotDataFormulaPlanner.CreatePointModeFunctionCall(
                workbook,
                formulaCell,
                sheet.Id,
                new GridRange(pivotCell, pivotCell),
                generateGetPivotData: true,
                selectedWorkbookName: "Other.xlsx")
            .Should()
            .BeNull();
        GetPivotDataFormulaPlanner.CreatePointModeFunctionCall(
                workbook,
                formulaCell,
                sheet.Id,
                new GridRange(pivotCell, CellAddress.Parse("F5", sheet.Id)),
                generateGetPivotData: true,
                selectedWorkbookName: null)
            .Should()
            .BeNull();
    }

    [Fact]
    public void Create_MatrixValueCell_IncludesRowAndColumnItems()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetCells(
            sheet,
            ("A1", new TextValue("Region")),
            ("B1", new TextValue("Quarter")),
            ("C1", new TextValue("Amount")),
            // Excel's header rows: the caption row, then the column items with the row field's name.
            ("E2", new TextValue("Sum of Amount")),
            ("F2", new TextValue("Column Labels")),
            ("E3", new TextValue("Region")),
            ("F3", new TextValue("Q1")),
            ("G3", new TextValue("Q2")),
            ("H3", new TextValue("Grand Total")),
            ("E4", new TextValue("East")),
            ("F4", new NumberValue(10)),
            ("G4", new NumberValue(15)),
            ("H4", new NumberValue(25)),
            ("E5", new TextValue("West")),
            ("F5", new NumberValue(20)),
            ("G5", new NumberValue(25)),
            ("H5", new NumberValue(45)),
            ("E6", new TextValue("Grand Total")),
            ("F6", new NumberValue(30)),
            ("G6", new NumberValue(40)),
            ("H6", new NumberValue(70)));
        var pivot = CreatePivot(sheet, "A1:C5", "E2:H6");
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);

        GetPivotDataFormulaPlanner.Create(workbook, sheet, sheet, CellAddress.Parse("G4", sheet.Id))!
            .Formula.Should()
            .Be("=GETPIVOTDATA(\"Sum of Amount\",E2,\"Region\",\"East\",\"Quarter\",\"Q2\")");
    }

    [Fact]
    public void Create_CrossSheetPivotReference_QuotesSheetName()
    {
        var (workbook, pivotSheet, _) = CreateRowPivot("Pivot Sheet");
        var formulaSheet = workbook.AddSheet("Report");

        GetPivotDataFormulaPlanner.Create(workbook, formulaSheet, pivotSheet, CellAddress.Parse("F4", pivotSheet.Id))!
            .Formula.Should()
            .Be("=GETPIVOTDATA(\"Sum of Amount\",'Pivot Sheet'!E2,\"Region\",\"West\")");
    }

    [Fact]
    public void Create_PageFieldWithSelectedItem_IncludesFilter()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        // The Filters area and the blank row after it sit above the report body.
        SetCells(
            sheet,
            ("A1", new TextValue("Region")),
            ("B1", new TextValue("Amount")),
            ("C1", new TextValue("Year")),
            ("E2", new TextValue("Year")),
            ("F2", new TextValue("2026")),
            ("E4", new TextValue("Region")),
            ("F4", new TextValue("Sum of Amount")),
            ("E5", new TextValue("East")),
            ("F5", new NumberValue(25)),
            ("E6", new TextValue("West")),
            ("F6", new NumberValue(45)),
            ("E7", new TextValue("Grand Total")),
            ("F7", new NumberValue(70)));
        var pivot = CreatePivot(sheet, "A1:C5", "E2:F7");
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
        pivot.PageFields.Add(new PivotFieldModel(2, SelectedItem: "2026"));
        sheet.PivotTables.Add(pivot);

        GetPivotDataFormulaPlanner.Create(workbook, sheet, sheet, CellAddress.Parse("F5", sheet.Id))!
            .Formula.Should()
            .Be("=GETPIVOTDATA(\"Sum of Amount\",E2,\"Region\",\"East\",\"Year\",\"2026\")");
    }

    [Fact]
    public void Create_GrandTotalValueCell_OmitsAxisFilters()
    {
        var (workbook, sheet, _) = CreateRowPivot();

        GetPivotDataFormulaPlanner.Create(workbook, sheet, sheet, CellAddress.Parse("F5", sheet.Id))!
            .Formula.Should()
            .Be("=GETPIVOTDATA(\"Sum of Amount\",E2)");
    }

    [Fact]
    public void Create_SubtotalValueCell_UsesSubtotaledOuterItem()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetCells(
            sheet,
            ("A1", new TextValue("Region")),
            ("B1", new TextValue("Quarter")),
            ("C1", new TextValue("Amount")),
            ("E2", new TextValue("Region")),
            ("F2", new TextValue("Quarter")),
            ("G2", new TextValue("Sum of Amount")),
            ("E3", new TextValue("East")),
            ("F3", new TextValue("Q1")),
            ("G3", new NumberValue(10)),
            ("E4", new TextValue("East")),
            ("F4", new TextValue("Q2")),
            ("G4", new NumberValue(15)),
            ("E5", new TextValue("East Total")),
            ("G5", new NumberValue(25)));
        var pivot = CreatePivot(sheet, "A1:C5", "E2:G5");
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);

        GetPivotDataFormulaPlanner.Create(workbook, sheet, sheet, CellAddress.Parse("G5", sheet.Id))!
            .Formula.Should()
            .Be("=GETPIVOTDATA(\"Sum of Amount\",E2,\"Region\",\"East\")");
    }

    [Fact]
    public void Create_LabelCellOrNonPivotCell_ReturnsNull()
    {
        var (workbook, sheet, _) = CreateRowPivot();

        GetPivotDataFormulaPlanner.Create(workbook, sheet, sheet, CellAddress.Parse("E4", sheet.Id)).Should().BeNull();
        GetPivotDataFormulaPlanner.Create(workbook, sheet, sheet, CellAddress.Parse("A1", sheet.Id)).Should().BeNull();
    }

    [Fact]
    public void Create_EscapesQuotesInCaptionsAndItems()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetCells(
            sheet,
            ("A1", new TextValue("Region \"Name\"")),
            ("B1", new TextValue("Amount")),
            ("E2", new TextValue("Region \"Name\"")),
            ("F2", new TextValue("Sum of \"Amount\"")),
            ("E3", new TextValue("A \"Quoted\" Item")),
            ("F3", new NumberValue(25)));
        var pivot = CreatePivot(sheet, "A1:B3", "E2:F3");
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of \"Amount\"", "sum"));
        sheet.PivotTables.Add(pivot);

        GetPivotDataFormulaPlanner.Create(workbook, sheet, sheet, CellAddress.Parse("F3", sheet.Id))!
            .Formula.Should()
            .Be("=GETPIVOTDATA(\"Sum of \"\"Amount\"\"\",E2,\"Region \"\"Name\"\"\",\"A \"\"Quoted\"\" Item\")");
    }

    private static (Workbook Workbook, Sheet Sheet, PivotTableModel Pivot) CreateRowPivot(string sheetName = "Sheet1")
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet(sheetName);
        SetCells(
            sheet,
            ("A1", new TextValue("Region")),
            ("B1", new TextValue("Amount")),
            ("E2", new TextValue("Region")),
            ("F2", new TextValue("Sum of Amount")),
            ("E3", new TextValue("East")),
            ("F3", new NumberValue(25)),
            ("E4", new TextValue("West")),
            ("F4", new NumberValue(45)),
            ("E5", new TextValue("Grand Total")),
            ("F5", new NumberValue(70)));
        var pivot = CreatePivot(sheet, "A1:B5", "E2:F5");
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);
        return (workbook, sheet, pivot);
    }

    private static PivotTableModel CreatePivot(Sheet sheet, string sourceRange, string targetRange) =>
        new()
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, sourceRange),
            TargetRange = Range(sheet, targetRange)
        };

    private static GridRange Range(Sheet sheet, string reference)
    {
        var parts = reference.Split(':');
        return new GridRange(CellAddress.Parse(parts[0], sheet.Id), CellAddress.Parse(parts[^1], sheet.Id));
    }

    private static void SetCells(Sheet sheet, params (string Address, ScalarValue Value)[] cells)
    {
        foreach (var (address, value) in cells)
            sheet.SetCell(CellAddress.Parse(address, sheet.Id), value);
    }
}
