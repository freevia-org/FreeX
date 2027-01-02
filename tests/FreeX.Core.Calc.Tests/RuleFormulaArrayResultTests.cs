using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

// Excel evaluates a conditional-format or custom data-validation formula as an array formula and
// uses the top-left value when the result is a range or an array. FreeX treated every multi-cell
// result as FALSE, so =$A$1:$A$5=$A1 on E1:E5 marked nothing where Excel marks E1. Each expected
// pattern (one digit per row of E1:E5, 1 = formatted / valid) was measured in Excel 365 with
// A1:A5 = 1..5, B1:B5 = 2, C1:C5 = a, bb, ccc, (blank), e and E1:E5 = 1.
public class RuleFormulaArrayResultTests
{
    [Theory]
    [InlineData("SUM($A$1:$A$5*$B$1:$B$5)=30", "11111", "11111")]
    [InlineData("SUM(--($A$1:$A$5>2))=3", "11111", "11111")]
    [InlineData("MAX(IF($A$1:$A$5>3,$A$1:$A$5))=5", "11111", "11111")]
    [InlineData("AND($A$1:$A$5>0)", "11111", "11111")]
    [InlineData("OR($A1:$A5=3)", "11100", "11100")]
    [InlineData("$A1:$A5>2", "00111", "00111")]
    [InlineData("INDEX($A$1:$A$5*2,ROW())=ROW()*2", "11111", "11111")]
    [InlineData("COUNT(1/($A$1:$A$5>2))=3", "11111", "11111")]
    [InlineData("SUM(LEN($C$1:$C$5))=7", "11111", "11111")]
    [InlineData("MIN($A$1:$A$5+$A1)=1+$A1", "11111", "11111")]
    [InlineData("SUMPRODUCT(($A$1:$A$5>2)*1)=3", "11111", "11111")]
    [InlineData("SUM(IF($A$1:$A$5>$A1,1,0))=2", "00100", "00100")]
    [InlineData("ISNUMBER(MATCH($A1*2,$A$1:$A$5*$B$1:$B$5,0))", "11111", "11111")]
    [InlineData("TRANSPOSE($A$1:$A$5)=$A1", "10000", "10000")]
    [InlineData("$A$1:$A$5=$A1", "10000", "10000")]
    [InlineData("$C1:$C5=\"bb\"", "01000", "01000")]
    [InlineData("IF($A$1:$A$5>2,TRUE)", "00000", "00000")]
    [InlineData("$B$1:$B$5*0", "00000", "00000")]
    [InlineData("SEQUENCE(3)=ROW()", "10000", "10000")]
    [InlineData("FILTER($A$1:$A$5,$A$1:$A$5>3)=4", "11111", "11111")]
    public void ARuleFormula_IsEvaluatedAsExcelDoes(string formula, string formatted, string valid)
    {
        var (workbook, sheet, range) = CreateSheet();
        var fill = new CellColor(255, 0, 0);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = range,
            Priority = 1,
            RuleType = CfRuleType.Formula,
            FormulaText = formula,
            FormatIfTrue = new CellStyle { FillColor = fill },
        });
        var validation = new DataValidation { AppliesTo = range, Type = DvType.Custom, Formula1 = formula, AllowBlank = false };

        var viewport = new ViewportService().GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 2000, 2000));

        string.Concat(Enumerable.Range(1, 5).Select(row =>
                viewport.Cells.Any(cell => cell.Row == row && cell.Col == 5 && cell.Style?.FillColor == fill) ? "1" : "0"))
            .Should().Be(formatted);
        string.Concat(Enumerable.Range(1, 5).Select(row =>
                DataValidationService.Validate(validation, new NumberValue(1), sheet, new CellAddress(sheet.Id, (uint)row, 5), workbook) is null ? "1" : "0"))
            .Should().Be(valid);
    }

    private static (Workbook Workbook, Sheet Sheet, GridRange Range) CreateSheet()
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("Sheet1");
        string[] text = ["a", "bb", "ccc", "", "e"];
        for (uint row = 1; row <= 5; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), Cell.FromValue(new NumberValue(row)));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), Cell.FromValue(new NumberValue(2)));
            if (text[row - 1].Length > 0)
                sheet.SetCell(new CellAddress(sheet.Id, row, 3), Cell.FromValue(new TextValue(text[row - 1])));
            sheet.SetCell(new CellAddress(sheet.Id, row, 5), Cell.FromValue(new NumberValue(1)));
        }

        return (workbook, sheet, new GridRange(new CellAddress(sheet.Id, 1, 5), new CellAddress(sheet.Id, 5, 5)));
    }
}
