using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed partial class PivotTableRefreshServiceTests
{
    [Fact]
    public void Refresh_UsesIndependentSortsForNestedRowAndColumnFields()
    {
        var workbook = new Workbook("Nested axis sorts");
        var sheet = workbook.AddSheet("Data");
        string[][] data = [["Region", "Product", "Market", "Channel", "Amount"],
            ["East", "A", "US", "Web", "10"], ["East", "B", "US", "Store", "40"],
            ["West", "A", "EU", "Web", "30"], ["West", "B", "EU", "Store", "5"]];
        for (var row = 0; row < data.Length; row++)
            for (var col = 0; col < data[row].Length; col++)
                sheet.SetCell(new CellAddress(sheet.Id, (uint)row + 1, (uint)col + 1),
                    row > 0 && col == 4 ? new NumberValue(double.Parse(data[row][col])) : new TextValue(data[row][col]));

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1", CacheId = 1, SourceRange = Range(sheet, "A1", "E5"),
            TargetRange = Range(sheet, "G2", "O12"), ReportLayout = PivotReportLayout.Tabular, ShowSubtotals = false
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.ColumnFields.Add(new PivotFieldModel(2));
        pivot.ColumnFields.Add(new PivotFieldModel(3));
        pivot.DataFields.Add(new PivotDataFieldModel(4, "Sum of Amount", "sum"));
        pivot.Sorts.Add(new PivotSortModel(PivotSortTarget.Value, PivotSortDirection.Descending, 0, 0));
        pivot.Sorts.Add(new PivotSortModel(PivotSortTarget.Label, PivotSortDirection.Descending, FieldIndex: 1));
        pivot.Sorts.Add(new PivotSortModel(PivotSortTarget.Value, PivotSortDirection.Descending, 0, 2));
        pivot.Sorts.Add(new PivotSortModel(PivotSortTarget.Label, PivotSortDirection.Descending, FieldIndex: 3));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "I3").Should().Be("US");
        Text(sheet, "K3").Should().Be("EU");
        Text(sheet, "I4").Should().Be("Web");
        Text(sheet, "J4").Should().Be("Store");
        Text(sheet, "G5").Should().Be("East");
        Text(sheet, "H5").Should().Be("B");
        Number(sheet, "J5").Should().Be(40);
        Text(sheet, "H6").Should().Be("A");
        Text(sheet, "G7").Should().Be("West");
        Text(sheet, "H7").Should().Be("B");
        Number(sheet, "L7").Should().Be(5);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Refresh_ValueFiltersAggregateAtTheSelectedHierarchyLevel(bool columns, bool inner)
    {
        var workbook = new Workbook("Nested filters");
        var sheet = workbook.AddSheet("Data");
        string[][] labels = [["Region", "Product", "Amount", "Channel"],
            ["East", "A", "45", "Retail"], ["East", "B", "35", "Retail"],
            ["West", "A", "5", "Retail"], ["West", "B", "70", "Retail"]];
        for (var row = 0; row < labels.Length; row++)
            for (var col = 0; col < labels[row].Length; col++)
                sheet.SetCell(new CellAddress(sheet.Id, (uint)row + 1, (uint)col + 1),
                    row > 0 && col == 2 ? new NumberValue(double.Parse(labels[row][col])) : new TextValue(labels[row][col]));

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1", CacheId = 1,
            SourceRange = Range(sheet, "A1", "D5"), TargetRange = Range(sheet, "F2", "M15"),
            ReportLayout = PivotReportLayout.Tabular, ShowSubtotals = false
        };
        var fields = columns ? pivot.ColumnFields : pivot.RowFields;
        fields.Add(new PivotFieldModel(0));
        fields.Add(new PivotFieldModel(1));
        if (columns)
            pivot.RowFields.Add(new PivotFieldModel(3));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.ValueFilters.Add(new PivotValueFilterModel(0, PivotValueFilterKind.Top, 1, SourceFieldIndex: inner ? 1 : 0));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        // The column Grand Total caption sits on the first column-item row, below Excel's caption row.
        // The grand total reflects all descendants of the winning outer item, or the
        // winning inner item in each parent when the filter is on the second field.
        var grandTotalRow = Enumerable.Range(2, 14).Single(row => Text(sheet, $"F{row}") == "Grand Total");
        var totalColumn = columns ? Enumerable.Range(7, 7).Single(col => Text(sheet, $"{(char)('A' + col - 1)}3") == "Grand Total") : 8;
        Number(sheet, $"{(char)('A' + totalColumn - 1)}{grandTotalRow}").Should().Be(inner ? 115 : 80);
    }

    [Theory]
    [InlineData(PivotValueFilterKind.Equals, "Middle", 0.00000001)]
    [InlineData(PivotValueFilterKind.DoesNotEqual, "Grand Total", 0.00000002)]
    public void Refresh_ValueEqualityDistinguishesSmallMeasures(
        PivotValueFilterKind kind, string expectedSecondRow, double expectedTotal)
    {
        var workbook = new Workbook("Small measures");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(Addr(sheet, "A1"), new TextValue("Region"));
        sheet.SetCell(Addr(sheet, "B1"), new TextValue("Amount"));
        string[] names = ["Zero", "Middle", "High"];
        for (var index = 0; index < names.Length; index++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)index + 2, 1), new TextValue(names[index]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)index + 2, 2), new NumberValue(index * 0.00000001));
        }
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1", CacheId = 1,
            SourceRange = Range(sheet, "A1", "B4"), TargetRange = Range(sheet, "D2", "G9")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
        pivot.ValueFilters.Add(new PivotValueFilterModel(0, kind, ComparisonValue: 0.00000001, SourceFieldIndex: 0));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, kind == PivotValueFilterKind.Equals ? "D3" : "D5").Should().Be(expectedSecondRow);
        var totalRow = Enumerable.Range(3, 7).Single(row => Text(sheet, $"D{row}") == "Grand Total");
        Number(sheet, $"E{totalRow}").Should().Be(expectedTotal);
    }

    [Theory]
    [InlineData(PivotValueFilterKind.Top)]
    [InlineData(PivotValueFilterKind.Bottom)]
    public void Refresh_RankedValueFiltersIncludeItemsTiedAtTheCutoff(PivotValueFilterKind kind)
    {
        var workbook = new Workbook("Tied values");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        sheet.SetCell(Addr(sheet, "C5"), new NumberValue(5));
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1", CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"), TargetRange = Range(sheet, "E2", "H8")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.ValueFilters.Add(new PivotValueFilterModel(0, kind, 1, SourceFieldIndex: 0));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E3").Should().Be("East");
        Text(sheet, "E4").Should().Be("West");
        Text(sheet, "E5").Should().Be("Grand Total");
        Number(sheet, "F5").Should().Be(50);
    }

    [Theory]
    [InlineData(PivotValueFilterKind.Top, PivotTopBottomFilterUnit.Percent, 65, 90)]
    [InlineData(PivotValueFilterKind.Bottom, PivotTopBottomFilterUnit.Percent, 20, 40)]
    [InlineData(PivotValueFilterKind.Top, PivotTopBottomFilterUnit.Sum, 70, 90)]
    [InlineData(PivotValueFilterKind.Bottom, PivotTopBottomFilterUnit.Sum, 15, 40)]
    public void Refresh_TopBottomByValueUsesCumulativeMeasure(
        PivotValueFilterKind kind, PivotTopBottomFilterUnit unit, double amount, double expectedTotal)
    {
        var workbook = new Workbook("Ranked measures");
        var sheet = workbook.AddSheet("Data");
        string[] names = ["East", "West", "North"];
        double[] amounts = [60, 30, 10];
        sheet.SetCell(Addr(sheet, "A1"), new TextValue("Region"));
        sheet.SetCell(Addr(sheet, "B1"), new TextValue("Amount"));
        for (var index = 0; index < names.Length; index++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)index + 2, 1), new TextValue(names[index]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)index + 2, 2), new NumberValue(amounts[index]));
        }
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1", CacheId = 1,
            SourceRange = Range(sheet, "A1", "B4"), TargetRange = Range(sheet, "D2", "G9")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
        pivot.ValueFilters.Add(new PivotValueFilterModel(0, kind, SourceFieldIndex: 0,
            TopBottomUnit: unit, TopBottomValue: amount));
        PivotTableRefreshService.Refresh(workbook, sheet, pivot);
        var totalRow = Enumerable.Range(3, 7).Single(row => Text(sheet, $"D{row}") == "Grand Total");
        Number(sheet, $"E{totalRow}").Should().Be(expectedTotal);
    }

    [Fact]
    public void Refresh_MatrixAppliesLabelFiltersToColumnFields()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "I7")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.LabelFilters.Add(new PivotLabelFilterModel(1, PivotLabelFilterKind.Equals, "Q1"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "F3").Should().Be("Q1");
        Text(sheet, "G3").Should().Be("Grand Total");
        Number(sheet, "F4").Should().Be(10);
        Number(sheet, "G4").Should().Be(10);
        Number(sheet, "F5").Should().Be(20);
        Number(sheet, "G5").Should().Be(20);
        Number(sheet, "F6").Should().Be(30);
        Number(sheet, "G6").Should().Be(30);
        sheet.GetCell(Addr(sheet, "H3")).Should().BeNull();
    }

    [Fact]
    public void Refresh_AppliesComparisonAndBetweenLabelFiltersToRowFields()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        sheet.SetCell(Addr(sheet, "A6"), new TextValue("Central"));
        sheet.SetCell(Addr(sheet, "B6"), new TextValue("Q1"));
        sheet.SetCell(Addr(sheet, "C6"), new NumberValue(50));
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C6"),
            TargetRange = Range(sheet, "E2", "H8")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.LabelFilters.Add(new PivotLabelFilterModel(0, PivotLabelFilterKind.Between, "East", "West"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E3").Should().Be("East");
        Text(sheet, "E4").Should().Be("West");
        Text(sheet, "E5").Should().Be("Grand Total");
        Number(sheet, "F5").Should().Be(70);
        sheet.GetCell(Addr(sheet, "E6")).Should().BeNull();
    }

    [Fact]
    public void Refresh_AppliesSelectedItemsToRowFields()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "H8")
        };
        pivot.RowFields.Add(new PivotFieldModel(0, SelectedItems: ["West"]));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E3").Should().Be("West");
        Number(sheet, "F3").Should().Be(45);
        Text(sheet, "E4").Should().Be("Grand Total");
        Number(sheet, "F4").Should().Be(45);
        sheet.GetCell(Addr(sheet, "E5")).Should().BeNull();
    }

    [Fact]
    public void Refresh_AppliesSelectedItemsToColumnFields()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "I7")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.ColumnFields.Add(new PivotFieldModel(1, SelectedItems: ["Q2"]));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "F3").Should().Be("Q2");
        Text(sheet, "G3").Should().Be("Grand Total");
        Number(sheet, "F4").Should().Be(15);
        Number(sheet, "G4").Should().Be(15);
        Number(sheet, "F5").Should().Be(25);
        Number(sheet, "G5").Should().Be(25);
        Number(sheet, "F6").Should().Be(40);
        Number(sheet, "G6").Should().Be(40);
        sheet.GetCell(Addr(sheet, "H3")).Should().BeNull();
    }

    [Fact]
    public void Refresh_SelectedItemsIgnoreBlankAndAllSentinels()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "I7")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.ColumnFields.Add(new PivotFieldModel(1, SelectedItems: ["", "(All)", "q2"]));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "F3").Should().Be("Q2");
        Text(sheet, "G3").Should().Be("Grand Total");
        Number(sheet, "F4").Should().Be(15);
        Number(sheet, "G4").Should().Be(15);
        Number(sheet, "F5").Should().Be(25);
        Number(sheet, "G5").Should().Be(25);
        Number(sheet, "F6").Should().Be(40);
        Number(sheet, "G6").Should().Be(40);
        sheet.GetCell(Addr(sheet, "H3")).Should().BeNull();
    }

    [Fact]
    public void Refresh_MatrixAppliesValueFiltersToColumnFields()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "I7")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.ValueFilters.Add(new PivotValueFilterModel(0, PivotValueFilterKind.GreaterThan, ComparisonValue: 35, SourceFieldIndex: 1));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "F3").Should().Be("Q2");
        Text(sheet, "G3").Should().Be("Grand Total");
        Number(sheet, "F4").Should().Be(15);
        Number(sheet, "G4").Should().Be(15);
        Number(sheet, "F5").Should().Be(25);
        Number(sheet, "G5").Should().Be(25);
        Number(sheet, "F6").Should().Be(40);
        Number(sheet, "G6").Should().Be(40);
        sheet.GetCell(Addr(sheet, "H3")).Should().BeNull();
    }

    [Fact]
    public void Refresh_AppliesBetweenValueFiltersToRowFields()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        sheet.SetCell(Addr(sheet, "A6"), new TextValue("Central"));
        sheet.SetCell(Addr(sheet, "B6"), new TextValue("Q1"));
        sheet.SetCell(Addr(sheet, "C6"), new NumberValue(50));
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C6"),
            TargetRange = Range(sheet, "E2", "H8")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.ValueFilters.Add(new PivotValueFilterModel(0, PivotValueFilterKind.Between, ComparisonValue: 40, ComparisonValue2: 75, SourceFieldIndex: 0));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E3").Should().Be("Central");
        Text(sheet, "E4").Should().Be("West");
        Text(sheet, "E5").Should().Be("Grand Total");
        Number(sheet, "F5").Should().Be(95);
        sheet.GetCell(Addr(sheet, "E6")).Should().BeNull();
    }

    [Fact]
    public void Refresh_AppliesAboveAverageValueFiltersToRowFields()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        sheet.SetCell(Addr(sheet, "A6"), new TextValue("Central"));
        sheet.SetCell(Addr(sheet, "B6"), new TextValue("Q1"));
        sheet.SetCell(Addr(sheet, "C6"), new NumberValue(50));
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C6"),
            TargetRange = Range(sheet, "E2", "H8")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.ValueFilters.Add(new PivotValueFilterModel(0, PivotValueFilterKind.AboveAverage, SourceFieldIndex: 0));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E3").Should().Be("Central");
        Text(sheet, "E4").Should().Be("West");
        Text(sheet, "E5").Should().Be("Grand Total");
        Number(sheet, "F5").Should().Be(95);
        sheet.GetCell(Addr(sheet, "E6")).Should().BeNull();
    }

    [Fact]
    public void Refresh_MatrixSortsColumnLabelsDescending()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "I7")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.Sorts.Add(new PivotSortModel(PivotSortTarget.Label, PivotSortDirection.Descending, FieldIndex: 1));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "F3").Should().Be("Q2");
        Text(sheet, "G3").Should().Be("Q1");
        Text(sheet, "H3").Should().Be("Grand Total");
        Number(sheet, "F4").Should().Be(15);
        Number(sheet, "G4").Should().Be(10);
        Number(sheet, "F6").Should().Be(40);
        Number(sheet, "G6").Should().Be(30);
    }

    [Fact]
    public void Refresh_MatrixSortsColumnValuesDescending()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "I7")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.Sorts.Add(new PivotSortModel(PivotSortTarget.Value, PivotSortDirection.Descending, DataFieldIndex: 0, FieldIndex: 1));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "F3").Should().Be("Q2");
        Text(sheet, "G3").Should().Be("Q1");
        Text(sheet, "H3").Should().Be("Grand Total");
        Number(sheet, "F4").Should().Be(15);
        Number(sheet, "G4").Should().Be(10);
        Number(sheet, "F6").Should().Be(40);
        Number(sheet, "G6").Should().Be(30);
    }

    [BenchmarkFact]
    public void Benchmark_ColumnValueFilterAndSort_ReportsTimingAndAllocatedBytes()
    {
        const int rowCount = 12_000;
        const int columnItemCount = 240;
        const int iterations = 3;

        var workbook = new Workbook("PivotRefreshPerfTest");
        var sheet = workbook.AddSheet("Data");
        SeedPivotRefreshPerformanceData(sheet, rowCount, columnItemCount);
        var pivot = new PivotTableModel
        {
            Name = "PivotTablePerf",
            CacheId = 1,
            SourceRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, (uint)rowCount + 1, 3)),
            TargetRange = new GridRange(
                new CellAddress(sheet.Id, 2, 5),
                new CellAddress(sheet.Id, 3, 5 + (uint)columnItemCount + 1))
        };
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.ValueFilters.Add(new PivotValueFilterModel(
            0,
            PivotValueFilterKind.GreaterThanOrEqual,
            ComparisonValue: 0,
            SourceFieldIndex: 1));
        pivot.Sorts.Add(new PivotSortModel(
            PivotSortTarget.Value,
            PivotSortDirection.Descending,
            DataFieldIndex: 0,
            FieldIndex: 1));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var timings = new List<double>(iterations);
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var total = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++)
        {
            var step = System.Diagnostics.Stopwatch.StartNew();
            PivotTableRefreshService.Refresh(workbook, sheet, pivot);
            step.Stop();
            timings.Add(step.Elapsed.TotalMilliseconds);
        }

        total.Stop();
        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        var meanMs = total.Elapsed.TotalMilliseconds / iterations;
        Console.WriteLine(
            $"PERF PIVOT_REFRESH_COLUMN_VALUE_FILTER_SORT rows={rowCount} column_items={columnItemCount} iterations={iterations} total_ms={total.Elapsed.TotalMilliseconds:F2} mean_ms={meanMs:F2} max_ms={timings.Max():F2} allocated_bytes={allocatedBytes}");

        Text(sheet, "E2").Should().NotBeEmpty();
        allocatedBytes.Should().BeLessThan(9_000_000);
        total.Elapsed.TotalMilliseconds.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Refresh_AppliesPageFieldSelectedItemFilter()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "G8"),
            ReportLayout = PivotReportLayout.Tabular
        };
        pivot.PageFields.Add(new PivotFieldModel(1, SelectedItem: "Q1"));
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E2").Should().Be("Quarter");
        Text(sheet, "F2").Should().Be("Q1");
        Text(sheet, "E4").Should().Be("Region");
        Text(sheet, "E5").Should().Be("East");
        Number(sheet, "F5").Should().Be(10);
        Text(sheet, "E6").Should().Be("West");
        Number(sheet, "F6").Should().Be(20);
        Text(sheet, "E7").Should().Be("Grand Total");
        Number(sheet, "F7").Should().Be(30);
    }

    [Fact]
    public void Refresh_AppliesPageFieldMultiSelectFilter()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        sheet.SetCell(Addr(sheet, "A6"), new TextValue("North"));
        sheet.SetCell(Addr(sheet, "B6"), new TextValue("Q1"));
        sheet.SetCell(Addr(sheet, "C6"), new NumberValue(50));
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C6"),
            TargetRange = Range(sheet, "E2", "G8")
        };
        pivot.PageFields.Add(new PivotFieldModel(0, SelectedItems: ["East", "North"]));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E2").Should().Be("Region");
        Text(sheet, "F2").Should().Be("(Multiple Items)");
        Text(sheet, "E5").Should().Be("Q1");
        Number(sheet, "F5").Should().Be(60);
        Text(sheet, "E6").Should().Be("Q2");
        Number(sheet, "F6").Should().Be(15);
        Text(sheet, "E7").Should().Be("Grand Total");
        Number(sheet, "F7").Should().Be(75);
    }

    [Fact]
    public void Refresh_AppliesTopNValueFilter()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        sheet.SetCell(Addr(sheet, "A6"), new TextValue("North"));
        sheet.SetCell(Addr(sheet, "B6"), new TextValue("Q1"));
        sheet.SetCell(Addr(sheet, "C6"), new NumberValue(50));
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C6"),
            TargetRange = Range(sheet, "E2", "G8")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.ValueFilters.Add(new PivotValueFilterModel(0, PivotValueFilterKind.Top, 2));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E3").Should().Be("North");
        Number(sheet, "F3").Should().Be(50);
        Text(sheet, "E4").Should().Be("West");
        Number(sheet, "F4").Should().Be(45);
        Text(sheet, "E5").Should().Be("Grand Total");
        Number(sheet, "F5").Should().Be(95);
    }

    [Fact]
    public void Refresh_AppliesLabelFilterContains()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "G8")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.LabelFilters.Add(new PivotLabelFilterModel(0, PivotLabelFilterKind.Contains, "st"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E3").Should().Be("East");
        Number(sheet, "F3").Should().Be(25);
        Text(sheet, "E4").Should().Be("West");
        Number(sheet, "F4").Should().Be(45);
        Text(sheet, "E5").Should().Be("Grand Total");
        Number(sheet, "F5").Should().Be(70);
    }

    [Fact]
    public void Refresh_AppliesValueGreaterThanFilter()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        sheet.SetCell(Addr(sheet, "A6"), new TextValue("North"));
        sheet.SetCell(Addr(sheet, "B6"), new TextValue("Q1"));
        sheet.SetCell(Addr(sheet, "C6"), new NumberValue(50));
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C6"),
            TargetRange = Range(sheet, "E2", "G8")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.ValueFilters.Add(new PivotValueFilterModel(0, PivotValueFilterKind.GreaterThan, ComparisonValue: 45));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E3").Should().Be("North");
        Number(sheet, "F3").Should().Be(50);
        Text(sheet, "E4").Should().Be("Grand Total");
        Number(sheet, "F4").Should().Be(50);
    }

    [Fact]
    public void Refresh_SortsRowsByValueDescending()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        sheet.SetCell(Addr(sheet, "A6"), new TextValue("North"));
        sheet.SetCell(Addr(sheet, "B6"), new TextValue("Q1"));
        sheet.SetCell(Addr(sheet, "C6"), new NumberValue(50));
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C6"),
            TargetRange = Range(sheet, "E2", "G8")
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.Sorts.Add(new PivotSortModel(PivotSortTarget.Value, PivotSortDirection.Descending, DataFieldIndex: 0));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E3").Should().Be("North");
        Number(sheet, "F3").Should().Be(50);
        Text(sheet, "E4").Should().Be("West");
        Number(sheet, "F4").Should().Be(45);
        Text(sheet, "E5").Should().Be("East");
        Number(sheet, "F5").Should().Be(25);
    }

}
