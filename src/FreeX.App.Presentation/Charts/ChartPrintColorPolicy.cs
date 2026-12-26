namespace FreeX.App.Presentation.Charts;

/// <summary>Converts chart ink to neutral tones for black-and-white printing.</summary>
public static class ChartPrintColorPolicy
{
    public static byte Luminance(byte red, byte green, byte blue) =>
        (byte)((2126 * red + 7152 * green + 722 * blue + 5000) / 10000);
}
