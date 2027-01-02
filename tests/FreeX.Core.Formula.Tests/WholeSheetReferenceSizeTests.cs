using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

// Expected values are Excel 365's, with 2 in A1, "x" in B2, 4 in A3 and AllA defined as $A:$A.
// A reference past the used range holds only the cells up to it; ROWS, COLUMNS, INDEX, COUNTIF,
// COUNTIFS and COUNTBLANK go by the reference's own size (RangeValue.ReferenceRowCount).
public class WholeSheetReferenceSizeTests
{
    private static readonly FormulaEvaluator Evaluator = new();

    private static (Workbook Workbook, Sheet Sheet) Data()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("x"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(4));
        workbook.NamedRanges["AllA"] = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, CellAddress.MaxRow, 1));
        return (workbook, sheet);
    }

    [Theory]
    [InlineData("=ROWS(INDIRECT(\"A:A\"))", 1048576)]
    [InlineData("=COLUMNS(INDIRECT(\"1:1\"))", 16384)]
    [InlineData("=ROWS(INDIRECT(\"A:XFD\"))", 1048576)]
    [InlineData("=COLUMNS(INDIRECT(\"A:XFD\"))", 16384)]
    [InlineData("=ROWS(INDIRECT(\"A1:XFD1048576\"))", 1048576)]
    [InlineData("=ROWS(INDIRECT(\"R1C1:R1048576C16384\",FALSE))", 1048576)]
    [InlineData("=ROWS(OFFSET(A:A,0,1))", 1048576)]
    [InlineData("=ROWS(OFFSET(A1,0,0,1048576,16384))", 1048576)]
    [InlineData("=COLUMNS(OFFSET(A1,0,0,1048576,16384))", 16384)]
    [InlineData("=ROWS(AllA)", 1048576)]
    [InlineData("=INDEX(OFFSET(A1,0,0,1048576,16384),3,1)", 4)]
    [InlineData("=INDEX(INDIRECT(\"A:A\"),1000)", 0)]
    [InlineData("=INDEX(INDIRECT(\"A:A\"),1048576)", 0)]
    [InlineData("=INDEX(INDIRECT(\"1:1\"),1,500)", 0)]
    [InlineData("=INDEX(AllA,5000)", 0)]
    [InlineData("=COUNTIF(OFFSET(A1,0,0,1048576,16384),\">0\")", 2)]
    [InlineData("=COUNTIF(INDIRECT(\"A:A\"),\"\")", 1048574)]
    [InlineData("=COUNTIF(INDIRECT(\"A:A\"),\"<>2\")", 1048575)]
    [InlineData("=COUNTIF(AllA,\"\")", 1048574)]
    [InlineData("=COUNTIFS(INDIRECT(\"A:A\"),\"\")", 1048574)]
    [InlineData("=COUNTIF(OFFSET(A1,0,0,1048576,16384),\"\")", 17179869181)]
    [InlineData("=COUNTBLANK(OFFSET(A1,0,0,1048576,16384))", 17179869181)]
    [InlineData("=SUM(OFFSET(A1,0,0,1048576,16384))", 6)]
    [InlineData("=MATCH(4,INDIRECT(\"A:A\"),0)", 3)]
    public void WholeSheetReferences_GoByTheReferencesOwnSize(string formula, double expected)
    {
        var (workbook, sheet) = Data();
        var value = Evaluator.Evaluate(formula, sheet, workbook);
        (value is BlankValue ? new NumberValue(0) : value).Should().Be(new NumberValue(expected), formula);
    }

    [Fact]
    public void OffsetPastTheLastRowOfAWholeColumn_IsARefError()
    {
        // Excel: OFFSET(A:A,1,0) would end below row 1,048,576.
        var (workbook, sheet) = Data();
        Evaluator.Evaluate("=ROWS(OFFSET(A:A,1,0))", sheet, workbook).Should().Be(ErrorValue.Ref);
    }

    [Fact]
    public void AWholeSheetReference_HoldsOnlyTheUsedRange()
    {
        var (workbook, sheet) = Data();
        var value = Evaluator.Evaluate("=OFFSET(A1,0,0,1048576,16384)", sheet, workbook);
        var range = value.Should().BeOfType<RangeValue>().Subject;
        range.RowCount.Should().Be(3);
        range.ColCount.Should().Be(2);
        range.ReferenceRowCount.Should().Be(1048576);
        range.ReferenceColCount.Should().Be(16384);
    }
}
