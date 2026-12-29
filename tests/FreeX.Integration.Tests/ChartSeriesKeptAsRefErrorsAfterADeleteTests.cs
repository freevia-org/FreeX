using System.IO.Compression;
using System.Text.RegularExpressions;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>
/// Checked in Excel (each series keeps its own references): deleting row 3 inside a column chart
/// whose series run in rows (A1:E4) leaves three series, the middle one reading #REF! and the last
/// moved to row 3; deleting column C inside a scatter chart (A1:D5) keeps its second series as
/// #REF! and moves the third to C; deleting a bubble chart's sizes column keeps the series with
/// #REF! sizes. FreeX dropped the deleted series, and saved the bubble chart with no series at all.
/// </summary>
public sealed class ChartSeriesKeptAsRefErrorsAfterADeleteTests
{
    public static TheoryData<string, ChartType, bool, uint, uint, uint, uint, string[]> Cases => new()
    {
        { "rows", ChartType.Column, true, 4, 5, 3, 0, ["$B$2:$E$2", "#REF!", "$B$3:$E$3"] },
        { "scatter", ChartType.Scatter, false, 5, 4, 0, 3, ["$B$2:$B$5", "#REF!", "$C$2:$C$5"] },
        { "bubble", ChartType.Bubble, false, 5, 3, 0, 3, ["$B$2:$B$5", "#REF!"] },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void DeleteInsideTheChartData_KeepsTheDeletedSeriesAsRefErrors(
        string name, ChartType type, bool seriesInRows, uint lastRow, uint lastCol, uint deleteRow, uint deleteCol, string[] expected)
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
        IWorkbookCommand delete = deleteRow > 0
            ? new DeleteRowsCommand(sheet.Id, startRow: deleteRow, count: 1)
            : new DeleteColumnsCommand(sheet.Id, startCol: deleteCol, count: 1);
        delete.Apply(context).Success.Should().BeTrue();

        var xml = SaveChartXml(workbook);
        var series = Regex.Matches(xml, "<c:ser>.*?</c:ser>", RegexOptions.Singleline).Select(m => m.Value).ToList();
        series.Should().HaveCount(type == ChartType.Bubble ? 1 : expected.Length, "Excel keeps the deleted series as #REF!");
        var values = series.SelectMany(s => Regex.Matches(s, "<c:(?:val|yVal|bubbleSize)>.*?<c:f>'?Data'?!([^<]*)</c:f>", RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value)).ToList();
        values.Should().Equal(expected);

        delete.Revert(context);
        chart.DataRange.Should().Be(range, "undo restores the chart's own data range");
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
