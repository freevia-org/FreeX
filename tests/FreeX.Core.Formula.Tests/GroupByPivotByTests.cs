using FreeX.Core.Formula;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

/// <summary>GROUPBY and PIVOTBY: grouping, totals, headers, sorting, filtering and function vectors.</summary>
public class GroupByPivotByTests
{
    private readonly FormulaEvaluator _eval = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Sheet1");

    public GroupByPivotByTests()
    {
        // A1:D9  Region | Product | Year | Sales
        object[][] rows =
        [
            ["Region", "Product", "Year", "Sales"],
            ["East", "Hats", 2024, 200.0],
            ["West", "Hats", 2024, 100.0],
            ["East", "Shoes", 2024, 300.0],
            ["West", "Shoes", 2025, 400.0],
            ["East", "Hats", 2025, 50.0],
            ["North", "Bags", 2025, 150.0],
            ["West", "Bags", 2024, 250.0],
            ["East", "Shoes", 2025, 550.0],
        ];
        for (int r = 0; r < rows.Length; r++)
            for (int c = 0; c < rows[r].Length; c++)
            {
                ScalarValue value = rows[r][c] switch
                {
                    string s => new TextValue(s),
                    int i => new NumberValue(i),
                    double d => new NumberValue(d),
                    _ => BlankValue.Instance,
                };
                _sheet.SetCell(new CellAddress(_sheet.Id, (uint)(r + 1), (uint)(c + 1)), value);
            }
    }

    private RangeValue Grid(string formula)
    {
        var result = _eval.Evaluate(formula, _sheet);
        return Assert.IsType<RangeValue>(result);
    }

    private static object Cell(RangeValue range, int row, int col) => range.Cells[row, col] switch
    {
        NumberValue n => n.Value,
        TextValue t => t.Value,
        BoolValue b => b.Value,
        ErrorValue e => e.Code,
        BlankValue => "",
        var other => other.ToString()!,
    };

    private static void AssertRow(RangeValue range, int row, params object[] expected)
    {
        Assert.Equal(expected.Length, range.ColCount);
        for (int c = 0; c < expected.Length; c++)
        {
            var actual = Cell(range, row, c);
            if (expected[c] is double d)
                Assert.Equal(d, Assert.IsType<double>(actual), 9);
            else
                Assert.Equal(expected[c], actual);
        }
    }

