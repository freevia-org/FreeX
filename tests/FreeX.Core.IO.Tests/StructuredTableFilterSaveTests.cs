using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A filter applied through a table's own AutoFilter hides rows; Excel saves those rows with
/// hidden="1", and so must FreeX, or the file opens with every row showing.
/// </summary>
public sealed class StructuredTableFilterSaveTests
{
    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }

    [Fact]
    public void TableValueFilter_SavesHiddenRows()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Item"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Qty"));
        string[] items = ["Pear", "Apple", "Fig"];
        double[] qty = [3, 12, 7];
        for (uint i = 0; i < 3; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, i + 2, 1), new TextValue(items[i]));
            sheet.SetCell(new CellAddress(sheet.Id, i + 2, 2), new NumberValue(qty[i]));
        }

        var ctx = new TestCommandContext(workbook);
        var tableRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2));
        new CreateStructuredTableCommand(sheet.Id, tableRange).Apply(ctx).Success.Should().BeTrue();
        sheet.StructuredTables.Single().HasAutoFilter.Should().BeTrue();
        new FilterCommand(sheet.Id, tableRange, 1, ["12"]).Apply(ctx).Success.Should().BeTrue();

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var xml = System.Xml.Linq.XDocument.Parse(reader.ReadToEnd());
        var hiddenRows = xml.Descendants()
            .Where(e => e.Name.LocalName == "row" && (string?)e.Attribute("hidden") is "1" or "true")
            .Select(e => (string?)e.Attribute("r"))
            .ToList();

        hiddenRows.Should().BeEquivalentTo(["2", "4"]);
    }
}
