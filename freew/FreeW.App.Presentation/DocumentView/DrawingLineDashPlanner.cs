namespace FreeW.App.Presentation.DocumentView;

/// <summary>Maps DrawingML preset dash names to stroke-width-relative segments.</summary>
public static class DrawingLineDashPlanner
{
    public static double[]? GetSegments(string? preset) => preset?.Trim().ToLowerInvariant() switch
    {
        "dash" or "sysdash" => [4, 3],
        "dot" or "sysdot" => [1, 2],
        "dashdot" or "sysdashdot" => [4, 2, 1, 2],
        "sysdashdotdot" => [4, 2, 1, 2, 1, 2],
        "lgdash" => [8, 3],
        "lgdashdot" => [8, 2, 1, 2],
        "lgdashdotdot" => [8, 2, 1, 2, 1, 2],
        _ => null
    };
}
