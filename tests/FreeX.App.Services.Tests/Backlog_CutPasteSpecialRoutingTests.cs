using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Regression coverage for Backlog item "paste-special-cut-routing" (part a): Cut + "Paste Special
/// &gt; Formulas" (and the "Formulas and Number Formats" content kind, which the UI exposes via
/// mode == PasteCellsMode.All) must be treated as an Excel MOVE, not a copy+clear.
///
/// Before this fix, TryCreateCutMoveCommand (see WorkbookSession.cs) only routed the plain default
/// "Paste" gesture and Paste Special &gt; Values through MoveRangeCommand's reference-fixup
/// semantics (R20-paste-special-operations-1). Every other Paste Special variant -- including
/// Formulas -- fell back to CreateInternalPasteCommand + ClearContentsCommand, which:
///   (a) mis-rewrites the MOVED formula's own references as a relative-copy offset instead of
///       leaving them unchanged (move semantics), and
///   (b) never rewrites OTHER formulas that referenced the cut cells to follow the move.
/// This test file exercises both symptoms for mode == Formulas, plus the FormulasAndNumberFormats
/// content kind, through WorkbookSession's public Cut/Paste-Special API -- mirroring the existing
/// R20_CutPasteSpecialRefsTests.cs pattern for Paste Special &gt; Values.
/// </summary>
public sealed class Backlog_paste_special_cut_routing_Tests
{
    [Theory]
    [InlineData(PasteSpecialContentKind.AllUsingSourceTheme, false)]
    [InlineData(PasteSpecialContentKind.AllUsingSourceTheme, true)]
    [InlineData(PasteSpecialContentKind.AllMergingConditionalFormats, false)]
    [InlineData(PasteSpecialContentKind.AllMergingConditionalFormats, true)]
    public void FullFormatCutVariants_MoveReferencesAndConditionalRules(PasteSpecialContentKind kind, bool crossSheet)
    {
        var workbook = CreateWorkbook();
        var source = workbook.Sheets.Single();
        var destination = crossSheet ? workbook.AddSheet("Sheet2") : source;
        var b2 = new CellAddress(source.Id, 2, 2);
        var c5 = new CellAddress(source.Id, 5, 3);
        var d4 = new CellAddress(destination.Id, 4, 4);
        source.SetCell(b2, new NumberValue(42));
        source.SetFormula(c5, "B2+1");
        source.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(b2, b2), RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan, Value1 = "5", FormatIfTrue = new CellStyle { Bold = true }, Priority = 1
        });
        destination.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(d4, d4), RuleType = CfRuleType.CellValue,
            Operator = CfOperator.LessThan, Value1 = "2", FormatIfTrue = new CellStyle { Italic = true }, Priority = 2
        });
        var session = CreateSession(new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false));
        session.RecalculateWorkbook();
        session.SelectCell(b2);
        var clipboard = session.CutSelectedRangeText();
        if (crossSheet)
            session.SelectSheet(destination.Id).Should().BeTrue();
        session.SelectCell(d4);

        session.PasteSpecialClipboardAtActiveCell(clipboard, PasteCellsMode.All,
            new PasteSpecialOptions(ContentKind: kind)).Success.Should().BeTrue();

        source.GetCell(b2).Should().BeNull();
        destination.GetCell(d4)!.Value.Should().Be(new NumberValue(42));
        source.GetCell(c5)!.FormulaText.Should().Be(crossSheet ? "Sheet2!D4+1" : "D4+1");
        destination.ConditionalFormats.Should().Contain(rule => rule.AppliesTo == new GridRange(d4, d4) && rule.Value1 == "5");
        if (kind == PasteSpecialContentKind.AllMergingConditionalFormats)
            destination.ConditionalFormats.Should().Contain(rule => rule.AppliesTo == new GridRange(d4, d4) && rule.Value1 == "2");
        session.UndoLastEdit().Success.Should().BeTrue();
        source.GetCell(b2)!.Value.Should().Be(new NumberValue(42));
        source.ConditionalFormats.Should().Contain(rule => rule.AppliesTo == new GridRange(b2, b2) && rule.Value1 == "5");
        destination.ConditionalFormats.Should().Contain(rule => rule.AppliesTo == new GridRange(d4, d4) && rule.Value1 == "2");
    }

    [Theory]
    [InlineData(PasteSpecialContentKind.ValuesAndNumberFormats)]
    [InlineData(PasteSpecialContentKind.ValuesAndSourceFormatting)]
    [InlineData(PasteSpecialContentKind.AllExceptBorders)]
    public void CrossSheetCutFormatVariants_KeepReferencesAndApplyRequestedFormatting(PasteSpecialContentKind kind)
    {
        var workbook = CreateWorkbook();
        var source = workbook.Sheets.Single();
        var destination = workbook.AddSheet("Sheet2");
        var a1 = new CellAddress(source.Id, 1, 1);
        var b2 = new CellAddress(source.Id, 2, 2);
        var c5 = new CellAddress(source.Id, 5, 3);
        var d4 = new CellAddress(destination.Id, 4, 4);
        source.SetCell(a1, new NumberValue(42));
        source.SetFormula(b2, "A1");
        source.SetFormula(c5, "B2+1");
        var sourceStyle = workbook.RegisterStyle(new CellStyle
        {
            NumberFormat = "0.00", Bold = true, BorderTop = new CellBorder(BorderStyle.Thin)
        });
        var destinationStyle = workbook.RegisterStyle(new CellStyle
        {
            NumberFormat = "#,##0", Italic = true, BorderTop = new CellBorder(BorderStyle.Double)
        });
        source.GetCell(b2)!.StyleId = sourceStyle;
        destination.SetStyleOnly(d4.Row, d4.Col, destinationStyle);
        var session = CreateSession(new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false));
        session.RecalculateWorkbook();
        session.SelectCell(b2);
        var clipboard = session.CutSelectedRangeText();
        session.SelectSheet(destination.Id).Should().BeTrue();
        session.SelectCell(d4);

        session.PasteSpecialClipboardAtActiveCell(clipboard, PasteCellsMode.All,
            new PasteSpecialOptions(ContentKind: kind)).Success.Should().BeTrue();

        source.GetCell(b2).Should().BeNull();
        source.GetCell(c5)!.FormulaText.Should().Be("Sheet2!D4+1");
        source.GetCell(c5)!.Value.Should().Be(new NumberValue(43));
        var cell = destination.GetCell(d4)!;
        cell.Value.Should().Be(new NumberValue(42));
        cell.FormulaText.Should().Be(kind == PasteSpecialContentKind.AllExceptBorders ? "Sheet1!A1" : null);
        var style = workbook.GetStyle(cell.StyleId);
        style.NumberFormat.Should().Be("0.00");
        style.Bold.Should().Be(kind != PasteSpecialContentKind.ValuesAndNumberFormats);
        style.Italic.Should().Be(kind == PasteSpecialContentKind.ValuesAndNumberFormats);
        style.BorderTop.Style.Should().Be(kind == PasteSpecialContentKind.ValuesAndSourceFormatting
            ? BorderStyle.Thin : BorderStyle.Double);

        session.UndoLastEdit().Success.Should().BeTrue();
        source.GetCell(b2)!.FormulaText.Should().Be("A1");
        source.GetCell(c5)!.FormulaText.Should().Be("B2+1");
        destination.GetEffectiveStyleId(d4.Row, d4.Col).Should().Be(destinationStyle);
        session.RedoLastEdit().Success.Should().BeTrue();
        source.GetCell(c5)!.FormulaText.Should().Be("Sheet2!D4+1");
        destination.GetCell(d4)!.StyleId.Should().Be(cell.StyleId);
    }

    [Theory]
    [InlineData(PasteCellsMode.Values, false)]
    [InlineData(PasteCellsMode.Formulas, false)]
    [InlineData(PasteCellsMode.All, true)]
    public void CrossSheetCutPasteSpecial_PreservesReferencesAndDestinationFormatting(PasteCellsMode mode, bool numberFormat)
    {
        var workbook = CreateWorkbook();
        var source = workbook.Sheets.Single();
        var destination = workbook.AddSheet("Sheet2");
        var a1 = new CellAddress(source.Id, 1, 1);
        var b2 = new CellAddress(source.Id, 2, 2);
        var c5 = new CellAddress(source.Id, 5, 3);
        var d4 = new CellAddress(destination.Id, 4, 4);
        source.SetCell(a1, new NumberValue(42));
        source.SetFormula(b2, "A1");
        source.SetFormula(c5, "B2+1");
        var sourceStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00", Bold = true });
        var destinationStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "#,##0", Italic = true });
        source.GetCell(b2)!.StyleId = sourceStyle;
        destination.SetStyleOnly(d4.Row, d4.Col, destinationStyle);
        var session = CreateSession(new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false));
        session.RecalculateWorkbook();
        session.SelectCell(b2);
        var clipboard = session.CutSelectedRangeText();
        session.SelectSheet(destination.Id).Should().BeTrue();
        session.SelectCell(d4);

        var options = numberFormat
            ? new PasteSpecialOptions(ContentKind: PasteSpecialContentKind.FormulasAndNumberFormats)
            : default;
        session.PasteSpecialClipboardAtActiveCell(clipboard, mode, options).Success.Should().BeTrue();

        source.GetCell(b2).Should().BeNull();
        destination.GetCell(d4)!.Value.Should().Be(new NumberValue(42));
        destination.GetCell(d4)!.FormulaText.Should().Be(mode == PasteCellsMode.Values ? null : "Sheet1!A1");
        source.GetCell(c5)!.FormulaText.Should().Be("Sheet2!D4+1");
        source.GetCell(c5)!.Value.Should().Be(new NumberValue(43));
        var finalStyle = workbook.GetStyle(destination.GetCell(d4)!.StyleId);
        finalStyle.Italic.Should().BeTrue();
        finalStyle.Bold.Should().BeFalse();
        finalStyle.NumberFormat.Should().Be(numberFormat ? "0.00" : "#,##0");

        session.UndoLastEdit().Success.Should().BeTrue();
        source.GetCell(b2)!.FormulaText.Should().Be("A1");
        source.GetCell(c5)!.FormulaText.Should().Be("B2+1");
        destination.GetCell(d4).Should().BeNull();
        destination.GetEffectiveStyleId(d4.Row, d4.Col).Should().Be(destinationStyle);

        session.RedoLastEdit().Success.Should().BeTrue();
        source.GetCell(b2).Should().BeNull();
        source.GetCell(c5)!.FormulaText.Should().Be("Sheet2!D4+1");
        destination.GetCell(d4)!.Value.Should().Be(new NumberValue(42));
        workbook.GetStyle(destination.GetCell(d4)!.StyleId).NumberFormat.Should().Be(numberFormat ? "0.00" : "#,##0");
    }

    [Fact]
    public void PasteSpecialFormulas_AfterCut_KeepsMovedFormulasOwnReferencesUnchanged()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b1 = new CellAddress(sheet.Id, 1, 2);
        var d5 = new CellAddress(sheet.Id, 5, 4);

        sheet.SetCell(a1, new NumberValue(42));
        sheet.SetFormula(b1, "A1");

        var session = CreateSession(new StartupWorkbookLoadResult(
            workbook,
            "Book.fxl",
            "Opened .fxl.",
            IsFallback: false));
        session.RecalculateWorkbook();
        sheet.GetCell(b1)!.Value.Should().Be(new NumberValue(42));

        session.SelectCell(b1);
        var clipboardText = session.CutSelectedRangeText();
        session.SelectCell(d5);

        var paste = session.PasteSpecialClipboardAtActiveCell(clipboardText, PasteCellsMode.Formulas, default);

        paste.Success.Should().BeTrue();

        // Move semantics: A1 is OUTSIDE the cut range, so the moved formula's own reference must
        // stay exactly "=A1" -- not get relative-shifted to "=A5" the way the legacy copy+clear
        // path (relative offset row+4/col+2) would produce.
        sheet.GetCell(b1).Should().BeNull();
        sheet.GetCell(d5)!.FormulaText.Should().Be("A1");
        sheet.GetCell(d5)!.Value.Should().Be(new NumberValue(42));
    }

    [Fact]
    public void PasteSpecialFormulas_AfterCut_RewritesDependentFormulaToFollowTheMove()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b1 = new CellAddress(sheet.Id, 1, 2);
        var c5 = new CellAddress(sheet.Id, 5, 3);
        var d1 = new CellAddress(sheet.Id, 1, 4);

        sheet.SetCell(a1, new NumberValue(10));
        sheet.SetFormula(b1, "A1");
        sheet.SetFormula(c5, "B1+5");

        var session = CreateSession(new StartupWorkbookLoadResult(
            workbook,
            "Book.fxl",
            "Opened .fxl.",
            IsFallback: false));
        session.RecalculateWorkbook();
        sheet.GetCell(c5)!.Value.Should().Be(new NumberValue(15));

        session.SelectCell(b1);
        var clipboardText = session.CutSelectedRangeText();
        session.SelectCell(d1);

        var paste = session.PasteSpecialClipboardAtActiveCell(clipboardText, PasteCellsMode.Formulas, default);

        paste.Success.Should().BeTrue();
        sheet.GetCell(b1).Should().BeNull();
        sheet.GetCell(d1)!.FormulaText.Should().Be("A1");

        // The OTHER formula that referenced the cut cell must re-point to the new location, just
        // like a plain cut+paste move -- not silently keep referencing the now-blank source cell
        // (which would leave it evaluating to 5 instead of 15).
        sheet.GetCell(c5)!.FormulaText.Should().Be("D1+5");
        sheet.GetCell(c5)!.Value.Should().Be(new NumberValue(15));
    }

    [Fact]
    public void PasteSpecialFormulas_AfterCut_KeepsDestinationsOwnPrePasteStyle()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b1 = new CellAddress(sheet.Id, 1, 2);
        var d5 = new CellAddress(sheet.Id, 5, 4);

        sheet.SetCell(a1, new NumberValue(10));
        sheet.SetFormula(b1, "A1");
        var sourceStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00" });
        sheet.GetCell(b1)!.StyleId = sourceStyle;
        var destinationStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "#,##0" });
        sheet.SetStyleOnly(d5.Row, d5.Col, destinationStyle);

        var session = CreateSession(new StartupWorkbookLoadResult(
            workbook,
            "Book.fxl",
            "Opened .fxl.",
            IsFallback: false));
        session.RecalculateWorkbook();

        session.SelectCell(b1);
        var clipboardText = session.CutSelectedRangeText();
        session.SelectCell(d5);

        var paste = session.PasteSpecialClipboardAtActiveCell(clipboardText, PasteCellsMode.Formulas, default);

        paste.Success.Should().BeTrue();
        sheet.GetCell(d5)!.FormulaText.Should().Be("A1");
        workbook.GetStyle(sheet.GetCell(d5)!.StyleId).NumberFormat.Should().Be("#,##0");
    }

    [Fact]
    public void PasteSpecialFormulasAndNumberFormats_AfterCut_KeepsOwnRefsAndMergesNumberFormat()
    {
        var workbook = CreateWorkbook();
        var sheet = workbook.Sheets.Single();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b1 = new CellAddress(sheet.Id, 1, 2);
        var d5 = new CellAddress(sheet.Id, 5, 4);

        sheet.SetCell(a1, new NumberValue(10));
        sheet.SetFormula(b1, "A1");
        var sourceStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00", Bold = true });
        sheet.GetCell(b1)!.StyleId = sourceStyle;
        var destinationStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "#,##0", Italic = true });
        sheet.SetStyleOnly(d5.Row, d5.Col, destinationStyle);

        var session = CreateSession(new StartupWorkbookLoadResult(
            workbook,
            "Book.fxl",
            "Opened .fxl.",
            IsFallback: false));
        session.RecalculateWorkbook();

        session.SelectCell(b1);
        var clipboardText = session.CutSelectedRangeText();
        session.SelectCell(d5);

        var paste = session.PasteSpecialClipboardAtActiveCell(
            clipboardText,
            PasteCellsMode.All,
            new PasteSpecialOptions(ContentKind: PasteSpecialContentKind.FormulasAndNumberFormats));

        paste.Success.Should().BeTrue();

        // Move semantics preserved: the moved formula's own reference is untouched.
        sheet.GetCell(b1).Should().BeNull();
        sheet.GetCell(d5)!.FormulaText.Should().Be("A1");

        // Number format comes from the moved (source) cell, but every other style attribute (e.g.
        // Italic) stays the destination's own pre-paste formatting.
        var finalStyle = workbook.GetStyle(sheet.GetCell(d5)!.StyleId);
        finalStyle.NumberFormat.Should().Be("0.00");
        finalStyle.Italic.Should().BeTrue();
        finalStyle.Bold.Should().BeFalse();
    }

    private static WorkbookSession CreateSession(StartupWorkbookLoadResult source) =>
        new WorkbookSessionFactory().Create(source, viewportHeight: 240, viewportWidth: 320);

    private static Workbook CreateWorkbook(string name = "Book")
    {
        var workbook = new Workbook(name);
        workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        return workbook;
    }
}
