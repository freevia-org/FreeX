using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Paste Special with Add/Subtract/Multiply/Divide, checked against Excel through COM for every
/// pairing of number, numeric text, text, blank, TRUE, error and formula on each side. A live
/// formula on either side is always combined as text; otherwise a non-numeric constant on either
/// side (text, TRUE/FALSE, an error), or blank on both, leaves the destination untouched.
/// </summary>
public sealed class PasteSpecialOperationExcelParityTests
{
    [Theory]
    // Destination formula + constant source: the formula stays live, or is left alone.
    [InlineData(PasteCellsMode.All, "'12", "=A1+1", "(A1+1)+12", 14d)]
    [InlineData(PasteCellsMode.All, "TRUE", "=A1+1", "A1+1", 2d)]
    [InlineData(PasteCellsMode.All, "#N/A", "=A1+1", "A1+1", 2d)]
    [InlineData(PasteCellsMode.All, "5", "=\"t\"", "(\"t\")+5", "#VALUE!")]
    [InlineData(PasteCellsMode.All, "'12", "=1/0", "(1/0)+12", "#DIV/0!")]
    // Source formula: combined whatever it evaluates to, onto a number, numeric text or blank.
    [InlineData(PasteCellsMode.All, "=\"a\"", "10", "10+(\"a\")", "#VALUE!")]
    [InlineData(PasteCellsMode.All, "=\"a\"", "", "0+(\"a\")", "#VALUE!")]
    [InlineData(PasteCellsMode.All, "=1", "'4", "4+(1)", 5d)]
    [InlineData(PasteCellsMode.All, "=\"a\"", "=A1+1", "(A1+1)+(\"a\")", "#VALUE!")]
    [InlineData(PasteCellsMode.Formulas, "=NA()", "=\"t\"", "(\"t\")+(NA())", "#VALUE!")]
    // Values: a formula's result is pasted as a constant, but TRUE/FALSE from a formula counts as 1/0.
    [InlineData(PasteCellsMode.Values, "=TRUE", "=A1+1", "(A1+1)+1", 3d)]
    [InlineData(PasteCellsMode.Values, "=\"5\"", "=A1+1", "(A1+1)+5", 7d)]
    [InlineData(PasteCellsMode.Values, "=TRUE", "10", null, 11d)]
    // Constant pairs: TRUE, errors and text on either side leave the cell unchanged.
    [InlineData(PasteCellsMode.All, "TRUE", "10", null, 10d)]
    [InlineData(PasteCellsMode.All, "#N/A", "10", null, 10d)]
    [InlineData(PasteCellsMode.All, "TRUE", "", null, null)]
    [InlineData(PasteCellsMode.All, "5", "TRUE", null, true)]
    [InlineData(PasteCellsMode.All, "=1", "TRUE", null, true)]
    [InlineData(PasteCellsMode.All, "5", "#DIV/0!", null, "#DIV/0!")]
    [InlineData(PasteCellsMode.All, "'12", "10", null, 22d)]
    public void AddMatchesExcel(PasteCellsMode mode, string source, string destination, string? expectedFormula, object? expectedValue)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        Type(session, sheet, "A1", "1");
        Type(session, sheet, "B1", source);
        Type(session, sheet, "D1", destination);

        session.SelectCell(CellAddress.Parse("B1", sheet.Id));
        var copy = session.TryCopySelectedRangeText();
        session.SelectCell(CellAddress.Parse("D1", sheet.Id));
        session.PasteSpecialClipboardAtActiveCell(
            copy.Text, mode, new PasteSpecialOptions(Operation: PasteSpecialOperation.Add),
            clipboardMarker: session.OwnedCellClipboardMarker).Success.Should().BeTrue();
        session.RecalculateWorkbook();

        var cell = sheet.GetCell(CellAddress.Parse("D1", sheet.Id));
        (cell?.HasFormula == true ? cell.FormulaText : null).Should().Be(expectedFormula);
        var value = sheet.GetValue(1, 4);
        switch (expectedValue)
        {
            case null: value.Should().Be(BlankValue.Instance); break;
            case double number: value.Should().Be(new NumberValue(number)); break;
            case bool boolean: value.Should().Be(new BoolValue(boolean)); break;
            case string error: value.Should().BeOfType<ErrorValue>().Which.Code.Should().Be(error); break;
        }
    }

    [Theory]
    [InlineData("=\"t\"+NA()", "#VALUE!")]
    [InlineData("=\"t\"*(1/0)", "#VALUE!")]
    [InlineData("=\"t\"^NA()", "#VALUE!")]
    [InlineData("=NA()+\"t\"", "#N/A")]
    [InlineData("=\"5\"+NA()", "#N/A")]
    [InlineData("=\"t\"&NA()", "#N/A")]
    [InlineData("=\"t\"=NA()", "#N/A")]
    public void ArithmeticConvertsTheLeftOperandBeforeLookingAtARightError(string formula, string expected)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        Type(session, sheet, "A1", formula);

        sheet.GetValue(1, 1).Should().BeOfType<ErrorValue>().Which.Code.Should().Be(expected);
    }

    private static void Type(WorkbookSession session, Sheet sheet, string cell, string text)
    {
        if (text.Length == 0)
            return;
        session.SelectCell(CellAddress.Parse(cell, sheet.Id));
        session.CommitCellText(text).Success.Should().BeTrue();
    }
}
