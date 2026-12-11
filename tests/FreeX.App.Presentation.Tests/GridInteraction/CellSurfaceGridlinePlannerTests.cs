using FluentAssertions;
using FreeX.App.Presentation.GridInteraction;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.GridInteraction;

public sealed class CellSurfaceGridlinePlannerTests
{
    [Fact]
    public void HasVisibleFill_IsFalseForNullOrUnfilledStyle()
    {
        CellSurfaceGridlinePlanner.HasVisibleFill(null, WorkbookTheme.Office).Should().BeFalse();
        CellSurfaceGridlinePlanner.HasVisibleFill(new CellStyle(), WorkbookTheme.Office).Should().BeFalse();
    }

    [Fact]
    public void HasVisibleFill_RecognizesSolidThemeGradientAndPatternFills()
    {
        CellSurfaceGridlinePlanner.HasVisibleFill(
            new CellStyle { FillColor = new CellColor(1, 2, 3) }, WorkbookTheme.Office).Should().BeTrue();
        CellSurfaceGridlinePlanner.HasVisibleFill(
            new CellStyle { FillThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1) }, WorkbookTheme.Office).Should().BeTrue();
        CellSurfaceGridlinePlanner.HasVisibleFill(
            new CellStyle { GradientFill = new CellGradientFill() }, WorkbookTheme.Office).Should().BeTrue();
        CellSurfaceGridlinePlanner.HasVisibleFill(
            new CellStyle { FillPatternStyle = CellFillPatternStyle.Gray125 }, WorkbookTheme.Office).Should().BeTrue();
    }

    [Theory]
    [InlineData(100, 50, 150, true)]
    [InlineData(100, 100, 150, false)]
    [InlineData(150, 50, 150, false)]
    [InlineData(200, 50, 150, false)]
    public void IsEdgeCrossedBySpilledText_OnlyCountsEdgesInsideTheText(double edge, double left, double right, bool expected) =>
        CellSurfaceGridlinePlanner.IsEdgeCrossedBySpilledText(edge, left, right).Should().Be(expected);

    [Fact]
    public void CanHideGridlineUnderSpilledText_KeepsFilledAndBorderedEdges()
    {
        var theme = WorkbookTheme.Office;
        CellSurfaceGridlinePlanner.CanHideGridlineUnderSpilledText(null, null, theme).Should().BeTrue();
        CellSurfaceGridlinePlanner.CanHideGridlineUnderSpilledText(
            new CellStyle { FillColor = new CellColor(1, 2, 3) }, null, theme).Should().BeFalse();
        CellSurfaceGridlinePlanner.CanHideGridlineUnderSpilledText(
            null, new CellStyle { BorderLeft = new CellBorder(BorderStyle.Thin) }, theme).Should().BeFalse();
    }
}
