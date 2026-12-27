using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionMultiRangeCopyTests
{
    [Fact]
    public void MultiAreaCopyRetainsVisualOwnershipUntilAnEdit()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var a = new CellAddress(sheet.Id, 1, 1);
        var c = new CellAddress(sheet.Id, 1, 3);
        sheet.SetCell(a, new TextValue("A"));
        sheet.SetCell(c, new TextValue("C"));
        var ranges = new[] { new GridRange(a, a), new GridRange(c, c) };
        session.SelectRanges(ranges[0], ranges);
        var copy = session.TryCopySelectedRangeText();
        copy.Success.Should().BeTrue();
        copy.ClipboardMarker.Should().NotBeNullOrEmpty();
        session.HasPendingClipboardMarquee.Should().BeTrue();
        session.SelectCell(new CellAddress(sheet.Id, 2, 1));
        session.CommitCellText("changed").Success.Should().BeTrue();
        session.HasPendingClipboardMarquee.Should().BeFalse();
    }

    [Fact]
    // Excel joins the areas of a multiple selection into one block and pastes their formulas as
    // values (formatting is kept).
    public void MultiAreaPaste_JoinsTheAreas_PastesFormulasAsValues_AndKeepsStyles()
    {
        var (session, sheet) = CreateSeededSession();
        using (session)
        {
            var first = Cell(sheet, 1, 1);
            var third = Cell(sheet, 1, 3);
            var destination = Cell(sheet, 5, 5);
            var gap = Cell(sheet, 5, 6);
            var last = Cell(sheet, 5, 7);
            var style = session.Workbook.RegisterStyle(new CellStyle { Bold = true });
            var formula = FreeX.Core.Model.Cell.FromFormula("B1+1");
            formula.StyleId = style;
            sheet.SetCell(first, formula);
            sheet.SetCell(gap, new TextValue("keep"));
            session.SelectRanges(new GridRange(first, first),
                [new GridRange(first, first), new GridRange(third, third)]);
            var copy = session.TryCopySelectedRangeText();
            session.SelectCell(destination);

            var paste = session.PasteClipboardTextAtActiveCell(copy.Text, clipboardMarker: copy.ClipboardMarker);

            paste.Success.Should().BeTrue();
            sheet.GetCell(destination)!.HasFormula.Should().BeFalse();
            sheet.GetCell(destination)!.StyleId.Should().Be(style);
            sheet.GetValue(gap.Row, gap.Col).Should().Be(new TextValue("c1"));
            sheet.GetValue(last.Row, last.Col).Should().Be(BlankValue.Instance);
        }
    }

    [Fact]
    public void MultiAreaCopyIncludesCellsOutsideTheViewport()
    {
        var (session, sheet) = CreateSeededSession();
        using (session)
        {
            var first = Cell(sheet, 1, 1);
            var distant = Cell(sheet, 500, 1);
            sheet.SetCell(distant, new TextValue("offscreen"));
            var ranges = new[] { new GridRange(first, first), new GridRange(distant, distant) };
            session.SelectRanges(ranges[0], ranges);
            var result = session.TryCopySelectedRangeText();
            result.Success.Should().BeTrue();
            result.Text.Should().Be("a1\r\noffscreen");
        }
    }

    [Fact]
    public void CopyMultipleAreas_InternalPaste_JoinsTheAreasIntoOneBlock()
    {
        var (session, sheet) = CreateSeededSession();
        var a = new GridRange(Cell(sheet, 1, 1), Cell(sheet, 2, 1));
        var c = new GridRange(Cell(sheet, 1, 3), Cell(sheet, 2, 3));
        session.SelectRanges(a, new[] { a, c });
        var copied = session.TryCopySelectedRangeText();
        copied.ClipboardMarker.Should().NotBeNullOrWhiteSpace();
        var destination = Cell(sheet, 5, 1);
        var gap = Cell(sheet, 5, 2);
        sheet.SetCell(gap, new TextValue("keep"));
        session.SelectCell(destination);

        var result = session.PasteClipboardTextAtActiveCell(copied.Text, clipboardMarker: copied.ClipboardMarker);

        result.Success.Should().BeTrue();
        sheet.GetValue(destination).Should().Be(new TextValue("a1"));
        sheet.GetValue(gap).Should().Be(new TextValue("c1"));
        sheet.GetValue(Cell(sheet, 6, 2)).Should().Be(new TextValue("c2"));
        sheet.GetCell(Cell(sheet, 5, 3)).Should().BeNull();
    }

    [Fact]
    public void TryCopySelectedRangeText_SameRowAreas_ProducesSideBySideBlock()
    {
        var (session, sheet) = CreateSeededSession();
        // A1:A2 and C1:C2 — same rows, gap at column B.
        var a = new GridRange(Cell(sheet, 1, 1), Cell(sheet, 2, 1));
        var c = new GridRange(Cell(sheet, 1, 3), Cell(sheet, 2, 3));
        session.SelectRanges(a, new[] { a, c });

        var result = session.TryCopySelectedRangeText();

        result.Success.Should().BeTrue();
        result.Text.Should().Be("a1\tc1\r\na2\tc2");
    }

    [Fact]
    public void TryCopySelectedRangeText_SameColumnAreas_ProducesStackedBlock()
    {
        var (session, sheet) = CreateSeededSession();
        // A1:B1 and A3:B3 — same columns, gap at row 2.
        var top = new GridRange(Cell(sheet, 1, 1), Cell(sheet, 1, 2));
        var bottom = new GridRange(Cell(sheet, 3, 1), Cell(sheet, 3, 2));
        session.SelectRanges(top, new[] { top, bottom });

        var result = session.TryCopySelectedRangeText();

        result.Success.Should().BeTrue();
        result.Text.Should().Be("a1\tb1\r\na3\tb3");
    }

    [Fact]
    public void TryCopySelectedRangeText_NonCongruentAreas_Fails()
    {
        var (session, sheet) = CreateSeededSession();
        var a = new GridRange(Cell(sheet, 1, 1), Cell(sheet, 2, 1));
        var b = new GridRange(Cell(sheet, 3, 2), Cell(sheet, 4, 2));
        session.SelectRanges(a, new[] { a, b });

        var result = session.TryCopySelectedRangeText();

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void TryCutSelectedRangeText_MultipleAreas_Fails()
    {
        var (session, sheet) = CreateSeededSession();
        var a = new GridRange(Cell(sheet, 1, 1), Cell(sheet, 2, 1));
        var c = new GridRange(Cell(sheet, 1, 3), Cell(sheet, 2, 3));
        session.SelectRanges(a, new[] { a, c });

        var result = session.TryCutSelectedRangeText();

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().NotBeNullOrWhiteSpace();
    }

    private static CellAddress Cell(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    private static (WorkbookSession Session, Sheet Sheet) CreateSeededSession()
    {
        var workbook = new Workbook("Book");
        workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var sheet = workbook.Sheets.Single();

        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("a1"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("a2"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("b1"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("a3"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new TextValue("b3"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("c1"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new TextValue("c2"));

        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
        return (session, sheet);
    }
}
