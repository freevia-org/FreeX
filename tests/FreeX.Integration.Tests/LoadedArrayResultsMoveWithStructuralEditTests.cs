using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.IO;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Integration.Tests;

/// <summary>
/// A workbook opened from a file holds an array formula's results below its anchor as cached cells
/// owned by that anchor until it recalculates. Inserting or deleting rows or columns moves cells by
/// clearing and re-setting them, which used to drop that ownership: a dynamic array (=SEQUENCE(3))
/// then found its own old results in the way and showed #SPILL!, and Excel showed the saved file the
/// same way. Excel moves the results with their formula.
/// </summary>
public sealed class LoadedArrayResultsMoveWithStructuralEditTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static (Workbook Workbook, Sheet Sheet, RecalcEngine Engine) LoadWorkbookWithArrays()
    {
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        var source = new Workbook("test");
        var sheet = source.AddSheet("Sheet1");
        for (uint r = 1; r <= 3; r++)
            sheet.SetCell(new CellAddress(sheet.Id, r, 1), new NumberValue(r));

        // B10:B12 is a legacy CSE array {=A1:A3*2}; C10 spills =SEQUENCE(3) into C10:C12.
        var cse = Cell.FromFormula("A1:A3*2");
        cse.LegacyArrayRows = 3;
        cse.LegacyArrayCols = 1;
        sheet.SetCell(new CellAddress(sheet.Id, 10, 2), cse);
        sheet.SetCell(new CellAddress(sheet.Id, 10, 3), Cell.FromFormula("SEQUENCE(3)"));
        engine.RebuildFormulaDependencies(source);
        engine.RecalculateAllFormulas(source);

        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(source, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        engine.RebuildFormulaDependencies(loaded);
        return (loaded, loaded.Sheets[0], engine);
    }

    private static void ShouldHoldTheArraysAt(Sheet sheet, uint row, uint cseCol, uint dynamicCol)
    {
        for (uint i = 0; i < 3; i++)
        {
            sheet.GetValue(row + i, cseCol).Should().Be(new NumberValue((i + 1) * 2), $"row {row + i} of the CSE array");
            sheet.GetValue(row + i, dynamicCol).Should().Be(new NumberValue(i + 1), $"row {row + i} of the dynamic array");
        }

        sheet.TryGetArrayExtent(new CellAddress(sheet.Id, row + 2, cseCol), out var cseAnchor, out var cseRows, out _)
            .Should().BeTrue();
        cseAnchor.Should().Be(new CellAddress(sheet.Id, row, cseCol));
        cseRows.Should().Be(3u);
        sheet.TryGetSpillExtent(new CellAddress(sheet.Id, row, dynamicCol), out var spillRows, out _).Should().BeTrue();
        spillRows.Should().Be(3u);
    }

    private static XElement SavedCell(Workbook workbook, string reference)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        using var sheetStream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(sheetStream).Descendants(Main + "c")
            .Single(cell => (string?)cell.Attribute("r") == reference);
    }

    [Fact]
    public void InsertRowAboveLoadedArrays_MovesTheirResultsWithThem()
    {
        var (workbook, sheet, engine) = LoadWorkbookWithArrays();

        new InsertRowsCommand(sheet.Id, beforeRow: 5, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        engine.RebuildFormulaDependencies(workbook);
        engine.RecalculateAllFormulas(workbook);

        ShouldHoldTheArraysAt(sheet, 11, 2, 3);
        SavedCell(workbook, "B11").Element(Main + "f")!.Attribute("ref")!.Value.Should().Be("B11:B13");
        SavedCell(workbook, "C11").Element(Main + "f")!.Attribute("ref")!.Value.Should().Be("C11:C13");
    }

    [Fact]
    public void InsertColumnBeforeLoadedArrays_MovesTheirResultsWithThem()
    {
        var (workbook, sheet, engine) = LoadWorkbookWithArrays();

        new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        engine.RebuildFormulaDependencies(workbook);
        engine.RecalculateAllFormulas(workbook);

        ShouldHoldTheArraysAt(sheet, 10, 3, 4);
    }

    [Fact]
    public void DeleteRowAboveLoadedArrays_MovesTheirResultsWithThem()
    {
        var (workbook, sheet, engine) = LoadWorkbookWithArrays();

        new DeleteRowsCommand(sheet.Id, startRow: 5, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        engine.RebuildFormulaDependencies(workbook);
        engine.RecalculateAllFormulas(workbook);

        ShouldHoldTheArraysAt(sheet, 9, 2, 3);
    }

    [Fact]
    public void UndoOfTheInsert_PutsTheResultsBackWithTheirFormula()
    {
        var (workbook, sheet, engine) = LoadWorkbookWithArrays();
        var ctx = new TestCommandContext(workbook);
        var insert = new InsertRowsCommand(sheet.Id, beforeRow: 5, count: 1);

        insert.Apply(ctx).Success.Should().BeTrue();
        insert.Revert(ctx);
        engine.RebuildFormulaDependencies(workbook);
        engine.RecalculateAllFormulas(workbook);

        ShouldHoldTheArraysAt(sheet, 10, 2, 3);
    }
}
