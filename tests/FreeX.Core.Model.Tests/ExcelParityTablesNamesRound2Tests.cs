using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Regression tests for the second round of Excel-COM parity gaps: bare table names, bracketed
/// table headers, relative defined names, cross-sheet What-If data tables and Paste Special / cut
/// edge cases. Expected values were taken from real Excel.
/// </summary>
public sealed class ExcelParityTablesNamesRound2Tests
{
    private static (Workbook Workbook, Sheet Sheet, TestCommandContext Context, RecalcEngine Engine) Create()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        return (workbook, sheet, new TestCommandContext(workbook), engine);
    }

    private static CellAddress At(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    private static void AddSalesTable(Sheet sheet)
    {
        sheet.SetCell(At(sheet, 1, 1), new TextValue("Region"));
        sheet.SetCell(At(sheet, 1, 2), new TextValue("Amount"));
        sheet.SetCell(At(sheet, 2, 1), new TextValue("N"));
        sheet.SetCell(At(sheet, 2, 2), new NumberValue(10));
        sheet.SetCell(At(sheet, 3, 1), new TextValue("S"));
        sheet.SetCell(At(sheet, 3, 2), new NumberValue(20));
        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Sales",
            DisplayName = "Sales",
            Range = new GridRange(At(sheet, 1, 1), At(sheet, 3, 2)),
            HasAutoFilter = true,
            StyleName = "TableStyleMedium2",
            ShowRowStripes = true
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Region"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Amount"));
        sheet.StructuredTables.Add(table);
    }

    // ---- 1. Bare table name = data body range ----

    [Theory]
    [InlineData("ROWS(Sales)", 2.0)]
    [InlineData("SUM(Sales)", 30.0)]
    [InlineData("COLUMNS(Sales)", 2.0)]
    [InlineData("INDEX(Sales,2,2)", 20.0)]
    [InlineData("COUNTA(Sales)", 4.0)]
    public void BareTableName_EvaluatesToDataBody(string formula, double expected)
    {
        var (workbook, sheet, _, engine) = Create();
        AddSalesTable(sheet);
        sheet.SetFormula(At(sheet, 1, 4), formula);
        engine.RecalculateAllFormulas(workbook);
        sheet.GetValue(1, 4).Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void BareTableName_TracksDataChanges()
    {
        var (workbook, sheet, _, engine) = Create();
        AddSalesTable(sheet);
        sheet.SetFormula(At(sheet, 1, 4), "SUM(Sales)");
        engine.RecalculateAllFormulas(workbook);
        var changed = At(sheet, 3, 2);
        sheet.SetCell(changed, new NumberValue(25));
        engine.Recalculate(workbook, [changed]);
        sheet.GetValue(1, 4).Should().Be(new NumberValue(35));
    }

    // ---- 2. Table headers containing [ or ] ----

    [Fact]
    public void RenameTableHeader_WithBrackets_IsAllowedAndEscapesStructuredRefs()
    {
        var (workbook, sheet, ctx, engine) = Create();
        AddSalesTable(sheet);
        sheet.SetFormula(At(sheet, 1, 4), "SUM(Sales[Amount])");
        engine.RecalculateAllFormulas(workbook);

        var outcome = EditCellsCommand.ForValue(sheet.Id, At(sheet, 1, 2), new TextValue("Amt[1]")).Apply(ctx);

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        sheet.GetCell(At(sheet, 1, 4))!.FormulaText.Should().Be("SUM(Sales[Amt'[1']])");
        sheet.StructuredTables[0].Columns[1].Name.Should().Be("Amt[1]");
        engine.RecalculateAllFormulas(workbook);
        sheet.GetValue(1, 4).Should().Be(new NumberValue(30));
    }

    [Fact]
    public void EscapedBracketColumnReference_Evaluates()
    {
        var (workbook, sheet, _, engine) = Create();
        AddSalesTable(sheet);
        sheet.SetCell(At(sheet, 1, 2), new TextValue("Amt[1]"));
        sheet.StructuredTables[0].Columns[1] = new StructuredTableColumnModel(2, "Amt[1]");
        sheet.SetFormula(At(sheet, 1, 4), "SUM(Sales[Amt'[1']])");
        engine.RecalculateAllFormulas(workbook);
        sheet.GetValue(1, 4).Should().Be(new NumberValue(30));
    }
}

