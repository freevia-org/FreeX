using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using static FreeW.App.Avalonia.Editing.X11TextDragSource;

namespace FreeW.App.Avalonia.Editing;

// XdndProxy routes client messages to our own X connection, not Avalonia's X11 queue.
internal sealed class X11TextDropTarget : IDisposable
{
    private const long PropertyChangeMask = 1L << 22;
    private const int ClientMessage = 33, SelectionNotify = 31, PropertyNotify = 28;
    private const int MaxBytes = 64 * 1024 * 1024;
    private readonly nint _display, _host, _proxy;
    private readonly TopLevel _top;
    private readonly Func<Point, bool, bool> _canAccept;
    private readonly Func<Point, string, byte[], bool> _drop;
    private readonly Dictionary<string, nint> _atoms = new();
    private readonly DispatcherTimer _timer;
    private readonly MemoryStream _buffer = new();
    private nint _source, _selectedType, _action, _dropTime;
    private nint[] _offeredTypes = [];
    private Point _point;
    private bool _accepted, _incremental, _receiving;
    private DateTime _deadline;

    private X11TextDropTarget(nint display, nint host, nint proxy, TopLevel top,
        Func<Point, bool, bool> canAccept, Func<Point, string, byte[], bool> drop)
    {
        _display = display; _host = host; _proxy = proxy; _top = top;
        _canAccept = canAccept; _drop = drop;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        _timer.Tick += (_, _) => Poll();
    }

