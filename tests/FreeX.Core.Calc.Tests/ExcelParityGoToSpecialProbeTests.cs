using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>Go To Special (Range.SpecialCells, RowDifferences, Precedents ...) measured against Excel via COM.</summary>
public sealed class ExcelParityGoToSpecialProbeTests
{
    private static (Workbook Wb, Sheet Sheet) Build()
    {
        var (wb, sheet, _) = TestWorkbookFixture.CreateContext("gts");
        void N(string a, double v) => sheet.SetCell(Addr(sheet, a), new NumberValue(v));
        void T(string a, string v) => sheet.SetCell(Addr(sheet, a), new TextValue(v));
        void F(string a, string f) => sheet.SetFormula(Addr(sheet, a), f);
        N("A1", 1); T("B1", "t"); sheet.SetCell(Addr(sheet, "C1"), new BoolValue(true)); sheet.SetCell(Addr(sheet, "D1"), ErrorValue.NA);
        F("A2", "A1+1"); F("B2", "\"x\""); F("C2", "A1>0"); F("D2", "NA()"); F("E2", "\"\"");
        T("B3", " "); N("C3", 0); F("E3", "1/0");
        N("A4", 5); N("C4", 7);
        var fill = CellStyle.Default.Clone();
        fill.FillColor = new CellColor(255, 0, 0);
        sheet.SetCell(Addr(sheet, "B5"), BlankValue.Instance);
        sheet.GetCell(5, 2)!.StyleId = wb.RegisterStyle(fill);
        F("A6", "SUM(A1:A4)"); F("B6", "A6+C4");
        sheet.DataValidations.Add(new DataValidation { AppliesTo = new GridRange(Addr(sheet, "B7"), Addr(sheet, "B8")), Type = DvType.List, Formula1 = "a,b" });
        sheet.DataValidations.Add(new DataValidation { AppliesTo = new GridRange(Addr(sheet, "C8"), Addr(sheet, "C8")), Type = DvType.WholeNumber, Formula1 = "1", Formula2 = "9" });
        sheet.ConditionalFormats.Add(new ConditionalFormat { AppliesTo = new GridRange(Addr(sheet, "C2"), Addr(sheet, "C4")), RuleType = CfRuleType.CellValue });
        sheet.HiddenRows.Add(4);
        F("J1", "A1*2"); F("J2", "J1+A6"); F("K1", "J2+1");
        F("A10", "SEQUENCE(2,2)");
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(wb);
        return (wb, sheet);
    }

    private static CellAddress Addr(Sheet s, string a)
    {
        var col = 0u; var i = 0;
        while (i < a.Length && char.IsLetter(a[i])) { col = col * 26 + (uint)(char.ToUpperInvariant(a[i]) - 'A' + 1); i++; }
        return new CellAddress(s.Id, uint.Parse(a[i..]), col);
    }

    private static HashSet<string> Expand(string excel)
    {
        var set = new HashSet<string>();
        if (excel == "-") return set;
        foreach (var part in excel.Split(','))
        {
            var ends = part.Split(':');
            var s = Addr(new Sheet(new SheetId(Guid.Empty), "x"), ends[0]);
            var e = ends.Length > 1 ? Addr(new Sheet(new SheetId(Guid.Empty), "x"), ends[1]) : s;
            for (var r = s.Row; r <= e.Row; r++)
                for (var c = s.Col; c <= e.Col; c++)
                    set.Add(CellAddress.NumberToColumnName(c) + r);
        }
        return set;
    }

    private static HashSet<string> Names(IEnumerable<CellAddress> cells) => cells.Select(a => CellAddress.NumberToColumnName(a.Col) + a.Row).ToHashSet();

    private static GridRange Rng(Sheet s, string a, string b) => new(Addr(s, a), Addr(s, b));

