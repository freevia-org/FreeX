using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>
/// Checked in Excel: <c>=Double(21)</c>, where Double is a LAMBDA name, is saved as a one-cell dynamic
/// array (<c>t="array" ref="A1"</c> with the dynamic-array <c>cm</c> marker), because a LAMBDA can return
/// an array. FreeX saved it as a plain formula, which Excel reads as a pre-dynamic-array formula and
/// shows as <c>=@Double(21)</c>.
/// </summary>
public sealed class LambdaNameCallStaysDynamicTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void LambdaNameCall_IsSavedAsADynamicArrayFormula_AndOrdinaryFormulasAreNot()
    {
        var workbook = new Workbook("lambda");
        var sheet = workbook.AddSheet("Dyn");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new Cell { Value = new NumberValue(5) });
        var call = Cell.FromFormula("Double(21)");
        call.Value = new NumberValue(42);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), call);
        var plain = Cell.FromFormula("SUM(B1)+1");
        plain.Value = new NumberValue(6);
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), plain);
        var intersected = Cell.FromFormula("@Double(21)");
        intersected.Value = new NumberValue(42);
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), intersected);

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using var zip = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true);
        using var stream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var cells = XDocument.Load(stream).Descendants(Main + "c").ToDictionary(c => (string)c.Attribute("r")!);

        var callFormula = cells["A1"].Element(Main + "f")!;
        callFormula.Attribute("t")!.Value.Should().Be("array");
        callFormula.Attribute("ref")!.Value.Should().BeOneOf("A1", "A1:A1");
        cells["A1"].Attribute("cm").Should().NotBeNull("the dynamic-array marker tells Excel it is not a legacy array formula");

        cells["A2"].Element(Main + "f")!.Attribute("t").Should().BeNull();
        cells["A2"].Attribute("cm").Should().BeNull();

        // A call written with @ asks for one value, so it stays an ordinary formula.
        cells["A3"].Element(Main + "f")!.Attribute("t").Should().BeNull();
        cells["A3"].Attribute("cm").Should().BeNull();
    }
}
