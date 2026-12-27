using System.Runtime.InteropServices;

namespace FreeX.ExcelE2E;

/// <summary>
/// Sends keys written in System.Windows.Forms.SendKeys syntax (^ Ctrl, % Alt, + Shift, (groups),
/// {KEY}, {KEY n}, ~ Enter) independently of the keyboard layout. SendKeys maps characters through
/// the active layout: with a Bulgarian layout "g" has no key, so it was typed as a Unicode character
/// and Ctrl+G reached Excel and FreeX as a bare "g". Keys pressed with a modifier are sent as US
/// layout keys (what the shortcut means); plain characters are typed as Unicode, so text arrives
/// as written whatever the layout of the receiving app.
/// </summary>
internal static class KeyInjector
{
    private const ushort VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12;

    private static readonly Dictionary<string, ushort> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BACKSPACE"] = 0x08, ["BS"] = 0x08, ["BKSP"] = 0x08, ["TAB"] = 0x09, ["ENTER"] = 0x0D,
        ["ESC"] = 0x1B, ["ESCAPE"] = 0x1B, ["PGUP"] = 0x21, ["PGDN"] = 0x22, ["END"] = 0x23,
        ["HOME"] = 0x24, ["LEFT"] = 0x25, ["UP"] = 0x26, ["RIGHT"] = 0x27, ["DOWN"] = 0x28,
        ["INSERT"] = 0x2D, ["INS"] = 0x2D, ["DELETE"] = 0x2E, ["DEL"] = 0x2E, ["BREAK"] = 0x03,
        ["CAPSLOCK"] = 0x14, ["NUMLOCK"] = 0x90, ["SCROLLLOCK"] = 0x91, ["PRTSC"] = 0x2C,
        ["HELP"] = 0x2F, ["ADD"] = 0x6B, ["SUBTRACT"] = 0x6D, ["MULTIPLY"] = 0x6A, ["DIVIDE"] = 0x6F,
        ["APPS"] = 0x5D, ["SPACE"] = 0x20,
    };

    private static readonly HashSet<ushort> Extended = [0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x6F, 0x5D, 0x2C];

    /// <param name="asKeys">Send plain characters as US layout keys too (key tips match keys, not text).</param>
    public static void Send(string keys, bool asKeys = false)
    {
        _charsAsKeys = asKeys;
        try
        {
            SendCore(keys);
        }
        finally
        {
            _charsAsKeys = false;
        }
    }

    private static void SendCore(string keys)
    {
        var held = new List<ushort>();
        var i = 0;
        while (i < keys.Length)
        {
            var c = keys[i];
            switch (c)
            {
                case '^': Down(VkControl); held.Add(VkControl); i++; continue;
                case '%': Down(VkMenu); held.Add(VkMenu); i++; continue;
                case '+': Down(VkShift); held.Add(VkShift); i++; continue;
                case '(':
                {
                    var close = keys.IndexOf(')', i + 1);
                    if (close < 0) throw new FormatException("Unclosed group in keys: " + keys);
                    SendPlain(keys.Substring(i + 1, close - i - 1));
                    i = close + 1;
                    break;
                }
                case '{':
                {
                    // "{}}" and "{{}" are literal braces.
                    var close = keys.IndexOf('}', i + 2);
                    if (close < 0) throw new FormatException("Unclosed {key} in keys: " + keys);
                    Token(keys.Substring(i + 1, close - i - 1));
                    i = close + 1;
                    break;
                }
                case '~': Tap(0x0D); i++; break;
                default: Char(c); i++; break;
            }

            ReleaseAll(held);
        }

        ReleaseAll(held);
    }

    // A group's contents keep the modifiers held by the caller; nested modifiers apply per key.
    private static void SendPlain(string inner)
    {
        var held = new List<ushort>();
        foreach (var c in inner)
        {
            switch (c)
            {
                case '^': Down(VkControl); held.Add(VkControl); continue;
                case '%': Down(VkMenu); held.Add(VkMenu); continue;
                case '+': Down(VkShift); held.Add(VkShift); continue;
                case '~': Tap(0x0D); break;
                default: Char(c); break;
            }

            ReleaseAll(held);
        }

        ReleaseAll(held);
    }

    private static void Token(string token)
    {
        var name = token;
        var count = 1;
        var space = token.LastIndexOf(' ');
        if (space > 0 && int.TryParse(token[(space + 1)..], out var n))
        {
            name = token[..space];
            count = n;
        }

        for (var k = 0; k < count; k++)
        {
            if (name.Length == 1)
                Char(name[0]);
            else if (Named.TryGetValue(name, out var vk))
                Tap(vk);
            else if (name.Length >= 2 && (name[0] is 'F' or 'f') && int.TryParse(name[1..], out var f) && f is >= 1 and <= 24)
                Tap((ushort)(0x70 + f - 1));
            else
                throw new FormatException("Unknown key {" + token + "}");
        }
    }

    private static int _modifiersDown;
    private static bool _charsAsKeys;

    private static readonly IntPtr UsLayout = LoadKeyboardLayout("00000409", KlfNoTellShell);

    /// <summary>Switches the foreground window to the US input language when another one is active.</summary>
    public static void EnsureUsInputLanguage()
    {
        if (IsUsLayout(Win32.ForegroundKeyboardLayout()))
            return;

        Win32.RequestForegroundKeyboardLayout(UsLayout);
        Win32.WaitUntil(() => IsUsLayout(Win32.ForegroundKeyboardLayout()), TimeSpan.FromSeconds(2), 50);
    }

    private static bool IsUsLayout(IntPtr layout) => ((long)layout & 0xFFFF) == 0x0409;

    private static void Char(char c)
    {
        var scan = _modifiersDown > 0 || _charsAsKeys ? VkKeyScanEx(c, UsLayout) : (short)-1;
        if (scan == -1)
        {
            // No key on this layout: type it as a Unicode character.
            Input(new INPUT { type = 1, ki = new KEYBDINPUT { wScan = c, dwFlags = KeyEventFUnicode } },
                  new INPUT { type = 1, ki = new KEYBDINPUT { wScan = c, dwFlags = KeyEventFUnicode | KeyEventFKeyUp } });
            return;
        }

        var vk = (ushort)(scan & 0xFF);
        var shift = (scan >> 8) & 0xFF;
        var mods = new List<ushort>();
        if ((shift & 1) != 0) mods.Add(VkShift);
        if ((shift & 2) != 0) mods.Add(VkControl);
        if ((shift & 4) != 0) mods.Add(VkMenu);
        foreach (var m in mods) Down(m);
        Tap(vk);
        for (var m = mods.Count - 1; m >= 0; m--) Up(mods[m]);
    }

    private static void ReleaseAll(List<ushort> held)
    {
        for (var m = held.Count - 1; m >= 0; m--) Up(held[m]);
        held.Clear();
    }

    private static void Tap(ushort vk)
    {
        Down(vk);
        Up(vk);
    }

    // keybd_event with the scan code: SendInput with the same fields still lost Ctrl on this build.
    private static void Down(ushort vk)
    {
        if (vk is VkShift or VkControl or VkMenu) _modifiersDown++;
        Key(vk, up: false);
    }

    private static void Up(ushort vk)
    {
        if (vk is VkShift or VkControl or VkMenu) _modifiersDown--;
        Key(vk, up: true);
    }

    private static void Key(ushort vk, bool up)
    {
        var flags = up ? KeyEventFKeyUp : 0u;
        if (Extended.Contains(vk)) flags |= KeyEventFExtendedKey;
        keybd_event((byte)vk, (byte)MapVirtualKey(vk, 0), flags, UIntPtr.Zero);
        Thread.Sleep(10);
    }

    private static void Input(params INPUT[] inputs)
    {
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) != inputs.Length)
            throw new InvalidOperationException("SendInput was blocked (error " + Marshal.GetLastWin32Error() + ").");
        Thread.Sleep(10);
    }

    private const uint KeyEventFExtendedKey = 0x1, KeyEventFKeyUp = 0x2, KeyEventFUnicode = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUT
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public KEYBDINPUT ki;
        [FieldOffset(8)] public MOUSEINPUT mi;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extraInfo);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);
    private const uint KlfNoTellShell = 0x80;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanEx(char ch, IntPtr layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadKeyboardLayout(string id, uint flags);
}
