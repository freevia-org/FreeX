using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionClearActiveCellRepeatTests
{
    [Fact]
    public void RepeatClearsCurrentActiveCell_NotSelectionStart_AndUndoIsSeparate()
    {
        var (session, sheet) = CreateSession();
        var a1 = At(sheet, 1);
        var a2 = At(sheet, 2);
        var a3 = At(sheet, 3);
        var a4 = At(sheet, 4);
        foreach (var address in new[] { a1, a2, a3, a4 })
            sheet.SetCell(address, new TextValue(address.ToString()));
        var selection = new GridRange(a1, a3);
        session.SelectRanges(selection, [selection], a2);

        session.ClearActiveCellContents().Success.Should().BeTrue();
        session.CanRepeatLastAction.Should().BeTrue();
        sheet.GetValue(a2).Should().BeOfType<BlankValue>();
        sheet.GetValue(a1).Should().Be(new TextValue(a1.ToString()));
        session.SelectedRange.Should().Be(selection);
        session.ActiveCell.Should().Be(a2);

        session.SelectCell(a4);
        session.RepeatLastAction().Success.Should().BeTrue();
        sheet.GetValue(a4).Should().BeOfType<BlankValue>();
        sheet.GetValue(a3).Should().Be(new TextValue(a3.ToString()));
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(a4).Should().Be(new TextValue(a4.ToString()));
        sheet.GetValue(a2).Should().BeOfType<BlankValue>();
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(a2).Should().Be(new TextValue(a2.ToString()));
    }

    [Fact]
    public void RepeatTargetsCurrentGroupedVisibleSheets()
    {
        var (session, first) = CreateSession();
        var second = session.Workbook.AddSheet("Second");
        var hidden = session.Workbook.AddSheet("Hidden");
        hidden.IsHidden = true;
        foreach (var sheet in new[] { first, second, hidden })
        {
            sheet.SetCell(At(sheet, 1), new TextValue("one"));
            sheet.SetCell(At(sheet, 2), new TextValue("two"));
        }
        session.SelectCell(At(first, 1));
        session.ClearActiveCellContents().Success.Should().BeTrue();
        session.SelectAllVisibleSheets();
        session.SelectCell(At(first, 2));

        session.RepeatLastAction().Success.Should().BeTrue();
        first.GetValue(At(first, 2)).Should().BeOfType<BlankValue>();
        second.GetValue(At(second, 2)).Should().BeOfType<BlankValue>();
        hidden.GetValue(At(hidden, 2)).Should().Be(new TextValue("two"));
        second.GetValue(At(second, 1)).Should().Be(new TextValue("one"));
        session.UndoLastEdit().Success.Should().BeTrue();
        first.GetValue(At(first, 2)).Should().Be(new TextValue("two"));
        second.GetValue(At(second, 2)).Should().Be(new TextValue("two"));
    }

    [Fact]
    public void RepeatReauthorizesCurrentProtectedTarget_CancelPreservesRepeatForRetry()
    {
        var (session, sheet) = CreateSession();
        sheet.SetCell(At(sheet, 1), new TextValue("one"));
        sheet.SetCell(At(sheet, 2), new TextValue("two"));
        session.SelectCell(At(sheet, 1));
        session.ClearActiveCellContents().Success.Should().BeTrue();
        var target = At(sheet, 2);
        var range = new GridRange(target, target);
        sheet.IsProtected = true;
        sheet.AllowEditRanges.Add(range);
        sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
        var prompts = new List<GridRange>();
        session.AllowEditRangePasswordResolver = (_, requested) => { prompts.Add(requested); return null; };
        session.SelectCell(target);

        session.RepeatLastAction().Success.Should().BeFalse();
        prompts.Should().Equal(range);
        sheet.GetValue(target).Should().Be(new TextValue("two"));
        session.CanRepeatLastAction.Should().BeTrue();
        session.AllowEditRangePasswordResolver = (_, _) => "secret";
        session.RepeatLastAction().Success.Should().BeTrue();
        sheet.GetValue(target).Should().BeOfType<BlankValue>();
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(target).Should().Be(new TextValue("two"));
    }

    private static (WorkbookSession Session, Sheet Sheet) CreateSession()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        return (session, sheet);
    }

    private static CellAddress At(Sheet sheet, uint row) => new(sheet.Id, row, 1);
}
