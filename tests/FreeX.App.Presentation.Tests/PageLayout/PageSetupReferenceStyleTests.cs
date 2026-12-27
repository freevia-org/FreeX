using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PageSetupReferenceStyleTests
{
    [Theory]
    [InlineData(true, "R2C3:R5C7", "R2:R3", "C2:C4")]
    [InlineData(false, "$C$2:$G$5", "$2:$3", "$B:$D")]
    public void PlanSurface_UsesSelectedReferenceStyleAndRoundTrips(
        bool useR1C1ReferenceStyle, string areaText, string rowsText, string columnsText)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var area = new GridRange(new CellAddress(sheet.Id, 2, 3), new CellAddress(sheet.Id, 5, 7));
        sheet.PrintArea = area;
        sheet.PrintTitleRows = new WorksheetRepeatRange(2, 3);
        sheet.PrintTitleColumns = new WorksheetRepeatRange(2, 4);

        var surface = PageSetupDialogPlanner.PlanSurface(sheet, useR1C1ReferenceStyle);

        surface.PrintAreaText.Should().Be(areaText);
        surface.RepeatRowsText.Should().Be(rowsText);
        surface.RepeatColumnsText.Should().Be(columnsText);
        PageLayoutInputParser.TryParseOptionalPrintArea(surface.PrintAreaText, sheet.Id, out var parsedArea).Should().BeTrue();
        parsedArea.Should().Be(area);
        PageLayoutInputParser.TryParseRepeatRows(surface.RepeatRowsText, out var rows).Should().BeTrue();
        rows.Should().Be(sheet.PrintTitleRows);
        PageLayoutInputParser.TryParseRepeatColumns(surface.RepeatColumnsText, out var columns).Should().BeTrue();
        columns.Should().Be(sheet.PrintTitleColumns);
    }
}
