using FreeP.App.Compositor;

namespace FreeP.App.Host;

public sealed partial class SlideShowWindow
{
    static SlideShowWindow() => SlideShowHyperlinkMetrics.Plan =
        FreeP.App.Rendering.Wpf.SlideCanvas.PlanHyperlinkBounds;
}
