using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class PivotCollapsedRowProjectionTests
{
    [Fact]
    public void RowPivot_CollapsedOuterItemShowsAggregateAndGrandTotalStillIncludesChildren()
    {
        var (workbook, sheet, pivot) = CreateRowPivot(matrix: false);

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Value(sheet, "E3").Should().Be(new TextValue("East"));
        sheet.GetCell(CellAddress.Parse("F3", sheet.Id)).Should().BeNull();
        Value(sheet, "G3").Should().Be(new NumberValue(25));
        Value(sheet, "E4").Should().Be(new TextValue("West"));
        Value(sheet, "F4").Should().Be(new TextValue("A"));
        Value(sheet, "G4").Should().Be(new NumberValue(20));
        Value(sheet, "F5").Should().Be(new TextValue("B"));
        Value(sheet, "G5").Should().Be(new NumberValue(25));
        Value(sheet, "E6").Should().Be(new TextValue("Grand Total"));
        Value(sheet, "G6").Should().Be(new NumberValue(70));
    }

    [Fact]
    public void MatrixPivot_CollapsedOuterItemAggregatesEachColumnBucket()
    {
        var (workbook, sheet, pivot) = CreateRowPivot(matrix: true);

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Value(sheet, "E4").Should().Be(new TextValue("East"));
        sheet.GetCell(CellAddress.Parse("F4", sheet.Id)).Should().BeNull();
        Value(sheet, "G4").Should().Be(new NumberValue(10));
        Value(sheet, "H4").Should().Be(new NumberValue(15));
        Value(sheet, "I4").Should().Be(new NumberValue(25));
        Value(sheet, "G7").Should().Be(new NumberValue(30));
        Value(sheet, "H7").Should().Be(new NumberValue(40));
    }

    [Fact]
    public void ColumnOnlyPivot_CollapsedOuterItemAggregatesChildColumns()
    {
        var (workbook, sheet, pivot) = CreateColumnPivot(matrix: false);

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);
        var command = CollapseFirstColumnItem(workbook, sheet, pivot);

        Value(sheet, "F3").Should().Be(new TextValue("East"));
        (sheet.GetCell(CellAddress.Parse("F4", sheet.Id))?.Value ?? BlankValue.Instance).Should().BeOfType<BlankValue>();
        Value(sheet, "G3").Should().Be(new TextValue("West"));
        Value(sheet, "G4").Should().Be(new TextValue("Q1"));
        Value(sheet, "H4").Should().Be(new TextValue("Q2"));
        Value(sheet, "F5").Should().Be(new NumberValue(25));
        Value(sheet, "G5").Should().Be(new NumberValue(20));
        Value(sheet, "H5").Should().Be(new NumberValue(25));
        Value(sheet, "I5").Should().Be(new NumberValue(70));

        command.Revert(new TestCommandContext(workbook));
        Value(sheet, "G3").Should().Be(new TextValue("East"));
        Value(sheet, "G4").Should().Be(new TextValue("Q2"));
    }

    [Fact]
    public void MatrixPivot_CollapsedOuterColumnItemAggregatesPerRowAndKeepsSubtotals()
    {
        var (workbook, sheet, pivot) = CreateColumnPivot(matrix: true);

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);
        CollapseFirstColumnItem(workbook, sheet, pivot);

        Value(sheet, "F3").Should().Be(new TextValue("East"));
        (sheet.GetCell(CellAddress.Parse("F4", sheet.Id))?.Value ?? BlankValue.Instance).Should().BeOfType<BlankValue>();
        Value(sheet, "G3").Should().Be(new TextValue("West"));
        Value(sheet, "G4").Should().Be(new TextValue("Q1"));
        Value(sheet, "H4").Should().Be(new TextValue("Q2"));
        Value(sheet, "I3").Should().Be(new TextValue("West Total"));
        Value(sheet, "F5").Should().Be(new NumberValue(25));
        Value(sheet, "F6").Should().Be(new NumberValue(4));
        Value(sheet, "I5").Should().Be(new NumberValue(20));
        Value(sheet, "I6").Should().Be(new NumberValue(5));
    }

    [Fact]
    public void MatrixPivot_FieldWideColumnExpansionPreservesMixedStateAndUndo()
    {
        var (workbook, sheet, pivot) = CreateColumnPivot(matrix: true);
        pivot.ColumnFields[0] = pivot.ColumnFields[0] with
        {
            ItemStates = [new PivotFieldItemState(ItemIndex: 0, Expanded: false, HideDetails: true)]
        };
        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        var initialCells = CapturePivotCells(sheet, pivot);
        var initialRange = pivot.LastRenderedRange;

        var collapse = new SetPivotFieldItemExpandedCommand(
            sheet.Id, pivot.Name, pivot.ColumnFields[0].SourceFieldIndex, [0, 1], expanded: false, PivotFieldAxis.Column);
        collapse.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        pivot.ColumnFields[0].ItemStates.Should().Contain(state =>
            state.ItemIndex == 0 && state.Expanded == false && state.HideDetails == true);
        pivot.ColumnFields[0].ItemStates.Should().Contain(state =>
            state.ItemIndex == 1 && state.Expanded == false);
        Value(sheet, "F3").Should().Be(new TextValue("East"));
        Value(sheet, "G3").Should().Be(new TextValue("West"));
        (sheet.GetCell(CellAddress.Parse("F4", sheet.Id))?.Value ?? BlankValue.Instance).Should().BeOfType<BlankValue>();
        (sheet.GetCell(CellAddress.Parse("G4", sheet.Id))?.Value ?? BlankValue.Instance).Should().BeOfType<BlankValue>();
        Value(sheet, "F5").Should().Be(new NumberValue(25));
        Value(sheet, "F6").Should().Be(new NumberValue(4));
        Value(sheet, "G5").Should().Be(new NumberValue(20));
        Value(sheet, "G6").Should().Be(new NumberValue(5));
        Value(sheet, "H5").Should().Be(new NumberValue(45));
        Value(sheet, "H6").Should().Be(new NumberValue(9));

        collapse.Revert(new TestCommandContext(workbook));
        pivot.ColumnFields[0].ItemStates.Should().Equal(new PivotFieldItemState(0, Expanded: false, HideDetails: true));
        pivot.LastRenderedRange.Should().Be(initialRange);
        CapturePivotCells(sheet, pivot).Should().Equal(initialCells);

        var expand = new SetPivotFieldItemExpandedCommand(
            sheet.Id, pivot.Name, pivot.ColumnFields[0].SourceFieldIndex, [0, 1], expanded: true, PivotFieldAxis.Column);
        expand.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        pivot.ColumnFields[0].ItemStates.Should().Contain(state =>
            state.ItemIndex == 0 && state.Expanded == true && state.HideDetails == true);
        pivot.ColumnFields[0].ItemStates.Should().Contain(state =>
            state.ItemIndex == 1 && state.Expanded == true);
        Value(sheet, "F3").Should().Be(new TextValue("East"));
        Value(sheet, "F4").Should().Be(new TextValue("Q1"));
        Value(sheet, "G4").Should().Be(new TextValue("Q2"));

        expand.Revert(new TestCommandContext(workbook));
        pivot.ColumnFields[0].ItemStates.Should().Equal(new PivotFieldItemState(0, Expanded: false, HideDetails: true));
        pivot.LastRenderedRange.Should().Be(initialRange);
        CapturePivotCells(sheet, pivot).Should().Equal(initialCells);
    }

    [Fact]
    public void CollapseCommand_RefreshesVisibleRowsAndUndoRestoresDetails()
    {
        var (workbook, sheet, pivot) = CreateRowPivot(matrix: false);
        pivot.RowFields[0] = pivot.RowFields[0] with { ItemStates = [] };
        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Value(sheet, "F3").Should().Be(new TextValue("A"));
        Value(sheet, "F4").Should().Be(new TextValue("B"));

        var command = new SetPivotFieldItemExpandedCommand(
            sheet.Id, pivot.Name, sourceFieldIndex: 0, itemIndex: 0, expanded: false);
        var outcome = command.Apply(new TestCommandContext(workbook));

        outcome.Success.Should().BeTrue();
        Value(sheet, "E3").Should().Be(new TextValue("East"));
        sheet.GetCell(CellAddress.Parse("F3", sheet.Id)).Should().BeNull();
        Value(sheet, "G3").Should().Be(new NumberValue(25));
        Value(sheet, "E4").Should().Be(new TextValue("West"));
        Value(sheet, "F4").Should().Be(new TextValue("A"));
        Value(sheet, "F5").Should().Be(new TextValue("B"));
        Value(sheet, "G6").Should().Be(new NumberValue(70));

        command.Revert(new TestCommandContext(workbook));

        Value(sheet, "F3").Should().Be(new TextValue("A"));
        Value(sheet, "F4").Should().Be(new TextValue("B"));
        Value(sheet, "G7").Should().Be(new NumberValue(70));
    }

    [Theory]
    [InlineData(PivotReportLayout.Tabular, false)]
    [InlineData(PivotReportLayout.Outline, false)]
    [InlineData(PivotReportLayout.Outline, true)]
    public void InnerCollapsedRow_KeepsAncestorLabelsAndDataAligned(PivotReportLayout layout, bool matrix)
    {
        var (workbook, sheet, pivot) = CreateInnerCollapsedPivot(layout, matrix);

        var labelColumn = CellAddress.Parse("G1", sheet.Id).Col;
        var collapsedRow = sheet.EnumerateCells()
            .Where(item => item.Address.Col == labelColumn && item.Cell.Value == new TextValue("B"))
            .Select(item => item.Address.Row)
            .Single();

        if (layout == PivotReportLayout.Tabular)
            Value(sheet, $"F{collapsedRow}").Should().Be(new TextValue("East"));
        else
            Value(sheet, $"F{collapsedRow - 1}").Should().Be(new TextValue("East"), "the parent label is emitted on the preceding outline row");

        sheet.GetCell(CellAddress.Parse($"H{collapsedRow}", sheet.Id))?.Value.Should().BeNull();
        if (matrix)
        {
            Value(sheet, $"I{collapsedRow}").Should().Be(new NumberValue(20));
            Value(sheet, $"J{collapsedRow}").Should().Be(new NumberValue(25));
            Value(sheet, $"K{collapsedRow}").Should().Be(new NumberValue(45));
        }
        else
        {
            Value(sheet, $"I{collapsedRow}").Should().Be(new NumberValue(45));
        }
    }

    [Fact]
    public void GroupedDisplayLabel_CollapsesAllMatchingSharedItemsAndUndoRestoresThem()
    {
        var (workbook, sheet, pivot) = CreateGroupedRangePivot();
        var command = new SetPivotFieldItemExpandedCommand(
            sheet.Id, pivot.Name, sourceFieldIndex: 0, itemIndexes: [1, 2], expanded: false);

        var outcome = command.Apply(new TestCommandContext(workbook));

        outcome.Success.Should().BeTrue();
        Value(sheet, "D4").Should().Be(new TextValue("10-19"));
        (sheet.GetCell(CellAddress.Parse("E4", sheet.Id))?.Value ?? BlankValue.Instance).Should().BeOfType<BlankValue>();
        Value(sheet, "F4").Should().Be(new NumberValue(32));
        pivot.RowFields[0].ItemStates.Should().Contain(state => state.ItemIndex == 1 && state.Expanded == false);
        pivot.RowFields[0].ItemStates.Should().Contain(state => state.ItemIndex == 2 && state.Expanded == false);

        command.Revert(new TestCommandContext(workbook));

        Value(sheet, "E4").Should().Be(new TextValue("A"));
        Value(sheet, "F4").Should().Be(new NumberValue(15));
        Value(sheet, "E5").Should().Be(new TextValue("B"));
        Value(sheet, "F5").Should().Be(new NumberValue(17));
        pivot.RowFields[0].ItemStates.Should().BeNull();
    }

    [Theory]
    [InlineData(PivotReportLayout.Compact, PivotSubtotalPlacement.Top)]
    [InlineData(PivotReportLayout.Compact, PivotSubtotalPlacement.Bottom)]
    [InlineData(PivotReportLayout.Outline, PivotSubtotalPlacement.Top)]
    [InlineData(PivotReportLayout.Outline, PivotSubtotalPlacement.Bottom)]
    [InlineData(PivotReportLayout.Tabular, PivotSubtotalPlacement.Top)]
    [InlineData(PivotReportLayout.Tabular, PivotSubtotalPlacement.Bottom)]
    public void RowPivot_CollapsedSummaryDoesNotDuplicateSubtotal(
        PivotReportLayout layout,
        PivotSubtotalPlacement subtotalPlacement)
    {
        var (workbook, sheet, pivot) = CreateRowPivot(matrix: false);
        pivot.ReportLayout = layout;
        pivot.ShowSubtotals = true;
        pivot.SubtotalPlacement = subtotalPlacement;

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        var collapsedRows = sheet.EnumerateCells()
            .Where(item => item.Address.Col == CellAddress.Parse("E1", sheet.Id).Col &&
                item.Address.Row >= pivot.TargetRange.Start.Row + 1 &&
                item.Address.Row <= pivot.LastRenderedRange.GetValueOrDefault().End.Row &&
                item.Cell.Value == new TextValue("East"))
            .ToList();
        collapsedRows.Should().ContainSingle();

        var collapsedRow = collapsedRows[0].Address.Row;
        var valueColumn = layout == PivotReportLayout.Compact ? "F" : "G";
        sheet.GetCell(new CellAddress(sheet.Id, collapsedRow, CellAddress.Parse($"{valueColumn}1", sheet.Id).Col))!
            .Value.Should().Be(new NumberValue(25));

        var totalRow = pivot.LastRenderedRange.GetValueOrDefault().End.Row;
        sheet.GetCell(new CellAddress(sheet.Id, totalRow, CellAddress.Parse($"{valueColumn}1", sheet.Id).Col))!
            .Value.Should().Be(new NumberValue(70));
    }

    private static (Workbook Workbook, Sheet Sheet, PivotTableModel Pivot) CreateRowPivot(bool matrix)
    {
        var workbook = new Workbook("PivotCollapsedRows");
        var sheet = workbook.AddSheet("Data");
        var headers = matrix
            ? new[] { "Region", "Product", "Quarter", "Amount" }
            : new[] { "Region", "Product", "Amount" };
        for (var index = 0; index < headers.Length; index++)
            sheet.SetCell(CellAddress.Parse($"{ColumnName(index)}1", sheet.Id), new TextValue(headers[index]));

        object[][] sourceRows;
        if (matrix)
        {
            sourceRows =
            [
                ["East", "A", "Q1", 10d],
                ["East", "B", "Q2", 15d],
                ["West", "A", "Q1", 20d],
                ["West", "B", "Q2", 25d],
            ]
            ;
        }
        else
        {
            sourceRows =
            [
                ["East", "A", 10d],
                ["East", "B", 15d],
                ["West", "A", 20d],
                ["West", "B", 25d],
            ];
        }
        for (var rowIndex = 0; rowIndex < sourceRows.Length; rowIndex++)
        for (var columnIndex = 0; columnIndex < sourceRows[rowIndex].Length; columnIndex++)
        {
            var value = sourceRows[rowIndex][columnIndex];
            sheet.SetCell(
                CellAddress.Parse($"{ColumnName(columnIndex)}{rowIndex + 2}", sheet.Id),
                value is double number ? new NumberValue(number) : new TextValue((string)value));
        }

        var cache = new PivotCacheModel { CacheId = 1 };
        cache.Fields.Add(new PivotCacheFieldModel("Region", ContainsString: true, SharedItems: ["East", "West"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Product", ContainsString: true, SharedItems: ["A", "B"], SharedItemKinds: ['s', 's']));
        if (matrix)
            cache.Fields.Add(new PivotCacheFieldModel("Quarter", ContainsString: true, SharedItems: ["Q1", "Q2"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);

        var lastSourceColumn = matrix ? "D" : "C";
        var sourceEndRow = (uint)(sourceRows.Length + 1);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse($"{lastSourceColumn}{sourceEndRow}", sheet.Id)),
            TargetRange = new GridRange(CellAddress.Parse("E2", sheet.Id), CellAddress.Parse("L12", sheet.Id)),
            ReportLayout = PivotReportLayout.Tabular,
            ShowSubtotals = false,
        };
        pivot.RowFields.Add(new PivotFieldModel(0, ItemStates: [new PivotFieldItemState(0, Expanded: false)]));
        pivot.RowFields.Add(new PivotFieldModel(1));
        if (matrix)
            pivot.ColumnFields.Add(new PivotFieldModel(2));
        pivot.DataFields.Add(new PivotDataFieldModel(matrix ? 3 : 2, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);

        return (workbook, sheet, pivot);
    }

    private static (Workbook Workbook, Sheet Sheet, PivotTableModel Pivot) CreateInnerCollapsedPivot(
        PivotReportLayout layout,
        bool matrix)
    {
        var workbook = new Workbook("PivotInnerCollapsedRows");
        var sheet = workbook.AddSheet("Data");
        var headers = matrix
            ? new[] { "Region", "Product", "Channel", "Quarter", "Amount" }
            : new[] { "Region", "Product", "Channel", "Amount" };
        for (var index = 0; index < headers.Length; index++)
            sheet.SetCell(CellAddress.Parse($"{ColumnName(index)}1", sheet.Id), new TextValue(headers[index]));

        object[][] rows = matrix
            ? [["East", "B", "Online", "Q1", 20d], ["East", "B", "Retail", "Q2", 25d], ["West", "C", "Online", "Q1", 30d]]
            : [["East", "B", "Online", 20d], ["East", "B", "Retail", 25d], ["West", "C", "Online", 30d]];
        for (var rowIndex = 0; rowIndex < rows.Length; rowIndex++)
        for (var columnIndex = 0; columnIndex < rows[rowIndex].Length; columnIndex++)
        {
            var value = rows[rowIndex][columnIndex];
            sheet.SetCell(
                CellAddress.Parse($"{ColumnName(columnIndex)}{rowIndex + 2}", sheet.Id),
                value is double number ? new NumberValue(number) : new TextValue((string)value));
        }

        var cache = new PivotCacheModel { CacheId = 1 };
        cache.Fields.Add(new PivotCacheFieldModel("Region", ContainsString: true, SharedItems: ["East", "West"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Product", ContainsString: true, SharedItems: ["B", "C"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Channel", ContainsString: true, SharedItems: ["Online", "Retail"], SharedItemKinds: ['s', 's']));
        if (matrix)
            cache.Fields.Add(new PivotCacheFieldModel("Quarter", ContainsString: true, SharedItems: ["Q1", "Q2"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);

        var amountField = matrix ? 4 : 3;
        var lastSourceColumn = matrix ? "E" : "D";
        var pivot = new PivotTableModel
        {
            Name = "InnerPivot",
            CacheId = 1,
            SourceRange = new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse($"{lastSourceColumn}4", sheet.Id)),
            TargetRange = new GridRange(CellAddress.Parse("F2", sheet.Id), CellAddress.Parse("O16", sheet.Id)),
            ReportLayout = layout,
            ShowSubtotals = false,
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1, ItemStates: [new PivotFieldItemState(0, Expanded: false)]));
        pivot.RowFields.Add(new PivotFieldModel(2));
        if (matrix)
            pivot.ColumnFields.Add(new PivotFieldModel(3));
        pivot.DataFields.Add(new PivotDataFieldModel(amountField, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);
        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        return (workbook, sheet, pivot);
    }

    private static (Workbook Workbook, Sheet Sheet, PivotTableModel Pivot) CreateColumnPivot(bool matrix)
    {
        var workbook = new Workbook("PivotCollapsedColumns");
        var sheet = workbook.AddSheet("Data");
        var headers = matrix
            ? new[] { "Product", "Region", "Quarter", "Amount" }
            : new[] { "Region", "Quarter", "Amount" };
        for (var index = 0; index < headers.Length; index++)
            sheet.SetCell(CellAddress.Parse($"{ColumnName(index)}1", sheet.Id), new TextValue(headers[index]));

        object[][] rows = matrix
            ? [["A", "East", "Q1", 10d], ["A", "East", "Q2", 15d], ["A", "West", "Q1", 20d], ["B", "East", "Q1", 4d], ["B", "West", "Q2", 5d]]
            : [["East", "Q1", 10d], ["East", "Q2", 15d], ["West", "Q1", 20d], ["West", "Q2", 25d]];
        for (var rowIndex = 0; rowIndex < rows.Length; rowIndex++)
        for (var columnIndex = 0; columnIndex < rows[rowIndex].Length; columnIndex++)
        {
            var value = rows[rowIndex][columnIndex];
            sheet.SetCell(
                CellAddress.Parse($"{ColumnName(columnIndex)}{rowIndex + 2}", sheet.Id),
                value is double number ? new NumberValue(number) : new TextValue((string)value));
        }

        var regionIndex = matrix ? 1 : 0;
        var quarterIndex = regionIndex + 1;
        var amountIndex = quarterIndex + 1;
        var cache = new PivotCacheModel { CacheId = 1 };
        if (matrix)
            cache.Fields.Add(new PivotCacheFieldModel("Product", ContainsString: true, SharedItems: ["A", "B"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Region", ContainsString: true, SharedItems: ["East", "West"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Quarter", ContainsString: true, SharedItems: ["Q1", "Q2"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);

        var lastSourceColumn = ColumnName(headers.Length - 1);
        var pivot = new PivotTableModel
        {
            Name = "ColumnExpansionPivot",
            CacheId = 1,
            SourceRange = new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse($"{lastSourceColumn}{rows.Length + 1}", sheet.Id)),
            TargetRange = new GridRange(CellAddress.Parse("E2", sheet.Id), CellAddress.Parse("N12", sheet.Id)),
            ReportLayout = PivotReportLayout.Tabular,
            ShowSubtotals = matrix,
            ShowRowGrandTotals = true,
            ShowColumnGrandTotals = false,
        };
        if (matrix)
            pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.ColumnFields.Add(new PivotFieldModel(regionIndex));
        pivot.ColumnFields.Add(new PivotFieldModel(quarterIndex));
        pivot.DataFields.Add(new PivotDataFieldModel(amountIndex, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);

        return (workbook, sheet, pivot);
    }

    private static SetPivotFieldItemExpandedCommand CollapseFirstColumnItem(
        Workbook workbook,
        Sheet sheet,
        PivotTableModel pivot)
    {
        var command = new SetPivotFieldItemExpandedCommand(
            sheet.Id,
            pivot.Name,
            sourceFieldIndex: pivot.ColumnFields[0].SourceFieldIndex,
            itemIndex: 0,
            expanded: false,
            axis: PivotFieldAxis.Column);
        command.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        return command;
    }

    private static (Workbook Workbook, Sheet Sheet, PivotTableModel Pivot) CreateGroupedRangePivot()
    {
        var workbook = new Workbook("PivotGroupedRangeCollapse");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(CellAddress.Parse("A1", sheet.Id), new TextValue("Price"));
        sheet.SetCell(CellAddress.Parse("B1", sheet.Id), new TextValue("Product"));
        sheet.SetCell(CellAddress.Parse("C1", sheet.Id), new TextValue("Amount"));
        var rows = new (double Price, string Product, double Amount)[]
        {
            (5, "A", 5), (15, "A", 15), (17, "B", 17), (25, "C", 25),
        };
        for (var index = 0; index < rows.Length; index++)
        {
            var row = (uint)(index + 2);
            sheet.SetCell(CellAddress.Parse($"A{row}", sheet.Id), new NumberValue(rows[index].Price));
            sheet.SetCell(CellAddress.Parse($"B{row}", sheet.Id), new TextValue(rows[index].Product));
            sheet.SetCell(CellAddress.Parse($"C{row}", sheet.Id), new NumberValue(rows[index].Amount));
        }

        var cache = new PivotCacheModel { CacheId = 1 };
        cache.Fields.Add(new PivotCacheFieldModel(
            "Price", ContainsNumber: true, SharedItems: ["5", "15", "17", "25"],
            SharedItemKinds: ['n', 'n', 'n', 'n'], Grouping: PivotFieldGrouping.NumberRange,
            GroupStart: 0, GroupInterval: 10));
        cache.Fields.Add(new PivotCacheFieldModel("Product", ContainsString: true, SharedItems: ["A", "B", "C"], SharedItemKinds: ['s', 's', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);

        var pivot = new PivotTableModel
        {
            Name = "GroupedRangePivot",
            CacheId = 1,
            SourceRange = new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse("C5", sheet.Id)),
            TargetRange = new GridRange(CellAddress.Parse("D2", sheet.Id), CellAddress.Parse("G10", sheet.Id)),
            ReportLayout = PivotReportLayout.Tabular,
            ShowSubtotals = false,
        };
        pivot.RowFields.Add(new PivotFieldModel(0, Grouping: PivotFieldGrouping.NumberRange, GroupStart: 0, GroupInterval: 10));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);
        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        return (workbook, sheet, pivot);
    }

    private static ScalarValue Value(Sheet sheet, string address) =>
        sheet.GetCell(CellAddress.Parse(address, sheet.Id))!.Value;

    private static Dictionary<CellAddress, ScalarValue> CapturePivotCells(Sheet sheet, PivotTableModel pivot)
    {
        var range = pivot.LastRenderedRange ?? pivot.TargetRange;
        return sheet.EnumerateCells()
            .Where(item => range.Contains(item.Address))
            .ToDictionary(item => item.Address, item => item.Cell.Value);
    }

    private static string ColumnName(int zeroBased)
    {
        var value = zeroBased + 1;
        var name = string.Empty;
        while (value > 0)
        {
            value--;
            name = (char)('A' + value % 26) + name;
            value /= 26;
        }
        return name;
    }
}
