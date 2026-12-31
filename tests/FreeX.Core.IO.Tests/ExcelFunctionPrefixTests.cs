using System.IO.Compression;
using System.Text.RegularExpressions;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Functions newer than a file format are stored with Excel's prefix (_xlfn., _xlfn._xlws.);
/// without it Excel reads the call as an unknown name and shows #NAME?. The expected text is what
/// Excel itself writes for each format.
/// </summary>
public sealed class ExcelFunctionPrefixTests
{
    [Theory]
    [InlineData("IMAGE(\"https://example.com/a.png\")", "_xlfn.IMAGE(\"https://example.com/a.png\")")]
    [InlineData("STOCKHISTORY(\"MSFT\",1)", "_xlfn.STOCKHISTORY(\"MSFT\",1)")]
    [InlineData("XMATCH(1,B1:B3)", "_xlfn.XMATCH(1,B1:B3)")]
    [InlineData("REGEXTEST(\"a\",\"a\")", "_xlfn.REGEXTEST(\"a\",\"a\")")]
    [InlineData("TRIMRANGE(B1:B3)", "_xlfn.TRIMRANGE(B1:B3)")]
    [InlineData("SUM(FILTER(B1:B3,B1:B3>1))", "SUM(_xlfn._xlws.FILTER(B1:B3,B1:B3>1))")]
    [InlineData("ISO.CEILING(1.5)", "ISO.CEILING(1.5)")]
    public void Xlsx_StoresEachFunctionWithExcelsPrefix(string formula, string stored)
    {
        var xml = SheetXml(Save(new XlsxFileAdapter(), Workbook(formula)), "xl/worksheets/sheet1.xml");

        FormulaOf(xml).Should().Be(stored);
    }

    // .xlsb stores a function after the BIFF function table by name. The 2007 functions that are
    // not in the table (ISO.CEILING) carry _xlfn. there, as in .xls, though .xlsx writes them bare;
    // JIS is stored bare in every format.
    [Theory]
    [InlineData("IMAGE(\"https://example.com/a.png\")", "_xlfn.IMAGE(\"https://example.com/a.png\")")]
    [InlineData("TRANSLATE(\"a\")", "_xlfn.TRANSLATE(\"a\")")]
    [InlineData("ISO.CEILING(1.5)", "_xlfn.ISO.CEILING(1.5)")]
    [InlineData("WORKDAY.INTL(1,1)", "_xlfn.WORKDAY.INTL(1,1)")]
    [InlineData("JIS(\"a\")", "JIS(\"a\")")]
    [InlineData("GETPIVOTDATA(\"Qty\",B1)", "GETPIVOTDATA(\"Qty\",B1)")]
    public void Xlsb_StoresEachFunctionWithExcelsPrefix(string formula, string stored)
    {
        var workbook = Workbook(formula);
        var result = new XlsbFileAdapter().SaveWithWarnings(workbook, new MemoryStream());
        result.Warnings.Should().BeEmpty();

        using var xlsx = new MemoryStream();
        XlsbPackageReader.Convert(new MemoryStream(Save(new XlsbFileAdapter(), workbook)), xlsx);

        FormulaOf(SheetXml(xlsx.ToArray(), "xl/worksheets/sheet1.xml")).Should().Be(stored);
        Reload(new XlsbFileAdapter(), workbook).GetCell(1, 1)!.FormulaText.Should().Be(formula);
    }

    // ODDLYIELD takes 7 or 8 arguments; the table said 8 or 9, so a 7-argument call was saved to
    // .xlsb and .xls as its value.
    [Fact]
    public void Oddlyield_WithSevenArguments_IsKeptInXlsb()
    {
        var workbook = Workbook("ODDLYIELD(45000,45300,44900,0.05,99,100,2)");

        new XlsbFileAdapter().SaveWithWarnings(workbook, new MemoryStream()).Warnings.Should().BeEmpty();
        Reload(new XlsbFileAdapter(), workbook).GetCell(1, 1)!.FormulaText.Should().Be("ODDLYIELD(45000,45300,44900,0.05,99,100,2)");
    }

