using FluentAssertions;

namespace FreeX.Core.Formula.Tests;
/// <summary>
/// Formulas entered in Excel through Range.Formula (a legacy, implicitly intersected formula, as a
/// plain formula in a file is) and read back through Range.Formula2, which shows them as Excel's
/// formula bar does. Name1 refers to Sheet1!$A$1:$A$3 and Name2 to Sheet1!$A$1.
/// </summary>
public sealed class ImplicitIntersectionDisplayTests
{
    private static string Display(string formula) =>
        "=" + ImplicitIntersectionDisplay.Insert(formula[1..], name => name.Name.Equals("Name1", StringComparison.OrdinalIgnoreCase));

    [Theory]
    [MemberData(nameof(ShownAsExcelShowsThem))]
    public void LegacyFormulas_ShowTheAtsExcelShows(string entered, string shownByExcel) =>
        Display(entered).Should().Be(shownByExcel);

    // Excel's @ here depends on more than FreeX models (newer functions' parameters, XLOOKUP's
    // result column, LET, user-defined functions): these are shown as written, never with an @
    // Excel would not show.
    [Theory]
    [MemberData(nameof(ShownAsWritten))]
    public void LegacyFormulasFreeXCannotPlace_AreShownAsWritten(string entered, string shownByExcel)
    {
        shownByExcel.Should().NotBe(entered);
        Display(entered).Should().Be(entered);
    }

    [Fact]
    public void TheRestOfTheTextIsKeptAsWritten()
    {
        ImplicitIntersectionDisplay.Insert("sum( a1:a3 ) + len( b1:b3 )&myName").Should().Be("sum( a1:a3 ) + len( @b1:b3 )&myName");
        ImplicitIntersectionDisplay.Insert("'My Sheet'!A1:A3*1.50").Should().Be("@'My Sheet'!A1:A3*1.50");
        ImplicitIntersectionDisplay.Insert("@A1:A3+LEN(@B1:B3)").Should().Be("@A1:A3+LEN(@B1:B3)");
        ImplicitIntersectionDisplay.Insert("SUM(").Should().Be("SUM(");
    }

    [Fact]
    public void ARangeUnderAPercentSign_GetsItsAt()
    {
        ImplicitIntersectionDisplay.Insert("A1:A3%").Should().Be("@A1:A3%");
        ImplicitIntersectionDisplay.Insert("LEN(B1:B3%%)&C1").Should().Be("LEN(@B1:B3%%)&C1");
    }

