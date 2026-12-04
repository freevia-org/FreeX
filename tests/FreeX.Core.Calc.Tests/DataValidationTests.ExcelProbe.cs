using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>
/// Excel-parity probes for data validation: every expectation was measured against real Excel with
/// Range.Validation.Value (round probes-cf-dv).
/// </summary>
public partial class DataValidationTests
{
    private static bool IsValid(DataValidation dv, ScalarValue value) => DataValidationService.Validate(dv, value) is null;

    private static bool IsValid(DataValidation dv, ScalarValue value, Sheet sheet, Workbook workbook) =>
        DataValidationService.Validate(dv, value, sheet, new CellAddress(sheet.Id, 1, 1), workbook) is null;

    [Fact]
    public void Decimal_Between_ComparesBoundsAtFifteenSignificantDigits()
    {
        var dv = new DataValidation { Type = DvType.Decimal, Operator = DvOperator.Between, Formula1 = "0.1", Formula2 = "0.9" };

        IsValid(dv, new NumberValue(0.1)).Should().BeTrue();
        IsValid(dv, new NumberValue(0.0999999999)).Should().BeFalse("1e-10 below the bound is a different value, not noise");
        IsValid(dv, new NumberValue(0.099999999999999)).Should().BeFalse("it differs from 0.1 at the 15th digit");
        IsValid(dv, new NumberValue(0.09999999999999999)).Should().BeTrue("16 significant digits collapse onto the bound");
    }

    [Fact]
    public void Decimal_GreaterThan_SeesATinyExcessOverTheBound()
    {
        var dv = new DataValidation { Type = DvType.Decimal, Operator = DvOperator.GreaterThan, Formula1 = "0.1" };

        IsValid(dv, new NumberValue(0.1000000001)).Should().BeTrue();
        IsValid(dv, new NumberValue(0.1)).Should().BeFalse();
    }

    [Fact]
    public void Decimal_Equal_TreatsPointOnePlusPointTwoAsPointThree_ButNotAHigherDigitDifference()
    {
        var dv = new DataValidation { Type = DvType.Decimal, Operator = DvOperator.Equal, Formula1 = "0.3" };

        IsValid(dv, new NumberValue(0.1 + 0.2)).Should().BeTrue();
        IsValid(dv, new NumberValue(0.30000000000001)).Should().BeFalse();
    }

    [Fact]
    public void WholeNumber_IsAnExactIntegerTest()
    {
        var dv = new DataValidation { Type = DvType.WholeNumber, Operator = DvOperator.Between, Formula1 = "-1000", Formula2 = "1000" };

        IsValid(dv, new NumberValue(5)).Should().BeTrue();
        IsValid(dv, new NumberValue(0.1 * 3 * 10)).Should().BeFalse("3.0000000000000004 is not a whole number to Excel");
        IsValid(dv, new NumberValue(100 * 1.1)).Should().BeFalse("110.00000000000001 is not a whole number to Excel");
        IsValid(dv, new NumberValue(5.00000000001)).Should().BeFalse();
    }

    [Fact]
    public void ListLiteral_DropsOnlyLeadingSpacesOfAnItem_AndTrimsTheEntry()
    {
        // "a,b ,c" has the items a, "b " and c: a trailing space stays part of the item, so neither "b" nor "b "
        // (trimmed to "b" before comparing) matches it.
        var trailing = new DataValidation { Type = DvType.List, Formula1 = "a,b ,c" };
        IsValid(trailing, new TextValue("a")).Should().BeTrue();
        IsValid(trailing, new TextValue(" a ")).Should().BeTrue("the typed entry is trimmed");
        IsValid(trailing, new TextValue("b")).Should().BeFalse();
        IsValid(trailing, new TextValue("b ")).Should().BeFalse();
        IsValid(trailing, new TextValue("B")).Should().BeFalse("a literal list is case sensitive");

        var leading = new DataValidation { Type = DvType.List, Formula1 = "a, b,c" };
        IsValid(leading, new TextValue("b")).Should().BeTrue("leading spaces of an item are dropped");
        IsValid(leading, new TextValue(" b")).Should().BeTrue();
    }

    [Fact]
    public void ListFromRange_DistinguishesTheNumberOneFromTheText1()
    {
        var (wb, sheet) = MakeWorkbook();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), Cell.FromValue(new NumberValue(1)));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 4), Cell.FromValue(new NumberValue(2)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 4), Cell.FromValue(new TextValue("3")));
        var dv = new DataValidation
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 1)),
            Type = DvType.List,
            Formula1 = "=$D$1:$D$3"
        };

        IsValid(dv, new NumberValue(1), sheet, wb).Should().BeTrue();
        IsValid(dv, new TextValue("1"), sheet, wb).Should().BeFalse("the source holds the number 1, not the text \"1\"");
        IsValid(dv, new NumberValue(3), sheet, wb).Should().BeFalse("the source holds the text \"3\"");
        IsValid(dv, new TextValue("3"), sheet, wb).Should().BeTrue();
    }

    [Fact]
    public void TextLength_MeasuresANumberThroughExcelGeneralText()
    {
        // LEN(0.1+0.2) is 3 ("0.3": 15 significant digits), and LEN(0.000001) is 8.
        var three = new DataValidation { Type = DvType.TextLength, Operator = DvOperator.Equal, Formula1 = "3" };
        IsValid(three, new NumberValue(0.1 + 0.2)).Should().BeTrue();
        IsValid(three, new NumberValue(1.5)).Should().BeTrue();

        var eight = new DataValidation { Type = DvType.TextLength, Operator = DvOperator.Equal, Formula1 = "8" };
        IsValid(eight, new NumberValue(0.000001)).Should().BeTrue();
    }
}
