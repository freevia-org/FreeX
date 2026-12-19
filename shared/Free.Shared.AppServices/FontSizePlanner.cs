namespace Free.Shared.AppServices;

public static class FontSizePlanner
{
    private const double MinimumFontSize = 1.0;
    private const double MaximumFontSize = 409.0;
    private const double MinimumFittingRowHeight = 18.0;
    private const double PointsPerInch = 72.0;
    private const double DeviceIndependentPixelsPerInch = 96.0;
    private const double LargeFontThreshold = 24.0;
    private const double RowPointsPerFontPoint = 1.25;
    private const double RowPaddingPoints = 1.0;
    private const double LargeRowPointsPerFontPoint = 1.28;
    private const double LargeRowPaddingPoints = 1.4;

    // Excel's Increase/Decrease Font Size walk the Home > Font Size list; below the list they
    // step by 1 and above it by 10, clamped to 1..409 (checked against desktop Excel).
    private static readonly double[] ExcelFontSizeList = [8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 36, 48, 72];

    public static double Increase(double currentSize)
    {
        if (currentSize < ExcelFontSizeList[0])
            return Math.Min(ExcelFontSizeList[0], Math.Floor(currentSize) + 1);

        foreach (var size in ExcelFontSizeList)
        {
            if (size > currentSize)
                return size;
        }

        return Math.Min(MaximumFontSize, (Math.Floor(currentSize / 10) + 1) * 10);
    }

    public static double Decrease(double currentSize)
    {
        if (currentSize <= ExcelFontSizeList[0])
            return Math.Max(MinimumFontSize, Math.Ceiling(currentSize) - 1);

        var last = ExcelFontSizeList[^1];
        if (currentSize > last)
        {
            var stepped = (Math.Ceiling(currentSize / 10) - 1) * 10;
            return Math.Max(last, stepped);
        }

        for (var i = ExcelFontSizeList.Length - 1; i >= 0; i--)
        {
            if (ExcelFontSizeList[i] < currentSize)
                return ExcelFontSizeList[i];
        }

        return MinimumFontSize;
    }

    /// <summary>
    /// The row height, in device-independent pixels, that Excel grows a row to for a Calibri font
    /// of <paramref name="fontSize"/> points: about 1.25 points per font point plus one, and a
    /// little more above 24 points, rounded to a whole pixel. Measured with Excel AutoFit:
    /// 16 pt gives 21 pt (28 px), 24 pt gives 31 pt, 48 pt gives 62.5 pt.
    /// </summary>
    public static double EstimateFittingRowHeight(double fontSize)
    {
        var points = fontSize <= LargeFontThreshold
            ? fontSize * RowPointsPerFontPoint + RowPaddingPoints
            : fontSize * LargeRowPointsPerFontPoint + LargeRowPaddingPoints;
        return Math.Max(
            MinimumFittingRowHeight,
            Math.Round(points * DeviceIndependentPixelsPerInch / PointsPerInch, MidpointRounding.AwayFromZero));
    }
}
