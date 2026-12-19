using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionClearOutsideBorderTests
{
    [Fact]
    public void ClearOutside_RemovesSharedPerimeterPreservesInteriorAndUndoes()
    {
        using var session = new WorkbookSessionFactory().CreateNew(viewportHeight: 240, viewportWidth: 320);
        var sheet = session.ActiveSheet;
        CellAddress At(uint row, uint col) => new(sheet.Id, row, col);
        CellStyle Style(uint row, uint col) => session.Workbook.GetStyle(sheet.GetEffectiveStyleId(row, col));

        session.SelectRange(new GridRange(At(1, 1), At(5, 5)));
        session.SetSelectedRangeBorderPreset(CellBorderPreset.All).Success.Should().BeTrue();
        session.SelectRange(new GridRange(At(2, 2), At(4, 4)));
        session.SetSelectedRangeBorderPreset(CellBorderPreset.ClearOutside).Success.Should().BeTrue();

        Style(2, 3).BorderTop.Style.Should().Be(BorderStyle.None);
        Style(1, 3).BorderBottom.Style.Should().Be(BorderStyle.None);
        Style(3, 2).BorderLeft.Style.Should().Be(BorderStyle.None);
        Style(3, 1).BorderRight.Style.Should().Be(BorderStyle.None);
        Style(4, 3).BorderBottom.Style.Should().Be(BorderStyle.None);
        Style(5, 3).BorderTop.Style.Should().Be(BorderStyle.None);
        Style(3, 4).BorderRight.Style.Should().Be(BorderStyle.None);
        Style(3, 5).BorderLeft.Style.Should().Be(BorderStyle.None);
        Style(2, 3).BorderBottom.Style.Should().Be(BorderStyle.Thin);
        Style(3, 3).BorderLeft.Style.Should().Be(BorderStyle.Thin);
        Style(3, 3).BorderRight.Style.Should().Be(BorderStyle.Thin);

        session.UndoLastEdit().Success.Should().BeTrue();
        Style(2, 3).BorderTop.Style.Should().Be(BorderStyle.Thin);
        Style(1, 3).BorderBottom.Style.Should().Be(BorderStyle.Thin);
        Style(3, 3).BorderLeft.Style.Should().Be(BorderStyle.Thin);
    }
}
