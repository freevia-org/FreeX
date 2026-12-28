using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Replace All cases run in Excel through COM and compared with FreeX. Excel re-enters each
/// replaced cell as if typed, but keeps a cell typed with a leading apostrophe as text.
/// </summary>
public sealed class ReplaceAllExcelParityTests
{
    [Theory]
    [InlineData("'1,000", "1", "9", false, "9,000")]
    [InlineData("'1,000", "1,000", "5", true, "5")]
    [InlineData("'007", "7", "8", false, "008")]
    public void ACellTypedWithAnApostrophe_StaysTextAfterReplace(string typed, string find, string replace, bool entireCell, string expected)
    {
        using var session = CreateSession(out var sheet, typed);

        session.ReplaceAllValues(find, replace, FormulasOn(sheet), matchEntireCell: entireCell).Success.Should().BeTrue();

        sheet.GetValue(1, 1).Should().Be(new TextValue(expected));
    }

    [Fact]
    public void ReplacingWithFormulaText_EntersAFormula()
    {
        using var session = CreateSession(out var sheet, "Apple");

        session.ReplaceAllValues("Apple", "=1+1", FormulasOn(sheet), matchEntireCell: true).Success.Should().BeTrue();

        var cell = sheet.GetCell(CellAddress.Parse("A1", sheet.Id))!;
        cell.HasFormula.Should().BeTrue();
        cell.FormulaText.Should().Be("1+1");
    }

    [Fact]
    public void ReplacingWithBrokenFormulaText_KeepsItAsText()
    {
        using var session = CreateSession(out var sheet, "Apple");

        session.ReplaceAllValues("Apple", "=1+", FormulasOn(sheet), matchEntireCell: true).Success.Should().BeTrue();

        sheet.GetValue(1, 1).Should().Be(new TextValue("=1+"));
    }

    [Theory]
    [InlineData("TRUE", true)]
    [InlineData("false", false)]
    public void ReplacingWithTrueOrFalse_EntersALogicalValue(string replacement, bool expected)
    {
        using var session = CreateSession(out var sheet, "a");

        session.ReplaceAllValues("a", replacement, FormulasOn(sheet), matchEntireCell: true).Success.Should().BeTrue();

        sheet.GetValue(1, 1).Should().Be(new BoolValue(expected));
    }

    [Fact]
    public void ReplacingWithAnErrorLiteral_EntersTheError()
    {
        using var session = CreateSession(out var sheet, "a");

        session.ReplaceAllValues("a", "#N/A", FormulasOn(sheet), matchEntireCell: true).Success.Should().BeTrue();

        sheet.GetValue(1, 1).Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void TypingALeadingApostrophe_IsRememberedAndSaved()
    {
        using var session = CreateSession(out var sheet, "'007");
        sheet.GetCell(CellAddress.Parse("A1", sheet.Id))!.QuotePrefix.Should().BeTrue();

        using var stream = new MemoryStream();
        new FreeX.Core.IO.XlsxFileAdapter().Save(session.Workbook, stream);
        stream.Position = 0;
        var reloaded = new FreeX.Core.IO.XlsxFileAdapter().Load(stream);

        var reloadedSheet = reloaded.Sheets[0];
        reloadedSheet.GetCell(CellAddress.Parse("A1", reloadedSheet.Id))!.QuotePrefix.Should().BeTrue();
        reloadedSheet.GetValue(1, 1).Should().Be(new TextValue("007"));
    }

    [Fact]
    public void TypingOverAnApostropheCell_ClearsTheApostrophe()
    {
        using var session = CreateSession(out var sheet, "'007");
        session.SelectCell(CellAddress.Parse("A1", sheet.Id));

        session.CommitCellText("7").Success.Should().BeTrue();

        sheet.GetCell(CellAddress.Parse("A1", sheet.Id))!.QuotePrefix.Should().BeFalse();
        sheet.GetValue(1, 1).Should().Be(new NumberValue(7));
    }

    private static FindOptions FormulasOn(Sheet sheet) =>
        new(FindWithin.Sheet, sheet.Id, LookIn: FindLookIn.Formulas);

    private static WorkbookSession CreateSession(out Sheet sheet, string a1)
    {
        var session = new WorkbookSessionFactory().CreateNew(240, 320);
        sheet = session.ActiveSheet;
        session.SelectCell(CellAddress.Parse("A1", sheet.Id));
        session.CommitCellText(a1).Success.Should().BeTrue();
        session.SelectCell(CellAddress.Parse("D20", sheet.Id));
        return session;
    }
}
