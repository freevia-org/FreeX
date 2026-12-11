using FluentAssertions;
using FreeX.App.Presentation;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests;

public sealed class FormulaBarLetParameterTests
{
    [Fact]
    public void FormatFormulaBarText_ShowsLetParametersWithoutTheirFilePrefix()
    {
        // Excel writes LET/LAMBDA parameters as "_xlpm.name" in .xlsx files; its formula bar shows
        // =LET(gross,D4*E4,gross*(1-F4)).
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 4, 7);
        var cell = Cell.FromFormula("LET(_xlpm.gross,D4*E4,_xlpm.gross*(1-F4))");

        SpreadsheetDisplayFormatter.FormatFormulaBarText(cell, address, false, sheet, workbook)
            .Should().Be("=LET(gross,D4*E4,gross*(1-F4))");
    }
}
