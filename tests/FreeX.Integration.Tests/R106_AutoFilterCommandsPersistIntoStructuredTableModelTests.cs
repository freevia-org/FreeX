using System.IO;
using System.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>
/// R106-commands-autofilter-table-sync-1: TopBottomFilterCommand and FilterConditionCommand (Top 10
/// and Custom Filter criteria) used to mutate ONLY session-only state (sheet.FilterHiddenRows /
/// sheet.ColumnFilterOwnedRows) and, for a plain worksheet-level AutoFilter range,
/// sheet.AutoFilter.FilterColumns via WorksheetAutoFilterColumnSync (see R33) -- but
/// WorksheetAutoFilterColumnSync is a no-op whenever <c>_range</c> is a structured table's own
/// Range, since a table carries its own &lt;autoFilter&gt; inside the table part rather than a
/// worksheet-level one. Applying either criterion kind from a Table's own header dropdown hid/showed
/// rows correctly in the live session, but the table's StructuredTableFilterColumnModel list was
/// never updated, so the criterion was silently dropped from the table's &lt;autoFilter&gt; XML the
/// moment the workbook was saved and reopened -- mirrors the value-list case (finding H18) that
/// FilterCommand.ApplyToStructuredTableIfMatched already covers, tested in R33's
/// FilterCommand_ValueFilter_StructuredTableRange_StillOnlyWritesTableFilterColumns.
///
/// AverageFilterCommand now stores table-level above/below-average criteria as typed dynamic filters;
/// the Core.IO load sanitizer strips them only from the transient ClosedXML copy while the FreeX
/// table metadata reader preserves the original filter for save and reapply.
/// </summary>
public sealed class R106_AutoFilterCommandsPersistIntoStructuredTableModelTests
{
    private static (Workbook Workbook, Sheet Sheet, TestCommandContext Ctx, GridRange Range) SetUpNumericTable()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);

        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Score"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(100));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(90));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new NumberValue(50));

        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 1));
        var table = new StructuredTableModel
        {
            Id = 7,
            Name = "T1",
            DisplayName = "T1",
            Range = range,
            HasAutoFilter = true,
            Columns = { new StructuredTableColumnModel(1, "Score") }
        };
        sheet.StructuredTables.Add(table);

        return (wb, sheet, ctx, range);
    }

    [Fact]
    public void TopBottomFilterCommand_StructuredTableRange_PersistsAcrossSaveReload()
    {
        var (wb, sheet, ctx, range) = SetUpNumericTable();

        var topBottom = new TopBottomFilterCommand(sheet.Id, range, filterColOffset: 0, count: 2, top: true);
        topBottom.Apply(ctx).Success.Should().BeTrue();

        // Bug: previously sheet.StructuredTables[0].FilterColumns stayed empty even though the Top-N
        // criterion was visibly applied (rows hidden) -- nothing ever wrote it into the table model,
        // and no worksheet-level sheet.AutoFilter should be spuriously created either (mirrors H18).
        sheet.AutoFilter.Should().BeNull();
        sheet.StructuredTables[0].FilterColumns.Should().ContainSingle();
        var column = sheet.StructuredTables[0].FilterColumns[0];
        column.ColumnId.Should().Be(0);
        column.NativeFilterXmls.Should().ContainSingle(xml => xml.Contains("top10"));

        var adapter = new XlsxFileAdapter();
        using var ms = new MemoryStream();
        adapter.Save(wb, ms);
        ms.Position = 0;
        var reloaded = adapter.Load(ms);
        var reloadedTable = reloaded.Sheets[0].StructuredTables.Single();
        reloadedTable.FilterColumns.Should().ContainSingle();
        reloadedTable.FilterColumns[0].NativeFilterXmls.Should().ContainSingle(xml => xml.Contains("top10"));

        // Undo must restore the table's FilterColumns exactly as it was (empty).
        topBottom.Revert(ctx);
        sheet.StructuredTables[0].FilterColumns.Should().BeEmpty();

        // Clearing (count: 0) must remove the filterColumn from the table model too.
        topBottom.Apply(ctx).Success.Should().BeTrue();
        var clear = new TopBottomFilterCommand(sheet.Id, range, filterColOffset: 0, count: 0, top: true);
        clear.Apply(ctx).Success.Should().BeTrue();
        sheet.StructuredTables[0].FilterColumns.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, "aboveAverage")]
    [InlineData(false, "belowAverage")]
    public void AverageFilterCommand_StructuredTableRange_PersistsAcrossSaveReload(bool above, string expectedType)
    {
        var (wb, sheet, ctx, range) = SetUpNumericTable();

        var command = new AverageFilterCommand(sheet.Id, range, filterColOffset: 0, above);
        command.Apply(ctx).Success.Should().BeTrue();

        sheet.AutoFilter.Should().BeNull();
        sheet.StructuredTables[0].FilterColumns.Should().ContainSingle();
        sheet.StructuredTables[0].FilterColumns[0].DynamicFilter!.Type.Should().Be(expectedType);
        sheet.FilterHiddenRows.Should().BeEquivalentTo(above ? new uint[] { 4 } : new uint[] { 2, 3 });

        var adapter = new XlsxFileAdapter();
        using var ms = new MemoryStream();
        adapter.Save(wb, ms);
        ms.Position = 0;
        var reloaded = adapter.Load(ms);
        var reloadedSheet = reloaded.Sheets[0];
        var reloadedTable = reloaded.Sheets[0].StructuredTables.Single();
        reloadedTable.FilterColumns.Should().ContainSingle();
        reloadedTable.FilterColumns[0].DynamicFilter!.Type.Should().Be(expectedType);
        reloadedSheet.FilterHiddenRows.Should().BeEquivalentTo(above ? new uint[] { 4 } : new uint[] { 2, 3 });
        new ApplyStructuredTableFiltersCommand(reloadedSheet.Id, reloadedTable.Id)
            .Apply(new TestCommandContext(reloaded))
            .Success.Should().BeTrue();
        reloadedSheet.FilterHiddenRows.Should().BeEquivalentTo(above ? new uint[] { 4 } : new uint[] { 2, 3 });

        command.Revert(ctx);
        sheet.StructuredTables[0].FilterColumns.Should().BeEmpty();
    }

    [Fact]
    public void FilterConditionCommand_StructuredTableRange_PersistsAcrossSaveReload()
    {
        var (wb, sheet, ctx, range) = SetUpNumericTable();

        var criterion = new NumberGreaterThanFilterCriterion(60);
        var condition = new FilterConditionCommand(sheet.Id, range, filterColOffset: 0, criterion);
        condition.Apply(ctx).Success.Should().BeTrue();

        sheet.AutoFilter.Should().BeNull();
        sheet.StructuredTables[0].FilterColumns.Should().ContainSingle();
        var column = sheet.StructuredTables[0].FilterColumns[0];
        column.CustomFilters.Should().ContainSingle();
        column.CustomFilters[0].Operator.Should().Be("greaterThan");
        column.CustomFilters[0].Value.Should().Be("60");

        var adapter = new XlsxFileAdapter();
        using var ms = new MemoryStream();
        adapter.Save(wb, ms);
        ms.Position = 0;
        var reloaded = adapter.Load(ms);
        var reloadedTable = reloaded.Sheets[0].StructuredTables.Single();
        reloadedTable.FilterColumns.Should().ContainSingle();
        reloadedTable.FilterColumns[0].CustomFilters.Should().ContainSingle();
        reloadedTable.FilterColumns[0].CustomFilters[0].Operator.Should().Be("greaterThan");
        reloadedTable.FilterColumns[0].CustomFilters[0].Value.Should().Be("60");

        condition.Revert(ctx);
        sheet.StructuredTables[0].FilterColumns.Should().BeEmpty();
    }

    [Fact]
    public void DynamicDateFilterCommand_StructuredTableRange_PersistsAndReappliesAsRelativePreset()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var today = DateOnly.FromDateTime(DateTime.Today);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), DateTimeValue.FromDateTime(today.AddDays(-1).ToDateTime(TimeOnly.MinValue)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), DateTimeValue.FromDateTime(today.ToDateTime(TimeOnly.MinValue)));
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1));
        sheet.StructuredTables.Add(new StructuredTableModel
        {
            Id = 9,
            Name = "DateTable",
            DisplayName = "DateTable",
            Range = range,
            HasAutoFilter = true,
            Columns = { new StructuredTableColumnModel(1, "Date") }
        });

        var command = new FilterConditionCommand(sheet.Id, range, 0, new DynamicDateFilterCriterion("today"));
        command.Apply(context).Success.Should().BeTrue();

        sheet.FilterHiddenRows.Should().Contain(2u).And.NotContain(3u);
        sheet.AutoFilter.Should().BeNull();
        sheet.StructuredTables[0].FilterColumns.Should().ContainSingle();
        sheet.StructuredTables[0].FilterColumns[0].DynamicFilter!.Type.Should().Be("today");
        sheet.StructuredTables[0].FilterColumns[0].CustomFilters.Should().BeEmpty();

        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var reloaded = adapter.Load(stream);
        var reloadedSheet = reloaded.Sheets[0];
        var reloadedTable = reloadedSheet.StructuredTables.Single();
        reloadedTable.FilterColumns.Should().ContainSingle();
        reloadedTable.FilterColumns[0].DynamicFilter!.Type.Should().Be("today");
        reloadedTable.FilterColumns[0].CustomFilters.Should().BeEmpty();

        new ApplyStructuredTableFiltersCommand(reloadedSheet.Id, reloadedTable.Id)
            .Apply(new TestCommandContext(reloaded))
            .Success.Should().BeTrue();
        reloadedSheet.FilterHiddenRows.Should().Contain(2u).And.NotContain(3u);

        command.Revert(context);
        sheet.StructuredTables[0].FilterColumns.Should().BeEmpty();
        sheet.FilterHiddenRows.Should().BeEmpty();
    }

    /// <summary>
    /// No-regression sibling: the SAME three commands applied against a plain worksheet-level
    /// AutoFilter range (no structured table at all) must keep behaving exactly as R33 already
    /// covers -- sheet.StructuredTables stays empty and nothing throws when there is no table to
    /// match against.
    /// </summary>
    [Fact]
    public void TopBottomAndAverageAndCondition_WorksheetAutoFilterRange_NoStructuredTableTouched()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);

        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Score"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(100));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(50));

        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1));
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);

        var topBottom = new TopBottomFilterCommand(sheet.Id, range, filterColOffset: 0, count: 1, top: true);
        topBottom.Apply(ctx).Success.Should().BeTrue();
        sheet.StructuredTables.Should().BeEmpty();
        sheet.AutoFilter!.FilterColumns.Should().ContainSingle();
        topBottom.Revert(ctx);

        var above = new AverageFilterCommand(sheet.Id, range, filterColOffset: 0, above: true);
        above.Apply(ctx).Success.Should().BeTrue();
        sheet.StructuredTables.Should().BeEmpty();
        above.Revert(ctx);

        var condition = new FilterConditionCommand(sheet.Id, range, filterColOffset: 0, new NumberGreaterThanFilterCriterion(10));
        condition.Apply(ctx).Success.Should().BeTrue();
        sheet.StructuredTables.Should().BeEmpty();
        condition.Revert(ctx);
    }
}
