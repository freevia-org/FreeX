using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;
using Xunit;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Formulas over a linked workbook that is not open, recalculated from the values the link
/// cached, as Excel 365 recalculates them (CalculateFull with the source file missing).
/// TEXTJOIN over the linked workbook's range gave #REF!, and SUM over a linked workbook's name
/// whose range the cache holds only in part gave #VALUE!, each replacing the value the file had.
/// </summary>
public sealed class LinkedWorkbookCacheRecalcTests
{
    [Fact]
    public void TextjoinOverALinkedRange_JoinsTheCachedValues()
    {
        var (workbook, sheet) = Build();
        Set(sheet, 1, "TEXTJOIN(\"-\",TRUE,[1]Data!$B$1:$B$4)", new TextValue("old"));
        Set(sheet, 2, "TEXTJOIN(\"-\",FALSE,[1]Data!$B$1:$B$5)", new TextValue("old"));
        Set(sheet, 3, "TEXTJOIN(\"-\",TRUE,[1]!Txt)", new TextValue("old"));

        Recalculate(workbook);

        sheet.GetValue(1, 1).Should().Be(new TextValue("a-b-c-d"));
        sheet.GetValue(2, 1).Should().Be(new TextValue("a-b-c-d-"));
        sheet.GetValue(3, 1).Should().Be(new TextValue("a-b-c-d"));
    }

    [Fact]
    public void LinkedNameWhoseRangeIsCachedInPart_KeepsItsValue()
    {
        // Wide covers B3:E9; the cache holds B3 only, so the other cells can't be told apart from
        // blanks. The cell keeps its value, as a reference to the same cells does.
        var (workbook, sheet) = Build();
        Set(sheet, 1, "SUM([1]!Wide)", new NumberValue(5));
        Set(sheet, 2, "SUM([1]Data!$B$3:$E$9)", new NumberValue(5));

        Recalculate(workbook);

        sheet.GetValue(1, 1).Should().Be(new NumberValue(5));
        sheet.GetValue(2, 1).Should().Be(new NumberValue(5));
    }

    [Fact]
    public void FormulaOverALinkAndALocalCell_IsRecalculatedFromTheCache()
    {
        var (workbook, sheet) = Build();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new NumberValue(1));
        Set(sheet, 1, "[1]Data!$A$1+C1", new NumberValue(2));
        Set(sheet, 2, "SUM([1]!Vals)*C1", new NumberValue(10));

        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new NumberValue(100));
        Recalculate(workbook);

        sheet.GetValue(1, 1).Should().Be(new NumberValue(101));
        sheet.GetValue(2, 1).Should().Be(new NumberValue(1000));
    }

    private static (Workbook Workbook, Sheet Sheet) Build()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Local");
        var link = new ExternalLinkModel { PackagePart = "xl/externalLinks/externalLink1.xml", TargetUri = @"E:\Data\Src.xlsx", TargetMode = "External" };
        link.SheetNames.Add("Data");
        link.DefinedNames.Add(new ExternalDefinedNameModel { Name = "Txt", RefersTo = "='Data'!$B$1:$B$4" });
        link.DefinedNames.Add(new ExternalDefinedNameModel { Name = "Vals", RefersTo = "='Data'!$A$1:$A$4" });
        link.DefinedNames.Add(new ExternalDefinedNameModel { Name = "Wide", RefersTo = "='Data'!$B$3:$E$9" });
        var cache = new ExternalCachedSheetModel { SheetId = 0 };
        string[] texts = ["a", "b", "c", "d"];
        for (uint row = 1; row <= 4; row++)
        {
            cache.Values[(row, 1)] = new NumberValue(row);
            cache.Values[(row, 2)] = new TextValue(texts[row - 1]);
        }

        link.CachedSheetData.Add(cache);
        workbook.ExternalLinks.Add(link);
        return (workbook, sheet);
    }

    private static void Recalculate(Workbook workbook) =>
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);

    private static void Set(Sheet sheet, uint row, string formula, ScalarValue value) =>
        sheet.SetCell(new CellAddress(sheet.Id, row, 1), new Cell { FormulaText = formula, Value = value });
}
