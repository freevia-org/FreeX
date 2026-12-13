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
}
