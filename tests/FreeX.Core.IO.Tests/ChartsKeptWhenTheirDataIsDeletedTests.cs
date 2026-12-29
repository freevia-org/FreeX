using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel with a combo chart over Data!A1:C7, a pie over A1:B7, a scatter over B:C and a
/// line over A, placed on another sheet (and a pie on a chart sheet), or on the data sheet itself:
/// deleting row 3 and column B, every data column (A:C) or every data row (2:7) keeps every chart,
/// with the series whose cells went as #REF!. FreeX dropped the pie and the combo's bar series when
/// the charts were on another sheet, and when all the data went it wrote the source file's stale
/// chart parts (or none) instead.
/// </summary>
public sealed class ChartsKeptWhenTheirDataIsDeletedTests
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    public enum Place { OtherSheet, DataSheet }

    public enum Delete { RowThreeThenColumnB, ColumnBThenRowThree, EveryDataColumn, EveryDataRow }

    [Theory]
    [InlineData(Place.OtherSheet, Delete.RowThreeThenColumnB)]
    [InlineData(Place.OtherSheet, Delete.ColumnBThenRowThree)]
    [InlineData(Place.OtherSheet, Delete.EveryDataColumn)]
    [InlineData(Place.OtherSheet, Delete.EveryDataRow)]
    [InlineData(Place.DataSheet, Delete.RowThreeThenColumnB)]
    [InlineData(Place.DataSheet, Delete.ColumnBThenRowThree)]
    [InlineData(Place.DataSheet, Delete.EveryDataColumn)]
    [InlineData(Place.DataSheet, Delete.EveryDataRow)]
    public void EveryChartIsKept_WithExcelsSeries_AndUndoAfterASaveRestoresThem(Place place, Delete delete)
    {
        var loaded = SaveAndLoad(CreateWorkbook(place));
        var data = loaded.GetSheet("Data")!;
        var ctx = new TestCommandContext(loaded);
        var original = Charts(Save(loaded));

        var commands = delete switch
        {
            Delete.RowThreeThenColumnB => new IWorkbookCommand[] { new DeleteRowsCommand(data.Id, 3), new DeleteColumnsCommand(data.Id, 2) },
            Delete.ColumnBThenRowThree => [new DeleteColumnsCommand(data.Id, 2), new DeleteRowsCommand(data.Id, 3)],
            Delete.EveryDataColumn => [new DeleteColumnsCommand(data.Id, 1, 3)],
            _ => [new DeleteRowsCommand(data.Id, 2, 6)],
        };
        foreach (var command in commands)
            command.Apply(ctx).Success.Should().BeTrue();

        var saved = Save(loaded);
        var charts = Charts(saved);
        charts.Keys.Should().BeEquivalentTo(original.Keys, "every chart is kept");
        ChartPartCount(saved).Should().Be(original.Count, "no stale chart part is written beside them");
        ReferenceErrorValuesWithoutCache(saved).Should().Be(0,
            "Excel reads a #REF! series saved without its last values as having no data, and drops it");
        foreach (var (name, expected) in Expected(delete, place))
            charts[name].Should().Be(expected, name);
        foreach (var (chart, series) in Series(saved))
        {
            // A #REF! series keeps a value per point (one per category, or per X value), so a pie
            // keeps a slice per label; and the name it showed, so the legend keeps it.
            var points = series.Elements().Where(part => part.Name.LocalName is "cat" or "val" or "xVal" or "yVal")
                .Select(part => (int?)part.Descendants(C + "ptCount").FirstOrDefault()?.Attribute("val"))
                .Distinct()
                .ToList();
            points.Should().ContainSingle($"every part of a {chart} series has the same number of points");
            if (series.Element(C + "tx")?.Descendants(C + "f").SingleOrDefault()?.Value.Contains("#REF!", StringComparison.Ordinal) == true)
                series.Element(C + "tx")!.Descendants(C + "v").Should().ContainSingle($"a {chart} series keeps its name")
                    .Which.Value.Should().BeOneOf("Sales", "Margin");
        }

        if (delete is Delete.RowThreeThenColumnB or Delete.ColumnBThenRowThree)
        {
            // The pie's slices after the delete are the sales that were left: row 3 (220) went.
            Series(saved).Where(item => item.Chart == "pie").Should().OnlyContain(item =>
                item.Series.Element(C + "val")!.Descendants(C + "v").Select(v => v.Value).SequenceEqual(new[] { "120", "320", "420", "520", "620" }));
        }

        SaveAndLoad(loaded).Sheets.SelectMany(sheet => sheet.Charts).Should().HaveCount(original.Count, "the saved file reopens with every chart");

        foreach (var command in commands.Reverse())
            command.Revert(ctx);
        Charts(Save(loaded)).Should().BeEquivalentTo(original, "undo after a save restores every series");
    }

    private static IEnumerable<(string Name, string Plot)> Expected(Delete delete, Place place)
    {
        var pie = place == Place.OtherSheet ? new[] { "Pie", "Sheet pie" } : ["Pie"];
        switch (delete)
        {
            case Delete.RowThreeThenColumnB:
            case Delete.ColumnBThenRowThree:
                yield return ("Combo", "bar[Data!#REF! Data!$A$2:$A$6 Data!#REF!] line[Data!$B$1 Data!$A$2:$A$6 Data!$B$2:$B$6]");
                foreach (var name in pie)
                    yield return (name, "pie[Data!#REF! Data!$A$2:$A$6 Data!#REF!]");
                yield return ("Scatter", "scatter[Data!$B$1 Data!#REF! Data!$B$2:$B$6]");
                break;
            case Delete.EveryDataColumn:
                yield return ("Combo", "bar[Data!#REF! Data!#REF! Data!#REF!] line[Data!#REF! Data!#REF! Data!#REF!]");
                foreach (var name in pie)
                    yield return (name, "pie[Data!#REF! Data!#REF! Data!#REF!]");
                yield return ("Scatter", "scatter[Data!#REF! Data!#REF! Data!#REF!]");
                break;
            default:
                yield return ("Combo", "bar[Data!$B$1 Data!#REF! Data!#REF!] line[Data!$C$1 Data!#REF! Data!#REF!]");
                foreach (var name in pie)
                    yield return (name, "pie[Data!$B$1 Data!#REF! Data!#REF!]");
                yield return ("Scatter", "scatter[Data!$C$1 Data!#REF! Data!#REF!]");
                break;
        }
    }

    private static Workbook CreateWorkbook(Place place)
    {
        var workbook = new Workbook("charts");
        var data = workbook.AddSheet("Data");
        string[] headers = ["M", "Sales", "Margin"];
        for (uint col = 1; col <= 3; col++)
            data.SetCell(new CellAddress(data.Id, 1, col), new TextValue(headers[col - 1]));
        for (uint row = 2; row <= 7; row++)
        {
            data.SetCell(new CellAddress(data.Id, row, 1), new TextValue($"M{row - 1}"));
            data.SetCell(new CellAddress(data.Id, row, 2), new NumberValue(row * 100 - 80));
            data.SetCell(new CellAddress(data.Id, row, 3), new NumberValue(row * 0.05));
        }

        var host = place == Place.OtherSheet ? workbook.AddSheet("Host") : data;
        host.Charts.Add(new ChartModel
        {
            Name = "Combo", Type = ChartType.Column, DataRange = GridRange.Parse("A1:C7", data.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, Left = 300, Top = 10,
            ShowSecondaryAxis = true, SecondaryAxisSeriesIndexes = [1],
            UseComboLineForSecondarySeries = true, ComboLineSeriesIndexes = [1],
        });
        host.Charts.Add(new ChartModel
        {
            Name = "Pie", Type = ChartType.Pie, DataRange = GridRange.Parse("A1:B7", data.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, Left = 300, Top = 260,
        });
        host.Charts.Add(new ChartModel
        {
            Name = "Scatter", Type = ChartType.Scatter, DataRange = GridRange.Parse("B1:C7", data.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, Left = 620, Top = 260,
        });
        if (place == Place.OtherSheet)
        {
            var chartSheet = workbook.AddSheet("PieSheet");
            chartSheet.Kind = SheetKind.Chartsheet;
            chartSheet.Charts.Add(new ChartModel
            {
                Name = "Sheet pie", Type = ChartType.Pie, DataRange = GridRange.Parse("A1:B7", data.Id),
                FirstRowIsHeader = true, FirstColIsCategories = true,
            });
        }

        return workbook;
    }

    /// <summary>Each chart's plot groups and series formulas, by its drawing name.</summary>
    private static Dictionary<string, string> Charts(byte[] file)
    {
        using var archive = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        var result = new Dictionary<string, string>();
        foreach (var drawing in archive.Entries.Where(entry => Regex.IsMatch(entry.FullName, @"^xl/drawings/drawing\d+\.xml$")))
        {
            var relsEntry = archive.GetEntry(drawing.FullName.Replace("drawings/", "drawings/_rels/") + ".rels");
            if (relsEntry is null)
                continue;
            var rels = ReadXml(relsEntry).Elements().ToDictionary(rel => (string)rel.Attribute("Id")!, rel => (string)rel.Attribute("Target")!);
            foreach (var frame in ReadXml(drawing).Descendants().Where(element => element.Name.LocalName == "graphicFrame"))
            {
                var name = (string)frame.Descendants().First(element => element.Name.LocalName == "cNvPr").Attribute("name")!;
                var chartRef = frame.Descendants(C + "chart").Single();
                var rid = (string)chartRef.Attributes().First(attribute => attribute.Name.LocalName == "id");
                var chart = ReadXml(archive.GetEntry("xl/charts/" + rels[rid].Split('/').Last())!);
                result[name] = string.Join(" ", chart.Descendants(C + "plotArea").Elements()
                    .Where(element => element.Name.LocalName.EndsWith("Chart", StringComparison.Ordinal))
                    .Select(plot => plot.Name.LocalName.Replace("Chart", "", StringComparison.Ordinal) +
                        "[" + string.Join(" ", plot.Descendants(C + "f").Select(f => f.Value)) + "]"));
            }
        }

        return result;
    }

    /// <summary>Each series of every chart part, with its plot type.</summary>
    private static List<(string Chart, XElement Series)> Series(byte[] file)
    {
        using var archive = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        return archive.Entries
            .Where(entry => Regex.IsMatch(entry.FullName, @"^xl/charts/chart\d+\.xml$"))
            .SelectMany(entry => ReadXml(entry).Descendants(C + "ser")
                .Select(series => (series.Parent!.Name.LocalName.Replace("Chart", "", StringComparison.Ordinal), series)))
            .ToList();
    }

    private static int ReferenceErrorValuesWithoutCache(byte[] file)
    {
        using var archive = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        return archive.Entries
            .Where(entry => Regex.IsMatch(entry.FullName, @"^xl/charts/chart\d+\.xml$"))
            .SelectMany(entry => ReadXml(entry).Descendants(C + "numRef"))
            .Count(numRef => ((string?)numRef.Element(C + "f"))?.Contains("#REF!", StringComparison.Ordinal) == true &&
                numRef.Element(C + "numCache") is null);
    }

    private static int ChartPartCount(byte[] file)
    {
        using var archive = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        return archive.Entries.Count(entry => Regex.IsMatch(entry.FullName, @"^xl/charts/chart\d+\.xml$"));
    }

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static Workbook SaveAndLoad(Workbook workbook) =>
        new XlsxFileAdapter().Load(new MemoryStream(Save(workbook)));

    private static XElement ReadXml(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return XDocument.Load(stream).Root!;
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