public sealed class ExcelParityTablesNamesRound2BracketTests
{
    private static CellAddress At(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    [Theory]
    [InlineData("SUM(Sales[[#Data],[Amount]])", "SUM(Sales[[#Data],[Amt'[1']]])", 30.0)]
    [InlineData("SUM(Sales[[Region]:[Amount]])", "SUM(Sales[[Region]:[Amt'[1']]])", 30.0)]
    [InlineData("ROWS(Sales[[#All],[Amount]])", "ROWS(Sales[[#All],[Amt'[1']]])", 3.0)]
    public void RenameHeaderWithBrackets_RewritesCombinedSelectors(string formula, string expectedFormula, double expected)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(At(sheet, 1, 1), new TextValue("Region"));
        sheet.SetCell(At(sheet, 1, 2), new TextValue("Amount"));
        sheet.SetCell(At(sheet, 2, 1), new TextValue("N"));
        sheet.SetCell(At(sheet, 2, 2), new NumberValue(10));
        sheet.SetCell(At(sheet, 3, 1), new TextValue("S"));
        sheet.SetCell(At(sheet, 3, 2), new NumberValue(20));
        var table = new StructuredTableModel
        {
            Id = 1, Name = "Sales", DisplayName = "Sales",
            Range = new GridRange(At(sheet, 1, 1), At(sheet, 3, 2)),
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Region"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Amount"));
        sheet.StructuredTables.Add(table);
        sheet.SetFormula(At(sheet, 1, 4), formula);
        engine.RecalculateAllFormulas(workbook);

        var outcome = EditCellsCommand.ForValue(sheet.Id, At(sheet, 1, 2), new TextValue("Amt[1]")).Apply(ctx);

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        sheet.GetCell(At(sheet, 1, 4))!.FormulaText.Should().Be(expectedFormula);
        engine.RecalculateAllFormulas(workbook);
        sheet.GetValue(1, 4).Should().Be(new NumberValue(expected));
    }
}

public sealed class ExcelParityTablesNamesRound2CurrentRowBracketTests
{
    private static CellAddress At(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    [Theory]
    [InlineData("[@Amount]*2", "[@Amt'[1']]*2")]
    public void RenameHeaderWithBrackets_RewritesThisRowReferencesAndStaysEvaluable(string formula, string expectedFormula)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(At(sheet, 1, 1), new TextValue("Region"));
        sheet.SetCell(At(sheet, 1, 2), new TextValue("Amount"));
        sheet.SetCell(At(sheet, 1, 3), new TextValue("Dbl"));
        sheet.SetCell(At(sheet, 2, 1), new TextValue("N"));
        sheet.SetCell(At(sheet, 2, 2), new NumberValue(10));
        sheet.SetCell(At(sheet, 3, 1), new TextValue("S"));
        sheet.SetCell(At(sheet, 3, 2), new NumberValue(20));
        var table = new StructuredTableModel
        {
            Id = 1, Name = "Sales", DisplayName = "Sales",
            Range = new GridRange(At(sheet, 1, 1), At(sheet, 3, 3)),
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Region"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Amount"));
        table.Columns.Add(new StructuredTableColumnModel(3, "Dbl"));
        sheet.StructuredTables.Add(table);
        sheet.SetFormula(At(sheet, 3, 3), formula);
        engine.RecalculateAllFormulas(workbook);
        sheet.GetValue(3, 3).Should().Be(new NumberValue(40));

        var outcome = EditCellsCommand.ForValue(sheet.Id, At(sheet, 1, 2), new TextValue("Amt[1]")).Apply(ctx);

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        sheet.GetCell(At(sheet, 3, 3))!.FormulaText.Should().Be(expectedFormula);
        engine.RecalculateAllFormulas(workbook);
        sheet.GetValue(3, 3).Should().Be(new NumberValue(40));

