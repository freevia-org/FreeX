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
/// The saver stamps a spilling formula with Excel's dynamic-array marker (cm) after ClosedXML writes
/// the package, but the snapshot the next save patches was taken before that. Once a row insert had
/// moved the formula away from the address the loaded file had marked, the second save wrote it
/// without the marker, and Excel opened =SEQUENCE(3) as a fixed legacy array.
/// </summary>
public sealed class DynamicArrayMarkerSurvivesResaveTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void SpillingFormulaMovedByAnInsert_KeepsItsMarkerOnEverySave()
    {
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        var source = new Workbook("test");
        var sourceSheet = source.AddSheet("Sheet1");
        sourceSheet.SetCell(new CellAddress(sourceSheet.Id, 10, 3), Cell.FromFormula("SEQUENCE(3)"));
        engine.RebuildFormulaDependencies(source);
        engine.RecalculateAllFormulas(source);

        var adapter = new XlsxFileAdapter();
        using var original = new MemoryStream();
        adapter.Save(source, original);
        original.Position = 0;
        var workbook = adapter.Load(original);
        var sheet = workbook.Sheets[0];
        engine.RebuildFormulaDependencies(workbook);
        engine.RecalculateAllFormulas(workbook);

        new InsertRowsCommand(sheet.Id, beforeRow: 5, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.TryGetSpillExtent(new CellAddress(sheet.Id, 11, 3), out var rows, out _).Should().BeTrue();
        rows.Should().Be(3u);

        for (var save = 1; save <= 3; save++)
        {
            var c11 = SavedCell(adapter, workbook, "C11");
            c11.Element(Main + "f")!.Attribute("ref")!.Value.Should().Be("C11:C13", $"save {save}");
            c11.Attribute("cm").Should().NotBeNull($"save {save} must keep the dynamic-array marker");
        }
    }

    private static XElement SavedCell(XlsxFileAdapter adapter, Workbook workbook, string reference)
    {
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        using var sheetStream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(sheetStream).Descendants(Main + "c")
            .Single(cell => (string?)cell.Attribute("r") == reference);
    }
}
