using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Regression tests for gaps found by diffing FreeX against real Excel (COM) on Paste Special,
/// defined names, What-If data tables and row/column structural edits.
/// </summary>
public sealed class ExcelParityStructuralPasteNameTests
{
    private static (Workbook Workbook, Sheet Sheet, TestCommandContext Context, RecalcEngine Engine) Create()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        return (workbook, sheet, new TestCommandContext(workbook), engine);
    }

    private static CellAddress At(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    // ---- Insert/delete rows and columns through a dynamic-array spill (Excel allows it) ----

    [Fact]
    public void InsertRows_ThroughDynamicSpill_IsAllowedAndRespills()
    {
        var (workbook, sheet, ctx, engine) = Create();
        sheet.SetFormula(At(sheet, 1, 3), "SEQUENCE(3)");
        engine.RecalculateAllFormulas(workbook);
        sheet.GetValue(3, 3).Should().Be(new NumberValue(3));

        var command = new InsertRowsCommand(sheet.Id, beforeRow: 2, count: 1);
        var outcome = command.Apply(ctx);

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        outcome.AffectedCells.Should().Contain(At(sheet, 1, 3));
        engine.Recalculate(workbook, outcome.AffectedCells!);
        sheet.GetValue(1, 3).Should().Be(new NumberValue(1));
        sheet.GetValue(2, 3).Should().Be(new NumberValue(2));
        sheet.GetValue(3, 3).Should().Be(new NumberValue(3));
        sheet.GetValue(4, 3).Should().Be(BlankValue.Instance);

        command.Revert(ctx);
        engine.RecalculateAllFormulas(workbook);
        sheet.GetValue(3, 3).Should().Be(new NumberValue(3));
    }

    [Fact]
    public void DeleteRows_ThroughDynamicSpill_IsAllowedAndRespills()
    {
        var (workbook, sheet, ctx, engine) = Create();
        sheet.SetFormula(At(sheet, 1, 3), "SEQUENCE(4)");
        engine.RecalculateAllFormulas(workbook);

        var outcome = new DeleteRowsCommand(sheet.Id, startRow: 2, count: 1).Apply(ctx);

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        engine.Recalculate(workbook, outcome.AffectedCells!);
        sheet.GetValue(4, 3).Should().Be(new NumberValue(4));
        sheet.GetValue(5, 3).Should().Be(BlankValue.Instance);
    }

    [Fact]
    public void InsertColumns_ThroughDynamicSpill_IsAllowed()
    {
        var (workbook, sheet, ctx, engine) = Create();
        sheet.SetFormula(At(sheet, 1, 1), "SEQUENCE(1,3)");
        engine.RecalculateAllFormulas(workbook);

        var outcome = new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1).Apply(ctx);

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        engine.Recalculate(workbook, outcome.AffectedCells!);
        sheet.GetValue(1, 3).Should().Be(new NumberValue(3));
        sheet.GetValue(1, 4).Should().Be(BlankValue.Instance);
    }

    // ---- Cut/move rewrites defined names whose refers-to is a formula ----

    [Fact]
    public void MoveRange_RewritesNamedFormulaReferencingMovedCells_AndUndoRestores()
    {
        var (workbook, sheet, ctx, _) = Create();
        sheet.SetCell(At(sheet, 3, 1), new NumberValue(3));
        workbook.NamedFormulas["Tax"] = "Sheet1!$A$3*2";
        var other = workbook.AddSheet("Sheet2");
        workbook.DefineNamedFormula("Scoped", "Sheet1!$A$3+1", other.Id);

        var command = new MoveRangeCommand(
            sheet.Id,
            new GridRange(At(sheet, 3, 1), At(sheet, 3, 1)),
            At(sheet, 8, 1));
        command.Apply(ctx).Success.Should().BeTrue();

        workbook.NamedFormulas["Tax"].Should().Be("Sheet1!$A$8*2");
        workbook.ScopedNamedFormulas[("Scoped", other.Id)].Should().Be("Sheet1!$A$8+1");

        command.Revert(ctx);
        workbook.NamedFormulas["Tax"].Should().Be("Sheet1!$A$3*2");
        workbook.ScopedNamedFormulas[("Scoped", other.Id)].Should().Be("Sheet1!$A$3+1");
    }

    [Fact]
    public void MoveRange_CrossSheet_RewritesNamedFormulaReferencingMovedCells()
    {
        var (workbook, sheet, ctx, _) = Create();
        var other = workbook.AddSheet("Sheet2");
        sheet.SetCell(At(sheet, 3, 1), new NumberValue(3));
        workbook.NamedFormulas["Tax"] = "Sheet1!$A$3*2";

        new MoveRangeCommand(
                sheet.Id,
                new GridRange(At(sheet, 3, 1), At(sheet, 3, 1)),
                At(other, 5, 2))
            .Apply(ctx).Success.Should().BeTrue();

        workbook.NamedFormulas["Tax"].Should().Be("Sheet2!$B$5*2");
    }

    // ---- Collapsed cross-sheet references keep the sheet qualifier (Sheet1!#REF!) ----

    [Fact]
    public void DeleteRows_CrossSheetReferenceKeepsSheetQualifierOnRefError()
    {
        var (workbook, sheet, ctx, engine) = Create();
        var other = workbook.AddSheet("Sheet2");
        sheet.SetCell(At(sheet, 3, 1), new NumberValue(3));
        other.SetFormula(At(other, 1, 1), "Sheet1!A3");
        other.SetFormula(At(other, 2, 1), "SUM(Sheet1!A3:A3)");
        sheet.SetFormula(At(sheet, 1, 2), "A3");
        workbook.NamedFormulas["Tax"] = "Sheet1!$A$3*2";

        var outcome = new DeleteRowsCommand(sheet.Id, startRow: 3, count: 1).Apply(ctx);
        outcome.Success.Should().BeTrue();
        engine.RecalculateAllFormulas(workbook);

        other.GetCell(At(other, 1, 1))!.FormulaText.Should().Be("Sheet1!#REF!");
        other.GetCell(At(other, 2, 1))!.FormulaText.Should().Be("SUM(Sheet1!#REF!)");
        other.GetValue(1, 1).Should().Be(ErrorValue.Ref);
        sheet.GetCell(At(sheet, 1, 2))!.FormulaText.Should().Be("#REF!");
        workbook.NamedFormulas["Tax"].Should().Be("Sheet1!#REF!*2");
    }

    // ---- Defined-name validity (verified against real Excel Names.Add) ----

    [Theory]
    [InlineData("TRUE")]
    [InlineData("false")]
    [InlineData("RC")]
    [InlineData("rc")]
    [InlineData("R1C")]
    [InlineData("RC12")]
    [InlineData("R2C3C")]
    [InlineData("R1x")]
    [InlineData("C1x")]
    [InlineData("R01C1")]
    [InlineData("R")]
    [InlineData("c")]
    public void ValidateNamedRangeName_RejectsNamesExcelRejects(string name) =>
        new Workbook("t").ValidateNamedRangeName(name).Should().NotBeNull();

    [Theory]
    [InlineData("a?")]
    [InlineData("a??b")]
    [InlineData("Rx")]
    [InlineData("Cx")]
    [InlineData("RR")]
    [InlineData("R0C0")]
    [InlineData("C1048577")]
    [InlineData("TRUEx")]
    [InlineData("NULL")]
    public void ValidateNamedRangeName_AcceptsNamesExcelAccepts(string name) =>
        new Workbook("t").ValidateNamedRangeName(name).Should().BeNull();

    // ---- Paste Special arithmetic keeps formulas live (=dest+(source)) ----

    private static IWorkbookCommand BuildOperationPaste(
        Workbook workbook, Sheet sheet, PasteSpecialOperation operation, CellAddress source, CellAddress destination,
        PasteCellsMode mode = PasteCellsMode.All)
    {
        var sourceCell = sheet.GetCell(source)!;
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook,
            sheet.Id,
            new GridRange(source, source),
            [(source, sourceCell)],
            destination,
            mode,
            new PasteSpecialOptions(Operation: operation));
        return command;
    }

    [Fact]
    public void PasteSpecialAdd_SourceFormulaOntoConstant_CombinesIntoShiftedFormula()
    {
        var (workbook, sheet, ctx, engine) = Create();
        sheet.SetCell(At(sheet, 1, 1), new NumberValue(10));
        sheet.SetFormula(At(sheet, 1, 2), "A1*2");
        sheet.SetCell(At(sheet, 6, 5), new NumberValue(5));
        engine.RecalculateAllFormulas(workbook);

        var command = BuildOperationPaste(workbook, sheet, PasteSpecialOperation.Add, At(sheet, 1, 2), At(sheet, 6, 5));
        var outcome = command.Apply(ctx);
        outcome.Success.Should().BeTrue();
        engine.Recalculate(workbook, outcome.AffectedCells ?? []);

        sheet.GetCell(At(sheet, 6, 5))!.FormulaText.Should().Be("5+(D6*2)");
        command.Revert(ctx);
        sheet.GetCell(At(sheet, 6, 5))!.FormulaText.Should().BeNull();
        sheet.GetValue(6, 5).Should().Be(new NumberValue(5));
    }

    [Fact]
    public void PasteSpecialMultiply_ValueOntoDestinationFormula_WrapsDestinationFormula()
    {
        var (workbook, sheet, ctx, engine) = Create();
        sheet.SetCell(At(sheet, 1, 1), new NumberValue(40));
        sheet.SetFormula(At(sheet, 2, 2), "1+1");
        engine.RecalculateAllFormulas(workbook);

        var command = BuildOperationPaste(workbook, sheet, PasteSpecialOperation.Multiply, At(sheet, 1, 1), At(sheet, 2, 2));
        var outcome = command.Apply(ctx);
        outcome.Success.Should().BeTrue();
        engine.Recalculate(workbook, outcome.AffectedCells ?? []);

        sheet.GetCell(At(sheet, 2, 2))!.FormulaText.Should().Be("(1+1)*40");
        sheet.GetValue(2, 2).Should().Be(new NumberValue(80));
    }

    [Fact]
    public void PasteSpecialAdd_SourceFormulaOntoBlank_TreatsBlankAsZero()
    {
        var (workbook, sheet, ctx, engine) = Create();
        sheet.SetFormula(At(sheet, 1, 1), "1/0");
        engine.RecalculateAllFormulas(workbook);

        var command = BuildOperationPaste(workbook, sheet, PasteSpecialOperation.Add, At(sheet, 1, 1), At(sheet, 4, 1));
        var outcome = command.Apply(ctx);
        outcome.Success.Should().BeTrue();

        sheet.GetCell(At(sheet, 4, 1))!.FormulaText.Should().Be("0+(1/0)");
    }

    [Fact]
    public void PasteSpecialValuesAdd_SourceFormula_StaysAStaticValue()
    {
        var (workbook, sheet, ctx, engine) = Create();
        sheet.SetCell(At(sheet, 1, 1), new NumberValue(10));
        sheet.SetFormula(At(sheet, 1, 2), "A1*2");
        sheet.SetCell(At(sheet, 6, 5), new NumberValue(5));
        engine.RecalculateAllFormulas(workbook);

        var command = BuildOperationPaste(workbook, sheet, PasteSpecialOperation.Add, At(sheet, 1, 2), At(sheet, 6, 5), PasteCellsMode.Values);
        command.Apply(ctx).Success.Should().BeTrue();

        sheet.GetCell(At(sheet, 6, 5))!.FormulaText.Should().BeNull();
        sheet.GetValue(6, 5).Should().Be(new NumberValue(25));
    }

    [Fact]
    public void PasteSpecialAllWithOperation_CarriesSourceFormatting()
    {
        var (workbook, sheet, ctx, engine) = Create();
        var styleId = workbook.RegisterStyle(new CellStyle { Bold = true, NumberFormat = "0.00" });
        sheet.SetCell(At(sheet, 1, 1), new Cell { Value = new NumberValue(10), StyleId = styleId });
        sheet.SetCell(At(sheet, 3, 3), new NumberValue(100));

        var sourceCell = sheet.GetCell(At(sheet, 1, 1))!;
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(At(sheet, 1, 1), At(sheet, 1, 1)), [(At(sheet, 1, 1), sourceCell)],
            At(sheet, 3, 3), PasteCellsMode.All, new PasteSpecialOptions(Operation: PasteSpecialOperation.Add));
        command.Apply(ctx).Success.Should().BeTrue();

        sheet.GetValue(3, 3).Should().Be(new NumberValue(110));
        var style = workbook.GetStyle(sheet.GetCell(At(sheet, 3, 3))!.StyleId);
        style.Bold.Should().BeTrue();
        style.NumberFormat.Should().Be("0.00");
    }

    // ---- Insert/delete rows through a What-If data table body is refused (Excel) ----

    [Fact]
    public void InsertAndDeleteRows_ThroughDataTableBody_AreRejected()
    {
        var (workbook, sheet, ctx, engine) = Create();
        sheet.SetCell(At(sheet, 1, 4), new NumberValue(3));
        sheet.SetFormula(At(sheet, 1, 2), "D1*10");
        sheet.SetCell(At(sheet, 2, 1), new NumberValue(1));
        sheet.SetCell(At(sheet, 3, 1), new NumberValue(2));
        engine.RecalculateAllFormulas(workbook);
        var table = new GridRange(At(sheet, 1, 1), At(sheet, 3, 2));
        new OneVariableDataTableCommand(table, At(sheet, 1, 2), At(sheet, 1, 4)).Apply(ctx).Success.Should().BeTrue();

        new InsertRowsCommand(sheet.Id, beforeRow: 2, count: 1).Apply(ctx).Success.Should().BeFalse();
        new InsertRowsCommand(sheet.Id, beforeRow: 3, count: 1).Apply(ctx).Success.Should().BeFalse();
        new DeleteRowsCommand(sheet.Id, startRow: 2, count: 1).Apply(ctx).Success.Should().BeFalse();
        new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1).Apply(ctx).Success.Should().BeFalse();

        // Outside the body they remain legal.
        new InsertRowsCommand(sheet.Id, beforeRow: 4, count: 1).Apply(ctx).Success.Should().BeTrue();
        new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 1).Apply(ctx).Success.Should().BeTrue();
    }

    // ---- Structured references keep column-name escapes through a table rename ----

    [Theory]
    [InlineData("T[[#Headers],[Net '#]]", "Sales[[#Headers],[Net '#]]")]
    [InlineData("SUM(T[[#Data],[Price]])", "SUM(Sales[[#Data],[Price]])")]
    [InlineData("T[Net '#]", "Sales[Net '#]")]
    [InlineData("T[[Qty]:[Price]]", "Sales[[Qty]:[Price]]")]
    public void RenameTable_PreservesStructuredReferenceEscapes(string formula, string expected) =>
        FormulaRewriter.Rewrite(formula, new RenameTableOp("T", "Sales"), "Sheet1").Should().Be(expected);

    // ---- Goal Seek converges where a bare secant iteration diverges (Excel solves these) ----

    [Theory]
    [InlineData("EXP(A1)", 100.0, 1.0, 4.60517)]
    public void GoalSeek_FallsBackToBracketingWhenSecantFails(string formula, double target, double start, double expected)
    {
        var (workbook, sheet, _, engine) = Create();
        sheet.SetCell(At(sheet, 1, 1), new NumberValue(start));
        sheet.SetFormula(At(sheet, 1, 2), formula);
        engine.RecalculateAllFormulas(workbook);

        var result = GoalSeekService.Seek(workbook, engine, At(sheet, 1, 2), target, At(sheet, 1, 1));

        result.Converged.Should().BeTrue();
        result.FoundValue.Should().BeApproximately(expected, 0.001);
        // The changing cell is restored; applying the found value is the command's job.
        sheet.GetValue(1, 1).Should().Be(new NumberValue(start));
    }

    [Fact]
    public void GoalSeek_CrossesStepDiscontinuity()
    {
        var (workbook, sheet, _, engine) = Create();
        sheet.SetCell(At(sheet, 1, 1), new NumberValue(1));
        sheet.SetFormula(At(sheet, 1, 2), "IF(A1>5,1,0)");
        engine.RecalculateAllFormulas(workbook);

        var result = GoalSeekService.Seek(workbook, engine, At(sheet, 1, 2), 1, At(sheet, 1, 1));

        result.Converged.Should().BeTrue();
        result.FoundValue.Should().BeGreaterThan(5);
    }

    // ---- Paste Special > Transpose: references into the copied block are re-targeted ----

    [Theory]
    [InlineData("SUM($A$1:A2)+A$1", "SUM($D$6:E6)+$D6")]
    [InlineData("Sheet2!A1+$A1", "Sheet2!D6+D$6")]
    [InlineData("$H$20+$H20+H$20", "$H$20+$H20+H$20")]
    [InlineData("$B$1", "$D$7")]
    public void TransposePaste_RetargetsAbsoluteReferencesInsideTheCopiedBlock(string formula, string expected)
    {
        var op = new PasteTransposeOp(1, 1, 6, 4) { SourceEndRow = 3, SourceEndCol = 2 };

        (FormulaRewriter.Rewrite(formula, op, "Sheet1") ?? formula).Should().Be(expected);
    }

    [Theory]
    [InlineData(PasteCellsMode.Values)]
    [InlineData(PasteCellsMode.Formulas)]
    public void PasteSpecialValuesOrFormulasWithOperation_DoesNotCarrySourceFormatting(PasteCellsMode mode)
    {
        var (workbook, sheet, ctx, _) = Create();
        var styleId = workbook.RegisterStyle(new CellStyle { Bold = true, NumberFormat = "0.00" });
        sheet.SetCell(At(sheet, 1, 1), new Cell { Value = new NumberValue(10), StyleId = styleId });
        sheet.SetCell(At(sheet, 3, 3), new NumberValue(100));

        var sourceCell = sheet.GetCell(At(sheet, 1, 1))!;
        var command = PasteCommandFactory.CreateInternalPasteCommand(
            workbook, sheet.Id, new GridRange(At(sheet, 1, 1), At(sheet, 1, 1)), [(At(sheet, 1, 1), sourceCell)],
            At(sheet, 3, 3), mode, new PasteSpecialOptions(Operation: PasteSpecialOperation.Add));
        command.Apply(ctx).Success.Should().BeTrue();

        sheet.GetValue(3, 3).Should().Be(new NumberValue(110));
        workbook.GetStyle(sheet.GetCell(At(sheet, 3, 3))!.StyleId).Bold.Should().BeFalse();
    }
}
