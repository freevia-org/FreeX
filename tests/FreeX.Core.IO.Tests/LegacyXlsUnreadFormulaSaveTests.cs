using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;
using NPOI.SS.UserModel;
using ModelCellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A formula FreeX cannot read in an opened .xls shows the value it last had. Saving back to .xls
/// writes that formula as the file has it, so Excel goes on calculating it, but only while nothing
/// could have moved what it refers to: the workbook's sheets are the file's own in its order, and
/// every cell that came from the file is unchanged and in its place. Its references are the file's
/// row and column positions, which nothing adjusts, so after any row, column or cell is inserted,
/// deleted or moved, or a cell from the file is changed, the value is written as before.
/// </summary>
public sealed class LegacyXlsUnreadFormulaSaveTests
{
    // Data!A1 = 5, Data!A2 = 0, Data!A3 = an unreadable formula on A1 (shows 6), Data!A4 = an
    // unreadable formula on Other!A2 (shows 0), Data!A5 = 0. Other!A1 = 1, Other!A2 = 0.
    private static readonly (uint Row, uint Col) OnItsSheet = (3, 1);
    private static readonly (uint Row, uint Col) OnAnotherSheet = (4, 1);

    [Fact]
    public void SavingAfterTypingIntoAnEmptyCell_KeepsTheUnreadFormulasAsTheFileHasThem()
    {
        var workbook = Open(out var data, out _);
        data.SetCell(new ModelCellAddress(data.Id, 7, 1), new Cell { Value = new NumberValue(9) });

        var saved = Save(workbook);

        var cell = (HSSFCell)saved.GetSheet("Data").GetRow(2).GetCell(0);
        cell.CellType.Should().Be(CellType.Formula);
        Tokens(cell).Select(token => token.GetType()).Should().Equal(UnreadTokensOnA1().Select(token => token.GetType()));
        cell.NumericCellValue.Should().Be(6);
        saved.GetSheet("Data").GetRow(3).GetCell(0).CellType.Should().Be(CellType.Formula);
        saved.GetSheet("Data").GetRow(6).GetCell(0).NumericCellValue.Should().Be(9);
    }

    [Theory]
    [InlineData("insert a row above the cell", "Data", "insert", 1u)]
    [InlineData("insert a row above the cell, where a 0 is now", "Data", "insert", 3u)]
    [InlineData("delete a row above the cell", "Data", "delete", 2u)]
    [InlineData("insert a row above the cells it refers to, on another sheet", "Other", "insert", 1u)]
    [InlineData("delete a row above the cells it refers to, on another sheet", "Other", "delete", 1u)]
    [InlineData("insert a row below every cell", "Data", "insert", 6u)]
    public void SavingAfterARowChange_WritesTheValues_AndAfterUndoTheFormulas(string edit, string sheetName, string kind, uint row)
    {
        _ = edit;
        var workbook = Open(out _, out _);
        var sheet = workbook.GetSheet(sheetName)!;
        var context = new TestCommandContext(workbook);
        IWorkbookCommand command = kind == "insert"
            ? new InsertRowsCommand(sheet.Id, beforeRow: row, count: 1)
            : new DeleteRowsCommand(sheet.Id, startRow: row, count: 1);
        command.Apply(context).Success.Should().BeTrue();

        var changed = Save(workbook).GetSheet("Data");
        if (kind == "insert" && row == 6)
        {
            // Nothing that came from the file moved.
            FormulaCells(changed).Should().Equal([OnItsSheet, OnAnotherSheet]);
        }
        else
        {
            FormulaCells(changed).Should().BeEmpty("a formula written with the file's positions would point at other cells");
        }

        command.Revert(context);

        FormulaCells(Save(workbook).GetSheet("Data")).Should().Equal([OnItsSheet, OnAnotherSheet]);
    }

    [Fact]
    public void SavingAfterChangingTheCell_WritesItsNewValue()
    {
        var workbook = Open(out var data, out _);
        data.SetCell(new ModelCellAddress(data.Id, 3, 1), new Cell { Value = new NumberValue(42) });

        var saved = Save(workbook).GetSheet("Data");

        saved.GetRow(2).GetCell(0).CellType.Should().Be(CellType.Numeric);
        saved.GetRow(2).GetCell(0).NumericCellValue.Should().Be(42);
        FormulaCells(saved).Should().BeEmpty();
    }

