using System.IO.Compression;
using System.Text.RegularExpressions;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>
/// Checked in Excel: a pie chart on A1:B5 (categories in A, values in B) keeps one series after a
/// column is inserted at B, now reading C2:C5. FreeX widened the chart's data to A:C, so it saved a
/// second series and the first still read the inserted, empty column B.
/// </summary>
public sealed class ChartSeriesMoveWithAColumnInsertTests
{
    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.Column)]
    public void ColumnInsertedInsideTheChartData_MovesTheSeriesAndAddsNone(ChartType type)
    {
        var workbook = new Workbook("chart");
        var sheet = workbook.AddSheet("Data");
        string[] categories = ["Region", "East", "West", "North", "South"];
        for (var r = 0; r < categories.Length; r++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)r + 1, 1), new TextValue(categories[r]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)r + 1, 2),
                r == 0 ? new TextValue("Sales") : new NumberValue(r * 10));
        }

        var chart = new ChartModel
        {
            Name = "Chart",
            Type = type,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 2)),
        };
        sheet.Charts.Add(chart);

        new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using var zip = new ZipArchive(saved, ZipArchiveMode.Read);
        var chartXml = zip.Entries.Where(e => Regex.IsMatch(e.FullName, @"^xl/charts/chart\d+\.xml$"))
            .Select(e => { using var reader = new StreamReader(e.Open()); return reader.ReadToEnd(); })
            .Single();

        Regex.Matches(chartXml, @"<c:ser>").Count.Should().Be(1, "Excel adds no series for the inserted column");
        chartXml.Should().Contain("Data!$C$2:$C$5").And.Contain("Data!$A$2:$A$5").And.NotContain("$B$2:$B$5");
    }
}
