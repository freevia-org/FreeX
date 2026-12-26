using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxStyledColumnWidthRoundTripTests
{
    [Theory]
    [InlineData(2.0)]
    [InlineData(8.43)]
    [InlineData(12.5)]
    public void ColumnDefaultStyleAndWidthBothSurviveFullSave(double width)
    {
        var workbook = new Workbook("Column defaults");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Sample"));
        sheet.ColumnWidths[3] = width;
        sheet.ColumnStyles[3] = workbook.RegisterStyle(new CellStyle { Bold = true });

        using var saved = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, saved);
        saved.Position = 0;
        var reopened = adapter.Load(saved);
        var loadedSheet = reopened.GetSheetAt(0);
        loadedSheet.ColumnWidths[3].Should().BeApproximately(width, 0.000001);
        loadedSheet.ColumnStyles.Should().ContainKey(3);
        reopened.GetStyle(loadedSheet.ColumnStyles[3]).Bold.Should().BeTrue();
        loadedSheet.ColumnStyles.Should().NotContainKey(4);
    }
}
