using System.Windows;
using Free.Shared.Drawing;
using FreeX.App.Presentation.DrawingUI;
using FreeX.App.Presentation.Rendering;

namespace FreeX.App.UI;

public partial class GridView
{
    private void CommitOleObjectAnchorChange(Guid id, Rect bounds)
    {
        if (Viewport is not { } viewport ||
            !OleObjectAnchorPlanner.TryCreateRange(
                viewport, ActiveSheetId,
                new LayoutRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height),
                new ViewportGeometrySettings(ActualRowHeaderWidth, EffectiveColHeaderHeight),
                out var anchor) || anchor is null)
            return;

        OleObjectAnchorChanged?.Invoke(id, anchor);
    }
}