    public static TheoryData<string, string> ShownAsExcelShowsThem => new()
    {
        { "=A1:A3", "=@A1:A3" },
        { "=SUM(A1:A3)", "=SUM(A1:A3)" },
        { "=LEN(A1:A3)", "=LEN(@A1:A3)" },
        { "=ROW(A5:A9)", "=@ROW(A5:A9)" },
        { "=COLUMN(C1:E1)", "=@COLUMN(C1:E1)" },
        { "=INDEX(A1:A3,0)", "=@INDEX(A1:A3,0)" },
        { "=INDEX(A1:A3,2)", "=INDEX(A1:A3,2)" },
        { "=OFFSET(A1,0,0,3)", "=@OFFSET(A1,0,0,3)" },
        { "=SUMIF(A:A,{\"x\",\"y\"},B:B)", "=SUMIF(A:A,@{\"x\",\"y\"},B:B)" },
        { "=SUM(SUMIF(A:A,{\"x\",\"y\"},B:B))", "=SUM(SUMIF(A:A,{\"x\",\"y\"},B:B))" },
        { "=VLOOKUP(A1:A3,B:C,2,0)", "=VLOOKUP(@A1:A3,B:C,2,0)" },
        { "=A1+B1", "=A1+B1" },
        { "=A1:A3+1", "=@A1:A3+1" },
        { "=IF(A1>0,A1:A3,0)", "=@IF(A1>0,A1:A3,0)" },
        { "=CHOOSE(1,A1:A3)", "=@CHOOSE(1,A1:A3)" },
        { "=COUNTIF(B:B,A:A)", "=COUNTIF(B:B,@A:A)" },
        { "=SUMPRODUCT(A1:A3*B1:B3)", "=SUMPRODUCT(A1:A3*B1:B3)" },
        { "=MAX(INDEX((B2:B11=F2)*A2:A11,0))", "=MAX(INDEX((B2:B11=F2)*A2:A11,0))" },
        { "=INDIRECT(\"A1:A3\")", "=@INDIRECT(\"A1:A3\")" },
        { "=TRANSPOSE(A1:A3)", "=@TRANSPOSE(@A1:A3)" },
        { "={1,2,3}", "=@{1,2,3}" },
        { "=A1", "=A1" },
        { "=\"x\"&A1:A3", "=\"x\"&@A1:A3" },
        { "=TODAY()", "=TODAY()" },
        { "=MATCH(A1:A3,B:B,0)", "=MATCH(@A1:A3,B:B,0)" },
        { "=SUM(A1:A3*2)", "=SUM(@A1:A3*2)" },
        { "=ABS(A1:A3)", "=ABS(@A1:A3)" },
        { "=MMULT(A1:B2,A1:B2)", "=@MMULT(A1:B2,A1:B2)" },
        { "=FREQUENCY(A1:A9,B1:B3)", "=@FREQUENCY(A1:A9,B1:B3)" },
        { "=ROWS(A1:A3)", "=ROWS(A1:A3)" },
        { "=Name1", "=@Name1" },
        { "=INDEX(A1:A3,2)+1", "=INDEX(A1:A3,2)+1" },
        { "=SUM(INDEX(A1:A3,0))", "=SUM(INDEX(A1:A3,0))" },
        { "=LOOKUP(2,A1:A3)", "=LOOKUP(2,A1:A3)" },
        { "=SUM(LEN(A1:A3))", "=SUM(LEN(@A1:A3))" },
        { "=INDEX(A1:C3,2)", "=INDEX(A1:C3,2)" },
        { "=INDEX(A1:C3,2,3)", "=INDEX(A1:C3,2,3)" },
        { "=INDEX(A1:A3,B1)", "=@INDEX(A1:A3,B1)" },
        { "=INDEX(A1:C3,0,2)", "=@INDEX(A1:C3,0,2)" },
        { "=INDEX(A1:A3,2,1)", "=INDEX(A1:A3,2,1)" },
        { "=CONCAT(A1:A3)", "=CONCAT(A1:A3)" },
        { "=TEXTJOIN(\",\",1,A1:A3)", "=TEXTJOIN(\",\",1,A1:A3)" },
        { "=IFS(A1>0,1)", "=@IFS(A1>0,1)" },
        { "=XLOOKUP(A1,B:B,C:C)", "=XLOOKUP(A1,B:B,C:C)" },
        { "=MAXIFS(A:A,B:B,\"x\")", "=MAXIFS(A:A,B:B,\"x\")" },
        { "=SEQUENCE(3)", "=@SEQUENCE(3)" },
        { "=FILTER(A1:A3,B1:B3)", "=@FILTER(A1:A3,B1:B3)" },
        { "=-A1:A3", "=-@A1:A3" },
        { "=IF(A1:A3>0,1,2)", "=IF(@A1:A3>0,1,2)" },
        { "=IF(A1>0,1,2)", "=IF(A1>0,1,2)" },
        { "=IF(A1>0,A1,B1)", "=IF(A1>0,A1,B1)" },
        { "=CHOOSE(2,A1,B1)", "=CHOOSE(2,A1,B1)" },
        { "=ROW()", "=ROW()" },
        { "=ROW(A5)", "=ROW(A5)" },
        { "=COLUMN(A1:A1)", "=@COLUMN(A1:A1)" },
        { "=SUM(A1:A3,LEN(B1:B3))", "=SUM(A1:A3,LEN(@B1:B3))" },
        { "=AVERAGE(IF(A1:A3>0,A1:A3))", "=AVERAGE(IF(@A1:A3>0,A1:A3))" },
        { "=OFFSET(A1,1,1)", "=OFFSET(A1,1,1)" },
        { "=OFFSET(A1,1,1,1,1)", "=OFFSET(A1,1,1,1,1)" },
        { "=INDIRECT(\"A1\")", "=@INDIRECT(\"A1\")" },
        { "=SUMIF(A:A,\"x\",B:B)", "=SUMIF(A:A,\"x\",B:B)" },
        { "=COUNTIF(A1:A3,\">0\")", "=COUNTIF(A1:A3,\">0\")" },
        { "=N(A1:A3)", "=N(A1:A3)" },
        { "=T(A1:A3)", "=T(A1:A3)" },
        { "=ISNUMBER(A1:A3)", "=ISNUMBER(@A1:A3)" },
        { "=Name1+1", "=@Name1+1" },
        { "=SUM(Name1)", "=SUM(Name1)" },
        { "=Sheet1!A1:A3", "=@Sheet1!A1:A3" },
        { "=A1:A3 A2:B2", "=@A1:A3 A2:B2" },
        { "=(A1:A3)", "=(@A1:A3)" },
        { "=MID(A1:A3,1,1)", "=MID(@A1:A3,1,1)" },
        { "=AND(A1:A3>0)", "=AND(@A1:A3>0)" },
        { "=AND(A1:A3)", "=AND(A1:A3)" },
        { "=TRIM(A1:A3)", "=TRIM(@A1:A3)" },
        { "=NOT(A1:A3)", "=NOT(@A1:A3)" },
        { "=SUMPRODUCT(LEN(A1:A3))", "=SUMPRODUCT(LEN(A1:A3))" },
        { "=MAX(LEN(A1:A3))", "=MAX(LEN(@A1:A3))" },
        { "=HLOOKUP(A1,B1:D2,2,0)", "=HLOOKUP(A1,B1:D2,2,0)" },
        { "=SMALL(A1:A3,{1,2})", "=SMALL(A1:A3,@{1,2})" },
        { "=LARGE(A1:A3,1)", "=LARGE(A1:A3,1)" },
        { "=MIN(A1:A3)+{1,2}", "=MIN(A1:A3)+@{1,2}" },
        { "=SORT(A1:A3)", "=@SORT(A1:A3)" },
        { "=SORTBY(A1:A3,B1:B3)", "=@SORTBY(A1:A3,B1:B3)" },
        { "=RANDARRAY(2)", "=@RANDARRAY(2)" },
        { "=TEXTSPLIT(\"a,b\",\",\")", "=@TEXTSPLIT(\"a,b\",\",\")" },
        { "=VSTACK(A1,B1)", "=@VSTACK(A1,B1)" },
        { "=HSTACK(A1,B1)", "=@HSTACK(A1,B1)" },
        { "=TAKE(A1:A3,1)", "=@TAKE(A1:A3,1)" },
        { "=DROP(A1:A3,1)", "=@DROP(A1:A3,1)" },
        { "=CHOOSEROWS(A1:A3,1)", "=@CHOOSEROWS(A1:A3,1)" },
        { "=CHOOSECOLS(A1:B3,1)", "=@CHOOSECOLS(A1:B3,1)" },
        { "=EXPAND(A1,2)", "=@EXPAND(A1,2)" },
        { "=TOCOL(A1:B2)", "=@TOCOL(A1:B2)" },
        { "=TOROW(A1:B2)", "=@TOROW(A1:B2)" },
        { "=WRAPROWS(A1:A4,2)", "=@WRAPROWS(A1:A4,2)" },
        { "=WRAPCOLS(A1:A4,2)", "=@WRAPCOLS(A1:A4,2)" },
        { "=LET(x,A1,x)", "=LET(x,A1,x)" },
        { "=SWITCH(A1,1,2)", "=@SWITCH(A1,1,2)" },
        { "=XMATCH(A1,B:B)", "=XMATCH(A1,B:B)" },
        { "=MINIFS(A:A,B:B,\"x\")", "=MINIFS(A:A,B:B,\"x\")" },
        { "=STDEV.S(A1:A3)", "=STDEV.S(A1:A3)" },
        { "=MODE.MULT(A1:A3)", "=@MODE.MULT(A1:A3)" },
        { "=PERCENTILE.INC(A1:A3,0.5)", "=PERCENTILE.INC(A1:A3,0.5)" },
        { "=FORMULATEXT(A1)", "=FORMULATEXT(A1)" },
        { "=SHEET()", "=SHEET()" },
        { "=CONCAT(A1:A3,LEN(A1:A3))", "=CONCAT(A1:A3,LEN(@A1:A3))" },
        { "=TEXTJOIN(\",\",TRUE,LEN(A1:A3))", "=TEXTJOIN(\",\",TRUE,LEN(@A1:A3))" },
        { "=ARRAYTOTEXT(A1:A3)", "=ARRAYTOTEXT(A1:A3)" },
        { "=UNIQUE(A1:A3)+1", "=@UNIQUE(A1:A3)+1" },
        { "=SUM(UNIQUE(A1:A3))", "=SUM(UNIQUE(A1:A3))" },
        { "=LEN(UNIQUE(A1:A3))", "=LEN(@UNIQUE(A1:A3))" },
        { "=IMAGE(\"x\")", "=IMAGE(\"x\")" },
        { "=GETPIVOTDATA(\"x\",A1)", "=GETPIVOTDATA(\"x\",A1)" },
        { "=AGGREGATE(9,6,A1:A3)", "=AGGREGATE(9,6,A1:A3)" },
        { "=BYROW(A1:B2,LAMBDA(r,SUM(r)))", "=@BYROW(A1:B2,LAMBDA(r,SUM(r)))" },
        { "=CONCATENATE(A1:A3)", "=CONCATENATE(@A1:A3)" },
        { "=INDEX(A:A,MATCH(D1,B:B,0))", "=INDEX(A:A,MATCH(D1,B:B,0))" },
        { "=INDEX(A:B,MATCH(D1,B:B,0),2)", "=INDEX(A:B,MATCH(D1,B:B,0),2)" },
        { "=INDEX(A:A,ROW())", "=@INDEX(A:A,ROW())" },
        { "=INDEX(A1:A3,2,0)", "=@INDEX(A1:A3,2,0)" },
        { "=INDEX(A1:A3,\"2\")", "=@INDEX(A1:A3,\"2\")" },
        { "=INDEX({1,2,3},2)", "=@INDEX({1,2,3},2)" },
        { "=INDEX(A1:A3,1+1)", "=@INDEX(A1:A3,1+1)" },
        { "=OFFSET(A1,B1,0)", "=OFFSET(A1,B1,0)" },
        { "=OFFSET(A1,0,0,B1)", "=@OFFSET(A1,0,0,B1)" },
        { "=OFFSET(A1:A3,1,0)", "=@OFFSET(A1:A3,1,0)" },
        { "=OFFSET(A1:A3,1,0,1)", "=@OFFSET(A1:A3,1,0,1)" },
        { "=OFFSET(A1:A3,1,0,1,1)", "=OFFSET(A1:A3,1,0,1,1)" },
        { "=SUM(OFFSET(A1,0,0,3))", "=SUM(OFFSET(A1,0,0,3))" },
        { "=IF(A1>0,B1:B3)", "=@IF(A1>0,B1:B3)" },
        { "=IF(A1,\"a\",\"b\")", "=IF(A1,\"a\",\"b\")" },
        { "=IF(A1>0,LEN(A1:A3),0)", "=IF(A1>0,LEN(@A1:A3),0)" },
        { "=VLOOKUP(A1,B:C,2,FALSE)*A1:A3", "=VLOOKUP(A1,B:C,2,FALSE)*@A1:A3" },
        { "=ROW(A:A)", "=@ROW(A:A)" },
        { "=COLUMN(B:B)", "=@COLUMN(B:B)" },
        { "=ROW(Name1)", "=@ROW(Name1)" },
        { "=LINEST(A1:A3)", "=@LINEST(A1:A3)" },
        { "=TREND(A1:A3)", "=@TREND(A1:A3)" },
        { "=TRANSPOSE({1,2})", "=@TRANSPOSE({1,2})" },
        { "=MINVERSE(A1:B2)", "=@MINVERSE(A1:B2)" },
        { "=Name2", "=Name2" },
        { "=Name2*2", "=Name2*2" },
        { "=LEN(Name1)", "=LEN(@Name1)" },
        { "=SUM(Name1*2)", "=SUM(@Name1*2)" },
        { "=CHOOSE(A1,B1,C1:C3)", "=@CHOOSE(A1,B1,C1:C3)" },
        { "=IF(A1>0,INDEX(A1:A3,0),1)", "=@IF(A1>0,INDEX(A1:A3,0),1)" },
        { "=A1:A1", "=@A1:A1" },
        { "=Sheet1!A:A", "=@Sheet1!A:A" },
        { "=VLOOKUP(A1,B:C,2,0)&\"\"", "=VLOOKUP(A1,B:C,2,0)&\"\"" },
        { "=SUM(IF(A1:A3>0,1,0))", "=SUM(IF(@A1:A3>0,1,0))" },
        { "=ROUND(A1:A3*2,0)", "=ROUND(@A1:A3*2,0)" },
        { "=TEXT(A1:A3,\"0\")", "=TEXT(@A1:A3,\"0\")" },
        { "=LOOKUP(A1:A3,B1:B3)", "=LOOKUP(@A1:A3,B1:B3)" },
        { "=HYPERLINK(A1:A3)", "=HYPERLINK(@A1:A3)" },
        { "=CELL(\"address\",A1:A3)", "=@CELL(\"address\",A1:A3)" },
        { "=ISREF(A1:A3)", "=ISREF(A1:A3)" },
        { "=AREAS(A1:A3)", "=AREAS(A1:A3)" },
        { "=SUBTOTAL(9,A1:A3)", "=SUBTOTAL(9,A1:A3)" },
        { "=COUNTA(A1:A3)", "=COUNTA(A1:A3)" },
        { "=ADDRESS(A1:A3,1)", "=ADDRESS(@A1:A3,1)" },
        { "=INDEX(A:A,ROWS($A$1:A1))", "=@INDEX(A:A,ROWS($A$1:A1))" },
        { "=INDEX(A:A,COUNTIF(B:B,\"x\"))", "=@INDEX(A:A,COUNTIF(B:B,\"x\"))" },
        { "=INDEX(A:A,SMALL(B:B,1))", "=@INDEX(A:A,SMALL(B:B,1))" },
        { "=INDEX(A:A,MAX(B:B))", "=@INDEX(A:A,MAX(B:B))" },
        { "=INDEX(A:A,COLUMN())", "=@INDEX(A:A,COLUMN())" },
        { "=INDEX(A:A,VLOOKUP(D1,B:C,2,0))", "=@INDEX(A:A,VLOOKUP(D1,B:C,2,0))" },
        { "=INDEX(A:A,INT(B1))", "=@INDEX(A:A,INT(B1))" },
        { "=INDEX(A:A,XMATCH(D1,B:B))", "=@INDEX(A:A,XMATCH(D1,B:B))" },
        { "=INDEX(A:A,MATCH(D1,B:B,0)+1)", "=@INDEX(A:A,MATCH(D1,B:B,0)+1)" },
        { "=INDEX(A:B,2,MATCH(D1,1:1,0))", "=INDEX(A:B,2,MATCH(D1,1:1,0))" },
        { "=INDEX(A:A,LARGE(B:B,1))", "=@INDEX(A:A,LARGE(B:B,1))" },
        { "=INDEX(A:A,$B$1)", "=@INDEX(A:A,$B$1)" },
        { "=INDEX(A:A,Name2)", "=@INDEX(A:A,Name2)" },
        { "=INDEX(Name1,2)", "=INDEX(Name1,2)" },
        { "=INDEX((A1:A3,B1:B3),1,1,2)", "=INDEX((A1:A3,B1:B3),1,1,2)" },
        { "=INDEX(A1:A3,2,1,1)", "=INDEX(A1:A3,2,1,1)" },
        { "=INDEX(A1:A3,TRUE)", "=@INDEX(A1:A3,TRUE)" },
        { "=RTD(\"x\",,\"y\")", "=RTD(\"x\",,\"y\")" },
        { "=OFFSET(A1,1,1,1)", "=OFFSET(A1,1,1,1)" },
        { "=OFFSET(Name2,1,1)", "=OFFSET(Name2,1,1)" },
        { "=OFFSET(Name1,1,1)", "=@OFFSET(Name1,1,1)" },
        { "=CELL(\"address\",A1)", "=@CELL(\"address\",A1)" },
        { "=CELL(\"address\")", "=@CELL(\"address\")" },
        { "=CELL(\"address\",Name1)", "=@CELL(\"address\",Name1)" },
        { "=LINEST(A1:A3*2,B1:B3)", "=@LINEST(A1:A3*2,B1:B3)" },
        { "=TREND(A1:A3*2,B1:B3)", "=@TREND(A1:A3*2,B1:B3)" },
        { "=FREQUENCY(A1:A3*2,B1:B3)", "=@FREQUENCY(A1:A3*2,B1:B3)" },
        { "=TRANSPOSE(A1:A3*2)", "=@TRANSPOSE(@A1:A3*2)" },
        { "=MINVERSE(A1:B2*2)", "=@MINVERSE(A1:B2*2)" },
    };

