using System.Runtime.InteropServices;
using System.Text;

namespace FreeW.App.Avalonia.Platform;

/// <summary>Read-only app discovery and CoreText registration limited to the current process.</summary>
internal sealed class MacOsOfficeFontServices : IInstalledOfficeFontServices, IDisposable
{
    private const string CoreText = "/System/Library/Frameworks/CoreText.framework/CoreText";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string ObjectiveC = "/usr/lib/libobjc.A.dylib";
    private const uint Utf8 = 0x08000100;
    private const uint ProcessScope = 1;
    private readonly IntPtr _appKit;
    private readonly IntPtr _coreText;
    private readonly IntPtr _pool;

    internal MacOsOfficeFontServices()
    {
        _appKit = NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
        try
        {
            _coreText = NativeLibrary.Load(CoreText);
            _pool = Send(Send(GetClass("NSAutoreleasePool"), Selector("alloc")), Selector("init"));
        }
        catch
        {
            if (_coreText != IntPtr.Zero) NativeLibrary.Free(_coreText);
            NativeLibrary.Free(_appKit);
            throw;
        }
    }

    public bool IsAptosAvailable()
    {
        var name = CreateString("Aptos");
        try
        {
            var font = CTFontCreateWithName(name, 12, IntPtr.Zero);
            if (font == IntPtr.Zero) return false;
            try { return string.Equals(OwnedString(CTFontCopyFamilyName(font)), "Aptos", StringComparison.Ordinal); }
            finally { CFRelease(font); }
        }
        finally { CFRelease(name); }
    }

    public string? FindApplication(string bundleIdentifier)
    {
        var identifier = CreateString(bundleIdentifier);
        try
        {
            var workspace = Send(GetClass("NSWorkspace"), Selector("sharedWorkspace"));
            var url = Send(workspace, Selector("URLForApplicationWithBundleIdentifier:"), identifier);
            return ReadNSString(Send(url, Selector("path")));
        }
        finally { CFRelease(identifier); }
    }

    public string? GetBundleIdentifier(string application)
    {
        var path = CreateString(application);
        try
        {
            var bundle = Send(GetClass("NSBundle"), Selector("bundleWithPath:"), path);
            return ReadNSString(Send(bundle, Selector("bundleIdentifier")));
        }
        finally { CFRelease(path); }
    }

    public InstalledOfficeFontDescriptor? ReadFont(string path)
    {
        if (!File.Exists(path)) return null;
        var url = CreateFileUrl(path);
        if (url == IntPtr.Zero) return null;
        try
        {
            var descriptors = CTFontManagerCreateFontDescriptorsFromURL(url);
            if (descriptors == IntPtr.Zero) return null;
            try
            {
                if (CFArrayGetCount(descriptors) != 1) return null;
                // The descriptor is borrowed from the owning array, and need not be globally registered.
                var descriptor = CFArrayGetValueAtIndex(descriptors, 0);
                var font = CTFontCreateWithFontDescriptor(descriptor, 12, IntPtr.Zero);
                if (font == IntPtr.Zero) return null;
                try
                {
                    return new InstalledOfficeFontDescriptor(
                        OwnedString(CTFontCopyFamilyName(font)),
                        OwnedString(CTFontCopyPostScriptName(font)),
                        CTFontGetSymbolicTraits(font));
                }
                finally { CFRelease(font); }
            }
            finally { CFRelease(descriptors); }
        }
        finally { CFRelease(url); }
    }

    public bool RegisterForProcess(string path) => ChangeRegistration(path, register: true);
    public void UnregisterForProcess(string path) => ChangeRegistration(path, register: false);

    private static bool ChangeRegistration(string path, bool register)
    {
        var url = CreateFileUrl(path);
        if (url == IntPtr.Zero) return false;
        try
        {
            var succeeded = register
                ? CTFontManagerRegisterFontsForURL(url, ProcessScope, out var error)
                : CTFontManagerUnregisterFontsForURL(url, ProcessScope, out error);
            if (error != IntPtr.Zero) CFRelease(error);
            return succeeded;
        }
        finally { CFRelease(url); }
    }

    private static IntPtr CreateFileUrl(string path)
    {
        var bytes = Encoding.UTF8.GetBytes(path);
        return CFURLCreateFromFileSystemRepresentation(IntPtr.Zero, bytes, bytes.Length, 0);
    }

    private static IntPtr CreateString(string text) =>
        CFStringCreateWithCString(IntPtr.Zero, Encoding.UTF8.GetBytes(text + '\0'), Utf8);

    private static string? ReadNSString(IntPtr value) => value == IntPtr.Zero
        ? null : Marshal.PtrToStringUTF8(Send(value, Selector("UTF8String")));

    private static string OwnedString(IntPtr value)
    {
        if (value == IntPtr.Zero) return string.Empty;
        try
        {
            var buffer = new byte[checked((int)CFStringGetLength(value) * 4 + 1)];
            if (CFStringGetCString(value, buffer, buffer.Length, Utf8) == 0) return string.Empty;
            return Encoding.UTF8.GetString(buffer, 0, Array.IndexOf(buffer, (byte)0));
        }
        finally { CFRelease(value); }
    }

    public void Dispose()
    {
        // Do not unregister completed fonts: they are needed until this application process exits.
        if (_pool != IntPtr.Zero) Send(_pool, Selector("drain"));
        NativeLibrary.Free(_coreText);
        NativeLibrary.Free(_appKit);
    }

    [DllImport(ObjectiveC, EntryPoint = "objc_getClass")]
    private static extern IntPtr GetClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjectiveC, EntryPoint = "sel_registerName")]
    private static extern IntPtr Selector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);
    [DllImport(CoreFoundation)] private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, byte[] text, uint encoding);
    [DllImport(CoreFoundation)] private static extern nint CFStringGetLength(IntPtr value);
    [DllImport(CoreFoundation)] private static extern byte CFStringGetCString(IntPtr value, byte[] buffer, nint size, uint encoding);
    [DllImport(CoreFoundation)] private static extern IntPtr CFURLCreateFromFileSystemRepresentation(IntPtr allocator, byte[] path, nint size, byte isDirectory);
    [DllImport(CoreFoundation)] private static extern nint CFArrayGetCount(IntPtr array);
    [DllImport(CoreFoundation)] private static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);
    [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr value);
    [DllImport(CoreText)] private static extern IntPtr CTFontManagerCreateFontDescriptorsFromURL(IntPtr url);
    [DllImport(CoreText)] private static extern IntPtr CTFontCreateWithFontDescriptor(IntPtr descriptor, double size, IntPtr transform);
    [DllImport(CoreText)] private static extern IntPtr CTFontCreateWithName(IntPtr name, double size, IntPtr transform);
    [DllImport(CoreText)] private static extern IntPtr CTFontCopyFamilyName(IntPtr font);
    [DllImport(CoreText)] private static extern IntPtr CTFontCopyPostScriptName(IntPtr font);
    [DllImport(CoreText)] private static extern uint CTFontGetSymbolicTraits(IntPtr font);
    [DllImport(CoreText)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CTFontManagerRegisterFontsForURL(IntPtr url, uint scope, out IntPtr error);
    [DllImport(CoreText)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CTFontManagerUnregisterFontsForURL(IntPtr url, uint scope, out IntPtr error);
}
