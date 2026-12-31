using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A Ctrl+Shift+Enter array whose anchor is entered again as an ordinary formula, with the same
/// text, was saved still as a Ctrl+Shift+Enter array: the save put the source cell's t="array" and
/// ref back on it. Entered again, the formula is a dynamic one, as in Excel.
/// </summary>
public sealed class XlsxArrayReenteredTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void AnArrayEnteredAgainAsAnOrdinaryFormula_IsNotSavedAsALegacyArray()
    {
        var loaded = Load(Save(CreateArray()));
        var sheet = loaded.Sheets[0];
        Reenter(loaded);

        var cell = Cell(Save(loaded), "D1");

        cell.Element(Ns + "f")!.Attribute("t").Should().BeNull("nothing has calculated it yet");
        cell.Element(Ns + "f")!.Attribute("ref").Should().BeNull();
    }

    [Fact]
    public void AnArrayEnteredAgainAsAnOrdinaryFormula_SpillsAsADynamicArray()
    {
        var loaded = Load(Save(CreateArray()));
        Reenter(loaded);
        Recalculate(loaded);

        var cell = Cell(Save(loaded), "D1");

        cell.Attribute("cm").Should().NotBeNull("a formula entered without Ctrl+Shift+Enter is a dynamic array");
        ((string?)cell.Element(Ns + "f")!.Attribute("t")).Should().Be("array");
        ((string?)cell.Element(Ns + "f")!.Attribute("ref")).Should().Be("D1:D2");
    }

    [Fact]
    public void AnArrayLeftAsItWas_StaysALegacyArray()
    {
        var loaded = Load(Save(CreateArray()));
        var sheet = loaded.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), new NumberValue(9));

        var cell = Cell(Save(loaded), "D1");

        cell.Attribute("cm").Should().BeNull();
        ((string?)cell.Element(Ns + "f")!.Attribute("t")).Should().Be("array");
        ((string?)cell.Element(Ns + "f")!.Attribute("ref")).Should().Be("D1:D2");
    }

    private static void Reenter(Workbook workbook)
    {
        var sheet = workbook.Sheets[0];
        var ctx = new TestCommandContext(workbook);
        new EditCellsCommand(sheet.Id, [(new CellAddress(sheet.Id, 1, 4), new Cell()), (new CellAddress(sheet.Id, 2, 4), new Cell())]).Apply(ctx).Success.Should().BeTrue();
        new EditCellsCommand(sheet.Id, [(new CellAddress(sheet.Id, 1, 4), new Cell { FormulaText = "A1:A2*2" })]).Apply(ctx).Success.Should().BeTrue();
        sheet.GetCell(1, 4)!.LegacyArrayRows.Should().Be(0);
    }

    // D1:D2 = {A1:A2*2}, entered with Ctrl+Shift+Enter.
    private static Workbook CreateArray()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(2));
        var cell = new Cell { FormulaText = "A1:A2*2" };
        cell.LegacyArrayRows = 2;
        cell.LegacyArrayCols = 1;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), cell);
        Recalculate(workbook);
        return workbook;
    }

    private static void Recalculate(Workbook workbook) =>
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

    private static XElement Cell(byte[] bytes, string reference)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes));
        return XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open())
            .Descendants(Ns + "c").Single(c => (string?)c.Attribute("r") == reference);
    }

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static Workbook Load(byte[] bytes) => new XlsxFileAdapter().Load(new MemoryStream(bytes));
}
