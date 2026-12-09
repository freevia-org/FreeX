using System.Runtime.InteropServices;

namespace Free.Shared.Shell.Avalonia;

/// <summary>
/// Reads the user's ordered preferred languages on macOS (System Settings &gt; General &gt; Language
/// &amp; Region, including a per-app language override), via CFLocaleCopyPreferredLanguages.
/// .NET itself derives CurrentUICulture on macOS from the Region setting, which is not what a Mac
/// app is expected to follow; see LocalizedAppLanguageCatalog.ResolvePreferredSystemCulture.
/// </summary>
public static partial class MacOsPreferredLanguages
{
    private const string CoreFoundationLibrary = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    /// <summary>The preferred language tags, most preferred first; empty off macOS or on failure.</summary>
    public static IReadOnlyList<string> Read()
    {
        if (!OperatingSystem.IsMacOS())
            return [];

        try
        {
            return ReadCore();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return [];
        }
    }

    private static IReadOnlyList<string> ReadCore()
    {
        var array = CFLocaleCopyPreferredLanguages();
        if (array == 0)
            return [];

        try
        {
            var count = CFArrayGetCount(array);
            var languages = new List<string>((int)Math.Max(0, count));
            for (nint i = 0; i < count; i++)
            {
                var value = CFArrayGetValueAtIndex(array, i);
                if (value == 0)
                    continue;

                var length = CFStringGetLength(value);
                if (length <= 0 || length > 256)
                    continue;

                var buffer = new char[length];
                CFStringGetCharacters(value, new CFRange(0, length), buffer);
                languages.Add(new string(buffer));
            }

            return languages;
        }
        finally
        {
            CFRelease(array);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CFRange(nint location, nint length)
    {
        public readonly nint Location = location;
        public readonly nint Length = length;
    }

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nint CFLocaleCopyPreferredLanguages();

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nint CFArrayGetCount(nint array);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nint CFArrayGetValueAtIndex(nint array, nint index);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nint CFStringGetLength(nint value);

    [LibraryImport(CoreFoundationLibrary, StringMarshalling = StringMarshalling.Utf16)]
    private static partial void CFStringGetCharacters(nint value, CFRange range, [Out] char[] buffer);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial void CFRelease(nint value);
}
