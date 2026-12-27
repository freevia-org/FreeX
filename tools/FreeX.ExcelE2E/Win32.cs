using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace FreeX.ExcelE2E;

internal sealed record TopWindow(IntPtr Handle, int ProcessId, string ClassName, string Title, Rectangle Bounds, bool IsPopup);

internal static class Win32
{
    private const int SW_RESTORE = 9;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_NOZORDER = 0x0004;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private const int GWL_STYLE = -16;
    private const long WS_POPUP = 0x80000000L;
    private const long WS_CAPTION = 0x00C00000L;
    private const uint WM_CLOSE = 0x0010;

    public static void EnablePerMonitorDpi()
    {
        try
        {
            SetProcessDpiAwarenessContext(new IntPtr(-4));
        }
        catch
        {
            // Older Windows: the default (system aware) is still consistent for both apps.
        }
    }

    public static void ForceForeground(IntPtr handle)
    {
        if (IsIconic(handle))
        {
            ShowWindow(handle, SW_RESTORE);
        }

        var foreground = GetForegroundWindow();
        if (foreground == handle)
        {
            return;
        }

        // Try the plain route first: become the last-input owner with a zero-distance mouse move,
        // then take the foreground. Attaching our input queue to the foreground thread (below) is
        // only a fallback: attached to Explorer's desktop window it left Excel and FreeX receiving
        // Ctrl+G as a bare "g".
        mouse_event(MOUSEEVENTF_MOVE, 0, 0, 0, UIntPtr.Zero);
        if (SetForegroundWindow(handle) && GetForegroundWindow() == handle)
        {
            return;
        }

        foreground = GetForegroundWindow();

        var foregroundThread = GetWindowThreadProcessId(foreground, out _);
        var targetThread = GetWindowThreadProcessId(handle, out _);
        var currentThread = GetCurrentThreadId();
        var attachedForeground = foregroundThread != 0 && foregroundThread != currentThread &&
            AttachThreadInput(currentThread, foregroundThread, true);
        var attachedTarget = targetThread != 0 && targetThread != currentThread &&
            AttachThreadInput(currentThread, targetThread, true);
        try
        {
            SetWindowPos(handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
            SetWindowPos(handle, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
            BringWindowToTop(handle);
            if (!SetForegroundWindow(handle) || GetForegroundWindow() != handle)
            {
                // Windows only lets the process that received the last input event take the foreground.
                // When another app (e.g. a browser) holds it, a synthesized zero-distance mouse move makes
                // this process the last-input owner without sending either app a key.
                mouse_event(MOUSEEVENTF_MOVE, 0, 0, 0, UIntPtr.Zero);
                SetForegroundWindow(handle);
            }
        }
        finally
        {
            if (attachedTarget)
            {
                AttachThreadInput(currentThread, targetThread, false);
            }

            if (attachedForeground)
            {
                AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

    public static bool IsForegroundProcess(int processId)
    {
        var fg = GetForegroundWindow();
        GetWindowThreadProcessId(fg, out var pid);
        return pid == processId;
    }

    public static bool IsForegroundWindow(IntPtr handle) => handle != IntPtr.Zero && GetForegroundWindow() == handle;

    public static void PlaceWindow(IntPtr handle, Rectangle bounds)
    {
        ShowWindow(handle, SW_RESTORE);
        SetWindowPos(handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, SWP_NOZORDER | SWP_SHOWWINDOW);
    }

    public static Rectangle GetBounds(IntPtr handle)
    {
        GetWindowRect(handle, out var r);
        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    public static IntPtr ForegroundKeyboardLayout()
    {
        var thread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        return GetKeyboardLayout(thread);
    }

    /// <summary>Asks the foreground window to switch input language (WM_INPUTLANGCHANGEREQUEST).</summary>
    public static void RequestForegroundKeyboardLayout(IntPtr layout)
    {
        var foreground = GetForegroundWindow();
        if (foreground != IntPtr.Zero)
            PostMessage(foreground, 0x0050, IntPtr.Zero, layout);
    }

    public static void PostClose(IntPtr handle) => PostMessage(handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    public static List<TopWindow> VisibleTopWindows(int processId)
    {
        var list = new List<TopWindow>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd))
            {
                return true;
            }

            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid != processId)
            {
                return true;
            }

            var bounds = GetBounds(hwnd);
            if (bounds.Width <= 4 || bounds.Height <= 4)
            {
                return true;
            }

            var style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
            list.Add(new TopWindow(hwnd, pid, ClassName(hwnd), Title(hwnd), bounds,
                (style & WS_POPUP) != 0 && (style & WS_CAPTION) != WS_CAPTION));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static IntPtr FindChildByClass(IntPtr parent, string className)
    {
        var found = IntPtr.Zero;
        EnumChildWindows(parent, (hwnd, _) =>
        {
            if (ClassName(hwnd) == className && IsWindowVisible(hwnd))
            {
                found = hwnd;
                return false;
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static string Title(IntPtr hwnd)
    {
        var sb = new StringBuilder(512);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string ClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static void CaptureScreen(Rectangle bounds, string path)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        using var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        bmp.Save(path, ImageFormat.Png);
    }

    /// <summary>
    /// The widest monitor's work area. Both apps get the same roomy frame so ribbon groups stay
    /// expanded and key-tip routes do not depend on how either app collapses its chrome.
    /// </summary>
    public static Rectangle WidestWorkArea() =>
        System.Windows.Forms.Screen.AllScreens
            .Select(screen => screen.WorkingArea)
            .OrderByDescending(area => area.Width)
            .FirstOrDefault(PrimaryWorkArea());

    public static Rectangle PrimaryWorkArea() => System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1600, 1000);

    public static void WaitUntil(Func<bool> condition, TimeSpan timeout, int pollMs = 100)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (condition())
            {
                return;
            }

            Thread.Sleep(pollMs);
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extraInfo);
    [DllImport("user32.dll")] private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint attach, uint attachTo, bool fAttach);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
