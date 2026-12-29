using System.Drawing.Printing;
using Free.Shared.PageSetup;

namespace Free.Shared.AppServices.Windows;

/// <summary>Reads the Windows default printer's named page size for new workbook defaults.</summary>
public static class WindowsDefaultPaperSizeResolver
{
    /// <summary>
    /// Returns the default printer's supported named paper size, or <see langword="null"/> when the
    /// host is not Windows, the printer is unavailable, or its driver reports an unsupported/custom
    /// size. Callers should then use their platform-neutral default.
    /// </summary>
    public static SharedPaperSize? Resolve()
    {
        // Headless hosts cannot safely call printer drivers that may open native UI.
        if (AppContext.TryGetSwitch("Free.Shared.DisableNativePrinterDiscovery", out var disabled) && disabled)
            return null;

        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1))
            return null;

        try
        {
            var settings = new PrinterSettings();
            return settings.IsValid
                ? FromPaperKind((int)settings.DefaultPageSettings.PaperSize.Kind)
                : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>Maps a Windows <see cref="PaperKind"/> value to the shared catalog.</summary>
    // Keep these as integers: the portable target of this library must compile without invoking the
    // Windows-only System.Drawing.Printing members. Values are the stable PaperKind enum identifiers.
    public static SharedPaperSize? FromPaperKind(int kind) => kind switch
    {
        1 => SharedPaperSize.Letter,
        5 => SharedPaperSize.Legal,
        3 => SharedPaperSize.Tabloid,
        4 => SharedPaperSize.Ledger,
        6 => SharedPaperSize.Statement,
        7 => SharedPaperSize.Executive,
        8 => SharedPaperSize.A3,
        9 => SharedPaperSize.A4,
        11 => SharedPaperSize.A5,
        12 => SharedPaperSize.B4,
        13 => SharedPaperSize.B5,
        14 => SharedPaperSize.Folio,
        _ => null,
    };
}
