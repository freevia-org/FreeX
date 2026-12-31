using System.IO.Compression;
using System.Text;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Round-26 findings R26-calc-chain-dependency-order-1 and -3: <c>ShouldRecalculateLoadedFormulas</c>
/// must match real Excel's "trust the file's cached values unless told otherwise" behavior for BOTH
/// container formats it can see (OOXML .xlsx and legacy BIFF .xls).
///
/// Round-27 finding R27-meta-1 reverted an over-broad round-26 addition that forced a FULL workbook
/// recalculation whenever ANY volatile function (NOW/TODAY/RAND/OFFSET/INDIRECT/...) existed anywhere
/// in the workbook. Real Excel does not do this on an Automatic-mode open with trusted cached values --
/// it only marks the volatile cells (and their dependents) dirty, it never throws away every other
/// cell's trusted cached value just because the file happens to contain one volatile function.
///
/// Round-28 finding R28-meta-1: round-27's revert went too far the other way and left volatile cells
/// completely un-recalculated on open (their stale cached value from the last save persisted
/// indefinitely). <see cref="WorkbookOpenServiceVolatileRecalcTests"/> covers the corrected, selective
/// behavior (volatile cells + dependents recompute; the FULL-recalc callback below still never fires
/// for this case -- see the updated test immediately below).
///
/// Round-29 findings R29-meta-1/R29-meta-2 moved that selective volatile recalc out of
/// <see cref="WorkbookOpenService.LoadAsync"/> entirely and into
/// <see cref="WorkbookSessionFactory.Create"/> (see <see cref="WorkbookOpenServiceVolatileRecalcTests"/>
/// for the up-to-date, session-level coverage of the recalc itself, including a defined-name-hidden
/// volatility case LoadAsync's old per-cell text scan could never have caught). The test immediately
/// below now only pins that an incidental volatile formula still does not trip the FULL-recalc
/// callback -- LoadAsync alone no longer touches the cell's value at all.
/// </summary>
public sealed class WorkbookOpenServiceCalcTrustTests
{
    [Fact]
    public async Task LoadAsync_XlsxWithIncidentalVolatileFormulaDoesNotTriggerFullRecalcCallback()
    {
        using var temp = new TestTemporaryDirectory();
        var tempPath = Path.Combine(temp.Path, "volatile.xlsx");
        await File.WriteAllBytesAsync(tempPath, CreateXlsxWithFormula("OFFSET(A1,0,0)", calcMode: "auto"));
        var recalculateCalled = false;
        var service = new WorkbookOpenService(_ => recalculateCalled = true);

        var result = await service.LoadAsync(
            tempPath,
            new XlsxFileAdapter(),
            ".xlsx",
            new FileFormatDescriptor(".xlsx", "XLSX Workbook", CanOpen: true, CanSave: true),
            new TestProgress<WorkbookOpenProgressUpdate>(_ => { }));

        recalculateCalled.Should().BeFalse(
            "real Excel trusts a file's cached values on an Automatic-mode open and does not force a " +
            "full workbook recalculation merely because the workbook contains an incidental volatile " +
            "function (e.g. an OFFSET-based named range or a NOW() timestamp) with no fullCalcOnLoad flag");

        var sheet = result.Workbook.GetSheet("FormulaCases");
        sheet!.GetCell(1, 3)!.Value.Should().Be(new NumberValue(5),
            "LoadAsync's trusted-cache branch no longer performs the selective volatile recalc itself " +
            "(round 29 moved it to WorkbookSessionFactory.Create, which builds the session's own " +
            "dependency graph exactly once) -- the file's stale cached <v>5</v> is left in place until " +
            "a session actually opens this workbook");
    }

    [Fact]
    public async Task LoadAsync_XlsxWithNonVolatileFormulaStillTrustsCachedValues()
    {
        using var temp = new TestTemporaryDirectory();
        var tempPath = Path.Combine(temp.Path, "non-volatile.xlsx");
        await File.WriteAllBytesAsync(tempPath, CreateXlsxWithFormula("SUM(A1:B1)", calcMode: "auto"));
        var recalculateCalled = false;
        var service = new WorkbookOpenService(_ => recalculateCalled = true);

        await service.LoadAsync(
            tempPath,
            new XlsxFileAdapter(),
            ".xlsx",
            new FileFormatDescriptor(".xlsx", "XLSX Workbook", CanOpen: true, CanSave: true),
            new TestProgress<WorkbookOpenProgressUpdate>(_ => { }));

        recalculateCalled.Should().BeFalse(
            "a workbook with only non-volatile formulas and no fullCalcOnLoad flag should keep trusting its cached values");
    }

