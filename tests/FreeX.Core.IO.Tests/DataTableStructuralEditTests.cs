using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A What-If Data Table stayed registered at its old address when rows or columns were inserted or
/// deleted around it. The save then wrote the table's <c>&lt;f t="dataTable"&gt;</c> there, removing
/// the formulas of the cells that had moved into that place (the table's own formula row among
/// them), and left the table's moved body as plain formulas.
/// </summary>
public sealed class DataTableStructuralEditTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    // One-variable table B3:C5 (formula C3 =A1*10, inputs B4:B5, input cell A1) and two-variable
    // table E3:G5 (formula E3 =A1*B1, row inputs F3:G3, column inputs E4:E5, input cells A1 and B1).
    [Theory]
    [InlineData("insert row 1", "B4:C6", "C4", "=A2*10", "E4:G6", "A2", "B2")]
    [InlineData("insert column A", "C3:D5", "D3", "=B1*10", "F3:H5", "B1", "C1")]
    [InlineData("insert rows 1-2", "B5:C7", "C5", "=A3*10", "E5:G7", "A3", "B3")]
    [InlineData("delete row 2", "B2:C4", "C2", "=A1*10", "E2:G4", "A1", "B1")]
    [InlineData("delete column D", "B3:C5", "C3", "=A1*10", "D3:F5", "A1", "B1")]
    [InlineData("delete row 7", "B3:C5", "C3", "=A1*10", "E3:G5", "A1", "B1")]
    [InlineData("insert column H", "B3:C5", "C3", "=A1*10", "E3:G5", "A1", "B1")]
    public void ATableMovesWithItsCells(string edit, string oneVariable, string formulaCell, string formula, string twoVariable, string rowInput, string columnInput)
    {
        var workbook = Load(Save(CreateTables()));
        var sheet = workbook.Sheets[0];
        var ctx = new TestCommandContext(workbook);
        IWorkbookCommand command = edit switch
        {
            "insert row 1" => new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 1),
            "insert rows 1-2" => new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 2),
            "delete row 7" => new DeleteRowsCommand(sheet.Id, 7, 1),
            "delete row 2" => new DeleteRowsCommand(sheet.Id, 2, 1),
            "delete column D" => new DeleteColumnsCommand(sheet.Id, 4, 1),
            "insert column A" => new InsertColumnsCommand(sheet.Id, 1, 1),
            "insert column H" => new InsertColumnsCommand(sheet.Id, 8, 1),
            _ => throw new ArgumentOutOfRangeException(nameof(edit)),
        };
        command.Apply(ctx).Success.Should().BeTrue();

        var bytes = Save(workbook);
        var saved = Load(bytes).Sheets[0];

        saved.DataTableRegistrations.Select(table => table.TableRange.ToString().Split('!').Last())
            .Should().BeEquivalentTo(oneVariable, twoVariable);
        saved.GetCell(CellAddress.Parse(formulaCell, saved.Id))!.FormulaText.Should().Be(formula.TrimStart('='));
        var tables = DataTableFormulas(bytes);
        tables.Should().HaveCount(2);
        tables.Should().Contain(table => (string?)table.Attribute("r2") == columnInput && (string?)table.Attribute("r1") == rowInput);
    }

    // A table moves with a cut and paste or a band of inserted or deleted cells only whole, as in
    // Excel, which refuses an edit that takes part of one ("Can't change part of a data table").
    [Theory]
    [InlineData("move the table", "B10:C12 E3:G5")]
    [InlineData("move part of the table", null)]
    [InlineData("move onto the table", null)]
    [InlineData("move the formula cell", null)]
    [InlineData("move an input value", null)]
    [InlineData("move the row of input values", null)]
    [InlineData("move a two-input table's input value", null)]
    [InlineData("move a two-input table's formula cell", "B3:C5 E3:G5")]
    [InlineData("move a table's empty corner", "B3:C5 E3:G5")]
    [InlineData("move onto the formula cell", "B3:C5 E3:G5")]
    [InlineData("sort the table", null)]
    [InlineData("insert cells above the table", "B4:C6 E3:G5")]
    [InlineData("insert cells above part of the table", null)]
    [InlineData("delete cells above the table", "B3:C5 E1:G3")]
    [InlineData("insert cells left of the tables", "C3:D5 F3:H5")]
    [InlineData("delete the table's cells", "C3:E5")]
    [InlineData("delete part of the table's cells", null)]
    public void ATableMovesWholeWithCellsOrNotAtAll(string edit, string? tablesAfter)
    {
        var workbook = Load(Save(CreateTables()));
        var sheet = workbook.Sheets[0];
        var ctx = new TestCommandContext(workbook);
        GridRange Range(string from, string to) => new(CellAddress.Parse(from, sheet.Id), CellAddress.Parse(to, sheet.Id));
        IWorkbookCommand command = edit switch
        {
            "move the table" => new MoveRangeCommand(sheet.Id, Range("B3", "C5"), CellAddress.Parse("B10", sheet.Id)),
            "move part of the table" => new MoveRangeCommand(sheet.Id, Range("C4", "C5"), CellAddress.Parse("I10", sheet.Id)),
            "move onto the table" => new MoveRangeCommand(sheet.Id, Range("I1", "I2"), CellAddress.Parse("C4", sheet.Id)),
            "move the formula cell" => new MoveRangeCommand(sheet.Id, Range("C3", "C3"), CellAddress.Parse("I10", sheet.Id)),
            "move an input value" => new MoveRangeCommand(sheet.Id, Range("B4", "B4"), CellAddress.Parse("I10", sheet.Id)),
            "move the row of input values" => new MoveRangeCommand(sheet.Id, Range("F3", "G3"), CellAddress.Parse("I10", sheet.Id)),
            "move a two-input table's input value" => new MoveRangeCommand(sheet.Id, Range("E4", "E4"), CellAddress.Parse("I10", sheet.Id)),
            "move a two-input table's formula cell" => new MoveRangeCommand(sheet.Id, Range("E3", "E3"), CellAddress.Parse("I10", sheet.Id)),
            "move a table's empty corner" => new MoveRangeCommand(sheet.Id, Range("B3", "B3"), CellAddress.Parse("I10", sheet.Id)),
            "move onto the formula cell" => new MoveRangeCommand(sheet.Id, Range("I1", "I1"), CellAddress.Parse("C3", sheet.Id)),
            "sort the table" => new SortCommand(sheet.Id, Range("B4", "C5"), 0, ascending: false),
            "insert cells above the table" => new InsertCellsCommand(sheet.Id, Range("B1", "C1"), InsertCellsShiftDirection.Down),
            "insert cells above part of the table" => new InsertCellsCommand(sheet.Id, Range("C1", "C1"), InsertCellsShiftDirection.Down),
            "delete cells above the table" => new DeleteCellsCommand(sheet.Id, Range("E1", "G2"), DeleteCellsShiftDirection.Up),
            "insert cells left of the tables" => new InsertCellsCommand(sheet.Id, Range("A3", "A5"), InsertCellsShiftDirection.Right),
            "delete the table's cells" => new DeleteCellsCommand(sheet.Id, Range("B3", "C5"), DeleteCellsShiftDirection.Left),
            "delete part of the table's cells" => new DeleteCellsCommand(sheet.Id, Range("B3", "B5"), DeleteCellsShiftDirection.Left),
            _ => throw new ArgumentOutOfRangeException(nameof(edit)),
        };

        var outcome = command.Apply(ctx);

        outcome.Success.Should().Be(tablesAfter is not null);
        var saved = Load(Save(workbook)).Sheets[0];
        saved.DataTableRegistrations.Select(table => table.TableRange.ToString().Split('!').Last())
            .Should().BeEquivalentTo((tablesAfter ?? "B3:C5 E3:G5").Split(' '));
        if (tablesAfter is null)
            return;

        // Undo puts them back.
        command.Revert(ctx);
        sheet.DataTableRegistrations.Select(table => table.TableRange.ToString().Split('!').Last())
            .Should().BeEquivalentTo("B3:C5", "E3:G5");
    }

    // An input cell cut and pasted on its own: the tables read it at its new address, as Excel's
    // TABLE(,J1) does, and the formulas that use it follow it. Undo and redo.
    [Theory]
    [InlineData("A1", "A1", "J1", "J1", "B1")]
    [InlineData("A1", "B1", "J1", "J1", "K1")]
    [InlineData("B1", "B1", "J1", "A1", "J1")]
    public void AnInputCellMovedOnItsOwn_IsReadAtItsNewAddress(string from, string to, string destination, string rowInput, string columnInput)
    {
        var workbook = Load(Save(CreateTables()));
        var sheet = workbook.Sheets[0];
        var ctx = new TestCommandContext(workbook);
        var move = new MoveRangeCommand(sheet.Id, new GridRange(CellAddress.Parse(from, sheet.Id), CellAddress.Parse(to, sheet.Id)), CellAddress.Parse(destination, sheet.Id));

        move.Apply(ctx).Success.Should().BeTrue();
        Inputs(sheet).Should().BeEquivalentTo($"B3:C5 {rowInput}", $"E3:G5 {rowInput} {columnInput}");
        var saved = DataTableFormulas(Save(workbook));
        saved.Should().Contain(table => (string?)table.Attribute("ref") == "C4:C5" && (string?)table.Attribute("r1") == rowInput);
        saved.Should().Contain(table => (string?)table.Attribute("ref") == "F4:G5" &&
            (string?)table.Attribute("r1") == rowInput && (string?)table.Attribute("r2") == columnInput);

        move.Revert(ctx);
        Inputs(sheet).Should().BeEquivalentTo("B3:C5 A1", "E3:G5 A1 B1");
        sheet.GetCell(3, 3)!.FormulaText.Should().Be("A1*10");

        move.Apply(ctx).Success.Should().BeTrue();
        Inputs(sheet).Should().BeEquivalentTo($"B3:C5 {rowInput}", $"E3:G5 {rowInput} {columnInput}");
    }

    // An edit that deletes an input cell keeps the table, as Excel does: =TABLE(,#REF!), #REF! in
    // every result, and del1/del2 in the file. FreeX dropped the table and left its last results as
    // plain numbers. Undo puts the inputs and results back.
    [Theory]
    [InlineData("delete row 1", "C3:C4 del1", "F3:G4 del1 del2")]
    [InlineData("delete cell A1, shifting up", "C4:C5 del1", "F4:G5 del1")]
    [InlineData("delete cell B1, shifting left", "C4:C5", "F4:G5 del2")]
    public void DeletingAnInputCell_KeepsTheTable_WithRefErrors_AsExcelDoes(string edit, string oneInput, string twoInputs)
    {
        var workbook = Load(Save(CreateTables()));
        var sheet = workbook.Sheets[0];
        var ctx = new TestCommandContext(workbook);
        var before = sheet.DataTableRegistrations.SelectMany(table => table.BodyRange.AllCells())
            .Select(address => sheet.GetValue(address.Row, address.Col)).ToList();
        IWorkbookCommand command = edit switch
        {
            "delete row 1" => new DeleteRowsCommand(sheet.Id, 1),
            "delete cell A1, shifting up" => new DeleteCellsCommand(sheet.Id, GridRange.ParseCellOrRange("A1", sheet.Id), DeleteCellsShiftDirection.Up),
            "delete cell B1, shifting left" => new DeleteCellsCommand(sheet.Id, GridRange.ParseCellOrRange("B1", sheet.Id), DeleteCellsShiftDirection.Left),
            _ => throw new ArgumentOutOfRangeException(nameof(edit)),
        };

        command.Apply(ctx).Success.Should().BeTrue();

        var saved = Save(workbook);
        DataTableFormulas(saved).Select(table => string.Join(" ", new[]
            {
                (string?)table.Attribute("ref"),
                (string?)table.Attribute("del1") == "1" ? "del1" : null,
                (string?)table.Attribute("del2") == "1" ? "del2" : null,
            }.Where(part => part is not null)))
            .Should().BeEquivalentTo(oneInput, twoInputs);
        var reloaded = Load(saved).Sheets[0];
        foreach (var table in reloaded.DataTableRegistrations.Where(table => table.HasDeletedInput))
        {
            table.BodyRange.AllCells().Select(address => reloaded.GetValue(address.Row, address.Col))
                .Should().AllBeEquivalentTo(ErrorValue.Ref);
        }

        command.Revert(ctx);
        sheet.DataTableRegistrations.Should().OnlyContain(table => !table.HasDeletedInput);
        Inputs(sheet).Should().BeEquivalentTo("B3:C5 A1", "E3:G5 A1 B1");
        sheet.DataTableRegistrations.SelectMany(table => table.BodyRange.AllCells())
            .Select(address => sheet.GetValue(address.Row, address.Col)).Should().Equal(before);
    }

    [Fact]
    public void ATableWhoseInputWasDeleted_StaysRefErrors_WhenRecalculated()
    {
        var workbook = Load(Save(CreateTables()));
        var sheet = workbook.Sheets[0];
        var ctx = new TestCommandContext(workbook);
        new DeleteRowsCommand(sheet.Id, 1).Apply(ctx).Success.Should().BeTrue();

        DataTableAutoRefreshEffects.RefreshAllTables(ctx, sheet).Should().BeEmpty();
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

        sheet.DataTableRegistrations.SelectMany(table => table.BodyRange.AllCells())
            .Select(address => sheet.GetValue(address.Row, address.Col))
            .Should().AllBeEquivalentTo(ErrorValue.Ref);
    }

    // A table reads its formula cell on every calculation. With no formula there (cut away,
    // cleared, or overwritten with a constant) each result is that cell's value, 0 when it is
    // empty, as Excel 365 shows for these same tables. FreeX kept the old formula's results.
    // Undo puts them back, and redo takes them away again.
    [Theory]
    [InlineData("cut the two-input formula", "C4=20 C5=30 F4=0 G4=0 F5=0 G5=0")]
    [InlineData("clear the two-input formula", "C4=20 C5=30 F4=0 G4=0 F5=0 G5=0")]
    [InlineData("type 5 over the two-input formula", "C4=20 C5=30 F4=5 G4=5 F5=5 G5=5")]
    [InlineData("type x over the two-input formula", "C4=20 C5=30 F4=x G4=x F5=x G5=x")]
    [InlineData("clear the one-input formula", "C4=0 C5=0 F4=24 G4=30 F5=28 G5=35")]
    [InlineData("type 5 over the one-input formula", "C4=5 C5=5 F4=24 G4=30 F5=28 G5=35")]
    [InlineData("paste 9 onto the one-input formula", "C4=9 C5=9 F4=24 G4=30 F5=28 G5=35")]
    public void ATableWhoseFormulaCellHasNoFormula_ShowsThatCellsValue_AsExcelDoes(string edit, string results)
    {
        var workbook = Load(Save(CreateTables()));
        var sheet = workbook.Sheets[0];
        var ctx = new TestCommandContext(workbook);
        CellAddress At(string reference) => CellAddress.Parse(reference, sheet.Id);
        sheet.SetCell(At("I1"), new NumberValue(9));
        IWorkbookCommand command = edit switch
        {
            "cut the two-input formula" => new MoveRangeCommand(sheet.Id, new GridRange(At("E3"), At("E3")), At("I10")),
            "clear the two-input formula" => new EditCellsCommand(sheet.Id, [(At("E3"), Cell.FromValue(BlankValue.Instance))]),
            "type 5 over the two-input formula" => new EditCellsCommand(sheet.Id, At("E3"), new NumberValue(5)),
            "type x over the two-input formula" => new EditCellsCommand(sheet.Id, At("E3"), new TextValue("x")),
            "clear the one-input formula" => new EditCellsCommand(sheet.Id, [(At("C3"), Cell.FromValue(BlankValue.Instance))]),
            "type 5 over the one-input formula" => new EditCellsCommand(sheet.Id, At("C3"), new NumberValue(5)),
            "paste 9 onto the one-input formula" => new MoveRangeCommand(sheet.Id, new GridRange(At("I1"), At("I1")), At("C3")),
            _ => throw new ArgumentOutOfRangeException(nameof(edit)),
        };
        var recalc = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        string Results(Sheet s) => string.Join(" ", new[] { "C4", "C5", "F4", "G4", "F5", "G5" }
            .Select(a => a + "=" + DisplayValue(s.GetValue(CellAddress.Parse(a, s.Id).Row, CellAddress.Parse(a, s.Id).Col))));
        const string Before = "C4=20 C5=30 F4=24 G4=30 F5=28 G5=35";

        command.Apply(ctx).Success.Should().BeTrue();
        recalc.RecalculateAllFormulas(workbook);
        Results(sheet).Should().Be(results);
        sheet.DataTableRegistrations.Select(table => table.TableRange.ToString().Split('!').Last())
            .Should().BeEquivalentTo("B3:C5", "E3:G5");
        var reloaded = Load(Save(workbook)).Sheets[0];
        Results(reloaded).Should().Be(results);
        reloaded.DataTableRegistrations.Select(table => table.TableRange.ToString().Split('!').Last())
            .Should().BeEquivalentTo("B3:C5", "E3:G5");
        // The .xls save wrote a text result by reading it as a number, and failed.
        using (var xls = new MemoryStream())
        {
            new LegacyXlsFileAdapter().Save(workbook, xls);
            Results(new LegacyXlsFileAdapter().Load(new MemoryStream(xls.ToArray())).Sheets[0]).Should().Be(results);
        }

        command.Revert(ctx);
        recalc.RecalculateAllFormulas(workbook);
        Results(sheet).Should().Be(Before);

        command.Apply(ctx).Success.Should().BeTrue();
        recalc.RecalculateAllFormulas(workbook);
        Results(sheet).Should().Be(results);
    }

    private static string DisplayValue(ScalarValue value) => value switch
    {
        NumberValue number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        TextValue text => text.Value,
        _ => value.ToString() ?? "",
    };

    private static IEnumerable<string> Inputs(Sheet sheet) =>
        sheet.DataTableRegistrations.Select(table =>
            table.TableRange.ToString().Split('!').Last() + " " + table.InputCell.ToA1() +
            (table.SecondInputCell is { } second ? " " + second.ToA1() : ""));

    // Undo puts the tables back where they were.
    [Fact]
    public void UndoPutsTheTableBack()
    {
        var workbook = Load(Save(CreateTables()));
        var sheet = workbook.Sheets[0];
        var ctx = new TestCommandContext(workbook);
        var insert = new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 1);
        insert.Apply(ctx).Success.Should().BeTrue();
        insert.Revert(ctx);

        var saved = Load(Save(workbook)).Sheets[0];
        saved.DataTableRegistrations.Select(table => table.TableRange.ToString().Split('!').Last())
            .Should().BeEquivalentTo("B3:C5", "E3:G5");
        saved.GetCell(3, 3)!.FormulaText.Should().Be("A1*10");
    }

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
        new OneVariableDataTableCommand(new GridRange(At("B3"), At("C5")), At("C3"), At("A1")).Apply(ctx).Success.Should().BeTrue();
        new TwoVariableDataTableCommand(new GridRange(At("E3"), At("G5")), At("E3"), At("A1"), At("B1")).Apply(ctx).Success.Should().BeTrue();
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);
        return workbook;
    }

    private static List<XElement> DataTableFormulas(byte[] bytes)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes));
        return XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open())
            .Descendants(Ns + "f").Where(f => (string?)f.Attribute("t") == "dataTable").ToList();
    }

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static Workbook Load(byte[] bytes) => new XlsxFileAdapter().Load(new MemoryStream(bytes));
}
