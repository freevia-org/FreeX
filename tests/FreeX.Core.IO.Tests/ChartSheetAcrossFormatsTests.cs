using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

// Checked in Excel 365: a chart sheet stays a chart sheet when Excel saves the workbook as .xls,
// .xlsx or .xlsb. FreeX kept one only in the format it was read from: a chart sheet read from .xls
// was saved to .xlsx and .xlsb as a worksheet holding the chart, one read from .xlsx was saved to
// .xls as such a worksheet, and a copy of a chart sheet was saved to .xls as an empty worksheet.
public class ChartSheetAcrossFormatsTests
{
    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId id) => Workbook.GetSheet(id)!;
    }

    private static Workbook ChartSheetWorkbook()
    {
        var workbook = new Workbook("T");
        var data = workbook.AddSheet("Data");
        data.SetCell(new CellAddress(data.Id, 1, 1), new TextValue("Cat"));
        data.SetCell(new CellAddress(data.Id, 1, 2), new TextValue("Val"));
        for (uint row = 2; row <= 5; row++)
        {
            data.SetCell(new CellAddress(data.Id, row, 1), new TextValue($"c{row}"));
            data.SetCell(new CellAddress(data.Id, row, 2), new NumberValue(row * 3));
        }

        var chartSheet = workbook.AddSheet("MyChart");
        chartSheet.Kind = SheetKind.Chartsheet;
        chartSheet.Charts.Add(new ChartModel
        {
            Name = "Chart 1", Type = ChartType.Column, DataRange = GridRange.Parse("A1:B5", data.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            DrawingAnchorKind = ChartDrawingAnchorKind.Absolute, Width = 900, Height = 650,
        });
        return workbook;
    }

    private static byte[] Save(Workbook workbook, IWarningCollectingFileAdapter adapter, out IReadOnlyList<string> warnings)
    {
        using var stream = new MemoryStream();
        warnings = adapter.SaveWithWarnings(workbook, stream).Warnings;
        return stream.ToArray();
    }

    private static void ShouldBeChartSheets(Workbook workbook, params string[] names)
    {
        foreach (var name in names)
        {
            var sheet = workbook.GetSheet(name);
            sheet.Should().NotBeNull(name);
            sheet!.IsChartsheet.Should().BeTrue(name);
            sheet.Charts.Should().ContainSingle(name);
        }
    }

    [Fact]
    public void ChartSheet_IsWrittenAsChartSheetToXlsx()
    {
        var bytes = Save(ChartSheetWorkbook(), new XlsxFileAdapter(), out var warnings);

        warnings.Should().BeEmpty();
        using (var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            archive.GetEntry("xl/chartsheets/sheet1.xml").Should().NotBeNull();
            archive.Entries.Count(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal)).Should().Be(1);
            using var rels = new StreamReader(archive.GetEntry("xl/_rels/workbook.xml.rels")!.Open());
            rels.ReadToEnd().Should().Contain("relationships/chartsheet");
        }

        ShouldBeChartSheets(new XlsxFileAdapter().Load(new MemoryStream(bytes)), "MyChart");
    }

    [Fact]
    public void ChartSheet_IsWrittenAsChartSheetToXlsAndXlsb()
    {
        var xls = Save(ChartSheetWorkbook(), new LegacyXlsFileAdapter(), out var xlsWarnings);
        xlsWarnings.Should().BeEmpty();
        using (var hssf = new NPOI.HSSF.UserModel.HSSFWorkbook(new MemoryStream(xls)))
            LegacyXlsFileAdapter.IsHssfChartSheet(hssf.GetSheet("MyChart")).Should().BeTrue();
        var fromXls = new LegacyXlsFileAdapter().Load(new MemoryStream(xls));
        ShouldBeChartSheets(fromXls, "MyChart");
        fromXls.GetSheet("Data")!.GetCell(new CellAddress(fromXls.GetSheet("Data")!.Id, 5, 2))!.Value.Should().Be(new NumberValue(15));

        // Read from .xls, it is a chart sheet in .xlsx and .xlsb too.
        var xlsx = Save(fromXls, new XlsxFileAdapter(), out _);
        ShouldBeChartSheets(new XlsxFileAdapter().Load(new MemoryStream(xlsx)), "MyChart");
        var xlsb = Save(fromXls, new XlsbFileAdapter(), out _);
        ShouldBeChartSheets(new XlsbFileAdapter().Load(new MemoryStream(xlsb)), "MyChart");
    }

    [Fact]
    public void CopiedChartSheet_IsWrittenWithItsChartToXls()
    {
        var xls = Save(ChartSheetWorkbook(), new LegacyXlsFileAdapter(), out _);
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(xls));
        var chartSheet = workbook.GetSheet("MyChart")!;
        new DuplicateSheetsCommand([chartSheet.Id], workbook.Sheets.Count).Apply(new Context(workbook)).Success.Should().BeTrue();

        var copy = Save(workbook, adapter, out var warnings);

        warnings.Should().BeEmpty();
        ShouldBeChartSheets(new LegacyXlsFileAdapter().Load(new MemoryStream(copy)), "MyChart", "MyChart (2)");
    }
}
