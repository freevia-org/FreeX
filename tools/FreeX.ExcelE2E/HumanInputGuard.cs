using System.Runtime.InteropServices;

namespace FreeX.ExcelE2E;

/// <summary>
/// Notices real keyboard and mouse use while the harness drives Excel and FreeX. Low-level hooks
/// see every input event with an "injected" flag, so the harness's own keystrokes and clicks are
/// told apart from a person's. A scenario that a person typed or clicked into is thrown away and
/// run again once the PC has been left alone, so a shared PC never produces scrambled results.
/// </summary>
internal sealed class HumanInputGuard : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WhMouseLl = 14;
    private const uint LlkhfInjected = 0x10;
    private const uint LlmhfInjected = 0x01;
    private const uint WmQuit = 0x0012;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private HookProc? _keyboardProc;
    private HookProc? _mouseProc;
    private uint _threadId;
    private long _lastHumanInputTicks;

    public HumanInputGuard()
    {
        _lastHumanInputTicks = Environment.TickCount64;
        _thread = new Thread(HookLoop) { IsBackground = true, Name = "HumanInputGuard" };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    public static HumanInputGuard? Current { get; set; }

    public long LastHumanInputTicks => Interlocked.Read(ref _lastHumanInputTicks);

    public TimeSpan IdleFor => TimeSpan.FromMilliseconds(Environment.TickCount64 - LastHumanInputTicks);

    public bool HumanInputSince(long ticks) => LastHumanInputTicks > ticks;

    /// <summary>Blocks until nobody has touched the keyboard or mouse for <paramref name="quiet"/>.</summary>
    public void WaitForQuiet(TimeSpan quiet)
    {
        var announced = false;
        while (IdleFor < quiet)
        {
            if (!announced)
            {
                Console.Error.WriteLine($"{DateTime.Now:HH:mm:ss} The PC is in use; waiting until the keyboard and mouse have been idle for {quiet.TotalMinutes:0.#} min.");
                announced = true;
            }

            Thread.Sleep(TimeSpan.FromSeconds(15));
        }

        if (announced)
        {
            Console.Error.WriteLine($"{DateTime.Now:HH:mm:ss} The PC is idle again; resuming.");
        }
    }

    /// <summary>Throws when a person used the keyboard or mouse after <paramref name="sinceTicks"/>.</summary>
    public void ThrowIfInterrupted(long sinceTicks)
    {
        if (HumanInputSince(sinceTicks))
        {
            throw new HumanInputInterruptedException();
        }
    }

    public void Dispose()
    {
        if (_threadId != 0)
        {
            PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        }

        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void HookLoop()
    {
        _threadId = GetCurrentThreadId();
        _keyboardProc = (code, wParam, lParam) =>
        {
            if (code >= 0)
            {
                var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
                if ((info.Flags & LlkhfInjected) == 0)
                {
                    Interlocked.Exchange(ref _lastHumanInputTicks, Environment.TickCount64);
                }
            }

            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        };
        _mouseProc = (code, wParam, lParam) =>
        {
            if (code >= 0)
            {
                var info = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
                if ((info.Flags & LlmhfInjected) == 0)
                {
                    Interlocked.Exchange(ref _lastHumanInputTicks, Environment.TickCount64);
                }
            }

            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        };

        var module = GetModuleHandle(null);
        var keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, module, 0);
        var mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, module, 0);
        if (keyboardHook == IntPtr.Zero || mouseHook == IntPtr.Zero)
        {
            Console.Error.WriteLine("Could not watch for keyboard/mouse use; scenarios will not be redone after interruptions.");
        }

        _ready.Set();
        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        if (keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(keyboardHook);
        if (mouseHook != IntPtr.Zero) UnhookWindowsHookEx(mouseHook);
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetMessage(out Msg msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Msg msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref Msg msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}

internal sealed class HumanInputInterruptedException : Exception
{
    public HumanInputInterruptedException()
        : base("Someone used the keyboard or mouse during the scenario.")
    {
    }
}
