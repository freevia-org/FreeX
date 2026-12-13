using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;
using Xunit;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Cases where FreeX disagreed with the values Excel cached in Excel-saved workbooks (Apache POI's
/// GeneralFormatTests, ElapsedFormatTests, TextFormatTests, table-sample, StructuredReferences,
/// dataValidationTableRange, StructuredRefs-lots-with-lookups, Intersection-52111, 56737 and
/// ref-56737 test files). Every expected value below is the result Excel saved.
/// </summary>
public sealed class ExcelGroundTruthRound3FormulaTests
{
    private readonly FormulaEvaluator _eval = new();

    private ScalarValue Eval(string formula)
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        return _eval.Evaluate(formula, sheet, workbook);
    }

    [Theory]
    [InlineData("=TEXT(10000000000,\"General\")", "10000000000")]
    [InlineData("=TEXT(100000000000,\"General\")", "1E+11")]
    [InlineData("=TEXT(112345900000,\"General\")", "1.12346E+11")]
    [InlineData("=TEXT(-112300000000,\"General\")", "-1.123E+11")]
    [InlineData("=TEXT(1.2345678912,\"General\")", "1.234567891")]
    [InlineData("=TEXT(0.000000001,\"General\")", "0.000000001")]
    [InlineData("=TEXT(-0.000000001,\"General\")", "-0.000000001")]
    [InlineData("=TEXT(1.123459E-10,\"General\")", "1.12346E-10")]
    [InlineData("=TEXT(1E-10,\"General\")", "1E-10")]
    [InlineData("=TEXT(0,\"General\")", "0")]
    [InlineData("=TEXT(-1234,\"General\")", "-1234")]
    public void Text_GeneralFormat_UsesElevenCharacterGeneral(string formula, string expected) =>
        Eval(formula).Should().Be(new TextValue(expected));

    [Theory]
    [InlineData("=TEXT(TRUE,\";;;\"\"hi\"\"\")", "hi")]
    [InlineData("=TEXT(TRUE,\";;;\\@@\\@\")", "@TRUE@")]
    [InlineData("=TEXT(FALSE,\";;;-@-@-\")", "-FALSE-FALSE-")]
    [InlineData("=TEXT(TRUE,\"0.00\")", "TRUE")]
    public void Text_Logical_UsesTextSection(string formula, string expected) =>
        Eval(formula).Should().Be(new TextValue(expected));

    [Theory]
    [InlineData(3.14159, "[ss].000", "271433.376")]
    [InlineData(-3.14159, "[ss].000", "-271433.376")]
    [InlineData(3.14159, "\"It was \"[h]\" [yes, \"h\"] hours and \"mm:ss", "It was 75 [yes, 75] hours and 23:53")]
    [InlineData(3.14159, "[s]\" [yes, \"ss\"] seconds\"", "271433 [yes, 271433] seconds")]
    [InlineData(-0.08546296296296296, "s:m\" @ hour \"[hh]", "-4:3 @ hour 02")]
    [InlineData(-0.08546296296296296, "s\" secs and \"[m]\" mins\"", "-4 secs and 123 mins")]
    [InlineData(-0.08546296296296296, "\"It was \"[h]\" [yes, \"h\"] hours and \"mm:ss", "-It was 2 [yes, 2] hours and 03:04")]
    public void NumberFormat_ElapsedTime_MatchesExcel(double value, string format, string expected) =>
        NumberFormatter.Format(new NumberValue(value), format).Should().Be(expected);

    private static (Workbook Workbook, Sheet Sheet) BuildTable(string tableName, params string[] columns)
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Data");
        for (var c = 0; c < columns.Length; c++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, 4, (uint)(3 + c)), new TextValue(columns[c]));
            for (uint r = 5; r <= 8; r++)
                sheet.SetCell(new CellAddress(sheet.Id, r, (uint)(3 + c)), new NumberValue(r * 10 + c));
        }

        var table = new StructuredTableModel
        {
            Id = 1,
            Name = tableName,
            DisplayName = tableName,
            Range = new GridRange(new CellAddress(sheet.Id, 4, 3), new CellAddress(sheet.Id, 8, (uint)(2 + columns.Length))),
        };
        for (var c = 0; c < columns.Length; c++)
            table.Columns.Add(new StructuredTableColumnModel(c + 1, columns[c]));
        sheet.StructuredTables.Add(table);
        return (workbook, sheet);
    }

    [Theory]
    [InlineData("=ROW(Tbl[[#This Row],[Value]])", 6)]
    [InlineData("=ROW(Tbl[@Value])", 6)]
    [InlineData("=COLUMN(Tbl[@Value])", 4)]
    [InlineData("=ROW(Tbl[[#This Row],[Value]])-ROW(Tbl[[#Headers],[Rank]])", 2)]
    [InlineData("=ROWS(Tbl[@Value])", 1)]
    public void ReferenceFunctions_TakeThisRowStructuredReferenceAsReference(string formula, double expected)
    {
        var (workbook, sheet) = BuildTable("Tbl", "Rank", "Value", "Other");
        _eval.Evaluate(formula, sheet, workbook, new CellAddress(sheet.Id, 6, 5))
            .Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=SUM(Tbl[[Field 4 ]])", 264)]
    [InlineData("=SUM(Tbl[Field 4 ])", 264)]
    [InlineData("=SUM(Tbl[[Field 2]])", 260)]
    [InlineData("=Tbl[[#This Row],[Field 4 ]]", 71)]
    public void StructuredReference_ColumnNameWithEdgeSpaces_Resolves(string formula, double expected)
    {
        var (workbook, sheet) = BuildTable("Tbl", "Field 2", "Field 4 ");
        _eval.Evaluate(formula, sheet, workbook, new CellAddress(sheet.Id, 7, 4))
            .Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void StructuredReference_TableNameStartingWithBackslash_Resolves()
    {
        var (workbook, sheet) = BuildTable("\\_Prime.1", "Name", "Number");
        _eval.Evaluate("=SUM(\\_Prime.1[Number])", sheet, workbook).Should().Be(new NumberValue(264));
    }

    [Fact]
    public void Intersection_SheetQualifiedColumnAndRow_ReturnsSharedCell()
    {
        var workbook = new Workbook("t");
        var host = workbook.AddSheet("Host");
        var data = workbook.AddSheet("Tabelle2");
        data.SetCell(new CellAddress(data.Id, 11, 5), new NumberValue(5));
        data.SetCell(new CellAddress(data.Id, 12, 6), new NumberValue(7));

        _eval.Evaluate("=Tabelle2!E:E Tabelle2!11:11", host, workbook, new CellAddress(host.Id, 7, 1))
            .Should().Be(new NumberValue(5));
        _eval.Evaluate("=SUM(Tabelle2!E:F Tabelle2!11:12)", host, workbook, new CellAddress(host.Id, 7, 1))
            .Should().Be(new NumberValue(12));
        _eval.Evaluate("=SUM(Tabelle2!E1:E20 Tabelle2!A11:Z11)", host, workbook, new CellAddress(host.Id, 7, 1))
            .Should().Be(new NumberValue(5));
    }

    [Fact]
    public void ExternalIndexZero_NamesTheWorkbookItself()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Defines");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(142));
        workbook.DefineNamedRange("NR_Global_B2", new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 2, 2)));

        _eval.Evaluate("=SUM([0]!NR_Global_B2)", sheet, workbook).Should().Be(new NumberValue(142));
    }

    [Fact]
    public void ExternalDefinedName_RefersToWithLeadingEquals_ReadsCachedValue()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Refs");
        var link = new ExternalLinkModel { PackagePart = "xl/externalLinks/externalLink1.xml", TargetUri = "56737.xlsx", TargetMode = "External" };
        link.SheetNames.Add("Uses");
        link.SheetNames.Add("Defines");
        link.DefinedNames.Add(new ExternalDefinedNameModel { Name = "NR_Global_B2", RefersTo = "='Defines'!$B$2" });
        link.DefinedNames.Add(new ExternalDefinedNameModel { Name = "NR_To_A1", RefersTo = "='Defines'!$A$1", SheetId = 1 });
        var cached = new ExternalCachedSheetModel { SheetId = 1 };
        cached.Values[(1, 1)] = new TextValue("Test A1");
        cached.Values[(2, 2)] = new NumberValue(142);
        link.CachedSheetData.Add(new ExternalCachedSheetModel { SheetId = 0 });
        link.CachedSheetData.Add(cached);
        workbook.ExternalLinks.Add(link);

        _eval.Evaluate("=[1]!NR_Global_B2", sheet, workbook).Should().Be(new NumberValue(142));
        _eval.Evaluate("=[1]Defines!NR_To_A1", sheet, workbook).Should().Be(new TextValue("Test A1"));
    }

    [Theory]
    [InlineData("=#REF!A2", "#REF!")]
    [InlineData("=SUM(#REF!$E15:$E20)", "#REF!")]
    [InlineData("=IF(#REF!$E15=\"\",\"\",#REF!$E15)", "#REF!")]
    [InlineData("=Sheet1!#REF!", "#REF!")]
    public void DeletedSheetReference_EvaluatesToRef(string formula, string expected) =>
        Eval(formula).Should().Be(new ErrorValue(expected));

    private (Workbook Workbook, Sheet Sheet) BuildCriteriaSheet()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        ScalarValue[] values = [new NumberValue(1), new BoolValue(true), new BoolValue(false), new TextValue("TRUE"),
            new TextValue("FALSE"), new BoolValue(true), new NumberValue(0)];
        for (var i = 0; i < values.Length; i++)
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(i + 1), 1), values[i]);
        return (workbook, sheet);
    }

    [Theory]
    [InlineData("=COUNTIF(A1:A7,\"<>TRUE\")", 5)]
    [InlineData("=COUNTIF(A1:A7,\"<>FALSE\")", 6)]
    [InlineData("=COUNTIF(A1:A7,\"<TRUE\")", 1)]
    [InlineData("=COUNTIF(A1:A7,\">FALSE\")", 2)]
    [InlineData("=COUNTIF(A1:A7,\"TRUE\")", 2)]
    [InlineData("=COUNTIF(A1:A7,TRUE)", 2)]
    public void Countif_LogicalCriteria_ComparesLogicalsOnly(string formula, double expected)
    {
        var (workbook, sheet) = BuildCriteriaSheet();
        _eval.Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void Trend_OneVariableInMatchingBlocks_PairsCellsInOrder()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        // y = 2x + 1 laid out in two 2x2 blocks.
        double[] xs = [1, 2, 3, 4];
        for (var i = 0; i < 4; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(1 + i / 2), (uint)(1 + i % 2)), new NumberValue(2 * xs[i] + 1));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(1 + i / 2), (uint)(3 + i % 2)), new NumberValue(xs[i]));
        }

        var result = _eval.Evaluate("=INDEX(TREND(A1:B2,C1:D2,10),1,1)", sheet, workbook);
        result.Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(21, 1e-9);
    }

    [Theory]
    [InlineData("=MAX(INDEX(($B$1:$B$4=\"x\")*$A$1:$A$4,0))", 30)]
    [InlineData("=INDEX(A1:A4+A1:A4,3,1)", 40)]
    public void LegacyFormula_IndexOfExpression_EvaluatesWholeArray(string formula, double expected)
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        double[] numbers = [10, 30, 20, 5];
        string[] keys = ["x", "x", "y", "x"];
        for (var i = 0; i < 4; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(i + 1), 1), new NumberValue(numbers[i]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(i + 1), 2), new TextValue(keys[i]));
        }

        var legacy = LegacyImplicitIntersectionRewriter.Rewrite(new Parser(new Lexer(formula[1..]).Tokenize()).Parse());
        _eval.Evaluate(legacy, sheet, workbook, new CellAddress(sheet.Id, 9, 6)).Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void Offset_DefinedNameArguments_ReadTheNamedCell()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint r = 1; r <= 6; r++)
            sheet.SetCell(new CellAddress(sheet.Id, r, 1), new NumberValue(r));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new NumberValue(2));
        workbook.DefineNamedRange("Lag", new GridRange(new CellAddress(sheet.Id, 1, 3), new CellAddress(sheet.Id, 1, 3)));

        _eval.Evaluate("=SUM(OFFSET(A6,-Lag-1,0,Lag,1))", sheet, workbook).Should().Be(new NumberValue(7));
        _eval.Evaluate("=SUM(OFFSET(A1,Lag,0,2,1))", sheet, workbook).Should().Be(new NumberValue(7));
    }
}
