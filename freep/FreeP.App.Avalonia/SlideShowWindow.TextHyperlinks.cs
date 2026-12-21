using FreeP.App.Compositor;

namespace FreeP.App.Avalonia;

public sealed partial class SlideShowWindow
{
    static SlideShowWindow() => SlideShowHyperlinkMetrics.Plan =
        FreeP.App.Rendering.Avalonia.SlideCanvas.PlanHyperlinkBounds;
}
