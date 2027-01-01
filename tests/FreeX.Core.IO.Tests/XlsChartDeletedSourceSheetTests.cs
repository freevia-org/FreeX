using System.Buffers.Binary;
using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A chart whose data sheet was deleted in Excel: the .xls keeps its series as references into a
/// deleted sheet (#REF!$B$2:$B$4), with the values last plotted. Excel 365 shows the series with no
/// formula and those values, and writes it to an .xlsx chart as a bare #REF! with the values
/// cached. FreeX took such a reference as a range of the chart's own sheet, so the chart plotted
/// that sheet's cells.
/// </summary>
public sealed class XlsChartDeletedSourceSheetTests
{
    private static readonly string FixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "XlsCharts.xls");

    [Fact]
    public void SeriesIntoADeletedSheet_AreSavedAsRefErrorsWithTheirValues_NotAsTheChartSheetsCells()
    {
        var loaded = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(WithDataSheetDeleted())).Workbook;
        var charts = loaded.Sheets.Single(sheet => sheet.Name == "Charts");
        charts.Charts.Select(chart => chart.Name).Should().Equal("Sales", "Share", "Both");

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(loaded, saved);

        using var zip = new ZipArchive(new MemoryStream(saved.ToArray()), ZipArchiveMode.Read);
        var chartXml = zip.Entries.Where(entry => entry.FullName.StartsWith("xl/charts/chart", StringComparison.Ordinal))
            .Select(entry => new StreamReader(entry.Open()).ReadToEnd()).ToList();
        chartXml.Should().NotBeEmpty();
        chartXml.Should().AllSatisfy(xml => xml.Should().NotContain("Charts!"));
        var sales = chartXml.Single(xml => xml.Contains("Sales", StringComparison.Ordinal));
        sales.Should().Contain("<c:f>#REF!</c:f>").And.Contain("<c:v>20</c:v>");
        sales.Should().NotContain("#REF!$");
    }

    private static readonly SheetId ChartSheet = new(Guid.NewGuid());

    [Theory]
    [InlineData("#REF!$B$2:$B$4")]
    [InlineData("#REF!")]
    [InlineData("#ref!A1")]
    public void ReferenceIntoADeletedSheet_IsNotARangeOfTheChartsSheet(string formula) =>
        XlsxChartSeriesRangeReader.TryParseFormulaRange(formula, ChartSheet, new Dictionary<string, SheetId> { ["Charts"] = ChartSheet }, out _)
            .Should().BeFalse();

    // The fixture as Excel leaves it once the Data sheet (the first sheet) is deleted: every
    // EXTERNSHEET entry that pointed at it points at sheet 0xFFFF.
    private static byte[] WithDataSheetDeleted()
    {
        var bytes = File.ReadAllBytes(FixturePath);
        var patched = 0;
        for (var index = 0; index + 6 <= bytes.Length; index++)
        {
            if (bytes[index] != 0x17 || bytes[index + 1] != 0x00)
                continue;
            int length = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(index + 2));
            if (length < 8 || index + 4 + length > bytes.Length)
                continue;
            int count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(index + 4));
            if (count == 0 || length != 2 + count * 6)
                continue;
            for (var entry = 0; entry < count; entry++)
            {
                var at = index + 6 + entry * 6;
                if (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + 2)) == 0 &&
                    BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + 4)) == 0)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at + 2), 0xFFFF);
                    BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at + 4), 0xFFFF);
                    patched++;
                }
            }
        }
        patched.Should().BeGreaterThan(0, "the fixture's charts refer to Data through an EXTERNSHEET entry");
        return bytes;
    }
}
