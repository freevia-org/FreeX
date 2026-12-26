using System.Windows;
using FreeX.Core.Model;

namespace FreeX.App.Host;

internal sealed record HyperlinkClickCandidate(CellAddress Address, Point Position, int Timestamp);

internal static class HyperlinkClickGesture
{
    internal static bool IsWithinDragThreshold(Point start, Point current) =>
        Math.Abs(current.X - start.X) < SystemParameters.MinimumHorizontalDragDistance &&
        Math.Abs(current.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance;

    internal static bool ShouldFollow(HyperlinkClickCandidate click, CellAddress? releasedOn, Point position, int timestamp) =>
        releasedOn == click.Address &&
        IsWithinDragThreshold(click.Position, position) &&
        unchecked((uint)(timestamp - click.Timestamp)) < SystemParameters.MouseHoverTime.TotalMilliseconds;
}
