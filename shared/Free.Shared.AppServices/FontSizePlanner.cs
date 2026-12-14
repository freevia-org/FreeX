namespace Free.Shared.AppServices;

public static class FontSizePlanner
{
    private const double MinimumFontSize = 1.0;
    private const double MaximumFontSize = 409.0;
    private const double MinimumFittingRowHeight = 18.0;
    private const double PointsPerInch = 72.0;
    private const double DeviceIndependentPixelsPerInch = 96.0;
    private const double RowHeightPadding = 5.0;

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

    public static double EstimateFittingRowHeight(double fontSize) =>
        Math.Max(
            MinimumFittingRowHeight,
            Math.Ceiling(fontSize * DeviceIndependentPixelsPerInch / PointsPerInch + RowHeightPadding));
}
