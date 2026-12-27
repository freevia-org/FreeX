using FluentAssertions;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>Behaviour measured in desktop Excel 365 through the side-by-side harness and COM.</summary>
public sealed class ExcelEntryParityTests
{
    [Fact]
    public void AutoSum_OnABlankColumnBesideNumbers_TotalsEachRow()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row * 2));
            sheet.SetCell(new CellAddress(sheet.Id, row, 4), new NumberValue(row * 3));
        }

        var selection = new GridRange(new CellAddress(sheet.Id, 2, 5), new CellAddress(sheet.Id, 4, 5));

        AutoSumFormulaPlanner.TryCreateBlankSelectionPlans(sheet, "SUM", selection, out var plans).Should().BeTrue();
        plans.Select(p => p.Formula).Should().Equal("SUM(B2:D2)", "SUM(B3:D3)", "SUM(B4:D4)");
    }

    [Fact]
    public void AutoSum_OnABlankRowUnderNumbers_TotalsEachColumn()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        for (uint row = 1; row <= 3; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 2));
        }

        var selection = new GridRange(new CellAddress(sheet.Id, 4, 1), new CellAddress(sheet.Id, 4, 2));

        AutoSumFormulaPlanner.TryCreateBlankSelectionPlans(sheet, "SUM", selection, out var plans).Should().BeTrue();
        plans.Select(p => p.Formula).Should().Equal("SUM(A1:A3)", "SUM(B1:B3)");
    }

    [Fact]
    public void TypedFakeLeapDay_GetsADateFormat_LikeOtherTypedDates()
    {
        var workbook = new FreeX.Core.Model.Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        session.SelectRange(new FreeX.Core.Model.GridRange(
            new FreeX.Core.Model.CellAddress(sheet.Id, 1, 1), new FreeX.Core.Model.CellAddress(sheet.Id, 1, 1)));

        session.CommitCellText("2/29/1900");

        var cell = sheet.GetCell(1, 1)!;
        cell.Value.Should().Be(new DateTimeValue(60));
        workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be("m/d/yyyy");
    }

    [Theory]
    [InlineData("#N/A", "#N/A")]
    [InlineData("#n/a", "#N/A")]
    [InlineData("#DIV/0!", "#DIV/0!")]
    [InlineData("#VALUE!", "#VALUE!")]
    public void TypedErrorLiteral_IsStoredAsTheError_AsInExcel(string typed, string code)
    {
        CellEntryParser.ParseScalarValue(typed).Should().Be(new ErrorValue(code));
    }

    [Theory]
    [InlineData("#N/A text")]
    [InlineData("#hashtag")]
    [InlineData("#")]
    public void HashText_ThatIsNotAnError_StaysText(string typed)
    {
        CellEntryParser.ParseScalarValue(typed).Should().Be(new TextValue(typed));
    }

    [Theory]
    [InlineData("=DATE(2026,1,1)+1", "m/d/yyyy")]
    [InlineData("=NOW()", "m/d/yyyy h:mm")]
    [InlineData("=TIME(10,30,0)", "h:mm AM/PM")]
    [InlineData("=PMT(0.05/12,36,10000)", "$#,##0.00_);[Red]($#,##0.00)")]
    [InlineData("=A1+1", "$#,##0.00")]
    [InlineData("=SUM(A1,1)", "$#,##0.00")]
    [InlineData("=A1*2", "$#,##0.00")]
    [InlineData("=DATE(2026,2,1)-DATE(2026,1,1)", "General")]
    [InlineData("=ABS(A1)", "General")]
    [InlineData("=YEAR(DATE(2026,1,1))", "General")]
    [InlineData("=EDATE(DATE(2026,1,1),1)", "General")]
    [InlineData("=IRR({-1000,300,400,500})", "0%")]
    [InlineData("=RATE(36,-300,9000)", "0%")]
    public void TypedFormula_InAGeneralCell_TakesExcelsImpliedFormat(string formula, string expected)
    {
        // The implied currency format follows the current culture; the expectations are en-US.
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var currency = workbook.GetStyle(StyleId.Default).Clone();
        currency.NumberFormat = "$#,##0.00";
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(5));
        sheet.GetCell(1, 1)!.StyleId = workbook.RegisterStyle(currency);

        var cell = CellEntryParser.CreateCell(formula, new CellAddress(sheet.Id, 2, 3), useR1C1ReferenceStyle: false, workbook);

        workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be(expected);
    }

    [Theory]
    [InlineData("=A1+1%", "0.00%")]
    [InlineData("=1%+A1", "0.00%")]
    [InlineData("=A1-0.5", "0.00%")]
    [InlineData("=1%+1", "0.00%")]
    [InlineData("=A1+1", "0%")]
    [InlineData("=A1+A1", "0%")]
    [InlineData("=A1*2", "General")]
    [InlineData("=SUM(A1,1%)", "General")]
    public void TypedFormula_OverAPercent_TakesExcelsFormat(string formula, string expected)
    {
        // Measured in Excel 365: A1 typed as 12%.
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1),
            CellEntryParser.CreateCell("12%", new CellAddress(sheet.Id, 1, 1), useR1C1ReferenceStyle: false, workbook));

        var cell = CellEntryParser.CreateCell(formula, new CellAddress(sheet.Id, 3, 1), useR1C1ReferenceStyle: false, workbook);

        workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be(expected);
    }

    [Theory]
    [InlineData("=A1+30", "m/d/yyyy")]
    [InlineData("=A1-1", "m/d/yyyy")]
    [InlineData("=A1*2", "m/d/yyyy")]
    [InlineData("=30+A1", "m/d/yyyy")]
    [InlineData("=A1", "m/d/yyyy")]
    [InlineData("=A1+B1", "m/d/yyyy")]
    public void TypedFormula_OverATypedDate_ShowsADate_AsInExcel(string formula, string expected)
    {
        // Measured in Excel 365: A1 typed as 2026-01-31, B1 typed as $1,250.50.
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1),
            CellEntryParser.CreateCell("2026-01-31", new CellAddress(sheet.Id, 1, 1), useR1C1ReferenceStyle: false, workbook));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2),
            CellEntryParser.CreateCell("$1,250.50", new CellAddress(sheet.Id, 1, 2), useR1C1ReferenceStyle: false, workbook));

        var cell = CellEntryParser.CreateCell(formula, new CellAddress(sheet.Id, 3, 1), useR1C1ReferenceStyle: false, workbook);

        workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be(expected);
    }

    [Theory]
    [InlineData("en-US", "$#,##0.00_);[Red]($#,##0.00)")]
    [InlineData("de-DE", "#,##0.00 \"€\";[Red]-#,##0.00 \"€\"")]
    public void CurrencyFormat_FollowsTheUsersLocale(string cultureName, string expected)
    {
        FormulaEntryNumberFormatPlanner.CurrencyFormat(new System.Globalization.CultureInfo(cultureName)).Should().Be(expected);
    }

    [Theory]
    [InlineData("=PV(6%,10,-1000)")]
    [InlineData("=FV(4%/12,120,-200)")]
    public void CurrencyFormula_WidensADefaultWidthColumnLikeATypedNumber(string formula)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 6);
        var cell = CellEntryParser.CreateCell(formula, address, useR1C1ReferenceStyle: false, workbook);

        var widen = WorkbookCellEditService.PlanEntryColumnWiden(workbook, address, [(address, cell)]);

        widen.Should().NotBeNull("Excel shows \"$29,449.96 \" by widening the column, not ####");
    }

    [Fact]
    public void TypedDateTime_WidensForTheTimeToo()
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var cell = CellEntryParser.CreateCell("1/2/2025 14:00", address, useR1C1ReferenceStyle: false, workbook);

        WorkbookCellEditService.PlanEntryColumnWiden(workbook, address, [(address, cell)]).Should().NotBeNull();
    }
}
