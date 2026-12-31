using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;
using NPOI.SS.UserModel;
using ModelCellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A formula FreeX cannot read in an opened .xls shows the value it last had. Saving back to .xls
/// writes that formula as the file has it while the cell still holds that value, so Excel goes on
/// calculating it; once the cell is changed, or the sheets are no longer the file's own in its order
/// (the formula's sheet references are indexes into that list), the value is written.
/// </summary>
public sealed class LegacyXlsUnreadFormulaSaveTests
{
    [Fact]
    public void SavingAfterAnotherEdit_KeepsTheUnreadFormulaAsTheFileHasIt()
    {
        var workbook = Open(out var sheet);
        sheet.SetCell(new ModelCellAddress(sheet.Id, 3, 1), new Cell { Value = new NumberValue(9) });

        var saved = Save(workbook);

        var cell = (HSSFCell)saved.GetSheetAt(0).GetRow(1).GetCell(0);
        cell.CellType.Should().Be(CellType.Formula);
        Tokens(cell).Select(token => token.GetType()).Should().Equal(UnreadTokens().Select(token => token.GetType()));
        cell.NumericCellValue.Should().Be(6);
        saved.GetSheetAt(0).GetRow(2).GetCell(0).NumericCellValue.Should().Be(9);
    }

    [Fact]
    public void SavingAfterChangingTheCell_WritesItsNewValue()
    {
        var workbook = Open(out var sheet);
        sheet.SetCell(new ModelCellAddress(sheet.Id, 2, 1), new Cell { Value = new NumberValue(42) });

        var cell = Save(workbook).GetSheetAt(0).GetRow(1).GetCell(0);

        cell.CellType.Should().Be(CellType.Numeric);
        cell.NumericCellValue.Should().Be(42);
    }

    [Fact]
    public void SavingAfterTheSheetsChange_WritesTheValue()
    {
        var workbook = Open(out _);
        workbook.InsertSheet(0, "First");

        var cell = Save(workbook).GetSheet("Data").GetRow(1).GetCell(0);

        cell.CellType.Should().Be(CellType.Numeric);
        cell.NumericCellValue.Should().Be(6);
    }

    // A formula whose tokens NPOI reads but cannot render: one operator too many for its operands.
    private static Ptg[] UnreadTokens() => [new RefPtg("A1"), new RefPtg("A1"), AddPtg.instance, AddPtg.instance];

    private static Workbook Open(out Sheet sheet)
    {
        using var source = new HSSFWorkbook();
        var data = source.CreateSheet("Data");
        data.CreateRow(0).CreateCell(0).SetCellValue(5);
        var formula = (HSSFCell)data.CreateRow(1).CreateCell(0);
        formula.SetCellFormula("A1+1");
        formula.SetCellValue(6);
        ((FormulaRecordAggregate)formula.CellValueRecord).SetParsedExpression(UnreadTokens());
        using var file = new MemoryStream();
        source.Write(file);

        var result = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(file.ToArray()));
        result.Warnings.Should().Contain(warning => warning.StartsWith("[formulas]:", StringComparison.Ordinal));
        sheet = result.Workbook.Sheets[0];
        sheet.GetCell(new ModelCellAddress(sheet.Id, 2, 1))!.HasFormula.Should().BeFalse();
        return result.Workbook;
    }

    private static HSSFWorkbook Save(Workbook workbook)
    {
        using var output = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, output);
        return new HSSFWorkbook(new MemoryStream(output.ToArray()));
    }

    private static Ptg[] Tokens(HSSFCell cell) => ((FormulaRecordAggregate)cell.CellValueRecord).FormulaTokens;
}
