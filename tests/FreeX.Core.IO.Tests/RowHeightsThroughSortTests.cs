using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel (Range.Sort over A1:B6, with A holding 6..1): a sort leaves a row height the
/// user set, a row's own attributes (thickBot, its format) and hidden rows where they are, and the
/// height Excel auto-fitted a row to goes with the row's contents (Excel fits the rows again).
/// FreeX moved every height with the contents, and saved a moved auto-fitted row as a fixed height.
/// An auto-fitted row with no cells lost its auto-fit, and an empty row its thickBot, when rows
/// were inserted above it.
/// </summary>
public sealed class RowHeightsThroughSortTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void ASort_LeavesSetHeightsAndRowAttributesInPlace_AndMovesAutoFittedHeightsWithTheContents()
    {
        var workbook = LoadExcelFile();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var sort = new SortCommand(sheet.Id, GridRange.Parse("A1:B6", sheet.Id), 0, ascending: true);

        sort.Apply(context).Success.Should().BeTrue();

        // Visible rows 1, 2, 3, 5 and 6 hold 1, 2, 4, 5, 6; hidden row 4 keeps its 3.
        Enumerable.Range(1, 6).Select(row => ((NumberValue)sheet.GetCell(new CellAddress(sheet.Id, (uint)row, 1))!.Value).Value)
            .Should().Equal(1, 2, 4, 3, 5, 6);
        var rows = SavedRows(workbook);
        rows[1].Attribute("ht")!.Value.Should().Be("30", "the height the user set stays on row 1");
        rows[1].Attribute("customHeight")!.Value.Should().Be("1");
        Height(rows, 2).Should().BeNull("row 2's contents and their fitted height moved to row 5");
        rows[5].Attribute("ht").Should().NotBeNull("row 5 now holds the wrapped text");
        rows[5].Attribute("customHeight").Should().BeNull("Excel fits the row again");
        rows[3].Attribute("thickBot")!.Value.Should().Be("1", "Excel leaves row attributes in place");
        rows[4].Attribute("hidden")!.Value.Should().Be("1");

        // The save above becomes the file's state, so Undo gives back FreeX's fitted height, still
        // auto-fitted.
        sort.Revert(context);
        rows = SavedRows(workbook);
        rows[1].Attribute("customHeight")!.Value.Should().Be("1");
        rows[2].Attribute("ht").Should().NotBeNull();
        rows[2].Attribute("customHeight").Should().BeNull();
        Height(rows, 5).Should().BeNull();
        rows[3].Attribute("thickBot")!.Value.Should().Be("1");
    }

    [Fact]
    public void AnEmptyAutoFittedRow_StaysAutoFittedAndKeepsItsAttributes_WhenRowsAreInsertedAboveIt()
    {
        var workbook = LoadExcelFile();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);

        var insert = new InsertRowsCommand(sheet.Id, 1);
        insert.Apply(context).Success.Should().BeTrue();
        var rows = SavedRows(workbook);
        rows[9].Attribute("ht")!.Value.Should().Be("30", "row 8, with no cells, was auto-fitted to 30 pt");
        rows[9].Attribute("customHeight").Should().BeNull();
        Height(rows, 8).Should().BeNull();
        rows[10].Attribute("thickBot")!.Value.Should().Be("1", "row 9, with no cells, had a thick bottom border");

        insert.Revert(context);
        rows = SavedRows(workbook);
        rows[8].Attribute("ht").Should().NotBeNull();
        rows[8].Attribute("customHeight").Should().BeNull();
        rows[9].Attribute("thickBot")!.Value.Should().Be("1");
    }

    [Fact]
    public void SettingAnAutoFittedRowsHeight_MakesItTheUsers()
    {
        var workbook = LoadExcelFile();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);

        var resize = new SetRowHeightCommand(sheet.Id, 2, 2, 40);
        resize.Apply(context).Success.Should().BeTrue();
        SavedRows(workbook)[2].Attribute("customHeight")!.Value.Should().Be("1");

        resize.Revert(context);
        var row = SavedRows(workbook)[2];
        row.Attribute("ht").Should().NotBeNull();
        row.Attribute("customHeight").Should().BeNull("Undo gives the row back its auto-fit");
    }

    private static string? Height(Dictionary<uint, XElement> rows, uint row) =>
        rows.TryGetValue(row, out var element) ? element.Attribute("ht")?.Value : null;

    // A1:A6 hold 6..1 and B2 wrapped text. Row 1 has a set height of 30 pt, Excel auto-fitted row 2
    // to 43.5 pt, row 3 has a thick bottom border and row 4 is hidden; rows 8 (auto-fitted to 30 pt)
    // and 9 (thickBot) have no cells.
    private static Workbook LoadExcelFile()
    {
        var workbook = new Workbook("SortRows");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 6; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(7 - row));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("a\nb\nc"));

        using var source = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, source);
        using (var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument document;
            using (var stream = entry.Open())
                document = XDocument.Load(stream);
            var sheetData = document.Descendants(Main + "sheetData").Single();
            var rows = sheetData.Elements(Main + "row").ToDictionary(row => row.Attribute("r")!.Value);
            rows["1"].SetAttributeValue("ht", "30");
            rows["1"].SetAttributeValue("customHeight", "1");
            rows["2"].SetAttributeValue("ht", "43.5");
            rows["3"].SetAttributeValue("thickBot", "1");
            rows["4"].SetAttributeValue("hidden", "1");
            sheetData.Add(new XElement(Main + "row", new XAttribute("r", "8"), new XAttribute("ht", "30")));
            sheetData.Add(new XElement(Main + "row", new XAttribute("r", "9"), new XAttribute("thickBot", "1")));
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