    [Fact]
    public void SavingAfterChangingAnotherCellFromTheFile_WritesTheValues()
    {
        var workbook = Open(out _, out var other);
        other.SetCell(new ModelCellAddress(other.Id, 1, 1), new Cell { Value = new NumberValue(2) });

        var saved = Save(workbook).GetSheet("Data");

        FormulaCells(saved).Should().BeEmpty();
        saved.GetRow(2).GetCell(0).NumericCellValue.Should().Be(6);
    }

    [Fact]
    public void SavingAfterTheSheetsChange_WritesTheValue()
    {
        var workbook = Open(out _, out _);
        workbook.InsertSheet(0, "First");

        var saved = Save(workbook).GetSheet("Data");

        FormulaCells(saved).Should().BeEmpty();
        saved.GetRow(2).GetCell(0).NumericCellValue.Should().Be(6);
    }

    // Formulas whose tokens NPOI reads but cannot render: one operator too many for the operands.
    private static Ptg[] UnreadTokensOnA1() => [new RefPtg("A1"), new RefPtg("A1"), AddPtg.instance, AddPtg.instance];

    private static Workbook Open(out Sheet data, out Sheet other)
    {
        using var source = new HSSFWorkbook();
        var dataSheet = source.CreateSheet("Data");
        var otherSheet = source.CreateSheet("Other");
        otherSheet.CreateRow(0).CreateCell(0).SetCellValue(1);
        otherSheet.CreateRow(1).CreateCell(0).SetCellValue(0);
        dataSheet.CreateRow(0).CreateCell(0).SetCellValue(5);
        dataSheet.CreateRow(1).CreateCell(0).SetCellValue(0);
        var onA1 = (HSSFCell)dataSheet.CreateRow(2).CreateCell(0);
        onA1.SetCellFormula("A1+1");
        onA1.SetCellValue(6);
        ((FormulaRecordAggregate)onA1.CellValueRecord).SetParsedExpression(UnreadTokensOnA1());
        var onOther = (HSSFCell)dataSheet.CreateRow(3).CreateCell(0);
        onOther.SetCellFormula("Other!A2+Other!A2");
        onOther.SetCellValue(0);
        var aggregate = (FormulaRecordAggregate)onOther.CellValueRecord;
        aggregate.SetParsedExpression([.. aggregate.FormulaTokens, AddPtg.instance]);
        dataSheet.CreateRow(4).CreateCell(0).SetCellValue(0);
        using var file = new MemoryStream();
        source.Write(file);

        var result = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(file.ToArray()));
        result.Warnings.Should().Contain(warning => warning.StartsWith("[formulas]:", StringComparison.Ordinal));
        data = result.Workbook.GetSheet("Data")!;
        other = result.Workbook.GetSheet("Other")!;
        data.GetCell(new ModelCellAddress(data.Id, 3, 1))!.HasFormula.Should().BeFalse();
        data.GetCell(new ModelCellAddress(data.Id, 4, 1))!.HasFormula.Should().BeFalse();
        return result.Workbook;
    }

    private static HSSFWorkbook Save(Workbook workbook)
    {
        using var output = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, output);
        return new HSSFWorkbook(new MemoryStream(output.ToArray()));
    }

    private static List<(uint Row, uint Col)> FormulaCells(ISheet sheet)
    {
        var cells = new List<(uint Row, uint Col)>();
        for (var row = sheet.FirstRowNum; row <= sheet.LastRowNum; row++)
        {
            foreach (var cell in sheet.GetRow(row)?.Cells ?? [])
            {
                if (cell.CellType == CellType.Formula)
                    cells.Add(((uint)cell.RowIndex + 1, (uint)cell.ColumnIndex + 1));
            }
        }

        return cells;
    }

    private static Ptg[] Tokens(HSSFCell cell) => ((FormulaRecordAggregate)cell.CellValueRecord).FormulaTokens;

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
