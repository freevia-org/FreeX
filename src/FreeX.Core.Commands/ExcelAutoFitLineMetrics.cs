namespace FreeX.Core.Commands;

/// <summary>
/// Excel for Windows AutoFit heights in points, measured with a blank workbook
/// at integer font sizes 8–72. These reference metrics depend on Excel's font rendering
/// environment. Other fonts use the existing proportional estimate.
/// </summary>
internal static class ExcelAutoFitLineMetrics
{
    private static readonly double[] CalibriSmallTwoLines = [22, 24.5, 26.5, 29, 31];
    private static readonly double[] CalibriSmallThreeLines = [32.5, 36.5, 39.5, 43.5, 46.5];
    private static readonly double[] ArialSmallTwoLines = [21.5, 24, 26, 28.5, 31];
    private static readonly double[] ArialSmallThreeLines = [31.5, 35.5, 38.5, 42.5, 46.5];
    private static readonly double[] Calibri =
    [
        14.5, 14.5, 14.5, 14.5, 15.5, 17, 18.5, 19.5, 21, 22, 23.5, 24.5, 26,
        27, 28.5, 29.5, 31, 32, 33.5, 35, 36, 37.5, 38.5, 40, 41, 42.5,
        43.5, 45, 46, 47.5, 48.5, 50, 51, 52.5, 54, 55, 56.5, 57.5, 59,
        60, 61.5, 62.5, 64, 65, 66.5, 67.5, 69, 70.5, 71.5, 73, 74, 75.5,
        76.5, 78, 79, 80.5, 81.5, 83, 84, 85.5, 87, 88, 89.5, 90.5, 92
    ];

    private static readonly double[] Arial =
    [
        14.5, 14.5, 14.5, 14.5, 15.5, 16.5, 17.5, 19, 20, 21, 22.5, 24, 25,
        26, 27.5, 28.5, 29.5, 31, 32.5, 33.5, 35, 36, 37, 38, 39.5, 40.5,
        42, 43.5, 44.5, 45.5, 46.5, 49, 50, 51.5, 53, 54, 55.5, 56, 57.5,
        58.5, 60, 61.5, 62.5, 64, 65, 66, 67, 68.5, 70, 71, 72.5, 73.5,
        75, 76, 77, 78.5, 79.5, 81, 82, 83.5, 84.5, 87, 88, 89, 90.5
    ];

    private static readonly double[] Aptos =
    [
        14.5, 14.5, 14.5, 14.5, 16, 17, 18.5, 19.5, 21, 22, 23.5, 24.5, 26,
        27.5, 28.5, 30, 31, 32.5, 34.5, 36, 37, 38.5, 39.5, 41, 42.5, 43.5,
        45, 46, 47.5, 48.5, 50, 51, 52.5, 54, 55, 56.5, 57.5, 59, 60,
        61.5, 62.5, 64, 65, 66.5, 68, 69, 70.5, 71.5, 73, 74, 75.5, 76.5,
        78, 79, 80.5, 81.5, 83, 84.5, 85.5, 87, 88, 89.5, 90.5, 92, 93.5
    ];

    public static bool TryGetHeight(string? fontName, double fontSize, double lineCount, out double pixels)
    {
        pixels = 0;
        if (!double.IsFinite(fontSize) || fontSize <= 0)
            return false;

        var heights = fontName?.ToUpperInvariant() switch
        {
            "CALIBRI" => Calibri,
            "ARIAL" => Arial,
            "APTOS" => Aptos,
            // Aptos Narrow (the Office default cell font) shares Aptos's vertical metrics.
            "APTOS NARROW" => Aptos,
            _ => null
        };
        if (heights is null)
            return false;

        double points;
        if (fontSize <= 8)
            points = heights[0];
        else if (fontSize >= 72)
            points = heights[^1] * (fontSize / 72);
        else
        {
            var lowerSize = (int)Math.Floor(fontSize);
            var fraction = fontSize - lowerSize;
            points = heights[lowerSize - 8] +
                (heights[lowerSize - 7] - heights[lowerSize - 8]) * fraction;
        }

        // Excel applies a minimum height to a single line. At small sizes, its
        // multi-line heights therefore cannot be obtained by multiplying that minimum.
        if (fontSize < 12 && lineCount >= 2 && lineCount == Math.Floor(lineCount))
        {
            var two = heights == Arial ? ArialSmallTwoLines : CalibriSmallTwoLines;
            var three = heights == Arial ? ArialSmallThreeLines : CalibriSmallThreeLines;
            var size = Math.Clamp(fontSize, 8, 12);
            var index = Math.Min((int)Math.Floor(size) - 8, 3);
            var fraction = size - (index + 8);
            var secondLineHeight = two[index] + (two[index + 1] - two[index]) * fraction;
            var thirdLineHeight = three[index] + (three[index + 1] - three[index]) * fraction;
            points = secondLineHeight + (lineCount - 2) * (thirdLineHeight - secondLineHeight);
        }
        else
            points *= lineCount;

        // Excel's reference measurements are quantized to half points.
        pixels = Math.Round(points * 2, MidpointRounding.AwayFromZero) / 2 * (96.0 / 72.0);
        return true;
    }
}
