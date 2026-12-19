using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed partial class StructuredTableCommandTests
{
    // Excel's TableStyleMedium2 (and Medium 1-7) draws thin lines between rows and on the table's
    // left and right edges, in the accent at tint 0.4; it has no lines between columns. Convert to
    // Range keeps exactly those lines as cell borders.
    [Fact]
    public void ApplyStructuredTableStyleCommand_Medium2DrawsHorizontalLinesAndEdgesLikeExcel()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        for (uint col = 1; col <= 3; col++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), new TextValue("H" + col));
            for (uint row = 2; row <= 4; row++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * col));
        }

        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Table1",
            DisplayName = "Table1",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3)),
            HeaderRowCount = 1,
            ShowRowStripes = true,
            Columns =
            {
                new StructuredTableColumnModel(1, "H1"),
                new StructuredTableColumnModel(2, "H2"),
                new StructuredTableColumnModel(3, "H3"),
            },
        };
        sheet.StructuredTables.Add(table);
        var banding = StructuredTableStyleBandingResolver.Resolve("TableStyleMedium2");
        banding.HorizontalBorders.Should().BeTrue();
        var line = banding.Border!.Value;

        new ApplyStructuredTableStyleCommand(sheet.Id, table.Id, banding, "TableStyleMedium2", updateStyleName: true)
            .Apply(new TestCommandContext(wb)).Success.Should().BeTrue();

        CellStyle At(uint row, uint col) => wb.GetStyle(sheet.GetCell(new CellAddress(sheet.Id, row, col))!.StyleId);

        At(1, 1).BorderLeft.Color.Should().Be(line);
        At(1, 2).BorderTop.Color.Should().Be(line);
        At(1, 2).BorderLeft.Style.Should().Be(BorderStyle.None);
        At(3, 2).BorderTop.Color.Should().Be(line);
        At(3, 2).BorderLeft.Style.Should().Be(BorderStyle.None, "Medium2 has no lines between columns");
        At(3, 2).BorderRight.Style.Should().Be(BorderStyle.None);
        At(3, 2).BorderBottom.Style.Should().Be(BorderStyle.None);
        At(3, 3).BorderRight.Color.Should().Be(line);
        At(4, 2).BorderBottom.Color.Should().Be(line);
        At(3, 2).FillColor.Should().BeNull("the unbanded row keeps no fill, as in Excel");
        At(2, 2).FillColor.Should().Be(banding.OddRowFill);
    }
}