    [Fact]
    public async Task LoadAsync_LegacyXlsWithCachedFormulaTrustsCachedValuesWhenNotFlaggedForRecalculation()
    {
        using var temp = new TestTemporaryDirectory();
        var tempPath = Path.Combine(temp.Path, "cached.xls");
        await File.WriteAllBytesAsync(tempPath, CreateLegacyXlsWithCachedFormula(forceFormulaRecalculation: false));
        var recalculateCalled = false;
        var service = new WorkbookOpenService(_ => recalculateCalled = true);

        await service.LoadAsync(
            tempPath,
            new LegacyXlsFileAdapter(),
            ".xls",
            new FileFormatDescriptor(".xls", "Excel 97-2003 Workbook", CanOpen: true, CanSave: false),
            new TestProgress<WorkbookOpenProgressUpdate>(_ => { }));

        recalculateCalled.Should().BeFalse(
            "a legacy .xls file whose own sheet recalc flag says recalculation is not required should keep its cached formula values, exactly like the equivalent .xlsx case");
    }

    [Fact]
    public async Task LoadAsync_LegacyXlsRecalculatesWhenFileRequestsForcedRecalculation()
    {
        using var temp = new TestTemporaryDirectory();
        var tempPath = Path.Combine(temp.Path, "force-recalc.xls");
        await File.WriteAllBytesAsync(tempPath, CreateLegacyXlsWithCachedFormula(forceFormulaRecalculation: true));
        var recalculateCalled = false;
        var service = new WorkbookOpenService(_ => recalculateCalled = true);

        await service.LoadAsync(
            tempPath,
            new LegacyXlsFileAdapter(),
            ".xls",
            new FileFormatDescriptor(".xls", "Excel 97-2003 Workbook", CanOpen: true, CanSave: false),
            new TestProgress<WorkbookOpenProgressUpdate>(_ => { }));

        recalculateCalled.Should().BeTrue(
            "the file's own BIFF sheet recalc flag asked for a forced recalculation on open");
    }

    [Fact]
    public async Task LoadAsync_LegacyXlsInManualModeKeepsItsSavedValuesEvenWhenItAsksForACalculation()
    {
        using var temp = new TestTemporaryDirectory();
        var tempPath = Path.Combine(temp.Path, "manual.xls");
        var workbook = new Workbook("manual");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new Cell { FormulaText = "A1*10", Value = new NumberValue(5) });
        workbook.CalculationMode = WorkbookCalculationMode.Manual;
        workbook.HasPendingManualRecalculation = true;
        using (var stream = File.Create(tempPath))
            new LegacyXlsFileAdapter().Save(workbook, stream);
        var recalculateCalled = false;
        var service = new WorkbookOpenService(_ => recalculateCalled = true);

        await service.LoadAsync(
            tempPath,
            new LegacyXlsFileAdapter(),
            ".xls",
            new FileFormatDescriptor(".xls", "Excel 97-2003 Workbook", CanOpen: true, CanSave: false),
            new TestProgress<WorkbookOpenProgressUpdate>(_ => { }));

        recalculateCalled.Should().BeFalse(
            "in manual calculation the saved values stay until the user calculates, as in Excel");
    }

    private static byte[] CreateXlsxWithFormula(string formula, string calcMode)
    {
        var parts = new (string Name, string Content)[]
        {
            ("[Content_Types].xml",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                </Types>
                """),
            ("_rels/.rels",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """),
            ("xl/_rels/workbook.xml.rels",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                </Relationships>
                """),
            ("xl/workbook.xml",
                $$"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets>
                    <sheet name="FormulaCases" sheetId="1" r:id="rId1"/>
                  </sheets>
                  <calcPr calcMode="{{calcMode}}"/>
                </workbook>
                """),
            ("xl/worksheets/sheet1.xml",
                $$"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1">
                      <c r="A1"><v>2</v></c>
                      <c r="B1"><v>3</v></c>
                      <c r="C1"><f>{{formula}}</f><v>5</v></c>
                    </row>
                  </sheetData>
                </worksheet>
                """),
        };

        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in parts)
            {
                var entry = archive.CreateEntry(name, CompressionLevel.Fastest);
                using var entryStream = entry.Open();
                var bytes = Encoding.UTF8.GetBytes(content);
                entryStream.Write(bytes, 0, bytes.Length);
            }
        }

        return buffer.ToArray();
    }

    private static byte[] CreateLegacyXlsWithCachedFormula(bool forceFormulaRecalculation)
    {
        var hssf = new HSSFWorkbook();
        var sheet = hssf.CreateSheet("Sheet1");
        var row = sheet.CreateRow(0);
        row.CreateCell(0).SetCellValue(2);
        row.CreateCell(1).SetCellValue(3);
        var formulaCell = row.CreateCell(2);
        formulaCell.SetCellFormula("SUM(A1:B1)");
        hssf.GetCreationHelper().CreateFormulaEvaluator().EvaluateFormulaCell(formulaCell);
        // The per-sheet BIFF "recalc on load" flag (mirrors the .xlsx sheetCalcPr fullCalcOnLoad
        // flag) -- LegacyXlsFileAdapter maps ISheet.ForceFormulaRecalculation into
        // Sheet.FullCalculationOnLoad (LegacyXlsFileAdapter.cs:621), which is exactly what
        // ShouldRecalculateLoadedFormulas now also honors for legacy .xls opens.
        sheet.ForceFormulaRecalculation = forceFormulaRecalculation;

        using var stream = new MemoryStream();
        hssf.Write(stream, leaveOpen: true);
        return stream.ToArray();
    }
}
