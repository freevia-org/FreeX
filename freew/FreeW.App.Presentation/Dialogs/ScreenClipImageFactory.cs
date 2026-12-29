using FreeW.Core.Model;

namespace FreeW.App.Presentation.Dialogs;

/// <summary>Builds the portable image model for a host-encoded PNG screen capture.</summary>
public static class ScreenClipImageFactory
{
    public static InlineImage Create(
        byte[] pngBytes, int pixelWidth, int pixelHeight, int? displayWidth = null, int? displayHeight = null)
    {
        ArgumentNullException.ThrowIfNull(pngBytes);
        if (pngBytes.Length == 0)
            throw new ArgumentException("Screenshot bytes are empty.", nameof(pngBytes));

        if (pixelWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(pixelWidth));
        if (pixelHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(pixelHeight));
        if (displayWidth.HasValue != displayHeight.HasValue)
            throw new ArgumentException("Both display dimensions must be provided together.");
        var plan = ScreenClipPlanner.BuildImageInsertionPlan(displayWidth ?? pixelWidth, displayHeight ?? pixelHeight);
        return new InlineImage(pngBytes, plan.WidthPt, plan.HeightPt, plan.Format)
        {
            OriginalPixelWidth = pixelWidth,
            OriginalPixelHeight = pixelHeight,
        };
    }
}
