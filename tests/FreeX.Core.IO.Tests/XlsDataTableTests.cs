using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An .xls keeps a What-If Data Table as a TABLE record and a tTbl formula in each result cell.
/// NPOI cannot give those cells a formula, so such a file fell back to the values-only reader: every
/// formula in the workbook was lost, and a Save As .xlsx made that permanent. A save of a FreeX
/// table wrote its results as values.
/// </summary>
public sealed class XlsDataTableTests
{
    [Fact]
    public void AWorkbookWithDataTables_OpensWithItsFormulasAndTables()
    {
        var loaded = Load(Save(CreateTables()));
        var sheet = loaded.Workbook.Sheets[0];

        loaded.Warnings.Should().NotContain(warning => warning.Contains("legacy-binary-fallback", StringComparison.Ordinal));
        sheet.GetCell(1, 4)!.FormulaText.Should().Be("SUM(C4:C5)");
        Tables(sheet).Should().BeEquivalentTo(
            "B3:C5 C3 A1 - column", "E3:G5 E3 A1 B1 two", "I3:K4 I4 B1 - row");
        sheet.GetValue(5, 3).Should().Be(new NumberValue(30));
        sheet.GetValue(5, 7).Should().Be(new NumberValue(35));
        sheet.GetValue(4, 11).Should().Be(new NumberValue(900));
    }

    [Fact]
    public void AnEditedWorkbook_SavesItsTablesAgain()
    {
        var workbook = Load(Save(CreateTables())).Workbook;
        var sheet = workbook.Sheets[0];
        new EditCellsCommand(sheet.Id, CellAddress.Parse("B5", sheet.Id), new NumberValue(4))
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        Recalculate(workbook);
        var results = sheet.GetValue(5, 3);

        var saved = Load(Save(workbook)).Workbook.Sheets[0];

        Tables(saved).Should().BeEquivalentTo(
            "B3:C5 C3 A1 - column", "E3:G5 E3 A1 B1 two", "I3:K4 I4 B1 - row");
        saved.GetCell(5, 2)!.Value.Should().Be(new NumberValue(4));
        saved.GetValue(5, 3).Should().Be(results);
        saved.GetValue(4, 11).Should().Be(new NumberValue(900));
    }

    [Fact]
    public void AnXlsSavedAsXlsx_KeepsItsTables()
    {
        var workbook = Load(Save(CreateTables())).Workbook;
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        var saved = new XlsxFileAdapter().Load(new MemoryStream(stream.ToArray())).Sheets[0];

        Tables(saved).Should().BeEquivalentTo(
            "B3:C5 C3 A1 - column", "E3:G5 E3 A1 B1 two", "I3:K4 I4 B1 - row");
        saved.GetCell(1, 4)!.FormulaText.Should().Be("SUM(C4:C5)");
    }

    [Fact]
    public void AnInsertedRowAndDeletedColumn_MoveTheTables_AndEveryOtherFormulaSurvivesTheSave()
    {
        // The tables move with their cells, so the saved TABLE records and tTbl cells land on the
        // moved tables, and no other formula is written over with a table's results.
        var workbook = Load(Save(CreateTables())).Workbook;
        var sheet = workbook.Sheets[0];
        sheet.SetFormula(CellAddress.Parse("M1", sheet.Id), "SUM(J4:K4)+D1");
        var ctx = new TestCommandContext(workbook);
        new InsertRowsCommand(sheet.Id, beforeRow: 2, count: 1).Apply(ctx).Success.Should().BeTrue();
        new DeleteColumnsCommand(sheet.Id, 8, 1).Apply(ctx).Success.Should().BeTrue();
        Recalculate(workbook);
        var formulas = Formulas(sheet);
        var values = sheet.GetOccupiedCellMap().ToDictionary(pair => Name(pair.Key), pair => sheet.GetValue(pair.Key.Row, pair.Key.Col));

        var saved = Load(Save(workbook)).Workbook.Sheets[0];

        Tables(saved).Should().BeEquivalentTo(
            "B4:C6 C4 A1 - column", "E4:G6 E4 A1 B1 two", "H4:J5 H5 B1 - row");
        formulas.Should().Contain("D1", "SUM(C5:C6)").And.Contain("L1", "SUM(I5:J5)+D1");
        Formulas(saved).Should().Equal(formulas);
        saved.GetOccupiedCellMap().ToDictionary(pair => Name(pair.Key), pair => saved.GetValue(pair.Key.Row, pair.Key.Col))
            .Should().Equal(values);
    }

