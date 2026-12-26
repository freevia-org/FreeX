using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionInsertSymbolTests
{
    [Theory]
    [InlineData("text")]
    [InlineData("number")]
    [InlineData("formula")]
    public void InsertSymbol_AppendsOnlyToText_AndUndoRestoresOriginal(string kind)
    {
        var (session, sheet) = CreateSession();
        var cell = new CellAddress(sheet.Id, 1, 1);
        var original = kind switch
        {
            "text" => Cell.FromValue(new TextValue("Hello")),
            "number" => Cell.FromValue(new NumberValue(42)),
            _ => Cell.FromFormula("1+1")
        };
        sheet.SetCell(cell, original);
        session.SelectCell(cell);

        session.InsertSymbol("©").Success.Should().BeTrue();
        sheet.GetValue(cell).Should().Be(new TextValue(kind == "text" ? "Hello©" : "©"));
        sheet.GetCell(cell)!.FormulaText.Should().BeNullOrEmpty();
        session.CanRepeatLastAction.Should().BeTrue();
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(cell)!.FormulaText.Should().Be(original.FormulaText);
        if (kind != "formula")
            sheet.GetValue(cell).Should().Be(original.Value);
    }

    [Fact]
    public void InsertSymbol_UsesSelectionStart_AndRepeatReplansForCurrentSelection()
    {
        var (session, sheet) = CreateSession();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var a2 = new CellAddress(sheet.Id, 2, 1);
        var a3 = new CellAddress(sheet.Id, 3, 1);
        sheet.SetCell(a1, new TextValue("First"));
        sheet.SetCell(a2, new TextValue("Second"));
        sheet.SetCell(a3, new TextValue("Third"));
        var selection = new GridRange(a1, a2);
        session.SelectRanges(selection, [selection], a2);

        session.InsertSymbol("©").Success.Should().BeTrue();
        sheet.GetValue(a1).Should().Be(new TextValue("First©"));
        sheet.GetValue(a2).Should().Be(new TextValue("Second"));
        session.SelectCell(a3);
        session.RepeatLastAction().Success.Should().BeTrue();
        sheet.GetValue(a3).Should().Be(new TextValue("Third©"));
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(a3).Should().Be(new TextValue("Third"));
        sheet.GetValue(a1).Should().Be(new TextValue("First©"));
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(a1).Should().Be(new TextValue("First"));
    }

    [Fact]
    public void InsertSymbol_RepeatInvalidatesOwnedCut()
    {
        var (session, sheet) = CreateSession();
        var first = new CellAddress(sheet.Id, 1, 1);
        var target = new CellAddress(sheet.Id, 2, 1);
        sheet.SetCell(first, new TextValue("First"));
        sheet.SetCell(target, new TextValue("Second"));
        session.SelectCell(first);
        session.InsertSymbol("©").Success.Should().BeTrue();
        session.SelectCell(target);
        session.TryCutSelectedRangeText().Success.Should().BeTrue();

        session.RepeatLastAction().Success.Should().BeTrue();

        sheet.GetValue(target).Should().Be(new TextValue("Second©"));
        session.HasPendingClipboardMarquee.Should().BeFalse();
    }

    [Fact]
    public void InsertSymbol_RepeatRechecksPasswordAndAllowsRetryAfterCancellation()
    {
        var (session, sheet) = CreateSession();
        var first = new CellAddress(sheet.Id, 1, 1);
        var target = new CellAddress(sheet.Id, 2, 1);
        sheet.SetCell(first, new TextValue("First"));
        sheet.SetCell(target, new TextValue("Second"));
        session.SelectCell(first);
        session.InsertSymbol("©").Success.Should().BeTrue();
        var range = new GridRange(target, target);
        sheet.IsProtected = true;
        sheet.AllowEditRanges.Add(range);
        sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
        var prompts = new List<GridRange>();
        session.AllowEditRangePasswordResolver = (_, requested) => { prompts.Add(requested); return null; };
        session.SelectCell(target);

        session.RepeatLastAction().Success.Should().BeFalse();
        prompts.Should().Equal(range);
        sheet.GetValue(target).Should().Be(new TextValue("Second"));
        session.CanRepeatLastAction.Should().BeTrue();
        session.AllowEditRangePasswordResolver = (_, _) => "secret";
        session.RepeatLastAction().Success.Should().BeTrue();
        sheet.GetValue(target).Should().Be(new TextValue("Second©"));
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
}
