using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// .xlsx filters, checked against files Excel writes:
/// a font-color filter keeps its color in the dxf's fill (FreeX read it as black, and wrote it as a
/// font color, which Excel reads as the automatic font color); a table's color filter is read with its
/// color; and a row hidden by hand inside a filtered range belongs to the filter, as in Excel, where
/// clearing the filter shows it again.
/// </summary>
public sealed class XlsxFilterGapsTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    // The dxf Excel writes for a red cell-color or font-color filter.
    private const string ExcelRedDxf =
        "<dxf xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fill><patternFill patternType=\"solid\">" +
        "<fgColor rgb=\"FFFF0000\"/><bgColor rgb=\"FFFFFFFF\"/></patternFill></fill></dxf>";

    private static readonly CellColor Red = new(255, 0, 0);

    [Fact]
    public void FontColorFilter_FromExcel_IsReadWithItsColor()
    {
        var file = WithExcelDxf(Save(SheetWithColorFilter(cellColor: false)));

        var column = Load(file).Sheets[0].AutoFilter!.FilterColumns.Single();

        column.ColorFilter!.CellColor.Should().BeFalse();
        column.ColorFilter.Color.Should().Be(Red);
    }

    [Fact]
    public void FontColorFilter_IsWrittenAsExcelWritesIt()
    {
        var file = Save(SheetWithColorFilter(cellColor: false));

        var dxf = Dxfs(file).Single();
        dxf.Element(Main + "font").Should().BeNull();
        dxf.Element(Main + "fill")!.Element(Main + "patternFill")!.Element(Main + "fgColor")!.Attribute("rgb")!.Value.Should().Be("FFFF0000");
        Load(file).Sheets[0].AutoFilter!.FilterColumns.Single().ColorFilter!.Color.Should().Be(Red);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TableColorFilter_FromExcel_IsReadWithItsColor(bool cellColor)
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        Fill(sheet);
        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "T1",
            DisplayName = "T1",
            Range = GridRange.Parse("A1:A6", sheet.Id),
            HasAutoFilter = true,
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "k"));
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            ColorFilter = new WorksheetAutoFilterColorFilterModel(CellColor: cellColor, Color: Red),
        });
        sheet.StructuredTables.Add(table);
        var file = WithExcelDxf(Save(workbook));

        var colorFilter = Load(file).Sheets[0].StructuredTables.Single().FilterColumns.Single().ColorFilter!;

        colorFilter.CellColor.Should().Be(cellColor);
        colorFilter.Color.Should().Be(Red);
    }

    [Fact]
    public void RowHiddenByHandInAFilteredRange_BelongsToTheFilter()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        Fill(sheet);
        var range = GridRange.Parse("A1:A6", sheet.Id);
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        new FilterCommand(sheet.Id, range, 0, ["n0"]).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.HiddenRows.Add(4);

        var loaded = Load(Save(workbook));
        var reloaded = loaded.Sheets[0];

        reloaded.FilterHiddenRows.Order().Should().Equal(3u, 4u, 5u);
        reloaded.HiddenRows.Should().BeEmpty();
        new ToggleWorksheetAutoFilterCommand(reloaded.Id, GridRange.Parse("A1:A6", reloaded.Id))
            .Apply(new TestCommandContext(loaded)).Success.Should().BeTrue();
        Enumerable.Range(2, 5).Where(row => reloaded.IsRowEffectivelyHidden((uint)row)).Should().BeEmpty();
    }

    [Fact]
    public void RowHiddenByHandInAFilteredTable_BelongsToTheFilter()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        Fill(sheet);
        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "T1",
            DisplayName = "T1",
            Range = GridRange.Parse("A1:A6", sheet.Id),
            HasAutoFilter = true,
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "k"));
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, ["n0"]));
        sheet.StructuredTables.Add(table);
        sheet.FilterHiddenRows.UnionWith([3u, 5u]);
        sheet.HiddenRows.Add(4);

        var reloaded = Load(Save(workbook)).Sheets[0];

        reloaded.FilterHiddenRows.Order().Should().Equal(3u, 4u, 5u);
        reloaded.HiddenRows.Should().BeEmpty();
    }

    // Rows 2..6 hold n0, n1, n0, n1, n0 under the header k.
    private static void Fill(Sheet sheet)
    {
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("k"));
        for (uint row = 2; row <= 6; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue("n" + (row % 2)));
    }

    private static Workbook SheetWithColorFilter(bool cellColor)
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        Fill(sheet);
        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:A6", null);
        sheet.AutoFilter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, [])
        {
            ColorFilter = new WorksheetAutoFilterColorFilterModel(CellColor: cellColor, Color: Red),
        });
        return workbook;
    }

    // Replaces the file's dxfs with the one Excel writes for a red filter.
    private static byte[] WithExcelDxf(byte[] file)
    {
        using var stream = new MemoryStream();
        stream.Write(file);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/styles.xml")!;
            XDocument styles;
            using (var reader = entry.Open())
                styles = XDocument.Load(reader);
            styles.Root!.Element(Main + "dxfs")!.ReplaceNodes(XElement.Parse(ExcelRedDxf));
            entry.Delete();
            using var writer = archive.CreateEntry("xl/styles.xml").Open();
            styles.Save(writer);
        }

        return stream.ToArray();
    }

    private static List<XElement> Dxfs(byte[] file)
    {
        using var archive = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        using var reader = archive.GetEntry("xl/styles.xml")!.Open();
        return [.. XDocument.Load(reader).Root!.Element(Main + "dxfs")!.Elements(Main + "dxf")];
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }

    private static Workbook Load(byte[] file) => new XlsxFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }
}