    public static IEnumerable<object[]> Cases()
    {
        object[] C(string label, GoToSpecialKind kind, GoToSpecialValueTypes vt, string expected) => [label, kind, (int)vt, expected];
        yield return C("blanks", GoToSpecialKind.Blanks, GoToSpecialValueTypes.All, "E1,F1:I2,K2,A3,D3,F3:K3,B4,D4:K4,A5:B5,C5:K11,A7:B9");
        yield return C("constants all", GoToSpecialKind.Constants, GoToSpecialValueTypes.All, "A1:D1,B3,A4,C3:C4");
        yield return C("constants num", GoToSpecialKind.Constants, GoToSpecialValueTypes.Numbers, "A1,A4,C3:C4");
        yield return C("constants text", GoToSpecialKind.Constants, GoToSpecialValueTypes.Text, "B1,B3");
        yield return C("constants logical", GoToSpecialKind.Constants, GoToSpecialValueTypes.Logicals, "C1");
        yield return C("constants errors", GoToSpecialKind.Constants, GoToSpecialValueTypes.Errors, "D1");
        yield return C("constants num+text", GoToSpecialKind.Constants, GoToSpecialValueTypes.Numbers | GoToSpecialValueTypes.Text, "A1:B1,B3,A4,C3:C4");
        // Excel 365 reports only the anchor of a dynamic-array spill as a formula (members are neither constants nor formulas).
        yield return C("formulas all", GoToSpecialKind.Formulas, GoToSpecialValueTypes.All, "K1,A2:D2,J1:J2,E2:E3,A6:B6,A10");
        yield return C("formulas num", GoToSpecialKind.Formulas, GoToSpecialValueTypes.Numbers, "K1,A2,J1:J2,A6:B6,A10");
        yield return C("formulas text", GoToSpecialKind.Formulas, GoToSpecialValueTypes.Text, "B2,E2");
        yield return C("formulas logical", GoToSpecialKind.Formulas, GoToSpecialValueTypes.Logicals, "C2");
        yield return C("formulas errors", GoToSpecialKind.Formulas, GoToSpecialValueTypes.Errors, "D2,E3");
        yield return C("visible", GoToSpecialKind.VisibleCellsOnly, GoToSpecialValueTypes.All, "A1:L3,A5:L12");
        yield return C("cf", GoToSpecialKind.ConditionalFormats, GoToSpecialValueTypes.All, "C2:C4");
        yield return C("validation", GoToSpecialKind.DataValidation, GoToSpecialValueTypes.All, "B7,B8:C8");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void SpecialCellsMatchesExcel(string label, GoToSpecialKind kind, int valueTypes, string expected)
    {
        var (wb, sheet) = Build();
        var found = GoToSpecialService.Find(wb, sheet, Rng(sheet, "A1", "L12"), kind, Addr(sheet, "A1"), new GoToSpecialOptions((GoToSpecialValueTypes)valueTypes));
        Names(found).Should().BeEquivalentTo(Expand(expected), label);
    }

    [Fact]
    public void LastCellRegionAndArray()
    {
        var (wb, sheet) = Build();
        Names(GoToSpecialService.Find(wb, sheet, Rng(sheet, "A1", "L12"), GoToSpecialKind.LastCell)).Should().BeEquivalentTo(["K11"]);
        Names(GoToSpecialService.Find(wb, sheet, Rng(sheet, "A1", "A1"), GoToSpecialKind.CurrentRegion, Addr(sheet, "A1"))).Should().BeEquivalentTo(Expand("A1:E4"));
        Names(GoToSpecialService.Find(wb, sheet, Rng(sheet, "A10", "A10"), GoToSpecialKind.CurrentArray, Addr(sheet, "A10"))).Should().BeEquivalentTo(Expand("A10:B11"));
    }

    [Fact]
    public void BlanksAndVisibleInSmallRanges()
    {
        var (wb, sheet) = Build();
        Names(GoToSpecialService.Find(wb, sheet, Rng(sheet, "A1", "E3"), GoToSpecialKind.Blanks)).Should().BeEquivalentTo(Expand("E1,A3,D3"));
        Names(GoToSpecialService.Find(wb, sheet, Rng(sheet, "A3", "A5"), GoToSpecialKind.VisibleCellsOnly)).Should().BeEquivalentTo(Expand("A3,A5"));
    }

    [Theory]
    [InlineData("A1:E6", "A1", true, "B1:D2,B3:C3,E1:E3,B4:E4,B6:E6")]
    [InlineData("A1:E6", "A1", false, "A2:E3,A4:D6")]
    [InlineData("B1:D3", "C2", true, "B1:B3,D1:D3")]
    public void RowAndColumnDifferences(string range, string active, bool rows, string expected)
    {
        var (wb, sheet) = Build();
        var parts = range.Split(':');
        var found = GoToSpecialService.Find(wb, sheet, Rng(sheet, parts[0], parts[1]), rows ? GoToSpecialKind.RowDifferences : GoToSpecialKind.ColumnDifferences, Addr(sheet, active));
        Names(found).Should().BeEquivalentTo(Expand(expected));
    }

    [Theory]
    [InlineData("J2", GoToSpecialKind.Precedents, false, "J1,A6")]
    [InlineData("K1", GoToSpecialKind.Precedents, true, "J1:J2,A6,A1:A4")]
    [InlineData("A6", GoToSpecialKind.Precedents, false, "A1:A4")]
    [InlineData("A1", GoToSpecialKind.Dependents, false, "J1,A2,C2,A6")]
    [InlineData("A1", GoToSpecialKind.Dependents, true, "A2,C2,J2,A6:B6,J1:K1")]
    [InlineData("A6", GoToSpecialKind.Dependents, false, "J2,B6")]
    public void PrecedentsDependents(string cell, GoToSpecialKind kind, bool allLevels, string expected)
    {
        var (wb, sheet) = Build();
        var found = GoToSpecialService.Find(wb, sheet, Rng(sheet, cell, cell), kind, Addr(sheet, cell), new GoToSpecialOptions(AllLevels: allLevels));
        Names(found).Should().BeEquivalentTo(Expand(expected));
    }

    [Fact]
    public void BlanksLimitedToRectangleFromA1ToLastCell()
    {
        var (_, sheet, _) = TestWorkbookFixture.CreateContext("blanks");
        sheet.SetCell(Addr(sheet, "B2"), new NumberValue(1));
        sheet.SetCell(Addr(sheet, "C3"), new NumberValue(1));
        Names(GoToSpecialService.Find(sheet, Rng(sheet, "A1", "E5"), GoToSpecialKind.Blanks)).Should().BeEquivalentTo(Expand("B1,A1:A2,C1:C2,A3:B3"));
        GoToSpecialService.Find(sheet, Rng(sheet, "D4", "F6"), GoToSpecialKind.Blanks).Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, "A2,D2,B3:C3,E3")]
    [InlineData(false, "B1:E3")]
    public void DifferencesComparesFormulasRelativelyAndNeverEqualsConstants(bool columnDifferences, string expected)
    {
        var (wb, sheet, _) = TestWorkbookFixture.CreateContext("diff");
        void N(string a, double v) => sheet.SetCell(Addr(sheet, a), new NumberValue(v));
        void T(string a, string v) => sheet.SetCell(Addr(sheet, a), new TextValue(v));
        void F(string a, string f) => sheet.SetFormula(Addr(sheet, a), f);
        N("A1", 5); F("B1", "A1"); T("C1", "a"); F("D1", "A1+1"); N("E1", 1);
        F("A2", "2+3"); F("B2", "A2"); T("C2", "A"); F("D2", "$A$1+1"); N("E2", 1);
        N("A3", 5); F("B3", "A1"); F("C3", "\"a\""); F("D3", "A3+1"); F("E3", "1");
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(wb);
        var found = GoToSpecialService.Find(wb, sheet, Rng(sheet, "A1", "E3"), columnDifferences ? GoToSpecialKind.ColumnDifferences : GoToSpecialKind.RowDifferences, Addr(sheet, "A1"));
        Names(found).Should().BeEquivalentTo(Expand(expected));
    }
}
