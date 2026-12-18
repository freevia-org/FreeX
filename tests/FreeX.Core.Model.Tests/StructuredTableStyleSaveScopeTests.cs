using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class StructuredTableStyleSaveScopeTests
{
    [Fact]
    public void StripPaintedTableStyles_LeavesTableCellsPlainLikeExcelAndRestoresOnDispose()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        string[] headers = ["Item", "Qty"];
        for (var c = 0u; c < 2; c++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, c + 1), new TextValue(headers[c]));
        for (var r = 2u; r <= 4; r++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, r, 1), new TextValue("x" + r));
            sheet.SetCell(new CellAddress(sheet.Id, r, 2), new NumberValue(r));
        }

        var numberStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00" });
        sheet.GetCell(3, 2)!.StyleId = numberStyle;

        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2));
        new CreateStyledStructuredTableCommand(sheet.Id, range, "TableStyleMedium2", firstRowHasHeaders: true,
                StructuredTableStyleBandingResolver.Resolve("TableStyleMedium2", workbook.Theme))
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var painted = new Dictionary<(uint, uint), StyleId>();
        for (var r = 1u; r <= 4; r++)
            for (var c = 1u; c <= 2; c++)
                painted[(r, c)] = sheet.GetCell(r, c)!.StyleId;
        workbook.GetStyle(painted[(1, 1)]).FillColor.Should().NotBeNull("FreeX paints the table look onto the cells");

        using (StructuredTableStyleSaveScope.StripPaintedTableStyles(workbook))
        {
            for (var r = 1u; r <= 4; r++)
            {
                for (var c = 1u; c <= 2; c++)
                {
                    var style = workbook.GetStyle(sheet.GetCell(r, c)!.StyleId);
                    style.FillColor.Should().BeNull();
                    style.Bold.Should().BeFalse();
                    style.BorderTop.Style.Should().Be(BorderStyle.None);
                    style.BorderBottom.Style.Should().Be(BorderStyle.None);
                }
            }

            workbook.GetStyle(sheet.GetCell(3, 2)!.StyleId).NumberFormat.Should().Be("0.00");
        }

        foreach (var ((r, c), styleId) in painted)
            sheet.GetCell(r, c)!.StyleId.Should().Be(styleId);
    }
}