    public static TheoryData<string, string> ShownAsWritten => new()
    {
        { "=VLOOKUP(A1,B1:C3,{2,3},0)", "=VLOOKUP(A1,B1:C3,@{2,3},0)" },
        { "=MYUDF(A1:A3)", "=@MYUDF(A1:A3)" },
        { "=LET(x,A1:A3,x)", "=@LET(x,A1:A3,x)" },
        { "=IFNA(A1:A3,0)", "=IFNA(@A1:A3,0)" },
        { "=XLOOKUP(A1:A3,B:B,C:C)", "=XLOOKUP(@A1:A3,B:B,C:C)" },
        { "=XLOOKUP(A1,B:B,C:D)", "=@XLOOKUP(A1,B:B,C:D)" },
        { "=NORM.DIST(A1:A3,0,1,TRUE)", "=NORM.DIST(@A1:A3,0,1,TRUE)" },
        { "=TEXTBEFORE(A1:A3,\",\")", "=TEXTBEFORE(@A1:A3,\",\")" },
        { "=NUMBERVALUE(A1:A3)", "=NUMBERVALUE(@A1:A3)" },
        { "=FLOOR.MATH(A1:A3)", "=FLOOR.MATH(@A1:A3)" },
        { "=DAYS(A1:A3,B1)", "=DAYS(@A1:A3,B1)" },
        { "=ISOWEEKNUM(A1:A3)", "=ISOWEEKNUM(@A1:A3)" },
    };
}