    public static X11TextDropTarget? TryCreate(TopLevel top, Func<Point, bool, bool> canAccept,
        Func<Point, string, byte[], bool> drop)
    {
        if (!OperatingSystem.IsLinux() || top.TryGetPlatformHandle() is not { } handle
            || handle.HandleDescriptor != "XID" || handle.Handle == 0
            || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            return null;
        try
        {
            var display = XOpenDisplay(null);
            if (display == 0) return null;
            var proxy = XCreateSimpleWindow(display, XDefaultRootWindow(display), 0, 0, 1, 1, 0, 0, 0);
            if (proxy == 0) { XCloseDisplay(display); return null; }
            var target = new X11TextDropTarget(display, handle.Handle, proxy, top, canAccept, drop);
            target.Set(target._host, "XdndProxy", "WINDOW", [proxy]);
            target.Set(proxy, "XdndProxy", "WINDOW", [proxy]);
            target.Set(proxy, "XdndAware", "ATOM", [5]);
            target.Set(target._host, "XdndAware", "ATOM", [5]);
            XSelectInput(display, proxy, PropertyChangeMask);
            XFlush(display);
            target._timer.Start();
            return target;
        }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    private nint Atom(string name)
    {
        if (!_atoms.TryGetValue(name, out var atom))
            _atoms[name] = atom = XInternAtom(_display, name, 0);
        return atom;
    }

    private void Set(nint window, string property, string type, nint[] values) =>
        XChangePropertyAtoms(_display, window, Atom(property), Atom(type), 32, 0, values, values.Length);

    private nint[] ReadAtoms(nint window, nint property)
    {
        XGetWindowProperty(_display, window, property, 0, 1024, 0, 0,
            out _, out var format, out var count, out _, out var data);
        try
        {
            if (format != 32 || data == 0) return [];
            var result = new nint[count > 1024 ? 1024 : (int)count];
            for (var i = 0; i < result.Length; i++) result[i] = Marshal.ReadIntPtr(data, i * IntPtr.Size);
            return result;
        }
        finally { if (data != 0) XFree(data); }
    }

    private void Poll()
    {
        if (_receiving && DateTime.UtcNow > _deadline) Finish(false);
        while (XPending(_display) > 0)
        {
            XNextEvent(_display, out var ev);
            if (ev.Type == ClientMessage)
            {
                if (ev.MessageType == Atom("XdndEnter"))
                {
                    Reset();
                    _source = ev.Data0;
                    var types = ((long)ev.Data1 & 1) != 0
                        ? ReadAtoms(_source, Atom("XdndTypeList")) : [ev.Data2, ev.Data3, ev.Data4];
                    _offeredTypes = types;
                    _selectedType = PreferredType(types);
                }
                else if (ev.MessageType == Atom("XdndPosition") && ev.Data0 == _source)
                {
                    var xy = (long)ev.Data2;
                    var screen = new PixelPoint((short)(xy >> 16), (short)xy);
                    _point = _top.PointToClient(screen);
                    var file = _selectedType == Atom("text/uri-list");
                    _accepted = _selectedType != 0 && _canAccept(_point, file);
                    _action = Atom("XdndActionCopy");
                    if (!file && ev.Data4 == Atom("XdndActionMove")) _action = ev.Data4;
                    Send("XdndStatus", _accepted ? 1 : 0, 0, 0, _accepted ? _action : 0);
                }
                else if (ev.MessageType == Atom("XdndLeave") && ev.Data0 == _source) Reset();
                else if (ev.MessageType == Atom("XdndDrop") && ev.Data0 == _source)
                {
                    if (!_accepted) { Finish(false); continue; }
                    _receiving = true;
                    _deadline = DateTime.UtcNow.AddSeconds(15);
                    _buffer.SetLength(0);
                    _dropTime = ev.Data2;
                    RequestSelection();
                }
            }
            else if (ev.Type == SelectionNotify && _receiving)
            {
                if (ev.RequestProperty == 0) { Finish(false); continue; }
                ReadData(ev.RequestProperty);
            }
            else if (ev.Type == PropertyNotify && _receiving && _incremental && ev.State == 0
                && ev.Property == Atom("_FREEW_XDND_DATA"))
                ReadData(ev.Property);
        }
    }

    private nint PreferredType(nint[] types)
    {
        foreach (var name in new[] { "text/uri-list", "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                     "text/html", "text/rtf", "application/rtf", "image/png", "UTF8_STRING", "text/plain;charset=utf-8", "text/plain", "STRING" })
            if (types.Contains(Atom(name))) return Atom(name);
        return 0;
    }

    private void RequestSelection()
    {
        XConvertSelection(_display, Atom("XdndSelection"), _selectedType, Atom("_FREEW_XDND_DATA"),
            _proxy, _dropTime);
        XFlush(_display);
    }

    private void ReadData(nint property)
    {
        XGetWindowProperty(_display, _proxy, property, 0, MaxBytes / 4, 1, 0,
            out var type, out var format, out var count, out var after, out var data);
        try
        {
            if (type == Atom("INCR")) { _incremental = true; return; }
            if (format != 8 || after != 0 || count > MaxBytes || _buffer.Length + (long)count > MaxBytes)
            { Finish(false); return; }
            if (count > 0 && data != 0)
            {
                var bytes = new byte[(int)count];
                Marshal.Copy(data, bytes, 0, bytes.Length);
                _buffer.Write(bytes);
            }
            if (_incremental && count > 0) return;
            var ok = false;
            try { ok = _buffer.Length > 0 && _drop(_point, NameOf(_selectedType), _buffer.ToArray()); }
            catch (Exception) { /* Reject malformed external payloads. */ }
            // Browsers often offer a URL list alongside HTML. A non-file URL is not a
            // document to open, so ask the source for its richest remaining format.
            if (!ok && _selectedType == Atom("text/uri-list"))
            {
                var fallback = PreferredType(_offeredTypes.Where(type => type != _selectedType).ToArray());
                if (fallback != 0)
                {
                    _selectedType = fallback;
                    _incremental = false;
                    _buffer.SetLength(0);
                    RequestSelection();
                    return;
                }
            }
            Finish(ok);
        }
        finally { if (data != 0) XFree(data); }
    }

    private string NameOf(nint atom) => _atoms.FirstOrDefault(pair => pair.Value == atom).Key ?? "";

    private void Send(string message, nint flags, nint c, nint d, nint action)
    {
        if (_source == 0) return;
        var ev = new XEvent { Type = ClientMessage, Display = _display, Window = _source,
            MessageType = Atom(message), Format = 32, Data0 = _host, Data1 = flags, Data2 = c, Data3 = d, Data4 = action };
        XSendEvent(_display, _source, 0, 0, ref ev);
        XFlush(_display);
    }

    private void Finish(bool success)
    {
        Send("XdndFinished", success ? 1 : 0, success ? _action : 0, 0, 0);
        Reset();
    }

    private void Reset()
    {
        _source = _selectedType = _action = _dropTime = 0;
        _offeredTypes = [];
        _accepted = _incremental = _receiving = false;
        _buffer.SetLength(0);
    }

    public void Dispose()
    {
        _timer.Stop();
        // The host may already have been destroyed by the time Closed fires.
        XDestroyWindow(_display, _proxy);
        XCloseDisplay(_display);
        _buffer.Dispose();
    }

    private const string X11 = "libX11.so.6";
    [DllImport(X11)] private static extern int XConvertSelection(nint d, nint selection, nint target, nint property, nint requestor, nint time);
}