    // A deleted input cell: Excel keeps the table with #REF! results, and in the TABLE record sets
    // 0x10 (first input) or 0x20 (second input) and writes the input as row and column 0xFFFF; it
    // refused a file that kept the old address. FreeX used to load such a table as values only.
    [Fact]
    public void ATableWhoseInputWasDeleted_IsSavedAndReadAsExcelWritesIt()
    {
        var workbook = Load(Save(CreateTables())).Workbook;
        var sheet = workbook.Sheets[0];
        new DeleteRowsCommand(sheet.Id, 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var bytes = Save(workbook);

        TableRecords(bytes).Should().BeEquivalentTo(
            "flags=0010 first=FFFF,FFFF second=FFFF,0000",
            "flags=003D first=FFFF,FFFF second=FFFF,FFFF",
            "flags=0014 first=FFFF,FFFF second=FFFF,0000");
        var loaded = Load(bytes);
        loaded.Warnings.Should().NotContain(warning => warning.Contains("data-tables", StringComparison.Ordinal));
        var reloaded = loaded.Workbook.Sheets[0];
        reloaded.DataTableRegistrations.Select(table => (Name(table.TableRange.Start), table.InputCellDeleted, table.SecondInputCellDeleted))
            .Should().BeEquivalentTo(new[] { ("B2", true, false), ("E2", true, true), ("I2", true, false) });
        reloaded.GetValue(4, 3).Should().Be(ErrorValue.Ref);
        reloaded.GetValue(4, 7).Should().Be(ErrorValue.Ref);
    }

    // Each TABLE record (0x0236) of the first sheet: its flags and the two input cells (row, column).
    private static IEnumerable<string> TableRecords(byte[] file)
    {
        var fileSystem = new NPOI.POIFS.FileSystem.POIFSFileSystem(new MemoryStream(file));
        using var stream = new MemoryStream();
        fileSystem.CreateDocumentInputStream("Workbook").CopyTo(stream);
        var bytes = stream.ToArray();
        var records = new List<string>();
        for (var position = 0; position + 4 <= bytes.Length;)
        {
            int sid = BitConverter.ToUInt16(bytes, position), length = BitConverter.ToUInt16(bytes, position + 2);
            if (sid == 0x0236)
            {
                string Hex(int offset) => BitConverter.ToUInt16(bytes, position + 4 + offset).ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
                records.Add($"flags={Hex(6)} first={Hex(8)},{Hex(10)} second={Hex(12)},{Hex(14)}");
            }
            position += 4 + length;
        }
        return records;
    }

    private static Dictionary<string, string> Formulas(Sheet sheet) =>
        sheet.GetOccupiedCellMap()
            .Where(pair => pair.Value.FormulaText is not null)
            .ToDictionary(pair => Name(pair.Key), pair => pair.Value.FormulaText!);

    private static IEnumerable<string> Tables(Sheet sheet) =>
        sheet.DataTableRegistrations.Select(table =>
            $"{Name(table.TableRange.Start)}:{Name(table.TableRange.End)} {Name(table.FormulaCell)} {Name(table.InputCell)} " +
            $"{(table.SecondInputCell is { } second ? Name(second) : "-")} {(table.SecondInputCell is not null ? "two" : table.IsRowOriented ? "row" : "column")}");

    private static string Name(CellAddress address) => CellAddress.NumberToColumnName(address.Col) + address.Row;

    private static string Name((uint Row, uint Col) key) => CellAddress.NumberToColumnName(key.Col) + key.Row;

    // A one-input table down a column (B3:C5), a two-input table (E3:G5), a one-input table along a
    // row (I3:K4), and an ordinary formula over the first table's results (D1).
    private static Workbook CreateTables()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var ctx = new TestCommandContext(workbook);
        CellAddress At(string reference) => CellAddress.Parse(reference, sheet.Id);
        sheet.SetCell(At("A1"), new NumberValue(1));
        sheet.SetCell(At("B1"), new NumberValue(2));
        sheet.SetFormula(At("D1"), "SUM(C4:C5)");
        sheet.SetFormula(At("C3"), "A1*10");
        sheet.SetCell(At("B4"), new NumberValue(2));
        sheet.SetCell(At("B5"), new NumberValue(3));
        sheet.SetFormula(At("E3"), "A1*B1");
        sheet.SetCell(At("F3"), new NumberValue(4));
        sheet.SetCell(At("G3"), new NumberValue(5));
        sheet.SetCell(At("E4"), new NumberValue(6));
        sheet.SetCell(At("E5"), new NumberValue(7));
        sheet.SetFormula(At("I4"), "B1*100");
        sheet.SetCell(At("J3"), new NumberValue(8));
        sheet.SetCell(At("K3"), new NumberValue(9));
        new OneVariableDataTableCommand(new GridRange(At("B3"), At("C5")), At("C3"), At("A1")).Apply(ctx).Success.Should().BeTrue();
        new TwoVariableDataTableCommand(new GridRange(At("E3"), At("G5")), At("E3"), At("A1"), At("B1")).Apply(ctx).Success.Should().BeTrue();
        new OneVariableDataTableCommand(new GridRange(At("I3"), At("K4")), At("I4"), At("B1"), DataTableInputOrientation.Row).Apply(ctx).Success.Should().BeTrue();
        Recalculate(workbook);
        return workbook;
    }

    private static void Recalculate(Workbook workbook) =>
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static XlsxLoadResult Load(byte[] bytes) => new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(bytes));
}
