using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>Excel warns as soon as an edit starts in a locked cell of a protected sheet.</summary>
public sealed class CellEditStartProtectionTests
{
    [Fact]
    public void LockedCellOnProtectedSheet_RejectsEditStart_UnlockedCellAllowsIt()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var locked = new CellAddress(sheet.Id, 1, 1);
        var unlocked = new CellAddress(sheet.Id, 2, 1);
        var style = CellStyle.Default.Clone();
        style.Locked = false;
        sheet.SetCell(unlocked, new NumberValue(1));
        sheet.GetCell(2, 1)!.StyleId = session.Workbook.RegisterStyle(style);

        session.GetCellEditStartRejection(locked).Should().BeNull("the sheet is not protected yet");

        sheet.IsProtected = true;

        session.GetCellEditStartRejection(locked).Should().NotBeNullOrEmpty();
        session.GetCellEditStartRejection(unlocked).Should().BeNull();
    }
}