        // Renaming away from the bracketed name rewrites the escaped reference back.
        EditCellsCommand.ForValue(sheet.Id, At(sheet, 1, 2), new TextValue("Net")).Apply(ctx).Success.Should().BeTrue();
        engine.RecalculateAllFormulas(workbook);
        sheet.GetValue(3, 3).Should().Be(new NumberValue(40));
    }
}

public sealed class ExcelParityTablesNamesRound2RelativeNameTests
{
    private static CellAddress At(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    [Fact]
    public void RelativeNamedFormula_EvaluatesRelativeToUsingCell_AbsoluteStaysFixed()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        sheet.SetCell(At(sheet, 1, 2), new NumberValue(100));
        sheet.SetCell(At(sheet, 2, 2), new NumberValue(7));
        sheet.SetCell(At(sheet, 3, 2), new NumberValue(8));
        workbook.NamedFormulas["Rel"] = "Sheet1!B1";
        workbook.NamedFormulas["Abs"] = "Sheet1!$B$1";
        sheet.SetFormula(At(sheet, 2, 1), "Rel");
        sheet.SetFormula(At(sheet, 3, 1), "Rel");
        sheet.SetFormula(At(sheet, 2, 4), "Abs");
        engine.RecalculateAllFormulas(workbook);
        sheet.GetValue(2, 1).Should().Be(new NumberValue(7));
        sheet.GetValue(3, 1).Should().Be(new NumberValue(8));
        sheet.GetValue(2, 4).Should().Be(new NumberValue(100));
    }
}

public sealed class ExcelParityTablesNamesRound2DataTableTests
{
    private static CellAddress At(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    // Excel (COM): Sheet1!A1=2 (input), Sheet1!B1 = Sheet2!B1*10, Sheet2!B1 = Sheet2!B2*2,
    // Sheet2!B2 = Sheet1!A1+1, table D1:E4 with E1 = B1 and column input A1 -> 40, 60, 80.
    private static (Workbook Workbook, Sheet Sheet1, Sheet Sheet2, TestCommandContext Context, RecalcEngine Engine) Build()
    {
        var workbook = new Workbook("test");
        var sheet1 = workbook.AddSheet("Sheet1");
        var sheet2 = workbook.AddSheet("Sheet2");
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        var ctx = new TestCommandContext(workbook);
        sheet1.SetCell(At(sheet1, 1, 1), new NumberValue(2));
        sheet1.SetFormula(At(sheet1, 1, 2), "Sheet2!B1*10");
        sheet2.SetFormula(At(sheet2, 1, 2), "B2*2");
        sheet2.SetFormula(At(sheet2, 2, 2), "Sheet1!A1+1");
        sheet1.SetFormula(At(sheet1, 1, 5), "B1");
        sheet1.SetCell(At(sheet1, 2, 4), new NumberValue(1));
        sheet1.SetCell(At(sheet1, 3, 4), new NumberValue(2));
        sheet1.SetCell(At(sheet1, 4, 4), new NumberValue(3));
        engine.RecalculateAllFormulas(workbook);
        return (workbook, sheet1, sheet2, ctx, engine);
    }

    [Fact]
    public void OneVariableDataTable_ChainThroughOtherSheet_MatchesExcel()
    {
        var (workbook, sheet1, _, ctx, engine) = Build();

        var outcome = new OneVariableDataTableCommand(
            new GridRange(At(sheet1, 1, 4), At(sheet1, 4, 5)), At(sheet1, 1, 5), At(sheet1, 1, 1)).Apply(ctx);

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        engine.RecalculateAllFormulas(workbook);
        sheet1.GetValue(2, 5).Should().Be(new NumberValue(40));
        sheet1.GetValue(3, 5).Should().Be(new NumberValue(60));
        sheet1.GetValue(4, 5).Should().Be(new NumberValue(80));
    }

    [Fact]
    public void OneVariableDataTable_EditingPrecedentOnOtherSheet_RefreshesBody()
    {
        var (workbook, sheet1, sheet2, ctx, engine) = Build();
        new OneVariableDataTableCommand(
            new GridRange(At(sheet1, 1, 4), At(sheet1, 4, 5)), At(sheet1, 1, 5), At(sheet1, 1, 1)).Apply(ctx)
            .Success.Should().BeTrue();

        var edit = EditCellsCommand.ForFormula(sheet2.Id, At(sheet2, 1, 2), "B2*3");
        var outcome = edit.Apply(ctx);

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        engine.RecalculateAllFormulas(workbook);
        sheet1.GetValue(2, 5).Should().Be(new NumberValue(60));
        sheet1.GetValue(4, 5).Should().Be(new NumberValue(120));
    }
}

public sealed class ExcelParityTablesNamesRound2PasteAndCutTests
{
    private static (Workbook Workbook, Sheet Sheet, TestCommandContext Context, RecalcEngine Engine) Create()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        return (workbook, sheet, new TestCommandContext(workbook), engine);
    }

