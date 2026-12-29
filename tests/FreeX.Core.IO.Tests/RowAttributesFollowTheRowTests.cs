using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The save copies row attributes FreeX does not model (Excel's auto-fit height, thickBot, ph)
/// from the loaded file. It matched rows by number, so after an insert or delete above them the
/// attributes stayed on the old row number: an auto-fitted row (ht without customHeight) was saved
/// as a fixed height at FreeX's rounded value, and thickBot and ph landed on a different row.
/// </summary>
public sealed class RowAttributesFollowTheRowTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("none", 3u, 2u)]
    [InlineData("cell edit", 3u, 2u)]
    [InlineData("insert row 1", 4u, 3u)]
    [InlineData("insert 2 rows at 1", 5u, 4u)]
    [InlineData("delete row 1", 2u, 1u)]
    [InlineData("insert row 1, then Undo", 3u, 2u)]
    [InlineData("insert column A", 3u, 2u)]
    public void ExcelsRowAttributes_StayWithTheirRow(string edit, uint autoFitRow, uint thickBottomRow)
    {
        var workbook = LoadExcelFile();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        IWorkbookCommand? command = edit switch
        {
            "insert row 1" or "insert row 1, then Undo" => new InsertRowsCommand(sheet.Id, 1),
            "insert 2 rows at 1" => new InsertRowsCommand(sheet.Id, 1, 2),
            "delete row 1" => new DeleteRowsCommand(sheet.Id, 1),
            "insert column A" => new InsertColumnsCommand(sheet.Id, 1),
            _ => null,
        };
        command?.Apply(context).Success.Should().BeTrue();
        if (edit.EndsWith("Undo", StringComparison.Ordinal))
            command!.Revert(context);
        if (edit == "cell edit")
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(99));

        var rows = SavedRows(workbook);

        foreach (var (number, row) in rows)
        {
            if (number == autoFitRow)
            {
                row.Attribute("ht")!.Value.Should().Be("30", "Excel auto-fitted this row");
                row.Attribute("customHeight").Should().BeNull();
            }
            else
            {
                row.Attribute("ht").Should().BeNull($"row {number} has the default height");
            }

            if (number == thickBottomRow)
            {
                row.Attribute("thickBot")!.Value.Should().Be("1");
                row.Attribute("ph")!.Value.Should().Be("1");
            }
            else
            {
                row.Attribute("thickBot").Should().BeNull($"row {number} has no thick bottom border");
                row.Attribute("ph").Should().BeNull($"row {number} shows no phonetic text");
            }
        }

        rows.Keys.Should().Contain([autoFitRow, thickBottomRow]);
    }

    // Rows 1-4 with cells in A:C; Excel auto-fitted row 3 to 30 pt and marked row 2 thickBot and ph.
    private static Workbook LoadExcelFile()
    {
        var workbook = new Workbook("RowAttributes");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 4; row++)
        for (uint col = 1; col <= 3; col++)
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 10 + col));

        using var source = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, source);
        using (var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument document;
            using (var stream = entry.Open())
                document = XDocument.Load(stream);
            var rows = document.Descendants(Main + "row").ToDictionary(row => row.Attribute("r")!.Value);
            rows["3"].SetAttributeValue("ht", "30");
            rows["2"].SetAttributeValue("thickBot", "1");
            rows["2"].SetAttributeValue("ph", "1");
            entry.Delete();
            using var writer = archive.CreateEntry("xl/worksheets/sheet1.xml").Open();
            document.Save(writer);
        }

        source.Position = 0;
        return new XlsxFileAdapter().Load(source);
    }

    private static Dictionary<uint, XElement> SavedRows(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
        using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(stream).Descendants(Main + "row").ToDictionary(row => uint.Parse(row.Attribute("r")!.Value));
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
