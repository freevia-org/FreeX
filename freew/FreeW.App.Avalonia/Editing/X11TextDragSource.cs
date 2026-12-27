using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Input;
using Free.Shared.AppServices;

namespace FreeW.App.Avalonia.Editing;

// Avalonia 12 does not provide an X11 IPlatformDragSource. Xdnd owns a separate
// connection and selection window; no Avalonia X events are removed from its queue.
internal sealed class X11TextDragSource : IDisposable
{
    private const int ClientMessage = 33, SelectionRequest = 30, PropertyNotify = 28;
    private const int PropertyDelete = 1, Button1Mask = 1 << 8, ControlMask = 1 << 2;
    private const long PropertyChangeMask = 1L << 22;
    private readonly nint _display, _window, _root;
    private readonly Dictionary<string, nint> _atoms = new();
    private readonly Dictionary<nint, byte[]> _formats = new();
    private readonly Dictionary<(nint Window, nint Property), Transfer> _transfers = new();
    private nint _target;
    private nint _time;
    private bool _accepted, _dropped;
    private DragDropEffects _action;
    private bool _disposed;

    private sealed class Transfer(byte[] bytes, nint type)
    {
        public readonly byte[] Bytes = bytes;
        public readonly nint Type = type;
        public int Offset;
    }

    private X11TextDragSource(nint display, nint root, nint window)
    {
        _display = display;
        _root = root;
        _window = window;
    }

    public static X11TextDragSource? TryCreate(PlatformClipboardContent content)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            return null;
        try
        {
            var display = XOpenDisplay(null);
            if (display == 0) return null;
            var root = XDefaultRootWindow(display);
            var window = XCreateSimpleWindow(display, root, 0, 0, 1, 1, 0, 0, 0);
            if (window == 0) { XCloseDisplay(display); return null; }
            var source = new X11TextDragSource(display, root, window);
            try
            {
                if (content.Text is { } text)
                {
                    var utf8 = Encoding.UTF8.GetBytes(text);
                    foreach (var name in new[] { "UTF8_STRING", "text/plain;charset=utf-8", "text/plain" })
                        source._formats[source.Atom(name)] = utf8;
                    source._formats[source.Atom("STRING")] = Encoding.Latin1.GetBytes(text);
                }
                foreach (var data in content.CustomData)
                {
                    if (data.Format.Name == "FreeW.Document" && data.Bytes is { } document)
                        source._formats[source.Atom("application/vnd.openxmlformats-officedocument.wordprocessingml.document")] = document;
                    if (data.Text is not { } value) continue;
                    var name = data.Format.Name;
                    if (name is "text/html" or "HTML Format" or "Rich Text Format" or "text/rtf")
                    {
                        var mime = name == "HTML Format" ? "text/html"
                            : name == "Rich Text Format" ? "text/rtf" : name;
                        source._formats[source.Atom(mime)] = Encoding.UTF8.GetBytes(value);
                    }
                }
                if (content.Image is { PngBytes.Length: > 0 } image)
                    source._formats[source.Atom("image/png")] = image.PngBytes;
                if (source._formats.Count == 0) { source.Dispose(); return null; }
                XSelectInput(display, window, PropertyChangeMask);
                // A server timestamp is required by Xdnd selection requests and drop messages.
                XChangePropertyBytes(display, window, source.Atom("_FREEW_XDND_TIME"), source.Atom("STRING"), 8, 0, [0], 1);
                XWindowEvent(display, window, PropertyChangeMask, out var timeEvent);
                source._time = timeEvent.Time;
                source.SetAtoms(window, source.Atom("XdndTypeList"), source._formats.Keys.ToArray());
                source.SetAtoms(window, source.Atom("XdndActionList"),
                    [source.Atom("XdndActionCopy"), source.Atom("XdndActionMove")]);
                XSetSelectionOwner(display, source.Atom("XdndSelection"), window, source._time);
                XFlush(display);
                if (XGetSelectionOwner(display, source.Atom("XdndSelection")) != window)
                { source.Dispose(); return null; }
                return source;
            }
            catch { source.Dispose(); throw; }
        }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    public async Task<DragDropEffects> RunAsync(bool canMove, Func<int, int, bool> returnedToEditor)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            while (XPending(_display) > 0)
            {
                XNextEvent(_display, out var ev);
                if (ev.Type == SelectionRequest) RespondToSelection(ev);
                else if (ev.Type == 29) return DragDropEffects.None; // SelectionClear
                else if (ev.Type == PropertyNotify && ev.State == PropertyDelete) ContinueTransfer(ev);
                else if (ev.Type == ClientMessage && ev.MessageType == Atom("XdndStatus") && ev.Data0 == _target)
                {
                    _accepted = ((long)ev.Data1 & 1) != 0;
                    _action = ev.Data4 == Atom("XdndActionMove") && canMove ? DragDropEffects.Move
                        : ev.Data4 == Atom("XdndActionCopy") ? DragDropEffects.Copy : DragDropEffects.None;
                }
                else if (ev.Type == ClientMessage && ev.MessageType == Atom("XdndFinished") && _dropped)
                {
                    var success = ((long)ev.Data1 & 1) != 0;
                    return success ? _action : DragDropEffects.None;
                }
            }

