namespace FreeX.Core.Model;

/// <summary>Converts between Excel character widths and viewport pixels.</summary>
public static class ExcelColumnWidthConverter
{
    public const double MaximumColumnWidth = 255.0;
    public const double MaximumColumnWidthPixels = 1790.0;

    public static double ColumnWidthToPixels(double width)
    {
        if (!double.IsFinite(width) || width <= 0)
            return 0;

        return width < 1
            ? Math.Round(width * 12.0, MidpointRounding.AwayFromZero)
            : Math.Round(width * 7.0 + 5.0, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Converts a stored xlsx <c>&lt;col width&gt;</c> (characters including Excel's 5px cell
    /// padding: the column is width * 7 px wide) to the shown column width used by the model
    /// (Excel's ColumnWidth: 9.140625 in the file is the familiar 8.43).
    /// </summary>
    public static double FileWidthToColumnWidth(double fileWidth)
    {
        if (!double.IsFinite(fileWidth) || fileWidth <= 0)
            return 0;

        var pixels = fileWidth * 7.0;
        // Rounded so a width this app wrote (at ~15 significant digits) reads back exactly.
        return Math.Round(pixels <= 12.0 ? pixels / 12.0 : (pixels - 5.0) / 7.0, 8);
    }

    /// <summary>Inverse of <see cref="FileWidthToColumnWidth"/>.</summary>
    public static double ColumnWidthToFileWidth(double width)
    {
        if (!double.IsFinite(width) || width <= 0)
            return 0;

        var pixels = width < 1 ? width * 12.0 : width * 7.0 + 5.0;
        return pixels / 7.0;
    }

    public static double PixelsToColumnWidth(double pixels)
    {
        if (!double.IsFinite(pixels) || pixels <= 0)
            return 0;

        var clampedPixels = Math.Min(pixels, MaximumColumnWidthPixels);
        return clampedPixels <= 12.0
            ? clampedPixels / 12.0
            : Math.Min(MaximumColumnWidth, (clampedPixels - 5.0) / 7.0);
    }
}
