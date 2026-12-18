using Free.Shared.Drawing;
using FreeX.App.Presentation.PageLayout;

namespace FreeX.App.Presentation.Tests;

public sealed class AccountingUnderlineLayoutTests
{
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void StrokesSpanTheCellAndStayInsideItsBottomEdge(bool doubleLine, int count)
    {
        var strokes = AccountingUnderlineLayout.Plan(new LayoutRect(10, 20, 100, 30), doubleLine, 2);
        Assert.Equal(count, strokes.Count);
        Assert.All(strokes, stroke =>
        {
            Assert.Equal(14, stroke.X1);
            Assert.Equal(106, stroke.X2);
            Assert.InRange(stroke.Y, 20, 50);
        });
        if (doubleLine)
            Assert.Equal(4, strokes[1].Y - strokes[0].Y);
    }

    [Fact]
    public void TinyCellsAndInvalidScaleHaveNoStrokes()
    {
        Assert.Empty(AccountingUnderlineLayout.Plan(new LayoutRect(0, 0, 3, 10), false, 1));
        Assert.Empty(AccountingUnderlineLayout.Plan(new LayoutRect(0, 0, 10, 10), true, double.NaN));
    }
}
