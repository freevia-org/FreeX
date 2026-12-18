using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class ShowFormulasViewportGeometryTests
{
    [Fact]
    public void FormulaView_UsesPerWindowGeometryForGridAndPicture()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, Cell.FromFormula("1+2"));
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        var sibling = session.CreateSiblingView(viewportHeight: 240, viewportWidth: 320);
        var width = session.Viewport.ColMetrics[0].Width;
        var range = new GridRange(address, new CellAddress(sheet.Id, 1, 2));
        var rangeWidth = session.ComputeRangeMetrics(range).Width;

        session.SetShowFormulas(true).Success.Should().BeTrue();
        session.Viewport.ColMetrics[0].Width.Should().Be(width * 2);
        sibling.Viewport.ColMetrics[0].Width.Should().Be(width);
        session.ComputeRangeMetrics(range).Width.Should().Be(rangeWidth * 2);
        sibling.ComputeRangeMetrics(range).Width.Should().Be(rangeWidth);
        session.ResolveDisplayCell(address)!.Value.DisplayText.Should().Be("=1+2");
        session.SetShowFormulas(false).Success.Should().BeTrue();
        session.Viewport.ColMetrics[0].Width.Should().Be(width);
    }
}
