using System.IO;
using System.Reflection;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Two kinds of formula an .xls save kept only as values: an intersection passed to a function
/// (=SUM(B1:B2 B1:B3)), which NPOI's parser could not read, and a call to a function neither Excel
/// nor the workbook defines (=MYUDF(B1:B3)), which Excel stores as a name with no formula. Both are
/// now stored as Excel stores them; Excel 365 gave the same formulas and values as for its own file
/// in the release check (cls_xl.xls: 3 for =SUM(B1:B2 B1:B3), #NAME? for the calls).
/// </summary>
public sealed class LegacyXlsIntersectionFormulaTests
{
    private static readonly FieldInfo NameRecordField =
        typeof(HSSFName).GetField("_definedNameRec", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static Workbook Build(params string[] formulas)
    {
        var workbook = new Workbook("Formulas");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 4; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
        for (var index = 0; index < formulas.Length; index++)
            sheet.SetCell(new CellAddress(sheet.Id, (uint)index + 1, 1), Cell.FromFormula(formulas[index]));
        return workbook;
    }

    private static (byte[] Bytes, IReadOnlyList<string> Warnings) Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);
        return (stream.ToArray(), result.Warnings);
    }

    private static HSSFCell CellAt(HSSFWorkbook book, int row) =>
        (HSSFCell)book.GetSheetAt(0).GetRow(row).GetCell(0);

    private static Ptg[] Tokens(HSSFCell cell) =>
        ((NPOI.HSSF.Record.Aggregates.FormulaRecordAggregate)cell.CellValueRecord).FormulaTokens;

    private static string[] FormulasAfterReload(byte[] bytes, int count)
    {
        var reloaded = new LegacyXlsFileAdapter().Load(new MemoryStream(bytes));
        var sheet = reloaded.Sheets[0];
        return Enumerable.Range(1, count)
            .Select(row => sheet.GetCell(new CellAddress(sheet.Id, (uint)row, 1))?.FormulaText ?? "(no formula)")
            .ToArray();
    }

    [Fact]
    public void AnIntersectionPassedToAFunction_IsStoredAsExcelStoresIt()
    {
        string[] formulas =
        [
            "SUM(B1:B2 B1:B3)",
            "IF(B1>0,SUM(B1:B2 B1:B3),0)",
            "SUM(B1:B3 B2:B4,(B1 B1))",
            "IF(B1>0,B1:B3 B2,0)",
            "B1:B2 B1:B3",
        ];
        var (bytes, warnings) = Save(Build(formulas));

        warnings.Should().BeEmpty();
        FormulasAfterReload(bytes, formulas.Length).Should().Equal(formulas);

        var book = new HSSFWorkbook(new MemoryStream(bytes));
        var evaluator = new HSSFFormulaEvaluator(book);
        var expected = new[] { 3d, 3d, 6d, 2d };
        for (var row = 0; row < formulas.Length; row++)
        {
            var tokens = Tokens(CellAt(book, row));
            // Only the parenthesis the formula has; none added for the parser.
            tokens.Count(token => token is ParenthesisPtg).Should().Be(row == 2 ? 1 : 0, formulas[row]);
            // Excel takes the intersection's operands whole: reference class, as Excel writes them.
            OperandsOf<IntersectionPtg>(tokens).Should().OnlyContain(token => token.PtgClass == Ptg.CLASS_REF, formulas[row]);
            // IF's jumps still land on its branches.
            if (row < expected.Length)
                evaluator.Evaluate(CellAt(book, row)).NumberValue.Should().Be(expected[row], formulas[row]);
        }
    }

    [Fact]
    public void ACallToAnUndefinedFunction_IsStoredAsANameWithNoFormula()
    {
        string[] formulas =
        [
            "1+MYUDF(B1:B3)",
            "SUM(MYUDF(B1:B3))",
            "MYUDF(B1:B3,\"x(\")+OTHERUDF()",
        ];
        var (bytes, warnings) = Save(Build(formulas));

        warnings.Should().BeEmpty();
        FormulasAfterReload(bytes, formulas.Length).Should().Equal(formulas);

        var book = new HSSFWorkbook(new MemoryStream(bytes));
        var names = Enumerable.Range(0, book.NumberOfNames).Select(book.GetNameAt).ToDictionary(name => name.NameName);
        names.Keys.Should().BeEquivalentTo("MYUDF", "OTHERUDF");
        foreach (var name in names.Values)
        {
            var record = (NameRecord)NameRecordField.GetValue(name)!;
            // As Excel writes it: no flags, no formula.
            record.OptionFlag.Should().Be(0);
            record.NameDefinition.Should().BeEmpty();
        }

        Tokens(CellAt(book, 0)).Select(token => token.GetType().Name)
            .Should().Equal(nameof(IntPtg), nameof(NamePtg), nameof(AreaPtg), nameof(FuncVarPtg), nameof(AddPtg));
        Tokens(CellAt(book, 0)).OfType<FuncVarPtg>().Single().FunctionIndex.Should().Be(255);
    }

    [Fact]
    public void AnXlsWithTheseFormulas_KeepsThemWhenSavedAgain()
    {
        string[] formulas = ["SUM(B1:B2 B1:B3)", "SUM(MYUDF(B1:B3))"];
        var (first, _) = Save(Build(formulas));
        var reloaded = new LegacyXlsFileAdapter().Load(new MemoryStream(first));
        var sheet = reloaded.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 1, 5), new NumberValue(12345)); // an edit, so the cells are written

        var (second, warnings) = Save(reloaded);

        warnings.Should().BeEmpty();
        FormulasAfterReload(second, formulas.Length).Should().Equal(formulas);
        var book = new HSSFWorkbook(new MemoryStream(second));
        book.NumberOfNames.Should().Be(1);
        ((NameRecord)NameRecordField.GetValue(book.GetNameAt(0))!).OptionFlag.Should().Be(0);
    }

    // The tokens an operator of type T takes, as reference or area tokens.
    private static List<Ptg> OperandsOf<T>(Ptg[] tokens) where T : OperationPtg
    {
        var stack = new Stack<Ptg?>();
        var operands = new List<Ptg>();
        foreach (var token in tokens)
        {
            switch (token)
            {
                case MemAreaPtg or MemFuncPtg or ParenthesisPtg:
                    break;
                case AttrPtg { IsSum: true }:
                    stack.Pop();
                    stack.Push(null);
                    break;
                case AttrPtg:
                    break;
                case OperationPtg operation:
                    for (var index = 0; index < operation.NumberOfOperands; index++)
                    {
                        if (stack.Pop() is { } popped && operation is T)
                            operands.Add(popped);
                    }

                    stack.Push(null);
                    break;
                case RefPtgBase or AreaPtgBase:
                    stack.Push(token);
                    break;
                default:
                    stack.Push(null);
                    break;
            }
        }

        return operands;
    }
}
