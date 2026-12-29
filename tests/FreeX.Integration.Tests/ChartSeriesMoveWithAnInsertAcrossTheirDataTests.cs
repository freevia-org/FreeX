using System.IO.Compression;
using System.Text.RegularExpressions;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>
/// Checked in Excel (each series keeps its own references): a row inserted at 3 inside a column
/// chart whose series run in rows (A1:E4) leaves three series, on rows 2, 4 and 5; a column
/// inserted at C inside a scatter chart (A1:C5) leaves two series, on B and D; and the same insert
/// inside a bubble chart moves its sizes from C to D. FreeX plotted the inserted, empty row or
/// column as an extra series, and kept the bubble sizes on the inserted column.
/// </summary>
public sealed class ChartSeriesMoveWithAnInsertAcrossTheirDataTests
{
    public static TheoryData<string, ChartType, bool, uint, uint, uint, uint, string[]> Cases => new()
    {
        { "rows", ChartType.Column, true, 4, 5, 3, 0, ["$B$2:$E$2", "$B$4:$E$4", "$B$5:$E$5"] },
        { "scatter", ChartType.Scatter, false, 5, 3, 0, 3, ["$B$2:$B$5", "$D$2:$D$5"] },
        { "bubble", ChartType.Bubble, false, 5, 3, 0, 3, ["$B$2:$B$5", "$D$2:$D$5"] },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void InsertInsideTheChartData_MovesTheSeriesAndAddsNone(
        string name, ChartType type, bool seriesInRows, uint lastRow, uint lastCol, uint insertRow, uint insertCol, string[] expected)
    {
        var workbook = new Workbook(name);
        var sheet = workbook.AddSheet("Data");
        for (uint r = 1; r <= 6; r++)
            for (uint c = 1; c <= 6; c++)
                sheet.SetCell(new CellAddress(sheet.Id, r, c),
                    r == 1 || c == 1 ? new TextValue($"h{r}{c}") : new NumberValue(r * 10 + c));
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, lastRow, lastCol));
        var chart = new ChartModel { Name = name, Type = type, SeriesInRows = seriesInRows, DataRange = range };
        sheet.Charts.Add(chart);

        var context = new TestCommandContext(workbook);
        IWorkbookCommand insert = insertRow > 0
            ? new InsertRowsCommand(sheet.Id, beforeRow: insertRow, count: 1)
            : new InsertColumnsCommand(sheet.Id, beforeCol: insertCol, count: 1);
        insert.Apply(context).Success.Should().BeTrue();

        var xml = SaveChartXml(workbook);
        Regex.Matches(xml, "<c:ser>").Count.Should().Be(type == ChartType.Bubble ? 1 : expected.Length, "Excel adds no series for the inserted cells");
        var references = Regex.Matches(xml, "<c:f>'?Data'?!([^<]*)</c:f>").Select(m => m.Groups[1].Value).ToList();
        references.Should().Contain(expected);

        insert.Revert(context);
        chart.DataRange.Should().Be(range, "undo restores the chart's own data range");
        chart.SeriesInRows.Should().Be(seriesInRows);
        chart.VerbatimSeriesFormulas.Should().BeNullOrEmpty();
    }

    private static string SaveChartXml(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using var zip = new ZipArchive(saved, ZipArchiveMode.Read);
        var entry = zip.Entries.Single(e => Regex.IsMatch(e.FullName, @"^xl/charts/chart\d+\.xml$"));
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }
}
