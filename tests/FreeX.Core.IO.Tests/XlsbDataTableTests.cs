using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An .xlsb keeps a What-If Data Table as a BrtTable record before the table's first result cell,
/// whose cells hold only values. FreeX read the values and dropped the record, so every save turned
/// the tables into constants without a warning.
/// </summary>
public sealed class XlsbDataTableTests
{
    [Fact]
    public void DataTables_SurviveASave()
    {
        var saved = Load(Save(CreateTables())).Sheets[0];

        Tables(saved).Should().BeEquivalentTo(
            "B3:C5 C3 A1 - column", "E3:G5 E3 A1 B1 two", "I3:K4 I4 B1 - row");
        saved.GetValue(5, 3).Should().Be(new NumberValue(30));
        saved.GetValue(5, 7).Should().Be(new NumberValue(35));
    }

    [Fact]
    public void DataTables_MoveWithAnInsertedRow()
    {
        var workbook = Load(Save(CreateTables()));
        var sheet = workbook.Sheets[0];
        new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var saved = Load(Save(workbook)).Sheets[0];

        Tables(saved).Should().BeEquivalentTo(
            "B4:C6 C4 A2 - column", "E4:G6 E4 A2 B2 two", "I4:K5 I5 B2 - row");
        saved.GetCell(4, 3)!.FormulaText.Should().Be("A2*10");
    }

    [Fact]
    public void DataTables_AreWrittenWithTheFlagsExcelWrites()
    {
        // Excel 365 writes 0x00 for a table down a column, 0x01 along a row and 0x03 with two inputs.
        TableFlags(Save(CreateTables())).Should().Equal(0x00, 0x03, 0x01);
    }

    [Fact]
    public void ATableWithTwoInputsFromExcel_IsReadWithBothInputs()
    {
        var bytes = Save(CreateTables());
        TableFlags(bytes).Should().Contain(0x03);

        // The bytes Excel writes for E3:G5 (inputs A1 and B1) read back as that table, not as one
        // along a row with a single input.
        Tables(Load(bytes).Sheets[0]).Should().Contain("E3:G5 E3 A1 B1 two");
    }

    [Fact]
    public void ATableWhoseInputWasDeleted_IsSavedAndRead_WithTheFlagsExcelWrites()
    {
        var workbook = CreateTables();
        var sheet = workbook.Sheets[0];
        // Row 1 holds every input cell (A1 and B1).
        new DeleteRowsCommand(sheet.Id, 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var bytes = Save(workbook);

        // As Excel 365 wrote the same tables: fDeleted1 0x04 and fDeleted2 0x08 with the old addresses.
        TableFlags(bytes).Should().Equal(0x04, 0x0F, 0x05);
        var saved = Load(bytes).Sheets[0];
        Tables(saved).Should().BeEquivalentTo(
            "B2:C4 C2 A1 - column del1", "E2:G4 E2 A1 B1 two del1 del2", "I2:K3 I3 B1 - row del1");
        saved.GetValue(4, 3).Should().Be(ErrorValue.Ref);
        saved.GetValue(4, 7).Should().Be(ErrorValue.Ref);
    }

    [Fact]
    public void ACut_LeavesTheOldAddressOfADeletedInput_AsExcelDoes()
    {
        var workbook = CreateTables();
        var sheet = workbook.Sheets[0];
        var ctx = new TestCommandContext(workbook);
        new DeleteRowsCommand(sheet.Id, 1).Apply(ctx).Success.Should().BeTrue();
        sheet.SetCell(CellAddress.Parse("A1", sheet.Id), new NumberValue(5));

        new MoveRangeCommand(sheet.Id, new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse("B1", sheet.Id)),
            CellAddress.Parse("P1", sheet.Id)).Apply(ctx).Success.Should().BeTrue();

        Tables(sheet).Should().BeEquivalentTo(
            "B2:C4 C2 A1 - column del1", "E2:G4 E2 A1 B1 two del1 del2", "I2:K3 I3 B1 - row del1");
    }

    // The last byte of each BrtTable (0x01AC) in the first sheet, in file order.
    private static List<byte> TableFlags(byte[] file)
    {
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(file));
        using var stream = new MemoryStream();
        archive.GetEntry("xl/worksheets/sheet1.bin")!.Open().CopyTo(stream);
        var bytes = stream.ToArray();
        var flags = new List<byte>();
        var position = 0;
        int Read(int most)
        {
            int value = 0, shift = 0;
            for (var index = 0; index < most; index++)
            {
                var b = bytes[position++];
                value |= (b & 0x7F) << shift;
                shift += 7;
                if (b < 0x80)
                    break;
            }
            return value;
        }

        while (position < bytes.Length)
        {
            var type = Read(2);
            var size = Read(4);
            if (type == 0x01AC)
                flags.Add(bytes[position + size - 1]);
            position += size;
        }

        return flags;
    }

    private static IEnumerable<string> Tables(Sheet sheet) =>
        sheet.DataTableRegistrations.Select(table =>
            $"{Name(table.TableRange.Start)}:{Name(table.TableRange.End)} {Name(table.FormulaCell)} {Name(table.InputCell)} " +
            $"{(table.SecondInputCell is { } second ? Name(second) : "-")} {(table.SecondInputCell is not null ? "two" : table.IsRowOriented ? "row" : "column")}" +
            $"{(table.InputCellDeleted ? " del1" : "")}{(table.SecondInputCellDeleted ? " del2" : "")}");

    private static string Name(CellAddress address) => CellAddress.NumberToColumnName(address.Col) + address.Row;

    // A one-input table down a column (B3:C5), a two-input table (E3:G5) and a one-input table along
    // a row (I3:K4).
    private static Workbook CreateTables()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var ctx = new TestCommandContext(workbook);
        CellAddress At(string reference) => CellAddress.Parse(reference, sheet.Id);
        sheet.SetCell(At("A1"), new NumberValue(1));
        sheet.SetCell(At("B1"), new NumberValue(2));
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
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);
        return workbook;
    }

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsbFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static Workbook Load(byte[] bytes) => new XlsbFileAdapter().Load(new MemoryStream(bytes));
}
