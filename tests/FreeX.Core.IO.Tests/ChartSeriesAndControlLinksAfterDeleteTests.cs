using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel (delete row 3, then column B, on a sheet with data in A1:C7): every chart keeps
/// the series whose column went, as #REF!, in its place among the others; a combo chart's line
/// stays a line; a pie whose only value column went is still saved; a scatter chart whose X column
/// went keeps its Y values; and a spinner whose linked cell went is linked to #REF! with its value
/// kept. FreeX dropped the pie (and saved the source's stale copy of the scatter beside a rewritten
/// one), wrote the combo's line series into the bar group first, and wrote the deleted spinner link
/// back as the old cell.
/// </summary>
public sealed class ChartSeriesAndControlLinksAfterDeleteTests
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    [Fact]
    public void ComboChart_KeepsTheDeletedSeriesFirst_AndItsLineSeriesALine()
    {
        var workbook = CreateDataWorkbook(out var sheet);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:C7", sheet.Id),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            ShowSecondaryAxis = true,
            SecondaryAxisSeriesIndexes = [1],
            UseComboLineForSecondarySeries = true,
            ComboLineSeriesIndexes = [1],
        });

        var charts = SaveLoadDeleteRow3AndColumnB(workbook);

        var chart = charts.Single();
        var bar = chart.Descendants(C + "barChart").Single();
        var line = chart.Descendants(C + "lineChart").Single();
        Formulas(bar).Should().Equal("Data!#REF!", "Data!$A$2:$A$6", "Data!#REF!");
        Formulas(line).Should().Equal("Data!$B$1", "Data!$A$2:$A$6", "Data!$B$2:$B$6");
        chart.Descendants(C + "ser").Select(ser => (string?)ser.Element(C + "idx")?.Attribute("val"))
            .Should().Equal("0", "1");
    }

    [Fact]
    public void PieChart_WhoseOnlyValueColumnIsDeleted_IsStillSaved_AsAReferenceErrorSeries()
    {
        var workbook = CreateDataWorkbook(out var sheet);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Pie,
            DataRange = GridRange.Parse("A1:B7", sheet.Id),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
        });

        var charts = SaveLoadDeleteRow3AndColumnB(workbook);

        var pie = charts.Single().Descendants(C + "pieChart").Single();
        Formulas(pie).Should().Equal("Data!#REF!", "Data!$A$2:$A$6", "Data!#REF!");
        // Excel keeps the series' last values; without them it opens the pie with no series.
        pie.Descendants(C + "val").Single().Descendants(C + "numCache").Single()
            .Elements(C + "pt").Select(pt => pt.Element(C + "v")!.Value)
            .Should().Equal("120", "320", "420", "520", "620");
    }

    [Fact]
    public void ScatterChart_WhoseXColumnIsDeleted_KeepsItsYValues_AndNoStaleCopy()
    {
        var workbook = CreateDataWorkbook(out var sheet);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Scatter,
            DataRange = GridRange.Parse("B1:C7", sheet.Id),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
        });

        var charts = SaveLoadDeleteRow3AndColumnB(workbook);

        var scatter = charts.Single().Descendants(C + "scatterChart").Single();
        Formulas(scatter).Should().Equal("Data!$B$1", "Data!#REF!", "Data!$B$2:$B$6");
    }

    [Fact]
    public void Spinner_WhoseLinkedCellIsDeleted_IsLinkedToReferenceError_AndKeepsItsValue()
    {
        var workbook = new Workbook("controls");
        var sheet = workbook.AddSheet("Controls");
        sheet.SetCell(new CellAddress(sheet.Id, 3, 4), new NumberValue(15));
        new AddFormControlCommand(sheet.Id, new CellAddress(sheet.Id, 5, 1), FormControlKind.Spinner)
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        var created = sheet.FormControls.Single();
        created.LinkedCell = "Controls!$D$3";
        created.Value = 15;

        var loaded = SaveAndLoad(workbook);
        var loadedSheet = loaded.GetSheetAt(0);
        var ctx = new TestCommandContext(loaded);
        new DeleteRowsCommand(loadedSheet.Id, 3).Apply(ctx).Success.Should().BeTrue();

        var spinner = loadedSheet.FormControls.Single();
        spinner.LinkedCell.Should().Be("Controls!#REF!");
        spinner.Value.Should().Be(15);

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(loaded, saved);
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
        var ctrlProp = ReadXml(archive.Entries.Single(entry => entry.FullName.StartsWith("xl/ctrlProps/", StringComparison.Ordinal)));
        ((string?)ctrlProp.Attribute("fmlaLink")).Should().Be("Controls!#REF!");
        ((string?)ctrlProp.Attribute("val")).Should().Be("15");
        using var vmlReader = new StreamReader(archive.Entries.Single(entry => entry.FullName.EndsWith(".vml", StringComparison.Ordinal)).Open());
        Regex.Match(vmlReader.ReadToEnd(), "<x:FmlaLink>([^<]*)</x:FmlaLink>").Groups[1].Value.Should().Be("Controls!#REF!");

        saved.Position = 0;
        new XlsxFileAdapter().Load(saved).GetSheetAt(0).FormControls.Single().LinkedCell.Should().Be("Controls!#REF!");
    }

    private static Workbook CreateDataWorkbook(out Sheet sheet)
    {
        var workbook = new Workbook("charts");
        sheet = workbook.AddSheet("Data");
        string[] headers = ["M", "Sales", "Margin"];
        for (uint col = 1; col <= 3; col++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), new TextValue(headers[col - 1]));
        for (uint row = 2; row <= 7; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"M{row - 1}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 100 - 80));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row * 0.05));
        }

        return workbook;
    }

    private static List<XElement> SaveLoadDeleteRow3AndColumnB(Workbook workbook)
    {
        var loaded = SaveAndLoad(workbook);
        var sheet = loaded.GetSheetAt(0);
        var ctx = new TestCommandContext(loaded);
        new DeleteRowsCommand(sheet.Id, 3).Apply(ctx).Success.Should().BeTrue();
        new DeleteColumnsCommand(sheet.Id, 2).Apply(ctx).Success.Should().BeTrue();

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(loaded, saved);
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
        return archive.Entries
            .Where(entry => Regex.IsMatch(entry.FullName, @"^xl/charts/chart\d+\.xml$"))
            .Select(ReadXml)
            .ToList();
    }

    private static Workbook SaveAndLoad(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        return new XlsxFileAdapter().Load(stream);
    }

    private static XElement ReadXml(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return XDocument.Load(stream).Root!;
    }

    private static List<string> Formulas(XElement plotChart) =>
        plotChart.Descendants(C + "f").Select(f => f.Value).ToList();

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
