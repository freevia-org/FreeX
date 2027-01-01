using System.Reflection;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;
using CellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A formula with an array constant ({1,2;3,4}) saved to .xls showed #N/A in Excel: NPOI wrote the
/// constant in reference class, where Excel writes array class, and counted the constant's values
/// in the jumps of IF. An array formula with a constant under IF made Excel refuse the file. The
/// expected tokens were read from the .xls files Excel 365 saved of the same formulas.
/// </summary>
public sealed class LegacyXlsArrayConstantTokenTests
{
    [Theory]
    [InlineData("SUM({1,2;3,4})")]
    [InlineData("INDEX({\"x\",\"y\"},1,2)")]
    [InlineData("VLOOKUP(2,{1,\"one\";2,\"two\"},2,FALSE)")]
    [InlineData("MATCH(5,{1,5,9},0)+{1}")]
    [InlineData("SUM({1,2;3,4})+INDEX({\"x\",\"y\"},1,2)&\"z\"")]
    public void AnArrayConstant_IsNotReferenceClass(string formula)
    {
        var tokens = FormulaTokens(Save(formula));

        tokens.OfType<ArrayPtg>().Should().NotBeEmpty().And.OnlyContain(constant => constant.PtgClass != Ptg.CLASS_REF);
    }

    [Fact]
    public void TheJumpsOfIf_PassOnlyTheConstantsToken()
    {
        // Excel 365: tAttrIf 12 (the constant's 8 bytes and the skip's 4), then skips of 15 and 3.
        var tokens = FormulaTokens(Save("IF(A1>5,{1},{\"no\"})"));

        tokens.OfType<AttrPtg>().Select(attr => (int)attr.Data).Should().Equal(12, 15, 3);
    }

    [Fact]
    public void AnIfWithoutArrayConstants_KeepsItsJumps()
    {
        var tokens = FormulaTokens(Save("IF(A1>5,1,\"no\")"));

        tokens.OfType<AttrPtg>().Select(attr => (int)attr.Data).Should().Equal(7, 12, 3);
    }

    [Fact]
    public void AnArrayFormula_HasArrayClassConstantsAndJumpsThatPassThem()
    {
        // Excel 365 {=IF({1;0},{"y"},{"n"})} over C2:C3: every constant array class, jumps 12, 15, 3.
        var tokens = ArrayFormulaTokens(Save("IF({1;0},{\"y\"},{\"n\"})", rows: 2));

        tokens.OfType<ArrayPtg>().Should().HaveCount(3).And.OnlyContain(constant => constant.PtgClass == Ptg.CLASS_ARRAY);
        tokens.OfType<AttrPtg>().Select(attr => (int)attr.Data).Should().Equal(12, 15, 3);
    }

    [Fact]
    public void ANameWithAnArrayConstant_IsArrayClass()
    {
        var workbook = new Workbook("Names");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.DefineNamedFormula("Picked", "INDEX({10,20,30},2)", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromFormula("=Picked"));
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);

        var hssf = new HSSFWorkbook(new MemoryStream(stream.ToArray()));
        var name = (NameRecord)typeof(HSSFName).GetField("_definedNameRec", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(Enumerable.Range(0, hssf.NumberOfNames).Select(hssf.GetNameAt).Single(name => name.NameName == "Picked"))!;
        name.NameDefinition.OfType<ArrayPtg>().Should().ContainSingle().Which.PtgClass.Should().Be(Ptg.CLASS_ARRAY);
    }

    private static byte[] Save(string formula, uint rows = 0)
    {
        var workbook = new Workbook("Constants");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new NumberValue(7)));
        var cell = Cell.FromFormula("=" + formula);
        if (rows > 0)
        {
            cell.ArrayMode = FormulaArrayMode.Dynamic;
            cell.LegacyArrayRows = rows;
            cell.LegacyArrayCols = 1;
        }
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), cell);
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static HSSFCell D1(byte[] xls) =>
        (HSSFCell)new HSSFWorkbook(new MemoryStream(xls)).GetSheetAt(0).GetRow(0).GetCell(3);

    private static Ptg[] FormulaTokens(byte[] xls) => ((FormulaRecordAggregate)D1(xls).CellValueRecord).FormulaTokens;

    private static Ptg[] ArrayFormulaTokens(byte[] xls)
    {
        var formula = (FormulaRecordAggregate)D1(xls).CellValueRecord;
        var sharedValues = typeof(FormulaRecordAggregate)
            .GetField("_sharedValueManager", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(formula)!;
        return ((ArrayRecord)sharedValues.GetType().GetMethod("GetArrayRecord")!
            .Invoke(sharedValues, [formula.FormulaRecord.Row, formula.FormulaRecord.Column])!).FormulaTokens;
    }
}