    [Fact]
    public void GroupBy_SumByRegion_SortsAscendingAndAddsTotalRow()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,SUM)");
        Assert.Equal(4, grid.RowCount);
        AssertRow(grid, 0, "East", 1100.0);
        AssertRow(grid, 1, "North", 150.0);
        AssertRow(grid, 2, "West", 750.0);
        AssertRow(grid, 3, "Total", 2000.0);
    }

    [Fact]
    public void GroupBy_AutoDetectsHeadersButDoesNotShowThem()
    {
        var grid = Grid("=GROUPBY(A1:A9,D1:D9,SUM)");
        Assert.Equal(4, grid.RowCount);
        AssertRow(grid, 0, "East", 1100.0);
    }

    [Fact]
    public void GroupBy_FieldHeaders3_ShowsHeaderRow()
    {
        var grid = Grid("=GROUPBY(A1:A9,D1:D9,SUM,3)");
        Assert.Equal(5, grid.RowCount);
        AssertRow(grid, 0, "Region", "Sales");
        AssertRow(grid, 1, "East", 1100.0);
    }

    [Fact]
    public void GroupBy_FieldHeaders2_GeneratesHeaderNames()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,SUM,2)");
        AssertRow(grid, 0, "Row Field 1", "Value 1");
    }

    [Fact]
    public void GroupBy_NoTotals()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,SUM,,0)");
        Assert.Equal(3, grid.RowCount);
        AssertRow(grid, 2, "West", 750.0);
    }

    [Fact]
    public void GroupBy_TotalAtTop()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,SUM,,-1)");
        AssertRow(grid, 0, "Total", 2000.0);
        AssertRow(grid, 1, "East", 1100.0);
    }

    [Fact]
    public void GroupBy_SortByValueDescending()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,SUM,,0,-2)");
        AssertRow(grid, 0, "East", 1100.0);
        AssertRow(grid, 1, "West", 750.0);
        AssertRow(grid, 2, "North", 150.0);
    }

    [Fact]
    public void GroupBy_SortByFieldDescending()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,SUM,,0,-1)");
        AssertRow(grid, 0, "West", 750.0);
        AssertRow(grid, 2, "East", 1100.0);
    }

    [Fact]
    public void GroupBy_TwoLevelsWithSubtotals()
    {
        var grid = Grid("=GROUPBY(A2:B9,D2:D9,SUM,,2)");
        // East: Hats 250, Shoes 850, subtotal 1100; North: Bags 150, subtotal; West: Bags 250, Hats 100, Shoes 400, subtotal 750; Total
        AssertRow(grid, 0, "East", "Hats", 250.0);
        AssertRow(grid, 1, "East", "Shoes", 850.0);
        AssertRow(grid, 2, "East", "", 1100.0);
        AssertRow(grid, 3, "North", "Bags", 150.0);
        AssertRow(grid, 4, "North", "", 150.0);
        AssertRow(grid, 5, "West", "Bags", 250.0);
        AssertRow(grid, 8, "West", "", 750.0);
        AssertRow(grid, 9, "Total", "", 2000.0);
        Assert.Equal(10, grid.RowCount);
    }

    [Fact]
    public void GroupBy_TwoLevelsDefaultsToGrandTotalOnly()
    {
        var grid = Grid("=GROUPBY(A2:B9,D2:D9,SUM)");
        Assert.Equal(7, grid.RowCount);
        AssertRow(grid, 6, "Total", "", 2000.0);
    }

    [Fact]
    public void GroupBy_SubtotalsNeedTwoFieldColumns()
    {
        Assert.Equal(ErrorValue.Value, _eval.Evaluate("=GROUPBY(A2:A9,D2:D9,SUM,,2)", _sheet));
    }

    [Fact]
    public void GroupBy_HierarchySortByValueSortsWithinEachGroup()
    {
        var grid = Grid("=GROUPBY(A2:B9,D2:D9,SUM,,0,-3)");
        AssertRow(grid, 0, "East", "Shoes", 850.0);
        AssertRow(grid, 1, "East", "Hats", 250.0);
        AssertRow(grid, 2, "West", "Shoes", 400.0);
        AssertRow(grid, 3, "West", "Bags", 250.0);
        AssertRow(grid, 4, "West", "Hats", 100.0);
        AssertRow(grid, 5, "North", "Bags", 150.0);
    }

    [Fact]
    public void GroupBy_TableRelationshipSortsColumnsIndependently()
    {
        var grid = Grid("=GROUPBY(A2:B9,D2:D9,SUM,,0,{2,1},,1)");
        AssertRow(grid, 0, "North", "Bags", 150.0);
        AssertRow(grid, 1, "West", "Bags", 250.0);
        AssertRow(grid, 2, "East", "Hats", 250.0);
        AssertRow(grid, 3, "West", "Hats", 100.0);
    }

    [Fact]
    public void GroupBy_TableRelationshipRejectsSubtotals()
    {
        Assert.Equal(ErrorValue.Value, _eval.Evaluate("=GROUPBY(A2:B9,D2:D9,SUM,,2,,,1)", _sheet));
    }

    [Fact]
    public void GroupBy_FilterArrayKeepsOnlyTrueRows()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,SUM,,,,C2:C9=2025)");
        AssertRow(grid, 0, "East", 600.0);
        AssertRow(grid, 1, "North", 150.0);
        AssertRow(grid, 2, "West", 400.0);
        AssertRow(grid, 3, "Total", 1150.0);
    }

    [Fact]
    public void GroupBy_FilterLengthMismatchIsValueError()
    {
        Assert.Equal(ErrorValue.Value, _eval.Evaluate("=GROUPBY(A2:A9,D2:D9,SUM,,,,C2:C8=2025)", _sheet));
    }

    [Fact]
    public void GroupBy_MismatchedSizesIsValueError()
    {
        Assert.Equal(ErrorValue.Value, _eval.Evaluate("=GROUPBY(A2:A9,D2:D8,SUM)", _sheet));
    }

    [Fact]
    public void GroupBy_MultipleFunctionsAddLabelRow()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,HSTACK(SUM,COUNT,AVERAGE))");
        AssertRow(grid, 0, "", "SUM", "COUNT", "AVERAGE");
        AssertRow(grid, 1, "East", 1100.0, 4.0, 275.0);
        AssertRow(grid, 4, "Total", 2000.0, 8.0, 250.0);
    }

    [Fact]
    public void GroupBy_LabelVectorReplacesFunctionNames()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,VSTACK(HSTACK(SUM,COUNT),{\"Total sales\",\"Orders\"}))");
        AssertRow(grid, 0, "", "Total sales", "Orders");
    }

    [Fact]
    public void GroupBy_LabelVectorOfWrongLengthIsValueError()
    {
        Assert.Equal(ErrorValue.Value,
            _eval.Evaluate("=GROUPBY(A2:A9,D2:D9,VSTACK(HSTACK(SUM,COUNT),{\"a\",\"b\",\"c\"}))", _sheet));
    }

    [Fact]
    public void GroupBy_LabelRowThenSourceHeadersWithFieldHeaders3()
    {
        var grid = Grid("=GROUPBY(A1:A9,D1:D9,HSTACK(SUM,MAX),3)");
        AssertRow(grid, 0, "", "SUM", "MAX");
        AssertRow(grid, 1, "Region", "Sales", "Sales");
        AssertRow(grid, 2, "East", 1100.0, 550.0);
    }

    [Fact]
    public void GroupBy_VerticalFunctionVectorStacksRows()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,VSTACK(SUM,MAX),,0)");
        Assert.Equal(6, grid.RowCount);
        AssertRow(grid, 0, "East", "SUM", 1100.0);
        AssertRow(grid, 1, "East", "MAX", 550.0);
        AssertRow(grid, 2, "North", "SUM", 150.0);
    }

    [Fact]
    public void GroupBy_PercentOfIsShareOfAllRows()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,PERCENTOF)");
        AssertRow(grid, 0, "East", 0.55);
        AssertRow(grid, 1, "North", 0.075);
        AssertRow(grid, 3, "Total", 1.0);
    }

    [Fact]
    public void GroupBy_CustomLambda()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,LAMBDA(x,MAX(x)-MIN(x)),,0)");
        AssertRow(grid, 0, "East", 500.0);
        AssertRow(grid, 2, "West", 300.0);
    }

    [Fact]
    public void GroupBy_TwoParameterLambdaGetsSubsetAndAll()
    {
        var grid = Grid("=GROUPBY(A2:A9,D2:D9,LAMBDA(s,t,COUNT(s)/COUNT(t)),,0)");
        AssertRow(grid, 0, "East", 0.5);
    }

    [Fact]
    public void GroupBy_MultipleValueColumns()
    {
        var grid = Grid("=GROUPBY(A2:A9,C2:D9,MAX,,0)");
        AssertRow(grid, 0, "East", 2025.0, 550.0);
    }

    [Fact]
    public void GroupBy_LetBoundLambda()
    {
        var grid = Grid("=LET(f,LAMBDA(x,SUM(x)*2),GROUPBY(A2:A9,D2:D9,f,,0))");
        AssertRow(grid, 0, "East", 2200.0);
    }

    [Fact]
    public void GroupBy_XlEtaPrefixFromFileIsAccepted()
    {
        var grid = Grid("=_xlfn.GROUPBY(A2:A9,D2:D9,_xleta.SUM,,0)");
        AssertRow(grid, 0, "East", 1100.0);
    }

    [Fact]
    public void GroupBy_NonFunctionIsValueError()
    {
        Assert.Equal(ErrorValue.Value, _eval.Evaluate("=GROUPBY(A2:A9,D2:D9,5)", _sheet));
    }

    [Fact]
    public void GroupBy_InvalidSortIndexIsValueError()
    {
        Assert.Equal(ErrorValue.Value, _eval.Evaluate("=GROUPBY(A2:A9,D2:D9,SUM,,,3)", _sheet));
    }

    [Fact]
    public void GroupBy_NumbersSortBeforeText()
    {
        var grid = Grid("=GROUPBY(C2:C9,D2:D9,SUM,,0)");
        AssertRow(grid, 0, 2024.0, 850.0);
        AssertRow(grid, 1, 2025.0, 1150.0);
    }

    [Fact]
    public void PivotBy_RegionByYear_WithRowAndColumnTotals()
    {
        var grid = Grid("=PIVOTBY(A2:A9,C2:C9,D2:D9,SUM)");
        Assert.Equal(5, grid.RowCount);
        AssertRow(grid, 0, "", 2024.0, 2025.0, "Total");
        AssertRow(grid, 1, "East", 500.0, 600.0, 1100.0);
        AssertRow(grid, 2, "North", "", 150.0, 150.0);
        AssertRow(grid, 3, "West", 350.0, 400.0, 750.0);
        AssertRow(grid, 4, "Total", 850.0, 1150.0, 2000.0);
    }

    [Fact]
    public void PivotBy_FieldHeaders3_ShowsFieldNames()
    {
        var grid = Grid("=PIVOTBY(A1:A9,C1:C9,D1:D9,SUM,3,0,,0)");
        AssertRow(grid, 0, "Year", 2024.0, 2025.0);
        AssertRow(grid, 1, "Region", "Sales", "Sales");
        AssertRow(grid, 2, "East", 500.0, 600.0);
    }

    [Fact]
    public void PivotBy_ColumnSortDescending()
    {
        var grid = Grid("=PIVOTBY(A2:A9,C2:C9,D2:D9,SUM,,0,,0,-1)");
        AssertRow(grid, 0, "", 2025.0, 2024.0);
    }

    [Fact]
    public void PivotBy_RowSortByValueDescending()
    {
        var grid = Grid("=PIVOTBY(A2:A9,C2:C9,D2:D9,SUM,,0,-2,0)");
        AssertRow(grid, 1, "East", 500.0, 600.0);
        AssertRow(grid, 2, "West", 350.0, 400.0);
        AssertRow(grid, 3, "North", "", 150.0);
    }

    [Theory]
    [InlineData(0, 500.0 / 850.0)]   // East 2024 as a share of the 2024 column
    [InlineData(1, 500.0 / 1100.0)]  // ... of the East row
    [InlineData(2, 500.0 / 2000.0)]  // ... of everything
    [InlineData(3, 500.0 / 1100.0)]  // parent column total = row total with one column level
    [InlineData(4, 500.0 / 850.0)]   // parent row total = column total with one row level
    public void PivotBy_PercentOfRelativeTo(int relativeTo, double expected)
    {
        var grid = Grid($"=PIVOTBY(A2:A9,C2:C9,D2:D9,PERCENTOF,,0,,0,,,{relativeTo})");
        var east2024 = Assert.IsType<NumberValue>(grid.Cells[1, 1]).Value;
        Assert.Equal(expected, east2024, 9);
    }

    [Fact]
    public void PivotBy_WithoutColumnFieldsBehavesLikeGroupBy()
    {
        var grid = Grid("=PIVOTBY(A2:A9,,D2:D9,SUM)");
        AssertRow(grid, 0, "East", 1100.0);
        AssertRow(grid, 3, "Total", 2000.0);
    }

    [Fact]
    public void PivotBy_WithoutRowFieldsGivesOneRow()
    {
        var grid = Grid("=PIVOTBY(,C2:C9,D2:D9,SUM)");
        Assert.Equal(2, grid.RowCount);
        AssertRow(grid, 0, 2024.0, 2025.0, "Total");
        AssertRow(grid, 1, 850.0, 1150.0, 2000.0);
    }

    [Fact]
    public void PivotBy_FilterArray()
    {
        var grid = Grid("=PIVOTBY(A2:A9,C2:C9,D2:D9,SUM,,0,,0,,A2:A9<>\"North\")");
        Assert.Equal(3, grid.RowCount);
        AssertRow(grid, 0, "", 2024.0, 2025.0);
        AssertRow(grid, 2, "West", 350.0, 400.0);
    }

    [Fact]
    public void PivotBy_ColumnSubtotals()
    {
        var grid = Grid("=PIVOTBY(A2:A9,B2:C9,D2:D9,SUM,,0,,2)");
        // Columns: Product, then Year. Row 0 holds products, row 1 years; subtotal columns follow each product.
        Assert.Equal("Total", Cell(grid, 0, grid.ColCount - 1));
    }

    [Fact]
    public void GroupBy_IsRecognisedFunctionName()
    {
        Assert.True(BuiltInFunctions.TryGet("GROUPBY", out _));
        Assert.True(BuiltInFunctions.TryGet("PIVOTBY", out _));
    }
}
