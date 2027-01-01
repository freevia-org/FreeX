using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;
using NPOI.Util;
using ModelCellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An .xls with an Excel 4.0 macro sheet whose macros use ARGUMENT (function 81) or RETURN (55):
/// NPOI has no name for those functions and throws a plain Exception when it renders one, which
/// made the whole workbook open as values only. Now only those cells keep their values, named in
/// a warning, and the .xls save writes them back as the file has them, on a macro sheet.
/// </summary>
public sealed class LegacyXlsMacroSheetTests
{
    private const int Argument = 81;
    private const int Return = 55;

    [Fact]
    public void AMacroSheetWithArgumentAndReturn_LeavesTheOtherFormulasReadable()
    {
        var result = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(CreateFile()));

        result.Warnings.Should().NotContain(warning => warning.StartsWith("[legacy-binary-fallback]", StringComparison.Ordinal));
        result.Warnings.Should().Contain(warning => warning.StartsWith("[formulas]: On sheet 'Macro1', FreeX cannot read the formula in A2, A3.", StringComparison.Ordinal));
        result.Warnings.Should().Contain(warning => warning.StartsWith("[macro-sheet]: Sheet 'Macro1' is an Excel 4.0 macro sheet.", StringComparison.Ordinal));
        var sheet1 = result.Workbook.GetSheet("Sheet1")!;
        sheet1.GetCell(new ModelCellAddress(sheet1.Id, 2, 1))!.FormulaText.Should().Be("A1*2");
        var macro = result.Workbook.GetSheet("Macro1")!;
        macro.GetCell(new ModelCellAddress(macro.Id, 1, 2))!.FormulaText.Should().Be("1+2");
        macro.GetCell(new ModelCellAddress(macro.Id, 2, 1))!.Value.Should().Be(new BoolValue(true));
        macro.GetCell(new ModelCellAddress(macro.Id, 3, 1))!.Value.Should().Be(new BoolValue(true));
    }

    [Fact]
    public void SavingToXls_KeepsTheMacroSheetAndItsMacroFormulas()
    {
        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(CreateFile()));
        var sheet1 = workbook.GetSheet("Sheet1")!;
        sheet1.SetCell(new ModelCellAddress(sheet1.Id, 5, 1), new NumberValue(9));

        using var output = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, output);
        var saved = new HSSFWorkbook(new MemoryStream(output.ToArray()));

        var macro = (HSSFSheet)saved.GetSheet("Macro1");
        macro.Sheet.Records[0].Should().BeOfType<BOFRecord>().Which.Type.Should().Be(BOFRecordType.Excel4Macro);
        FunctionIndexes(macro, 1).Should().Equal(Argument);
        FunctionIndexes(macro, 2).Should().Equal(Return);
        saved.GetSheet("Sheet1").GetRow(1).GetCell(0).CellFormula.Should().Be("A1*2");
        saved.GetSheet("Sheet1").GetRow(4).GetCell(0).NumericCellValue.Should().Be(9);
    }

    private static IEnumerable<int> FunctionIndexes(HSSFSheet sheet, int row) =>
        ((FormulaRecordAggregate)((HSSFCell)sheet.GetRow(row).GetCell(0)).CellValueRecord).FormulaTokens
            .OfType<AbstractFunctionPtg>().Select(token => (int)token.FunctionIndex);

    // Sheet1: A1 = 3, A2 = A1*2. Macro1, a macro sheet: A1 "Double", B1 = 1+2,
    // A2 = ARGUMENT("x",1) and A3 = RETURN(2*2), each showing TRUE as Excel stores them.
    private static byte[] CreateFile()
    {
        using var source = new HSSFWorkbook();
        var sheet1 = source.CreateSheet("Sheet1");
        sheet1.CreateRow(0).CreateCell(0).SetCellValue(3);
        sheet1.CreateRow(1).CreateCell(0).SetCellFormula("A1*2");
        var macro = (HSSFSheet)source.CreateSheet("Macro1");
        var first = macro.CreateRow(0);
        first.CreateCell(0).SetCellValue("Double");
        first.CreateCell(1).SetCellFormula("1+2");
        MacroFormula(macro, 1, [new StringPtg("x"), new IntPtg(1), Function(Argument, 2)]);
        MacroFormula(macro, 2, [new IntPtg(2), new IntPtg(2), MultiplyPtg.instance, Function(Return, 1)]);
        ((BOFRecord)macro.Sheet.Records[0]).Type = BOFRecordType.Excel4Macro;
        using var file = new MemoryStream();
        source.Write(file);
        return file.ToArray();
    }

    private static void MacroFormula(HSSFSheet sheet, int row, Ptg[] tokens)
    {
        var cell = (HSSFCell)sheet.CreateRow(row).CreateCell(0);
        cell.SetCellFormula("1");
        cell.SetCellValue(true);
        ((FormulaRecordAggregate)cell.CellValueRecord).SetParsedExpression(tokens);
    }

    private static Ptg Function(int index, int arguments) =>
        FuncVarPtg.Create(new LittleEndianByteArrayInputStream([(byte)arguments, (byte)index, 0]));
}
