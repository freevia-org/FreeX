using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The save merges row attributes from the loaded file by row number. After a row was inserted or
/// deleted above a custom-height row, the source row's ht and customHeight were copied onto
/// whichever row now had that number, so both the moved row and the row now in its old place were
/// saved with the custom height.
/// </summary>
public sealed class RowHeightAfterRowShiftTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static TheoryData<string, uint> Edits => new()
    {
        { "insert row 1", 3 },
        { "delete row 1", 1 },
        { "insert row 1, then Undo", 2 },
        { "insert column A", 2 },
    };

    [Theory]
    [MemberData(nameof(Edits))]
    public void OnlyTheRowThatHasTheHeight_IsSavedWithIt(string edit, uint expectedRow)
    {
        var workbook = LoadSavedTwice(hidden: false);
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        IWorkbookCommand command = edit switch
        {
            "delete row 1" => new DeleteRowsCommand(sheet.Id, 1),
            "insert column A" => new InsertColumnsCommand(sheet.Id, 1),
            _ => new InsertRowsCommand(sheet.Id, 1),
        };
        command.Apply(context).Success.Should().BeTrue();
        if (edit.EndsWith("Undo", StringComparison.Ordinal))
            command.Revert(context);

        CustomHeightRows(Save(workbook)).Should().Equal(expectedRow);
    }

    [Fact]
    public void AHiddenCustomHeightRow_KeepsItsHeightOnlyWhereItMoved()
    {
        var workbook = LoadSavedTwice(hidden: true);
        var sheet = workbook.GetSheetAt(0);
        new InsertRowsCommand(sheet.Id, 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var rows = Rows(Save(workbook));
        CustomHeightRows(rows).Should().Equal(3u);
        rows[3].Attribute("hidden")!.Value.Should().Be("1");
        rows[2].Attribute("hidden").Should().BeNull();
    }

    private static Workbook LoadSavedTwice(bool hidden)
    {
        // Column B 25 characters wide and row 2 25 px high, with cells in every row.
        var workbook = new Workbook("RowHeight");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ColumnWidths[2] = 25;
        sheet.RowHeights[2] = 25;
        if (hidden)
            sheet.HiddenRows.Add(2);
        for (uint row = 1; row <= 4; row++)
        for (uint col = 1; col <= 3; col++)
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 10 + col));

        var adapter = new XlsxFileAdapter();
        return adapter.Load(new MemoryStream(Save(adapter.Load(new MemoryStream(Save(workbook))))));
    }

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static Dictionary<uint, XElement> Rows(byte[] package)
    {
        using var archive = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(stream).Descendants(Main + "row").ToDictionary(row => uint.Parse(row.Attribute("r")!.Value));
    }

    private static uint[] CustomHeightRows(byte[] package) => CustomHeightRows(Rows(package));

    private static uint[] CustomHeightRows(Dictionary<uint, XElement> rows) =>
        rows.Where(row => row.Value.Attribute("customHeight")?.Value == "1").Select(row => row.Key).Order().ToArray();

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
