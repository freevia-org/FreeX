using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel (Range.Sort over A1:B6, A holding 6..1): a sort leaves a row's own format (its s
/// and customFormat) on the row, and the cells move with their own formats; a row whose auto-fitted
/// height moves with its contents keeps the height from the file. FreeX moved the row's format with
/// the contents, and saved a moved auto-fitted row at its own fitted height (21.75 pt for a row the
/// file had at 43.5 pt).
/// </summary>
public sealed class RowFormatsThroughSortTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void ASort_LeavesARowsFormatOnTheRow_AndACellTakesItsOldRowsFormatWithIt()
    {
        var workbook = LoadExcelFile();
        var sheet = workbook.GetSheetAt(0);
        var bold = workbook.RegisterStyle(new CellStyle { Bold = true });
        sheet.RowStyles[5] = bold;
        var context = new TestCommandContext(workbook);
        var sort = new SortCommand(sheet.Id, GridRange.Parse("A1:B6", sheet.Id), 0, ascending: true);

        sort.Apply(context).Success.Should().BeTrue();

        sheet.RowStyles.Should().ContainKey(5u).WhoseValue.Should().Be(bold, "the row's format stays on row 5");
        sheet.RowStyles.Should().HaveCount(1);
        // A5 held 2, shown in its row's format; 2 is now in A2 and still looks the same.
        ((NumberValue)sheet.GetCell(new CellAddress(sheet.Id, 2, 1))!.Value).Value.Should().Be(2);
        sheet.GetEffectiveStyleId(2, 1).Should().Be(bold);
        // B5 had no cell, only its row's format: nothing moves, and B2 has no format of its own.
        sheet.GetStyleOnly(2, 2).Should().BeNull();
        sheet.GetStyleOnly(5, 2).Should().Be(bold);

        sort.Revert(context);
        sheet.RowStyles.Should().ContainKey(5u).WhoseValue.Should().Be(bold);
        sheet.GetCell(new CellAddress(sheet.Id, 5, 1))!.StyleId.Should().Be(StyleId.Default);
    }

    [Fact]
    public void APlainCellSortedIntoAFormattedRow_StaysPlain_AndOneUnderAFormattedColumnKeepsItsFormat()
    {
        // Checked in Excel: row 1 bold, column B italic, A1:B3 holding 3/c, 2/b, 1/a, sorted
        // ascending. A1 gets 1 with s="0" and shows plain; B1 gets "a" with the column's italic
        // format, not bold. Here A3 and B3 have no format of their own (B3 shows column B's).
        var workbook = new Workbook("SortFormats");
        var sheet = workbook.AddSheet("Sheet1");
        var bold = workbook.RegisterStyle(new CellStyle { Bold = true });
        var italic = workbook.RegisterStyle(new CellStyle { Italic = true });
        var boldItalic = workbook.RegisterStyle(new CellStyle { Bold = true, Italic = true });
        sheet.RowStyles[1] = bold;
        sheet.ColumnStyles[2] = italic;
        string[] letters = ["c", "b", "a"];
        for (uint row = 1; row <= 3; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(4 - row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new TextValue(letters[row - 1]));
        }

        sheet.GetCell(new CellAddress(sheet.Id, 1, 1))!.StyleId = bold;
        sheet.GetCell(new CellAddress(sheet.Id, 1, 2))!.StyleId = boldItalic;
        var bus = new CommandBus(_ => new TestCommandContext(workbook));

        bus.Execute(workbook.Id, new SortCommand(sheet.Id, GridRange.Parse("A1:B3", sheet.Id), 0, ascending: true)).Success.Should().BeTrue();
        Shown(sheet, workbook, 1, 1).Should().Be((false, false), "1 came from a plain cell");
        Shown(sheet, workbook, 1, 2).Should().Be((false, true), "a showed column B's italic format");
        Shown(sheet, workbook, 3, 1).Should().Be((true, false), "3 keeps the bold it had");
        Shown(sheet, workbook, 3, 2).Should().Be((true, true));

        using (var saved = new MemoryStream())
        {
            new XlsxFileAdapter().Save(workbook, saved);
            saved.Position = 0;
            var reopened = new XlsxFileAdapter().Load(saved);
            var reopenedSheet = reopened.GetSheetAt(0);
            Shown(reopenedSheet, reopened, 1, 1).Should().Be((false, false));
            Shown(reopenedSheet, reopened, 1, 2).Should().Be((false, true));
            Shown(reopenedSheet, reopened, 3, 1).Should().Be((true, false));
            Shown(reopenedSheet, reopened, 2, 1).Should().Be((false, false));
        }

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        sheet.GetCell(new CellAddress(sheet.Id, 3, 1))!.StyleId.Should().Be(StyleId.Default);
        sheet.GetCell(new CellAddress(sheet.Id, 3, 2))!.StyleId.Should().Be(StyleId.Default);
        Shown(sheet, workbook, 1, 1).Should().Be((true, false));
        Shown(sheet, workbook, 3, 2).Should().Be((false, true));
    }

    [Fact]
    public void APlainCellInAFormattedRowOfAnExcelFile_LoadsPlain()
    {
        // What Excel saves after that sort: row 1 bold (s customFormat), A1 with no format.
        var workbook = new Workbook("Plain");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(2));
        sheet.GetCell(new CellAddress(sheet.Id, 1, 2))!.StyleId = workbook.RegisterStyle(new CellStyle { Bold = true });
        using var source = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, source);
        using (var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument document;
            using (var stream = entry.Open())
                document = XDocument.Load(stream);
            var row = document.Descendants(Main + "row").Single();
            var boldIndex = row.Elements(Main + "c").Single(c => c.Attribute("r")!.Value == "B1").Attribute("s")!.Value;
            row.SetAttributeValue("s", boldIndex);
            row.SetAttributeValue("customFormat", "1");
            row.Elements(Main + "c").Single(c => c.Attribute("r")!.Value == "A1").Attribute("s")?.Remove();
            entry.Delete();
            using var writer = archive.CreateEntry("xl/worksheets/sheet1.xml").Open();
            document.Save(writer);
        }

        source.Position = 0;
        var loaded = new XlsxFileAdapter().Load(source);
        var loadedSheet = loaded.GetSheetAt(0);
        Shown(loadedSheet, loaded, 1, 1).Should().Be((false, false));
        Shown(loadedSheet, loaded, 1, 3).Should().Be((true, false), "an empty cell shows its row's format");
    }

    private static (bool Bold, bool Italic) Shown(Sheet sheet, Workbook workbook, uint row, uint col)
    {
        var style = workbook.GetStyle(sheet.GetEffectiveStyleId(row, col));
        return (style.Bold, style.Italic);
    }

    [Fact]
    public void AnAutoFittedRowMovedByASort_KeepsTheHeightFromTheFile()
    {
        var workbook = LoadExcelFile();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var sort = new SortCommand(sheet.Id, GridRange.Parse("A1:B6", sheet.Id), 0, ascending: true);

        sort.Apply(context).Success.Should().BeTrue();

        var rows = SavedRows(workbook);
        rows[5].Attribute("ht")!.Value.Should().Be("43.5", "row 2's contents and the height Excel fitted them to are on row 5");
        rows[5].Attribute("customHeight").Should().BeNull();

        sort.Revert(context);
        rows = SavedRows(workbook);
        rows[2].Attribute("ht")!.Value.Should().Be("43.5");
        rows[2].Attribute("customHeight").Should().BeNull();
    }

    [Fact]
    public void AnAutoFittedRowMovedByASort_AndThenGivenAnotherHeight_IsSavedAtThatHeight()
    {
        var workbook = LoadExcelFile();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        new SortCommand(sheet.Id, GridRange.Parse("A1:B6", sheet.Id), 0, ascending: true).Apply(context).Success.Should().BeTrue();

        // Its height changed after the sort, so the file's height for it no longer applies.
        sheet.RowHeights[5] = 20;

        var row = SavedRows(workbook)[5];
        row.Attribute("ht")!.Value.Should().Be("15");
        row.Attribute("customHeight")!.Value.Should().Be("1");
    }

    [Fact]
    public void AnAutoFittedRowMovedByAnInsertAndThenASort_KeepsTheHeightFromTheFile()
    {
        var workbook = LoadExcelFile();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);

        new InsertRowsCommand(sheet.Id, 1).Apply(context).Success.Should().BeTrue();
        new SortCommand(sheet.Id, GridRange.Parse("A2:B7", sheet.Id), 0, ascending: true).Apply(context).Success.Should().BeTrue();

        var rows = SavedRows(workbook);
        rows[6].Attribute("ht")!.Value.Should().Be("43.5");
        rows[6].Attribute("customHeight").Should().BeNull();
    }

    // A1:A6 hold 6..1 and B2 wrapped text, which Excel auto-fitted row 2 to 43.5 pt for.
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
            document.Descendants(Main + "row").Single(row => row.Attribute("r")!.Value == "2").SetAttributeValue("ht", "43.5");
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