    private static CellAddress At(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    // ---- Paste Special All + operation carries comment and data validation (Excel COM) ----

    [Theory]
    [InlineData(PasteSpecialOperation.Add, 15.0)]
    [InlineData(PasteSpecialOperation.Multiply, 50.0)]
    public void PasteSpecialAllWithOperation_CarriesCommentAndValidation(PasteSpecialOperation operation, double expected)
    {
        var (workbook, sheet, ctx, _) = Create();
        var source = At(sheet, 1, 1);
        var destination = At(sheet, 1, 2);
        sheet.SetCell(source, new NumberValue(5));
        sheet.SetCell(destination, new NumberValue(10));
        sheet.Comments[source] = "hello";
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(source, source),
            Type = DvType.List,
            Formula1 = "a,b,c",
            AlertStyle = DvAlertStyle.Stop
        });

        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(source, source), [(source, sheet.GetCell(source)!)],
            destination, PasteCellsMode.All, new PasteSpecialOptions(Operation: operation));
        var outcome = command.Apply(ctx);

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        sheet.GetValue(destination).Should().Be(new NumberValue(expected));
        sheet.Comments.Should().ContainKey(destination).WhoseValue.Should().Be("hello");
        sheet.DataValidations.Should().Contain(rule => rule.AppliesTo.Contains(destination) && rule.Formula1 == "a,b,c");

        command.Revert(ctx);
        sheet.Comments.Should().NotContainKey(destination);
        sheet.DataValidations.Should().NotContain(rule => rule.AppliesTo.Contains(destination));
    }

    [Fact]
    public void PasteSpecialValuesWithOperation_DoesNotCarryCommentOrValidation()
    {
        var (workbook, sheet, ctx, _) = Create();
        var source = At(sheet, 1, 1);
        var destination = At(sheet, 1, 2);
        sheet.SetCell(source, new NumberValue(5));
        sheet.SetCell(destination, new NumberValue(10));
        sheet.Comments[source] = "hello";
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(source, source), Type = DvType.List, Formula1 = "a,b,c", AlertStyle = DvAlertStyle.Stop
        });

        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(source, source), [(source, sheet.GetCell(source)!)],
            destination, PasteCellsMode.Values, new PasteSpecialOptions(Operation: PasteSpecialOperation.Add));
        command.Apply(ctx).Success.Should().BeTrue();

        sheet.Comments.Should().NotContainKey(destination);
        sheet.DataValidations.Should().NotContain(rule => rule.AppliesTo.Contains(destination));
    }

    // ---- Cross-sheet cut shrinks range references (Excel COM) ----

    [Theory]
    // range, cut block, expected range (Excel); all cut to Sheet2!A1
    [InlineData("E1:E3", "E3", "E1:E2")]
    [InlineData("E1:E3", "E1", "E2:E3")]
    [InlineData("E1:E3", "E2", "E1:E3")]
    [InlineData("E1:E3", "E1:E2", "E3:E3")]
    [InlineData("C3:E5", "C3:E3", "C4:E5")]
    [InlineData("C3:E5", "C3:C5", "D3:E5")]
    [InlineData("C3:E5", "C3:E4", "C5:E5")]
    [InlineData("C3:E5", "C5:E5", "C3:E4")]
    [InlineData("C3:E5", "E3", "C3:E5")]
    [InlineData("C3:E5", "D4", "C3:E5")]
    [InlineData("C3:E5", "D3:E3", "C3:E5")]
    [InlineData("C3:E5", "E5", "C3:E5")]
    public void CrossSheetCut_ShrinksFormulaAndDefinedNameRanges(string range, string cut, string expected)
    {
        var (workbook, sheet, ctx, _) = Create();
        var sheet2 = workbook.AddSheet("Sheet2");
        sheet.SetFormula(At(sheet, 1, 9), $"SUM({range})");
        var cutRange = ParseRange(sheet, cut);
        workbook.DefineNamedRange("NR", ParseRange(sheet, range));

        var outcome = new MoveRangeCommand(sheet.Id, cutRange, At(sheet2, 1, 1)).Apply(ctx);

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        sheet.GetCell(At(sheet, 1, 9))!.FormulaText.Should().Be($"SUM({expected})");
        workbook.NamedRanges["NR"].Should().Be(ParseRange(sheet, expected));
    }

    [Fact]
    public void CrossSheetCut_ShrinkIsUndoable()
    {
        var (workbook, sheet, ctx, _) = Create();
        var sheet2 = workbook.AddSheet("Sheet2");
        sheet.SetFormula(At(sheet, 1, 9), "SUM(E1:E3)");
        workbook.DefineNamedRange("NR", ParseRange(sheet, "E1:E3"));
        var command = new MoveRangeCommand(sheet.Id, ParseRange(sheet, "E3"), At(sheet2, 1, 1));
        command.Apply(ctx).Success.Should().BeTrue();

        command.Revert(ctx);

        sheet.GetCell(At(sheet, 1, 9))!.FormulaText.Should().Be("SUM(E1:E3)");
        workbook.NamedRanges["NR"].Should().Be(ParseRange(sheet, "E1:E3"));
    }

    // ---- Same-sheet cut of a range endpoint: the defined name follows like the formula (Excel COM) ----

    [Theory]
    [InlineData("E3", "E10", "E1:E10")]
    [InlineData("E3", "E5", "E1:E5")]
    [InlineData("E3", "J10", "E1:E3")]
    [InlineData("E1", "J10", "E1:E3")]
    public void SameSheetEndpointCut_DefinedNameFollowsLikeFormula(string cut, string destination, string expected)
    {
        var (workbook, sheet, ctx, _) = Create();
        sheet.SetFormula(At(sheet, 1, 9), "SUM(E1:E3)");
        workbook.DefineNamedRange("NR", ParseRange(sheet, "E1:E3"));

        var outcome = new MoveRangeCommand(sheet.Id, ParseRange(sheet, cut), ParseRange(sheet, destination).Start).Apply(ctx);

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        sheet.GetCell(At(sheet, 1, 9))!.FormulaText.Should().Be($"SUM({expected})");
        workbook.NamedRanges["NR"].Should().Be(ParseRange(sheet, expected));
    }

    private static GridRange ParseRange(Sheet sheet, string text)
    {
        var parts = text.Split(':');
        var start = ParseCell(sheet, parts[0]);
        var end = parts.Length > 1 ? ParseCell(sheet, parts[1]) : start;
        return new GridRange(start, end);
    }

    private static CellAddress ParseCell(Sheet sheet, string a1)
    {
        var i = 0;
        while (i < a1.Length && char.IsLetter(a1[i])) i++;
        return new CellAddress(sheet.Id, uint.Parse(a1[i..]), CellAddress.ColumnNameToNumber(a1[..i]));
    }
}
