using Free.Shared.Drawing;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Maps DrawingML preset dash names to stroke-width-relative segments.</summary>
public static class DrawingLineDashPlanner
{
    public static double[]? GetSegments(string? preset) => DrawingMlPresetDashPattern.ToArray(
        preset?.Trim().ToLowerInvariant() switch
    {
        "dash" => DrawingMlPresetDash.Dash,
        "sysdash" => DrawingMlPresetDash.SystemDash,
        "dot" => DrawingMlPresetDash.Dot,
        "sysdot" => DrawingMlPresetDash.SystemDot,
        "dashdot" => DrawingMlPresetDash.DashDot,
        "sysdashdot" => DrawingMlPresetDash.SystemDashDot,
        "sysdashdotdot" => DrawingMlPresetDash.SystemDashDotDot,
        "lgdash" => DrawingMlPresetDash.LongDash,
        "lgdashdot" => DrawingMlPresetDash.LongDashDot,
        "lgdashdotdot" => DrawingMlPresetDash.LongDashDotDot,
        _ => DrawingMlPresetDash.Solid
    });
}
