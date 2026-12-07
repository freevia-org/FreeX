using System.Globalization;

namespace FreeX.Core.Commands;

public enum CalculationOptionsInputError
{
    None,
    InvalidMaxIterations,
    InvalidMaxChange,
    InvalidThreadCount,
}

/// <summary>Parses the invariant-culture numeric fields shared by the calculation-options hosts.</summary>
public static class CalculationOptionsInputParser
{
    public static bool TryParseBounds(
        bool iterativeCalculationEnabled,
        string? maxIterationsText,
        string? maxChangeText,
        int fallbackMaxIterations,
        double fallbackMaxChange,
        out int maxIterations,
        out double maxChange,
        out CalculationOptionsInputError error)
    {
        var iterationsValid = TryParseMaxIterations(maxIterationsText, out maxIterations);
        var changeValid = TryParseMaxChange(maxChangeText, out maxChange);

        if (!iterativeCalculationEnabled)
        {
            if (!iterationsValid)
                maxIterations = fallbackMaxIterations;
            if (!changeValid)
                maxChange = fallbackMaxChange;

            error = CalculationOptionsInputError.None;
            return true;
        }

        if (!iterationsValid)
        {
            error = CalculationOptionsInputError.InvalidMaxIterations;
            return false;
        }

        if (!changeValid)
        {
            error = CalculationOptionsInputError.InvalidMaxChange;
            return false;
        }

        error = CalculationOptionsInputError.None;
        return true;
    }

    public static bool TryParseMaxIterations(string? text, out int maxIterations)
    {
        maxIterations = 0;
        if (!int.TryParse(
                (text ?? string.Empty).Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var parsed) ||
            parsed <= 0)
        {
            return false;
        }

        maxIterations = parsed;
        return true;
    }

    /// <summary>
    /// Parses Excel's "Number of calculation threads: Manually" box: a whole number from 1 to 1024.
    /// </summary>
    public static bool TryParseThreadCount(string? text, out int threadCount)
    {
        threadCount = 0;
        if (!int.TryParse(
                (text ?? string.Empty).Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var parsed) ||
            parsed < 1 ||
            parsed > MaxCalculationThreads)
        {
            return false;
        }

        threadCount = parsed;
        return true;
    }

    /// <summary>Largest manual thread count Excel accepts.</summary>
    public const int MaxCalculationThreads = 1024;

    public static bool TryParseMaxChange(string? text, out double maxChange)
    {
        maxChange = 0;
        if (!double.TryParse(
                (text ?? string.Empty).Trim(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var parsed) ||
            // r577: the REJECT form "parsed < 0" rejects NEITHER Infinity nor NaN (every comparison
            // with NaN is false), and NumberStyles.Float accepts both the literal spellings and an
            // overflowing magnitude. A convergence threshold of Infinity declares every iteration
            // converged; one of NaN declares none converged. Excel rejects non-numeric input in
            // this box, so this parser does too.
            !double.IsFinite(parsed) ||
            parsed < 0)
        {
            return false;
        }

        maxChange = parsed;
        return true;
    }
}
