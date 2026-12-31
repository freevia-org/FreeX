using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A spill whose size changed since the file was opened: one that was blocked and spills again, or
/// one that grows or shrinks after an edit. The save wrote the array formula over its new extent,
/// and then the metadata preserver put the source's ref back (ref="A1" for a blocked spill). The
/// results outside that ref were plain values, which block the spill again in Excel (#SPILL!), and
/// FreeX read them back as ordinary cells.
/// </summary>
public sealed class SpillExtentSaveTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("xlsx", 4, 4)]
    [InlineData("xlsx", 1, 1)]
    [InlineData("xlsb", 4, 4)]
    [InlineData("xlsb", 1, 1)]
    public void ASpillThatChangedSize_IsSavedOverItsNewExtent(string format, int count, int expectedRows)
    {
        // A1 =SEQUENCE(C1) spills over two cells; D1 =SEQUENCE(3) is blocked by D2.
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), Cell.FromValue(new NumberValue(2)));
        sheet.SetFormula(new CellAddress(sheet.Id, 1, 1), "SEQUENCE(C1)");
        sheet.SetFormula(new CellAddress(sheet.Id, 1, 4), "SEQUENCE(3)");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 4), Cell.FromValue(new TextValue("x")));
        Recalculate(workbook);

        var reopened = Load(format, Save(format, workbook));
        var edited = reopened.GetSheetAt(0);
        edited.SetCell(new CellAddress(edited.Id, 1, 3), Cell.FromValue(new NumberValue(count)));
        edited.ClearCell(2, 4);
        Recalculate(reopened);

        var bytes = Save(format, reopened);
        var back = Load(format, bytes).GetSheetAt(0);

        // A one-cell result has no extent to register; it is still a dynamic array (ref A1:A1).
        Extent(back, 1).Should().Be(expectedRows == 1 ? null : ((uint)expectedRows, 1u));
        Extent(back, 4).Should().Be((3u, 1u));
        for (uint row = 2; row <= 5; row++)
        {
            back.GetValue(new CellAddress(back.Id, row, 1)).Should().Be(row <= expectedRows ? new NumberValue(row) : BlankValue.Instance);
            back.GetValue(new CellAddress(back.Id, row, 4)).Should().Be(row <= 3 ? new NumberValue(row) : BlankValue.Instance);
        }

        if (format == "xlsx")
        {
            using var archive = new ZipArchive(new MemoryStream(bytes));
            var formulas = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open()).Descendants(Ns + "f").ToList();
            formulas.Select(f => (string?)f.Attribute("ref")).Should().BeEquivalentTo(
                expectedRows == 1 ? "A1:A1" : $"A1:A{expectedRows}", "D1:D3");
        }
    }

    private static (uint Rows, uint Cols)? Extent(Sheet sheet, uint column) =>
        sheet.TryGetArrayExtent(new CellAddress(sheet.Id, 1, column), out var anchor, out var rows, out var cols) &&
        anchor.Row == 1 && anchor.Col == column
            ? (rows, cols)
            : null;

    private static void Recalculate(Workbook workbook) =>
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

    private static byte[] Save(string format, Workbook workbook)
    {
        using var stream = new MemoryStream();
        if (format == "xlsx")
            new XlsxFileAdapter().Save(workbook, stream);
        else
            new XlsbFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static Workbook Load(string format, byte[] bytes) =>
        format == "xlsx" ? new XlsxFileAdapter().Load(new MemoryStream(bytes)) : new XlsbFileAdapter().Load(new MemoryStream(bytes));
}
