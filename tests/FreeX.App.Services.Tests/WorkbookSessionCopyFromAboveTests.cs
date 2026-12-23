using FluentAssertions;
using FreeX.App.Presentation.Editing;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionCopyFromAboveTests
{
    [Theory]
    [InlineData(false, CopyFromAboveMode.FormulaOrContent)]
    [InlineData(true, CopyFromAboveMode.Value)]
    public void CommittedEdit_InvalidatesOwnedClipboard(bool cut, CopyFromAboveMode mode)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var above = new CellAddress(sheet.Id, 1, 1);
        var target = new CellAddress(sheet.Id, 2, 1);
        var destination = new CellAddress(sheet.Id, 2, 2);
        sheet.SetCell(above, new TextValue("new"));
        sheet.SetCell(target, new TextValue("old"));
        session.SelectCell(target);
        var clipboard = cut ? session.TryCutSelectedRangeText() : session.TryCopySelectedRangeText();
        clipboard.Success.Should().BeTrue();

        session.CopyFromAbove(mode)!.Success.Should().BeTrue();

        session.HasPendingClipboardMarquee.Should().BeFalse();
        sheet.GetValue(target).Should().Be(new TextValue("new"));
        session.SelectCell(destination);
        session.PasteClipboardTextAtActiveCell(clipboard.Text, clipboardMarker: clipboard.ClipboardMarker)
            .Success.Should().BeTrue();
        sheet.GetValue(target).Should().Be(new TextValue("new"));
    }

    [Fact]
    public void FirstRow_DoesNotCancelClipboard()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        session.TryCopySelectedRangeText().Success.Should().BeTrue();
        session.CopyFromAbove(CopyFromAboveMode.Value).Should().BeNull();
        session.HasPendingClipboardMarquee.Should().BeTrue();
    }

    [Fact]
    public void EditInSibling_PreservesClipboardOwner()
    {
        using var owner = new WorkbookSessionFactory().CreateNew(240, 320);
        using var sibling = owner.CreateSiblingView(viewportHeight: 240, viewportWidth: 320);
        var sheet = owner.ActiveSheet;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("new"));
        owner.TryCopySelectedRangeText().Success.Should().BeTrue();
        sibling.SelectCell(new CellAddress(sheet.Id, 2, 1));

        sibling.CopyFromAbove(CopyFromAboveMode.Value)!.Success.Should().BeTrue();

        owner.HasPendingClipboardMarquee.Should().BeTrue();
    }
}
