using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;
using Xunit;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Names and links after a recalculation, as Excel shows them until the link is updated.
/// A name of this workbook that refers to a linked workbook (LinkName = [1]Data!$A$1) takes the
/// link's cached value. A name in the linked workbook that Excel could not cache (Excel writes
/// refersTo="#REF!" for one holding a calculation, [1]!Total) keeps the value Excel saved, where
/// it became #REF! or #NAME?.
/// </summary>
public sealed class LinkedNameRecalcTests
{
    [Fact]
    public void ANameReferringToALinkedWorkbook_TakesTheLinksCachedValue()
    {
        var (workbook, sheet) = Build();
        workbook.NamedFormulas["LinkName"] = "[1]Data!$A$1";
        workbook.NamedFormulas["LinkList"] = "[1]Data!$A$1:$A$2";
        Set(sheet, 1, "=LinkName", 0);
        Set(sheet, 2, "=LinkName*2", 0);
        Set(sheet, 3, "=SUM(LinkList)", 0);
        Set(sheet, 4, "=[1]!Local+1", 0);

        Recalculate(workbook);

        Values(sheet).Should().Equal(42d, 84d, 50d, 43d);
    }

    [Theory]
    [InlineData("#REF!")]
    [InlineData(null)]
    public void ANameInALinkedWorkbookWithNoCachedValue_KeepsItsLastValue(string? refersTo)
    {
        var (workbook, sheet) = Build();
        workbook.ExternalLinks[0].DefinedNames.Add(new ExternalDefinedNameModel { Name = "Total", RefersTo = refersTo });
        Set(sheet, 1, "=[1]!Total", 50);
        Set(sheet, 2, "=[1]!Total*2", 100);
        Set(sheet, 3, "=[1]Data!Total", 50);
        Set(sheet, 4, "=[1]!Total+[1]!Local", 92);

        Recalculate(workbook);

        Values(sheet).Should().Equal(50d, 100d, 50d, 92d);
    }

    private static (Workbook Workbook, Sheet Sheet) Build()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Local");
        var link = new ExternalLinkModel { PackagePart = "xl/externalLinks/externalLink1.xml", TargetUri = @"E:\Data\Src.xlsx", TargetMode = "External" };
        link.SheetNames.Add("Data");
        link.DefinedNames.Add(new ExternalDefinedNameModel { Name = "Local", RefersTo = "='Data'!$A$1" });
        var cache = new ExternalCachedSheetModel { SheetId = 0 };
        cache.Values[(1, 1)] = new NumberValue(42);
        cache.Values[(2, 1)] = new NumberValue(8);
        link.CachedSheetData.Add(cache);
        workbook.ExternalLinks.Add(link);
        return (workbook, sheet);
    }

    private static void Recalculate(Workbook workbook) =>
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

    private static void Set(Sheet sheet, uint row, string formula, double value) =>
        sheet.SetCell(new CellAddress(sheet.Id, row, 1), new Cell { FormulaText = formula.TrimStart('='), Value = new NumberValue(value) });

    private static double[] Values(Sheet sheet) =>
        Enumerable.Range(1, 4)
            .Select(row => sheet.GetValue((uint)row, 1) is NumberValue number ? number.Value : double.NaN)
            .ToArray();
}
