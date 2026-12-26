using System.Diagnostics;
using Avalonia;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

internal sealed record WorksheetHyperlinkClick(CellAddress Address, Point Position, long Timestamp)
{
    internal bool IsWithinDragThreshold(Point position) =>
        Math.Abs(position.X - Position.X) < 4 && Math.Abs(position.Y - Position.Y) < 4;

    internal bool ShouldFollow(CellAddress? releasedOn, Point position, long timestamp, TimeSpan clickTime) =>
        releasedOn == Address && IsWithinDragThreshold(position) &&
        Stopwatch.GetElapsedTime(Timestamp, timestamp) < clickTime;
}