    // Every function newer than Excel 2003 was a bare name in a FreeX .xls, which Excel showed as
    // @@CONCAT(...) and #NAME?. Excel calls them through hidden _xlfn. NAME records.
    [Theory]
    [InlineData("CONCAT(\"a\",\"b\")", "_xlfn.CONCAT")]
    [InlineData("XLOOKUP(1,B1:B3,B1:B3)", "_xlfn.XLOOKUP")]
    [InlineData("IFERROR(1/0,2)", "_xlfn.IFERROR")]
    [InlineData("SUM(FILTER(B1:B3,B1:B3>1))", "_xlfn._xlws.FILTER")]
    public void Xls_CallsNewerFunctionsThroughExcelsHiddenNames(string formula, string name)
    {
        var bytes = Save(new LegacyXlsFileAdapter(), Workbook(formula));

        var hssf = new HSSFWorkbook(new MemoryStream(bytes));
        var cell = (HSSFCell)hssf.GetSheetAt(0).GetRow(0).GetCell(0);
        cell.CellFormula.Should().Contain(name + "(");
        var record = hssf.GetName(name);
        record.Should().NotBeNull();
        record!.IsFunctionName.Should().BeTrue();
        new LegacyXlsFileAdapter().Load(new MemoryStream(bytes)).Sheets[0].GetCell(1, 1)!.FormulaText.Should().Be(formula);
    }

    // A function called by name takes the references passed to it as references, as Excel stores
    // them; NPOI made them values, which Excel showed as SUMIFS(@B1:B3,...) and #VALUE!.
    [Theory]
    [InlineData("SUMIFS(B1:B3,B1:B3,\">1\")")]
    [InlineData("XLOOKUP(2,B1:B3,B1:B3)")]
    [InlineData("SUM(IFS(B1>0,B1:B3,TRUE,0))")]
    public void Xls_PassesReferencesToANamedCallAsReferences(string formula)
    {
        var bytes = Save(new LegacyXlsFileAdapter(), Workbook(formula));

        var cell = (HSSFCell)new HSSFWorkbook(new MemoryStream(bytes)).GetSheetAt(0).GetRow(0).GetCell(0);
        var tokens = ((NPOI.HSSF.Record.Aggregates.FormulaRecordAggregate)cell.CellValueRecord).FormulaTokens;
        tokens.OfType<NPOI.SS.Formula.PTG.AreaPtg>().Should().OnlyContain(area => area.PtgClass == NPOI.SS.Formula.PTG.Ptg.CLASS_REF);
        tokens.OfType<NPOI.SS.Formula.PTG.NamePtg>().Should().OnlyContain(name => name.PtgClass == NPOI.SS.Formula.PTG.Ptg.CLASS_REF);
        if (formula.StartsWith("SUM(", StringComparison.Ordinal))
            tokens.OfType<NPOI.SS.Formula.PTG.FuncVarPtg>().Single(call => call.FunctionIndex == 255)
                .PtgClass.Should().Be(NPOI.SS.Formula.PTG.Ptg.CLASS_REF, "SUM takes a reference");
    }

