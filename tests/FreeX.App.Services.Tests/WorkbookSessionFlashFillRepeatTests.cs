using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionFlashFillRepeatTests
{
    [Fact]
    public void RepeatLastAction_ReplansForCurrentSelection_AndUndoIsSeparate()
    {
        var (session, sheet) = CreateSession();
        Seed(sheet, 1, "John Smith", "John", "Jane Doe");
        Seed(sheet, 6, "Grace Hopper", "Grace", "Alan Turing");
        session.SelectCell(At(sheet, 2, 2));

        session.FlashFillSelectedRange().Success.Should().BeTrue();
        session.CanRepeatLastAction.Should().BeTrue();
        session.SelectCell(At(sheet, 7, 2));
        session.RepeatLastAction().Success.Should().BeTrue();
        sheet.GetValue(2, 2).Should().Be(new TextValue("Jane"));
        sheet.GetValue(7, 2).Should().Be(new TextValue("Alan"));

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(7, 2).Should().BeOfType<BlankValue>();
        sheet.GetValue(2, 2).Should().Be(new TextValue("Jane"));
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(2, 2).Should().BeOfType<BlankValue>();
    }

    [Fact]
    public void RepeatLastAction_ReplansForAllCurrentlyGroupedVisibleSheets()
    {
        var (session, first) = CreateSession();
        var second = session.Workbook.AddSheet("Second");
        var hidden = session.Workbook.AddSheet("Hidden");
        hidden.IsHidden = true;
        Seed(first, 1, "John Smith", "John", "Jane Doe");
        Seed(first, 6, "Grace Hopper", "Grace", "Alan Turing");
        Seed(second, 1, "Ada Lovelace", "Ada", "Mary Jackson");
        Seed(second, 6, "Katherine Johnson", "Katherine", "Dorothy Vaughan");
        Seed(hidden, 6, "Hidden One", "Hidden", "Other Person");
        session.SelectCell(At(first, 2, 2));
        session.FlashFillSelectedRange().Success.Should().BeTrue();
        session.SelectAllVisibleSheets();
        session.SelectCell(At(first, 7, 2));

        session.RepeatLastAction().Success.Should().BeTrue();
        first.GetValue(7, 2).Should().Be(new TextValue("Alan"));
        second.GetValue(7, 2).Should().Be(new TextValue("Dorothy"));
        hidden.GetValue(7, 2).Should().BeOfType<BlankValue>();
        session.UndoLastEdit().Success.Should().BeTrue();
        first.GetValue(7, 2).Should().BeOfType<BlankValue>();
        second.GetValue(7, 2).Should().BeOfType<BlankValue>();
        first.GetValue(2, 2).Should().Be(new TextValue("Jane"));
    }

    [Fact]
    public void RepeatLastAction_RechecksProtectedDestination_AndCancellationKeepsRepeatAvailable()
    {
        var (session, sheet) = CreateSession();
        Seed(sheet, 1, "John Smith", "John", "Jane Doe");
        Seed(sheet, 6, "Grace Hopper", "Grace", "Alan Turing");
        session.SelectCell(At(sheet, 2, 2));
        session.FlashFillSelectedRange().Success.Should().BeTrue();
        var target = At(sheet, 7, 2);
        var protectedRange = new GridRange(target, target);
        sheet.IsProtected = true;
        sheet.AllowEditRanges.Add(protectedRange);
        sheet.AllowEditRangePasswords[protectedRange] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
        var prompts = new List<GridRange>();
        session.AllowEditRangePasswordResolver = (_, range) => { prompts.Add(range); return null; };
        session.SelectCell(target);

        session.RepeatLastAction().Success.Should().BeFalse();
        prompts.Should().Equal(protectedRange);
        sheet.GetValue(target).Should().BeOfType<BlankValue>();
        session.CanRepeatLastAction.Should().BeTrue();
        session.AllowEditRangePasswordResolver = (_, _) => "secret";
        session.RepeatLastAction().Success.Should().BeTrue();
        sheet.GetValue(target).Should().Be(new TextValue("Alan"));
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

    private static CellAddress At(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    private static void Seed(Sheet sheet, uint row, string example, string output, string next)
    {
        sheet.SetCell(At(sheet, row, 1), new TextValue(example));
        sheet.SetCell(At(sheet, row, 2), new TextValue(output));
        sheet.SetCell(At(sheet, row + 1, 1), new TextValue(next));
    }
}
