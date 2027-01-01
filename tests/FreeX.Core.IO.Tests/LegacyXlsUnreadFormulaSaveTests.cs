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
/// every edit that could insert, delete, move or sort cells has been undone. Its references are
/// the file's row and column positions, which nothing adjusts. Plain cell edits elsewhere keep it.
/// </summary>
public sealed class LegacyXlsUnreadFormulaSaveTests
{
    // Data!A1 = 5, Data!A2 = 0, Data!A3 = an unreadable formula on A1 (shows 6), Data!A4 = an
    // unreadable formula on Other!A2 and Other!A1:A100 (shows 1), Data!A5 = 0. Other!A1 = 1,
    // Other!A2 = 0.
    private static readonly (uint Row, uint Col) OnItsSheet = (3, 1);
    private static readonly (uint Row, uint Col) OnAnotherSheet = (4, 1);

    [Fact]
    public void SavingAfterTypingIntoAnEmptyCell_KeepsTheUnreadFormulasAsTheFileHasThem()
    {
        var workbook = Open(out var data, out _);
        Execute(workbook, Edit(data, 7, 1, new NumberValue(9)));

        var saved = Save(workbook);

        var cell = (HSSFCell)saved.GetSheet("Data").GetRow(2).GetCell(0);
        cell.CellType.Should().Be(CellType.Formula);
        Tokens(cell).Select(token => token.GetType()).Should().Equal(UnreadTokensOnA1().Select(token => token.GetType()));
        cell.NumericCellValue.Should().Be(6);
        saved.GetSheet("Data").GetRow(3).GetCell(0).CellType.Should().Be(CellType.Formula);
        saved.GetSheet("Data").GetRow(6).GetCell(0).NumericCellValue.Should().Be(9);
    }

    [Fact]
    public void SavingAfterEditingOtherCellsFromTheFile_KeepsTheUnreadFormulas()
    {
        var workbook = Open(out var data, out var other);
        var bus = Execute(workbook, Edit(other, 1, 1, new NumberValue(2)));
        bus.Execute(workbook.Id, Edit(data, 1, 1, new NumberValue(7))).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new ClearContentsCommand(data.Id, GridRange.Parse("A2:A2", data.Id))).Success.Should().BeTrue();

        FormulaCells(Save(workbook).GetSheet("Data")).Should().Equal([OnItsSheet, OnAnotherSheet]);
    }

    [Theory]
    [InlineData("insert a row above the cell", "Data", "insert", 1u)]
    [InlineData("insert a row above the cell, where a 0 is now", "Data", "insert", 3u)]
    [InlineData("delete a row above the cell", "Data", "delete", 2u)]
    [InlineData("insert a row above the cells it refers to, on another sheet", "Other", "insert", 1u)]
    [InlineData("delete a row above the cells it refers to, on another sheet", "Other", "delete", 1u)]
    [InlineData("insert a row where no cell has anything, below them all", "Data", "insert", 20u)]
    [InlineData("insert a row in the blank part of another sheet", "Other", "insert", 50u)]
    public void SavingAfterARowChange_WritesTheValues_AndAfterUndoTheFormulas(string edit, string sheetName, string kind, uint row)
    {
        _ = edit;
        var workbook = Open(out _, out _);
        var sheet = workbook.GetSheet(sheetName)!;
        IWorkbookCommand command = kind == "insert"
            ? new InsertRowsCommand(sheet.Id, beforeRow: row, count: 1)
            : new DeleteRowsCommand(sheet.Id, startRow: row, count: 1);
        var bus = Execute(workbook, command);

        FormulaCells(Save(workbook).GetSheet("Data"))
            .Should().BeEmpty("a formula written with the file's positions could point at other cells");

        bus.Undo(workbook.Id).Success.Should().BeTrue();

        FormulaCells(Save(workbook).GetSheet("Data")).Should().Equal([OnItsSheet, OnAnotherSheet]);

        bus.Redo(workbook.Id).Success.Should().BeTrue();

        FormulaCells(Save(workbook).GetSheet("Data")).Should().BeEmpty();
    }

    [Fact]
    public void AFileSavedWithKeptFormulas_HasExcelCalculateThemOnOpen_AndTheWarningSaysFreeXDoesNot()
    {
        var workbook = Open(out var data, out _, out var warnings);
        Execute(workbook, Edit(data, 1, 1, new NumberValue(7)));

        var saved = Save(workbook);

        FormulaCells(saved.GetSheet("Data")).Should().Contain(OnItsSheet);
        saved.Workbook.RecalcId.EngineId.Should().Be(0, "an engine id of 0 has Excel calculate every formula on open");
        warnings.Should().Contain(warning =>
            warning.Contains("does not update that value when cells the formula uses change", StringComparison.Ordinal));
    }

    [Fact]
    public void SavingAfterSortingCells_WritesTheValues()
    {
        var workbook = Open(out _, out var other);
        Execute(workbook, new SortCommand(other.Id, GridRange.Parse("A1:A2", other.Id), 0, ascending: true));

        FormulaCells(Save(workbook).GetSheet("Data")).Should().BeEmpty();
    }

    [Fact]
    public void SavingAfterChangingTheCell_WritesItsNewValue()
    {
        var workbook = Open(out var data, out _);
        Execute(workbook, Edit(data, 3, 1, new NumberValue(42)));

        var saved = Save(workbook).GetSheet("Data");

        saved.GetRow(2).GetCell(0).CellType.Should().Be(CellType.Numeric);
        saved.GetRow(2).GetCell(0).NumericCellValue.Should().Be(42);
        FormulaCells(saved).Should().Equal([OnAnotherSheet]);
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

    private static EditCellsCommand Edit(Sheet sheet, uint row, uint col, ScalarValue value) =>
        new(sheet.Id, [(new ModelCellAddress(sheet.Id, row, col), Cell.FromValue(value))]);

    private static CommandBus Execute(Workbook workbook, IWorkbookCommand command)
    {
        var bus = new CommandBus(_ => new TestCommandContext(workbook));
        bus.Execute(workbook.Id, command).Success.Should().BeTrue();
        return bus;
    }

    // Formulas whose tokens NPOI reads but cannot render: one operator too many for the operands.
    private static Ptg[] UnreadTokensOnA1() => [new RefPtg("A1"), new RefPtg("A1"), AddPtg.instance, AddPtg.instance];

    private static Workbook Open(out Sheet data, out Sheet other) => Open(out data, out other, out _);

    private static Workbook Open(out Sheet data, out Sheet other, out IReadOnlyList<string> warnings)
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
        onOther.SetCellFormula("Other!A2+SUM(Other!A1:A100)");
        onOther.SetCellValue(1);
        var aggregate = (FormulaRecordAggregate)onOther.CellValueRecord;
        aggregate.SetParsedExpression([.. aggregate.FormulaTokens, AddPtg.instance]);
        dataSheet.CreateRow(4).CreateCell(0).SetCellValue(0);
        using var file = new MemoryStream();
        source.Write(file);

        var result = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(file.ToArray()));
        result.Warnings.Should().Contain(warning => warning.StartsWith("[formulas]:", StringComparison.Ordinal));
        warnings = result.Warnings;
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
