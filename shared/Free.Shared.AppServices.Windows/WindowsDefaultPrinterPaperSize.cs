using System.Runtime.InteropServices;
using System.Text;
using Free.Shared.PageSetup;

namespace Free.Shared.AppServices.Windows;

/// <summary>Reads the current user's default printer paper setting when it maps to a known OOXML size.</summary>
public static class WindowsDefaultPrinterPaperSize
{
    private const int ErrorInsufficientBuffer = 122;
    private const int PrinterInfoLevel = 2;
    private const uint PaperSizeField = 0x00000002;

    /// <summary>
    /// Returns the default printer's paper-size code when available. Non-Windows systems, missing
    /// printers, custom media, and driver failures return <see langword="null"/> so callers can keep
    /// their platform-neutral workbook default.
    /// </summary>
    public static int? TryGetOoxmlPaperSizeCode()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            var printerName = GetDefaultPrinterName();
            if (string.IsNullOrWhiteSpace(printerName) || !OpenPrinter(printerName, out var printer, IntPtr.Zero))
                return null;

            try
            {
                if (!GetPrinter(printer, PrinterInfoLevel, IntPtr.Zero, 0, out var bytesNeeded) ||
                    bytesNeeded == 0)
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != ErrorInsufficientBuffer)
                        return null;
                }

                var buffer = Marshal.AllocHGlobal(checked((int)bytesNeeded));
                try
                {
                    if (!GetPrinter(printer, PrinterInfoLevel, buffer, bytesNeeded, out _))
                        return null;

                    var info = Marshal.PtrToStructure<PrinterInfo2>(buffer);
                    if (info.DevMode == IntPtr.Zero)
                        return null;

                    var devMode = Marshal.PtrToStructure<DevModePaperPrefix>(info.DevMode);
                    if ((devMode.Fields & PaperSizeField) == 0)
                        return null;

                    var code = (int)devMode.PaperSize;
                    return PaperSizeCatalog.TryGetSizeFromOoxmlCode(code, out _) ? code : null;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                ClosePrinter(printer);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static string? GetDefaultPrinterName()
    {
        var length = 0;
        GetDefaultPrinter(null, ref length);
        if (length <= 1)
            return null;

        var buffer = new StringBuilder(length);
        return GetDefaultPrinter(buffer, ref length) && buffer.Length > 0 ? buffer.ToString() : null;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDefaultPrinter(StringBuilder? printerName, ref int bufferLength);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string printerName, out IntPtr printer, IntPtr defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool GetPrinter(
        IntPtr printer,
        int level,
        IntPtr printerInfo,
        uint bufferSize,
        out uint needed);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PrinterInfo2
    {
        public IntPtr ServerName;
        public IntPtr PrinterName;
        public IntPtr ShareName;
        public IntPtr PortName;
        public IntPtr DriverName;
        public IntPtr Comment;
        public IntPtr Location;
        public IntPtr DevMode;
        public IntPtr SeparatorFile;
        public IntPtr PrintProcessor;
        public IntPtr DataType;
        public IntPtr Parameters;
        public IntPtr SecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint Jobs;
        public uint AveragePagesPerMinute;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevModePaperPrefix
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;

        public ushort SpecVersion;
        public ushort DriverVersion;
        public ushort Size;
        public ushort DriverExtra;
        public uint Fields;
        public short Orientation;
        public short PaperSize;
    }
}
