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
    [InlineData("=ROWS(OFFSET(A:A,0,1))", 1048576)]
    [InlineData("=ROWS(AllA)", 1048576)]
    [InlineData("=INDEX(INDIRECT(\"A:A\"),1000)", 0)]
    [InlineData("=INDEX(INDIRECT(\"A:A\"),1048576)", 0)]
    [InlineData("=INDEX(INDIRECT(\"1:1\"),1,500)", 0)]
    [InlineData("=INDEX(AllA,5000)", 0)]
    [InlineData("=COUNTIF(INDIRECT(\"A:A\"),\"\")", 1048574)]
    [InlineData("=COUNTIF(INDIRECT(\"A:A\"),\"<>2\")", 1048575)]
    [InlineData("=COUNTIF(AllA,\"\")", 1048574)]
    [InlineData("=COUNTIFS(INDIRECT(\"A:A\"),\"\")", 1048574)]
    [InlineData("=MATCH(4,INDIRECT(\"A:A\"),0)", 3)]
    [InlineData("=INDEX(INDIRECT(\"A:XFD\"),3,1)", 4)]
    [InlineData("=COUNTIF(INDIRECT(\"A:XFD\"),\">0\")", 2)]
    [InlineData("=COUNTIF(INDIRECT(\"A:XFD\"),\"\")", 17179869181)]
    [InlineData("=COUNTBLANK(INDIRECT(\"A:XFD\"))", 17179869181)]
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

    // Excel computes these (1048576, 16384, 20971489 and 20), but a bounded range too large to
    // hold whole stays #REF!, as before: element-wise work such as the comparison or TRANSPOSE
    // would read a range held only up to the used range as if it were the whole range.
    [Theory]
    [InlineData("=ROWS(OFFSET(A1,0,0,1048576,16384))")]
    [InlineData("=ROWS(INDIRECT(\"A1:XFD1048576\"))")]
    [InlineData("=ROWS(INDIRECT(\"R1C1:R1048576C16384\",FALSE))")]
    [InlineData("=SUMPRODUCT(--(A1:T1048575=\"\"))")]
    [InlineData("=ROWS(TRANSPOSE(A1:T1048575))")]
    public void BoundedReferencesTooLargeToHoldWhole_StayRefErrors(string formula)
    {
        var (workbook, sheet) = Data();
        Evaluator.Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Ref, formula);
    }

    [Fact]
    public void WholeColumns_HoldOnlyTheUsedRows()
    {
        var (workbook, sheet) = Data();
        var value = Evaluator.Evaluate("=INDIRECT(\"A:XFD\")", sheet, workbook);
        var range = value.Should().BeOfType<RangeValue>().Subject;
        // A:XFD is whole columns: its rows are held up to the used range.
        range.RowCount.Should().Be(3);
        range.ColCount.Should().Be(16384);
        range.ReferenceRowCount.Should().Be(1048576);
        range.ReferenceColCount.Should().Be(16384);
    }
}
