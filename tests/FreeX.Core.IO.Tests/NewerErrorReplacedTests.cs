using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A cell that held #SPILL! or #CALC! is stored as t="e". When it later gets a number, the full
/// save copied the old t back onto the new cell, which has none: the number 3 was written as the
/// error "3". Excel then asked to repair the file, FreeX read it back as an error, and the .xlsb
/// writer turned it into #N/A. A typed constant came back empty.
/// </summary>
public sealed class NewerErrorReplacedTests
{
    public static TheoryData<string, bool> Cases => new()
    {
        { "xlsx", false },
        { "xlsx", true },
        { "xlsb", false },
        { "xlsb", true },
        { "xlsx>xlsb", false },
        { "xlsx>xlsb", true },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void ANewerErrorReplacedByAnotherValue_KeepsTheNewValue(string format, bool insertRow)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = "1/0+B1", Value = new ErrorValue("#SPILL!") });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), Cell.FromValue(new ErrorValue("#CALC!")));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), new Cell { FormulaText = "1/0+B2", Value = new ErrorValue("#CALC!") });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 5), new Cell { FormulaText = "1/0+B3", Value = new ErrorValue("#CALC!") });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 6), new Cell { FormulaText = "1+2", Value = new NumberValue(3) });

        // "xlsx>xlsb": opened from .xlsx, saved as .xlsb.
        var source = format.Split('>')[0];
        format = format.Split('>')[^1];
        var reopened = Load(source, Save(source, workbook));
        var edited = reopened.GetSheetAt(0);
        uint row = 1;
        if (insertRow)
        {
            new InsertRowsCommand(edited.Id, beforeRow: 1, count: 1).Apply(new TestCommandContext(reopened)).Success.Should().BeTrue();
            row = 2;
        }
        edited.SetCell(new CellAddress(edited.Id, row, 1), new Cell { FormulaText = "1+2", Value = new NumberValue(3) });
        edited.SetCell(new CellAddress(edited.Id, row, 3), Cell.FromValue(new NumberValue(5)));
        edited.SetCell(new CellAddress(edited.Id, row, 4), new Cell { FormulaText = "\"t\"&\"\"", Value = new TextValue("t") });
        edited.SetCell(new CellAddress(edited.Id, row, 5), new Cell { FormulaText = "TRUE()", Value = new BoolValue(true) });
        edited.SetCell(new CellAddress(edited.Id, row, 6), new Cell { FormulaText = "1/0", Value = new ErrorValue("#DIV/0!") });

        var bytes = Save(format, reopened);
        var back = Load(format, bytes).GetSheetAt(0);

        ValueAt(back, row, 1).Should().Be(new NumberValue(3));
        ValueAt(back, row, 3).Should().Be(new NumberValue(5));
        ValueAt(back, row, 4).Should().Be(new TextValue("t"));
        ValueAt(back, row, 5).Should().Be(new BoolValue(true));
        ValueAt(back, row, 6).Should().Be(new ErrorValue("#DIV/0!"));
        if (format == "xlsx")
        {
            // No number cell is marked as an error, which Excel would repair.
            using var archive = new ZipArchive(new MemoryStream(bytes));
            var cells = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open()).Descendants().Where(e => e.Name.LocalName == "c");
            cells.Where(c => (string?)c.Attribute("t") == "e")
                .Select(c => c.Elements().First(e => e.Name.LocalName == "v").Value)
                .Should().OnlyContain(v => v.StartsWith('#'));
        }
    }

    private static ScalarValue? ValueAt(Sheet sheet, uint row, uint column) =>
        sheet.GetCell(new CellAddress(sheet.Id, row, column))?.Value;

    private static byte[] Save(string format, Workbook workbook)
    {
        using var stream = new MemoryStream();
        if (format == "xlsx")
            new XlsxFileAdapter().SaveWithWarnings(workbook, stream);
        else
            new XlsbFileAdapter().SaveWithWarnings(workbook, stream);
        return stream.ToArray();
    }

    private static Workbook Load(string format, byte[] bytes) =>
        format == "xlsx" ? new XlsxFileAdapter().Load(new MemoryStream(bytes)) : new XlsbFileAdapter().Load(new MemoryStream(bytes));
}
