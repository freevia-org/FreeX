using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel keeps a chart series whose value column is deleted, as a #REF! series, instead of
/// dropping it.
/// </summary>
public sealed class DeletedChartSeriesColumnTests
{
    [Fact]
    public void DeletingASeriesColumn_KeepsTheSeriesAsRefError_AndUndoRestoresIt()
    {
        var workbook = new Workbook("chart");
        var sheet = workbook.AddSheet("Sheet1");
        string[] headers = ["Item", "Qty", "Price"];
        for (uint col = 1; col <= 3; col++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), new TextValue(headers[col - 1]));
        string[] items = ["Pear", "Apple", "Fig"];
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(items[row - 2]));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 3));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row * 0.5));
        }
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:C4", sheet.Id),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
        };
        sheet.Charts.Add(chart);
        var ctx = new TestCommandContext(workbook);

        var delete = new DeleteColumnsCommand(sheet.Id, 3);
        delete.Apply(ctx).Success.Should().BeTrue();

        chart.DataRange.Should().Be(GridRange.Parse("A1:B4", sheet.Id));
        chart.SeriesColumnMappings.Should().Equal(new ChartSeriesColumnMapping(0, 2));
        chart.VerbatimSeriesFormulas.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new ChartSeriesVerbatimFormulas(1, "Sheet1!#REF!", null, "Sheet1!#REF!"),
                options => options.Excluding(formula => formula.ValCacheXml).Excluding(formula => formula.TxCacheXml));

        using (var stream = new MemoryStream())
        {
            new XlsxFileAdapter().Save(workbook, stream);
            stream.Position = 0;
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var chartEntry = archive.Entries.Single(entry => entry.FullName.StartsWith("xl/charts/chart", StringComparison.Ordinal));
            using var reader = new StreamReader(chartEntry.Open());
            var xml = reader.ReadToEnd();
            xml.Split("<c:ser>").Length.Should().Be(3, "both series are written");
            xml.Should().Contain("Sheet1!#REF!");
            xml.Should().Contain("Sheet1!$B$2:$B$4");
        }

        delete.Revert(ctx);
        chart.DataRange.Should().Be(GridRange.Parse("A1:C4", sheet.Id));
        chart.SeriesColumnMappings.Should().BeEmpty();
        chart.VerbatimSeriesFormulas.Should().BeNullOrEmpty();
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
