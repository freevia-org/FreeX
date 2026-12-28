using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Inserting a sheet column inside a table, as Excel does it: the new table column is named with
/// the first unused "ColumnN" counting from 1, its header cell shows that name, and a save does not
/// bake the table's painted look onto the new column's empty cells.
/// </summary>
public sealed class InsertedTableColumnExcelParityTests
{
    private static (Workbook Workbook, Sheet Sheet) Setup()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        string[] headers = ["Region", "Product", "Month", "Units"];
        for (var col = 0u; col < 4; col++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, 1, col + 1), Cell.FromValue(new TextValue(headers[col])));
            for (var row = 2u; row <= 4; row++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col + 1), Cell.FromValue(new TextValue($"{headers[col]}{row}")));
        }

        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Sales",
            DisplayName = "Sales",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 4)),
            HeaderRowCount = 1,
            StyleName = "TableStyleMedium9",
            ShowRowStripes = true,
        };
        for (var i = 0; i < headers.Length; i++)
            table.Columns.Add(new StructuredTableColumnModel(i + 1, headers[i]));
        sheet.StructuredTables.Add(table);
        StructuredTableStyleService.ApplyLoadedTableStyles(workbook);
        return (workbook, sheet);
    }

    [Fact]
    public void InsertColumnInsideTable_NamesItColumn1_WritesTheHeader_AndUndoClearsIt()
    {
        var (workbook, sheet) = Setup();
        var ctx = new TestCommandContext(workbook);
        var command = new InsertColumnsCommand(sheet.Id, beforeCol: 3, count: 1);

        command.Apply(ctx).Success.Should().BeTrue();
        var table = sheet.StructuredTables.Single();
        table.Columns.Select(c => c.Name).Should().Equal("Region", "Product", "Column1", "Month", "Units");
        sheet.GetValue(1, 3).Should().Be(new TextValue("Column1"));

        command.Revert(ctx);
        sheet.GetValue(1, 3).Should().Be(new TextValue("Month"));
        sheet.StructuredTables.Single().Columns.Select(c => c.Name).Should().Equal("Region", "Product", "Month", "Units");
    }

    [Fact]
    public void SaveScope_StripsThePaintedLook_FromTheInsertedColumnsEmptyCells()
    {
        var (workbook, sheet) = Setup();
        new InsertColumnsCommand(sheet.Id, beforeCol: 3, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        var paintedBody = sheet.GetEffectiveStyleId(2, 3);
        workbook.GetStyle(paintedBody).FillColor.Should().NotBeNull("sanity: FreeX paints the table look onto the new column");

        using (StructuredTableStyleSaveScope.StripPaintedTableStyles(workbook))
        {
            var stripped = workbook.GetStyle(sheet.GetEffectiveStyleId(2, 3));
            stripped.FillColor.Should().BeNull();
            stripped.BorderTop.Style.Should().Be(BorderStyle.None);
        }

        sheet.GetEffectiveStyleId(2, 3).Should().Be(paintedBody, "the painted look comes back after the save");
    }

    [Fact]
    public void InsertRowUnderSparklines_GivesTheNewRowASparkline_AndUndoRemovesIt()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        for (var row = 2u; row <= 4; row++)
        {
            sheet.Sparklines.Add(new SparklineModel
            {
                GroupId = 7,
                Location = new CellAddress(sheet.Id, row, 6),
                DataRange = new GridRange(new CellAddress(sheet.Id, row, 4), new CellAddress(sheet.Id, row, 5)),
            });
        }

        var ctx = new TestCommandContext(workbook);
        var command = new InsertRowsCommand(sheet.Id, beforeRow: 5, count: 1);
        command.Apply(ctx).Success.Should().BeTrue();

        var added = sheet.Sparklines.Single(s => s.Location == new CellAddress(sheet.Id, 5, 6));
        added.DataRange.Should().Be(new GridRange(new CellAddress(sheet.Id, 5, 4), new CellAddress(sheet.Id, 5, 5)));
        added.GroupId.Should().Be(7);
        sheet.Sparklines.Should().HaveCount(4);

        command.Revert(ctx);
        sheet.Sparklines.Should().HaveCount(3);
    }
}
