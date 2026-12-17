using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>Excel's Home > Format > Default Width sets the sheet's standard column width.</summary>
public sealed class StandardColumnWidthTests
{
    [Fact]
    public void SetDefaultColumnWidth_ChangesTheStandardWidth_AndUndoRestoresIt()
    {
        var workbook = new Workbook("Book");
        workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var sheet = workbook.Sheets.Single();
        sheet.ColumnWidths[2] = 20;
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);

        session.GetDefaultColumnWidth().Should().Be(8.43);

        var result = session.SetDefaultColumnWidth(12);

        result.Success.Should().BeTrue();
        sheet.DefaultColumnWidth.Should().Be(12);
        sheet.ColumnWidths[2].Should().Be(20, "a column with its own width keeps it, as in Excel");

        session.UndoLastEdit();
        sheet.DefaultColumnWidth.Should().Be(8.43);
    }
}
