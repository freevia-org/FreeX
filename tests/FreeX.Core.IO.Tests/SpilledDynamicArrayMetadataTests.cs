using System.IO;
using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel 365 stamps every dynamic-array formula with XLDAPR cell metadata (cm="1"); an array
/// formula without it is a legacy Ctrl+Shift+Enter array. A spilled =FILTER(..) saved without the
/// marker opened in Excel as a legacy array (showing #VALUE! in its second cell) and reloaded in
/// FreeX confined to its saved extent, so it no longer resized when its source changed.
/// </summary>
public sealed class SpilledDynamicArrayMetadataTests
{
    [Fact]
    public void SpilledDynamicArray_IsMarkedDynamic_AndStillResizesAfterReload()
    {
        var workbook = new Workbook("Spill");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("a"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("b"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new TextValue("c"));
        var textSpill = Cell.FromFormula("FILTER(B1:B3,A1:A3>5)");
        textSpill.ArrayMode = FormulaArrayMode.Dynamic;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 5), textSpill);
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(8));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(9));
        var anchor = Cell.FromFormula("FILTER(A1:A3,A1:A3>5)");
        anchor.ArrayMode = FormulaArrayMode.Dynamic;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), anchor);
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            var xml = reader.ReadToEnd();
            xml.Should().MatchRegex(@"<(\w+:)?c r=""C1""[^>]*\bcm=""\d+""");
            xml.Should().MatchRegex(@"<(\w+:)?c r=""E2""[^>]*t=""str""", "Excel keeps a spilled text result as a formula string, not an inline string");
            using var metadata = new StreamReader(archive.GetEntry("xl/metadata.xml")!.Open());
            metadata.ReadToEnd().Should().Contain("fCollapsed=\"0\"");
        }

        stream.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(stream);
        var reloadedSheet = reloaded.GetSheetAt(0);
        reloadedSheet.GetCell(1, 3)!.LegacyArrayRows.Should().Be(0u);

        reloadedSheet.SetCell(new CellAddress(reloadedSheet.Id, 1, 1), new NumberValue(7));
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(reloaded);
        reloadedSheet.GetValue(3, 3).Should().Be(new NumberValue(9), "the spill grows to three rows");
    }
}
