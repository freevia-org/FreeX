namespace FreeX.App.Presentation.Sparklines;

/// <summary>Resolves explicit column sparkline bounds and maps values to the plot's vertical axis.</summary>
public static class SparklineColumnAxisPlanner
{
    public static bool TryResolve(
        IReadOnlyList<double> values, double? minimum, double? maximum, out double low, out double high)
    {
        low = high = 0;
        var hasMinimum = minimum is { } min && double.IsFinite(min);
        var hasMaximum = maximum is { } max && double.IsFinite(max);
        if (!hasMinimum && !hasMaximum)
            return false;

        foreach (var value in values)
        {
            if (!double.IsFinite(value))
                continue;
            low = Math.Min(low, value);
            high = Math.Max(high, value);
        }
        if (hasMinimum)
            low = minimum!.Value;
        if (hasMaximum)
            high = maximum!.Value;

        // A group bound can exclude every value in an individual member.
        if (low >= high)
        {
            if (hasMinimum && !hasMaximum)
                high = low + Math.Max(1, Math.Abs(low) * 0.1);
            else if (hasMaximum && !hasMinimum)
                low = high - Math.Max(1, Math.Abs(high) * 0.1);
            else
                return false;
        }
        return double.IsFinite(low) && double.IsFinite(high) && double.IsFinite(high - low);
    }

    public static double MapY(double value, double low, double high, LayoutRect rect)
    {
        var fraction = (Math.Clamp(value, low, high) - low) / (high - low);
        return rect.Bottom - fraction * rect.Height;
    }
}