    [Fact]
    public void Xls_NamedCallInADefinedName_PassesReferences()
    {
        var workbook = Workbook("Twice");
        workbook.NamedFormulas["Twice"] = "SUMIFS(Sheet1!$B$1:$B$3,Sheet1!$B$1:$B$3,\">1\")*2";

        var hssf = new HSSFWorkbook(new MemoryStream(Save(new LegacyXlsFileAdapter(), workbook)));
        var record = (NPOI.HSSF.Record.NameRecord)typeof(HSSFName)
            .GetField("_definedNameRec", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(hssf.GetName("Twice"))!;

        record.NameDefinition.OfType<NPOI.SS.Formula.PTG.Area3DPtg>()
            .Should().HaveCount(2).And.OnlyContain(area => area.PtgClass == NPOI.SS.Formula.PTG.Ptg.CLASS_REF);
    }

    // Excel stores a formula that spills as an array formula over the cells it fills. As a one-cell
    // formula, Excel took FILTER(B1:B3,B1:B3>1) for its own row only and showed #CALC!.
    [Fact]
    public void Xls_StoresASpillingFormulaAsAnArrayFormulaOverItsCells()
    {
        var workbook = Workbook("FILTER(B1:B3,B1:B3>1)");

        var bytes = Save(new LegacyXlsFileAdapter(), workbook);

        var cell = (HSSFCell)new HSSFWorkbook(new MemoryStream(bytes)).GetSheetAt(0).GetRow(0).GetCell(0);
        cell.IsPartOfArrayFormulaGroup.Should().BeTrue();
        cell.ArrayFormulaRange.FormatAsString().Should().Be("A1:A2");
        var reloaded = new LegacyXlsFileAdapter().Load(new MemoryStream(bytes)).Sheets[0];
        reloaded.GetCell(1, 1)!.FormulaText.Should().Be("FILTER(B1:B3,B1:B3>1)");
        reloaded.GetValue(2, 1).Should().Be(new NumberValue(3));
    }

    // =LAMBDA(x,x*2)(3) calls the LAMBDA directly. The .xlsb writer could not parse the second
    // argument list and saved the value.
    [Theory]
    [InlineData("LAMBDA(x,x*2)(3)", 6)]
    [InlineData("LAMBDA(x,y,x+y)(2,4)", 6)]
    [InlineData("LAMBDA(1)()", 1)]
    public void Xlsb_KeepsADirectLambdaCall(string formula, double value)
    {
        var workbook = Workbook(formula);
        new XlsbFileAdapter().SaveWithWarnings(workbook, new MemoryStream()).Warnings.Should().BeEmpty();

        var reloaded = Reload(new XlsbFileAdapter(), workbook);

        reloaded.GetCell(1, 1)!.FormulaText.Should().Be(formula);
        reloaded.GetValue(1, 1).Should().Be(new NumberValue(value));
    }

    // A parameter holding a LAMBDA is called by its _xlpm. name; written bare, Excel showed #NAME?.
    [Fact]
    public void ACalledLetParameter_IsStoredAsAParameter()
    {
        var workbook = Workbook("LET(f,LAMBDA(n,n+1),f(5))");

        FormulaOf(SheetXml(Save(new XlsxFileAdapter(), workbook), "xl/worksheets/sheet1.xml"))
            .Should().Be("_xlfn.LET(_xlpm.f,_xlfn.LAMBDA(_xlpm.n,_xlpm.n+1),_xlpm.f(5))");

        using var xlsx = new MemoryStream();
        XlsbPackageReader.Convert(new MemoryStream(Save(new XlsbFileAdapter(), workbook)), xlsx);
        FormulaOf(SheetXml(xlsx.ToArray(), "xl/worksheets/sheet1.xml")).Should().Contain(",_xlpm.f(5))");
        SheetXml(xlsx.ToArray(), "xl/workbook.xml").Should().NotContain("name=\"_xlpm._xlpm.");
    }

    // A parameter with the name of a built-in function does not change a call of that function.
    [Fact]
    public void ACallOfABuiltInFunction_IsNotTakenForAParameterOfTheSameName()
    {
        var workbook = Workbook("LET(sum,2,SUM(sum,1))");

        FormulaOf(SheetXml(Save(new XlsxFileAdapter(), workbook), "xl/worksheets/sheet1.xml"))
            .Should().Be("_xlfn.LET(_xlpm.sum,2,SUM(_xlpm.sum,1))");
    }

    private static Workbook Workbook(string formula)
    {
        var workbook = new Workbook("Prefixes");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromFormula(formula));
        for (uint row = 1; row <= 3; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new Cell { Value = new NumberValue(row) });
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);
        return workbook;
    }

    private static byte[] Save(IFileAdapter adapter, Workbook workbook)
    {
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        return stream.ToArray();
    }

    private static Sheet Reload(IFileAdapter adapter, Workbook workbook) =>
        adapter.Load(new MemoryStream(Save(adapter, workbook))).Sheets[0];

    private static string SheetXml(byte[] package, string part)
    {
        using var archive = new ZipArchive(new MemoryStream(package));
        using var reader = new StreamReader(archive.GetEntry(part)!.Open());
        return reader.ReadToEnd();
    }

    private static string FormulaOf(string sheetXml) =>
        System.Net.WebUtility.HtmlDecode(Regex.Match(sheetXml, @"<(?:\w+:)?c r=""A1""[^>]*>\s*<(?:\w+:)?f[^>]*>([^<]*)<").Groups[1].Value);
}
