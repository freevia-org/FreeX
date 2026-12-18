using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class ExternalMultiAreaPasteTests
{
    [Fact]
    public void ExternalTablePastesIntoEveryMatchingAreaAndUndoRestoresAll()
    {
        var workbook = new Workbook("Book");
        var first = workbook.AddSheet("First");
        var second = workbook.AddSheet("Second");
        var a = GridRange.Parse("A1:B2", first.Id);
        var b = GridRange.Parse("D4:E5", first.Id);
        foreach (var sheet in new[] { first, second })
            foreach (var address in a.AllCells().Concat(b.AllCells()))
                sheet.SetCell(new CellAddress(sheet.Id, address.Row, address.Col), new TextValue("old"));

        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false), 240, 320);
        session.SelectAllVisibleSheets();
        session.SelectRanges(b, [a, b], b.Start);

        var result = session.PasteClipboardTextAtActiveCell("ignored", html:
            "<table><tr><td>one<br>two</td><td>3</td></tr><tr><td>four</td><td>5</td></tr></table>");
        result.Success.Should().BeTrue();
        session.SelectedRanges.Should().Equal(a, b);
        session.ActiveCell.Should().Be(b.Start);
        foreach (var sheet in new[] { first, second })
        {
            foreach (var start in new[] { a.Start, b.Start })
            {
                sheet.GetValue(new CellAddress(sheet.Id, start.Row, start.Col)).Should().Be(new TextValue("one\ntwo"));
                sheet.GetValue(new CellAddress(sheet.Id, start.Row, start.Col + 1)).Should().Be(new NumberValue(3));
            }
        }
        session.UndoLastEdit().Success.Should().BeTrue();
        foreach (var sheet in new[] { first, second })
            foreach (var address in a.AllCells().Concat(b.AllCells()))
                sheet.GetValue(new CellAddress(sheet.Id, address.Row, address.Col)).Should().Be(new TextValue("old"));
    }

    [Fact]
    public void ExternalPasteRejectsMismatchedAreasWithoutChangingCells()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("First");
        var a = GridRange.Parse("A1:B1", sheet.Id);
        var b = GridRange.ParseCellOrRange("D4", sheet.Id);
        sheet.SetCell(a.Start, new TextValue("old"));
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false), 240, 320);
        session.SelectRanges(b, [a, b]);

        var result = session.PasteClipboardTextAtActiveCell("one\ttwo");
        result.Success.Should().BeFalse();
        result.AffectedCells.Should().BeEmpty();
        sheet.GetValue(a.Start).Should().Be(new TextValue("old"));
        session.SelectedRanges.Should().Equal(a, b);
    }

    [Fact]
    public void ExternalPasteSpecialTransposesAndAppliesOperationToEveryArea()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("First");
        var a = GridRange.Parse("A1:A2", sheet.Id);
        var b = GridRange.Parse("D4:D5", sheet.Id);
        foreach (var address in a.AllCells().Concat(b.AllCells()))
            sheet.SetCell(address, new NumberValue(10));
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false), 240, 320);
        session.SelectRanges(a, [a, b]);

        var result = session.PasteSpecialClipboardAtActiveCell(
            "2\t3", PasteCellsMode.All, new PasteSpecialOptions(Transpose: true, Operation: PasteSpecialOperation.Add));
        result.Success.Should().BeTrue();
        foreach (var range in new[] { a, b })
        {
            sheet.GetValue(range.Start).Should().Be(new NumberValue(12));
            sheet.GetValue(range.End).Should().Be(new NumberValue(13));
        }
        session.SelectedRanges.Should().Equal(a, b);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(b.End).Should().Be(new NumberValue(10));
    }
}
