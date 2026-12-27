using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Excel extends a total's range when a number is typed into the empty cell between the end of
/// the range and the total, e.g. a row inserted just above =SUM(B2:B4).
/// </summary>
public sealed class FormulaRangeAutoExtendTests
{
    [Fact]
    public void TypingANumberJustAboveTheTotal_ExtendsTheSum_AndOneUndoRevertsBoth()
    {
        var (session, sheet) = CreateSession();
        for (uint row = 2; row <= 4; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
        sheet.SetCell(new CellAddress(sheet.Id, 6, 2), Cell.FromFormula("SUM(B2:B4)"));
        sheet.SetCell(new CellAddress(sheet.Id, 6, 3), Cell.FromFormula("SUM($C$2:$C4)&\"B2:B4\""));
        session.SelectCell(new CellAddress(sheet.Id, 5, 2));

        session.CommitCellText("4").Success.Should().BeTrue();

        sheet.GetCell(6, 2)!.FormulaText.Should().Be("SUM(B2:B5)");
        sheet.GetValue(6, 2).Should().Be(new NumberValue(13));

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(5, 2).Should().BeNull();
        sheet.GetCell(6, 2)!.FormulaText.Should().Be("SUM(B2:B4)");
    }

    [Fact]
    public void TypingANumberLeftOfARowTotal_ExtendsIt_KeepingAbsoluteMarkers()
    {
        var (session, sheet) = CreateSession();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), Cell.FromFormula("SUM($A$1:$B$1)"));
        session.SelectCell(new CellAddress(sheet.Id, 1, 3));

        session.CommitCellText("3").Success.Should().BeTrue();

        sheet.GetCell(1, 4)!.FormulaText.Should().Be("SUM($A$1:$C$1)");
    }

    [Theory]
    [InlineData("SUM(Table1[B2:B4])+SUM(B2:B4)", "SUM(Table1[B2:B4])+SUM(B2:B5)")]
    [InlineData("SUM(Table1[[#All],[B2:B4]])+SUM($B$2:$B$4)", "SUM(Table1[[#All],[B2:B4]])+SUM($B$2:$B$5)")]
    [InlineData("SUM('Name B2:B4'!A1)+SUM(B2:B4)", "SUM('Name B2:B4'!A1)+SUM(B2:B5)")]
    [InlineData("SUM('O''Brien B2:B4'!A1)+SUM(B2:B4)", "SUM('O''Brien B2:B4'!A1)+SUM(B2:B5)")]
    [InlineData("SUM(B2:B4)&\"B2:B4 \"\"B2:B4\"\"\"", "SUM(B2:B5)&\"B2:B4 \"\"B2:B4\"\"\"")]
    [InlineData("SUM(Other!B2:B4)+SUM(B2:B4)", "SUM(Other!B2:B4)+SUM(B2:B5)")]
    public void Extension_OnlyRewritesLocalRangesOutsideQuotedAndStructuredReferences(string formula, string expected)
    {
        var (_, sheet) = CreateSession();
        sheet.SetCell(new CellAddress(sheet.Id, 6, 2), Cell.FromFormula(formula));

        var plan = FormulaRangeAutoExtender.TryPlan(
            sheet, new CellAddress(sheet.Id, 5, 2), Cell.FromValue(new NumberValue(4)), previousCell: null);

        plan.Should().NotBeNull();
        plan!.Value.Address.Should().Be(new CellAddress(sheet.Id, 6, 2));
        plan.Value.NewCell.FormulaText.Should().Be(expected);
    }

    [Theory]
    [InlineData("SUM(Table1[B2:B4])")]
    [InlineData("SUM(Table1[[#All],[B2:B4]])")]
    [InlineData("SUM('Name B2:B4'!A1)")]
    [InlineData("SUM(Other!B2:B4)")]
    public void Extension_DoesNotPlanWhenOnlyNonLocalOrQuotedReferencesMatch(string formula)
    {
        var (_, sheet) = CreateSession();
        sheet.SetCell(new CellAddress(sheet.Id, 6, 2), Cell.FromFormula(formula));

        FormulaRangeAutoExtender.TryPlan(
            sheet, new CellAddress(sheet.Id, 5, 2), Cell.FromValue(new NumberValue(4)), previousCell: null)
            .Should().BeNull();
    }

    [Theory]
    [InlineData("text")]
    [InlineData("=1+1")]
    public void NonNumberEntries_DoNotExtend(string typed)
    {
        var (session, sheet) = CreateSession();
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), Cell.FromFormula("SUM(A2:A2)"));
        session.SelectCell(new CellAddress(sheet.Id, 3, 1));

        session.CommitCellText(typed).Success.Should().BeTrue();

        sheet.GetCell(4, 1)!.FormulaText.Should().Be("SUM(A2:A2)");
    }

    [Fact]
    public void ATotalTwoRowsBelow_IsNotExtended()
    {
        var (session, sheet) = CreateSession();
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(3));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), Cell.FromFormula("SUM(A2:A4)"));
        session.SelectCell(new CellAddress(sheet.Id, 5, 1));

        session.CommitCellText("8").Success.Should().BeTrue();

        sheet.GetCell(1, 3)!.FormulaText.Should().Be("SUM(A2:A4)");
    }

    private static (WorkbookSession Session, Sheet Sheet) CreateSession()
    {
        var workbook = new Workbook("Book");
        workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        return (session, workbook.Sheets.Single());
    }
}
