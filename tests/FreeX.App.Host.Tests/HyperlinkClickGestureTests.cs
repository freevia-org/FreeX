using System.Windows;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed class HyperlinkClickGestureTests
{
    [Fact]
    public void ShortClickOnSameLinkedCell_Follows()
    {
        StaTestRunner.Run(() =>
        {
            var address = new CellAddress(SheetId.New(), 1, 1);
            var click = new HyperlinkClickCandidate(address, new Point(10, 10), 100);

            HyperlinkClickGesture.ShouldFollow(click, address, new Point(10, 10), 101).Should().BeTrue();
        });
    }

    [Fact]
    public void DragOtherCellOrLongHold_DoesNotFollow()
    {
        StaTestRunner.Run(() =>
        {
            var sheet = SheetId.New();
            var address = new CellAddress(sheet, 1, 1);
            var click = new HyperlinkClickCandidate(address, new Point(10, 10), 100);
            var hold = (int)SystemParameters.MouseHoverTime.TotalMilliseconds + 1;

            HyperlinkClickGesture.ShouldFollow(click, new CellAddress(sheet, 1, 2), click.Position, 101).Should().BeFalse();
            // Measure the drag from the origin: at non-100% DPI the drag distance is fractional
            // (e.g. 3.2 DIPs at 125%), and (10 + 3.2) - 10 rounds to just under 3.2, which would
            // read as inside the threshold. From 0, the offset is exactly the system drag distance.
            var originClick = click with { Position = new Point(0, 0) };
            HyperlinkClickGesture.ShouldFollow(originClick, address, new Point(SystemParameters.MinimumHorizontalDragDistance, 0), 101).Should().BeFalse();
            HyperlinkClickGesture.ShouldFollow(originClick, address, new Point(0, SystemParameters.MinimumVerticalDragDistance), 101).Should().BeFalse();
            HyperlinkClickGesture.ShouldFollow(click, address, click.Position, 100 + hold).Should().BeFalse();
        });
    }
}
