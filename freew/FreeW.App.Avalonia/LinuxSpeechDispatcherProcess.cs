using System.Runtime.InteropServices;
using static FreeW.App.Avalonia.AvaloniaSpeechEngine;

namespace FreeW.App.Avalonia;

// Each utterance owns a dispatcher connection. Never issue global pause/cancel commands:
// other applications may be speaking on the same daemon.
internal sealed class LinuxSpeechDispatcherProcess : ISpeechProcess
{
    private readonly object _gate = new();
    private readonly IDispatcherApi _api;
    private readonly Action _onCompleted;
    private readonly Notification _notification;
    private nint _connection;
    private int _finished;
    private int _cancelled;
    private bool _paused;
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _pauseEvent = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _resumeEvent = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task Started => _started.Task;
    internal Task Paused => _pauseEvent.Task;
    internal Task Resumed => _resumeEvent.Task;

    private LinuxSpeechDispatcherProcess(IDispatcherApi api, nint connection, Action onCompleted)
    {
        _api = api;
        _connection = connection;
        _onCompleted = onCompleted;
        _notification = (_, _, state) =>
        {
            // SPDNotificationType is an ordinal enum, unlike the notification subscription flags.
            if (state == 0) { _started.TrySetResult(); return; }
            if (state == 3) { _pauseEvent.TrySetResult(); return; }
            if (state == 4) { _resumeEvent.TrySetResult(); return; }
            if (state is not (1 or 2)) return;
            if (Interlocked.Exchange(ref _finished, 1) == 0)
            {
                if (state == 2) Volatile.Write(ref _cancelled, 1); // SPD_EVENT_CANCEL
                _onCompleted();
            }
        };
    }

    internal static bool CanConnect()
    {
        if (!OperatingSystem.IsLinux()) return false;
        try
        {
            var api = new DispatcherApi();
            var connection = api.Open();
            if (connection == 0) return false;
            api.Close(connection);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    internal static LinuxSpeechDispatcherProcess? TryStart(string text, Action completed, IDispatcherApi? api = null)
    {
        api ??= new DispatcherApi();
        LinuxSpeechDispatcherProcess? process = null;
        try
        {
            var connection = api.Open();
            if (connection == 0) return null;
            process = new LinuxSpeechDispatcherProcess(api, connection, completed);
            if (!api.EnableCompletion(connection, process._notification) || api.Say(connection, text) < 0)
            {
                process.Dispose();
                return null;
            }
            return process;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            process?.Dispose();
            return null;
        }
    }

    public bool HasExited => Volatile.Read(ref _finished) != 0;
    internal bool WasCancelled => Volatile.Read(ref _cancelled) != 0;
    public int? ProcessId => null;
    public bool SupportsPause => true;
    public bool TryPause() => SetPaused(true);
    public bool TryResume() => SetPaused(false);

    private bool SetPaused(bool paused)
    {
        lock (_gate)
        {
            if (_connection == 0 || HasExited || _paused == paused) return false;
            var result = paused ? _api.Pause(_connection) : _api.Resume(_connection);
            if (result < 0) return false;
            _paused = paused;
            return true;
        }
    }

    public void Kill()
    {
        lock (_gate)
        {
            if (_connection != 0 && Interlocked.Exchange(ref _finished, 1) == 0)
                _api.Cancel(_connection);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_connection == 0) return;
            if (Interlocked.Exchange(ref _finished, 1) == 0)
                _api.Cancel(_connection);
            _api.Close(_connection);
            _connection = 0;
            // The native connection retains the delegate until spd_close returns.
            GC.KeepAlive(_notification);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Notification(nuint message, nuint client, int state);

    internal interface IDispatcherApi
    {
        nint Open();
        void Close(nint connection);
        bool EnableCompletion(nint connection, Notification callback);
        int Say(nint connection, string text);
        int Pause(nint connection);
        int Resume(nint connection);
        int Cancel(nint connection);
    }

    private sealed class DispatcherApi : IDispatcherApi
    {
        public nint Open()
        {
            nint error = 0;
            var connection = spd_open2("FreeW", "read-aloud", 0, 1, 0, 0, ref error);
            if (error != 0) free(error);
            return connection;
        }
        public void Close(nint connection) => spd_close(connection);
        public bool EnableCompletion(nint connection, Notification callback)
        {
            // SPDConnection's public prefix contains begin, end and cancel callbacks.
            var pointer = Marshal.GetFunctionPointerForDelegate(callback);
            Marshal.WriteIntPtr(connection, 0, pointer);
            Marshal.WriteIntPtr(connection, IntPtr.Size, pointer);
            Marshal.WriteIntPtr(connection, 2 * IntPtr.Size, pointer);
            Marshal.WriteIntPtr(connection, 3 * IntPtr.Size, pointer);
            Marshal.WriteIntPtr(connection, 4 * IntPtr.Size, pointer);
            return spd_set_notification_on(connection, 1) >= 0 && spd_set_notification_on(connection, 2) >= 0
                && spd_set_notification_on(connection, 8) >= 0 && spd_set_notification_on(connection, 16) >= 0
                && spd_set_notification_on(connection, 32) >= 0;
        }
        public int Say(nint connection, string text) => spd_say(connection, 3, text);
        public int Pause(nint connection) => spd_pause(connection);
        public int Resume(nint connection) => spd_resume(connection);
        public int Cancel(nint connection) => spd_cancel(connection);

        private const string Library = "libspeechd.so.2";
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern nint spd_open2(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string client,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string connection,
            nint user, int mode, nint address, int autospawn, ref nint error);
        [DllImport("libc", CallingConvention = CallingConvention.Cdecl)]
        private static extern void free(nint memory);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern void spd_close(nint connection);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int spd_set_notification_on(nint connection, int notification);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int spd_say(nint connection, int priority, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int spd_pause(nint connection);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int spd_resume(nint connection);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int spd_cancel(nint connection);
    }
}
