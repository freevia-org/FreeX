namespace FreeP.App.Compositor;

/// <summary>Two equal phases: outgoing slide to black, then black to incoming slide.</summary>
public static class SlideShowBlackFadePlanner
{
    public const double PeakProgress = 0.5;

    public static double BlackOpacity(double progress)
    {
        progress = Math.Clamp(progress, 0, 1);
        return progress <= PeakProgress ? progress / PeakProgress : (1 - progress) / (1 - PeakProgress);
    }
}
