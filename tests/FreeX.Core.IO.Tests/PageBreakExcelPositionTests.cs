using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A brk id is the zero-based index of the first row (column) after a manual page break: Excel's
/// "Insert Page Break" at A6 with breaks before C and F writes rowBreaks id 5 and colBreaks ids 2
/// and 5. The model, the Breaks menu and pagination keep that first row after the break one-based,
/// but the xlsx reader and writer used the id unchanged, so every break moved one row (column) up
/// when FreeX opened an Excel file, and down when Excel opened a FreeX one. Checked in Excel.
/// </summary>
public sealed class PageBreakExcelPositionTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void AnExcelFile_LoadsItsBreaksAboveTheRowsExcelShows()
    {
        var sheet = LoadExcelFile().GetSheetAt(0);

        sheet.RowPageBreaks.Should().Equal(6u);
        sheet.ColumnPageBreaks.Should().Equal(3u, 6u);
    }

    [Fact]
    public void ABreakInsertedInFreeX_IsSavedWhereExcelPutsIt()
    {
        var workbook = new Workbook("Breaks");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        new SetPageBreaksCommand(sheet.Id, [6], [3, 6]).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var (rows, columns) = SavedBreakIds(workbook);

        rows.Should().Equal(5u);
        columns.Should().Equal(2u, 5u);
    }

    [Theory]
    [InlineData("none", new uint[] { 5 }, new uint[] { 2, 5 })]
    [InlineData("insert row 1", new uint[] { 6 }, new uint[] { 2, 5 })]
    [InlineData("delete row 1", new uint[] { 4 }, new uint[] { 2, 5 })]
    [InlineData("delete row 6", new uint[0], new uint[] { 2, 5 })]
    [InlineData("insert column C", new uint[] { 5 }, new uint[] { 3, 6 })]
    [InlineData("delete column A", new uint[] { 5 }, new uint[] { 1, 4 })]
    [InlineData("delete column C", new uint[] { 5 }, new uint[] { 4 })]
    public void AfterAnEdit_TheSavedBreaksMatchExcels(string edit, uint[] expectedRowIds, uint[] expectedColumnIds)
    {
        // Each expected list is what Excel saved after the same edit to the same file.
        var workbook = LoadExcelFile();
        var sheet = workbook.GetSheetAt(0);
        IWorkbookCommand? command = edit switch
        {
            "insert row 1" => new InsertRowsCommand(sheet.Id, 1),
            "delete row 1" => new DeleteRowsCommand(sheet.Id, 1),
            "delete row 6" => new DeleteRowsCommand(sheet.Id, 6),
            "insert column C" => new InsertColumnsCommand(sheet.Id, 3),
            "delete column A" => new DeleteColumnsCommand(sheet.Id, 1),
            "delete column C" => new DeleteColumnsCommand(sheet.Id, 3),
            _ => null,
        };
        command?.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.SetCell(new CellAddress(sheet.Id, 30, 1), new NumberValue(1));

        var (rows, columns) = SavedBreakIds(workbook);

        rows.Should().Equal(expectedRowIds);
        columns.Should().Equal(expectedColumnIds, "Excel ignores a break whose id is lower than the one before it");
    }

    private static Workbook LoadExcelFile()
    {
        var workbook = new Workbook("Breaks");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 12; row++)
        for (uint col = 1; col <= 8; col++)
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 10 + col));

        using var source = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, source);
        using (var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument document;
            using (var stream = entry.Open())
                document = XDocument.Load(stream);
            var root = document.Root!;
            var rowBreaks = XElement.Parse("""<rowBreaks xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="1" manualBreakCount="1"><brk id="5" max="16383" man="1"/></rowBreaks>""");
            var colBreaks = XElement.Parse("""<colBreaks xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="2" manualBreakCount="2"><brk id="2" max="1048575" man="1"/><brk id="5" max="1048575" man="1"/></colBreaks>""");
            var anchor = root.Element(Main + "pageMargins") ?? root.Element(Main + "pageSetup");
            if (anchor is not null)
                anchor.AddAfterSelf(rowBreaks, colBreaks);
            else
                root.Add(rowBreaks, colBreaks);
            entry.Delete();
            using var writer = archive.CreateEntry("xl/worksheets/sheet1.xml").Open();
            document.Save(writer);
        }

        source.Position = 0;
        return new XlsxFileAdapter().Load(source);
    }

    private static (uint[] Rows, uint[] Columns) SavedBreakIds(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
        using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var root = XDocument.Load(stream).Root!;
        return (Ids(root.Element(Main + "rowBreaks")), Ids(root.Element(Main + "colBreaks")));

        static uint[] Ids(XElement? breaks) =>
            breaks?.Elements(Main + "brk").Select(element => uint.Parse(element.Attribute("id")!.Value)).ToArray() ?? [];
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