            var keys = new byte[32];
            XQueryKeymap(_display, keys);
            var escape = XKeysymToKeycode(_display, 0xff1b);
            if (escape != 0 && (keys[escape / 8] & (1 << (escape % 8))) != 0)
            {
                if (_target != 0 && !_dropped) Send(_target, "XdndLeave", _window, 0, 0, 0, 0);
                return DragDropEffects.None;
            }

            if (!_dropped && XQueryPointer(_display, _root, out _, out _, out var x, out var y,
                    out _, out _, out var mask) != 0)
            {
                if ((mask & Button1Mask) != 0 && returnedToEditor(x, y))
                {
                    if (_target != 0) Send(_target, "XdndLeave", _window, 0, 0, 0, 0);
                    return DragDropEffects.Link; // Resume the editor's captured internal gesture.
                }
                var target = FindTarget();
                if (target != _target)
                {
                    if (_target != 0) Send(_target, "XdndLeave", _window, 0, 0, 0, 0);
                    _target = target;
                    _accepted = false;
                    _action = DragDropEffects.None;
                    if (target != 0)
                    {
                        var types = _formats.Keys.ToArray();
                        Send(target, "XdndEnter", _window, (nint)((5 << 24) | (types.Length > 3 ? 1 : 0)),
                            types.ElementAtOrDefault(0), types.ElementAtOrDefault(1), types.ElementAtOrDefault(2));
                    }
                }
                if ((mask & Button1Mask) == 0)
                {
                    if (_target == 0 || !_accepted || _action == DragDropEffects.None) break;
                    Send(_target, "XdndDrop", _window, 0, _time, 0, 0);
                    _dropped = true;
                    deadline = DateTime.UtcNow.AddSeconds(10);
                }
                else if (_target != 0)
                {
                    var action = canMove && (mask & ControlMask) == 0 ? "XdndActionMove" : "XdndActionCopy";
                    var packed = (nint)(((x & 0xffff) << 16) | (y & 0xffff));
                    Send(_target, "XdndPosition", _window, 0, packed, _time, Atom(action));
                }
            }
            XFlush(_display);
            await Task.Delay(30);
        }
        if (_target != 0 && !_dropped) Send(_target, "XdndLeave", _window, 0, 0, 0, 0);
        return DragDropEffects.None;
    }

    private nint FindTarget()
    {
        nint current = _root, found = 0;
        for (var depth = 0; depth < 32; depth++)
        {
            if (XQueryPointer(_display, current, out _, out var child, out _, out _, out _, out _, out _) == 0
                || child == 0 || child == current) break;
            current = child;
            if (GetProperty(ProxyFor(current), Atom("XdndAware")) != 0) found = current;
        }
        return found;
    }

    private nint ProxyFor(nint window)
    {
        nint Value(nint w)
        {
            XGetWindowProperty(_display, w, Atom("XdndProxy"), 0, 1, 0, 0,
                out _, out var format, out var count, out _, out var data);
            var value = data != 0 && format == 32 && count == 1 ? Marshal.ReadIntPtr(data) : 0;
            if (data != 0) XFree(data);
            return value;
        }
        var proxy = Value(window);
        return proxy != 0 && Value(proxy) == proxy ? proxy : window;
    }

    private nint GetProperty(nint window, nint property)
    {
        var status = XGetWindowProperty(_display, window, property, 0, 1, 0, 0,
            out var type, out _, out var count, out _, out var data);
        if (data != 0) XFree(data);
        return status == 0 && type != 0 && count != 0 ? type : 0;
    }

    private nint Atom(string name)
    {
        if (!_atoms.TryGetValue(name, out var atom))
            _atoms[name] = atom = XInternAtom(_display, name, 0);
        return atom;
    }

    private void SetAtoms(nint window, nint property, nint[] atoms) =>
        XChangePropertyAtoms(_display, window, property, Atom("ATOM"), 32, 0, atoms, atoms.Length);

    private void Send(nint target, string message, nint a, nint b, nint c, nint d, nint e)
    {
        var ev = new XEvent { Type = ClientMessage, Display = _display, Window = target,
            MessageType = Atom(message), Format = 32, Data0 = a, Data1 = b, Data2 = c, Data3 = d, Data4 = e };
        XSendEvent(_display, ProxyFor(target), 0, 0, ref ev);
        XFlush(_display);
    }

    private void RespondToSelection(XEvent ev)
    {
        var property = ev.SelectionProperty != 0 ? ev.SelectionProperty : ev.SelectionTarget;
        var success = false;
        if (ev.SelectionTarget == Atom("TARGETS"))
        {
            SetAtoms(ev.SelectionRequestor, property, _formats.Keys.Append(Atom("TARGETS")).ToArray());
            success = true;
        }
        else if (_formats.TryGetValue(ev.SelectionTarget, out var bytes))
        {
            if (bytes.Length <= 32768)
                XChangePropertyBytes(_display, ev.SelectionRequestor, property, ev.SelectionTarget, 8, 0, bytes, bytes.Length);
            else
            {
                XSelectInput(_display, ev.SelectionRequestor, PropertyChangeMask);
                // INCR carries a 32-bit byte count, not an atom list.
                XChangePropertyAtoms(_display, ev.SelectionRequestor, property, Atom("INCR"), 32, 0, [(nint)bytes.Length], 1);
                _transfers[(ev.SelectionRequestor, property)] = new Transfer(bytes, ev.SelectionTarget);
            }
            success = true;
        }
        var reply = new XEvent { Type = 31, Display = _display, Requestor = ev.SelectionRequestor,
            RequestSelection = ev.SelectionAtom, RequestTarget = ev.SelectionTarget,
            RequestProperty = success ? property : 0, RequestTime = ev.SelectionTime };
        XSendEvent(_display, ev.SelectionRequestor, 0, 0, ref reply);
        XFlush(_display);
    }

    private void ContinueTransfer(XEvent ev)
    {
        var key = (ev.Window, ev.Property);
        if (!_transfers.TryGetValue(key, out var transfer)) return;
        var count = Math.Min(32768, transfer.Bytes.Length - transfer.Offset);
        var chunk = transfer.Bytes.AsSpan(transfer.Offset, count).ToArray();
        XChangePropertyBytes(_display, ev.Window, ev.Property, transfer.Type, 8, 0, chunk, count);
        transfer.Offset += count;
        if (count == 0) _transfers.Remove(key);
        XFlush(_display);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        XDestroyWindow(_display, _window);
        XCloseDisplay(_display);
    }

    // XEvent is a native union of 24 longs on the supported 64-bit Linux targets.
    [StructLayout(LayoutKind.Explicit, Size = 192)]
    internal struct XEvent
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(24)] public nint Display;
        [FieldOffset(32)] public nint Window;
        [FieldOffset(40)] public nint MessageType;
        [FieldOffset(48)] public int Format;
        [FieldOffset(56)] public nint Data0;
        [FieldOffset(64)] public nint Data1;
        [FieldOffset(72)] public nint Data2;
        [FieldOffset(80)] public nint Data3;
        [FieldOffset(88)] public nint Data4;
        [FieldOffset(32)] public nint Requestor;
        [FieldOffset(40)] public nint RequestSelection;
        [FieldOffset(48)] public nint RequestTarget;
        [FieldOffset(56)] public nint RequestProperty;
        [FieldOffset(64)] public nint RequestTime;
        // SelectionRequest includes the owner before requestor.
        [FieldOffset(40)] public nint SelectionRequestor;
        [FieldOffset(48)] public nint SelectionAtom;
        [FieldOffset(56)] public nint SelectionTarget;
        [FieldOffset(64)] public nint SelectionProperty;
        [FieldOffset(72)] public nint SelectionTime;
        [FieldOffset(40)] public nint Property;
        [FieldOffset(48)] public nint Time;
        [FieldOffset(56)] public int State;
    }

    private const string X11 = "libX11.so.6";
    [DllImport(X11)] internal static extern nint XOpenDisplay(string? name);
    [DllImport(X11)] internal static extern int XCloseDisplay(nint display);
    [DllImport(X11)] internal static extern nint XDefaultRootWindow(nint display);
    [DllImport(X11)] internal static extern nint XCreateSimpleWindow(nint d, nint parent, int x, int y, uint w, uint h, uint border, nuint borderPixel, nuint background);
    [DllImport(X11)] internal static extern int XDestroyWindow(nint d, nint window);
    [DllImport(X11)] internal static extern nint XInternAtom(nint d, string name, int onlyIfExists);
    [DllImport(X11)] private static extern int XSetSelectionOwner(nint d, nint selection, nint owner, nint time);
    [DllImport(X11)] private static extern nint XGetSelectionOwner(nint d, nint selection);
    [DllImport(X11)] internal static extern int XSelectInput(nint d, nint window, long mask);
    [DllImport(X11)] internal static extern int XFlush(nint d);
    [DllImport(X11)] internal static extern int XPending(nint d);
    [DllImport(X11)] private static extern int XQueryKeymap(nint d, byte[] keys);
    [DllImport(X11)] private static extern byte XKeysymToKeycode(nint d, nuint keysym);
    [DllImport(X11)] internal static extern int XNextEvent(nint d, out XEvent ev);
    [DllImport(X11)] private static extern int XWindowEvent(nint d, nint window, long mask, out XEvent ev);
    [DllImport(X11)] internal static extern int XSendEvent(nint d, nint window, int propagate, long mask, ref XEvent ev);
    [DllImport(X11)] private static extern int XQueryPointer(nint d, nint window, out nint root, out nint child, out int rootX, out int rootY, out int winX, out int winY, out uint mask);
    [DllImport(X11)] internal static extern int XGetWindowProperty(nint d, nint window, nint property, nint offset, nint length, int delete, nint requestedType, out nint type, out int format, out nuint count, out nuint after, out nint data);
    [DllImport(X11)] internal static extern int XFree(nint data);
    [DllImport(X11, EntryPoint = "XChangeProperty")] internal static extern int XChangePropertyAtoms(nint d, nint window, nint property, nint type, int format, int mode, nint[] data, int count);
    [DllImport(X11, EntryPoint = "XChangeProperty")] private static extern int XChangePropertyBytes(nint d, nint window, nint property, nint type, int format, int mode, byte[] data, int count);
}
