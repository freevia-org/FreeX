using System.Runtime.InteropServices;
using System.Text;

namespace Free.Shared.AppServices.Windows;

/// <summary>Reads the Windows default printer's standard paper code without presenting UI.</summary>
public static class WindowsDefaultPaperSize
{
    private const int DocumentPropertiesOutBuffer = 2;
    private const int DmPaperSize = 0x00000002;
    private const int DeviceModeSizeOffset = 68;
    private const int DeviceModeFieldsOffset = 72;
    private const int DeviceModePaperSizeOffset = 78;

    /// <summary>
    /// Returns the default printer's DEVMODE paper code when its driver exposes one. The result is
    /// a Windows DMPAPER code; callers should accept only codes they can represent in their format.
    /// </summary>
    public static int? TryGetDefaultPaperSizeCode()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            var printerName = TryGetDefaultPrinterName();
            if (string.IsNullOrWhiteSpace(printerName) || !OpenPrinter(printerName, out var printer, IntPtr.Zero))
                return null;

            try
            {
                var requiredBytes = DocumentProperties(
                    IntPtr.Zero,
                    printer,
                    printerName,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    0);
                if (requiredBytes < DeviceModePaperSizeOffset + sizeof(short))
                    return null;

                var deviceMode = Marshal.AllocHGlobal(requiredBytes);
                try
                {
                    if (DocumentProperties(
                            IntPtr.Zero,
                            printer,
                            printerName,
                            deviceMode,
                            IntPtr.Zero,
                            DocumentPropertiesOutBuffer) != 1)
                    {
                        return null;
                    }

                    var deviceModeSize = (ushort)Marshal.ReadInt16(deviceMode, DeviceModeSizeOffset);
                    var fields = Marshal.ReadInt32(deviceMode, DeviceModeFieldsOffset);
                    if (deviceModeSize < DeviceModePaperSizeOffset + sizeof(short) ||
                        (fields & DmPaperSize) == 0)
                    {
                        return null;
                    }

                    var paperSizeCode = (ushort)Marshal.ReadInt16(deviceMode, DeviceModePaperSizeOffset);
                    return paperSizeCode == 0 ? null : paperSizeCode;
                }
                finally
                {
                    Marshal.FreeHGlobal(deviceMode);
                }
            }
            finally
            {
                ClosePrinter(printer);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A printer that is offline or has a broken driver must not prevent workbook creation.
            return null;
        }
    }

    private static string? TryGetDefaultPrinterName()
    {
        var requiredCharacters = 0;
        _ = GetDefaultPrinter(null, ref requiredCharacters);
        if (requiredCharacters <= 1)
            return null;

        var printerName = new StringBuilder(requiredCharacters);
        return GetDefaultPrinter(printerName, ref requiredCharacters)
            ? printerName.ToString()
            : null;
    }

    [DllImport("winspool.drv", EntryPoint = "GetDefaultPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDefaultPrinter(StringBuilder? printerName, ref int requiredCharacters);

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenPrinter(string printerName, out IntPtr printer, IntPtr defaults);

    [DllImport("winspool.drv", EntryPoint = "DocumentPropertiesW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int DocumentProperties(
        IntPtr owner,
        IntPtr printer,
        string printerName,
        IntPtr outputDeviceMode,
        IntPtr inputDeviceMode,
        int mode);

    [DllImport("winspool.drv", EntryPoint = "ClosePrinter", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClosePrinter(IntPtr printer);
}
